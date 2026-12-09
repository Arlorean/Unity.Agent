using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>Owner tool: one-time per-project setup. Each item has a status and a Fix button.</summary>
    public class ProjectSetupWindow : EditorWindow
    {
        string m_PipelineStatus;
        bool m_PipelineBusy;
        List<string> m_SettingsMissing;
        Vector2 m_Scroll;

        static string Root => AssistantPaths.ProjectRoot;
        static string ManifestPath => Path.Combine(Root, "Packages", "manifest.json");
        static string SettingsPath => Path.Combine(Root, ".claude", "settings.json");
        static string ClaudeMdPath => Path.Combine(Root, "CLAUDE.md");
        static string SettingsTemplate => Path.Combine(AssistantPaths.TemplatesDir, "claude-settings.json");
        static string ClaudeMdTemplate => Path.Combine(AssistantPaths.TemplatesDir, "CLAUDE.md");

        [MenuItem(AssistantPaths.MenuRoot + "Project Setup", priority = 100)]
        public static void Open()
        {
            var w = GetWindow<ProjectSetupWindow>(true, AssistantPaths.DisplayName + " Project Setup");
            w.minSize = new Vector2(520, 420);
            w.RefreshChecks();
        }

        void OnEnable() => RefreshChecks();
        void OnFocus() => RefreshChecks();

        void RefreshChecks()
        {
            m_SettingsMissing = File.Exists(SettingsPath) ? MissingSettings() : null;
        }

        static bool PipelinePresent() => File.Exists(ManifestPath) && File.ReadAllText(ManifestPath).Contains("\"" + ProjectCheckStep.PipelinePackage + "\"");

        void OnGUI()
        {
            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            EditorGUILayout.LabelField("Run this once per project, then commit the results.", EditorStyles.wordWrappedLabel);
            EditorGUILayout.Space();

            // 1. Pipeline package
            Item("1. Unity Pipeline package", PipelinePresent(), () =>
            {
                EditorGUILayout.LabelField("Lets the assistant control the Editor through the Unity CLI.", EditorStyles.wordWrappedMiniLabel);
                if (!PipelinePresent())
                {
                    if (ToolBootstrapper.UnityCliExe == null)
                        EditorGUILayout.HelpBox("The Unity CLI isn't ready yet. Wait for setup to finish (see Diagnostics).", MessageType.Info);
                    else if (BootstrapState.NeedsUnitySignIn)
                    {
                        EditorGUILayout.HelpBox("Sign in to Unity first.", MessageType.Info);
                        if (GUILayout.Button("Sign in to Unity", GUILayout.Width(160))) ToolBootstrapper.SignInToUnity();
                    }
                    using (new EditorGUI.DisabledScope(m_PipelineBusy || ToolBootstrapper.UnityCliExe == null))
                        if (GUILayout.Button(m_PipelineBusy ? "Installing…" : "Fix: run unity pipeline install", GUILayout.Width(240)))
                            _ = InstallPipeline();
                }
                if (!string.IsNullOrEmpty(m_PipelineStatus)) EditorGUILayout.HelpBox(m_PipelineStatus, MessageType.None);
            });

            // 2. .claude/settings.json
            bool settingsOk = File.Exists(SettingsPath) && (m_SettingsMissing == null || m_SettingsMissing.Count == 0);
            Item("2. .claude/settings.json", settingsOk, () =>
            {
                if (!File.Exists(SettingsPath))
                {
                    if (GUILayout.Button("Fix: copy from template", GUILayout.Width(200)))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
                        File.Copy(SettingsTemplate, SettingsPath);
                        AssistantLog.Info("Copied .claude/settings.json from template");
                        RefreshChecks();
                    }
                }
                else if (m_SettingsMissing != null && m_SettingsMissing.Count > 0)
                {
                    EditorGUILayout.HelpBox("The file exists, so it wasn't overwritten. These template entries are missing; add them by hand:\n• " +
                                            string.Join("\n• ", m_SettingsMissing), MessageType.Warning);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("Open settings.json", GUILayout.Width(150))) EditorUtility.OpenWithDefaultApp(SettingsPath);
                        if (GUILayout.Button("Open template", GUILayout.Width(150))) EditorUtility.OpenWithDefaultApp(SettingsTemplate);
                        if (GUILayout.Button("Re-check", GUILayout.Width(80))) RefreshChecks();
                    }
                }
            });

            // 3. CLAUDE.md
            Item("3. CLAUDE.md", File.Exists(ClaudeMdPath), () =>
            {
                if (!File.Exists(ClaudeMdPath))
                {
                    if (GUILayout.Button("Fix: copy starter and open it", GUILayout.Width(220)))
                    {
                        File.Copy(ClaudeMdTemplate, ClaudeMdPath);
                        AssistantLog.Info("Copied CLAUDE.md from template");
                        EditorUtility.OpenWithDefaultApp(ClaudeMdPath);
                    }
                }
                else
                {
                    EditorGUILayout.LabelField("Fill it in: it tells the assistant about your game.", EditorStyles.wordWrappedMiniLabel);
                    if (GUILayout.Button("Open CLAUDE.md", GUILayout.Width(150))) EditorUtility.OpenWithDefaultApp(ClaudeMdPath);
                }
            });

            // 4. .gitignore sanity check
            var gitignore = FindGitignore();
            bool ignoresLibrary = gitignore != null && GitignoreCoversLibrary(File.ReadAllLines(gitignore));
            Item("4. .gitignore covers Library/", ignoresLibrary, () =>
            {
                if (gitignore == null) EditorGUILayout.HelpBox("No .gitignore found in the project or its parent folders.", MessageType.Warning);
                else if (!ignoresLibrary) EditorGUILayout.HelpBox(gitignore + " doesn't seem to ignore Library/. The assistant keeps its logs there; they must not be committed.", MessageType.Warning);
            });

            // 5. Reminder
            EditorGUILayout.Space();
            EditorGUILayout.HelpBox("5. Commit .claude/settings.json, CLAUDE.md and the manifest changes (Packages/manifest.json and Packages/packages-lock.json).", MessageType.Info);
            EditorGUILayout.EndScrollView();
        }

        static void Item(string title, bool ok, Action body)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(ok ? "✓" : "✗", GUILayout.Width(16));
                    GUILayout.Label(title, EditorStyles.boldLabel);
                    GUILayout.FlexibleSpace();
                    GUILayout.Label(ok ? "OK" : "Needs fixing", EditorStyles.miniLabel);
                }
                body();
            }
        }

        async Task InstallPipeline()
        {
            m_PipelineBusy = true;
            m_PipelineStatus = "Running unity pipeline install…";
            Repaint();
            var r = await ProcessRunner.RunAsync(ToolBootstrapper.UnityCliExe,
                "pipeline install --project-path " + ProcessRunner.QuoteArg(Root),
                UnityCliStep.QuietEnv, Root, TimeSpan.FromMinutes(10));
            AssistantLog.Info("unity pipeline install: " + r);
            m_PipelineBusy = false;
            if (r.Ok || PipelinePresent())
            {
                m_PipelineStatus = "Installed. Commit Packages/manifest.json and Packages/packages-lock.json.";
                UnityEditor.PackageManager.Client.Resolve();
            }
            else if (r.ExitCode == UnityCliAuthStep.NotSignedInExitCode)
            {
                m_PipelineStatus = "Sign in to Unity first, then try again.";
                ToolBootstrapper.RequestAuthRecheck();
            }
            else
            {
                m_PipelineStatus = "That didn't work. Details are in the log (Diagnostics window).";
            }
            Repaint();
        }

        /// <summary>Template entries (dotted paths, and array items) missing from the project's settings.json.</summary>
        public static List<string> MissingSettings()
        {
            try
            {
                var template = Json.Parse(File.ReadAllText(SettingsTemplate));
                var existing = Json.Parse(File.ReadAllText(SettingsPath));
                return JsonDiff.Missing(template, existing);
            }
            catch (Exception ex)
            {
                return new List<string> { "Couldn't compare (" + ex.Message + ")" };
            }
        }

        static string FindGitignore()
        {
            for (var dir = new DirectoryInfo(Root); dir != null; dir = dir.Parent)
            {
                var p = Path.Combine(dir.FullName, ".gitignore");
                if (File.Exists(p)) return p;
                if (Directory.Exists(Path.Combine(dir.FullName, ".git"))) break;
            }
            return null;
        }

        public static bool GitignoreCoversLibrary(IEnumerable<string> lines) =>
            lines.Select(l => l.Trim()).Any(l =>
                !l.StartsWith("#") && !l.StartsWith("!") &&
                l.TrimStart('/').TrimEnd('/', '*').Replace("[Ll]", "L").Replace("[lL]", "L").EndsWith("Library", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Lists what a template JSON has that an existing JSON lacks (objects by key, arrays by item).</summary>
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
    }
}
