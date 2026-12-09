using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;

namespace UnityAgent
{
    /// <summary>
    /// Owns the conversation and the active Claude run. Lives across domain reloads by
    /// persisting to disk and re-attaching to the running process on load.
    /// </summary>
    [InitializeOnLoad]
    public static class AssistantSession
    {
        public static ConversationData Data { get; private set; }
        public static ClaudeRun CurrentRun { get; private set; }
        public static bool IsRunning => CurrentRun != null;

        /// <summary>Set when Claude rejected the key; the window then shows key setup.</summary>
        public static bool KeyRejected { get; set; }

        /// <summary>Raised on the main thread whenever the transcript or run state changes.</summary>
        public static event Action Changed;

        static readonly HashSet<string> s_StreamedMessageIds = new HashSet<string>();
        static bool s_InitCheckedThisSession;
        static double s_NextAliveCheck;
        static double s_ResultSeenAt = -1;
        static ResultEvent s_Result;
        static string s_LastAssistantError;
        static string s_LastToolSnippet;
        static bool s_StopRequested;

        const string InitCheckedKey = "UnityAgent.InitChecked";

        static AssistantSession()
        {
            Data = ConversationStore.Load();
            s_InitCheckedThisSession = SessionState.GetBool(InitCheckedKey, false);
            EditorApplication.update += Update;
            EditorApplication.delayCall += Recover;
        }

        static void Recover()
        {
            var run = ClaudeRun.TryRecover();
            if (run == null) return;
            AssistantLog.Info($"Re-attaching to run {run.Record.runId} (pid {run.Record.pid}) after reload");
            CurrentRun = run;
            // Rebuild this turn's part of the transcript from the start of the output file.
            if (Data.entries.Count > run.Record.entryCountAtStart)
                Data.entries.RemoveRange(run.Record.entryCountAtStart, Data.entries.Count - run.Record.entryCountAtStart);
            ResetTurnState();
            Pump();
            RaiseChanged();
        }

        static void ResetTurnState()
        {
            s_StreamedMessageIds.Clear();
            s_ResultSeenAt = -1;
            s_Result = null;
            s_LastAssistantError = null;
            s_LastToolSnippet = null;
            s_StopRequested = false;
        }

        // ---------------- public actions ----------------

        public static bool CanSend(out string reason)
        {
            reason = null;
            if (IsRunning) { reason = "Still working on the last question."; return false; }
            if (ToolBootstrapper.ClaudeExe == null) { reason = "AI tools are still being set up."; return false; }
            if (!WindowsCredentialStore.HasKey) { reason = "No key set up yet."; return false; }
            return true;
        }

        public static void Send(string userText, AssistantMode mode)
        {
            if (string.IsNullOrWhiteSpace(userText)) return;
            if (!CanSend(out var reason))
            {
                AddEntry(EntryKind.Notice, reason);
                return;
            }

            var settings = AssistantSettings.Instance;
            if (mode == AssistantMode.DoIt && !settings.offerDoItMode) mode = AssistantMode.Ask;
            Data.mode = mode;

            AddEntry(EntryKind.User, userText.Trim(), mode: mode);
            ResetTurnState();

            string key = null;
            try
            {
                if (!WindowsCredentialStore.TryGet(out key)) throw new InvalidOperationException("No key");
                var request = new ClaudeRunRequest
                {
                    UserText = userText.Trim(),
                    Mode = mode,
                    SessionId = string.IsNullOrEmpty(Data.sessionId) ? null : Data.sessionId,
                    Context = SelectionContext.Build(mode),
                    Model = settings.model,
                    MaxTurns = settings.maxTurns,
                };
                var unityBin = ToolBootstrapper.UnityCliExe != null ? Path.GetDirectoryName(ToolBootstrapper.UnityCliExe) : null;
                CurrentRun = ClaudeRun.Start(request, ToolBootstrapper.ClaudeExe, key, unityBin, Data.entries.Count);
                ConversationStore.Save(Data);
            }
            catch (Exception ex)
            {
                AssistantLog.Error("Couldn't start Claude", ex);
                CurrentRun = null;
                AddError("Something went wrong. Please tell " + AssistantPaths.SupportContact + ".", ex.ToString(), EntryAction.CopyDetails);
            }
            finally
            {
                key = null;
            }
            RaiseChanged();
        }

        public static void Stop()
        {
            if (CurrentRun == null) return;
            s_StopRequested = true;
            AssistantLog.Info("Stop requested for run " + CurrentRun.Record.runId);
            CurrentRun.Kill();
            Finish(stopped: true);
        }

        public static void NewConversation()
        {
            if (IsRunning) Stop();
            Data = new ConversationData { mode = AssistantMode.Ask };
            ConversationStore.Save(Data);
            RaiseChanged();
        }

