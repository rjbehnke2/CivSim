using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using CivSim.Core.Data;
using CivSim.Core.Player;
using CivSim.Core.Rng;
using CivSim.Core.Save;
using CivSim.Core.Simulation;
using WorldSnapshot = CivSim.Core.Save.Snapshot;

// M16 (DESIGN 6.27): snapshots of the whole world, for fast loading and rewinding.
public static partial class Program
{
    static void SnapshotTests()
    {
        Run("Snapshot: the codec keeps doubles, identity, cycles and dictionary slots exactly", Test_SnapCodec);
        Run("Snapshot: restored worlds step to the same hash over many seeds and long spans", Test_SnapSeeds);
        Run("Snapshot: a played world (levers, fate, scenario, storyteller) continues exactly", Test_SnapPlayed);
        Run("Snapshot: a world under a data pack restores, and not under another pack", Test_SnapDataPack);
        Run("Snapshot: saves load and rewind from the nearest snapshot; version 1 still loads", Test_SnapSaves);
        Run("Snapshot: refusals fall back to replaying the log", Test_SnapRefusals);
        Run("Snapshot: the compiled writers write the reflection path's bytes", Test_SnapCompiled);
        Run("Snapshot: a save reuses a snapshot taken of the same world and season", Test_SnapReuse);
        Run("Snapshot: a save's head reads without its snapshots", Test_SaveHead);
        Run("Snapshot: loading from a snapshot is much faster than replaying (read this one)", Test_SnapTiming);
    }

    static bool SnapSameBytes(World a, World b) { return WorldSnapshot.Take(a).Data.SequenceEqual(WorldSnapshot.Take(b).Data); }

    /// <summary>Steps both worlds `years` years, comparing their hashes every season; returns the first season they
    /// differ at, or int.MinValue.</summary>
    static int SnapTwinSteps(World a, World b, int years, Action<World> each = null)
    {
        for (int i = 0; i < 4 * years; i++)
        {
            if (each != null) { each(a); each(b); }
            Simulator.Step(a); Simulator.Step(b);
            if (a.StateHash() != b.StateHash()) return a.Season;
        }
        return int.MinValue;
    }

