using System;

namespace UnityAgent
{
    /// <summary>What a run is doing right now.</summary>
    public enum RunStage { Starting, Waiting, Thinking, Writing, UsingTool, Retrying }

    /// <summary>
    /// Follows one run's events and says in plain language what it is doing and for how long, so a run
    /// that can't reach the API doesn't look the same as one that is thinking.
    /// </summary>
    public sealed class RunProgress
    {
        /// <summary>Shorter stages show no time, so a normal answer doesn't flash numbers.</summary>
        static readonly TimeSpan ShowTimeAfter = TimeSpan.FromSeconds(3);
        /// <summary>Starting and waiting for the first reply each take under 5 seconds when all is well.</summary>
        static readonly TimeSpan SlowAfter = TimeSpan.FromSeconds(15);

        DateTime m_StageStartUtc;

        /// <param name="startUtc">When the run's process was started.</param>
        public RunProgress(DateTime startUtc)
        {
            m_StageStartUtc = startUtc;
        }

        /// <summary>The current stage.</summary>
        public RunStage Stage { get; private set; } = RunStage.Starting;

        /// <summary>The API problem the run is stuck on, or null once the API has answered again.</summary>
        public ApiRetryEvent Trouble { get; private set; }

        /// <summary>Moves to the stage an event belongs to. Events from sub-agents are ignored.</summary>
        /// <param name="e">The event.</param>
        /// <param name="nowUtc">When it was read.</param>
        public void Apply(StreamEvent e, DateTime nowUtc)
        {
            if (e.IsSubagent) return;
            switch (e)
            {
                case RequestingEvent _ when Trouble == null:
                    Enter(RunStage.Waiting, nowUtc);
                    break;
                case ApiRetryEvent retry:
                    Trouble = retry;
                    Enter(RunStage.Retrying, nowUtc);
                    break;
                case ReplyStartedEvent _:
                case ThinkingEvent _:
                    Answering(RunStage.Thinking, nowUtc);
                    break;
                case TextDeltaEvent _:
                case AssistantMessageEvent { Error: null }:
                    Answering(RunStage.Writing, nowUtc);
                    break;
                case ToolUseEvent _:
                    Answering(RunStage.UsingTool, nowUtc);
                    break;
            }
        }

        void Answering(RunStage stage, DateTime nowUtc)
        {
            Trouble = null;
            Enter(stage, nowUtc);
        }

        void Enter(RunStage stage, DateTime nowUtc)
        {
            if (Stage == stage && stage != RunStage.Retrying) return;
            Stage = stage;
            m_StageStartUtc = nowUtc;
        }

        /// <summary>The line to show under the question, for example "Waiting for Claude… 12s".</summary>
        /// <param name="nowUtc">The current time.</param>
        public string Describe(DateTime nowUtc)
        {
            var elapsed = nowUtc - m_StageStartUtc;
            var text = StageText();
            if (elapsed >= ShowTimeAfter) text += " " + FormatElapsed(elapsed);
            if (elapsed >= SlowAfter && (Stage == RunStage.Starting || Stage == RunStage.Waiting))
                text += " (slower than usual)";
            return text;
        }

        string StageText()
        {
            switch (Stage)
            {
                case RunStage.Starting: return "Starting…";
                case RunStage.Waiting: return "Waiting for Claude…";
                case RunStage.Writing: return "Writing…";
                case RunStage.UsingTool: return "Working…";
                case RunStage.Retrying: return RetryText(Trouble);
                default: return "Thinking…";
            }
        }

        static string RetryText(ApiRetryEvent retry)
        {
            if (retry.NoResponse) return "No reply from Claude. Check your internet connection. Trying again…";
            var count = retry.MaxRetries > 0 ? $" ({retry.Attempt} of {retry.MaxRetries})" : "";
            return (retry.IsConnectionProblem ? "Can't reach Claude. Check your internet connection." : "Claude is busy.") +
                   " Trying again" + count + "…";
        }

        static string FormatElapsed(TimeSpan t) =>
            t.TotalMinutes < 1 ? (int)t.TotalSeconds + "s" : (int)t.TotalMinutes + "m " + t.Seconds.ToString("00") + "s";
    }
}
