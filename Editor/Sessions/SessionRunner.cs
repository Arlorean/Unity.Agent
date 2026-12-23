using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;

namespace UnityAgent
{
    /// <summary>
    /// Runs Claude for any number of sessions at once (one run per session). Each run is a detached
    /// process writing to files in the session folder, so it survives script reloads and Editor
    /// restarts; on load we re-attach to every run that is still going and finish the ones that ended.
    /// After a reboot a session simply continues with `claude --resume`.
    /// </summary>
    [InitializeOnLoad]
    public static class SessionRunner
    {
        sealed class Live
        {
            public SessionRecord session;
            public ClaudeRun run;
            public SessionItem turn;
            public RunProgress progress;
            public readonly HashSet<string> streamed = new HashSet<string>();
            public ResultEvent result;
            public double resultAt = -1;
            public string lastAssistantError;
            public string lastToolError;
            public bool stopRequested;
            public bool foundDeadOnRecovery;
            public double nextAliveCheck;
        }

        static readonly Dictionary<string, Live> s_Live = new Dictionary<string, Live>();
        static bool s_InitChecked;
        const string InitCheckedKey = "UnityAgent.InitChecked";

        /// <summary>Set when Claude rejected the key; the window then shows key setup.</summary>
        public static bool KeyRejected { get; set; }

        /// <summary>Raised on the main thread with the id of the session that changed.</summary>
        public static event Action<string> SessionChanged;

        static SessionRunner()
        {
            SessionCatalog.IsLive = id => s_Live.ContainsKey(id);
            // Batch-mode Editors (CI, test runs) don't run sessions or touch the shared store.
            if (UnityEngine.Application.isBatchMode) return;
            s_InitChecked = SessionState.GetBool(InitCheckedKey, false);
            EditorApplication.update += PumpAll;
            EditorApplication.delayCall += Recover;
        }

        public static bool IsRunning(string sessionId) => sessionId != null && s_Live.ContainsKey(sessionId);
        public static int RunningCount => s_Live.Count;

        /// <summary>What a running session is doing, for example "Waiting for Claude… 12s"; null when it isn't running.</summary>
        public static string ProgressText(string sessionId) =>
            sessionId != null && s_Live.TryGetValue(sessionId, out var live) ? live.progress.Describe(DateTime.UtcNow) : null;

        static RunProgress NewProgress(ClaudeRun run) => new RunProgress(new DateTime(run.Record.startTimeUtcTicks, DateTimeKind.Utc));

        // ---------------- recovery ----------------

        static void Recover()
        {
#if UNITY_EDITOR_WIN
            SessionCatalog.EnsureLoaded();
            foreach (var s in SessionCatalog.Sessions(SessionCatalog.CurrentProjectId).ToList())
            {
                var dir = SessionStore.SessionDir(s.projectId, s.id);
                var run = ClaudeRun.TryRecover(dir);
                if (run == null)
                {
                    if (s.state == SessionSchema.StateRunning)
                    {
                        // Recorded as running but nothing to re-attach to: the run was lost.
                        s.state = SessionSchema.StateInterrupted;
                        SessionCatalog.Save(s, touch: false);
                    }
                    continue;
                }
                AssistantLog.Info($"Re-attaching session {s.id} to run {run.Record.runId}");
                // Rebuild this turn from the start of the output file.
                if (s.items.Count > run.Record.entryCountAtStart)
                    s.items.RemoveRange(run.Record.entryCountAtStart, s.items.Count - run.Record.entryCountAtStart);
                var live = new Live
                {
                    session = s,
                    run = run,
                    progress = NewProgress(run),
                    turn = s.items.LastOrDefault(i => i.kind == SessionSchema.KindUser && i.id == run.Record.turnId)
                           ?? s.items.LastOrDefault(i => i.kind == SessionSchema.KindUser),
                };
                live.foundDeadOnRecovery = !run.IsProcessAlive();
                s_Live[s.id] = live;
                s.state = SessionSchema.StateRunning;
                Pump(live);
            }
#endif
        }

