using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace UnityAgent
{
    /// <summary>One place a search term was found: a session, an item in it, and which match within that item.</summary>
    public sealed class SearchHit
    {
        public SessionRecord Session;
        public int ItemIndex;
        /// <summary>Index of this match among the item's matches (in reading order).</summary>
        public int MatchInItem;
        /// <summary>The word(s) to highlight for this hit (the query for text search; chosen by AI for AI search).</summary>
        public string Term;
    }

    /// <summary>Searches session history: plain case-insensitive text search, or AI-assisted search.</summary>
    public static class SessionSearch
    {
        static readonly Dictionary<string, string> s_PlainCache = new Dictionary<string, string>();

        public static bool IsSearchable(SessionItem i) => i.kind == SessionSchema.KindUser || i.kind == SessionSchema.KindAssistant;

        /// <summary>The text a reader sees for an item (Markdown markers and link addresses removed).</summary>
        public static string VisibleText(SessionItem i)
        {
            if (i.kind != SessionSchema.KindAssistant) return i.text ?? "";
            var key = i.id + ":" + (i.text?.Length ?? 0);
            if (!s_PlainCache.TryGetValue(key, out var plain))
            {
                if (s_PlainCache.Count > 5000) s_PlainCache.Clear();
                plain = Markdown.PlainText(i.text);
                s_PlainCache[key] = plain;
            }
            return plain;
        }

        public static bool Matches(SessionRecord s, string term)
        {
            if (string.IsNullOrEmpty(term)) return true;
            if (s.DisplayTitle.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            foreach (var i in s.items)
                if (IsSearchable(i) && VisibleText(i).IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>Every match, in the order of <paramref name="sessions"/> and then reading order.</summary>
        public static List<SearchHit> Find(IEnumerable<SessionRecord> sessions, string term)
        {
            var hits = new List<SearchHit>();
            if (string.IsNullOrEmpty(term)) return hits;
            foreach (var s in sessions)
            {
                bool any = false;
                for (int i = 0; i < s.items.Count; i++)
                {
                    var item = s.items[i];
                    if (!IsSearchable(item)) continue;
                    int n = Markdown.CountMatches(VisibleText(item), term);
                    for (int m = 0; m < n; m++) hits.Add(new SearchHit { Session = s, ItemIndex = i, MatchInItem = m, Term = term });
                    any |= n > 0;
                }
                // A title-only match still lists the session (opened at the top).
                if (!any && s.DisplayTitle.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)
                    hits.Add(new SearchHit { Session = s, ItemIndex = -1, MatchInItem = -1, Term = term });
            }
            return hits;
        }

        // ---------------- AI-assisted search ----------------

        public const int MaxCorpusChars = 120000;
        const int MaxEntryChars = 400;

        /// <summary>
        /// Asks Claude (a small, fast model, no tools) which entries match the meaning of the query,
        /// allowing for synonyms and misspellings. Returns hits in relevance order.
        /// </summary>
        public static async Task<(List<SearchHit> hits, string error)> AiSearchAsync(string query, IList<SessionRecord> sessions, CancellationToken ct)
        {
            var claude = ToolBootstrapper.ClaudeExe;
            if (claude == null) return (new List<SearchHit>(), "AI tools aren't set up yet.");
            if (!WindowsCredentialStore.TryGet(out var key)) return (new List<SearchHit>(), "No AI key is set up.");

            var refs = new List<(SessionRecord s, int item)>();
            var corpus = new StringBuilder();
            foreach (var s in sessions)
            {
                if (corpus.Length > MaxCorpusChars) break;
                corpus.Append("## Session S").Append(refs.Count).Append(": ").Append(s.DisplayTitle).Append('\n');
                for (int i = 0; i < s.items.Count; i++)
                {
                    var item = s.items[i];
                    if (!IsSearchable(item)) continue;
                    var text = Regex.Replace(VisibleText(item), @"\s+", " ").Trim();
                    if (text.Length == 0) continue;
                    if (text.Length > MaxEntryChars) text = text.Substring(0, MaxEntryChars) + "…";
                    corpus.Append('E').Append(refs.Count).Append(" (").Append(item.kind).Append("): ").Append(text).Append('\n');
                    refs.Add((s, i));
                    if (corpus.Length > MaxCorpusChars) break;
                }
            }
            if (refs.Count == 0) return (new List<SearchHit>(), null);

            var prompt =
                "You search a user's past chat sessions. Find the entries that match the meaning of the search query, " +
                "allowing for synonyms, related wording and misspellings in the query.\n\n" +
                "Search query: " + query.Trim() + "\n\n" +
                "Reply with JSON only, no prose, in exactly this shape, best match first, at most 40 matches:\n" +
                "{\"matches\":[{\"entry\":\"E12\",\"words\":\"exact words from that entry to highlight\"}]}\n" +
                "\"words\" must be copied exactly from the entry (a short phrase). If nothing matches, return {\"matches\":[]}.\n\n" +
                "Entries:\n" + corpus;

            var env = new Dictionary<string, string>
            {
                ["ANTHROPIC_API_KEY"] = key,
                ["ANTHROPIC_AUTH_TOKEN"] = null,
            };
            key = null;
            var args = ProcessRunner.JoinArgs(new[] { "--bare", "-p", "--output-format", "json", "--model", "haiku", "--tools", "", "--max-turns", "1", "--no-session-persistence" });
            var r = await ProcessRunner.RunAsync(claude, args, env, AssistantPaths.ProjectRoot, TimeSpan.FromMinutes(2), ct, prompt).ConfigureAwait(false);
            env.Clear();
            if (r.Cancelled) return (new List<SearchHit>(), null);
            if (!r.Ok && string.IsNullOrWhiteSpace(r.StdOut))
            {
                AssistantLog.Warn("AI search failed: " + r);
                return (new List<SearchHit>(), "AI search didn't work this time. Try again, or switch it off to search the exact words.");
            }

            var resultText = Json.Str(Json.TryParse(r.StdOut.Trim(), out var root) ? root : null, "result") ?? r.StdOut;
            var hits = ParseAiMatches(resultText, refs);
            AssistantLog.Info($"AI search for '{query}' over {refs.Count} entries returned {hits.Count} match(es)");
            return (hits, null);
        }

        public static List<SearchHit> ParseAiMatches(string resultText, IList<(SessionRecord s, int item)> refs)
        {
            var hits = new List<SearchHit>();
            if (string.IsNullOrEmpty(resultText)) return hits;
            int start = resultText.IndexOf('{');
            int end = resultText.LastIndexOf('}');
            if (start < 0 || end <= start) return hits;
            if (!Json.TryParse(resultText.Substring(start, end - start + 1), out var obj)) return hits;
            var matches = Json.Arr(obj, "matches");
            if (matches == null) return hits;
            var seen = new HashSet<string>();
            foreach (var m in matches)
            {
                var entry = Json.Str(m, "entry") ?? "";
                if (!entry.StartsWith("E") || !int.TryParse(entry.Substring(1), out var idx) || idx < 0 || idx >= refs.Count) continue;
                if (!seen.Add(entry)) continue;
                var words = (Json.Str(m, "words") ?? "").Trim();
                var (s, item) = refs[idx];
                // Only highlight words that really appear in the entry.
                if (words.Length > 0 && Markdown.CountMatches(VisibleText(s.items[item]), words) == 0) words = "";
                hits.Add(new SearchHit { Session = s, ItemIndex = item, MatchInItem = words.Length > 0 ? 0 : -1, Term = words });
            }
            return hits;
        }
    }
}
