using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace UnityAgent
{
    /// <summary>Makes sure the Unity CLI is available (Hub-installed, user-installed, or installed by us).</summary>
    public sealed class UnityCliStep : ToolStepBase
    {
        public const string StepId = "unity-cli";
        public const string InstallScript = "irm https://unity.com/install.ps1 | iex";
        /// <summary>Observed signer is "Unity Technologies SF"; accept any Unity Technologies entity.</summary>
        public const string ExpectedSigner = "Unity Technologies";

        public override string Id => StepId;
        public override string FriendlyName => "Getting Unity's command-line tool ready…";

        public string ExePath { get; private set; }

        public static readonly Dictionary<string, string> QuietEnv = new Dictionary<string, string>
        {
            ["UNITY_NON_INTERACTIVE"] = "1",
            ["UNITY_NO_BANNER"] = "1",
            ["UNITY_NO_PAGER"] = "1",
            ["UNITY_COLOR"] = "never",
        };

        public override async Task<bool> Detect(CancellationToken ct)
        {
            var candidates = new List<string>();
            void Add(string p)
            {
                if (p != null && File.Exists(p) && !candidates.Exists(c => string.Equals(c, p, StringComparison.OrdinalIgnoreCase))) candidates.Add(p);
            }
            Add(WindowsEnvironment.FindExecutable("unity.exe"));
            Add(AssistantPaths.DefaultUnityCliExe);
            Add(AssistantPaths.OurUnityCliExe);

            foreach (var exe in candidates)
            {
                var version = await ProcessRunner.RunAsync(exe, "--version", QuietEnv, null, TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
                if (!version.Ok)
                {
                    AppendDetails($"'{exe} --version' failed: {version}");
                    continue;
                }
                var (ok, sig) = await SignatureVerifier.VerifyAsync(exe, ExpectedSigner, ct).ConfigureAwait(false);
                if (!ok)
                {
                    AppendDetails($"Signature rejected for {exe}: {sig}");
                    continue;
                }
                ExePath = exe;
                AssistantLog.Info($"Unity CLI found: {exe} ({version.StdOut.Trim()}), signer: {sig.Subject}");
                return true;
            }
            return false;
        }

        public override async Task<bool> Install(CancellationToken ct)
        {
            AssistantPaths.EnsureDir(AssistantPaths.OurUnityCliHome);
            var env = new Dictionary<string, string>(QuietEnv) { ["UNITY_CLI_HOME"] = AssistantPaths.OurUnityCliHome };
            AssistantLog.Info("Installing the Unity CLI into " + AssistantPaths.OurUnityCliHome);
            var r = await ProcessRunner.RunPowerShellAsync(InstallScript, env, TimeSpan.FromMinutes(10), ct).ConfigureAwait(false);
            AssistantLog.Info("Unity CLI installer: " + r);
            if (!r.Ok) AppendDetails("Installer: " + r);
            return File.Exists(AssistantPaths.OurUnityCliExe);
        }

        public override async Task UpdateIfDue(CancellationToken ct)
        {
            if (ExePath == null || !UpdateClock.IsDue(Id)) return;
            var r = await ProcessRunner.RunAsync(ExePath, "self-update --non-interactive", QuietEnv, null, TimeSpan.FromMinutes(5), ct).ConfigureAwait(false);
            // A Hub- or WinGet-managed CLI may refuse to self-update; that's fine, its owner updates it.
            if (r.Ok) AssistantLog.Info("Unity CLI self-update: " + r.StdOut.Trim());
            else AssistantLog.Warn("Unity CLI self-update didn't run: " + r);
            UpdateClock.MarkDone(Id);
        }
    }
}
