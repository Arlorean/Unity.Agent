using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityAgent
{
    /// <summary>
    /// Right pane: one session. Header with mode, model and effort (changes apply from the next message),
    /// a find bar while searching, the history as question/reply blocks coloured by mode, and the composer.
    /// </summary>
    public class SessionPanel : VisualElement
    {
        readonly Label m_Title;
        readonly Button m_Ask, m_DoIt, m_Stop;
        readonly DropdownField m_Model, m_Effort;
        readonly VisualElement m_FindBar;
        readonly Label m_FindLabel;
        readonly Label m_DoItWarning;
        readonly ScrollView m_Transcript;
        readonly TextField m_Input;
        readonly Button m_Send;
        readonly Label m_Footer;
        readonly Label m_ReadOnly;

        SessionRecord m_Session;
        SearchHit m_Hit;
        readonly List<(string signature, VisualElement element)> m_Blocks = new List<(string, VisualElement)>();
        readonly Dictionary<int, VisualElement> m_ItemElements = new Dictionary<int, VisualElement>();
        bool m_Dirty;
        bool m_ScrollToHit;

        /// <summary>Find bar arrows: -1 previous, +1 next.</summary>
        public event Action<int> StepRequested;
        /// <summary>The user sent the first message of a draft session (it is now saved).</summary>
        public event Action<SessionRecord> SessionStarted;
        /// <summary>Asks the window to show key setup.</summary>
        public event Action KeySetupRequested;

        public SessionRecord Session => m_Session;

        static readonly List<string> s_ModelChoices = new List<string> { "Default model", "fable", "opus", "sonnet", "haiku" };
        static readonly List<string> s_EffortChoices = new List<string> { "Default effort", "low", "medium", "high", "xhigh", "max" };

        public SessionPanel()
        {
            AddToClassList("ua-session-panel");

            // Header.
            var header = new VisualElement();
            header.AddToClassList("ua-session-header");
            m_Title = new Label();
            m_Title.AddToClassList("ua-session-title");
            header.Add(m_Title);

            var controls = new VisualElement();
            controls.AddToClassList("ua-session-controls");
            var toggle = new VisualElement();
            toggle.AddToClassList("ua-mode-toggle");
            m_Ask = ModeButton("Ask", "scenevis_visible_hover", "Ask: the assistant looks, explains and selects. It won't change your project.", SessionSchema.ModeAsk);
            m_DoIt = ModeButton("Do it", "editicon.sml", "Do it: the assistant can also change files, scenes and assets.", SessionSchema.ModeDoIt);
            toggle.Add(m_Ask);
            toggle.Add(m_DoIt);
            controls.Add(toggle);

            m_Model = new DropdownField(s_ModelChoices, 0) { tooltip = "Model for this session, from the next message on" };
            m_Model.AddToClassList("ua-model");
            m_Model.RegisterValueChangedCallback(e =>
            {
                if (m_Session == null) return;
                SessionRunner.ChangeSettings(m_Session, null, e.newValue == s_ModelChoices[0] ? "" : e.newValue, null);
            });
            controls.Add(m_Model);
            m_Effort = new DropdownField(s_EffortChoices, 0) { tooltip = "Reasoning effort for this session, from the next message on" };
            m_Effort.AddToClassList("ua-effort");
            m_Effort.RegisterValueChangedCallback(e =>
            {
                if (m_Session == null) return;
                SessionRunner.ChangeSettings(m_Session, null, null, e.newValue == s_EffortChoices[0] ? "" : e.newValue);
            });
            controls.Add(m_Effort);
            var spacer = new VisualElement();
            spacer.AddToClassList("ua-spacer");
            controls.Add(spacer);
            m_Stop = new Button(() => SessionRunner.Stop(m_Session)) { text = "Stop", tooltip = "Stop the current answer" };
            controls.Add(m_Stop);
            header.Add(controls);
            Add(header);

            m_DoItWarning = new Label("Do it mode: the assistant can change your project. You can undo with Ctrl+Z, or ask " + AssistantPaths.SupportContact + " to revert it in git.");
            m_DoItWarning.AddToClassList("ua-doit-warning");
            Add(m_DoItWarning);

            // Find bar.
            m_FindBar = new VisualElement();
            m_FindBar.AddToClassList("ua-find-bar");
            m_FindLabel = new Label();
            m_FindLabel.AddToClassList("ua-find-label");
            m_FindBar.Add(m_FindLabel);
            m_FindBar.Add(new Button(() => StepRequested?.Invoke(-1)) { text = "‹ Previous", tooltip = "Previous match (Shift+Enter in the search box)" });
            m_FindBar.Add(new Button(() => StepRequested?.Invoke(1)) { text = "Next ›", tooltip = "Next match (Enter in the search box)" });
            Add(m_FindBar);

            m_Transcript = new ScrollView(ScrollViewMode.Vertical);
            m_Transcript.AddToClassList("ua-transcript");
            Add(m_Transcript);

            m_ReadOnly = new Label();
            m_ReadOnly.AddToClassList("ua-readonly");
            Add(m_ReadOnly);

            var composer = new VisualElement();
            composer.AddToClassList("ua-composer");
            m_Input = new TextField { multiline = true };
            m_Input.AddToClassList("ua-input");
            m_Input.RegisterCallback<KeyDownEvent>(OnInputKeyDown, TrickleDown.TrickleDown);
            composer.Add(m_Input);
            m_Send = new Button(SendFromInput) { text = "Send", tooltip = "Send (Enter). Shift+Enter adds a new line." };
            m_Send.AddToClassList("ua-primary");
            m_Send.AddToClassList("ua-send");
            composer.Add(m_Send);
            Add(composer);

            m_Footer = new Label("Uses the studio's Claude account");
            m_Footer.AddToClassList("ua-footer");
            Add(m_Footer);

            SessionRunner.SessionChanged += OnSessionChanged;
            AgentUserSettings.Changed += () => { m_Blocks.Clear(); m_Transcript.Clear(); MarkDirty(); };
            RegisterCallback<DetachFromPanelEvent>(_ => SessionRunner.SessionChanged -= OnSessionChanged);
            schedule.Execute(() => { if (m_Dirty) Render(); }).Every(100);
            schedule.Execute(AnimateThinking).Every(300);
        }

        Button ModeButton(string text, string icon, string tooltip, string mode)
        {
            var b = new Button(() => SetMode(mode)) { tooltip = tooltip };
            b.AddToClassList("ua-mode-button");
            b.AddToClassList(mode == SessionSchema.ModeDoIt ? "ua-mode-doit" : "ua-mode-ask");
            b.Add(new Image { image = SessionTreePane.IconTex(icon) });
            b.Add(new Label(text));
            return b;
        }

        void SetMode(string mode)
        {
            if (m_Session == null) return;
            SessionRunner.ChangeSettings(m_Session, mode, null, null);
        }

        public void ShowSession(SessionRecord s, SearchHit hit)
        {
            bool changed = s != m_Session;
            m_Session = s;
            m_Hit = hit != null && hit.Session == s ? hit : null;
            if (changed)
            {
                m_Blocks.Clear();
                m_Transcript.Clear();
                m_Input.value = "";
            }
            m_ScrollToHit = m_Hit != null;
            Render();
            if (changed && m_Hit == null) ScrollToBottom();
            if (changed) m_Input.schedule.Execute(() => m_Input.Focus());
        }

        public void SetHit(SearchHit hit, int index, int total)
        {
            m_Hit = hit != null && hit.Session == m_Session ? hit : null;
            m_FindLabel.text = total == 0 ? "No matches" : index < 0 ? $"{total} matches" : $"Match {index + 1} of {total}";
            m_FindBar.style.display = total > 0 || hit != null ? DisplayStyle.Flex : DisplayStyle.None;
            m_ScrollToHit = m_Hit != null;
            m_Blocks.Clear(); // highlights changed
            m_Transcript.Clear();
            Render();
        }

        public void HideFindBar() => m_FindBar.style.display = DisplayStyle.None;

        void OnSessionChanged(string id)
        {
            if (m_Session != null && m_Session.id == id) MarkDirty();
        }

        void MarkDirty() => m_Dirty = true;

        // ---------------- composer ----------------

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
            if (m_Session == null || string.IsNullOrWhiteSpace(text) || SessionRunner.IsRunning(m_Session.id)) return;
            m_Input.value = "";
            Send(text);
        }

        void Send(string text)
        {
            bool wasDraft = SessionCatalog.IsDraft(m_Session);
            var selection = SelectionContext.Capture(m_Session.Mode);
            SessionRunner.Send(m_Session, text, SelectionContext.HasSelection(selection) ? selection : null);
            if (wasDraft && !SessionCatalog.IsDraft(m_Session)) SessionStarted?.Invoke(m_Session);
            MarkDirty();
            ScrollToBottom();
        }

        /// <summary>A Do it action from a reply: confirm, switch to Do it and send the instruction.</summary>
        void RunDoIt(MdLink action)
        {
            if (m_Session == null) return;
            if (!SessionRunner.CanSend(m_Session, out var reason))
            {
                EditorUtility.DisplayDialog("Do it", reason, "OK");
                return;
            }
            if (!AssistantSettings.Instance.offerDoItMode)
            {
                EditorUtility.DisplayDialog("Do it", "Do it mode is switched off for this project.", "OK");
                return;
            }
            if (!EditorUtility.DisplayDialog("Let the assistant change your project?",
                    action.Target + "\n\nThis switches the session to Do it mode. You can undo with Ctrl+Z, or ask " + AssistantPaths.SupportContact + " to revert it in git.",
                    "Do it", "Cancel"))
                return;
            SessionRunner.ChangeSettings(m_Session, SessionSchema.ModeDoIt, null, null);
            Send(action.Target);
        }

        // ---------------- rendering ----------------

        void Render()
        {
            m_Dirty = false;
            var s = m_Session;
            bool has = s != null;
            m_Title.text = has ? s.DisplayTitle : "No session selected";
            var user = AgentUserSettings.Instance;
            var project = AssistantSettings.Instance;

            bool running = has && SessionRunner.IsRunning(s.id);
            bool own = has && s.projectId == SessionCatalog.CurrentProjectId;
            bool doIt = has && s.Mode == AssistantMode.DoIt;

            EnableInClassList("ua-doit", doIt);
            m_Ask.EnableInClassList("ua-selected", has && !doIt);
            m_DoIt.EnableInClassList("ua-selected", doIt);
            m_DoIt.style.display = project.offerDoItMode ? DisplayStyle.Flex : DisplayStyle.None;
            m_Ask.SetEnabled(has && own && !running);
            m_DoIt.SetEnabled(has && own && !running);
            m_Model.SetEnabled(has && own);
            m_Effort.SetEnabled(has && own);
            m_Stop.style.display = running ? DisplayStyle.Flex : DisplayStyle.None;
            m_Model.SetValueWithoutNotify(has && !string.IsNullOrEmpty(s.model) ? EnsureChoice(m_Model, s.model) : s_ModelChoices[0]);
            m_Effort.SetValueWithoutNotify(has && !string.IsNullOrEmpty(s.effort) ? s.effort : s_EffortChoices[0]);

            m_Send.SetEnabled(has && own && !running);
            m_Input.SetEnabled(has && own);
            m_ReadOnly.text = !has ? "" : own ? "" : "This session belongs to another project (" + (SessionCatalog.Project(s.projectId)?.name ?? "?") + "). Open that project in Unity to continue it.";
            m_ReadOnly.style.display = has && !own ? DisplayStyle.Flex : DisplayStyle.None;
            m_Footer.text = "Uses the studio's Claude account" + (has ? " · " + SessionRunner.DescribeSettings(s) : "");

            if (!has)
            {
                m_Transcript.Clear();
                m_Blocks.Clear();
                var hint = new Label("Pick a session on the left, or press New Session.");
                hint.AddToClassList("ua-empty");
                m_Transcript.Add(hint);
                return;
            }

            bool nearBottom = m_Transcript.verticalScroller.highValue - m_Transcript.scrollOffset.y < 60;
            var groups = GroupTurns(s);
            if (groups.Count == 0)
            {
                m_Transcript.Clear();
                m_Blocks.Clear();
                var hint = new Label("Ask anything about this project, for example:\n" +
                                     "• \"Select the wall material\"\n" +
                                     "• \"Have I added too many lights to my scene?\"\n" +
                                     "• \"Why is this not being lit?\" (with the object selected)");
                hint.AddToClassList("ua-empty");
                m_Transcript.Add(hint);
                return;
            }
            if (m_Blocks.Count == 0 && m_Transcript.childCount > 0) m_Transcript.Clear();

            m_ItemElements.Clear();
            for (int g = 0; g < groups.Count; g++)
            {
                var sig = Signature(s, groups[g], running && g == groups.Count - 1, user);
                if (g < m_Blocks.Count && m_Blocks[g].signature == sig)
                {
                    RegisterItems(groups[g], m_Blocks[g].element);
                    continue;
                }
                var element = BuildGroup(s, groups[g], running && g == groups.Count - 1, user);
                if (g < m_Blocks.Count)
                {
                    int at = m_Transcript.IndexOf(m_Blocks[g].element);
                    m_Transcript.RemoveAt(at);
                    m_Transcript.Insert(at, element);
                    m_Blocks[g] = (sig, element);
                }
                else
                {
                    m_Transcript.Add(element);
                    m_Blocks.Add((sig, element));
                }
            }
            while (m_Blocks.Count > groups.Count)
            {
                m_Transcript.Remove(m_Blocks[m_Blocks.Count - 1].element);
                m_Blocks.RemoveAt(m_Blocks.Count - 1);
            }

            if (m_ScrollToHit && m_Hit != null && m_ItemElements.TryGetValue(m_Hit.ItemIndex, out var target))
            {
                m_ScrollToHit = false;
                m_Transcript.schedule.Execute(() => m_Transcript.ScrollTo(target)).StartingIn(30);
            }
            else if (running && nearBottom) ScrollToBottom();
        }

        static string EnsureChoice(DropdownField field, string value)
        {
            if (!field.choices.Contains(value)) field.choices = new List<string>(field.choices) { value };
            return value;
        }

        void ScrollToBottom() => m_Transcript.schedule.Execute(() => m_Transcript.scrollOffset = new Vector2(0, float.MaxValue)).StartingIn(20);

        void RegisterItems(List<int> group, VisualElement block)
        {
            // Item elements are tagged with their index when built.
            block.Query<VisualElement>(className: "ua-item").ForEach(e => { if (e.userData is int i) m_ItemElements[i] = e; });
        }

        /// <summary>Groups item indices: a user question with its reply items, or a standalone item.</summary>
        static List<List<int>> GroupTurns(SessionRecord s)
        {
            var groups = new List<List<int>>();
            List<int> current = null;
            for (int i = 0; i < s.items.Count; i++)
            {
                var item = s.items[i];
                if (item.kind == SessionSchema.KindUser)
                {
                    current = new List<int> { i };
                    groups.Add(current);
                }
                else if (current != null && !string.IsNullOrEmpty(item.turnId) && item.turnId == s.items[current[0]].id)
                {
                    current.Add(i);
                }
                else
                {
                    groups.Add(new List<int> { i });
                    current = null;
                }
            }
            return groups;
        }

        string Signature(SessionRecord s, List<int> group, bool running, AgentUserSettings user)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var i in group)
            {
                var item = s.items[i];
                sb.Append(item.id).Append(':').Append(item.text?.Length ?? 0).Append(':').Append(item.outcome).Append(':').Append(item.action).Append(';');
                if (item.stats != null) sb.Append(item.stats.outputTokens).Append(',').Append(item.stats.apiMs).Append(';');
                if (m_Hit != null && m_Hit.ItemIndex == i) sb.Append("hit").Append(m_Hit.MatchInItem).Append(m_Hit.Term);
            }
            sb.Append(running).Append(user.showStats).Append(m_Hit?.Term);
            return sb.ToString();
        }

        string HighlightFor(int itemIndex)
        {
            if (m_Hit == null) return null;
            // Highlight the hit's term in every item of this session; AI terms only where they were found.
            return m_Hit.ItemIndex == itemIndex || m_Hit.Term == null ? m_Hit.Term : Markdown.CountMatches(SessionSearch.VisibleText(m_Session.items[itemIndex]), m_Hit.Term) > 0 ? m_Hit.Term : null;
        }

        int CurrentMatchFor(int itemIndex) => m_Hit != null && m_Hit.ItemIndex == itemIndex ? m_Hit.MatchInItem : -1;

        VisualElement BuildGroup(SessionRecord s, List<int> group, bool running, AgentUserSettings user)
        {
            var first = s.items[group[0]];
            if (first.kind != SessionSchema.KindUser)
                return BuildStandalone(first, group[0]);

            var turn = new VisualElement();
            turn.AddToClassList("ua-turn");
            bool doIt = first.mode == SessionSchema.ModeDoIt;
            var colors = user.colors ?? new BlockColors();

            // Question block.
            var q = new VisualElement();
            q.AddToClassList("ua-question");
            q.AddToClassList("ua-item");
            q.userData = group[0];
            q.AddToClassList(doIt ? "ua-block-doit" : "ua-block-ask");
            q.style.backgroundColor = AgentUserSettings.ParseColor(doIt ? colors.questionDoIt : colors.questionAsk, new Color(0.24f, 0.56f, 0.85f, 0.2f));
            var qHead = new VisualElement();
            qHead.AddToClassList("ua-block-head");
            qHead.Add(new Image { image = SessionTreePane.IconTex(doIt ? "editicon.sml" : "scenevis_visible_hover") });
            var qText = new Label(Markdown.EscapeAndMarkPlain(first.text, HighlightFor(group[0]), CurrentMatchFor(group[0]))) { enableRichText = true };
            qText.AddToClassList("ua-question-text");
            qText.selection.isSelectable = true;
            qHead.Add(qText);
            q.Add(qHead);
            if (first.contextRefs != null && first.contextRefs.Count > 0)
            {
                var chips = new VisualElement();
                chips.AddToClassList("ua-chips");
                var label = new Label("Selection:");
                label.AddToClassList("ua-chips-label");
                label.tooltip = first.context;
                chips.Add(label);
                foreach (var r in first.contextRefs)
                {
                    var link = new MdLink
                    {
                        Kind = r.kind == "asset" ? LinkKind.Asset : LinkKind.GameObject,
                        Target = r.path,
                        Label = r.label,
                    };
                    chips.Add(MarkdownView.MakeChip(link));
                }
                q.Add(chips);
            }
            if (user.showStats) q.Add(Stats(QuestionStats(first)));
            turn.Add(q);

            // Reply block.
            var reply = new VisualElement();
            reply.AddToClassList("ua-reply");
            reply.AddToClassList(doIt ? "ua-block-doit" : "ua-block-ask");
            reply.style.backgroundColor = AgentUserSettings.ParseColor(doIt ? colors.replyDoIt : colors.replyAsk, new Color(0.24f, 0.56f, 0.85f, 0.08f));
            bool anyReply = false;
            for (int k = 1; k < group.Count; k++)
            {
                var idx = group[k];
                var item = s.items[idx];
                var element = BuildReplyItem(item, idx);
                if (element == null) continue;
                element.AddToClassList("ua-item");
                element.userData = idx;
                reply.Add(element);
                anyReply = true;
            }
            if (running)
            {
                var thinking = new Label("Thinking…");
                thinking.AddToClassList("ua-thinking");
                reply.Add(thinking);
                anyReply = true;
            }
            if (user.showStats && first.stats != null && first.stats.HasData) reply.Add(Stats(ReplyStats(first)));
            if (anyReply) turn.Add(reply);
            RegisterItems(group, turn);
            return turn;
        }

        VisualElement BuildReplyItem(SessionItem item, int idx)
        {
            switch (item.kind)
            {
                case SessionSchema.KindAssistant:
                    return new MarkdownView(item.text, RunDoIt, HighlightFor(idx), CurrentMatchFor(idx));
                case SessionSchema.KindActivity:
                {
                    var l = new Label(item.text);
                    l.AddToClassList("ua-activity");
                    return l;
                }
                case SessionSchema.KindError:
                    return ErrorBox(item);
                default:
                {
                    var l = new Label(item.text);
                    l.AddToClassList("ua-notice");
                    return l;
                }
            }
        }

        VisualElement BuildStandalone(SessionItem item, int idx)
        {
            VisualElement e;
            if (item.kind == SessionSchema.KindSetting)
            {
                var l = new Label(item.text);
                l.AddToClassList("ua-setting-change");
                l.AddToClassList(item.mode == SessionSchema.ModeDoIt ? "ua-setting-doit" : "ua-setting-ask");
                e = l;
            }
            else if (item.kind == SessionSchema.KindError) e = ErrorBox(item);
            else if (item.kind == SessionSchema.KindAssistant) e = new MarkdownView(item.text, RunDoIt, HighlightFor(idx), CurrentMatchFor(idx));
            else
            {
                var l = new Label(item.text);
                l.AddToClassList("ua-notice");
                e = l;
            }
            e.AddToClassList("ua-item");
            e.userData = idx;
            return e;
        }

        VisualElement ErrorBox(SessionItem item)
        {
            var box = new VisualElement();
            box.AddToClassList("ua-error-box");
            box.Add(new Label(item.text));
            var row = new VisualElement();
            row.AddToClassList("ua-error-actions");
            if (item.action == "key-setup") row.Add(new Button(() => KeySetupRequested?.Invoke()) { text = "Set up the key" });
            if (item.action == "sign-in") row.Add(new Button(ToolBootstrapper.SignInToUnity) { text = "Sign in to Unity (one time)" });
            if (!string.IsNullOrEmpty(item.details))
            {
                var details = item.details;
                row.Add(new Button(() => EditorGUIUtility.systemCopyBuffer = details) { text = "Copy details" });
            }
            box.Add(row);
            return box;
        }

        static Label Stats(string text)
        {
            var l = new Label(text);
            l.AddToClassList("ua-stats");
            return l;
        }

        static string QuestionStats(SessionItem q)
        {
            var parts = new List<string>();
            var t = SessionSchema.ParseTime(q.time);
            if (t != DateTime.MinValue) parts.Add(t.ToLocalTime().ToString(t.ToLocalTime().Date == DateTime.Today ? "HH:mm" : "d MMM HH:mm", CultureInfo.CurrentCulture));
            parts.Add(q.mode == SessionSchema.ModeDoIt ? "Do it" : "Ask");
            parts.Add(string.IsNullOrEmpty(q.model) ? "default model" : q.model);
            if (!string.IsNullOrEmpty(q.effort)) parts.Add(q.effort + " effort");
            if (q.stats != null && q.stats.inputTokens >= 0)
            {
                var cached = q.stats.cacheReadTokens;
                parts.Add(Markdown.FormatTokens(q.stats.TotalInput) + " tokens in" + (cached > 0 ? " (" + Markdown.FormatTokens(cached) + " cached)" : ""));
            }
            return string.Join(" · ", parts);
        }

        static string ReplyStats(SessionItem q)
        {
            var st = q.stats;
            var parts = new List<string>();
            if (st.apiMs >= 0) parts.Add("API " + (st.apiMs / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "s");
            if (st.durationMs >= 0) parts.Add("total " + (st.durationMs / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "s");
            if (st.outputTokens >= 0) parts.Add(Markdown.FormatTokens(st.outputTokens) + " tokens out");
            if (st.agentTurns > 1) parts.Add(st.agentTurns + " steps");
            if (st.costUsd >= 0) parts.Add("$" + st.costUsd.ToString("0.0000", CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(q.outcome) && q.outcome != "complete" && q.outcome != "running") parts.Add(q.outcome);
            return string.Join(" · ", parts);
        }

        void AnimateThinking()
        {
            var t = m_Transcript.Q<Label>(className: "ua-thinking");
            if (t != null) t.text = "Thinking" + new string('.', (int)(EditorApplication.timeSinceStartup * 3) % 4);
        }
    }
}
