using System;
using System.Collections.Generic;

namespace UnityAgent
{
    // Tool-neutral session history records. These are written as plain JSON under
    // %LOCALAPPDATA%\AgentSessions so other hosts (for example a Blender add-in) can read and
    // write the same history. Times are ISO 8601 UTC strings; enums are lower-case strings.
    // See Documentation~/SESSION-STORE.md for the format.

    public static class SessionSchema
    {
        public const int Version = 1;
        public const string ModeAsk = "ask";
        public const string ModeDoIt = "doit";

        public const string KindUser = "user";
        public const string KindAssistant = "assistant";
        public const string KindActivity = "activity";
        public const string KindError = "error";
        public const string KindNotice = "notice";
        public const string KindSetting = "setting";

        public const string StateIdle = "idle";
        public const string StateRunning = "running";
        public const string StateWaiting = "waiting";
        public const string StateError = "error";
        public const string StateInterrupted = "interrupted";

        public const string ActionTryAgain = "try-again";

        public static string Now() => DateTime.UtcNow.ToString("o");

        public static string ToMode(AssistantMode m) => m == AssistantMode.DoIt ? ModeDoIt : ModeAsk;
        public static AssistantMode FromMode(string s) => s == ModeDoIt ? AssistantMode.DoIt : AssistantMode.Ask;

        public static DateTime ParseTime(string s) =>
            DateTime.TryParse(s, null, System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t.ToUniversalTime() : DateTime.MinValue;

        public static string NewId() =>
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
    }

    /// <summary>One host project (a Unity project, later a Blender file or folder).</summary>
    [Serializable]
    public class ProjectRecord
    {
        public int schema = SessionSchema.Version;
        public string id = "";
        /// <summary>Host tool, e.g. "unity" or "blender".</summary>
        public string tool = "unity";
        public string name = "";
        public string path = "";
        public string toolVersion = "";
        public string createdAt = "";
        public string lastActivityAt = "";
        public List<FolderRecord> folders = new List<FolderRecord>();
    }

    /// <summary>A folder in a project's session tree. Folders nest through <see cref="parentId"/>.</summary>
    [Serializable]
    public class FolderRecord
    {
        public string id = "";
        public string name = "";
        /// <summary>Empty for a top-level folder.</summary>
        public string parentId = "";
        public string createdAt = "";
    }

    /// <summary>Token and timing figures for one question and its answer.</summary>
    [Serializable]
    public class TurnStats
    {
        public long inputTokens = -1;
        public long cacheReadTokens;
        public long cacheCreationTokens;
        public long outputTokens = -1;
        public long apiMs = -1;
        public long durationMs = -1;
        public double costUsd = -1;
        public int agentTurns;

        public bool HasData => inputTokens >= 0 || outputTokens >= 0 || apiMs >= 0;
        public long TotalInput => Math.Max(0, inputTokens) + cacheReadTokens + cacheCreationTokens;
    }

    /// <summary>Something the user had selected when they asked, so it can be shown and re-selected.</summary>
    [Serializable]
    public class ContextRef
    {
        /// <summary>"asset", "object" or "component".</summary>
        public string kind = "";
        /// <summary>Asset path, or Scene/Parent/Child hierarchy path (with "#Type" for a component).</summary>
        public string path = "";
        public string label = "";
        /// <summary>Items with the same group show as one button: "selection", or "attached-N" for each drag.</summary>
        public string group = "";
    }

    /// <summary>One entry in a session's history.</summary>
    [Serializable]
    public class SessionItem
    {
        public string id = "";
        /// <summary>user, assistant, activity, error, notice or setting.</summary>
        public string kind = "";
        public string time = "";
        /// <summary>The id of the user item that started this turn (the user item's own id for user items).</summary>
        public string turnId = "";
        /// <summary>Markdown for assistant items; plain text otherwise.</summary>
        public string text = "";

        // Settings in force for this turn (user items) or the new values (setting items).
        public string mode = "";
        public string model = "";
        public string effort = "";

        /// <summary>The editor context text that was sent with a user item (empty when nothing was selected).</summary>
        public string context = "";
        public List<ContextRef> contextRefs = new List<ContextRef>();

        /// <summary>Error items: technical details for "Copy details", and an action ("key-setup", "sign-in", "try-again").</summary>
        public string details = "";
        public string action = "";

        /// <summary>Assistant items: the agent's message id (used to merge streamed text).</summary>
        public string messageId = "";

        /// <summary>User items: figures for the whole turn, filled in when the answer finishes.</summary>
        public TurnStats stats = new TurnStats();
        /// <summary>User items: how the turn ended: running, complete, stopped, error, interrupted.</summary>
        public string outcome = "";
    }

    /// <summary>A whole session: settings for the next turn plus the full history.</summary>
    [Serializable]
    public class SessionRecord
    {
        public int schema = SessionSchema.Version;
        public string id = "";
        public string projectId = "";
        public string title = "";
        public string folderId = "";
        public bool hidden;
        public string createdAt = "";
        public string updatedAt = "";

        // Settings used for the next message. Changing them adds a "setting" item to the history.
        public string mode = SessionSchema.ModeAsk;
        public string model = "";
        public string effort = "";

        /// <summary>Which agent runs the session, and its own id for resuming (claude --resume).</summary>
        public string agent = "claude-code";
        public string agentSessionId = "";

        /// <summary>idle, running, waiting (the last reply asked you something), error or interrupted.</summary>
        public string state = SessionSchema.StateIdle;

        public List<SessionItem> items = new List<SessionItem>();

        public AssistantMode Mode => SessionSchema.FromMode(mode);
        public DateTime UpdatedUtc => SessionSchema.ParseTime(string.IsNullOrEmpty(updatedAt) ? createdAt : updatedAt);

        public string DisplayTitle => string.IsNullOrWhiteSpace(title) ? "New session" : title;
    }
}
