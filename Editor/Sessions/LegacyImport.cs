using System;
using System.Collections.Generic;
using System.IO;

namespace UnityAgent
{
    /// <summary>
    /// Version 0.1 kept one conversation in Library/AIAssistant/conversation.json. On first load it is
    /// turned into a session (so it can still be read and continued) and the old file is renamed.
    /// </summary>
    static class LegacyImport
    {
        public static void ImportOldConversation()
        {
            var path = Path.Combine(AssistantPaths.DataRoot, "conversation.json");
            try
            {
                if (!File.Exists(path)) return;
                var root = Json.TryParse(File.ReadAllText(path), out var r) ? r : null;
                var entries = Json.Arr(root, "entries");
                if (entries != null && entries.Count > 0)
                {
                    var written = File.GetLastWriteTimeUtc(path).ToString("o");
                    var s = SessionCatalog.CreateDraft("");
                    s.agentSessionId = Json.Str(root, "sessionId") ?? "";
                    s.createdAt = s.updatedAt = written;
                    string turn = "";
                    foreach (var e in entries)
                    {
                        var kind = (int)(Json.Num(e, "kind") ?? 4);
                        var item = new SessionItem
                        {
                            id = Guid.NewGuid().ToString("N").Substring(0, 12),
                            time = written,
                            text = Json.Str(e, "text") ?? "",
                            details = Json.Str(e, "details") ?? "",
                            mode = (Json.Num(e, "mode") ?? 0) == 1 ? SessionSchema.ModeDoIt : SessionSchema.ModeAsk,
                        };
                        switch (kind)
                        {
                            case 0: item.kind = SessionSchema.KindUser; turn = item.id; item.outcome = "complete"; break;
                            case 1: item.kind = SessionSchema.KindAssistant; break;
                            case 2: item.kind = SessionSchema.KindActivity; break;
                            case 3: item.kind = SessionSchema.KindError; break;
                            default: item.kind = SessionSchema.KindNotice; break;
                        }
                        item.turnId = turn;
                        s.items.Add(item);
                    }
                    var firstQuestion = s.items.Find(i => i.kind == SessionSchema.KindUser);
                    s.title = firstQuestion != null ? SessionRunner.MakeTitle(firstQuestion.text) : "Earlier conversation";
                    SessionCatalog.Save(s, touch: false, raise: false);
                    AssistantLog.Info("Imported the old conversation as session " + s.id);
                }
                File.Move(path, path + ".imported");
            }
            catch (Exception ex)
            {
                AssistantLog.Warn("Couldn't import the old conversation: " + ex.Message);
            }
        }
    }
}
