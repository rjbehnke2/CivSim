using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CivSim.Core.Player;
using CivSim.Core.Simulation;

/// <summary>
/// The bot playtester (M14): `civsim play` plays scenarios with simple strategies over many seeds and reports how they
/// fare, what each lever costs, is refused for and pays, how good the forecasts are, and how busy the storyteller is.
///
///   civsim play [--scenario id|all] [--strategy name|all] [--seeds N] [--first-seed N] [--settlements S]
///               [--warmup Y] [--twins K] [--tuned off|on|both]
///   civsim play --forecast N [--starts 60,80] [--levers Drought,Flood,...] [--targets any|hungry]   (PlayForecast.cs: forecasts against twins)
///   civsim play --diag darkage|peace|craft|war [--seeds N] [--strategy greedy] [--town T]   (PlayProbe.cs: M18 planner diagnostics)
///
/// Each game: a world from the seed, warmed up Y years (default 60), then the scenario started and played to its
/// outcome, the strategy choosing each spring through the public levers (Check, Preview, Apply) within influence.
/// Strategies: none, random, calm / drama / chaos (the storyteller, no player actions), greedy and thrifty (the
/// scenario's heuristic, PlayPlanners.cs). Payoff (for tuning only, never shown to players): for up to K player
/// interventions a game (default 2; different levers first), a twin world replays the same log without that one
/// action to its own outcome; payoff = the game's final progress minus the twin's. Determinism makes this exact.
/// --tuned on plays with the proposals in PlayTuning (in this process only); both plays before and after and compares.
/// </summary>
public static class Play
{
    public static int Run(Dictionary<string, string> opt)
    {
        string scen = Str(opt, "scenario", "all"), strat = Str(opt, "strategy", "all"), tuned = Str(opt, "tuned", "off");
        int seeds = Int(opt, "seeds", 24), first = Int(opt, "first-seed", 1);
        var cfg = new PlayConfig { Settlements = Int(opt, "settlements", 50), Warmup = Int(opt, "warmup", 60), Twins = Int(opt, "twins", 2) };
        if (opt.ContainsKey("probe")) return PlayProbe.Run(Int(opt, "probe", 4), first, cfg);
        if (opt.ContainsKey("diag")) return PlayDiag.Run(Str(opt, "diag", "darkage"), seeds, first, cfg, strat == "greedy", Int(opt, "town", -1)); // M18
        PlayForecast.Hungry = Str(opt, "targets", "any") == "hungry";
        if (opt.ContainsKey("forecast")) return PlayForecast.Run(Int(opt, "forecast", 8), first, cfg, Str(opt, "starts", null), Str(opt, "levers", null));
        var scenarios = scen == "all" ? Scenarios.All.Select(d => d.Id).ToArray() : scen.Split(',');
        foreach (var s in scenarios) if (Scenarios.Def(s) == null) { Console.Error.WriteLine("no such scenario: " + s + " (" + string.Join(", ", Scenarios.All.Select(d => d.Id)) + ", all)"); return 2; }
        var strategies = strat == "all" ? PlayStrategy.Names : strat.Split(',');
        foreach (var s in strategies) if (Array.IndexOf(PlayStrategy.Names, s) < 0) { Console.Error.WriteLine("no such strategy: " + s + " (" + string.Join(", ", PlayStrategy.Names) + ", all)"); return 2; }
        if (tuned != "off" && tuned != "on" && tuned != "both") { Console.Error.WriteLine("--tuned takes off, on or both"); return 2; }

        Console.WriteLine($"civsim play: {seeds} seeds ({first}..{first + seeds - 1}) x {scenarios.Length} scenarios x {strategies.Length} strategies; {cfg.Settlements} settlements, warm-up {cfg.Warmup} years, up to {cfg.Twins} twins a game");
        Report before = null, after = null;
        if (tuned != "on")
        {
            PlayTuning.Restore();
            before = Measure(seeds, first, scenarios, strategies, cfg);
            Print(before, "BASELINE (shipped parameters)");
        }
        if (tuned != "off")
        {
            var t = PlayTuning.Proposed();
            var tcfg = new PlayConfig { Settlements = cfg.Settlements, Warmup = cfg.Warmup, Twins = cfg.Twins, Tuning = t };
            t.ApplyDefs();
            try { after = Measure(seeds, first, scenarios, strategies, tcfg); }
            finally { PlayTuning.Restore(); }
            Print(after, "TUNED (PlayTuning proposals, in this process only)");
            PrintTuning(t);
        }
        if (before != null && after != null) Compare(before, after);
        return 0;
    }

