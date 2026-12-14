using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using UnityEngine.UIElements.Experimental;

namespace UnityAgent
{
    /// <summary>
    /// Renders Markdown (headings, lists, tables, code, quotes, links) with clickable links to
    /// assets, scene objects and components, and Do it action buttons. Hovering a link highlights
    /// the thing it points at; clicking selects it.
    /// </summary>
    public class MarkdownView : VisualElement
    {
        public const int MaxChips = 10;

        readonly List<MdLink> m_Links = new List<MdLink>();
        readonly Action<MdLink, Vector2> m_OnDoIt;
        Vector2 m_LastPointer;
        readonly Markdown.Style m_Style;
        readonly string m_Highlight;
        readonly int m_CurrentMatch;
        int m_MatchCounter;

        /// <summary>Number of search matches rendered (for stepping through them).</summary>
        public int MatchCount => m_MatchCounter;

        /// <param name="onDoIt">Called with the click position (world space) when a Do it action is pressed (null hides Do it buttons).</param>
        /// <param name="highlight">Search term to mark, or null.</param>
        /// <param name="currentMatch">Index of the match to mark strongly, or -1.</param>
        public MarkdownView(string markdown, Action<MdLink, Vector2> onDoIt, string highlight = null, int currentMatch = -1)
        {
            m_OnDoIt = onDoIt;
            m_Highlight = string.IsNullOrEmpty(highlight) ? null : highlight;
            m_CurrentMatch = currentMatch;
            m_Style = new Markdown.Style();
            if (!EditorGUIUtility.isProSkin)
            {
                m_Style.LinkColor = "#0B5CAD";
                m_Style.DoItColor = "#B05A00";
                m_Style.CodeColor = "#8A4B00";
            }
            AddToClassList("ua-markdown");
            // Names of objects in the open scenes become links even when the reply didn't link them.
            markdown = Markdown.LinkKnownNames(markdown, SceneObjectIndex.UniqueNames);
            foreach (var block in Markdown.Parse(markdown)) Add(Build(block));
            AddButtons();
        }

        VisualElement Build(MdBlock b)
        {
            switch (b.Kind)
            {
                case MdBlockKind.Heading:
                {
                    var l = Text(b.Text, "ua-md-heading");
                    l.AddToClassList("ua-md-h" + Mathf.Clamp(b.Level, 1, 3));
                    return l;
                }
                case MdBlockKind.ListItem:
                {
                    var row = new VisualElement();
                    row.AddToClassList("ua-md-list-item");
                    row.style.marginLeft = Mathf.Min(b.Level, 6) * 14;
                    var marker = new Label(b.Marker);
                    marker.AddToClassList("ua-md-list-marker");
                    row.Add(marker);
                    var text = Text(b.Text, "ua-md-list-text");
                    row.Add(text);
                    return row;
                }
                case MdBlockKind.Code:
                {
                    // Code is shown as-is; only search matches are marked.
                    var code = new Label(Markdown.EscapeAndMark(b.Text, m_Style, m_Highlight, ref m_MatchCounter, m_CurrentMatch)) { enableRichText = true };
                    code.AddToClassList("ua-md-code");
                    code.selection.isSelectable = true;
                    return code;
                }
                case MdBlockKind.Quote:
                    return Text(b.Text, "ua-md-quote");
                case MdBlockKind.Rule:
                {
                    var hr = new VisualElement();
                    hr.AddToClassList("ua-md-rule");
                    return hr;
                }
                case MdBlockKind.Table:
                    return BuildTable(b);
                default:
                    return Text(b.Text, "ua-md-paragraph");
            }
        }

        VisualElement BuildTable(MdBlock b)
        {
            var table = new VisualElement();
            table.AddToClassList("ua-md-table");
            int cols = b.Rows[0].Count;
            // Column weights from content length, so narrow columns stay narrow.
            var weights = new float[cols];
            for (int c = 0; c < cols; c++)
                weights[c] = Mathf.Clamp(b.Rows.Max(r => Markdown.PlainText(r[c]).Trim().Length), 4, 40);
            for (int r = 0; r < b.Rows.Count; r++)
            {
                var row = new VisualElement();
                row.AddToClassList("ua-md-tr");
                if (r == 0) row.AddToClassList("ua-md-th");
                else if (r % 2 == 0) row.AddToClassList("ua-md-tr-alt");
                for (int c = 0; c < cols; c++)
                {
                    var cell = Text(b.Rows[r][c], "ua-md-td");
                    cell.style.flexGrow = weights[c];
                    cell.style.flexBasis = 0;
                    row.Add(cell);
                }
                table.Add(row);
            }
            return table;
        }

