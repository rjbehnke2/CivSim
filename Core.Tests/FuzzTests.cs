using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using CivSim.Core.Data;
using CivSim.Core.Player;
using CivSim.Core.Rng;
using CivSim.Core.Save;
using CivSim.Core.Simulation;
using CivSim.Core.Stats;

// DESIGN 6.38: nothing the player can do may stop, crash or poison the game. Short fixed-seed runs of the fuzzer
// (Sim.Cli/FuzzGame.cs; `civsim fuzz` plays longer ones), and a test for each bug it has found.
public static partial class Program
{
    static void FuzzTests()
    {
        Run("Fuzz: random and hostile play on fixed seeds, every step timed and every season checked", Test_FuzzShort);
        Run("Fuzz: the watchdog notices a game that stops", Test_FuzzWatchdog);
        Run("Robust: the normal CDF ends on any number", Test_CdfEnds);
        Run("Robust: plans out of range are refused, and forecast at once", Test_WildPlans);
        Run("Robust: forecasts about people name them, and need no town", Test_PeopleForecasts);
        Run("Robust: a town nobody is left in, with no neighbour, takes its notables with it", Test_LastTownEmpties);
        Run("Robust: saves from before emptied towns lost their notables load and play on as they did", Test_OldEmptyTowns);
        Run("Robust: prices where nobody is left are numbers", Test_EmptyPrices);
        Run("Robust: damaged JSON is refused, not crashed on", Test_DamagedJson);
        Run("Robust: damaged saves are refused, not crashed on", Test_DamagedSaves);
        Run("Robust: damaged snapshots are refused, not crashed on", Test_DamagedSnapshots);
        Run("Robust: a snapshot needs little stack, however long the game", Test_SnapshotStack);
    }

    /// <summary>Runs an action on a thread of its own; false if it is not done in time (the thread is left behind).
    /// What it throws is thrown here.</summary>
    static bool Within(double seconds, Action a, int stackBytes = 0)
    {
        Exception thrown = null;
        var t = new Thread(() => { try { a(); } catch (Exception e) { thrown = e; } }, stackBytes) { IsBackground = true };
        t.Start();
        if (!t.Join(TimeSpan.FromSeconds(seconds))) return false;
        if (thrown != null) throw new Exception(thrown.Message, thrown);
        return true;
    }

    static void Test_FuzzShort()
    {
        var games = new[]
        {
            new FuzzOptions { Seed = 1, Years = 25 },
            new FuzzOptions { Seed = 2, Years = 40, Settlements = 12, Scenario = Scenarios.Feed },
            new FuzzOptions { Seed = 4, Years = 25, Settlements = 30, Profile = "rich" },
            new FuzzOptions { Seed = 11, Years = 40, Settlements = 20, Profile = "rich", Scenario = Scenarios.Peace },
            new FuzzOptions { Seed = 150, Years = 80, Settlements = 1, Profile = "rich", Scenario = Scenarios.City }, // its one town dies out
        };
        foreach (var o in games)
        {
            o.LimitSeconds = 60;
            var g = new FuzzGame(o);
            Check(g.Run(), "seed " + o.Seed + " (" + g.Title + "): " + g.Failure);
            Check(g.Seasons >= 4 * o.Years && g.Forecasts > 0, "seed " + o.Seed + " was played (" + g.Seasons + " seasons, " + g.Acted + " acts, " + g.Forecasts + " forecasts)");
        }
    }

    static void Test_FuzzWatchdog()
    {
        var g = new FuzzGame(new FuzzOptions { Seed = 3, Years = 40, Settlements = 30, LimitSeconds = 0.0001 });
        Check(!g.Run() && g.Failure != null, "a step over its limit fails the game");
    }

