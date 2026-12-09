using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>
    /// Preferences > Unity Agent: per-user settings shared by every project (and later other tools),
    /// stored in %LOCALAPPDATA%\AgentSessions\settings.json.
    /// </summary>
    static class AgentPreferencesProvider
    {
        public const string Path = "Preferences/" + AssistantPaths.DisplayName;

        [SettingsProvider]
        public static SettingsProvider Create() => new SettingsProvider(Path, SettingsScope.User)
        {
            label = AssistantPaths.DisplayName,
            keywords = new HashSet<string>(new[] { "AI", "Claude", "session", "model", "effort", "colour", "color", "tokens" }),
            guiHandler = _ => Draw(),
        };

        static readonly string[] s_ModelLabels = { "Default", "fable", "opus", "sonnet", "haiku", "Other…" };
        static readonly string[] s_EffortLabels = { "Default", "low", "medium", "high", "xhigh", "max" };

        static void Draw()
        {
            var s = AgentUserSettings.Instance;
            using (new EditorGUILayout.VerticalScope(new GUIStyle { padding = new RectOffset(10, 10, 6, 6) }))
            {
                EditorGUILayout.LabelField("These settings apply to every project on this computer.", EditorStyles.miniLabel);
                EditorGUILayout.LabelField("Saved in " + SessionStore.SettingsFile, EditorStyles.miniLabel);
                EditorGUILayout.Space();

                EditorGUI.BeginChangeCheck();
                EditorGUILayout.LabelField("New sessions", EditorStyles.boldLabel);
                int modelIndex = System.Array.IndexOf(AgentUserSettings.ModelAliases, s.defaultModel ?? "");
                if (modelIndex < 0) modelIndex = s_ModelLabels.Length - 1;
                modelIndex = EditorGUILayout.Popup(new GUIContent("Default model", "Model for new sessions. Each session can change it later; the change applies from that point on."), modelIndex, s_ModelLabels);
                string model = modelIndex < AgentUserSettings.ModelAliases.Length ? AgentUserSettings.ModelAliases[modelIndex] : s.defaultModel;
                if (modelIndex == s_ModelLabels.Length - 1)
                {
                    model = EditorGUILayout.DelayedTextField(new GUIContent("Model name", "A full model name, e.g. claude-sonnet-5-5"), model ?? "");
                    if (!string.IsNullOrWhiteSpace(model) && !ClaudeArgsBuilder.IsSafeModelName(model))
                        EditorGUILayout.HelpBox("Model names may only contain letters, numbers and . _ - : [ ]", MessageType.Warning);
                }
                int effortIndex = Mathf.Max(0, System.Array.IndexOf(AgentUserSettings.Efforts, s.defaultEffort ?? ""));
                effortIndex = EditorGUILayout.Popup(new GUIContent("Default effort", "How hard the model thinks. Higher is slower and costs more."), effortIndex, s_EffortLabels);

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Display", EditorStyles.boldLabel);
                bool stats = EditorGUILayout.Toggle(new GUIContent("Show time and tokens", "Small text under each question and reply: time, tokens in and out, API time and cost."), s.showStats);

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Block colours", EditorStyles.boldLabel);
                var c = s.colors ?? new BlockColors();
                var qa = EditorGUILayout.ColorField(new GUIContent("Question (Ask)"), AgentUserSettings.ParseColor(c.questionAsk, Color.clear), true, true, false);
                var ra = EditorGUILayout.ColorField(new GUIContent("Reply (Ask)"), AgentUserSettings.ParseColor(c.replyAsk, Color.clear), true, true, false);
                var qd = EditorGUILayout.ColorField(new GUIContent("Question (Do it)"), AgentUserSettings.ParseColor(c.questionDoIt, Color.clear), true, true, false);
                var rd = EditorGUILayout.ColorField(new GUIContent("Reply (Do it)"), AgentUserSettings.ParseColor(c.replyDoIt, Color.clear), true, true, false);
                bool reset = GUILayout.Button("Reset colours", GUILayout.Width(120));

                if (EditorGUI.EndChangeCheck() || reset)
                {
                    s.defaultModel = (model ?? "").Trim();
                    s.defaultEffort = AgentUserSettings.Efforts[effortIndex];
                    s.showStats = stats;
                    s.colors = reset ? new BlockColors() : new BlockColors
                    {
                        questionAsk = AgentUserSettings.ToHex(qa),
                        replyAsk = AgentUserSettings.ToHex(ra),
                        questionDoIt = AgentUserSettings.ToHex(qd),
                        replyDoIt = AgentUserSettings.ToHex(rd),
                    };
                    s.Save();
                }
            }
        }
    }
}
