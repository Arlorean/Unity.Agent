using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>
    /// Puts a small Claude button in the Inspector header of every component whose script lives in the
    /// project (not a package or Unity itself) and has no [HelpURL]. Pressing it attaches the component to the
    /// next message in the Unity Agent window, as if it had been dragged there. The same action is in the
    /// component's ⋮ menu as "Ask Unity Agent About This".
    /// </summary>
    /// <remarks>
    /// The button is one of Unity's own header items, the row that holds help and presets, so Unity gives it the
    /// next free slot. Other tools add to the same row, and some only take a slot in Play mode (vInspector's
    /// Save button), so a fixed position would overlap them.
    /// </remarks>
    [InitializeOnLoad]
    public static class InspectorClaudeButton
    {
        const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        static readonly Dictionary<Type, bool> s_WantedByType = new Dictionary<Type, bool>();
        static GUIContent s_Content;

        static InspectorClaudeButton()
        {
            if (Application.isBatchMode) return;
            EditorApplication.update += RegisterWhenReady;
        }

        static void RegisterWhenReady()
        {
            try
            {
                if (!TryRegister()) return;
                UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            }
            catch (Exception ex)
            {
                // Inspector internals changed: stop quietly; the ⋮ menu item still works.
                AssistantLog.Warn("Inspector Claude button disabled: " + ex.Message);
            }
            EditorApplication.update -= RegisterWhenReady;
        }

        /// <summary>Adds the button after the header items already there. Adding it again does nothing.</summary>
        /// <returns>False while Unity has no list to add to: it makes one when it draws its first header.</returns>
        /// <exception cref="MissingMemberException">This version of Unity keeps its header items elsewhere.</exception>
        public static bool TryRegister()
        {
            var itemsField = typeof(EditorGUIUtility).GetField("s_EditorHeaderItemsMethods", AnyStatic)
                ?? throw new MissingFieldException(nameof(EditorGUIUtility), "s_EditorHeaderItemsMethods");
            var itemType = typeof(EditorGUIUtility).GetNestedType("HeaderItemDelegate", BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new MissingMemberException(nameof(EditorGUIUtility), "HeaderItemDelegate");
            if (!(itemsField.GetValue(null) is IList items)) return false;

            var item = Delegate.CreateDelegate(itemType, typeof(InspectorClaudeButton).GetMethod(nameof(DrawHeaderItem), AnyStatic));
            if (!items.Contains(item)) items.Add(item);
            return true;
        }

        /// <summary>Draws the button in the slot Unity offers. Returns whether it used the slot.</summary>
        static bool DrawHeaderItem(Rect slot, UnityEngine.Object[] targets)
        {
            if (targets.Length == 0 || !targets.All(t => t is Component c && IsProjectScriptWithoutHelp(c))) return false;

            s_Content ??= new GUIContent("", "Ask " + AssistantPaths.DisplayName + " about this component: adds it to your next message");
            bool pressed = GUI.Button(slot, s_Content, EditorStyles.iconButton);
            var icon = ClaudeIcon.Get(32);
            if (icon != null) GUI.DrawTexture(slot, icon, ScaleMode.ScaleToFit);
            if (pressed) AssistantWindow.AttachContext(targets);
            return true;
        }

        /// <summary>A MonoBehaviour whose script is under Assets/ and has no [HelpURL].</summary>
        public static bool IsProjectScriptWithoutHelp(Component c)
        {
            if (!(c is MonoBehaviour mb)) return false;
            var type = mb.GetType();
            if (!s_WantedByType.TryGetValue(type, out bool wanted))
                s_WantedByType[type] = wanted = !type.IsDefined(typeof(HelpURLAttribute), true) && IsInProject(MonoScript.FromMonoBehaviour(mb));
            return wanted;
        }

        static bool IsInProject(MonoScript script) =>
            script != null && AssetDatabase.GetAssetPath(script).StartsWith("Assets/", StringComparison.Ordinal);

        [MenuItem("CONTEXT/MonoBehaviour/Ask Unity Agent About This")]
        static void AskAboutThis(MenuCommand command)
        {
            if (command.context is Component c) AssistantWindow.AttachContext(new UnityEngine.Object[] { c });
        }
    }
}
