using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityAgent
{
    /// <summary>Owner tool (UI Toolkit): setup status, paths, versions, doctor output and recent log lines.</summary>
    public class DiagnosticsWindow : EditorWindow
    {
        const string UssPath = "Packages/" + AssistantPaths.PackageName + "/Editor/UI/AssistantWindow.uss";

        VisualElement m_Steps;
        Label m_KeyState;
        TextField m_Paths, m_Checks, m_Details, m_Log;
        ToolbarButton m_RunChecks;
        bool m_Busy;
        string m_ChecksText = "";

        [MenuItem(AssistantPaths.MenuRoot + "Diagnostics", priority = 102)]
        public static void Open()
        {
            var w = GetWindow<DiagnosticsWindow>(false, AssistantPaths.DisplayName + " Diagnostics");
            w.minSize = new Vector2(580, 500);
        }

        void OnEnable() => BootstrapState.Changed += Refresh;
        void OnDisable() => BootstrapState.Changed -= Refresh;

        public void CreateGUI()
        {
            var style = AssetDatabase.LoadAssetAtPath<StyleSheet>(UssPath);
            if (style != null) rootVisualElement.styleSheets.Add(style);

            var bar = new Toolbar();
            m_RunChecks = new ToolbarButton(() => _ = RunChecks()) { text = "Run checks", tooltip = "claude --version, claude doctor, plugin list, unity --version, auth status, unity doctor" };
            bar.Add(m_RunChecks);
            bar.Add(new ToolbarButton(ToolBootstrapper.RerunAll) { text = "Re-run setup", tooltip = "Run the background setup again (detect, install, update)" });
            bar.Add(new ToolbarButton(Refresh) { text = "Refresh", tooltip = "Reload the status and log" });
            bar.Add(new ToolbarButton(() => { AssistantPaths.EnsureDir(AssistantPaths.LogsDir); EditorUtility.RevealInFinder(AssistantLog.TodayLogPath); }) { text = "Open log folder", tooltip = AssistantPaths.LogsDir });
            bar.Add(new ToolbarSpacer { flex = true });
            ToolbarButton remove = null;
            remove = new ToolbarButton(() => PopupMenu.Confirm(remove, new Vector2(remove.worldBound.x, remove.worldBound.yMax),
                "Remove the AI key from this computer? The assistant will ask for it again.", "Remove stored key", RemoveKey)) { text = "Remove stored key", tooltip = "Delete the AI key from Windows Credential Manager on this computer" };
            bar.Add(remove);
            bar.Add(new ToolbarButton(() => EditorGUIUtility.systemCopyBuffer = AllText()) { text = "Copy all", tooltip = "Copy everything on this page (no keys)" });
            rootVisualElement.Add(bar);

            var page = new ScrollView();
            page.AddToClassList("ua-settings-page");
            rootVisualElement.Add(page);

            page.Add(AgentPreferencesProvider.Heading("Setup"));
            m_Steps = new VisualElement();
            page.Add(m_Steps);

            page.Add(AgentPreferencesProvider.Heading("This computer"));
            m_KeyState = new Label();
            page.Add(m_KeyState);
            m_Paths = ReadOnlyText(90);
            page.Add(m_Paths);

            page.Add(AgentPreferencesProvider.Heading("Checks"));
            m_Checks = ReadOnlyText(100);
            page.Add(m_Checks);

            page.Add(AgentPreferencesProvider.Heading("Step details"));
            m_Details = ReadOnlyText(70);
            page.Add(m_Details);

            page.Add(AgentPreferencesProvider.Heading("Last 200 log lines"));
            m_Log = ReadOnlyText(220);
            page.Add(m_Log);

            Refresh();
        }

        static TextField ReadOnlyText(float minHeight)
        {
            var t = new TextField { multiline = true, isReadOnly = true, verticalScrollerVisibility = ScrollerVisibility.Auto };
            t.AddToClassList("ua-diag-text");
            t.style.minHeight = minHeight;
            return t;
        }

        void Refresh()
        {
            if (m_Steps == null) return;
            m_Steps.Clear();
            foreach (var s in BootstrapState.Steps)
            {
                var row = new VisualElement { tooltip = s.details };
                row.AddToClassList("ua-settings-row");
                var name = new Label(s.id);
                name.AddToClassList("ua-settings-label");
                row.Add(name);
                row.Add(new Label(s.status + "  " + s.message));
                m_Steps.Add(row);
            }
            if (BootstrapState.Steps.Count == 0) m_Steps.Add(new Label("Not started yet."));
            foreach (var line in AutoProjectSetup.Status) m_Steps.Add(new Label("project: " + line));
            m_KeyState.text = "API key stored: " + (WindowsCredentialStore.HasKey ? "yes (Windows Credential Manager)" : "no");
            m_Paths.SetValueWithoutNotify(PathsText());
            m_Checks.SetValueWithoutNotify(string.IsNullOrEmpty(m_ChecksText) ? "Press \"Run checks\"." : m_ChecksText);
            m_Details.SetValueWithoutNotify(BootstrapState.DetailsText());
            m_Log.SetValueWithoutNotify(AssistantLog.Tail(200));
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
            sb.Append("Package: " + AssistantPaths.PackageRoot);
            return sb.ToString();
        }

        async Task RunChecks()
        {
            if (m_Busy) return;
            m_Busy = true;
            m_RunChecks.SetEnabled(false);
            m_ChecksText = "Running…";
            Refresh();
            var sb = new StringBuilder();
            var claude = ToolBootstrapper.ClaudeExe;
            var unity = ToolBootstrapper.UnityCliExe;
            var noColor = new Dictionary<string, string> { ["NO_COLOR"] = "1" };
            try
            {
                if (claude != null)
                {
                    sb.AppendLine("$ claude --version").AppendLine(Out(await ProcessRunner.RunAsync(claude, "--version", null, null, TimeSpan.FromSeconds(60))));
                    sb.AppendLine("$ claude doctor").AppendLine(Out(await ProcessRunner.RunAsync(claude, "doctor", noColor, null, TimeSpan.FromSeconds(90))));
                    sb.AppendLine("$ claude plugin list").AppendLine(Out(await ProcessRunner.RunAsync(claude, "plugin list", noColor, null, TimeSpan.FromSeconds(90))));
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
            m_ChecksText = AssistantLog.Redact(sb.ToString());
            m_Busy = false;
            m_RunChecks.SetEnabled(true);
            Refresh();
        }

        static string Out(ProcessResult r)
        {
            var s = (r.StdOut + (string.IsNullOrWhiteSpace(r.StdErr) ? "" : "\n" + r.StdErr)).Trim();
            if (r.StartError != null) s += "\n(could not start: " + r.StartError + ")";
            if (r.TimedOut) s += "\n(timed out)";
            if (r.ExitCode != 0) s += "\n(exit code " + r.ExitCode + ")";
            return System.Text.RegularExpressions.Regex.Replace(s, @"\x1B\[[0-9;?]*[A-Za-z]", "");
        }

        void RemoveKey()
        {
            try
            {
                WindowsCredentialStore.Delete();
                AssistantLog.Info("Stored API key removed by owner.");
                SessionCatalog.RaiseChanged();
            }
            catch (Exception ex)
            {
                m_ChecksText = "Couldn't remove the key: " + ex.Message;
            }
            Refresh();
        }

        string AllText()
        {
            var sb = new StringBuilder();
            sb.AppendLine(BootstrapState.DetailsText());
            sb.AppendLine("API key stored: " + (WindowsCredentialStore.HasKey ? "yes" : "no"));
            sb.AppendLine(PathsText());
            sb.AppendLine(m_ChecksText);
            sb.AppendLine("--- log ---");
            sb.AppendLine(AssistantLog.Tail(200));
            return AssistantLog.Redact(sb.ToString());
        }
    }
}
