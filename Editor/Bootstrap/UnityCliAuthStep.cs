using System;
using System.Threading;
using System.Threading.Tasks;

namespace UnityAgent
{
    /// <summary>Checks the Unity CLI is signed in. Never blocks other steps; only Editor control needs it.</summary>
    public sealed class UnityCliAuthStep : ToolStepBase
    {
        public const string StepId = "unity-auth";
        public const int NotSignedInExitCode = 3;

        readonly Func<string> m_UnityExe;

        public UnityCliAuthStep(Func<string> unityExe) { m_UnityExe = unityExe; }

        public override string Id => StepId;
        public override string FriendlyName => "Checking your Unity sign-in…";
        protected override bool CanInstall => false;

        public override async Task<bool> Detect(CancellationToken ct)
        {
            var exe = m_UnityExe();
            if (exe == null)
            {
                SetStatus(StepStatus.NeedsUser, "Unity's command-line tool isn't available yet.");
                return false;
            }
            var r = await ProcessRunner.RunAsync(exe, "auth status --json", UnityCliStep.QuietEnv, null, TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
            if (IsSignedIn(r))
            {
                AssistantLog.Info("Unity CLI is signed in.");
                return true;
            }
            AssistantLog.Info("Unity CLI is not signed in: exit " + r.ExitCode);
            SetStatus(StepStatus.NeedsUser, "Sign in to Unity (one time)", "auth status exit " + r.ExitCode);
            return false;
        }

        public static bool IsSignedIn(ProcessResult r)
        {
            if (r.StartError != null || r.TimedOut || r.ExitCode == NotSignedInExitCode) return false;
            if (Json.TryParse(r.StdOut.Trim(), out var root))
            {
                var data = Json.Obj(root, "data");
                if (data != null && data.ContainsKey("loggedIn")) return Json.Bool(data, "loggedIn");
                return Json.Bool(root, "success");
            }
            return r.ExitCode == 0;
        }

        /// <summary>Runs `unity auth login` (opens the browser) and re-checks.</summary>
        public async Task<bool> SignInAsync(CancellationToken ct)
        {
            var exe = m_UnityExe();
            if (exe == null) return false;
            SetStatus(StepStatus.Installing, "Waiting for you to finish signing in in your browser…");
            // Interactive in the browser, but no console prompts here.
            var r = await ProcessRunner.RunAsync(exe, "auth login", new System.Collections.Generic.Dictionary<string, string> { ["UNITY_NO_BANNER"] = "1", ["UNITY_COLOR"] = "never" }, null, TimeSpan.FromMinutes(10), ct).ConfigureAwait(false);
            AssistantLog.Info("unity auth login: exit " + r.ExitCode);
            if (await Detect(ct).ConfigureAwait(false))
            {
                SetStatus(StepStatus.Ready, "Ready");
                return true;
            }
            return false;
        }
    }
}
