using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PartyWorld.Auth
{
    /// <summary>
    /// 작은 JSON 읽기/쓰기. Firebase·Firestore 응답처럼 모양이 정해지지 않은 JSON용
    /// (JsonUtility는 사전 형식을 못 다룬다).
    /// 객체 → Dictionary&lt;string, object&gt;, 배열 → List&lt;object&gt;, 정수 → long, 실수 → double.
    /// 잘못된 JSON이면 null.
    /// </summary>
    public static class MiniJson
    {
        const int MaxDepth = 64;

        public static object Parse(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            var p = new Parser(json);
            try
            {
                object v = p.Value(0);
                p.SkipWs();
                return p.AtEnd ? v : null;
            }
            catch (FormatException)
            {
                return null;
            }
        }

        public static Dictionary<string, object> ParseObject(string json) => Parse(json) as Dictionary<string, object>;

        public static string Serialize(object v)
        {
            var sb = new StringBuilder();
            Write(sb, v);
            return sb.ToString();
        }

        // ------------------------------------------------------------------ 값 꺼내기

        public static string Str(Dictionary<string, object> d, string key, string fallback = "")
        {
            if (d != null && d.TryGetValue(key, out object v) && v != null)
            {
                return v is string s ? s : Convert.ToString(v, CultureInfo.InvariantCulture);
            }
            return fallback;
        }

        public static long Long(Dictionary<string, object> d, string key, long fallback = 0)
        {
            if (d == null || !d.TryGetValue(key, out object v) || v == null) return fallback;
            switch (v)
            {
                case long l: return l;
                case int i: return i;
                case double x: return (long)x;
                case float fl: return (long)fl;
                case string s when long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long r): return r;
                default: return fallback;
            }
        }

        public static Dictionary<string, object> Obj(Dictionary<string, object> d, string key) =>
            d != null && d.TryGetValue(key, out object v) ? v as Dictionary<string, object> : null;

        // ------------------------------------------------------------------ 쓰기

        static void Write(StringBuilder sb, object v)
        {
            switch (v)
            {
                case null: sb.Append("null"); break;
                case string s: WriteString(sb, s); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); break;
                case long l: sb.Append(l.ToString(CultureInfo.InvariantCulture)); break;
                case float f: sb.Append(((double)f).ToString("R", CultureInfo.InvariantCulture)); break;
                case double d: sb.Append(d.ToString("R", CultureInfo.InvariantCulture)); break;
                case IDictionary<string, object> map:
                    sb.Append('{');
                    bool first = true;
                    foreach (var kv in map)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        WriteString(sb, kv.Key);
                        sb.Append(':');
                        Write(sb, kv.Value);
                    }
                    sb.Append('}');
                    break;
                case System.Collections.IEnumerable list:
                    sb.Append('[');
                    bool f1 = true;
                    foreach (object item in list)
                    {
                        if (!f1) sb.Append(',');
                        f1 = false;
                        Write(sb, item);
                    }
                    sb.Append(']');
                    break;
                default: WriteString(sb, Convert.ToString(v, CultureInfo.InvariantCulture)); break;
            }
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
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // ------------------------------------------------------------------ 읽기

        class Parser
        {
            readonly string _s;
            int _i;

            public Parser(string s) { _s = s; }

            public bool AtEnd => _i >= _s.Length;

            public void SkipWs()
            {
                while (_i < _s.Length && (_s[_i] == ' ' || _s[_i] == '\t' || _s[_i] == '\n' || _s[_i] == '\r')) _i++;
            }

            char Peek()
            {
                if (_i >= _s.Length) throw new FormatException("end");
                return _s[_i];
            }

            void Expect(string word)
            {
                if (string.CompareOrdinal(_s, _i, word, 0, word.Length) != 0) throw new FormatException(word);
                _i += word.Length;
            }

            public object Value(int depth)
            {
                if (depth > MaxDepth) throw new FormatException("depth");
                SkipWs();
                char c = Peek();
                switch (c)
                {
                    case '{': return ObjectValue(depth);
                    case '[': return ArrayValue(depth);
                    case '"': return StringValue();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    default: return NumberValue();
                }
            }

            Dictionary<string, object> ObjectValue(int depth)
            {
                var d = new Dictionary<string, object>();
                _i++;
                SkipWs();
                if (Peek() == '}')
                {
                    _i++;
                    return d;
                }
                while (true)
                {
                    SkipWs();
                    if (Peek() != '"') throw new FormatException("key");
                    string k = StringValue();
                    SkipWs();
                    if (Peek() != ':') throw new FormatException(":");
                    _i++;
                    d[k] = Value(depth + 1);
                    SkipWs();
                    char c = Peek();
                    _i++;
                    if (c == '}') return d;
                    if (c != ',') throw new FormatException(",");
                }
            }

            List<object> ArrayValue(int depth)
            {
                var list = new List<object>();
                _i++;
                SkipWs();
                if (Peek() == ']')
                {
                    _i++;
                    return list;
                }
                while (true)
                {
                    list.Add(Value(depth + 1));
                    SkipWs();
                    char c = Peek();
                    _i++;
                    if (c == ']') return list;
                    if (c != ',') throw new FormatException(",");
                }
            }

            string StringValue()
            {
                _i++;
                var sb = new StringBuilder();
                while (true)
                {
                    char c = Peek();
                    _i++;
                    if (c == '"') return sb.ToString();
                    if (c != '\\')
                    {
                        sb.Append(c);
                        continue;
                    }
                    char e = Peek();
                    _i++;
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
                            if (_i + 4 > _s.Length) throw new FormatException("\\u");
                            sb.Append((char)int.Parse(_s.Substring(_i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            _i += 4;
                            break;
                        default: throw new FormatException("escape");
                    }
                }
            }

            object NumberValue()
            {
                int start = _i;
                while (_i < _s.Length && "+-0123456789.eE".IndexOf(_s[_i]) >= 0) _i++;
                string n = _s.Substring(start, _i - start);
                if (n.Length == 0) throw new FormatException("value");
                if (n.IndexOfAny(new[] { '.', 'e', 'E' }) < 0 && long.TryParse(n, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l)) return l;
                if (double.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d;
                throw new FormatException("number");
            }
        }
    }
}
