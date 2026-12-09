using System;
using System.IO;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>
    /// Colours for question and reply blocks, as #RRGGBBAA strings. The block background uses the colour
    /// as given; the bar on its outer edge uses the same colour fully opaque.
    /// </summary>
    [Serializable]
    public class BlockColors
    {
        public string questionAsk = "#3D8FD940";
        public string replyAsk = "#2FB3A01F";
        public string questionDoIt = "#E08A1E40";
        public string replyDoIt = "#D9667A1F";

        /// <summary>True for the 0.2.0 preview defaults, where questions and replies shared a hue.</summary>
        public bool IsOldDefault =>
            questionAsk == "#3D8FD933" && replyAsk == "#3D8FD914" && questionDoIt == "#E08A1E3D" && replyDoIt == "#E08A1E17";
    }

    /// <summary>
    /// User-wide preferences shared by every project (and, later, other host tools), stored in
    /// %LOCALAPPDATA%\AgentSessions\settings.json.
    /// </summary>
    [Serializable]
    public class AgentUserSettings
    {
        public int schema = SessionSchema.Version;
        /// <summary>Model for new sessions: an alias (fable, opus, sonnet, haiku) or a full name.</summary>
        public string defaultModel = BuiltInDefaultModel;
        /// <summary>Effort for new sessions: low, medium, high, xhigh or max.</summary>
        public string defaultEffort = BuiltInDefaultEffort;
        /// <summary>Show time and token figures under each question and reply.</summary>
        public bool showStats = true;
        /// <summary>Also show the cost of each answer (off by default).</summary>
        public bool showCost;
        /// <summary>
        /// Let the assistant use MCP servers (the project's .mcp.json). Off by default: the assistant works with the
        /// live Editor through the Unity CLI, and an MCP server that isn't running only gets in the way.
        /// </summary>
        public bool useMcp;
        public BlockColors colors = new BlockColors();

        /// <summary>Claude Code's own default model for API keys (observed: claude-opus-5-5).</summary>
        public const string BuiltInDefaultModel = "opus";
        /// <summary>The API's default effort.</summary>
        public const string BuiltInDefaultEffort = "high";

        public static readonly string[] Efforts = { "low", "medium", "high", "xhigh", "max" };
        public static readonly string[] ModelAliases = { "fable", "opus", "sonnet", "haiku" };



        /// <summary>The default model to use (never empty).</summary>
        public string DefaultModel => string.IsNullOrWhiteSpace(defaultModel) ? BuiltInDefaultModel : defaultModel.Trim();
        /// <summary>The default effort to use (never empty).</summary>
        public string DefaultEffort => IsValidEffort(defaultEffort) && !string.IsNullOrEmpty(defaultEffort) ? defaultEffort : BuiltInDefaultEffort;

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
                    if (s_Instance.colors == null || s_Instance.colors.IsOldDefault) s_Instance.colors = new BlockColors();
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

        public static bool IsValidEffort(string e) => string.IsNullOrEmpty(e) || Array.IndexOf(Efforts, e) >= 0;

        public static Color ParseColor(string hex, Color fallback) =>
            !string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString(hex, out var c) ? c : fallback;

        public static string ToHex(Color c) => "#" + ColorUtility.ToHtmlStringRGBA(c);

        /// <summary>The same colour, fully opaque (for the bar beside a block).</summary>
        public static Color Opaque(Color c) => new Color(c.r, c.g, c.b, 1f);
    }
}
