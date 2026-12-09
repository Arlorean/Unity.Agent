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
            page.Add(Note("These settings apply to every project on this computer."));
            var file = Note("Saved in " + SessionStore.SettingsFile);
            file.tooltip = SessionStore.SettingsFile;
            page.Add(file);

            page.Add(Heading("New sessions"));
            MenuDropdown model = null, effort = null;
            model = new MenuDropdown(() =>
            {
                var list = new List<MenuEntry>();
                for (int i = 0; i < AgentUserSettings.ModelAliases.Length; i++)
                {
                    var name = AgentUserSettings.ModelAliases[i];
                    list.Add(new MenuEntry
                    {
                        Label = name, Tooltip = AgentUserSettings.ModelDescriptions[i], Checked = name == s.DefaultModel,
                        Action = () => { s.defaultModel = name; s.Save(); model.Text = name; },
                    });
                }
                return list;
            }) { Text = s.DefaultModel };
            page.Add(Row("Default model", "The model new sessions start with. Each session can change it later; the change applies from that point on. Shown with * in the session.", model));

            effort = new MenuDropdown(() =>
            {
                var list = new List<MenuEntry>();
                for (int i = 0; i < AgentUserSettings.Efforts.Length; i++)
                {
                    var e = AgentUserSettings.Efforts[i];
                    list.Add(new MenuEntry
                    {
                        Label = e, Tooltip = AgentUserSettings.EffortDescriptions[i], Checked = e == s.DefaultEffort,
                        Action = () => { s.defaultEffort = e; s.Save(); effort.Text = e; },
                    });
                }
                return list;
            }) { Text = s.DefaultEffort };
            page.Add(Row("Default effort", "How hard the model thinks. Higher is slower and costs more. Shown with * in the session.", effort));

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
