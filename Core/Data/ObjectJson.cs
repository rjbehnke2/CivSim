using System;
using System.Collections.Generic;
using System.Reflection;

namespace CivSim.Core.Data
{
    /// <summary>
    /// Plain objects to and from JSON by reflection (M14): every public instance field that is not readonly, by name in
    /// ordinal order (so the text is the same under Mono and .NET). Supported: bool, int, long, ulong, double, string,
    /// enums (by name), one- and two-level arrays of those, and nested plain classes (an InterventionPlan's Then).
    /// Reading sets only the fields the JSON names; unknown names are an error unless lenient (a newer save, an
    /// older build).
    /// </summary>
    public static class ObjectJson
    {
        public static FieldInfo[] Fields(Type t)
        {
            var list = new List<FieldInfo>();
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance)) if (!f.IsInitOnly) list.Add(f);
            list.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            return list.ToArray();
        }

        /// <summary>The object's fields; with defaults given, only those that differ from it.</summary>
        public static JsonValue Write(object o, object defaults = null)
        {
            if (o == null) return JsonValue.Null();
            var obj = JsonValue.Object();
            foreach (var f in Fields(o.GetType()))
            {
                var v = Value(f.GetValue(o), f.FieldType);
                if (defaults != null && v.ToString() == Value(f.GetValue(defaults), f.FieldType).ToString()) continue;
                obj.Set(f.Name, v);
            }
            return obj;
        }

        public static JsonValue Value(object v, Type t)
        {
            if (v == null) return JsonValue.Null();
            if (t == typeof(bool)) return JsonValue.Of((bool)v);
            if (t == typeof(int)) return JsonValue.Of((long)(int)v);
            if (t == typeof(long)) return JsonValue.Of((long)v);
            if (t == typeof(ulong)) return JsonValue.Of((ulong)v);
            if (t == typeof(double)) return JsonValue.Of((double)v);
            if (t == typeof(string)) return JsonValue.Of((string)v);
            if (t.IsEnum) return JsonValue.Of(v.ToString());
            if (t.IsArray)
            {
                var a = JsonValue.Array();
                var et = t.GetElementType();
                foreach (var e in (Array)v) a.Add(Value(e, et));
                return a;
            }
            if (t.IsClass) return Write(v);
            throw new NotSupportedException("ObjectJson: " + t.Name);
        }

        /// <summary>Sets the target's fields from the JSON object; returns the target.</summary>
        public static T Read<T>(JsonValue j, T target, bool lenient = false) where T : class
        {
            if (j == null || j.Kind == JsonKind.Null) return target;
            var fields = new Dictionary<string, FieldInfo>();
            foreach (var f in Fields(target.GetType())) fields[f.Name] = f;
            foreach (var kv in j.Fields)
            {
                if (!fields.TryGetValue(kv.Key, out var f))
                {
                    if (lenient) continue;
                    throw new FormatException("unknown field " + target.GetType().Name + "." + kv.Key);
                }
                f.SetValue(target, Parse(kv.Value, f.FieldType, lenient));
            }
            return target;
        }

        public static object Parse(JsonValue j, Type t, bool lenient = false)
        {
            if (j == null || j.Kind == JsonKind.Null) return t.IsValueType ? Activator.CreateInstance(t) : null;
            if (t == typeof(bool)) return j.AsBool();
            if (t == typeof(int)) return j.AsInt();
            if (t == typeof(long)) return j.AsLong();
            if (t == typeof(ulong)) return j.AsULong();
            if (t == typeof(double)) return j.AsDouble();
            if (t == typeof(string)) return j.AsString();
            if (t.IsEnum) return Enum.Parse(t, j.AsString());
            if (t.IsArray)
            {
                var et = t.GetElementType();
                var a = Array.CreateInstance(et, j.Items.Count);
                for (int i = 0; i < j.Items.Count; i++) a.SetValue(Parse(j.Items[i], et, lenient), i);
                return a;
            }
            if (t.IsClass) return Read(j, Activator.CreateInstance(t), lenient);
            throw new NotSupportedException("ObjectJson: " + t.Name);
        }
    }
}