    // ---------- measuring ----------

    public sealed class Report
    {
        public GameResult[] Games;
        public int Twins, IdentityChecks, IdentityFailures;
        public readonly List<string> TwinErrors = new List<string>();
        public readonly List<string> IdentityNotes = new List<string>();
        public double GameSeconds, TwinSeconds;
        public string[] Scenarios, Strategies;
        public PlayConfig Cfg;
    }

    public static Report Measure(int seeds, int first, string[] scenarios, string[] strategies, PlayConfig cfg)
    {
        var rep = new Report { Scenarios = scenarios, Strategies = strategies, Cfg = cfg };
        var jobs = new List<(ulong seed, string scen, string strat)>();
        foreach (var sc in scenarios) foreach (var stg in strategies) for (int i = 0; i < seeds; i++) jobs.Add(((ulong)(first + i), sc, stg));
        rep.Games = new GameResult[jobs.Count];
        var sw = Stopwatch.StartNew();
        int done = 0;
        Parallel.For(0, jobs.Count, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
        {
            var (seed, sc, stg) = jobs[i];
            rep.Games[i] = PlayGame.Play(seed, sc, PlayStrategy.Make(stg, sc), cfg);
            int d = System.Threading.Interlocked.Increment(ref done);
            if (d % 20 == 0 || d == jobs.Count) Console.Error.Write($"\r  games {d}/{jobs.Count} ({sw.Elapsed.TotalSeconds:F0}s)   ");
        });
        Console.Error.WriteLine();
        rep.GameSeconds = sw.Elapsed.TotalSeconds;

        // twins: up to cfg.Twins player interventions a game (different levers first, then spread out), and an
        // identity replay (nothing left out) for the first few games with player actions
        var twinJobs = new List<(GameResult g, IvRecord iv)>();
        int identity = 0;
        foreach (var g in rep.Games)
        {
            if (g.Error != null || g.Unavailable != null || g.Log == null) continue;
            var mine = g.Ivs.Where(v => !v.ByStoryteller && v.LogIndex >= 0).ToList();
            if (mine.Count == 0) continue;
            if (identity < 4) { twinJobs.Add((g, null)); identity++; }
            foreach (var iv in Pick(mine, cfg.Twins)) twinJobs.Add((g, iv));
        }
        sw.Restart(); done = 0;
        var twinOut = new TwinResult[twinJobs.Count];
        Parallel.For(0, twinJobs.Count, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
        {
            var (g, iv) = twinJobs[i];
            twinOut[i] = iv == null ? PlayGame.Twin(g.Seed, cfg, g.Log, -1, 0, 0, 0) : PlayGame.Twin(g.Seed, cfg, g.Log, iv.LogIndex, iv.Target, iv.Season, iv.WindowEnd);
            int d = System.Threading.Interlocked.Increment(ref done);
            if (d % 20 == 0 || d == twinJobs.Count) Console.Error.Write($"\r  twins {d}/{twinJobs.Count} ({sw.Elapsed.TotalSeconds:F0}s)   ");
        });
        if (twinJobs.Count > 0) Console.Error.WriteLine();
        rep.TwinSeconds = sw.Elapsed.TotalSeconds;
        for (int i = 0; i < twinJobs.Count; i++)
        {
            var (g, iv) = twinJobs[i]; var t = twinOut[i];
            if (t.Error != null) { rep.TwinErrors.Add($"{g.Scenario}/{g.Strategy}/seed {g.Seed}: {t.Error}"); continue; }
            if (iv == null)
            {
                rep.IdentityChecks++;
                bool same = t.Hash == g.FinalHash && t.FinalSeason == g.FinalSeason && t.Outcome == g.Outcome && t.Refused == 0;
                if (!same) { rep.IdentityFailures++; rep.IdentityNotes.Add($"{g.Scenario}/{g.Strategy}/seed {g.Seed}: replay hash {t.Hash:x16} season {t.FinalSeason} vs game {g.FinalHash:x16} season {g.FinalSeason}, refused {t.Refused}"); }
                continue;
            }
            rep.Twins++;
            iv.Payoff = g.Progress - t.Progress;
            iv.WinDelta = (g.Outcome == 1 ? 1 : 0) - (t.Outcome == 1 ? 1 : 0);
            iv.TwinRefused = t.Refused;
            iv.TwinFamineAtTarget = t.FamineAtTarget ? 1 : 0;
        }
        return rep;
    }

