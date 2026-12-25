using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Data;
using CivSim.Core.Player;
using CivSim.Core.Save;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

// M14 (DESIGN 6.25): Lever2 tests. The second pass of levers: realms (a ruler's death, a mutiny, a border incident, an
// omen) and fate (a prophecy, a curse, a standing order). What each can be aimed at, what it does against a twin world,
// the causal trail back to the Intervention event, prophecies fulfilled and failed, orders fired and lapsed, forecasts,
// determinism, and saves that replay to the same world.
public static partial class Program
{
    static void Lever2Tests()
    {
        Run("Levers2: unset plans of every new lever are refused with a reason and preview without throwing", Test_L2Unset);
        Run("Levers2: what each new lever can be aimed at, and why not", Test_L2Valid);
        Run("Levers2: a ruler's death goes the normal way; the succession cites the death", Test_L2RulerDeath);
        Run("Levers2: a mutiny kills the general, swings the war and wearies the realm", Test_L2Mutiny);
        Run("Levers2: a border incident raises enmity and urge; a war that follows cites it; truces", Test_L2Provoke);
        Run("Levers2: omens move legitimacy; ill ones stir plots, good ones calm", Test_L2Omen);
        Run("Levers2: a prophecy fulfilled cites both, spreads the faith; one unfulfilled costs the seer", Test_L2Prophecy);
        Run("Levers2: a curse brings misfortunes that cite it", Test_L2Curse);
        Run("Levers2: a standing order fires its Then unlogged and citing it, or lapses and refunds", Test_L2Contingency);
        Run("Levers2: forecasts in range", Test_L2Forecast);
        Run("Levers2: the storyteller's chaos aims the new levers at real targets, never a standing order", Test_L2Storyteller);
        Run("Levers2: determinism, and saves with each lever replay to the same world", Test_L2Save);
    }

    static readonly LeverKind[] L2Kinds = { LeverKind.RulerDeath, LeverKind.Mutiny, LeverKind.Provoke, LeverKind.Omen, LeverKind.Prophecy, LeverKind.Curse, LeverKind.Contingency };

    static void L2Tweak(SimParams p) { p.PlayerInfluenceStart = 1e6; p.PlayerInfluenceMax = 1e6; p.WarRate = 0.05; }

    static World L2World(ulong seed, int years, Action<SimParams> tweak = null)
    {
        return LeverWorld(seed, years, p => { L2Tweak(p); tweak?.Invoke(p); }, 20);
    }

    /// <summary>A world from `years` on, stepped until `ready` holds (at most 100 more years), and its twin at the same season.</summary>
    static (World w, World twin) L2Ready(ulong seed, int years, Func<World, bool> ready, Action<SimParams> tweak = null, bool twin = true)
    {
        var w = L2World(seed, years, tweak);
        L2Until(w, () => ready(w), 400);
        if (!twin) return (w, null);
        var t = L2World(seed, years, tweak);
        L2Steps(t, w.Season - t.Season);
        return (w, t);
    }

    static bool L2Until(World w, Func<bool> done, int maxSeasons)
    {
        for (int i = 0; i < maxSeasons; i++) { if (done()) return true; Simulator.Step(w); }
        return done();
    }

    static void L2Steps(World w, int seasons) { for (int i = 0; i < seasons; i++) Simulator.Step(w); }

    /// <summary>A standing chiefdom with a living ruler (largest first), or null.</summary>
    static Polity L2Chiefdom(World w)
    {
        return w.Polities.Where(p => !p.Ended && RealmLevers.RulerOf(w, p) != null && p.Members.Count > 0)
            .OrderBy(p => p.Government == Government.Chiefdom ? 0 : 1).ThenByDescending(p => p.Members.Count).ThenBy(p => p.Id).FirstOrDefault();
    }

    static Polity L2Chief(World w)
    {
        var p = L2Chiefdom(w);
        return p != null && p.Government == Government.Chiefdom ? p : null;
    }

    /// <summary>Two standing neighbouring realms not at war with each other, or (null, null).</summary>
    static (Polity a, Polity b) L2Pair(World w)
    {
        foreach (var a in w.Polities)
        {
            if (a.Ended || a.Members.Count == 0) continue;
            foreach (var b in w.Polities)
            {
                if (b.Id <= a.Id || b.Ended || b.Members.Count == 0) continue;
                var plan = new InterventionPlan { Kind = LeverKind.Provoke, Polity = a.Id, OtherPolity = b.Id };
                if (RealmLevers.Valid(w, plan, out _)) return (a, b);
            }
        }
        return (null, null);
    }

    static Character L2General(World w)
    {
        foreach (var war in w.Wars)
        {
            if (war.Ended) continue;
            foreach (int g in new[] { war.AttackerGeneral, war.DefenderGeneral })
                if (g > 0 && w.CharacterById(g).Status == CharacterStatus.Active) return w.CharacterById(g);
        }
        return null;
    }

    static bool L2Truce(World w, int a, int b) { long k = (long)Math.Min(a, b) * 1_000_000 + Math.Max(a, b); return w.Truces.TryGetValue(k, out var u) && w.Season < u; }

    static WorldEvent L2Ev(World w, ulong id) { return MindSystem.EventById(w, id); }

    static void Test_L2Unset()
    {
        var w = L2World(1401, 5);
        bool refused = true, previewed = true;
        foreach (var k in L2Kinds)
        {
            var plan = new InterventionPlan { Kind = k };
            try
            {
                bool ok = PlayerSystem.Check(w, plan, out string why);
                if (ok || string.IsNullOrEmpty(why)) { refused = false; Console.WriteLine("  " + k + " unset: " + ok + " " + why); }
                PlayerSystem.Preview(w, plan);
            }
            catch (Exception e) { previewed = false; Console.WriteLine("  " + k + ": " + e.GetType().Name + " " + e.Message); }
            try { RealmLevers.Valid(w, plan, out _); FateLevers.Valid(w, plan, out _); RealmLevers.Forecast(w, plan); FateLevers.Forecast(w, plan); }
            catch (Exception e) { previewed = false; Console.WriteLine("  " + k + " direct: " + e.GetType().Name + " " + e.Message); }
        }
        Check(refused, "every unset plan of a new lever is refused, with a reason");
        Check(previewed, "and Check and Preview never throw on them");
    }