    static void Test_CdfEnds()
    {
        bool sane = true;
        Check(Within(20, () =>
        {
            sane &= double.IsNaN(NormalMath.Cdf(double.NaN));
            sane &= NormalMath.Cdf(double.NegativeInfinity) == 0 && NormalMath.Cdf(double.PositiveInfinity) == 1;
            double last = 0;
            for (double x = -60; x <= 60; x += 0.01)
            {
                double c = NormalMath.Cdf(x);
                sane &= c >= -1e-12 && c <= 1 + 1e-12 && c >= last - 1e-12; last = c;
            }
        }), "it ends, for NaN too");
        Check(sane, "within 0..1 and never falling from -60 to 60");
    }

    static void Test_WildPlans()
    {
        var w = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), new SimParams { Settlements = 12 }, 7);
        Simulator.Run(w, 4 * 60);
        w.Player.Influence = 1e6;
        int town = w.Settlements.First(s => s.Alive).Id;
        ulong hash = w.StateHash();
        int refused = 0, asked = 0; string wrong = null;
        bool ended = Within(60, () =>
        {
            foreach (LeverKind k in Enum.GetValues(typeof(LeverKind)))
                foreach (var plan in new[]
                {
                    new InterventionPlan { Kind = k, Settlement = town, Strength = double.NaN },
                    new InterventionPlan { Kind = k, Settlement = town, Strength = double.PositiveInfinity },
                    new InterventionPlan { Kind = k, Settlement = town, Radius = int.MaxValue },
                    new InterventionPlan { Kind = k, Settlement = town, Years = int.MaxValue },
                })
                {
                    asked++;
                    PlayerSystem.Reach(w, plan);
                    if (!PlayerSystem.Check(w, plan, out _)) refused++;
                    var f = PlayerSystem.Preview(w, plan);
                    if (double.IsNaN(f.Deaths + f.FamineRisk + f.Grievance + f.UnrestRisk + f.Chance)) wrong = k + " forecasts NaN";
                    var order = new InterventionPlan { Kind = LeverKind.Contingency, Settlement = town, Years = 5, Condition = 1, Then = plan };
                    if (k != LeverKind.Contingency && PlayerSystem.Check(w, order, out _)) wrong = "an order holds a wild " + k;
                }
        });
        Check(ended, "every wild plan is answered in time");
        Check(refused == asked, "every wild plan is refused (" + refused + " of " + asked + ")");
        Check(wrong == null, "none is forecast as a number that isn't one, or held in an order: " + wrong);
        Check(w.StateHash() == hash, "and the world is as it was");
    }

    static void Test_PeopleForecasts()
    {
        var w = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), new SimParams { Settlements = 12 }, 7);
        Simulator.Run(w, 4 * 60);
        PlayerSystem.Preview(w, new InterventionPlan { Kind = LeverKind.Raise });
        PlayerSystem.Preview(w, new InterventionPlan { Kind = LeverKind.Raise, Settlement = 9999 });
        var ch = w.Characters.First(c => c.Alive);
        string name = CivSim.Core.Story.Names.Character(w, ch.Id);
        var f = PlayerSystem.Preview(w, new InterventionPlan { Kind = LeverKind.Vision, Character = ch.Id, Ambition = CivSim.Core.Characters.AmbitionKind.Glory });
        Check(name.Length > 0 && f.Notes.Any(n => n.StartsWith(name + " will pursue", StringComparison.Ordinal)), "a vision's forecast names the dreamer (" + string.Join("; ", f.Notes) + ")");
    }

    static void Test_LastTownEmpties()
    {
        var w = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), new SimParams { Settlements = 1 }, 5);
        for (int i = 0; i < 400 && w.Settlements[0].Notables.Count == 0; i++) Simulator.Step(w);
        var s = w.Settlements[0];
        Check(s.Notables.Count > 0, "a lone town with notables");
        foreach (var c in s.AllCohorts.ToList()) c.Take(c.Count, new Pcg32(1));
        Simulator.Run(w, 8);
        Check(!s.Alive && s.Notables.Count == 0 && w.LivingNotables == 0 && w.Characters.All(c => !c.Alive), "it is abandoned and nobody lives on in it (" + s.Notables.Count + " there, " + w.LivingNotables + " counted)");
        FuzzGame.Finite(w);
        FuzzGame.Invariants(w);
    }

    // A game whose one town the player empties while a notable lives there, as commit b4d6f53 (save version 2) played it:
    // the hashes are that build's. (Should a later change move the reference hashes, old logs replay to other worlds
    // anyway: record these anew with OldEmptyTowns on.)
    static void Test_OldEmptyTowns()
    {
        const ulong at640 = 0xaf15e3904795926cUL, at480 = 0x72f7a8f6d6b6ce23UL, at720 = 0xcad735f802aeb550UL;
        var p = new SimParams { Settlements = 1, PlayerInfluenceStart = 5000, PlayerInfluenceMax = 20000, PlayerInfluenceRate = 2000 };
        var w = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), p, 35, 3); // rules 3, the first where they do: the log must be what the version-2 game had
        for (int i = 0; i < 640; i++)
        {
            if (i > 240 && w.Settlements[0].Alive)
                foreach (var k in new[] { LeverKind.Plague, LeverKind.Drought, LeverKind.ExhaustSoil, LeverKind.Flood, LeverKind.HarshWinter })
                    PlayerSystem.Apply(w, new InterventionPlan { Kind = k, Settlement = 1, Strength = 1, Years = PlayerSystem.Def(k).MaxYears });
            Simulator.Step(w);
        }
        var now = SaveGame.Of(w, null, null, false);
        Check(now.Version == 3 && now.Hash != at640 && w.LivingNotables == 0, "played now, the notable dies with the town");
        Check(Replay.Load(SaveGame.Parse(now.Write())).StateHash() == now.Hash, "and that game's save replays");

        var old = SaveGame.Parse(now.Write()); // its log is the same: nothing is left to strike once the town is empty
        old.Version = 2; old.Hash = at640;
        old = SaveGame.Parse(old.Write());
        Check(Replay.Load(old).StateHash() == at640, "a version-2 save with no snapshot replays to its own hash");
        Check(Replay.To(old, 480).StateHash() == at480, "and rewinds to the world it was");
        Replay.AddSnapshots(old, 20);
        old = SaveGame.Parse(old.Write());
        var loaded = Replay.Load(old);
        Check(old.Version == 2 && old.Snapshots.Count > 3 && loaded.StateHash() == at640 && Replay.Load(old, true, false).StateHash() == at640, "with snapshots it loads from them and in full alike");
        Check(Replay.Load(Replay.Rewind(old, 480)).StateHash() == at480, "and rewinds from them");
        foreach (var s in old.Snapshots) s.Data = new byte[] { 1, 2, 3 };
        Check(Replay.Load(old).StateHash() == at640, "and loads though none of them can be read");
        // Rewound to before the town empties, it empties as it did: the rule goes with the game, and with its copies.
        var early = Replay.To(old, 260);
        foreach (var x in new[] { CivSim.Core.Save.Snapshot.Clone(early), early }) Check(Replay.To(old, 640, x, Simulator.Step).StateHash() == at640, "from a rewound world it plays the same");
        var twin = CivSim.Core.Save.Snapshot.Clone(Replay.To(old, 270));
        Check(SaveGame.Of(twin).Version == 2, "a copy of the world keeps the rule");
        // Played on and saved by this build it stays a version-2 game, whose log still replays.
        Simulator.Run(loaded, 80);
        var again = SaveGame.Parse(SaveGame.Of(loaded).Write());
        Check(loaded.StateHash() == at720 && again.Version == 2, "it plays on as it would have, and is saved under its old version");
        Check(Replay.Load(again, true, false).StateHash() == at720 && Replay.Load(again).StateHash() == at720, "and that save loads both ways");
    }

    static void Test_EmptyPrices()
    {
        var w = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), new SimParams { Settlements = 1 }, 5);
        var s = w.Settlements[0];
        for (int k = 0; k < Commodities.Count; k++)
        {
            s.Stock[k] = 0;
            double price = TradeSystem.Price(w, s, k, 0);
            Check(price >= 0 && price < 1e6, "what nobody is there to want has a price, not 0/0 (" + price + ")");
        }
    }

    static void Test_DamagedJson()
    {
        foreach (var bad in new[] { "\"\\", "\"\\u12", "\"\\u12", "\"\\uzzzz\"", "{\"a\"", "[1,", "-", new string('[', 100000) })
        {
            bool refusedIt = false;
            try { JsonValue.Parse(bad); } catch (FormatException) { refusedIt = true; }
            Check(refusedIt, "refused: " + bad.Substring(0, Math.Min(12, bad.Length)));
        }
    }

    static void Test_DamagedSaves()
    {
        string text = SaveGame.Of(PlayedWorld(152, 20)).Write();
        var r = new Pcg32(9);
        int refused = 0, loaded = 0; string crash = null;
        // Cut short, or with a few characters changed.
        for (int i = 0; i < 300 && crash == null; i++)
        {
            string t;
            if (i % 3 == 0) t = text.Substring(0, r.NextInt(text.Length));
            else
            {
                var b = new System.Text.StringBuilder(text);
                int upTo = i % 3 == 1 ? Math.Min(4000, text.Length) : text.Length;
                for (int k = 0; k < 3; k++) b[r.NextInt(upTo)] = "0\"{}[]:,xA\\"[r.NextInt(11)];
                t = b.ToString();
            }
            try { SaveGame.Parse(t); loaded++; }
            catch (FormatException) { refused++; }
            catch (Exception e) { crash = e.ToString(); }
        }
        Check(crash == null && refused > 100, "damaged saves are refused with a FormatException (" + refused + " refused, " + loaded + " still read) " + crash);
    }

    // Bytes changed under the compression: refused, never another world and never another exception.
    static void Test_DamagedSnapshots()
    {
        var g = SaveGame.Of(PlayedWorld(152, 20));
        var r = new Pcg32(9);
        var defs = CivSim.Core.Definitions.DefaultDefs.Create();
        var snap = g.Snapshots[g.Snapshots.Count - 1];
        byte[] raw;
        using (var from = new System.IO.Compression.DeflateStream(new System.IO.MemoryStream(snap.Data), System.IO.Compression.CompressionMode.Decompress))
        using (var to = new System.IO.MemoryStream()) { from.CopyTo(to); raw = to.ToArray(); }
        int no = 0, same = 0; string crash = null;
        for (int i = 0; i < 1000 && crash == null; i++)
        {
            var b = (byte[])raw.Clone();
            for (int k = 0; k <= i % 4; k++) b[r.NextInt(b.Length)] = (byte)r.NextInt(256);
            var hurt = snap.Copy();
            using (var to = new System.IO.MemoryStream())
            {
                using (var z = new System.IO.Compression.DeflateStream(to, System.IO.Compression.CompressionLevel.Fastest)) z.Write(b, 0, b.Length);
                hurt.Data = to.ToArray();
            }
            try { hurt.Restore(defs); same++; }
            catch (SnapshotException) { no++; }
            catch (Exception e) { crash = e.ToString(); }
        }
        Check(crash == null && no > 10, "damaged snapshots are refused with a SnapshotException (" + no + " refused, " + same + " unharmed where it counts) " + crash);
    }

    static void Test_SnapshotStack()
    {
        var w = PlayedWorld(152, 150);
        World twin = null;
        Check(Within(60, () => twin = CivSim.Core.Save.Snapshot.Clone(w), 256 * 1024), "copied");
        Check(twin != null && twin.StateHash() == w.StateHash(), "a copy on a 256 KB stack (a worker's has 512) is the same world");
    }
}
