using System;
using System.Collections.Generic;
using CivSim.Core.Data;
using CivSim.Core.Definitions;
using CivSim.Core.Player;
using CivSim.Core.Simulation;

namespace CivSim.Core.Save
{
    /// <summary>
    /// A replay save (M14, DESIGN 6.25): the world is deterministic, so a save is what made it: the seed, the
    /// parameters (only those that differ from the defaults), the data pack if any (DataPack JSON; null = the built-in
    /// definitions), the season reached, and the player's log (every intervention, storyteller mode and scenario
    /// choice, with the season it was made in). Loading builds the world anew and replays the log; the state hash at
    /// the end must match the one saved (Hash), or the save is refused as from another build. Rewinding is loading
    /// up to an earlier season (the log cut there); branching is rewinding and then choosing differently.
    ///
    /// Version 2 (M16, DESIGN 6.27) adds snapshots of the whole world (Snapshot): one at the save's season, and others
    /// earlier for rewinding (every K years, if asked). Loading restores the latest snapshot at or before the season
    /// wanted and replays only the log after it. The log stays complete, so a save whose snapshots can't be read (from
    /// another build, say) still loads by replaying from the start, and version-1 saves (no snapshots) load as before.
    ///
    /// Version 3 (DESIGN 6.38) has the same layout and marks a rule that changed: what becomes of notables in an emptied
    /// town. Games begun under an older version keep the old rule, and version 2, however long they are played on.
    /// Version 4 (DESIGN 6.41) marks the realism rules in the same way (World.Rules).
    /// Version 5 (DESIGN 6.42) marks One land's new way of winning.
    /// </summary>
    public sealed class SaveGame
    {
        /// <summary>2 (M16): snapshots. 3: the notables of an emptied town die. 4: the realism rules. 5: One land is held. World.Rules has each. Older saves still load.</summary>
        public const int FormatVersion = World.CurrentRules;
        /// <summary>The rules the game was begun under (World.Rules).</summary>
        internal int Rules { get { return Math.Max(2, Version); } }

        public int Version = FormatVersion;
        public ulong Seed;
        /// <summary>SimParams fields that differ from a new SimParams.</summary>
        public JsonValue Params = JsonValue.Object();
        /// <summary>The data pack the world was made with (DataPack.Write), or null for the built-in definitions.</summary>
        public JsonValue Data;
        /// <summary>The season the world had reached (World.Season, before that season's step).</summary>
        public int Season;
        /// <summary>The world's state hash at Season (0 = not checked).</summary>
        public ulong Hash;
        public readonly List<PlayerAction> Log = new List<PlayerAction>();
        /// <summary>Free text: a name, a note.</summary>
        public string Name;
        /// <summary>Which game this is a save of (the viewer's id, so each game keeps an autosave of its own), or null.</summary>
        public string Game;
        /// <summary>Snapshots of the world (M16), in season order, none after Season; the last is usually at Season.</summary>
        public readonly List<Snapshot> Snapshots = new List<Snapshot>();

        /// <summary>A save of the world as it stands. Data: the data pack it was made with; by default the one installed
        /// (DataPack.Current, null for the built-in definitions). Snapshot: whether to snapshot the world now (M16; it
        /// makes loading fast, and costs a few hundred KB for a large old world). Earlier: snapshots taken before
        /// (a SnapshotKeeper's, or a loaded save's), kept where they agree with this world's log.</summary>
        public static SaveGame Of(World w, JsonValue data = null, string name = null, bool snapshot = true, IEnumerable<Snapshot> earlier = null)
        {
            var g = new SaveGame
            {
                Version = w.Rules, Seed = w.Seed, Params = ObjectJson.Write(w.Params, new SimParams()), Data = data ?? DataPack.Current, // the installed pack, if any: worlds are made with it
                Season = w.Season, Hash = w.StateHash(), Name = name,
            };
            foreach (var a in w.Player.Log) g.Log.Add(Copy(a));
            if (earlier != null)
                foreach (var s in earlier)
                    if (s.Season < w.Season || (!snapshot && s.Season == w.Season && s.Hash == g.Hash)) g.AddSnapshot(s.Copy());
            // One of `earlier` taken of this very world and season serves as the snapshot of now.
            if (snapshot && earlier != null)
                foreach (var s in earlier)
                    if (s.TakenHere && s.Season == w.Season && s.Hash == g.Hash && s.LogCount == w.Player.Log.Count) { g.AddSnapshot(s.Copy()); snapshot = false; break; }
            if (snapshot)
            {
                try { g.AddSnapshot(Snapshot.Take(w)); }
                catch (SnapshotException) { } // a runtime whose collections the codec can't read: the save still replays
            }
            return g;
        }