    private static IEnumerable<IvRecord> Pick(List<IvRecord> ivs, int k)
    {
        if (k <= 0) yield break;
        var chosen = new List<IvRecord>();
        var kinds = new HashSet<LeverKind>();
        foreach (var iv in ivs) if (chosen.Count < k && kinds.Add(iv.Kind)) chosen.Add(iv);
        for (int i = 0; chosen.Count < k && i < ivs.Count; i++)
        {
            var iv = ivs[(int)((long)i * ivs.Count / Math.Max(1, k)) % ivs.Count];
            if (!chosen.Contains(iv)) chosen.Add(iv);
            else foreach (var o in ivs) if (!chosen.Contains(o)) { chosen.Add(o); break; }
        }
        foreach (var iv in chosen) yield return iv;
    }

    // ---------- the report ----------

    private static void Section(string s) { Console.WriteLine(); Console.WriteLine(s); }

    public static void Print(Report r, string title)
    {
        Console.WriteLine();
        Console.WriteLine(new string('=', 100));
        Console.WriteLine(title);
        Console.WriteLine(new string('=', 100));
        Console.WriteLine($"{r.Games.Length} games in {r.GameSeconds:F0}s, {r.Twins} payoff twins and {r.IdentityChecks} identity replays in {r.TwinSeconds:F0}s");

        Section("1. Scenarios x strategies (won % / lost %, score mean +- sd, progress, influence spent, thrift part of the score, years to the outcome, interventions a game: player + storyteller)");
        Console.WriteLine($"  {"scenario",-8} {"strategy",-8} {"games",5} {"won",5} {"lost",5} {"score",12} {"prog",5} {"spent",6} {"thrift",6} {"years",5} {"yrs(win)",8} {"yrs(loss)",9} {"ivs",8}");
        foreach (var sc in r.Scenarios)
        {
            foreach (var stg in r.Strategies)
            {
                var gs = r.Games.Where(g => g.Scenario == sc && g.Strategy == stg).ToList();
                var ok = gs.Where(g => g.Error == null && g.Unavailable == null).ToList();
                int unav = gs.Count(g => g.Unavailable != null), err = gs.Count(g => g.Error != null);
                if (ok.Count == 0) { Console.WriteLine($"  {sc,-8} {stg,-8} {0,5}   (unavailable {unav}, errors {err})"); continue; }
                var wins = ok.Where(g => g.Outcome == 1).ToList(); var losses = ok.Where(g => g.Outcome == -1).ToList();
                string extra = (unav > 0 ? $"  unavailable {unav}" : "") + (err > 0 ? $"  ERRORS {err}" : "") + (ok.Any(g => g.Outcome == 0) ? $"  undecided {ok.Count(g => g.Outcome == 0)}" : "");
                Console.WriteLine($"  {sc,-8} {stg,-8} {ok.Count,5} {Pct(wins.Count, ok.Count),5} {Pct(losses.Count, ok.Count),5} {ok.Average(g => g.Score),5:F1} +-{Sd(ok.Select(g => g.Score)),4:F1} {ok.Average(g => g.Progress),5:F2} {ok.Average(g => g.Spent),6:F0} {ok.Average(g => g.ThriftScore),6:F1} {ok.Average(g => g.Years),5:F0} {Avg(wins.Select(g => g.Years)),8} {Avg(losses.Select(g => g.Years)),9} {ok.Average(g => g.PlayerIvs),4:F1}+{ok.Average(g => g.StorytellerIvs),3:F1}{extra}");
            }
        }
        var unavail = r.Games.Where(g => g.Unavailable != null).GroupBy(g => g.Scenario + ": " + g.Unavailable).ToList();
        foreach (var u in unavail) Console.WriteLine($"  unavailable: {u.Key} ({u.Count()} games)");

        Section("2. Levers (player uses by strategy; mean cost; checks and refusals by reason; payoff = final progress minus the twin's without it)");
        var all = r.Games.Where(g => g.Error == null && g.Unavailable == null).ToList();
        var lines = new List<(LeverKind k, double per100, int n)>();
        foreach (LeverKind k in Enum.GetValues(typeof(LeverKind)))
        {
            var uses = all.SelectMany(g => g.Ivs.Where(v => v.Kind == k && !v.ByStoryteller).Select(v => (g, v))).ToList();
            var st = all.SelectMany(g => g.Ivs.Where(v => v.Kind == k && v.ByStoryteller)).ToList();
            int checks = all.Sum(g => g.Checked.TryGetValue(k, out var n) ? n : 0);
            var refusals = all.SelectMany(g => g.Refusals.Where(kv => kv.Key.Item1 == k)).GroupBy(kv => kv.Key.Item2).Select(gr => (why: gr.Key, n: gr.Sum(kv => kv.Value))).OrderByDescending(x => x.n).ToList();
            int refused = refusals.Sum(x => x.n);
            if (uses.Count == 0 && st.Count == 0 && checks == 0) continue;
            var by = uses.GroupBy(x => x.g.Strategy).Select(gr => gr.Key + " " + gr.Count()).ToList();
            var tw = uses.Where(x => !double.IsNaN(x.v.Payoff)).Select(x => x.v).ToList();
            string pay = "";
            if (tw.Count > 0)
            {
                double per100 = 100 * tw.Sum(v => v.Payoff) / Math.Max(1e-9, tw.Sum(v => v.Cost));
                pay = $"payoff {tw.Average(v => v.Payoff):+0.000;-0.000} +-{Se(tw.Select(v => v.Payoff)):0.000} (n {tw.Count}), win {tw.Average(v => v.WinDelta):+0.00;-0.00}, per 100 influence {per100:+0.000;-0.000}" + (tw.Any(v => v.TwinRefused > 0) ? $", twin refusals {tw.Sum(v => v.TwinRefused)}" : "");
                lines.Add((k, per100, tw.Count));
            }
            Console.WriteLine($"  {k,-15} used {uses.Count,5} ({(by.Count > 0 ? string.Join(", ", by) : "-")}), storyteller {st.Count}; mean cost {(uses.Count > 0 ? uses.Average(x => x.v.Cost) : 0):F1}; checked {checks}, refused {refused} ({Pct(refused, checks)})");
            if (pay != "") Console.WriteLine($"  {"",-15} {pay}");
            foreach (var (why, n) in refusals.Take(3)) Console.WriteLine($"  {"",-15}   refused {n,6}: {why}");
        }
        Section("   Payoff per 100 influence by scenario (twins; n in brackets)");
        Console.WriteLine($"  {"lever",-15}" + string.Concat(r.Scenarios.Select(s => $" {s,15}")));
        foreach (LeverKind k in Enum.GetValues(typeof(LeverKind)))
        {
            var row = new List<string>(); bool any = false;
            foreach (var sc in r.Scenarios)
            {
                var tw = all.Where(g => g.Scenario == sc).SelectMany(g => g.Ivs.Where(v => v.Kind == k && !v.ByStoryteller && !double.IsNaN(v.Payoff))).ToList();
                if (tw.Count == 0) { row.Add($" {"-",15}"); continue; }
                any = true;
                row.Add($" {(100 * tw.Sum(v => v.Payoff) / Math.Max(1e-9, tw.Sum(v => v.Cost))),9:+0.000;-0.000} ({tw.Count,3})");
            }
            if (any) Console.WriteLine($"  {k,-15}" + string.Concat(row));
        }

        Section("3. Forecasts against outcomes (player interventions; forecast before acting vs the consequence report and the chronicle at the target within the forecast's horizon)");
        Console.WriteLine($"  {"lever",-15} {"n",5} {"f.deaths",9} {"rep.deaths",10} {"rep.direct",10} {"f.dFamine",9} {"famine",7} {"cited",6} {"| twins:",8} {"n",4} {"f.dFamine",9} {"obs dFamine",11}");
        foreach (LeverKind k in Enum.GetValues(typeof(LeverKind)))
        {
            var fs = all.SelectMany(g => g.Ivs.Where(v => v.Kind == k && v.HasForecast)).ToList();
            if (fs.Count == 0) continue;
            var tw = fs.Where(v => !double.IsNaN(v.TwinFamineAtTarget)).ToList();
            string twin = tw.Count > 0 ? $"{tw.Count,4} {tw.Average(v => v.FFamineRisk),9:+0.000;-0.000} {tw.Average(v => (v.FamineAtTarget ? 1 : 0) - v.TwinFamineAtTarget),11:+0.000;-0.000}" : "";
            Console.WriteLine($"  {k,-15} {fs.Count,5} {fs.Average(v => v.FDeaths),9:F0} {fs.Average(v => (double)v.ReportDeaths),10:F0} {fs.Average(v => (double)v.ReportDirectDeaths),10:F0} {fs.Average(v => v.FFamineRisk),9:+0.000;-0.000} {fs.Average(v => v.FamineAtTarget ? 1.0 : 0),7:F3} {fs.Average(v => v.FamineAtTargetCited ? 1.0 : 0),6:F3} {"|",8} {twin}");
        }

        Section("4. The storyteller (interventions per 30 years played; levers it chose; influence it spent a year)");
        foreach (var mode in new[] { "calm", "drama", "chaos" })
        {
            var gs = all.Where(g => g.Strategy == mode).ToList();
            if (gs.Count == 0) continue;
            double years = gs.Sum(g => g.Years);
            var ivs = gs.SelectMany(g => g.Ivs.Where(v => v.ByStoryteller)).ToList();
            var kinds = ivs.GroupBy(v => v.Kind).OrderByDescending(x => x.Count()).Select(x => x.Key + " " + x.Count());
            Console.WriteLine($"  {mode,-6} {30 * ivs.Count / Math.Max(1, years),5:F1} per 30 years over {years:F0} years ({ivs.Count} interventions, {ivs.Sum(v => v.Cost) / Math.Max(1, years):F1} influence a year): {string.Join(", ", kinds)}");
        }

        Section("4b. Storyteller candidates (share of the springs it was due in which each kind of plan was on its list)");
        foreach (var mode in new[] { "calm", "drama", "chaos" })
        {
            var gs = all.Where(g => g.Strategy == mode && g.Measure != null).ToList();
            int due = gs.Sum(g => g.Measure.DueSprings);
            if (due == 0) continue;
            var kinds = gs.SelectMany(g => g.Measure.Offered).GroupBy(kv => kv.Key).Select(gr => (k: gr.Key, n: gr.Sum(kv => kv.Value))).OrderByDescending(x => x.n);
            Console.WriteLine($"  {mode,-6} due {due} springs: {string.Join(", ", kinds.Select(x => x.k + " " + Pct(x.n, due)))}");
        }

        Calibration(r, all);

        Section("5. Findings");
        foreach (var f in Findings(r, lines)) Console.WriteLine("  - " + f);
    }

