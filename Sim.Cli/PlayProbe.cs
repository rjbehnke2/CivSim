using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CivSim.Core.Characters;
using CivSim.Core.Definitions;
using CivSim.Core.Simulation;

/// <summary>`civsim play --probe N`: the distributions the storyteller's and planners' thresholds are set against,
/// read each spring from year Warmup to Warmup + 100 in N worlds with no player (for tuning; read only).</summary>
public static class PlayProbe
{
    public static int Run(int seeds, int first, PlayConfig cfg)
    {
        var legit = new List<double>[seeds]; var food = new List<double>[seeds]; var soil = new List<double>[seeds];
        var opinion = new List<double>[seeds]; var urge = new List<double>[seeds]; var members = new List<double>[seeds];
        var famineOpen = new int[seeds]; var springs = new int[seeds];
        Parallel.For(0, seeds, i =>
        {
            legit[i] = new List<double>(); food[i] = new List<double>(); soil[i] = new List<double>(); opinion[i] = new List<double>(); urge[i] = new List<double>(); members[i] = new List<double>();
            var w = World.Create(DefaultDefs.Create(), cfg.MakeParams(), (ulong)(first + i));
            int end = 4 * (cfg.Warmup + 100);
            while (w.Season < end)
            {
                if (w.Season >= 4 * cfg.Warmup && World.SeasonOfYear(w.Season) == 0)
                {
                    foreach (var pol in w.Polities) if (!pol.Ended) { legit[i].Add(pol.Legitimacy); members[i].Add(pol.Members.Count); double u = 0; foreach (var kv in pol.WarUrge) u = Math.Max(u, kv.Value); urge[i].Add(u); }
                    foreach (var s in w.Settlements) if (s.Alive && s.Population > 0) { food[i].Add(s.FoodSatisfaction); soil[i].Add(s.SoilQuality); springs[i]++; if (s.OpenFamine != null) famineOpen[i]++; }
                    foreach (var c in w.Characters) if (c.Status == CharacterStatus.Active) { double m = 0; foreach (var r in c.Relations) m = Math.Min(m, r.Opinion); opinion[i].Add(m); }
                }
                Simulator.Step(w);
            }
        });
        void Show(string name, List<double>[] xs)
        {
            var v = xs.SelectMany(x => x).OrderBy(x => x).ToArray();
            if (v.Length == 0) { Console.WriteLine($"  {name}: none"); return; }
            Console.WriteLine($"  {name,-44} n {v.Length,7}: p05 {Q(v, .05):0.###} p10 {Q(v, .1):0.###} p25 {Q(v, .25):0.###} p50 {Q(v, .5):0.###} p75 {Q(v, .75):0.###} p90 {Q(v, .9):0.###} p95 {Q(v, .95):0.###}");
        }
        Console.WriteLine($"probe: {seeds} worlds, each spring from year {cfg.Warmup} to {cfg.Warmup + 100}, no player");
        Show("polity legitimacy", legit);
        Show("polity members", members);
        Show("polity strongest war urge", urge);
        Show("settlement food satisfaction (spring)", food);
        Show("settlement soil quality", soil);
        Show("notable's worst opinion of another", opinion);
        Console.WriteLine($"  settlements with an open famine in spring: {famineOpen.Sum() / (double)Math.Max(1, springs.Sum()):0.000}");
        return 0;
    }

    private static double Q(double[] s, double q) { double i = q * (s.Length - 1); int lo = (int)i, hi = Math.Min(s.Length - 1, lo + 1); return s[lo] + (s[hi] - s[lo]) * (i - lo); }
}

