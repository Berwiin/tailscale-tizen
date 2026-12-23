// A small stand-in for the parts of System.Text.Json.Nodes this app uses.
//
// JsonNode arrived in System.Text.Json 6.0. Tizen 6.5 runs .NET Core 3.1, whose
// shared framework already carries System.Text.Json 4.0; bundling a newer copy
// with the app risks an assembly version conflict at load time. These types
// keep the original namespace and names so Program.cs compiles unchanged.
using System.Collections;
using System.Collections.Generic;
using System.Globalization;

namespace System.Text.Json.Nodes
{
    abstract class JsonNode
    {
        public virtual JsonNode this[string key]
        {
            get => null;
            set => throw new InvalidOperationException("not a JSON object");
        }

        public virtual T GetValue<T>() => throw new InvalidOperationException("not a JSON value");

        internal abstract void Write(StringBuilder sb);

        public string ToJsonString()
        {
            var sb = new StringBuilder();
            Write(sb);
            return sb.ToString();
        }

        public static void WriteNode(StringBuilder sb, JsonNode n)
        {
            if (n == null) sb.Append("null"); else n.Write(sb);
        }

        public static implicit operator JsonNode(string s) => s == null ? null : new JsonValue(s);
        public static implicit operator JsonNode(bool b) => new JsonValue(b);
        public static implicit operator JsonNode(int i) => new JsonValue((double)i, i.ToString(CultureInfo.InvariantCulture));

        public static JsonNode Parse(string text) => new JsonParser(text).ParseDocument();
    }

    sealed class JsonValue : JsonNode
    {
        private readonly object _value;   // string, bool or double
        private readonly string _raw;     // number as written, so int64s survive

        public JsonValue(object value, string raw = null) { _value = value; _raw = raw; }

        public override T GetValue<T>()
        {
            if (_value is T t) return t;
            if (_raw != null && typeof(T) != typeof(string) && typeof(T) != typeof(bool))
                return (T)Convert.ChangeType(_raw, typeof(T), CultureInfo.InvariantCulture);
            throw new InvalidOperationException("JSON value is not a " + typeof(T).Name);
        }

        internal override void Write(StringBuilder sb)
        {
            if (_value is bool b) sb.Append(b ? "true" : "false");
            else if (_raw != null) sb.Append(_raw);
            else WriteString(sb, (string)_value);
        }

        internal static void WriteString(StringBuilder sb, string s)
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
    }

    sealed class JsonObject : JsonNode, IEnumerable<KeyValuePair<string, JsonNode>>
    {
        private readonly Dictionary<string, JsonNode> _items = new Dictionary<string, JsonNode>();

        public override JsonNode this[string key]
        {
            get => _items.TryGetValue(key, out var v) ? v : null;
            set => _items[key] = value;
        }

        public IEnumerator<KeyValuePair<string, JsonNode>> GetEnumerator() => _items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();

        internal override void Write(StringBuilder sb)
        {
            sb.Append('{');
            bool first = true;
            foreach (var kv in _items)
            {
                if (!first) sb.Append(',');
                first = false;
                JsonValue.WriteString(sb, kv.Key);
                sb.Append(':');
                WriteNode(sb, kv.Value);
            }
            sb.Append('}');
        }
    }

    sealed class JsonArray : JsonNode, IEnumerable<JsonNode>
    {
        private readonly List<JsonNode> _items = new List<JsonNode>();

        public JsonArray(params JsonNode[] items) { _items.AddRange(items); }

        public void Add(JsonNode n) => _items.Add(n);
        public int Count => _items.Count;

        public IEnumerator<JsonNode> GetEnumerator() => _items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();

        internal override void Write(StringBuilder sb)
        {
            sb.Append('[');
            for (int i = 0; i < _items.Count; i++)
            {
                if (i > 0) sb.Append(',');
                WriteNode(sb, _items[i]);
            }
            sb.Append(']');
        }
    }

    sealed class JsonParser
    {
        private const int MaxDepth = 64;
        private readonly string _s;
        private int _i;

        public JsonParser(string s) { _s = s ?? ""; }

        public JsonNode ParseDocument()
        {
            var n = ParseNode(0);
            SkipSpace();
            if (_i != _s.Length) throw Error("trailing data");
            return n;
        }

        private JsonNode ParseNode(int depth)
        {
            if (depth > MaxDepth) throw Error("nested too deeply");
            SkipSpace();
            switch (Peek())
            {
                case '{': return ParseObject(depth);
                case '[': return ParseArray(depth);
                case '"': return new JsonValue(ParseString());
                case 't': Literal("true"); return new JsonValue(true);
                case 'f': Literal("false"); return new JsonValue(false);
                case 'n': Literal("null"); return null;
                default: return ParseNumber();
            }
        }

        private JsonObject ParseObject(int depth)
        {
            var o = new JsonObject();
            _i++;
            SkipSpace();
            if (Peek() == '}') { _i++; return o; }
            while (true)
            {
                SkipSpace();
                if (Peek() != '"') throw Error("expected a property name");
                string key = ParseString();
                SkipSpace();
                Expect(':');
                o[key] = ParseNode(depth + 1);
                SkipSpace();
                if (Peek() == ',') { _i++; continue; }
                Expect('}');
                return o;
            }
        }

        private JsonArray ParseArray(int depth)
        {
            var a = new JsonArray();
            _i++;
            SkipSpace();
            if (Peek() == ']') { _i++; return a; }
            while (true)
            {
                a.Add(ParseNode(depth + 1));
                SkipSpace();
                if (Peek() == ',') { _i++; continue; }
                Expect(']');
                return a;
            }
        }

        private string ParseString()
        {
            var sb = new StringBuilder();
            _i++;
            while (true)
            {
                char c = Next();
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                c = Next();
                switch (c)
                {
                    case '"': case '\\': case '/': sb.Append(c); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (_i + 4 > _s.Length || !ushort.TryParse(_s.Substring(_i, 4),
                                NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort u))
                            throw Error("bad \\u escape");
                        sb.Append((char)u);
                        _i += 4;
                        break;
                    default: throw Error("bad escape");
                }
            }
        }

        private JsonNode ParseNumber()
        {
            int start = _i;
            while (_i < _s.Length && "+-.eE0123456789".IndexOf(_s[_i]) >= 0) _i++;
            string raw = _s.Substring(start, _i - start);
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                throw Error("unexpected character");
            return new JsonValue(d, raw);
        }

        private void SkipSpace()
        {
            while (_i < _s.Length && (_s[_i] == ' ' || _s[_i] == '\t' || _s[_i] == '\n' || _s[_i] == '\r')) _i++;
        }

        private char Peek() => _i < _s.Length ? _s[_i] : throw Error("unexpected end");
        private char Next() => _i < _s.Length ? _s[_i++] : throw Error("unexpected end");
        private void Expect(char c) { if (Peek() != c) throw Error("expected '" + c + "'"); _i++; }

        private void Literal(string word)
        {
            if (string.CompareOrdinal(_s, _i, word, 0, word.Length) != 0) throw Error("unexpected token");
            _i += word.Length;
        }

        private FormatException Error(string why) => new FormatException("JSON: " + why + " at " + _i);
    }
}
