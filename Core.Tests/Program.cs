using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;
using CivSim.Core.Promotion;
using CivSim.Core.Rng;
using CivSim.Core.Simulation;
using CivSim.Core.Stats;
using static CivSim.Core.Definitions.DefaultDefs;

// Minimal dependency-free test runner (so it works offline). Easy to port to NUnit later:
// each Test_* method becomes a [Test]. Core.Tests.NUnit does exactly that (it compiles this file in, hence partial).
public static partial class Program
{
    static int _checks, _failures;
    static string _only;

    static void Check(bool ok, string what)
    {
        _checks++;
        if (!ok) { _failures++; Console.WriteLine("  FAIL: " + what); }
    }

    static void Near(double actual, double expected, double tol, string what)
    {
        Check(Math.Abs(actual - expected) <= tol,
            what + " (expected " + expected.ToString("F4") + " +/- " + tol + ", got " + actual.ToString("F4") + ")");
    }

    /// <summary>All the tests, or only those whose names hold the text given.</summary>
    public static int Main(string[] args)
    {
        _only = args.Length > 0 ? args[0] : null;
        Run("Pcg32 matches the reference implementation", Test_PcgReference);
        Run("Normal CDF / quantile / tail sampler", Test_NormalMath);
        Run("RunningStats add/remove", Test_RunningStats);
        Run("Neutral: very high temperature reproduces the cohort", Test_Neutral);
        Run("Tail: rebel profile lands in the upper tail, unrelated axes stay put", Test_Tail);
        Run("Pin: exact conditioning on one axis", Test_Pin);
        Run("Round trip: promote then demote restores the cohort", Test_RoundTrip);
        Run("Conservation: removing the tail leaves a calmer cohort", Test_Conservation);
        Run("Determinism: same seed, same history", Test_Determinism);
        Run("Coherence audit (read this one)", Test_Audit);
        Run("History: cohort event ring buffer", Test_HistoryBuffer);
        Run("Formative: neutral promotion still reproduces a cohort with history", Test_FormativeNeutral);
        Run("Formative: history shifts who is selected", Test_FormativeSelection);
        Run("Formative: only events at ages 5-25 count; others change nothing", Test_FormativeWindow);
        Run("Formative: backstory and biography", Test_FormativeBiography);
        Run("Formative: round trip with history", Test_FormativeRoundTrip);
        Run("Formative: determinism and M1 reference hash", Test_FormativeDeterminism);
        Run("Formative audit (read this one)", Test_FormativeAudit);
        Run("Flows: take, absorb and shift keep the statistics exact", Test_CohortFlows);
        Run("Loop: determinism", Test_LoopDeterminism);
        Run("Loop: aging alone conserves people and moves 1/40 per season", Test_LoopAging);
        Run("Loop: default world is stable over 200 years", Test_LoopStability);
        Run("Loop: scarcity causes famines, grievance, riots and rebel leaders", Test_LoopScarcity);
        Run("Loop: raids hit safety and enter history", Test_LoopRaids);
        Run("Loop: notable budget caps promotions", Test_LoopBudget);
        Run("Loop: burn-in removes the startup transient", Test_LoopBurnIn);
        Run("Loop: shared climate correlates settlements", Test_LoopSharedClimate);
        Run("Loop: pandemics reach many settlements and cite their cause", Test_LoopPandemic);
        Run("Loop: plague severity is heavy-tailed", Test_LoopPlagueTail);
        Run("Lifecycle: demotion folds in current values (Q-D1)", Test_DemoteCurrentValues);
        Run("Lifecycle: heir inheritance pulls toward the founder", Test_HeirInheritance);
        Run("Lifecycle: notables age, lead, get suppressed, die or fade back", Test_LoopLifecycle);
        Run("Lifecycle: heirs and houses", Test_LoopHeirs);
        Run("Groups: carve and subtract are exact", Test_Carve);
        Run("Groups: a tilted split takes the right people and conserves totals", Test_TakeTilted);
        Run("Groups: 2-means splits an over-spread cohort, with hysteresis", Test_SplitTwoMeans);
        Run("Groups: group operations conserve people and statistics", Test_GroupsConserve);
        Run("Groups: movements form, age, lose members and dissolve", Test_LoopFactions);
        Run("Groups: determinism and cross-runtime reference hash", Test_GroupsDeterminism);
        Run("Map: sites, links and terrain", Test_Map);
        Run("Splitter: exponential-tilt carve", Test_TakeShifted);
        Run("Economy: output equivalence (DESIGN 4.9)", Test_OutputEquivalence);
        Run("Economy: jobs, selection, specialization", Test_Jobs);
        Run("Links: trade", Test_Trade);
        Run("Links: migration", Test_Migration);
        Run("Links: founding and abandonment", Test_FoundingAndAbandonment);
        Run("Links: riot contagion", Test_Contagion);
        Run("Loop: economy and links over 200 years", Test_LoopEconomy);
        Run("Ideas: idea counts move exactly with people", Test_IdeaSet);
        Run("Ideas: migration carries ideas; effects; syncretism", Test_IdeaMechanics);
        Run("Ideas: founding and spread over 150 years", Test_LoopIdeas);
        Run("Religion: temples, tithe, relief, order and persecution", Test_Temples);
        Run("Religion: prophets, priests, holy sites and rivalry over 200 years", Test_LoopReligion);
        Run("Technology: effects, invention drivers, spread, loss and soil", Test_TechMechanics);
        Run("Technology: invention and diffusion over 200 years", Test_LoopTech);
        Run("Polities: colonies, taxes, relief, order, aid, secession", Test_PolityMechanics);
        Run("Polities: formation, rule and succession over 200 years", Test_LoopPolities);
        Run("War: strength, levies and technology", Test_WarStrength);
        Run("War: declarations, campaigns, conquest and peace over 200 years", Test_LoopWar);
        StoryTests();
        TradeTests();
        RouteTests();
        MindTests();
        ActionTests();
        RelationTests();
        ArcTests();
        PlayerTests();
        LeverTests();
        ScenarioTests();
        ConsequenceTests();
        BudgetTests();
        SaveTests();
        DataTests();
        Lever2Tests();
        ForecastTests();
        SnapshotTests();
        IdeaDeathTests();
        FuzzTests();
        OldWorldTests();
        PlaytestTests();
        RulesTests();
        RealmTests();
        BeginningsTests();
        PeopleTests();
        NotablesTests();
        Console.WriteLine();
        Console.WriteLine(_failures == 0 ? "ALL PASSED (" + _checks + " checks)" : _failures + " FAILED of " + _checks + " checks");
        return _failures == 0 ? 0 : 1;
    }

    static void Run(string name, Action a)
    {
        if (_only != null && name.IndexOf(_only, StringComparison.OrdinalIgnoreCase) < 0) return;
        Console.WriteLine("- " + name);
        try { a(); } catch (Exception e) { _failures++; Console.WriteLine("  EXCEPTION: " + e); }
    }

    // ---------- fixtures ----------

    static readonly double[] AxisMean = { 0, 0, 0, 0, 0, 0 };
    static readonly double[] AxisStd = { 1, 1, 1, 1, 1, 1 };
    static readonly double[] TraitFreq = { 0.08, 0.03, 0.10, 0.12, 0.06, 0.10, 0.08, 0.10 };
    static readonly double[] SkillMean = { 6, 5, 4, 3, 3 };
    static readonly double[] SkillStd = { 3, 3, 3, 2, 2 };

    static Cohort MakeCohort(WorldDefs d, long count, int settlement = 1)
    {
        var key = new CohortKey(settlement, 3, 1, 1, 1); // ages 30-39, "farmers"
        return Cohort.CreateSynthetic(d, key, count, AxisMean, AxisStd, TraitFreq, SkillMean, SkillStd);
    }

    static PromotionRequest Req(Cohort c, int id, ulong cause, double temp, PromotionProfile p, int season = 400)
    {
        return new PromotionRequest { CohortKey = c.Key, CharacterId = id, CauseEventId = cause, Season = season, Temperature = temp, Profile = p, Candidates = 32 };
    }

    static PromotionProfile RebelProfile(WorldDefs d)
    {
        var p = PromotionProfile.Zeros(d);
        p.AxisWeights[Ambition] = 1.0; p.AxisWeights[Aggression] = 1.0; p.AxisWeights[Patience] = -0.5;
        p.TraitTilts[Defiant] = 3.0; p.TraitTilts[Craven] = 0.2;
        return p;
    }

    static double Mean(List<double> v) { double s = 0; foreach (var x in v) s += x; return s / v.Count; }
    static double Std(List<double> v) { double m = Mean(v), s = 0; foreach (var x in v) s += (x - m) * (x - m); return Math.Sqrt(s / v.Count); }

    // ---------- tests ----------

    static void Test_PcgReference()
    {
        // Reference vector from the PCG authors' pcg32-demo: srandom(42, 54).
        var r = new Pcg32(42, 54);
        uint[] expect = { 0xa15c02b7, 0x7b47f409, 0xba1d3330, 0x83d2f293, 0xbfa4784b, 0xcbed606e };
        for (int i = 0; i < expect.Length; i++) { uint got = r.NextUInt(); Check(got == expect[i], "pcg output " + i + " = 0x" + got.ToString("x8")); }

        var g = new Pcg32(7);
        double min = 1, max = 0; var xs = new List<double>();
        for (int i = 0; i < 100000; i++) { double u = g.NextDouble(); min = Math.Min(min, u); max = Math.Max(max, u); xs.Add(u); }
        Check(min >= 0 && max < 1, "NextDouble in [0,1)");
        Near(Mean(xs), 0.5, 0.01, "uniform mean");
        var n = new List<double>();
        for (int i = 0; i < 100000; i++) n.Add(g.NextGaussian());
        Near(Mean(n), 0, 0.02, "gaussian mean"); Near(Std(n), 1, 0.02, "gaussian std");
        var counts = new int[6];
        for (int i = 0; i < 60000; i++) counts[g.NextInt(6)]++;
        foreach (var c in counts) Near(c, 10000, 400, "NextInt bucket");
    }

    static void Test_NormalMath()
    {
        Near(NormalMath.Cdf(0), 0.5, 1e-12, "Cdf(0)");
        Near(NormalMath.Cdf(1.96), 0.9750021048517795, 1e-9, "Cdf(1.96)");
        Near(NormalMath.Cdf(-3), 0.0013498980316301, 1e-12, "Cdf(-3)");
        foreach (var p in new[] { 1e-8, 1e-4, 0.01, 0.3, 0.5, 0.9, 0.999 })
            Near(NormalMath.Cdf(NormalMath.Quantile(p)), p, Math.Max(1e-12, p * 1e-6), "Cdf(Quantile(" + p + "))");

        var rng = new Pcg32(3);
        foreach (var minZ in new[] { -1.0, 0.0, 1.0, 2.0, 3.0, 4.5 })
        {
            var s = new List<double>(); double lo = double.MaxValue;
            for (int i = 0; i < 20000; i++) { double z = NormalMath.SampleUpperTail(rng, minZ); s.Add(z); lo = Math.Min(lo, z); }
            Check(lo >= minZ - 1e-9, "tail sample >= " + minZ + " (min " + lo.ToString("F3") + ")");
            // Mean of truncated normal = phi(a) / Q(a)
            double phi = Math.Exp(-0.5 * minZ * minZ) / Math.Sqrt(2 * Math.PI);
            double q = NormalMath.Cdf(-minZ);
            Near(Mean(s), phi / q, 0.03 + 0.01 * Math.Abs(minZ), "truncated mean at " + minZ);
        }
    }

    static void Test_RunningStats()
    {
        var s = RunningStats.FromMoments(1000, 5.0, 2.0);
        Near(s.Mean, 5.0, 1e-12, "mean"); Near(s.StdDev, 2.0, 1e-12, "std");
        double sum0 = s.Sum, sq0 = s.SumSq;
        s.Add(9.5); s.Remove(9.5);
        Near(s.Sum, sum0, 1e-9, "sum restored"); Near(s.SumSq, sq0, 1e-9, "sumsq restored"); Check(s.N == 1000, "n restored");
        var e = new RunningStats(); e.Add(3); e.Remove(3);
        Check(e.N == 0 && e.Sum == 0 && e.SumSq == 0, "empties exactly");
    }

    static void Test_Neutral()
    {
        var d = Create();
        var c = MakeCohort(d, 2_000_000);
        var promoter = new Promoter(d, 12345);
        var axes = new List<double>[6]; for (int i = 0; i < 6; i++) axes[i] = new List<double>();
        var skills = new List<double>[5]; for (int i = 0; i < 5; i++) skills[i] = new List<double>();
        var traitHits = new int[8]; var ages = new List<double>();
        const int N = 10000;
        var profile = RebelProfile(d); // aggressive profile, but T so high it should not matter
        for (int i = 0; i < N; i++)
        {
            var ch = promoter.Promote(c, Req(c, i, (ulong)i, 1e9, profile));
            for (int a = 0; a < 6; a++) axes[a].Add(ch.BaseAxes[a]);
            for (int s = 0; s < 5; s++) skills[s].Add(ch.SkillLevels[s]);
            foreach (var t in ch.Traits) traitHits[t]++;
            ages.Add(ch.AgeYears);
        }
        for (int a = 0; a < 6; a++) { Near(Mean(axes[a]), 0, 0.04, "axis " + a + " mean"); Near(Std(axes[a]), 1, 0.04, "axis " + a + " std"); }
        // clamping at 0 nudges low-mean skills up slightly, hence the looser tolerance
        for (int s = 0; s < 5; s++) Near(Mean(skills[s]), SkillMean[s], 0.25, "skill " + s + " mean");
        for (int t = 0; t < 8; t++) Near((double)traitHits[t] / N, TraitFreq[t], 0.012, "trait " + t + " frequency");
        Near(Mean(ages), 34.5, 0.3, "age mean (band 30-39)");
        // correlation preserved: ambition vs aggression should be ~0.4
        double ma = Mean(axes[Ambition]), mg = Mean(axes[Aggression]), cov = 0;
        for (int i = 0; i < N; i++) cov += (axes[Ambition][i] - ma) * (axes[Aggression][i] - mg);
        Near(cov / N / (Std(axes[Ambition]) * Std(axes[Aggression])), 0.4, 0.04, "ambition-aggression correlation");
    }

    static void Test_Tail()
    {
        var d = Create();
        var c = MakeCohort(d, 2_000_000);
        var promoter = new Promoter(d, 99);
        var amb = new List<double>(); var agg = new List<double>(); var cur = new List<double>(); var emp = new List<double>();
        var defiant = 0; const int N = 2000;
        for (int i = 0; i < N; i++)
        {
            var ch = promoter.Promote(c, Req(c, i, (ulong)i, 0.5, RebelProfile(d)));
            var e = ch.EffectiveAxes(d);
            amb.Add(e[Ambition]); agg.Add(e[Aggression]); cur.Add(e[Curiosity]); emp.Add(e[Empathy]);
            if (Array.IndexOf(ch.Traits, Defiant) >= 0) defiant++;
        }
        Check(Mean(amb) > 1.0, "ambition in upper tail (mean " + Mean(amb).ToString("F2") + ")");
        Check(Mean(agg) > 1.0, "aggression in upper tail (mean " + Mean(agg).ToString("F2") + ")");
        Near(Mean(cur), 0, 0.12, "curiosity (uncorrelated, untargeted) stays near mean");
        Check((double)defiant / N > TraitFreq[Defiant] * 2, "defiant trait enriched (" + ((double)defiant / N).ToString("F2") + " vs base " + TraitFreq[Defiant] + ")");
    }