/// <summary>
/// `civsim play --diag darkage|peace|craft|war --seeds N [--strategy greedy] [--town T]`: M18 planner diagnostics (for
/// tuning; never shown to players).
///   darkage: each region town's first lost technique (why: artisans, size or abandoned; known at the start or learned
///            since), with --town T a yearly trace of that town's artisans, premium, deficit, soil, prices and stores;
///   peace:   each war that breaks the peace (who declared, the cause, the realm's neighbours) and the declaration
///            hazard's parts (scarcity, enmity, trade, urge, a ruler's temperament above 1);
///   craft:   for towns short of artisans for a craft technique, each lever applied every year for 15 years in a clone,
///            and the share that still know the technique 25 years on;
///   war:     for the largest realm, levers against war (border incidents among its neighbours, a ruler's death) in
///            clones, and its wars in the next 20 years.
/// With --strategy greedy, darkage and peace are played by the greedy planner (else no player).
/// </summary>
public static class PlayDiag
{
    public static int Run(string scen, int seeds, int first, PlayConfig cfg, bool greedy = false, int town = -1)
    {
        if (scen == "craft") return Craft(seeds, first, cfg);
        if (scen == "war") return WarExp(seeds, first, cfg);
        var lines = new string[seeds];
        Parallel.For(0, seeds, i =>
        {
            var sb = new System.Text.StringBuilder();
            ulong seed = (ulong)(first + i);
            var w = World.Create(DefaultDefs.Create(), cfg.MakeParams(), seed);
            while (w.Season < 4 * cfg.Warmup) Simulator.Step(w);
            if (!CivSim.Core.Player.Scenarios.Available(w, scen, out _)) { lines[i] = $"seed {seed}: unavailable"; return; }
            var st = CivSim.Core.Player.Scenarios.Start(w, scen);
            var p = w.Params;
            sb.Append($"seed {seed}: region {st.Region.Count} towns (polity {st.RegionPolity})");
            PlayCtx ctx = null; PlayStrategy strat = null;
            if (greedy)
            {
                strat = PlayStrategy.Make("greedy", scen);
                ctx = new PlayCtx(w, st, new GameResult(), strat.Index, new Dictionary<int, PlayMade>());
            }
            if (scen == "darkage")
            {
                var counted = new HashSet<int>();
                var startKnew = new List<bool[]>();
                foreach (var k in st.TownKnew) startKnew.Add((bool[])k.Clone());
                var prev = new List<bool[]>();
                foreach (int id in st.Region) prev.Add((bool[])w.Settlements[id - 1].Techs.Clone());
                while (w.Season <= st.EndSeason && st.Outcome == 0)
                {
                    if (ctx != null && World.SeasonOfYear(w.Season) == 0) { ctx.NewSpring(); strat.Act(ctx); }
                    Simulator.Step(w);
                    if (World.SeasonOfYear(w.Season) != 1) continue;
                    int tt = town;
                    if (tt > 0)
                    {
                        var s = w.Settlements[tt - 1];
                        int worst = 0; for (int k = 0; k < Techs.Count; k++) if (s.Techs[k] && Techs.All[k].Domain == TechDomain.Craft) worst = Math.Max(worst, s.TechDeficit[k]);
                        sb.Append($"\n     y{(w.Season - st.Since) / 4} a{Economy.Labor(w, s, Economy.Artisan) / Math.Max(1, s.Population):P1} t{s.ArtisanTarget:P1} pr{Economy.CraftPremium(w, s):F2} d{worst} soil{s.SoilQuality:F2} fs{s.FoodSatisfaction:F2} pros{s.Prosperity:F2} price{Economy.GoodsPrice(w, s):F2} g{Economy.GoodsPerCapita(s):F3} pop{s.Population} stores{ctx?.StoresYears(s):F2} ivs{w.Player.Interventions.Count}" + (w.Player.Interventions.Count > 0 && w.Player.Interventions[w.Player.Interventions.Count - 1].Plan.Settlement == tt ? " " + w.Player.Interventions[w.Player.Interventions.Count - 1].Plan.Kind : ""));
                    }
                    for (int r = 0; r < st.Region.Count; r++)
                    {
                        var s = w.Settlements[st.Region[r] - 1];
                        bool alive = s.Alive && s.Population > 0;
                        for (int k = 0; k < Techs.Count; k++)
                        {
                            bool had = prev[r][k], has = alive && s.Techs[k];
                            if (had && !has && !counted.Contains(s.Id))
                            {
                                counted.Add(s.Id);
                                var d = Techs.All[k];
                                double keep = p.TechKeepPopulation[d.Tier - 1] * p.PopulationPerSettlement;
                                double art = s.Population > 0 ? Economy.Labor(w, s, Economy.Artisan) / s.Population : 0;
                                string why = !alive ? "abandoned" : s.Population < keep ? "small" : "artisans";
                                sb.Append($"\n   y{(w.Season - st.Since) / 4,3} town {s.Id} soil {s.SoilQuality:F2} spent {st.Spent:F0} inf {w.Player.Influence:F0} lost {d.Name} t{d.Tier} {d.Domain} {why} pop {s.Population} keep {keep:F0} art {art:P1} atStart {startKnew[r][k]} known by {CountKnow(w, st, k)} region towns");
                            }
                            prev[r][k] = has;
                        }
                    }
                }
                sb.Append($"\n   outcome {st.Outcome} spent {st.Spent:F0}; lost towns {counted.Count}/{st.Region.Count} = {(double)counted.Count / Math.Max(1, st.Region.Count):P0}");
            }
            else
            {
                int cursor = w.Wars.Count;
                double hz = 0, hzS = 0, hzE = 0, hzT = 0, hzU = 0, hzTemp = 0; int yrs = 0;
                while (w.Season <= st.EndSeason && st.Outcome == 0)
                {
                    if (ctx != null && World.SeasonOfYear(w.Season) == 0)
                    {
                        int before = w.Player.Interventions.Count;
                        ctx.NewSpring(); strat.Act(ctx);
                        for (int q = before; q < w.Player.Interventions.Count; q++) { var pl = w.Player.Interventions[q].Plan; sb.Append($"\n   y{(w.Season - st.Since) / 4,3} {pl.Kind} {pl.Polity}/{pl.OtherPolity} inf {w.Player.Influence:F0}"); }
                    }
                    if (World.SeasonOfYear(w.Season) == 0)
                    {
                        yrs++;
                        var mine = new HashSet<int>();
                        foreach (int id in st.Region) { int pol = w.Settlements[id - 1].PolityId; if (pol > 0) mine.Add(pol); }
                        foreach (var a in w.Polities)
                        {
                            if (a.Ended || a.AtWar > 0 || a.Members.Count == 0) continue;
                            foreach (var b in WarSystem_Neighbours(w, a))
                            {
                                if (!mine.Contains(a.Id) && !mine.Contains(b.Id)) continue;
                                if (b.AtWar > 0) continue;
                                var (rate, S, E, T, U, temp, rest) = Rate(w, a, b);
                                hz += rate; hzS += rate * S / rest; hzE += rate * E / rest; hzT += rate * T / rest; hzU += rate * (2 * U) / (1 + 2 * U); hzTemp += rate * Math.Max(0, 1 - 1 / temp);
                            }
                        }
                    }
                    Simulator.Step(w);
                    for (; cursor < w.Wars.Count; cursor++)
                    {
                        var war = w.Wars[cursor];
                        bool ra = Holds(w, st, war.Attacker), rd = Holds(w, st, war.Defender);
                        if (!ra && !rd) continue;
                        string nb = "";
                        foreach (var b in WarSystem_Neighbours(w, w.Polities[(ra ? war.Attacker : war.Defender) - 1])) nb += $" {b.Id}{(b.AtWar > 0 && b.AtWar != war.Id ? "w" : "")}";
                        sb.Append($"\n   y{(war.StartSeason - st.Since) / 4,3} war {war.Attacker}->{war.Defender} cause {war.Cause} regionAttacker {ra} regionDefender {rd} inf {w.Player.Influence:F0} nbs{nb}");
                    }
                }
                sb.Append($"\n   mean hazard/yr {hz / Math.Max(1, yrs):F3}; shares: scarcity {hzS / Math.Max(1e-9, hz):P0} enmity {hzE / Math.Max(1e-9, hz):P0} trade {hzT / Math.Max(1e-9, hz):P0} urge {hzU / Math.Max(1e-9, hz):P0} temper>1 {hzTemp / Math.Max(1e-9, hz):P0}");
            }
            lines[i] = sb.ToString();
        });
        foreach (var l in lines) Console.WriteLine(l);
        return 0;
    }

