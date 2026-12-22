using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CivSim.Core.Characters;
using CivSim.Core.Definitions;
using CivSim.Core.Simulation;

/// <summary>
/// civsim analyze: is the world plausible (demography, event rates and tolls), structured (do events have causes),
/// and varied (do settlements and worlds develop different histories)? Runs many worlds and prints one report.
/// </summary>
public static class Analyze
{
    public static int Run(int seeds, int firstSeed, int years, int settlements)
    {
        var worlds = new WorldResult[seeds];
        Parallel.For(0, seeds, i => worlds[i] = One((ulong)(firstSeed + i), years, settlements));
        var all = worlds.SelectMany(r => r.Settlements).ToList();
        var events = worlds.SelectMany(r => r.Events).ToList();
        double settlementYears = all.Sum(x => x.Years);
        var orig = all.Where(x => !x.Founded).ToList(); // the starting settlements, for per-settlement histories
        var p = new SimParams();

        Console.WriteLine($"{seeds} worlds x {settlements} settlements x {years} years (seeds {firstSeed}..{firstSeed + seeds - 1}) = {all.Count} settlement histories ({all.Count - orig.Count} founded during the runs), {settlementYears:N0} settlement-years");

        Section("A. Demography (per 1,000 people per year)");
        double py = worlds.Sum(r => r.PersonYears);
        Console.WriteLine($"  crude birth rate {worlds.Sum(r => r.Births) / py * 1000:F1}, crude death rate {worlds.Sum(r => r.Deaths) / py * 1000:F1}"
            + $" (baseline {worlds.Sum(r => r.BaseDeaths) / py * 1000:F1}, famine {worlds.Sum(r => r.FamineDeaths) / py * 1000:F1},"
            + $" plague {worlds.Sum(r => r.PlagueDeaths) / py * 1000:F1}, raids {worlds.Sum(r => r.RaidDeaths) / py * 1000:F1})");
        var (e0, s10, s20, s60) = LifeTable(p);
        Console.WriteLine($"  baseline life table: life expectancy at birth {e0:F1} years; reach 10: {s10:0%}, 20: {s20:0%}, 60: {s60:0%}");
        var shares = new double[p.AgeBandCount];
        foreach (var r in worlds) for (int b = 0; b < shares.Length; b++) shares[b] += r.AgeShares[b] / worlds.Length;
        Console.WriteLine($"  age shares by decade: {string.Join(" ", shares.Select(x => x.ToString("F2")))}");

        Section("B. Event rates (per settlement per century) and tolls (deaths as % of the settlement)");
        foreach (var t in new[] { WorldEventType.Famine, WorldEventType.Plague, WorldEventType.Raid, WorldEventType.Riot })
        {
            var ev = events.Where(e => e.Type == t).ToList();
            string toll = "";
            if (t != WorldEventType.Riot && ev.Count > 0)
            {
                var pct = ev.Select(e => e.DeathPct).OrderBy(x => x).ToArray();
                toll = $"   toll median {Q(pct, .5):F1}%, p90 {Q(pct, .9):F1}%, p99 {Q(pct, .99):F1}%, max {pct[pct.Length - 1]:F1}%";
            }
            Console.WriteLine($"  {t,-8}{ev.Count / settlementYears * 100,6:F2}{toll}");
        }
        var pand = worlds.SelectMany(r => r.Pandemics).ToList();
        if (pand.Count > 0)
        {
            Console.WriteLine($"  pandemics: {pand.Count} in {seeds * years} world-years (one per {seeds * (double)years / pand.Count:F0} years per world);"
                + $" reach median {Q(pand.Select(x => x.ReachPct).OrderBy(x => x).ToArray(), .5):F0}% of settlements,"
                + $" world deaths median {Q(pand.Select(x => x.WorldDeathPct).OrderBy(x => x).ToArray(), .5):F1}%, max {pand.Max(x => x.WorldDeathPct):F1}%");
        }
        else Console.WriteLine("  pandemics: none");

        Section("C. Structure: do events have causes?");
        var cy = worlds.SelectMany(r => r.ClimateYears).ToList();
        foreach (var (lo, hi, name) in new[] { (-9.0, -1.5, "very bad"), (-1.5, -0.5, "bad"), (-0.5, 0.5, "normal"), (0.5, 1.5, "good"), (1.5, 9.0, "very good") })
        {
            var g = cy.Where(c => c.Climate >= lo && c.Climate < hi).ToList();
            if (g.Count > 0) Console.WriteLine($"  {name,-9} harvests (climate z {lo,4:F1}..{hi,4:F1}): famine within 12 months in {g.Average(c => c.Famine ? 1.0 : 0):0.0%}");
        }
        var riots = events.Where(e => e.Type == WorldEventType.Riot).ToList();
        if (riots.Count > 0)
            Console.WriteLine($"  riots citing a cause: {riots.Count(r => r.Causes.Count > 0) / (double)riots.Count:0%};"
                + $" cite famine {riots.Count(r => r.Causes.Contains(WorldEventType.Famine)) / (double)riots.Count:0%},"
                + $" raid {riots.Count(r => r.Causes.Contains(WorldEventType.Raid)) / (double)riots.Count:0%},"
                + $" plague {riots.Count(r => r.Causes.Contains(WorldEventType.Plague)) / (double)riots.Count:0%}");

        Section("D. Variety between settlements");
        Console.WriteLine("  (starting settlements only)");
        var fam = orig.Select(s => (double)s.Famines).ToArray();
        Console.WriteLine($"  famines per settlement over {years}y: mean {fam.Average():F2}, dispersion {Var(fam) / Math.Max(1e-9, fam.Average()):F2} (1 = pure luck, >1 = places differ);"
            + $" none {fam.Count(x => x == 0) / (double)fam.Length:0%}, 10+ {fam.Count(x => x >= 10) / (double)fam.Length:0%}");
        var byVol = orig.OrderBy(s => s.Volatility).ToList();
        for (int t = 0; t < 3; t++)
        {
            var g = byVol.Skip(t * byVol.Count / 3).Take(byVol.Count / 3).ToList();
            Console.WriteLine($"  climate volatility {g.First().Volatility:F2}-{g.Last().Volatility:F2}: famines {g.Average(s => s.Famines) / years * 100:F2}, riots {g.Average(s => s.Riots) / years * 100:F2} per century");
        }
        var rp = orig.Select(s => (double)s.Riots).ToArray();
        Console.WriteLine($"  riots per settlement over {years}y: none {rp.Count(x => x == 0) / (double)rp.Length:0%}, 1-2 {rp.Count(x => x >= 1 && x <= 2) / (double)rp.Length:0%}, 3+ {rp.Count(x => x >= 3) / (double)rp.Length:0%}, max {rp.Max()}");
        var gaps = orig.SelectMany(s => s.FamineGaps).OrderBy(x => x).ToArray();
        if (gaps.Length > 0) Console.WriteLine($"  years between a settlement's famines: p10 {Q(gaps, .1):F0}, median {Q(gaps, .5):F0}, p90 {Q(gaps, .9):F0}");

        Section("E. Variety between worlds (shared shocks)");
        var wr = worlds.Select(r => r.EndPop / r.StartPop).OrderBy(x => x).ToArray();
        Console.WriteLine($"  world population year {years} / year 0: p10 {Q(wr, .1):F2}, median {Q(wr, .5):F2}, p90 {Q(wr, .9):F2}, min {wr.First():F2}, max {wr.Last():F2}");
        var lows = worlds.Select(r => r.LowestPop / r.StartPop).OrderBy(x => x).ToArray();
        Console.WriteLine($"  each world's lowest point vs year 0: p10 {Q(lows, .1):F2}, median {Q(lows, .5):F2}, p90 {Q(lows, .9):F2}");
        var worst = worlds.Select(r => 100.0 * r.WorstFamineYear).OrderBy(x => x).ToArray();
        Console.WriteLine($"  worst single year per world (% of settlements starting a famine): median {Q(worst, .5):F0}%, max {worst.Last():F0}%");
        Console.WriteLine($"  famines in a 'bad year' (>= 10% of settlements starting one): {worlds.Sum(r => r.FaminesInBadYears) / (double)Math.Max(1, worlds.Sum(r => r.FaminesTotal)):0%}");

        Section("F. Shocks and recovery");
        var rec = worlds.SelectMany(r => r.Recoveries).ToList();
        var rt = rec.Where(x => x >= 0).Select(x => (double)x).OrderBy(x => x).ToArray();
        Console.WriteLine($"  events killing >= 5% of a settlement: {rec.Count}; back to the pre-event population after median {Q(rt, .5):F0} years (p90 {Q(rt, .9):F0}); not within the run {rec.Count(x => x < 0) / (double)Math.Max(1, rec.Count):0%}");
        var endRatio = orig.Select(s => s.EndPop / s.StartPop).OrderBy(x => x).ToArray();
        Console.WriteLine($"  settlement population year {years} / year 0: p10 {Q(endRatio, .1):F2}, median {Q(endRatio, .5):F2}, p90 {Q(endRatio, .9):F2}, min {endRatio.First():F2}, max {endRatio.Last():F2}");

        Section("G. Leaders (DESIGN 4.10: not every notable should be extreme)");
        var L = worlds.SelectMany(r => r.Leaders).ToList();
        if (L.Count > 0)
        {
            var agg = L.Select(l => l.Aggression).OrderBy(x => x).ToArray();
            var amb = L.Select(l => l.Ambition).OrderBy(x => x).ToArray();
            Console.WriteLine($"  {L.Count} leaders. Aggression z p10/p50/p90 {Q(agg, .1):F1} / {Q(agg, .5):F1} / {Q(agg, .9):F1}; ambition z {Q(amb, .1):F1} / {Q(amb, .5):F1} / {Q(amb, .9):F1}");
            Console.WriteLine($"  Defiant {L.Count(l => l.Defiant) / (double)L.Count:0%}, Kind {L.Count(l => l.Kind) / (double)L.Count:0%}, Craven {L.Count(l => l.Craven) / (double)L.Count:0%};"
                + $" less aggressive than their cohort {L.Count(l => l.Aggression < 0) / (double)L.Count:0%}; with a formative backstory {L.Count(l => l.Backstory) / (double)L.Count:0%}");

            Section("H. Leader lifecycle (M3)");
            var riotsAll = events.Where(e => e.Type == WorldEventType.Riot).ToList();
            int ledByExisting = L.Sum(l => l.RiotsLed - 1);
            Console.WriteLine($"  riots led by an established leader: {ledByExisting / (double)Math.Max(1, riotsAll.Count):0%}; riots per leader: mean {L.Average(l => l.RiotsLed):F2}, max {L.Max(l => l.RiotsLed)};"
                + $" leading 3+ riots {L.Count(l => l.RiotsLed >= 3) / (double)L.Count:0%}");
            var ended = L.Where(l => !(l.Status == CharacterStatus.Active || l.Status == CharacterStatus.Imprisoned)).ToList();
            Console.WriteLine($"  fates of {L.Count}: died {L.Count(l => l.Status == CharacterStatus.Dead && !l.Executed) / (double)L.Count:0%}, executed {L.Count(l => l.Executed) / (double)L.Count:0%},"
                + $" faded back {L.Count(l => l.Status == CharacterStatus.Returned) / (double)L.Count:0%}, still active or in prison at the end {L.Count(l => l.Status == CharacterStatus.Active || l.Status == CharacterStatus.Imprisoned) / (double)L.Count:0%}; ever imprisoned {L.Count(l => l.Imprisoned) / (double)L.Count:0%}");
            var ten = ended.Select(l => l.TenureYears).OrderBy(x => x).ToArray();
            if (ten.Length > 0) Console.WriteLine($"  years as a notable (ended ones): p10 {Q(ten, .1):F0}, median {Q(ten, .5):F0}, p90 {Q(ten, .9):F0}; age at the end median {Q(ended.Select(l => (double)l.AgeAtEnd).OrderBy(x => x).ToArray(), .5):F0}");
            var supp = events.Count(e => e.Type == WorldEventType.Suppression);
            Console.WriteLine($"  riots ending in suppression: {supp / (double)Math.Max(1, riotsAll.Count):0%}; living notables at the end per world: {worlds.Average(r => r.LivingAtEnd):F1}");
            var houses = L.Where(l => l.HouseId >= 0).GroupBy(l => (l.Settlement, l.HouseId)).Select(gr => gr.Count()).ToList();
            Console.WriteLine($"  heirs {L.Count(l => l.Heir) / (double)L.Count:0%} of leaders; houses with 2+ members per world {worlds.Average(r => r.Dynasties):F1}, largest house {(houses.Count > 0 ? houses.Max() : 0)} members");
            var heirs = L.Where(l => l.Heir).ToList();
            if (heirs.Count > 0) Console.WriteLine($"  heirs' aggression z median {Q(heirs.Select(l => l.Aggression).OrderBy(x => x).ToArray(), .5):F1} vs non-heirs {Q(L.Where(l => !l.Heir).Select(l => l.Aggression).OrderBy(x => x).ToArray(), .5):F1}");
        }
        Section("I. Cohort groups (M4)");
        var G = worlds.SelectMany(r => r.Groups).ToList();
        var F = G.Where(g => g.Kind == GroupKind.Faction).ToList();
        Console.WriteLine($"  movements founded: {F.Count(f => f.ParentGroup < 0) / settlementYears * 100:F2} per settlement per century; {F.Count / (double)Math.Max(1, L.Count):0%} of leaders founded or took one up"
            + $" (takeovers {worlds.Sum(r => r.Takeovers)})");
        if (F.Count > 0)
        {
            var peak = F.Select(f => (double)f.PeakSize).OrderBy(x => x).ToArray();
            var life = F.Where(f => f.Dissolved).Select(f => (f.DissolvedSeason - f.FormedSeason) / 4.0).OrderBy(x => x).ToArray();
            Console.WriteLine($"  movement peak size: median {Q(peak, .5):N0}, p90 {Q(peak, .9):N0}; lifetime (dissolved ones) median {Q(life, .5):F0} years, p90 {Q(life, .9):F0}");
            Console.WriteLine($"  while a movement exists, it holds {worlds.Sum(r => r.FactionShareSum) / Math.Max(1, worlds.Sum(r => r.FactionShareSamples)):0.0%} of adults on average");
            Console.WriteLine($"  riots led by a movement's leader: {worlds.Sum(r => r.FactionRiots) / (double)Math.Max(1, worlds.Sum(r => r.Riots)):0%}");
        }
        Console.WriteLine($"  statistical splits: {G.Count(g => g.Kind == GroupKind.Split)} ({G.Count(g => g.Kind == GroupKind.Split && g.Dissolved)} merged back)");
        Console.WriteLine($"  cohorts per settlement: mean {worlds.Sum(r => r.CohortsSum) / Math.Max(1, worlds.Sum(r => r.CohortsSamples)):F1}, max {worlds.Max(r => r.CohortsMax)}");

        Section("J. Economy and links (M5)");
        var E = all.Where(x => !x.Abandoned && x.EndPop > 0).ToList();
        var art = E.Select(x => x.ArtisanShare).OrderBy(x => x).ToArray();
        var sol = E.Select(x => x.SoldierShare).OrderBy(x => x).ToArray();
        Console.WriteLine($"  jobs at the end (share of labor): artisans median {Q(art, .5):0.0%} (p10 {Q(art, .1):0.0%}, p90 {Q(art, .9):0.0%}), soldiers median {Q(sol, .5):0.0%} (p90 {Q(sol, .9):0.0%})");
        Console.WriteLine($"  specialization: artisan share vs log materials, correlation {Corr(E.Select(x => Math.Log(x.Materials)), E.Select(x => x.ArtisanShare)):F2};"
            + $" vs log fertility {Corr(E.Select(x => Math.Log(x.Fertility)), E.Select(x => x.ArtisanShare)):F2}");
        var gpc = E.Select(x => x.GoodsPerCapita).OrderBy(x => x).ToArray();
        Console.WriteLine($"  goods per person: p10 {Q(gpc, .1):F2}, median {Q(gpc, .5):F2}, p90 {Q(gpc, .9):F2}");
        Console.WriteLine($"  trade: food moved between settlements {worlds.Sum(r => r.FoodTraded) / Math.Max(1, worlds.Sum(r => r.Harvest)):0.0%} of the harvest;"
            + $" trade per person vs links, correlation {Corr(E.Select(x => (double)x.Links), E.Select(x => x.TradePerCapitaYear)):F2}");
        var hub = E.OrderByDescending(x => x.TradePerCapitaYear).Take(Math.Max(1, E.Count / 10)).ToList();
        Console.WriteLine($"  top 10% traders: {hub.Average(x => x.Links):F1} links vs {E.Average(x => x.Links):F1} on average; goods per person {hub.Average(x => x.GoodsPerCapita):F2} vs {E.Average(x => x.GoodsPerCapita):F2}");
        Console.WriteLine($"  migration: {worlds.Sum(r => r.Migrants) / py * 1000:F1} migrants per 1,000 people per year; {worlds.Sum(r => r.MigrationEvents) / settlementYears * 100:F2} chronicled moves per settlement per century");
        Console.WriteLine($"  settlements per world: start {worlds.Average(r => r.StartSettlements):F0}, end {worlds.Average(r => r.EndSettlements):F1};"
            + $" founded {worlds.Average(r => r.Foundings):F1}, abandoned {worlds.Average(r => r.Abandonments):F1} per world");
        var founded = all.Where(x => x.Founded && !x.Abandoned).Select(x => x.EndPop).OrderBy(x => x).ToArray();
        if (founded.Length > 0) Console.WriteLine($"  founded settlements at the end: median {Q(founded, .5):N0} people (p10 {Q(founded, .1):N0}, p90 {Q(founded, .9):N0})");
        Console.WriteLine($"  movement branches in neighbours: {worlds.Sum(r => r.Branches)}; riots citing a neighbour's riot: {riots.Count(x => x.NeighbourRiot) / (double)Math.Max(1, riots.Count):0%}");
        return 0;
    }