        Label Text(string inline, string cls)
        {
            var rich = Markdown.ToRichText(inline, m_Links, m_Style, m_Highlight, ref m_MatchCounter, m_CurrentMatch);
            var label = new Label(rich) { enableRichText = true };
            label.AddToClassList(cls);
            label.selection.isSelectable = true; // select and Ctrl+C any part of a reply
            label.RegisterCallback<PointerDownEvent>(e => m_LastPointer = e.position, TrickleDown.TrickleDown);
            label.RegisterCallback<PointerUpLinkTagEvent>(e => Click(e.linkID));
            // Pointer (hand) cursor over links; the rest of the text keeps the text-selection cursor.
            label.RegisterCallback<PointerOverLinkTagEvent>(e => { label.AddToClassList("ua-link-cursor"); Hover(e.linkID); });
            label.RegisterCallback<PointerOutLinkTagEvent>(_ => { label.RemoveFromClassList("ua-link-cursor"); EditorLinks.Unhover(); });
            label.RegisterCallback<PointerLeaveEvent>(_ => label.RemoveFromClassList("ua-link-cursor"));
            return label;
        }

        MdLink LinkFor(string id) => int.TryParse(id, out var i) && i >= 0 && i < m_Links.Count ? m_Links[i] : null;

        void Click(string id)
        {
            var link = LinkFor(id);
            if (link == null) return;
            if (link.Kind == LinkKind.DoIt) m_OnDoIt?.Invoke(link, m_LastPointer);
            else EditorLinks.Open(link);
        }

        void Hover(string id)
        {
            var link = LinkFor(id);
            if (link != null && link.Kind != LinkKind.DoIt) EditorLinks.Hover(link);
        }

        /// <summary>Buttons for everything the reply links to, and its Do it actions.</summary>
        void AddButtons()
        {
            var refs = m_Links.Where(l => l.Kind == LinkKind.Asset || l.Kind == LinkKind.GameObject || l.Kind == LinkKind.Component).Take(MaxChips).ToList();
            if (refs.Count > 0)
            {
                var row = new VisualElement();
                row.AddToClassList("ua-chips");
                foreach (var link in refs) row.Add(MakeChip(link));
                Add(row);
            }
            var actions = m_Links.Where(l => l.Kind == LinkKind.DoIt).ToList();
            if (actions.Count > 0 && m_OnDoIt != null)
            {
                var row = new VisualElement();
                row.AddToClassList("ua-doit-actions");
                foreach (var link in actions)
                {
                    var l = link;
                    Button b = null;
                    var text = "⚡ Do it: " + l.Label;
                    b = new Button(() => m_OnDoIt(l, new Vector2(b.worldBound.x, b.worldBound.yMax))) { text = text, tooltip = text + "\n\nLets the assistant change your project:\n" + l.Target };
                    b.AddToClassList("ua-doit-button");
                    row.Add(b);
                }
                Add(row);
            }
        }

        /// <summary>
        /// One button for several items (e.g. a multi-object selection): "Door_03 +2". Hover highlights them all.
        /// Clicking selects them all, or calls <paramref name="onClick"/> instead (e.g. to remove them from the prompt).
        /// </summary>
        public static Button MakeGroupChip(IList<MdLink> links, string text, string tooltip, Action onClick = null, bool removable = false)
        {
            var b = new Button(() => { if (onClick != null) onClick(); else EditorLinks.OpenAll(links); }) { tooltip = tooltip };
            b.AddToClassList("ua-chip");
            if (removable) b.AddToClassList("ua-chip-removable");
            var icon = links.Count > 0 ? EditorLinks.IconFor(links[0]) : null;
            if (icon != null)
            {
                var img = new Image { image = icon };
                img.AddToClassList("ua-chip-icon");
                b.Add(img);
            }
            var label = new Label(text);
            label.AddToClassList("ua-chip-text");
            b.Add(label);
            if (removable)
            {
                var x = new Label("✕");
                x.AddToClassList("ua-chip-x");
                b.Add(x);
            }
            b.RegisterCallback<PointerEnterEvent>(_ => EditorLinks.HoverAll(links));
            b.RegisterCallback<PointerLeaveEvent>(_ => EditorLinks.Unhover());
            return b;
        }

