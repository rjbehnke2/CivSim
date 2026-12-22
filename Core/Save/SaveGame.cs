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
    /// </summary>
    public sealed class SaveGame
    {
        public const int FormatVersion = 1;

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

        /// <summary>A save of the world as it stands. Data: the data pack it was made with; by default the one installed
        /// (DataPack.Current, null for the built-in definitions).</summary>
        public static SaveGame Of(World w, JsonValue data = null, string name = null)
        {
            var g = new SaveGame
            {
                Seed = w.Seed, Params = ObjectJson.Write(w.Params, new SimParams()), Data = data ?? DataPack.Current, // the installed pack, if any: worlds are made with it
                Season = w.Season, Hash = w.StateHash(), Name = name,
            };
            foreach (var a in w.Player.Log) g.Log.Add(Copy(a));
            return g;
        }

        // ---------- JSON ----------

        public JsonValue ToJson()
        {
            var o = JsonValue.Object();
            o.Set("format", JsonValue.Of("civsim-save"));
            o.Set("version", JsonValue.Of((long)Version));
            if (Name != null) o.Set("name", JsonValue.Of(Name));
            o.Set("seed", JsonValue.Of(Seed));
            o.Set("season", JsonValue.Of((long)Season));
            o.Set("hash", JsonValue.Of(Hash));
            o.Set("params", Params ?? JsonValue.Object());
            o.Set("data", Data ?? JsonValue.Null());
            var log = JsonValue.Array();
            foreach (var a in Log) log.Add(ActionJson(a));
            o.Set("log", log);
            return o;
        }

        public string Write(bool indent = true) { return ToJson().Write(indent); }

        public static SaveGame Parse(string text) { return FromJson(JsonValue.Parse(text)); }

        public static SaveGame FromJson(JsonValue o)
        {
            if (o.Get("format")?.AsString() != "civsim-save") throw new FormatException("not a CivSim save");
            int version = o.Get("version").AsInt();
            if (version > FormatVersion) throw new FormatException("a save from a newer version (" + version + ")");
            var g = new SaveGame
            {
                Version = version, Name = o.Get("name")?.AsString(), Seed = o.Get("seed").AsULong(), Season = o.Get("season").AsInt(),
                Hash = o.Get("hash").AsULong(), Params = o.Get("params") ?? JsonValue.Object(),
            };
            var data = o.Get("data");
            g.Data = data != null && data.Kind != JsonKind.Null ? data : null;
            var log = o.Get("log");
            if (log != null) foreach (var a in log.Items) g.Log.Add(ActionFrom(a));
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
            var g = new SaveGame { Version = Version, Seed = Seed, Params = Params, Data = Data, Season = season, Hash = season == Season ? Hash : 0, Name = Name };
            foreach (var a in Log) if (a.Season <= season) g.Log.Add(Copy(a));
            return g;
        }

        public static PlayerAction Copy(PlayerAction a)
        {
            return new PlayerAction { Season = a.Season, Kind = a.Kind, Plan = a.Plan?.Clone(), Mode = a.Mode, ScenarioId = a.ScenarioId, Target = a.Target };
        }
    }

    /// <summary>Loading, rewinding and branching (M14).</summary>
    public static class Replay
    {
        /// <summary>The parameters a save was made with.</summary>
        public static SimParams Params(SaveGame g) { return ObjectJson.Read(g.Params, new SimParams()); }

        /// <summary>A new world as the save began it: its parameters, its data pack (DataPack.Apply) and seed.</summary>
        public static World Begin(SaveGame g)
        {
            var defs = DataPack.Apply(g.Data); // null: the built-in tables (reset, should a pack be installed)
            return World.Create(defs, Params(g), g.Seed);
        }

        /// <summary>Loads a save: builds the world and replays its log up to its season. With check, a state hash that
        /// differs from the saved one throws (the save came from another build or another data pack).</summary>
        public static World Load(SaveGame g, bool check = true)
        {
            var w = To(g, g.Season);
            if (check && g.Hash != 0 && w.Season == g.Season && w.StateHash() != g.Hash)
                throw new InvalidOperationException("the save does not replay to the same world (another build or data pack?)");
            return w;
        }

        /// <summary>The world as it was at `season` (at most the save's season): built anew, the log replayed up to it.
        /// Each action is applied at its season, before that season's step, as it was made.</summary>
        public static World To(SaveGame g, int season) { return To(g, season, Begin(g), Simulator.Step); }

        /// <summary>Replays a save into a world already begun (Begin) up to `season`, stepping with `step` (the
        /// viewer's clock, so its history records along the way). Returns the world.</summary>
        public static World To(SaveGame g, int season, World w, Action<World> step)
        {
            if (season > g.Season) season = g.Season;
            int next = 0;
            while (true)
            {
                while (next < g.Log.Count && g.Log[next].Season == w.Season) Do(w, g.Log[next++]);
                if (w.Season >= season) break;
                step(w);
            }
            return w;
        }

        /// <summary>A save cut at `season` (an earlier point): the log up to it, ready to branch from.</summary>
        public static SaveGame Rewind(SaveGame g, int season)
        {
            if (season > g.Season) season = g.Season;
            var w = To(g, season);
            var cut = SaveGame.Of(w, g.Data, g.Name);
            return cut;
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
