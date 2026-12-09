using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace UnityAgent
{
    public enum MdBlockKind { Paragraph, Heading, ListItem, Code, Table, Quote, Rule }

    public sealed class MdBlock
    {
        public MdBlockKind Kind;
        /// <summary>Heading level (1-6) or list nesting depth (0-based).</summary>
        public int Level;
        /// <summary>List marker: "•" or "1.".</summary>
        public string Marker = "";
        /// <summary>Inline Markdown (or raw code for code blocks).</summary>
        public string Text = "";
        /// <summary>Table rows; row 0 is the header.</summary>
        public List<List<string>> Rows = new List<List<string>>();
    }

    public enum LinkKind { Asset, GameObject, Component, DoIt, Web }

    /// <summary>A clickable reference found in a reply.</summary>
    public sealed class MdLink
    {
        public LinkKind Kind;
        /// <summary>Asset path, hierarchy path, URL or (for Do it) the instruction to send.</summary>
        public string Target = "";
        /// <summary>Component type name, for component links.</summary>
        public string Component = "";
        public string Label = "";

        public string Key => Kind + "|" + Target + "|" + Component;

        /// <summary>Parses a link address: unity://asset/..., unity://object/..., unity://component/...#Type, doit:..., http(s)://...</summary>
        public static MdLink FromAddress(string address, string label)
        {
            if (string.IsNullOrEmpty(address)) return null;
            address = address.Trim().TrimStart('<').TrimEnd('>');
            string Decode(string s) { try { return Uri.UnescapeDataString(s); } catch (Exception) { return s; } }

            if (address.StartsWith("doit:", StringComparison.OrdinalIgnoreCase))
            {
                var instruction = Decode(address.Substring(5)).Trim();
                return new MdLink { Kind = LinkKind.DoIt, Target = instruction.Length > 0 ? instruction : label, Label = label };
            }
            const string prefix = "unity://";
            if (address.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var rest = address.Substring(prefix.Length);
                int slash = rest.IndexOf('/');
                if (slash <= 0) return null;
                var kind = rest.Substring(0, slash).ToLowerInvariant();
                var path = rest.Substring(slash + 1);
                switch (kind)
                {
                    case "asset":
                        return new MdLink { Kind = LinkKind.Asset, Target = Decode(path), Label = label };
                    case "object":
                    case "gameobject":
                        return new MdLink { Kind = LinkKind.GameObject, Target = Decode(path).Trim('/'), Label = label };
                    case "component":
                    {
                        int hash = path.LastIndexOf('#');
                        var obj = hash >= 0 ? path.Substring(0, hash) : path;
                        var comp = hash >= 0 ? path.Substring(hash + 1) : "";
                        return new MdLink { Kind = LinkKind.Component, Target = Decode(obj).Trim('/'), Component = Decode(comp), Label = label };
                    }
                }
                return null;
            }
            if (address.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || address.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return new MdLink { Kind = LinkKind.Web, Target = address, Label = label };
            if (address.StartsWith("Assets/") || address.StartsWith("Packages/"))
                return new MdLink { Kind = LinkKind.Asset, Target = Decode(address), Label = label };
            return null;
        }

        /// <summary>Guesses a link for bare text (an asset path, or a Scene/Object/Child path in backticks).</summary>
        public static MdLink FromBareText(string text, bool inCode)
        {
            var v = text.Trim().TrimEnd('.', ',', ';', ':', '!', '?');
            if (v.StartsWith("Assets/") || v.StartsWith("Packages/"))
                return new MdLink { Kind = LinkKind.Asset, Target = v, Label = v };
            if (inCode && v.Contains("/") && !v.Contains(" ") && !v.Contains("://") && !v.StartsWith("/") && !v.Contains("\\") && v.IndexOf('.') < 0)
                return new MdLink { Kind = LinkKind.GameObject, Target = v, Label = v };
            return null;
        }
    }

    /// <summary>Splits Markdown into blocks and converts inline Markdown to Unity rich text.</summary>
    public static class Markdown
    {
        static readonly Regex s_Numbered = new Regex(@"^(\d+)[.)]\s+(.*)$", RegexOptions.Compiled);
        static readonly Regex s_TableSep = new Regex(@"^\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)*\|?\s*$", RegexOptions.Compiled);

        // One pass over inline syntax: `code`, [label](address), bare asset paths.
        static readonly Regex s_Inline = new Regex(
            @"(?<code>`(?<codetext>[^`\n]+)`)" +
            @"|(?<link>\[(?<label>[^\]\n]+)\]\((?<addr><[^>\n]*>|[^)\s]*(?:\([^)\s]*\)[^)\s]*)*)\))" +
            @"|(?<path>(?<![\w/])(?:Assets|Packages)/[^\s`'""<>()\[\]*|,;]+)",
            RegexOptions.Compiled);

        static readonly Regex s_Bold = new Regex(@"\*\*(.+?)\*\*|__(.+?)__", RegexOptions.Compiled);
        static readonly Regex s_Italic = new Regex(@"(?<![\*\w])\*(?!\s)([^*\n]+?)\*(?![\*\w])|(?<![_\w])_(?!\s)([^_\n]+?)_(?![_\w])", RegexOptions.Compiled);
        static readonly Regex s_Strike = new Regex(@"~~(.+?)~~", RegexOptions.Compiled);

        public static List<MdBlock> Parse(string markdown)
        {
            var blocks = new List<MdBlock>();
            var lines = (markdown ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var paragraph = new List<string>();

            void Flush()
            {
                if (paragraph.Count == 0) return;
                blocks.Add(new MdBlock { Kind = MdBlockKind.Paragraph, Text = string.Join("\n", paragraph) });
                paragraph.Clear();
            }

            for (int i = 0; i < lines.Length; i++)
            {
                var raw = lines[i].TrimEnd();
                var t = raw.TrimStart();
                int indent = raw.Length - t.Length;

                if (t.StartsWith("```") || t.StartsWith("~~~"))
                {
                    Flush();
                    var fence = t.Substring(0, 3);
                    var code = new StringBuilder();
                    i++;
                    while (i < lines.Length && !lines[i].TrimStart().StartsWith(fence))
                    {
                        code.Append(lines[i].TrimEnd('\r')).Append('\n');
                        i++;
                    }
                    blocks.Add(new MdBlock { Kind = MdBlockKind.Code, Text = code.ToString().TrimEnd('\n') });
                    continue;
                }

                if (t.Length == 0) { Flush(); continue; }

                // Table: a header row followed by a separator row.
                if (t.Contains("|") && i + 1 < lines.Length && s_TableSep.IsMatch(lines[i + 1].Trim()))
                {
                    Flush();
                    var table = new MdBlock { Kind = MdBlockKind.Table };
                    table.Rows.Add(SplitRow(t));
                    i += 2;
                    while (i < lines.Length && lines[i].Trim().Length > 0 && lines[i].Contains("|"))
                    {
                        table.Rows.Add(SplitRow(lines[i].Trim()));
                        i++;
                    }
                    i--;
                    int cols = table.Rows[0].Count;
                    foreach (var row in table.Rows)
                    {
                        while (row.Count < cols) row.Add("");
                        if (row.Count > cols) row.RemoveRange(cols, row.Count - cols);
                    }
                    blocks.Add(table);
                    continue;
                }

                if (t.StartsWith("#"))
                {
                    int level = 0;
                    while (level < t.Length && t[level] == '#') level++;
                    if (level <= 6 && (level == t.Length || t[level] == ' '))
                    {
                        Flush();
                        blocks.Add(new MdBlock { Kind = MdBlockKind.Heading, Level = level, Text = t.Substring(level).Trim().TrimEnd('#').Trim() });
                        continue;
                    }
                }

                if (t == "---" || t == "***" || t == "___")
                {
                    Flush();
                    blocks.Add(new MdBlock { Kind = MdBlockKind.Rule });
                    continue;
                }

                if (t.StartsWith(">"))
                {
                    Flush();
                    var quote = new List<string>();
                    while (i < lines.Length && lines[i].TrimStart().StartsWith(">"))
                    {
                        quote.Add(lines[i].TrimStart().Substring(1).Trim());
                        i++;
                    }
                    i--;
                    blocks.Add(new MdBlock { Kind = MdBlockKind.Quote, Text = string.Join("\n", quote) });
                    continue;
                }

                if (t.StartsWith("- ") || t.StartsWith("* ") || t.StartsWith("+ ") || t.StartsWith("• "))
                {
                    Flush();
                    var text = t.Substring(2);
                    // Task list checkboxes.
                    if (text.StartsWith("[ ] ")) text = "☐ " + text.Substring(4);
                    else if (text.StartsWith("[x] ") || text.StartsWith("[X] ")) text = "☑ " + text.Substring(4);
                    blocks.Add(new MdBlock { Kind = MdBlockKind.ListItem, Level = indent / 2, Marker = "•", Text = text });
                    continue;
                }
                var m = s_Numbered.Match(t);
                if (m.Success)
                {
                    Flush();
                    blocks.Add(new MdBlock { Kind = MdBlockKind.ListItem, Level = indent / 2, Marker = m.Groups[1].Value + ".", Text = m.Groups[2].Value });
                    continue;
                }

                // A continuation line under a list item belongs to that item.
                if (paragraph.Count == 0 && indent >= 2 && blocks.Count > 0 && blocks[blocks.Count - 1].Kind == MdBlockKind.ListItem)
                {
                    blocks[blocks.Count - 1].Text += "\n" + t;
                    continue;
                }
                paragraph.Add(t);
            }
            Flush();
            return blocks;
        }

        static List<string> SplitRow(string line)
        {
            var t = line.Trim();
            if (t.StartsWith("|")) t = t.Substring(1);
            if (t.EndsWith("|") && !t.EndsWith("\\|")) t = t.Substring(0, t.Length - 1);
            var cells = new List<string>();
            var cur = new StringBuilder();
            bool inCode = false;
            for (int i = 0; i < t.Length; i++)
            {
                char c = t[i];
                if (c == '`') inCode = !inCode;
                if (c == '\\' && i + 1 < t.Length && t[i + 1] == '|') { cur.Append('|'); i++; continue; }
                if (c == '|' && !inCode) { cells.Add(cur.ToString().Trim()); cur.Length = 0; continue; }
                cur.Append(c);
            }
            cells.Add(cur.ToString().Trim());
            return cells;
        }

        // ---------------- inline ----------------

        public sealed class Style
        {
            public string LinkColor = "#4EA1FF";
            public string DoItColor = "#F0A030";
            public string CodeColor = "#E6B673";
            public string MarkColor = "#FFE06655";
            public string CurrentMarkColor = "#FF9F1AAA";
        }

        /// <summary>
        /// Converts inline Markdown to rich text. Links are emitted as &lt;link="n"&gt; where n is the
        /// index in <paramref name="links"/>. Occurrences of <paramref name="highlight"/> (case-insensitive)
        /// are marked; the one whose running index equals <paramref name="currentMatch"/> is marked strongly.
        /// </summary>
        public static string ToRichText(string text, List<MdLink> links, Style style, string highlight, ref int matchCounter, int currentMatch)
        {
            var sb = new StringBuilder();
            int last = 0;
            foreach (Match m in s_Inline.Matches(text ?? ""))
            {
                sb.Append(Plain(text.Substring(last, m.Index - last), style, highlight, ref matchCounter, currentMatch, emphasis: true));
                if (m.Groups["code"].Success)
                {
                    var code = m.Groups["codetext"].Value;
                    var guess = MdLink.FromBareText(code, inCode: true);
                    var inner = "<color=" + style.CodeColor + ">" + Plain(code, style, highlight, ref matchCounter, currentMatch, emphasis: false) + "</color>";
                    sb.Append(guess != null ? Wrap(guess, inner, links, style) : inner);
                }
                else if (m.Groups["link"].Success)
                {
                    var label = m.Groups["label"].Value;
                    var link = MdLink.FromAddress(m.Groups["addr"].Value, label);
                    var inner = Plain(label, style, highlight, ref matchCounter, currentMatch, emphasis: true);
                    sb.Append(link != null ? Wrap(link, inner, links, style) : inner);
                }
                else
                {
                    var path = m.Groups["path"].Value.TrimEnd('.', ',', ';', ':', '!', '?');
                    var trailing = m.Groups["path"].Value.Substring(path.Length);
                    var link = new MdLink { Kind = LinkKind.Asset, Target = path, Label = path };
                    sb.Append(Wrap(link, Plain(path, style, highlight, ref matchCounter, currentMatch, emphasis: false), links, style));
                    sb.Append(Plain(trailing, style, highlight, ref matchCounter, currentMatch, emphasis: false));
                }
                last = m.Index + m.Length;
            }
            sb.Append(Plain((text ?? "").Substring(last), style, highlight, ref matchCounter, currentMatch, emphasis: true));
            return sb.ToString();
        }

        static string Wrap(MdLink link, string inner, List<MdLink> links, Style style)
        {
            int index = links.FindIndex(l => l.Key == link.Key);
            if (index < 0) { links.Add(link); index = links.Count - 1; }
            if (link.Kind == LinkKind.DoIt)
                return "<link=\"" + index + "\"><color=" + style.DoItColor + "><b>⚡ " + inner + "</b></color></link>";
            return "<link=\"" + index + "\"><color=" + style.LinkColor + "><u>" + inner + "</u></color></link>";
        }

        static string Plain(string s, Style style, string highlight, ref int matchCounter, int currentMatch, bool emphasis)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            var escaped = Highlight(s, style, highlight, ref matchCounter, currentMatch);
            if (!emphasis) return escaped;
            escaped = s_Bold.Replace(escaped, m => "<b>" + (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) + "</b>");
            escaped = s_Italic.Replace(escaped, m => "<i>" + (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) + "</i>");
            escaped = s_Strike.Replace(escaped, "<s>$1</s>");
            return escaped;
        }

        /// <summary>Plain text (a user's question): escaped, with search matches marked.</summary>
        public static string EscapeAndMarkPlain(string text, string term, int currentMatch)
        {
            int counter = 0;
            return Highlight(text ?? "", new Style(), term, ref counter, currentMatch);
        }

        /// <summary>Escapes and marks search matches, with no other formatting (for code blocks).</summary>
        public static string EscapeAndMark(string s, Style style, string term, ref int matchCounter, int currentMatch) =>
            Highlight(s, style, term, ref matchCounter, currentMatch);

        /// <summary>Escapes rich-text tags in model output and marks search matches.</summary>
        static string Highlight(string s, Style style, string term, ref int matchCounter, int currentMatch)
        {
            if (string.IsNullOrEmpty(term)) return Escape(s);
            var sb = new StringBuilder();
            int pos = 0;
            while (true)
            {
                int hit = s.IndexOf(term, pos, StringComparison.OrdinalIgnoreCase);
                if (hit < 0) break;
                sb.Append(Escape(s.Substring(pos, hit - pos)));
                var color = matchCounter == currentMatch ? style.CurrentMarkColor : style.MarkColor;
                sb.Append("<mark=").Append(color).Append('>').Append(Escape(s.Substring(hit, term.Length))).Append("</mark>");
                matchCounter++;
                pos = hit + term.Length;
            }
            sb.Append(Escape(s.Substring(pos)));
            return sb.ToString();
        }

        /// <summary>Neutralises rich-text tags by putting a zero-width space after every '&lt;'.</summary>
        public static string Escape(string s) => string.IsNullOrEmpty(s) ? s : s.Replace("<", "<​");

        // ---------------- plain text (for search) ----------------

        /// <summary>The text a reader sees: link labels without addresses, no Markdown markers.</summary>
        public static string PlainText(string markdown)
        {
            var sb = new StringBuilder();
            foreach (var b in Parse(markdown))
            {
                switch (b.Kind)
                {
                    case MdBlockKind.Code: sb.Append(b.Text); break;
                    case MdBlockKind.Table:
                        foreach (var row in b.Rows) sb.Append(string.Join(" ", row.ConvertAll(InlinePlain))).Append('\n');
                        break;
                    case MdBlockKind.Rule: break;
                    default: sb.Append(InlinePlain(b.Text)); break;
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        static string InlinePlain(string text)
        {
            var s = s_Inline.Replace(text ?? "", m =>
                m.Groups["code"].Success ? m.Groups["codetext"].Value :
                m.Groups["link"].Success ? m.Groups["label"].Value :
                m.Value);
            s = s_Bold.Replace(s, m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
            s = s_Italic.Replace(s, m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
            s = s_Strike.Replace(s, "$1");
            return s;
        }

        /// <summary>Number of case-insensitive occurrences of <paramref name="term"/> in <paramref name="text"/>.</summary>
        public static int CountMatches(string text, string term)
        {
            if (string.IsNullOrEmpty(term) || string.IsNullOrEmpty(text)) return 0;
            int n = 0, pos = 0;
            while ((pos = text.IndexOf(term, pos, StringComparison.OrdinalIgnoreCase)) >= 0) { n++; pos += term.Length; }
            return n;
        }

        // ---------------- linking known object names ----------------

        // Text that must not be touched: code blocks, inline code, existing links, URLs.
        static readonly Regex s_Protected = new Regex(
            @"(?<fence>```[\s\S]*?(```|$))|(?<code>`[^`\n]+`)|(?<link>\[[^\]\n]*\]\([^)\n]*\))|(?<url>https?://\S+)",
            RegexOptions.Compiled);

        /// <summary>
        /// Turns mentions of known scene objects into links: a whole-word, case-sensitive match of a name in
        /// <paramref name="nameToPath"/> (Scene/Parent/Child), in plain text or as the whole of an inline code span.
        /// Existing links, code blocks and URLs are left alone. The visible text doesn't change.
        /// </summary>
        public static string LinkKnownNames(string markdown, IReadOnlyDictionary<string, string> nameToPath)
        {
            if (string.IsNullOrEmpty(markdown) || nameToPath == null || nameToPath.Count == 0) return markdown;
            // Only names that occur in this text (cheap), longest first so "Door_10" wins over "Door_1".
            var present = new List<string>();
            foreach (var kv in nameToPath)
                if (kv.Key.Length >= 3 && markdown.IndexOf(kv.Key, StringComparison.Ordinal) >= 0) present.Add(kv.Key);
            if (present.Count == 0) return markdown;
            present.Sort((a, b) => b.Length.CompareTo(a.Length));
            var names = new Regex(@"(?<![\w])(" + string.Join("|", present.ConvertAll(Regex.Escape)) + @")(?![\w])");

            string Link(string name) => "[" + name + "](unity://object/" + EncodePath(nameToPath[name]) + ")";

            var sb = new StringBuilder();
            int last = 0;
            foreach (Match m in s_Protected.Matches(markdown))
            {
                sb.Append(names.Replace(markdown.Substring(last, m.Index - last), x => Link(x.Value)));
                if (m.Groups["code"].Success)
                {
                    var inner = m.Value.Substring(1, m.Value.Length - 2).Trim();
                    sb.Append(nameToPath.ContainsKey(inner) ? Link(inner) : m.Value);
                }
                else sb.Append(m.Value);
                last = m.Index + m.Length;
            }
            sb.Append(names.Replace(markdown.Substring(last), x => Link(x.Value)));
            return sb.ToString();
        }

        /// <summary>Escapes each path segment so spaces and brackets survive inside a Markdown link address.</summary>
        public static string EncodePath(string path) =>
            string.Join("/", (path ?? "").Split('/').Select(Uri.EscapeDataString));

        /// <summary>Every link in a reply, in order of appearance, without duplicates.</summary>
        public static List<MdLink> CollectLinks(string markdown)
        {
            var links = new List<MdLink>();
            var style = new Style();
            int counter = 0;
            foreach (var b in Parse(markdown))
            {
                if (b.Kind == MdBlockKind.Code || b.Kind == MdBlockKind.Rule) continue;
                if (b.Kind == MdBlockKind.Table)
                {
                    foreach (var row in b.Rows) foreach (var cell in row) ToRichText(cell, links, style, null, ref counter, -1);
                }
                else ToRichText(b.Text, links, style, null, ref counter, -1);
            }
            return links;
        }

        public static string FormatTokens(long n)
        {
            if (n < 0) return "?";
            if (n < 1000) return n.ToString(CultureInfo.InvariantCulture);
            if (n < 100000) return (n / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "k";
            return (n / 1000).ToString(CultureInfo.InvariantCulture) + "k";
        }
    }
}
