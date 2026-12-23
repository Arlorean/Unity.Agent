namespace UnityAgent
{
    public enum AssistantMode
    {
        /// <summary>Look, search and select only. No file changes.</summary>
        Ask = 0,
        /// <summary>Ask plus editing and writing files.</summary>
        DoIt = 1,
    }

    /// <summary>Everything needed to start one Claude Code turn.</summary>
    public sealed class ClaudeRunRequest
    {
        public string UserText;
        public AssistantMode Mode = AssistantMode.Ask;
        /// <summary>Claude Code session to continue, or null for a new conversation.</summary>
        public string SessionId;
        /// <summary>Editor context header (see <see cref="SelectionContext"/>).</summary>
        public string Context;
        /// <summary>Scenes and prefabs open in the Editor with unsaved changes; told to the assistant in Do it mode.</summary>
        public System.Collections.Generic.List<string> UnsavedPaths = new System.Collections.Generic.List<string>();
        public string Model;
        /// <summary>low, medium, high, xhigh, max, or empty for the default.</summary>
        public string Effort;
        public int MaxTurns;
        /// <summary>Load MCP servers (otherwise --strict-mcp-config with none).</summary>
        public bool UseMcp;
        /// <summary>MCP servers whose tools are allowed when <see cref="UseMcp"/> is on (from the project's .mcp.json).</summary>
        public System.Collections.Generic.List<string> McpServers = new System.Collections.Generic.List<string>();

        /// <summary>The text written to prompt.txt and piped to Claude on stdin: mode line, unsaved scenes (if any), selection (if any), question.</summary>
        public string BuildPrompt()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(SelectionContext.ModeLine(Mode)).Append("\n\n");
            var unsaved = Mode == AssistantMode.DoIt ? GitSupport.UnsavedLine(UnsavedPaths) : string.Empty;
            if (unsaved.Length > 0) sb.Append(unsaved).Append("\n\n");
            if (!string.IsNullOrEmpty(Context)) sb.Append(Context).Append("\n\n");
            sb.Append(UserText ?? string.Empty);
            return sb.ToString();
        }
    }
}
