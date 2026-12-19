using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;
using CivSim.Core.Promotion;
using CivSim.Core.Rng;
using CivSim.Core.Stats;
using static CivSim.Core.Definitions.DefaultDefs;

// Minimal dependency-free test runner (so it works offline). Easy to port to NUnit later:
// each Test_* method becomes a [Test].
public static class Program
{
    static int _checks, _failures;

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

    public static int Main()
    {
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
        Console.WriteLine();
        Console.WriteLine(_failures == 0 ? "ALL PASSED (" + _checks + " checks)" : _failures + " FAILED of " + _checks + " checks");
        return _failures == 0 ? 0 : 1;
    }

    static void Run(string name, Action a)
    {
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

    static ulong RunHistory(ulong seed)
    {
        var d = Create();
        var promoter = new Promoter(d, seed);
        var cohorts = new[] { MakeCohort(d, 100_000, 1), MakeCohort(d, 80_000, 2), MakeCohort(d, 30_000, 3) };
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
}
