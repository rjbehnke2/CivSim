using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using CivSim.Core.Characters;
using CivSim.Core.Data;
using CivSim.Core.Definitions;
using CivSim.Core.Player;
using CivSim.Core.Simulation;

namespace CivSim.Core.Save
{
    /// <summary>
    /// The whole world at a season (M16, DESIGN 6.27): every field of every object the World reaches, written by
    /// GraphCodec and deflated, so that loading and rewinding restore it and replay only the seasons after it.
    ///
    /// Format: compact binary rather than JSON, because a 300-year world holds about a million objects and the bytes
    /// must round-trip exactly (doubles as their bits, ids, list order, dictionary slots); the codec walks fields by
    /// reflection so nothing is left out by hand, and its type table names every field, so a snapshot from a build
    /// whose classes differ, other than by fields added since (GraphReader.Plan), is refused (and loading falls back to replaying the log). Layout before deflating:
    ///   "CSNP", format version (int32), season (int32), state hash (uint64), log count (int32: the player's choices
    ///   already in the world), externals (int32: objects of the definitions, written by number) and their
    ///   fingerprint (uint64: FNV-1a over the definitions written by the same codec), then the type table and the
    ///   object graph from the World.
    /// The definitions and the static tables of the data pack (techniques, commodities, actions, levers, scenarios)
    /// are not in the snapshot: they come from the save's pack, installed before restoring, and the fingerprint must
    /// match. The world's SimParams are in it. RNG: the simulation keeps no generator between steps (each stream is
    /// SeedMix'd per season), so there is none to save; caches built lazily are saved as they stand (World's edge index)
    /// or rebuilt alike (Levers' closed-pass cache, keyed weakly by PlayerState, is rebuilt on first use).
    /// </summary>
    public sealed class Snapshot
    {
        /// <summary>The binary format's version: restoring refuses another.</summary>
        public const int FormatVersion = 1;
        private static readonly byte[] Magic = { (byte)'C', (byte)'S', (byte)'N', (byte)'P' };

        /// <summary>The season the world had reached (World.Season, before that season's step).</summary>
        public int Season;
        /// <summary>The world's state hash then, checked on restoring.</summary>
        public ulong Hash;
        /// <summary>How many of the player's choices (PlayerState.Log) the world had made: replaying goes on from there.</summary>
        public int LogCount;
        /// <summary>The snapshot's size before deflating, in bytes.</summary>
        public int RawBytes;
        /// <summary>The deflated bytes. A snapshot just taken holds the raw ones and deflates them when first asked
        /// (once, for all its copies; from any thread), so a viewer can take it between frames and have a worker ask.</summary>
        public byte[] Data { get { return _bytes?.Packed(); } set { _bytes = new Bytes { Deflated = value }; } }

        private sealed class Bytes
        {
            public byte[] Raw, Deflated;
            public int Length; // of Raw, which may have room to spare
            public byte[] Packed()
            {
                lock (this)
                {
                    if (Raw != null) { Deflated = Deflate(Raw, Length); Raw = null; }
                    return Deflated;
                }
            }
        }
        private Bytes _bytes;

        /// <summary>Taken by this process, not read from a file: known to restore in this build.</summary>
        internal bool TakenHere;

        [ThreadStatic] private static int _bytesHint, _objectsHint;

        /// <summary>A snapshot of the world as it stands. The world is not changed. The data pack the world was made
        /// with must be the one installed (as it is while it runs). Compiled: false writes it by reflection alone, much
        /// slower and the same bytes (the reference the tests compare with).</summary>
        public static Snapshot Take(World w, bool compiled = true)
        {
            var ext = Externals(w.Defs, out ulong fingerprint);
            var g = new GraphWriter(ext, compiled, _bytesHint, _objectsHint);
            g.Ref(w);
            // The next is likely of this world, a little older.
            _bytesHint = g.Length + g.Length / 8; _objectsHint = g.Objects + g.Objects / 8;
            var ms = new MemoryStream(g.Length + (1 << 15));
            var o = new BinaryWriter(ms, Encoding.UTF8);
            ulong hash = w.StateHash();
            o.Write(Magic); o.Write(FormatVersion); o.Write(w.Season); o.Write(hash); o.Write(w.Player.Log.Count);
            o.Write(ext.Count); o.Write(fingerprint);
            g.Finish(o);
            o.Flush();
            int length = (int)ms.Length;
            var s = new Snapshot { Season = w.Season, Hash = hash, LogCount = w.Player.Log.Count, RawBytes = length, _bytes = new Bytes { Raw = ms.GetBuffer(), Length = length }, TakenHere = true };
            return s;
        }