        public static Button MakeChip(MdLink link)
        {
            var b = new Button(() => EditorLinks.Open(link)) { tooltip = EditorLinks.Describe(link) };
            b.AddToClassList("ua-chip");
            b.AddToClassList("ua-chip-" + link.Kind.ToString().ToLowerInvariant());
            var icon = EditorLinks.IconFor(link);
            if (icon != null)
            {
                var img = new Image { image = icon };
                img.AddToClassList("ua-chip-icon");
                b.Add(img);
            }
            var label = new Label(EditorLinks.ShortName(link));
            label.AddToClassList("ua-chip-text");
            b.Add(label);
            b.RegisterCallback<PointerEnterEvent>(_ => EditorLinks.Hover(link));
            b.RegisterCallback<PointerLeaveEvent>(_ => EditorLinks.Unhover());
            return b;
        }
    }

    /// <summary>
    /// Names of the GameObjects in the open scenes (and the prefab being edited) that occur exactly once, mapped to
    /// their hierarchy paths, so replies can link them. Rebuilt lazily when the hierarchy changes.
    /// </summary>
    [InitializeOnLoad]
    public static class SceneObjectIndex
    {
        const int MaxObjects = 50000;
        static Dictionary<string, string> s_Unique;

        static SceneObjectIndex()
        {
            EditorApplication.hierarchyChanged += () => s_Unique = null;
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += (_, __) => s_Unique = null;
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosed += _ => s_Unique = null;
        }

        public static IReadOnlyDictionary<string, string> UniqueNames
        {
            get
            {
                if (s_Unique == null) s_Unique = Build();
                return s_Unique;
            }
        }