        /// <summary>Adds a snapshot in season order (replacing one at the same season), if it fits the log: it must be
        /// at or before Season, and the choices it has made must be the log's first ones, all at or before its season,
        /// with the rest after it or at it. Returns whether it was kept.</summary>
        public bool AddSnapshot(Snapshot s)
        {
            if (!Fits(s)) return false;
            int i = Snapshots.FindIndex(x => x.Season >= s.Season);
            if (i < 0) Snapshots.Add(s);
            else if (Snapshots[i].Season == s.Season) Snapshots[i] = s;
            else Snapshots.Insert(i, s);
            return true;
        }

        /// <summary>Whether a snapshot fits this save's log and season (AddSnapshot).</summary>
        public bool Fits(Snapshot s)
        {
            if (s == null || s.Season > Season || s.LogCount < 0 || s.LogCount > Log.Count) return false;
            if (s.LogCount > 0 && Log[s.LogCount - 1].Season > s.Season) return false;
            if (s.LogCount < Log.Count && Log[s.LogCount].Season < s.Season) return false;
            return true;
        }

        /// <summary>The latest snapshot at or before `season`, or null.</summary>
        public Snapshot Nearest(int season)
        {
            for (int i = Snapshots.Count - 1; i >= 0; i--) if (Snapshots[i].Season <= season) return Snapshots[i];
            return null;
        }

        // ---------- JSON ----------

        public JsonValue ToJson()
        {
            var o = JsonValue.Object();
            o.Set("format", JsonValue.Of("civsim-save"));
            o.Set("version", JsonValue.Of((long)(Snapshots.Count > 0 ? Math.Max(Version, 2) : Version))); // snapshots need version 2
            if (Name != null) o.Set("name", JsonValue.Of(Name));
            if (Game != null) o.Set("game", JsonValue.Of(Game));
            o.Set("seed", JsonValue.Of(Seed));
            o.Set("season", JsonValue.Of((long)Season));
            o.Set("hash", JsonValue.Of(Hash));
            o.Set("params", Params ?? JsonValue.Object());
            o.Set("data", Data ?? JsonValue.Null());
            var log = JsonValue.Array();
            foreach (var a in Log) log.Add(ActionJson(a));
            o.Set("log", log);
            if (Snapshots.Count > 0)
            {
                var snaps = JsonValue.Array();
                foreach (var s in Snapshots) snaps.Add(s.ToJson());
                o.Set("snapshots", snaps);
            }
            return o;
        }

        public string Write(bool indent = true) { return ToJson().Write(indent); }

        public static SaveGame Parse(string text) { return FromJson(JsonValue.Parse(text)); }

        /// <summary>A save without its snapshots, for listing saves: they are most of the file and written last, so only
        /// what comes before them is read.</summary>
        public static SaveGame ReadHead(System.IO.TextReader r)
        {
            const string key = "\"snapshots\""; // inside a string its quotes would be escaped, so this is the key
            var text = new System.Text.StringBuilder();
            var chunk = new char[1 << 14];
            int n;
            while ((n = r.Read(chunk, 0, chunk.Length)) > 0)
            {
                int from = Math.Max(0, text.Length - key.Length);
                text.Append(chunk, 0, n);
                int at = text.ToString(from, text.Length - from).IndexOf(key, StringComparison.Ordinal);
                if (at < 0) continue;
                try { return Parse(text.ToString(0, from + at).TrimEnd().TrimEnd(',') + "}"); }
                catch (FormatException) { text.Append(r.ReadToEnd()); break; } // not laid out as Write does: read it all
            }
            return Parse(text.ToString());
        }

