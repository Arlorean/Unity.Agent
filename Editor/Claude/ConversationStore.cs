using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace UnityAgent
{
    public enum EntryKind { User = 0, Assistant = 1, Activity = 2, Error = 3, Notice = 4 }

    /// <summary>What the window offers next to an error line.</summary>
    public enum EntryAction { None = 0, CopyDetails = 1, KeySetup = 2, UnitySignIn = 3 }

    [Serializable]
    public class TranscriptEntry
    {
        public EntryKind kind;
        public string text = "";
        /// <summary>Technical details for "Copy details" (already redacted). Never shown inline.</summary>
        public string details = "";
        public EntryAction action;
        /// <summary>Claude message id an assistant entry belongs to (for de-duplicating streamed text).</summary>
        public string messageId = "";
        public AssistantMode mode;
    }

    [Serializable]
    public class ConversationData
    {
        public string sessionId = "";
        public AssistantMode mode = AssistantMode.Ask;
        public List<TranscriptEntry> entries = new List<TranscriptEntry>();
        public double lastCostUsd = -1;
    }

    /// <summary>Transcript and Claude session id, persisted in Library/AIAssistant/conversation.json.</summary>
    public static class ConversationStore
    {
        public static ConversationData Load()
        {
            try
            {
                var path = AssistantPaths.ConversationFile;
                if (File.Exists(path))
                {
                    var data = JsonUtility.FromJson<ConversationData>(File.ReadAllText(path, Encoding.UTF8));
                    if (data != null)
                    {
                        if (data.entries == null) data.entries = new List<TranscriptEntry>();
                        return data;
                    }
                }
            }
            catch (Exception ex)
            {
                AssistantLog.Warn("Couldn't load the conversation: " + ex.Message);
            }
            return new ConversationData();
        }

        public static void Save(ConversationData data)
        {
            try
            {
                AssistantPaths.EnsureDir(AssistantPaths.DataRoot);
                var tmp = AssistantPaths.ConversationFile + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(data), new UTF8Encoding(false));
                if (File.Exists(AssistantPaths.ConversationFile)) File.Delete(AssistantPaths.ConversationFile);
                File.Move(tmp, AssistantPaths.ConversationFile);
            }
            catch (Exception ex)
            {
                AssistantLog.Warn("Couldn't save the conversation: " + ex.Message);
            }
        }
    }
}