    static void Test_SnapCodec()
    {
        // Dictionaries and sets with holes: the copy enumerates as the original does, now and after more adds and removes.
        var rng = new Pcg32(1601);
        bool same = true; int holes = 0, copies = 0;
        for (int trial = 0; trial < 40; trial++)
        {
            var d = new Dictionary<long, int>(); var hs = new HashSet<int>();
            Dictionary<long, int> dc = null; HashSet<int> hc = null;
            for (int op = 0; op < 400; op++)
            {
                if (op == 150 + trial)
                {
                    dc = WorldSnapshot.CopyGraph(d); hc = WorldSnapshot.CopyGraph(hs); copies++;
                    holes += Math.Max(0, 64 - d.Count);
                    if (!d.SequenceEqual(dc) || !hs.SequenceEqual(hc)) same = false;
                }
                long k = rng.NextInt(60); bool add = rng.NextDouble() < 0.55;
                foreach (var x in dc == null ? new[] { d } : new[] { d, dc }) { if (add) x[k] = op; else x.Remove(k); }
                foreach (var x in hc == null ? new[] { hs } : new[] { hs, hc }) { if (add) x.Add((int)k); else x.Remove((int)k); }
                if (dc != null && (!d.SequenceEqual(dc) || !hs.SequenceEqual(hc))) same = false;
            }
        }
        Check(same && copies == 40, "dictionaries and sets with holes copy to the same order, and stay in step under 250 more random adds and removes (40 trials)");
        // A copy of a copy has the same bytes (the layout itself is copied, not just the order).
        var dd = new Dictionary<long, double>(); for (int i = 0; i < 20; i++) dd[i * 7] = i; dd.Remove(14); dd.Remove(70); dd.Remove(0);
        var d1 = WorldSnapshot.CopyGraph(dd); d1[999] = 1; dd[999] = 1;
        Check(dd.Keys.SequenceEqual(d1.Keys) && dd.Keys.ToList().IndexOf(999) == 0, "a new key fills the hole the original fills next (the last freed, key 0's) (" + string.Join(",", d1.Keys.Take(4)) + ")");

        // Doubles bit for bit, shared objects stay shared, cycles close.
        var values = new List<double> { 0, -0.0, double.Epsilon, -double.Epsilon, double.MaxValue, double.NaN, BitConverter.Int64BitsToDouble(0x7FF0000000000123), double.PositiveInfinity, 1.0 / 3 };
        for (int i = 0; i < 100; i++) values.Add(rng.NextGaussian() * Math.Pow(10, rng.NextInt(600) - 300));
        var arr = values.ToArray();
        var back = WorldSnapshot.CopyGraph(new object[] { values, arr });
        var bl = (List<double>)back[0]; var ba = (double[])back[1];
        bool bits = true;
        for (int i = 0; i < values.Count; i++)
            if (BitConverter.DoubleToInt64Bits(bl[i]) != BitConverter.DoubleToInt64Bits(values[i]) || BitConverter.DoubleToInt64Bits(ba[i]) != BitConverter.DoubleToInt64Bits(arr[i])) bits = false;
        Check(bits, "doubles round-trip bit for bit, -0, NaN payloads and subnormals included (" + values.Count + " values)");
        var ev = new WorldEvent { Id = 7, Type = WorldEventType.Famine, Severity = 0.3 };
        ev.Causes.Add(3);
        var plan = new InterventionPlan { Kind = LeverKind.Contingency, Strength = 0.25 };
        plan.Then = plan; // a cycle
        var g = WorldSnapshot.CopyGraph(new object[] { ev, new List<WorldEvent> { ev, ev }, plan });
        var gl = (List<WorldEvent>)g[1]; var gp = (InterventionPlan)g[2];
        Check(!ReferenceEquals(g[0], ev) && ReferenceEquals(g[0], gl[0]) && ReferenceEquals(gl[0], gl[1]) && gl[0].Causes.SequenceEqual(new ulong[] { 3 }), "an object met twice is one object in the copy");
        Check(ReferenceEquals(gp.Then, gp) && gp.Strength == 0.25 && gp.Kind == LeverKind.Contingency, "and a cycle closes on itself");
        bool threw = false;
        try { WorldSnapshot.CopyGraph(new object[] { new Func<int>(() => 1) }); } catch (SnapshotException) { threw = true; }
        Check(threw, "what the codec can't write (a delegate) is refused");
    }

