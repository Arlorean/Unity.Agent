using UnityEditor;
using UnityEditor.Toolbars;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>
    /// Main toolbar button (Unity 6.3+ MainToolbarElement API). Unity hides custom toolbar elements
    /// until the user turns them on: right-click the main toolbar and tick "Unity Agent/Open Assistant".
    /// </summary>
    static class AssistantToolbarButton
    {
        const string ElementPath = AssistantPaths.DisplayName + "/Open Assistant";

        [MainToolbarElement(ElementPath, defaultDockPosition = MainToolbarDockPosition.Right, defaultDockIndex = 200)]
        public static MainToolbarElement CreateButton()
        {
            var icon = EditorGUIUtility.IconContent("console.infoicon.sml").image as Texture2D;
            var content = new MainToolbarContent("Assistant", icon, AssistantPaths.DisplayName);
            return new MainToolbarButton(content, AssistantWindow.Open);
        }
    }
}