        /// <summary>The world this snapshot holds, with `defs` (the save's data pack, already installed: Replay does
        /// both). With check, the restored world's state hash must be the snapshot's. Throws SnapshotException when the
        /// snapshot is from another build or another data pack, or damaged. rules: those the world was begun under, which the
        /// save keeps and the snapshot doesn't (World.Rules); its hash depends on them.</summary>
        public World Restore(WorldDefs defs, bool check = true, int rules = World.CurrentRules)
        {
            byte[] raw;
            try { raw = Inflate(Data); }
            catch (Exception e) when (!(e is SnapshotException)) { throw new SnapshotException("a damaged snapshot (" + e.Message + ")"); }
            try
            {
                var r = new BinaryReader(new MemoryStream(raw, false), Encoding.UTF8);
                var magic = r.ReadBytes(4);
                if (magic.Length != 4 || magic[0] != Magic[0] || magic[1] != Magic[1] || magic[2] != Magic[2] || magic[3] != Magic[3]) throw new SnapshotException("not a snapshot");
                int version = r.ReadInt32();
                if (version != FormatVersion) throw new SnapshotException("a snapshot in format " + version + " (this build reads " + FormatVersion + ")");
                int season = r.ReadInt32(); ulong hash = r.ReadUInt64(); int log = r.ReadInt32();
                if (season != Season || hash != Hash || log != LogCount) throw new SnapshotException("a snapshot whose header doesn't match its save");
                int extCount = r.ReadInt32(); ulong fp = r.ReadUInt64();
                var ext = Externals(defs, out ulong here);
                if (extCount != ext.Count || fp != here) throw new SnapshotException("a snapshot made with other definitions (another data pack)");
                var list = new object[ext.Count];
                foreach (var kv in ext) list[kv.Value] = kv.Key;
                var g = new GraphReader(raw, (int)r.BaseStream.Position, list);
                var w = g.Ref() as World;
                if (w == null || w.Season != Season) throw new SnapshotException("a damaged snapshot (no world at season " + Season + ")");
                if (!ReferenceEquals(w.Defs, defs)) throw new SnapshotException("a snapshot whose world has other definitions");
                w.Rules = rules;
                if (check && w.StateHash() != Hash) throw new SnapshotException("a snapshot that doesn't restore to its hash (" + w.StateHash().ToString("x16") + " vs " + Hash.ToString("x16") + ")");
                return w;
            }
            catch (EndOfStreamException) { throw new SnapshotException("a damaged snapshot (it ends early)"); }
            catch (Exception e) when (!(e is SnapshotException)) // whatever the damage led to: loading falls back to the log
            { throw new SnapshotException("a damaged snapshot (" + e.Message + ")"); }
        }

        /// <summary>A copy of the world, every field (as Take then Restore, without deflating or JSON): a twin to try
        /// something on, sharing only the definitions.</summary>
        public static World Clone(World w)
        {
            var ext = Externals(w.Defs, out _);
            var g = new GraphWriter(ext);
            g.Ref(w);
            var list = new object[ext.Count];
            foreach (var kv in ext) list[kv.Value] = kv.Key;
            var twin = (World)new GraphReader(g.Finish(), 0, list).Ref();
            twin.Rules = w.Rules; // not in the graph
            return twin;
        }

        /// <summary>A deep copy of an object graph by the snapshot codec (no externals): CivSim objects, arrays, lists,
        /// dictionaries and sets (slot layout kept), strings and primitives. For tests and tools.</summary>
        public static T CopyGraph<T>(T graph) where T : class
        {
            var g = new GraphWriter();
            g.Ref(graph);
            return (T)new GraphReader(g.Finish(), 0, null).Ref();
        }

        /// <summary>The objects of the definitions, numbered in the order the codec meets them: the WorldDefs and the
        /// static tables a data pack installs. Fingerprint: FNV-1a over their bytes.</summary>
        private static Dictionary<object, int> Externals(WorldDefs defs, out ulong fingerprint)
        {
            var roots = new object[] { defs, Techs.All, Commodities.All, Actions.All, PlayerSystem.Defs, Scenarios.All };
            var g = new GraphWriter();
            g.Ref(roots);
            fingerprint = Fnv(g.Finish());
            var ids = new Dictionary<object, int>(RefEq.Instance);
            foreach (var kv in g.Ids) if (!ReferenceEquals(kv.Key, roots)) ids[kv.Key] = kv.Value - 1; // roots itself is number 0
            return ids;
        }

        private static ulong Fnv(byte[] b)
        {
            ulong h = 14695981039346656037UL;
            unchecked { foreach (var x in b) { h ^= x; h *= 1099511628211UL; } }
            return h;
        }

        private static byte[] Deflate(byte[] raw, int length)
        {
            var ms = new MemoryStream();
            using (var z = new DeflateStream(ms, CompressionLevel.Optimal, true)) z.Write(raw, 0, length);
            return ms.ToArray();
        }

