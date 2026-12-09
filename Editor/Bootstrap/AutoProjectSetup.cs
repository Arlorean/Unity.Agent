using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.Rendering;

namespace UnityAgent
{
    /// <summary>
    /// Sets the project up automatically when the package is installed or loaded, so nobody has to run a
    /// setup step:
    /// <list type="bullet">
    /// <item>creates .claude/settings.json if the project has none (an existing one is never touched);</item>
    /// <item>creates a CLAUDE.md describing the project if it has none (an existing one is never touched).</item>
    /// </list>
    /// Problems are logged (see Diagnostics) and retried on the next load; nothing is shown to the user.
    /// </summary>
    [InitializeOnLoad]
    public static class AutoProjectSetup
    {
        public const string PipelinePackage = "com.unity.pipeline";
        /// <summary>One line per item, for Diagnostics.</summary>
        public static readonly List<string> Status = new List<string>();

        static string Root => AssistantPaths.ProjectRoot;
        static string SettingsPath => Path.Combine(Root, ".claude", "settings.json");
        static string ClaudeMdPath => Path.Combine(Root, "CLAUDE.md");
        static string SettingsTemplate => Path.Combine(AssistantPaths.TemplatesDir, "claude-settings.json");

        static double s_RunAt;

        static AutoProjectSetup()
        {
            if (Application.isBatchMode) return;
            // A short wait on the update loop rather than delayCall: delayCall runs once at load, and if any other
            // package's callback in that batch throws, the rest are skipped. The update loop always runs.
            s_RunAt = EditorApplication.timeSinceStartup + 1.0;
            EditorApplication.update += WaitThenRun;
        }

        static void WaitThenRun()
        {
            if (EditorApplication.timeSinceStartup < s_RunAt || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            EditorApplication.update -= WaitThenRun;
            Run();
        }

        static void Run()
        {
            AssistantLog.Info("Automatic project setup: checking " + AssistantPaths.ProjectRoot);
            Status.Clear();
            Try("Claude settings", EnsureClaudeSettings);
            Try("CLAUDE.md", EnsureClaudeMd);
            Status.Add(PipelinePresentInProject()
                ? "Unity Pipeline package: installed (a dependency of this package)"
                : "Unity Pipeline package: not resolved yet (it is a dependency of this package; Package Manager installs it)");
        }

        static void Try(string what, Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                Status.Add(what + ": couldn't set up (" + ex.Message + ")");
                AssistantLog.Warn("Automatic project setup, " + what + ": " + ex.Message);
            }
        }

        // ---------------- Unity Pipeline package ----------------
        // com.unity.pipeline is a dependency in package.json, so Package Manager installs it with this package.

        public static bool PipelinePresentInProject() =>
            UnityEditor.PackageManager.PackageInfo.FindForPackageName(PipelinePackage) != null;

        // ---------------- .claude/settings.json ----------------

