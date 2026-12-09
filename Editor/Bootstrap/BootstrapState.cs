using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>
    /// Main-thread status model the window binds to. Survives domain reloads via SessionState.
    /// </summary>
    public static class BootstrapState
    {
        [Serializable]
        public class StepInfo
        {
            public string id;
            public string friendlyName;
            public StepStatus status;
            public string message;
            public string details;
        }

        [Serializable]
        class Persisted
        {
            public List<StepInfo> steps = new List<StepInfo>();
        }

        const string SessionKey = "UnityAgent.BootstrapState";
        static Persisted s_State;

        public static event Action Changed;

        static Persisted State
        {
            get
            {
                if (s_State == null)
                {
                    s_State = new Persisted();
                    var json = SessionState.GetString(SessionKey, "");
                    if (!string.IsNullOrEmpty(json))
                    {
                        try { JsonUtility.FromJsonOverwrite(json, s_State); }
                        catch (Exception) { s_State = new Persisted(); }
                    }
                }
                return s_State;
            }
        }

        public static IReadOnlyList<StepInfo> Steps => State.steps;

        /// <summary>Thread-safe: snapshots the step and applies it on the main thread.</summary>
        public static void Publish(IToolStep step)
        {
            var info = new StepInfo { id = step.Id, friendlyName = step.FriendlyName, status = step.Status, message = step.Message, details = step.Details };
            MainThreadDispatcher.Post(() => Apply(info));
        }

        static void Apply(StepInfo info)
        {
            var steps = State.steps;
            int i = steps.FindIndex(s => s.id == info.id);
            if (i >= 0) steps[i] = info; else steps.Add(info);
            SessionState.SetString(SessionKey, JsonUtility.ToJson(State));
            Changed?.Invoke();
        }

        public static StepInfo Get(string id) => State.steps.Find(s => s.id == id);

        public static void Clear()
        {
            State.steps.Clear();
            SessionState.EraseString(SessionKey);
            Changed?.Invoke();
        }

        /// <summary>True while any installer step is still working (project check excluded).</summary>
        public static bool IsSettingUp
        {
            get
            {
                if (State.steps.Count == 0) return ToolBootstrapper.IsRunning || !ToolBootstrapper.HasCompletedThisSession;
                foreach (var s in State.steps)
                    if (s.status == StepStatus.Checking || s.status == StepStatus.Installing || s.status == StepStatus.NotChecked)
                        return true;
                return false;
            }
        }

        public static bool AnyFailed => State.steps.Exists(s => s.status == StepStatus.Failed);

        public static bool NeedsUnitySignIn
        {
            get
            {
                var s = Get(UnityCliAuthStep.StepId);
                return s != null && s.status == StepStatus.NeedsUser;
            }
        }

        public static bool ProjectNeedsSetup
        {
            get
            {
                var s = Get(ProjectCheckStep.StepId);
                return s != null && s.status == StepStatus.NeedsUser;
            }
        }

        public static string DetailsText()
        {
            var sb = new StringBuilder();
            sb.AppendLine(AssistantPaths.DisplayName + " setup details");
            sb.AppendLine("Date: " + DateTime.Now.ToString("u"));
            foreach (var s in State.steps)
            {
                sb.AppendLine($"- {s.id}: {s.status} {s.message}");
                if (!string.IsNullOrEmpty(s.details)) sb.AppendLine("    " + s.details.Replace("\n", "\n    "));
            }
            return AssistantLog.Redact(sb.ToString());
        }
    }
}
