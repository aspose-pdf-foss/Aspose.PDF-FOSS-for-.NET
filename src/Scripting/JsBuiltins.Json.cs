using System.Globalization;
using System.Text;

namespace Aspose.Pdf.Scripting;

// JSON.parse and JSON.stringify.
internal sealed partial class JsEngine
{
    /// <summary>Arrays and objects one inside another that JSON.parse reads.</summary>
    private const int MaxJsonDepth = 512;

    /// <summary>The widest indent JSON.stringify writes.</summary>
    private const int MaxJsonIndent = 10;

    private void InstallJson()
    {
        var json = NewObject();
        Global.DefineHidden("JSON", json);
        Method(json, "parse", 2, JsonParse);
        Method(json, "stringify", 3, JsonStringify);
    }

    private object? JsonParse(object? thisValue, object?[] args)
    {
        var reader = new JsonReader(this, ToString(Arg(args, 0)));
        var value = reader.ReadDocument();
        if (Arg(args, 1) is not JsFunction reviver) return value;
        var root = NewObject();
        root.SetOwn("", value);
        return Revive(root, "", reviver);
    }

    private object? Revive(JsObject holder, string key, JsFunction reviver)
    {
        var value = holder.Get(key);
        if (value is JsObject o)
        {
            foreach (var k in o.OwnKeys().ToList())
            {
                var revived = Revive(o, k, reviver);
                if (revived is JsUndefined) o.DeleteOwn(k);
                else o.SetOwn(k, revived);
            }
        }
        return reviver.Call(holder, new[] { key, value });
    }

    /// <summary>A strict JSON reader: the grammar of RFC 8259, nothing more.</summary>
    private sealed class JsonReader
    {
        private readonly JsEngine _engine;
        private readonly string _s;
        private int _i;
        private int _depth;

        public JsonReader(JsEngine engine, string s)
        {
            _engine = engine;
            _s = s;
        }

        public object? ReadDocument()
        {
            var value = ReadValue();
            SkipSpace();
            if (_i < _s.Length) throw Error();
            return value;
        }

        private JsThrowException Error() => _engine.SyntaxError(_i < _s.Length
            ? "Unexpected token " + _s[_i] + " in JSON at position " + _i
            : "Unexpected end of JSON input");

        private void SkipSpace()
        {
            while (_i < _s.Length && _s[_i] is ' ' or '\t' or '\n' or '\r') _i++;
        }

        private object? ReadValue()
        {
            SkipSpace();
            if (_i >= _s.Length) throw Error();
            switch (_s[_i])
            {
                case '{': return ReadObject();
                case '[': return ReadArray();
                case '"': return ReadString();
                case 't': return ReadWord("true", true);
                case 'f': return ReadWord("false", false);
                case 'n': return ReadWord("null", null);
                default: return ReadNumber();
            }
        }

        private object? ReadWord(string word, object? value)
        {
            if (string.CompareOrdinal(_s, _i, word, 0, word.Length) != 0) throw Error();
            _i += word.Length;
            return value;
        }

        private object? ReadNumber()
        {
            int start = _i;
            if (_i < _s.Length && _s[_i] == '-') _i++;
            if (_i < _s.Length && _s[_i] == '0') _i++;
            else if (_i < _s.Length && _s[_i] is >= '1' and <= '9') SkipDigits();
            else throw Error();
            if (_i < _s.Length && _s[_i] == '.')
            {
                _i++;
                if (!(_i < _s.Length && char.IsDigit(_s[_i]))) throw Error();
                SkipDigits();
            }
            if (_i < _s.Length && _s[_i] is 'e' or 'E')
            {
                _i++;
                if (_i < _s.Length && _s[_i] is '+' or '-') _i++;
                if (!(_i < _s.Length && char.IsDigit(_s[_i]))) throw Error();
                SkipDigits();
            }
            return ParseDecimal(_s.Substring(start, _i - start));
        }

        private void SkipDigits()
        {
            while (_i < _s.Length && _s[_i] is >= '0' and <= '9') _i++;
        }

        private string ReadString()
        {
            _i++;
            var sb = new StringBuilder();
            while (true)
            {
                if (_i >= _s.Length || _s[_i] < ' ') throw Error();
                char c = _s[_i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (_i >= _s.Length) throw Error();
                char e = _s[_i++];
                switch (e)
                {
                    case '"' or '\\' or '/': sb.Append(e); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u' when _i + 4 <= _s.Length && TryHex(_s, _i, 4, out var unit): sb.Append((char)unit); _i += 4; break;
                    default: _i--; throw Error();
                }
            }
        }

        private void Descend()
        {
            if (++_depth > MaxJsonDepth) throw _engine.SyntaxError("JSON nests too deep");
        }

        private object? ReadArray()
        {
            _i++;
            Descend();
            var items = new List<object?>();
            SkipSpace();
            if (_i < _s.Length && _s[_i] == ']') { _i++; _depth--; return _engine.NewArrayOf(items); }
            while (true)
            {
                items.Add(ReadValue());
                SkipSpace();
                if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                if (_i < _s.Length && _s[_i] == ']') { _i++; _depth--; return _engine.NewArrayOf(items); }
                throw Error();
            }
        }

        private object? ReadObject()
        {
            _i++;
            Descend();
            var o = _engine.NewObject();
            SkipSpace();
            if (_i < _s.Length && _s[_i] == '}') { _i++; _depth--; return o; }
            while (true)
            {
                SkipSpace();
                if (_i >= _s.Length || _s[_i] != '"') throw Error();
                var key = ReadString();
                SkipSpace();
                if (_i >= _s.Length || _s[_i] != ':') throw Error();
                _i++;
                o.SetOwn(key, ReadValue());
                SkipSpace();
                if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                if (_i < _s.Length && _s[_i] == '}') { _i++; _depth--; return o; }
                throw Error();
            }
        }
    }