        /// <summary>A save from its JSON. Whatever is wrong with it (a field missing, of another type or out of range, an
        /// unknown choice), it is refused with a FormatException, which is what callers look for.</summary>
        public static SaveGame FromJson(JsonValue o)
        {
            try { return Read(o); }
            catch (Exception e) when (e is NullReferenceException || e is ArgumentException || e is InvalidOperationException || e is InvalidCastException || e is OverflowException)
            { throw new FormatException("a damaged save (" + e.Message + ")", e); }
        }

        private static SaveGame Read(JsonValue o)
        {
            if (o.Get("format")?.AsString() != "civsim-save") throw new FormatException("not a CivSim save");
            foreach (var key in new[] { "version", "seed", "season", "hash" })
                if (o.Get(key)?.Kind != JsonKind.Number) throw new FormatException("a damaged save (no " + key + ")");
            int version = o.Get("version").AsInt();
            if (version > FormatVersion) throw new FormatException("a save from a newer version (" + version + ")");
            var g = new SaveGame
            {
                Version = version, Name = o.Get("name")?.AsString(), Game = o.Get("game")?.AsString(), Seed = o.Get("seed").AsULong(), Season = o.Get("season").AsInt(),
                Hash = o.Get("hash").AsULong(), Params = o.Get("params") ?? JsonValue.Object(),
            };
            var data = o.Get("data");
            g.Data = data != null && data.Kind != JsonKind.Null ? data : null;
            var log = o.Get("log");
            if (log != null) foreach (var a in log.Items) g.Log.Add(ActionFrom(a));
            var snaps = o.Get("snapshots");
            if (snaps != null && snaps.Kind == JsonKind.Array) foreach (var s in snaps.Items) g.AddSnapshot(Snapshot.FromJson(s));
            return g;
        }

        private static JsonValue ActionJson(PlayerAction a)
        {
            var o = JsonValue.Object();
            o.Set("season", JsonValue.Of((long)a.Season));
            o.Set("kind", JsonValue.Of(a.Kind.ToString()));
            switch (a.Kind)
            {
                case PlayerActionKind.Intervene: o.Set("plan", ObjectJson.Write(a.Plan, new InterventionPlan())); break;
                case PlayerActionKind.Storyteller: o.Set("mode", JsonValue.Of(a.Mode.ToString())); break;
                case PlayerActionKind.StartScenario: o.Set("scenario", JsonValue.Of(a.ScenarioId)); o.Set("target", JsonValue.Of((long)a.Target)); break;
            }
            return o;
        }

        private static PlayerAction ActionFrom(JsonValue o)
        {
            var a = new PlayerAction { Season = o.Get("season").AsInt(), Kind = (PlayerActionKind)Enum.Parse(typeof(PlayerActionKind), o.Get("kind").AsString()) };
            switch (a.Kind)
            {
                case PlayerActionKind.Intervene: a.Plan = ObjectJson.Read(o.Get("plan"), new InterventionPlan()); break;
                case PlayerActionKind.Storyteller: a.Mode = (StorytellerMode)Enum.Parse(typeof(StorytellerMode), o.Get("mode").AsString()); break;
                case PlayerActionKind.StartScenario: a.ScenarioId = o.Get("scenario").AsString(); a.Target = o.Get("target").AsInt(); break;
            }
            return a;
        }

