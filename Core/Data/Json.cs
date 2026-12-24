using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CivSim.Core.Data
{
    public enum JsonKind { Null, Bool, Number, String, Array, Object }

    /// <summary>
    /// A small JSON value (M14) for saves and data packs, with no dependencies (netstandard2.1, Unity and .NET alike).
    /// Numbers are kept as their text, so a double written with "R" reads back bit for bit and a ulong keeps all 64
    /// bits. Objects keep their keys in insertion order, so writing is deterministic.
    /// </summary>
    public sealed class JsonValue
    {
        public JsonKind Kind;
        public bool Bool;
        /// <summary>A number's text, or a string's value.</summary>
        public string Text;
        public readonly List<JsonValue> Items = new List<JsonValue>();
        public readonly List<KeyValuePair<string, JsonValue>> Fields = new List<KeyValuePair<string, JsonValue>>();

        public static JsonValue Null() { return new JsonValue { Kind = JsonKind.Null }; }
        public static JsonValue Of(bool b) { return new JsonValue { Kind = JsonKind.Bool, Bool = b }; }
        public static JsonValue Of(string s) { return s == null ? Null() : new JsonValue { Kind = JsonKind.String, Text = s }; }
        public static JsonValue Of(double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) return Of(d.ToString("R", CultureInfo.InvariantCulture)); // as a string: JSON has no NaN
            return new JsonValue { Kind = JsonKind.Number, Text = d.ToString("R", CultureInfo.InvariantCulture) };
        }
        public static JsonValue Of(long v) { return new JsonValue { Kind = JsonKind.Number, Text = v.ToString(CultureInfo.InvariantCulture) }; }
        public static JsonValue Of(ulong v) { return new JsonValue { Kind = JsonKind.Number, Text = v.ToString(CultureInfo.InvariantCulture) }; }
        public static JsonValue Array() { return new JsonValue { Kind = JsonKind.Array }; }
        public static JsonValue Object() { return new JsonValue { Kind = JsonKind.Object }; }

        public JsonValue Add(JsonValue v) { Items.Add(v); return this; }
        public JsonValue Set(string key, JsonValue v)
        {
            for (int i = 0; i < Fields.Count; i++) if (Fields[i].Key == key) { Fields[i] = new KeyValuePair<string, JsonValue>(key, v); return this; }
            Fields.Add(new KeyValuePair<string, JsonValue>(key, v));
            return this;
        }
        public JsonValue Get(string key)
        {
            foreach (var f in Fields) if (f.Key == key) return f.Value;
            return null;
        }
        public bool Has(string key) { return Get(key) != null; }

        public double AsDouble()
        {
            if (Kind == JsonKind.String || Kind == JsonKind.Number) return double.Parse(Text, NumberStyles.Float, CultureInfo.InvariantCulture);
            if (Kind == JsonKind.Bool) return Bool ? 1 : 0;
            throw new FormatException("not a number: " + Kind);
        }
        public long AsLong() { return Kind == JsonKind.Number && Text.IndexOfAny(new[] { '.', 'e', 'E' }) < 0 ? long.Parse(Text, CultureInfo.InvariantCulture) : (long)AsDouble(); }
        public int AsInt() { return checked((int)AsLong()); }
        public ulong AsULong() { return ulong.Parse(Text, CultureInfo.InvariantCulture); }
        public bool AsBool() { if (Kind != JsonKind.Bool) throw new FormatException("not a bool: " + Kind); return Bool; }
        public string AsString() { return Kind == JsonKind.Null ? null : Text; }

        // ---------- writing ----------

        public override string ToString() { return Write(false); }

        public string Write(bool indent)
        {
            var sb = new StringBuilder();
            Write(sb, indent ? 0 : -1);
            return sb.ToString();
        }

        private void Write(StringBuilder sb, int depth)
        {
            switch (Kind)
            {
                case JsonKind.Null: sb.Append("null"); break;
                case JsonKind.Bool: sb.Append(Bool ? "true" : "false"); break;
                case JsonKind.Number: sb.Append(Text); break;
                case JsonKind.String: Quote(sb, Text); break;
                case JsonKind.Array:
                    sb.Append('[');
                    for (int i = 0; i < Items.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        if (depth >= 0 && !Flat()) Line(sb, depth + 1);
                        Items[i].Write(sb, depth >= 0 ? depth + 1 : -1);
                    }
                    if (depth >= 0 && !Flat() && Items.Count > 0) Line(sb, depth);
                    sb.Append(']');
                    break;
                case JsonKind.Object:
                    sb.Append('{');
                    for (int i = 0; i < Fields.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        if (depth >= 0) Line(sb, depth + 1);
                        Quote(sb, Fields[i].Key);
                        sb.Append(depth >= 0 ? ": " : ":");
                        Fields[i].Value.Write(sb, depth >= 0 ? depth + 1 : -1);
                    }
                    if (depth >= 0 && Fields.Count > 0) Line(sb, depth);
                    sb.Append('}');
                    break;
            }
        }

        /// <summary>An array of plain values is written on one line.</summary>
        private bool Flat()
        {
            foreach (var v in Items) if (v.Kind == JsonKind.Array || v.Kind == JsonKind.Object) return false;
            return true;
        }

        private static void Line(StringBuilder sb, int depth) { sb.Append('\n'); sb.Append(' ', 2 * depth); }

        private static void Quote(StringBuilder sb, string s)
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

        // ---------- reading ----------

        public static JsonValue Parse(string text)
        {
            int i = 0;
            var v = ParseValue(text, ref i, 0);
            Skip(text, ref i);
            if (i != text.Length) throw new FormatException("JSON: unexpected text at " + i);
            return v;
        }

        /// <summary>How deep values may nest: far more than any save or pack needs, and far less than would overflow the
        /// stack, which ends the program where an error would only refuse the file.</summary>
        private const int MaxDepth = 200;

        private static void Skip(string t, ref int i) { while (i < t.Length && char.IsWhiteSpace(t[i])) i++; }

        private static JsonValue ParseValue(string t, ref int i, int depth)
        {
            if (depth > MaxDepth) throw new FormatException("JSON: nested too deeply at " + i);
            Skip(t, ref i);
            if (i >= t.Length) throw new FormatException("JSON: unexpected end");
            char c = t[i];
            if (c == '{')
            {
                var o = Object(); i++;
                Skip(t, ref i);
                if (i < t.Length && t[i] == '}') { i++; return o; }
                while (true)
                {
                    Skip(t, ref i);
                    string key = ParseString(t, ref i);
                    Skip(t, ref i);
                    Expect(t, ref i, ':');
                    o.Fields.Add(new KeyValuePair<string, JsonValue>(key, ParseValue(t, ref i, depth + 1)));
                    Skip(t, ref i);
                    if (i < t.Length && t[i] == ',') { i++; continue; }
                    Expect(t, ref i, '}');
                    return o;
                }
            }
            if (c == '[')
            {
                var a = Array(); i++;
                Skip(t, ref i);
                if (i < t.Length && t[i] == ']') { i++; return a; }
                while (true)
                {
                    a.Items.Add(ParseValue(t, ref i, depth + 1));
                    Skip(t, ref i);
                    if (i < t.Length && t[i] == ',') { i++; continue; }
                    Expect(t, ref i, ']');
                    return a;
                }
            }
            if (c == '"') return Of(ParseString(t, ref i));
            if (Word(t, ref i, "true")) return Of(true);
            if (Word(t, ref i, "false")) return Of(false);
            if (Word(t, ref i, "null")) return Null();
            int start = i;
            while (i < t.Length && (char.IsDigit(t[i]) || t[i] == '-' || t[i] == '+' || t[i] == '.' || t[i] == 'e' || t[i] == 'E')) i++;
            if (i == start) throw new FormatException("JSON: unexpected '" + c + "' at " + i);
            var num = t.Substring(start, i - start);
            double.Parse(num, NumberStyles.Float, CultureInfo.InvariantCulture); // validate
            return new JsonValue { Kind = JsonKind.Number, Text = num };
        }

        private static bool Word(string t, ref int i, string w)
        {
            if (string.CompareOrdinal(t, i, w, 0, w.Length) != 0) return false;
            i += w.Length; return true;
        }

        private static void Expect(string t, ref int i, char c)
        {
            if (i >= t.Length || t[i] != c) throw new FormatException("JSON: expected '" + c + "' at " + i);
            i++;
        }

        private static string ParseString(string t, ref int i)
        {
            Expect(t, ref i, '"');
            var sb = new StringBuilder();
            while (true)
            {
                if (i >= t.Length) throw new FormatException("JSON: unterminated string");
                char c = t[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= t.Length) throw new FormatException("JSON: unterminated string");
                char e = t[i++];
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
                        if (i + 4 > t.Length || !int.TryParse(t.Substring(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int code)) throw new FormatException("JSON: bad escape \\u at " + i);
                        sb.Append((char)code); i += 4; break;
                    default: throw new FormatException("JSON: bad escape \\" + e);
                }
            }
        }
    }
}
