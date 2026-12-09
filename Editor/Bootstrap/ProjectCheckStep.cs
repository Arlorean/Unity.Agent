using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace UnityAgent
{
    /// <summary>Owner-facing check only: never changes committed project files.</summary>
    public sealed class ProjectCheckStep : ToolStepBase
    {
        public const string StepId = "project";
        public const string PipelinePackage = "com.unity.pipeline";

        public override string Id => StepId;
        public override string FriendlyName => "Checking project setup…";
        protected override bool CanInstall => false;

        public static List<string> FindProblems(string projectRoot)
        {
            var problems = new List<string>();
            var manifest = Path.Combine(projectRoot, "Packages", "manifest.json");
            if (!File.Exists(manifest) || !File.ReadAllText(manifest).Contains("\"" + PipelinePackage + "\""))
                problems.Add("Unity Pipeline package (" + PipelinePackage + ") is not in Packages/manifest.json");
            if (!File.Exists(Path.Combine(projectRoot, ".claude", "settings.json")))
                problems.Add(".claude/settings.json is missing");
            if (!File.Exists(Path.Combine(projectRoot, "CLAUDE.md")))
                problems.Add("CLAUDE.md is missing");
            return problems;
        }

        public override Task<bool> Detect(CancellationToken ct)
        {
            var problems = FindProblems(AssistantPaths.ProjectRoot);
            if (problems.Count == 0) return Task.FromResult(true);
            var details = string.Join("; ", problems);
            AssistantLog.Warn("Project not set up: " + details);
            SetStatus(StepStatus.NeedsUser, "Project not set up yet: run " + AssistantPaths.MenuRoot + "Project Setup", details);
            return Task.FromResult(false);
        }
    }
}
