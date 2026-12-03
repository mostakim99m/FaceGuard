// Minimal JSON reader/writer (no dependencies) — objects become
// Dictionary<string, object>, arrays List<object>, numbers double.
// Keeps the same settings files the Python versions used.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Suite.Core
{
    public static class MiniJson
    {
        public static object Parse(string text)
        {
            var p = new Parser(text);
            p.SkipWs();
            object v = p.Value();
            p.SkipWs();
            if (!p.End) throw new FormatException("Trailing characters in JSON");
            return v;
        }

        public static string Serialize(object value, bool indent = true)
        {
            var sb = new StringBuilder();
            Write(sb, value, indent, 0);
            return sb.ToString();
        }

        // ── typed getters ────────────────────────────────────────────────
        public static Dictionary<string, object> Obj(object o) => o as Dictionary<string, object>;
        public static List<object> Arr(object o) => o as List<object>;

        public static double GetDouble(Dictionary<string, object> d, string key, double def)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v))
            {
                if (v is double x) return x;
                if (v is bool b) return b ? 1 : 0;
                if (v is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var y)) return y;
            }
            return def;
        }

        public static int GetInt(Dictionary<string, object> d, string key, int def) =>
            (int)Math.Round(GetDouble(d, key, def));

        public static bool GetBool(Dictionary<string, object> d, string key, bool def)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v))
            {
                if (v is bool b) return b;
                if (v is double x) return x != 0;
            }
            return def;
        }

        public static string GetString(Dictionary<string, object> d, string key, string def)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v is string s) return s;
            return def;
        }

        // ── writer ───────────────────────────────────────────────────────
        static void Write(StringBuilder sb, object v, bool indent, int level)
        {
            switch (v)
            {
                case null: sb.Append("null"); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case string s: WriteString(sb, s); break;
                case double d: sb.Append(FormatNumber(d)); break;
                case float f: sb.Append(FormatNumber(f)); break;
                case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); break;
                case long l: sb.Append(l.ToString(CultureInfo.InvariantCulture)); break;
                case Dictionary<string, object> obj:
                    {
                        if (obj.Count == 0) { sb.Append("{}"); break; }
                        sb.Append('{');
                        bool first = true;
                        foreach (var kv in obj)
                        {
                            if (!first) sb.Append(',');
                            first = false;
                            if (indent) { sb.Append('\n'); sb.Append(' ', (level + 1) * 2); }
                            WriteString(sb, kv.Key);
                            sb.Append(indent ? ": " : ":");
                            Write(sb, kv.Value, indent, level + 1);
                        }
                        if (indent) { sb.Append('\n'); sb.Append(' ', level * 2); }
                        sb.Append('}');
                        break;
                    }
                case System.Collections.IEnumerable list:
                    {
                        var items = new List<object>();
                        foreach (var x in list) items.Add(x);
                        if (items.Count == 0) { sb.Append("[]"); break; }
                        sb.Append('[');
                        for (int k = 0; k < items.Count; k++)
                        {
                            if (k > 0) sb.Append(',');
                            if (indent) { sb.Append('\n'); sb.Append(' ', (level + 1) * 2); }
                            Write(sb, items[k], indent, level + 1);
                        }
                        if (indent) { sb.Append('\n'); sb.Append(' ', level * 2); }
                        sb.Append(']');
                        break;
                    }
                default:
                    WriteString(sb, Convert.ToString(v, CultureInfo.InvariantCulture));
                    break;
            }
        }

        static string FormatNumber(double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) return "null";
            if (Math.Abs(d) < 1e15 && d == Math.Floor(d)) return ((long)d).ToString(CultureInfo.InvariantCulture);
            return d.ToString("R", CultureInfo.InvariantCulture);
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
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

        // ── parser ───────────────────────────────────────────────────────
        sealed class Parser
        {
            readonly string s;
            int i;
            public Parser(string text) { s = text ?? ""; i = 0; }
            public bool End => i >= s.Length;

            public void SkipWs()
            {
                while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            }

            char Peek() => i < s.Length ? s[i] : '\0';

            void Expect(char c)
            {
                if (Peek() != c) throw new FormatException($"Expected '{c}' at {i}");
                i++;
            }

            public object Value()
            {
                SkipWs();
                char c = Peek();
                if (c == '{') return ObjectValue();
                if (c == '[') return ArrayValue();
                if (c == '"') return StringValue();
                if (c == 't') { Literal("true"); return true; }
                if (c == 'f') { Literal("false"); return false; }
                if (c == 'n') { Literal("null"); return null; }
                if (c == 'N') { Literal("NaN"); return double.NaN; }          // Python json.dump quirk
                if (c == 'I') { Literal("Infinity"); return double.PositiveInfinity; }
                return NumberValue();
            }

            void Literal(string word)
            {
                if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0)
                    throw new FormatException($"Bad literal at {i}");
                i += word.Length;
            }

            Dictionary<string, object> ObjectValue()
            {
                var d = new Dictionary<string, object>();
                Expect('{');
                SkipWs();
                if (Peek() == '}') { i++; return d; }
                while (true)
                {
                    SkipWs();
                    string key = StringValue();
                    SkipWs();
                    Expect(':');
                    d[key] = Value();
                    SkipWs();
                    if (Peek() == ',') { i++; continue; }
                    Expect('}');
                    return d;
                }
            }

            List<object> ArrayValue()
            {
                var l = new List<object>();
                Expect('[');
                SkipWs();
                if (Peek() == ']') { i++; return l; }
                while (true)
                {
                    l.Add(Value());
                    SkipWs();
                    if (Peek() == ',') { i++; continue; }
                    Expect(']');
                    return l;
                }
            }

            string StringValue()
            {
                Expect('"');
                var sb = new StringBuilder();
                while (true)
                {
                    if (i >= s.Length) throw new FormatException("Unterminated string");
                    char c = s[i++];
                    if (c == '"') break;
                    if (c != '\\') { sb.Append(c); continue; }
                    if (i >= s.Length) throw new FormatException("Bad escape");
                    char e = s[i++];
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
                            if (i + 4 > s.Length) throw new FormatException("Bad \\u escape");
                            sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            i += 4;
                            break;
                        default: throw new FormatException("Bad escape");
                    }
                }
                return sb.ToString();
            }

            object NumberValue()
            {
                int start = i;
                if (Peek() == '-') i++;
                if (Peek() == 'I') { Literal("Infinity"); return double.NegativeInfinity; }
                while (i < s.Length && "0123456789+-.eE".IndexOf(s[i]) >= 0) i++;
                string num = s.Substring(start, i - start);
                if (num.Length == 0) throw new FormatException($"Unexpected character at {start}");
                return double.Parse(num, NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }
    }
}
