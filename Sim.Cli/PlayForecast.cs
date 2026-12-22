using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CivSim.Core.Characters;
using CivSim.Core.Definitions;
using CivSim.Core.Player;
using CivSim.Core.Rng;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

/// <summary>
/// `civsim play --forecast N` (M15): forecast accuracy, lever by lever, against twins. For each of N seeds and each
/// start year (--starts, default 60,80), a world is warmed up to that spring and a baseline twin is run on with no
/// lever; then for each trial a fresh world from the same seed is brought to the same spring, a plan is drawn (target,
/// strength, years and reach from the harness's own stream, as the random strategy draws them), previewed (twice, with
/// the state hash read before and after: Preview must be pure), applied, and run on. Observed = with minus the twin:
///   deaths:  in the reach over the forecast's horizon, hunger deaths (each season, HungerMortality x (1 - food met)^power
///            x the vulnerability-weighted people before the step: what Simulator kills, in expectation) plus the deaths
///            of intervention events there (cold, drowning) and, for the plague levers, of plague events; "+2y" runs two years past the horizon;
///            "world" sums every settlement (trade and migrants carry hunger beyond the reach);
///   famine:  the target in famine at some season of the horizon (the forecast's own definition);
///   chance:  war between the two realms within ProvokeMemoryYears (incident), the prophecy fulfilled or the standing
///            order fired within its span, a curse's deaths, a disputed succession after a ruler's death, a coup within a
///            year of an ill omen.
/// The consequence report's deaths (what `play` section 3 compares) are shown beside them. For tuning only.
/// </summary>
public static class PlayForecast
{
    public const ulong Tag = 0xF0CA;

    private static readonly (LeverKind k, int n, int sign)[] Trials =
    {
        (LeverKind.Drought, 3, 0), (LeverKind.Bounty, 3, 0), (LeverKind.HarshWinter, 3, 0), (LeverKind.Flood, 3, 0),
        (LeverKind.ExhaustSoil, 3, 0), (LeverKind.EnrichSoil, 2, 0), (LeverKind.Plague, 2, 0), (LeverKind.EasePlague, 2, 0),
        (LeverKind.Provoke, 3, 0), (LeverKind.RulerDeath, 2, 0), (LeverKind.Omen, 2, -1), (LeverKind.Omen, 1, 1),
        (LeverKind.Prophecy, 3, 0), (LeverKind.Curse, 2, 0), (LeverKind.Contingency, 2, 0),
    };

    private const int Extra = 8;
    private static readonly double[] GrowthSpreads = { 0.015, 0.025, 0.04 }; // seasons past the horizon for the "+2y" column

    /// <summary>Per settlement and season: expected hunger deaths (that season's), in famine, plague and intervention event
    /// deaths and those of every other event (cumulative to that season); and the chronicle afterwards.</summary>
    private sealed class Track
    {
        public double[][] Hunger, Events, Plague, Other;
        public bool[][] Famine;
        public long[][] Pop;
        public List<WorldEvent> Chronicle;
        public int Start;
        /// <summary>Chances forecast at the start with no lever (a prophecy's base rate for each settlement, condition
        /// and span; an incident's chance of war without it for each neighbouring pair), and whether it came about.</summary>
        public readonly List<(string what, int code, int years, double f, bool seen)> Chances = new List<(string, int, int, double, bool)>();
    }

    public sealed class Row
    {
        public LeverKind Kind; public int Sign;
        public ulong Seed; public int Start;
        public double Strength; public int Years, Radius, Reach, Condition;
        public double FDeaths, FFamine, FChance = -1, FUnrest;
        public double ODeaths, ODeathsLong, ODeathsWorld, OFamine, OChance = double.NaN, OChanceTwin = double.NaN, OUnrest = double.NaN;
        public long RepDeaths;
        public bool Pure = true;
        public double[] VDeaths, VFamine;
    }

    /// <summary>Forecast variants previewed on every trial (SimParams.Forecast's switches set, then restored): name,
    /// neighbours, payment, relief, people.</summary>
    public static readonly (string name, int nb, int pay, int relief, int people)[] Variants =
    {
        ("M14 fixed", 0, 0, 0, 0), ("neighbours", 1, 0, 0, 0), ("+relief", 1, 0, 1, 0), ("+payment", 1, 1, 1, 0), ("+people", 1, 1, 1, 1),
    };

