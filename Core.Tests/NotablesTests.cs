using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Definitions;
using CivSim.Core.Player;
using CivSim.Core.Save;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using WorldSnapshot = CivSim.Core.Save.Snapshot;

// Who is notable (realism, DESIGN 6.41): faiths' appeal, leading priests, and governors, landowners and scholars.
public static partial class Program
{
    static void NotablesTests()
    {
        Run("Notables: a blended faith falls back toward an ordinary pull (B1)", Test_AppealFallsBack);
        Run("Notables: only leading temples have a notable priest; the others still work", Test_LeadingPriests);
        Run("Notables: an ordinary priest becomes known by a deed", Test_KnownPriests);
        Run("Notables: governors hold towns for their realm, and lose office", Test_Governors);
        Run("Notables: landowners rise on good land and raise harvests and inequality", Test_Landowners);
        Run("Notables: scholars rise where writing is known, invent, teach and keep techniques", Test_Scholars);
        Run("Notables: no role crowds out the rest, and the new ones have their stories", Test_NotableMix);
        Run("Notables: a world with the new roles continues exactly from a snapshot", Test_NotablesSnapshot);
    }

    static World _grown;
    /// <summary>A default world at year 160 (do not change it).</summary>
    static World Grown()
    {
        if (_grown == null) { _grown = World.Create(DefaultDefs.Create(), new SimParams(), 10); Simulator.Run(_grown, 4 * 160); }
        return _grown;
    }
    static World GrownCopy() { return WorldSnapshot.Clone(Grown()); }

    static void Test_AppealFallsBack()
    {
        double Blend(int rules)
        {
            var p = new SimParams { Settlements = 30, PopulationPerSettlement = 2_000, SyncretismRate = 1 };
            var w = World.Create(DefaultDefs.Create(), p, 5, rules);
            var a = AddIdea(w, IdeaKind.Belief, new double[w.Defs.Axes.Length]);
            var b = AddIdea(w, IdeaKind.Belief, new double[w.Defs.Axes.Length]);
            a.Appeal = b.Appeal = 16;
            foreach (var s in w.Settlements) foreach (var c in s.AllCohorts) { c.Ideas.Add(a.Id, true, c.Count * 4 / 10); c.Ideas.Add(b.Id, true, c.Count * 4 / 10); }
            int n = w.Ideas.Count;
            w.Season = 4; IdeaSystem.Step(w);
            var made = w.Ideas.Skip(n).Where(i => i.Parents.Count == 2).ToList();
            Check(made.Count > 20, "faiths blend (" + made.Count + ")");
            return Math.Exp(made.Average(i => Math.Log(i.Appeal)));
        }
        double old = Blend(3), now = Blend(4);
        Near(old, 16, 3, "before, a blend was as strong as its parents");
        Near(now, 4, 0.8, "now it keeps the square root of their pull");
    }

    static void Test_LeadingPriests()
    {
        var w = GrownCopy();
        while (World.SeasonOfYear(w.Season) != 0) Simulator.Step(w);
        var leading = ReligionSystem.LeadingTemples(w);
        ReligionSystem.Step(w);
        var standing = w.Temples.Where(t => !t.Closed).ToList();
        Check(standing.Where(t => leading.Contains(t.Id)).All(t => t.HighPriest > 0 && w.CharacterById(t.HighPriest).Status == CharacterStatus.Active), "every leading temple has a living high priest");
        var plain = standing.Where(t => t.HighPriest < 0).ToList();
        Check(plain.Count > standing.Count / 3, "ordinary temples have none (" + plain.Count + " of " + standing.Count + ")");
        var older = plain.Where(t => t.FoundedSeason <= w.Season - 40).ToList(); // a new one has yet to win its authority
        Check(older.Count > 5 && older.Any(t => t.Food > 0) && older.Average(t => t.Authority) > 0.3 && older.All(t => ReligionSystem.Order(w, w.Settlements[t.Settlement - 1]) > 0), "they collect the tithe and keep order all the same");
        foreach (var pol in w.Polities.Where(x => !x.Ended))
        {
            var t = ReligionSystem.TempleOf(w, w.Settlements[pol.Capital - 1]);
            if (t != null && standing.Contains(t) && t.FoundedSeason < w.Season) Check(leading.Contains(t.Id), "a capital's temple leads (realm " + pol.Id + ")");
        }
        foreach (var g in standing.GroupBy(t => t.Faith)) Check(g.Any(t => t.HighPriest > 0), "every faith with a temple has a named priest");
        Check(ReligionSystem.LeadingTemples(SmallWorldRules(3)) == null, "under older rules every temple's priest is a notable");
    }

