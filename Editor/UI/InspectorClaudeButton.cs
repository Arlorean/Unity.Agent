using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityAgent
{
    /// <summary>
    /// Puts a small Claude button in the Inspector header of every component whose script lives in the
    /// project (not a package or Unity itself) and has no [HelpURL], in the slot where Unity would show the
    /// help (?) icon. Pressing it attaches the component to the next message in the Unity Agent window, as if
    /// it had been dragged there. The same action is in the component's ⋮ menu as "Ask Unity Agent About This".
    /// </summary>
    [InitializeOnLoad]
    static class InspectorClaudeButton
    {
        const string ButtonName = "ua-claude-help";
        static double s_Next;
        static Type s_InspectorType;
        static PropertyInfo s_EditorProperty;

        static InspectorClaudeButton()
        {
            if (Application.isBatchMode) return;
            s_InspectorType = typeof(Editor).Assembly.GetType("UnityEditor.InspectorWindow");
            EditorApplication.update += Update;
        }

        static void Update()
        {
            if (EditorApplication.timeSinceStartup < s_Next || s_InspectorType == null) return;
            s_Next = EditorApplication.timeSinceStartup + 0.4;
            try
            {
                foreach (EditorWindow w in Resources.FindObjectsOfTypeAll(s_InspectorType))
                    Decorate(w.rootVisualElement);
            }
            catch (Exception ex)
            {
                // Inspector internals changed: stop quietly; the ⋮ menu item still works.
                AssistantLog.Warn("Inspector Claude button disabled: " + ex.Message);
                EditorApplication.update -= Update;
            }
        }

        static void Decorate(VisualElement root)
        {
            root.Query<VisualElement>().Where(e => e.GetType().Name == "EditorElement").ForEach(element =>
            {
                // The header is an IMGUIContainer named "<Title>Header" inside an unnamed container (EditorElement's first child).
                VisualElement header = null;
                for (int i = 0; i < element.hierarchy.childCount && header == null; i++)
                {
                    var child = element.hierarchy[i];
                    for (int j = 0; j < child.hierarchy.childCount; j++)
                        if (child.hierarchy[j] is IMGUIContainer g && g.name.EndsWith("Header", StringComparison.Ordinal)) { header = child; break; }
                }
                if (header == null) return;
                var targets = Targets(element);
                bool wanted = targets.Count > 0 && targets.All(IsProjectScriptWithoutHelp);
                var existing = header.Q<Button>(ButtonName);
                if (!wanted)
                {
                    existing?.RemoveFromHierarchy();
                    return;
                }
                if (existing != null) return;
                header.Add(MakeButton(element));
            });
        }

        static List<Component> Targets(VisualElement editorElement)
        {
            if (s_EditorProperty == null)
                s_EditorProperty = editorElement.GetType().GetProperty("editor", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var editor = s_EditorProperty?.GetValue(editorElement) as Editor;
            return editor == null ? new List<Component>() : editor.targets.OfType<Component>().ToList();
        }

        /// <summary>A MonoBehaviour whose script is under Assets/ and has no [HelpURL].</summary>
        public static bool IsProjectScriptWithoutHelp(Component c)
        {
            if (!(c is MonoBehaviour mb)) return false;
            if (mb.GetType().GetCustomAttributes(typeof(HelpURLAttribute), true).Length > 0) return false;
            var script = MonoScript.FromMonoBehaviour(mb);
            var path = script != null ? AssetDatabase.GetAssetPath(script) : null;
            return !string.IsNullOrEmpty(path) && path.StartsWith("Assets/", StringComparison.Ordinal);
        }

        static Button MakeButton(VisualElement editorElement)
        {
            var b = new Button(() =>
            {
                var targets = Targets(editorElement);
                if (targets.Count > 0) AssistantWindow.AttachContext(targets.Cast<UnityEngine.Object>().ToArray());
            })
            {
                name = ButtonName,
                tooltip = "Ask " + AssistantPaths.DisplayName + " about this component: adds it to your next message",
            };
            // Sits where Unity puts the help (?) icon, which project scripts without [HelpURL] leave empty.
            var s = b.style;
            s.position = Position.Absolute;
            s.right = 43;
            s.top = 3;
            s.width = 16;
            s.height = 16;
            s.paddingLeft = s.paddingRight = s.paddingTop = s.paddingBottom = 0;
            s.marginLeft = s.marginRight = s.marginTop = s.marginBottom = 0;
            s.borderLeftWidth = s.borderRightWidth = s.borderTopWidth = s.borderBottomWidth = 0;
            s.backgroundColor = Color.clear;
            var img = new Image { image = ClaudeIcon.Get(32), scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            img.style.flexGrow = 1;
            b.Add(img);
            return b;
        }

        [MenuItem("CONTEXT/MonoBehaviour/Ask Unity Agent About This")]
        static void AskAboutThis(MenuCommand command)
        {
            if (command.context is Component c) AssistantWindow.AttachContext(new UnityEngine.Object[] { c });
        }
    }
}
