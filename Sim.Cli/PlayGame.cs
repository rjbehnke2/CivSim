using System;
using System.Collections.Generic;
using CivSim.Core.Definitions;
using CivSim.Core.Player;
using CivSim.Core.Save;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

/// <summary>What `civsim play` needs to make a world: its size, the warm-up before the scenario starts, how many
/// counterfactual twins to run per game, and the tuning in force (null = the shipped parameters).</summary>
public sealed class PlayConfig
{
    public int Settlements = 50, Warmup = 60, Twins = 2;
    public PlayTuning Tuning;

    public SimParams MakeParams()
    {
        var p = new SimParams { Settlements = Settlements };
        if (Tuning != null) Tuning.ApplyParams(p);
        return p;
    }
}

/// <summary>One intervention made during a game: what, when, its cost and who made it; for the player's own, the
/// forecast shown before it (Preview) and what came of it (the consequence report and the chronicle at the target
/// within the forecast's horizon); and, when a twin was run without it, the payoff (scenario progress and win against
/// the twin).</summary>
public sealed class IvRecord
{
    public LeverKind Kind;
    public double Cost, Strength;
    public int Season, Years, Radius, LogIndex = -1, Target;
    public bool ByStoryteller;
    // forecast (player's only; HasForecast false for the storyteller's)
    public bool HasForecast;
    public double FDeaths, FFamineRisk;
    // outcome
    public long ReportDeaths, ReportDirectDeaths;
    public int ReportFamines, ReportEvents;
    public bool FamineAtTarget, FamineAtTargetCited;
    public int WindowEnd;
    // twin (NaN when no twin was run)
    public double Payoff = double.NaN, WinDelta = double.NaN, TwinFamineAtTarget = double.NaN;
    public int TwinRefused;
}

/// <summary>One game: a seed, a scenario and a strategy, played from the end of the warm-up to the outcome.</summary>
public sealed class GameResult
{
    public ulong Seed;
    public string Scenario, Strategy;
    public string Unavailable, Error;
    public int Target, Outcome, Since, OutcomeSeason, EndSeason, FinalSeason;
    public double Score, Progress, Thrift, ThriftScore, Spent, InfluenceStart;
    public int StorytellerIvs, PlayerIvs, HelpedBy;
    public ulong FinalHash;
    public readonly List<IvRecord> Ivs = new List<IvRecord>();
    /// <summary>Refusals the strategy met: (lever, reason) -> count.</summary>
    public readonly Dictionary<(LeverKind, string), int> Refusals = new Dictionary<(LeverKind, string), int>();
    /// <summary>Plans the strategy checked, per lever (valid or not).</summary>
    public readonly Dictionary<LeverKind, int> Checked = new Dictionary<LeverKind, int>();
    public List<PlayerAction> Log;
    public int Forecasts;
    public PlayMeasure Measure;
    public double Goal, StartValue;
    public double Years { get { return Math.Max(0, ((Outcome != 0 ? OutcomeSeason : FinalSeason) - Since) / 4.0); } }
}

/// <summary>The result of replaying a game's log with one intervention left out.</summary>
public sealed class TwinResult
{
    public int Outcome, Refused;
    public double Progress;
    public bool FamineAtTarget;
    public ulong Hash;
    public int FinalSeason;
    public string Error;
}

