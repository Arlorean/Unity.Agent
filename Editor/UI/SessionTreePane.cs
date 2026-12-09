using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityAgent
{
    public enum NodeKind { Project, Folder, Session }

    /// <summary>A row in the session tree.</summary>
    public sealed class SessionNode
    {
        public NodeKind Kind;
        public int Id;
        public string ProjectId = "";
        public string FolderId = "";
        public SessionRecord Session;
        public string Label = "";
        public bool IsCurrentProject;
        public int MatchCount;
    }

    /// <summary>
    /// Left pane: search (text or AI), and a tree of projects › folders › sessions. Projects are ordered
    /// by most recent activity and sessions newest first. Supports multi-select, hide/unhide, delete
    /// (to the Recycle Bin), folders, and stepping through search matches across sessions.
    /// </summary>
    public class SessionTreePane : VisualElement
    {
        static string Icon(string name) => (EditorGUIUtility.isProSkin ? "d_" : "") + name;
        public static Texture IconTex(string name) => EditorGUIUtility.IconContent(Icon(name)).image;

        readonly TextField m_Search;
        readonly Toggle m_AiToggle;
        readonly DropdownField m_Scope;
        readonly Label m_Status;
        readonly TreeView m_Tree;
        readonly Dictionary<string, int> m_Ids = new Dictionary<string, int>();
        readonly Dictionary<int, SessionNode> m_Nodes = new Dictionary<int, SessionNode>();
        readonly List<SessionNode> m_SessionOrder = new List<SessionNode>();
        bool m_ShowHidden;
        bool m_Rebuilding;
        bool m_FirstBuild = true;
        CancellationTokenSource m_AiCts;
        List<SearchHit> m_AiHits;
        string m_AiQuery;

        /// <summary>The search matches in tree order (empty when not searching).</summary>
        public List<SearchHit> Hits { get; private set; } = new List<SearchHit>();
        public int CurrentHit { get; private set; } = -1;
        public string SearchTerm => (m_Search.value ?? "").Trim();
        public bool IsSearching => SearchTerm.Length > 0;
        public bool AiMode => m_AiToggle.value;
        public bool AllProjects => m_Scope.index == 1;

        /// <summary>A single session was selected (null when the selection isn't one session).</summary>
        public event Action<SessionRecord> SessionSelected;
        /// <summary>The current search match changed (null when there is none).</summary>
        public event Action<SearchHit> HitChanged;
        /// <summary>"New Session" pressed: the folder to create it in (empty for the project's top level).</summary>
        public event Action<string> NewSessionRequested;
        /// <summary>The session shown on the right, so find-as-you-type can stay in it when it matches.</summary>
        public Func<SessionRecord> OpenSession;

        public SessionTreePane()
        {
            AddToClassList("ua-tree-pane");

            // Search row.
            var searchRow = new VisualElement();
            searchRow.AddToClassList("ua-search-row");
            m_Search = new TextField { tooltip = "Search sessions (case-insensitive). With AI on, press Enter to search by meaning." };
            m_Search.AddToClassList("ua-search-field");
            m_Search.RegisterValueChangedCallback(_ => OnSearchChanged());
            m_Search.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                {
                    if (AiMode) RunAiSearch();
                    else Step(e.shiftKey ? -1 : 1);
                    e.StopPropagation();
                }
                else if (e.keyCode == KeyCode.Escape) { m_Search.value = ""; e.StopPropagation(); }
            }, TrickleDown.TrickleDown);
            searchRow.Add(m_Search);
            var placeholder = new Label("Search sessions");
            placeholder.AddToClassList("ua-search-placeholder");
            placeholder.pickingMode = PickingMode.Ignore;
            m_Search.Add(placeholder);
            m_Search.RegisterValueChangedCallback(e => placeholder.style.display = string.IsNullOrEmpty(e.newValue) ? DisplayStyle.Flex : DisplayStyle.None);

            m_AiToggle = new Toggle("AI") { tooltip = "AI search: finds sessions by meaning, even with different words or misspellings. Press Enter to search (uses a small amount of AI credit)." };
            m_AiToggle.AddToClassList("ua-ai-toggle");
            m_AiToggle.RegisterValueChangedCallback(_ => { m_AiHits = null; m_AiQuery = null; OnSearchChanged(); });
            searchRow.Add(m_AiToggle);
            Add(searchRow);

            var scopeRow = new VisualElement();
            scopeRow.AddToClassList("ua-scope-row");
            m_Scope = new DropdownField(new List<string> { "This project", "All projects" }, 0) { tooltip = "Where to search" };
            m_Scope.AddToClassList("ua-scope");
            m_Scope.RegisterValueChangedCallback(_ => { m_AiHits = null; OnSearchChanged(); });
            scopeRow.Add(m_Scope);
            m_Status = new Label();
            m_Status.AddToClassList("ua-search-status");
            scopeRow.Add(m_Status);
            Add(scopeRow);

            // Toolbar.
            var bar = new VisualElement();
            bar.AddToClassList("ua-tree-toolbar");
            var newSession = new Button(() => NewSessionRequested?.Invoke(TargetFolderForNew())) { text = "New Session", tooltip = "Start a new session (in the selected folder)" };
            newSession.AddToClassList("ua-primary");
            bar.Add(newSession);
            bar.Add(new Button(NewFolder) { text = "New Folder", tooltip = "Add a folder (inside the selected folder)" });
            var spacer = new VisualElement();
            spacer.AddToClassList("ua-spacer");
            bar.Add(spacer);
            var menu = new Button(ShowMoreMenu) { tooltip = "More" };
            menu.AddToClassList("ua-icon-button");
            menu.Add(new Image { image = IconTex("_Menu") });
            bar.Add(menu);
            Add(bar);

            // Tree.
            m_Tree = new TreeView
            {
                selectionType = SelectionType.Multiple,
                fixedItemHeight = 22,
                makeItem = MakeRow,
                bindItem = BindRow,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
            };
            m_Tree.AddToClassList("ua-tree");
            m_Tree.selectionChanged += _ => OnSelectionChanged();
            m_Tree.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Delete) { DeleteSelected(); e.StopPropagation(); }
                else if (e.keyCode == KeyCode.F2) { RenameSelected(); e.StopPropagation(); }
            });
            Add(m_Tree);

            schedule.Execute(AnimateRunning).Every(300);
        }

        // ---------------- building ----------------

        int IdFor(string key)
        {
            if (!m_Ids.TryGetValue(key, out var id)) { id = m_Ids.Count + 1; m_Ids[key] = id; }
            return id;
        }

        bool IsVisible(SessionRecord s) => m_ShowHidden || !s.hidden;

        bool InScope(string projectId) => !IsSearching || AllProjects || projectId == SessionCatalog.CurrentProjectId;

        bool MatchesSearch(SessionRecord s)
        {
            if (!IsSearching) return true;
            if (AiMode) return m_AiHits != null && m_AiHits.Any(h => h.Session == s);
            return SessionSearch.Matches(s, SearchTerm);
        }

        /// <summary>Rebuilds the tree from the catalog, keeping expansion and selection.</summary>
        public void Rebuild()
        {
            var selected = m_Tree.selectedIds.ToList();
            m_Nodes.Clear();
            m_SessionOrder.Clear();
            var roots = new List<TreeViewItemData<SessionNode>>();
            var current = SessionCatalog.CurrentProjectId;

            foreach (var p in SessionCatalog.Projects())
            {
                if (!InScope(p.id)) continue;
                var sessions = SessionCatalog.Sessions(p.id).Where(IsVisible).Where(MatchesSearch).ToList();
                if (IsSearching && sessions.Count == 0) continue;
                if (sessions.Count == 0 && p.id != current && !SessionCatalog.Sessions(p.id).Any()) continue;

                var folders = p.folders ?? new List<FolderRecord>();
                var known = new HashSet<string>(folders.Select(f => f.id));
                var children = BuildLevel(p, "", folders, known, sessions);
                var label = p.name + (p.id == current ? "  (this project)" : "");
                var node = new SessionNode { Kind = NodeKind.Project, Id = IdFor("p:" + p.id), ProjectId = p.id, Label = label, IsCurrentProject = p.id == current };
                m_Nodes[node.Id] = node;
                roots.Add(new TreeViewItemData<SessionNode>(node.Id, node, children));
            }

            m_Rebuilding = true;
            m_Tree.SetRootItems(roots);
            m_Tree.Rebuild();
            if (m_FirstBuild || IsSearching)
            {
                // Open the current project by default (once it has something in it); open everything that matches while searching.
                foreach (var r in roots)
                {
                    if (!IsSearching && !(m_Nodes[r.id].IsCurrentProject && r.hasChildren)) continue;
                    m_Tree.ExpandItem(r.id, IsSearching);
                    if (!IsSearching) m_FirstBuild = false;
                }
            }
            m_Tree.SetSelectionByIdWithoutNotify(selected.Where(m_Nodes.ContainsKey));
            m_Rebuilding = false;
            CollectOrder(roots);
            RecomputeHits();
        }

        List<TreeViewItemData<SessionNode>> BuildLevel(ProjectRecord p, string parentId, List<FolderRecord> folders, HashSet<string> known, List<SessionRecord> sessions)
        {
            var items = new List<TreeViewItemData<SessionNode>>();
            foreach (var f in folders.Where(f => (f.parentId ?? "") == parentId).OrderBy(f => f.name, StringComparer.OrdinalIgnoreCase))
            {
                var children = BuildLevel(p, f.id, folders, known, sessions);
                if (IsSearching && children.Count == 0) continue;
                var node = new SessionNode { Kind = NodeKind.Folder, Id = IdFor("f:" + p.id + "/" + f.id), ProjectId = p.id, FolderId = f.id, Label = f.name };
                m_Nodes[node.Id] = node;
                items.Add(new TreeViewItemData<SessionNode>(node.Id, node, children));
            }
            // Sessions whose folder no longer exists (e.g. restored from the Recycle Bin) show at the top level.
            var here = sessions.Where(s => parentId.Length == 0 ? !known.Contains(s.folderId ?? "") : s.folderId == parentId)
                               .OrderByDescending(s => s.UpdatedUtc);
            foreach (var s in here)
            {
                var node = new SessionNode
                {
                    Kind = NodeKind.Session, Id = IdFor("s:" + p.id + "/" + s.id), ProjectId = p.id, FolderId = s.folderId ?? "",
                    Session = s, Label = s.DisplayTitle,
                    MatchCount = IsSearching && !AiMode ? SessionSearch.Find(new[] { s }, SearchTerm).Count : 0,
                };
                m_Nodes[node.Id] = node;
                items.Add(new TreeViewItemData<SessionNode>(node.Id, node));
            }
            return items;
        }

        void CollectOrder(IEnumerable<TreeViewItemData<SessionNode>> items)
        {
            foreach (var i in items)
            {
                if (i.data.Kind == NodeKind.Session) m_SessionOrder.Add(i.data);
                if (i.hasChildren) CollectOrder(i.children);
            }
        }

        // ---------------- rows ----------------

        sealed class RowParts
        {
            public Label status;
            public Image icon;
            public Label name;
            public Label meta;
            public SessionNode node;
        }

        VisualElement MakeRow()
        {
            var row = new VisualElement();
            row.AddToClassList("ua-tree-row");
            var parts = new RowParts
            {
                status = new Label(),
                icon = new Image(),
                name = new Label(),
                meta = new Label(),
            };
            parts.status.AddToClassList("ua-tree-status");
            parts.icon.AddToClassList("ua-tree-icon");
            parts.name.AddToClassList("ua-tree-name");
            parts.meta.AddToClassList("ua-tree-meta");
            row.Add(parts.status);
            row.Add(parts.icon);
            row.Add(parts.name);
            row.Add(parts.meta);
            row.userData = parts;
            row.AddManipulator(new ContextualMenuManipulator(evt =>
            {
                var node = (row.userData as RowParts)?.node;
                if (node == null) return;
                if (!m_Tree.selectedIds.Contains(node.Id)) m_Tree.SetSelectionById(node.Id);
                BuildContextMenu(evt.menu);
            }));
            return row;
        }

        void BindRow(VisualElement row, int index)
        {
            var parts = (RowParts)row.userData;
            var node = m_Tree.GetItemDataForIndex<SessionNode>(index);
            parts.node = node;
            row.ClearClassList();
            row.AddToClassList("ua-tree-row");
            parts.name.text = node.Label;
            parts.meta.text = "";
            parts.status.text = "";
            parts.status.tooltip = "";
            row.tooltip = "";

            switch (node.Kind)
            {
                case NodeKind.Project:
                    parts.icon.image = IconTex("UnityLogo");
                    row.AddToClassList("ua-tree-project");
                    if (node.IsCurrentProject) row.AddToClassList("ua-tree-current");
                    row.tooltip = SessionCatalog.Project(node.ProjectId)?.path ?? "";
                    break;
                case NodeKind.Folder:
                    parts.icon.image = IconTex("Folder Icon");
                    row.AddToClassList("ua-tree-folder");
                    break;
                default:
                {
                    var s = node.Session;
                    bool doIt = s.Mode == AssistantMode.DoIt;
                    parts.icon.image = IconTex(doIt ? "editicon.sml" : "scenevis_visible_hover");
                    row.AddToClassList(doIt ? "ua-tree-doit" : "ua-tree-ask");
                    if (s.hidden) row.AddToClassList("ua-tree-hidden");
                    parts.meta.text = node.MatchCount > 0 ? node.MatchCount.ToString() : Ago(s.UpdatedUtc);
                    row.tooltip = s.DisplayTitle + "\n" + (doIt ? "Do it" : "Ask") + " · " + s.UpdatedUtc.ToLocalTime().ToString("g") + (s.hidden ? "\n(hidden)" : "");
                    SetStatus(parts.status, s);
                    break;
                }
            }
        }

        static readonly string[] s_Spinner = { "◐", "◓", "◑", "◒" };
        int m_Frame;

        void SetStatus(Label status, SessionRecord s)
        {
            status.ClearClassList();
            status.AddToClassList("ua-tree-status");
            if (SessionRunner.IsRunning(s.id) || (s.state == SessionSchema.StateRunning && s.projectId != SessionCatalog.CurrentProjectId))
            {
                status.text = s_Spinner[m_Frame % s_Spinner.Length];
                status.tooltip = "Working…";
                status.AddToClassList("ua-status-running");
            }
            else if (s.state == SessionSchema.StateWaiting)
            {
                status.text = "●";
                status.tooltip = "Waiting for you: the last reply asked you something";
                status.AddToClassList("ua-status-waiting");
            }
            else if (s.state == SessionSchema.StateError)
            {
                status.text = "!";
                status.tooltip = "The last answer had a problem";
                status.AddToClassList("ua-status-error");
            }
            else if (s.state == SessionSchema.StateInterrupted)
            {
                status.text = "‖";
                status.tooltip = "Interrupted: send a message to carry on";
                status.AddToClassList("ua-status-interrupted");
            }
        }

        void AnimateRunning()
        {
            if (SessionRunner.RunningCount == 0) return;
            m_Frame++;
            m_Tree.RefreshItems();
        }

        static string Ago(DateTime utc)
        {
            if (utc == DateTime.MinValue) return "";
            var d = DateTime.UtcNow - utc;
            if (d.TotalMinutes < 1) return "now";
            if (d.TotalHours < 1) return (int)d.TotalMinutes + "m";
            if (d.TotalDays < 1) return (int)d.TotalHours + "h";
            if (d.TotalDays < 30) return (int)d.TotalDays + "d";
            return utc.ToLocalTime().ToString("d MMM");
        }

        // ---------------- selection & search ----------------

        List<SessionNode> SelectedNodes() => m_Tree.selectedIds.Where(m_Nodes.ContainsKey).Select(id => m_Nodes[id]).ToList();

        void OnSelectionChanged()
        {
            if (m_Rebuilding) return;
            var nodes = SelectedNodes();
            if (nodes.Count == 1 && nodes[0].Kind == NodeKind.Session)
            {
                var s = nodes[0].Session;
                // Already showing a match in this session: keep the position (selection events also fire after rebuilds).
                if (IsSearching && CurrentHit >= 0 && CurrentHit < Hits.Count && Hits[CurrentHit].Session == s) return;
                SessionSelected?.Invoke(s);
                if (IsSearching) SetCurrentHit(Hits.FindIndex(h => h.Session == s));
            }
        }

        /// <summary>Selects a session row (expanding its parents) without raising SessionSelected.</summary>
        public void Reveal(SessionRecord s, bool notify)
        {
            if (s == null) return;
            var key = "s:" + s.projectId + "/" + s.id;
            if (!m_Ids.TryGetValue(key, out var id) || !m_Nodes.ContainsKey(id)) return;
            var p = "p:" + s.projectId;
            if (m_Ids.TryGetValue(p, out var pid)) m_Tree.ExpandItem(pid);
            foreach (var f in AncestorFolders(s)) if (m_Ids.TryGetValue("f:" + s.projectId + "/" + f, out var fid)) m_Tree.ExpandItem(fid);
            if (notify) m_Tree.SetSelectionById(id);
            else m_Tree.SetSelectionByIdWithoutNotify(new[] { id });
            m_Tree.ScrollToItemById(id);
        }

        IEnumerable<string> AncestorFolders(SessionRecord s)
        {
            var list = new List<string>();
            var f = SessionCatalog.Folder(s.projectId, s.folderId);
            int guard = 0;
            while (f != null && guard++ < 64)
            {
                list.Add(f.id);
                f = SessionCatalog.Folder(s.projectId, f.parentId);
            }
            list.Reverse();
            return list;
        }

        void OnSearchChanged()
        {
            if (AiMode)
            {
                if (IsSearching && m_AiQuery != SearchTerm)
                    m_Status.text = "Press Enter to search with AI";
                else if (!IsSearching) { m_AiHits = null; m_Status.text = ""; }
            }
            Rebuild();
        }

        void RecomputeHits()
        {
            var previous = CurrentHit >= 0 && CurrentHit < Hits.Count ? Hits[CurrentHit] : null;
            if (!IsSearching) Hits = new List<SearchHit>();
            else if (AiMode)
            {
                // Keep AI relevance within a session, but follow tree order between sessions.
                Hits = m_AiHits == null ? new List<SearchHit>() :
                    m_SessionOrder.SelectMany(n => m_AiHits.Where(h => h.Session == n.Session).OrderBy(h => h.ItemIndex)).ToList();
            }
            else Hits = SessionSearch.Find(m_SessionOrder.Select(n => n.Session), SearchTerm);

            if (!AiMode || !IsSearching)
                m_Status.text = IsSearching ? (Hits.Count == 0 ? "No matches" : $"{Hits.Count} match{(Hits.Count == 1 ? "" : "es")} in {Hits.Select(h => h.Session).Distinct().Count()} session(s)") : "";

            int keep = previous == null ? -1 : Hits.FindIndex(h => h.Session == previous.Session && h.ItemIndex == previous.ItemIndex && h.MatchInItem == previous.MatchInItem);
            if (keep < 0 && Hits.Count > 0 && (!AiMode || m_AiHits != null))
            {
                // Find as you type: stay in the open session if it matches, otherwise go to the first match.
                var open = SelectedNodes().FirstOrDefault(n => n.Kind == NodeKind.Session)?.Session ?? OpenSession?.Invoke();
                keep = open != null ? Hits.FindIndex(h => h.Session == open) : -1;
                if (keep < 0) keep = 0;
                CurrentHit = keep;
                Reveal(Hits[keep].Session, notify: false);
                if (Hits[keep].Session != open) SessionSelected?.Invoke(Hits[keep].Session);
            }
            CurrentHit = keep;
            HitChanged?.Invoke(CurrentHit >= 0 ? Hits[CurrentHit] : null);
        }

        void SetCurrentHit(int index)
        {
            CurrentHit = Hits.Count == 0 ? -1 : Mathf.Clamp(index, -1, Hits.Count - 1);
            HitChanged?.Invoke(CurrentHit >= 0 ? Hits[CurrentHit] : null);
        }

        /// <summary>Moves to the next (+1) or previous (-1) match, crossing into the next session when needed.</summary>
        public void Step(int direction)
        {
            if (Hits.Count == 0) return;
            int next = CurrentHit < 0 ? (direction > 0 ? 0 : Hits.Count - 1) : (CurrentHit + direction + Hits.Count) % Hits.Count;
            var hit = Hits[next];
            CurrentHit = next;
            Reveal(hit.Session, notify: false);
            SessionSelected?.Invoke(hit.Session);
            HitChanged?.Invoke(hit);
        }

        async void RunAiSearch()
        {
            if (!IsSearching) return;
            m_AiCts?.Cancel();
            m_AiCts = new CancellationTokenSource();
            var ct = m_AiCts.Token;
            var query = SearchTerm;
            var sessions = SessionCatalog.Projects()
                .Where(p => AllProjects || p.id == SessionCatalog.CurrentProjectId)
                .SelectMany(p => SessionCatalog.Sessions(p.id)).Where(IsVisible)
                .OrderByDescending(s => s.UpdatedUtc).ToList();
            m_Status.text = "Searching with AI…";
            var (hits, error) = await SessionSearch.AiSearchAsync(query, sessions, ct);
            if (ct.IsCancellationRequested || query != SearchTerm || !AiMode) return;
            m_AiHits = hits;
            m_AiQuery = query;
            m_Status.text = error ?? (hits.Count == 0 ? "No matches" : $"{hits.Count} match{(hits.Count == 1 ? "" : "es")} by meaning");
            Rebuild();
            if (Hits.Count > 0) Step(1);
        }

        // ---------------- actions ----------------

        /// <summary>Folder for a new session: the selected folder, or the selected session's folder (in this project).</summary>
        string TargetFolderForNew()
        {
            var node = SelectedNodes().FirstOrDefault();
            if (node == null || node.ProjectId != SessionCatalog.CurrentProjectId) return "";
            return node.Kind == NodeKind.Folder ? node.FolderId : node.Kind == NodeKind.Session ? node.Session.folderId ?? "" : "";
        }

        void NewFolder()
        {
            var node = SelectedNodes().FirstOrDefault();
            var projectId = node?.ProjectId ?? SessionCatalog.CurrentProjectId;
            var parent = node == null ? "" : node.Kind == NodeKind.Folder ? node.FolderId : node.Kind == NodeKind.Session ? node.Session.folderId ?? "" : "";
            NamePrompt.Show("New Folder", "Folder name:", "New folder", name =>
            {
                var f = SessionCatalog.AddFolder(projectId, parent, name);
                Rebuild();
                if (f != null && m_Ids.TryGetValue("f:" + projectId + "/" + f.id, out var id))
                {
                    if (m_Ids.TryGetValue("p:" + projectId, out var pid)) m_Tree.ExpandItem(pid);
                    m_Tree.SetSelectionById(id);
                    m_Tree.ScrollToItemById(id);
                }
            });
        }

        void BuildContextMenu(DropdownMenu menu)
        {
            var nodes = SelectedNodes();
            var sessions = nodes.Where(n => n.Kind == NodeKind.Session).Select(n => n.Session).ToList();
            var folders = nodes.Where(n => n.Kind == NodeKind.Folder).ToList();
            var single = nodes.Count == 1 ? nodes[0] : null;
            bool inCurrent = nodes.Count > 0 && nodes.All(n => n.ProjectId == SessionCatalog.CurrentProjectId);

            menu.AppendAction("New Session Here", _ => NewSessionRequested?.Invoke(TargetFolderForNew()), inCurrent ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
            menu.AppendAction("New Folder Here", _ => NewFolder());
            menu.AppendSeparator();
            menu.AppendAction("Rename…", _ => RenameSelected(), single != null && single.Kind != NodeKind.Project ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);

            if (sessions.Count > 0)
            {
                var pid = sessions[0].projectId;
                if (sessions.All(s => s.projectId == pid))
                {
                    menu.AppendAction("Move To/Top Level", _ => { SessionCatalog.MoveSessions(sessions, ""); Rebuild(); });
                    foreach (var f in SessionCatalog.Folders(pid).OrderBy(f => FolderPath(pid, f)))
                    {
                        var target = f.id;
                        menu.AppendAction("Move To/" + FolderPath(pid, f).Replace("/", "∕"), _ => { SessionCatalog.MoveSessions(sessions, target); Rebuild(); });
                    }
                }
                if (sessions.Any(s => !s.hidden))
                    menu.AppendAction("Hide", _ => { SessionCatalog.SetHidden(sessions, true); Rebuild(); });
                if (sessions.Any(s => s.hidden))
                    menu.AppendAction("Unhide", _ => { SessionCatalog.SetHidden(sessions, false); Rebuild(); });
            }
            if (single != null && single.Kind == NodeKind.Session)
                menu.AppendAction("Show in Explorer", _ => EditorUtility.RevealInFinder(SessionStore.SessionFile(single.ProjectId, single.Session.id)));

            menu.AppendSeparator();
            menu.AppendAction(m_ShowHidden ? "Show Hidden Sessions ✓" : "Show Hidden Sessions", _ => { m_ShowHidden = !m_ShowHidden; Rebuild(); });
            menu.AppendAction("Unhide All Sessions", _ => UnhideAll());
            menu.AppendSeparator();
            menu.AppendAction("Delete…", _ => DeleteSelected(), sessions.Count + folders.Count > 0 ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
        }

        string FolderPath(string projectId, FolderRecord f)
        {
            var parts = new List<string>();
            int guard = 0;
            while (f != null && guard++ < 64) { parts.Insert(0, f.name); f = SessionCatalog.Folder(projectId, f.parentId); }
            return string.Join("/", parts);
        }

        void ShowMoreMenu()
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Show Hidden Sessions"), m_ShowHidden, () => { m_ShowHidden = !m_ShowHidden; Rebuild(); });
            menu.AddItem(new GUIContent("Unhide All Sessions"), false, UnhideAll);
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Refresh"), false, () => { SessionCatalog.Refresh(); Rebuild(); });
            menu.AddItem(new GUIContent("Open Sessions Folder"), false, () => { AssistantPaths.EnsureDir(SessionStore.Root); Process.Start("explorer.exe", "\"" + SessionStore.Root + "\""); });
            menu.AddItem(new GUIContent("Preferences…"), false, () => SettingsService.OpenUserPreferences(AgentPreferencesProvider.Path));
            menu.ShowAsContext();
        }

        void UnhideAll()
        {
            int n = SessionCatalog.UnhideAll(null);
            m_Status.text = n == 0 ? "No hidden sessions" : $"Unhid {n} session{(n == 1 ? "" : "s")}";
            Rebuild();
        }

        void RenameSelected()
        {
            var nodes = SelectedNodes();
            if (nodes.Count != 1) return;
            var node = nodes[0];
            if (node.Kind == NodeKind.Session)
                NamePrompt.Show("Rename Session", "Session name:", node.Session.DisplayTitle, name => { SessionCatalog.Rename(node.Session, name); Rebuild(); });
            else if (node.Kind == NodeKind.Folder)
                NamePrompt.Show("Rename Folder", "Folder name:", node.Label, name => { SessionCatalog.RenameFolder(node.ProjectId, node.FolderId, name); Rebuild(); });
        }

        void DeleteSelected()
        {
            var nodes = SelectedNodes();
            var sessions = nodes.Where(n => n.Kind == NodeKind.Session).Select(n => n.Session).ToList();
            var folders = nodes.Where(n => n.Kind == NodeKind.Folder).Select(n => (n.ProjectId, n.FolderId)).ToList();
            if (sessions.Count + folders.Count == 0) return;

            int inFolders = folders.Sum(f => SessionCatalog.Sessions(f.ProjectId).Count(s => SessionCatalog.FolderAndDescendants(f.ProjectId, f.FolderId).Contains(s.folderId) && !sessions.Contains(s)));
            int total = sessions.Count + inFolders;
            var what = (folders.Count > 0 ? $"{folders.Count} folder{(folders.Count == 1 ? "" : "s")} and " : "") + $"{total} session{(total == 1 ? "" : "s")}";
            if (!EditorUtility.DisplayDialog("Delete sessions",
                    $"Move {what} to the Recycle Bin?\n\nYou can get them back by restoring them from the Recycle Bin.",
                    "Move to Recycle Bin", "Cancel"))
                return;

            foreach (var s in sessions) if (SessionRunner.IsRunning(s.id)) SessionRunner.Stop(s);
            foreach (var (pid, fid) in folders)
                foreach (var s in SessionCatalog.Sessions(pid).Where(x => SessionCatalog.FolderAndDescendants(pid, fid).Contains(x.folderId)).ToList())
                    if (SessionRunner.IsRunning(s.id)) SessionRunner.Stop(s);

            if (!SessionCatalog.Delete(sessions, folders))
                EditorUtility.DisplayDialog("Delete sessions", "Some sessions couldn't be moved to the Recycle Bin. Details are in the log.", "OK");
            m_Tree.ClearSelection();
            SessionSelected?.Invoke(null);
            Rebuild();
        }
    }
}
