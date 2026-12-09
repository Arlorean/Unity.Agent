using System.Threading;
using System.Threading.Tasks;

namespace UnityAgent
{
    public enum StepStatus { NotChecked, Checking, Installing, Ready, NeedsUser, Failed }

    /// <summary>One thing the bootstrapper makes sure is present, like a Package Manager dependency.</summary>
    public interface IToolStep
    {
        string Id { get; }
        /// <summary>Plain-language line shown while this step is being worked on.</summary>
        string FriendlyName { get; }
        StepStatus Status { get; }
        /// <summary>Plain-language status message (safe to show).</summary>
        string Message { get; }
        /// <summary>Technical details for the log and "Copy details" (never shown inline).</summary>
        string Details { get; }

        /// <summary>Returns true if the tool is present and usable.</summary>
        Task<bool> Detect(CancellationToken ct);
        /// <summary>Installs the tool. Returns true on success.</summary>
        Task<bool> Install(CancellationToken ct);
        /// <summary>Runs an update if one is due (at most daily).</summary>
        Task UpdateIfDue(CancellationToken ct);
    }

    /// <summary>Shared plumbing: status publishing and the detect → install (retry once) → update flow.</summary>
    public abstract class ToolStepBase : IToolStep
    {
        public abstract string Id { get; }
        public abstract string FriendlyName { get; }
        public StepStatus Status { get; private set; } = StepStatus.NotChecked;
        public string Message { get; private set; } = "";
        public string Details { get; private set; } = "";

        public abstract Task<bool> Detect(CancellationToken ct);
        public virtual Task<bool> Install(CancellationToken ct) => Task.FromResult(false);
        public virtual Task UpdateIfDue(CancellationToken ct) => Task.CompletedTask;

        /// <summary>Whether a failed detection should be followed by an install.</summary>
        protected virtual bool CanInstall => true;

        protected void SetStatus(StepStatus status, string message, string details = null)
        {
            Status = status;
            Message = message ?? "";
            if (details != null) Details = AssistantLog.Redact(details);
            BootstrapState.Publish(this);
        }

        protected void AppendDetails(string details)
        {
            Details = AssistantLog.Redact(string.IsNullOrEmpty(Details) ? details : Details + "\n" + details);
        }

        /// <summary>
        /// Set the environment variable UNITY_AGENT_DETECT_ONLY=1 (for example on IT-managed machines)
        /// to only detect tools: nothing is installed or updated.
        /// </summary>
        public static bool DetectOnly => System.Environment.GetEnvironmentVariable("UNITY_AGENT_DETECT_ONLY") == "1";

        public async Task RunAsync(CancellationToken ct)
        {
            SetStatus(StepStatus.Checking, FriendlyName, "");
            try
            {
                if (await Detect(ct).ConfigureAwait(false))
                {
                    if (!DetectOnly) await UpdateIfDue(ct).ConfigureAwait(false);
                    if (Status == StepStatus.Checking || Status == StepStatus.Installing) SetStatus(StepStatus.Ready, "Ready");
                    return;
                }
                if (Status == StepStatus.NeedsUser || Status == StepStatus.Failed || !CanInstall) return;
                if (DetectOnly)
                {
                    Fail("Not found, and UNITY_AGENT_DETECT_ONLY=1 prevents installing it.");
                    return;
                }

                for (int attempt = 1; attempt <= 2; attempt++)
                {
                    ct.ThrowIfCancellationRequested();
                    SetStatus(StepStatus.Installing, FriendlyName);
                    AssistantLog.Info($"[{Id}] install attempt {attempt}");
                    if (await Install(ct).ConfigureAwait(false) && await Detect(ct).ConfigureAwait(false))
                    {
                        if (Status == StepStatus.Checking || Status == StepStatus.Installing) SetStatus(StepStatus.Ready, "Ready");
                        return;
                    }
                    if (Status == StepStatus.Failed && attempt == 1) AssistantLog.Warn($"[{Id}] attempt 1 failed; retrying once");
                }
                Fail("Install did not succeed after a retry.");
            }
            catch (System.OperationCanceledException)
            {
                SetStatus(StepStatus.NotChecked, "");
            }
            catch (System.Exception ex)
            {
                AssistantLog.Error($"[{Id}] crashed", ex);
                Fail(ex.ToString());
            }
        }

        protected void Fail(string details)
        {
            AppendDetails(details);
            AssistantLog.Error($"[{Id}] failed: {Details}");
            SetStatus(StepStatus.Failed, "AI tools couldn't be set up on this computer. Please tell " + AssistantPaths.SupportContact + ".");
        }
    }
}