    // ---- stringify ----

    private sealed class JsonWriter
    {
        public JsFunction? Replacer;
        public List<string>? Keys;
        public string Gap = "";
        public readonly List<JsObject> Stack = new();
    }

    private object? JsonStringify(object? thisValue, object?[] args)
    {
        var writer = new JsonWriter();
        if (Arg(args, 1) is JsFunction f) writer.Replacer = f;
        else if (Arg(args, 1) is JsArray list) writer.Keys = list.Items.Where(x => x is string or double).Select(ToPropertyKey).Distinct().ToList();
        var space = Arg(args, 2) is JsPrimitiveObject boxed ? boxed.Primitive : Arg(args, 2);
        if (space is double n) writer.Gap = new string(' ', (int)Math.Max(Math.Min(n, MaxJsonIndent), 0));
        else if (space is string s) writer.Gap = s.Length > MaxJsonIndent ? s.Substring(0, MaxJsonIndent) : s;
        var root = NewObject();
        root.SetOwn("", Arg(args, 0));
        var sb = new StringBuilder();
        return SerializeProperty(writer, root, "", "", sb) ? sb.ToString() : JsUndefined.Value;
    }

    /// <summary>Writes one value; false when it writes nothing (undefined, a function).</summary>
    private bool SerializeProperty(JsonWriter w, JsObject holder, string key, string indent, StringBuilder sb)
    {
        var value = holder.Get(key);
        if (value is JsObject o && o.Get("toJSON") is JsFunction toJson) value = toJson.Call(value, new object?[] { key });
        if (w.Replacer is not null) value = w.Replacer.Call(holder, new[] { key, value });
        if (value is JsPrimitiveObject boxed) value = boxed.Primitive;
        switch (value)
        {
            case null: sb.Append("null"); return true;
            case bool b: sb.Append(b ? "true" : "false"); return true;
            case string s: Quote(s, sb); return true;
            case double d: sb.Append(IsFiniteNumber(d) ? NumberToString(d) : "null"); return true;
            case JsFunction or JsUndefined: return false;
            case JsArray array when array.IsArray: SerializeArray(w, array, indent, sb); return true;
            case JsObject obj: SerializeObject(w, obj, indent, sb); return true;
            default: return false;
        }
    }

    private void Enter(JsonWriter w, JsObject o)
    {
        if (w.Stack.Contains(o)) throw TypeError("Converting circular structure to JSON");
        if (w.Stack.Count >= MaxJsonDepth) throw RangeError("JSON nests too deep");
        w.Stack.Add(o);
    }

    private void SerializeArray(JsonWriter w, JsArray array, string indent, StringBuilder sb)
    {
        Enter(w, array);
        var inner = indent + w.Gap;
        sb.Append('[');
        for (int i = 0; i < array.Items.Count; i++)
        {
            if (i > 0) sb.Append(',');
            if (w.Gap.Length > 0) sb.Append('\n').Append(inner);
            if (!SerializeProperty(w, array, i.ToString(CultureInfo.InvariantCulture), inner, sb)) sb.Append("null");
            CheckStringLength(sb.Length);
        }
        if (w.Gap.Length > 0 && array.Items.Count > 0) sb.Append('\n').Append(indent);
        sb.Append(']');
        w.Stack.RemoveAt(w.Stack.Count - 1);
    }

    private void SerializeObject(JsonWriter w, JsObject o, string indent, StringBuilder sb)
    {
        Enter(w, o);
        var inner = indent + w.Gap;
        sb.Append('{');
        bool any = false;
        foreach (var key in (IEnumerable<string>?)w.Keys ?? o.OwnKeys().ToList())
        {
            int mark = sb.Length;
            if (any) sb.Append(',');
            if (w.Gap.Length > 0) sb.Append('\n').Append(inner);
            Quote(key, sb);
            sb.Append(w.Gap.Length > 0 ? ": " : ":");
            if (SerializeProperty(w, o, key, inner, sb)) any = true;
            else sb.Length = mark;
            CheckStringLength(sb.Length);
        }
        if (w.Gap.Length > 0 && any) sb.Append('\n').Append(indent);
        sb.Append('}');
        w.Stack.RemoveAt(w.Stack.Count - 1);
    }

    private static void Quote(string s, StringBuilder sb)
    {
        sb.Append('"');
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    bool lone = char.IsSurrogate(c) && !(char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                        && !(char.IsLowSurrogate(c) && i > 0 && char.IsHighSurrogate(s[i - 1]));
                    if (c < ' ' || lone) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }
}