        static Dictionary<string, string> Build()
        {
            var paths = new Dictionary<string, string>(StringComparer.Ordinal);
            var duplicates = new HashSet<string>(StringComparer.Ordinal);
            int count = 0;
            void Add(GameObject root)
            {
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (++count > MaxObjects) return;
                    var name = t.name;
                    if (name.Length < 3 || duplicates.Contains(name)) continue;
                    if (paths.ContainsKey(name)) { paths.Remove(name); duplicates.Add(name); continue; }
                    paths[name] = SelectionContext.HierarchyPath(t);
                }
            }
            try
            {
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    var scene = SceneManager.GetSceneAt(i);
                    if (!scene.isLoaded) continue;
                    foreach (var root in scene.GetRootGameObjects()) Add(root);
                }
                var stage = UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage();
                if (stage != null) Add(stage.prefabContentsRoot);
            }
            catch (Exception ex) { AssistantLog.Warn("Couldn't index scene objects: " + ex.Message); }
            return paths;
        }
    }

    /// <summary>Finds, highlights and selects the assets and scene objects that replies link to.</summary>
    [InitializeOnLoad]
    public static class EditorLinks
    {
        static readonly List<GameObject> s_Hovered = new List<GameObject>();

        static EditorLinks()
        {
            SceneView.duringSceneGui += DrawHover;
        }

        public static string ShortName(MdLink link)
        {
            var name = link.Target.TrimEnd('/');
            int slash = name.LastIndexOf('/');
            if (slash >= 0) name = name.Substring(slash + 1);
            if (link.Kind == LinkKind.Component && !string.IsNullOrEmpty(link.Component)) name += " › " + link.Component;
            return name;
        }

        public static string Describe(MdLink link)
        {
            switch (link.Kind)
            {
                case LinkKind.Asset: return "Asset: " + link.Target;
                case LinkKind.GameObject: return "Object: " + link.Target;
                case LinkKind.Component: return link.Component + " on " + link.Target;
                case LinkKind.Web: return link.Target;
                default: return link.Label;
            }
        }

        public static UnityEngine.Object Resolve(MdLink link)
        {
            switch (link.Kind)
            {
                case LinkKind.Asset:
                    return AssetDatabase.LoadMainAssetAtPath(link.Target.TrimEnd('/'));
                case LinkKind.GameObject:
                    return FindGameObject(link.Target);
                case LinkKind.Component:
                {
                    var go = FindGameObject(link.Target);
                    if (go == null) return null;
                    if (!string.IsNullOrEmpty(link.Component))
                        foreach (var c in go.GetComponents<Component>())
                            if (c != null && c.GetType().Name == link.Component) return c;
                    return go;
                }
            }
            return null;
        }

        /// <summary>
        /// The icon Unity shows for the item: the Project window icon for assets, the Hierarchy icon for scene
        /// objects (prefab instances get the prefab icon), the component's icon for components.
        /// </summary>
        public static Texture IconFor(MdLink link)
        {
            try
            {
                switch (link.Kind)
                {
                    case LinkKind.Asset:
                        return AssetDatabase.GetCachedIcon(link.Target.TrimEnd('/'));
                    case LinkKind.GameObject:
                    {
                        var go = FindGameObject(link.Target);
                        return go != null ? HierarchyIcon(go) : EditorGUIUtility.IconContent("GameObject Icon").image;
                    }
                    case LinkKind.Component:
                    {
                        var obj = Resolve(link);
                        if (obj is Component c) return EditorGUIUtility.ObjectContent(c, c.GetType()).image;
                        return obj != null ? EditorGUIUtility.ObjectContent(obj, obj.GetType()).image : null;
                    }
                }
            }
            catch (Exception) { /* icons are decoration only */ }
            return null;
        }

        static PropertyInfo s_ShowComponentIcons;

        /// <summary>
        /// The icon the Hierarchy window shows for a scene object: a custom icon if one is set, the prefab icon for
        /// a prefab instance root, otherwise (as Unity 6.3+'s Hierarchy does) the icon of its first component after
        /// Transform, or the Transform icon when it has no other components.
        /// </summary>
        public static Texture HierarchyIcon(GameObject go)
        {
            var custom = EditorGUIUtility.GetIconForObject(go);
            if (custom != null) return custom;
            if (PrefabUtility.IsAnyPrefabInstanceRoot(go)) return PrefabUtility.GetIconForGameObject(go);
            if (ShowComponentIcons())
            {
                var main = go.GetComponents<Component>().FirstOrDefault(c => c != null && !(c is Transform)) ?? go.transform;
                var icon = EditorGUIUtility.ObjectContent(main, main.GetType()).image;
                if (icon != null) return icon;
            }
            return EditorGUIUtility.ObjectContent(go, typeof(GameObject)).image;
        }

        /// <summary>The Hierarchy's "component icons" option (internal; assumed on when it can't be read).</summary>
        static bool ShowComponentIcons()
        {
            try
            {
                if (s_ShowComponentIcons == null)
                {
                    var t = Type.GetType("Unity.Hierarchy.Editor.GameObjectIconUtility, UnityEditor.HierarchyModule");
                    s_ShowComponentIcons = t?.GetProperty("ShouldShowComponentIcons", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                }
                return s_ShowComponentIcons == null || (bool)s_ShowComponentIcons.GetValue(null);
            }
            catch (Exception) { return true; }
        }

        /// <summary>Selects (and pings) the target. Web links open in the browser.</summary>
        public static bool Open(MdLink link)
        {
            KeepNavigation();
            s_StripPingUntil = 0;
            s_StripPingUntil = 0; // a click's ping should show normally
            if (link.Kind == LinkKind.Web) { Application.OpenURL(link.Target); return true; }
            var obj = Resolve(link);
            if (obj == null)
            {
                AssistantLog.Info("Link target not found: " + Describe(link));
                return false;
            }
            var go = obj as GameObject ?? (obj as Component)?.gameObject;
            if (go != null && !EditorUtility.IsPersistent(go)) Selection.activeGameObject = go;
            else Selection.activeObject = obj;
            EditorGUIUtility.PingObject(go != null ? (UnityEngine.Object)go : obj);
            return true;
        }

        /// <summary>Highlights without selecting: pings it in the Hierarchy/Project window and outlines it in the Scene view.</summary>
        public static void Hover(MdLink link) => HoverAll(new[] { link });

        /// <summary>Highlights several items: pings the first, outlines every scene object.</summary>
        public static void HoverAll(IEnumerable<MdLink> links)
        {
            s_Hovered.Clear();
            s_StripPingUntil = 0; // stop clearing the previous highlight so this one shows
            SaveProjectState();
            bool pinged = false;
            foreach (var link in links)
            {
                var obj = Resolve(link);
                if (obj == null) continue;
                var go = obj as GameObject ?? (obj as Component)?.gameObject;
                if (!pinged) { EditorGUIUtility.PingObject(go != null ? (UnityEngine.Object)go : obj); pinged = true; }
                if (go != null && !EditorUtility.IsPersistent(go)) s_Hovered.Add(go);
            }
            SceneView.RepaintAll();
        }

        /// <summary>Selects every item that can be found.</summary>
        public static void OpenAll(IList<MdLink> links)
        {
            KeepNavigation();
            if (links.Count == 1) { Open(links[0]); return; }
            var objects = new List<UnityEngine.Object>();
            foreach (var link in links)
            {
                var obj = Resolve(link);
                if (obj == null) continue;
                var go = obj as GameObject ?? (obj as Component)?.gameObject;
                objects.Add(go != null ? go : obj);
            }
            if (objects.Count == 0) return;
            Selection.objects = objects.ToArray();
            EditorGUIUtility.PingObject(objects[0]);
        }

        public static void Unhover()
        {
            RestoreProjectState();
            EndPings();
            if (s_Hovered.Count == 0) return;
            s_Hovered.Clear();
            SceneView.RepaintAll();
        }

        // Pinging an asset makes the Project window jump to its folder. Hovering is only a highlight, so the folder
        // each Project window was showing (and the selection) are put back when the pointer leaves.
        static List<(EditorWindow window, string folder)> s_SavedFolders;
        static UnityEngine.Object[] s_SavedSelection;
        static Type s_ProjectBrowserType;
        static MethodInfo s_GetActiveFolderPath, s_ShowFolderContents, s_GetFolderInstanceID;

        static bool InitProjectBrowserReflection()
        {
            if (s_ProjectBrowserType != null) return s_GetActiveFolderPath != null && s_ShowFolderContents != null && s_GetFolderInstanceID != null;
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            s_ProjectBrowserType = typeof(Editor).Assembly.GetType("UnityEditor.ProjectBrowser");
            if (s_ProjectBrowserType == null) return false;
            s_GetActiveFolderPath = s_ProjectBrowserType.GetMethod("GetActiveFolderPath", all, null, Type.EmptyTypes, null);
            s_ShowFolderContents = s_ProjectBrowserType.GetMethods(all).FirstOrDefault(m => m.Name == "ShowFolderContents" && m.GetParameters().Length == 2);
            s_GetFolderInstanceID = s_ProjectBrowserType.GetMethods(all).FirstOrDefault(m => m.Name == "GetFolderInstanceID" && m.IsStatic && m.GetParameters().Length == 1);
            return s_GetActiveFolderPath != null && s_ShowFolderContents != null && s_GetFolderInstanceID != null;
        }

        // ---------------- ending the ping highlight immediately ----------------

        static MethodInfo s_ProjectEndPing;
        static Type s_HierarchyWindowType;
        static double s_StripPingUntil;

        /// <summary>
        /// Unity's ping highlight fades out over a second or so. When the pointer leaves a link we want it gone at
        /// once: end the Project window's ping, and strip the new Hierarchy's ping style classes (for a short while,
        /// since Unity schedules its fade-out step after the fade-in).
        /// </summary>
        static void EndPings()
        {
            try
            {
                if (InitProjectBrowserReflection())
                {
                    if (s_ProjectEndPing == null)
                        s_ProjectEndPing = s_ProjectBrowserType.GetMethod("EndPing", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                    if (s_ProjectEndPing != null)
                        foreach (EditorWindow w in Resources.FindObjectsOfTypeAll(s_ProjectBrowserType)) { s_ProjectEndPing.Invoke(w, null); w.Repaint(); }
                }
            }
            catch (Exception ex) { AssistantLog.Info("Couldn't end the Project window ping: " + ex.Message); }

            if (s_StripPingUntil <= EditorApplication.timeSinceStartup) EditorApplication.update += StripHierarchyPing;
            s_StripPingUntil = EditorApplication.timeSinceStartup + 2.5;
            StripHierarchyPing();
        }

        static void StripHierarchyPing()
        {
            if (EditorApplication.timeSinceStartup > s_StripPingUntil)
            {
                // Finished, or a new hover or click started (its ping should show).
                EditorApplication.update -= StripHierarchyPing;
                return;
            }
            try
            {
                if (s_HierarchyWindowType == null)
                    s_HierarchyWindowType = Type.GetType("Unity.Hierarchy.Editor.HierarchyWindow, UnityEditor.HierarchyModule") ?? typeof(object);
                if (s_HierarchyWindowType == typeof(object)) return;
                foreach (EditorWindow w in Resources.FindObjectsOfTypeAll(s_HierarchyWindowType))
                    w.rootVisualElement.Query<VisualElement>().ForEach(e =>
                    {
                        List<string> ping = null;
                        foreach (var c in e.GetClasses()) if (c.Contains("ping")) (ping ?? (ping = new List<string>())).Add(c);
                        if (ping != null) foreach (var c in ping) e.RemoveFromClassList(c);
                    });
            }
            catch (Exception) { EditorApplication.update -= StripHierarchyPing; }
        }

        /// <summary>A click really navigates and selects: don't put the old folder and selection back afterwards.</summary>
        static void KeepNavigation()
        {
            s_SavedFolders = null;
            s_SavedSelection = null;
        }

        static void SaveProjectState()
        {
            if (s_SavedFolders != null) return; // already saved for this hover
            s_SavedSelection = Selection.objects;
            s_SavedFolders = new List<(EditorWindow, string)>();
            try
            {
                if (!InitProjectBrowserReflection()) return;
                foreach (EditorWindow w in Resources.FindObjectsOfTypeAll(s_ProjectBrowserType))
                    s_SavedFolders.Add((w, s_GetActiveFolderPath.Invoke(w, null) as string));
            }
            catch (Exception ex) { AssistantLog.Info("Couldn't read the Project window folder: " + ex.Message); }
        }

        static void RestoreProjectState()
        {
            var folders = s_SavedFolders;
            var selection = s_SavedSelection;
            s_SavedFolders = null;
            s_SavedSelection = null;
            if (folders == null) return;
            try
            {
                foreach (var (w, folder) in folders)
                {
                    if (w == null || string.IsNullOrEmpty(folder)) continue;
                    if ((s_GetActiveFolderPath.Invoke(w, null) as string) == folder) continue;
                    var id = s_GetFolderInstanceID.Invoke(null, new object[] { folder });
                    s_ShowFolderContents.Invoke(w, new[] { id, (object)false });
                    w.Repaint();
                }
            }
            catch (Exception ex) { AssistantLog.Info("Couldn't restore the Project window folder: " + ex.Message); }
            if (selection != null && !selection.SequenceEqual(Selection.objects)) Selection.objects = selection;
        }

        static void DrawHover(SceneView view)
        {
            foreach (var go in s_Hovered) if (go != null) DrawBounds(go);
        }

        static void DrawBounds(GameObject hovered)
        {
            var renderers = hovered.GetComponentsInChildren<Renderer>();
            Bounds bounds;
            if (renderers.Length > 0)
            {
                bounds = renderers[0].bounds;
                foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            }
            else bounds = new Bounds(hovered.transform.position, Vector3.one * 0.5f);
            var old = Handles.color;
            Handles.color = new Color(1f, 0.62f, 0.1f, 1f);
            Handles.DrawWireCube(bounds.center, bounds.size);
            Handles.color = new Color(1f, 0.62f, 0.1f, 0.35f);
            Handles.DrawWireCube(bounds.center, bounds.size * 1.02f);
            Handles.color = old;
            Handles.Label(bounds.center + Vector3.up * (bounds.extents.y + 0.2f), hovered.name, EditorStyles.whiteBoldLabel);
        }

        public static GameObject FindGameObject(string hierarchyPath)
        {
            var trimmed = (hierarchyPath ?? "").Trim('/');
            if (trimmed.Length == 0) return null;
            var parts = trimmed.Split(new[] { '/' }, 2);
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                if (parts.Length == 2 && parts[0] == scene.name)
                {
                    var found = FindInScene(scene, parts[1]);
                    if (found != null) return found;
                }
                var direct = FindInScene(scene, trimmed);
                if (direct != null) return direct;
            }
            // Prefab being edited.
            var stage = UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null)
            {
                var root = stage.prefabContentsRoot;
                if (root.name == parts[0]) return parts.Length == 1 ? root : root.transform.Find(parts[1])?.gameObject;
            }
            return null;
        }

        static GameObject FindInScene(Scene scene, string path)
        {
            var split = path.Split(new[] { '/' }, 2);
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name != split[0]) continue;
                if (split.Length == 1) return root;
                var child = root.transform.Find(split[1]);
                if (child != null) return child.gameObject;
            }
            return null;
        }
    }
}
