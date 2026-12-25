using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Core.Player;
using CivSim.Core.Simulation;

// M15: forecast tests. The levers' previews against what the levers then do, measured against twin worlds run without
// them (as `civsim play --forecast` measures over many more worlds): deaths and famine for the weather and soil levers,
// the chance of war after a border incident, a coup after an ill omen, and the base rates a prophecy is weighed by.
// And Preview is pure: no state change, no draws from the world's streams, the same answer twice.
public static partial class Program
{
    static void ForecastTests()
    {
        Run("Forecast: Preview is pure for every lever (hash unchanged, the same answer twice)", Test_FcPure);
        Run("Forecast: a drought's deaths and famine against twins; the M14 neighbours undercounted them", Test_FcDrought);
        Run("Forecast: floods, harsh winters and good years against twins", Test_FcWeather);
        Run("Forecast: exhausted soil lasts, and so does its toll", Test_FcSoil);
        Run("Forecast: a border incident's chance of war, with and without it", Test_FcProvoke);
        Run("Forecast: an ill omen's coup needs a leader; prophecies' base rates against what came", Test_FcFate);
    }

    /// <summary>One season stepped; the hunger deaths it brought to the given settlements as the loop kills them in
    /// expectation (HungerMortality x (1 - food met)^power x the vulnerable people before the step).</summary>
    static double FcHunger(World w, List<int> ids)
    {
        var p = w.Params;
        var v = new double[ids.Count];
        for (int j = 0; j < ids.Count; j++)
        {
            var s = w.Settlements[ids[j] - 1];
            if (s.Alive) for (int b = 0; b < s.BandCount; b++) v[j] += s.CountInBand(b) * p.HungerVulnerability[b];
        }
        Simulator.Step(w);
        double d = 0;
        for (int j = 0; j < ids.Count; j++)
        {
            var s = w.Settlements[ids[j] - 1];
            if (s.Alive) d += p.HungerMortality * Math.Pow(1 - s.FoodSatisfaction, p.HungerMortalityPower) * v[j];
        }
        return d;
    }

    /// <summary>A lever applied to a world and its twin left alone, both run over the forecast's horizon: the
    /// forecast, and what came (with minus without): deaths in the reach (hunger, and those written on the
    /// intervention's event: cold, drowning) and the target in famine at some season.</summary>
    static (Forecast f, double deaths, double famine) FcTwin(ulong seed, int years, InterventionPlan plan, Action<SimParams> tweak = null, int settlements = 16)
    {
        var a = LeverWorld(seed, years, tweak, settlements); var b = LeverWorld(seed, years, tweak, settlements);
        var f = PlayerSystem.Preview(a, plan);
        var reach = PlayerSystem.Reach(a, plan);
        int h = Levers.ForecastSeasons(a.Params, plan);
        int ca = a.Chronicle.Count;
        if (PlayerSystem.Apply(a, plan) == null) return (f, double.NaN, double.NaN);
        bool fa = false, fb = false;
        double da = 0, db = 0;
        for (int k = 0; k < h; k++)
        {
            da += FcHunger(a, reach); db += FcHunger(b, reach);
            fa |= a.Settlements[plan.Settlement - 1].OpenFamine != null; fb |= b.Settlements[plan.Settlement - 1].OpenFamine != null;
        }
        for (int i = ca; i < a.Chronicle.Count; i++) { var e = a.Chronicle[i]; if (e.Type == WorldEventType.Intervention && reach.Contains(e.Settlement)) da += e.Deaths; }
        return (f, da - db, (fa ? 1 : 0) - (fb ? 1 : 0));
    }