    /// <summary>Aim settlement levers at the hungriest quarter of the towns (--targets hungry) instead of any town.</summary>
    public static bool Hungry;

    public static int Run(int seeds, int first, PlayConfig cfg, string starts, string levers)
    {
        var startYears = (starts ?? "60,80").Split(',').Select(int.Parse).ToArray();
        var only = string.IsNullOrEmpty(levers) ? null : new HashSet<string>(levers.Split(','), StringComparer.OrdinalIgnoreCase);
        var trials = Trials.Where(t => only == null || only.Contains(t.k.ToString())).ToArray();
        var jobs = new List<(ulong seed, int start)>();
        for (int i = 0; i < seeds; i++) foreach (int y in startYears) jobs.Add(((ulong)(first + i), 4 * y));
        var baseline = new Track[jobs.Count];
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Parallel.For(0, jobs.Count, i => { baseline[i] = Baseline(jobs[i].seed, jobs[i].start, cfg); });
        var tj = new List<(int job, LeverKind k, int sign, int j)>();
        for (int i = 0; i < jobs.Count; i++) foreach (var t in trials) for (int j = 0; j < t.n; j++) tj.Add((i, t.k, t.sign, j));
        var rows = new Row[tj.Count];
        int done = 0;
        Parallel.For(0, tj.Count, n =>
        {
            var (i, k, sign, j) = tj[n];
            try { rows[n] = Trial(jobs[i].seed, jobs[i].start, k, sign, j, cfg, baseline[i]); }
            catch (Exception e) { Console.Error.WriteLine($"\n  {k} seed {jobs[i].seed}: {e.GetType().Name}: {e.Message} @ {PlayGame.FirstFrame(e)}"); }
            int d = System.Threading.Interlocked.Increment(ref done);
            if (d % 20 == 0 || d == tj.Count) Console.Error.Write($"\r  trials {d}/{tj.Count} ({sw.Elapsed.TotalSeconds:F0}s)   ");
        });
        Console.Error.WriteLine();
        Print(rows.Where(r => r != null).ToList(), seeds, startYears);
        PrintChances(baseline.SelectMany(b => b.Chances).ToList());
        return 0;
    }

    private static World At(ulong seed, int start, PlayConfig cfg)
    {
        var w = World.Create(DefaultDefs.Create(), cfg.MakeParams(), seed);
        while (w.Season < start) Simulator.Step(w);
        return w;
    }

    private const int Seasons = 4 * 6 + Extra; // longest window: an incident's 5 years, a 3-year span and a year, + 2 years

