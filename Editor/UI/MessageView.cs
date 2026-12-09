using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace UnityAgent
{
    /// <summary>
    /// Renders a small, safe subset of Markdown: paragraphs, headings, bullet and numbered lists,
    /// **bold**, *italic*, `code` and fenced code blocks. Asset and hierarchy paths found in the
    /// text become clickable chips that select and ping the object in the Editor.
    /// </summary>
    public class MessageView : VisualElement
    {
        public const int MaxChips = 8;

        static readonly Regex s_AssetPath = new Regex(@"(?<![\w/])(?:Assets|Packages)/[^\s`'""<>()\[\]*|]+", RegexOptions.Compiled);
        static readonly Regex s_InlineCode = new Regex(@"`([^`\n]+)`", RegexOptions.Compiled);
        static readonly Regex s_Bold = new Regex(@"\*\*(.+?)\*\*", RegexOptions.Compiled);
        static readonly Regex s_Italic = new Regex(@"(?<![\*\w])\*(?!\s)([^*\n]+?)\*(?![\*\w])", RegexOptions.Compiled);
        static readonly Regex s_Numbered = new Regex(@"^(\d+)[.)]\s+(.*)$", RegexOptions.Compiled);

        public MessageView(string markdown)
        {
            AddToClassList("ua-message");
            Render(markdown ?? string.Empty);
        }

        void Render(string markdown)
        {
            var lines = markdown.Replace("\r\n", "\n").Split('\n');
            var paragraph = new List<string>();
            bool inCode = false;
            var code = new StringBuilder();

            void FlushParagraph()
            {
                if (paragraph.Count == 0) return;
                Add(MakeText(string.Join("\n", paragraph), "ua-paragraph"));
                paragraph.Clear();
            }

            foreach (var raw in lines)
            {
                var line = raw.TrimEnd();
                if (line.TrimStart().StartsWith("```"))
                {
                    if (inCode)
                    {
                        var block = new Label(code.ToString().TrimEnd('\n')) { enableRichText = false };
                        block.AddToClassList("ua-code-block");
                        MakeSelectable(block);
                        Add(block);
                        code.Length = 0;
                        inCode = false;
                    }
                    else
                    {
                        FlushParagraph();
                        inCode = true;
                    }
                    continue;
                }
                if (inCode) { code.Append(raw).Append('\n'); continue; }

                var trimmed = line.TrimStart();
                if (trimmed.Length == 0) { FlushParagraph(); continue; }

                if (trimmed.StartsWith("#"))
                {
                    FlushParagraph();
                    Add(MakeText(trimmed.TrimStart('#').Trim(), "ua-heading"));
                    continue;
                }
                if (trimmed.StartsWith("- ") || trimmed.StartsWith("* ") || trimmed.StartsWith("• "))
                {
                    FlushParagraph();
                    Add(MakeListItem("•", trimmed.Substring(2), line.Length - trimmed.Length));
                    continue;
                }
                var m = s_Numbered.Match(trimmed);
                if (m.Success)
                {
                    FlushParagraph();
                    Add(MakeListItem(m.Groups[1].Value + ".", m.Groups[2].Value, line.Length - trimmed.Length));
                    continue;
                }
                if (trimmed == "---" || trimmed == "***") { FlushParagraph(); continue; }
                paragraph.Add(trimmed);
            }
            if (inCode && code.Length > 0)
            {
                var block = new Label(code.ToString().TrimEnd('\n')) { enableRichText = false };
                block.AddToClassList("ua-code-block");
                Add(block);
            }
            FlushParagraph();
            AddChips(markdown);
        }

        VisualElement MakeListItem(string marker, string text, int indent)
        {
            var row = new VisualElement();
            row.AddToClassList("ua-list-item");
            row.style.marginLeft = Mathf.Min(indent, 8) * 6;
            var bullet = new Label(marker);
            bullet.AddToClassList("ua-list-marker");
            row.Add(bullet);
            var label = MakeText(text, "ua-list-text");
            row.Add(label);
            return row;
        }

        static Label MakeText(string text, string cls)
        {
            var label = new Label(ToRichText(text)) { enableRichText = true };
            label.AddToClassList(cls);
            MakeSelectable(label);
            return label;
        }

        static void MakeSelectable(Label label)
        {
            label.selection.isSelectable = true;
        }

        /// <summary>Converts inline Markdown to Unity rich text, escaping everything else.</summary>
        public static string ToRichText(string text)
        {
            var codeColor = EditorGUIUtility.isProSkin ? "#E6B673" : "#8A4B00";
            var sb = new StringBuilder();
            int last = 0;
            foreach (Match m in s_InlineCode.Matches(text))
            {
                sb.Append(Emphasis(Escape(text.Substring(last, m.Index - last))));
                sb.Append("<color=").Append(codeColor).Append('>').Append(Escape(m.Groups[1].Value)).Append("</color>");
                last = m.Index + m.Length;
            }
            sb.Append(Emphasis(Escape(text.Substring(last))));
            return sb.ToString();
        }

        static string Emphasis(string escaped)
        {
            escaped = s_Bold.Replace(escaped, "<b>$1</b>");
            escaped = s_Italic.Replace(escaped, "<i>$1</i>");
            return escaped;
        }

        /// <summary>Neutralises rich-text tags in model output by putting a zero-width space after every &lt;.</summary>
        public static string Escape(string s) => string.IsNullOrEmpty(s) ? s : s.Replace("<", "<\u200B");

        void AddChips(string markdown)
        {
            var paths = FindPaths(markdown);
            if (paths.Count == 0) return;
            var row = new VisualElement();
            row.AddToClassList("ua-chips");
            foreach (var p in paths)
            {
                var path = p;
                var name = path.TrimEnd('/');
                int slash = name.LastIndexOf('/');
                if (slash >= 0) name = name.Substring(slash + 1);
                var chip = new Button(() => EditorLinks.Open(path)) { text = "Show " + name, tooltip = path };
                chip.AddToClassList("ua-chip");
                row.Add(chip);
            }
            Add(row);
        }

        /// <summary>Asset paths anywhere in the text, plus `Scene/Object/Child` hierarchy paths in inline code.</summary>
        public static List<string> FindPaths(string markdown)
        {
            var result = new List<string>();
            void Add(string p)
            {
                p = p.TrimEnd('.', ',', ';', ':', '!', '?', '\'', '"');
                if (p.Length > 0 && !result.Contains(p) && result.Count < MaxChips) result.Add(p);
            }
            foreach (Match m in s_AssetPath.Matches(markdown)) Add(m.Value);
            foreach (Match m in s_InlineCode.Matches(markdown))
            {
                var v = m.Groups[1].Value.Trim();
                if (v.StartsWith("Assets/") || v.StartsWith("Packages/")) continue; // already handled
                if (v.Contains("/") && !v.Contains(" ") && !v.Contains("://") && !v.StartsWith("/") && !v.Contains("\\") && v.IndexOf('.') < 0)
                    Add(v);
            }
            return result;
        }
    }

    /// <summary>Selects and pings assets or scene objects by path.</summary>
    public static class EditorLinks
    {
        public static bool Open(string path)
        {
            if (path.StartsWith("Assets/") || path.StartsWith("Packages/"))
            {
                var obj = AssetDatabase.LoadMainAssetAtPath(path.TrimEnd('/'));
                if (obj != null)
                {
                    Selection.activeObject = obj;
                    EditorGUIUtility.PingObject(obj);
                    return true;
                }
                return false;
            }

            var go = FindGameObject(path);
            if (go != null)
            {
                Selection.activeGameObject = go;
                EditorGUIUtility.PingObject(go);
                return true;
            }
            return false;
        }

        public static GameObject FindGameObject(string hierarchyPath)
        {
            var parts = hierarchyPath.Trim('/').Split(new[] { '/' }, 2);
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                // With a leading scene name...
                if (parts.Length == 2 && parts[0] == scene.name)
                {
                    var found = FindInScene(scene, parts[1]);
                    if (found != null) return found;
                }
                // ...or without one.
                var direct = FindInScene(scene, hierarchyPath.Trim('/'));
                if (direct != null) return direct;
            }
            return null;
        }

        static GameObject FindInScene(Scene scene, string path)
        {
            var split = path.Split(new[] { '/' }, 2);
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name != split[0]) continue;
                if (split.Length == 1) return root;
                var child = root.transform.Find(split[1]);
                if (child != null) return child.gameObject;
            }
            return null;
        }
    }
}
