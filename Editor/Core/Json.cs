using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace UnityAgent
{
    /// <summary>
    /// Small, dependency-free JSON reader/writer. Objects become
    /// <see cref="Dictionary{TKey,TValue}"/> (string, object), arrays become
    /// <see cref="List{T}"/> (object), numbers become double, plus string, bool and null.
    /// </summary>
    public static class Json
    {
        public static object Parse(string text)
        {
            if (text == null) throw new FormatException("null JSON");
            var p = new Parser(text);
            p.SkipWs();
            var v = p.ReadValue();
            p.SkipWs();
            if (!p.End) throw new FormatException("Trailing characters in JSON at " + p.Pos);
            return v;
        }

        public static bool TryParse(string text, out object value)
        {
            try { value = Parse(text); return true; }
            catch (Exception) { value = null; return false; }
        }

        // ---- typed access helpers ----

        public static Dictionary<string, object> Obj(object o, string key) =>
            (o as Dictionary<string, object>) != null && ((Dictionary<string, object>)o).TryGetValue(key, out var v) ? v as Dictionary<string, object> : null;

        public static List<object> Arr(object o, string key) =>
            (o as Dictionary<string, object>) != null && ((Dictionary<string, object>)o).TryGetValue(key, out var v) ? v as List<object> : null;

        public static string Str(object o, string key)
        {
            if (o is Dictionary<string, object> d && d.TryGetValue(key, out var v) && v != null)
                return v as string ?? Convert.ToString(v, CultureInfo.InvariantCulture);
            return null;
        }

        public static bool Bool(object o, string key, bool fallback = false) =>
            o is Dictionary<string, object> d && d.TryGetValue(key, out var v) && v is bool b ? b : fallback;

        public static double? Num(object o, string key) =>
            o is Dictionary<string, object> d && d.TryGetValue(key, out var v) && v is double n ? n : (double?)null;

        // ---- writer ----

        public static string Serialize(object value, bool pretty = false)
        {
            var sb = new StringBuilder();
            Write(sb, value, pretty, 0);
            return sb.ToString();
        }

        static void Write(StringBuilder sb, object v, bool pretty, int depth)
        {
            switch (v)
            {
                case null: sb.Append("null"); break;
                case string s: WriteString(sb, s); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case double d: sb.Append(d.ToString("R", CultureInfo.InvariantCulture)); break;
                case float f: sb.Append(f.ToString("R", CultureInfo.InvariantCulture)); break;
                case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); break;
                case long l: sb.Append(l.ToString(CultureInfo.InvariantCulture)); break;
                case IDictionary<string, object> dict:
                {
                    sb.Append('{');
                    bool first = true;
                    foreach (var kv in dict)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        if (pretty) NewLine(sb, depth + 1);
                        WriteString(sb, kv.Key);
                        sb.Append(pretty ? ": " : ":");
                        Write(sb, kv.Value, pretty, depth + 1);
                    }
                    if (pretty && !first) NewLine(sb, depth);
                    sb.Append('}');
                    break;
                }
                case System.Collections.IEnumerable list:
                {
                    sb.Append('[');
                    bool first = true;
                    foreach (var item in list)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        if (pretty) NewLine(sb, depth + 1);
                        Write(sb, item, pretty, depth + 1);
                    }
                    if (pretty && !first) NewLine(sb, depth);
                    sb.Append(']');
                    break;
                }
                default: WriteString(sb, Convert.ToString(v, CultureInfo.InvariantCulture)); break;
            }
        }

        static void NewLine(StringBuilder sb, int depth)
        {
            sb.Append('\n');
            sb.Append(' ', depth * 2);
        }

        public static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        sealed class Parser
        {
            readonly string m_S;
            int m_I;
            int m_Depth;

            public Parser(string s) { m_S = s; }
            public bool End => m_I >= m_S.Length;
            public int Pos => m_I;

            public void SkipWs()
            {
                while (m_I < m_S.Length && char.IsWhiteSpace(m_S[m_I])) m_I++;
            }

            public object ReadValue()
            {
                SkipWs();
                if (End) throw new FormatException("Unexpected end of JSON");
                char c = m_S[m_I];
                switch (c)
                {
                    case '{': return ReadObject();
                    case '[': return ReadArray();
                    case '"': return ReadString();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber();
                        throw new FormatException("Unexpected character '" + c + "' at " + m_I);
                }
            }

            void Expect(string word)
            {
                if (string.CompareOrdinal(m_S, m_I, word, 0, word.Length) != 0)
                    throw new FormatException("Expected " + word + " at " + m_I);
                m_I += word.Length;
            }

            Dictionary<string, object> ReadObject()
            {
                if (++m_Depth > 256) throw new FormatException("JSON nested too deeply");
                var d = new Dictionary<string, object>();
                m_I++; // {
                SkipWs();
                if (!End && m_S[m_I] == '}') { m_I++; m_Depth--; return d; }
                while (true)
                {
                    SkipWs();
                    if (End || m_S[m_I] != '"') throw new FormatException("Expected property name at " + m_I);
                    var key = ReadString();
                    SkipWs();
                    if (End || m_S[m_I] != ':') throw new FormatException("Expected ':' at " + m_I);
                    m_I++;
                    d[key] = ReadValue();
                    SkipWs();
                    if (End) throw new FormatException("Unterminated object");
                    if (m_S[m_I] == ',') { m_I++; continue; }
                    if (m_S[m_I] == '}') { m_I++; break; }
                    throw new FormatException("Expected ',' or '}' at " + m_I);
                }
                m_Depth--;
                return d;
            }

            List<object> ReadArray()
            {
                if (++m_Depth > 256) throw new FormatException("JSON nested too deeply");
                var list = new List<object>();
                m_I++; // [
                SkipWs();
                if (!End && m_S[m_I] == ']') { m_I++; m_Depth--; return list; }
                while (true)
                {
                    list.Add(ReadValue());
                    SkipWs();
                    if (End) throw new FormatException("Unterminated array");
                    if (m_S[m_I] == ',') { m_I++; continue; }
                    if (m_S[m_I] == ']') { m_I++; break; }
                    throw new FormatException("Expected ',' or ']' at " + m_I);
                }
                m_Depth--;
                return list;
            }

            string ReadString()
            {
                m_I++; // opening quote
                var sb = new StringBuilder();
                while (true)
                {
                    if (End) throw new FormatException("Unterminated string");
                    char c = m_S[m_I++];
                    if (c == '"') break;
                    if (c != '\\') { sb.Append(c); continue; }
                    if (End) throw new FormatException("Unterminated escape");
                    char e = m_S[m_I++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (m_I + 4 > m_S.Length) throw new FormatException("Bad unicode escape");
                            sb.Append((char)int.Parse(m_S.Substring(m_I, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            m_I += 4;
                            break;
                        default: throw new FormatException("Bad escape \\" + e);
                    }
                }
                return sb.ToString();
            }

            double ReadNumber()
            {
                int start = m_I;
                while (m_I < m_S.Length && "+-0123456789.eE".IndexOf(m_S[m_I]) >= 0) m_I++;
                return double.Parse(m_S.Substring(start, m_I - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }
    }
}
