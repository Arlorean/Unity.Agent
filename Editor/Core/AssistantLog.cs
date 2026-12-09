using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace UnityAgent
{
    /// <summary>
    /// Append-only daily log in Library/AIAssistant/logs. Anything that looks like an
    /// Anthropic key is redacted before it is written. Safe to call from any thread.
    /// </summary>
    public static class AssistantLog
    {
        static readonly object s_Lock = new object();
        static readonly Regex s_KeyPattern = new Regex(@"sk-ant-[A-Za-z0-9_\-]+", RegexOptions.Compiled);

        public static string Redact(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            return s_KeyPattern.Replace(text, "sk-ant-[REDACTED]");
        }

        public static string TodayLogPath => Path.Combine(AssistantPaths.LogsDir, "assistant-" + DateTime.Now.ToString("yyyy-MM-dd") + ".log");

        public static void Info(string message) => Write("INFO", message);
        public static void Warn(string message) => Write("WARN", message);
        public static void Error(string message) => Write("ERROR", message);
        public static void Error(string message, Exception ex) => Write("ERROR", message + Environment.NewLine + ex);

        static void Write(string level, string message)
        {
            try
            {
                var line = new StringBuilder()
                    .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append(' ')
                    .Append(level).Append(' ')
                    .Append(Redact(message))
                    .AppendLine()
                    .ToString();
                lock (s_Lock)
                {
                    AssistantPaths.EnsureDir(AssistantPaths.LogsDir);
                    File.AppendAllText(TodayLogPath, line, Encoding.UTF8);
                }
            }
            catch
            {
                // Logging must never break the Editor.
            }
        }

        /// <summary>Last <paramref name="count"/> lines across the most recent log files.</summary>
        public static string Tail(int count)
        {
            try
            {
                if (!Directory.Exists(AssistantPaths.LogsDir)) return string.Empty;
                var files = Directory.GetFiles(AssistantPaths.LogsDir, "assistant-*.log");
                Array.Sort(files, StringComparer.Ordinal);
                var lines = new System.Collections.Generic.List<string>();
                for (int i = files.Length - 1; i >= 0 && lines.Count < count; i--)
                {
                    string[] fileLines;
                    lock (s_Lock) fileLines = File.ReadAllLines(files[i]);
                    lines.InsertRange(0, fileLines);
                }
                if (lines.Count > count) lines.RemoveRange(0, lines.Count - count);
                return string.Join(Environment.NewLine, lines);
            }
            catch (Exception ex)
            {
                return "Couldn't read the log: " + ex.Message;
            }
        }
    }
}