        /// <summary>
        /// Creates .claude/settings.json only when the project has none. An existing file is never changed or
        /// replaced: the assistant passes its own permissions and settings on every run, so nothing depends on it.
        /// </summary>
        static void EnsureClaudeSettings()
        {
            if (File.Exists(SettingsPath))
            {
                Status.Add(".claude/settings.json: the project's own file is used as is");
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
            File.Copy(SettingsTemplate, SettingsPath);
            AssistantLog.Info("Created .claude/settings.json");
            Status.Add(".claude/settings.json: created");
        }

        // ---------------- CLAUDE.md ----------------

        static void EnsureClaudeMd()
        {
            if (File.Exists(ClaudeMdPath)) { Status.Add("CLAUDE.md: the project's own file is used as is"); return; }
            File.WriteAllText(ClaudeMdPath, GenerateClaudeMd(), new UTF8Encoding(false));
            AssistantLog.Info("Created CLAUDE.md");
            Status.Add("CLAUDE.md: created");
        }

        /// <summary>A CLAUDE.md built from facts the Editor knows about the project.</summary>
        public static string GenerateClaudeMd()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# " + PlayerSettings.productName);
            sb.AppendLine();
            sb.AppendLine("<!-- Created automatically by " + AssistantPaths.DisplayName + ". The assistant reads this file for every question.");
            sb.AppendLine("     Add anything it should know: how key components are wired, naming rules, budgets, things never to change. -->");
            sb.AppendLine();
            sb.AppendLine("## Project");
            sb.AppendLine("- Unity version: " + Application.unityVersion);
            sb.AppendLine("- Render pipeline: " + RenderPipelineName());
            sb.AppendLine("- Build target: " + EditorUserBuildSettings.activeBuildTarget);
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToList();
            if (scenes.Count > 0) sb.AppendLine("- Scenes in the build: " + string.Join(", ", scenes.Take(20).Select(s => "`" + s + "`")));
            var folders = Directory.Exists(Application.dataPath)
                ? Directory.GetDirectories(Application.dataPath).Select(Path.GetFileName).Where(n => !n.StartsWith(".")).OrderBy(n => n).ToList()
                : new List<string>();
            if (folders.Count > 0) sb.AppendLine("- Top-level folders in Assets: " + string.Join(", ", folders.Take(40).Select(f => "`Assets/" + f + "`")));
            sb.AppendLine();
            sb.AppendLine("## How to answer");
            sb.AppendLine("- The person asking is often an artist, not a programmer. Use plain language and short answers; no code unless asked.");
            sb.AppendLine("- Explain where to click in the Editor, as numbered steps.");
            sb.AppendLine("- Select or ping the objects and assets you mention, and give their paths.");
            sb.AppendLine("- When \"this\" is unclear and nothing is selected, ask one short question rather than guessing.");
            sb.AppendLine();
            sb.AppendLine("## Things never to change");
            sb.AppendLine("- `ProjectSettings/`, `Packages/manifest.json` and the build settings, unless asked to.");
            return sb.ToString();
        }

        static string RenderPipelineName()
        {
            var rp = GraphicsSettings.defaultRenderPipeline;
            if (rp == null) return "Built-in";
            var n = rp.GetType().Name;
            if (n.Contains("Universal")) return "URP (Universal Render Pipeline)";
            if (n.Contains("HD")) return "HDRP (High Definition Render Pipeline)";
            return n;
        }
    }

    /// <summary>Compares and merges a template JSON into an existing one (objects by key, arrays by item).</summary>
    public static class JsonDiff
    {
        public static List<string> Missing(object template, object existing, string path = "")
        {
            var result = new List<string>();
            if (template is Dictionary<string, object> t)
            {
                var e = existing as Dictionary<string, object>;
                foreach (var kv in t)
                {
                    var child = path.Length == 0 ? kv.Key : path + "." + kv.Key;
                    if (e == null || !e.TryGetValue(kv.Key, out var ev))
                        result.Add(child + " = " + Json.Serialize(kv.Value));
                    else
                        result.AddRange(Missing(kv.Value, ev, child));
                }
            }
            else if (template is List<object> list)
            {
                var e = existing as List<object> ?? new List<object>();
                var have = new HashSet<string>(e.Select(x => Json.Serialize(x)));
                foreach (var item in list)
                {
                    var s = Json.Serialize(item);
                    if (!have.Contains(s)) result.Add(path + " needs " + s);
                }
            }
            return result;
        }

        /// <summary>Adds what <paramref name="template"/> has and <paramref name="existing"/> lacks; never changes existing values.</summary>
        public static void MergeInto(object template, object existing)
        {
            if (template is Dictionary<string, object> t && existing is Dictionary<string, object> e)
            {
                foreach (var kv in t)
                {
                    if (!e.TryGetValue(kv.Key, out var ev)) e[kv.Key] = kv.Value;
                    else MergeInto(kv.Value, ev);
                }
            }
            else if (template is List<object> tl && existing is List<object> el)
            {
                var have = new HashSet<string>(el.Select(x => Json.Serialize(x)));
                foreach (var item in tl)
                    if (have.Add(Json.Serialize(item))) el.Add(item);
            }
        }
    }
}
