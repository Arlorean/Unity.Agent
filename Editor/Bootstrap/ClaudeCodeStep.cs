using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace UnityAgent
{
    /// <summary>Makes sure a signed Claude Code binary is available. Native installs auto-update themselves.</summary>
    public sealed class ClaudeCodeStep : ToolStepBase
    {
        public const string StepId = "claude-code";
        public const string InstallScript = "irm https://claude.ai/install.ps1 | iex";
        public const string ExpectedSigner = "Anthropic, PBC";

        public override string Id => StepId;
        public override string FriendlyName => "Getting the AI assistant ready…";

        /// <summary>Verified path to claude.exe once Ready.</summary>
        public string ExePath { get; private set; }

        public override async Task<bool> Detect(CancellationToken ct)
        {
            var candidates = new List<string>();
            if (File.Exists(AssistantPaths.ClaudeNativeExe)) candidates.Add(AssistantPaths.ClaudeNativeExe);
            var onPath = WindowsEnvironment.FindExecutable("claude");
            if (onPath != null && !candidates.Exists(c => string.Equals(c, onPath, StringComparison.OrdinalIgnoreCase))) candidates.Add(onPath);

            foreach (var exe in candidates)
            {
                if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    AppendDetails("Skipping non-exe Claude Code at " + exe);
                    continue;
                }
                var version = await ProcessRunner.RunAsync(exe, "--version", null, null, TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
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
                AssistantLog.Info($"Claude Code found: {exe} ({version.StdOut.Trim()})");
                return true;
            }
            return false;
        }

        public override async Task<bool> Install(CancellationToken ct)
        {
            AssistantLog.Info("Installing Claude Code with the native installer");
            var r = await ProcessRunner.RunPowerShellAsync(InstallScript, null, TimeSpan.FromMinutes(10), ct).ConfigureAwait(false);
            AssistantLog.Info("Claude Code installer: " + r);
            if (!r.Ok) AppendDetails("Installer: " + r);
            return File.Exists(AssistantPaths.ClaudeNativeExe);
        }
    }
}
