using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityAgent
{
    /// <summary>
    /// Preferences > Unity Agent (UI Toolkit): per-user settings shared by every project (and later other
    /// tools), stored in %LOCALAPPDATA%\AgentSessions\settings.json.
    /// </summary>
    static class AgentPreferencesProvider
    {
        public const string Path = "Preferences/" + AssistantPaths.DisplayName;
        const string UssPath = "Packages/" + AssistantPaths.PackageName + "/Editor/UI/AssistantWindow.uss";

        [SettingsProvider]
        public static SettingsProvider Create() => new SettingsProvider(Path, SettingsScope.User)
        {
            label = AssistantPaths.DisplayName,
            keywords = new HashSet<string>(new[] { "AI", "Claude", "session", "model", "effort", "colour", "color", "tokens", "cost" }),
            activateHandler = (_, root) => Build(root),
        };

        static void Build(VisualElement root)
        {
            var style = AssetDatabase.LoadAssetAtPath<StyleSheet>(UssPath);
            if (style != null) root.styleSheets.Add(style);
            var page = new ScrollView();
            page.AddToClassList("ua-settings-page");
            root.Add(page);

            var s = AgentUserSettings.Instance;
            page.Add(Title(AssistantPaths.DisplayName));

            page.Add(Heading("New sessions"));
            // Names, versions and effort levels come from the Models API (fetched when the assistant window opens).
            ModelCatalog.Refresh();
            MenuDropdown model = null, effort = null;
            model = new MenuDropdown(() => SessionPanel.ModelMenu(s.DefaultModel, line =>
            {
                s.defaultModel = line;
                var efforts = ModelCatalog.EffortsFor(line);
                if (!efforts.Contains(s.DefaultEffort) && efforts.Count > 0) s.defaultEffort = efforts.Contains(AgentUserSettings.BuiltInDefaultEffort) ? AgentUserSettings.BuiltInDefaultEffort : efforts[efforts.Count - 1];
                s.Save();
                model.Text = ModelCatalog.DisplayName(line);
                effort.Text = ModelCatalog.Capitalize(s.DefaultEffort);
            })) { Text = ModelCatalog.DisplayName(s.DefaultModel) };
            page.Add(Row("Default model", "The model new sessions start with. Each session can change it later; the change applies from that point on. Marked \"(default)\" in the session's model menu.", model));

            effort = new MenuDropdown(() => SessionPanel.EffortMenu(s.DefaultModel, s.DefaultEffort, e =>
            {
                s.defaultEffort = e;
                s.Save();
                effort.Text = ModelCatalog.Capitalize(e);
            })) { Text = ModelCatalog.Capitalize(s.DefaultEffort) };
            page.Add(Row("Default effort", "How hard the model thinks. Higher is slower and costs more. Marked \"(default)\" in the session's effort menu.", effort));
            ModelCatalog.Changed += () => { model.Text = ModelCatalog.DisplayName(s.DefaultModel); };

            page.Add(Heading("Tools"));
            var mcp = new Toggle { value = s.useMcp };
            mcp.RegisterValueChangedCallback(e => { s.useMcp = e.newValue; s.Save(); });
            page.Add(Row("Use MCP servers", "Let the assistant use the MCP servers in a project's .mcp.json (for example a Unity MCP server). Off: it works with the live Editor through the Unity CLI only, and ignores MCP servers, which is faster and avoids problems when a server isn't running.", mcp));

            page.Add(Heading("Figures under questions and replies"));
            Toggle cost = null;
            var stats = new Toggle { value = s.showStats };
            stats.RegisterValueChangedCallback(e => { s.showStats = e.newValue; s.Save(); cost.SetEnabled(e.newValue); });
            page.Add(Row("Show time and tokens", "Small text under each question and reply: time, model, effort, tokens in and out, API time.", stats));
            cost = new Toggle { value = s.showCost };
            cost.SetEnabled(s.showStats);
            cost.RegisterValueChangedCallback(e => { s.showCost = e.newValue; s.Save(); });
            page.Add(Row("Show cost", "Also show what each answer cost, in US dollars.", cost));

            page.Add(Heading("Block colours"));
            var fields = new List<(ColorField field, Func<BlockColors, string> get, Action<BlockColors, string> set)>();
            void AddColor(string label, string tip, Func<BlockColors, string> get, Action<BlockColors, string> set)
            {
                var field = new ColorField { showAlpha = true, showEyeDropper = true, hdr = false, value = AgentUserSettings.ParseColor(get(s.colors), Color.clear) };
                field.RegisterValueChangedCallback(e => { set(s.colors, AgentUserSettings.ToHex(e.newValue)); s.Save(); });
                fields.Add((field, get, set));
                page.Add(Row(label, tip, field));
            }
            AddColor("Question (Ask)", "Background of your questions in Ask mode", c => c.questionAsk, (c, v) => c.questionAsk = v);
            AddColor("Reply (Ask)", "Background of replies in Ask mode", c => c.replyAsk, (c, v) => c.replyAsk = v);
            AddColor("Question (Do it)", "Background of your questions in Do it mode", c => c.questionDoIt, (c, v) => c.questionDoIt = v);
            AddColor("Reply (Do it)", "Background of replies in Do it mode", c => c.replyDoIt, (c, v) => c.replyDoIt = v);
            var reset = new Button(() =>
            {
                s.colors = new BlockColors();
                s.Save();
                foreach (var (field, get, _) in fields) field.SetValueWithoutNotify(AgentUserSettings.ParseColor(get(s.colors), Color.clear));
            }) { text = "Reset colours", tooltip = "Back to the standard blue (Ask) and orange (Do it)" };
            reset.AddToClassList("ua-settings-button");
            page.Add(reset);

            page.Add(Heading("About"));
            page.Add(Note("These settings apply to every project on this computer."));
            page.Add(SavedIn(ShortPath(SessionStore.SettingsFile), SessionStore.SettingsFile));
            page.Add(Row("Version", "The installed version of the " + AssistantPaths.DisplayName + " package.", new Label(PackageVersion)));
            page.Add(Row("Source", "The package's GitHub repository: source code, release notes and install instructions.", UrlLink(RepositoryUrl)));
        }

        /// <summary>"%LOCALAPPDATA%\AgentSessions\settings.json" rather than the full path with the user name.</summary>
        public static string ShortPath(string path)
        {
            var local = AssistantPaths.LocalAppData.TrimEnd(System.IO.Path.DirectorySeparatorChar, '/');
            return path.StartsWith(local, StringComparison.OrdinalIgnoreCase) ? "%LOCALAPPDATA%" + path.Substring(local.Length) : path;
        }

        public const string RepositoryUrl = "https://github.com/Arlorean/Unity.Agent";

        /// <summary>The installed package version, e.g. "0.2.4".</summary>
        public static string PackageVersion =>
            UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(AgentPreferencesProvider).Assembly)?.version ?? "unknown";

        /// <summary>A web link: click opens it in the browser, right-click copies it.</summary>
        public static Label UrlLink(string url)
        {
            var link = new Label(url) { tooltip = url + System.Environment.NewLine + "Click to open in your browser. Right-click to copy the link." };
            link.AddToClassList("ua-path-link");
            link.RegisterCallback<ClickEvent>(e => { if (e.button == 0) Application.OpenURL(url); });
            link.AddManipulator(new ContextualMenuManipulator(evt => evt.menu.AppendAction("Copy Link", _ => EditorGUIUtility.systemCopyBuffer = url)));
            return link;
        }

        /// <summary>"Saved in &lt;path&gt;" where the path is a link: click opens the file, right-click copies the path.</summary>
        public static VisualElement SavedIn(string shownPath, string fullPath)
        {
            var row = new VisualElement();
            row.AddToClassList("ua-saved-in");
            var label = new Label("Saved in");
            label.AddToClassList("ua-settings-note");
            row.Add(label);
            row.Add(PathLink(shownPath, fullPath));
            return row;
        }

        public static Label PathLink(string text, string fullPath)
        {
            var link = new Label(text) { tooltip = fullPath + System.Environment.NewLine + "Click to open. Right-click to copy the path." };
            link.AddToClassList("ua-path-link");
            link.RegisterCallback<ClickEvent>(e =>
            {
                if (e.button != 0) return;
                if (System.IO.File.Exists(fullPath)) EditorUtility.OpenWithDefaultApp(fullPath);
                else EditorUtility.RevealInFinder(System.IO.Path.GetDirectoryName(fullPath));
            });
            link.AddManipulator(new ContextualMenuManipulator(evt =>
            {
                evt.menu.AppendAction("Copy", _ => EditorGUIUtility.systemCopyBuffer = fullPath);
                evt.menu.AppendAction("Show in Explorer", _ => EditorUtility.RevealInFinder(fullPath));
            }));
            return link;
        }

        public static Label Title(string text)
        {
            var l = new Label(text);
            l.AddToClassList("ua-settings-title");
            return l;
        }

        public static Label Heading(string text)
        {
            var l = new Label(text);
            l.AddToClassList("ua-settings-heading");
            return l;
        }

        public static Label Note(string text)
        {
            var l = new Label(text);
            l.AddToClassList("ua-settings-note");
            return l;
        }

        /// <summary>A label + control row; the tooltip applies to both.</summary>
        public static VisualElement Row(string label, string tooltip, VisualElement control)
        {
            var row = new VisualElement { tooltip = tooltip };
            row.AddToClassList("ua-settings-row");
            var l = new Label(label) { tooltip = tooltip };
            l.AddToClassList("ua-settings-label");
            row.Add(l);
            control.AddToClassList("ua-settings-control");
            if (string.IsNullOrEmpty(control.tooltip)) control.tooltip = tooltip;
            row.Add(control);
            return row;
        }
    }
}