    static World SmallWorldRules(int rules) { return World.Create(DefaultDefs.Create(), new SimParams { Settlements = 6, PopulationPerSettlement = 2_000 }, 3, rules); }

    static void Test_KnownPriests()
    {
        // Relief that fed the town.
        var w = GrownCopy();
        w.Params.PriestFameRate = 1;
        while (World.SeasonOfYear(w.Season) != 0) Simulator.Step(w);
        var leading = ReligionSystem.LeadingTemples(w);
        var plain = w.Temples.Where(x => !x.Closed && x.HighPriest < 0 && !leading.Contains(x.Id) && IdeaSystem.Share(w.Settlements[x.Settlement - 1], x.Faith) > 0.3).ToList();
        Temple t = plain[0], idle = plain[1];
        var s = w.Settlements[t.Settlement - 1];
        t.ReliefSeen = t.ReliefGiven; idle.ReliefSeen = idle.ReliefGiven;
        var famine = w.NewEvent(WorldEventType.Famine, s, 0.5); Simulator_Remember(s, famine);
        t.ReliefGiven += 0.1 * Simulator.AnnualConsumption(s, w.Params);
        ReligionSystem.Step(w);
        Check(t.HighPriest > 0 && idle.HighPriest < 0, "the priest who fed the hungry is known; another is not");
        if (t.HighPriest > 0)
        {
            Check(w.Chronicle.Last(e => e.Type == WorldEventType.HighPriest && e.CharacterId == t.HighPriest).Causes.Contains(famine.Id), "the famine is why");
            Check(Biography.Of(w, t.HighPriest).Contains("known for feeding the hungry in the famine of "), "and the life tells it");
        }

        // A theocracy founded by a priest nobody had named.
        w = GrownCopy();
        w.Params.PriestUniteRate = 100;
        while (World.SeasonOfYear(w.Season) != 0) Simulator.Step(w);
        s = w.Settlements.First(x => x.Alive && x.TempleId > 0 && ReligionSystem.TempleOf(w, x).HighPriest < 0);
        if (PolitySystem.Of(w, s) is Polity old) PolitySystem.Release(w, old, s);
        t = ReligionSystem.TempleOf(w, s); t.Authority = 0.95;
        PolitySystem.Step(w);
        var pol = PolitySystem.Of(w, s);
        Check(pol != null && pol.Government == Government.Theocracy && pol.Ruler == t.HighPriest && t.HighPriest > 0, "an unnamed priest can still found a theocracy, and is known from then on");
    }

    static void Simulator_Remember(Settlement s, WorldEvent e) { s.Recent.Add(e); s.LastCrisis = e; s.LastCrisisSeason = e.Season; }

