using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace CivSim.Core.Save
{
    /// <summary>A snapshot that can't be written or read (another build's fields, another data pack, a damaged
    /// snapshot). Loading falls back to replaying the log from the start.</summary>
    public sealed class SnapshotException : Exception
    {
        public SnapshotException(string message) : base(message) { }
    }

    /// <summary>
    /// The object-graph codec behind snapshots (M16, DESIGN 6.27). It writes every instance field of every object
    /// reachable from a root, public or private, by reflection, so a snapshot can't forget a field that the state hash
    /// leaves out, and it needs no code per class. Rules:
    ///   - Objects keep their identity: each is written once and referred to by number after (cycles and sharing kept,
    ///     such as a chronicle event that is also a settlement's open famine, or a history shared by cohorts).
    ///   - Empty arrays are written by type and read as Array.Empty (no identity).
    ///   - Doubles and floats are written as their bits; integers as variable-length numbers; strings by value.
    ///   - List&lt;T&gt; keeps its order. Dictionary and HashSet keep their slot layout, holes and free list included,
    ///     because enumeration order depends on past removals and the state hash enumerates trade accords: a restored
    ///     dictionary enumerates, and goes on enumerating after further adds and removals, exactly as the original.
    ///   - External objects (the definitions and static tables of the data pack in force) are written as a number
    ///     into a list both sides build from the same pack.
    ///   - Each type's field list (names and declared types) is written in a table; reading refuses a snapshot whose
    ///     fields differ from this build's (SnapshotException). Only CivSim types, value tuples, arrays (rank 1 and 2),
    ///     List, Dictionary, HashSet, strings, enums and primitives may appear; anything else (a delegate, a system
    ///     class) is refused when writing.
    /// </summary>
    internal static class GraphCodec
    {
        internal enum Kind : byte { Bool, Byte, SByte, Char, Int16, UInt16, Int32, UInt32, Int64, UInt64, Single, Double, Enum, String, Array1, Array2, List, Dict, Set, Class, Struct, Nullable }

        internal sealed class Shape
        {
            public Type Type;
            public int Number; // of the shapes this process has built, from 0 (GraphWriter finds its type ids by it)
            public Kind Kind;
            public Kind Under; // an enum's underlying primitive
            public Type Elem, Key, Value; // arrays, lists and sets: Elem; dictionaries: Key, Value; nullables: Elem
            public FieldInfo[] Fields;
            public Type[] FieldTypes;
            public string Name;
            public string Schema; // for classes and structs: "name:type;..." in field order
            public MethodInfo Add, Remove, Contains;
            /// <summary>Writes the contents of an object of this type (after its tag, type and number), compiled on
            /// first use (GraphCompiler); null until then.</summary>
            public Action<GraphWriter, object> Body;
            public FieldInfo SlotEntries, SlotCount, SlotFree; // dictionaries and sets: found on first use (Holes)
            public bool SlotsLooked;
        }

        private static readonly Dictionary<Type, Shape> _shapes = new Dictionary<Type, Shape>();
        private static readonly object _lock = new object();

        public static Shape ShapeOf(Type t)
        {
            lock (_lock)
            {
                if (_shapes.TryGetValue(t, out var s)) return s;
                s = Build(t);
                s.Number = _shapes.Count;
                _shapes[t] = s;
                return s;
            }
        }

        private static Shape Build(Type t)
        {
            var s = new Shape { Type = t, Name = TypeName(t) };
            if (t == typeof(bool)) s.Kind = Kind.Bool;
            else if (t == typeof(byte)) s.Kind = Kind.Byte;
            else if (t == typeof(sbyte)) s.Kind = Kind.SByte;
            else if (t == typeof(char)) s.Kind = Kind.Char;
            else if (t == typeof(short)) s.Kind = Kind.Int16;
            else if (t == typeof(ushort)) s.Kind = Kind.UInt16;
            else if (t == typeof(int)) s.Kind = Kind.Int32;
            else if (t == typeof(uint)) s.Kind = Kind.UInt32;
            else if (t == typeof(long)) s.Kind = Kind.Int64;
            else if (t == typeof(ulong)) s.Kind = Kind.UInt64;
            else if (t == typeof(float)) s.Kind = Kind.Single;
            else if (t == typeof(double)) s.Kind = Kind.Double;
            else if (t == typeof(string)) s.Kind = Kind.String;
            else if (t.IsEnum) { s.Kind = Kind.Enum; s.Under = ShapeOf(Enum.GetUnderlyingType(t)).Kind; }
            else if (t.IsArray)
            {
                int rank = t.GetArrayRank();
                if (rank > 2) throw new SnapshotException("can't snapshot an array of rank " + rank + " (" + s.Name + ")");
                s.Kind = rank == 1 ? Kind.Array1 : Kind.Array2; s.Elem = t.GetElementType();
            }
            else if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Nullable<>)) { s.Kind = Kind.Nullable; s.Elem = t.GetGenericArguments()[0]; }
            else if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>)) { s.Kind = Kind.List; s.Elem = t.GetGenericArguments()[0]; }
            else if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            {
                s.Kind = Kind.Dict; var a = t.GetGenericArguments(); s.Key = a[0]; s.Value = a[1];
                s.Contains = t.GetMethod("ContainsKey");
            }
            else if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(HashSet<>))
            {
                s.Kind = Kind.Set; s.Elem = t.GetGenericArguments()[0];
                s.Add = t.GetMethod("Add", new[] { s.Elem }); s.Remove = t.GetMethod("Remove", new[] { s.Elem }); s.Contains = t.GetMethod("Contains", new[] { s.Elem });
            }
            else
            {
                bool ours = t.Assembly == typeof(GraphCodec).Assembly;
                bool tuple = t.IsValueType && t.IsGenericType && t.Namespace == "System" && t.Name.StartsWith("ValueTuple`", StringComparison.Ordinal);
                if (!ours && !tuple) throw new SnapshotException("can't snapshot a " + s.Name);
                if (typeof(Delegate).IsAssignableFrom(t)) throw new SnapshotException("can't snapshot a delegate (" + s.Name + ")");
                s.Kind = t.IsValueType ? Kind.Struct : Kind.Class;
                var fields = new List<FieldInfo>();
                // Base types first, then each type's own fields by name (reflection's order is not guaranteed).
                var chain = new List<Type>();
                for (var b = t; b != null && b != typeof(object) && b != typeof(ValueType); b = b.BaseType) chain.Insert(0, b);
                foreach (var b in chain)
                {
                    if (b != t && b.Assembly != typeof(GraphCodec).Assembly) throw new SnapshotException("can't snapshot a " + s.Name + " (its base " + TypeName(b) + ")");
                    var own = new List<FieldInfo>();
                    foreach (var f in b.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                        if (!f.IsNotSerialized) own.Add(f);
                    own.Sort((x, y) => string.CompareOrdinal(x.Name, y.Name));
                    fields.AddRange(own);
                }
                s.Fields = fields.ToArray();
                s.FieldTypes = new Type[s.Fields.Length];
                var sb = new StringBuilder();
                for (int i = 0; i < s.Fields.Length; i++)
                {
                    var ft = s.Fields[i].FieldType;
                    if (ft.IsPointer || ft == typeof(IntPtr) || ft == typeof(UIntPtr) || typeof(Delegate).IsAssignableFrom(ft))
                        throw new SnapshotException("can't snapshot field " + s.Fields[i].Name + " of " + s.Name + " (" + TypeName(ft) + ")");
                    s.FieldTypes[i] = ft;
                    sb.Append(s.Fields[i].Name).Append(':').Append(TypeName(ft)).Append(';');
                }
                s.Schema = sb.ToString();
            }
            return s;
        }

        // ---------- type names, the same on .NET and Mono ----------

        public static string TypeName(Type t)
        {
            if (t.IsArray) return TypeName(t.GetElementType()) + (t.GetArrayRank() == 1 ? "[]" : "[" + new string(',', t.GetArrayRank() - 1) + "]");
            if (t.IsGenericType && !t.IsGenericTypeDefinition)
            {
                var args = t.GetGenericArguments();
                var sb = new StringBuilder(t.GetGenericTypeDefinition().FullName).Append('<');
                for (int i = 0; i < args.Length; i++) { if (i > 0) sb.Append(','); sb.Append(TypeName(args[i])); }
                return sb.Append('>').ToString();
            }
            return t.FullName;
        }

        private static readonly Dictionary<string, Type> _byName = new Dictionary<string, Type>();
        private static Assembly[] _assemblies;

        public static Type Resolve(string name)
        {
            lock (_lock)
            {
                if (_byName.TryGetValue(name, out var t)) return t;
                t = ResolveUncached(name);
                _byName[name] = t;
                return t;
            }
        }

        private static Type ResolveUncached(string name)
        {
            if (name.EndsWith("[]", StringComparison.Ordinal)) return Resolve(name.Substring(0, name.Length - 2)).MakeArrayType();
            if (name.EndsWith("[,]", StringComparison.Ordinal)) return Resolve(name.Substring(0, name.Length - 3)).MakeArrayType(2);
            int lt = name.IndexOf('<');
            if (lt >= 0)
            {
                var def = Find(name.Substring(0, lt));
                var args = new List<Type>();
                int depth = 0, start = lt + 1;
                for (int i = lt + 1; i < name.Length - 1; i++)
                {
                    char c = name[i];
                    if (c == '<') depth++;
                    else if (c == '>') depth--;
                    else if (c == ',' && depth == 0) { args.Add(Resolve(name.Substring(start, i - start))); start = i + 1; }
                }
                args.Add(Resolve(name.Substring(start, name.Length - 1 - start)));
                return def.MakeGenericType(args.ToArray());
            }
            return Find(name);
        }

        private static Type Find(string fullName)
        {
            if (_assemblies == null)
            {
                var list = new List<Assembly>();
                foreach (var a in new[] { typeof(GraphCodec).Assembly, typeof(object).Assembly, typeof(List<>).Assembly, typeof(HashSet<>).Assembly, typeof(Dictionary<,>).Assembly, typeof(ValueTuple).Assembly })
                    if (!list.Contains(a)) list.Add(a);
                _assemblies = list.ToArray();
            }
            foreach (var a in _assemblies) { var t = a.GetType(fullName, false); if (t != null) return t; }
            throw new SnapshotException("this build has no type " + fullName);
        }

        // ---------- dictionaries and sets: their slot layout ----------

        /// <summary>A dictionary's or set's slots in order (enumeration order is slot order): for each, whether it is a
        /// hole, and for holes the order in which adds will fill them (0 first: the head of the free list). Read from
        /// the collection's private fields: .NET Core's (_entries, _count, _freeList, the free list's links encoded
        /// from StartOfFreeList, -3) or the reference source's (entries / m_slots, count / m_lastIndex, freeList /
        /// m_freeList). Refuses a layout it doesn't know.</summary>
        public static int[] Holes(object coll, out int slots)
        {
            var t = coll.GetType();
            var shape = ShapeOf(t);
            if (!shape.SlotsLooked)
            {
                shape.SlotEntries = Field(t, "_entries", "entries", "_slots", "m_slots");
                shape.SlotCount = Field(t, "_lastIndex", "m_lastIndex", "_count", "count");
                shape.SlotFree = Field(t, "_freeList", "freeList", "m_freeList");
                shape.SlotsLooked = true;
            }
            var entriesF = shape.SlotEntries; var countF = shape.SlotCount; var freeF = shape.SlotFree;
            if (entriesF == null || countF == null || freeF == null) throw new SnapshotException("this runtime's " + TypeName(t) + " has a layout snapshots don't know");
            var entries = (Array)entriesF.GetValue(coll);
            slots = entries == null ? 0 : (int)countF.GetValue(coll);
            var fill = new int[slots];
            for (int i = 0; i < slots; i++) fill[i] = -1;
            if (slots == 0) return fill;
            // .NET Core 3+ encodes a free entry's link as StartOfFreeList (-3) minus the next free index, so its links
            // are -2 or less; the reference source keeps the index itself (-1 ends the list). Either is read.
            var startF = t.GetField("StartOfFreeList", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            int start = startF != null ? Convert.ToInt32(startF.GetValue(null)) : -3;
            var et = entries.GetType().GetElementType();
            var nextF = et.GetField("next", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) ?? et.GetField("Next", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (nextF == null) throw new SnapshotException("this runtime's " + TypeName(t) + " has entries snapshots don't know");
            int at = (int)freeF.GetValue(coll), order = 0;
            while (at >= 0)
            {
                if (at >= slots || fill[at] >= 0) throw new SnapshotException("a " + TypeName(t) + " with a free list snapshots can't follow");
                fill[at] = order++;
                int next = (int)nextF.GetValue(entries.GetValue(at));
                at = next <= -2 ? start - next : next;
            }
            return fill;
        }

        private static FieldInfo Field(Type t, params string[] names)
        {
            foreach (var n in names)
            {
                var f = t.GetField(n, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (f != null) return f;
            }
            return null;
        }

        /// <summary>Keys not among `used`, for holes being rebuilt (integer keys only).</summary>
        public static object[] Dummies(Type key, HashSet<object> used, int n)
        {
            var d = new object[n];
            if (n == 0) return d;
            bool unsigned = key == typeof(byte) || key == typeof(ushort) || key == typeof(uint) || key == typeof(ulong) || key == typeof(char);
            bool signed = key == typeof(sbyte) || key == typeof(short) || key == typeof(int) || key == typeof(long);
            if (!signed && !unsigned) throw new SnapshotException("can't rebuild the holes of a collection keyed by " + TypeName(key));
            int k = 0;
            for (long i = 0; k < n; i++)
            {
                object v;
                if (signed)
                {
                    long min = key == typeof(sbyte) ? sbyte.MinValue : key == typeof(short) ? short.MinValue : key == typeof(int) ? int.MinValue : long.MinValue;
                    v = Convert.ChangeType(min + i, key);
                }
                else
                {
                    ulong max = key == typeof(byte) ? byte.MaxValue : key == typeof(ushort) || key == typeof(char) ? ushort.MaxValue : key == typeof(uint) ? uint.MaxValue : ulong.MaxValue;
                    v = key == typeof(char) ? (object)(char)(max - (ulong)i) : Convert.ChangeType(max - (ulong)i, key);
                }
                if (!used.Contains(v)) d[k++] = v;
            }
            return d;
        }

        private static readonly Dictionary<Type, Array> _empty = new Dictionary<Type, Array>();
        private static readonly MethodInfo _arrayEmpty = typeof(Array).GetMethod("Empty");

        /// <summary>Array.Empty of an element type.</summary>
        public static Array EmptyArray(Type elem)
        {
            lock (_lock)
            {
                if (!_empty.TryGetValue(elem, out var a)) _empty[elem] = a = (Array)_arrayEmpty.MakeGenericMethod(elem).Invoke(null, null);
                return a;
            }
        }

        public static object DefaultOf(Type t) { return t.IsValueType ? Activator.CreateInstance(t) : null; }

        public static void CheckComparer(object coll)
        {
            var t = coll.GetType();
            var key = t.GetGenericArguments()[0];
            var cmp = t.GetProperty("Comparer").GetValue(coll);
            var def = typeof(EqualityComparer<>).MakeGenericType(key).GetProperty("Default").GetValue(null);
            if (!ReferenceEquals(cmp, def) && !Equals(cmp, def)) throw new SnapshotException("can't snapshot a " + TypeName(t) + " with its own comparer");
        }
    }

    /// <summary>Reference identity, for the codec's object tables.</summary>
    internal sealed class RefEq : IEqualityComparer<object>
    {
        public static readonly RefEq Instance = new RefEq();
        public new bool Equals(object a, object b) { return ReferenceEquals(a, b); }
        public int GetHashCode(object o) { return RuntimeHelpers.GetHashCode(o); }
    }

    /// <summary>Writes an object graph (GraphCodec). Externals: objects written by number only.</summary>
    internal sealed class GraphWriter
    {
        // Tags for references.
        internal const byte Null = 0, Back = 1, External = 2, New = 3, Str = 4, Boxed = 5, Empty = 6;

        private byte[] _buf;
        private int _n;
        // The objects met, by identity: open addressing, one probe to find an object or the place for it (6.39: with a
        // dictionary each for these, the externals and the types, looking things up took most of a snapshot's time).
        // Ids: 0 and up for objects written, ~number for externals.
        private object[] _keys;
        private int[] _vals;
        private int _used, _objects;
        private int[] _typeIds = new int[64]; // by Shape.Number: the type's id here + 1, or 0
        private readonly List<GraphCodec.Shape> _types = new List<GraphCodec.Shape>();
        private readonly bool _compiled;

        /// <summary>Compiled: write each type with code compiled for it (GraphCompiler), several times faster than
        /// reflection and byte for byte the same; false keeps to reflection (the reference, for tests).</summary>
        /// <param name="bytes">About how many bytes to expect, and <paramref name="objects"/> how many objects: room
        /// made at once rather than by doubling (more or fewer do no harm).</param>
        public GraphWriter(Dictionary<object, int> externals = null, bool compiled = true, int bytes = 0, int objects = 0)
        {
            _compiled = compiled;
            _buf = new byte[Math.Max(1 << 12, bytes)];
            int size = 1 << 8, need = objects + (externals == null ? 0 : externals.Count);
            while (size < 2L * need && size < 1 << 28) size <<= 1;
            _keys = new object[size]; _vals = new int[size];
            if (externals != null) foreach (var kv in externals) Add(Slot(kv.Key), kv.Key, ~kv.Value);
        }

        /// <summary>Where an object is in the table, or the free place where it belongs.</summary>
        private int Slot(object v)
        {
            var keys = _keys;
            int mask = keys.Length - 1;
            int i = (int)(((uint)System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(v) * 2654435769u) >> 7) & mask;
            while (true)
            {
                var k = keys[i];
                if (k == null || ReferenceEquals(k, v)) return i;
                i = (i + 1) & mask;
            }
        }

        private void Add(int slot, object v, int id)
        {
            _keys[slot] = v; _vals[slot] = id;
            if (2 * ++_used <= _keys.Length) return;
            var keys = _keys; var vals = _vals;
            _keys = new object[2 * keys.Length]; _vals = new int[2 * keys.Length];
            for (int i = 0; i < keys.Length; i++)
                if (keys[i] != null) { int j = Slot(keys[i]); _keys[j] = keys[i]; _vals[j] = vals[i]; }
        }

        /// <summary>Every object written, by the number it was given (in the order first met).</summary>
        public Dictionary<object, int> Ids
        {
            get
            {
                var ids = new Dictionary<object, int>(_objects, RefEq.Instance);
                for (int i = 0; i < _keys.Length; i++) if (_keys[i] != null && _vals[i] >= 0) ids[_keys[i]] = _vals[i];
                return ids;
            }
        }
        public int Objects { get { return _objects; } }
        /// <summary>How many bytes the body has.</summary>
        public int Length { get { return _n; } }

        /// <summary>The type table followed by the body.</summary>
        public byte[] Finish()
        {
            var ms = new MemoryStream();
            using (var o = new BinaryWriter(ms, Encoding.UTF8, true)) Finish(o);
            return ms.ToArray();
        }

        /// <summary>As Finish, written to `o`.</summary>
        public void Finish(BinaryWriter o)
        {
            Var(o, (ulong)_types.Count);
            foreach (var s in _types)
            {
                o.Write(s.Name);
                o.Write(s.Schema ?? "");
            }
            o.Write(_buf, 0, _n);
        }

        private int TypeId(GraphCodec.Shape s)
        {
            if (s.Number >= _typeIds.Length) Array.Resize(ref _typeIds, Math.Max(2 * _typeIds.Length, s.Number + 1));
            int id = _typeIds[s.Number];
            if (id == 0) { _types.Add(s); _typeIds[s.Number] = id = _types.Count; }
            return id - 1;
        }

        public static void Var(BinaryWriter w, ulong v)
        {
            while (v >= 0x80) { w.Write((byte)(v | 0x80)); v >>= 7; }
            w.Write((byte)v);
        }

        // The primitives (GraphCompiler calls these by name).
        private void Room(int n)
        {
            if (_n + n > _buf.Length) Array.Resize(ref _buf, Math.Max(_buf.Length * 2, _n + n));
        }
        internal void Raw(byte v) { if (_n == _buf.Length) Room(1); _buf[_n++] = v; }
        internal void Flag(bool v) { Raw(v ? (byte)1 : (byte)0); }
        internal void Var(ulong v)
        {
            if (_n + 10 > _buf.Length) Room(10);
            var b = _buf; int n = _n;
            while (v >= 0x80) { b[n++] = (byte)(v | 0x80); v >>= 7; }
            b[n++] = (byte)v;
            _n = n;
        }
        internal void Zig(long v) { Var((ulong)((v << 1) ^ (v >> 63))); }
        internal void F64(double v)
        {
            if (_n + 8 > _buf.Length) Room(8);
            long x = BitConverter.DoubleToInt64Bits(v);
            var b = _buf; int n = _n;
            uint lo = (uint)x, hi = (uint)(x >> 32);
            b[n + 7] = (byte)(hi >> 24); b[n + 6] = (byte)(hi >> 16); b[n + 5] = (byte)(hi >> 8); b[n + 4] = (byte)hi;
            b[n + 3] = (byte)(lo >> 24); b[n + 2] = (byte)(lo >> 16); b[n + 1] = (byte)(lo >> 8); b[n] = (byte)lo;
            _n = n + 8;
        }
        internal void F32(float v)
        {
            if (_n + 4 > _buf.Length) Room(4);
            int x = BitConverter.SingleToInt32Bits(v);
            for (int i = 0; i < 4; i++) { _buf[_n++] = (byte)x; x >>= 8; }
        }
        private void Text(string v) // as BinaryWriter writes one: its length in bytes, then UTF-8
        {
            int len = Encoding.UTF8.GetByteCount(v);
            Var((ulong)len); Room(len);
            _n += Encoding.UTF8.GetBytes(v, 0, v.Length, _buf, _n);
        }

        public void Value(Type declared, object v)
        {
            if (!declared.IsValueType) { Ref(v); return; } // the object's own type is written with it
            var s = GraphCodec.ShapeOf(declared);
            switch (s.Kind)
            {
                case GraphCodec.Kind.Struct: Fields(s, v); return;
                case GraphCodec.Kind.Nullable:
                    if (v == null) { Raw(0); return; }
                    Raw(1); Value(s.Elem, v); return;
                case GraphCodec.Kind.Enum: Prim(s.Under, v, true); return;
                default: Prim(s.Kind, v, false); return;
            }
        }

        private void Prim(GraphCodec.Kind k, object v, bool isEnum)
        {
            switch (k)
            {
                case GraphCodec.Kind.Bool: Flag((bool)v); return;
                case GraphCodec.Kind.Byte: Raw(isEnum ? Convert.ToByte(v) : (byte)v); return;
                case GraphCodec.Kind.SByte: Raw((byte)(isEnum ? Convert.ToSByte(v) : (sbyte)v)); return;
                case GraphCodec.Kind.Char: Var((char)v); return;
                case GraphCodec.Kind.Int16: Zig(isEnum ? Convert.ToInt16(v) : (short)v); return;
                case GraphCodec.Kind.UInt16: Var(isEnum ? Convert.ToUInt16(v) : (ushort)v); return;
                case GraphCodec.Kind.Int32: Zig(isEnum ? Convert.ToInt32(v) : (int)v); return;
                case GraphCodec.Kind.UInt32: Var(isEnum ? Convert.ToUInt32(v) : (uint)v); return;
                case GraphCodec.Kind.Int64: Zig(isEnum ? Convert.ToInt64(v) : (long)v); return;
                case GraphCodec.Kind.UInt64: Var(isEnum ? Convert.ToUInt64(v) : (ulong)v); return;
                case GraphCodec.Kind.Single: F32((float)v); return;
                case GraphCodec.Kind.Double: F64((double)v); return;
            }
            throw new SnapshotException("not a primitive: " + k);
        }

        private void Fields(GraphCodec.Shape s, object v)
        {
            var f = s.Fields;
            for (int i = 0; i < f.Length; i++) Value(s.FieldTypes[i], f[i].GetValue(v));
        }

        public void Ref(object v) { Ref(v, null); }

        /// <summary>As Ref; Likely: the shape of the type the object probably has (its field's), or null. It saves
        /// looking the type up, and may be wrong.</summary>
        internal void Ref(object v, GraphCodec.Shape likely)
        {
            if (v == null) { Raw(Null); return; }
            if (v is string str) { Raw(Str); Text(str); return; }
            int slot = Slot(v);
            if (_keys[slot] != null)
            {
                int id = _vals[slot];
                if (id < 0) { Raw(External); Var((ulong)~id); } else { Raw(Back); Var((ulong)id); }
                return;
            }
            var t = v.GetType();
            var s = likely != null && likely.Type == t ? likely : GraphCodec.ShapeOf(t);
            // An empty array has no identity worth keeping (List.ToArray shares Array.Empty on .NET, not on Mono):
            // it is written as its type, and read as Array.Empty, so worlds compare alike whichever made them.
            if (v is Array ea && ea.Rank == 1 && ea.Length == 0) { Raw(Empty); Var((ulong)TypeId(s)); return; }
            if (s.Type.IsValueType) { Raw(Boxed); Var((ulong)TypeId(s)); Value(t, v); return; }
            Raw(New); Var((ulong)TypeId(s));
            Add(slot, v, _objects++);
            if (_compiled)
            {
                if (s.Body == null) s.Body = GraphCompiler.Body(s);
                s.Body(this, v);
                return;
            }
            Contents(s, v);
        }

        /// <summary>An object's contents by reflection.</summary>
        internal void Contents(GraphCodec.Shape s, object v)
        {
            switch (s.Kind)
            {
                case GraphCodec.Kind.Array1: Array1(s, (Array)v); break;
                case GraphCodec.Kind.Array2:
                {
                    var a = (Array)v; int n0 = a.GetLength(0), n1 = a.GetLength(1);
                    Var((ulong)n0); Var((ulong)n1);
                    for (int i = 0; i < n0; i++) for (int j = 0; j < n1; j++) Value(s.Elem, a.GetValue(i, j));
                    break;
                }
                case GraphCodec.Kind.List:
                {
                    var l = (IList)v; Var((ulong)l.Count);
                    for (int i = 0; i < l.Count; i++) Value(s.Elem, l[i]);
                    break;
                }
                case GraphCodec.Kind.Dict: Slots(s, v, true); break;
                case GraphCodec.Kind.Set: Slots(s, v, false); break;
                case GraphCodec.Kind.Class: Fields(s, v); break;
                default: throw new SnapshotException("can't snapshot a " + s.Name);
            }
        }

        private void Array1(GraphCodec.Shape s, Array a)
        {
            if (Plain(a)) return;
            int n = a.Length; Var((ulong)n);
            for (int i = 0; i < n; i++) Value(s.Elem, a.GetValue(i));
        }

        /// <summary>Writes an array of a common primitive (its length and items); false, and nothing written, for others.</summary>
        internal bool Plain(Array a)
        {
            int n = a.Length;
            if (!(a is double[] || a is int[] || a is long[] || a is ulong[] || a is bool[] || a is byte[])) return false;
            Var((ulong)n);
            if (a is double[] d) { for (int i = 0; i < n; i++) F64(d[i]); return true; }
            if (a is int[] ia) { for (int i = 0; i < n; i++) Zig(ia[i]); return true; }
            if (a is long[] la) { for (int i = 0; i < n; i++) Zig(la[i]); return true; }
            if (a is ulong[] ua) { for (int i = 0; i < n; i++) Var(ua[i]); return true; }
            if (a is bool[] ba) { for (int i = 0; i < n; i++) Flag(ba[i]); return true; }
            if (a is byte[] bytes) { Room(n); Buffer.BlockCopy(bytes, 0, _buf, _n, n); _n += n; return true; }
            return false;
        }

        private void Slots(GraphCodec.Shape s, object coll, bool dict)
        {
            GraphCodec.CheckComparer(coll);
            var fill = GraphCodec.Holes(coll, out int slots);
            Var((ulong)slots);
            var e = ((IEnumerable)coll).GetEnumerator();
            int seen = 0;
            for (int i = 0; i < slots; i++)
            {
                if (fill[i] >= 0) { Raw((byte)0); Var((ulong)fill[i]); continue; }
                if (!e.MoveNext()) throw new SnapshotException("a " + s.Name + " holds fewer entries than its slots show");
                Raw((byte)1); seen++;
                if (dict) { var kv = (DictionaryEntry)((IDictionaryEnumerator)e).Entry; Value(s.Key, kv.Key); Value(s.Value, kv.Value); }
                else Value(s.Elem, e.Current);
            }
            if (e.MoveNext()) throw new SnapshotException("a " + s.Name + " holds more entries than its slots show");
        }
    }

    /// <summary>Reads what GraphWriter wrote.</summary>
    internal sealed class GraphReader
    {
        private readonly BinaryReader _r;
        private readonly List<object> _objs = new List<object>();
        private readonly IList<object> _ext;
        private readonly GraphCodec.Shape[] _types;

        /// <summary>How to read a type that has gained fields since the snapshot was written: which of its fields are
        /// there, in order, and which are not and take the value a new object has.</summary>
        private sealed class Plan { public int[] There, Added; public bool New; }
        private Dictionary<Type, Plan> _plans; // null when no type has changed

        /// <summary>Fields may only have been added: one gone, renamed or of another type refuses the snapshot.</summary>
        private static Plan PlanFor(GraphCodec.Shape s, string name, string schema)
        {
            var here = (s.Schema ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            var saved = schema.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            var there = new List<int>(); var added = new List<int>();
            for (int i = 0; i < here.Length; i++) if (there.Count < saved.Length && here[i] == saved[there.Count]) there.Add(i); else added.Add(i);
            if (there.Count < saved.Length || s.Fields == null)
                throw new SnapshotException("the snapshot's " + name + " has other fields than this build's (" + FirstDifference(schema, s.Schema ?? "") + ")");
            return new Plan { There = there.ToArray(), Added = added.ToArray(), New = s.Type.IsValueType || s.Type.GetConstructor(Type.EmptyTypes) != null };
        }

        /// <summary>As Fields, for a type that has gained some (a fresh object each time: a list must not be shared).</summary>
        private object Fields(GraphCodec.Shape s, object o, Plan plan)
        {
            foreach (int i in plan.There) s.Fields[i].SetValue(o, Value(s.FieldTypes[i]));
            var made = plan.New ? Activator.CreateInstance(s.Type) : null;
            foreach (int i in plan.Added)
            {
                var t = s.FieldTypes[i];
                s.Fields[i].SetValue(o, made != null ? s.Fields[i].GetValue(made)
                    : t.IsValueType || (!t.IsArray && t != typeof(string) && t.GetConstructor(Type.EmptyTypes) != null) ? Activator.CreateInstance(t) : null);
            }
            return o;
        }

        public GraphReader(byte[] data, int offset, IList<object> externals)
        {
            _r = new BinaryReader(new MemoryStream(data, offset, data.Length - offset, false), Encoding.UTF8);
            _ext = externals;
            int n = Count();
            _types = new GraphCodec.Shape[n];
            for (int i = 0; i < n; i++)
            {
                string name = _r.ReadString(), schema = _r.ReadString();
                var s = GraphCodec.ShapeOf(GraphCodec.Resolve(name));
                if ((s.Schema ?? "") != schema) (_plans ??= new Dictionary<Type, Plan>())[s.Type] = PlanFor(s, name, schema);
                _types[i] = s;
            }
        }

        private static string FirstDifference(string a, string b)
        {
            var x = a.Split(';'); var y = b.Split(';');
            for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
            {
                string p = i < x.Length ? x[i] : "(none)", q = i < y.Length ? y[i] : "(none)";
                if (p != q) return "saved " + p + ", here " + q;
            }
            return "same";
        }

        public int Objects { get { return _objs.Count; } }

        private ulong Var()
        {
            ulong v = 0; int shift = 0;
            while (true)
            {
                byte b = _r.ReadByte();
                v |= (ulong)(b & 0x7F) << shift;
                if (b < 0x80) return v;
                shift += 7;
                if (shift > 63) throw new SnapshotException("a damaged snapshot (a number too long)");
            }
        }
        /// <summary>A length: every item takes a byte or more, so one longer than what is left is damage, refused before
        /// anything that size is made.</summary>
        private int Count()
        {
            ulong n = Var();
            if (n > (ulong)(_r.BaseStream.Length - _r.BaseStream.Position)) throw new SnapshotException("a damaged snapshot (a length of " + n + ")");
            return (int)n;
        }
        private long Zig() { ulong u = Var(); return (long)(u >> 1) ^ -(long)(u & 1); }

        public object Value(Type declared)
        {
            if (!declared.IsValueType) return Ref();
            var s = GraphCodec.ShapeOf(declared);
            switch (s.Kind)
            {
                case GraphCodec.Kind.Struct: return Fields(s, Activator.CreateInstance(s.Type));
                case GraphCodec.Kind.Nullable: return _r.ReadByte() == 0 ? null : Value(s.Elem);
                case GraphCodec.Kind.Enum: return Enum.ToObject(s.Type, Prim(s.Under));
                default: return Prim(s.Kind);
            }
        }

        private object Prim(GraphCodec.Kind k)
        {
            switch (k)
            {
                case GraphCodec.Kind.Bool: return _r.ReadBoolean();
                case GraphCodec.Kind.Byte: return _r.ReadByte();
                case GraphCodec.Kind.SByte: return _r.ReadSByte();
                case GraphCodec.Kind.Char: return (char)Var();
                case GraphCodec.Kind.Int16: return (short)Zig();
                case GraphCodec.Kind.UInt16: return (ushort)Var();
                case GraphCodec.Kind.Int32: return (int)Zig();
                case GraphCodec.Kind.UInt32: return (uint)Var();
                case GraphCodec.Kind.Int64: return Zig();
                case GraphCodec.Kind.UInt64: return Var();
                case GraphCodec.Kind.Single: return _r.ReadSingle();
                case GraphCodec.Kind.Double: return _r.ReadDouble();
            }
            throw new SnapshotException("not a primitive: " + k);
        }

        private object Fields(GraphCodec.Shape s, object o)
        {
            if (_plans != null && _plans.TryGetValue(s.Type, out var plan)) return Fields(s, o, plan);
            var f = s.Fields;
            for (int i = 0; i < f.Length; i++) f[i].SetValue(o, Value(s.FieldTypes[i]));
            return o;
        }

        private GraphCodec.Shape TypeAt(ulong id)
        {
            if (id >= (ulong)_types.Length) throw new SnapshotException("a damaged snapshot (type " + id + ")");
            return _types[id];
        }

        public object Ref()
        {
            byte tag = _r.ReadByte();
            switch (tag)
            {
                case GraphWriter.Null: return null;
                case GraphWriter.Str: return _r.ReadString();
                case GraphWriter.External:
                {
                    ulong x = Var();
                    if (_ext == null || x >= (ulong)_ext.Count) throw new SnapshotException("a damaged snapshot (external " + x + ")");
                    return _ext[(int)x];
                }
                case GraphWriter.Back:
                {
                    ulong id = Var();
                    if (id >= (ulong)_objs.Count) throw new SnapshotException("a damaged snapshot (object " + id + ")");
                    return _objs[(int)id];
                }
                case GraphWriter.Boxed: return Value(TypeAt(Var()).Type);
                case GraphWriter.Empty:
                {
                    var es = TypeAt(Var());
                    if (es.Kind != GraphCodec.Kind.Array1) throw new SnapshotException("a damaged snapshot (an empty " + es.Name + ")");
                    return GraphCodec.EmptyArray(es.Elem);
                }
                case GraphWriter.New: break;
                default: throw new SnapshotException("a damaged snapshot (tag " + tag + ")");
            }
            var s = TypeAt(Var());
            switch (s.Kind)
            {
                case GraphCodec.Kind.Array1:
                {
                    int n = Count();
                    var a = Array.CreateInstance(s.Elem, n);
                    _objs.Add(a);
                    if (a is double[] d) { for (int i = 0; i < n; i++) d[i] = _r.ReadDouble(); return a; }
                    if (a is int[] ia) { for (int i = 0; i < n; i++) ia[i] = (int)Zig(); return a; }
                    if (a is long[] la) { for (int i = 0; i < n; i++) la[i] = Zig(); return a; }
                    if (a is ulong[] ua) { for (int i = 0; i < n; i++) ua[i] = Var(); return a; }
                    if (a is bool[] ba) { for (int i = 0; i < n; i++) ba[i] = _r.ReadBoolean(); return a; }
                    if (a is byte[] bytes) { var got = _r.ReadBytes(n); Buffer.BlockCopy(got, 0, bytes, 0, n); return a; }
                    for (int i = 0; i < n; i++) a.SetValue(Value(s.Elem), i);
                    return a;
                }
                case GraphCodec.Kind.Array2:
                {
                    int n0 = Count(), n1 = Count();
                    var a = Array.CreateInstance(s.Elem, n0, n1);
                    _objs.Add(a);
                    for (int i = 0; i < n0; i++) for (int j = 0; j < n1; j++) a.SetValue(Value(s.Elem), i, j);
                    return a;
                }
                case GraphCodec.Kind.List:
                {
                    int n = Count();
                    var l = (IList)Activator.CreateInstance(s.Type, n);
                    _objs.Add(l);
                    for (int i = 0; i < n; i++) l.Add(Value(s.Elem));
                    return l;
                }
                case GraphCodec.Kind.Dict: return Slots(s, true);
                case GraphCodec.Kind.Set: return Slots(s, false);
                case GraphCodec.Kind.Class:
                {
#pragma warning disable SYSLIB0050 // FormatterServices: the one way in netstandard2.1 to make an object without running its constructor
                    var o = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(s.Type);
#pragma warning restore SYSLIB0050
                    _objs.Add(o);
                    return Fields(s, o);
                }
            }
            throw new SnapshotException("can't read a " + s.Name);
        }

        /// <summary>Rebuilds a dictionary or set slot by slot: real entries and holes (dummy keys) in slot order, then
        /// the dummies removed last-filled first, so the free list's head is the hole the original fills next.</summary>
        private object Slots(GraphCodec.Shape s, bool dict)
        {
            var coll = Activator.CreateInstance(s.Type);
            _objs.Add(coll);
            int slots = Count();
            var keyType = dict ? s.Key : s.Elem;
            var keys = new object[slots]; var values = dict ? new object[slots] : null;
            var fill = new int[slots];
            var used = new HashSet<object>();
            int holes = 0;
            for (int i = 0; i < slots; i++)
            {
                if (_r.ReadByte() == 0) { fill[i] = (int)Var(); holes++; continue; }
                fill[i] = -1;
                keys[i] = Value(keyType);
                if (dict) values[i] = Value(s.Value);
                used.Add(keys[i]);
            }
            var dummies = GraphCodec.Dummies(keyType, used, holes);
            var byOrder = new object[holes];
            int h = 0;
            var defV = dict ? GraphCodec.DefaultOf(s.Value) : null;
            var d = dict ? (IDictionary)coll : null;
            var one = new object[1];
            for (int i = 0; i < slots; i++)
            {
                object k = keys[i];
                if (fill[i] >= 0)
                {
                    k = dummies[h++];
                    if (fill[i] >= holes || byOrder[fill[i]] != null) throw new SnapshotException("a damaged snapshot (a free list)");
                    byOrder[fill[i]] = k;
                }
                if (dict) d.Add(k, fill[i] >= 0 ? defV : values[i]);
                else { one[0] = k; s.Add.Invoke(coll, one); }
            }
            for (int j = holes - 1; j >= 0; j--)
            {
                if (dict) d.Remove(byOrder[j]);
                else { one[0] = byOrder[j]; s.Remove.Invoke(coll, one); }
            }
            return coll;
        }
    }
}