    private static bool Holds(World w, CivSim.Core.Player.ScenarioState st, int pol)
    {
        foreach (int id in st.Region) if (w.Settlements[id - 1].PolityId == pol) return true;
        return false;
    }

    private static int CountKnow(World w, CivSim.Core.Player.ScenarioState st, int k)
    {
        int n = 0;
        foreach (int id in st.Region) { var s = w.Settlements[id - 1]; if (s.Alive && s.Population > 0 && s.Techs[k]) n++; }
        return n;
    }

    private static List<Polity> WarSystem_Neighbours(World w, Polity a)
    {
        var seen = new HashSet<int>(); var list = new List<Polity>();
        foreach (var id in a.Members)
            foreach (var (o, _) in Links.Neighbours(w, w.Settlements[id - 1]))
                if (o.Alive && o.PolityId > 0 && o.PolityId != a.Id && seen.Add(o.PolityId)) list.Add(w.Polities[o.PolityId - 1]);
        return list;
    }

    /// <summary>WarSystem's declaration rate without the faith term, and its parts.</summary>
    private static (double rate, double S, double E, double T, double U, double temp, double rest) Rate(World w, Polity a, Polity b)
    {
        var p = w.Params;
        double sa = WarSystem.Strength(w, a), sb = WarSystem.Strength(w, b);
        if (sa <= 0) return (0, 0, 0, 0, 0, 1, 1);
        double opp = Math.Pow(2 * sa / (sa + sb + 1e-9), p.WarOpportunity);
        double pros = 0, fam = 0; long pop = 0;
        foreach (var id in a.Members) { var s = w.Settlements[id - 1]; long n = s.Population; pros += s.Prosperity * n; fam += Math.Min(1, s.FamineMemory) * n; pop += n; }
        double S = pop <= 0 ? 0 : Math.Max(0, Math.Min(1, (p.WarProsperity - pros / pop) / 0.3)) + fam / pop;
        double E = p.WarEnmity * Math.Min(p.EnmityCap, WarSystem.Enmity(w, a.Id, b.Id));
        double T = p.WarTrade * TradeSystem.TradeLure(w, a, b);
        double U = a.WarUrge.TryGetValue(b.Id, out var u) ? u : 0;
        double calm = a.Government == Government.Council ? p.WarCouncil : a.Government == Government.Theocracy ? p.WarTheocracy : 1;
        double temp = 0.5;
        if (a.Ruler > 0) { var r = w.CharacterById(a.Ruler); if (r.Alive) { var ax = r.EffectiveAxes(w.Defs); temp = Math.Exp(p.WarAmbition * Math.Max(-3, Math.Min(3, (ax[DefaultDefs.Ambition] + ax[DefaultDefs.Aggression]) / 2))); } }
        double rest = 1 + S + E + T;
        double rate = p.WarRate * calm * temp * opp * rest * TradeSystem.PeaceFactor(w, a, b) * (1 + p.WarUrgeWeight * U);
        return (rate, p.WarScarcity * S, E, T, U, temp, rest);
    }

