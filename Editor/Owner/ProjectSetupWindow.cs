using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityAgent
{
    /// <summary>Owner tool (UI Toolkit): one-time per-project setup. Each item has a status and a Fix button.</summary>
    public class ProjectSetupWindow : EditorWindow
    {
        const string UssPath = "Packages/" + AssistantPaths.PackageName + "/Editor/UI/AssistantWindow.uss";

        string m_PipelineStatus = "";
        bool m_PipelineBusy;
        VisualElement m_List;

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
            w.minSize = new Vector2(540, 440);
        }

        void OnFocus() => Refresh();

        public void CreateGUI()
        {
            var style = AssetDatabase.LoadAssetAtPath<StyleSheet>(UssPath);
            if (style != null) rootVisualElement.styleSheets.Add(style);
            var page = new ScrollView();
            page.AddToClassList("ua-settings-page");
            rootVisualElement.Add(page);
            page.Add(AgentPreferencesProvider.Note("Run this once per project, then commit the results."));
            m_List = new VisualElement();
            page.Add(m_List);
            Refresh();
        }

        static bool PipelinePresent() => File.Exists(ManifestPath) && File.ReadAllText(ManifestPath).Contains("\"" + ProjectCheckStep.PipelinePackage + "\"");

        void Refresh()
        {
            if (m_List == null) return;
            m_List.Clear();

            // 1. Pipeline package
            {
                var item = Item("1. Unity Pipeline package", PipelinePresent(), "Lets the assistant control the Editor through the Unity CLI.");
                if (!PipelinePresent())
                {
                    if (ToolBootstrapper.UnityCliExe == null)
                        item.Add(new HelpBox("The Unity CLI isn't ready yet. Wait for setup to finish (see Diagnostics).", HelpBoxMessageType.Info));
                    else if (BootstrapState.NeedsUnitySignIn)
                    {
                        item.Add(new HelpBox("Sign in to Unity first.", HelpBoxMessageType.Info));
                        item.Add(Fix("Sign in to Unity", ToolBootstrapper.SignInToUnity, "Opens your browser to sign in to Unity once"));
                    }
                    var fix = Fix(m_PipelineBusy ? "Installing…" : "Fix: run unity pipeline install", () => _ = InstallPipeline(), "Adds com.unity.pipeline to Packages/manifest.json");
                    fix.SetEnabled(!m_PipelineBusy && ToolBootstrapper.UnityCliExe != null);
                    item.Add(fix);
                }
                if (!string.IsNullOrEmpty(m_PipelineStatus)) item.Add(new HelpBox(m_PipelineStatus, HelpBoxMessageType.None));
                m_List.Add(item);
            }

            // 2. .claude/settings.json
            {
                var missing = File.Exists(SettingsPath) ? MissingSettings() : null;
                bool ok = File.Exists(SettingsPath) && (missing == null || missing.Count == 0);
                var item = Item("2. .claude/settings.json", ok, "Settings for anyone who also uses Claude Code in this project (plugin, safety rules).");
                if (!File.Exists(SettingsPath))
                {
                    item.Add(Fix("Fix: copy from template", () =>
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
                        File.Copy(SettingsTemplate, SettingsPath);
                        AssistantLog.Info("Copied .claude/settings.json from template");
                        Refresh();
                    }, SettingsTemplate));
                }
                else if (missing != null && missing.Count > 0)
                {
                    item.Add(new HelpBox("The file exists, so it wasn't overwritten. These template entries are missing; add them by hand:\n• " + string.Join("\n• ", missing), HelpBoxMessageType.Warning));
                    var row = new VisualElement();
                    row.AddToClassList("ua-settings-buttons");
                    row.Add(Fix("Open settings.json", () => EditorUtility.OpenWithDefaultApp(SettingsPath), SettingsPath));
                    row.Add(Fix("Open template", () => EditorUtility.OpenWithDefaultApp(SettingsTemplate), SettingsTemplate));
                    row.Add(Fix("Re-check", Refresh, "Check the file again"));
                    item.Add(row);
                }
                m_List.Add(item);
            }

            // 3. CLAUDE.md
            {
                var item = Item("3. CLAUDE.md", File.Exists(ClaudeMdPath), "Tells the assistant about your game. Fill it in after copying it.");
                if (!File.Exists(ClaudeMdPath))
                    item.Add(Fix("Fix: copy starter and open it", () =>
                    {
                        File.Copy(ClaudeMdTemplate, ClaudeMdPath);
                        AssistantLog.Info("Copied CLAUDE.md from template");
                        EditorUtility.OpenWithDefaultApp(ClaudeMdPath);
                        Refresh();
                    }, ClaudeMdTemplate));
                else
                    item.Add(Fix("Open CLAUDE.md", () => EditorUtility.OpenWithDefaultApp(ClaudeMdPath), ClaudeMdPath));
                m_List.Add(item);
            }

            // 4. .gitignore
            {
                var gitignore = FindGitignore();
                bool ignoresLibrary = gitignore != null && GitignoreCoversLibrary(File.ReadAllLines(gitignore));
                var item = Item("4. .gitignore covers Library/", ignoresLibrary, "The assistant keeps logs in Library/; they must not be committed.");
                if (gitignore == null) item.Add(new HelpBox("No .gitignore found in the project or its parent folders.", HelpBoxMessageType.Warning));
                else if (!ignoresLibrary) item.Add(new HelpBox(gitignore + " doesn't seem to ignore Library/.", HelpBoxMessageType.Warning));
                m_List.Add(item);
            }

            m_List.Add(new HelpBox("5. Commit .claude/settings.json, CLAUDE.md and the manifest changes (Packages/manifest.json and Packages/packages-lock.json).", HelpBoxMessageType.Info));
        }

        static VisualElement Item(string title, bool ok, string description)
        {
            var box = new VisualElement();
            box.AddToClassList("ua-box");
            var head = new VisualElement();
            head.AddToClassList("ua-setup-item-head");
            var icon = new Label(ok ? "✓" : "✗");
            icon.AddToClassList(ok ? "ua-ok" : "ua-not-ok");
            head.Add(icon);
            var t = new Label(title);
            t.AddToClassList("ua-box-heading");
            head.Add(t);
            var spacer = new VisualElement();
            spacer.AddToClassList("ua-spacer");
            head.Add(spacer);
            var state = new Label(ok ? "OK" : "Needs fixing");
            state.AddToClassList("ua-settings-note");
            head.Add(state);
            box.Add(head);
            box.Add(AgentPreferencesProvider.Note(description));
            return box;
        }

        static Button Fix(string text, Action action, string tooltip)
        {
            var b = new Button(action) { text = text, tooltip = tooltip };
            b.AddToClassList("ua-settings-button");
            return b;
        }

        async Task InstallPipeline()
        {
            m_PipelineBusy = true;
            m_PipelineStatus = "Running unity pipeline install…";
            Refresh();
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
            else m_PipelineStatus = "That didn't work. Details are in the log (Diagnostics window).";
            Refresh();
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