        /// <summary>This save cut at an earlier season, without replaying: the log up to and including that season's
        /// choices, no hash (it is checked only when known). For rewinding cheaply (the viewer replays it itself).</summary>
        public SaveGame Cut(int season)
        {
            if (season > Season) season = Season;
            var g = new SaveGame { Version = Version, Seed = Seed, Params = Params, Data = Data, Season = season, Hash = season == Season ? Hash : 0, Name = Name, Game = Game };
            foreach (var a in Log) if (a.Season <= season) g.Log.Add(Copy(a));
            foreach (var s in Snapshots) if (s.Season <= season) g.AddSnapshot(s.Copy()); // M16: those up to the cut
            return g;
        }

        /// <summary>A logged choice as compact JSON text (for comparing logs).</summary>
        public static string ActionText(PlayerAction a) { return ActionJson(a).Write(false); }

        public static PlayerAction Copy(PlayerAction a)
        {
            return new PlayerAction { Season = a.Season, Kind = a.Kind, Plan = a.Plan?.Clone(), Mode = a.Mode, ScenarioId = a.ScenarioId, Target = a.Target };
        }
    }

    /// <summary>Loading, rewinding and branching (M14); from the nearest snapshot (M16).</summary>
    public static class Replay
    {
        /// <summary>The parameters a save was made with.</summary>
        public static SimParams Params(SaveGame g) { return ObjectJson.Read(g.Params, new SimParams()); }

        /// <summary>A new world as the save began it: its parameters, its data pack (DataPack.Apply) and seed.</summary>
        public static World Begin(SaveGame g)
        {
            var defs = DataPack.Apply(g.Data); // null: the built-in tables (reset, should a pack be installed)
            return World.Create(defs, Params(g), g.Seed, g.Rules);
        }

        /// <summary>
        /// The world to replay `season` from (M16): the latest of the save's snapshots at or before it that restores
        /// (its data pack installed first), or, if none does, a new world (Begin). A snapshot is passed over when it is
        /// from another build or data pack, damaged, doesn't restore to its hash, or holds other choices or parameters
        /// than the save; Refused says why (null if none was). Snapshots: false always begins anew (a full replay).
        /// </summary>
        public static World Start(SaveGame g, int season, bool snapshots = true) { return Start(g, season, snapshots, out _, out _); }

        public static World Start(SaveGame g, int season, bool snapshots, out string refused) { return Start(g, season, snapshots, out refused, out _); }

        /// <summary>As Start; Used: the snapshot restored, or null for a new world.</summary>
        public static World Start(SaveGame g, int season, bool snapshots, out string refused, out Snapshot used)
        {
            refused = null; used = null;
            if (snapshots)
            {
                WorldDefs defs = null;
                string paramsText = null;
                for (int i = g.Snapshots.Count - 1; i >= 0; i--)
                {
                    var s = g.Snapshots[i];
                    if (s.Season > season || !g.Fits(s)) continue;
                    try
                    {
                        if (defs == null) defs = DataPack.Apply(g.Data);
                        var w = s.Restore(defs, true, g.Rules);
                        if (paramsText == null) paramsText = (g.Params ?? JsonValue.Object()).Write(false);
                        if (ObjectJson.Write(w.Params, new SimParams()).Write(false) != paramsText) throw new SnapshotException("a snapshot with other parameters than its save");
                        if (w.Seed != g.Seed) throw new SnapshotException("a snapshot of another seed");
                        if (w.Player.Log.Count != s.LogCount) throw new SnapshotException("a snapshot whose log doesn't match its header");
                        for (int k = 0; k < s.LogCount; k++)
                            if (ActionText(w.Player.Log[k]) != ActionText(g.Log[k])) throw new SnapshotException("a snapshot made on another branch (choice " + (k + 1) + " differs)");
                        used = s;
                        return w;
                    }
                    catch (SnapshotException e) { if (refused == null) refused = "snapshot at season " + s.Season + ": " + e.Message; }
                }
            }
            return Begin(g);
        }

        private static string ActionText(PlayerAction a) { return SaveGame.ActionText(a); }