/// <summary>Plays games and their twins.</summary>
public static class PlayGame
{
    /// <summary>Plays one game: a fresh world from the seed, warmed up for cfg.Warmup years (from year 0), then the
    /// scenario started (with the storyteller's mode set first, for the storyteller strategies), and each spring the
    /// strategy chooses before the season's step, until the outcome.</summary>
    public static GameResult Play(ulong seed, string scenario, PlayStrategy strategy, PlayConfig cfg)
    {
        var r = new GameResult { Seed = seed, Scenario = scenario, Strategy = strategy.Name };
        try
        {
            var w = World.Create(DefaultDefs.Create(), cfg.MakeParams(), seed);
            int start = 4 * Math.Max(0, cfg.Warmup);
            while (w.Season < start) Simulator.Step(w);
            if (strategy.Mode != StorytellerMode.Off) PlayerSystem.SetStoryteller(w, strategy.Mode);
            if (!Scenarios.Available(w, scenario, out string why)) { r.Unavailable = why ?? "not available"; return r; }
            var st = Scenarios.Start(w, scenario);
            if (st == null) { r.Unavailable = "Start refused"; return r; }
            r.Target = st.Target; r.Since = st.Since; r.EndSeason = st.EndSeason; r.InfluenceStart = st.InfluenceStart; r.Goal = st.Goal; r.StartValue = st.StartValue;
            var made = new Dictionary<int, PlayMade>(); // intervention id -> its log entry and forecast
            var ctx = new PlayCtx(w, st, r, strategy.Index, made);
            int cap = st.EndSeason + 8;
            var measure = new PlayMeasure();
            while (st.Outcome == 0 && w.Season <= cap)
            {
                if (World.SeasonOfYear(w.Season) == 0) { measure.Spring(w, st); ctx.NewSpring(); strategy.Act(ctx); }
                Simulator.Step(w);
            }
            r.FinalSeason = w.Season; r.FinalHash = w.StateHash();
            if (strategy is NoneStrategy) // the baseline runs on to the span's end, for the raw measure
                while (w.Season <= st.EndSeason) { if (World.SeasonOfYear(w.Season) == 0) measure.Spring(w, st); Simulator.Step(w); }
            else if (st.Outcome != 0 && World.SeasonOfYear(w.Season) == 0) measure.Spring(w, st);
            r.Measure = measure;
            r.Outcome = st.Outcome; r.OutcomeSeason = st.Outcome != 0 ? st.OutcomeSeason : w.Season;
            r.Score = st.Score; r.Progress = st.Progress; r.Thrift = st.Thrift; r.ThriftScore = st.ThriftScore; r.Spent = st.Spent; r.HelpedBy = st.HelpedBy;
            r.Log = SaveGame.Of(w).Log;
            Collect(w, st, r, made);
        }
        catch (Exception e) { r.Error = e.GetType().Name + ": " + e.Message + " @ " + FirstFrame(e); }
        return r;
    }

    /// <summary>Every intervention made since the scenario started, with what its consequence report and the chronicle
    /// show (famine at the target within the forecast's horizon).</summary>
    private static void Collect(World w, ScenarioState st, GameResult r, Dictionary<int, PlayMade> made)
    {
        var p = w.Params;
        var x = new StoryIndex(w);
        var famines = FamineSeasons(w);
        foreach (var iv in w.Player.Interventions)
        {
            if (iv.Season < st.Since) continue;
            var d = PlayerSystem.Def(iv.Plan.Kind);
            var rec = new IvRecord
            {
                Kind = iv.Plan.Kind, Cost = iv.Cost, Strength = iv.Plan.Strength, Season = iv.Season, Years = d.MaxYears == 0 ? 0 : iv.Plan.Years,
                Radius = iv.Plan.Radius, ByStoryteller = iv.ByStoryteller, Target = AtSettlement(w, iv),
            };
            if (iv.ByStoryteller) r.StorytellerIvs++; else r.PlayerIvs++;
            if (made.TryGetValue(iv.Id, out var m))
            {
                rec.LogIndex = m.LogIndex;
                if (m.HasForecast) { rec.HasForecast = true; rec.FDeaths = m.Deaths; rec.FFamineRisk = m.FamineRisk; }
            }
            rec.WindowEnd = iv.Season + Horizon(p, d, iv.Plan) - 1;
            try
            {
                var rep = Consequences.Of(x, iv);
                rec.ReportDeaths = rep.Deaths; rec.ReportDirectDeaths = rep.DirectDeaths + rep.FamineDeaths + rep.PlagueDeaths;
                rec.ReportFamines = rep.Famines; rec.ReportEvents = rep.Direct.Count + rep.Indirect.Count;
                foreach (var e in rep.Events)
                    if (e.Type == WorldEventType.Famine && e.Settlement == rec.Target && e.Season <= rec.WindowEnd) { rec.FamineAtTargetCited = true; break; }
            }
            catch (Exception e) { r.Error = r.Error ?? "Consequences.Of: " + e.GetType().Name + ": " + e.Message; }
            rec.FamineAtTarget = FamineIn(famines, rec.Target, iv.Season, rec.WindowEnd);
            r.Ivs.Add(rec);
        }
    }