        private static byte[] Inflate(byte[] data)
        {
            if (data == null) throw new SnapshotException("a snapshot without data");
            var ms = new MemoryStream();
            using (var z = new DeflateStream(new MemoryStream(data, false), CompressionMode.Decompress)) z.CopyTo(ms);
            return ms.ToArray();
        }

        // ---------- JSON (inside a save) ----------

        public JsonValue ToJson()
        {
            var o = JsonValue.Object();
            o.Set("season", JsonValue.Of((long)Season));
            o.Set("hash", JsonValue.Of(Hash));
            o.Set("log", JsonValue.Of((long)LogCount));
            o.Set("format", JsonValue.Of((long)FormatVersion));
            o.Set("bytes", JsonValue.Of((long)RawBytes));
            o.Set("data", JsonValue.Of(Convert.ToBase64String(Data)));
            return o;
        }

        public static Snapshot FromJson(JsonValue o)
        {
            var s = new Snapshot
            {
                Season = o.Get("season").AsInt(), Hash = o.Get("hash").AsULong(), LogCount = o.Get("log").AsInt(),
                RawBytes = o.Get("bytes")?.AsInt() ?? 0,
            };
            int format = o.Get("format")?.AsInt() ?? FormatVersion;
            try { s.Data = format == FormatVersion ? Convert.FromBase64String(o.Get("data").AsString() ?? "") : null; }
            catch (FormatException) { s.Data = null; } // refused when restoring; loading falls back to the log
            return s;
        }

        /// <summary>A copy sharing the (immutable) bytes.</summary>
        public Snapshot Copy() { return (Snapshot)MemberwiseClone(); }
    }

    /// <summary>
    /// Snapshots taken while a world runs, for rewinding (M16): call Step before each Simulator.Step (or after loading),
    /// and one is taken at the start of every EveryYears-th year (a spring), once per season. SaveGame.Of(w, keeper:
    /// this) puts them in the save. Taken holds them in season order.
    ///
    /// They are thinned out as they age (6.39), or a 1,000-year game would carry 51, most of its memory and its save:
    /// all are kept for DenseSteps steps of EveryYears, then one in every two steps up to MiddleSteps, then one in every
    /// four. A rewind replays from the nearest one before it, so to a long-gone year it takes up to four steps' seasons.
    /// </summary>
    public sealed class SnapshotKeeper
    {
        /// <summary>Years between snapshots; 0 takes none.</summary>
        public int EveryYears;
        public readonly List<Snapshot> Taken = new List<Snapshot>();
        /// <summary>False keeps every snapshot.</summary>
        public bool Thinning = true;
        public const int DenseSteps = 5, MiddleSteps = 15;

        public SnapshotKeeper(int everyYears) { EveryYears = everyYears; }

        /// <summary>Whether a snapshot is due now: a spring of a year divisible by EveryYears, not yet taken.</summary>
        public bool Due(World w)
        {
            if (EveryYears <= 0 || World.SeasonOfYear(w.Season) != 0 || w.Year < 0 || w.Year % EveryYears != 0) return false;
            return Taken.Count == 0 || Taken[Taken.Count - 1].Season < w.Season;
        }

        /// <summary>Takes a snapshot if one is due; returns it or null.</summary>
        public Snapshot Step(World w)
        {
            if (!Due(w)) return null;
            Snapshot s;
            try { s = Snapshot.Take(w); }
            catch (SnapshotException) { EveryYears = 0; return null; } // the codec can't read this runtime's collections: stop trying
            Taken.Add(s);
            if (Thinning) Thin(Taken, w.Season, EveryYears);
            return s;
        }

        /// <summary>Drops the snapshots too close together for their age at season `now`. Time is cut into spans of two
        /// (or four) steps counted from year 0, and the first snapshot in a span stays; as four steps' spans are made of
        /// whole two steps' ones, what is kept doesn't depend on how often this was called on the way.</summary>
        public static void Thin(List<Snapshot> list, int now, int everyYears)
        {
            if (everyYears <= 0) return;
            int step = 4 * everyYears;
            int lastSeason = int.MinValue; // of the snapshot before in the list, kept or not
            list.RemoveAll(s =>
            {
                int before = lastSeason; lastSeason = s.Season;
                long age = (long)now - s.Season;
                int span = age <= DenseSteps * step ? 0 : age <= MiddleSteps * step ? 2 * step : 4 * step;
                return span > 0 && before != int.MinValue && Span(before, span) == Span(s.Season, span);
            });
        }

        private static int Span(int season, int length) { return season >= 0 ? season / length : -1 - (-1 - season) / length; }

        /// <summary>Forgets the snapshots after `season` (a rewind: the world goes on from there on another branch).</summary>
        public void Cut(int season) { Taken.RemoveAll(s => s.Season > season); }
    }
}