        // ---------------- actions ----------------

        public static bool CanSend(SessionRecord s, out string reason)
        {
            reason = null;
            if (s == null) { reason = "Pick or start a session first."; return false; }
            if (s.projectId != SessionCatalog.CurrentProjectId) { reason = "This session belongs to another project. Open that project to continue it."; return false; }
            if (IsRunning(s.id)) { reason = "Still working on the last question."; return false; }
            if (ToolBootstrapper.ClaudeExe == null) { reason = "AI tools are still being set up."; return false; }
            if (!WindowsCredentialStore.HasKey) { reason = "No key set up yet."; return false; }
            return true;
        }

        /// <summary>Sends a question. <paramref name="selection"/> may be null (nothing selected).</summary>
        public static void Send(SessionRecord s, string userText, SelectionContext.Snapshot selection)
        {
            if (string.IsNullOrWhiteSpace(userText)) return;
            var context = SelectionContext.HasItems(selection) ? SelectionContext.Format(selection) : string.Empty;
            Ask(s, userText, context, context.Length > 0 ? SelectionContext.Refs(selection) : new List<ContextRef>());
        }

        /// <summary>True when <paramref name="turnId"/> is the session's latest question and it can be sent again.</summary>
        public static bool CanTryAgain(SessionRecord s, string turnId) =>
            LastQuestion(s) is SessionItem last && last.id == turnId && CanSend(s, out _);

        /// <summary>Sends the session's latest question again, with the context it had, as a new question.</summary>
        public static void TryAgain(SessionRecord s)
        {
            var question = LastQuestion(s);
            if (question == null) return;
            Ask(s, question.text, question.context, question.contextRefs);
        }

        static SessionItem LastQuestion(SessionRecord s) => s?.items.LastOrDefault(i => i.kind == SessionSchema.KindUser);

        static void Ask(SessionRecord s, string userText, string context, List<ContextRef> contextRefs)
        {
            if (!CanSend(s, out var reason))
            {
                AddItem(s, SessionSchema.KindNotice, reason);
                SessionCatalog.Save(s, touch: false);
                Raise(s);
                return;
            }

            var mode = s.Mode;
            if (mode == AssistantMode.DoIt && !AssistantSettings.Instance.offerDoItMode)
            {
                mode = AssistantMode.Ask;
                s.mode = SessionSchema.ModeAsk;
            }

            var user = new SessionItem
            {
                id = NewItemId(),
                kind = SessionSchema.KindUser,
                time = SessionSchema.Now(),
                text = userText.Trim(),
                mode = SessionSchema.ToMode(mode),
                model = ModelCatalog.RunId(EffectiveModel(s)),
                effort = EffectiveEffort(s),
                context = context,
                contextRefs = contextRefs,
                outcome = "running",
            };
            user.turnId = user.id;
            s.items.Add(user);
            if (string.IsNullOrWhiteSpace(s.title)) s.title = MakeTitle(user.text);

            string key = null;
            try
            {
                if (!WindowsCredentialStore.TryGet(out key)) throw new InvalidOperationException("No key");
                var project = AssistantSettings.Instance;
                var request = new ClaudeRunRequest
                {
                    UserText = user.text,
                    Mode = mode,
                    SessionId = string.IsNullOrEmpty(s.agentSessionId) ? null : s.agentSessionId,
                    Context = context,
                    UnsavedPaths = SelectionContext.UnsavedPaths(),
                    Model = ModelCatalog.RunId(EffectiveModel(s)),
                    Effort = EffectiveEffort(s),
                    MaxTurns = project.maxTurns,
                    UseMcp = AgentUserSettings.Instance.useMcp,
                    McpServers = ProjectMcpServers(),
                };
                var unityBin = ToolBootstrapper.UnityCliExe != null ? Path.GetDirectoryName(ToolBootstrapper.UnityCliExe) : null;
                var dir = SessionStore.SessionDir(s.projectId, s.id);
                var run = ClaudeRun.Start(request, ToolBootstrapper.ClaudeExe, key, unityBin, dir, s.items.Count, user.id);
                s_Live[s.id] = new Live { session = s, run = run, turn = user, progress = NewProgress(run) };
                s.state = SessionSchema.StateRunning;
            }
            catch (Exception ex)
            {
                AssistantLog.Error("Couldn't start Claude", ex);
                user.outcome = "error";
                AddError(s, user.id, "Something went wrong. Please tell " + AssistantPaths.SupportContact + ".", ex.ToString(), "");
                s.state = SessionSchema.StateError;
            }
            finally
            {
                key = null;
            }
            SessionCatalog.Save(s);
            Raise(s);
        }