    static void Test_FcPure()
    {
        var w = L2World(1501, 40, p => p.Settlements = 20);
        var pol = L2Chiefdom(w);
        var (pa, pb) = L2Pair(w);
        int house = w.Settlements.Where(s => s.Alive).SelectMany(s => s.Houses).Select(h => h.Id).FirstOrDefault();
        var general = w.Characters.FirstOrDefault(c => c.Status == CivSim.Core.Characters.CharacterStatus.Active);
        int t = w.Settlements.First(s => s.Alive && s.Population > 0).Id;
        var (l1, l2) = LeverLinked(w);
        int n = 0, impure = 0, differ = 0;
        foreach (LeverKind k in Enum.GetValues(typeof(LeverKind)))
        {
            var plan = new InterventionPlan
            {
                Kind = k, Settlement = PlayerSystem.Def(k).Target == LeverTarget.Link ? l1 : t, Other = l2, Strength = 0.7, Years = PlayerSystem.Def(k).MaxYears == 0 ? 0 : 2, Radius = Math.Min(1, PlayerSystem.Def(k).MaxRadius),
                Character = general != null ? general.Id : 0, Polity = pol != null ? pol.Id : (pa != null ? pa.Id : 0), OtherPolity = pb != null ? pb.Id : 0, House = house,
                Condition = 1, Sign = -1, Then = new InterventionPlan { Kind = LeverKind.Drought, Settlement = t, Strength = 0.5, Years = 1, Radius = 1 },
            };
            if (k == LeverKind.Provoke && pa != null) plan.Polity = pa.Id;
            ulong h0 = w.StateHash();
            var f1 = PlayerSystem.Preview(w, plan);
            var f2 = PlayerSystem.Preview(w, plan);
            n++;
            if (w.StateHash() != h0) impure++;
            if (f1.Deaths != f2.Deaths || f1.FamineRisk != f2.FamineRisk || f1.Grievance != f2.Grievance || f1.UnrestRisk != f2.UnrestRisk || f1.Chance != f2.Chance || f1.ChanceWithout != f2.ChanceWithout || !f1.Notes.SequenceEqual(f2.Notes)) differ++;
        }
        Check(impure == 0, "no preview moves the state hash (" + impure + " of " + n + ")");
        Check(differ == 0, "every preview gives the same answer twice (" + differ + " of " + n + " differ)");
        // The world goes on exactly as its twin that was never asked.
        var twin = L2World(1501, 40, p => p.Settlements = 20);
        L2Steps(w, 8); L2Steps(twin, 8);
        Check(w.StateHash() == twin.StateHash(), "a world that was asked goes on as one that was not");
    }

    static void Test_FcDrought()
    {
        // 64 worlds (in 16 or 32 luck alone moves the means by a third), a drought of strength 0.8 for 2 years with reach 1 at a different town each.
        int n = 64; double fd = 0, od = 0, ff = 0, of = 0, fdFixed = 0;
        for (int i = 0; i < n; i++)
        {
            ulong seed = 1510 + 1000 * (ulong)(i / 16) + (ulong)(i % 16);
            var probe = LeverWorld(seed, 30, null, 16);
            var towns = probe.Settlements.Where(s => s.Alive && s.Population > 0).ToList();
            var plan = LeverPlan(LeverKind.Drought, towns[i % towns.Count].Id, 0.8, 2, 1);
            probe.Params.ForecastNeighbours = 0;
            fdFixed += PlayerSystem.Preview(probe, plan).Deaths;
            var (f, d, fam) = FcTwin(seed, 30, plan);
            fd += f.Deaths; od += d; ff += f.FamineRisk; of += fam;
        }
        fd /= n; od /= n; ff /= n; of /= n; fdFixed /= n;
        Console.WriteLine("    drought s0.8 x2 r1, " + n + " worlds: deaths forecast " + fd.ToString("F0") + " (M14's fixed neighbours " + fdFixed.ToString("F0") + ") vs " + od.ToString("F0") + " against twins; famine " + ff.ToString("+0.00") + " vs " + of.ToString("+0.00"));
        Check(od > 0 && fd > od / 1.6 && fd < od * 1.6, "forecast deaths within a factor 1.6 of the twins' (" + fd.ToString("F0") + " vs " + od.ToString("F0") + ")");
        Check(Math.Abs(fd - od) < Math.Abs(fdFixed - od), "nearer than with neighbours that never run short (" + fdFixed.ToString("F0") + ")");
        Check(Math.Abs(ff - of) < 0.15, "famine risk within 0.15 of the twins' (" + ff.ToString("+0.00") + " vs " + of.ToString("+0.00") + ")");
    }