    /// <summary>Which lever keeps a craft technique in a town short of artisans: for up to 3 towns in deficit a world
    /// (years 80, 120, 160), each variant applied every spring for 15 years in a clone, then 25 years watched.</summary>
    private static int Craft(int seeds, int first, PlayConfig cfg)
    {
        var variants = new (string name, Func<Settlement, CivSim.Core.Player.InterventionPlan> plan)[]
        {
            ("none", s => null),
            ("bounty", s => new CivSim.Core.Player.InterventionPlan { Kind = CivSim.Core.Player.LeverKind.Bounty, Settlement = s.Id, Strength = 0.6, Years = 1 }),
            ("exhaustsoil", s => new CivSim.Core.Player.InterventionPlan { Kind = CivSim.Core.Player.LeverKind.ExhaustSoil, Settlement = s.Id, Strength = 0.6 }),
            ("drought.6", s => new CivSim.Core.Player.InterventionPlan { Kind = CivSim.Core.Player.LeverKind.Drought, Settlement = s.Id, Strength = 0.6, Years = 1 }),
            ("drought1", s => new CivSim.Core.Player.InterventionPlan { Kind = CivSim.Core.Player.LeverKind.Drought, Settlement = s.Id, Strength = 1.0, Years = 1 }),
            ("flood.6", s => new CivSim.Core.Player.InterventionPlan { Kind = CivSim.Core.Player.LeverKind.Flood, Settlement = s.Id, Strength = 0.6 }),
            ("closeall10", s => null), // every link of the town closed for 10 years (no trade across)
        };
        int[] years = { 80, 120, 160 };
        var cases = new List<(int seed, int year)>();
        for (int i = 0; i < seeds; i++) foreach (int y in years) cases.Add((first + i, y));
        var kept = new int[variants.Length]; var tried = new int[variants.Length]; var applied = new int[variants.Length];
        var artGain = new double[variants.Length];
        object lk = new object();
        Parallel.For(0, cases.Count, ci =>
        {
            var (seed, year) = cases[ci];
            var w = World.Create(DefaultDefs.Create(), cfg.MakeParams(), (ulong)seed);
            while (w.Season < 4 * year) Simulator.Step(w);
            var picks = new List<(int town, int tech)>();
            foreach (var s in w.Settlements)
            {
                if (!s.Alive || s.Population <= 0 || s.Techs == null) continue;
                for (int k = 0; k < Techs.Count; k++)
                    if (s.Techs[k] && Techs.All[k].Domain == TechDomain.Craft && s.TechDeficit[k] >= 1) { picks.Add((s.Id, k)); break; }
                if (picks.Count >= 3) break;
            }
            foreach (var (town, tech) in picks)
                for (int v = 0; v < variants.Length; v++)
                {
                    var c = CivSim.Core.Save.Snapshot.Clone(w);
                    var s = c.Settlements[town - 1];
                    double art0 = Economy.Labor(c, s, Economy.Artisan) / Math.Max(1, s.Population), artMax = 0;
                    bool lost = false; int made = 0;
                    int end = c.Season + 4 * 25;
                    while (c.Season < end)
                    {
                        int yr = (c.Season - 4 * year) / 4;
                        if (World.SeasonOfYear(c.Season) == 0 && yr < 15)
                        {
                            if (yr == 0 && variants[v].name.StartsWith("close"))
                                foreach (var (o, _) in Links.Neighbours(c, s))
                                {
                                    c.Player.Influence = 1000;
                                    var cp = new CivSim.Core.Player.InterventionPlan { Kind = CivSim.Core.Player.LeverKind.ClosePass, Settlement = s.Id, Other = o.Id, Strength = 0.2, Years = 10 };
                                    if (CivSim.Core.Player.PlayerSystem.Check(c, cp, out _) && CivSim.Core.Player.PlayerSystem.Apply(c, cp) != null) made++;
                                }
                            var plan = variants[v].plan(s);
                            if (plan != null && s.Alive)
                            {
                                c.Player.Influence = 1000;
                                if (CivSim.Core.Player.PlayerSystem.Check(c, plan, out _) && CivSim.Core.Player.PlayerSystem.Apply(c, plan) != null) made++;
                            }
                        }
                        Simulator.Step(c);
                        if (World.SeasonOfYear(c.Season) == 1)
                        {
                            if (!s.Alive || s.Population <= 0 || !s.Techs[tech]) { lost = true; break; }
                            artMax = Math.Max(artMax, Economy.Labor(c, s, Economy.Artisan) / Math.Max(1, s.Population));
                        }
                    }
                    lock (lk) { tried[v]++; if (!lost) kept[v]++; applied[v] += made; artGain[v] += artMax - art0; }
                }
        });
        for (int v = 0; v < variants.Length; v++)
            Console.WriteLine($"  {variants[v].name,-12} cases {tried[v],4} kept 25y {kept[v] / Math.Max(1.0, tried[v]):P0} applied {applied[v]} mean (max artisan share - start) {artGain[v] / Math.Max(1, tried[v]):+0.000;-0.000}");
        return 0;
    }

