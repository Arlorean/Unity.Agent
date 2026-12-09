using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;

namespace UnityAgent
{
    /// <summary>
    /// Package Manager-style background setup: Claude Code, the Unity CLI, Unity sign-in,
    /// the Unity plugin for Claude Code, and a project check. Runs once per Editor session,
    /// about two seconds after load, entirely off the main thread.
    /// </summary>
    [InitializeOnLoad]
    public static class ToolBootstrapper
    {
        const string DoneKey = "UnityAgent.BootstrapDone";
        const string ClaudeExeKey = "UnityAgent.ClaudeExe";
        const string UnityExeKey = "UnityAgent.UnityCliExe";
        const double StartDelaySeconds = 2.0;

        static volatile string s_ClaudeExe;
        static volatile string s_UnityCliExe;
        static int s_Running;
        static double s_StartAt = -1;
        static CancellationTokenSource s_Cts;

        static readonly ClaudeCodeStep s_Claude = new ClaudeCodeStep();
        static readonly UnityCliStep s_UnityCli = new UnityCliStep();
        static readonly UnityCliAuthStep s_Auth = new UnityCliAuthStep(() => s_UnityCliExe);
        static readonly UnityPluginStep s_Plugin = new UnityPluginStep(() => s_ClaudeExe);
        static readonly ProjectCheckStep s_Project = new ProjectCheckStep();

        /// <summary>Verified claude.exe, or null until setup finds one.</summary>
        public static string ClaudeExe => s_ClaudeExe;
        /// <summary>Verified unity.exe, or null.</summary>
        public static string UnityCliExe => s_UnityCliExe;
        public static bool IsRunning => Volatile.Read(ref s_Running) == 1;
        public static bool HasCompletedThisSession => SessionState.GetBool(DoneKey, false);

        public static IEnumerable<IToolStep> Steps
        {
            get
            {
                yield return s_Claude;
                yield return s_UnityCli;
                yield return s_Auth;
                yield return s_Plugin;
                yield return s_Project;
            }
        }

        static ToolBootstrapper()
        {
#if UNITY_EDITOR_WIN
            if (UnityEditorInternal.InternalEditorUtility.inBatchMode) return;
            // Restore what earlier setup found this session (statics are reset by domain reloads).
            s_ClaudeExe = NullIfEmpty(SessionState.GetString(ClaudeExeKey, ""));
            s_UnityCliExe = NullIfEmpty(SessionState.GetString(UnityExeKey, ""));
            if (!HasCompletedThisSession) ScheduleStart(StartDelaySeconds);
            EditorApplication.quitting += () => s_Cts?.Cancel();
            AssemblyReloadEvents.beforeAssemblyReload += () => s_Cts?.Cancel();
#endif
        }

        static string NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

        static void ScheduleStart(double delaySeconds)
        {
            s_StartAt = EditorApplication.timeSinceStartup + delaySeconds;
            EditorApplication.update -= WaitThenStart;
            EditorApplication.update += WaitThenStart;
        }

        static void WaitThenStart()
        {
            if (EditorApplication.timeSinceStartup < s_StartAt) return;
            EditorApplication.update -= WaitThenStart;
            StartAll();
        }

        /// <summary>Runs every step again (Diagnostics "Re-run setup").</summary>
        public static void RerunAll()
        {
            SessionState.SetBool(DoneKey, false);
            UpdateClock.ClearAll();
            BootstrapState.Clear();
            StartAll();
        }

