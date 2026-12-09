using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityAgent
{
    /// <summary>The assistant chat window (Tools > Unity Agent > Open, or the main toolbar button).</summary>
    public class AssistantWindow : EditorWindow
    {
        const string UxmlPath = "Packages/" + AssistantPaths.PackageName + "/Editor/UI/AssistantWindow.uxml";
        const string UssPath = "Packages/" + AssistantPaths.PackageName + "/Editor/UI/AssistantWindow.uss";

        enum View { None, Unsupported, Setup, Key, Chat }

        VisualElement m_Root;
        VisualElement m_Banners;
        VisualElement m_SetupContainer;
        ScrollView m_KeyContainer;
        VisualElement m_Chat;
        Label m_Unsupported;
        ScrollView m_Transcript;
        TextField m_Input;
        Button m_Send, m_Stop, m_Ask, m_DoIt, m_New;
        Label m_DoItWarning, m_Cost;
        SetupProgressView m_SetupView;
        KeySetupView m_KeyView;
        Label m_Thinking;

        View m_View;
        int m_RenderedCount;
        string m_LastRenderedText;
        bool m_ShowKeySetupRequested;

        [MenuItem(AssistantPaths.MenuRoot + "Open", priority = 0)]
        public static void Open()
        {
            var w = GetWindow<AssistantWindow>();
            w.titleContent = new GUIContent(AssistantPaths.DisplayName, EditorGUIUtility.IconContent("console.infoicon.sml").image);
            w.minSize = new Vector2(320, 300);
            w.Show();
            w.Focus();
        }

        void OnEnable()
        {
            titleContent = new GUIContent(AssistantPaths.DisplayName, EditorGUIUtility.IconContent("console.infoicon.sml").image);
            AssistantSession.Changed += OnModelChanged;
            BootstrapState.Changed += OnModelChanged;
        }

        void OnDisable()
        {
            AssistantSession.Changed -= OnModelChanged;
            BootstrapState.Changed -= OnModelChanged;
        }

        public void CreateGUI()
        {
            var tree = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UxmlPath);
            var style = AssetDatabase.LoadAssetAtPath<StyleSheet>(UssPath);
            if (tree == null)
            {
                rootVisualElement.Add(new Label("The assistant window couldn't load. Please tell " + AssistantPaths.SupportContact + "."));
                AssistantLog.Error("UXML not found at " + UxmlPath);
                return;
            }
            tree.CloneTree(rootVisualElement);
            if (style != null) rootVisualElement.styleSheets.Add(style);
            rootVisualElement.style.flexGrow = 1;

            m_Root = rootVisualElement.Q("root");
            m_Banners = m_Root.Q("banners");
            m_SetupContainer = m_Root.Q("setup-container");
            m_KeyContainer = m_Root.Q<ScrollView>("key-container");
            m_Chat = m_Root.Q("chat");
            m_Unsupported = m_Root.Q<Label>("unsupported");
            m_Transcript = m_Root.Q<ScrollView>("transcript");
            m_Input = m_Root.Q<TextField>("input");
            m_Send = m_Root.Q<Button>("send");
            m_Stop = m_Root.Q<Button>("stop");
            m_Ask = m_Root.Q<Button>("mode-ask");
            m_DoIt = m_Root.Q<Button>("mode-doit");
            m_New = m_Root.Q<Button>("new-conversation");
            m_DoItWarning = m_Root.Q<Label>("doit-warning");
            m_Cost = m_Root.Q<Label>("cost");

            m_DoItWarning.text = "Do it mode: the assistant can change your project. You can undo with Ctrl+Z, " +
                                 "or ask " + AssistantPaths.SupportContact + " to revert it in git.";

            m_Send.clicked += SendFromInput;
            m_Stop.clicked += AssistantSession.Stop;
            m_Ask.clicked += () => AssistantSession.SetMode(AssistantMode.Ask);
            m_DoIt.clicked += () => AssistantSession.SetMode(AssistantMode.DoIt);
            m_New.clicked += () =>
            {
                AssistantSession.NewConversation();
                m_Input.Focus();
            };

            // Enter sends; Shift+Enter inserts a new line (the field's default behaviour).
            m_Input.RegisterCallback<KeyDownEvent>(OnInputKeyDown, TrickleDown.TrickleDown);

            m_Thinking = new Label("Thinking…");
            m_Thinking.AddToClassList("ua-thinking");
            m_Thinking.schedule.Execute(() =>
            {
                if (m_Thinking.panel == null) return;
                var dots = (int)(EditorApplication.timeSinceStartup * 2) % 4;
                m_Thinking.text = "Thinking" + new string('.', dots);
            }).Every(250);

            // Light periodic refresh covers state that changes without events (e.g. key removed elsewhere).
            m_Root.schedule.Execute(Refresh).Every(1000);
            m_View = View.None;
            m_RenderedCount = 0;
            Refresh();
        }

        void OnInputKeyDown(KeyDownEvent e)
        {
            bool enter = e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter || e.character == '\n' || e.character == '\r';
            if (!enter || e.shiftKey) return;
            if (e.keyCode != KeyCode.None) SendFromInput();
            e.StopImmediatePropagation();
            m_Input.focusController?.IgnoreEvent(e);
        }

        void SendFromInput()
        {
            var text = m_Input.value;
            if (string.IsNullOrWhiteSpace(text) || AssistantSession.IsRunning) return;
            m_Input.value = "";
            AssistantSession.Send(text, AssistantSession.Data.mode);
        }

        void OnModelChanged()
        {
            if (m_Root != null) Refresh();
        }

        View DecideView()
        {
#if !UNITY_EDITOR_WIN
            return View.Unsupported;
#else
            if (ToolBootstrapper.ClaudeExe == null) return View.Setup;
            if (m_ShowKeySetupRequested || AssistantSession.KeyRejected || !WindowsCredentialStore.HasKey) return View.Key;
            return View.Chat;
#endif
        }

        void Refresh()
        {
            if (m_Root == null) return;
            var view = DecideView();
            if (view != m_View) SwitchView(view);

            switch (view)
            {
                case View.Setup:
                    m_SetupView?.Refresh();
                    break;
                case View.Chat:
                    RefreshChat();
                    break;
            }
            RefreshBanners(view);
        }

        void SwitchView(View view)
        {
            m_View = view;
            Show(m_Unsupported, view == View.Unsupported);
            Show(m_SetupContainer, view == View.Setup);
            Show(m_KeyContainer, view == View.Key);
            Show(m_Chat, view == View.Chat);

            m_SetupContainer.Clear();
            m_SetupView = null;
            if (view == View.Setup)
            {
                m_SetupView = new SetupProgressView();
                m_SetupContainer.Add(m_SetupView);
            }

            m_KeyContainer.Clear();
            m_KeyView = null;
            if (view == View.Key)
            {
                m_KeyView = new KeySetupView();
                m_KeyView.Completed += () =>
                {
                    m_ShowKeySetupRequested = false;
                    Refresh();
                };
                m_KeyContainer.Add(m_KeyView);
            }

            if (view == View.Chat)
            {
                m_RenderedCount = 0;
                m_Transcript.Clear();
                m_Input.schedule.Execute(() => m_Input.Focus());
            }
        }

        static void Show(VisualElement e, bool visible)
        {
            if (e != null) e.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        void RefreshBanners(View view)
        {
            m_Banners.Clear();
            if (view != View.Chat && view != View.Key) return;

            if (BootstrapState.NeedsUnitySignIn && ToolBootstrapper.UnityCliExe != null && view == View.Chat)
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
            if (BootstrapState.ProjectNeedsSetup)
            {
                var b = Banner("Project not set up yet: run " + AssistantPaths.MenuRoot + "Project Setup");
                b.AddToClassList("ua-banner-owner");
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

        void RefreshChat()
        {
            var data = AssistantSession.Data;
            var settings = AssistantSettings.Instance;
            var mode = settings.offerDoItMode ? data.mode : AssistantMode.Ask;

            Show(m_Root.Q("mode-toggle"), settings.offerDoItMode);
            m_Root.EnableInClassList("ua-doit", mode == AssistantMode.DoIt);
            m_Ask.EnableInClassList("ua-selected", mode == AssistantMode.Ask);
            m_DoIt.EnableInClassList("ua-selected", mode == AssistantMode.DoIt);

            bool running = AssistantSession.IsRunning;
            m_Send.SetEnabled(!running);
            m_Stop.SetEnabled(running);
            m_Ask.SetEnabled(!running);
            m_DoIt.SetEnabled(!running);

            m_Cost.text = settings.showDiagnostics && data.lastCostUsd >= 0 ? $"Last answer: ${data.lastCostUsd:0.0000}" : "";

            RenderTranscript(data, running);
        }

        void RenderTranscript(ConversationData data, bool running)
        {
            var entries = data.entries;
            bool nearBottom = m_Transcript.verticalScroller.highValue - m_Transcript.scrollOffset.y < 40;

            if (m_Thinking.parent != null) m_Thinking.RemoveFromHierarchy();
            var empty = m_Transcript.Q("empty-hint");
            if (empty != null) empty.RemoveFromHierarchy();

            bool changed = false;
            if (entries.Count < m_RenderedCount)
            {
                m_Transcript.Clear();
                m_RenderedCount = 0;
                changed = true;
            }

            // Re-render the last entry if it is still streaming.
            if (m_RenderedCount > 0 && m_RenderedCount <= entries.Count)
            {
                var last = entries[m_RenderedCount - 1];
                if (last.text != m_LastRenderedText)
                {
                    m_Transcript.RemoveAt(m_Transcript.childCount - 1);
                    m_RenderedCount--;
                }
            }

            for (int i = m_RenderedCount; i < entries.Count; i++)
            {
                m_Transcript.Add(BuildEntry(entries[i]));
                changed = true;
            }
            m_RenderedCount = entries.Count;
            m_LastRenderedText = entries.Count > 0 ? entries[entries.Count - 1].text : null;

            if (entries.Count == 0)
            {
                var hint = new Label("Ask anything about this project, for example:\n" +
                                     "• \"Select the wall material\"\n" +
                                     "• \"Have I added too many lights to my scene?\"\n" +
                                     "• \"Why is this not being lit?\" (with the object selected)");
                hint.name = "empty-hint";
                hint.AddToClassList("ua-empty");
                m_Transcript.Add(hint);
            }

            if (running && (entries.Count == 0 || entries[entries.Count - 1].kind != EntryKind.Assistant))
                m_Transcript.Add(m_Thinking);

            if (changed || running)
            {
                if (nearBottom || changed)
                    m_Transcript.schedule.Execute(() => m_Transcript.scrollOffset = new Vector2(0, float.MaxValue));
            }
        }

        VisualElement BuildEntry(TranscriptEntry entry)
        {
            switch (entry.kind)
            {
                case EntryKind.User:
                {
                    var box = new VisualElement();
                    box.AddToClassList("ua-entry");
                    box.AddToClassList("ua-user");
                    if (entry.mode == AssistantMode.DoIt) box.AddToClassList("ua-user-doit");
                    var label = new Label(entry.text) { enableRichText = false };
                    label.selection.isSelectable = true;
                    box.Add(label);
                    return box;
                }
                case EntryKind.Assistant:
                {
                    var view = new MessageView(entry.text);
                    view.AddToClassList("ua-entry");
                    return view;
                }
                case EntryKind.Activity:
                {
                    var label = new Label(entry.text);
                    label.AddToClassList("ua-activity");
                    return label;
                }
                case EntryKind.Error:
                {
                    var box = new VisualElement();
                    box.AddToClassList("ua-error-box");
                    box.Add(new Label(entry.text));
                    switch (entry.action)
                    {
                        case EntryAction.KeySetup:
                            box.Add(new Button(() => { m_ShowKeySetupRequested = true; Refresh(); }) { text = "Set up the key" });
                            break;
                        case EntryAction.UnitySignIn:
                            box.Add(new Button(ToolBootstrapper.SignInToUnity) { text = "Sign in to Unity (one time)" });
                            break;
                    }
                    if (!string.IsNullOrEmpty(entry.details))
                    {
                        var details = entry.details;
                        box.Add(new Button(() => EditorGUIUtility.systemCopyBuffer = details) { text = "Copy details" });
                    }
                    return box;
                }
                default:
                {
                    var label = new Label(entry.text);
                    label.AddToClassList("ua-notice");
                    return label;
                }
            }
        }
    }
}
