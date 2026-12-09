using System;
using UnityEditor;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>A small modal window asking for a name (new folder, rename).</summary>
    public class NamePrompt : EditorWindow
    {
        string m_Value = "";
        string m_Message = "";
        Action<string> m_OnOk;
        bool m_Focused;

        public static void Show(string title, string message, string initial, Action<string> onOk)
        {
            var w = CreateInstance<NamePrompt>();
            w.titleContent = new GUIContent(title);
            w.m_Message = message;
            w.m_Value = initial ?? "";
            w.m_OnOk = onOk;
            var size = new Vector2(340, 96);
            var main = EditorGUIUtility.GetMainWindowPosition();
            w.position = new Rect(main.center - size / 2, size);
            w.ShowModalUtility();
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField(m_Message, EditorStyles.wordWrappedLabel);
            GUI.SetNextControlName("name");
            m_Value = EditorGUILayout.TextField(m_Value);
            if (!m_Focused) { EditorGUI.FocusTextInControl("name"); m_Focused = true; }

            var e = Event.current;
            bool enter = e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter);
            bool escape = e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape;
            GUILayout.FlexibleSpace();
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Cancel", GUILayout.Width(80)) || escape) { Close(); GUIUtility.ExitGUI(); }
                using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(m_Value)))
                    if ((GUILayout.Button("OK", GUILayout.Width(80)) || enter) && !string.IsNullOrWhiteSpace(m_Value))
                    {
                        var v = m_Value.Trim();
                        var cb = m_OnOk;
                        Close();
                        cb?.Invoke(v);
                        GUIUtility.ExitGUI();
                    }
            }
        }
    }
}
