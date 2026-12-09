using UnityEditor.Toolbars;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>
    /// Main toolbar button with just the Claude icon (Unity 6.3+ MainToolbarElement API). Unity hides
    /// custom toolbar elements until the user turns them on: right-click the main toolbar and tick
    /// "Unity Agent/Open Assistant".
    /// </summary>
    static class AssistantToolbarButton
    {
        const string ElementPath = AssistantPaths.DisplayName + "/Open Assistant";

        [MainToolbarElement(ElementPath, defaultDockPosition = MainToolbarDockPosition.Right, defaultDockIndex = 200)]
        public static MainToolbarElement CreateButton()
        {
            var icon = ClaudeIcon.Get(32);
            var content = icon != null
                ? new MainToolbarContent(icon, AssistantPaths.DisplayName + " (Claude)")
                : new MainToolbarContent("Claude", AssistantPaths.DisplayName);
            return new MainToolbarButton(content, AssistantWindow.Open);
        }
    }
}