    public static double Temper(World w, Polity a)
    {
        var p = w.Params;
        double calm = a.Government == Government.Council ? p.WarCouncil : a.Government == Government.Theocracy ? p.WarTheocracy : 1;
        if (a.Ruler <= 0) return calm * 0.5;
        var r = w.CharacterById(a.Ruler);
        if (!r.Alive) return calm * 0.5;
        var ax = r.EffectiveAxes(w.Defs);
        return calm * Math.Exp(p.WarAmbition * Math.Max(-3, Math.Min(3, (ax[DefaultDefs.Ambition] + ax[DefaultDefs.Aggression]) / 2)));
    }

    /// <summary>Levers against war for the largest realm (of 3 towns or more, at peace; years 70, 100, 130, 160), each in a
    /// clone over 20 years: border incidents (strength 0.5 or 1, every year or every third) between each of its
    /// neighbours at peace and that neighbour's largest other neighbour at peace; a warlike ruler's death (temperament
    /// above 1, at most every 3 years); both. Its wars counted against no player in the same cases.</summary>
    private static int WarExp(int seeds, int first, PlayConfig cfg)
    {
        string[] names = { "none", "provoke-nb.5", "provoke-nb1", "provoke-nb1-every3", "kill-warlike", "provoke1+kill" };
        int[] years = { 70, 100, 130, 160 };
        var cases = new List<(int seed, int year)>();
        for (int i = 0; i < seeds; i++) foreach (int y in years) cases.Add((first + i, y));
        var wars = new double[names.Length]; var n = new int[names.Length]; var baseW = new double[names.Length]; var kills = new int[names.Length];
        object lk = new object();
        Parallel.For(0, cases.Count, ci =>
        {
            var (seed, year) = cases[ci];
            var w = World.Create(DefaultDefs.Create(), cfg.MakeParams(), (ulong)seed);
            while (w.Season < 4 * year) Simulator.Step(w);
            Polity R = null;
            foreach (var pol in w.Polities) if (!pol.Ended && pol.Members.Count >= 3 && (R == null || pol.Members.Count > R.Members.Count)) R = pol;
            if (R == null || R.AtWar > 0) return;
            var res = new double[names.Length]; var ok = new bool[names.Length]; var made = new int[names.Length];
            for (int v = 0; v < names.Length; v++)
            {
                var c = CivSim.Core.Save.Snapshot.Clone(w);
                var r = c.Polities[R.Id - 1];
                int cursor = c.Wars.Count, count = 0;
                int end = c.Season + 4 * 20;
                bool applicable = v == 0;
                int lastKill = -100;
                while (c.Season < end)
                {
                    int yr = (c.Season - 4 * year) / 4;
                    if (World.SeasonOfYear(c.Season) == 0)
                    {
                        c.Player.Influence = 1000;
                        var plans = new List<CivSim.Core.Player.InterventionPlan>();
                        double bar = v == 4 || v == 5 ? 1.0 : 99;
                        if ((v == 1 || v == 2 || v == 5 || (v == 3 && yr % 3 == 0)) && r.AtWar == 0)
                        {
                            foreach (var b in WarSystem_Neighbours(c, r))
                            {
                                if (b.Ended || b.AtWar > 0) continue;
                                Polity best = null;
                                foreach (var o in WarSystem_Neighbours(c, b))
                                    if (o.Id != r.Id && !o.Ended && o.AtWar == 0 && (best == null || o.Members.Count > best.Members.Count)) best = o;
                                if (best != null) plans.Add(new CivSim.Core.Player.InterventionPlan { Kind = CivSim.Core.Player.LeverKind.Provoke, Polity = b.Id, OtherPolity = best.Id, Strength = v == 1 ? 0.5 : 1.0 });
                            }
                        }
                        if (r.AtWar == 0 && yr - lastKill >= 3)
                        {
                            if (Temper(c, r) > bar) { plans.Add(new CivSim.Core.Player.InterventionPlan { Kind = CivSim.Core.Player.LeverKind.RulerDeath, Polity = r.Id, Strength = 0 }); lastKill = yr; }
                        }
                        foreach (var plan in plans)
                            if (CivSim.Core.Player.PlayerSystem.Check(c, plan, out _) && CivSim.Core.Player.PlayerSystem.Apply(c, plan) != null) { applicable = true; made[v]++; }
                    }
                    Simulator.Step(c);
                    for (; cursor < c.Wars.Count; cursor++) { var war = c.Wars[cursor]; if (war.Attacker == r.Id || war.Defender == r.Id) count++; }
                }
                res[v] = count; ok[v] = applicable;
            }
            lock (lk) for (int v = 0; v < names.Length; v++) if (ok[v]) { n[v]++; wars[v] += res[v]; baseW[v] += res[0]; kills[v] += made[v]; }
        });
        for (int v = 0; v < names.Length; v++)
            Console.WriteLine($"  {names[v],-14} cases {n[v],4} wars/20y {wars[v] / Math.Max(1, n[v]):F3} vs none in the same cases {baseW[v] / Math.Max(1, n[v]):F3}; levers {kills[v]}");
        return 0;
    }
}