        public static void Stop(SessionRecord s)
        {
            if (s == null || !s_Live.TryGetValue(s.id, out var live)) return;
            live.stopRequested = true;
            AssistantLog.Info("Stop requested for session " + s.id);
            live.run.Kill();
            Finish(live, stopped: true);
        }

        /// <summary>
        /// Changes the mode, model or effort used from the next message on. The change is recorded in the
        /// history at this point; earlier turns keep the settings they ran with. Pass null to leave a value as is.
        /// </summary>
        public static void ChangeSettings(SessionRecord s, string mode, string model, string effort)
        {
            var parts = new List<string>();
            if (mode != null && mode != s.mode) { s.mode = mode; parts.Add(mode == SessionSchema.ModeDoIt ? "Do it mode" : "Ask mode"); }
            if (model != null && model != s.model) { s.model = model; parts.Add("model: " + model); }
            if (effort != null && effort != s.effort) { s.effort = effort; parts.Add("effort: " + effort); }
            // Effort levels depend on the model; fall back to the default if the new model lacks the current one.
            var efforts = ModelCatalog.EffortsFor(EffectiveModel(s));
            if (!efforts.Contains(EffectiveEffort(s))) s.effort = efforts.Contains(AgentUserSettings.Instance.DefaultEffort) ? AgentUserSettings.Instance.DefaultEffort : efforts.LastOrDefault() ?? "";
            if (parts.Count == 0) return;

            if (!SessionCatalog.IsDraft(s))
            {
                // Collapse consecutive setting changes into one line.
                var last = s.items.LastOrDefault();
                var item = last != null && last.kind == SessionSchema.KindSetting ? last : null;
                if (item == null)
                {
                    item = new SessionItem { id = NewItemId(), kind = SessionSchema.KindSetting };
                    s.items.Add(item);
                }
                item.time = SessionSchema.Now();
                item.mode = s.mode;
                item.model = s.model;
                item.effort = s.effort;
                item.text = "From here on: " + DescribeSettings(s);
                SessionCatalog.Save(s, touch: false);
            }
            Raise(s);
        }

        public static string DescribeSettings(SessionRecord s) =>
            (s.Mode == AssistantMode.DoIt ? "Do it" : "Ask") + " · " + ModelCatalog.DisplayName(EffectiveModel(s)) + " · " + ModelCatalog.Capitalize(EffectiveEffort(s)) + " effort";

        /// <summary>The session's model, or the user's default when it has none (older sessions).</summary>
        public static string EffectiveModel(SessionRecord s) => string.IsNullOrWhiteSpace(s?.model) ? AgentUserSettings.Instance.DefaultModel : s.model.Trim();

        /// <summary>The session's effort, or the user's default when it has none.</summary>
        public static string EffectiveEffort(SessionRecord s) => string.IsNullOrWhiteSpace(s?.effort) ? AgentUserSettings.Instance.DefaultEffort : s.effort;

        /// <summary>After a key is validated and stored: removes old "key isn't working" messages.</summary>
        public static void OnKeySaved()
        {
            KeyRejected = false;
            foreach (var s in SessionCatalog.Sessions(SessionCatalog.CurrentProjectId).ToList())
            {
                int removed = s.items.RemoveAll(i => i.kind == SessionSchema.KindError && i.action == "key-setup");
                if (removed > 0)
                {
                    if (s.state == SessionSchema.StateError) s.state = SessionSchema.StateIdle;
                    SessionCatalog.Save(s, touch: false, raise: false);
                }
            }
            SessionCatalog.RaiseChanged();
        }

