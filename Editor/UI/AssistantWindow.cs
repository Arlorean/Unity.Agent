using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityAgent
{
    /// <summary>
    /// The assistant window (Tools > Unity Agent > Open, or the Claude button on the main toolbar):
    /// a session tree with search on the left and the selected session on the right.
    /// </summary>
    public class AssistantWindow : EditorWindow
    {
        const string UssPath = "Packages/" + AssistantPaths.PackageName + "/Editor/UI/AssistantWindow.uss";
        const string OpenSessionKey = "UnityAgent.OpenSession";

        enum View { None, Unsupported, Setup, Key, Main }

        VisualElement m_Root;
        VisualElement m_Banners;
        VisualElement m_Body;
        SetupProgressView m_SetupView;
        SessionTreePane m_Tree;
        SessionPanel m_Panel;
        View m_View;
        bool m_ShowKeySetupRequested;
        bool m_TreeDirty;
        double m_NextDiskRefresh;

        [MenuItem(AssistantPaths.MenuRoot + "Open", priority = 0)]
        public static void Open()
        {
            var w = GetWindow<AssistantWindow>();
            w.minSize = new Vector2(420, 320);
            w.Show();
            w.Focus();
        }

        void OnEnable()
        {
            titleContent = new GUIContent(AssistantPaths.DisplayName, ClaudeIcon.Get(EditorGUIUtility.pixelsPerPoint > 1.25f ? 32 : 16));
            SessionCatalog.Changed += MarkTreeDirty;
            SessionRunner.SessionChanged += OnSessionChanged;
            BootstrapState.Changed += Refresh;
        }

        void OnDisable()
        {
            SessionCatalog.Changed -= MarkTreeDirty;
            SessionRunner.SessionChanged -= OnSessionChanged;
            BootstrapState.Changed -= Refresh;
        }

        void OnFocus()
        {
            if (m_View == View.Main) { SessionCatalog.Refresh(); }
        }

        public void CreateGUI()
        {
            var style = AssetDatabase.LoadAssetAtPath<StyleSheet>(UssPath);
            if (style != null) rootVisualElement.styleSheets.Add(style);
            rootVisualElement.style.flexGrow = 1;

            m_Root = new VisualElement();
            m_Root.AddToClassList("ua-root");
            m_Root.AddToClassList(EditorGUIUtility.isProSkin ? "ua-dark" : "ua-light");
            rootVisualElement.Add(m_Root);
            m_Banners = new VisualElement();
            m_Banners.AddToClassList("ua-banners");
            m_Root.Add(m_Banners);
            m_Body = new VisualElement();
            m_Body.AddToClassList("ua-fill");
            m_Root.Add(m_Body);

            m_View = View.None;
            m_Root.schedule.Execute(Tick).Every(500);

            // Drag objects or assets anywhere into the window to attach them to the next message.
            rootVisualElement.RegisterCallback<DragUpdatedEvent>(e =>
            {
                if (InTree(e.target)) return; // the session tree handles its own drags
                if (m_Panel == null || !m_Panel.CanAcceptDrops || DragAndDrop.objectReferences.Length == 0) return;
                DragAndDrop.visualMode = DragAndDropVisualMode.Link;
                m_Panel.SetDropHighlight(true);
            }, TrickleDown.TrickleDown);
            rootVisualElement.RegisterCallback<DragPerformEvent>(e =>
            {
                if (InTree(e.target)) return;
                if (m_Panel == null || !m_Panel.CanAcceptDrops || DragAndDrop.objectReferences.Length == 0) return;
                DragAndDrop.AcceptDrag();
                m_Panel.SetDropHighlight(false);
                m_Panel.AddAttached(DragAndDrop.objectReferences);
            }, TrickleDown.TrickleDown);
            rootVisualElement.RegisterCallback<DragLeaveEvent>(_ => m_Panel?.SetDropHighlight(false));
            rootVisualElement.RegisterCallback<DragExitedEvent>(_ => m_Panel?.SetDropHighlight(false));

            // Model names, versions and effort levels come from the Models API.
            ModelCatalog.Refresh();
            Refresh();
        }

        void Tick()
        {
            Refresh();
            if (m_View == View.Main && EditorApplication.timeSinceStartup > m_NextDiskRefresh)
            {
                // Pick up sessions written by other editors (other projects, other tools).
                m_NextDiskRefresh = EditorApplication.timeSinceStartup + 5;
                SessionCatalog.Refresh();
            }
            if (m_TreeDirty && m_Tree != null)
            {
                m_TreeDirty = false;
                m_Tree.Rebuild();
                // The open session was deleted: show the most recent one instead.
                if (m_Panel != null && SessionCatalog.WasDeleted(m_Panel.Session))
                {
                    SessionState.EraseString(OpenSessionKey);
                    var next = RestoreOpenSession();
                    if (next != null) m_Tree.Reveal(next, notify: false);
                    m_Panel.ShowSession(next ?? SessionCatalog.CreateDraft(""), null);
                }
            }
        }

        void MarkTreeDirty() => m_TreeDirty = true;

        void OnSessionChanged(string id) => m_TreeDirty = true;

        View DecideView()
        {
#if !UNITY_EDITOR_WIN
            return View.Unsupported;
#else
            if (ToolBootstrapper.ClaudeExe == null) return View.Setup;
            if (m_ShowKeySetupRequested || SessionRunner.KeyRejected || !WindowsCredentialStore.HasKey) return View.Key;
            return View.Main;
#endif
        }

        void Refresh()
        {
            if (m_Root == null) return;
            var view = DecideView();
            if (view != m_View) SwitchView(view);
            if (view == View.Setup) m_SetupView?.Refresh();
            RefreshBanners(view);
        }

        void SwitchView(View view)
        {
            m_View = view;
            m_Body.Clear();
            m_SetupView = null;
            m_Tree = null;
            m_Panel = null;
            switch (view)
            {
                case View.Unsupported:
                {
                    var l = new Label("Windows only for now.");
                    l.AddToClassList("ua-unsupported");
                    m_Body.Add(l);
                    break;
                }
                case View.Setup:
                    m_SetupView = new SetupProgressView();
                    m_Body.Add(m_SetupView);
                    break;
                case View.Key:
                {
                    var scroll = new ScrollView();
                    scroll.AddToClassList("ua-fill");
                    var key = new KeySetupView();
                    key.Completed += () => { m_ShowKeySetupRequested = false; Refresh(); };
                    scroll.Add(key);
                    m_Body.Add(scroll);
                    break;
                }
                case View.Main:
                    BuildMain();
                    break;
            }
        }

        void BuildMain()
        {
            SessionCatalog.EnsureLoaded();
            var split = new TwoPaneSplitView(0, 260, TwoPaneSplitViewOrientation.Horizontal);
            split.AddToClassList("ua-split");
            split.viewDataKey = "UnityAgent.Split";
            m_Split = split;
            m_Tree = new SessionTreePane();
            m_Panel = new SessionPanel();
            split.Add(m_Tree);
            split.Add(m_Panel);
            m_Body.Add(split);

            m_Tree.SessionSelected += s =>
            {
                if (s == null) return;
                Remember(s);
                m_Panel.ShowSession(s, m_Tree.CurrentHit >= 0 ? m_Tree.Hits[m_Tree.CurrentHit] : null);
                UpdateFindBar();
            };
            m_Tree.HitChanged += hit =>
            {
                if (hit != null && hit.Session != m_Panel.Session)
                {
                    Remember(hit.Session);
                    m_Panel.ShowSession(hit.Session, hit);
                }
                UpdateFindBar();
            };
            m_Tree.NewSessionRequested += folderId =>
            {
                var draft = SessionCatalog.CreateDraft(folderId);
                m_Panel.ShowSession(draft, null);
                UpdateFindBar();
            };
            m_Tree.OpenSession = () => m_Panel.Session;
            m_Panel.StepRequested += d => m_Tree.Step(d);
            m_Panel.SessionStarted += s =>
            {
                Remember(s);
                m_Tree.Rebuild();
                m_Tree.Reveal(s, notify: false);
            };
            m_Panel.KeySetupRequested += () => { m_ShowKeySetupRequested = true; Refresh(); };
            m_Panel.NewSessionRequested += () => m_Tree.RequestNewSession();
            m_Panel.CancelSearchRequested += () => m_Tree.ClearSearch();
            m_Panel.ToggleSessionListRequested += () => SetSessionListShown(!SessionListShown);
            m_Tree.ObjectsDropped += objects => m_Panel.AddAttached(objects);
            // Collapse the session list until the layout exists (CollapseChild needs a laid-out view).
            split.RegisterCallback<GeometryChangedEvent>(OnSplitLaidOut);
            m_Panel.SetSessionListShown(SessionListShown);

            m_Tree.Rebuild();
            var open = RestoreOpenSession();
            if (open != null) m_Tree.Reveal(open, notify: false);
            m_Panel.ShowSession(open ?? SessionCatalog.CreateDraft(""), null);
            UpdateFindBar();
        }

        // ---------------- session list shown/hidden ----------------

        TwoPaneSplitView m_Split;

        /// <summary>Per project, so a new install always starts with just the chat.</summary>
        static string SessionListShownKey => "UnityAgent.SessionListShown." + AssistantPaths.ProjectRoot.ToLowerInvariant();

        /// <summary>Remembered across Unity runs for each project; the first time, only the chat is shown.</summary>
        static bool SessionListShown
        {
            get
            {
                // The setting used to be shared by every project on the computer; drop the old shared value.
                if (EditorPrefs.HasKey("UnityAgent.SessionListShown")) EditorPrefs.DeleteKey("UnityAgent.SessionListShown");
                return EditorPrefs.GetBool(SessionListShownKey, false);
            }
            set => EditorPrefs.SetBool(SessionListShownKey, value);
        }

        void OnSplitLaidOut(GeometryChangedEvent e)
        {
            m_Split?.UnregisterCallback<GeometryChangedEvent>(OnSplitLaidOut);
            if (!SessionListShown) m_Split?.CollapseChild(0);
        }

        void SetSessionListShown(bool shown)
        {
            SessionListShown = shown;
            if (m_Split == null) return;
            if (shown) m_Split.UnCollapse();
            else m_Split.CollapseChild(0);
            m_Panel?.SetSessionListShown(shown);
        }

        bool InTree(IEventHandler target) => m_Tree != null && target is VisualElement ve && (ve == m_Tree || m_Tree.Contains(ve));

        /// <summary>Adds objects to the next message as context items (used by the Claude button on script components).</summary>
        public static void AttachContext(UnityEngine.Object[] objects)
        {
            Open();
            var w = GetWindow<AssistantWindow>();
            w.Refresh();
            if (w.m_Panel != null) w.m_Panel.AddAttached(objects);
            else EditorApplication.delayCall += () => { if (w.m_Panel != null) w.m_Panel.AddAttached(objects); };
        }

        void UpdateFindBar()
        {
            if (m_Tree == null || m_Panel == null) return;
            if (!m_Tree.IsSearching) { m_Panel.SetHit(null, -1, 0); m_Panel.HideFindBar(); return; }
            var hit = m_Tree.CurrentHit >= 0 && m_Tree.CurrentHit < m_Tree.Hits.Count ? m_Tree.Hits[m_Tree.CurrentHit] : null;
            m_Panel.SetHit(hit, m_Tree.CurrentHit, m_Tree.Hits.Count);
        }

        static void Remember(SessionRecord s)
        {
            if (s != null && !SessionCatalog.IsDraft(s)) SessionState.SetString(OpenSessionKey, s.projectId + "/" + s.id);
        }

        static SessionRecord RestoreOpenSession()
        {
            var key = SessionState.GetString(OpenSessionKey, "");
            int slash = key.IndexOf('/');
            var s = slash > 0 ? SessionCatalog.Get(key.Substring(0, slash), key.Substring(slash + 1)) : null;
            return s ?? SessionCatalog.Sessions(SessionCatalog.CurrentProjectId).Where(x => !x.hidden).OrderByDescending(x => x.UpdatedUtc).FirstOrDefault();
        }

        string m_BannerSignature;

        void RefreshBanners(View view)
        {
            var sig = view + "|" + BootstrapState.NeedsUnitySignIn + (ToolBootstrapper.UnityCliExe != null) + BootstrapState.AnyFailed;
            if (sig == m_BannerSignature) return;
            m_BannerSignature = sig;
            m_Banners.Clear();
            if (view != View.Main && view != View.Key) return;

            if (BootstrapState.NeedsUnitySignIn && ToolBootstrapper.UnityCliExe != null && view == View.Main)
            {
                var b = Banner("So the assistant can look at the Editor, sign in to Unity once.");
                b.Add(new Button(ToolBootstrapper.SignInToUnity) { text = "Sign in to Unity (one time)" });
                m_Banners.Add(b);
            }
            if (BootstrapState.AnyFailed)
            {
                var b = Banner("Some AI tools couldn't be set up on this computer. Please tell " + AssistantPaths.SupportContact + ".");
                b.Add(new Button(() => EditorGUIUtility.systemCopyBuffer = BootstrapState.DetailsText()) { text = "Copy details" });
                m_Banners.Add(b);
            }
        }

        static VisualElement Banner(string text)
        {
            var b = new VisualElement();
            b.AddToClassList("ua-banner");
            b.Add(new Label(text));
            return b;
        }
    }
}