    static void Test_Governors()
    {
        var w = GrownCopy();
        w.Params.GovernorRate = 1;
        while (World.SeasonOfYear(w.Season) != 0) Simulator.Step(w);
        for (int i = 0; i < 6; i++) LocalFigures.Step(w);
        var realms = w.Polities.Where(x => !x.Ended).ToList();
        int Held(Polity x) => x.Members.Count(id => w.Settlements[id - 1].Governor > 0);
        Check(realms.Where(x => x.Members.Count >= 3).All(x => Held(x) >= 1), "a realm of three towns or more has a governor");
        Check(realms.All(x => Held(x) <= Math.Max(1, x.Members.Count / 2) && w.Settlements[x.Capital - 1].Governor == 0) && realms.Where(x => x.Members.Count < 3).All(x => Held(x) == 0), "few, never in the capital, none in small realms");
        var s = w.Settlements.First(x => x.Governor > 0 && PolitySystem.Of(w, x).Ruler > 0);
        var pol = PolitySystem.Of(w, s); var g = LocalFigures.Governor(w, s);
        Check(g.Role == CharacterRole.Governor && g.AgeYears >= 35, "a grown person holds the office");
        Check(LocalFigures.Order(w, s) > 0, "the governor keeps order");
        var ruler = w.CharacterById(pol.Ruler);
        RelationSystem.Change(w, g, ruler, 2, 0, false);
        double loyal = LocalFigures.Hold(w, pol, s);
        RelationSystem.Change(w, g, ruler, -2, 0, false);
        double hostile = LocalFigures.Hold(w, pol, s);
        Check(loyal < 1 && hostile > 1, "a loyal governor holds the town, a hostile one loosens it (" + loyal.ToString("F2") + ", " + hostile.ToString("F2") + ")");
        PolitySystem.Release(w, pol, s);
        w.Params.GovernorRate = 0;
        LocalFigures.Step(w);
        Check(s.Governor == 0 && w.Chronicle.Any(e => e.Type == WorldEventType.GovernorOut && e.CharacterId == g.Id), "the office ends when the town leaves the realm");
        Check(LocalFigures.Order(w, s) == 0, "and its effects with it");
        var other = w.Settlements.First(x => x.Governor > 0); var dead = LocalFigures.Governor(w, other);
        Simulator_Kill(w, other, dead);
        LocalFigures.Step(w);
        Check(other.Governor == 0, "and at a governor's death");
    }

    static void Simulator_Kill(World w, Settlement s, Character ch) { ch.Status = CharacterStatus.Dead; ch.EndSeason = w.Season; s.Notables.Remove(ch); w.LivingNotables--; }

    static void Test_Landowners()
    {
        var w = GrownCopy();
        w.Params.LandownerRise = 1000;
        while (World.SeasonOfYear(w.Season) != 0) Simulator.Step(w);
        foreach (var x in w.Settlements) x.FoodStores = 2 * Simulator.AnnualConsumption(x, w.Params);
        LocalFigures.Step(w);
        bool good(Settlement x) => w.Sites[x.SiteId - 1].Fertility >= w.Params.LandownerFertility;
        Check(w.Settlements.Where(x => x.Alive && good(x)).Count(x => LocalFigures.Of(x, CharacterRole.Landowner) != null) > 3, "landowners rise on good land");
        var s = w.Settlements.First(x => x.Alive && LocalFigures.Of(x, CharacterRole.Landowner) != null);
        var ch = LocalFigures.Of(s, CharacterRole.Landowner);
        double stores = s.FoodStores, before = Economy.Produce(w, s);
        ch.Standing = 0; s.FoodStores = stores;
        w.Params.LandownerYield = 0.2; ch.Standing = 0.5;
        Near(Economy.Produce(w, s) / before, 1.1 / 1.009, 0.02, "their fields bear more");
        Check(LocalFigures.Inequality(w, s) > 0, "at the price of inequality");
    }