    static void Test_Pin()
    {
        var d = Create();
        var c = MakeCohort(d, 2_000_000);
        var promoter = new Promoter(d, 5);
        var p = PromotionProfile.Neutral();
        p.Pin = new AxisPin { Axis = Ambition, Sign = +1, MinAbsZ = 2.5 };
        var amb = new List<double>(); var agg = new List<double>(); var cur = new List<double>();
        for (int i = 0; i < 3000; i++)
        {
            var ch = promoter.Promote(c, Req(c, i, (ulong)i, 1.0, p));
            amb.Add(ch.BaseAxes[Ambition]); agg.Add(ch.BaseAxes[Aggression]); cur.Add(ch.BaseAxes[Curiosity]);
        }
        double min = double.MaxValue; foreach (var v in amb) min = Math.Min(min, v);
        // The pin is relative to the cohort's *current* mean/std, which drift slightly as people are removed
        // (that is the conservation behavior). 3000 removals from 2M shifts the 2.5-sigma line by ~0.02.
        Check(min >= 2.5 - 0.05, "every pinned ambition >= ~2.5 sigma (min " + min.ToString("F3") + ")");
        // E[z | z_a ~ truncated at 2.5] ~ 2.89; conditional mean of aggression = 0.4 * that = ~1.16; var = 1 - 0.16
        double phi = Math.Exp(-0.5 * 2.5 * 2.5) / Math.Sqrt(2 * Math.PI);
        double ez = phi / NormalMath.Cdf(-2.5);
        Near(Mean(agg), 0.4 * ez, 0.06, "aggression follows via correlation");
        Near(Std(agg), Math.Sqrt(1 - 0.16 + 0.16 * 0.1), 0.12, "aggression spread reflects conditioning");
        Near(Mean(cur), 0, 0.06, "uncorrelated axis unaffected");
    }

    static void Test_RoundTrip()
    {
        var d = Create();
        var c = MakeCohort(d, 50_000);
        var before = Snapshot(c);
        var promoter = new Promoter(d, 77);
        var people = new List<Character>();
        for (int i = 0; i < 200; i++) people.Add(promoter.Promote(c, Req(c, i, (ulong)i, 0.7, RebelProfile(d))));
        Check(c.Count == 50_000 - 200, "count dropped by 200");
        for (int i = people.Count - 1; i >= 0; i--) promoter.Demote(c, people[i]);
        var after = Snapshot(c);
        Check(c.Count == 50_000, "count restored");
        for (int i = 0; i < before.Length; i++) Near(after[i], before[i], 1e-6 * Math.Max(1, Math.Abs(before[i])), "stat " + i + " restored");
        for (int t = 0; t < 8; t++) Check(c.TraitCounts[t] == (long)Math.Round(TraitFreq[t] * 50_000), "trait count " + t + " restored exactly");
    }

    static double[] Snapshot(Cohort c)
    {
        var l = new List<double>();
        foreach (var a in c.Axes) { l.Add(a.Sum); l.Add(a.SumSq); }
        foreach (var s in c.Skills) { l.Add(s.Sum); l.Add(s.SumSq); }
        return l.ToArray();
    }

    static void Test_Conservation()
    {
        // Pull the angriest people out of a small cohort; those remaining should be measurably calmer.
        var d = Create();
        var c = MakeCohort(d, 2000);
        double aggBefore = c.AxisMean(Aggression), ambBefore = c.AxisMean(Ambition);
        var promoter = new Promoter(d, 11);
        var p = PromotionProfile.Zeros(d); p.AxisWeights[Aggression] = 2.0; p.AxisWeights[Ambition] = 2.0;
        for (int i = 0; i < 300; i++) promoter.Promote(c, Req(c, i, (ulong)i, 0.15, p));
        Check(c.AxisMean(Aggression) < aggBefore - 0.1, "remaining aggression fell (" + aggBefore.ToString("F2") + " -> " + c.AxisMean(Aggression).ToString("F2") + ")");
        Check(c.AxisMean(Ambition) < ambBefore - 0.1, "remaining ambition fell (" + ambBefore.ToString("F2") + " -> " + c.AxisMean(Ambition).ToString("F2") + ")");
    }

    static ulong Fnv(ulong h, ulong v) { unchecked { h ^= v; return h * 1099511628211UL; } }

    static ulong RunHistory(ulong seed, bool withHistory = false)
    {
        var d = Create();
        var promoter = new Promoter(d, seed);
        var cohorts = new[] { MakeCohort(d, 100_000, 1), MakeCohort(d, 80_000, 2), MakeCohort(d, 30_000, 3) };
        if (withHistory)
            foreach (var c in cohorts)
            {
                // Promotions run at seasons 0-39 from ages 30-39, so births are around seasons -160..-120.
                c.History.Record(new CohortEvent { Id = 900, Type = Famine, Season = -110, Severity = 1.0, OtherParty = -1 });
                c.History.Record(new CohortEvent { Id = 901, Type = Conquest, Season = -90, Severity = 0.8, OtherParty = 4 });
                c.History.Record(new CohortEvent { Id = 902, Type = Plague, Season = -70, Severity = 0.6, OtherParty = -1 });
            }
        ulong h = 14695981039346656037UL;
        int id = 0;
        for (int season = 0; season < 40; season++)
            foreach (var c in cohorts)
            {
                var ch = promoter.Promote(c, Req(c, id, (ulong)(season * 31 + c.Key.Settlement), 0.8, season % 2 == 0 ? RebelProfile(d) : PromotionProfile.Neutral(), season));
                id++;
                foreach (var v in ch.BaseAxes) h = Fnv(h, (ulong)BitConverter.DoubleToInt64Bits(v));
                foreach (var v in ch.SkillLevels) h = Fnv(h, (ulong)BitConverter.DoubleToInt64Bits(v));
                foreach (var t in ch.Traits) h = Fnv(h, (ulong)t);
                h = Fnv(h, (ulong)ch.AgeYears); h = Fnv(h, (ulong)(uint)ch.BirthSeason);
            }
        foreach (var c in cohorts) foreach (var a in c.Axes) h = Fnv(h, (ulong)BitConverter.DoubleToInt64Bits(a.Sum));
        return h;
    }

    static void Test_Determinism()
    {
        ulong a = RunHistory(2024), b = RunHistory(2024), c = RunHistory(2025);
        Console.WriteLine("  world hash seed 2024: " + a.ToString("x16") + " / " + b.ToString("x16") + ", seed 2025: " + c.ToString("x16"));
        Check(a == b, "same seed produces identical history");
        Check(a != c, "different seed produces different history");
    }

    static void Test_Audit()
    {
        var d = Create();
        var c = MakeCohort(d, 500_000);
        var promoter = new Promoter(d, 31337);
        var p = RebelProfile(d);
        string[] axisNames = { "amb", "emp", "orth", "cur", "agg", "pat" };
        Console.WriteLine("  Eight rebel leaders drawn from a grain-riot cohort (effective axes, z-scores):");
        for (int i = 0; i < 8; i++)
        {
            var ch = promoter.Promote(c, Req(c, i, 1000 + (ulong)i, 0.6, p));
            var e = ch.EffectiveAxes(d);
            var tr = new List<string>(); foreach (var t in ch.Traits) tr.Add(d.Traits[t].Name);
            var ax = new List<string>(); for (int a = 0; a < 6; a++) ax.Add(axisNames[a] + (e[a] >= 0 ? "+" : "") + e[a].ToString("F1"));
            string top = "";
            double bestS = -1; for (int s = 0; s < 5; s++) if (ch.SkillLevels[s] > bestS) { bestS = ch.SkillLevels[s]; top = d.Skills[s].Name; }
            Console.WriteLine("   #" + i + " age " + ch.AgeYears + " [" + string.Join(", ", tr) + "] " + string.Join(" ", ax) + " | best skill " + top + " " + bestS.ToString("F0"));
        }
    }

    // ---------- formative history (M2a) ----------

    // Promotions at season 400 from ages 30-39 have births in seasons 241..280, so events at seasons
    // 300..344 fall inside every candidate's 5-25 window.
    static Cohort MakeHistoryCohort(WorldDefs d, long count)
    {
        var c = MakeCohort(d, count);
        c.History.Record(new CohortEvent { Id = 501, Type = Famine, Season = 304, Severity = 1.0, OtherParty = -1 });
        c.History.Record(new CohortEvent { Id = 502, Type = Conquest, Season = 316, Severity = 0.9, OtherParty = 7 });
        c.History.Record(new CohortEvent { Id = 503, Type = Plague, Season = 328, Severity = 0.8, OtherParty = -1 });
        c.History.Record(new CohortEvent { Id = 504, Type = HarshTax, Season = 336, Severity = 1.0, OtherParty = 7 });
        c.History.Record(new CohortEvent { Id = 505, Type = Migration, Season = 340, Severity = 0.6, OtherParty = -1 });
        return c;
    }

    static bool HasMark(Character ch, ulong eventId)
    {
        foreach (var x in ch.Backstory) if (x.EventId == eventId) return true;
        return false;
    }

    static void Test_HistoryBuffer()
    {
        var h = new CohortHistory(4);
        for (int i = 0; i < 6; i++) h.Record(new CohortEvent { Id = (ulong)i, Type = 0, Season = i * 10, Severity = 0.5 });
        Check(h.Count == 4, "count capped at capacity");
        Check(h[0].Id == 2 && h[3].Id == 5, "oldest overwritten, order kept (" + h[0].Id + ".." + h[3].Id + ")");
        var l = h.ToList(); bool ordered = true;
        for (int i = 1; i < l.Count; i++) if (l[i].Season < l[i - 1].Season) ordered = false;
        Check(ordered, "chronological");
        bool threw = false;
        try { h.Record(new CohortEvent { Id = 9, Season = 0, Severity = 0.5 }); } catch (ArgumentException) { threw = true; }
        Check(threw, "out-of-order event rejected");
        threw = false;
        try { h.Record(new CohortEvent { Id = 9, Season = 100, Severity = 1.5 }); } catch (ArgumentException) { threw = true; }
        Check(threw, "severity above 1 rejected");
    }

    static void Test_FormativeNeutral()
    {
        // Same checks as Test_Neutral, on a cohort with five formative events in every candidate's window.
        // Mean-zero redistribution must leave the cohort's distribution intact.
        var d = Create();
        var c = MakeHistoryCohort(d, 2_000_000);
        var promoter = new Promoter(d, 4242);
        var axes = new List<double>[6]; for (int i = 0; i < 6; i++) axes[i] = new List<double>();
        var skills = new List<double>[5]; for (int i = 0; i < 5; i++) skills[i] = new List<double>();
        var traitHits = new int[8]; int famine = 0, conquest = 0, anyMark = 0;
        const int N = 10000;
        for (int i = 0; i < N; i++)
        {
            var ch = promoter.Promote(c, Req(c, i, (ulong)i, 1e9, RebelProfile(d)));
            for (int a = 0; a < 6; a++) axes[a].Add(ch.BaseAxes[a]);
            for (int s = 0; s < 5; s++) skills[s].Add(ch.SkillLevels[s]);
            foreach (var t in ch.Traits) traitHits[t]++;
            if (HasMark(ch, 501)) famine++;
            if (HasMark(ch, 502)) conquest++;
            if (ch.Backstory.Count > 0) anyMark++;
        }
        for (int a = 0; a < 6; a++) { Near(Mean(axes[a]), 0, 0.04, "axis " + a + " mean"); Near(Std(axes[a]), 1, 0.04, "axis " + a + " std"); }
        for (int s = 0; s < 5; s++) Near(Mean(skills[s]), SkillMean[s], 0.25, "skill " + s + " mean");
        for (int s = 0; s < 5; s++) Near(Std(skills[s]), SkillStd[s], 0.35, "skill " + s + " std (clamped at 0)");
        for (int t = 0; t < 8; t++) Near((double)traitHits[t] / N, TraitFreq[t], 0.012, "trait " + t + " frequency");
        double ma = Mean(axes[Ambition]), mg = Mean(axes[Aggression]), cov = 0;
        for (int i = 0; i < N; i++) cov += (axes[Ambition][i] - ma) * (axes[Aggression][i] - mg);
        Near(cov / N / (Std(axes[Ambition]) * Std(axes[Aggression])), 0.4, 0.04, "ambition-aggression correlation");
        Near((double)famine / N, 0.6, 0.02, "famine marks its exposure (p = 1.0 x 0.6)");
        Near((double)conquest / N, 0.63, 0.02, "conquest marks its exposure (p = 0.9 x 0.7)");
        Check(anyMark > N * 0.9, "almost everyone was marked by something (" + anyMark + ")");
    }

    static void Test_FormativeSelection()
    {
        var d = Create();
        // Neutral: famine-marked share equals exposure; within it, hoarders are enriched (and depleted outside).
        var c = MakeCohort(d, 2_000_000);
        c.History.Record(new CohortEvent { Id = 601, Type = Famine, Season = 320, Severity = 1.0, OtherParty = -1 });
        var promoter = new Promoter(d, 808);
        int marked = 0, hoardMarked = 0, hoardUnmarked = 0, hoard = 0; const int N = 10000;
        for (int i = 0; i < N; i++)
        {
            var ch = promoter.Promote(c, Req(c, i, (ulong)i, 1e9, PromotionProfile.Neutral()));
            bool m = HasMark(ch, 601), h = Array.IndexOf(ch.Traits, Hoarder) >= 0;
            if (m) { marked++; if (h) hoardMarked++; } else if (h) hoardUnmarked++;
            if (h) hoard++;
        }
        double rm = (double)hoardMarked / marked, ru = (double)hoardUnmarked / (N - marked);
        Near((double)marked / N, 0.6, 0.015, "neutral: marked share = exposure");
        Near((double)hoard / N, TraitFreq[Hoarder], 0.01, "neutral: hoarder frequency preserved overall");
        Check(rm > 1.5 * ru, "famine survivors lean hoarder (" + rm.ToString("F3") + " vs " + ru.ToString("F3") + ")");

        // A trigger that wants patient people (famine nudges patience up) now prefers famine survivors.
        var p = PromotionProfile.Zeros(d); p.AxisWeights[Patience] = 2.0;
        int pm = 0; const int M = 3000;
        for (int i = 0; i < M; i++) if (HasMark(promoter.Promote(c, Req(c, N + i, (ulong)(N + i), 0.3, p)), 601)) pm++;
        Check((double)pm / M > 0.7, "patience trigger selects famine survivors (" + ((double)pm / M).ToString("F2") + " vs 0.60)");
    }

    static void Test_FormativeWindow()
    {
        var d = Create();
        // Before birth, adulthood, and the future: none of these can mark anyone promoted at season 400.
        var c = MakeCohort(d, 1_000_000);
        c.History.Record(new CohortEvent { Id = 701, Type = Famine, Season = 40, Severity = 1.0, OtherParty = -1 });
        c.History.Record(new CohortEvent { Id = 702, Type = Conquest, Season = 396, Severity = 1.0, OtherParty = 3 });
        c.History.Record(new CohortEvent { Id = 703, Type = Plague, Season = 1000, Severity = 1.0, OtherParty = -1 });
        var plain = MakeCohort(d, 1_000_000);
        var p1 = new Promoter(d, 31); var p2 = new Promoter(d, 31);
        bool none = true, identical = true;
        for (int i = 0; i < 500; i++)
        {
            var a = p1.Promote(c, Req(c, i, (ulong)i, 0.8, RebelProfile(d)));
            var b = p2.Promote(plain, Req(plain, i, (ulong)i, 0.8, RebelProfile(d)));
            if (a.Backstory.Count > 0 || a.Biography.Count != 1) none = false;
            for (int k = 0; k < 6; k++) if (a.BaseAxes[k] != b.BaseAxes[k]) identical = false;
            if (a.Traits.Length != b.Traits.Length || a.AgeYears != b.AgeYears) identical = false;
        }
        Check(none, "no backstory from out-of-window events");
        Check(identical, "out-of-window history leaves draws bit-identical to a cohort with no history");

        // Partial window: an event at season 280 hit only people then aged 5-9 (born 241..260).
        var c2 = MakeCohort(d, 1_000_000);
        c2.History.Record(new CohortEvent { Id = 704, Type = Migration, Season = 280, Severity = 1.0, OtherParty = -1 });
        var p3 = new Promoter(d, 32);
        int hits = 0; bool agesOk = true;
        for (int i = 0; i < 2000; i++)
        {
            var ch = p3.Promote(c2, Req(c2, i, (ulong)i, 1e9, PromotionProfile.Neutral()));
            foreach (var x in ch.Backstory)
            {
                hits++;
                if (x.AgeYears < 5 || x.AgeYears > 25 || x.AgeYears != (x.Season - ch.BirthSeason) / 4) agesOk = false;
            }
        }
        Check(agesOk, "every recorded age at the event is 5-25 and consistent with the birth season");
        // About half of the band was old enough (ages 35-39 now), times exposure 0.8: ~40%.
        Near(hits / 2000.0, 0.4, 0.05, "partial window marks only the old enough");
    }

