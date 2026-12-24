using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;

namespace CivSim.Core.Save
{
    /// <summary>
    /// Compiles, once per type, the code GraphWriter writes an object's contents with (DESIGN 6.31): the same bytes in
    /// the same order as its reflection path (GraphWriter.Contents), without a reflection call and a box per field, so
    /// a snapshot of a played world doesn't stall a frame. Where a runtime can't compile, the reflection path is used.
    /// Dictionaries and sets, which are few, keep to that path.
    /// </summary>
    internal static class GraphCompiler
    {
        private static readonly ParameterExpression W = Expression.Parameter(typeof(GraphWriter), "w");

        public static Action<GraphWriter, object> Body(GraphCodec.Shape s)
        {
            try
            {
                switch (s.Kind)
                {
                    case GraphCodec.Kind.Class:
                    {
                        var o = Expression.Parameter(typeof(object), "o");
                        var x = Expression.Variable(s.Type, "x");
                        var lines = new List<Expression> { Expression.Assign(x, Expression.Convert(o, s.Type)) };
                        AddFields(lines, s, x);
                        lines.Add(Expression.Empty());
                        return Expression.Lambda<Action<GraphWriter, object>>(Expression.Block(new[] { x }, lines), W, o).Compile();
                    }
                    case GraphCodec.Kind.List: return Generic(nameof(ListBody), s.Elem);
                    case GraphCodec.Kind.Array1: return Generic(nameof(Array1Body), s.Elem);
                    case GraphCodec.Kind.Array2: return Generic(nameof(Array2Body), s.Elem);
                }
            }
            catch (Exception e) when (e is NotSupportedException || e is MemberAccessException) { } // a runtime without a compiler
            return (w, v) => w.Contents(s, v);
        }

        private static void AddFields(List<Expression> lines, GraphCodec.Shape s, Expression of)
        {
            for (int i = 0; i < s.Fields.Length; i++) lines.Add(Write(s.FieldTypes[i], Expression.Field(of, s.Fields[i])));
        }

        /// <summary>The call that writes `v`, a field or variable declared as `t` (it may be read more than once).</summary>
        private static Expression Write(Type t, Expression v)
        {
            if (!t.IsValueType)
                return Expression.Call(W, RefMethod, Expression.Convert(v, typeof(object)), Expression.Constant(Likely(t), typeof(GraphCodec.Shape)));
            var s = GraphCodec.ShapeOf(t);
            switch (s.Kind)
            {
                case GraphCodec.Kind.Struct:
                {
                    var lines = new List<Expression>();
                    AddFields(lines, s, v);
                    lines.Add(Expression.Empty());
                    return Expression.Block(lines);
                }
                case GraphCodec.Kind.Nullable:
                    return Expression.IfThenElse(Expression.Property(v, "HasValue"),
                        Expression.Block(Call(nameof(GraphWriter.Raw), Expression.Constant((byte)1)), Write(s.Elem, Expression.Property(v, "Value"))),
                        Call(nameof(GraphWriter.Raw), Expression.Constant((byte)0)));
                case GraphCodec.Kind.Enum: { var u = Enum.GetUnderlyingType(t); return Write(u, Expression.Convert(v, u)); }
                case GraphCodec.Kind.Bool: return Call(nameof(GraphWriter.Flag), v);
                case GraphCodec.Kind.Byte: return Call(nameof(GraphWriter.Raw), v);
                case GraphCodec.Kind.SByte: return Call(nameof(GraphWriter.Raw), Expression.Convert(v, typeof(byte)));
                case GraphCodec.Kind.Int16:
                case GraphCodec.Kind.Int32:
                case GraphCodec.Kind.Int64: return Call(nameof(GraphWriter.Zig), Expression.Convert(v, typeof(long)));
                case GraphCodec.Kind.Char:
                case GraphCodec.Kind.UInt16:
                case GraphCodec.Kind.UInt32:
                case GraphCodec.Kind.UInt64: return Call(nameof(GraphWriter.Var), Expression.Convert(v, typeof(ulong)));
                case GraphCodec.Kind.Single: return Call(nameof(GraphWriter.F32), v);
                case GraphCodec.Kind.Double: return Call(nameof(GraphWriter.F64), v);
            }
            throw new SnapshotException("can't snapshot a " + s.Name);
        }

        private static readonly MethodInfo RefMethod = typeof(GraphWriter).GetMethod(nameof(GraphWriter.Ref), BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(object), typeof(GraphCodec.Shape) }, null);

        /// <summary>The shape an object in a field of this type probably has: the field's own. Null for strings, and for
        /// types no object has or the codec refuses (the object's own type decides).</summary>
        private static GraphCodec.Shape Likely(Type t)
        {
            if (t == typeof(string) || t == typeof(object) || t.IsAbstract || t.IsInterface) return null;
            try { return GraphCodec.ShapeOf(t); }
            catch (SnapshotException) { return null; }
        }

        private static Expression Call(string method, Expression arg)
        {
            var m = typeof(GraphWriter).GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { arg.Type }, null);
            return Expression.Call(W, m, arg);
        }

        // ---------- lists and arrays ----------

        private static Action<GraphWriter, object> Generic(string maker, Type elem)
        {
            var m = typeof(GraphCompiler).GetMethod(maker, BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(elem);
            return ((Func<Action<GraphWriter, object>>)m.CreateDelegate(typeof(Func<Action<GraphWriter, object>>)))();
        }

        private static Action<GraphWriter, T> Item<T>()
        {
            var v = Expression.Parameter(typeof(T), "v");
            return Expression.Lambda<Action<GraphWriter, T>>(Write(typeof(T), v), W, v).Compile();
        }

        private static Action<GraphWriter, object> ListBody<T>()
        {
            var item = Item<T>();
            return (w, o) =>
            {
                var l = (List<T>)o; int n = l.Count;
                w.Var((ulong)n);
                for (int i = 0; i < n; i++) item(w, l[i]);
            };
        }

        private static Action<GraphWriter, object> Array1Body<T>()
        {
            Action<GraphWriter, T> item = null;
            return (w, o) =>
            {
                var a = (T[])o;
                if (w.Plain(a)) return;
                if (item == null) item = Item<T>();
                w.Var((ulong)a.Length);
                for (int i = 0; i < a.Length; i++) item(w, a[i]);
            };
        }

        private static Action<GraphWriter, object> Array2Body<T>()
        {
            var item = Item<T>();
            return (w, o) =>
            {
                var a = (T[,])o; int n0 = a.GetLength(0), n1 = a.GetLength(1);
                w.Var((ulong)n0); w.Var((ulong)n1);
                for (int i = 0; i < n0; i++) for (int j = 0; j < n1; j++) item(w, a[i, j]);
            };
        }
    }
}