    static void Section(string name) { Console.WriteLine(); Console.WriteLine("-- " + name + " --"); }

    static (double e0, double s10, double s20, double s60) LifeTable(SimParams p)
    {
        double surv = 1, e0 = 0, s10 = 0, s20 = 0, s60 = 0; int age = 0;
        for (int b = 0; b < p.AgeBandCount; b++)
        {
            int span = b == p.AgeBandCount - 1 ? 40 : 10;
            for (int y = 0; y < span; y++)
            {
                if (age == 10) s10 = surv; if (age == 20) s20 = surv; if (age == 60) s60 = surv;
                double q = p.MortalityAnnual[b];
                e0 += surv * (1 - q / 2);
                surv *= 1 - q; age++;
            }
        }
        return (e0, s10, s20, s60);
    }

    static double Q(double[] s, double q)
    {
        if (s.Length == 0) return double.NaN;
        double pos = q * (s.Length - 1); int lo = (int)pos, hi = Math.Min(s.Length - 1, lo + 1);
        return s[lo] + (s[hi] - s[lo]) * (pos - lo);
    }

    static double Var(double[] x) { double m = x.Average(); return x.Sum(v => (v - m) * (v - m)) / x.Length; }

    // ---------- one world ----------

    sealed class WorldResult
    {
        public double PersonYears, Births, Deaths, BaseDeaths, FamineDeaths, PlagueDeaths, RaidDeaths, StartPop, EndPop, LowestPop;
        public double[] AgeShares;
        public double WorstFamineYear;
        public int FaminesInBadYears, FaminesTotal, LivingAtEnd, Dynasties, CohortsMax, CohortsSamples, FactionShareSamples;
        public double CohortsSum, FactionShareSum;
        public readonly List<CohortGroup> Groups = new List<CohortGroup>();
        public int Takeovers, FactionRiots, Riots, Foundings, Abandonments, Branches, MigrationEvents, StartSettlements, EndSettlements;
        public double Harvest, FoodTraded, Migrants;
        public readonly List<EventResult> Events = new List<EventResult>();
        public readonly List<ClimateYear> ClimateYears = new List<ClimateYear>();
        public readonly List<SettlementResult> Settlements = new List<SettlementResult>();
        public readonly List<int> Recoveries = new List<int>();
        public readonly List<LeaderResult> Leaders = new List<LeaderResult>();
        public readonly List<PandemicResult> Pandemics = new List<PandemicResult>();
    }
    sealed class EventResult { public WorldEventType Type; public double DeathPct; public bool NeighbourRiot; public HashSet<WorldEventType> Causes = new HashSet<WorldEventType>(); }
    sealed class SettlementResult
    {
        public double Volatility, StartPop, EndPop; public int Famines, Riots, Years; public bool Founded, Abandoned; public List<double> FamineGaps = new List<double>();
        // Economy at the end (M5), for settlements still standing.
        public double ArtisanShare, SoldierShare, Materials, Fertility, GoodsPerCapita, TradePerCapitaYear, MigrantsInPerYear, MigrantsOutPerYear; public int Links;
    }
    struct ClimateYear { public double Climate; public bool Famine; }
    sealed class LeaderResult
    {
        public double Aggression, Ambition, TenureYears, PeakStanding; public bool Defiant, Kind, Craven, Backstory, Heir, Executed, Imprisoned;
        public CharacterStatus Status; public int RiotsLed, HouseId, Settlement, AgeAtEnd;
    }
    sealed class PandemicResult { public double ReachPct, WorldDeathPct; }