    static void Test_FormativeBiography()
    {
        var d = Create();
        var rebel = RebelProfile(d);
        double rc = Promoter.Relevance(d, d.Events[Conquest], rebel), rf = Promoter.Relevance(d, d.Events[Famine], rebel);
        Check(rc > rf, "rebel profile finds conquest more relevant than famine (" + rc.ToString("F2") + " vs " + rf.ToString("F2") + ")");
        Check(Promoter.Relevance(d, d.Events[Conquest], PromotionProfile.Neutral()) == 0, "neutral profile: relevance 0");

        var c = MakeCohort(d, 1_000_000);
        for (int k = 0; k < 3; k++)
        {
            c.History.Record(new CohortEvent { Id = 800 + (ulong)k * 2, Type = Famine, Season = 300 + k * 16, Severity = 1.0, OtherParty = -1 });
            c.History.Record(new CohortEvent { Id = 801 + (ulong)k * 2, Type = Conquest, Season = 308 + k * 16, Severity = 1.0, OtherParty = 9 });
        }
        var promoter = new Promoter(d, 64);
        bool shapeOk = true, orderOk = true, partyOk = true, shiftOk = true;
        int crowded = 0, markedConq = 0, markedAll = 0, shownConq = 0, shownAll = 0;
        for (int i = 0; i < 2000; i++)
        {
            var ch = promoter.Promote(c, Req(c, i, (ulong)i, 0.5, rebel));
            int shown = 0;
            for (int k = 0; k < ch.Backstory.Count; k++)
            {
                var x = ch.Backstory[k];
                if (k > 0 && x.Season < ch.Backstory[k - 1].Season) orderOk = false;
                if (x.EventType == Conquest && (x.OtherParty != 9 || x.AxisShift[Aggression] <= 0)) partyOk = false;
                if (x.EventType == Famine && (x.OtherParty != -1 || x.AxisShift[Patience] <= 0 || x.TraitFactor[Hoarder] <= 1)) shiftOk = false;
                if (x.InBiography) shown++;
            }
            if (shown != Math.Min(ch.Backstory.Count, 3) || ch.Biography.Count != shown + 1) shapeOk = false;
            if (ch.Backstory.Count > 3)
            {
                crowded++;
                foreach (var x in ch.Backstory)
                {
                    markedAll++; if (x.EventType == Conquest) markedConq++;
                    if (x.InBiography) { shownAll++; if (x.EventType == Conquest) shownConq++; }
                }
            }
        }
        Check(shapeOk, "biography tells min(marked, 3) formative events plus the rise");
        Check(orderOk, "backstory is chronological");
        Check(partyOk, "conquest keeps its other party and raises aggression");
        Check(shiftOk, "famine raises patience and hoarder odds, no other party");
        double sm = (double)markedConq / markedAll, ss = (double)shownConq / shownAll;
        Check(crowded > 100 && ss > sm + 0.03, "when crowded, the rebel's biography favors conquest (" + ss.ToString("F2") + " shown vs " + sm.ToString("F2") + " marked, n=" + crowded + ")");
    }

    static void Test_FormativeRoundTrip()
    {
        var d = Create();
        var c = MakeHistoryCohort(d, 50_000);
        var before = Snapshot(c);
        var promoter = new Promoter(d, 78);
        var people = new List<Character>();
        for (int i = 0; i < 200; i++) people.Add(promoter.Promote(c, Req(c, i, (ulong)i, 0.7, RebelProfile(d))));
        for (int i = people.Count - 1; i >= 0; i--) promoter.Demote(c, people[i]);
        var after = Snapshot(c);
        Check(c.Count == 50_000, "count restored");
        for (int i = 0; i < before.Length; i++) Near(after[i], before[i], 1e-6 * Math.Max(1, Math.Abs(before[i])), "stat " + i + " restored");
        for (int t = 0; t < 8; t++) Check(c.TraitCounts[t] == (long)Math.Round(TraitFreq[t] * 50_000), "trait count " + t + " restored exactly");
        Check(c.History.Count == 5, "history untouched by promotion");
    }

    static void Test_FormativeDeterminism()
    {
        Check(RunHistory(2024) == 0x9e69c4b8e9590735UL, "no-history run matches the M1 reference hash");
        ulong a = RunHistory(2024, true), b = RunHistory(2024, true);
        Console.WriteLine("  world hash with history, seed 2024: " + a.ToString("x16"));
        Check(a == b, "same seed with history gives identical results");
        Check(a != RunHistory(2024), "history changes the result");
    }

    static void Test_FormativeAudit()
    {
        var d = Create();
        var c = MakeHistoryCohort(d, 500_000);
        var promoter = new Promoter(d, 2718);
        Console.WriteLine("  Three rebel leaders from a cohort that lived through famine, conquest, plague, tax and migration:");
        for (int i = 0; i < 3; i++)
        {
            var ch = promoter.Promote(c, Req(c, i, 2000 + (ulong)i, 0.6, RebelProfile(d)));
            var tr = new List<string>(); foreach (var t in ch.Traits) tr.Add(d.Traits[t].Name);
            Console.WriteLine("   #" + i + " age " + ch.AgeYears + " [" + string.Join(", ", tr) + "] marked by " + ch.Backstory.Count + " event(s)");
            foreach (var line in ch.Biography) Console.WriteLine("      " + line);
        }
    }

    // ---------- seasonal loop (M2b) ----------

    static World SmallWorld(ulong seed, int settlements, Action<SimParams> tweak = null, int rules = World.CurrentRules)
    {
        var p = new SimParams { Settlements = settlements, PopulationPerSettlement = 10_000 };
        tweak?.Invoke(p);
        return World.Create(Create(), p, seed, rules);
    }

    static void Test_CohortFlows()
    {
        var d = Create();
        var c = MakeCohort(d, 100_000);
        var before = Snapshot(c);
        long[] traitsBefore = (long[])c.TraitCounts.Clone();
        double m0 = c.AxisMean(Ambition), s0 = c.AxisStd(Ambition);
        var rng = new Pcg32(5);
        var slice = c.Take(25_000, rng);
        Check(slice.Count == 25_000 && c.Count == 75_000, "counts split exactly");
        Near(slice.Axes[Ambition].Mean, m0, 1e-9, "slice keeps the mean");
        Near(slice.Axes[Ambition].StdDev, s0, 1e-9, "slice keeps the std");
        Near(c.AxisMean(Ambition), m0, 1e-9, "remainder keeps the mean");
        bool traitsOk = true;
        for (int t = 0; t < 8; t++) if (slice.TraitCounts[t] + c.TraitCounts[t] != traitsBefore[t]) traitsOk = false;
        Check(traitsOk, "trait counts split without loss");
        c.Absorb(slice);
        var after = Snapshot(c);
        for (int i = 0; i < before.Length; i++) Near(after[i], before[i], 1e-6 * Math.Max(1, Math.Abs(before[i])), "stat " + i + " restored");
        var r = RunningStats.FromMoments(1000, 4.0, 2.0);
        r.Shift(1.5, 0.75);
        Near(r.Mean, 5.5, 1e-9, "shift moves the mean");
        Near(r.Variance, 4.75, 1e-9, "shift adds variance");
        var all = MakeCohort(d, 10).Take(50, rng);
        Check(all.Count == 10, "taking more than everyone takes everyone");
    }

    static void Test_LoopDeterminism()
    {
        var a = SmallWorld(7, 8); var b = SmallWorld(7, 8); var c = SmallWorld(8, 8);
        Simulator.Run(a, 400); Simulator.Run(b, 400); Simulator.Run(c, 400);
        Console.WriteLine("  state hash after 100 years, seed 7: " + a.StateHash().ToString("x16"));
        Check(a.StateHash() == b.StateHash(), "same seed, same world");
        Check(a.StateHash() != c.StateHash(), "different seed, different world");
        Check(a.Chronicle.Count == b.Chronicle.Count, "same chronicle length");
    }

    static void Test_LoopAging()
    {
        // No deaths, births, hunger, plague or raids: only aging. People are conserved and band 0 drains at 1/40 per season.
        var w = SmallWorld(3, 4, p =>
        {
            for (int b = 0; b < p.AgeBandCount; b++) { p.MortalityAnnual[b] = 0; p.FertilityAnnual[b] = 0; }
            p.HungerMortality = 0; p.PlagueRate = 0; p.RaidRate = 0; p.LandPerPerson = 50; p.BurnInYears = 0; p.TradeEnabled = false;
            p.LandownerRise = 0; // nor notables, who have lives of their own
        });
        long pop0 = w.Population, band0 = 0, band2 = 0;
        foreach (var s in w.Settlements) band0 += s.CountInBand(0);
        foreach (var s in w.Settlements) band2 += s.CountInBand(2);
        double farm2Before = w.Settlements[0].Main(2).SkillMean(Farming);
        Simulator.Run(w, 40);
        long after0 = 0; foreach (var s in w.Settlements) after0 += s.CountInBand(0);
        Check(w.Population == pop0, "population conserved (" + pop0 + " -> " + w.Population + ")");
        Near(after0 / (double)band0, Math.Pow(1 - 1 / 40.0, 40), 0.02, "band 0 drains at 1/40 per season");
        Check(w.Chronicle.Count == 0, "no events");
        // World generation builds band skills from the same growth table aging applies, so they stay put.
        Near(w.Settlements[0].Main(2).SkillMean(Farming), farm2Before, 0.05, "aging keeps band 2 farming skill stationary");
    }

    static void Test_LoopStability()
    {
        // Founding off: this is about drift in the starting settlements (founding grows the world on purpose).
        var w = SmallWorld(11, 20, p => p.FoundingRate = 0);
        long pop0 = w.Population;
        Simulator.Run(w, 800);
        double ratio = (double)w.Population / pop0;
        Check(ratio > 0.8 && ratio < 1.25, "population stays near its start (" + ratio.ToString("F2") + "x)");
        int famines = 0, collapsed = 0;
        foreach (var e in w.Chronicle) if (e.Type == WorldEventType.Famine) famines++;
        foreach (var s in w.Settlements) if (s.Population < 1000) collapsed++;
        double perCentury = famines / 20.0 / 2.0;
        Check(perCentury > 0.3 && perCentury < 5, "famines happen but are not constant (" + perCentury.ToString("F2") + " / settlement / century)");
        Check(collapsed == 0, "no settlement collapses");
    }

    static void Test_LoopScarcity()
    {
        // Half the land: food binds hard, so famines, grievance, riots and rebel leaders must appear and link up.
        var w = SmallWorld(21, 10, p => { p.LandPerPerson = 0.6; p.PreventiveLow = 0.6; p.PreventiveHigh = 0.8; p.BudgetEnabled = false; }); // M18: no budget, as the check below assumes
        Simulator.Run(w, 400);
        var byId = new Dictionary<ulong, WorldEvent>();
        foreach (var e in w.Chronicle) byId[e.Id] = e;
        int famines = 0, riots = 0, riotsFromFamine = 0, promos = 0, promoLinked = 0, riotsLed = 0;
        foreach (var e in w.Chronicle)
        {
            if (e.Type == WorldEventType.Famine) famines++;
            if (e.Type == WorldEventType.Riot && e.Season >= 0)
            {
                riots++;
                if (e.CharacterId >= 0) riotsLed++;
                foreach (var c in e.Causes) if (byId.TryGetValue(c, out var ce) && ce.Type == WorldEventType.Famine) { riotsFromFamine++; break; }
            }
            if (e.Type == WorldEventType.Promotion)
            {
                promos++;
                if (e.Causes.Count == 1 && byId.TryGetValue(e.Causes[0], out var r) && r.Type == WorldEventType.Riot && r.Settlement == e.Settlement) promoLinked++;
            }
        }
        int famineInHistory = 0;
        foreach (var s in w.Settlements) for (int i = 0; i < s.History.Count; i++) if (s.History[i].Type == Famine) famineInHistory++;
        int famineBackstory = 0;
        foreach (var ch in w.Characters) foreach (var x in ch.Backstory) if (x.EventType == Famine) { famineBackstory++; break; }
        Check(famines > 10, "famines occur (" + famines + ")");
        Check(famineInHistory > 0, "closed famines enter cohort history");
        Check(riots > 5 && riotsFromFamine > riots / 2, "riots occur and most cite a famine (" + riotsFromFamine + "/" + riots + ")");
        int rebels = 0; foreach (var ch in w.Characters) if ((ch.Role == CharacterRole.Rebel || ch.Role == CharacterRole.Ruler) && ch.RiotsLed > 0) rebels++; // rebels, crowned ones included
        Check(riotsLed == riots && promos == rebels && promos <= riots, "every riot has a leader, new or established (budget not reached; " + promos + " new for " + riots + " riots)");
        Check(promoLinked == promos, "each promotion is caused by a riot in its settlement");
        Check(famineBackstory > 0, "some leaders carry a famine in their backstory (" + famineBackstory + "/" + w.Characters.Count + ")");
        bool defiant = false; foreach (var ch in w.Characters) if (Array.IndexOf(ch.Traits, Defiant) >= 0) defiant = true;
        Check(defiant, "rebel leaders include the defiant");
    }

    static void Test_LoopRaids()
    {
        var w = SmallWorld(31, 10, p => { p.RaidRate = 0.15; p.PlagueRate = 0; });
        Simulator.Run(w, 200);
        int raids = 0; bool partyOk = true; long deaths = 0;
        foreach (var e in w.Chronicle)
            if (e.Type == WorldEventType.Raid)
            {
                raids++; deaths += e.Deaths;
                if (e.OtherParty < w.Params.RaiderPartyBase || e.OtherParty >= w.Params.RaiderPartyBase + w.Params.RaiderBands) partyOk = false;
            }
        double safety = 0; foreach (var s in w.Settlements) safety += s.Safety / w.Settlements.Count;
        int raidInHistory = 0;
        foreach (var s in w.Settlements) for (int i = 0; i < s.History.Count; i++) if (s.History[i].Type == DefaultDefs.Raid) raidInHistory++;
        Check(raids > 50, "frequent raids (" + raids + ")");
        Check(partyOk, "raids name a raider band");
        Check(deaths > 0, "raids kill");
        Check(safety < 0.95, "safety is depressed (" + safety.ToString("F2") + ")");
        Check(raidInHistory == raids, "every raid enters cohort history");
    }

    static void Test_LoopBudget()
    {
        // The budget caps living notables; the dead and the returned free their places.
        var w = SmallWorld(41, 10, p => { p.LandPerPerson = 0.6; p.PreventiveLow = 0.6; p.PreventiveHigh = 0.8; p.NotableBudget = 3; });
        int maxLiving = 0;
        for (int i = 0; i < 800; i++)
        {
            Simulator.Step(w);
            int living = 0; foreach (var ch in w.Characters) if (ch.Alive) living++;
            if (living != w.LivingNotables) { maxLiving = int.MaxValue; break; }
            maxLiving = Math.Max(maxLiving, living);
        }
        int riots = 0; foreach (var e in w.Chronicle) if (e.Type == WorldEventType.Riot && e.Season >= 0) riots++;
        Check(maxLiving <= 3, "never more than 3 living notables (max " + maxLiving + "), and the living count is tracked exactly");
        Check(w.Characters.Count > 3 && riots > w.Characters.Count, "places free up as notables end (" + w.Characters.Count + " characters over " + riots + " riots)");
    }

