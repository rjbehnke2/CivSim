using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

// Great realms can fall, and strong ones keep raiders out (DESIGN 6.41, rules 4).
public static partial class Program
{
    static void RealmTests()
    {
        Run("Realms: a disputed succession breaks a large realm into connected realms with rulers and their share", Test_RealmSplit);
        Run("Realms: a child of the ruler who is passed over leads a breakaway, still who they were", Test_SiblingSplit);
        Run("Realms: what makes a split likelier, and what does not", Test_SplitRisk);
        Run("Realms: the parts claim the whole or part in peace, and a war between them cites the split", Test_SplitAftermath);
        Run("Realms: a league breaks apart too, when its elder dies", Test_LeagueSplit);
        Run("Realms: raids are rarer inside a strong realm, and come back when it breaks down", Test_RaidGuard);
        Run("Realms: a raid's dead are told as a share of the town, and the worst raids rank higher", Test_RaidTold);
    }

    /// <summary>A world 200 years on, and a kingdom of 20 connected towns made in it (no realm splits by itself).</summary>
    static World BigRealm(out Polity pol, int rules = World.CurrentRules, Government g = Government.Chiefdom)
    {
        var p = new SimParams { Settlements = 40, PopulationPerSettlement = 3000, SplitMax = 0 };
        var w = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), p, 77, rules);
        Simulator.Run(w, 4 * 200);
        pol = w.Polities.Where(q => !q.Ended && q.Government == Government.Chiefdom && q.Ruler > 0 && w.CharacterById(q.Ruler).Alive).OrderByDescending(q => q.Members.Count).ThenBy(q => q.Id).First();
        while (pol.Members.Count < 20)
        {
            Settlement next = null;
            foreach (int id in pol.Members) foreach (var (o, _) in Links.Neighbours(w, w.Settlements[id - 1])) if (o.PolityId != pol.Id && next == null) next = o;
            var from = PolitySystem.Of(w, next);
            if (from == null) { from = new Polity { Id = -1 }; next.PolityId = -1; from.Members.Add(next.Id); }
            PolitySystem.Transfer(w, from, pol, next);
        }
        if (g == Government.Council) { pol.Government = g; pol.Ruler = -1; foreach (var n in w.Settlements[pol.Capital - 1].Notables) if (n.Role == CharacterRole.Merchant) n.Standing = 0; }
        pol.Treasury = 10_000; pol.Granary = 5_000;
        w.Params.SplitMax = 1; w.Params.SplitBase = 10; w.Params.SplitBigTowns = w.Params.SplitMinTowns; w.Params.SplitAgeYears = 1; // the next succession is sure to be disputed
        return w;
    }

    static WorldEvent BreakRealm(World w, Polity pol)
    {
        w.Player.Influence = 1000;
        PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.RulerDeath, Polity = pol.Id, Strength = 0 });
        Check(!w.CharacterById(pol.Ruler).Alive, "the ruler died");
        PolitySystem.Step(w);
        return w.Chronicle.LastOrDefault(e => e.Type == WorldEventType.RealmSplit);
    }

    static bool Connected(World w, List<int> towns)
    {
        var seen = new HashSet<int> { towns[0] }; var next = new Queue<int>(seen);
        while (next.Count > 0) foreach (var (o, _) in Links.Neighbours(w, w.Settlements[next.Dequeue() - 1])) if (towns.Contains(o.Id) && seen.Add(o.Id)) next.Enqueue(o.Id);
        return seen.Count == towns.Count;
    }

    static void Test_RealmSplit()
    {
        var w = BigRealm(out var pol);
        var p = w.Params;
        bool whole = Connected(w, pol.Members);
        var parts = PolitySystem.Parts(w, pol);
        Check(whole && parts.Count >= 2 && parts.Sum(k => k.Count) == pol.Members.Count, "a connected realm of " + pol.Members.Count + " towns has " + parts.Count + " parts to break into");
        Check(parts.All(k => Connected(w, k)) && parts.All(k => k.Count >= p.SplitMinPart), "each part hangs together and is no hamlet: " + string.Join(", ", parts.Select(k => k.Count)));
        Check(parts[0][0] == pol.Capital, "the first part keeps the capital");
        int ruler = pol.Ruler, polities = w.Polities.Count;
        var ev = BreakRealm(w, pol);
        Check(ev != null && ev.Polity == pol.Id && ev.Severity > 0 && ev.Severity < 1, "the realm broke apart when its ruler died");
        if (ev == null) return;
        var born = w.Polities.Skip(polities).ToList();
        Check(born.Count == parts.Count - 1 && born.All(q => q.Members.Count >= p.SplitMinPart && Connected(w, q.Members)), "each other part is a realm of its own");
        Check(pol.Ruler > 0 && pol.Ruler != ruler && born.All(q => q.Ruler > 0 && w.CharacterById(q.Ruler).Alive && w.CharacterById(q.Ruler).Settlement == q.Capital), "each has a living ruler in its capital");
        Check(born.All(q => q.Treasury > 0 && q.Granary > 0) && pol.Treasury < 10_000 + pol.TaxYear, "each took its share of the treasury and granary");
        Check(w.Settlements.All(s => s.PolityId == 0 || w.Polities[s.PolityId - 1].Members.Contains(s.Id)), "every town belongs where it says it does");
        Check(born.All(q => w.Chronicle.Any(e => e.Id == q.FoundedEvent && e.Causes.Contains(ev.Id))) && w.Chronicle.Any(e => ev.Causes.Contains(e.Id) && e.Type == WorldEventType.Death && e.CharacterId == ruler), "the chronicle ties it to the ruler's death, and the new realms to it");

        var x = new StoryIndex(w);
        string told = EventText.Sentence(x, ev), why = Explain.Why(x, ev.Id);
        var heir = born[0].Ruler;
        Check(told.Contains("throne") && told.Contains(Names.Given(w, ruler)) && told.Contains(Names.Given(w, heir)) && told.Contains(Names.Given(w, pol.Ruler)), "who disputed what: " + told);
        Check(why.Contains("What was disputed: the throne") && why.Contains(", because ") && ev.Weighed != null && ev.Weighed.Length > 0, "and why: " + why);
        Check(Biography.Of(w, heir).Contains("claimed the throne of " + Names.Polity(w, pol.Id)), "a claimant's life says so");

        var old = BigRealm(out var was, 3);
        BreakRealm(old, was);
        Check(old.Chronicle.All(e => e.Type != WorldEventType.RealmSplit), "a world under older rules never sees one");
    }

    static void Test_SiblingSplit()
    {
        var w = BigRealm(out var pol);
        w.Params.SuccessionDispute = 0; // the eldest follows
        var ruler = w.CharacterById(pol.Ruler);
        foreach (int id in pol.Members) w.Settlements[id - 1].Children.Clear();
        var heirs = new List<Child>();
        for (int i = 0; i < 2; i++)
        {
            var c = new Child { Id = w.Children.Count + 1, Parent = ruler.Id, HouseId = pol.Dynasty, BirthSeason = w.Season - 4 * (30 - 5 * i), Birthplace = pol.Capital, Settlement = pol.Capital };
            w.Children.Add(c); w.Settlements[pol.Capital - 1].Children.Add(c); ruler.Children++; heirs.Add(c);
        }
        int n = w.Polities.Count, house = pol.Dynasty;
        var ev = BreakRealm(w, pol);
        Check(ev != null && w.Polities.Count > n && heirs.All(c => c.CharacterId > 0), "both children rose");
        if (ev == null || heirs[1].CharacterId <= 0) return;
        var second = w.CharacterById(heirs[1].CharacterId); var np = w.Polities[n];
        Check(pol.Ruler == heirs[0].CharacterId && np.Ruler == second.Id, "the eldest kept the capital and the younger leads a breakaway");
        Check(second.HouseId == house && np.Dynasty == house && second.BirthSeason == heirs[1].BirthSeason && Names.Given(w, second.Id) == Names.ChildGiven(w, heirs[1].Id) && second.Settlement == np.Capital, "with their own name, house and birth");
        string told = EventText.Sentence(new StoryIndex(w), ev);
        Check(told.Contains(Names.Given(w, second.Id)) && told.Contains("(child of " + Names.Given(w, ruler.Id) + ")") && ev.Weighed.Any(r => r.Kind == WeighedKind.Heirs) && Explain.Why(new StoryIndex(w), ev.Id).Contains("more than one heir"), told + " " + Explain.Why(new StoryIndex(w), ev.Id));
    }

    static void Test_SplitRisk()
    {
        var w = BigRealm(out var pol);
        var p = w.Params; var d = new SimParams(); p.SplitBase = d.SplitBase; p.SplitMax = d.SplitMax; p.SplitAgeYears = d.SplitAgeYears;
        pol.FoundedSeason = w.Season - 4 * 100; pol.DynastySince = w.Season; pol.Legitimacy = 0.5;
        double plain = PolitySystem.Risk(w, pol).Chance;
        Check(plain > 0.05 && plain < 0.8, "a large realm may break at a succession (" + plain.ToString("P0") + ")");
        pol.Legitimacy = 0.9; Check(PolitySystem.Risk(w, pol).Chance < plain, "a trusted rule holds it together"); pol.Legitimacy = 0.5;
        pol.DynastySince = w.Season - 4 * 80; Check(PolitySystem.Risk(w, pol).Chance < plain, "so does a house long on the throne"); pol.DynastySince = w.Season;
        pol.FoundedSeason = w.Season - 4 * 5; Check(PolitySystem.Risk(w, pol).Chance < 0.2 * plain, "a young realm rarely breaks"); pol.FoundedSeason = w.Season - 4 * 100;
        var rival = PolitySystem.Rivals(w, pol);
        foreach (var c in rival) c.Standing = 0;
        foreach (var c in rival) if (c.HouseId == pol.Dynasty) c.HouseId = -1;
        double none = PolitySystem.Risk(w, pol).Chance;
        var some = w.Settlements.Where(s => s.PolityId == pol.Id).SelectMany(s => s.Notables).Where(n => n.Status == CharacterStatus.Active && n.Id != pol.Ruler).Take(2).ToList();
        foreach (var n in some) { n.Role = CharacterRole.General; n.Standing = 0.8; }
        Check(some.Count == 2 && PolitySystem.Risk(w, pol).Chance > none, "rival claimants make it likelier");
        double before = PolitySystem.Risk(w, pol).Chance;
        foreach (int id in pol.Members.Where(m => m != pol.Capital).Take(6)) { var c = w.NewEvent(WorldEventType.Conquest, w.Settlements[id - 1], 0); c.Polity = pol.Id; }
        Check(PolitySystem.Risk(w, pol).Chance > before, "and so do towns lately conquered");
        while (pol.Members.Count >= p.SplitMinTowns) { var s = w.Settlements[pol.Members.First(m => m != pol.Capital) - 1]; PolitySystem.Release(w, pol, s); }
        Check(PolitySystem.Risk(w, pol).Chance == 0, "a small realm never does");
    }

    static void Test_SplitAftermath()
    {
        int claims = 0, peace = 0;
        foreach (double claim in new[] { 0.0, 100.0 })
        {
            var w = BigRealm(out var pol);
            w.Params.SplitClaim = claim;
            int n = w.Polities.Count;
            BreakRealm(w, pol);
            foreach (var q in w.Polities.Skip(n))
            {
                bool truce = w.Truces.TryGetValue((long)Math.Min(q.Id, pol.Id) * 1_000_000 + Math.Max(q.Id, pol.Id), out int until) && until >= w.Season + 4 * 25;
                bool foes = WarSystem.Enmity(w, q.Id, pol.Id) >= 1 && WarSystem.Enmity(w, pol.Id, q.Id) >= 1;
                Check(truce != foes, "a part either claims the whole or has agreed to part");
                if (truce) peace++; else claims++;
            }
            if (claim < 1) continue;
            if (WarSystem.Of(w, pol) is War old) { old.Ended = true; old.EndSeason = w.Season; w.Polities[old.Attacker - 1].AtWar = w.Polities[old.Defender - 1].AtWar = 0; } // an earlier war is over
            w.Params.WarRate = 100; // and everyone else keeps the peace
            for (int a = 1; a <= w.Polities.Count; a++) for (int b = a + 1; b <= w.Polities.Count; b++) if (a != pol.Id && b != pol.Id || b <= n) w.Truces[a * 1_000_000L + b] = int.MaxValue;
            WarSystem.Step(w);
            var war = w.Chronicle.LastOrDefault(e => e.Type == WorldEventType.WarDeclared && e.Detail == "claim");
            Check(war != null && war.Causes.Any(c => w.Chronicle[(int)c - 1].Type == WorldEventType.RealmSplit), "their war cites the split (wars: " + string.Join(", ", w.Chronicle.Where(e => e.Type == WorldEventType.WarDeclared && e.Season == w.Season).Select(e => e.Polity + " " + e.Detail)) + ")");
            if (war != null) Check(EventText.Sentence(new StoryIndex(w), war).Contains("over the rule of the realm"), EventText.Sentence(new StoryIndex(w), war));
        }
        Check(claims > 0 && peace > 0, claims + " claims and " + peace + " partings in peace");
    }

    static void Test_LeagueSplit()
    {
        var w = BigRealm(out var pol, World.CurrentRules, Government.Council);
        w.Params.SplitElderYears = 1; w.Params.MerchantCouncil = 2;
        PolitySystem.Step(w);
        var ev = w.Chronicle.LastOrDefault(e => e.Type == WorldEventType.RealmSplit && e.Polity == pol.Id);
        Check(ev != null, "a great league breaks apart");
        if (ev != null) Check(EventText.Sentence(new StoryIndex(w), ev).Contains("when its leading elder was gone"), EventText.Sentence(new StoryIndex(w), ev));
    }

    static void Test_RaidGuard()
    {
        var w = BigRealm(out var pol);
        pol.AtWar = 0; pol.Treasury = 1e9; pol.Legitimacy = 0.8;
        Settlement At(double share) { return pol.Members.Select(id => w.Settlements[id - 1]).OrderBy(s => Math.Abs(share - Links.Neighbours(w, s).Count(o => o.s.PolityId == pol.Id) / (double)Links.Neighbours(w, s).Count())).First(); }
        Settlement inner = At(1), edge = At(0);
        double strong = PolitySystem.Guard(w, inner);
        Check(strong > 0.7 && strong < 1 && PolitySystem.Guard(w, edge) < strong, "a strong realm keeps most raids away (" + strong.ToString("P0") + "), fewer at its edge (" + PolitySystem.Guard(w, edge).ToString("P0") + ")");
        pol.Legitimacy = 0.05;
        Check(PolitySystem.Guard(w, inner) == 0, "a broken one keeps none away");
        // The same season twice, but for the realm's order: only its hold differs, so every raid of the good year comes in
        // the bad one too.
        int Raids(double legitimacy, int rules)
        {
            var v = BigRealm(out var q, rules);
            q.Legitimacy = legitimacy; q.Treasury = 1e9; q.AtWar = 0;
            foreach (int id in q.Members) v.Settlements[id - 1].RaidRate = 0.5;
            int from = v.Chronicle.Count;
            Simulator.Step(v);
            return v.Chronicle.Skip(from).Count(e => e.Type == WorldEventType.Raid && q.Members.Contains(e.Settlement));
        }
        int good = Raids(0.8, World.CurrentRules), bad = Raids(0, World.CurrentRules), goodOld = Raids(0.8, 3), badOld = Raids(0, 3);
        Check(good < bad / 2, good + " raids in a season under a strong rule, " + bad + " under none");
        Check(goodOld == badOld && goodOld > 0, "and under older rules it made no difference (" + goodOld + ", " + badOld + ")");
    }

    static void Test_RaidTold()
    {
        var w = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), new SimParams { Settlements = 12 }, 7, 3);
        Simulator.Run(w, 4 * 150);
        ulong hash = w.StateHash();
        var x = new StoryIndex(w);
        var raids = w.Chronicle.Where(e => e.Type == WorldEventType.Raid && e.Deaths > 0).OrderBy(e => e.Severity).ToList();
        string told = EventText.Sentence(x, raids[raids.Count - 1]);
        Check(raids.All(e => EventText.Sentence(x, e).Contains(Text0(e.Deaths) + " dead, about one in ")), told);
        double worst = Timeline.Significance(x, raids[raids.Count - 1]), usual = Timeline.Significance(x, raids[raids.Count / 2]);
        Check(worst > 2 * usual && worst > 1.2, "the worst raid counts " + worst.ToString("F2") + ", a usual one " + usual.ToString("F2"));
        // The share worked out from a raid's strength is the share that died: against raids seen as they happen.
        double off = 0; int n = 0;
        for (int i = 0; i < 200; i++)
        {
            var people = w.Settlements.Select(s => s.Population).ToList(); int from = w.Chronicle.Count;
            Simulator.Step(w);
            foreach (var e in w.Chronicle.Skip(from)) if (e.Type == WorldEventType.Raid && e.Severity > 0.2 && e.Settlement <= people.Count) { off += Math.Abs(RealmText.RaidToll(w, e) * people[e.Settlement - 1] / Math.Max(1, e.Deaths) - 1); n++; }
        }
        Check(n > 5 && off / n < 0.1, "the share told is right within " + (off / Math.Max(1, n)).ToString("P0") + " (" + n + " raids)");
        Check(hash == Replayed().StateHash(), "telling it changes nothing");
        World Replayed() { var v = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), new SimParams { Settlements = 12 }, 7, 3); Simulator.Run(v, 4 * 150); return v; }
    }

    static string Text0(long n) { return n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture); }
}