        // ---------------- pumping ----------------

        static void PumpAll()
        {
            if (s_Live.Count == 0) return;
            foreach (var live in s_Live.Values.ToList()) Pump(live);
        }

        static void Pump(Live live)
        {
            var events = live.run.ReadNewEvents();
            if (events.Count > 0)
            {
                foreach (var e in events) Apply(live, e);
                Raise(live.session);
            }

            if (live.result != null)
            {
                if (EditorApplication.timeSinceStartup - live.resultAt > 0.5 || !live.run.IsProcessAlive())
                    Finish(live, stopped: false);
                return;
            }

            if (!live.foundDeadOnRecovery)
            {
                if (EditorApplication.timeSinceStartup < live.nextAliveCheck) return;
                live.nextAliveCheck = EditorApplication.timeSinceStartup + 0.5;
                if (live.run.IsProcessAlive()) return;
            }
            foreach (var e in live.run.ReadRemainingEvents()) Apply(live, e);
            Finish(live, stopped: live.stopRequested);
        }

        static void Apply(Live live, StreamEvent e)
        {
            var s = live.session;
            live.progress.Apply(e, DateTime.UtcNow);
            switch (e)
            {
                case InitEvent init:
                    if (!string.IsNullOrEmpty(init.SessionId)) s.agentSessionId = init.SessionId;
                    AssistantLog.Info($"Claude init: version {init.Version}, model {init.Model}, key source {init.ApiKeySource}, plugins [{string.Join(", ", init.Plugins.ConvertAll(p => p.Source ?? p.Name))}]");
                    if (!s_InitChecked)
                    {
                        s_InitChecked = true;
                        SessionState.SetBool(InitCheckedKey, true);
                        if (!init.HasUnityPlugin)
                        {
                            AssistantLog.Warn("Unity plugin is not loaded in Claude Code; scheduling a re-check.");
                            ToolBootstrapper.RequestPluginRecheck();
                        }
                    }
                    break;

                case TextDeltaEvent delta when !delta.IsSubagent:
                    if (!string.IsNullOrEmpty(delta.MessageId)) live.streamed.Add(delta.MessageId);
                    AppendAssistantText(live, delta.MessageId, delta.Text);
                    break;

                case AssistantMessageEvent msg when !msg.IsSubagent:
                    if (msg.Error != null)
                    {
                        live.lastAssistantError = msg.Error;
                        AssistantLog.Warn("Claude reported " + msg.Error + ": " + msg.Text);
                        break;
                    }
                    if (!string.IsNullOrEmpty(msg.Text) && (msg.MessageId == null || !live.streamed.Contains(msg.MessageId)))
                        AppendAssistantText(live, msg.MessageId, msg.Text);
                    break;

                case ToolUseEvent tool:
                    if (!string.IsNullOrEmpty(tool.Summary))
                    {
                        var last = s.items.LastOrDefault();
                        if (!(last != null && last.kind == SessionSchema.KindActivity && last.text == tool.Summary))
                            AddItem(s, SessionSchema.KindActivity, tool.Summary, live.turn?.id);
                    }
                    break;

                case ToolResultEvent result:
                    if (!result.Ok) live.lastToolError = result.Snippet;
                    break;

                case ApiRetryEvent retry:
                    AssistantLog.Warn($"Claude API retry {retry.Attempt} of {retry.MaxRetries}: {retry.Error}, " +
                                      (retry.NoResponse ? "no reply" : retry.IsConnectionProblem ? "couldn't connect" : "HTTP " + retry.HttpStatus));
                    if (retry.Error == "billing_error" || retry.Error == "authentication_failed") live.lastAssistantError = retry.Error;
                    break;

                case ResultEvent res:
                    live.result = res;
                    live.resultAt = EditorApplication.timeSinceStartup;
                    if (!string.IsNullOrEmpty(res.SessionId)) s.agentSessionId = res.SessionId;
                    if (live.turn != null)
                    {
                        var st = live.turn.stats ?? (live.turn.stats = new TurnStats());
                        st.inputTokens = res.InputTokens;
                        st.outputTokens = res.OutputTokens;
                        st.cacheReadTokens = res.CacheReadTokens;
                        st.cacheCreationTokens = res.CacheCreationTokens;
                        st.apiMs = res.ApiMs;
                        st.durationMs = res.DurationMs;
                        st.costUsd = res.CostUsd ?? -1;
                        st.agentTurns = res.NumTurns;
                    }
                    if (res.PermissionDenials > 0) AssistantLog.Info($"Run had {res.PermissionDenials} permission denial(s)");
                    break;
            }
        }

