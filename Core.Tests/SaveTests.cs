using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Data;
using CivSim.Core.Player;
using CivSim.Core.Save;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

// M14 (DESIGN 6.25): JSON, replay saves, rewinding and branching.
public static partial class Program
{
    static void SaveTests()
    {
        Run("Save: JSON round-trips numbers bit for bit, strings and structure", Test_SaveJson);
        Run("Save: parameters and plans round-trip through ObjectJson", Test_SaveObjectJson);
        Run("Save: a played world saves, loads and replays to the same hash", Test_SaveReplay);
        Run("Save: rewinding gives the world as it was; branching diverges", Test_SaveRewind);
        Run("Save: refusals: another format, a newer version, a world that doesn't replay", Test_SaveRefusals);
    }

    static void Test_SaveJson()
    {
        var rng = new CivSim.Core.Rng.Pcg32(77);
        bool exact = true;
        var arr = JsonValue.Array();
        var values = new List<double> { 0, -0.0, 1, -1, 0.1, 1.0 / 3, Math.PI, 1e-300, 1e300, double.Epsilon, double.MaxValue, 123456789.123456789 };
        for (int i = 0; i < 200; i++) values.Add(rng.NextGaussian() * Math.Pow(10, rng.NextInt(40) - 20));
        foreach (var v in values) arr.Add(JsonValue.Of(v));
        var back = JsonValue.Parse(arr.Write(false));
        for (int i = 0; i < values.Count; i++) if (BitConverter.DoubleToInt64Bits(back.Items[i].AsDouble()) != BitConverter.DoubleToInt64Bits(values[i])) exact = false;
        Check(exact, "doubles round-trip bit for bit (" + values.Count + " values)");
        Check(JsonValue.Parse(JsonValue.Of(ulong.MaxValue).ToString()).AsULong() == ulong.MaxValue, "a ulong keeps all 64 bits");
        var s = "quote \" slash \\ newline \n tab \t unicode é \u0001";
        Check(JsonValue.Parse(JsonValue.Of(s).ToString()).AsString() == s, "strings round-trip with escapes");
        var o = JsonValue.Object().Set("b", JsonValue.Of(true)).Set("a", JsonValue.Array().Add(JsonValue.Of(1L)).Add(JsonValue.Null())).Set("c", JsonValue.Object());
        string compact = o.Write(false), pretty = o.Write(true);
        Check(compact == "{\"b\":true,\"a\":[1,null],\"c\":{}}", "objects keep their key order (" + compact + ")");
        Check(JsonValue.Parse(pretty).Write(false) == compact, "pretty text parses to the same value");
        bool threw = false;
        try { JsonValue.Parse("{\"a\":1,}"); } catch (FormatException) { threw = true; }
        Check(threw, "bad JSON is refused");
    }

    static void Test_SaveObjectJson()
    {
        var p = new SimParams();
        var all = ObjectJson.Write(p);
        Check(ObjectJson.Write(p, new SimParams()).Fields.Count == 0, "default parameters differ from the defaults in nothing");
        var q = ObjectJson.Read(JsonValue.Parse(all.Write(false)), new SimParams());
        Check(ObjectJson.Write(q).Write(false) == all.Write(false), "every parameter round-trips (" + all.Fields.Count + " fields)");
        p.PlagueRate = 0.0047; p.Settlements = 17; p.MortalityAnnual = (double[])p.MortalityAnnual.Clone(); p.MortalityAnnual[3] = 0.0123; p.SkillGrowth[1][2] = 0.77; p.BudgetEnabled = false;
        var diff = ObjectJson.Write(p, new SimParams());
        Check(diff.Fields.Select(f => f.Key).OrderBy(k => k, StringComparer.Ordinal).SequenceEqual(new[] { "BudgetEnabled", "MortalityAnnual", "PlagueRate", "Settlements", "SkillGrowth" }), "a diff names exactly what changed (" + string.Join(", ", diff.Fields.Select(f => f.Key)) + ")");
        var r = ObjectJson.Read(diff, new SimParams());
        Check(r.PlagueRate == 0.0047 && r.Settlements == 17 && r.MortalityAnnual[3] == 0.0123 && r.SkillGrowth[1][2] == 0.77 && !r.BudgetEnabled, "and reads back on top of the defaults");
        bool threw = false;
        try { ObjectJson.Read(JsonValue.Parse("{\"NoSuchParameter\":1}"), new SimParams()); } catch (FormatException) { threw = true; }
        Check(threw && ObjectJson.Read(JsonValue.Parse("{\"NoSuchParameter\":1}"), new SimParams(), lenient: true) != null, "unknown names are refused, unless lenient");
        var plan = new InterventionPlan { Kind = LeverKind.Contingency, Settlement = 3, Years = 5, Condition = 2, Then = new InterventionPlan { Kind = LeverKind.EasePlague, Settlement = 3, Strength = 0.8 } };
        var pj = ObjectJson.Write(plan, new InterventionPlan());
        var back = ObjectJson.Read(JsonValue.Parse(pj.Write(false)), new InterventionPlan());
        Check(back.Kind == LeverKind.Contingency && back.Then != null && back.Then.Kind == LeverKind.EasePlague && back.Then.Strength == 0.8 && back.Strength == 0.5, "a plan round-trips, nested plan included");
        var clone = plan.Clone(); clone.Then.Strength = 0.1;
        Check(plan.Then.Strength == 0.8, "cloning a plan copies its nested plan");
    }