        static void StartAll()
        {
#if UNITY_EDITOR_WIN
            if (Interlocked.CompareExchange(ref s_Running, 1, 0) != 0) return;
            AssistantPaths.WarmUp();
            UpdateClock.Snapshot();
            s_Cts = new CancellationTokenSource();
            var ct = s_Cts.Token;
            foreach (var step in Steps) BootstrapState.Publish(step);
            Task.Run(async () =>
            {
                try
                {
                    AssistantLog.Info("Setup started");
                    await s_Claude.RunAsync(ct).ConfigureAwait(false);
                    SetClaude(s_Claude.Status == StepStatus.Ready ? s_Claude.ExePath : null);

                    await s_UnityCli.RunAsync(ct).ConfigureAwait(false);
                    SetUnity(s_UnityCli.Status == StepStatus.Ready ? s_UnityCli.ExePath : null);

                    await s_Auth.RunAsync(ct).ConfigureAwait(false);

                    if (s_ClaudeExe != null) await s_Plugin.RunAsync(ct).ConfigureAwait(false);
                    else PluginSkipped();

                    await s_Project.RunAsync(ct).ConfigureAwait(false);
                    AssistantLog.Info("Setup finished");
                    if (!ct.IsCancellationRequested) MainThreadDispatcher.Post(() => SessionState.SetBool(DoneKey, true));
                }
                catch (Exception ex)
                {
                    AssistantLog.Error("Setup crashed", ex);
                }
                finally
                {
                    Interlocked.Exchange(ref s_Running, 0);
                    MainThreadDispatcher.Post(AssistantSession.RaiseChanged);
                }
            });
#endif
        }

        static void PluginSkipped()
        {
            AssistantLog.Warn("Skipping the Unity plugin step because Claude Code isn't available.");
        }

        static void SetClaude(string path)
        {
            s_ClaudeExe = path;
            MainThreadDispatcher.Post(() => SessionState.SetString(ClaudeExeKey, path ?? ""));
        }

        static void SetUnity(string path)
        {
            s_UnityCliExe = path;
            MainThreadDispatcher.Post(() => SessionState.SetString(UnityExeKey, path ?? ""));
        }

        /// <summary>Called when a run's init event shows the Unity plugin isn't loaded.</summary>
        public static void RequestPluginRecheck()
        {
            UpdateClock.ClearOne(UnityPluginStep.StepId);
            RunSingle(s_Plugin);
        }

        public static void RequestAuthRecheck() => RunSingle(s_Auth);

        /// <summary>"Sign in to Unity (one time)" button.</summary>
        public static void SignInToUnity()
        {
            if (s_UnityCliExe == null) return;
            Task.Run(() => s_Auth.SignInAsync(CancellationToken.None));
        }

        static void RunSingle(ToolStepBase step)
        {
#if UNITY_EDITOR_WIN
            if (IsRunning) return; // the full run will cover it
            UpdateClock.Snapshot();
            Task.Run(() => step.RunAsync(CancellationToken.None));
#endif
        }
    }

    /// <summary>At-most-daily update timestamps in EditorPrefs (main-thread API, snapshotted for background use).</summary>
    public static class UpdateClock
    {
        static readonly ConcurrentDictionary<string, long> s_Last = new ConcurrentDictionary<string, long>();
        static readonly string[] s_Ids = { UnityCliStep.StepId, UnityPluginStep.StepId };
        const string Prefix = "UnityAgent.LastUpdate.";

        public static void Snapshot()
        {
            foreach (var id in s_Ids)
                s_Last[id] = long.TryParse(EditorPrefs.GetString(Prefix + id, "0"), out var t) ? t : 0;
        }

        public static bool IsDue(string id) =>
            !s_Last.TryGetValue(id, out var ticks) || DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc) > TimeSpan.FromHours(24);

        public static void MarkDone(string id)
        {
            var now = DateTime.UtcNow.Ticks;
            s_Last[id] = now;
            MainThreadDispatcher.Post(() => EditorPrefs.SetString(Prefix + id, now.ToString()));
        }

        public static void ClearOne(string id)
        {
            s_Last.TryRemove(id, out _);
            EditorPrefs.DeleteKey(Prefix + id);
        }

        public static void ClearAll()
        {
            foreach (var id in s_Ids) ClearOne(id);
        }
    }
}