    static void Test_FcWeather()
    {
        int n = 16;
        foreach (var (k, str, years, radius) in new[] { (LeverKind.Flood, 0.8, 0, 1), (LeverKind.HarshWinter, 0.6, 2, 1), (LeverKind.Bounty, 0.8, 2, 0) })
        {
            double fd = 0, od = 0, ff = 0, of = 0;
            for (int i = 0; i < n; i++)
            {
                ulong seed = 1530 + (ulong)i;
                var probe = LeverWorld(seed, 30, null, 16);
                var towns = probe.Settlements.Where(s => s.Alive && s.Population > 0).OrderByDescending(s => (s.OpenFamine != null ? 1 : 0) + 3 * Math.Max(0, 1 - s.FoodSatisfaction) + Math.Max(0, 1 - s.FoodStores / Math.Max(1e-9, Simulator.AnnualConsumption(s, probe.Params)))).ToList();
                var plan = LeverPlan(k, towns[k == LeverKind.Bounty ? 0 : i % towns.Count].Id, str, years, radius); // good years where hunger looms, as players use them
                var (f, d, fam) = FcTwin(seed, 30, plan);
                fd += f.Deaths; od += d; ff += f.FamineRisk; of += fam;
            }
            fd /= n; od /= n; ff /= n; of /= n;
            Console.WriteLine("    " + k + ": deaths forecast " + fd.ToString("F0") + " vs " + od.ToString("F0") + " against twins; famine " + ff.ToString("+0.00") + " vs " + of.ToString("+0.00"));
            double tol = k == LeverKind.Bounty ? Math.Max(60, 0.4 * Math.Abs(od) + 20) : 0.4 * Math.Abs(od) + 20; // M18: Bounty as the rest once the twins' toll is large
            Check(Math.Abs(fd - od) <= tol, k + ": forecast deaths near the twins' (" + fd.ToString("F0") + " vs " + od.ToString("F0") + ", within " + tol.ToString("F0") + ")");
            Check(Math.Abs(ff - of) < 0.15, k + ": famine risk within 0.15 (" + ff.ToString("+0.00") + " vs " + of.ToString("+0.00") + ")");
        }
    }

    static void Test_FcSoil()
    {
        // 48 worlds: 16 are too few, their means can differ twofold by luck (rules 3 or 4), 48 agree within a few per cent.
        int n = 48; double fd = 0, od = 0, fd2 = 0;
        for (int i = 0; i < n; i++)
        {
            ulong seed = 1550 + 1000 * (ulong)(i / 16) + (ulong)(i % 16);
            var probe = LeverWorld(seed, 30, null, 16);
            var towns = probe.Settlements.Where(s => s.Alive && s.Population > 0 && s.SoilQuality > 0.7).ToList();
            if (towns.Count == 0) continue;
            var plan = LeverPlan(LeverKind.ExhaustSoil, towns[i % towns.Count].Id, 0.8, 0, 1);
            probe.Params.LeverForecastSoilYears = 2;
            fd2 += PlayerSystem.Preview(probe, plan).Deaths;
            var (f, d, _) = FcTwin(seed, 30, plan);
            fd += f.Deaths; od += d;
            if (i == 0) Check(f.Notes.Any(x => x.Contains("within " + new SimParams().LeverForecastSoilYears + " years")), "the forecast says how far it looks");
        }
        fd /= n; od /= n; fd2 /= n;
        Console.WriteLine("    exhaust soil s0.8 r1: deaths over 5 years forecast " + fd.ToString("F0") + " vs " + od.ToString("F0") + " against twins (a 2-year look: " + fd2.ToString("F0") + ")");
        Check(Levers.ForecastSeasons(new SimParams(), LeverPlan(LeverKind.ExhaustSoil, 1)) == 4 * new SimParams().LeverForecastSoilYears, "the soil levers look LeverForecastSoilYears ahead");
        Check(fd > fd2 * 1.8, "the toll keeps growing past two years (" + fd2.ToString("F0") + " to " + fd.ToString("F0") + ")");
        Check(od > 0 && fd > od / 1.7 && fd < od * 1.7, "forecast deaths within a factor 1.7 of the twins' (" + fd.ToString("F0") + " vs " + od.ToString("F0") + ")");
    }

