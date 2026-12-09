using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>
    /// Reads and writes the shared, tool-neutral session history:
    /// <code>
    /// %LOCALAPPDATA%\AgentSessions\
    ///   settings.json                      user-wide preferences (colours, default model, ...)
    ///   projects\&lt;projectId&gt;\project.json  project info and its folder tree
    ///   projects\&lt;projectId&gt;\sessions\&lt;sessionId&gt;\session.json
    ///   projects\&lt;projectId&gt;\sessions\&lt;sessionId&gt;\runs\&lt;runId&gt;\  raw agent output per question
    /// </code>
    /// </summary>
    public static class SessionStore
    {
        /// <summary>Tests point this at a temporary folder.</summary>
        public static string RootOverride;

        public static string Root => RootOverride ?? Path.Combine(AssistantPaths.LocalAppData, "AgentSessions");
        public static string ProjectsDir => Path.Combine(Root, "projects");
        public static string SettingsFile => Path.Combine(Root, "settings.json");
        public static string ProjectDir(string projectId) => Path.Combine(ProjectsDir, projectId);
        public static string ProjectFile(string projectId) => Path.Combine(ProjectDir(projectId), "project.json");
        public static string SessionsDir(string projectId) => Path.Combine(ProjectDir(projectId), "sessions");
        public static string SessionDir(string projectId, string sessionId) => Path.Combine(SessionsDir(projectId), sessionId);
        public static string SessionFile(string projectId, string sessionId) => Path.Combine(SessionDir(projectId, sessionId), "session.json");

        static readonly UTF8Encoding s_Utf8 = new UTF8Encoding(false);

        /// <summary>Stable, readable id: "&lt;tool&gt;-&lt;name&gt;-&lt;hash of path&gt;".</summary>
        public static string ProjectIdFor(string tool, string name, string path)
        {
            var full = Path.GetFullPath(path).TrimEnd('\\', '/').ToLowerInvariant();
            string hash;
            using (var sha = SHA1.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(full));
                hash = BitConverter.ToString(bytes, 0, 4).Replace("-", "").ToLowerInvariant();
            }
            var safe = new StringBuilder();
            foreach (var c in name ?? "project")
                safe.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            var s = safe.ToString();
            if (s.Length > 40) s = s.Substring(0, 40);
            return tool + "-" + s + "-" + hash;
        }

        /// <param name="idName">Stable name used in the id (the project folder name).</param>
        /// <param name="name">Display name (for Unity, Player Settings > Product Name); may change freely.</param>
        public static ProjectRecord EnsureProject(string tool, string idName, string name, string path, string toolVersion)
        {
            var id = ProjectIdFor(tool, idName, path);
            var p = LoadProject(id);
            bool changed = false;
            if (p == null)
            {
                p = new ProjectRecord { id = id, tool = tool, createdAt = SessionSchema.Now(), lastActivityAt = SessionSchema.Now() };
                changed = true;
            }
            if (p.name != name) { p.name = name; changed = true; }
            if (p.path != path) { p.path = path; changed = true; }
            if (p.toolVersion != toolVersion) { p.toolVersion = toolVersion; changed = true; }
            if (changed) SaveProject(p);
            return p;
        }

        public static ProjectRecord LoadProject(string projectId) => ReadJson<ProjectRecord>(ProjectFile(projectId));

        public static void SaveProject(ProjectRecord p) => WriteJson(ProjectFile(p.id), p);

        public static List<ProjectRecord> LoadProjects()
        {
            var list = new List<ProjectRecord>();
            if (!Directory.Exists(ProjectsDir)) return list;
            foreach (var dir in Directory.GetDirectories(ProjectsDir))
            {
                var p = ReadJson<ProjectRecord>(Path.Combine(dir, "project.json"));
                if (p != null && !string.IsNullOrEmpty(p.id)) list.Add(p);
            }
            return list;
        }

        public static SessionRecord LoadSession(string projectId, string sessionId) => ReadJson<SessionRecord>(SessionFile(projectId, sessionId));

        public static void SaveSession(SessionRecord s)
        {
            if (string.IsNullOrEmpty(s.projectId) || string.IsNullOrEmpty(s.id)) throw new ArgumentException("Session needs a project and an id");
            WriteJson(SessionFile(s.projectId, s.id), s);
        }

        /// <summary>Session ids (folder names) in a project, with their session.json write times.</summary>
        public static List<(string id, DateTime written)> ListSessionFiles(string projectId)
        {
            var list = new List<(string, DateTime)>();
            var dir = SessionsDir(projectId);
            if (!Directory.Exists(dir)) return list;
            foreach (var d in Directory.GetDirectories(dir))
            {
                var f = Path.Combine(d, "session.json");
                if (File.Exists(f)) list.Add((Path.GetFileName(d), File.GetLastWriteTimeUtc(f)));
            }
            return list;
        }

        public static T ReadJson<T>(string path) where T : class
        {
            try
            {
                if (!File.Exists(path)) return null;
                return JsonUtility.FromJson<T>(File.ReadAllText(path, Encoding.UTF8));
            }
            catch (Exception ex)
            {
                AssistantLog.Warn("Couldn't read " + path + ": " + ex.Message);
                return null;
            }
        }

        /// <summary>Atomic write: a reader never sees half a file.</summary>
        public static void WriteJson(string path, object value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonUtility.ToJson(value, true), s_Utf8);
            if (!File.Exists(path)) { File.Move(tmp, path); return; }
            try { File.Replace(tmp, path, null); }
            catch (Exception)
            {
                // Some file systems don't support Replace; fall back to delete + move.
                File.Delete(path);
                File.Move(tmp, path);
            }
        }
    }

    /// <summary>Moves files and folders to the Windows Recycle Bin, so deletions can be undone.</summary>
    public static class RecycleBin
    {
#if UNITY_EDITOR_WIN
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

        const uint FO_DELETE = 3;
        const ushort FOF_SILENT = 0x0004;
        const ushort FOF_NOCONFIRMATION = 0x0010;
        const ushort FOF_ALLOWUNDO = 0x0040;
        const ushort FOF_NOERRORUI = 0x0400;
#endif

        /// <summary>Returns true if every path was moved to the Recycle Bin.</summary>
        public static bool Recycle(IEnumerable<string> paths)
        {
            var list = new List<string>();
            foreach (var p in paths)
                if (!string.IsNullOrEmpty(p) && (Directory.Exists(p) || File.Exists(p))) list.Add(Path.GetFullPath(p));
            if (list.Count == 0) return true;
#if UNITY_EDITOR_WIN
            var op = new SHFILEOPSTRUCT
            {
                wFunc = FO_DELETE,
                pFrom = string.Join("\0", list) + "\0\0",
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
            };
            int result = SHFileOperation(ref op);
            if (result != 0 || op.fAnyOperationsAborted)
            {
                AssistantLog.Warn($"Moving to the Recycle Bin failed (code {result}) for: {string.Join(", ", list)}");
                return false;
            }
            AssistantLog.Info("Moved to the Recycle Bin: " + string.Join(", ", list));
            return true;
#else
            return false;
#endif
        }
    }
}
