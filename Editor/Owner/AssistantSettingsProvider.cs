using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityAgent
{
    /// <summary>Project Settings > Unity Agent (UI Toolkit). Stored in ProjectSettings/UnityAgent.json and shared with the team.</summary>
    static class AssistantSettingsProvider
    {
        const string UssPath = "Packages/" + AssistantPaths.PackageName + "/Editor/UI/AssistantWindow.uss";

        [SettingsProvider]
        public static SettingsProvider Create() => new SettingsProvider("Project/" + AssistantPaths.DisplayName, SettingsScope.Project)
        {
            label = AssistantPaths.DisplayName,
            keywords = new HashSet<string>(new[] { "AI", "Claude", "assistant", "agent", "turns", "Do it" }),
            activateHandler = (_, root) => Build(root),
        };

        static void Build(VisualElement root)
        {
            var style = AssetDatabase.LoadAssetAtPath<StyleSheet>(UssPath);
            if (style != null) root.styleSheets.Add(style);
            var page = new ScrollView();
            page.AddToClassList("ua-settings-page");
            root.Add(page);

            var s = AssistantSettings.Instance;
            page.Add(AgentPreferencesProvider.Title(AssistantPaths.DisplayName));
            page.Add(AgentPreferencesProvider.Note("Saved in ProjectSettings/UnityAgent.json. Commit it to share with the team. Each person picks their own default model and effort in Preferences > Unity Agent."));

            var maxTurns = new IntegerField { value = s.maxTurns };
            maxTurns.RegisterValueChangedCallback(e =>
            {
                s.maxTurns = Mathf.Max(0, e.newValue);
                s.Save();
            });
            page.Add(AgentPreferencesProvider.Row("Max steps per question", "Stops very long answers. 0 means no limit.", maxTurns));

            var doIt = new Toggle { value = s.offerDoItMode };
            doIt.RegisterValueChangedCallback(e =>
            {
                s.offerDoItMode = e.newValue;
                s.Save();
                SessionCatalog.RaiseChanged();
            });
            page.Add(AgentPreferencesProvider.Row("Offer \"Do it\" mode", "When off, the assistant can only look and select, never change files.", doIt));

            var buttons = new VisualElement();
            buttons.AddToClassList("ua-settings-buttons");
            buttons.Add(new Button(ProjectSetupWindow.Open) { text = "Project Setup…", tooltip = "One-time setup for this project" });
            buttons.Add(new Button(DiagnosticsWindow.Open) { text = "Diagnostics…", tooltip = "Setup status, versions and logs" });
            buttons.Add(new Button(KeyFileCreatorWindow.Open) { text = "Create Encrypted Key File…", tooltip = "Make an .aikey file to send the AI key to a teammate" });
            buttons.Add(new Button(() => SettingsService.OpenUserPreferences(AgentPreferencesProvider.Path)) { text = "Preferences…", tooltip = "Your default model and effort, colours and figures" });
            page.Add(buttons);
        }
    }
}