    /// <summary>The raw measures of the baseline (none, run to the span's end) and greedy (to its outcome), and the
    /// win rate the baseline would have at other thresholds.</summary>
    private static void Calibration(Report r, List<GameResult> all)
    {
        Section("4c. Scenario measures for the thresholds (none: run to the span's end; greedy: to its outcome). Quantiles p10/p25/p50/p75/p90, fail = hard loss");
        var p = r.Cfg.MakeParams();
        foreach (var sc in r.Scenarios)
        {
            foreach (var stg in new[] { "none", "greedy" })
            {
                var gs = all.Where(g => g.Scenario == sc && g.Strategy == stg && g.Measure != null).ToList();
                if (gs.Count == 0) continue;
                var v = gs.Select(g => g.Measure.Value).OrderBy(x => x).ToArray();
                Console.WriteLine($"  {sc,-8} {stg,-7} n {gs.Count,3}: {string.Join(" / ", new[] { .1, .25, .5, .75, .9 }.Select(q => Q(v, q).ToString("0.###")))}; fail {Pct(gs.Count(g => g.Measure.Fail), gs.Count)}");
                if (stg != "none") continue;
                Func<Func<GameResult, bool>, string> rate = win => Pct(gs.Count(win), gs.Count);
                switch (sc)
                {
                    case Scenarios.Flame: Console.WriteLine("    none would win with towns >= " + string.Join(", ", Enumerable.Range(1, 8).Select(t => t + ": " + rate(g => !g.Measure.Fail && g.Measure.Value >= t)))); break;
                    case Scenarios.Unite: Console.WriteLine("    none would win with share >= " + string.Join(", ", new[] { 0.3, 0.35, 0.4, 0.45, 0.5, 0.6 }.Select(t => t.ToString("0.##") + ": " + rate(g => g.Measure.Value >= t)))); break;
                    case Scenarios.DarkAge:
                        foreach (int f in new[] { 1, 2, 3 })
                            Console.WriteLine("    none would win with forgotten < " + f + " and town share lost < " + string.Join(", ", new[] { 0.2, 0.3, 0.4, 0.5, 0.6, 0.75 }.Select(t => t.ToString("0.##") + ": " + rate(g => g.Measure.Forgot < f && g.Measure.Value < t))));
                        break;
                    case Scenarios.City: Console.WriteLine("    none would win with growth >= " + string.Join(", ", new[] { 1.1, 1.2, 1.3, 1.4, 1.5 }.Select(t => t.ToString("0.##") + ": " + rate(g => !g.Measure.Fail && g.Measure.Value >= t))) + $" (the {p.ScenarioCityMin:N0} floor ignored; start p50 {Q(gs.Select(g => g.StartValue).OrderBy(x => x).ToArray(), .5):N0}, goal p50 {Q(gs.Select(g => g.Goal).OrderBy(x => x).ToArray(), .5):N0}, so the goal is x{Q(gs.Select(g => g.Goal / Math.Max(1, g.StartValue)).OrderBy(x => x).ToArray(), .5):0.##} the start)"); break;
                    case Scenarios.Peace: Console.WriteLine("    none would win with wars <= " + string.Join(", ", Enumerable.Range(0, 6).Select(t => t + ": " + rate(g => g.Measure.Value <= t)))); break;
                    case Scenarios.Dynasty: Console.WriteLine("    none would win with years held >= " + string.Join(", ", new[] { 25, 50, 75, 100 }.Select(t => t + ": " + rate(g => g.Measure.Value >= t - 0.01 || (!g.Measure.Fail && g.Measure.Value >= t - 1))))); break;
                    case Scenarios.Feed: Console.WriteLine("    none would win with famines per settlement-century <= " + string.Join(", ", new[] { 0.4, 0.6, 0.8, 1.0, 1.2, 1.4, 1.6, 1.8, 2.0, 2.5, 3.0 }.Select(t => t.ToString("0.#") + ": " + rate(g => g.Measure.Value <= t)))); break;
                }
            }
        }
    }

    private static double Q(double[] sorted, double q)
    {
        if (sorted.Length == 0) return double.NaN;
        double i = q * (sorted.Length - 1); int lo = (int)Math.Floor(i), hi = Math.Min(sorted.Length - 1, lo + 1);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (i - lo);
    }

    private static List<string> Findings(Report r, List<(LeverKind k, double per100, int n)> pays)
    {
        var f = new List<string>();
        var all = r.Games.Where(g => g.Error == null && g.Unavailable == null).ToList();
        var errs = r.Games.Where(g => g.Error != null).GroupBy(g => g.Error).ToList();
        foreach (var e in errs) f.Add($"EXCEPTION in {e.Count()} games ({string.Join(", ", e.Select(g => g.Scenario + "/" + g.Strategy).Distinct().Take(4))}): {e.Key}");
        foreach (var e in r.TwinErrors.Take(5)) f.Add("EXCEPTION in a twin: " + e);
        f.Add(r.IdentityFailures == 0 ? $"determinism: {r.IdentityChecks} identity replays (the log replayed with nothing left out) reached the same state hash, season and outcome as the games: Check and Preview change nothing, and the log is complete"
                                      : $"DETERMINISM BROKEN in {r.IdentityFailures} of {r.IdentityChecks} identity replays: " + string.Join("; ", r.IdentityNotes));
        foreach (var sc in r.Scenarios)
        {
            foreach (var stg in r.Strategies)
            {
                var gs = all.Where(g => g.Scenario == sc && g.Strategy == stg).ToList();
                if (gs.Count < 4) continue;
                double win = gs.Count(g => g.Outcome == 1) / (double)gs.Count;
                if (win == 1) f.Add($"{sc}/{stg}: always won ({gs.Count} games)");
                else if (win == 0) f.Add($"{sc}/{stg}: never won ({gs.Count} games; lost: {string.Join(", ", gs.Select(g => g.Outcome == -1 ? "lost" : "undecided").Distinct())})");
            }
            var none = all.Where(g => g.Scenario == sc && g.Strategy == "none").ToList();
            var greedy = all.Where(g => g.Scenario == sc && g.Strategy == "greedy").ToList();
            if (none.Count > 0 && greedy.Count > 0)
            {
                double wn = none.Count(g => g.Outcome == 1) / (double)none.Count, wg = greedy.Count(g => g.Outcome == 1) / (double)greedy.Count;
                string verdict = wn >= 0.10 && wn <= 0.30 && wg >= 0.50 && wg <= 0.75 ? "on target" : "off target";
                f.Add($"{sc}: none wins {wn:0%}, greedy {wg:0%} (target 10-30% and 50-75%: {verdict}); greedy gains {wg - wn:+0%;-0%}");
            }
        }
        foreach (LeverKind k in Enum.GetValues(typeof(LeverKind)))
        {
            int checks = all.Sum(g => g.Checked.TryGetValue(k, out var n) ? n : 0);
            int used = all.Sum(g => g.Ivs.Count(v => v.Kind == k));
            if (checks > 0 && used == 0)
            {
                var top = all.SelectMany(g => g.Refusals.Where(kv => kv.Key.Item1 == k)).GroupBy(kv => kv.Key.Item2).OrderByDescending(gr => gr.Sum(kv => kv.Value)).FirstOrDefault();
                f.Add($"{k} never passed Check ({checks} checks; mostly \"{top?.Key}\")");
            }
            var exc = all.SelectMany(g => g.Refusals.Where(kv => kv.Key.Item1 == k && kv.Key.Item2.StartsWith("EXCEPTION"))).Sum(kv => kv.Value);
            if (exc > 0) f.Add($"{k}: {exc} exceptions in Check, Preview or Apply");
            var fs = all.SelectMany(g => g.Ivs.Where(v => v.Kind == k && v.HasForecast)).ToList();
            if (fs.Count >= 10)
            {
                double fd = fs.Average(v => v.FDeaths), rd = fs.Average(v => (double)v.ReportDirectDeaths);
                if (fd > 20 && (rd < 0.5 * fd || rd > 2 * fd)) f.Add($"{k}: forecast deaths {fd:F0} against {rd:F0} in the consequence report (direct, famine and plague deaths): off by {rd / Math.Max(1, fd):F2}x");
                var tw = fs.Where(v => !double.IsNaN(v.TwinFamineAtTarget)).ToList();
                if (tw.Count >= 10)
                {
                    double ff = tw.Average(v => v.FFamineRisk), of = tw.Average(v => (v.FamineAtTarget ? 1 : 0) - v.TwinFamineAtTarget);
                    if (Math.Abs(ff - of) > 0.1 && Math.Abs(ff - of) > 2 * Se(tw.Select(v => (v.FamineAtTarget ? 1 : 0) - v.TwinFamineAtTarget))) f.Add($"{k}: forecast change in famine risk {ff:+0.00;-0.00} against {of:+0.00;-0.00} observed with twins (n {tw.Count})");
                }
            }
        }
        var good = pays.Where(x => x.n >= 8).OrderByDescending(x => x.per100).ToList();
        if (good.Count >= 2)
        {
            f.Add($"payoff per 100 influence (levers with 8+ twins): best {good[0].k} {good[0].per100:+0.000;-0.000}, then {string.Join(", ", good.Skip(1).Take(4).Select(x => x.k + " " + x.per100.ToString("+0.000;-0.000")))}; worst {good[good.Count - 1].k} {good[good.Count - 1].per100:+0.000;-0.000}");
            var pos = good.Where(x => x.per100 > 0).ToList();
            if (pos.Count >= 2 && pos[0].per100 > 3 * pos[1].per100) f.Add($"{pos[0].k} dominates: {pos[0].per100 / pos[1].per100:F1}x the payoff per influence of the next lever");
        }
        foreach (var mode in new[] { "calm", "drama", "chaos" })
        {
            var gs = all.Where(g => g.Strategy == mode).ToList();
            if (gs.Count == 0) continue;
            double years = gs.Sum(g => g.Years);
            int n = gs.Sum(g => g.StorytellerIvs);
            f.Add($"storyteller {mode}: {30 * n / Math.Max(1, years):F1} interventions per 30 years");
        }
        return f;
    }

    private static void PrintTuning(PlayTuning t)
    {
        Section("6. Tuning in force (--tuned): parameter, current, proposed, why");
        if (t.Changes.Count == 0) { Console.WriteLine("  (no proposals)"); return; }
        foreach (var c in t.Changes) Console.WriteLine($"  {c.Parameter,-36} {c.Current,-28} -> {c.Proposed,-28} {c.Why}");
    }

    private static void Compare(Report a, Report b)
    {
        Section(new string('=', 100));
        Console.WriteLine("BEFORE -> AFTER");
        Console.WriteLine($"  {"scenario",-8} {"strategy",-8} {"won before",10} {"won after",10} {"score before",12} {"score after",12} {"spent",12}");
        foreach (var sc in a.Scenarios)
            foreach (var stg in a.Strategies)
            {
                var x = a.Games.Where(g => g.Scenario == sc && g.Strategy == stg && g.Error == null && g.Unavailable == null).ToList();
                var y = b.Games.Where(g => g.Scenario == sc && g.Strategy == stg && g.Error == null && g.Unavailable == null).ToList();
                if (x.Count == 0 || y.Count == 0) continue;
                Console.WriteLine($"  {sc,-8} {stg,-8} {Pct(x.Count(g => g.Outcome == 1), x.Count),10} {Pct(y.Count(g => g.Outcome == 1), y.Count),10} {x.Average(g => g.Score),12:F1} {y.Average(g => g.Score),12:F1} {x.Average(g => g.Spent),5:F0} -> {y.Average(g => g.Spent),4:F0}");
            }
        foreach (var mode in new[] { "calm", "drama", "chaos" })
        {
            double Per30(Report r) { var gs = r.Games.Where(g => g.Strategy == mode && g.Error == null && g.Unavailable == null).ToList(); return 30 * gs.Sum(g => g.StorytellerIvs) / Math.Max(1, gs.Sum(g => g.Years)); }
            if (a.Strategies.Contains(mode)) Console.WriteLine($"  storyteller {mode}: {Per30(a):F1} -> {Per30(b):F1} interventions per 30 years");
        }
    }

    // ---------- helpers ----------

    private static string Pct(int n, int of) { return of == 0 ? "-" : (100.0 * n / of).ToString("F0") + "%"; }
    private static string Avg(IEnumerable<double> xs) { var l = xs.ToList(); return l.Count == 0 ? "-" : l.Average().ToString("F0"); }
    private static double Sd(IEnumerable<double> xs) { var l = xs.ToList(); if (l.Count < 2) return 0; double m = l.Average(); return Math.Sqrt(l.Sum(x => (x - m) * (x - m)) / (l.Count - 1)); }
    private static double Se(IEnumerable<double> xs) { var l = xs.ToList(); return l.Count < 2 ? 0 : Sd(l) / Math.Sqrt(l.Count); }
    private static int Int(Dictionary<string, string> o, string k, int def) { return o.TryGetValue(k, out var v) ? int.Parse(v, CultureInfo.InvariantCulture) : def; }
    private static string Str(Dictionary<string, string> o, string k, string def) { return o.TryGetValue(k, out var v) ? v : def; }
}