    static void Test_SnapCompiled()
    {
        int differ = 0, n = 0;
        foreach (ulong seed in new ulong[] { 1, 7, 2026 })
        {
            var w = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), new SimParams(), seed);
            for (int years = 0; years < 3; years++)
            {
                var fast = WorldSnapshot.Take(w); var slow = WorldSnapshot.Take(w, compiled: false); n++;
                if (fast.RawBytes != slow.RawBytes || !fast.Data.SequenceEqual(slow.Data)) differ++;
                var target = w.Settlements.First(t => t.Alive);
                PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Drought, Settlement = target.Id, Strength = 0.5, Years = 2 });
                for (int i = 0; i < 4 * 40; i++) Simulator.Step(w);
            }
        }
        Check(differ == 0, "compiled and reflected snapshots are the same bytes (" + (n - differ) + " of " + n + ")");
    }

    static void Test_SaveHead()
    {
        var w = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), new SimParams(), 1603);
        for (int i = 0; i < 20; i++) Simulator.Step(w);
        Scenarios.Start(w, Scenarios.City);
        var g = SaveGame.Of(w, null, "a name with \"snapshots\": in it"); g.Game = "20261223-1";
        foreach (bool indent in new[] { true, false })
        {
            string text = g.Write(indent);
            var reader = new StringReader(text);
            var head = SaveGame.ReadHead(reader);
            Check(head.Season == g.Season && head.Seed == g.Seed && head.Hash == g.Hash && head.Name == g.Name && head.Game == g.Game && head.Log.Count == 1
                && head.Log[0].ScenarioId == Scenarios.City && head.Snapshots.Count == 0 && reader.ReadToEnd().Length > text.Length / 2, "the head has all but the snapshots, and most of the file is not read (indent " + indent + ")");
        }
        var back = SaveGame.Parse(g.Write());
        Check(back.Game == g.Game && back.Cut(4).Game == g.Game, "the game's id is saved, and kept by a cut");
        var bare = SaveGame.Of(w, null, null, false);
        Check(SaveGame.ReadHead(new StringReader(bare.Write())).Season == w.Season && !bare.Write().Contains("\"game\""), "a save with no snapshots reads whole; one with no game id says nothing of it");
        bool refused = false;
        try { SaveGame.ReadHead(new StringReader("{ \"format\": \"civsim-save\", \"snapshots\": [")); } catch (FormatException) { refused = true; } catch (Exception e) { Console.WriteLine("  " + e.GetType().Name); }
        Check(refused, "a damaged file is refused as Parse refuses it");
    }

    static void Test_SnapReuse()
    {
        var w = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), new SimParams(), 1602);
        for (int i = 0; i < 40; i++) Simulator.Step(w);
        var taken = WorldSnapshot.Take(w);
        var g = SaveGame.Of(w, null, null, true, new[] { taken });
        Check(g.Snapshots.Count == 1 && ReferenceEquals(g.Snapshots[0].Data, taken.Data), "the snapshot of now is reused, not taken again");
        var read = WorldSnapshot.FromJson(taken.ToJson());
        Check(!ReferenceEquals(SaveGame.Of(w, null, null, true, new[] { read }).Snapshots[0].Data, read.Data), "one read from a file is not trusted to be this build's");
        // A choice made in the same season makes the earlier snapshot stale.
        var s = w.Settlements.First(t => t.Alive);
        Check(PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Bounty, Settlement = s.Id, Strength = 0.3, Years = 1 }) != null, "a lever acts");
        var after = SaveGame.Of(w, null, null, true, new[] { taken });
        Check(after.Snapshots.Count == 1 && after.Snapshots[0].LogCount == 1 && Replay.Load(SaveGame.Parse(after.Write())).StateHash() == w.StateHash(), "after a choice a new one is taken, and the save loads");
        // Deflated on workers while the world goes on: the bytes are those of the moment it was taken.
        var expect = WorldSnapshot.Take(w).Data; var held = WorldSnapshot.Take(w);
        var a = System.Threading.Tasks.Task.Run(() => held.Data); var b = System.Threading.Tasks.Task.Run(() => held.Copy().Data);
        for (int i = 0; i < 8; i++) Simulator.Step(w);
        Check(a.Result.SequenceEqual(expect) && b.Result.SequenceEqual(expect), "a snapshot packed on a worker while the world steps holds the world as it was");
    }

    static void Test_SnapSeeds()
    {
        int worlds = 0, bad = 0, badBytes = 0, badJson = 0;
        var rng = new Pcg32(1602);
        foreach (ulong seed in new ulong[] { 1611, 1612, 1613, 1614, 1615, 1616 })
        {
            var w = SmallWorld(seed, 12);
            int at = 4 * (10 + rng.NextInt(40)) + rng.NextInt(4); // any season, not just springs
            while (w.Season < at) Simulator.Step(w);
            var snap = WorldSnapshot.Take(w);
            var json = SaveGame.Of(w).Write(false);
            var viaJson = SaveGame.Parse(json).Snapshots.Last();
            if (!viaJson.Data.SequenceEqual(snap.Data) || viaJson.Hash != snap.Hash || viaJson.Season != w.Season) badJson++;
            var r = viaJson.Restore(w.Defs);
            worlds++;
            int diverged = SnapTwinSteps(w, r, 100);
            if (diverged != int.MinValue) { bad++; Console.WriteLine("  seed " + seed + " diverged at season " + diverged + " (restored at " + at + ")"); }
            if (!SnapSameBytes(w, r)) badBytes++;
        }
        Check(badJson == 0, "a snapshot round-trips through a save's JSON (" + worlds + " worlds)");
        Check(bad == 0, "restored at a random season (any of the four), each of " + worlds + " worlds steps 100 years to the same hash every season");
        Check(badBytes == 0, "and then snapshots to the same bytes (every field, not only what the hash reads)");

        // A long span: restored at year 20 of a 50-settlement world and run 250 years.
        var big = SmallWorld(1617, 50);
        while (big.Season < 4 * 20) Simulator.Step(big);
        var rb = WorldSnapshot.Take(big).Restore(big.Defs);
        int d2 = SnapTwinSteps(big, rb, 250);
        Console.WriteLine("  six 12-settlement worlds restored and run 100 years; a 50-settlement world restored at year 20 and run to year 270: hash " + big.StateHash().ToString("x16") + " (restored " + rb.StateHash().ToString("x16") + ")");
        Check(d2 == int.MinValue && SnapSameBytes(big, rb), "a 50-settlement world restored at year 20 runs 250 years alike (hash " + big.StateHash().ToString("x16") + ", " + big.Chronicle.Count + " events, " + big.Characters.Count + " characters)");
        // Restoring a restored world, at a later season.
        var rr = WorldSnapshot.Take(rb).Restore(rb.Defs);
        Check(SnapTwinSteps(big, rr, 10) == int.MinValue, "and a snapshot of the restored world restores alike");
    }

    /// <summary>A played world with every kind of thing in force: people and environment levers, a scenario, the
    /// storyteller (Chaos), and the fate levers (a prophecy, a curse on a house, a standing order) waiting.</summary>
    static World SnapPlayed(ulong seed)
    {
        var w = PlayedWorld(seed, 60, p => { p.PlayerInfluenceMax = 1e6; p.WarRate = 0.05; });
        w.Player.Influence = 1e5;
        var pol = w.Polities.Where(p => !p.Ended && RealmLevers.RulerOf(w, p) != null && p.Members.Count > 0).OrderByDescending(p => p.Members.Count).ThenBy(p => p.Id).FirstOrDefault();
        var town = w.Settlements.Where(s => s.Alive && s.Population > 0).OrderByDescending(s => s.Population).First().Id;
        int capital = pol != null ? pol.Capital : town;
        var applied = new List<string>();
        void Try(InterventionPlan plan) { if (PlayerSystem.Check(w, plan, out _) && PlayerSystem.Apply(w, plan) != null) applied.Add(plan.Kind.ToString()); }
        Try(new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = capital, Condition = (int)FateCondition.Famine, Years = 15 });
        if (pol != null) { var ruler = RealmLevers.RulerOf(w, pol); Try(new InterventionPlan { Kind = LeverKind.Curse, House = ruler.HouseId >= 0 ? ruler.HouseId : ruler.Id, Years = 8 }); }
        Try(new InterventionPlan { Kind = LeverKind.Contingency, Settlement = town, Condition = (int)FateCondition.Famine, Years = 15, Then = new InterventionPlan { Kind = LeverKind.Plague, Settlement = town, Strength = 0.5 } });
        if (pol != null) Try(new InterventionPlan { Kind = LeverKind.Omen, Polity = pol.Id, Sign = -1 });
        Try(new InterventionPlan { Kind = LeverKind.HarshWinter, Settlement = town, Strength = 0.7, Years = 3, Radius = 1 });
        Simulator.Run(w, 4 * 2 + 2); // mid-year, with all of it in force
        return w;
    }

    static void Test_SnapPlayed()
    {
        int bad = 0, n = 0;
        foreach (ulong seed in new ulong[] { 1621, 1622, 1623, 1624 })
        {
            var w = SnapPlayed(seed);
            n++;
            var fate = w.Player.Interventions.Where(iv => !iv.Ended && (iv.Plan.Kind == LeverKind.Prophecy || iv.Plan.Kind == LeverKind.Curse || iv.Plan.Kind == LeverKind.Contingency)).ToList();
            if (seed == 1621)
                Check(fate.Count >= 2 && w.Player.Scenario != null && w.Player.Storyteller == StorytellerMode.Chaos && w.Player.Log.Count >= 6,
                    "the played world has fate levers in force (" + string.Join(", ", fate.Select(iv => iv.Plan.Kind)) + "), a scenario, the storyteller and " + w.Player.Log.Count + " choices");
            var r = SaveGame.Parse(SaveGame.Of(w).Write()).Snapshots.Last().Restore(w.Defs);
            bool kept = r.Player.Log.Select(SaveGame.ActionText).SequenceEqual(w.Player.Log.Select(SaveGame.ActionText))
                && r.Player.Interventions.Count == w.Player.Interventions.Count && r.Player.Influence == w.Player.Influence
                && r.Player.Scenario.History.Count == w.Player.Scenario.History.Count && r.Player.Scenario.Cursor == w.Player.Scenario.Cursor
                && r.Chronicle.Count == w.Chronicle.Count && r.MindCursor == w.MindCursor && r.Budget.Hash(1) == w.Budget.Hash(1)
                && r.Player.Interventions.Zip(w.Player.Interventions, (a, b) => ObjectJson.Write(a.Plan).Write(false) == ObjectJson.Write(b.Plan).Write(false) && a.Event == b.Event && a.Ended == b.Ended).All(x => x);
            if (!kept) { bad++; Console.WriteLine("  seed " + seed + ": the restored player state differs"); continue; }
            // Go on alike, the player acting the same in both a few years on (a new intervention, a storyteller change).
            int s0 = w.Season;
            int d = SnapTwinSteps(w, r, 80, x =>
            {
                if (x.Season == s0 + 4 * 6) { var t = x.Settlements.Where(s => s.Alive && s.Population > 0).OrderBy(s => s.Id).First(); PlayerSystem.Apply(x, new InterventionPlan { Kind = LeverKind.Bounty, Settlement = t.Id, Strength = 0.8, Years = 2 }); }
                if (x.Season == s0 + 4 * 12) PlayerSystem.SetStoryteller(x, StorytellerMode.Drama);
            });
            Console.WriteLine("  played world " + seed + ": " + w.Player.Log.Count + " choices, " + w.Player.Interventions.Count + " interventions; after 80 years hash " + w.StateHash().ToString("x16") + " (restored " + r.StateHash().ToString("x16") + ")");
            if (d != int.MinValue || !SnapSameBytes(w, r)) { bad++; Console.WriteLine("  seed " + seed + " diverged at season " + d); }
            else if (seed == 1621)
                Check(r.Player.Interventions.Count(iv => iv.ByStoryteller) > 0 && r.Player.Log.Count == w.Player.Log.Count,
                    "80 years on: " + r.Player.Interventions.Count + " interventions (" + r.Player.Interventions.Count(iv => iv.ByStoryteller) + " by the storyteller), scenario " + r.Player.Scenario.Id + " outcome " + r.Player.Scenario.Outcome + ", hash " + r.StateHash().ToString("x16"));
        }
        Check(bad == 0, "restored with the log, interventions in force (fate cursors, reserves), storyteller, scenario and its history, budget and chronicle, each of " + n + " played worlds goes on to the same hash and bytes for 80 years");
    }

    static void Test_SnapDataPack()
    {
        var root = RepoRoot();
        if (root == null) { Check(false, "found the repo root"); return; }
        try
        {
            var mod = JsonValue.Parse(File.ReadAllText(Path.Combine(root, "data", "example-mod.json")));
            var defs = DataPack.Apply(mod);
            var p = DataPack.Params(mod, new SimParams { Settlements = 12 });
            var w = World.Create(defs, p, 1631);
            Simulator.Run(w, 4 * 30 + 1);
            w.Player.Influence = 100;
            PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Drought, Settlement = w.Settlements.First(s => s.Alive).Id, Strength = 0.6, Years = 2 });
            Simulator.Run(w, 4 * 3);
            var text = SaveGame.Of(w, mod, "modded").Write(false);
            ulong hash = w.StateHash();
            DataPack.Reset();
            var g = SaveGame.Parse(text);
            var r = Replay.Start(g, g.Season, true, out string refused);
            Check(refused == null && r.Season == w.Season && r.StateHash() == hash, "a modded world loads from its snapshot with its pack installed (" + (refused ?? "no refusals") + ")");
            bool alike = SnapTwinSteps(w, r, 60) == int.MinValue && SnapSameBytes(w, r);
            Console.WriteLine("  example-mod world after 60 more years: hash " + w.StateHash().ToString("x16") + " (restored " + r.StateHash().ToString("x16") + ")");
            Check(alike, "and runs 60 years alike under the pack (hash " + w.StateHash().ToString("x16") + ")");
            // Under the built-in definitions the snapshot is refused (another data pack), and the load falls back.
            DataPack.Reset();
            bool threw = false;
            try { g.Snapshots.Last().Restore(DataPack.Apply(null)); } catch (SnapshotException e) { threw = e.Message.Contains("another data pack"); }
            Check(threw, "restored under the built-in definitions, the snapshot is refused as from another pack");
            var gNone = SaveGame.Parse(text); gNone.Data = null;
            var fallback = Replay.Start(gNone, gNone.Season, true, out refused);
            Check(refused != null && fallback.Season == 0 && fallback.Player.Log.Count == 0, "a save stripped of its pack passes over its snapshot (" + refused + ")");
        }
        finally { DataPack.Reset(); }
    }

    static void Test_SnapSaves()
    {
        var w = PlayedWorld(1641, 60);
        // A keeper while playing on: a snapshot every 5 years.
        var keeper = new SnapshotKeeper(5);
        for (int i = 0; i < 4 * 20; i++) { keeper.Step(w); if (i == 4 * 7 + 1) PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Bounty, Settlement = w.Settlements.First(s => s.Alive).Id, Strength = 0.5, Years = 1 }); Simulator.Step(w); }
        var g = SaveGame.Of(w, null, "kept", true, keeper.Taken);
        Check(g.Version == SaveGame.FormatVersion && g.Snapshots.Count == keeper.Taken.Count + 1 && g.Snapshots.Last().Season == w.Season, "a save holds the keeper's snapshots and one at its season (" + g.Snapshots.Count + ")");
        var text = g.Write();
        var g2 = SaveGame.Parse(text);
        Check(g2.Write() == text && g2.Snapshots.Count == g.Snapshots.Count, "and its text round-trips");
        var fast = Replay.Load(g2);
        var slow = Replay.Load(g2, true, false);
        Check(fast.StateHash() == w.StateHash() && slow.StateHash() == w.StateHash(), "it loads from its snapshot and by full replay to the same hash (" + w.StateHash().ToString("x16") + ")");
        Check(SnapSameBytes(fast, slow) && SnapSameBytes(fast, w), "the loaded, replayed and original worlds are the same in every field");
        Check(SaveGame.Of(fast, null, "kept", true, g2.Snapshots).Write() == text, "saving the loaded world gives the same save");
        // Rewinding uses the nearest earlier snapshot, and gives what a full replay gives.
        bool rewound = true;
        foreach (int year in new[] { 62, 65, 69, 70, 78 })
        {
            int season = 4 * year + (year % 3);
            var a = Replay.To(g2, season); var b = Replay.To(g2, season, false);
            if (a.StateHash() != b.StateHash() || a.Season != b.Season || a.Player.Log.Count != b.Player.Log.Count) { rewound = false; Console.WriteLine("  rewind to " + season + " differs"); }
        }
        Check(rewound, "rewinding to five seasons between snapshots gives the world a full replay gives");
        var cut = Replay.Rewind(g2, 4 * 68 + 2);
        Check(cut.Snapshots.Count > 0 && cut.Snapshots.All(s => s.Season <= cut.Season) && cut.Snapshots.Last().Season == cut.Season && Replay.Load(SaveGame.Parse(cut.Write())).StateHash() == Replay.To(g2, 4 * 68 + 2, false).StateHash(),
            "a rewound save keeps the snapshots before the cut and one at it (" + cut.Snapshots.Count + "), and loads");
        var c2 = g2.Cut(4 * 66);
        Check(c2.Snapshots.All(s => s.Season <= 4 * 66) && c2.Snapshots.Count == g2.Snapshots.Count(s => s.Season <= 4 * 66) && Replay.To(c2, c2.Season).StateHash() == Replay.To(g2, 4 * 66, false).StateHash(), "Cut keeps the snapshots up to the cut");
        // Snapshots added to a save made without them.
        var bare = SaveGame.Of(w, null, null, false);
        Check(bare.Snapshots.Count == 0 && !bare.Write().Contains("snapshots"), "a save can be made without snapshots");
        Replay.AddSnapshots(bare, 10);
        Check(bare.Snapshots.Count >= 8 && bare.Snapshots.All(s => World.SeasonOfYear(s.Season) == 0 && World.YearOf(s.Season) % 10 == 0) && Replay.To(bare, 4 * 75).StateHash() == Replay.To(g2, 4 * 75, false).StateHash(),
            "AddSnapshots puts one every 10 years (" + bare.Snapshots.Count + ") and they rewind alike");
        // Version 1 (M14): no snapshots, and still loads. (Of a world under the old rules, as any such save is.)
        w = PlayedWorld(1641, 60, null, 3);
        var v1 = JsonValue.Parse(SaveGame.Of(w, null, null, false).Write());
        v1.Set("version", JsonValue.Of(1L)); v1.Fields.RemoveAll(f => f.Key == "snapshots");
        var g1 = SaveGame.Parse(v1.Write(true));
        Check(g1.Version == 1 && g1.Snapshots.Count == 0 && Replay.Load(g1).StateHash() == w.StateHash(), "a version-1 save loads by replaying its log");
    }

    static void Test_SnapRefusals()
    {
        var w = PlayedWorld(1651, 50);
        var g = SaveGame.Of(w);
        string text = g.Write(false);
        string refused;
        // Another build: a field this build doesn't have.
        var s = g.Snapshots.Last();
        var other = SnapRewrite(s, raw => SnapReplace(raw, "Influence:System.Double;", "Influenca:System.Double;"));
        bool threw = false;
        try { other.Restore(w.Defs); } catch (SnapshotException e) { threw = e.Message.Contains("other fields"); Console.WriteLine("  (" + e.Message + ")"); }
        Check(threw, "a snapshot whose classes have other fields is refused");
        var gOther = SaveGame.Parse(text); gOther.Snapshots[gOther.Snapshots.Count - 1] = other;
        var lw = Replay.Start(gOther, gOther.Season, true, out refused);
        Check(refused != null && Replay.Load(gOther).StateHash() == w.StateHash(), "and the save loads by replaying its log instead");
        // Damaged bytes, a newer format, a hash that doesn't match.
        var damaged = SaveGame.Parse(text); damaged.Snapshots[0].Data = damaged.Snapshots[0].Data.Take(damaged.Snapshots[0].Data.Length / 2).ToArray();
        Replay.Start(damaged, damaged.Season, true, out refused);
        Check(refused != null && refused.Contains("damaged") && Replay.Load(damaged).StateHash() == w.StateHash(), "a damaged snapshot is passed over (" + refused + ")");
        var newer = SaveGame.Parse(text.Replace("\"format\":1,", "\"format\":9,"));
        Replay.Start(newer, newer.Season, true, out refused);
        Check(refused != null && Replay.Load(newer).StateHash() == w.StateHash(), "a snapshot in a newer format is passed over (" + refused + ")");
        var wrongHash = SaveGame.Parse(text); wrongHash.Snapshots[0].Hash ^= 1;
        threw = false;
        try { wrongHash.Snapshots[0].Restore(w.Defs); } catch (SnapshotException) { threw = true; }
        Check(threw, "a snapshot whose hash doesn't match its header is refused");
        var badHash = SnapRewrite(s, raw => raw, hashFlip: true);
        threw = false;
        try { badHash.Restore(w.Defs); } catch (SnapshotException e) { threw = e.Message.Contains("its hash"); }
        Check(threw, "a snapshot that doesn't restore to its own hash is refused");
        // A snapshot from another branch: the same seasons, another choice.
        var branch = Replay.Load(g);
        var bLog = SaveGame.Of(branch, null, null, false);
        bLog.Log[0].Plan.Strength = bLog.Log[0].Plan.Strength * 0.5;
        bLog.AddSnapshot(g.Snapshots.Last());
        Replay.Start(bLog, bLog.Season, true, out refused);
        Check(refused != null && refused.Contains("another branch"), "a snapshot made on another branch is passed over (" + refused + ")");
        Check(!SaveGame.Parse(text).Fits(new WorldSnapshot { Season = g.Season + 4, LogCount = 0 }), "and none after the save's season fits");
        // A save from a newer version is still refused.
        threw = false;
        try { SaveGame.Parse(text.Replace("\"version\":" + SaveGame.FormatVersion, "\"version\":" + (SaveGame.FormatVersion + 1))); } catch (FormatException) { threw = true; }
        Check(threw, "a save from a newer version is refused");
    }

    /// <summary>A copy of a snapshot with its raw (inflated) bytes changed by `edit`, its hash field flipped if asked
    /// (header and outer field alike, so only the restored world's hash disagrees).</summary>
    static WorldSnapshot SnapRewrite(WorldSnapshot s, Func<byte[], byte[]> edit, bool hashFlip = false)
    {
        var ms = new MemoryStream();
        using (var z = new System.IO.Compression.DeflateStream(new MemoryStream(s.Data), System.IO.Compression.CompressionMode.Decompress)) z.CopyTo(ms);
        var raw = edit(ms.ToArray());
        var c = s.Copy();
        if (hashFlip) { raw = (byte[])raw.Clone(); raw[12] ^= 1; c.Hash ^= 1; } // the hash's first byte, after "CSNP", the version and the season
        var o = new MemoryStream();
        using (var z = new System.IO.Compression.DeflateStream(o, System.IO.Compression.CompressionLevel.Fastest, true)) z.Write(raw, 0, raw.Length);
        c.Data = o.ToArray(); c.RawBytes = raw.Length;
        return c;
    }

    static byte[] SnapReplace(byte[] raw, string from, string to)
    {
        var a = System.Text.Encoding.UTF8.GetBytes(from); var b = System.Text.Encoding.UTF8.GetBytes(to);
        var res = (byte[])raw.Clone();
        for (int i = 0; i + a.Length <= res.Length; i++)
        {
            bool m = true;
            for (int j = 0; j < a.Length && m; j++) if (res[i + j] != a[j]) m = false;
            if (m) { Array.Copy(b, 0, res, i, b.Length); return res; }
        }
        return res;
    }

    static void Test_SnapTiming()
    {
        var w = SmallWorld(1661, 30);
        var sw = Stopwatch.StartNew();
        Simulator.Run(w, 4 * 120);
        double run = sw.Elapsed.TotalMilliseconds;
        var g = SaveGame.Parse(SaveGame.Of(w).Write(false));
        var s = g.Snapshots.Last();
        sw.Restart(); var a = Replay.Load(g, true, false); double replay = sw.Elapsed.TotalMilliseconds;
        sw.Restart(); var b = Replay.Load(g); double load = sw.Elapsed.TotalMilliseconds;
        sw.Restart(); WorldSnapshot.Take(w); double take = sw.Elapsed.TotalMilliseconds;
        Console.WriteLine("  30 settlements, 120 years (" + w.Chronicle.Count + " events, " + w.Characters.Count + " characters): run " + run.ToString("F0") + " ms; snapshot "
            + (s.RawBytes / 1024) + " KB raw, " + (s.Data.Length / 1024) + " KB deflated, taken in " + take.ToString("F0") + " ms; load by replay " + replay.ToString("F0") + " ms, from the snapshot " + load.ToString("F0") + " ms");
        Check(a.StateHash() == b.StateHash() && b.StateHash() == w.StateHash(), "both loads reach the save's hash");
        Check(load * 4 < replay, "loading from the snapshot is at least 4 times faster than replaying (" + (replay / Math.Max(1, load)).ToString("F0") + "x)");
    }
}