        /// <summary>Loads a save: from its latest snapshot (M16), or from the start, replaying its log up to its season.
        /// With check, a state hash that differs from the saved one throws (the save came from another build or another
        /// data pack). Snapshots: false replays every season from the start (as version-1 saves always do), which also
        /// checks that this build's rules make the same world.</summary>
        public static World Load(SaveGame g, bool check = true, bool snapshots = true)
        {
            var w = To(g, g.Season, snapshots);
            if (check && g.Hash != 0 && w.Season == g.Season && w.StateHash() != g.Hash)
                throw new InvalidOperationException("the save does not replay to the same world (another build or data pack?)");
            return w;
        }

        /// <summary>The world as it was at `season` (at most the save's season): restored from the nearest snapshot at
        /// or before it (M16) or built anew, the rest of the log replayed up to it. Each action is applied at its
        /// season, before that season's step, as it was made.</summary>
        public static World To(SaveGame g, int season, bool snapshots = true)
        {
            if (season > g.Season) season = g.Season;
            return To(g, season, Start(g, season, snapshots), Simulator.Step);
        }

        /// <summary>Replays a save into a world already begun (Begin) or restored (Start) up to `season`, stepping with
        /// `step` (the viewer's clock, so its history records along the way). The log goes on from the choices the
        /// world has already made (PlayerState.Log). Returns the world.</summary>
        public static World To(SaveGame g, int season, World w, Action<World> step)
        {
            if (season > g.Season) season = g.Season;
            w.Rules = g.Rules; // for a world the caller made itself
            int next = w.Player.Log.Count; // M16: a restored world has made its first choices already (0 for a new one)
            while (true)
            {
                while (next < g.Log.Count && g.Log[next].Season == w.Season) Do(w, g.Log[next++]);
                if (w.Season >= season) break;
                step(w);
            }
            return w;
        }

        /// <summary>A save cut at `season` (an earlier point): the log up to it, ready to branch from, with the
        /// snapshots up to it and a new one there (M16).</summary>
        public static SaveGame Rewind(SaveGame g, int season)
        {
            if (season > g.Season) season = g.Season;
            var w = To(g, season);
            var cut = SaveGame.Of(w, g.Data, g.Name, true, g.Snapshots);
            cut.Game = g.Game;
            return cut;
        }

        /// <summary>Adds snapshots every `everyYears` years (at springs) to a save, replaying it from the start;
        /// those it has are kept. For rewinding a save made without them.</summary>
        public static void AddSnapshots(SaveGame g, int everyYears)
        {
            if (everyYears <= 0) return;
            var keep = new SnapshotKeeper(everyYears) { Thinning = false }; // as many as asked for
            var have = new HashSet<int>();
            foreach (var s in g.Snapshots) have.Add(s.Season);
            var w = Start(g, int.MinValue);
            if (w.Season > g.Season) return;
            To(g, g.Season, w, x => { if (!have.Contains(x.Season)) keep.Step(x); Simulator.Step(x); });
            if (!have.Contains(w.Season)) keep.Step(w);
            foreach (var s in keep.Taken) g.AddSnapshot(s);
        }

        /// <summary>Carries out one logged action now (as the player made it).</summary>
        public static void Do(World w, PlayerAction a)
        {
            switch (a.Kind)
            {
                case PlayerActionKind.Intervene:
                    if (PlayerSystem.Apply(w, a.Plan.Clone()) == null)
                        throw new InvalidOperationException("a logged intervention no longer applies (season " + a.Season + ", " + a.Plan.Kind + ")");
                    break;
                case PlayerActionKind.Storyteller: PlayerSystem.SetStoryteller(w, a.Mode); break;
                case PlayerActionKind.StartScenario:
                    if (Scenarios.Start(w, a.ScenarioId, a.Target) == null)
                        throw new InvalidOperationException("a logged scenario no longer starts (" + a.ScenarioId + ")");
                    break;
                case PlayerActionKind.StopScenario: Scenarios.Stop(w); break;
            }
        }
    }
}
