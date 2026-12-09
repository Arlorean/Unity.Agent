using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>
    /// Main-thread cache of every project and session in the shared store. The window and the
    /// runner share these instances; everything is written back through <see cref="Save"/>.
    /// Other editors (other Unity projects, later other tools) write their own sessions, which
    /// <see cref="Refresh"/> picks up.
    /// </summary>
    public static class SessionCatalog
    {
        public const string Tool = "unity";

        sealed class ProjectEntry
        {
            public ProjectRecord record;
            public DateTime projectWritten;
            public readonly Dictionary<string, SessionRecord> sessions = new Dictionary<string, SessionRecord>();
            public readonly Dictionary<string, DateTime> written = new Dictionary<string, DateTime>();
        }

        static readonly Dictionary<string, ProjectEntry> s_Projects = new Dictionary<string, ProjectEntry>();
        static ProjectRecord s_Current;
        static bool s_Loaded;

        /// <summary>Raised after anything in the catalog changes.</summary>
        public static event Action Changed;

        /// <summary>Lets the runner protect sessions it is writing from being replaced by a disk reload.</summary>
        public static Func<string, bool> IsLive = _ => false;

        public static ProjectRecord CurrentProject
        {
            get
            {
                if (s_Current == null)
                {
                    var root = AssistantPaths.ProjectRoot;
                    var folder = Path.GetFileName(root);
                    var product = UnityEditor.PlayerSettings.productName;
                    s_Current = SessionStore.EnsureProject(Tool, folder, string.IsNullOrWhiteSpace(product) ? folder : product.Trim(), root, Application.unityVersion);
                    GetEntry(s_Current.id).record = s_Current;
                }
                return s_Current;
            }
        }

        public static string CurrentProjectId => CurrentProject.id;

        public static void EnsureLoaded()
        {
            if (s_Loaded) return;
            s_Loaded = true;
            _ = CurrentProject;
            Refresh(raise: false);
            LegacyImport.ImportOldConversation();
        }

        static ProjectEntry GetEntry(string projectId)
        {
            if (!s_Projects.TryGetValue(projectId, out var e))
            {
                e = new ProjectEntry();
                s_Projects[projectId] = e;
            }
            return e;
        }

        /// <summary>Projects ordered by most recent activity.</summary>
        public static List<ProjectRecord> Projects()
        {
            EnsureLoaded();
            return s_Projects.Values.Where(e => e.record != null).Select(e => e.record)
                .OrderByDescending(LastActivity).ThenByDescending(p => p.id == CurrentProjectId).ToList();
        }

        public static DateTime LastActivity(ProjectRecord p)
        {
            var t = SessionSchema.ParseTime(p.lastActivityAt);
            if (s_Projects.TryGetValue(p.id, out var e))
                foreach (var s in e.sessions.Values)
                    if (s.UpdatedUtc > t) t = s.UpdatedUtc;
            return t;
        }

        public static ProjectRecord Project(string projectId)
        {
            EnsureLoaded();
            return s_Projects.TryGetValue(projectId, out var e) ? e.record : null;
        }

        public static IEnumerable<SessionRecord> Sessions(string projectId)
        {
            EnsureLoaded();
            return s_Projects.TryGetValue(projectId, out var e) ? e.sessions.Values : Enumerable.Empty<SessionRecord>();
        }

        public static IEnumerable<SessionRecord> AllSessions()
        {
            EnsureLoaded();
            return s_Projects.Values.SelectMany(e => e.sessions.Values);
        }

        public static SessionRecord Get(string projectId, string sessionId)
        {
            EnsureLoaded();
            return s_Projects.TryGetValue(projectId, out var e) && e.sessions.TryGetValue(sessionId, out var s) ? s : null;
        }

        /// <summary>Re-reads changed files from disk. Cheap when nothing changed.</summary>
        public static void Refresh(bool raise = true)
        {
            bool changed = false;
            // Player Settings > Product Name may have been edited.
            if (s_Current != null)
            {
                var product = UnityEditor.PlayerSettings.productName;
                if (!string.IsNullOrWhiteSpace(product) && product.Trim() != s_Current.name)
                {
                    s_Current.name = product.Trim();
                    SaveProjectRecord(s_Current);
                    changed = true;
                }
            }
            try
            {
                var seenProjects = new HashSet<string>();
                if (Directory.Exists(SessionStore.ProjectsDir))
                {
                    foreach (var dir in Directory.GetDirectories(SessionStore.ProjectsDir))
                    {
                        var pid = Path.GetFileName(dir);
                        var pfile = SessionStore.ProjectFile(pid);
                        if (!File.Exists(pfile)) continue;
                        seenProjects.Add(pid);
                        var entry = GetEntry(pid);
                        var pw = File.GetLastWriteTimeUtc(pfile);
                        if (entry.record == null || pw != entry.projectWritten)
                        {
                            var rec = SessionStore.LoadProject(pid);
                            if (rec != null)
                            {
                                if (pid == s_Current?.id) { CopyProject(rec, s_Current); entry.record = s_Current; }
                                else entry.record = rec;
                                entry.projectWritten = pw;
                                changed = true;
                            }
                        }

                        var files = SessionStore.ListSessionFiles(pid);
                        var seen = new HashSet<string>();
                        foreach (var (sid, written) in files)
                        {
                            seen.Add(sid);
                            if (IsLive(sid)) continue;
                            if (entry.written.TryGetValue(sid, out var prev) && prev == written && entry.sessions.ContainsKey(sid)) continue;
                            var s = SessionStore.LoadSession(pid, sid);
                            if (s == null) continue;
                            s.projectId = pid;
                            s.id = sid;
                            entry.sessions[sid] = s;
                            entry.written[sid] = written;
                            changed = true;
                        }
                        foreach (var gone in entry.sessions.Keys.Where(k => !seen.Contains(k) && !IsLive(k)).ToList())
                        {
                            entry.sessions.Remove(gone);
                            entry.written.Remove(gone);
                            changed = true;
                        }
                    }
                }
                foreach (var gone in s_Projects.Keys.Where(k => !seenProjects.Contains(k) && k != s_Current?.id).ToList())
                {
                    s_Projects.Remove(gone);
                    changed = true;
                }
            }
            catch (Exception ex)
            {
                AssistantLog.Warn("Couldn't refresh sessions: " + ex.Message);
            }
            if (changed && raise) Changed?.Invoke();
        }

        static void CopyProject(ProjectRecord from, ProjectRecord to)
        {
            to.name = from.name;
            to.path = from.path;
            to.lastActivityAt = from.lastActivityAt;
            to.folders = from.folders ?? new List<FolderRecord>();
        }

        // ---------------- sessions ----------------

        /// <summary>A new, unsaved session in the current project. It is saved when the first message is sent.</summary>
        public static SessionRecord CreateDraft(string folderId)
        {
            var user = AgentUserSettings.Instance;
            return new SessionRecord
            {
                id = SessionSchema.NewId(),
                projectId = CurrentProjectId,
                folderId = folderId ?? "",
                createdAt = SessionSchema.Now(),
                updatedAt = SessionSchema.Now(),
                mode = SessionSchema.ModeAsk,
                model = user.DefaultModel,
                effort = user.DefaultEffort,
            };
        }

        static readonly HashSet<string> s_Deleted = new HashSet<string>();

        public static bool IsDraft(SessionRecord s) => s != null && Get(s.projectId, s.id) == null && !s_Deleted.Contains(s.id);

        /// <summary>True for a session that was moved to the Recycle Bin in this Editor session.</summary>
        public static bool WasDeleted(SessionRecord s) => s != null && s_Deleted.Contains(s.id);

        /// <summary>Writes a session (adding it to the catalog if new) and marks the project active.</summary>
        public static void Save(SessionRecord s, bool touch = true, bool raise = true)
        {
            EnsureLoaded();
            if (touch) s.updatedAt = SessionSchema.Now();
            try
            {
                SessionStore.SaveSession(s);
                var entry = GetEntry(s.projectId);
                entry.sessions[s.id] = s;
                entry.written[s.id] = File.GetLastWriteTimeUtc(SessionStore.SessionFile(s.projectId, s.id));
                if (touch && entry.record != null)
                {
                    entry.record.lastActivityAt = s.updatedAt;
                    SaveProjectRecord(entry.record);
                }
            }
            catch (Exception ex)
            {
                AssistantLog.Error("Couldn't save session " + s.id, ex);
            }
            if (raise) Changed?.Invoke();
        }

        static void SaveProjectRecord(ProjectRecord p)
        {
            try
            {
                SessionStore.SaveProject(p);
                GetEntry(p.id).projectWritten = File.GetLastWriteTimeUtc(SessionStore.ProjectFile(p.id));
            }
            catch (Exception ex)
            {
                AssistantLog.Warn("Couldn't save project " + p.id + ": " + ex.Message);
            }
        }

        public static void Rename(SessionRecord s, string title)
        {
            s.title = (title ?? "").Trim();
            Save(s, touch: false);
        }

        public static void SetHidden(IEnumerable<SessionRecord> sessions, bool hidden)
        {
            foreach (var s in sessions) { s.hidden = hidden; Save(s, touch: false, raise: false); }
            Changed?.Invoke();
        }

        public static int UnhideAll(string projectIdOrNull)
        {
            int n = 0;
            foreach (var s in AllSessions().Where(x => x.hidden && (projectIdOrNull == null || x.projectId == projectIdOrNull)).ToList())
            {
                s.hidden = false;
                Save(s, touch: false, raise: false);
                n++;
            }
            Changed?.Invoke();
            return n;
        }

        public static void MoveSessions(IEnumerable<SessionRecord> sessions, string folderId)
        {
            foreach (var s in sessions) { s.folderId = folderId ?? ""; Save(s, touch: false, raise: false); }
            Changed?.Invoke();
        }

        // ---------------- folders ----------------

        public static IEnumerable<FolderRecord> Folders(string projectId) =>
            Project(projectId)?.folders ?? Enumerable.Empty<FolderRecord>();

        public static FolderRecord Folder(string projectId, string folderId) =>
            string.IsNullOrEmpty(folderId) ? null : Folders(projectId).FirstOrDefault(f => f.id == folderId);

        public static FolderRecord AddFolder(string projectId, string parentId, string name)
        {
            var p = Project(projectId);
            if (p == null) return null;
            var f = new FolderRecord { id = "f-" + Guid.NewGuid().ToString("N").Substring(0, 8), name = name, parentId = parentId ?? "", createdAt = SessionSchema.Now() };
            p.folders.Add(f);
            SaveProjectRecord(p);
            Changed?.Invoke();
            return f;
        }

        public static void RenameFolder(string projectId, string folderId, string name)
        {
            var f = Folder(projectId, folderId);
            if (f == null) return;
            f.name = name;
            SaveProjectRecord(Project(projectId));
            Changed?.Invoke();
        }

        /// <summary>The folder and every folder nested inside it.</summary>
        public static HashSet<string> FolderAndDescendants(string projectId, string folderId)
        {
            var set = new HashSet<string> { folderId };
            bool grew = true;
            var folders = Folders(projectId).ToList();
            while (grew)
            {
                grew = false;
                foreach (var f in folders)
                    if (!set.Contains(f.id) && set.Contains(f.parentId)) { set.Add(f.id); grew = true; }
            }
            return set;
        }

        /// <summary>
        /// Moves sessions (and every session inside the given folders) to the Recycle Bin and removes
        /// the folders. A restored session folder reappears in the tree (at the project's top level
        /// if its folder no longer exists).
        /// </summary>
        public static bool Delete(IEnumerable<SessionRecord> sessions, IEnumerable<(string projectId, string folderId)> folders)
        {
            var toDelete = new Dictionary<string, SessionRecord>();
            foreach (var s in sessions) toDelete[s.projectId + "/" + s.id] = s;
            var folderSets = new List<(string projectId, HashSet<string> ids)>();
            foreach (var (pid, fid) in folders)
            {
                var ids = FolderAndDescendants(pid, fid);
                folderSets.Add((pid, ids));
                foreach (var s in Sessions(pid).Where(x => ids.Contains(x.folderId))) toDelete[s.projectId + "/" + s.id] = s;
            }

            var paths = toDelete.Values.Select(s => SessionStore.SessionDir(s.projectId, s.id)).ToList();
            bool ok = RecycleBin.Recycle(paths);
            if (ok)
            {
                foreach (var s in toDelete.Values)
                {
                    s_Deleted.Add(s.id);
                    var e = GetEntry(s.projectId);
                    e.sessions.Remove(s.id);
                    e.written.Remove(s.id);
                }
                foreach (var (pid, ids) in folderSets)
                {
                    var p = Project(pid);
                    if (p == null) continue;
                    p.folders.RemoveAll(f => ids.Contains(f.id));
                    SaveProjectRecord(p);
                }
            }
            Changed?.Invoke();
            return ok;
        }

        public static void RaiseChanged() => Changed?.Invoke();
    }
}