        static void AppendAssistantText(Live live, string messageId, string text)
        {
            var s = live.session;
            var last = s.items.LastOrDefault();
            if (last != null && last.kind == SessionSchema.KindAssistant && last.messageId == (messageId ?? ""))
                last.text += text;
            else
                s.items.Add(new SessionItem { id = NewItemId(), kind = SessionSchema.KindAssistant, time = SessionSchema.Now(), turnId = live.turn?.id ?? "", text = text, messageId = messageId ?? "" });
        }

        static void Finish(Live live, bool stopped)
        {
            var s = live.session;
            if (!s_Live.Remove(s.id)) return;
            live.run.ClearRecord();
            var turn = live.turn;

            if (stopped)
            {
                AddItem(s, SessionSchema.KindNotice, "Stopped.", turn?.id);
                if (turn != null) turn.outcome = "stopped";
                s.state = SessionSchema.StateIdle;
            }
            else if (live.result == null && live.foundDeadOnRecovery)
            {
                AddItem(s, SessionSchema.KindNotice, "This answer was cut off because Unity or Windows closed while it was running. Send a message to carry on.", turn?.id);
                if (turn != null) turn.outcome = "interrupted";
                s.state = SessionSchema.StateInterrupted;
            }
            else if (live.result == null || live.result.IsError)
            {
                ReportFailure(live);
                if (turn != null) turn.outcome = "error";
                s.state = SessionSchema.StateError;
            }
            else
            {
                KeyRejected = false;
                if (!HasAssistantText(s, turn) && !string.IsNullOrEmpty(live.result.ResultText))
                    s.items.Add(new SessionItem { id = NewItemId(), kind = SessionSchema.KindAssistant, time = SessionSchema.Now(), turnId = turn?.id ?? "", text = live.result.ResultText });
                if (ErrorClassifier.IsUnitySignInProblem(live.lastToolError))
                {
                    AddError(s, turn?.id, "To look at the Editor directly, the assistant needs you to sign in to Unity once.", "Last tool error: " + AssistantLog.Redact(live.lastToolError), "sign-in");
                    ToolBootstrapper.RequestAuthRecheck();
                }
                if (turn != null) turn.outcome = "complete";
                s.state = ReplyAsksUser(s, turn) ? SessionSchema.StateWaiting : SessionSchema.StateIdle;
                AddDenialNotice(s, turn, live.result);
            }

            AssistantLog.Info($"Session {s.id} run {live.run.Record.runId} finished (stopped={stopped}, result={(live.result == null ? "none" : live.result.Subtype)}, state={s.state})");
            SessionCatalog.Save(s);
            Raise(s);
        }

