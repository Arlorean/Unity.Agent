using System;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>Owner tool: setup status, paths, versions, doctor output and recent log lines.</summary>
    public class DiagnosticsWindow : EditorWindow
    {
        Vector2 m_Scroll;
        string m_Checks = "";
        bool m_Busy;
        string m_LogTail = "";

        [MenuItem(AssistantPaths.MenuRoot + "Diagnostics", priority = 102)]
        public static void Open()
        {
            var w = GetWindow<DiagnosticsWindow>(false, AssistantPaths.DisplayName + " Diagnostics");
            w.minSize = new Vector2(560, 480);
            w.m_LogTail = AssistantLog.Tail(200);
        }

        void OnEnable()
        {
            BootstrapState.Changed += Repaint;
            m_LogTail = AssistantLog.Tail(200);
        }

        void OnDisable() => BootstrapState.Changed -= Repaint;

        void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                using (new EditorGUI.DisabledScope(m_Busy))
                    if (GUILayout.Button(m_Busy ? "Running…" : "Run checks (versions, doctor)", EditorStyles.toolbarButton)) _ = RunChecks();
                if (GUILayout.Button("Re-run setup", EditorStyles.toolbarButton)) ToolBootstrapper.RerunAll();
                if (GUILayout.Button("Refresh log", EditorStyles.toolbarButton)) m_LogTail = AssistantLog.Tail(200);
                if (GUILayout.Button("Open log folder", EditorStyles.toolbarButton)) { AssistantPaths.EnsureDir(AssistantPaths.LogsDir); EditorUtility.RevealInFinder(AssistantLog.TodayLogPath); }
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Remove stored key", EditorStyles.toolbarButton)) RemoveKey();
                if (GUILayout.Button("Copy all", EditorStyles.toolbarButton)) EditorGUIUtility.systemCopyBuffer = AllText();
            }

            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            EditorGUILayout.LabelField("Setup", EditorStyles.boldLabel);
            foreach (var s in BootstrapState.Steps)
                EditorGUILayout.LabelField($"{s.id}", $"{s.status}  {s.message}");
            if (BootstrapState.Steps.Count == 0) EditorGUILayout.LabelField("Not started yet.");

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("This computer", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("API key stored", WindowsCredentialStore.HasKey ? "Yes (Windows Credential Manager)" : "No");
            EditorGUILayout.SelectableLabel(PathsText(), EditorStyles.wordWrappedLabel, GUILayout.Height(110));

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Checks", EditorStyles.boldLabel);
            EditorGUILayout.TextArea(string.IsNullOrEmpty(m_Checks) ? "Press \"Run checks\"." : m_Checks, GUILayout.MinHeight(80));

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Step details", EditorStyles.boldLabel);
            EditorGUILayout.TextArea(BootstrapState.DetailsText(), GUILayout.MinHeight(60));

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Last 200 log lines", EditorStyles.boldLabel);
            EditorGUILayout.TextArea(m_LogTail, GUILayout.MinHeight(200));
            EditorGUILayout.EndScrollView();
        }

        static string PathsText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Project: " + AssistantPaths.ProjectRoot);
            sb.AppendLine("Data folder: " + AssistantPaths.DataRoot);
            sb.AppendLine("Sessions: " + SessionStore.Root);
            sb.AppendLine("Log file: " + AssistantLog.TodayLogPath);
            sb.AppendLine("claude.exe: " + (ToolBootstrapper.ClaudeExe ?? "(not found yet)"));
            sb.AppendLine("unity.exe: " + (ToolBootstrapper.UnityCliExe ?? "(not found yet)"));
            sb.AppendLine("Package: " + AssistantPaths.PackageRoot);
            return sb.ToString();
        }

        async Task RunChecks()
        {
            m_Busy = true;
            m_Checks = "Running…";
            Repaint();
            var sb = new StringBuilder();
            var claude = ToolBootstrapper.ClaudeExe;
            var unity = ToolBootstrapper.UnityCliExe;
            try
            {
                if (claude != null)
                {
                    sb.AppendLine("$ claude --version").AppendLine(Out(await ProcessRunner.RunAsync(claude, "--version", null, null, TimeSpan.FromSeconds(60))));
                    sb.AppendLine("$ claude doctor").AppendLine(Out(await ProcessRunner.RunAsync(claude, "doctor", new System.Collections.Generic.Dictionary<string, string> { ["NO_COLOR"] = "1" }, null, TimeSpan.FromSeconds(90))));
                    sb.AppendLine("$ claude plugin list").AppendLine(Out(await ProcessRunner.RunAsync(claude, "plugin list", new System.Collections.Generic.Dictionary<string, string> { ["NO_COLOR"] = "1" }, null, TimeSpan.FromSeconds(90))));
                }
                else sb.AppendLine("claude.exe not available.");
                if (unity != null)
                {
                    sb.AppendLine("$ unity --version").AppendLine(Out(await ProcessRunner.RunAsync(unity, "--version", UnityCliStep.QuietEnv, null, TimeSpan.FromSeconds(60))));
                    sb.AppendLine("$ unity auth status").AppendLine(Out(await ProcessRunner.RunAsync(unity, "auth status", UnityCliStep.QuietEnv, null, TimeSpan.FromSeconds(60))));
                    sb.AppendLine("$ unity doctor").AppendLine(Out(await ProcessRunner.RunAsync(unity, "doctor", UnityCliStep.QuietEnv, null, TimeSpan.FromSeconds(120))));
                }
                else sb.AppendLine("unity.exe not available.");
            }
            catch (Exception ex)
            {
                sb.AppendLine("Checks failed: " + ex.Message);
            }
            m_Checks = AssistantLog.Redact(sb.ToString());
            m_LogTail = AssistantLog.Tail(200);
            m_Busy = false;
            Repaint();
        }

        static string Out(ProcessResult r)
        {
            var s = (r.StdOut + (string.IsNullOrWhiteSpace(r.StdErr) ? "" : "\n" + r.StdErr)).Trim();
            if (r.StartError != null) s += "\n(could not start: " + r.StartError + ")";
            if (r.TimedOut) s += "\n(timed out)";
            if (r.ExitCode != 0) s += "\n(exit code " + r.ExitCode + ")";
            // Strip ANSI colour codes.
            return System.Text.RegularExpressions.Regex.Replace(s, @"\x1B\[[0-9;?]*[A-Za-z]", "");
        }

        void RemoveKey()
        {
            if (!EditorUtility.DisplayDialog("Remove stored key", "Remove the AI key from this computer? The assistant will ask for it again.", "Remove", "Cancel")) return;
            try
            {
                WindowsCredentialStore.Delete();
                AssistantLog.Info("Stored API key removed by owner.");
                SessionCatalog.RaiseChanged();
            }
            catch (Exception ex)
            {
                EditorUtility.DisplayDialog("Remove stored key", "Couldn't remove the key: " + ex.Message, "OK");
            }
        }

        string AllText()
        {
            var sb = new StringBuilder();
            sb.AppendLine(BootstrapState.DetailsText());
            sb.AppendLine("API key stored: " + (WindowsCredentialStore.HasKey ? "yes" : "no"));
            sb.AppendLine(PathsText());
            sb.AppendLine(m_Checks);
            sb.AppendLine("--- log ---");
            sb.AppendLine(m_LogTail);
            return AssistantLog.Redact(sb.ToString());
        }
    }
}
