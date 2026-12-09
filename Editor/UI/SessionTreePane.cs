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
    /// Left pane: project chooser, search (text or AI), and a tree of folders and sessions (with project
    /// rows when showing all projects). Projects are ordered by most recent activity and sessions newest
    /// first. Supports multi-select, inline rename (F2, or click a selected row), hide/unhide, delete
    /// (to the Recycle Bin), nested folders, and stepping through search matches across sessions.
    /// </summary>
    public class SessionTreePane : VisualElement
    {
        static string Icon(string name) => (EditorGUIUtility.isProSkin ? "d_" : "") + name;
        public static Texture IconTex(string name) => EditorGUIUtility.IconContent(Icon(name)).image;

        const string ProjectFilterKey = "UnityAgent.ProjectFilter";
        const string ExpandedKey = "UnityAgent.TreeExpanded";
        const string AllProjects = "*";

        readonly TextField m_Search;
        readonly Toggle m_AiToggle;
        readonly MenuDropdown m_ProjectChooser;
        readonly Label m_Status;
        readonly ProgressBar m_Budget;
        readonly TreeView m_Tree;
        readonly Dictionary<string, int> m_Ids = new Dictionary<string, int>();
        readonly Dictionary<int, SessionNode> m_Nodes = new Dictionary<int, SessionNode>();
        readonly List<SessionNode> m_SessionOrder = new List<SessionNode>();
        string m_ProjectFilter;
        bool m_ShowHidden;
        bool m_Rebuilding;
        bool m_FirstBuild = true;
        CancellationTokenSource m_AiCts;
        List<SearchHit> m_AiHits;
        string m_AiQuery;
        int m_RenamingId = -1;
        /// <summary>Open projects/folders by stable key ("p:id", "f:project/folder"), kept across rebuilds and reloads.</summary>
        HashSet<string> m_Expanded;
        IVisualElementScheduledItem m_PendingRename;

        /// <summary>The search matches in tree order (empty when not searching).</summary>
        public List<SearchHit> Hits { get; private set; } = new List<SearchHit>();
        public int CurrentHit { get; private set; } = -1;
        public string SearchTerm => (m_Search.value ?? "").Trim();
        public bool IsSearching => SearchTerm.Length > 0;
        public bool AiMode => m_AiToggle.value;
        public bool ShowingAllProjects => m_ProjectFilter == AllProjects;

        /// <summary>A single session was selected.</summary>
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
            m_ProjectFilter = SessionState.GetString(ProjectFilterKey, "");
            if (string.IsNullOrEmpty(m_ProjectFilter)) m_ProjectFilter = SessionCatalog.CurrentProjectId;

            // Project chooser.
            m_ProjectChooser = new MenuDropdown(ProjectEntries);
            m_ProjectChooser.AddToClassList("ua-project-chooser");
            Add(m_ProjectChooser);

            // Search row.
            var searchRow = new VisualElement();
            searchRow.AddToClassList("ua-search-row");
            m_Search = new TextField { tooltip = "Search sessions (case-insensitive). Enter: next match, Shift+Enter: previous. With AI on, press Enter to search by meaning." };
            m_Search.AddToClassList("ua-search-field");
            m_Search.RegisterValueChangedCallback(_ => OnSearchChanged());
            m_Search.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                {
                    if (AiMode && m_AiQuery != SearchTerm) RunAiSearch();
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

            // ✕ at the end of the field clears the search (shown only when there is something to clear).
            var clear = new Button(() => { m_Search.value = ""; m_Search.Focus(); }) { text = "✕", tooltip = "Clear the search (Esc)" };
            clear.AddToClassList("ua-search-clear");
            clear.style.display = DisplayStyle.None;
            m_Search.Add(clear);
            m_Search.RegisterValueChangedCallback(e => clear.style.display = string.IsNullOrEmpty(e.newValue) ? DisplayStyle.None : DisplayStyle.Flex);

            m_AiToggle = new Toggle("AI") { tooltip = "AI search: finds sessions by meaning, even with different words or misspellings. Press Enter to search (uses a small amount of AI credit)." };
            m_AiToggle.AddToClassList("ua-ai-toggle");
            m_AiToggle.RegisterValueChangedCallback(_ => { m_AiHits = null; m_AiQuery = null; OnSearchChanged(); });
            searchRow.Add(m_AiToggle);
            Add(searchRow);

            m_Status = new Label();
            m_Status.AddToClassList("ua-search-status");
            Add(m_Status);

            // Toolbar.
            var bar = new VisualElement();
            bar.AddToClassList("ua-tree-toolbar");
            bar.Add(new Button(NewFolder) { text = "New Folder", tooltip = "Add a folder (inside the selected folder)" });
            var spacer = new VisualElement();
            spacer.AddToClassList("ua-spacer");
            bar.Add(spacer);
            Button more = null;
            more = new Button(() => PopupMenu.Show(more, more.worldBound, MoreEntries())) { tooltip = "More" };
            more.AddToClassList("ua-icon-button");
            more.Add(new Image { image = IconTex("_Menu") });
            bar.Add(more);
            Add(bar);

            // Tree.
            m_Tree = new TreeView
            {
                selectionType = SelectionType.Multiple,
                fixedItemHeight = 22,
                makeItem = MakeRow,
                bindItem = BindRow,
            };
            m_Tree.AddToClassList("ua-tree");
            m_Tree.reorderable = true;
            m_Tree.canStartDrag += CanStartDrag;
            m_Tree.setupDragAndDrop += SetupDrag;
            m_Tree.dragAndDropUpdate += args => DropTarget(args, out _, out _) ? DragVisualMode.Move : IsExternalDrop(args) ? DragVisualMode.Link : DragVisualMode.Rejected;
            m_Tree.handleDrop += HandleDrop;
            m_Tree.selectionChanged += _ => OnSelectionChanged();
            m_Tree.RegisterCallback<KeyDownEvent>(e =>
            {
                if (m_RenamingId >= 0) return;
                if (e.keyCode == KeyCode.Delete) { DeleteSelected(RowRect(SelectedNodes().FirstOrDefault())); e.StopPropagation(); }
                else if (e.keyCode == KeyCode.F2) { BeginRename(SelectedNodes().FirstOrDefault()); e.StopPropagation(); }
            });
            Add(m_Tree);

            // Footer: how much of the monthly AI budget is left (estimate).
            m_Budget = new ProgressBar { lowValue = 0, highValue = 100 };
            m_Budget.AddToClassList("ua-budget");
            Add(m_Budget);
            UpdateBudget();
            schedule.Execute(UpdateBudget).Every(5000);

            UpdateChooser();
            schedule.Execute(AnimateRunning).Every(300);
        }

        // ---------------- project chooser ----------------

        List<MenuEntry> ProjectEntries()
        {
            var entries = new List<MenuEntry>();
            foreach (var p in SessionCatalog.Projects())
            {
                var id = p.id;
                bool current = id == SessionCatalog.CurrentProjectId;
                entries.Add(new MenuEntry
                {
                    Label = p.name,
                    Tooltip = p.path + (current ? "\n(open in this Editor)" : "\nSessions from this project can be read and searched here; open the project to continue them."),
                    Checked = m_ProjectFilter == id,
                    Action = () => SetProjectFilter(id),
                });
            }
            entries.Add(MenuEntry.Line());
            entries.Add(new MenuEntry { Label = "All projects", Tooltip = "Show and search the sessions of every project", Checked = ShowingAllProjects, Action = () => SetProjectFilter(AllProjects) });
            return entries;
        }

        void SetProjectFilter(string id)
        {
            m_ProjectFilter = id;
            SessionState.SetString(ProjectFilterKey, id);
            m_AiHits = null;
            m_AiQuery = null;
            m_FirstBuild = true;
            UpdateChooser();
            Rebuild();
        }

        void UpdateChooser()
        {
            if (ShowingAllProjects)
            {
                m_ProjectChooser.Text = "All projects";
                m_ProjectChooser.tooltip = "Showing the sessions of every project";
            }
            else
            {
                var p = SessionCatalog.Project(m_ProjectFilter) ?? SessionCatalog.CurrentProject;
                m_ProjectFilter = p.id;
                m_ProjectChooser.Text = p.name;
                m_ProjectChooser.tooltip = p.path;
            }
        }

        // ---------------- building ----------------

        int IdFor(string key)
        {
            if (!m_Ids.TryGetValue(key, out var id)) { id = m_Ids.Count + 1; m_Ids[key] = id; }
            return id;
        }

        bool IsVisible(SessionRecord s) => m_ShowHidden || !s.hidden;

        bool InScope(string projectId) => ShowingAllProjects || projectId == m_ProjectFilter;

        bool MatchesSearch(SessionRecord s)
        {
            if (!IsSearching) return true;
            if (AiMode) return m_AiHits != null && m_AiHits.Any(h => h.Session == s);
            return SessionSearch.Matches(s, SearchTerm);
        }

        /// <summary>Rebuilds the tree from the catalog, keeping expansion and selection.</summary>
        public void Rebuild()
        {
            if (m_RenamingId >= 0) return; // don't pull the row out from under the rename field
            var selected = m_Tree.selectedIds.ToList();
            CaptureExpanded();
            m_Nodes.Clear();
            m_SessionOrder.Clear();
            var roots = new List<TreeViewItemData<SessionNode>>();
            var current = SessionCatalog.CurrentProjectId;
            UpdateChooser();

            foreach (var p in SessionCatalog.Projects())
            {
                if (!InScope(p.id)) continue;
                var sessions = SessionCatalog.Sessions(p.id).Where(IsVisible).Where(MatchesSearch).ToList();
                var folders = p.folders ?? new List<FolderRecord>();
                var known = new HashSet<string>(folders.Select(f => f.id));
                var children = BuildLevel(p, "", folders, known, sessions);

                if (!ShowingAllProjects)
                {
                    roots.AddRange(children); // one project: its folders and sessions are the top level
                    continue;
                }
                if (IsSearching && sessions.Count == 0) continue;
                if (sessions.Count == 0 && folders.Count == 0 && p.id != current) continue;
                var node = new SessionNode { Kind = NodeKind.Project, Id = IdFor("p:" + p.id), ProjectId = p.id, Label = p.name, IsCurrentProject = p.id == current };
                m_Nodes[node.Id] = node;
                roots.Add(new TreeViewItemData<SessionNode>(node.Id, node, children));
            }

            m_Rebuilding = true;
            m_Tree.SetRootItems(roots);
            m_Tree.Rebuild();
            if (IsSearching) m_Tree.ExpandAll();
            else if (m_FirstBuild && m_Expanded.Count == 0 && roots.Count > 0)
            {
                foreach (var r in roots)
                    if (r.data.Kind == NodeKind.Project ? r.data.IsCurrentProject : r.data.Kind == NodeKind.Folder)
                        m_Tree.ExpandItem(r.id);
                m_FirstBuild = false;
            }
            else
            {
                // Restore what was open before the rebuild (hide/unhide, renames, new sessions...).
                foreach (var kv in m_Ids)
                    if (m_Expanded.Contains(kv.Key) && m_Nodes.ContainsKey(kv.Value)) m_Tree.ExpandItem(kv.Value);
                m_FirstBuild = false;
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

        /// <summary>Remembers which rows are open (not while searching, which opens everything temporarily).</summary>
        void CaptureExpanded()
        {
            if (m_Expanded == null)
            {
                var saved = SessionState.GetString(ExpandedKey, "");
                m_Expanded = new HashSet<string>(saved.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
            }
            if (IsSearching || m_Nodes.Count == 0) return;
            foreach (var node in m_Nodes.Values)
            {
                if (node.Kind == NodeKind.Session) continue;
                var key = node.Kind == NodeKind.Project ? "p:" + node.ProjectId : "f:" + node.ProjectId + "/" + node.FolderId;
                if (m_Tree.IsExpanded(node.Id)) m_Expanded.Add(key);
                else m_Expanded.Remove(key);
            }
            SessionState.SetString(ExpandedKey, string.Join("|", m_Expanded));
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
            public TextField rename;
            public Label meta;
            public SessionNode node;
            public bool wasSelectedOnDown;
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
                rename = new TextField(),
                meta = new Label(),
            };
            parts.status.AddToClassList("ua-tree-status");
            parts.icon.AddToClassList("ua-tree-icon");
            parts.name.AddToClassList("ua-tree-name");
            parts.rename.AddToClassList("ua-tree-rename");
            parts.rename.style.display = DisplayStyle.None;
            parts.meta.AddToClassList("ua-tree-meta");
            row.Add(parts.icon);
            row.Add(parts.name);
            row.Add(parts.rename);
            row.Add(parts.status);
            row.Add(parts.meta);
            row.userData = parts;

            parts.rename.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { EndRename(parts, commit: true); e.StopPropagation(); }
                else if (e.keyCode == KeyCode.Escape) { EndRename(parts, commit: false); e.StopPropagation(); }
            }, TrickleDown.TrickleDown);
            parts.rename.RegisterCallback<FocusOutEvent>(_ => EndRename(parts, commit: true));

            // Click an already-selected row to rename it (like the Hierarchy window).
            row.RegisterCallback<PointerDownEvent>(e =>
            {
                m_PendingRename?.Pause();
                var ids = m_Tree.selectedIds.ToList();
                parts.wasSelectedOnDown = e.button == 0 && e.clickCount == 1 && ids.Count == 1 && parts.node != null && ids[0] == parts.node.Id;
            });
            row.RegisterCallback<PointerUpEvent>(e =>
            {
                if (!parts.wasSelectedOnDown || e.button != 0 || parts.node == null || parts.node.Kind == NodeKind.Project) return;
                var node = parts.node;
                parts.wasSelectedOnDown = false;
                m_PendingRename = schedule.Execute(() =>
                {
                    var ids = m_Tree.selectedIds.ToList();
                    if (ids.Count == 1 && ids[0] == node.Id) BeginRename(node);
                }).StartingIn(500);
            });

            row.AddManipulator(new ContextualMenuManipulator(evt =>
            {
                var node = (row.userData as RowParts)?.node;
                if (node == null) return;
                if (!m_Tree.selectedIds.Contains(node.Id)) m_Tree.SetSelectionById(node.Id);
                BuildContextMenu(evt.menu, row);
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
            bool renaming = node.Id == m_RenamingId;
            parts.name.style.display = renaming ? DisplayStyle.None : DisplayStyle.Flex;
            parts.rename.style.display = renaming ? DisplayStyle.Flex : DisplayStyle.None;

            switch (node.Kind)
            {
                case NodeKind.Project:
                {
                    var p = SessionCatalog.Project(node.ProjectId);
                    parts.icon.image = IconTex("UnityLogo");
                    parts.icon.tintColor = Color.white;
                    row.AddToClassList("ua-tree-project");
                    if (node.IsCurrentProject) row.AddToClassList("ua-tree-current");
                    row.tooltip = (p?.path ?? "") + (node.IsCurrentProject ? "\n(open in this Editor)" : "");
                    break;
                }
                case NodeKind.Folder:
                    parts.icon.image = IconTex("Folder Icon");
                    parts.icon.tintColor = Color.white;
                    row.AddToClassList("ua-tree-folder");
                    break;
                default:
                {
                    var s = node.Session;
                    bool doIt = s.Mode == AssistantMode.DoIt;
                    parts.icon.image = IconTex(doIt ? "editicon.sml" : "scenevis_visible_hover");
                    // Ask is blue, Do it is orange (the colours of the mode buttons).
                    parts.icon.tintColor = doIt ? new Color(1f, 0.68f, 0.3f) : new Color(0.5f, 0.75f, 1f);
                    row.AddToClassList(doIt ? "ua-tree-doit" : "ua-tree-ask");
                    if (s.hidden) row.AddToClassList("ua-tree-hidden");
                    parts.meta.text = node.MatchCount > 0 ? node.MatchCount.ToString() : Ago(s.UpdatedUtc);
                    row.tooltip = s.DisplayTitle + "\n" + (doIt ? "Do it" : "Ask") + " · " + SessionRunner.EffectiveModel(s) + " · " + s.UpdatedUtc.ToLocalTime().ToString("g") + (s.hidden ? "\n(hidden)" : "");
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
            if (SessionRunner.RunningCount == 0 || m_RenamingId >= 0) return;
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

        VisualElement RowElement(int id)
        {
            VisualElement found = null;
            m_Tree.Query<VisualElement>(className: "ua-tree-row").ForEach(r => { if ((r.userData as RowParts)?.node?.Id == id) found = r; });
            return found;
        }

        Rect RowRect(SessionNode node)
        {
            var row = node != null ? RowElement(node.Id) : null;
            var r = row?.worldBound ?? m_Tree.worldBound;
            return new Rect(r.x + 20, r.yMax, 1, 1);
        }

        // ---------------- inline rename ----------------

        void BeginRename(SessionNode node)
        {
            if (node == null || node.Kind == NodeKind.Project) return;
            m_PendingRename?.Pause();
            m_RenamingId = node.Id;
            m_Tree.ScrollToItemById(node.Id);
            m_Tree.RefreshItems();
            schedule.Execute(() =>
            {
                var row = RowElement(node.Id);
                if (row == null) { m_RenamingId = -1; return; }
                var parts = (RowParts)row.userData;
                parts.name.style.display = DisplayStyle.None;
                parts.rename.style.display = DisplayStyle.Flex;
                parts.rename.SetValueWithoutNotify(node.Kind == NodeKind.Session ? node.Session.DisplayTitle : node.Label);
                parts.rename.Focus();
                parts.rename.textSelection.SelectAll();
            });
        }

        void EndRename(RowParts parts, bool commit)
        {
            if (m_RenamingId < 0 || parts.node == null || parts.node.Id != m_RenamingId) return;
            var node = parts.node;
            m_RenamingId = -1;
            parts.rename.style.display = DisplayStyle.None;
            parts.name.style.display = DisplayStyle.Flex;
            var name = (parts.rename.value ?? "").Trim();
            if (commit && name.Length > 0)
            {
                if (node.Kind == NodeKind.Session) SessionCatalog.Rename(node.Session, name);
                else if (node.Kind == NodeKind.Folder) SessionCatalog.RenameFolder(node.ProjectId, node.FolderId, name);
            }
            Rebuild();
            m_Tree.Focus();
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

        /// <summary>Selects a session row (expanding its parents).</summary>
        public void Reveal(SessionRecord s, bool notify)
        {
            if (s == null) return;
            if (!InScope(s.projectId)) SetProjectFilter(s.projectId);
            var key = "s:" + s.projectId + "/" + s.id;
            if (!m_Ids.TryGetValue(key, out var id) || !m_Nodes.ContainsKey(id)) return;
            if (m_Ids.TryGetValue("p:" + s.projectId, out var pid) && m_Nodes.ContainsKey(pid)) m_Tree.ExpandItem(pid);
            foreach (var f in AncestorFolders(s)) if (m_Ids.TryGetValue("f:" + s.projectId + "/" + f, out var fid) && m_Nodes.ContainsKey(fid)) m_Tree.ExpandItem(fid);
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
                if (IsSearching && m_AiQuery != SearchTerm) m_Status.text = "Press Enter to search with AI";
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
            m_Status.style.display = string.IsNullOrEmpty(m_Status.text) ? DisplayStyle.None : DisplayStyle.Flex;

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
            var sessions = SessionCatalog.Projects().Where(p => InScope(p.id))
                .SelectMany(p => SessionCatalog.Sessions(p.id)).Where(IsVisible)
                .OrderByDescending(s => s.UpdatedUtc).ToList();
            m_Status.text = "Searching with AI…";
            m_Status.style.display = DisplayStyle.Flex;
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

        /// <summary>Clears the search box (the ✕ on the find bar).</summary>
        public void ClearSearch() => m_Search.value = "";

        /// <summary>Starts a new session in the selected folder (the + button beside the session title).</summary>
        public void RequestNewSession()
        {
            if (!ShowingAllProjects && m_ProjectFilter != SessionCatalog.CurrentProjectId) SetProjectFilter(SessionCatalog.CurrentProjectId);
            NewSessionRequested?.Invoke(TargetFolderForNew());
        }

        /// <summary>Adds "New folder" in the selected place and starts renaming it, like the Project window.</summary>
        void NewFolder()
        {
            var node = SelectedNodes().FirstOrDefault();
            var projectId = node?.ProjectId ?? (ShowingAllProjects ? SessionCatalog.CurrentProjectId : m_ProjectFilter);
            var parent = node == null ? "" : node.Kind == NodeKind.Folder ? node.FolderId : node.Kind == NodeKind.Session ? node.Session.folderId ?? "" : "";
            var f = SessionCatalog.AddFolder(projectId, parent, "New folder");
            if (f == null) return;
            Rebuild();
            if (m_Ids.TryGetValue("p:" + projectId, out var pid) && m_Nodes.ContainsKey(pid)) m_Tree.ExpandItem(pid);
            if (!string.IsNullOrEmpty(parent) && m_Ids.TryGetValue("f:" + projectId + "/" + parent, out var parentId)) m_Tree.ExpandItem(parentId);
            if (m_Ids.TryGetValue("f:" + projectId + "/" + f.id, out var id) && m_Nodes.TryGetValue(id, out var created))
            {
                m_Tree.SetSelectionByIdWithoutNotify(new[] { id });
                BeginRename(created);
            }
        }

        void BuildContextMenu(DropdownMenu menu, VisualElement row)
        {
            var nodes = SelectedNodes();
            var sessions = nodes.Where(n => n.Kind == NodeKind.Session).Select(n => n.Session).ToList();
            var folders = nodes.Where(n => n.Kind == NodeKind.Folder).ToList();
            var single = nodes.Count == 1 ? nodes[0] : null;
            bool inCurrent = nodes.Count > 0 && nodes.All(n => n.ProjectId == SessionCatalog.CurrentProjectId);
            var at = new Rect(row.worldBound.x + 20, row.worldBound.yMax, 1, 1);

            menu.AppendAction("New Session Here", _ => NewSessionRequested?.Invoke(TargetFolderForNew()), inCurrent ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
            menu.AppendAction("New Folder Here", _ => NewFolder());
            menu.AppendSeparator();
            menu.AppendAction("Rename",_ => BeginRename(single), single != null && single.Kind != NodeKind.Project ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);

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
            if (sessions.Count > 0)
                menu.AppendAction(sessions.Count == 1 ? "Copy Session" : "Copy Sessions", _ =>
                    EditorGUIUtility.systemCopyBuffer = string.Join(Environment.NewLine + "---" + Environment.NewLine + Environment.NewLine, sessions.Select(SessionExport.Session)));
            if (single != null && single.Kind == NodeKind.Session)
                menu.AppendAction("Show in Explorer", _ => EditorUtility.RevealInFinder(SessionStore.SessionFile(single.ProjectId, single.Session.id)));

            menu.AppendSeparator();
            menu.AppendAction("Show Hidden Sessions", _ => { m_ShowHidden = !m_ShowHidden; Rebuild(); }, m_ShowHidden ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
            menu.AppendAction("Unhide All Sessions", _ => UnhideAll());
            menu.AppendSeparator();
            menu.AppendAction("Delete…",_ => DeleteSelected(at), sessions.Count + folders.Count > 0 ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
        }

        // ---------------- moving sessions by drag and drop ----------------

        const string DragKey = "UnityAgent.Sessions";

        bool CanStartDrag(CanStartDragArgs args)
        {
            if (m_RenamingId >= 0) return false;
            var nodes = args.selectedIds.Where(m_Nodes.ContainsKey).Select(id => m_Nodes[id]).ToList();
            return nodes.Count > 0 && nodes.All(n => n.Kind == NodeKind.Session) && nodes.Select(n => n.ProjectId).Distinct().Count() == 1;
        }

        StartDragArgs SetupDrag(SetupDragAndDropArgs args)
        {
            var sessions = args.selectedIds.Where(m_Nodes.ContainsKey).Select(id => m_Nodes[id].Session).Where(s => s != null).ToList();
            var start = new StartDragArgs(sessions.Count == 1 ? sessions[0].DisplayTitle : sessions.Count + " sessions", DragVisualMode.Move);
            start.SetGenericData(DragKey, sessions);
            return start;
        }

        static bool IsExternalDrop(HandleDragAndDropArgs args) =>
            args.dragAndDropData.GetGenericData(DragKey) == null && DragAndDrop.objectReferences.Length > 0;

        /// <summary>Where dropped sessions would go: a folder (or the top level) in the same project only.</summary>
        bool DropTarget(HandleDragAndDropArgs args, out List<SessionRecord> sessions, out string folderId)
        {
            folderId = "";
            sessions = args.dragAndDropData.GetGenericData(DragKey) as List<SessionRecord>;
            if (sessions == null || sessions.Count == 0) return false;
            var projectId = sessions[0].projectId;
            if (args.parentId < 0 || !m_Nodes.TryGetValue(args.parentId, out var parent))
            {
                // Top level: only meaningful when one project is shown.
                if (ShowingAllProjects || m_ProjectFilter != projectId) return false;
                return true;
            }
            if (parent.ProjectId != projectId) return false; // never move between projects
            switch (parent.Kind)
            {
                case NodeKind.Project: folderId = ""; return true;
                case NodeKind.Folder: folderId = parent.FolderId; return true;
                default: folderId = parent.Session?.folderId ?? ""; return true;
            }
        }

        /// <summary>Objects dragged onto the tree from Unity (not sessions): handed to the window as context items.</summary>
        public event Action<UnityEngine.Object[]> ObjectsDropped;

        DragVisualMode HandleDrop(HandleDragAndDropArgs args)
        {
            if (DropTarget(args, out var sessions, out var folderId))
            {
                SessionCatalog.MoveSessions(sessions, folderId);
                if (!string.IsNullOrEmpty(folderId))
                {
                    m_Expanded?.Add("f:" + sessions[0].projectId + "/" + folderId);
                    foreach (var f in AncestorFolders(sessions[0])) m_Expanded?.Add("f:" + sessions[0].projectId + "/" + f);
                }
                Rebuild();
                if (sessions.Count == 1) Reveal(sessions[0], notify: false);
                return DragVisualMode.Move;
            }
            if (IsExternalDrop(args))
            {
                ObjectsDropped?.Invoke(DragAndDrop.objectReferences);
                return DragVisualMode.Link;
            }
            return DragVisualMode.Rejected;
        }

        // ---------------- budget ----------------

        void UpdateBudget()
        {
            var b = BudgetEstimate.Compute();
            if (!b.HasBudget)
            {
                m_Budget.value = 0;
                m_Budget.title = "AI budget: not set";
                m_Budget.tooltip = "The project owner can set the monthly AI budget and its renewal day in Project Settings > " + AssistantPaths.DisplayName + " to see how much is left here.";
                m_Budget.AddToClassList("ua-budget-unset");
                return;
            }
            m_Budget.RemoveFromClassList("ua-budget-unset");
            float left = Mathf.Clamp01(1f - (float)(b.Spent / b.Budget));
            m_Budget.value = left * 100f;
            m_Budget.title = "AI budget: " + Mathf.RoundToInt(left * 100f) + "% left";
            m_Budget.EnableInClassList("ua-budget-low", left < 0.15f);
            var money = AgentUserSettings.Instance.showCost ? $" (${b.Spent:0.00} of ${b.Budget:0.00})" : "";
            m_Budget.tooltip = $"About {Mathf.RoundToInt((1 - left) * 100)}% of this month's AI budget used{money}.\n" +
                               $"Renews on {b.Renews.ToLocalTime():d MMMM yyyy}.\n" +
                               "Estimated from answers recorded on this computer since " + b.PeriodStart.ToLocalTime().ToString("d MMMM") + "; other people's use isn't included.";
        }

        string FolderPath(string projectId, FolderRecord f)
        {
            var parts = new List<string>();
            int guard = 0;
            while (f != null && guard++ < 64) { parts.Insert(0, f.name); f = SessionCatalog.Folder(projectId, f.parentId); }
            return string.Join("/", parts);
        }

        List<MenuEntry> MoreEntries() => new List<MenuEntry>
        {
            new MenuEntry { Label = "Show Hidden Sessions", Checked = m_ShowHidden, Tooltip = "Show hidden sessions (greyed) so you can unhide them", Action = () => { m_ShowHidden = !m_ShowHidden; Rebuild(); } },
            new MenuEntry { Label = "Unhide All Sessions", Tooltip = "Bring back every hidden session", Action = UnhideAll },
            MenuEntry.Line(),
            new MenuEntry { Label = "Refresh", Tooltip = "Re-read sessions written by other Unity projects or tools", Action = () => { SessionCatalog.Refresh(); Rebuild(); } },
            new MenuEntry { Label = "Open Sessions Folder", Tooltip = SessionStore.Root, Action = () => { AssistantPaths.EnsureDir(SessionStore.Root); Process.Start("explorer.exe", "\"" + SessionStore.Root + "\""); } },
            new MenuEntry { Label = "Preferences…", Tooltip = "Default model and effort, colours, figures", Action = () => SettingsService.OpenUserPreferences(AgentPreferencesProvider.Path) },
        };

        void UnhideAll()
        {
            int n = SessionCatalog.UnhideAll(null);
            m_Status.text = n == 0 ? "No hidden sessions" : $"Unhid {n} session{(n == 1 ? "" : "s")}";
            m_Status.style.display = DisplayStyle.Flex;
            Rebuild();
        }

        /// <summary>Asks for confirmation with a small menu at <paramref name="at"/>, then moves the selection to the Recycle Bin.</summary>
        void DeleteSelected(Rect at)
        {
            var nodes = SelectedNodes();
            var sessions = nodes.Where(n => n.Kind == NodeKind.Session).Select(n => n.Session).ToList();
            var folders = nodes.Where(n => n.Kind == NodeKind.Folder).Select(n => (n.ProjectId, n.FolderId)).ToList();
            if (sessions.Count + folders.Count == 0) return;

            int inFolders = folders.Sum(f => SessionCatalog.Sessions(f.ProjectId).Count(s => SessionCatalog.FolderAndDescendants(f.ProjectId, f.FolderId).Contains(s.folderId) && !sessions.Contains(s)));
            int total = sessions.Count + inFolders;
            var what = (folders.Count > 0 ? $"{folders.Count} folder{(folders.Count == 1 ? "" : "s")} and " : "") + $"{total} session{(total == 1 ? "" : "s")}";

            PopupMenu.Confirm(m_Tree, at.position, $"Move {what} to the Recycle Bin? (You can restore them from there.)", "Move to Recycle Bin", () =>
            {
                foreach (var s in sessions) if (SessionRunner.IsRunning(s.id)) SessionRunner.Stop(s);
                foreach (var (pid, fid) in folders)
                    foreach (var s in SessionCatalog.Sessions(pid).Where(x => SessionCatalog.FolderAndDescendants(pid, fid).Contains(x.folderId)).ToList())
                        if (SessionRunner.IsRunning(s.id)) SessionRunner.Stop(s);

                if (!SessionCatalog.Delete(sessions, folders))
                {
                    m_Status.text = "Some sessions couldn't be moved to the Recycle Bin (details in the log).";
                    m_Status.style.display = DisplayStyle.Flex;
                }
                m_Tree.ClearSelection();
                Rebuild();
            });
        }
    }
}
