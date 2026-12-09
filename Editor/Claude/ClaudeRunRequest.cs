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
        public string Model;
        public int MaxTurns;

        /// <summary>The full text written to prompt.txt and piped to Claude on stdin.</summary>
        public string BuildPrompt()
        {
            if (string.IsNullOrEmpty(Context)) return UserText ?? string.Empty;
            return Context + "\n\n" + (UserText ?? string.Empty);
        }
    }
}