        /// <summary>A short note when Claude Code refused some commands, with the exact commands for "Copy details".</summary>
        static void AddDenialNotice(SessionRecord s, SessionItem turn, ResultEvent result)
        {
            if (result == null || result.Denials.Count == 0) return;
            int n = result.Denials.Count;
            var text = (n == 1 ? "1 command the assistant tried isn't allowed" : n + " commands the assistant tried aren't allowed") +
                       ", so " + (n == 1 ? "it was" : "they were") + " skipped.";
            s.items.Add(new SessionItem
            {
                id = NewItemId(), kind = SessionSchema.KindError, time = SessionSchema.Now(), turnId = turn?.id ?? "",
                text = text,
                details = AssistantLog.Redact("Blocked by the assistant's permission rules:" + Environment.NewLine + string.Join(Environment.NewLine + Environment.NewLine, result.Denials)),
                action = "blocked",
            });
            AssistantLog.Info("Blocked commands: " + AssistantLog.Redact(string.Join(" | ", result.Denials)));
        }

        static bool HasAssistantText(SessionRecord s, SessionItem turn) =>
            s.items.Any(i => i.kind == SessionSchema.KindAssistant && (turn == null || i.turnId == turn.id) && !string.IsNullOrWhiteSpace(i.text));

        static readonly Regex s_DoItLink = new Regex(@"\]\(\s*<?doit:", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>
        /// "Waiting on you": the reply ends by asking a question, or offers a Do it action.
        /// </summary>
        public static bool ReplyAsksUser(SessionRecord s, SessionItem turn)
        {
            var text = string.Join("\n", s.items.Where(i => i.kind == SessionSchema.KindAssistant && (turn == null || i.turnId == turn.id)).Select(i => i.text));
            return ReplyAsksUser(text);
        }

        public static bool ReplyAsksUser(string replyMarkdown)
        {
            if (string.IsNullOrWhiteSpace(replyMarkdown)) return false;
            if (s_DoItLink.IsMatch(replyMarkdown)) return true;
            var lines = replyMarkdown.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            if (lines.Count == 0) return false;
            var lastLine = lines[lines.Count - 1].TrimEnd('*', '_', ')', '"', '\'', ' ');
            return lastLine.EndsWith("?");
        }

        static void ReportFailure(Live live)
        {
            var s = live.session;
            var err = live.run.ReadErrLog();
            var details = new StringBuilder();
            details.AppendLine("Session: " + s.id + ", run: " + live.run.Record.runId);
            if (live.result != null)
            {
                details.AppendLine("Result subtype: " + live.result.Subtype + ", is_error: " + live.result.IsError);
                if (!string.IsNullOrEmpty(live.result.ResultText)) details.AppendLine("Result: " + live.result.ResultText);
                foreach (var e in live.result.Errors) details.AppendLine("Error: " + e);
            }
            else details.AppendLine("The run ended without a result.");
            if (live.lastAssistantError != null) details.AppendLine("Assistant error: " + live.lastAssistantError);
            if (!string.IsNullOrEmpty(err)) details.AppendLine("stderr: " + err.Trim());
            var detailText = AssistantLog.Redact(details.ToString());
            AssistantLog.Error("Claude run failed:\n" + detailText);

            var turnId = live.turn?.id;
            switch (ErrorClassifier.Classify(live.result, live.lastAssistantError, err, live.lastToolError, live.progress.Trouble))
            {
                case FailureKind.BadKey:
                    KeyRejected = true;
                    AddError(s, turnId, "The AI key isn't working any more. Please set it up again (ask " + AssistantPaths.SupportContact + " if you don't have it).", detailText, "key-setup");
                    break;
                case FailureKind.OutOfCredit:
                    AddError(s, turnId, "The AI budget for this month has run out. Please tell " + AssistantPaths.SupportContact + ".", detailText, "");
                    break;
                case FailureKind.UnitySignIn:
                    AddError(s, turnId, "The assistant needs you to sign in to Unity once before it can look at the Editor.", detailText, "sign-in");
                    break;
                case FailureKind.MaxTurns:
                    AddError(s, turnId, "That question took too many steps, so I stopped. Try asking something smaller.", detailText, "");
                    break;
                case FailureKind.NoConnection:
                    AddError(s, turnId, "Couldn't reach Claude. Check that other websites load, and turn off any VPN, then try again.", detailText, SessionSchema.ActionTryAgain);
                    break;
                case FailureKind.Busy:
                    AddError(s, turnId, "Claude is too busy to answer right now. Wait a few minutes, then try again.", detailText, SessionSchema.ActionTryAgain);
                    break;
                default:
                    AddError(s, turnId, "Something went wrong. Please tell " + AssistantPaths.SupportContact + ".", detailText, "");
                    break;
            }
        }

        // ---------------- helpers ----------------

        /// <summary>Server names in the project's .mcp.json (empty if there is none).</summary>
        public static List<string> ProjectMcpServers()
        {
            var names = new List<string>();
            try
            {
                var path = Path.Combine(AssistantPaths.ProjectRoot, ".mcp.json");
                if (File.Exists(path) && Json.TryParse(File.ReadAllText(path), out var root))
                {
                    var servers = Json.Obj(root, "mcpServers");
                    if (servers != null) names.AddRange(servers.Keys);
                }
            }
            catch (Exception ex) { AssistantLog.Warn("Couldn't read .mcp.json: " + ex.Message); }
            return names;
        }

        public static string MakeTitle(string text)
        {
            var line = (text ?? "").Replace("\r", "").Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "New session";
            return line.Length > 60 ? line.Substring(0, 57).TrimEnd() + "…" : line;
        }

        static string NewItemId() => Guid.NewGuid().ToString("N").Substring(0, 12);

        static void AddItem(SessionRecord s, string kind, string text, string turnId = null) =>
            s.items.Add(new SessionItem { id = NewItemId(), kind = kind, time = SessionSchema.Now(), text = text ?? "", turnId = turnId ?? "" });

        static void AddError(SessionRecord s, string turnId, string text, string details, string action) =>
            s.items.Add(new SessionItem { id = NewItemId(), kind = SessionSchema.KindError, time = SessionSchema.Now(), turnId = turnId ?? "", text = text, details = details ?? "", action = action ?? "" });

        static void Raise(SessionRecord s)
        {
            try { SessionChanged?.Invoke(s.id); }
            catch (Exception ex) { AssistantLog.Error("Window update failed", ex); }
        }
    }

