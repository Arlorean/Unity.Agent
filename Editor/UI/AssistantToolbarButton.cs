using System;
using System.Collections;
using System.Reflection;
using UnityEditor;
using UnityEditor.Toolbars;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>
    /// Main toolbar button with just the Claude icon, next to the Play controls (Unity 6.3+ MainToolbarElement API).
    /// Unity hides custom toolbar elements by default, so the first time the package loads on a machine it turns
    /// the button on. After that the user's choice (right-click the toolbar, "Unity Agent/Open Assistant") is kept.
    /// </summary>
    [InitializeOnLoad]
    static class AssistantToolbarButton
    {
        const string ElementPath = AssistantPaths.DisplayName + "/Open Assistant";
        const string ShownOnceKey = "UnityAgent.ToolbarButtonShownOnce";

        [MainToolbarElement(ElementPath, defaultDockPosition = MainToolbarDockPosition.Middle, defaultDockIndex = 200)]
        public static MainToolbarElement CreateButton()
        {
            var icon = ClaudeIcon.Get(32);
            var content = icon != null
                ? new MainToolbarContent(icon, AssistantPaths.DisplayName + " (Claude)")
                : new MainToolbarContent("Claude", AssistantPaths.DisplayName);
            return new MainToolbarButton(content, AssistantWindow.Open);
        }

        static AssistantToolbarButton()
        {
            if (Application.isBatchMode || EditorPrefs.GetBool(ShownOnceKey, false)) return;
            int attempts = 0;
            EditorApplication.CallbackFunction tryShow = null;
            tryShow = () =>
            {
                // The toolbar is built a little after load; retry for a few seconds.
                if (ShowOnce() || ++attempts > 600) EditorApplication.update -= tryShow;
            };
            EditorApplication.update += tryShow;
        }

        /// <summary>Turns the button on in the main toolbar. Uses the toolbar window's overlay canvas (internal).</summary>
        static bool ShowOnce()
        {
            try
            {
                var toolbarType = typeof(EditorWindow).Assembly.GetType("UnityEditor.MainToolbarWindow");
                if (toolbarType == null) return true; // API changed: give up quietly.
                var windows = Resources.FindObjectsOfTypeAll(toolbarType);
                if (windows.Length == 0) return false;
                var canvas = typeof(EditorWindow).GetProperty("overlayCanvas", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)?.GetValue(windows[0]);
                var overlays = canvas?.GetType().GetProperty("overlays", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)?.GetValue(canvas) as IEnumerable;
                if (overlays == null) return false;
                foreach (UnityEditor.Overlays.Overlay o in overlays)
                {
                    if (o.id != ElementPath) continue;
                    o.displayed = true;
                    EditorPrefs.SetBool(ShownOnceKey, true);
                    AssistantLog.Info("Turned on the Unity Agent toolbar button.");
                    return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                AssistantLog.Warn("Couldn't turn on the toolbar button: " + ex.Message);
                return true;
            }
        }
    }
}