    private static Track Baseline(ulong seed, int start, PlayConfig cfg)
    {
        var w = At(seed, start, cfg);
        // Base-rate chances, before anything happens: every living settlement, condition and span of 1, 3 or 5 years.
        var asked = new List<(string what, int code, int years, int s, int pol, int ruler, long pop, double f)>();
        foreach (var s in w.Settlements)
        {
            if (!s.Alive || s.Population <= 0) continue;
            var pol = s.PolityId > 0 ? w.Polities[s.PolityId - 1] : null;
            var ruler = pol != null ? RealmLevers.RulerOf(w, pol) : null;
            for (int c = 1; c <= 7; c++)
            {
                if ((c == 3 || c == 4) && pol == null) continue;
                if (c == 4 && ruler == null) continue;
                foreach (int y in new[] { 1, 3, 5 })
                {
                    var f = PlayerSystem.Preview(w, new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = s.Id, Condition = c, Years = y, Strength = 0.5 });
                    asked.Add(("prophecy", c, y, s.Id, s.PolityId, ruler != null ? ruler.Id : 0, s.Population, f.Chance));
                    if (c == 5)
                    {
                        double keep = w.Params.FateGrowthSpread;
                        foreach (double sd in GrowthSpreads)
                        {
                            w.Params.FateGrowthSpread = sd;
                            var fg = PlayerSystem.Preview(w, new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = s.Id, Condition = c, Years = y, Strength = 0.5 });
                            asked.Add(("growth sd " + sd.ToString("0.00"), c, y, s.Id, s.PolityId, 0, s.Population, fg.Chance));
                        }
                        w.Params.FateGrowthSpread = keep;
                    }
                }
            }
        }
        var pols = w.Polities.Where(p => !p.Ended && p.Members.Count > 0).ToList();
        foreach (var a in pols)
            foreach (int o in Neighbours(w, a))
            {
                if (o <= a.Id || (a.AtWar > 0 && a.AtWar == w.Polities[o - 1].AtWar)) continue;
                var f = PlayerSystem.Preview(w, new InterventionPlan { Kind = LeverKind.Provoke, Polity = a.Id, OtherPolity = o, Strength = 0.5 });
                asked.Add(("war", a.Id, o, 0, 0, 0, 0, f.ChanceWithout));
            }
        int start0 = w.Season;
        var t = Run(w, Seasons, w.Chronicle.Count);
        foreach (var q in asked)
        {
            bool seen;
            if (q.what == "war")
            {
                int win = 4 * w.Params.ProvokeMemoryYears;
                seen = t.Chronicle.Any(e => e.Type == WorldEventType.WarDeclared && e.Season < start0 + win && e.War > 0 && Pair(w, e.War, q.code, q.years));
                t.Chances.Add(("war", 0, w.Params.ProvokeMemoryYears, q.f, seen));
                continue;
            }
            int end = start0 + 4 * q.years;
            var c = (FateCondition)q.code;
            switch (c)
            {
                case FateCondition.Growth:
                    seen = false;
                    for (int k = 0; k < 4 * q.years; k++) if (t.Pop[q.s - 1][k] >= q.pop * (1 + w.Params.ConditionGrowth)) { seen = true; break; }
                    break;
                case FateCondition.War:
                    seen = t.Chronicle.Any(e => e.Season < end && e.Type == WorldEventType.WarDeclared && e.War > 0 && (w.Wars[e.War - 1].Attacker == q.pol || w.Wars[e.War - 1].Defender == q.pol));
                    break;
                case FateCondition.RulerFall:
                    seen = t.Chronicle.Any(e => e.Season < end && (((e.Type == WorldEventType.Coup || e.Type == WorldEventType.PolityEnded) && e.Polity == q.pol) || (e.Type == WorldEventType.Death && e.CharacterId == q.ruler)));
                    break;
                default:
                {
                    var type = c == FateCondition.Famine ? WorldEventType.Famine : c == FateCondition.Plague ? WorldEventType.Plague : c == FateCondition.Riot ? WorldEventType.Riot : WorldEventType.Raid;
                    seen = t.Chronicle.Any(e => e.Season < end && e.Type == type && e.Settlement == q.s);
                    break;
                }
            }
            t.Chances.Add((q.what, q.code, q.years, q.f, seen));
        }
        return t;
    }

    /// <summary>Runs on `seasons` seasons, tracking (events from chronicle index c0 on: the intervention's own event
    /// is written before the run starts).</summary>
    private static Track Run(World w, int seasons, int c0)
    {
        var p = w.Params;
        int n = w.Settlements.Count + 200; // room for new settlements
        var t = new Track { Start = w.Season, Hunger = new double[n][], Events = new double[n][], Plague = new double[n][], Other = new double[n][], Famine = new bool[n][], Pop = new long[n][] };
        for (int i = 0; i < n; i++) { t.Pop[i] = new long[seasons]; t.Hunger[i] = new double[seasons]; t.Events[i] = new double[seasons]; t.Plague[i] = new double[seasons]; t.Other[i] = new double[seasons]; t.Famine[i] = new bool[seasons]; }
        var vuln = new double[n];
        for (int k = 0; k < seasons; k++)
        {
            foreach (var s in w.Settlements)
            {
                double v = 0;
                if (s.Alive) for (int b = 0; b < s.BandCount; b++) v += s.CountInBand(b) * p.HungerVulnerability[b];
                vuln[s.Id - 1] = v;
            }
            Simulator.Step(w);
            foreach (var s in w.Settlements)
            {
                if (s.Id - 1 >= n || !s.Alive) continue;
                double hunger = 1 - s.FoodSatisfaction;
                t.Hunger[s.Id - 1][k] = p.HungerMortality * Math.Pow(hunger, p.HungerMortalityPower) * vuln[s.Id - 1];
                t.Famine[s.Id - 1][k] = s.OpenFamine != null;
                t.Pop[s.Id - 1][k] = s.Population;
            }
            for (int i = c0; i < w.Chronicle.Count; i++)
            {
                var e = w.Chronicle[i];
                if (e.Settlement <= 0 || e.Settlement > n || e.Deaths == 0) continue;
                if (e.Type == WorldEventType.Intervention) t.Events[e.Settlement - 1][k] += e.Deaths;
                else if (e.Type == WorldEventType.Plague) t.Plague[e.Settlement - 1][k] += e.Deaths;
                else if (e.Type != WorldEventType.Famine && e.Type != WorldEventType.Pandemic) t.Other[e.Settlement - 1][k] += e.Deaths;
            }
        }
        t.Chronicle = w.Chronicle.Skip(c0).ToList();
        return t;
    }

    private static Row Trial(ulong seed, int start, LeverKind kind, int sign, int j, PlayConfig cfg, Track b)
    {
        var w = At(seed, start, cfg);
        var rng = new Pcg32(SeedMix.Of(seed, Tag, (ulong)start, (ulong)kind * 64 + (ulong)(sign + 2) * 16 + (ulong)j));
        var plan = Draw(w, kind, sign, rng);
        if (plan == null) return null;
        w.Player.Influence = 1e9;
        if (!PlayerSystem.Check(w, plan, out _)) return null;
        var d = PlayerSystem.Def(kind);
        ulong h0 = w.StateHash();
        var f = PlayerSystem.Preview(w, plan);
        var f2 = PlayerSystem.Preview(w, plan);
        bool pure = w.StateHash() == h0 && f.Deaths == f2.Deaths && f.FamineRisk == f2.FamineRisk && f.Chance == f2.Chance && f.UnrestRisk == f2.UnrestRisk && f.Grievance == f2.Grievance;
        var vd = new double[Variants.Length]; var vf = new double[Variants.Length];
        {
            var p = w.Params; int a = p.ForecastNeighbours, b2 = p.ForecastPayment, c = p.ForecastRelief, d2 = p.ForecastPeople;
            for (int v = 0; v < Variants.Length; v++)
            {
                p.ForecastNeighbours = Variants[v].nb; p.ForecastPayment = Variants[v].pay; p.ForecastRelief = Variants[v].relief; p.ForecastPeople = Variants[v].people;
                var fv = PlayerSystem.Preview(w, plan); vd[v] = fv.Deaths; vf[v] = fv.FamineRisk;
            }
            p.ForecastNeighbours = a; p.ForecastPayment = b2; p.ForecastRelief = c; p.ForecastPeople = d2;
        }
        var reach = PlayerSystem.Reach(w, plan);
        int c0 = w.Chronicle.Count;
        var iv = PlayerSystem.Apply(w, plan);
        if (iv == null) return null;
        int H = PlayGame.Horizon(w.Params, d, plan);
        var t = Run(w, Seasons, c0);
        var r = new Row
        {
            Kind = kind, Sign = sign, Seed = seed, Start = start, Strength = plan.Strength, Years = plan.Years, Radius = plan.Radius, Reach = reach.Count,
            Condition = plan.Condition, VDeaths = vd, VFamine = vf, FDeaths = f.Deaths, FFamine = f.FamineRisk, FChance = f.Chance, FUnrest = f.UnrestRisk, Pure = pure,
        };
        // Plague deaths count only for the plague levers: a drought or a flood doesn't change plague mortality, and the
        // twins' plagues (the same draws, slightly different people) would only add noise.
        bool plague = kind == LeverKind.Plague || kind == LeverKind.EasePlague;
        double D(Track x, IEnumerable<int> ids, int seasons)
        {
            double s = 0;
            foreach (int id in ids) { for (int k = 0; k < seasons; k++) s += x.Hunger[id - 1][k]; s += x.Events[id - 1][seasons - 1] + (plague ? x.Plague[id - 1][seasons - 1] : 0); } // events: cumulative
            return s;
        }
        var all = Enumerable.Range(1, w.Settlements.Count);
        r.ODeaths = D(t, reach, H) - D(b, reach, H);
        r.ODeathsLong = D(t, reach, H + Extra) - D(b, reach, H + Extra);
        r.ODeathsWorld = D(t, all, H) - D(b, all, H);
        int target = plan.Settlement;
        if (target > 0)
        {
            bool F(Track x) { for (int k = 0; k < H; k++) if (x.Famine[target - 1][k]) return true; return false; }
            r.OFamine = (F(t) ? 1 : 0) - (F(b) ? 1 : 0);
        }
        try { r.RepDeaths = Consequences.Of(w, iv).Deaths; } catch { }
        int win = 4 * w.Params.ProvokeMemoryYears;
        switch (kind)
        {
            case LeverKind.Provoke:
            {
                bool War(Track x) => x.Chronicle.Any(e => e.Type == WorldEventType.WarDeclared && e.Season < start + win && e.War > 0 && Pair(w, e.War, plan.Polity, plan.OtherPolity));
                r.OChance = War(t) ? 1 : 0; r.OChanceTwin = War(b) ? 1 : 0;
                break;
            }
            case LeverKind.Prophecy:
            case LeverKind.Contingency:
                r.OChance = iv.Outcome == 1 ? 1 : 0;
                break;
            case LeverKind.Curse:
                r.OChance = iv.CurseDeaths > 0 ? 1 : 0;
                r.ODeaths = iv.CurseDeaths; r.ODeathsLong = iv.CurseDeaths;
                break;
            case LeverKind.RulerDeath:
            {
                var pol = w.Polities[plan.Polity - 1];
                var su = t.Chronicle.FirstOrDefault(e => e.Type == WorldEventType.Succession && e.Polity == plan.Polity);
                r.OUnrest = su == null ? double.NaN : (su.Detail != null && su.Detail.StartsWith("disputed") ? 1 : 0);
                r.ODeaths = 1;
                break;
            }
            case LeverKind.Omen:
            {
                bool Coup(Track x) => x.Chronicle.Any(e => e.Type == WorldEventType.Coup && e.Polity == plan.Polity && e.Season < start + 4);
                r.OUnrest = (Coup(t) ? 1 : 0) - (Coup(b) ? 1 : 0);
                break;
            }
        }
        return r;
    }

    private static bool Pair(World w, int war, int a, int b)
    {
        var x = w.Wars[war - 1];
        return (x.Attacker == a && x.Defender == b) || (x.Attacker == b && x.Defender == a);
    }

    /// <summary>A plan of the kind, drawn as the random strategy draws them (strength 0.2-0.8, years 1-3, reach 0-1).</summary>
    private static InterventionPlan Draw(World w, LeverKind kind, int sign, Pcg32 rng)
    {
        var d = PlayerSystem.Def(kind);
        var plan = new InterventionPlan
        {
            Kind = kind, Strength = 0.2 + 0.6 * rng.NextDouble(),
            Years = d.MaxYears == 0 ? 0 : 1 + rng.NextInt(Math.Min(3, d.MaxYears)),
            Radius = d.MaxRadius == 0 ? 0 : rng.NextInt(2),
        };
        var towns = w.Settlements.Where(s => s.Alive && s.Population > 0).ToList();
        if (Hungry && towns.Count > 4) // the hungriest quarter (PlayCtx.Hunger), as the planners aim
        {
            double Hunger(Settlement s) { double c = Simulator.AnnualConsumption(s, w.Params), y = c > 0 ? s.FoodStores / c : 10; return (s.OpenFamine != null ? 1 : 0) + 3 * Math.Max(0, 1 - s.FoodSatisfaction) + 0.5 * Math.Max(0, 1 - y) + Math.Max(0, 0.8 - s.SoilQuality); }
            towns = towns.OrderByDescending(Hunger).ThenBy(s => s.Id).Take(Math.Max(1, towns.Count / 4)).ToList();
        }
        var pols = w.Polities.Where(p => !p.Ended && p.Members.Count > 0).ToList();
        if (towns.Count == 0) return null;
        switch (d.Target)
        {
            case LeverTarget.Settlement:
                plan.Settlement = towns[rng.NextInt(towns.Count)].Id;
                break;
            case LeverTarget.Polity:
            {
                if (pols.Count == 0) return null;
                if (kind == LeverKind.RulerDeath) pols = pols.Where(p => RealmLevers.RulerOf(w, p) != null).ToList();
                if (kind == LeverKind.Provoke)
                {
                    var pairs = new List<(int, int)>();
                    foreach (var a in pols) foreach (var o in Neighbours(w, a)) if (a.Id < o && !(a.AtWar > 0 && a.AtWar == w.Polities[o - 1].AtWar)) pairs.Add((a.Id, o));
                    if (pairs.Count == 0) return null;
                    var pr = pairs[rng.NextInt(pairs.Count)];
                    plan.Polity = pr.Item1; plan.OtherPolity = pr.Item2;
                    break;
                }
                if (pols.Count == 0) return null;
                plan.Polity = pols[rng.NextInt(pols.Count)].Id;
                plan.Sign = sign != 0 ? sign : 1;
                break;
            }
            case LeverTarget.House:
            {
                var houses = new List<int>();
                foreach (var s in towns) foreach (var h in s.Houses) houses.Add(h.Id);
                if (houses.Count == 0) return null;
                plan.House = houses[rng.NextInt(houses.Count)];
                break;
            }
        }
        if (kind == LeverKind.Prophecy || kind == LeverKind.Contingency) plan.Condition = 1 + rng.NextInt(7);
        if (kind == LeverKind.Contingency) plan.Then = new InterventionPlan { Kind = LeverKind.Bounty, Settlement = plan.Settlement, Strength = 0.5, Years = 1 };
        return plan;
    }

    private static IEnumerable<int> Neighbours(World w, Polity pol)
    {
        var ids = new SortedSet<int>();
        foreach (int m in pol.Members)
        {
            var s = w.Settlements[m - 1];
            if (!s.Alive) continue;
            foreach (var (o, _) in Links.Neighbours(w, s))
                if (o.Alive && o.PolityId > 0 && o.PolityId != pol.Id && !w.Polities[o.PolityId - 1].Ended) ids.Add(o.PolityId);
        }
        return ids;
    }

    private static void Print(List<Row> rows, int seeds, int[] starts)
    {
        Console.WriteLine($"forecast accuracy: {seeds} seeds, starts at years {string.Join(",", starts)}, {(Hungry ? "the hungriest quarter of towns" : "any town")} as targets; observed = with the lever minus a twin without it");
        Console.WriteLine($"  impure previews: {rows.Count(r => !r.Pure)} of {rows.Count}");
        Console.WriteLine();
        Console.WriteLine($"  {"lever",-14} {"n",4} {"f.deaths",9} {"obs",8} {"+-se",6} {"ratio",6} {"obs+2y",8} {"world",8} {"rep",7} | {"f.dFam",7} {"obs",7} {"+-se",6} | {"f.chance",8} {"obs",6} {"twin",6} | {"f.unrest",8} {"obs",6}");
        foreach (var g in rows.GroupBy(r => (r.Kind, r.Sign)).OrderBy(g => g.Key.Kind).ThenBy(g => g.Key.Sign))
        {
            var l = g.ToList();
            string name = g.Key.Kind + (g.Key.Kind == LeverKind.Omen ? (g.Key.Sign < 0 ? "-" : "+") : "");
            double fd = l.Average(r => r.FDeaths), od = l.Average(r => r.ODeaths);
            string chance = l.Any(r => !double.IsNaN(r.OChance)) ? $"{l.Average(r => r.FChance),8:F3} {l.Where(r => !double.IsNaN(r.OChance)).Average(r => r.OChance),6:F3} {(l.Any(r => !double.IsNaN(r.OChanceTwin)) ? l.Where(r => !double.IsNaN(r.OChanceTwin)).Average(r => r.OChanceTwin).ToString("F3") : "-"),6}" : $"{"",8} {"",6} {"",6}";
            var un = l.Where(r => !double.IsNaN(r.OUnrest)).ToList();
            string unrest = un.Count > 0 ? $"{un.Average(r => r.FUnrest),8:F3} {un.Average(r => r.OUnrest),6:F3} (n {un.Count})" : "";
            Console.WriteLine($"  {name,-14} {l.Count,4} {fd,9:F1} {od,8:F1} {Se(l.Select(r => r.ODeaths)),6:F1} {(Math.Abs(fd) > 1e-9 ? od / fd : double.NaN),6:F2} {l.Average(r => r.ODeathsLong),8:F1} {l.Average(r => r.ODeathsWorld),8:F1} {l.Average(r => (double)r.RepDeaths),7:F0} | {l.Average(r => r.FFamine),7:+0.000;-0.000} {l.Average(r => r.OFamine),7:+0.000;-0.000} {Se(l.Select(r => r.OFamine)),6:F3} | {chance} | {unrest}");
        }
        Console.WriteLine();
        Console.WriteLine("  forecast variants (deaths / change in famine risk), against obs:");
        Console.WriteLine($"  {"lever",-14} {"obs",14}" + string.Concat(Variants.Select(v => $" {v.name,16}")));
        foreach (var g in rows.Where(r => r.Kind <= LeverKind.ExhaustSoil).GroupBy(r => r.Kind).OrderBy(g => g.Key))
        {
            var l = g.ToList();
            Console.WriteLine($"  {g.Key,-14} {l.Average(r => r.ODeaths),7:F0} {l.Average(r => r.OFamine),6:+0.00;-0.00}" + string.Concat(Variants.Select((v, i) => $" {l.Average(r => r.VDeaths[i]),9:F0} {l.Average(r => r.VFamine[i]),6:+0.00;-0.00}")));
        }
        var pro = rows.Where(r => r.Kind == LeverKind.Prophecy || r.Kind == LeverKind.Contingency).ToList();
        if (pro.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("  prophecy and standing order by condition: forecast chance against fulfilled / fired");
            foreach (var g in pro.GroupBy(r => r.Condition).OrderBy(g => g.Key))
                Console.WriteLine($"    {(FateCondition)g.Key,-10} n {g.Count(),3}: {g.Average(r => r.FChance):F3} against {g.Average(r => r.OChance):F3}");
        }
    }

    /// <summary>Base-rate chances against what came about with no lever: by condition and span, and by forecast band.</summary>
    private static void PrintChances(List<(string what, int code, int years, double f, bool seen)> cs)
    {
        if (cs.Count == 0) return;
        Console.WriteLine();
        Console.WriteLine("  chances with no lever (prophecy base rates; an incident's chance of war without it): forecast against seen");
        foreach (var g in cs.GroupBy(c => (c.what, c.code, c.years)).OrderBy(g => g.Key.what).ThenBy(g => g.Key.code).ThenBy(g => g.Key.years))
        {
            string name = g.Key.what == "war" ? "war (incident)" : g.Key.what == "prophecy" ? ((FateCondition)g.Key.code).ToString() : g.Key.what;
            Console.WriteLine($"    {name,-14} {g.Key.years} y  n {g.Count(),5}: {g.Average(c => c.f):F3} against {g.Average(c => c.seen ? 1.0 : 0):F3}");
        }
        Console.WriteLine("    by forecast band (all):");
        foreach (var (lo, hi) in new[] { (0.0, 0.05), (0.05, 0.15), (0.15, 0.3), (0.3, 0.5), (0.5, 0.75), (0.75, 1.01) })
        {
            var b = cs.Where(c => (c.what == "prophecy" || c.what == "war") && c.f >= lo && c.f < hi).ToList();
            if (b.Count > 0) Console.WriteLine($"      {lo:F2}-{Math.Min(1, hi):F2}  n {b.Count,5}: {b.Average(c => c.f):F3} against {b.Average(c => c.seen ? 1.0 : 0):F3}");
        }
    }

    private static double Se(IEnumerable<double> xs)
    {
        var v = xs.ToList();
        if (v.Count < 2) return 0;
        double m = v.Average();
        return Math.Sqrt(v.Sum(x => (x - m) * (x - m)) / (v.Count - 1) / v.Count);
    }
}