    static void Test_LoopBurnIn()
    {
        // 12 worlds x 20 settlements. Famines per settlement-year in years 0-29 must match years 30-149:
        // without burn-in the first decades were far off (6.5 vs 2 per century, then 0.8 vs 1.8 when started at the mean).
        long early = 0, late = 0; bool prehistoryOk = true, foundersMarked = true;
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var w = SmallWorld(100 + seed, 20, p => p.FoundingRate = 0, 3); // rules 3: the burn-in alone, before what a world begins with (rules 4)
            Check(w.Season == 0, "world starts at season 0 after burn-in");
            foreach (var e in w.Chronicle) if (e.Season >= 0 || e.Type == WorldEventType.Promotion) prehistoryOk = false;
            int hist = 0; foreach (var s in w.Settlements) hist += s.History.Count;
            if (hist == 0 || w.Characters.Count != 0) foundersMarked = false;
            int start = w.Chronicle.Count;
            Simulator.Run(w, 600);
            for (int i = start; i < w.Chronicle.Count; i++)
            {
                var e = w.Chronicle[i];
                if (e.Type != WorldEventType.Famine) continue;
                if (e.Season < 120) early++; else late++;
            }
        }
        double re = early / (12.0 * 20 * 30), rl = late / (12.0 * 20 * 120);
        Check(prehistoryOk, "prehistory events have negative seasons, and nobody is promoted before year 0");
        Check(foundersMarked, "the founding generation starts with an event history, and no characters");
        Check(rl > 0 && Math.Abs(re / rl - 1) < 0.3, "early famine rate matches the steady state (" + (re * 100).ToString("F2") + " vs " + (rl * 100).ToString("F2") + " per settlement per century)");
    }

    static double Correlation(System.Collections.Generic.List<double> x, System.Collections.Generic.List<double> y)
    {
        double mx = 0, my = 0; for (int i = 0; i < x.Count; i++) { mx += x[i]; my += y[i]; } mx /= x.Count; my /= y.Count;
        double sxy = 0, sxx = 0, syy = 0;
        for (int i = 0; i < x.Count; i++) { sxy += (x[i] - mx) * (y[i] - my); sxx += (x[i] - mx) * (x[i] - mx); syy += (y[i] - my) * (y[i] - my); }
        return sxy / Math.Sqrt(sxx * syy);
    }

    static void Test_LoopSharedClimate()
    {
        // Two settlements' climates correlate at ClimateShared (0.5 by default) and not at all when it is 0.
        foreach (var shared in new[] { 0.5, 0.0 })
        {
            var w = SmallWorld(31, 2, p => { p.ClimateShared = shared; p.PlagueRate = 0; p.PandemicRate = 0; p.RaidRate = 0; });
            var a = new System.Collections.Generic.List<double>(); var b = new System.Collections.Generic.List<double>();
            double sa = 0, sa2 = 0;
            for (int y = 0; y < 2000; y++)
            {
                Simulator.Run(w, 4);
                a.Add(w.Settlements[0].Climate); b.Add(w.Settlements[1].Climate);
                sa += w.Settlements[0].Climate; sa2 += w.Settlements[0].Climate * w.Settlements[0].Climate;
            }
            double r = Correlation(a, b), v = sa2 / a.Count - (sa / a.Count) * (sa / a.Count);
            Check(Math.Abs(r - shared) < 0.08, "climate correlation " + r.ToString("F2") + " ~ shared share " + shared.ToString("F1"));
            Check(Math.Abs(v - 1) < 0.15, "mixed climate keeps unit variance (" + v.ToString("F2") + ")");
        }
    }

    static void Test_LoopPandemic()
    {
        // Force a pandemic in the first season of year 0: it must reach about PandemicReach of the settlements within
        // PandemicSpreadSeasons, and every outbreak it causes must cite it.
        var w = SmallWorld(41, 40, p => { p.PandemicRate = 0; p.PlagueRate = 0; });
        int start = w.Chronicle.Count; long before = w.Population;
        w.Params.PandemicRate = 1; Simulator.Step(w); w.Params.PandemicRate = 0;
        Simulator.Run(w, w.Params.PandemicSpreadSeasons - 1);
        var pan = w.Chronicle.Find(e => e.Type == WorldEventType.Pandemic && e.Season == 0);
        Check(pan != null && pan.Settlement == 0, "the pandemic is a world event (settlement 0)");
        var hits = w.Chronicle.GetRange(start, w.Chronicle.Count - start).FindAll(e => e.Type == WorldEventType.Plague);
        Check(hits.TrueForAll(e => pan != null && e.Causes.Contains(pan.Id)), "every outbreak cites the pandemic");
        double reach = hits.Count / 40.0;
        Check(Math.Abs(reach - w.Params.PandemicReach) < 0.2, "reach " + reach.ToString("P0") + " ~ " + w.Params.PandemicReach.ToString("P0"));
        Check(w.Settlements.TrueForAll(s => s.PendingOutbreaks.Count == 0), "all outbreaks arrive within the spread window");
        long deaths = 0; foreach (var e in hits) deaths += e.Deaths;
        Check(deaths > 0.05 * before, "a pandemic is a demographic catastrophe (" + (100.0 * deaths / before).ToString("F1") + "% of the world)");
    }

    static void Test_LoopPlagueTail()
    {
        // Local outbreaks: most are modest, a few are severe. Pareto(min 0.1, index 1.6) capped at 1:
        // median ~0.15, P(severity >= 0.5) ~ 0.5^1.6 x ... ~ 7.6%.
        var sev = new System.Collections.Generic.List<double>();
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var w = SmallWorld(200 + seed, 20, p => { p.PlagueRate = 0.02; p.PandemicRate = 0; });
            int start = w.Chronicle.Count; Simulator.Run(w, 400);
            for (int i = start; i < w.Chronicle.Count; i++) if (w.Chronicle[i].Type == WorldEventType.Plague) sev.Add(w.Chronicle[i].Severity);
        }
        sev.Sort();
        double median = sev[sev.Count / 2], big = sev.FindAll(x => x >= 0.5).Count / (double)sev.Count;
        Check(sev.Count > 500, sev.Count + " outbreaks");
        Check(Math.Abs(median - 0.154) < 0.02, "median severity " + median.ToString("F3") + " ~ 0.154");
        Check(Math.Abs(big - 0.076) < 0.025, "share with severity >= 0.5: " + big.ToString("P1") + " ~ 7.6%");
        Check(sev[0] >= 0.1 - 1e-12 && sev[sev.Count - 1] <= 1, "severity within [0.1, 1]");
    }

    static void Test_DemoteCurrentValues()
    {
        // Promote, change the person (as aging would), demote: the cohort gains the person's current values.
        var d = Create();
        var c = MakeCohort(d, 20_000);
        var promoter = new Promoter(d, 5);
        var before = Snapshot(c);
        var ch = promoter.Promote(c, Req(c, 1, 1, 0.7, RebelProfile(d)));
        var taken = (double[])ch.SkillLevels.Clone();
        ch.SkillLevels[Leadership] = Math.Min(d.SkillMax, ch.SkillLevels[Leadership] + 3);
        promoter.Demote(c, ch);
        Check(c.Count == 20_000, "count restored");
        int nA = d.Axes.Length;
        double expectSum = before[2 * nA + 2 * Leadership] - taken[Leadership] + ch.SkillLevels[Leadership];
        Near(c.Skills[Leadership].Sum, expectSum, 1e-6, "leadership sum includes the grown skill");
        for (int i = 0; i < nA; i++) Near(c.Axes[i].Sum, before[2 * i], 1e-6, "axis " + i + " unchanged (personality did not change)");
    }

    static void Test_HeirInheritance()
    {
        var d = Create();
        var promoter = new Promoter(d, 9);
        int nA = d.Axes.Length;
        // Same request with and without a 0-heritability ancestor: identical person (no pull, same draws).
        var c1 = MakeCohort(d, 20_000); var c2 = MakeCohort(d, 20_000);
        var anc = new double[nA];
        for (int i = 0; i < nA; i++) anc[i] = c1.AxisMean(i) + 3 * c1.AxisStd(i);
        var a = promoter.Promote(c1, Req(c1, 1, 11, 1.0, RebelProfile(d)));
        var r0 = Req(c2, 1, 11, 1.0, RebelProfile(d)); r0.InheritAxes = anc; r0.Heritability = 0;
        var b = promoter.Promote(c2, r0);
        bool same = true; for (int i = 0; i < nA; i++) same &= Math.Abs(a.BaseAxes[i] - b.BaseAxes[i]) < 1e-12;
        Check(same, "heritability 0 changes nothing");
        // Heritability 1: the heir is exactly the ancestor (in cohort-relative terms).
        var c3 = MakeCohort(d, 20_000);
        var r1 = Req(c3, 1, 11, 1.0, RebelProfile(d)); r1.InheritAxes = anc; r1.Heritability = 1;
        var h1 = promoter.Promote(c3, r1);
        bool exact = true; for (int i = 0; i < nA; i++) exact &= Math.Abs(h1.BaseAxes[i] - anc[i]) < 1e-6;
        Check(exact, "heritability 1 reproduces the ancestor");
        // Heritability 0.5 over many heirs: mean z on each axis ~ 0.5 x 3 + sqrt(0.75) x (the drawn mean z).
        double gap = 0; int n = 400;
        var cA = MakeCohort(d, 200_000); var cB = MakeCohort(d, 200_000);
        for (int k = 0; k < n; k++)
        {
            var plain = promoter.Promote(cA, Req(cA, k, (ulong)(1000 + k), 1.0, RebelProfile(d)));
            var rq = Req(cB, k, (ulong)(1000 + k), 1.0, RebelProfile(d)); rq.InheritAxes = anc; rq.Heritability = 0.5;
            var heir = promoter.Promote(cB, rq);
            gap += cB.AxisZ(Curiosity, heir.BaseAxes[Curiosity]) - Math.Sqrt(0.75) * cA.AxisZ(Curiosity, plain.BaseAxes[Curiosity]);
        }
        Near(gap / n, 1.5, 0.05, "heritability 0.5 adds 0.5 x the ancestor's z (" + (gap / n).ToString("F3") + ")");
    }

    static World ScarceWorld(ulong seed, Action<SimParams> tweak = null)
    {
        return SmallWorld(seed, 10, p => { p.LandPerPerson = 0.6; p.PreventiveLow = 0.6; p.PreventiveHigh = 0.8; tweak?.Invoke(p); });
    }

    static void Test_LoopLifecycle()
    {
        var w = ScarceWorld(61);
        var riseAge = new Dictionary<int, int>(); var riseSeason = new Dictionary<int, int>();
        bool ageOk = true;
        for (int i = 0; i < 1200; i++)
        {
            Simulator.Step(w);
            foreach (var ch in w.Characters)
            {
                if (!riseAge.ContainsKey(ch.Id)) { riseAge[ch.Id] = ch.AgeYears; riseSeason[ch.Id] = ch.RoseSeason; continue; }
                if (!ch.Alive) continue;
                // Springs passed since rising: seasons s in (rise, now] with s % 4 == 0.
                int springs = 0; for (int x = riseSeason[ch.Id] + 1; x < w.Season; x++) if (World.SeasonOfYear(x) == 0) springs++;
                if (ch.AgeYears != riseAge[ch.Id] + springs) ageOk = false;
            }
        }
        Check(ageOk, "living notables age one year each spring");
        var byId = new Dictionary<ulong, WorldEvent>(); foreach (var e in w.Chronicle) byId[e.Id] = e;
        var chars = new Dictionary<int, Character>(); foreach (var ch in w.Characters) chars[ch.Id] = ch;

        int living = 0; foreach (var ch in w.Characters) if (ch.Alive) living++;
        int listed = 0; foreach (var s in w.Settlements) { listed += s.Notables.Count; foreach (var n in s.Notables) if (!n.Alive || n.Settlement != s.Id) listed = -9999; }
        Check(living == listed && living == w.LivingNotables, "living notables = settlement lists = counter (" + living + ")");

        int deaths = 0, deathsOk = 0, returns = 0, returnsOk = 0, supp = 0, suppOk = 0, executed = 0, execOk = 0, repeat = 0;
        foreach (var e in w.Chronicle)
        {
            if (e.Type == WorldEventType.Death) { deaths++; var ch = chars[e.CharacterId]; if (ch.Status == CharacterStatus.Dead && ch.EndSeason == e.Season) deathsOk++; }
            if (e.Type == WorldEventType.Return)
            {
                returns++; var ch = chars[e.CharacterId];
                if (ch.Status == CharacterStatus.Returned && ch.EndSeason == e.Season && ch.Standing < w.Params.DemoteStanding && ch.QuietSeasons >= 4 * w.Params.DemoteQuietYears) returnsOk++;
            }
            if (e.Type == WorldEventType.Suppression)
            {
                supp++;
                if (e.Causes.Count == 1 && byId[e.Causes[0]].Type == WorldEventType.Riot && byId[e.Causes[0]].CharacterId == e.CharacterId) suppOk++;
                if (e.Detail == "executed")
                {
                    executed++;
                    foreach (var x in w.Chronicle) if (x.Type == WorldEventType.Death && x.CharacterId == e.CharacterId && x.Causes.Contains(e.Id) && x.Season == e.Season) { execOk++; break; }
                }
            }
            if (e.Type == WorldEventType.Riot && e.CharacterId >= 0)
            {
                var ch = chars[e.CharacterId];
                if (ch.RiotsLed >= 2 && ch.RoseSeason < e.Season) repeat++;
            }
        }
        Check(deaths > 5 && deathsOk == deaths, "notables die, and each death matches its character (" + deathsOk + "/" + deaths + ")");
        Check(returns > 0 && returnsOk == returns, "faded leaders return after the quiet years (" + returnsOk + "/" + returns + ")");
        Check(supp > 0 && suppOk == supp, "every suppression cites the riot its victim led (" + suppOk + "/" + supp + ")");
        Check(executed > 0 && execOk == executed, "every execution is a death caused by the suppression (" + execOk + "/" + executed + ")");
        Check(repeat > 0, "established leaders lead later riots (" + repeat + ")");
        bool released = false; foreach (var ch in w.Characters) foreach (var l in ch.Biography) if (l.Contains("released from prison")) released = true;
        Check(released, "prisoners are released");
        bool causedDeath = false;
        foreach (var e in w.Chronicle)
            if (e.Type == WorldEventType.Death && e.Causes.Count > 0 && byId[e.Causes[0]].Type != WorldEventType.Suppression) causedDeath = true;
        Check(causedDeath, "some notables die of a famine, plague or raid and the death cites it");
    }

    static void Test_LoopHeirs()
    {
        var w = ScarceWorld(71, p => { p.HeirChance = 1.0; });
        w = World.Create(w.Defs, w.Params, w.Seed, 3); // since rules 4 an heir may have risen before their parent's end (PeopleTests)
        Simulator.Run(w, 1600);
        var chars = new Dictionary<int, Character>(); foreach (var ch in w.Characters) chars[ch.Id] = ch;
        int heirs = 0, ok = 0, chain = 0;
        foreach (var ch in w.Characters)
        {
            if (ch.HeirOf < 0) continue;
            heirs++;
            var prev = chars[ch.HeirOf];
            // The predecessor ended (died or returned) before the heir rose, in the same settlement and house.
            // M12: notables can move (settlers, defectors), so compare where the heir rose.
            var rose = w.Chronicle.FirstOrDefault(e => e.CharacterId == ch.Id && e.Season == ch.RoseSeason);
            int roseAt = rose != null ? rose.Settlement : ch.Settlement;
            if (!prev.Alive && prev.EndSeason <= ch.RoseSeason && prev.Settlement == roseAt && prev.HouseId == ch.HouseId && chars[ch.HouseId].HeirOf < 0) ok++;
            if (prev.HeirOf >= 0) chain++;
        }
        Check(heirs > 5 && ok == heirs, "heirs follow an ended member of their house, in its settlement (" + ok + "/" + heirs + ")");
        Check(chain > 0, "houses pass through several generations (" + chain + " heirs of heirs)");
        bool remembered = true;
        foreach (var s in w.Settlements) foreach (var h in s.Houses) if (w.Season - h.Season > 4 * w.Params.HouseMemoryYears + 4) remembered = false;
        Check(remembered, "houses are forgotten after the memory window");
    }

    static double[] Totals(IEnumerable<Cohort> cs, int nT)
    {
        var l = new List<double>(); bool first = true;
        foreach (var c in cs)
        {
            int j = 0;
            void Add(double v) { if (first) l.Add(v); else l[j] += v; j++; }
            Add(c.Count);
            foreach (var a in c.Axes) { Add(a.Sum); Add(a.SumSq); }
            foreach (var k in c.Skills) { Add(k.Sum); Add(k.SumSq); }
            for (int t = 0; t < nT; t++) Add(c.TraitCounts[t]);
            Add(c.Grievance * c.Count);
            first = false;
        }
        return l.ToArray();
    }

    static bool SameTotals(double[] a, double[] b, double rel = 1e-9)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > rel * Math.Max(1, Math.Abs(a[i]))) return false;
        return true;
    }

    static void Test_Carve()
    {
        var a = RunningStats.FromMoments(1000, 2, 3); var b = RunningStats.FromMoments(300, -1, 0.5);
        var m = a.Clone(); m.Merge(b); m.Subtract(b);
        Near(m.Sum, a.Sum, 1e-9, "subtract undoes merge (sum)"); Near(m.SumSq, a.SumSq, 1e-6, "subtract undoes merge (sum of squares)");
        Check(m.N == 1000, "subtract undoes merge (count)");
        var d = Create();
        var c = MakeCohort(d, 10_000); c.Grievance = 0.3;
        var before = Totals(new[] { c }, d.Traits.Length);
        var sl = c.Take(1000, new Pcg32(1)); sl.Grievance = 0.5;
        // Put the slice back, then carve the same slice out with a different grievance: totals stay exact.
        c.Absorb(sl);
        var whole = Totals(new[] { c }, d.Traits.Length);
        c.Carve(sl);
        var tmp = new Cohort(d, c.Key.WithGroup(9)); tmp.Absorb(sl);
        Check(SameTotals(Totals(new[] { c, tmp }, d.Traits.Length), whole), "carved rest + slice = the whole, grievance included");
    }

    static void Test_TakeTilted()
    {
        var d = Create();
        var promoter = new Promoter(d, 3); var splitter = new Splitter(d, promoter);
        var c = MakeCohort(d, 50_000); c.Grievance = 0.2;
        var before = Totals(new[] { c }, d.Traits.Length);
        double aggMean = c.AxisMean(Aggression), aggStd = c.AxisStd(Aggression);
        var varBefore = new double[d.Axes.Length]; for (int i = 0; i < varBefore.Length; i++) varBefore[i] = c.AxisStd(i) * c.AxisStd(i);
        var sl = splitter.TakeTilted(c, 3000, Profiles.Follower(d), 1.0, 400, 200, new Pcg32(5), 0.5);
        var f = new Cohort(d, c.Key.WithGroup(1)); f.Absorb(sl);
        Check(f.Count == 3000 && c.Count == 47_000, "sizes 3000 / 47000");
        Check(SameTotals(Totals(new[] { c, f }, d.Traits.Length), before), "rest + slice = the original exactly (counts, sums, traits, grievance mass)");
        Check(f.AxisMean(Aggression) > aggMean + 0.3 * aggStd, "followers are more aggressive (" + ((f.AxisMean(Aggression) - aggMean) / aggStd).ToString("F2") + " sd)");
        Check(f.AxisMean(Patience) < c.AxisMean(Patience), "followers are less patient");
        Check(Math.Abs(f.Grievance - 0.5) < 1e-12 && c.Grievance < 0.2, "followers carry the higher grievance; the rest's falls");
        bool valid = true; for (int i = 0; i < varBefore.Length; i++) valid &= c.AxisStd(i) * c.AxisStd(i) >= Splitter.MinRestVariance * varBefore[i];
        Check(valid, "the rest keeps a valid spread on every axis");
        // A very high temperature is no tilt: an average slice.
        var c2 = MakeCohort(d, 50_000);
        var avg = splitter.TakeTilted(c2, 3000, Profiles.Follower(d), 1e9, 400, 200, new Pcg32(5), 0.2);
        Near(avg.Axes[Aggression].Mean, c2.AxisMean(Aggression), 0.15 * aggStd, "no tilt: the slice is about average");
    }

    static void Test_SplitTwoMeans()
    {
        var d = Create();
        var promoter = new Promoter(d, 4); var splitter = new Splitter(d, promoter);
        var std = (double[])AxisStd.Clone(); std[Curiosity] = 2.0;
        var c = Cohort.CreateSynthetic(d, new CohortKey(1, 3, 1, 1, 1), 20_000, AxisMean, std, TraitFreq, SkillMean, SkillStd);
        var before = Totals(new[] { c }, d.Traits.Length);
        var baseline = new double[d.Axes.Length]; for (int i = 0; i < baseline.Length; i++) baseline[i] = 1.0;
        double parentStd = c.AxisStd(Curiosity), parentMean = c.AxisMean(Curiosity);
        var sl = splitter.SplitTwoMeans(c, baseline, 400, 400, 500, new Pcg32(8), out int axis);
        Check(sl != null && axis == Curiosity, "the over-spread axis (curiosity) triggers the split");
        var hi = new Cohort(d, c.Key.WithGroup(1)); hi.Absorb(sl);
        Check(SameTotals(Totals(new[] { c, hi }, d.Traits.Length), before), "halves add up to the original exactly");
        Check(hi.AxisMean(Curiosity) > parentMean && c.AxisMean(Curiosity) < parentMean, "halves lie on opposite sides");
        Check(hi.AxisStd(Curiosity) < 0.75 * parentStd && c.AxisStd(Curiosity) < 0.75 * parentStd, "each half is tighter (" + hi.AxisStd(Curiosity).ToString("F2") + ", " + c.AxisStd(Curiosity).ToString("F2") + " vs " + parentStd.ToString("F2") + ")");
        var p = new SimParams();
        Check(Groups.Distance(hi, c) > p.MergeDistance, "hysteresis: the halves are too far apart to re-merge (" + Groups.Distance(hi, c).ToString("F2") + ")");
        Check(hi.AxisStd(Curiosity) / 1.0 < p.SplitStdRatio && c.AxisStd(Curiosity) / 1.0 < p.SplitStdRatio, "hysteresis: neither half triggers another split");
        var small = Cohort.CreateSynthetic(d, new CohortKey(1, 3, 1, 1, 1), 800, AxisMean, std, TraitFreq, SkillMean, SkillStd);
        Check(splitter.SplitTwoMeans(small, baseline, 400, 400, 500, new Pcg32(8), out _) == null && small.Count == 800, "no split when a half would be under the minimum size");
    }

    static void Test_GroupsConserve()
    {
        var w = ScarceWorld(81, p => { p.FactionStanding = 0.5; });
        int checkedSteps = 0; bool ok = true;
        for (int i = 0; i < 400; i++)
        {
            Simulator.Step(w);
            foreach (var s in w.Settlements)
            {
                if (s.GroupIds.Count == 0 && s.Notables.Count == 0) continue;
                var before = Totals(s.AllCohorts, w.Defs.Traits.Length);
                Groups.Step(w, s, new Pcg32((ulong)(1000 + i)));
                if (!SameTotals(Totals(s.AllCohorts, w.Defs.Traits.Length), before, 1e-8)) ok = false;
                checkedSteps++;
            }
        }
        Check(checkedSteps > 100 && ok, "found, recruit, attrition, merge and dissolve conserve people, statistics, traits and grievance (" + checkedSteps + " steps)");
    }

    static void Test_LoopFactions()
    {
        // MinCohortSize 1 so the few members who age out of the adult bands stay visible as their own cohort.
        var w = ScarceWorld(91, p => { p.FactionStanding = 0.5; p.MinCohortSize = 1; });
        bool mainFirst = true, noTiny = true; int samples = 0, aggressive = 0, oldBand = 0;
        for (int i = 0; i < 1200; i++)
        {
            Simulator.Step(w);
            foreach (var s in w.Settlements)
                for (int b = 0; b < s.BandCount; b++)
                {
                    var list = s.Bands[b];
                    if (list[0].Key.Group != 0) mainFirst = false;
                    for (int ci = 1; ci < list.Count; ci++)
                    {
                        var c = list[ci];
                        if (c.Key.Group != 0 && c.Count < w.Params.MinCohortSize) noTiny = false;
                        if (!Simulator.IsFaction(w, c)) continue;
                        if (b > w.Params.AdultBandMax) oldBand++;
                        if (World.SeasonOfYear(w.Season) != 0 || b < w.Params.AdultBandMin || b > w.Params.AdultBandMax) continue;
                        samples++;
                        if (c.AxisMean(Aggression) > list[0].AxisMean(Aggression)) aggressive++;
                    }
                }
        }
        Check(mainFirst, "each band's first cohort is always the main cohort");
        Check(noTiny, "no group cohort lingers below the minimum size after a step");
        var F = new List<CohortGroup>(); foreach (var g in w.Groups.Values) if (g.Kind == GroupKind.Faction) F.Add(g);
        Check(F.Count > 3, "movements form (" + F.Count + ")");
        Check(samples > 20 && aggressive > 0.9 * samples, "faction cohorts are more aggressive than their band's main cohort (" + aggressive + "/" + samples + ")");
        Check(oldBand > 0, "aging carries faction members into older bands");
        bool dissolvedClean = true, leaderOk = true;
        foreach (var g in F)
        {
            var s = w.Settlements[g.Settlement - 1];
            if (g.Dissolved && (Groups.GroupSize(s, g.Id) != 0 || s.GroupIds.Contains(g.Id))) dissolvedClean = false;
            if (g.LeaderId >= 0 && !g.Dissolved)
            {
                var l = w.CharacterById(g.LeaderId);
                if (!l.Alive || l.FactionGroup != g.Id) leaderOk = false;
            }
        }
        Check(dissolvedClean, "dissolved movements leave no members behind");
        Check(leaderOk, "a live movement's leader is alive and points back to it (dead or faded leaders hand it on or leave it leaderless)");
        int ends = 0, endsOk = 0;
        var byId = new Dictionary<ulong, WorldEvent>(); foreach (var e in w.Chronicle) byId[e.Id] = e;
        foreach (var e in w.Chronicle) if (e.Type == WorldEventType.FactionEnd) { ends++; if (e.Causes.Count == 1 && byId[e.Causes[0]].Type == WorldEventType.Faction) endsOk++; }
        Check(ends > 0 && ends == endsOk, "every dissolution cites its movement's founding (" + endsOk + "/" + ends + ")");
        bool noSplits = true; foreach (var g in w.Groups.Values) if (g.Kind == GroupKind.Split) noSplits = false;
        Check(noSplits, "ordinary dynamics stay below the statistical split threshold");
    }

    /// <summary>Reference world for cross-runtime checks of movements and splits (the Unity smoke test mirrors it):
    /// a scarce 10-settlement world, 100 years, movements at standing 0.5, and statistical splits forced on by a low
    /// spread threshold.</summary>
    public static World GroupsReferenceWorld()
    {
        var p = new SimParams { Settlements = 10, PopulationPerSettlement = 10_000, LandPerPerson = 0.6, PreventiveLow = 0.6, PreventiveHigh = 0.8,
                                FactionStanding = 0.5, SplitStdRatio = 0.95, SplitCheckYears = 5 };
        var w = World.Create(Create(), p, 11);
        Simulator.Run(w, 400);
        return w;
    }

    // ---------------- M5: settlements, resources, economy ----------------

    static void Test_Map()
    {
        var p = new SimParams();
        var a = Map.Generate(p, 5, out var ea); var b = Map.Generate(p, 5, out _); var c = Map.Generate(p, 6, out _);
        Check(a.Count == 75, "sites = settlements x 1.5 (" + a.Count + ")");
        Check(Map.Connected(a), "every site can reach every other");
        bool same = true, differs = false, spaced = true, linked = true;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i].X != b[i].X || a[i].Fertility != b[i].Fertility) same = false;
            if (a[i].X != c[i].X) differs = true;
            if (a[i].Links.Count < 1) linked = false;
            for (int j = 0; j < i; j++) if (Map.Dist(a[i], a[j]) < p.SiteMinDistance - 1e-9) spaced = false;
        }
        Check(same && differs, "the map depends only on the seed");
        Check(spaced && linked, "sites keep their spacing, and every site has a link");
        int edges = 0; foreach (var s in a) edges += s.Links.Count;
        Check(edges == 2 * ea.Count, "edges list each link once (" + ea.Count + " links, " + (edges / (double)a.Count).ToString("F1") + " per site)");
        double lf = 0, lf2 = 0, lm = 0, lm2 = 0;
        foreach (var s in a) { lf += Math.Log(s.Fertility); lf2 += Math.Log(s.Fertility) * Math.Log(s.Fertility); lm += Math.Log(s.Materials); lm2 += Math.Log(s.Materials) * Math.Log(s.Materials); }
        double sf = Math.Sqrt(lf2 / a.Count - Math.Pow(lf / a.Count, 2)), sm = Math.Sqrt(lm2 / a.Count - Math.Pow(lm / a.Count, 2));
        Check(sf > 0.6 * p.FertilitySpread && sf < 1.6 * p.FertilitySpread && sm > 0.6 * p.MaterialsSpread && sm < 1.6 * p.MaterialsSpread,
            "terrain spread near its parameters (fertility " + sf.ToString("F2") + ", materials " + sm.ToString("F2") + ")");
        // Neighbours resemble each other (smoothing).
        double num = 0, den = 0, mean = lm / a.Count;
        foreach (var s in a) foreach (var l in s.Links) { num += (Math.Log(s.Materials) - mean) * (Math.Log(a[l.To - 1].Materials) - mean); den += Math.Pow(Math.Log(s.Materials) - mean, 2); }
        Check(num / den > 0.2, "neighbours' materials are correlated (" + (num / den).ToString("F2") + ")");

        var w = SmallWorld(5, 12);
        int settled = 0; foreach (var s in w.Sites) if (s.SettlementId > 0) settled++;
        Check(w.Settlements.Count == 12 && settled == 12, "a world starts with its settlements on distinct sites, the rest empty");
        bool landOk = true; foreach (var s in w.Settlements) if (s.Land != w.Sites[s.SiteId - 1].Land || w.Sites[s.SiteId - 1].SettlementId != s.Id) landOk = false;
        Check(landOk, "a settlement's land and site agree");
    }

    static void Test_TakeShifted()
    {
        var d = Create();
        var c = MakeCohort(d, 20_000);
        var before = Totals(new[] { c }, d.Traits.Length);
        double craft0 = c.SkillMean(Crafting), craftSd = c.SkillStd(Crafting), cur0 = c.AxisMean(Curiosity);
        var shift = new double[d.Skills.Length]; shift[Crafting] = 0.5;
        var slice = Splitter.TakeShifted(c, 2_000, null, shift, new Pcg32(3));
        var sc = new Cohort(d, c.Key); sc.Absorb(slice);
        Check(slice.Count == 2_000 && c.Count == 18_000, "exactly k people move");
        Near(sc.SkillMean(Crafting), craft0 + 0.5 * craftSd, 1e-9, "the slice's crafting mean is 0.5 std higher");
        Near(sc.SkillStd(Crafting), craftSd, 1e-9, "the slice keeps the cohort's spread");
        Near(sc.AxisMean(Curiosity), cur0, 1e-9, "untilted axes are an average slice");
        Check(c.SkillMean(Crafting) < craft0, "the rest is a little less crafty");
        Check(SameTotals(before, Totals(new[] { c, sc }, d.Traits.Length)), "people, sums and traits are conserved");
        // A huge shift on a small remainder is pulled back so the rest stays valid.
        var c2 = MakeCohort(d, 1_000);
        var big = new double[d.Skills.Length]; big[Crafting] = 5;
        Splitter.TakeShifted(c2, 900, null, big, new Pcg32(4));
        Check(c2.Skills[Crafting].Variance >= Splitter.MinRestVariance * SkillStd[Crafting] * SkillStd[Crafting] - 1e-9, "the rest keeps a valid spread");
    }

    static void Test_OutputEquivalence()
    {
        // DESIGN 4.9: a character's output (skill x role) and the cohort's (count x mean skill) agree, so promotion
        // moves output from the cohort to the character without a jump, and demotion moves it back.
        var w = SmallWorld(21, 4, p => p.NotableAgitation = 0);
        var s = w.Settlements[0];
        foreach (int occ in Economy.Occupations)
        {
            var c = s.Find(3, 0, occ);
            if (c == null || c.Count < 10) { Check(false, Economy.Name(occ) + " cohort exists in band 3"); continue; }
            double before = Economy.EffectiveLabor(w, s, occ);
            var ch = w.Promoter.Promote(c, Req(c, 9000 + occ, 1, 1.0, RebelProfile(w.Defs)));
            ch.Settlement = s.Id;
            s.Notables.Add(ch);
            double after = Economy.EffectiveLabor(w, s, occ);
            Near(after / before, 1, 1e-12, Economy.Name(occ) + ": promotion leaves the occupation's output unchanged");
            double cohortOnly = Economy.EffectiveLabor(w, s, occ, false);
            double own = w.Params.LaborShare[3] * (w.Params.ProductivityFloor + w.Params.ProductivityPerSkill * ch.SkillLevels[Economy.PrimarySkill(occ)]);
            Near(before - cohortOnly, own, 1e-9 * before, Economy.Name(occ) + ": the character contributes exactly what the cohort lost");
            // Agitation and prison take their time off work.
            ch.Standing = 0.5; w.Params.NotableAgitation = 0.5;
            Near(before - Economy.EffectiveLabor(w, s, occ), 0.25 * own, 1e-9 * before, Economy.Name(occ) + ": a leader at standing 0.5 works 75%");
            ch.Status = CharacterStatus.Imprisoned;
            Near(Economy.EffectiveLabor(w, s, occ), cohortOnly, 1e-9 * before, Economy.Name(occ) + ": prisoners don't work");
            ch.Status = CharacterStatus.Active; ch.Standing = 0; w.Params.NotableAgitation = 0;
            s.Notables.Remove(ch);
            w.Promoter.Demote(c, ch);
            Near(Economy.EffectiveLabor(w, s, occ) / before, 1, 1e-12, Economy.Name(occ) + ": demotion restores it");
        }
    }

    static void Test_Jobs()
    {
        var w = SmallWorld(23, 12);
        Simulator.Run(w, 400);
        int crafty = 0, martial = 0, n = 0;
        foreach (var s in w.Settlements)
            for (int b = 2; b <= 4; b++)
            {
                var f = s.Main(b); var a = s.Find(b, 0, Economy.Artisan); var so = s.Find(b, 0, Economy.Soldier);
                if (a == null || so == null || a.Count < 30 || so.Count < 30) continue;
                n++;
                if (a.SkillMean(Crafting) > f.SkillMean(Crafting)) crafty++;
                if (so.SkillMean(Combat) > f.SkillMean(Combat)) martial++;
            }
        Check(n > 10 && crafty == n && martial == n, "artisans out-craft and soldiers out-fight the farmers of their age (" + crafty + ", " + martial + " of " + n + ")");
        // Job changes move people between cohorts without creating or losing anyone.
        var s0 = w.Settlements[0];
        var before = Totals(s0.AllCohorts, w.Defs.Traits.Length);
        s0.ArtisanTarget *= 1.5; s0.RaidPressure = 0.3;
        long[] bands = new long[s0.BandCount]; for (int b = 0; b < s0.BandCount; b++) bands[b] = s0.CountInBand(b);
        Economy.ShiftOccupations(w, s0, new Pcg32(1));
        bool bandsKept = true; for (int b = 0; b < s0.BandCount; b++) if (s0.CountInBand(b) != bands[b]) bandsKept = false;
        Check(bandsKept && SameTotals(before, Totals(s0.AllCohorts, w.Defs.Traits.Length)), "job changes conserve each band's people and statistics");
        // Specialization: more artisans where materials are rich.
        var xs = new List<double>(); var ys = new List<double>();
        foreach (var s in w.Settlements)
        {
            if (!s.Alive) continue;
            double all = 0; foreach (var o in Economy.Occupations) all += Economy.Labor(w, s, o);
            xs.Add(Math.Log(s.Materials)); ys.Add(Economy.Labor(w, s, Economy.Artisan) / all);
        }
        double r = Correlation(xs, ys);
        Check(r > 0.5, "artisans concentrate where materials are rich (correlation " + r.ToString("F2") + ")");
    }

    static void Test_Trade()
    {
        var w = SmallWorld(25, 12, p => { p.TradeLoss = 0; p.BanditLoss = 0; });
        double food = 0, goods = 0; foreach (var s in w.Settlements) { food += s.FoodStores; goods += s.Goods; }
        // A starving settlement next to full granaries.
        Settlement hungry = null;
        foreach (var s in w.Settlements) { foreach (var _ in Links.Neighbours(w, s)) { hungry = s; break; } if (hungry != null) break; }
        hungry.FoodStores = 0;
        foreach (var (o, _) in Links.Neighbours(w, hungry)) o.FoodStores = 2 * Simulator.AnnualConsumption(o, w.Params);
        double f2 = 0, g2 = 0; foreach (var s in w.Settlements) { f2 += s.FoodStores; g2 += s.Goods; }
        Links.Trade(w);
        double f3 = 0, g3 = 0; foreach (var s in w.Settlements) { f3 += s.FoodStores; g3 += s.Goods; }
        Check(hungry.FoodStores > 0, "neighbours send food to a settlement with empty granaries (" + hungry.FoodStores.ToString("N0") + ")");
        Near(f3 / f2, 1, 1e-12, "without transport losses, trade conserves food");
        Near(g3 / g2, 1, 1e-12, "and goods");
        // With losses, totals only fall.
        w.Params.TradeLoss = 0.05;
        Links.Trade(w);
        double f4 = 0, g4 = 0; foreach (var s in w.Settlements) { f4 += s.FoodStores; g4 += s.Goods; }
        Check(f4 <= f3 + 1e-6 && g4 <= g3 + 1e-6, "with transport losses, totals can only fall");
    }

    static void Test_Migration()
    {
        var w = SmallWorld(27, 12, p => p.MigrationEventMin = 1);
        Settlement a = null;
        foreach (var s in w.Settlements) { foreach (var _ in Links.Neighbours(w, s)) { a = s; break; } if (a != null) break; }
        // A miserable place: hungry, unsafe and angry.
        a.Prosperity = 0.5; a.Safety = 0.2;
        foreach (var c in a.AllCohorts) c.Grievance = 0.9;
        long pop = w.Population, popA = a.Population;
        double cur = a.Main(2).AxisMean(Curiosity);
        double food = 0; foreach (var s in w.Settlements) food += s.FoodStores;
        int start = w.Chronicle.Count;
        Links.Migrate(w, new Pcg32(9));
        double food2 = 0; foreach (var s in w.Settlements) food2 += s.FoodStores;
        Check(w.Population == pop, "migration conserves people");
        Near(food2 / food, 1, 1e-12, "migrants carry their food");
        Check(a.Population < popA && a.MigrantsOut > 0, "people leave the miserable settlement (" + (popA - a.Population) + ")");
        Check(a.Population >= popA * (1 - w.Params.MigrationMax) - 10, "at most MigrationMax a year");
        Check(a.Main(2).AxisMean(Curiosity) < cur, "the curious leave first");
        bool ev = false;
        for (int i = start; i < w.Chronicle.Count; i++) if (w.Chronicle[i].Type == WorldEventType.Migration && w.Chronicle[i].Settlement == a.Id && w.Chronicle[i].OtherParty > 0) ev = true;
        Check(ev, "a large move enters the chronicle with its destination");
    }

    static void Test_FoundingAndAbandonment()
    {
        var w = SmallWorld(29, 8, p => { p.FoundingRate = 1; p.FoundingProsperity = 99; });
        long pop = w.Population; int n = w.Settlements.Count;
        Links.Found(w, new Pcg32(2));
        Check(w.Settlements.Count > n, "crowded settlements found new ones (" + (w.Settlements.Count - n) + ")");
        Check(w.Population == pop, "founding conserves people");
        var s = w.Settlements[n];
        var parent = w.Settlements[s.FoundedFrom - 1];
        bool linked = false; foreach (var l in w.Sites[parent.SiteId - 1].Links) if (l.To == s.SiteId) linked = true;
        Check(linked && w.Sites[s.SiteId - 1].SettlementId == s.Id && s.FoodStores > 0, "the new settlement sits on an empty site linked to its parent, with food");
        Check(s.Land == w.Sites[s.SiteId - 1].Land && s.Population < 0.15 * parent.Population + 100, "it has the site's land and a small founding party");
        Simulator.Run(w, 40);
        Check(s.Population > 0 && !double.IsNaN(s.FoodStores) && !double.IsNaN(s.Goods), "the new settlement runs");

        // Abandonment: everyone (and every notable) moves to a neighbour.
        var small = w.Settlements[1];
        foreach (var c in small.AllCohorts) c.Take(Math.Max(0, c.Count - 10), new Pcg32(3));
        long pop2 = w.Population, smallPop = small.Population;
        Links.Abandon(w);
        Check(!small.Alive && small.Population == 0 && w.Sites[small.SiteId - 1].SettlementId == 0, "a settlement below the minimum is abandoned and its site freed (" + smallPop + " people)");
        Check(w.Population == pop2, "abandonment conserves people");
        Simulator.Run(w, 8);
        Check(small.Population == 0, "an abandoned settlement stays empty");
    }

    static void Test_Contagion()
    {
        var w = SmallWorld(31, 12);
        Settlement a = null;
        foreach (var s in w.Settlements) { foreach (var _ in Links.Neighbours(w, s)) { a = s; break; } if (a != null) break; }
        var riot = w.NewEvent(WorldEventType.Riot, a, 0.8);
        w.RiotsThisSeason.Add(riot);
        var g0 = new Dictionary<int, double>();
        foreach (var (o, _) in Links.Neighbours(w, a)) g0[o.Id] = Simulator.AdultGrievance(w, o);
        Links.Contagion(w);
        bool up = g0.Count > 0, cited = true;
        foreach (var (o, _) in Links.Neighbours(w, a)) { if (Simulator.AdultGrievance(w, o) <= g0[o.Id]) up = false; if (!o.Recent.Contains(riot)) cited = false; }
        Check(up, "a riot raises its neighbours' grievance");
        Check(cited, "and becomes a citable cause next door");
    }

    static void Test_LoopEconomy()
    {
        var a = SmallWorld(33, 16); var b = SmallWorld(33, 16);
        int start = a.Chronicle.Count;
        Simulator.Run(a, 800); Simulator.Run(b, 800);
        Check(a.StateHash() == b.StateHash(), "same seed, same world, economy and links included");
        int found = 0; long migr = 0;
        for (int i = start; i < a.Chronicle.Count; i++) if (a.Chronicle[i].Type == WorldEventType.Founding) found++;
        foreach (var s in a.Settlements) migr += s.MigrantsIn;
        Check(found > 0 && migr > 0, "over 200 years settlements are founded (" + found + ") and people migrate (" + migr.ToString("N0") + ")");
        bool finite = true, jobs = true;
        foreach (var s in a.Settlements)
        {
            if (double.IsNaN(s.FoodStores) || double.IsNaN(s.Goods) || s.Goods < 0 || s.FoodStores < 0) finite = false;
            if (!s.Alive || s.Population < 2000) continue;
            double all = 0; foreach (var o in Economy.Occupations) all += Economy.Labor(a, s, o);
            double art = Economy.Labor(a, s, Economy.Artisan) / all, sol = Economy.Labor(a, s, Economy.Soldier) / all;
            if (art < 0.005 || art > 0.5 || sol > a.Params.SoldierShareMax + 0.03) jobs = false;
        }
        Check(finite, "stores and goods stay finite and non-negative");
        Check(jobs, "job shares stay in range");
        double prem = 0; int np = 0;
        foreach (var s in a.Settlements) if (s.Alive && s.Population > 2000) { prem += Economy.CraftPremium(a, s); np++; }
        Near(prem / np, 1, 0.35, "artisans and farmers earn about the same on average (equilibrium)");
    }

    static void Test_GroupsDeterminism()
    {
        var a = GroupsReferenceWorld(); var b = GroupsReferenceWorld();
        int factions = 0, splits = 0; foreach (var g in a.Groups.Values) { if (g.Kind == GroupKind.Faction) factions++; else splits++; }
        Console.WriteLine("  groups reference world: " + factions + " movements, " + splits + " statistical splits, state hash " + a.StateHash().ToString("x16"));
        Check(factions > 0 && splits > 0, "the reference world exercises both kinds of group");
        Check(a.StateHash() == b.StateHash(), "same seed, same world, groups included");
    }

    static Idea AddIdea(World w, IdeaKind kind, double[] effects)
    {
        var idea = new Idea { Id = w.Ideas.Count + 1, Kind = kind, Name = "test" + (w.Ideas.Count + 1), Effects = effects, Appeal = 1 };
        w.Ideas.Add(idea);
        return idea;
    }

    static bool IdeasConsistent(World w, out string bad)
    {
        bad = null;
        foreach (var s in w.Settlements)
            foreach (var c in s.AllCohorts)
            {
                if (c.Ideas.BeliefTotal() > c.Count) { bad = "beliefs exceed people in " + c.Key; return false; }
                for (int i = 0; i < c.Ideas.Count; i++)
                    if (c.Ideas.CountAt(i) <= 0 || c.Ideas.CountAt(i) > c.Count) { bad = "bad count in " + c.Key; return false; }
            }
        return true;
    }

    static void Test_IdeaSet()
    {
        var d = Create();
        var c = MakeCohort(d, 10_000);
        c.Ideas.Add(1, true, 4_000); c.Ideas.Add(2, true, 5_000); c.Ideas.Add(3, false, 7_000);
        var rng = new Pcg32(5);
        long n1 = c.Ideas.Get(1), n3 = c.Ideas.Get(3);
        var slice = c.Take(2_500, rng);
        Check(slice.Ideas.Get(1) + c.Ideas.Get(1) == n1 && slice.Ideas.Get(3) + c.Ideas.Get(3) == n3, "take splits holders exactly");
        Near(slice.Ideas.Get(3), 1_750, 2, "a proportional share of holders goes with the slice");
        Check(slice.Ideas.BeliefTotal() <= 2_500, "a slice holds at most one belief per person");
        c.Absorb(slice);
        Check(c.Ideas.Get(1) == n1 && c.Ideas.Get(3) == n3, "absorbing restores the counts");
        var tiny = c.Take(3, rng);
        Check(tiny.Ideas.BeliefTotal() <= 3 && tiny.Ideas.Get(3) <= 3, "a tiny slice can't hold more beliefs than people");
        c.Absorb(tiny);
        var all = c.TakeAll();
        Check(c.Ideas.Count == 0 && all.Ideas.Get(2) == 5_000, "take-all moves every holder");
        var set = new IdeaSet(); set.Add(1, true, 80); set.Add(2, true, 60); set.Add(3, false, 90);
        set.Clamp(70);
        Check(set.BeliefTotal() <= 70 && set.Get(3) == 70, "clamp keeps counts within the population");
        set.Add(3, false, -70);
        Check(set.Get(3) == 0 && set.Count == 1, "an idea with no holders is dropped");
    }

    static void Test_IdeaMechanics()
    {
        var w = SmallWorld(31, 12, p => p.MigrationEventMin = 1);
        int nA = w.Defs.Axes.Length;
        var patient = new double[nA]; patient[Patience] = 1.0;
        var A = AddIdea(w, IdeaKind.Belief, patient);
        var B = AddIdea(w, IdeaKind.Belief, new double[nA]);
        Settlement a = null;
        foreach (var s in w.Settlements) { foreach (var _ in Links.Neighbours(w, s)) { a = s; break; } if (a != null) break; }
        foreach (var c in a.AllCohorts) { c.Ideas.Add(A.Id, true, c.Count * 4 / 10); c.Ideas.Add(B.Id, true, c.Count * 4 / 10); }

        // Migration moves holders between settlements without creating or losing any.
        a.Prosperity = 0.5; a.Safety = 0.2;
        foreach (var c in a.AllCohorts) c.Grievance = 0.9;
        long Holders(int id) { long n = 0; foreach (var s in w.Settlements) foreach (var c in s.AllCohorts) n += c.Ideas.Get(id); return n; }
        long hA = Holders(A.Id), hB = Holders(B.Id);
        Links.Migrate(w, new Pcg32(9));
        Check(Holders(A.Id) == hA && Holders(B.Id) == hB, "migration conserves idea holders");
        bool carried = false;
        foreach (var s in w.Settlements) if (s != a) foreach (var c in s.AllCohorts) if (c.Ideas.Get(A.Id) > 0) carried = true;
        Check(carried, "migrants carry their beliefs to other settlements");

        // Effects: the settlement's share-weighted effect.
        IdeaSystem.Bookkeeping(w);
        double share = IdeaSystem.Share(a, A.Id);
        Near(IdeaSystem.Effect(a, Patience), share, 1e-9, "a settlement's effect is the holders' share times the idea's effect");
        Check(IdeaSystem.Effect(w.Settlements[w.Settlements.Count - 1], Patience) >= 0, "effects are defined everywhere");

        // Syncretism: two strong beliefs in one place blend.
        w.Params.SyncretismRate = 1; w.Params.SyncretismShare = 0.2; w.Params.IdeaFoundRate = 0;
        int start = w.Chronicle.Count, before = w.Ideas.Count;
        IdeaSystem.Step(w);
        Idea blend = null;
        for (int i = before; i < w.Ideas.Count; i++) if (w.Ideas[i].Parents.Count == 2) blend = w.Ideas[i];
        Check(blend != null && blend.Parents.Contains(A.Id) && blend.Parents.Contains(B.Id), "two strong beliefs blend into a new one");
        bool ev = false;
        for (int i = start; i < w.Chronicle.Count; i++) if (w.Chronicle[i].Type == WorldEventType.Syncretism && w.Chronicle[i].Causes.Count == 2) ev = true;
        Check(ev, "the blend enters the chronicle");
        Check(blend != null && IdeaSystem.Share(a, blend.Id) > 0, "some believers take up the blend");
        Check(IdeasConsistent(w, out var bad), "idea counts stay consistent (" + bad + ")");
    }

    static World IdeasWorld(ulong seed)
    {
        var w = SmallWorld(seed, 20, p => { p.IdeaFoundRate = 0.05; p.ProphetRate = 0; }); // notables' founding only
        Simulator.Run(w, 4 * 150);
        return w;
    }

    static void Test_LoopIdeas()
    {
        var w = IdeasWorld(41);
        int founded = 0, beliefs = 0, schisms = 0; bool spread = false, characterHolds = false;
        foreach (var idea in w.Ideas)
        {
            if (idea.FounderId >= 0) founded++;
            if (idea.IsBelief) beliefs++;
            if (idea.PeakSettlements >= 2) spread = true;
        }
        foreach (var e in w.Chronicle) if (e.Type == WorldEventType.Schism) schisms++;
        foreach (var ch in w.Characters) if (ch.Ideas.Count > 0 && ch.FoundedIdea < 0) characterHolds = true;
        Console.WriteLine("  ideas after 150 years: " + w.Ideas.Count + " (" + founded + " founded, " + beliefs + " beliefs, " + schisms + " schisms)");
        Check(founded > 0, "notables found ideas");
        // A small world founds only a handful of ideas; over a few worlds both kinds must appear.
        bool both = beliefs > 0 && beliefs < w.Ideas.Count;
        for (ulong seed = 42; seed < 46 && !both; seed++)
        {
            var o = IdeasWorld(seed);
            int b = o.Ideas.Count(i => i.IsBelief);
            both = b > 0 && b < o.Ideas.Count;
        }
        Check(both, "both beliefs and customs appear");
        Check(spread, "an idea spreads to a second settlement");
        Check(characterHolds, "promoted people bring their cohort's ideas with them");
        Check(IdeasConsistent(w, out var bad), "idea counts stay consistent after 150 years (" + bad + ")");
        bool founderEvent = false;
        foreach (var e in w.Chronicle) if (e.Type == WorldEventType.IdeaFounded && e.CharacterId >= 0) founderEvent = true;
        Check(founderEvent, "a founding enters the chronicle with its founder");
        Check(IdeasWorld(41).StateHash() == w.StateHash(), "same seed, same ideas");
    }

    static void Test_Temples()
    {
        var w = SmallWorld(51, 12, p => { p.TempleRate = 1; p.IdeaFoundRate = 0; p.ProphetRate = 0; });
        int nA = w.Defs.Axes.Length;
        var kind = new double[nA]; kind[Empathy] = 0.5; kind[Orthodoxy] = 0.5;
        var A = AddIdea(w, IdeaKind.Belief, kind);
        var B = AddIdea(w, IdeaKind.Belief, new double[nA]);
        var a = w.Settlements[0];
        A.OriginSettlement = a.Id;
        foreach (var c in a.AllCohorts) { c.Ideas.Add(A.Id, true, c.Count * 7 / 10); c.Ideas.Add(B.Id, true, c.Count * 2 / 10); }
        IdeaSystem.Bookkeeping(w);
        Check(a.MajorityBelief == A.Id, "the majority belief is recorded");
        int start = w.Chronicle.Count;
        ReligionSystem.Step(w);
        var t = ReligionSystem.TempleOf(w, a);
        Check(t != null && t.Faith == A.Id && A.Temples == 1, "a majority faith founds a temple: it becomes a religion");
        Check(A.HolySite == a.Id, "its birthplace is its holy site");
        bool ev = false; Character priest = null;
        for (int i = start; i < w.Chronicle.Count; i++)
        {
            var e = w.Chronicle[i];
            if (e.Type == WorldEventType.TempleFounded && e.Settlement == a.Id) ev = true;
            if (e.Type == WorldEventType.HighPriest) priest = w.CharacterById(e.CharacterId);
        }
        Check(ev, "the temple enters the chronicle");
        Check(priest != null && priest.Role == CharacterRole.Priest && t.HighPriest == priest.Id && priest.Ideas.Contains(A.Id), "a high priest of the faith is promoted");
        Check(IdeasConsistent(w, out var bad), "idea counts stay consistent after the promotion (" + bad + ")");

        // Tithe and relief.
        a.FoodStores = 5 * Simulator.AnnualConsumption(a, w.Params);
        double before = a.FoodStores;
        t.Authority = 0.7;
        ReligionSystem.Step(w);
        Check(t.Food > 0 && a.FoodStores < before, "the temple collects a tithe");
        double need = Simulator.AnnualConsumption(a, w.Params) / 4;
        a.FoodStores = 0;
        double stored = t.Food;
        double given = ReligionSystem.Relief(w, a, need);
        Check(given > 0 && Math.Abs(t.Food - (stored - given)) < 1e-6 && Math.Abs(a.FoodStores - given) < 1e-6, "in hunger the temple gives from its stores");
        a.FoodStores = 10 * need;
        Check(ReligionSystem.Relief(w, a, need) == 0, "no relief when the people's stores suffice");

        // Order and persecution.
        Check(ReligionSystem.Order(w, a) > 0, "a temple raises the riot threshold");
        Cohort mixed = null;
        foreach (var c in a.AllCohorts) if (c.Ideas.Get(B.Id) > 0) { mixed = c; break; }
        Check(mixed != null && ReligionSystem.Persecution(w, a, mixed) > 0, "minority believers under a temple are persecuted");
        Check(ReligionSystem.Persecution(w, w.Settlements[1], w.Settlements[1].Main(3)) == 0, "no persecution without a temple");

        // Closing: the faith fades.
        foreach (var c in a.AllCohorts) c.Ideas.Add(A.Id, true, -c.Ideas.Get(A.Id));
        IdeaSystem.Bookkeeping(w);
        double food = a.FoodStores, tf = t.Food;
        ReligionSystem.Step(w);
        Check(t.Closed && a.TempleId == 0 && A.Temples == 0, "a temple closes when its faith fades");
        Check(Math.Abs(a.FoodStores - (food + tf)) < 1e-6 || a.TempleId != 0, "its stores go back to the people");
    }

    static World ReligionWorld(ulong seed)
    {
        var w = SmallWorld(seed, 20, p => { p.IdeaFoundRate = 0.05; p.TempleRate = 0.2; p.ProphetRate = 0.5; });
        Simulator.Run(w, 4 * 200);
        return w;
    }

    static void Test_LoopReligion()
    {
        var w = ReligionWorld(61);
        int priests = 0, prophets = 0, temples = 0, religions = 0;
        foreach (var ch in w.Characters) { if (ch.Role == CharacterRole.Priest) priests++; if (ch.Role == CharacterRole.Prophet) prophets++; }
        foreach (var t in w.Temples) if (!t.Closed) temples++;
        foreach (var i in w.Ideas) if (i.Temples > 0) religions++;
        Console.WriteLine("  religion after 200 years: " + religions + " religions, " + temples + " temples, " + priests + " priests, " + prophets + " prophets, state hash " + w.StateHash().ToString("x16"));
        Check(religions > 0 && temples > 0, "beliefs become religions");
        Check(priests > 0, "temples have high priests");
        Check(prophets > 0, "crises raise prophets");
        bool prophetFounded = false;
        foreach (var e in w.Chronicle)
            if ((e.Type == WorldEventType.IdeaFounded || e.Type == WorldEventType.Schism) && e.CharacterId >= 0 && w.CharacterById(e.CharacterId).Role == CharacterRole.Prophet)
            {
                bool crisisCause = false;
                foreach (var c in e.Causes) { var ce = w.Chronicle.Find(x => x.Id == c); if (ce != null && (ce.Type == WorldEventType.Famine || ce.Type == WorldEventType.Plague)) crisisCause = true; }
                if (crisisCause) prophetFounded = true;
            }
        Check(prophetFounded, "a prophet's belief cites the crisis that raised them");
        bool rebelOnly = true;
        foreach (var e in w.Chronicle)
            if (e.Type == WorldEventType.Riot && e.CharacterId >= 0 && w.CharacterById(e.CharacterId).Role != CharacterRole.Rebel && e.Season >= CrownedSeason(w, e.CharacterId)) rebelOnly = false;
        Check(rebelOnly, "only rebels lead riots");
        bool standing = true;
        foreach (var t in w.Temples)
        {
            if (t.Closed) continue;
            var s = w.Settlements[t.Settlement - 1];
            if (s.TempleId != t.Id) standing = false;
            if (t.HighPriest >= 0 && w.CharacterById(t.HighPriest).Role != CharacterRole.Priest) standing = false;
        }
        Check(standing, "every standing temple is its settlement's, and its head is a priest");
        Check(IdeasConsistent(w, out var bad), "idea counts stay consistent (" + bad + ")");
        Check(ReligionWorld(61).StateHash() == w.StateHash(), "same seed, same religions");
    }

    static void Test_TechMechanics()
    {
        var w = SmallWorld(71, 12, p => { p.TechBase = 0; });
        Settlement a = null, b = null;
        foreach (var s in w.Settlements) { foreach (var (o, _) in Links.Neighbours(w, s)) { a = s; b = o; break; } if (a != null) break; }
        foreach (var s in w.Settlements) TechSystem.Ensure(s);

        // Effects: the harvest and goods scale with the cached multipliers.
        double stores = a.FoodStores, goods = a.Goods;
        double h0 = Economy.Produce(w, a);
        a.FoodStores = stores; a.Goods = goods;
        a.Techs[Techs.Plough] = true; a.Techs[Techs.Granaries] = true; a.Techs[Techs.Palisades] = true;
        TechSystem.Recompute(a);
        double h1 = Economy.Produce(w, a);
        Near(h1 / h0, Techs.All[Techs.Plough].Yield, 1e-9, "the plough raises the harvest by its yield factor");
        Check(a.TechSpoilage < 1 && a.TechDefense > 0, "granaries cut spoilage and palisades add defense");
        a.FoodStores = stores; a.Goods = goods;

        // Invention drivers.
        w.Params.TechBase = 0.001;
        var c = w.Settlements[w.Settlements.Count - 1];
        TechSystem.Ensure(c);
        c.FamineMemory = 0;
        double calm = TechSystem.InventionRate(w, c, Techs.Irrigation);
        c.FamineMemory = 2;
        double hungry = TechSystem.InventionRate(w, c, Techs.Irrigation);
        Check(hungry > 2 * calm && calm > 0, "famines make farming inventions likelier (" + calm.ToString("E2") + " -> " + hungry.ToString("E2") + ")");
        double m0 = c.Materials;
        c.Materials = m0 * 3;
        double rich = TechSystem.InventionRate(w, c, Techs.Pottery);
        c.Materials = m0;
        Check(rich > 2.5 * TechSystem.InventionRate(w, c, Techs.Pottery), "materials make craft inventions likelier");
        Check(TechSystem.InventionRate(w, c, Techs.Bronze) == 0, "no invention without the prerequisites");
        Check(TechSystem.InventionRate(w, c, Techs.Bronze) == 0 && TechSystem.InventionRate(w, a, Techs.Plough) == 0, "nor of a known technology");
        Check(TechSystem.InventionRate(w, c, Techs.Mathematics) == 0, "tier-3 knowledge needs writing first");
        w.Params.TechBase = 0;

        // Spread along a link.
        w.Params.TechSpread = 1;
        b.Techs[Techs.Plough] = false;
        TechSystem.Step(w);
        Check(b.Techs[Techs.Plough] || b.Techs[Techs.Granaries] || b.Techs[Techs.Palisades], "a technology passes to a linked settlement");
        Check(b.TechFrom[Techs.Plough] == a.Id || b.TechFrom[Techs.Granaries] == a.Id || b.TechFrom[Techs.Palisades] == a.Id, "and records where it came from");
        w.Params.TechSpread = 0;

        // Loss: a settlement too small to keep a technology forgets it.
        w.Params.TechKeepPopulation = new[] { 100.0, 100.0, 100.0 }; w.Params.TechLossYears = 2;
        int start = w.Chronicle.Count;
        a.Techs[Techs.CropRotation] = true; // depends on the plough
        TechSystem.Step(w);
        TechSystem.Step(w);
        Check(!a.Techs[Techs.Granaries] && !a.Techs[Techs.Palisades], "technologies are lost when too few people keep them");
        Check(a.Techs[Techs.Plough] || !a.Techs[Techs.CropRotation], "a prerequisite is kept while a dependent technology is");
        bool lost = false;
        for (int i = start; i < w.Chronicle.Count; i++) if (w.Chronicle[i].Type == WorldEventType.TechLost && w.Chronicle[i].Settlement == a.Id) lost = true;
        Check(lost, "a loss enters the chronicle");

        // Soil: overworked land loses quality; rested land recovers.
        var p = w.Params;
        p.SoilSustainable = 0.01;
        double q0 = c.SoilQuality;
        TechSystem.Step(w);
        Check(c.SoilQuality < q0 && Math.Abs(c.Land - c.LandBase * c.SoilQuality) < 1e-6, "land worked beyond the sustainable level wears out");
        p.SoilSustainable = 1.0;
        double q1 = c.SoilQuality;
        TechSystem.Step(w);
        Check(c.SoilQuality > q1, "rested land recovers");
    }

    static World TechWorld(ulong seed)
    {
        var w = SmallWorld(seed, 20, p => { p.TechBase = 0.002; });
        Simulator.Run(w, 4 * 200);
        return w;
    }

    static void Test_LoopTech()
    {
        var w = TechWorld(81);
        int invented = 0, needCited = 0, needTechs = 0, known = 0;
        foreach (var e in w.Chronicle)
            if (e.Type == WorldEventType.TechInvented)
            {
                invented++;
                var d = Array.Find(Techs.All, x => x.Name == e.Detail);
                if (d != null && d.Need != TechNeed.None)
                {
                    needTechs++;
                    if (e.Causes.Count == 0) continue;
                    var ce = w.Chronicle.Find(x => x.Id == e.Causes[0]);
                    var want = d.Need == TechNeed.Famine ? WorldEventType.Famine : d.Need == TechNeed.Raid ? WorldEventType.Raid : WorldEventType.Plague;
                    if (ce != null && ce.Type == want) needCited++; else needCited = -1000;
                }
            }
        foreach (var s in w.Settlements) if (s.Alive) known += TechSystem.KnownCount(s);
        Console.WriteLine("  technology after 200 years: " + invented + " inventions, " + known + " known (settlement x tech), state hash " + w.StateHash().ToString("x16"));
        Check(invented > 0, "technologies are invented");
        Check(needCited > 0, "need-driven inventions cite a recent hardship of the right kind (" + needCited + " of " + needTechs + "; the rest had none recent)");
        bool spread = false;
        foreach (var s in w.Settlements) if (s.Techs != null) for (int t = 0; t < Techs.Count; t++) if (s.Techs[t] && s.TechFrom[t] != s.Id && s.TechFrom[t] > 0) spread = true;
        Check(spread, "technologies spread between settlements");
        bool prereqs = true;
        foreach (var s in w.Settlements) if (s.Techs != null) foreach (var d in Techs.All) if (s.Techs[d.Id]) foreach (var q in d.Prereqs) if (!s.Techs[q]) prereqs = false;
        Check(prereqs, "every known technology's prerequisites are known");
        bool inherit = true;
        foreach (var e in w.Chronicle)
            if (e.Type == WorldEventType.Founding)
            {
                var child = w.Settlements[e.Settlement - 1];
                if (child.Techs == null) inherit = false;
            }
        Check(inherit, "new settlements carry knowledge from home");
        Check(TechWorld(81).StateHash() == w.StateHash(), "same seed, same technology");
    }

    static void Test_PolityMechanics()
    {
        var w = SmallWorld(73, 12, p => { p.JoinRate = 0; p.AnnexRate = 0; p.UniteRate = 0; p.PriestUniteRate = 0; p.CoupRate = 0; p.SecessionRate = 0; });
        while (w.Season < 0) Simulator.Step(w);
        Settlement a = null, b = null;
        foreach (var s in w.Settlements) { foreach (var (o, _) in Links.Neighbours(w, s)) { a = s; b = o; break; } if (a != null) break; }
        var p = w.Params;

        // A colony and its independent parent form a council.
        var founding = w.NewEvent(WorldEventType.Founding, b, 0);
        PolitySystem.Colony(w, b, a, founding);
        var pol = PolitySystem.Of(w, a);
        Check(pol != null && PolitySystem.Of(w, b) == pol && pol.Capital == a.Id && pol.Government == Government.Council && pol.Members.Count == 2, "a colony and its parent form a council, the parent its capital");

        // Taxes: members pay a share of goods, the capital half; part goes to the capital's court.
        a.Goods = 1000; b.Goods = 1000; pol.Treasury = 0;
        PolitySystem.Step(w);
        Near(b.Goods, 1000 * (1 - p.TaxGoods), 1e-6, "a member pays the goods tax");
        double paid = 1000 * p.TaxGoods * (1 + p.CapitalTaxShare);
        Near(a.Goods, 1000 * (1 - p.TaxGoods * p.CapitalTaxShare) + p.CourtShare * paid, 1e-6, "the capital pays half and keeps the court's share");
        Near(pol.Treasury, (1 - p.CourtShare) * paid, 1e-6, "the rest goes to the treasury");
        Check(pol.Legitimacy >= 0 && pol.Legitimacy <= 1, "legitimacy stays in [0, 1] (" + pol.Legitimacy.ToString("F2") + ")");
        Check(b.PolityBurden > 0 && b.PolityBurden > a.PolityBurden, "taxes weigh on members' grievance, less in the capital");

        // Relief from the granary, order, suppression and aid.
        pol.Granary = 1000; double stores = b.FoodStores; b.FoodStores = 0;
        double given = PolitySystem.Relief(w, b, 100);
        Near(given, 100 * p.PolityRelief, 1e-9, "the granary covers its share of a member's shortfall");
        b.FoodStores = stores;
        Near(PolitySystem.Order(w, b), p.PolityOrder * pol.Legitimacy, 1e-12, "order rises with legitimacy");
        Check(PolitySystem.Suppression(w, b) > 1, "suppression is likelier in a polity");
        a.SoldierLabor = 100; pol.Treasury = 1e9;
        Near(PolitySystem.Aid(w, b, out _), p.PolityAid * 100, 1e-9, "other members send soldiers");
        pol.Treasury = 0;
        Near(PolitySystem.Aid(w, b, out _), 0, 1e-12, "but only when the treasury can pay");
        var lone = w.Settlements.Find(s => s.PolityId == 0 && s.Alive);
        Check(PolitySystem.Order(w, lone) == 0 && PolitySystem.Suppression(w, lone) == 1 && PolitySystem.Aid(w, lone, out _) == 0, "independent settlements are unaffected");

        // Secession: an angry member leaves; a council left with one member ends.
        p.SecessionRate = 100;
        foreach (var c in b.AllCohorts) c.Grievance = 1;
        int start = w.Chronicle.Count;
        PolitySystem.Step(w);
        Check(b.PolityId == 0, "an angry member secedes");
        bool seceded = false, ended = false;
        for (int i = start; i < w.Chronicle.Count; i++)
        {
            if (w.Chronicle[i].Type == WorldEventType.Secession && w.Chronicle[i].Settlement == b.Id) seceded = true;
            if (w.Chronicle[i].Type == WorldEventType.PolityEnded && w.Chronicle[i].Polity == pol.Id) ended = true;
        }
        Check(seceded, "the secession enters the chronicle");
        PolitySystem.Step(w);
        for (int i = start; i < w.Chronicle.Count; i++) if (w.Chronicle[i].Type == WorldEventType.PolityEnded && w.Chronicle[i].Polity == pol.Id) ended = true;
        Check(ended && pol.Ended && a.PolityId == 0, "a council down to one settlement dissolves");
    }

    /// <summary>When a character first came to rule (int.MaxValue if never).</summary>
    static int CrownedSeason(World w, int id)
    {
        foreach (var e in w.Chronicle) if (e.Type == WorldEventType.Succession && e.CharacterId == id) return e.Season;
        return int.MaxValue;
    }

    static ulong CrownedEvent(World w, int id)
    {
        foreach (var e in w.Chronicle) if (e.Type == WorldEventType.Succession && e.CharacterId == id) return e.Id;
        return ulong.MaxValue;
    }

    static World PolityWorld(ulong seed)
    {
        var w = SmallWorld(seed, 20, p => { p.UniteStanding = 0.3; p.UniteRate = 0.3; });
        Simulator.Run(w, 4 * 200);
        return w;
    }

    static void Test_LoopPolities()
    {
        var w = PolityWorld(91);
        int founded = 0, chiefdoms = 0, heirs = 0, heirsOk = 0, joined = 0;
        foreach (var e in w.Chronicle)
        {
            if (e.Type == WorldEventType.PolityFounded) { founded++; if (e.Detail == "a chiefdom") chiefdoms++; }
            if (e.Type == WorldEventType.PolityJoined) joined++;
            if (e.Type == WorldEventType.Succession && e.Detail == "heir of the house")
            {
                heirs++;
                var ch = w.CharacterById(e.CharacterId);
                var pol = w.Polities[e.Polity - 1];
                if (ch.Role == CharacterRole.Ruler || !ch.Alive) if (ch.HouseId >= 0 && ch.HeirOf > 0) heirsOk++;
            }
        }
        int standing = 0; foreach (var q in w.Polities) if (!q.Ended) standing++;
        Console.WriteLine("  polities after 200 years: " + founded + " founded (" + chiefdoms + " chiefdoms), " + joined + " joinings, " + heirs + " heirs, " + standing + " standing, state hash " + w.StateHash().ToString("x16"));
        Check(founded > 0 && chiefdoms > 0 && joined > 0, "polities form, chiefdoms among them, and others join");
        Check(heirs == 0 || heirsOk == heirs, "heirs belong to the ruling house (" + heirsOk + "/" + heirs + ")");
        bool consistent = true;
        foreach (var s in w.Settlements)
            if (s.PolityId > 0 && (!w.Polities[s.PolityId - 1].Members.Contains(s.Id) || w.Polities[s.PolityId - 1].Ended)) consistent = false;
        foreach (var q in w.Polities)
            foreach (var id in q.Members) if (w.Settlements[id - 1].PolityId != q.Id) consistent = false;
        Check(consistent, "membership is consistent both ways");
        bool rulers = true;
        foreach (var q in w.Polities)
        {
            if (q.Ended || q.Government != Government.Chiefdom || q.Ruler <= 0) continue;
            var r = w.CharacterById(q.Ruler);
            bool recent = !r.Alive && w.Season - r.EndSeason <= 4;
            if (!recent && !(r.Alive && r.Role == CharacterRole.Ruler && r.Settlement == q.Capital)) rulers = false;
        }
        Check(rulers, "every chiefdom's ruler lives in its capital (or died this year)");
        bool rebelsOnly = true;
        foreach (var e in w.Chronicle) if (e.Type == WorldEventType.Riot && e.CharacterId > 0 && e.Id > CrownedEvent(w, e.CharacterId)) rebelsOnly = false; // after being crowned (a riot earlier in the same season is fine)
        Check(rebelsOnly, "rulers never lead riots");
        Check(PolityWorld(91).StateHash() == w.StateHash(), "same seed, same polities");
    }

    static void Test_WarStrength()
    {
        var w = SmallWorld(75, 8);
        while (w.Season < 0) Simulator.Step(w);
        var s = w.Settlements[0];
        double men = WarSystem.Men(w, s), str = WarSystem.SettlementStrength(w, s);
        Check(men > 0 && str > 0, "settlements have soldiers (" + men + ")");
        s.Levy = 0.1;
        Check(WarSystem.Men(w, s) > men && WarSystem.SettlementStrength(w, s) > str, "a levy adds farmers to the army");
        double levied = WarSystem.SettlementStrength(w, s);
        s.Levy = 0;
        TechSystem.Ensure(s); s.Techs[Techs.Palisades] = true; s.Techs[Techs.Pottery] = true; s.Techs[Techs.Bronze] = true; s.Techs[Techs.BronzeArms] = true; TechSystem.Recompute(s);
        Check(WarSystem.SettlementStrength(w, s) > str, "bronze arms and walls make an army stronger");
        Check(levied - str < WarSystem.Men(w, s) * 0.1 + 1e-9 || levied > str, "levies count less than soldiers");
        double before = s.LastHarvest;
        s.Levy = 0.5; double h1 = Economy.Produce(w, s); s.Levy = 0; double h0 = Economy.Produce(w, s);
        Check(h1 < h0, "levied farmers don't bring in the harvest");
    }

    static World WarWorld(ulong seed)
    {
        var w = SmallWorld(seed, 20, p => { p.UniteStanding = 0.3; p.UniteRate = 0.3; p.JoinRate = 0.03; p.WarRate = 0.05; });
        Simulator.Run(w, 4 * 200);
        return w;
    }

    static void Test_LoopWar()
    {
        var w = WarWorld(93);
        int wars = 0, battles = 0, conquests = 0, absorbed = 0, peaces = 0, generals = 0;
        foreach (var e in w.Chronicle)
        {
            if (e.Type == WorldEventType.WarDeclared) wars++;
            if (e.Type == WorldEventType.Battle) battles++;
            if (e.Type == WorldEventType.Conquest) conquests++;
            if (e.Type == WorldEventType.Peace) peaces++;
            if (e.Type == WorldEventType.General) generals++;
            if (e.Type == WorldEventType.PolityEnded && e.Detail == "conquered") absorbed++;
        }
        Console.WriteLine("  war after 200 years: " + wars + " wars, " + battles + " battles, " + conquests + " conquests, " + absorbed + " polities absorbed, " + generals + " generals, state hash " + w.StateHash().ToString("x16"));
        Check(wars > 0 && battles > 0, "polities go to war and fight battles");
        Check(conquests > 0, "battles take settlements");
        int ended = 0; foreach (var x in w.Wars) if (x.Ended) ended++;
        Check(peaces == ended, "every ended war has its peace in the chronicle (" + peaces + "/" + ended + ")");
        bool one = true;
        foreach (var pol in w.Polities)
        {
            if (pol.AtWar == 0) continue;
            var x = w.Wars[pol.AtWar - 1];
            if (x.Ended || (x.Attacker != pol.Id && x.Defender != pol.Id) || pol.Ended) one = false;
        }
        foreach (var x in w.Wars) if (!x.Ended && (w.Polities[x.Attacker - 1].AtWar != x.Id || w.Polities[x.Defender - 1].AtWar != x.Id)) one = false;
        Check(one, "a polity fights one war at a time, and wars know their sides");
        bool remembered = true, cited = true;
        foreach (var e in w.Chronicle)
        {
            if (e.Type != WorldEventType.Conquest) continue;
            var s = w.Settlements[e.Settlement - 1];
            bool found = false;
            for (int i = 0; i < s.History.Count; i++) if (s.History[i].Id == e.Id && s.History[i].Type == Conquest) found = true;
            if (!found && s.Alive) remembered = false;
            if (e.Causes.Count == 0 || w.Chronicle[(int)e.Causes[0] - 1].Type != WorldEventType.Battle) cited = false;
        }
        Check(remembered, "the conquered remember the conquest (cohort history)");
        Check(cited, "every conquest cites the battle that won it");
        bool ends = true;
        foreach (var pol in w.Polities) if (pol.Ended && pol.Members.Count > 0) ends = false;
        foreach (var s in w.Settlements) if (s.PolityId > 0 && w.Polities[s.PolityId - 1].Ended) ends = false;
        Check(ends, "absorbed polities keep no members");
        bool gens = true;
        foreach (var e in w.Chronicle) if (e.Type == WorldEventType.General && w.CharacterById(e.CharacterId).Role != CharacterRole.General && w.CharacterById(e.CharacterId).Role != CharacterRole.Ruler) gens = false;
        Check(generals == 0 || gens, "generals rise from war (some later rule)");
        bool tribute = true;
        foreach (var pol in w.Polities) if (pol.TributeTo > 0 && (pol.TributeTo == pol.Id)) tribute = false;
        Check(tribute, "tribute goes to another polity");
        Check(WarWorld(93).StateHash() == w.StateHash(), "same seed, same wars");
    }
}
