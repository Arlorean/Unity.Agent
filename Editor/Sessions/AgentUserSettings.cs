using System;
using System.IO;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>Background colours for question and reply blocks, as #RRGGBBAA strings.</summary>
    [Serializable]
    public class BlockColors
    {
        public string questionAsk = "#3D8FD933";
        public string replyAsk = "#3D8FD914";
        public string questionDoIt = "#E08A1E3D";
        public string replyDoIt = "#E08A1E17";
    }

    /// <summary>
    /// User-wide preferences shared by every project (and, later, other host tools), stored in
    /// %LOCALAPPDATA%\AgentSessions\settings.json.
    /// </summary>
    [Serializable]
    public class AgentUserSettings
    {
        public int schema = SessionSchema.Version;
        /// <summary>Model for new sessions: an alias (fable, opus, sonnet, haiku), a full name, or empty for the agent's default.</summary>
        public string defaultModel = "";
        /// <summary>Effort for new sessions: low, medium, high, xhigh, max, or empty for the default.</summary>
        public string defaultEffort = "";
        /// <summary>Show time and token figures under each question and reply.</summary>
        public bool showStats = true;
        public BlockColors colors = new BlockColors();

        public static readonly string[] Efforts = { "", "low", "medium", "high", "xhigh", "max" };
        public static readonly string[] ModelAliases = { "", "fable", "opus", "sonnet", "haiku" };

        static AgentUserSettings s_Instance;
        static DateTime s_Stamp;

        public static event Action Changed;

        public static AgentUserSettings Instance
        {
            get
            {
                var path = SessionStore.SettingsFile;
                var stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
                if (s_Instance == null || stamp != s_Stamp)
                {
                    s_Instance = SessionStore.ReadJson<AgentUserSettings>(path) ?? new AgentUserSettings();
                    if (s_Instance.colors == null) s_Instance.colors = new BlockColors();
                    s_Stamp = stamp;
                }
                return s_Instance;
            }
        }

        public void Save()
        {
            SessionStore.WriteJson(SessionStore.SettingsFile, this);
            s_Stamp = File.GetLastWriteTimeUtc(SessionStore.SettingsFile);
            s_Instance = this;
            Changed?.Invoke();
        }

        public static bool IsValidEffort(string e) => Array.IndexOf(Efforts, e ?? "") >= 0;

        public static Color ParseColor(string hex, Color fallback) =>
            !string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString(hex, out var c) ? c : fallback;

        public static string ToHex(Color c) => "#" + ColorUtility.ToHtmlStringRGBA(c);
    }
}