    static void Test_FcProvoke()
    {
        // Every neighbouring pair in 20 worlds of 50 towns at year 70: the forecast's chance of war within ProvokeMemoryYears without an
        // incident, against the twin; and an incident at strength 0.6 between the first pair of each.
        double fWithout = 0, oWithout = 0, fWith = 0, oWith = 0; int nPairs = 0, nInc = 0;
        for (int i = 0; i < 20; i++)
        {
            ulong seed = 1570 + (ulong)i;
            var a = LeverWorld(seed, 70, null, 50); var b = LeverWorld(seed, 70, null, 50);
            int s0 = a.Season, win = 4 * a.Params.ProvokeMemoryYears;
            var pairs = new List<(int, int, double)>();
            foreach (var x in a.Polities.Where(q => !q.Ended && q.Members.Count > 0))
                foreach (var y in a.Polities.Where(q => !q.Ended && q.Members.Count > 0 && q.Id > x.Id))
                {
                    var plan = new InterventionPlan { Kind = LeverKind.Provoke, Polity = x.Id, OtherPolity = y.Id, Strength = 0.6 };
                    if (!PlayerSystem.Check(a, plan, out _)) continue;
                    pairs.Add((x.Id, y.Id, PlayerSystem.Preview(a, plan).ChanceWithout));
                }
            if (pairs.Count == 0) continue;
            var inc = new InterventionPlan { Kind = LeverKind.Provoke, Polity = pairs[0].Item1, OtherPolity = pairs[0].Item2, Strength = 0.6 };
            var fc = PlayerSystem.Preview(a, inc);
            PlayerSystem.Apply(a, inc);
            L2Steps(a, win); L2Steps(b, win);
            bool War(World w, int x, int y) => w.Chronicle.Any(e => e.Type == WorldEventType.WarDeclared && e.Season >= s0 && e.Season < s0 + win && e.War > 0 && ((w.Wars[e.War - 1].Attacker == x && w.Wars[e.War - 1].Defender == y) || (w.Wars[e.War - 1].Attacker == y && w.Wars[e.War - 1].Defender == x)));
            foreach (var (x, y, f) in pairs) { fWithout += f; oWithout += War(b, x, y) ? 1 : 0; nPairs++; }
            fWith += fc.Chance; oWith += War(a, inc.Polity, inc.OtherPolity) ? 1 : 0; nInc++;
            Check(fc.Chance >= fc.ChanceWithout && fc.ChanceWithout >= 0, "an incident makes war no less likely (" + fc.Chance.ToString("F2") + " vs " + fc.ChanceWithout.ToString("F2") + ")");
        }
        fWithout /= Math.Max(1, nPairs); oWithout /= Math.Max(1, nPairs); fWith /= Math.Max(1, nInc); oWith /= Math.Max(1, nInc);
        Console.WriteLine("    war within 5 years: without an incident " + fWithout.ToString("F3") + " vs " + oWithout.ToString("F3") + " (" + nPairs + " pairs); with one " + fWith.ToString("F3") + " vs " + oWith.ToString("F3") + " (" + nInc + ")");
        Check(nPairs >= 15, "enough neighbouring realms to judge (" + nPairs + ")");
        Check(Math.Abs(fWithout - oWithout) < 0.08, "the chance without an incident within 0.08 of the twins' (" + fWithout.ToString("F3") + " vs " + oWithout.ToString("F3") + ")");
        Check(Math.Abs(fWith - oWith) < 0.25, "and with one within 0.25 (" + fWith.ToString("F3") + " vs " + oWith.ToString("F3") + ", " + nInc + " incidents)");
    }

