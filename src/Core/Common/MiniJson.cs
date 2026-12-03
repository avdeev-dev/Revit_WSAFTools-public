using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace VKiPT.Utilities
{
    /// <summary>
    /// Маленький разборщик и запись JSON: без внешних пакетов и без System.Text.Json,
    /// чтобы один и тот же код работал и в .NET Framework 4.8 (Revit 2024), и в .NET 8/10.
    /// Объект — Dictionary&lt;string, object&gt; (имена без учёта регистра), массив — List&lt;object&gt;,
    /// числа — double, значения — string/bool/null.
    /// </summary>
    internal static class MiniJson
    {
        // ------------------------------------------------------------ чтение

        public static object Parse(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            int i = 0;
            return ReadValue(s, ref i);
        }

        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static bool Match(string s, int i, string w)
        {
            if (i + w.Length > s.Length) return false;
            return string.CompareOrdinal(s, i, w, 0, w.Length) == 0;
        }

        static object ReadValue(string s, ref int i)
        {
            Ws(s, ref i);
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{') return ReadObject(s, ref i);
            if (c == '[') return ReadArray(s, ref i);
            if (c == '"') return ReadString(s, ref i);
            if (Match(s, i, "true")) { i += 4; return true; }
            if (Match(s, i, "false")) { i += 5; return false; }
            if (Match(s, i, "null")) { i += 4; return null; }
            return ReadNumber(s, ref i);
        }

        static Dictionary<string, object> ReadObject(string s, ref int i)
        {
            var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            i++;                                            // {
            while (i < s.Length)
            {
                Ws(s, ref i);
                if (i >= s.Length) break;
                char c = s[i];
                if (c == '}') { i++; break; }
                if (c == ',') { i++; continue; }
                if (c != '"') { i++; continue; }            // неожиданный символ — пропускаем, не падаем
                string k = ReadString(s, ref i);
                Ws(s, ref i);
                if (i < s.Length && s[i] == ':') i++;
                d[k] = ReadValue(s, ref i);
            }
            return d;
        }

        static List<object> ReadArray(string s, ref int i)
        {
            var list = new List<object>();
            i++;                                            // [
            while (i < s.Length)
            {
                Ws(s, ref i);
                if (i >= s.Length) break;
                char c = s[i];
                if (c == ']') { i++; break; }
                if (c == ',') { i++; continue; }
                list.Add(ReadValue(s, ref i));
            }
            return list;
        }

        static string ReadString(string s, ref int i)
        {
            var sb = new StringBuilder();
            i++;                                            // "
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') break;
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
                char e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (i + 4 <= s.Length)
                        {
                            int code;
                            if (int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                sb.Append((char)code);
                            i += 4;
                        }
                        break;
                    default: sb.Append(e); break;           // \" \\ \/ и прочее
                }
            }
            return sb.ToString();
        }

        static object ReadNumber(string s, ref int i)
        {
            int start = i;
            while (i < s.Length)
            {
                char c = s[i];
                if (char.IsDigit(c) || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E') i++;
                else break;
            }
            if (i == start) { i++; return null; }           // одиночный мусорный символ
            double d;
            return double.TryParse(s.Substring(start, i - start), NumberStyles.Any, CultureInfo.InvariantCulture, out d) ? (object)d : null;
        }

        // ------------------------------------------------------------ запись

        public static string Write(object v)
        {
            var sb = new StringBuilder();
            WriteValue(sb, v, 0);
            return sb.ToString();
        }

        static void WriteValue(StringBuilder sb, object v, int indent)
        {
            if (v == null) { sb.Append("null"); return; }
            if (v is string) { WriteString(sb, (string)v); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is int || v is long) { sb.Append(Convert.ToInt64(v).ToString(CultureInfo.InvariantCulture)); return; }
            if (v is double || v is float || v is decimal)
            {
                sb.Append(Convert.ToDouble(v).ToString("0.####", CultureInfo.InvariantCulture));
                return;
            }

            var dict = v as IDictionary;
            if (dict != null)
            {
                if (dict.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\r\n");
                bool first = true;
                foreach (DictionaryEntry e in dict)
                {
                    if (!first) sb.Append(",\r\n");
                    first = false;
                    Pad(sb, indent + 1);
                    WriteString(sb, Convert.ToString(e.Key));
                    sb.Append(": ");
                    WriteValue(sb, e.Value, indent + 1);
                }
                sb.Append("\r\n");
                Pad(sb, indent);
                sb.Append("}");
                return;
            }

            var list = v as IEnumerable;
            if (list != null)
            {
                if (v is IDictionary) { sb.Append("{}"); return; }
                var items = new List<object>();
                foreach (var x in list) items.Add(x);
                if (items.Count == 0) { sb.Append("[]"); return; }
                sb.Append("[\r\n");
                for (int i = 0; i < items.Count; i++)
                {
                    if (i > 0) sb.Append(",\r\n");
                    Pad(sb, indent + 1);
                    WriteValue(sb, items[i], indent + 1);
                }
                sb.Append("\r\n");
                Pad(sb, indent);
                sb.Append("]");
                return;
            }
            WriteString(sb, Convert.ToString(v));
        }

        static void Pad(StringBuilder sb, int indent) { sb.Append(' ', indent * 2); }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s ?? "")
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
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // ------------------------------------------------------------ удобные обёртки

        public static Dictionary<string, object> Obj(object o) { return o as Dictionary<string, object>; }
        public static List<object> Arr(object o) { return o as List<object>; }

        public static object Get(object o, string key)
        {
            var d = o as Dictionary<string, object>;
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }

        public static string Str(object o, string key, string def = "")
        {
            object v = Get(o, key);
            return v is string ? (string)v : def;
        }

        public static bool Bool(object o, string key, bool def)
        {
            object v = Get(o, key);
            if (v is bool) return (bool)v;
            if (v is string) return string.Equals((string)v, "true", StringComparison.OrdinalIgnoreCase);
            if (v is double) return (double)v != 0;
            return def;
        }

        public static List<string> Strings(object o, string key)
        {
            var res = new List<string>();
            var a = Arr(Get(o, key));
            if (a == null) return res;
            foreach (var x in a) if (x is string && ((string)x).Trim().Length > 0) res.Add(((string)x).Trim());
            return res;
        }

        public static List<object> AllStrings(IEnumerable<string> items)
        {
            var res = new List<object>();
            if (items != null) foreach (var s in items) if (!string.IsNullOrEmpty(s)) res.Add(s);
            return res;
        }
    }
}
