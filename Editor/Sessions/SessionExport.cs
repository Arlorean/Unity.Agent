using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace UnityAgent
{
    /// <summary>Turns questions, replies and whole sessions into Markdown text for the clipboard.</summary>
    public static class SessionExport
    {
        /// <summary>A question, with its settings and context items.</summary>
        public static string Question(SessionItem q)
        {
            var sb = new StringBuilder();
            sb.Append(q.text.Trim()).Append('\n');
            if (q.contextRefs != null && q.contextRefs.Count > 0)
                sb.Append("\nContext: ").Append(string.Join(", ", q.contextRefs.Select(r => r.path.Replace("#", " › ")))).Append('\n');
            return sb.ToString();
        }

        /// <summary>Everything after a question in its turn: progress lines, the answer, and any problems (with details).</summary>
        public static string Reply(SessionRecord s, SessionItem turn)
        {
            var sb = new StringBuilder();
            foreach (var i in s.items.Where(i => i.kind != SessionSchema.KindUser && !string.IsNullOrEmpty(i.turnId) && i.turnId == turn.id))
                AppendItem(sb, i);
            return sb.ToString().TrimEnd() + "\n";
        }

        static void AppendItem(StringBuilder sb, SessionItem i)
        {
            switch (i.kind)
            {
                case SessionSchema.KindAssistant:
                    sb.Append(i.text.Trim()).Append("\n\n");
                    break;
                case SessionSchema.KindActivity:
                    sb.Append("_").Append(i.text.Trim()).Append("_\n\n");
                    break;
                case SessionSchema.KindError:
                    sb.Append("**Problem:** ").Append(i.text.Trim()).Append("\n\n");
                    if (!string.IsNullOrEmpty(i.details)) sb.Append("```\n").Append(i.details.Trim()).Append("\n```\n\n");
                    break;
                case SessionSchema.KindSetting:
                case SessionSchema.KindNotice:
                    sb.Append("> ").Append(i.text.Trim()).Append("\n\n");
                    break;
            }
        }

        /// <summary>The whole session: title, then each question and reply.</summary>
        public static string Session(SessionRecord s)
        {
            var sb = new StringBuilder();
            sb.Append("# ").Append(s.DisplayTitle).Append("\n\n");
            var turns = new HashSet<string>();
            foreach (var i in s.items)
            {
                if (i.kind == SessionSchema.KindUser)
                {
                    turns.Add(i.id);
                    var settings = (i.mode == SessionSchema.ModeDoIt ? "Do it" : "Ask") +
                                   (string.IsNullOrEmpty(i.model) ? "" : ", " + ModelCatalog.DisplayName(i.model)) +
                                   (string.IsNullOrEmpty(i.effort) ? "" : ", " + ModelCatalog.Capitalize(i.effort) + " effort");
                    sb.Append("## You (").Append(settings).Append(")\n\n").Append(Question(i)).Append('\n');
                    var reply = Reply(s, i).Trim();
                    if (reply.Length > 0) sb.Append("## Assistant\n\n").Append(reply).Append("\n\n");
                }
                else if (string.IsNullOrEmpty(i.turnId) || !turns.Contains(i.turnId))
                {
                    AppendItem(sb, i);
                }
            }
            return sb.ToString().TrimEnd() + "\n";
        }
    }
}
