using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityAgent
{
    /// <summary>Installs Unity's plugin for Claude Code at user scope (belt and braces next to the project settings).</summary>
    public sealed class UnityPluginStep : ToolStepBase
    {
        public const string StepId = "unity-plugin";
        public const string MarketplaceRepo = "Unity-Technologies/unity-agent-plugin";
        public const string MarketplaceName = "unity-agent-plugin";
        public const string PluginId = "unity@unity-agent-plugin";

        readonly Func<string> m_ClaudeExe;

        public UnityPluginStep(Func<string> claudeExe) { m_ClaudeExe = claudeExe; }

        public override string Id => StepId;
        public override string FriendlyName => "Adding Unity know-how to the assistant…";

        static readonly Dictionary<string, string> s_Env = new Dictionary<string, string> { ["NO_COLOR"] = "1" };

        public override async Task<bool> Detect(CancellationToken ct)
        {
            var exe = m_ClaudeExe();
            if (exe == null) { Fail("Claude Code isn't available."); return false; }
            var r = await ProcessRunner.RunAsync(exe, "plugin list --json", s_Env, null, TimeSpan.FromSeconds(90), ct).ConfigureAwait(false);
            if (!r.Ok) { AppendDetails("plugin list: " + r); return false; }
            return ListContainsPlugin(r.StdOut);
        }

        public static bool ListContainsPlugin(string json)
        {
            if (Json.TryParse(json.Trim(), out var root))
            {
                var list = root as List<object> ?? Json.Arr(root, "plugins") ?? Json.Arr(root, "installed");
                if (list != null)
                {
                    foreach (var p in list)
                        if (Json.Str(p, "id") == PluginId && Json.Bool(p, "enabled", true)) return true;
                    return false;
                }
            }
            return json.Contains(PluginId);
        }

        public override async Task<bool> Install(CancellationToken ct)
        {
            var exe = m_ClaudeExe();
            if (exe == null) return false;
            var add = await ProcessRunner.RunAsync(exe, "plugin marketplace add " + MarketplaceRepo, s_Env, null, TimeSpan.FromMinutes(5), ct).ConfigureAwait(false);
            // "Already added" is fine; the install below tells us whether it worked.
            AssistantLog.Info("plugin marketplace add: " + add);
            var install = await ProcessRunner.RunAsync(exe, "plugin install " + PluginId + " --scope user", s_Env, null, TimeSpan.FromMinutes(5), ct).ConfigureAwait(false);
            AssistantLog.Info("plugin install: " + install);
            if (!install.Ok) AppendDetails("plugin install: " + install);
            return install.Ok;
        }

        public override async Task UpdateIfDue(CancellationToken ct)
        {
            var exe = m_ClaudeExe();
            if (exe == null || !UpdateClock.IsDue(Id)) return;
            var r = await ProcessRunner.RunAsync(exe, "plugin marketplace update " + MarketplaceName, s_Env, null, TimeSpan.FromMinutes(5), ct).ConfigureAwait(false);
            AssistantLog.Info("plugin marketplace update: " + r);
            var u = await ProcessRunner.RunAsync(exe, "plugin update " + PluginId + " --scope user", s_Env, null, TimeSpan.FromMinutes(5), ct).ConfigureAwait(false);
            AssistantLog.Info("plugin update: " + u);
            UpdateClock.MarkDone(Id);
        }
    }
}