    static void Test_FcFate()
    {
        // An ill omen where the capital has no one of standing: no coup is forecast.
        var w = L2World(1590, 50, p => p.Settlements = 20);
        var pol = w.Polities.FirstOrDefault(q => !q.Ended && q.Capital > 0 && !w.Settlements[q.Capital - 1].Notables.Any(c => c.Status == CivSim.Core.Characters.CharacterStatus.Active && c.Id != q.Ruler && c.Standing >= w.Params.UniteStanding * 0.5));
        if (pol != null)
        {
            var f = PlayerSystem.Preview(w, new InterventionPlan { Kind = LeverKind.Omen, Polity = pol.Id, Sign = -1, Strength = 1 });
            Check(f.UnrestRisk == 0, "no coup without someone of standing to lead it (" + f.UnrestRisk.ToString("F3") + ")");
        }
        // A realm's record starts at its founding: its wars are counted over its own years, not FateBaseYears (the
        // first world with a young realm that has had a war, so the check has something to count).
        Polity young = null; World yw = null; int wars = 0;
        for (ulong seed = 1600; seed < 1608 && young == null; seed++)
        {
            var x = L2World(seed, 70, p => p.Settlements = 50);
            int Wars(Polity q) => x.Chronicle.Count(e => e.Type == WorldEventType.WarDeclared && e.Season >= q.FoundedSeason && e.War > 0 && (x.Wars[e.War - 1].Attacker == q.Id || x.Wars[e.War - 1].Defender == q.Id));
            var q0 = x.Polities.Where(q => !q.Ended && q.Capital > 0 && (x.Season - q.FoundedSeason) / 4.0 < x.Params.FateBaseYears - 5 && (x.Season - q.FoundedSeason) / 4.0 > x.Params.FateMinRecordYears
                                          && x.Settlements[q.Capital - 1].FoundedSeason < q.FoundedSeason && Wars(q) > 0).OrderBy(q => q.Id).FirstOrDefault();
            if (q0 != null) { young = q0; yw = x; wars = Wars(q0); }
        }
        Check(young != null, "a young realm that has had a war, to try it on");
        if (young != null)
        {
            double age = (yw.Season - young.FoundedSeason) / 4.0, expect = 1 - Math.Exp(-wars / age * 5), old = 1 - Math.Exp(-wars / (double)yw.Params.FateBaseYears * 5);
            var f = PlayerSystem.Preview(yw, new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = young.Capital, Condition = (int)FateCondition.War, Years = 5 });
            Console.WriteLine("    a realm " + age.ToString("F0") + " years old with " + wars + " wars: a war within 5 years " + f.Chance.ToString("F3") + " (over " + yw.Params.FateBaseYears + " years it was " + old.ToString("F3") + ")");
            Check(Math.Abs(f.Chance - expect) < 1e-9, "a young realm's wars are counted over its own years (" + f.Chance.ToString("F3") + " vs " + expect.ToString("F3") + ")");
        }
        // Base rates for growth and raids: every town in 12 worlds at year 60, 5 years on, against what came.
        var sums = new Dictionary<int, (double f, double o, int n)>();
        for (int i = 0; i < 12; i++)
        {
            var a = LeverWorld(1591 + (ulong)i, 60, null, 24);
            int s0 = a.Season;
            var asked = new List<(int c, int s, long pop, double f)>();
            foreach (var s in a.Settlements.Where(x => x.Alive && x.Population > 0))
                foreach (int c in new[] { (int)FateCondition.Growth, (int)FateCondition.Raid })
                    asked.Add((c, s.Id, s.Population, PlayerSystem.Preview(a, new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = s.Id, Condition = c, Years = 5 }).Chance));
            var peak = new Dictionary<int, long>();
            for (int k = 0; k < 20; k++) { Simulator.Step(a); foreach (var s in a.Settlements) peak[s.Id] = Math.Max(peak.TryGetValue(s.Id, out var v) ? v : 0, s.Alive ? s.Population : 0); }
            foreach (var q in asked)
            {
                bool seen = q.c == (int)FateCondition.Growth ? peak[q.s] >= q.pop * (1 + a.Params.ConditionGrowth) : a.Chronicle.Any(e => e.Season >= s0 && e.Type == WorldEventType.Raid && e.Settlement == q.s);
                var cur = sums.TryGetValue(q.c, out var x) ? x : (0, 0, 0);
                sums[q.c] = (cur.f + q.f, cur.o + (seen ? 1 : 0), cur.n + 1);
            }
        }
        foreach (var kv in sums.OrderBy(x => x.Key))
        {
            double f = kv.Value.f / kv.Value.n, o = kv.Value.o / kv.Value.n;
            Console.WriteLine("    " + (FateCondition)kv.Key + " within 5 years: forecast " + f.ToString("F3") + " vs " + o.ToString("F3") + " (" + kv.Value.n + " towns)");
            Check(Math.Abs(f - o) < Math.Max(0.04, 0.4 * o), (FateCondition)kv.Key + ": the base rate near what came (" + f.ToString("F3") + " vs " + o.ToString("F3") + ")");
        }
    }
}