    static void Test_L2Valid()
    {
        var (w, _) = L2Ready(1402, 60, x => L2Chiefdom(x) != null && L2Pair(x).a != null, twin: false);
        string why;
        var pol = L2Chiefdom(w);
        if (pol == null) Console.WriteLine("  polities: " + string.Join(", ", w.Polities.Where(p => !p.Ended).Select(p => p.Government + "/" + p.Members.Count + "/ruler " + p.Ruler + (p.Ruler > 0 ? " " + w.CharacterById(p.Ruler).Status : ""))));
        Check(pol != null, "the test world has a realm with a ruler");
        if (pol == null) return;
        Check(PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.RulerDeath, Polity = pol.Id }, out why), "a ruler's death is possible in a realm with a ruler (" + why + ")");
        Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.RulerDeath, Polity = w.Polities.Count + 5 }, out why) && why == "no such realm", "not in no realm (" + why + ")");
        var council = w.Polities.FirstOrDefault(p => !p.Ended && RealmLevers.RulerOf(w, p) == null);
        if (council != null) Check(!RealmLevers.Valid(w, new InterventionPlan { Kind = LeverKind.RulerDeath, Polity = council.Id }, out why) && why.Contains("no living ruler"), "not where no one rules (" + why + ")");
        // Mutiny: a ruler is no general.
        var ruler = RealmLevers.RulerOf(w, pol);
        Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Mutiny, Character = ruler.Id }, out why) && why.Contains("leads no army"), "a mutiny needs a general at war (" + why + ")");
        // Provoke.
        var (a, b) = L2Pair(w);
        Check(a != null, "the test world has two neighbouring realms");
        if (a != null)
        {
            Check(PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Provoke, Polity = a.Id, OtherPolity = b.Id }, out why), "an incident between neighbours (" + why + ")");
            Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Provoke, Polity = a.Id, OtherPolity = a.Id }, out why) && why.Contains("two realms"), "not with itself (" + why + ")");
            Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Provoke, Polity = a.Id }, out why), "not without a second realm (" + why + ")");
        }
        var far = w.Polities.Where(x => !x.Ended && x.Members.Count > 0 && x.Id != pol.Id && !RealmLevers.Valid(w, new InterventionPlan { Kind = LeverKind.Provoke, Polity = pol.Id, OtherPolity = x.Id }, out string nb) && nb.Contains("share no border")).FirstOrDefault();
        if (far != null) Check(!RealmLevers.Valid(w, new InterventionPlan { Kind = LeverKind.Provoke, Polity = pol.Id, OtherPolity = far.Id }, out why) && why.Contains("share no border"), "not between realms that share no border (" + why + ")");
        // Omen.
        Check(PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Omen, Polity = pol.Id, Sign = -1 }, out why), "an ill omen (" + why + ")");
        Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Omen, Polity = pol.Id, Sign = 0.5 }, out why) && why.Contains("good (+1) or ill"), "an omen is good or ill (" + why + ")");
        // Prophecy.
        int town = pol.Capital;
        var indep = w.Settlements.FirstOrDefault(s => s.Alive && s.Population > 0 && s.PolityId == 0);
        Check(PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = town, Condition = (int)FateCondition.Famine, Years = 10 }, out why), "a prophecy of famine (" + why + ")");
        Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = town, Condition = 0, Years = 10 }, out why) && why.StartsWith("choose what is to come"), "a prophecy needs a condition (" + why + ")");
        Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = town, Condition = 99, Years = 10 }, out why), "no unknown conditions (" + why + ")");
        Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = town, Condition = 1, Years = 30 }, out why) && why.Contains("1..20"), "within 20 years (" + why + ")");
        if (indep != null) Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = indep.Id, Condition = (int)FateCondition.War, Years = 5 }, out why) && why.Contains("no realm"), "war foretold only for a realm's town (" + why + ")");
        var pro = PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = town, Condition = (int)FateCondition.Plague, Years = 5 });
        Check(pro != null, "a prophecy is made");
        Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = town, Condition = (int)FateCondition.Plague, Years = 5 }, out why) && why.Contains("already foretold"), "not the same prophecy twice (" + why + ")");
        // Curse.
        int house = ruler.HouseId >= 0 ? ruler.HouseId : ruler.Id;
        Check(PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Curse, House = house, Years = 3 }, out why), "a curse on the ruling house (" + why + ")");
        var deadHouse = w.Characters.FirstOrDefault(c => !c.Alive && FateLevers.Members(w, c.Id).Count == 0 && c.HouseId < 0);
        if (deadHouse != null) Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Curse, House = deadHouse.Id, Years = 3 }, out why) && why.Contains("no living members"), "not on a house with no one left (" + why + ")");
        // Contingency.
        var then = new InterventionPlan { Kind = LeverKind.Plague, Settlement = town, Strength = 0.5 };
        Check(PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Contingency, Settlement = town, Condition = 1, Years = 5, Then = then }, out why), "a standing order (" + why + ")");
        Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Contingency, Settlement = town, Condition = 1, Years = 5 }, out why) && why.Contains("what is to happen"), "an order needs a Then (" + why + ")");
        var nested = new InterventionPlan { Kind = LeverKind.Contingency, Settlement = town, Condition = 1, Years = 5, Then = then.Clone() };
        Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Contingency, Settlement = town, Condition = 1, Years = 5, Then = nested }, out why) && why.Contains("cannot hold another"), "no nested orders (" + why + ")");
        Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Contingency, Settlement = town, Condition = 1, Years = 5, Then = new InterventionPlan { Kind = LeverKind.Plague, Settlement = 0 } }, out why) && why.Contains("no such settlement"), "a Then aimed at nothing is refused (" + why + ")");
        Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Contingency, Settlement = town, Condition = 1, Years = 5, Then = new InterventionPlan { Kind = LeverKind.Plague, Settlement = town, Strength = 2 } }, out why) && why.Contains("strength"), "a Then out of range is refused (" + why + ")");
        double inf = w.Player.Influence;
        var dear = new InterventionPlan { Kind = LeverKind.Contingency, Settlement = town, Condition = 1, Years = 5, Then = then };
        w.Player.Influence = PlayerSystem.Cost(w, dear) + 0.5 * PlayerSystem.Cost(w, then);
        Check(!PlayerSystem.Check(w, dear, out why) && why.Contains("pay for what it does"), "the Then must be affordable too (prepaid) (" + why + ")");
        w.Player.Influence = inf;
        ulong h = w.StateHash();
        PlayerSystem.Check(w, dear, out _); PlayerSystem.Preview(w, dear);
        Check(w.StateHash() == h, "checks and previews change nothing");
    }

    static void Test_L2RulerDeath()
    {
        var (w, twin) = L2Ready(1406, 20, x => L2Chief(x) != null);
        var pol = L2Chief(w);
        if (pol == null) { Check(false, "a chiefdom with a ruler"); return; }
        var ruler = RealmLevers.RulerOf(w, pol);
        double leg = pol.Legitimacy;
        var iv = PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.RulerDeath, Polity = pol.Id, Strength = 0.7 });
        Check(iv != null && iv.Ended, "applied at once");
        Check(ruler.Status == CharacterStatus.Dead, "the ruler is dead");
        Check(twin.CharacterById(ruler.Id).Alive, "and lives in the twin world");
        var death = w.Chronicle.Last(e => e.Type == WorldEventType.Death && e.CharacterId == ruler.Id);
        Check(death.Causes.Contains(iv.Event), "the death cites the intervention");
        Check(death.Detail.StartsWith("fell ill and died"), "a sudden illness: " + death.Detail);
        Near(pol.Legitimacy, leg - w.Params.RulerDeathShock * 0.7, 1e-9, "the realm is shaken");
        Check(ruler.Biography.Last().Contains("fell ill and died"), "the biography tells it");
        Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.RulerDeath, Polity = pol.Id }, out string why) && why.Contains("no living ruler"), "not twice (" + why + ")");
        bool succeeded = L2Until(w, () => pol.Ended || (pol.Ruler > 0 && pol.Ruler != ruler.Id), 12);
        Check(succeeded, "someone rules again, or the realm is gone, within three years");
        var succ = w.Chronicle.LastOrDefault(e => e.Type == WorldEventType.Succession && e.Polity == pol.Id && e.Id > death.Id);
        if (succ != null)
        {
            Console.WriteLine("    " + pol.Government + ": " + succ + " / death " + death);
            Check(succ.Causes.Contains(death.Id), "the succession cites the death");
            var x = new StoryIndex(w);
            Check(Consequences.TracesTo(x, succ.Id, iv), "and traces back to the intervention");
            Check(Consequences.Of(x, iv).Events.Any(e => e.Id == succ.Id), "the consequence report finds it");
            string nat = EventText.Sentence(x, L2Ev(w, iv.Event)), pl = EventText.Sentence(x, L2Ev(w, iv.Event), playerView: true);
            Console.WriteLine("    " + nat + "  //  " + pl);
            Check(nat.Contains("fell ill and died") && nat.Contains(Names.Given(w, ruler.Id)) && !HandWords.IsMatch(nat), "told naturally: " + nat);
            Check(pl.StartsWith("You struck down " + Names.Character(w, ruler.Id).Split(' ')[0]), "and as the player's: " + pl);
        }
    }

    static void Test_L2Mutiny()
    {
        ulong seed = 1404;
        var w = L2World(seed, 40);
        if (!L2Until(w, () => L2General(w) != null, 4 * 120)) { Check(false, "a general at war turns up"); return; }
        int season = w.Season;
        var twin = L2World(seed, 40); L2Steps(twin, season - twin.Season);
        Check(twin.StateHash() == w.StateHash(), "the twin is the same world");
        var g = L2General(w);
        var war = RealmLevers.WarOf(w, g.Id, out bool attacker);
        var side = w.Polities[(attacker ? war.Attacker : war.Defender) - 1];
        double score = war.Score, leg = side.Legitimacy;
        var iv = PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Mutiny, Character = g.Id, Strength = 1 });
        Check(iv != null, "a mutiny against " + g.Name);
        Check(g.Status == CharacterStatus.Dead && twin.CharacterById(g.Id).Alive, "the general is dead, and lives in the twin world");
        var death = w.Chronicle.Last(e => e.Type == WorldEventType.Death && e.CharacterId == g.Id);
        Check(death.Causes.Contains(iv.Event) && death.Detail.StartsWith("killed by their own soldiers"), "killed by their soldiers, citing it");
        Check((attacker ? war.AttackerGeneral : war.DefenderGeneral) == -1, "the side has lost its general");
        double swing = w.Params.MutinyScore * 1.5;
        Near(war.Score, Math.Max(-1, Math.Min(1, score + (attacker ? -swing : swing))), 1e-9, "the war swings against them");
        Check(side.Legitimacy < leg, "the realm wearies");
        Check(L2Ev(w, iv.Event).War == war.Id, "the event names the war");
        Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Mutiny, Character = g.Id }, out string why), "not on the dead (" + why + ")");
        var x = new StoryIndex(w);
        string nat = EventText.Sentence(x, L2Ev(w, iv.Event));
        Console.WriteLine("    " + nat + "  //  " + EventText.Sentence(x, L2Ev(w, iv.Event), playerView: true));
        Check(nat.Contains("mutinied") && !HandWords.IsMatch(nat), "told naturally");
    }

    static void Test_L2Provoke()
    {
        // M18: the first of a few seeds whose world has two neighbouring realms (ideas dying changed seed 1405's).
        ulong seed = 1405;
        while (seed < 1412 && L2Pair(L2Ready(seed, 60, x => L2Pair(x).a != null, p => p.WarRate = 0.3, twin: false).w).a == null) seed++;
        var (w, twin) = L2Ready(seed, 60, x => L2Pair(x).a != null, p => p.WarRate = 0.3);
        var (a, b) = L2Pair(w);
        if (a == null) { Check(false, "two neighbouring realms"); return; }
        double ea = WarSystem.Enmity(w, a.Id, b.Id), eb = WarSystem.Enmity(w, b.Id, a.Id);
        var plan = new InterventionPlan { Kind = LeverKind.Provoke, Polity = a.Id, OtherPolity = b.Id, Strength = 1 };
        var f = PlayerSystem.Preview(w, plan);
        var iv = PlayerSystem.Apply(w, plan);
        Check(iv != null, "an incident between " + a.Id + " and " + b.Id);
        Near(WarSystem.Enmity(w, a.Id, b.Id), ea + 1.5 * w.Params.ProvokeEnmity, 1e-9, "enmity rises one way");
        Near(WarSystem.Enmity(w, b.Id, a.Id), eb + 1.5 * w.Params.ProvokeEnmity, 1e-9, "and the other");
        Check(a.WarUrge.TryGetValue(b.Id, out var ua) && ua > 0.8 && b.WarUrge.TryGetValue(a.Id, out var ub) && ub > 0.8, "war urge rises on both sides");
        Check(f.Chance > 0 && f.Chance <= 1 && f.Notes.Any(n => n.Contains("chance of war")), "the forecast gives a chance of war: " + string.Join("; ", f.Notes));
        Check(RealmLevers.Incident(w, b.Id, a.Id) == iv.Event, "the incident is found either way round");
        // A war between them within the memory cites it.
        int until = w.Season + 4 * w.Params.ProvokeMemoryYears;
        bool war = L2Until(w, () => w.Wars.Any(x => x.StartSeason >= iv.Season && ((x.Attacker == a.Id && x.Defender == b.Id) || (x.Attacker == b.Id && x.Defender == a.Id))), until - w.Season);
        L2Until(twin, () => false, until - twin.Season);
        int wW = w.Wars.Count(x => x.StartSeason >= iv.Season && (x.Attacker == a.Id || x.Defender == a.Id) && (x.Attacker == b.Id || x.Defender == b.Id));
        int wT = twin.Wars.Count(x => x.StartSeason >= iv.Season && (x.Attacker == a.Id || x.Defender == a.Id) && (x.Attacker == b.Id || x.Defender == b.Id));
        Console.WriteLine("    wars between them within " + w.Params.ProvokeMemoryYears + " years: " + wW + " (twin " + wT + "), forecast " + f.Chance.ToString("F2"));
        if (war)
        {
            var decl = L2Ev(w, w.Wars.First(x => x.StartSeason >= iv.Season && (x.Attacker == a.Id || x.Defender == a.Id) && (x.Attacker == b.Id || x.Defender == b.Id)).StartEvent);
            Check(decl.Causes.Contains(iv.Event), "the declaration cites the incident");
            Check(Consequences.Of(new StoryIndex(w), iv).Wars >= 1, "and the report counts the war");
        }
        else Check(wT == 0, "no war followed (nor in the twin)");

        // Truces: a weak incident leaves one standing; a strong one breaks it.
        ulong seed2 = 1405;
        while (seed2 < 1412 && L2Pair(L2Ready(seed2, 60, x => L2Pair(x).a != null, twin: false).w).a == null) seed2++;
        var (w2, _) = L2Ready(seed2, 60, x => L2Pair(x).a != null, twin: false);
        var (c, d) = L2Pair(w2);
        long key = (long)Math.Min(c.Id, d.Id) * 1_000_000 + Math.Max(c.Id, d.Id);
        w2.Truces[key] = w2.Season + 40;
        var weak = PlayerSystem.Apply(w2, new InterventionPlan { Kind = LeverKind.Provoke, Polity = c.Id, OtherPolity = d.Id, Strength = 0.5 });
        Check(weak != null && L2Truce(w2, c.Id, d.Id) && L2Ev(w2, weak.Event).Detail == "the truce held", "a weak incident leaves the truce");
        var strong = PlayerSystem.Apply(w2, new InterventionPlan { Kind = LeverKind.Provoke, Polity = c.Id, OtherPolity = d.Id, Strength = w2.Params.ProvokeTruceBar });
        Check(strong != null && !L2Truce(w2, c.Id, d.Id) && L2Ev(w2, strong.Event).Detail == "the truce was broken", "one at the bar breaks it");
        var x2 = new StoryIndex(w2);
        string nat = EventText.Sentence(x2, L2Ev(w2, strong.Event));
        Console.WriteLine("    " + nat + "  //  " + EventText.Sentence(x2, L2Ev(w2, strong.Event), playerView: true));
        Check(nat.Contains(Names.Polity(w2, c.Id)) && nat.Contains(Names.Polity(w2, d.Id)) && !HandWords.IsMatch(nat), "told naturally, naming both realms");
    }

    static void Test_L2Omen()
    {
        var (w, twin) = L2Ready(1406, 60, x => L2Chiefdom(x) != null);
        var pol = L2Chiefdom(w);
        if (pol == null) { Check(false, "a realm"); return; }
        var tp = twin.Polities[pol.Id - 1];
        double leg = pol.Legitimacy;
        var ill = PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Omen, Polity = pol.Id, Sign = -1, Strength = 1 });
        Check(ill != null && pol.Legitimacy < leg && Math.Abs(tp.Legitimacy - leg) < 1e-12, "an ill omen lowers legitimacy (" + leg.ToString("F3") + " to " + pol.Legitimacy.ToString("F3") + ")");
        Check(pol.CoupPlot > tp.CoupPlot, "and stirs plots");
        if (pol.PlotEvent == ill.Event) Check(pol.Plotter > 0 && pol.Plotter != pol.Ruler, "a plotter is found, and a coup they lead would cite the omen");
        var cap = w.Settlements[pol.Capital - 1];
        double g0 = Simulator.AdultGrievance(w, cap), leg1 = pol.Legitimacy;
        var good = PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Omen, Polity = pol.Id, Sign = 1, Strength = 1 });
        Check(good != null && pol.Legitimacy > leg1, "a good omen raises it");
        Check(Simulator.AdultGrievance(w, cap) < g0 || g0 == 0, "and calms the people");
        double shift = pol.Legitimacy - leg1, min = w.Params.OmenBase + w.Params.OmenPerStrength;
        Check(shift >= min - 1e-9 || pol.Legitimacy >= 1 - 1e-9, "by at least its base (" + shift.ToString("F3") + ")");
        var x = new StoryIndex(w);
        foreach (var iv in new[] { ill, good }) Console.WriteLine("    " + EventText.Sentence(x, L2Ev(w, iv.Event)) + "  //  " + EventText.Sentence(x, L2Ev(w, iv.Event), playerView: true));
        Check(EventText.Sentence(x, L2Ev(w, ill.Event)).Contains("doom") && EventText.Sentence(x, L2Ev(w, good.Event)).Contains("favour"), "read as doom and as favour");
    }

    static void Test_L2Prophecy()
    {
        // Fulfilled: foretell a famine, then send a drought.
        ulong seed = 1407;
        var w = L2World(seed, 60);
        var s = w.Settlements.Where(t => t.Alive && t.Population > 0 && MindSystem.TownBelief(w, t) > 0).OrderBy(t => t.Population).FirstOrDefault()
            ?? w.Settlements.First(t => t.Alive && t.Population > 0);
        var plan = new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = s.Id, Condition = (int)FateCondition.Plague, Years = 6, Strength = 1 };
        var fc = PlayerSystem.Preview(w, plan);
        var pro = PlayerSystem.Apply(w, plan);
        Check(pro != null, "a seer foretells plague");
        Check(pro.Seer > 0 && w.CharacterById(pro.Seer).Role == CharacterRole.Prophet, "the seer rises as a prophet");
        Check(L2Ev(w, pro.Event).CharacterId == pro.Seer, "and is named in the event");
        var seer = w.CharacterById(pro.Seer);
        var famPlan = new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = s.Id, Condition = (int)FateCondition.Famine, Years = 6, Strength = 1 };
        var fc0 = PlayerSystem.Preview(w, famPlan);
        PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Drought, Settlement = s.Id, Strength = 1, Years = 3 });
        var fc2 = PlayerSystem.Preview(w, famPlan);
        Check(fc2.Chance > fc0.Chance, "a famine forecast sees a drought (" + fc0.Chance.ToString("F2") + " to " + fc2.Chance.ToString("F2") + ")");
        PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Plague, Settlement = s.Id, Strength = 1 });
        long before = 0, after = 0, unbelievers = 0;
        for (int i = 0; i < 4 * 7 && !pro.Ended; i++)
        {
            long b0 = pro.Faith > 0 ? s.AllCohorts.Sum(c => c.Ideas.Get(pro.Faith)) : 0;
            long u0 = s.AllCohorts.Sum(c => c.Count - c.Ideas.BeliefTotal());
            Simulator.Step(w);
            if (pro.Outcome == 1) { before = b0; unbelievers = u0; after = pro.Faith > 0 ? s.AllCohorts.Sum(c => c.Ideas.Get(pro.Faith)) : 0; }
        }
        Check(pro.Ended, "the prophecy has run its course");
        if (pro.Outcome == 1)
        {
            var ful = L2Ev(w, pro.OutcomeEvent);
            var trig = L2Ev(w, pro.Trigger);
            Check(ful.Type == WorldEventType.Prophet && trig.Type == WorldEventType.Plague && trig.Settlement == s.Id, "fulfilled by a plague at the town");
            Check(ful.Causes.Contains(pro.Event) && ful.Causes.Contains(trig.Id), "the fulfilment cites both the prophecy and the plague");
            Check(seer.Status != CharacterStatus.Active || seer.Standing > w.Params.SeerHold, "the seer's standing rose");
            if (pro.Faith > 0) Check(after > before || unbelievers < 10, "the seer's faith gained believers in the town (" + before + " to " + after + ")");
            var x = new StoryIndex(w);
            Check(Consequences.TracesTo(x, ful.Id, pro), "the fulfilment traces to the prophecy");
            string nat = EventText.Sentence(x, L2Ev(w, pro.Event)), pl = EventText.Sentence(x, L2Ev(w, pro.Event), playerView: true);
            Console.WriteLine("    " + nat + "  //  " + pl);
            Console.WriteLine("    " + EventText.Sentence(x, ful));
            Check(nat.Contains("foretold plague") && nat.Contains("came to pass") && !HandWords.IsMatch(nat), "told naturally with its outcome");
            Check(pl.StartsWith("You had a seer in " + Names.Settlement(w, s.Id)) && pl.Contains("within 6 years"), "and the player's way");
        }
        else Check(false, "the plague sent fulfilled the prophecy (outcome " + pro.Outcome + ")");

        // Unfulfilled: growth by a fifth within a year.
        var w2 = L2World(seed, 60);
        var s2 = w2.Settlements.First(t => t.Alive && t.Population > 0);
        var un = PlayerSystem.Apply(w2, new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = s2.Id, Condition = (int)FateCondition.Growth, Years = 1, Strength = 1 });
        var seer2 = un.Seer > 0 ? w2.CharacterById(un.Seer) : null;
        L2Steps(w2, 4);
        double standBefore = seer2 != null ? seer2.Standing : 0;
        long held0 = un.Faith > 0 ? s2.AllCohorts.Sum(c => c.Ideas.Get(un.Faith)) : 0;
        L2Steps(w2, 1);
        Check(un.Ended && un.Outcome == -1, "a prophecy of sudden growth fails");
        if (seer2 != null && seer2.Alive) Check(seer2.Standing < standBefore * (1 - w2.Params.SeerLoss) + 0.05, "the seer loses standing (" + standBefore.ToString("F2") + " to " + seer2.Standing.ToString("F2") + ")");
        var x2 = new StoryIndex(w2);
        string n2 = EventText.Sentence(x2, L2Ev(w2, un.Event));
        Console.WriteLine("    " + n2);
        Check(n2.Contains("never came to pass"), "told as failed");
    }

    static void Test_L2Curse()
    {
        ulong seed = 1408;
        Action<SimParams> hard = p => { p.CurseDeathBase = 0.3; };
        var (w, twin) = L2Ready(seed, 60, x => L2Chiefdom(x) != null, hard);
        // The house with the most living members.
        int house = w.Characters.Where(c => c.Alive).Select(c => c.HouseId >= 0 ? c.HouseId : c.Id).GroupBy(h => h)
            .OrderByDescending(g => FateLevers.Members(w, g.Key).Count).ThenBy(g => g.Key).First().Key;
        var members = FateLevers.Members(w, house);
        Check(members.Count > 0, "a house with living members (" + members.Count + ")");
        var iv = PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Curse, House = house, Strength = 1, Years = 4 });
        Check(iv != null, "a curse on " + Names.House(w, house));
        Check(L2Ev(w, iv.Event).Settlement > 0, "the curse has a place");
        double stand0 = members.Sum(m => w.CharacterById(m.Id).Standing);
        L2Steps(w, 4 * 4 + 1); L2Steps(twin, 4 * 4 + 1);
        Check(iv.Ended, "the curse has run its span");
        Check(iv.Misfortunes > 0, "misfortunes befell the house (" + iv.Misfortunes + ", deaths " + iv.CurseDeaths + ")");
        var deaths = w.Chronicle.Where(e => e.Type == WorldEventType.Death && e.Causes.Contains(iv.Event)).ToList();
        Check(deaths.Count == iv.CurseDeaths, "every death of it cites the curse (" + deaths.Count + ")");
        Check(deaths.All(e => { var c = w.CharacterById(e.CharacterId); return c.HouseId == house || c.Id == house; }), "and only members die of it");
        int deadW = members.Count(m => !w.CharacterById(m.Id).Alive), deadT = members.Count(m => !twin.CharacterById(m.Id).Alive);
        Check(deadW >= deadT, "more of the house dead than in the twin (" + deadW + " vs " + deadT + ")");
        var x = new StoryIndex(w);
        foreach (var d in deaths) Check(Consequences.TracesTo(x, d.Id, iv), "a death traces to the curse");
        string nat = EventText.Sentence(x, L2Ev(w, iv.Event));
        Console.WriteLine("    " + nat + "  //  " + EventText.Sentence(x, L2Ev(w, iv.Event), playerView: true));
        Check(nat.StartsWith("Ill luck dogged " + Names.House(w, house)) && !HandWords.IsMatch(nat), "told naturally");
        Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Curse, House = house, Years = 2 }, out string why) || FateLevers.Members(w, house).Count > 0, "a curse needs the living (" + why + ")");
    }

    static void Test_L2Contingency()
    {
        ulong seed = 1409;
        var w = L2World(seed, 60);
        var s = w.Settlements.Where(t => t.Alive && t.Population > 0).OrderBy(t => t.Population).First();
        var then = new InterventionPlan { Kind = LeverKind.Flood, Settlement = s.Id, Strength = 0.6 };
        var plan = new InterventionPlan { Kind = LeverKind.Contingency, Settlement = s.Id, Condition = (int)FateCondition.Plague, Years = 6, Strength = 0, Then = then };
        double inf0 = w.Player.Influence, fee = PlayerSystem.Cost(w, plan), thenCost = PlayerSystem.Cost(w, then);
        int log0 = w.Player.Log.Count;
        var iv = PlayerSystem.Apply(w, plan);
        Check(iv != null, "a standing order: if plague, then flood");
        Near(w.Player.Influence, inf0 - fee - thenCost, 1e-6, "the fee is paid and the Then prepaid");
        Near(iv.Reserved, thenCost, 1e-9, "the Then's cost is held");
        PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Plague, Settlement = s.Id, Strength = 0.5 });
        L2Until(w, () => iv.Ended, 4 * 7);
        Check(iv.Outcome == 1, "the order fired (outcome " + iv.Outcome + ")");
        if (iv.Outcome == 1)
        {
            var fired = w.Player.Interventions.First(v => v.Event == iv.OutcomeEvent);
            var fe = L2Ev(w, fired.Event);
            Check(fired.Plan.Kind == LeverKind.Flood && fired.Plan.Settlement == s.Id && !fired.ByStoryteller, "its Then was applied");
            Check(fe.Causes.Contains(iv.Event) && fe.Causes.Contains(iv.Trigger), "and cites the order and the plague");
            Check(L2Ev(w, iv.Trigger).Type == WorldEventType.Plague, "the trigger is a plague");
            Check(w.Player.Log.Count == log0 + 2 && w.Player.Log.All(a => a.Plan == null || a.Plan.Kind != LeverKind.Flood), "only the order and the plague are logged, not the flood");
            Check(iv.Reserved == 0, "nothing is held any more");
            var x = new StoryIndex(w);
            Check(Consequences.TracesTo(x, fired.Event, iv), "the flood traces to the order");
            string nat = EventText.Sentence(x, L2Ev(w, iv.Event)), pl = EventText.Sentence(x, L2Ev(w, iv.Event), playerView: true);
            Console.WriteLine("    " + nat + "  //  " + pl);
            Check(!HandWords.IsMatch(nat) && pl.Contains("if plague comes within 6 years, then flood"), "told both ways");
        }

        // Lapsing: growth within a year never comes; the prepaid cost comes back.
        var w2 = L2World(seed, 60);
        var s2 = w2.Settlements.First(t => t.Alive && t.Population > 0);
        var then2 = new InterventionPlan { Kind = LeverKind.Bounty, Settlement = s2.Id, Strength = 0.5, Years = 2 };
        double i0 = w2.Player.Influence;
        var lap = PlayerSystem.Apply(w2, new InterventionPlan { Kind = LeverKind.Contingency, Settlement = s2.Id, Condition = (int)FateCondition.Growth, Years = 1, Strength = 0, Then = then2 });
        double fee2 = lap.Cost, held = lap.Reserved;
        int springs = 0;
        for (int i = 0; i < 5; i++) { if (World.SeasonOfYear(w2.Season) == 0) springs++; Simulator.Step(w2); }
        Check(lap.Ended && lap.Outcome == -1 && lap.OutcomeEvent == 0, "an order whose hour never comes lapses");
        Near(w2.Player.Influence, Math.Min(w2.Player.InfluenceMax, i0 - fee2 - held + springs * w2.Params.PlayerInfluenceRate) + held, 1e-6, "and its prepaid Then is refunded (only the fee is spent; the refill stops at the cap, the refund does not)");
        Check(w2.Player.Interventions.Count == 1, "nothing else was done");
    }

    static void Test_L2Forecast()
    {
        var (w, _) = L2Ready(1410, 60, x => L2Chiefdom(x) != null && L2Pair(x).a != null, twin: false);
        var pol = L2Chiefdom(w);
        var (a, b) = L2Pair(w);
        var s = w.Settlements.First(t => t.Alive && t.Population > 0);
        var ruler = pol != null ? RealmLevers.RulerOf(w, pol) : null;
        var plans = new List<InterventionPlan>();
        if (pol != null)
        {
            plans.Add(new InterventionPlan { Kind = LeverKind.RulerDeath, Polity = pol.Id });
            plans.Add(new InterventionPlan { Kind = LeverKind.Omen, Polity = pol.Id, Sign = -1, Strength = 1 });
            plans.Add(new InterventionPlan { Kind = LeverKind.Curse, House = ruler.HouseId >= 0 ? ruler.HouseId : ruler.Id, Years = 5 });
        }
        if (a != null) plans.Add(new InterventionPlan { Kind = LeverKind.Provoke, Polity = a.Id, OtherPolity = b.Id, Strength = 1 });
        foreach (FateCondition c in Enum.GetValues(typeof(FateCondition)))
        {
            if (c == FateCondition.None) continue;
            int at = (c == FateCondition.War || c == FateCondition.RulerFall) && pol != null ? pol.Capital : s.Id;
            plans.Add(new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = at, Condition = (int)c, Years = 10 });
        }
        plans.Add(new InterventionPlan { Kind = LeverKind.Contingency, Settlement = s.Id, Condition = 1, Years = 10, Then = new InterventionPlan { Kind = LeverKind.Plague, Settlement = s.Id, Strength = 1 } });
        bool inRange = true, noted = true;
        foreach (var plan in plans)
        {
            var f = PlayerSystem.Preview(w, plan);
            bool ok = f.Deaths >= 0 && f.UnrestRisk >= 0 && f.UnrestRisk <= 1 && (f.Chance == -1 || (f.Chance >= 0 && f.Chance <= 1));
            if (!ok) { inRange = false; Console.WriteLine("  out of range: " + plan.Kind + " chance " + f.Chance + " unrest " + f.UnrestRisk); }
            if (f.Notes.Count == 0) noted = false;
            Console.WriteLine("    " + plan.Kind + (plan.Condition > 0 ? " (" + (FateCondition)plan.Condition + ")" : "") + ": " + string.Join("; ", f.Notes));
        }
        Check(plans.Count >= 9, "forecasts for every lever were tried (" + plans.Count + ")");
        Check(inRange, "chances, deaths and unrest are in range");
        Check(noted, "every forecast has notes");
        if (pol != null) Check(PlayerSystem.Preview(w, plans[0]).Notes.Any(n => n.Contains("succession dispute") || n.Contains("heir")), "a ruler's death foretells the succession");
        // Every condition can be previewed everywhere: a town of no realm has no wars or rulers to count, and no error.
        int free = 0, threw = 0;
        foreach (var t in w.Settlements.Where(t => t.Alive))
        {
            if (t.PolityId == 0) free++;
            foreach (FateCondition c in Enum.GetValues(typeof(FateCondition)))
                foreach (var kind in new[] { LeverKind.Prophecy, LeverKind.Contingency })
                    try { PlayerSystem.Preview(w, new InterventionPlan { Kind = kind, Settlement = t.Id, Condition = (int)c, Years = 10 }); }
                    catch (Exception e) { if (threw++ == 0) Console.WriteLine("  " + kind + " (" + c + "): " + e.Message); }
        }
        Check(free > 0 && threw == 0, "every condition forecasts at every town, " + free + " of them in no realm (" + threw + " errors)");
        var con = PlayerSystem.Preview(w, plans.Last());
        var thenF = PlayerSystem.Preview(w, plans.Last().Then);
        Near(con.Deaths, con.Chance * thenF.Deaths, 1e-9, "a standing order forecasts its Then's deaths, scaled by the chance");
    }

    static void Test_L2Storyteller()
    {
        var (w, _) = L2Ready(1404, 20, x => L2Chief(x) != null && L2Pair(x).a != null, p => p.StorytellerChaosRate = 1, twin: false);
        PlayerSystem.SetStoryteller(w, StorytellerMode.Chaos);
        int aimed = 0, orders = 0, accepted = 0;
        var kinds = new HashSet<LeverKind>();
        for (int year = 0; year < 40; year++)
        {
            L2Until(w, () => World.SeasonOfYear(w.Season) == 0, 4);
            foreach (var (plan, _) in Storyteller.Candidates(w, 1e6))
            {
                if (!L2Kinds.Contains(plan.Kind)) continue;
                if (plan.Kind == LeverKind.Contingency) orders++;
                var d = PlayerSystem.Def(plan.Kind);
                bool set = d.Target == LeverTarget.Polity ? plan.Polity > 0 && (plan.Kind != LeverKind.Provoke || plan.OtherPolity > 0)
                    : d.Target == LeverTarget.House ? plan.House > 0 : d.Target == LeverTarget.Character ? plan.Character > 0 : plan.Settlement > 0 && plan.Condition > 0;
                if (set) aimed++;
                if (d.Category == LeverCategory.Realm ? RealmLevers.Valid(w, plan, out _) : FateLevers.Valid(w, plan, out _)) { accepted++; kinds.Add(plan.Kind); }
            }
            Simulator.Step(w);
        }
        int made = w.Player.Interventions.Count(v => v.ByStoryteller && L2Kinds.Contains(v.Plan.Kind));
        Console.WriteLine("    chaos: " + aimed + " new-lever candidates aimed, " + accepted + " acceptable (" + string.Join(", ", kinds) + "), " + made + " made");
        Check(aimed > 0 && accepted > 0, "chaos offers new levers aimed at real targets");
        Check(orders == 0 && w.Player.Interventions.All(v => !v.ByStoryteller || v.Plan.Kind != LeverKind.Contingency), "and never a standing order");
    }

    static void Test_L2Save()
    {
        ulong seed = 1406; // a world that comes to a war within 160 years
        Action<SimParams> tw = L2Tweak;
        // One world taking every lever, saved and replayed.
        var w = SmallWorld(seed, 20, tw);
        bool all = true;
        var applied = new HashSet<LeverKind>();
        for (int season = 0; season < 4 * 160 && !L2Kinds.All(applied.Contains); season++)
        {
            Simulator.Step(w);
            foreach (var plan in L2Plans(w))
            {
                if (applied.Contains(plan.Kind)) continue;
                if (PlayerSystem.Apply(w, plan) != null) applied.Add(plan.Kind);
            }
        }
        L2Steps(w, 8);
        foreach (var k in L2Kinds) if (!applied.Contains(k)) { all = false; Console.WriteLine("  never applied: " + k + " (polities " + string.Join(", ", w.Polities.Where(p => !p.Ended).Select(p => p.Id + ":" + p.Members.Count + " war " + p.AtWar)) + "; wars " + w.Wars.Count + ", battles " + w.Wars.Sum(x => x.Battles) + ", generals " + w.Characters.Count(c => c.Role == CharacterRole.General) + ", notables " + w.LivingNotables + ", year " + w.Year + ")"); }
        Check(all, "every new lever was applied in the save's world");
        var g = SaveGame.Of(w);
        string text = g.Write();
        var back = Replay.Load(SaveGame.Parse(text));
        Check(back.StateHash() == w.StateHash(), "the save replays to the same hash");
        Check(back.Player.Interventions.Count == w.Player.Interventions.Count, "with the same interventions (" + w.Player.Interventions.Count + ")");
        for (int i = 0; i < 12; i++) { Simulator.Step(w); Simulator.Step(back); }
        Check(back.StateHash() == w.StateHash(), "and runs on identically");

        // Determinism: the same plans in two fresh worlds.
        var d1 = L2World(seed + 1, 70); var d2 = L2World(seed + 1, 70); L2Until(d1, () => L2Chiefdom(d1) != null, 400); L2Steps(d2, d1.Season - d2.Season);
        foreach (var plan in L2Plans(d1)) PlayerSystem.Apply(d1, plan);
        foreach (var plan in L2Plans(d2)) PlayerSystem.Apply(d2, plan);
        L2Steps(d1, 40); L2Steps(d2, 40);
        Check(d1.StateHash() == d2.StateHash() && d1.Player.Interventions.Count > 2, "the same levers in the same world give the same world (" + d1.Player.Interventions.Count + " interventions)");
    }

    /// <summary>A plan for each new lever that may apply now (targets chosen by fixed rules).</summary>
    static List<InterventionPlan> L2Plans(World w)
    {
        var list = new List<InterventionPlan>();
        var pol = L2Chiefdom(w);
        var s = w.Settlements.Where(t => t.Alive && t.Population > 0).OrderBy(t => t.Id).FirstOrDefault();
        if (pol != null)
        {
            var ruler = RealmLevers.RulerOf(w, pol);
            list.Add(new InterventionPlan { Kind = LeverKind.Omen, Polity = pol.Id, Sign = -1, Strength = 0.6 });
            list.Add(new InterventionPlan { Kind = LeverKind.Curse, House = ruler.HouseId >= 0 ? ruler.HouseId : ruler.Id, Strength = 0.8, Years = 3 });
            list.Add(new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = pol.Capital, Condition = (int)FateCondition.RulerFall, Years = 3, Strength = 0.7 });
            list.Add(new InterventionPlan { Kind = LeverKind.RulerDeath, Polity = pol.Id, Strength = 0.5 });
        }
        var (a, b) = L2Pair(w);
        if (a != null) list.Add(new InterventionPlan { Kind = LeverKind.Provoke, Polity = a.Id, OtherPolity = b.Id, Strength = 0.9 });
        var g = L2General(w);
        if (g != null) list.Add(new InterventionPlan { Kind = LeverKind.Mutiny, Character = g.Id, Strength = 0.8 });
        if (s != null && pol != null && a != null) // once the realms are there, so as not to change who rises first
        {
            list.Add(new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = s.Id, Condition = (int)FateCondition.Famine, Years = 4, Strength = 1 });
            list.Add(new InterventionPlan { Kind = LeverKind.Contingency, Settlement = s.Id, Condition = (int)FateCondition.Famine, Years = 5, Then = new InterventionPlan { Kind = LeverKind.Plague, Settlement = s.Id, Strength = 0.4 } });
            list.Add(new InterventionPlan { Kind = LeverKind.Drought, Settlement = s.Id, Strength = 1, Years = 2 });
        }
        return list;
    }
}