        /// <summary>
        /// Called after a key is validated and stored. Earlier "key isn't working" errors would otherwise
        /// remain the last thing in the transcript and make the new key look broken.
        /// </summary>
        public static void OnKeySaved()
        {
            KeyRejected = false;
            bool hadKeyError = false;
            foreach (var e in Data.entries)
            {
                if (e.action != EntryAction.KeySetup) continue;
                e.action = EntryAction.None;
                hadKeyError = true;
            }
            if (hadKeyError || Data.entries.Count > 0)
                Data.entries.Add(new TranscriptEntry { kind = EntryKind.Notice, text = "The AI key is set up and working. You can ask your question now.", mode = Data.mode });
            ConversationStore.Save(Data);
            RaiseChanged();
        }

        public static void SetMode(AssistantMode mode)
        {
            Data.mode = mode;
            ConversationStore.Save(Data);
            RaiseChanged();
        }

        // ---------------- run pumping ----------------

        static void Update()
        {
            if (CurrentRun == null) return;
            Pump();
        }

        static void Pump()
        {
            var run = CurrentRun;
            if (run == null) return;

            var events = run.ReadNewEvents();
            if (events.Count > 0)
            {
                foreach (var e in events) Apply(e);
                RaiseChanged();
            }

            if (s_Result != null)
            {
                // The result is in; give the process a moment to exit, then finish regardless.
                if (EditorApplication.timeSinceStartup - s_ResultSeenAt > 0.5 || !run.IsProcessAlive())
                    Finish(stopped: false);
                return;
            }

            if (EditorApplication.timeSinceStartup < s_NextAliveCheck) return;
            s_NextAliveCheck = EditorApplication.timeSinceStartup + 0.5;
            if (!run.IsProcessAlive())
            {
                foreach (var e in run.ReadRemainingEvents()) Apply(e);
                Finish(stopped: s_StopRequested);
            }
        }

        static void Apply(StreamEvent e)
        {
            switch (e)
            {
                case InitEvent init:
                    if (!string.IsNullOrEmpty(init.SessionId)) Data.sessionId = init.SessionId;
                    AssistantLog.Info($"Claude init: version {init.Version}, model {init.Model}, key source {init.ApiKeySource}, plugins [{string.Join(", ", init.Plugins.ConvertAll(p => p.Source ?? p.Name))}]");
                    if (!s_InitCheckedThisSession)
                    {
                        s_InitCheckedThisSession = true;
                        SessionState.SetBool(InitCheckedKey, true);
                        if (!init.HasUnityPlugin)
                        {
                            AssistantLog.Warn("Unity plugin is not loaded in Claude Code; scheduling a re-check.");
                            ToolBootstrapper.RequestPluginRecheck();
                        }
                    }
                    break;

                case TextDeltaEvent delta when !delta.IsSubagent:
                    if (!string.IsNullOrEmpty(delta.MessageId)) s_StreamedMessageIds.Add(delta.MessageId);
                    AppendAssistantText(delta.MessageId, delta.Text);
                    break;

                case AssistantMessageEvent msg when !msg.IsSubagent:
                    if (msg.Error != null)
                    {
                        // Error messages ("Invalid API key · Fix external API key") are technical; the
                        // friendly version is added when the run finishes.
                        s_LastAssistantError = msg.Error;
                        AssistantLog.Warn("Claude reported " + msg.Error + ": " + msg.Text);
                        break;
                    }
                    // Text already streamed via deltas is not added twice.
                    if (!string.IsNullOrEmpty(msg.Text) && (msg.MessageId == null || !s_StreamedMessageIds.Contains(msg.MessageId)))
                        AppendAssistantText(msg.MessageId, msg.Text);
                    break;

                case ToolUseEvent tool:
                    if (!string.IsNullOrEmpty(tool.Summary)) AddActivity(tool.Summary);
                    break;

                case ToolResultEvent result:
                    if (!result.Ok) s_LastToolSnippet = result.Snippet;
                    break;

                case ApiRetryEvent retry:
                    AssistantLog.Warn($"Claude API retry {retry.Attempt}: {retry.Error}");
                    if (retry.Error == "billing_error" || retry.Error == "authentication_failed") s_LastAssistantError = retry.Error;
                    break;

                case ResultEvent res:
                    s_Result = res;
                    s_ResultSeenAt = EditorApplication.timeSinceStartup;
                    if (!string.IsNullOrEmpty(res.SessionId)) Data.sessionId = res.SessionId;
                    if (res.CostUsd.HasValue) Data.lastCostUsd = res.CostUsd.Value;
                    if (res.PermissionDenials > 0) AssistantLog.Info($"Run had {res.PermissionDenials} permission denial(s)");
                    break;
            }
        }

        static void AppendAssistantText(string messageId, string text)
        {
            var last = Data.entries.Count > 0 ? Data.entries[Data.entries.Count - 1] : null;
            if (last != null && last.kind == EntryKind.Assistant && last.messageId == (messageId ?? ""))
            {
                last.text += text;
            }
            else
            {
                // A new message after tool activity starts a new paragraph block.
                AddEntry(EntryKind.Assistant, text, messageId: messageId, raise: false);
            }
        }