    static WorldResult One(ulong seed, int years, int settlementCount)
    {
        var p0 = new SimParams { Settlements = settlementCount };
        var w = World.Create(DataCommands.Defs(p0), p0, seed);
        var p = w.Params;
        var r = new WorldResult { StartPop = w.Population, LowestPop = w.Population };
        var st = new Dictionary<int, SettlementResult>();
        var popAt = new Dictionary<ulong, long>();            // event id -> settlement population when it happened
        var aliveAt = new Dictionary<ulong, int>();           // event id -> settlements standing then
        var popHistory = new Dictionary<int, List<long>>();
        var famineSeasons = new Dictionary<int, HashSet<int>>();
        r.StartSettlements = w.Settlements.Count;
        void Track(Settlement s, int year)
        {
            if (st.ContainsKey(s.Id)) return;
            st[s.Id] = new SettlementResult { Volatility = s.ClimateVolatility, StartPop = s.Population, Founded = year > 0 || s.FoundedSeason >= 0 };
            popHistory[s.Id] = new List<long>(new long[year]);
            famineSeasons[s.Id] = new HashSet<int>();
        }
        foreach (var s in w.Settlements) Track(s, 0);
        var famineYearCount = new double[years];
        var lastFamine = new Dictionary<int, int>();
        var climate = new List<(int id, int year, double z)>();
        int seen = w.Chronicle.Count;
        var qBase = new double[p.AgeBandCount]; // baseline seasonal mortality by band (same expression as before, computed once)
        for (int b = 0; b < qBase.Length; b++) qBase[b] = 1 - Math.Pow(1 - p.MortalityAnnual[b], 0.25);

        for (int y = 0; y < years; y++)
        {
            foreach (var s in w.Settlements) { Track(s, y); popHistory[s.Id].Add(s.Population); if (s.Alive) st[s.Id].Years++; }
            int standing = w.Settlements.Count(s => s.Alive);
            foreach (var s in w.Settlements) r.FoodTraded += s.FoodTradedYear / 2; // last year's trade (each flow is counted by both sides)
            for (int q = 0; q < 4; q++)
            {
                double baseDeaths = 0;
                var popNow = new Dictionary<int, long>();
                long worldBefore = 0;
                foreach (var s in w.Settlements)
                {
                    long pn = s.Population;
                    popNow[s.Id] = pn; worldBefore += pn;
                    for (int b = 0; b < s.BandCount; b++) baseDeaths += s.CountInBand(b) * qBase[b];
                }
                Simulator.Step(w);
                long worldAfter = w.Population;
                foreach (var s in w.Settlements) Track(s, y);
                if (q == 0) foreach (var s in w.Settlements) if (s.Alive) climate.Add((s.Id, y, s.Climate));
                if (World.SeasonOfYear(w.Season - 1) == p.HarvestSeason) foreach (var s in w.Settlements) if (s.Alive) r.Harvest += s.LastHarvest;
                r.PersonYears += worldAfter / 4.0;
                r.BaseDeaths += baseDeaths;
                r.LowestPop = Math.Min(r.LowestPop, worldAfter);
                if (q == 0)
                    foreach (var s in w.Settlements)
                    {
                        int nc = 0; foreach (var list in s.Bands) nc += list.Count;
                        r.CohortsMax = Math.Max(r.CohortsMax, nc); r.CohortsSum += nc; r.CohortsSamples++;
                        long adults = 0, inFaction = 0;
                        for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
                            foreach (var c in s.Bands[b]) { adults += c.Count; if (Simulator.IsFaction(w, c)) inFaction += c.Count; }
                        if (inFaction > 0) { r.FactionShareSum += (double)inFaction / Math.Max(1, adults); r.FactionShareSamples++; }
                    }
                for (; seen < w.Chronicle.Count; seen++)
                {
                    var e = w.Chronicle[seen];
                    popAt[e.Id] = e.Settlement > 0 && popNow.TryGetValue(e.Settlement, out var pn) ? pn : (e.Settlement > 0 ? w.Settlements[e.Settlement - 1].Population : worldBefore);
                    aliveAt[e.Id] = standing;
                    if (e.Type == WorldEventType.Famine)
                    {
                        st[e.Settlement].Famines++; famineSeasons[e.Settlement].Add(e.Season); famineYearCount[y] += 1.0 / standing;
                        if (lastFamine.TryGetValue(e.Settlement, out var ly)) st[e.Settlement].FamineGaps.Add(y - ly);
                        lastFamine[e.Settlement] = y;
                    }
                    if (e.Type == WorldEventType.Riot) st[e.Settlement].Riots++;
                }
            }
        }

        var byId = w.Chronicle.ToDictionary(e => e.Id);
        // Plague hits per pandemic (count, deaths) and suppression outcomes per character, in one pass each.
        var pandemicHits = new Dictionary<ulong, (int n, long deaths)>();
        var executedIds = new HashSet<int>();
        var imprisonedIds = new HashSet<int>();
        foreach (var x in w.Chronicle)
        {
            if (x.Type == WorldEventType.Plague)
                for (int ci = 0; ci < x.Causes.Count; ci++)
                {
                    ulong c = x.Causes[ci];
                    if (x.Causes.IndexOf(c) != ci) continue; // count each cited event once (as Contains did)
                    pandemicHits.TryGetValue(c, out var h0);
                    pandemicHits[c] = (h0.n + 1, h0.deaths + x.Deaths);
                }
            else if (x.Type == WorldEventType.Suppression)
                (x.Detail == "executed" ? executedIds : imprisonedIds).Add(x.CharacterId);
        }
        foreach (var e in w.Chronicle)
        {
            if (e.Season < 0 || e.Type == WorldEventType.Promotion) continue;
            if (e.Type == WorldEventType.Pandemic)
            {
                pandemicHits.TryGetValue(e.Id, out var hits);
                r.Pandemics.Add(new PandemicResult
                {
                    ReachPct = 100.0 * hits.n / aliveAt[e.Id],
                    WorldDeathPct = 100.0 * hits.deaths / Math.Max(1, popAt[e.Id]),
                });
                continue;
            }
            var er = new EventResult { Type = e.Type, DeathPct = 100.0 * e.Deaths / Math.Max(1, popAt[e.Id]) };
            foreach (var c in e.Causes)
                if (byId.TryGetValue(c, out var ce)) { er.Causes.Add(ce.Type); if (ce.Type == WorldEventType.Riot && ce.Settlement != e.Settlement) er.NeighbourRiot = true; }
            r.Events.Add(er);
            if (e.Type == WorldEventType.Famine) r.FamineDeaths += e.Deaths;
            else if (e.Type == WorldEventType.Plague) r.PlagueDeaths += e.Deaths;
            else if (e.Type == WorldEventType.Raid) r.RaidDeaths += e.Deaths;

            if (e.Type != WorldEventType.Riot && e.DeathsPct(popAt[e.Id]) >= 5)
            {
                var h = popHistory[e.Settlement]; int y0 = e.Season / 4, back = -1;
                for (int y = y0 + 1; y < h.Count; y++) if (h[y] >= popAt[e.Id]) { back = y - y0; break; }
                r.Recoveries.Add(back);
            }
        }
        r.Deaths = r.BaseDeaths + r.FamineDeaths + r.PlagueDeaths + r.RaidDeaths;
        r.EndPop = w.Population;
        // Promoted people leave the cohorts; returned ones come back; notables who die are not in r.Deaths.
        r.Births = r.EndPop - r.StartPop + r.Deaths + w.Characters.Count - w.Characters.Count(c => c.Status == CharacterStatus.Returned);
        foreach (var s in w.Settlements)
        {
            var x = st[s.Id];
            x.EndPop = s.Population; x.Abandoned = !s.Alive;
            if (!s.Alive || s.Population <= 0) continue;
            double work = 0; foreach (var o in Economy.Occupations) work += Economy.Labor(w, s, o);
            x.ArtisanShare = Economy.Labor(w, s, Economy.Artisan) / Math.Max(1e-9, work);
            x.SoldierShare = Economy.Labor(w, s, Economy.Soldier) / Math.Max(1e-9, work);
            x.Materials = s.Materials; x.Fertility = w.Sites[s.SiteId - 1].Fertility; x.GoodsPerCapita = Economy.GoodsPerCapita(s);
            x.TradePerCapitaYear = s.TradeVolume / Math.Max(1, x.Years) / s.Population;
            x.MigrantsInPerYear = s.MigrantsIn / (double)Math.Max(1, x.Years); x.MigrantsOutPerYear = s.MigrantsOut / (double)Math.Max(1, x.Years);
            x.Links = w.Sites[s.SiteId - 1].Links.Count;
        }
        r.Settlements.AddRange(st.Values);
        r.EndSettlements = w.Settlements.Count(s => s.Alive);
        foreach (var e in w.Chronicle)
        {
            if (e.Season < 0) continue;
            if (e.Type == WorldEventType.Founding) r.Foundings++;
            else if (e.Type == WorldEventType.Abandonment) r.Abandonments++;
            else if (e.Type == WorldEventType.Migration) r.MigrationEvents++;
            else if (e.Type == WorldEventType.Faction && e.Detail != null && e.Detail.StartsWith("branch")) r.Branches++;
        }
        r.Migrants = w.Settlements.Sum(s => (double)s.MigrantsIn);

        foreach (var c in climate)
            r.ClimateYears.Add(new ClimateYear { Climate = c.z, Famine = Enumerable.Range(c.year * 4 + p.HarvestSeason, 4).Any(x => famineSeasons[c.id].Contains(x)) });
        r.WorstFamineYear = famineYearCount.Max();
        r.FaminesInBadYears = (int)Math.Round(Enumerable.Range(0, years).Where(i => famineYearCount[i] >= 0.1).Sum(i => famineYearCount[i] * r.StartSettlements));
        r.FaminesTotal = (int)Math.Round(famineYearCount.Sum() * r.StartSettlements);

        foreach (var ch in w.Characters)
        {
            if (ch.Role != CivSim.Core.Characters.CharacterRole.Rebel) continue; // leaders section: riot leaders only
            var eff = ch.EffectiveAxes(w.Defs);
            var c = w.Settlements[ch.CohortOrigin.Settlement - 1].Main(ch.CohortOrigin.AgeBand);
            r.Leaders.Add(new LeaderResult
            {
                Aggression = c.AxisZ(DefaultDefs.Aggression, eff[DefaultDefs.Aggression]),
                Ambition = c.AxisZ(DefaultDefs.Ambition, eff[DefaultDefs.Ambition]),
                Defiant = ch.Traits.Contains(DefaultDefs.Defiant), Kind = ch.Traits.Contains(DefaultDefs.Kind),
                Craven = ch.Traits.Contains(DefaultDefs.Craven), Backstory = ch.Backstory.Count > 0,
                Status = ch.Status, RiotsLed = ch.RiotsLed, Heir = ch.HeirOf >= 0, HouseId = ch.HouseId, Settlement = ch.Settlement,
                Executed = executedIds.Contains(ch.Id),
                Imprisoned = imprisonedIds.Contains(ch.Id),
                TenureYears = ((ch.Alive ? w.Season : ch.EndSeason) - ch.RoseSeason) / 4.0, AgeAtEnd = ch.AgeYears, PeakStanding = ch.PeakStanding,
            });
        }
        r.LivingAtEnd = w.LivingNotables;
        r.Groups.AddRange(w.Groups.Values);
        r.Takeovers = w.Characters.Count(c => c.Biography.Any(l => l.Contains("took up the movement")));
        foreach (var e in w.Chronicle)
            if (e.Type == WorldEventType.Riot && e.Season >= 0)
            {
                r.Riots++;
                if (e.CharacterId >= 0 && w.CharacterById(e.CharacterId).FactionGroup >= 0)
                {
                    var g = w.Groups[w.CharacterById(e.CharacterId).FactionGroup];
                    if (g.FormedSeason <= e.Season) r.FactionRiots++;
                }
            }
        r.Dynasties = w.Characters.Where(c => c.HouseId >= 0).GroupBy(c => (c.Settlement, c.HouseId)).Count(gr => gr.Count() >= 2);
        r.AgeShares = new double[p.AgeBandCount];
        long tot = w.Population;
        foreach (var s in w.Settlements) for (int b = 0; b < r.AgeShares.Length; b++) r.AgeShares[b] += (double)s.CountInBand(b) / tot;
        return r;
    }

    static double Corr(IEnumerable<double> xs, IEnumerable<double> ys)
    {
        var x = xs.ToArray(); var y = ys.ToArray();
        if (x.Length < 3) return 0;
        double mx = x.Average(), my = y.Average(), sxy = 0, sxx = 0, syy = 0;
        for (int i = 0; i < x.Length; i++) { sxy += (x[i] - mx) * (y[i] - my); sxx += (x[i] - mx) * (x[i] - mx); syy += (y[i] - my) * (y[i] - my); }
        return sxx > 0 && syy > 0 ? sxy / Math.Sqrt(sxx * syy) : 0;
    }

    static double DeathsPct(this WorldEvent e, long pop) { return 100.0 * e.Deaths / Math.Max(1, pop); }
}
