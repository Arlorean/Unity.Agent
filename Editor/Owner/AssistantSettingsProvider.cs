using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>Project Settings > Unity Agent. Stored in ProjectSettings/UnityAgent.json and shared with the team.</summary>
    static class AssistantSettingsProvider
    {
        [SettingsProvider]
        public static SettingsProvider Create()
        {
            return new SettingsProvider("Project/" + AssistantPaths.DisplayName, SettingsScope.Project)
            {
                label = AssistantPaths.DisplayName,
                keywords = new HashSet<string>(new[] { "AI", "Claude", "assistant", "agent", "model" }),
                guiHandler = _ => Draw(),
            };
        }

        static void Draw()
        {
            var s = AssistantSettings.Instance;
            EditorGUI.BeginChangeCheck();
            using (new EditorGUILayout.VerticalScope(new GUIStyle { padding = new RectOffset(10, 10, 6, 6) }))
            {
                EditorGUILayout.LabelField("Saved in ProjectSettings/UnityAgent.json. Commit it to share with the team.", EditorStyles.miniLabel);
                EditorGUILayout.Space();

                var model = EditorGUILayout.DelayedTextField(new GUIContent("Model override", "Optional. A Claude Code model alias (fable, opus, sonnet, haiku) or full model name. Empty uses Claude Code's default."), s.model);
                if (!string.IsNullOrWhiteSpace(model) && !ClaudeArgsBuilder.IsSafeModelName(model))
                    EditorGUILayout.HelpBox("Model names may only contain letters, numbers and . _ - : [ ]", MessageType.Warning);

                var maxTurns = EditorGUILayout.IntField(new GUIContent("Max turns per question", "Stops very long answers. 0 means no limit."), s.maxTurns);
                var doIt = EditorGUILayout.Toggle(new GUIContent("Offer \"Do it\" mode", "When off, the assistant can only look and select, never change files."), s.offerDoItMode);
                var diag = EditorGUILayout.Toggle(new GUIContent("Show owner diagnostics", "Shows the cost of the last answer in the window footer."), s.showDiagnostics);

                if (EditorGUI.EndChangeCheck())
                {
                    s.model = (model ?? "").Trim();
                    s.maxTurns = Mathf.Max(0, maxTurns);
                    s.offerDoItMode = doIt;
                    s.showDiagnostics = diag;
                    s.Save();
                    AssistantSession.RaiseChanged();
                }

                EditorGUILayout.Space();
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Project Setup…")) ProjectSetupWindow.Open();
                    if (GUILayout.Button("Diagnostics…")) DiagnosticsWindow.Open();
                    if (GUILayout.Button("Create Encrypted Key File…")) KeyFileCreatorWindow.Open();
                }
            }
        }
    }
}