        static void AddActivity(string text)
        {
            var last = Data.entries.Count > 0 ? Data.entries[Data.entries.Count - 1] : null;
            if (last != null && last.kind == EntryKind.Activity && last.text == text) return;
            AddEntry(EntryKind.Activity, text, raise: false);
        }

        static void Finish(bool stopped)
        {
            var run = CurrentRun;
            if (run == null) return;
            CurrentRun = null;
            ClaudeRun.ClearRecord();

            if (stopped)
            {
                AddEntry(EntryKind.Notice, "Stopped.", raise: false);
            }
            else if (s_Result == null || s_Result.IsError)
            {
                ReportFailure(run);
            }
            else
            {
                KeyRejected = false;
                if (!HasAssistantTextThisTurn(run) && !string.IsNullOrEmpty(s_Result.ResultText))
                    AddEntry(EntryKind.Assistant, s_Result.ResultText, raise: false);
                // The answer still arrived, but Editor access failed because the Unity CLI isn't signed in.
                if (ErrorClassifier.IsUnitySignInProblem(s_LastToolSnippet))
                {
                    AddError("To look at the Editor directly, the assistant needs you to sign in to Unity once.", "Last tool error: " + AssistantLog.Redact(s_LastToolSnippet), EntryAction.UnitySignIn);
                    ToolBootstrapper.RequestAuthRecheck();
                }
            }

            AssistantLog.Info($"Run {run.Record.runId} finished (stopped={stopped}, result={(s_Result == null ? "none" : s_Result.Subtype)}, cost={(s_Result?.CostUsd?.ToString() ?? "n/a")})");
            ConversationStore.Save(Data);
            RaiseChanged();
        }

        static bool HasAssistantTextThisTurn(ClaudeRun run)
        {
            for (int i = run.Record.entryCountAtStart; i < Data.entries.Count; i++)
                if (Data.entries[i].kind == EntryKind.Assistant && !string.IsNullOrWhiteSpace(Data.entries[i].text)) return true;
            return false;
        }

        static void ReportFailure(ClaudeRun run)
        {
            var err = run.ReadErrLog();
            var details = new StringBuilder();
            details.AppendLine("Run: " + run.Record.runId);
            if (s_Result != null)
            {
                details.AppendLine("Result subtype: " + s_Result.Subtype + ", is_error: " + s_Result.IsError);
                if (!string.IsNullOrEmpty(s_Result.ResultText)) details.AppendLine("Result: " + s_Result.ResultText);
                foreach (var e in s_Result.Errors) details.AppendLine("Error: " + e);
            }
            else details.AppendLine("The run ended without a result.");
            if (s_LastAssistantError != null) details.AppendLine("Assistant error: " + s_LastAssistantError);
            if (!string.IsNullOrEmpty(err)) details.AppendLine("stderr: " + err.Trim());
            var detailText = AssistantLog.Redact(details.ToString());
            AssistantLog.Error("Claude run failed:\n" + detailText);

            switch (ErrorClassifier.Classify(s_Result, s_LastAssistantError, err, s_LastToolSnippet))
            {
                case FailureKind.BadKey:
                    KeyRejected = true;
                    AddError("The AI key isn't working any more. Please set it up again (ask " + AssistantPaths.SupportContact + " if you don't have it).", detailText, EntryAction.KeySetup);
                    break;
                case FailureKind.OutOfCredit:
                    AddError("The AI budget for this month has run out. Please tell " + AssistantPaths.SupportContact + ".", detailText, EntryAction.CopyDetails);
                    break;
                case FailureKind.UnitySignIn:
                    AddError("The assistant needs you to sign in to Unity once before it can look at the Editor.", detailText, EntryAction.UnitySignIn);
                    break;
                case FailureKind.MaxTurns:
                    AddError("That question took too many steps, so I stopped. Try asking something smaller.", detailText, EntryAction.CopyDetails);
                    break;
                default:
                    AddError("Something went wrong. Please tell " + AssistantPaths.SupportContact + ".", detailText, EntryAction.CopyDetails);
                    break;
            }
        }

        // ---------------- helpers ----------------

        static void AddEntry(EntryKind kind, string text, string messageId = null, AssistantMode? mode = null, bool raise = true)
        {
            Data.entries.Add(new TranscriptEntry { kind = kind, text = text ?? "", messageId = messageId ?? "", mode = mode ?? Data.mode });
            if (raise) RaiseChanged();
        }

        static void AddError(string text, string details, EntryAction action)
        {
            Data.entries.Add(new TranscriptEntry { kind = EntryKind.Error, text = text, details = details ?? "", action = action, mode = Data.mode });
        }

        public static void RaiseChanged()
        {
            try { Changed?.Invoke(); }
            catch (Exception ex) { AssistantLog.Error("Window update failed", ex); }
        }
    }

    public enum FailureKind { Other, BadKey, OutOfCredit, UnitySignIn, MaxTurns }

    /// <summary>Turns technical failure signals into one of a few plain-language cases.</summary>
    public static class ErrorClassifier
    {
        public static FailureKind Classify(ResultEvent result, string assistantError, string stderr, string lastToolError)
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