    /// <summary>The forecast's horizon in seasons (Levers.Forecast: the span plus LeverForecastAfter years; instant
    /// levers LeverForecastAfter + 1 years).</summary>
    public static int Horizon(SimParams p, LeverDef d, InterventionPlan plan)
    {
        int years = d.MaxYears == 0 ? 0 : Math.Max(1, plan.Years);
        return years > 0 ? 4 * (years + p.LeverForecastAfter) : 4 * (p.LeverForecastAfter + 1);
    }

    private static int AtSettlement(World w, Intervention iv)
    {
        try { var s = PlayerSystem.AtSettlement(w, iv.Plan); return s != null ? s.Id : 0; }
        catch { return iv.Settlements.Count > 0 ? iv.Settlements[0] : 0; }
    }

    private static Dictionary<int, List<int>> FamineSeasons(World w)
    {
        var d = new Dictionary<int, List<int>>();
        foreach (var e in w.Chronicle)
        {
            if (e.Type != WorldEventType.Famine) continue;
            if (!d.TryGetValue(e.Settlement, out var l)) d[e.Settlement] = l = new List<int>();
            l.Add(e.Season);
        }
        return d;
    }

    private static bool FamineIn(Dictionary<int, List<int>> famines, int s, int from, int to)
    {
        if (!famines.TryGetValue(s, out var l)) return false;
        foreach (int t in l) if (t >= from && t <= to) return true;
        return false;
    }

    /// <summary>The counterfactual (for tuning only; never shown to players): the same seed and parameters, the log
    /// replayed with action `skip` left out (-1: nothing left out, an identity check), each action at its season before
    /// that season's step; later actions the twin world refuses are skipped and counted. Runs to the twin's own outcome.
    /// </summary>
    public static TwinResult Twin(ulong seed, PlayConfig cfg, List<PlayerAction> log, int skip, int famineTarget, int famineFrom, int famineTo)
    {
        var t = new TwinResult();
        try
        {
            var w = World.Create(DefaultDefs.Create(), cfg.MakeParams(), seed);
            int next = 0;
            while (true)
            {
                while (next < log.Count && log[next].Season <= w.Season)
                {
                    var a = log[next];
                    if (next != skip && a.Season == w.Season) { if (!Do(w, a)) t.Refused++; }
                    next++;
                }
                var st = w.Player.Scenario;
                if (st != null && (st.Outcome != 0 || w.Season > st.EndSeason + 8)) break;
                if (st == null && w.Season > 4 * (cfg.Warmup + 400)) break;
                Simulator.Step(w);
            }
            var s2 = w.Player.Scenario;
            t.Outcome = s2 != null ? s2.Outcome : 0; t.Progress = s2 != null ? s2.Progress : 0;
            t.FinalSeason = w.Season; t.Hash = w.StateHash();
            if (famineTarget > 0) t.FamineAtTarget = FamineIn(FamineSeasons(w), famineTarget, famineFrom, famineTo);
        }
        catch (Exception e) { t.Error = e.GetType().Name + ": " + e.Message + " @ " + FirstFrame(e); }
        return t;
    }

    private static bool Do(World w, PlayerAction a)
    {
        switch (a.Kind)
        {
            case PlayerActionKind.Intervene:
                if (!PlayerSystem.Check(w, a.Plan, out _)) return false;
                return PlayerSystem.Apply(w, a.Plan.Clone()) != null;
            case PlayerActionKind.Storyteller: PlayerSystem.SetStoryteller(w, a.Mode); return true;
            case PlayerActionKind.StartScenario: return Scenarios.Start(w, a.ScenarioId, a.Target) != null;
            case PlayerActionKind.StopScenario: Scenarios.Stop(w); return true;
        }
        return false;
    }

    public static string FirstFrame(Exception e)
    {
        var s = e.StackTrace ?? "";
        int i = s.IndexOf('\n');
        return (i > 0 ? s.Substring(0, i) : s).Trim();
    }
}