    /// <summary>A world played with people and environment levers, the storyteller and a scenario.</summary>
    static World PlayedWorld(ulong seed, int years, Action<SimParams> tweak = null, int rules = World.CurrentRules)
    {
        var p = new SimParams { Settlements = 12 };
        tweak?.Invoke(p);
        var w = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), p, seed, rules);
        Simulator.Run(w, 4 * 40);
        w.Player.Influence = 100;
        var big = w.Settlements.Where(s => s.Alive).OrderByDescending(s => s.Population).First();
        PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Drought, Settlement = big.Id, Strength = 0.8, Years = 2, Radius = 1 });
        Scenarios.Start(w, "feed");
        Simulator.Run(w, 4 * 5 + 1); // a summer: actions in another season
        var ch = w.Characters.FirstOrDefault(c => c.Status == CharacterStatus.Active && c.Role != CharacterRole.Ruler);
        if (ch != null) PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Vision, Character = ch.Id, Ambition = ch.Ambition == AmbitionKind.Glory ? AmbitionKind.Wealth : AmbitionKind.Glory, Strength = 0.6 });
        PlayerSystem.SetStoryteller(w, StorytellerMode.Chaos);
        PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Plague, Settlement = big.Id, Strength = 0.4 });
        Simulator.Run(w, 4 * (years - 45) - 1);
        return w;
    }

    static void Test_SaveReplay()
    {
        var w = PlayedWorld(150, 60, p => p.PlagueRate = 0.004);
        Check(w.Player.Log.Count >= 4, "the log holds the player's choices (" + w.Player.Log.Count + ": " + string.Join(", ", w.Player.Log.Select(a => a.Kind == PlayerActionKind.Intervene ? a.Plan.Kind.ToString() : a.Kind.ToString())) + ")");
        Check(w.Player.Interventions.Any(iv => iv.ByStoryteller) && w.Player.Log.Count(a => a.Kind == PlayerActionKind.Intervene) == w.Player.Interventions.Count(iv => !iv.ByStoryteller), "the storyteller's interventions are not logged, the player's are");
        var g = SaveGame.Of(w, null, "test");
        string text = g.Write();
        var g2 = SaveGame.Parse(text);
        Check(g2.Write() == text, "a save's text round-trips");
        Check(g2.Seed == w.Seed && g2.Season == w.Season && g2.Hash == w.StateHash() && g2.Log.Count == w.Player.Log.Count && g2.Name == "test", "and holds the seed, season, hash and log");
        Check(g2.Params.Get("PlagueRate") != null && g2.Params.Get("Settlements") != null && g2.Params.Fields.Count == 2, "only the parameters that differ are saved");
        var r = Replay.Load(g2);
        Check(r.StateHash() == w.StateHash() && r.Season == w.Season, "loading replays to the same world (hash " + r.StateHash().ToString("x16") + ")");
        Check(r.Player.Log.Count == w.Player.Log.Count && r.Player.Interventions.Count == w.Player.Interventions.Count && r.Chronicle.Count == w.Chronicle.Count, "with the same log, interventions and chronicle");
        Simulator.Run(w, 4 * 10); Simulator.Run(r, 4 * 10);
        Check(r.StateHash() == w.StateHash(), "and both go on alike");
        var again = SaveGame.Of(r, null, "test");
        Check(again.Write() == SaveGame.Of(w, null, "test").Write(), "saving the loaded world gives the same save");
        Check(Consequences.Hand(new StoryIndex(r)).Summary == Consequences.Hand(new StoryIndex(w)).Summary, "the story of the player's hand is the same");
    }

    static void Test_SaveRewind()
    {
        var w = PlayedWorld(151, 60);
        var g = SaveGame.Of(w);
        int mid = w.Player.Log[1].Season; // after the first choices, at the second
        var at = Replay.To(g, mid);
        // The same world built by hand: step to `mid`, applying the logged actions before it.
        var p = Replay.Params(g);
        var hand = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), p, g.Seed);
        int k = 0;
        while (true) { while (k < g.Log.Count && g.Log[k].Season == hand.Season) Replay.Do(hand, g.Log[k++]); if (hand.Season >= mid) break; Simulator.Step(hand); }
        Check(at.StateHash() == hand.StateHash() && at.Season == mid, "rewinding to a season gives the world as it was then");
        var cut = Replay.Rewind(g, mid);
        Check(cut.Season == mid && cut.Log.Count == at.Player.Log.Count && cut.Log.Count < g.Log.Count, "a rewound save holds the log up to then (" + cut.Log.Count + " of " + g.Log.Count + ")");
        // Branch: from the rewound point, choose differently.
        var b = Replay.Load(cut);
        var town = b.Settlements.Where(s => s.Alive).OrderBy(s => s.Population).First();
        b.Player.Influence = 100;
        Check(PlayerSystem.Apply(b, new InterventionPlan { Kind = LeverKind.Bounty, Settlement = town.Id, Strength = 1, Years = 3 }) != null, "a different choice can be made");
        int end = w.Season;
        while (b.Season < end) Simulator.Step(b);
        Check(b.StateHash() != w.StateHash(), "the branch diverges from the original");
        var gb = SaveGame.Of(b);
        Check(Replay.Load(SaveGame.Parse(gb.Write())).StateHash() == b.StateHash(), "and the branch saves and replays too");
        Check(Replay.Load(g).StateHash() == w.StateHash(), "the original save is untouched");
        // Rewinding to the very start: a world with no choices yet.
        var start = Replay.To(g, int.MinValue);
        Check(start.Player.Log.Count == 0 && start.Season == World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), p, g.Seed).Season, "rewinding to the start gives the new world");
    }

    static void Test_SaveRefusals()
    {
        var w = PlayedWorld(152, 50);
        var g = SaveGame.Of(w);
        bool threw = false;
        try { SaveGame.Parse("{\"format\":\"something else\"}"); } catch (FormatException) { threw = true; }
        Check(threw, "another format is refused");
        threw = false;
        try { SaveGame.Parse(g.Write().Replace("\"version\": " + SaveGame.FormatVersion, "\"version\": 99")); } catch (FormatException) { threw = true; }
        Check(threw, "a newer version is refused");
        var bad = SaveGame.Parse(g.Write()); bad.Hash ^= 1;
        threw = false;
        try { Replay.Load(bad); } catch (InvalidOperationException) { threw = true; }
        Check(threw, "a save whose hash doesn't match is refused");
        Check(Replay.Load(bad, check: false).StateHash() == w.StateHash(), "unless the check is waived");
        var broken = SaveGame.Parse(g.Write());
        broken.Log.Insert(0, new PlayerAction { Season = broken.Log[0].Season, Kind = PlayerActionKind.Intervene, Plan = new InterventionPlan { Kind = LeverKind.Drought, Settlement = 9999 } });
        threw = false;
        try { Replay.Load(broken); } catch (InvalidOperationException) { threw = true; }
        Check(threw, "a logged choice that no longer applies is refused");
    }
}