    static void Test_Scholars()
    {
        var w = GrownCopy();
        w.Params.ScholarRise = 1000;
        foreach (var x in w.Settlements) if (x.Alive && x.Id % 2 == 0) x.Techs[Techs.Writing] = true;
        while (World.SeasonOfYear(w.Season) != 0) Simulator.Step(w);
        int before = w.Characters.Count;
        LocalFigures.Step(w);
        var risen = w.Characters.Skip(before).Where(c => c.Role == CharacterRole.Scholar).ToList();
        Check(risen.Count > 0 && risen.All(c => TechSystem.Knows(w.Settlements[c.Settlement - 1], Techs.Writing)), "scholars rise where writing is known (" + risen.Count + ")");
        Check(risen.All(c => Links.Neighbours(w, w.Settlements[c.Settlement - 1]).All(o => LocalFigures.Of(o.s, CharacterRole.Scholar) == null)), "and not beside another");
        var ch = risen[0]; var s = w.Settlements[ch.Settlement - 1];
        ch.Standing = 1;
        Near(LocalFigures.Invention(w, s), 3, 1e-9, "a scholar's town invents faster");
        Check(LocalFigures.Teaching(w, s, w.Settlements.First(x => x != s)) >= 1.5 && LocalFigures.LossYears(w, s) == 2 * w.Params.TechLossYears, "teaches more easily and forgets more slowly");
        // Every invention but those the town would have made anyway is the scholar's.
        for (int t = 0; t < Techs.Count; t++) s.Techs[t] = t == Techs.Writing;
        w.Params.TechBase = 0.9e-3; w.Params.ScholarInvention = 1e6;
        ch.Standing = 0.5;
        TechSystem.Step(w);
        var made = w.Chronicle.Where(e => e.Type == WorldEventType.TechInvented && e.Season == w.Season && e.Settlement == s.Id && e.CharacterId == ch.Id).ToList();
        Check(made.Count > 0 && ch.Standing > 0.5, "their inventions are told as theirs and add to their name");
        if (made.Count > 0) Check(EventText.Sentence(new StoryIndex(w), made[0], -1).Contains("the work of " + Names.CharacterIn(w, ch.Id, s.Id)), "in words too: " + EventText.Sentence(new StoryIndex(w), made[0], -1));
    }

    static void Test_NotableMix()
    {
        // Eight worlds at years 160 and 300 would be measured by hand (DESIGN 6.41); here one world, loosely.
        var w = Grown();
        var living = w.Settlements.SelectMany(s => s.Notables).ToList();
        var top = living.GroupBy(c => c.Role).OrderByDescending(g => g.Count()).First();
        Check(top.Count() <= 0.5 * living.Count, "the largest role is " + top.Key + ", " + top.Count() + " of " + living.Count);
        var x = new StoryIndex(w);
        foreach (var role in new[] { CharacterRole.Governor, CharacterRole.Landowner, CharacterRole.Scholar })
        {
            var all = w.Characters.Where(c => c.Role == role).ToList();
            Check(all.Count > 0, "there have been " + role + "s");
            string word = role.ToString().ToLowerInvariant();
            Check(all.All(c => c.AgeAt(c.RoseSeason) >= w.Params.OfficeAgeMin[(int)role] && c.AgeAt(c.RoseSeason) <= w.Params.OfficeAgeMax[(int)role]), "each rose at the ages of a " + word);
            foreach (var c in all)
            {
                string bio = Biography.Of(x, c.Id);
                Check(bio.Contains(word) && !bio.Contains("rebel") && !bio.Contains("Led no riots"), "the life of " + word + " " + c.Id + " says what they were");
            }
        }
        foreach (var e in w.Chronicle)
            if (e.Type == WorldEventType.Governor || e.Type == WorldEventType.GovernorOut || e.Type == WorldEventType.Landowner || e.Type == WorldEventType.Scholar)
                Check(!Explain.Why(x, e.Id).Contains("someone") && !EventText.Sentence(x, e, -1).Contains("Governor"), "told in words: " + EventText.Sentence(x, e, -1));
        var before = World.Create(DefaultDefs.Create(), new SimParams { Settlements = 20 }, 10, 3); Simulator.Run(before, 4 * 160);
        Check(before.Characters.All(c => c.Role <= CharacterRole.Merchant) && before.Budget.ByRole.Length == 6, "older rules have none of them");
    }

    static void Test_NotablesSnapshot()
    {
        var w = World.Create(DefaultDefs.Create(), new SimParams { Settlements = 25 }, 12); Simulator.Run(w, 4 * 150);
        Check(w.Characters.Any(c => c.Alive && c.Role == CharacterRole.Governor), "a governor is in office");
        var copy = WorldSnapshot.Take(w).Restore(w.Defs);
        Check(copy.StateHash() == w.StateHash() && SnapTwinSteps(w, copy, 30) == int.MinValue, "both go on alike");
    }
}
