using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>Persisted in the session folder's active-run.json so a run survives domain reloads and restarts.</summary>
    [Serializable]
    public class ActiveRunRecord
    {
        public string runId;
        public int pid;
        public long startTimeUtcTicks;
        public int entryCountAtStart;
        public AssistantMode mode;
        public string turnId;
    }

    /// <summary>
    /// One Claude Code turn running as a detached, hidden process whose output goes to files.
    /// Because nothing is piped into the Editor process, the run keeps going through script
    /// recompiles and domain reloads; afterwards we re-attach by PID and re-read the output file.
    /// </summary>
    public sealed class ClaudeRun
    {
        public ActiveRunRecord Record { get; private set; }
        public string SessionDir { get; private set; }
        public string RunsDir => Path.Combine(SessionDir, "runs");
        public string ActiveRunFile => Path.Combine(SessionDir, "active-run.json");
        public string RunDir => Path.Combine(RunsDir, Record.runId);
        public string OutPath => Path.Combine(RunDir, "out.jsonl");
        public string ErrPath => Path.Combine(RunDir, "err.log");
        public string PromptPath => Path.Combine(RunDir, "prompt.txt");

        long m_Offset;
        readonly StreamJsonParser m_Parser = new StreamJsonParser();

        static readonly UTF8Encoding s_Utf8NoBom = new UTF8Encoding(false);
        /// <summary>Raw output kept per session for troubleshooting; the history itself is in session.json.</summary>
        const int KeepRuns = 10;

        ClaudeRun(ActiveRunRecord record, string sessionDir)
        {
            Record = record;
            SessionDir = sessionDir;
            m_Parser.UnknownType += t => AssistantLog.Info("Ignored stream event type: " + t);
        }

        /// <summary>Starts a run. Throws on failure (caller shows a friendly message).</summary>
        public static ClaudeRun Start(ClaudeRunRequest request, string claudeExe, string apiKey, string unityBinDir, string sessionDir, int entryCountAtStart, string turnId)
        {
            if (string.IsNullOrEmpty(claudeExe) || !File.Exists(claudeExe)) throw new FileNotFoundException("claude.exe not found", claudeExe);
            if (string.IsNullOrEmpty(apiKey)) throw new InvalidOperationException("No API key");

            var record = new ActiveRunRecord
            {
                runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6),
                entryCountAtStart = entryCountAtStart,
                mode = request.Mode,
                turnId = turnId,
            };
            var run = new ClaudeRun(record, sessionDir);
            AssistantPaths.EnsureDir(run.RunDir);
            run.CleanupOldRuns();

            File.WriteAllText(run.PromptPath, request.BuildPrompt(), s_Utf8NoBom);

            var systemPromptPath = Path.Combine(run.RunDir, "system-prompt.md");
            File.WriteAllText(systemPromptPath, LoadSystemPrompt(), s_Utf8NoBom);

            var settingsPath = Path.Combine(run.RunDir, "settings.json");
            File.WriteAllText(settingsPath, ClaudeArgsBuilder.BuildSettingsJson(request.Mode), s_Utf8NoBom);

            var args = ClaudeArgsBuilder.Build(request, systemPromptPath, settingsPath);

            // cmd /s strips the outer quotes and keeps the rest verbatim, including our redirections.
            var inner = Q(claudeExe) + " " + ProcessRunner.JoinArgs(args) +
                        " < " + Q(run.PromptPath) + " > " + Q(run.OutPath) + " 2> " + Q(run.ErrPath);
            var cmdArgs = "/d /s /c \"" + inner + "\"";

            var env = new Dictionary<string, string>
            {
                ["ANTHROPIC_API_KEY"] = apiKey,
                ["ANTHROPIC_AUTH_TOKEN"] = null, // make sure the studio key is what gets used
                ["CLAUDE_CODE_SYNC_PLUGIN_INSTALL"] = "1",
                ["PATH"] = WindowsEnvironment.Combine(unityBinDir, Path.GetDirectoryName(claudeExe), WindowsEnvironment.GetFreshPath()),
            };
            foreach (var limit in ConnectionLimits(Environment.GetEnvironmentVariable)) env[limit.Key] = limit.Value;
            var mergeTool = Path.Combine(EditorApplication.applicationContentsPath, "Tools", "UnityYAMLMerge.exe");
            foreach (var variable in GitSupport.Environment(mergeTool, Environment.GetEnvironmentVariable)) env[variable.Key] = variable.Value;
            var psi = ProcessRunner.CreateHiddenStartInfo(ProcessRunner.SystemExe("cmd.exe"), cmdArgs, AssistantPaths.ProjectRoot, env);

            AssistantLog.Info($"Starting Claude run {record.runId} ({request.Mode}); args: {ProcessRunner.JoinArgs(args)}");
            using (var p = Process.Start(psi))
            {
                if (p == null) throw new InvalidOperationException("cmd.exe did not start");
                record.pid = p.Id;
                try { record.startTimeUtcTicks = p.StartTime.ToUniversalTime().Ticks; }
                catch (Exception) { record.startTimeUtcTicks = DateTime.UtcNow.Ticks; }
            }
            run.SaveRecord();
            return run;
        }

        /// <summary>
        /// Environment variables that make Claude Code give up on an API it can't reach after about two minutes.
        /// Its own defaults wait 3 minutes and then 10 more. A value already set on the computer is left alone:
        /// a proxy that holds replies back may need a longer wait.
        /// </summary>
        /// <param name="getVariable">Looks up a variable on this computer; null or empty when it isn't set.</param>
        public static Dictionary<string, string> ConnectionLimits(Func<string, string> getVariable)
        {
            var limits = new Dictionary<string, string>
            {
                ["API_TIMEOUT_MS"] = "60000",
                // The wait between tries doubles, so 7 retries take about a minute and 10 take three.
                ["CLAUDE_CODE_MAX_RETRIES"] = "7",
            };
            foreach (var name in new List<string>(limits.Keys))
                if (!string.IsNullOrEmpty(getVariable(name))) limits.Remove(name);
            return limits;
        }

        static string Q(string path) => "\"" + path + "\"";

        public static string LoadSystemPrompt()
        {
            try
            {
                var path = Path.Combine(AssistantPaths.TemplatesDir, "system-prompt.md");
                if (File.Exists(path)) return File.ReadAllText(path, Encoding.UTF8);
                AssistantLog.Warn("system-prompt.md template not found at " + path);
            }
            catch (Exception ex)
            {
                AssistantLog.Warn("Couldn't read system prompt template: " + ex.Message);
            }
            return "You are working inside the Unity Editor for a teammate who is an artist, not a programmer. Answer briefly in plain language.";
        }

        void SaveRecord()
        {
            AssistantPaths.EnsureDir(SessionDir);
            File.WriteAllText(ActiveRunFile, JsonUtility.ToJson(Record), s_Utf8NoBom);
        }

        /// <summary>Re-attaches to the run recorded in the session's active-run.json, if any.</summary>
        public static ClaudeRun TryRecover(string sessionDir)
        {
            var file = Path.Combine(sessionDir, "active-run.json");
            try
            {
                if (!File.Exists(file)) return null;
                var record = JsonUtility.FromJson<ActiveRunRecord>(File.ReadAllText(file));
                if (record == null || string.IsNullOrEmpty(record.runId)) return null;
                var run = new ClaudeRun(record, sessionDir);
                if (!Directory.Exists(run.RunDir)) { run.ClearRecord(); return null; }
                return run;
            }
            catch (Exception ex)
            {
                AssistantLog.Warn("Couldn't recover the active run: " + ex.Message);
                return null;
            }
        }

        public void ClearRecord()
        {
            try { if (File.Exists(ActiveRunFile)) File.Delete(ActiveRunFile); }
            catch (Exception ex) { AssistantLog.Warn("Couldn't delete active-run.json: " + ex.Message); }
        }

        /// <summary>True while the original process (same PID and start time) is still running.</summary>
        public bool IsProcessAlive()
        {
            try
            {
                using (var p = Process.GetProcessById(Record.pid))
                {
                    if (p.HasExited) return false;
                    var start = p.StartTime.ToUniversalTime().Ticks;
                    return Math.Abs(start - Record.startTimeUtcTicks) < TimeSpan.TicksPerSecond * 2;
                }
            }
            catch (Exception)
            {
                return false; // no such process (or no access): treat as finished
            }
        }

        /// <summary>Reads complete new lines from out.jsonl and returns the parsed events.</summary>
        public List<StreamEvent> ReadNewEvents()
        {
            var events = new List<StreamEvent>();
            if (!File.Exists(OutPath)) return events;
            try
            {
                using (var fs = new FileStream(OutPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (fs.Length <= m_Offset) return events;
                    fs.Seek(m_Offset, SeekOrigin.Begin);
                    var buffer = new byte[fs.Length - m_Offset];
                    int read = 0;
                    while (read < buffer.Length)
                    {
                        int n = fs.Read(buffer, read, buffer.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    // Only consume up to the last newline so we never split a UTF-8 sequence or a JSON line.
                    int lastNl = Array.LastIndexOf(buffer, (byte)'\n', read - 1);
                    if (lastNl < 0) return events;
                    var text = Encoding.UTF8.GetString(buffer, 0, lastNl + 1);
                    m_Offset += lastNl + 1;
                    events.AddRange(m_Parser.Feed(text));
                }
            }
            catch (IOException ex)
            {
                AssistantLog.Warn("Couldn't read run output: " + ex.Message);
            }
            return events;
        }

        /// <summary>Reads everything including a final line with no newline (after the process exits).</summary>
        public List<StreamEvent> ReadRemainingEvents()
        {
            var events = ReadNewEvents();
            try
            {
                if (!File.Exists(OutPath)) return events;
                using (var fs = new FileStream(OutPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (fs.Length > m_Offset)
                    {
                        fs.Seek(m_Offset, SeekOrigin.Begin);
                        using (var r = new StreamReader(fs, Encoding.UTF8))
                        {
                            var tail = r.ReadToEnd();
                            m_Offset = fs.Length;
                            events.AddRange(m_Parser.Feed(tail + "\n"));
                        }
                    }
                }
            }
            catch (IOException ex)
            {
                AssistantLog.Warn("Couldn't read run output: " + ex.Message);
            }
            return events;
        }

        public string ReadErrLog()
        {
            try { return File.Exists(ErrPath) ? AssistantLog.Redact(ReadShared(ErrPath)) : string.Empty; }
            catch (Exception) { return string.Empty; }
        }

        static string ReadShared(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var r = new StreamReader(fs, Encoding.UTF8))
                return r.ReadToEnd();
        }

        public void Kill()
        {
            if (IsProcessAlive()) ProcessRunner.KillTree(Record.pid);
        }

        void CleanupOldRuns()
        {
            try
            {
                if (!Directory.Exists(RunsDir)) return;
                var dirs = Directory.GetDirectories(RunsDir);
                if (dirs.Length <= KeepRuns) return;
                Array.Sort(dirs, StringComparer.Ordinal); // run ids start with a UTC timestamp
                for (int i = 0; i < dirs.Length - KeepRuns; i++)
                {
                    try { Directory.Delete(dirs[i], true); } catch (Exception) { /* in use; try next time */ }
                }
            }
            catch (Exception ex)
            {
                AssistantLog.Warn("Couldn't clean up old runs: " + ex.Message);
            }
        }
    }
}