    public enum FailureKind { Other, BadKey, OutOfCredit, UnitySignIn, MaxTurns, NoConnection, Busy }

    /// <summary>Turns technical failure signals into one of a few plain-language cases.</summary>
    public static class ErrorClassifier
    {
        /// <param name="trouble">The API problem the run ended on (<see cref="RunProgress.Trouble"/>), or null.</param>
        public static FailureKind Classify(ResultEvent result, string assistantError, string stderr, string lastToolError, ApiRetryEvent trouble = null)
        {
            var all = new StringBuilder();
            if (result != null)
            {
                all.Append(result.ResultText).Append('\n');
                foreach (var e in result.Errors) all.Append(e).Append('\n');
            }
            all.Append(assistantError).Append('\n').Append(stderr);
            var text = all.ToString().ToLowerInvariant();

            if (assistantError == "billing_error" || text.Contains("credit balance") || text.Contains("billing_error") || text.Contains("spend limit") || text.Contains("spend_limit"))
                return FailureKind.OutOfCredit;
            if (assistantError == "authentication_failed" || text.Contains("invalid api key") || text.Contains("invalid x-api-key") || text.Contains("authentication_error") || text.Contains("authentication_failed"))
                return FailureKind.BadKey;
            if (result != null && result.Subtype == "error_max_turns")
                return FailureKind.MaxTurns;
            if (trouble != null && trouble.IsConnectionProblem) return FailureKind.NoConnection;
            if (trouble != null && trouble.HttpStatus >= 500) return FailureKind.Busy;
            if (IsUnitySignInProblem(lastToolError))
                return FailureKind.UnitySignIn;
            return FailureKind.Other;
        }

        public static bool IsUnitySignInProblem(string toolError)
        {
            var tool = (toolError ?? string.Empty).ToLowerInvariant();
            return tool.Contains("unity auth login") || tool.Contains("not_signed_in") || tool.Contains("not signed in") || tool.Contains("session_expired");
        }
    }
}
