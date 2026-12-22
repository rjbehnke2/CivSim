using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using CivSim.Core.Characters;
using CivSim.Core.Player;
using CivSim.Core.Rng;
using CivSim.Core.Simulation;

/// <summary>What the playtester remembers of an intervention it made: its place in the player's log and the forecast
/// it saw before acting.</summary>
public sealed class PlayMade
{
    public int LogIndex = -1;
    public bool HasForecast;
    public double Deaths, FamineRisk;
}

/// <summary>
/// What a strategy sees and may do each spring: the world and the scenario (read only, as the player sees them), its
/// own draws (U: Draws doubles from its own stream SeedMix.Of(seed, StrategyTag, strategy, season), the same number every
/// spring whatever it does), and the player's public levers: Check (refusals are counted by lever and reason), Preview
/// and Apply. Nothing else changes the world.
/// </summary>
public sealed class PlayCtx
{
    public const ulong StrategyTag = 0x9A7E;
    public const int Draws = 32;

    public readonly World W;
    public readonly ScenarioState St;
    public readonly GameResult R;
    public readonly double[] U = new double[Draws];
    public int Acted;
    private readonly int _strategy;
    private readonly Dictionary<int, PlayMade> _made;

    public PlayCtx(World w, ScenarioState st, GameResult r, int strategy, Dictionary<int, PlayMade> made)
    {
        W = w; St = st; R = r; _strategy = strategy; _made = made;
    }

    public SimParams P { get { return W.Params; } }
    public double Influence { get { return W.Player.Influence; } }

    public void NewSpring()
    {
        var rng = new Pcg32(SeedMix.Of(W.Seed, StrategyTag, (ulong)_strategy, (ulong)(uint)W.Season));
        for (int i = 0; i < Draws; i++) U[i] = rng.NextDouble();
        Acted = 0;
    }

    /// <summary>PlayerSystem.Check, counting the plan and any refusal (reason with names taken out).</summary>
    public bool Can(InterventionPlan plan)
    {
        R.Checked[plan.Kind] = (R.Checked.TryGetValue(plan.Kind, out var n) ? n : 0) + 1;
        string why;
        bool ok;
        try { ok = PlayerSystem.Check(W, plan, out why); }
        catch (Exception e) { ok = false; why = "EXCEPTION " + e.GetType().Name + ": " + e.Message; }
        if (!ok) Refuse(plan.Kind, why);
        return ok;
    }

    public void Refuse(LeverKind k, string why)
    {
        var key = (k, Reason(why));
        R.Refusals[key] = (R.Refusals.TryGetValue(key, out var n) ? n : 0) + 1;
    }

    private static readonly Regex Names = new Regex(@"\b[A-Z][\p{L}'\-]*(\s+[A-Z][\p{L}'\-]*)*\b", RegexOptions.Compiled);
    private static readonly Regex Numbers = new Regex(@"\d+(\.\d+)?", RegexOptions.Compiled);

    /// <summary>A refusal reason as a key: names and numbers replaced ("Velmor is already under drought" -> "X is
    /// already under drought").</summary>
    public static string Reason(string why)
    {
        if (string.IsNullOrEmpty(why)) return "(no reason given)";
        if (why.StartsWith("EXCEPTION")) return why;
        return Numbers.Replace(Names.Replace(why, "X"), "N");
    }

    /// <summary>PlayerSystem.Preview, guarded (an exception counts as a refusal and gives null).</summary>
    public Forecast Preview(InterventionPlan plan)
    {
        R.Forecasts++;
        try { return PlayerSystem.Preview(W, plan); }
        catch (Exception e) { Refuse(plan.Kind, "EXCEPTION in Preview " + e.GetType().Name + ": " + e.Message); return null; }
    }

    public double Cost(InterventionPlan plan) { return PlayerSystem.Cost(W, plan); }

    /// <summary>Carries out a plan (Check first). The forecast (if given, else one is made) is kept for the accuracy
    /// report.</summary>
    public Intervention Do(InterventionPlan plan, Forecast f = null)
    {
        if (!Can(plan)) return null;
        if (f == null) f = Preview(plan);
        Intervention iv;
        try { iv = PlayerSystem.Apply(W, plan); }
        catch (Exception e) { Refuse(plan.Kind, "EXCEPTION in Apply " + e.GetType().Name + ": " + e.Message); return null; }
        if (iv == null) { Refuse(plan.Kind, "Apply refused after Check passed"); return null; }
        var m = new PlayMade { LogIndex = W.Player.Log.Count - 1 };
        if (f != null) { m.HasForecast = true; m.Deaths = f.Deaths; m.FamineRisk = f.FamineRisk; }
        _made[iv.Id] = m;
        Acted++;
        return iv;
    }

    // ---------- reading the world ----------

    public List<Settlement> Living()
    {
        var l = new List<Settlement>();
        foreach (var s in W.Settlements) if (s.Alive && s.Population > 0) l.Add(s);
        return l;
    }

    /// <summary>M17: the living towns of a regional scenario's region (all living towns for any other scenario).</summary>
    public List<Settlement> RegionLiving()
    {
        if (St == null || St.Region.Count == 0) return Living();
        var l = new List<Settlement>();
        foreach (int id in St.Region) { var s = W.Settlements[id - 1]; if (s.Alive && s.Population > 0) l.Add(s); }
        return l;
    }

    /// <summary>M17: the realms holding a region town now.</summary>
    public HashSet<int> RegionPolities()
    {
        var h = new HashSet<int>();
        if (St != null) foreach (int id in St.Region) { int pol = W.Settlements[id - 1].PolityId; if (pol > 0) h.Add(pol); }
        return h;
    }

    public Settlement Town(int id) { return id > 0 && id <= W.Settlements.Count && W.Settlements[id - 1].Alive && W.Settlements[id - 1].Population > 0 ? W.Settlements[id - 1] : null; }

    public Polity Pol(int id) { return id > 0 && id <= W.Polities.Count && !W.Polities[id - 1].Ended ? W.Polities[id - 1] : null; }

    public double StoresYears(Settlement s)
    {
        double c = Simulator.AnnualConsumption(s, P);
        return c > 0 ? s.FoodStores / c : 10;
    }

    /// <summary>A rough hunger reading (higher = nearer famine): an open famine, food satisfaction short of 1, thin
    /// stores, tired soil.</summary>
    public double Hunger(Settlement s)
    {
        return (s.OpenFamine != null ? 1 : 0) + 3 * Math.Max(0, 1 - s.FoodSatisfaction) + 0.5 * Math.Max(0, 1 - StoresYears(s)) + Math.Max(0, 0.8 - s.SoilQuality);
    }

    public List<Character> NotablesIn(int polity)
    {
        var l = new List<Character>();
        foreach (var c in W.Characters)
            if (c.Status == CharacterStatus.Active && c.Settlement > 0 && W.Settlements[c.Settlement - 1].PolityId == polity) l.Add(c);
        return l;
    }

    public Character Active(int id) { return id > 0 && id <= W.Characters.Count && W.CharacterById(id).Status == CharacterStatus.Active ? W.CharacterById(id) : null; }

    /// <summary>Polities with a member linked to one of pol's members.</summary>
    public List<Polity> Neighbours(Polity pol)
    {
        var ids = new SortedSet<int>();
        foreach (int m in pol.Members)
        {
            var s = W.Settlements[m - 1];
            if (!s.Alive) continue;
            foreach (var (o, _) in Links.Neighbours(W, s))
                if (o.Alive && o.PolityId > 0 && o.PolityId != pol.Id && !W.Polities[o.PolityId - 1].Ended) ids.Add(o.PolityId);
        }
        var l = new List<Polity>();
        foreach (int id in ids) l.Add(W.Polities[id - 1]);
        return l;
    }

    public int LivingMembers(Polity pol)
    {
        int n = 0;
        foreach (int id in pol.Members) { var s = W.Settlements[id - 1]; if (s.Alive && s.Population > 0) n++; }
        return n;
    }

    public War WarOf(Polity pol) { return pol != null && pol.AtWar > 0 && pol.AtWar <= W.Wars.Count ? W.Wars[pol.AtWar - 1] : null; }

    public int Enemy(Polity pol) { var war = WarOf(pol); return war == null ? 0 : war.Attacker == pol.Id ? war.Defender : war.Attacker; }

    public static bool Ruled(Polity pol) { return !pol.Ended && pol.Government == Government.Chiefdom && pol.Ruler > 0 && pol.Dynasty > 0; }

    /// <summary>A living settlement two links away and not linked directly (where a pass could open), the first by id.</summary>
    public Settlement TwoAway(Settlement s, Func<Settlement, bool> want = null)
    {
        var near = new HashSet<int> { s.Id };
        var first = new List<Settlement>();
        foreach (var (o, _) in Links.Neighbours(W, s)) if (near.Add(o.Id)) first.Add(o);
        Settlement best = null;
        foreach (var f in first)
            foreach (var (o, _) in Links.Neighbours(W, f))
                if (o.Alive && o.Population > 0 && !near.Contains(o.Id) && (want == null || want(o)) && (best == null || o.Id < best.Id)) best = o;
        return best;
    }

    public List<Settlement> LinkedTo(Settlement s)
    {
        var l = new List<Settlement>();
        foreach (var (o, _) in Links.Neighbours(W, s)) if (o.Alive && o.Population > 0) l.Add(o);
        l.Sort((a, b) => a.Id.CompareTo(b.Id));
        return l;
    }
}

/// <summary>A strategy: how a bot player chooses interventions each spring. Index fixes its RNG stream.</summary>
public abstract class PlayStrategy
{
    public abstract string Name { get; }
    public abstract int Index { get; }
    public virtual StorytellerMode Mode { get { return StorytellerMode.Off; } }
    public virtual void Act(PlayCtx c) { }

    /// <summary>The strategies by name; greedy and thrifty take the scenario's planner.</summary>
    public static readonly string[] Names = { "none", "random", "calm", "drama", "chaos", "greedy", "thrifty" };

    public static PlayStrategy Make(string name, string scenario)
    {
        switch (name)
        {
            case "none": return new NoneStrategy();
            case "random": return new RandomStrategy();
            case "calm": return new StorytellerStrategy(StorytellerMode.Calm, 2);
            case "drama": return new StorytellerStrategy(StorytellerMode.Drama, 3);
            case "chaos": return new StorytellerStrategy(StorytellerMode.Chaos, 4);
            case "greedy": return new GreedyStrategy(Planner.For(scenario), false);
            case "thrifty": return new GreedyStrategy(Planner.For(scenario), true);
        }
        throw new ArgumentException("no such strategy: " + name + " (" + string.Join(", ", Names) + ", all)");
    }
}

/// <summary>The baseline: no interventions at all.</summary>
public sealed class NoneStrategy : PlayStrategy
{
    public override string Name { get { return "none"; } }
    public override int Index { get { return 0; } }
}

/// <summary>The storyteller plays (Calm, Drama or Chaos, from its own pool); the player does nothing.</summary>
public sealed class StorytellerStrategy : PlayStrategy
{
    private readonly StorytellerMode _mode; private readonly int _index;
    public StorytellerStrategy(StorytellerMode mode, int index) { _mode = mode; _index = index; }
    public override string Name { get { return _mode.ToString().ToLowerInvariant(); } }
    public override int Index { get { return _index; } }
    public override StorytellerMode Mode { get { return _mode; } }
}

/// <summary>
/// Now and then (a quarter of springs) an affordable random valid plan: a lever drawn from every lever there is (so
/// levers added later are tried too), aimed at random (a living settlement, a neighbour or one two links away for
/// passes, an active notable, a living realm and another, a house), with random strength, span and reach, cheapened
/// until it fits the influence left (strength, then one year, then no reach). Up to Attempts plans a spring; the first
/// the levers accept is made. Draws: U[0] whether, then 7 per attempt.
/// </summary>
public sealed class RandomStrategy : PlayStrategy
{
    public const int Attempts = 4;
    public const double Rate = 0.25;
    public override string Name { get { return "random"; } }
    public override int Index { get { return 1; } }
    private static readonly int LeverCount = Enum.GetValues(typeof(LeverKind)).Length;

    public override void Act(PlayCtx c)
    {
        if (c.U[0] >= Rate) return;
        var towns = c.Living();
        if (towns.Count == 0) return;
        var people = new List<Character>();
        foreach (var ch in c.W.Characters) if (ch.Status == CharacterStatus.Active) people.Add(ch);
        var pols = new List<Polity>();
        foreach (var pol in c.W.Polities) if (!pol.Ended) pols.Add(pol);
        var houses = new List<int>();
        foreach (var s in towns) foreach (var h in s.Houses) houses.Add(h.Id);
        for (int a = 0; a < Attempts; a++)
        {
            int o = 1 + 7 * a;
            var plan = Build(c, (LeverKind)Math.Min(LeverCount - 1, (int)(c.U[o] * LeverCount)), c.U, o + 1, towns, people, pols, houses);
            if (plan == null) continue;
            Fit(c, plan);
            if (c.Do(plan) != null) return;
        }
    }

    public static InterventionPlan Build(PlayCtx c, LeverKind kind, double[] u, int o, List<Settlement> towns, List<Character> people, List<Polity> pols, List<int> houses)
    {
        var d = PlayerSystem.Def(kind);
        var plan = new InterventionPlan
        {
            Kind = kind, Strength = 0.2 + 0.6 * u[o],
            Years = d.MaxYears == 0 ? 1 : 1 + Math.Min(Math.Min(3, d.MaxYears) - 1, (int)(u[o + 1] * Math.Min(3, d.MaxYears))),
            Radius = Math.Min(Math.Min(1, d.MaxRadius), (int)(u[o + 2] * (Math.Min(1, d.MaxRadius) + 1))),
        };
        if (d.MaxYears == 0) plan.Years = 0;
        double v = u[o + 3], v2 = u[o + 4];
        switch (d.Target)
        {
            case LeverTarget.Settlement:
            case LeverTarget.Link:
            {
                var s = towns[Math.Min(towns.Count - 1, (int)(v * towns.Count))];
                plan.Settlement = s.Id;
                if (d.Target == LeverTarget.Link)
                {
                    Settlement other;
                    if (kind == LeverKind.OpenPass) other = c.TwoAway(s);
                    else { var n = c.LinkedTo(s); other = n.Count == 0 ? null : n[Math.Min(n.Count - 1, (int)(v2 * n.Count))]; }
                    if (other == null) return null;
                    plan.Other = other.Id;
                }
                if (kind == LeverKind.Raise) { plan.Years = 0; }
                break;
            }
            case LeverTarget.Character:
            {
                if (people.Count == 0) return null;
                var ch = people[Math.Min(people.Count - 1, (int)(v * people.Count))];
                plan.Character = ch.Id;
                if (kind == LeverKind.Vision) plan.Ambition = (AmbitionKind)(1 + Math.Min(5, (int)(v2 * 6)));
                if (kind == LeverKind.Whisper)
                {
                    if (v2 < 0.5 && pols.Count > 0) { plan.GrudgeKind = GrudgeTarget.Polity; plan.GrudgeTarget = pols[Math.Min(pols.Count - 1, (int)(2 * v2 * pols.Count))].Id; }
                    else { if (people.Count < 2) return null; plan.GrudgeKind = GrudgeTarget.Character; plan.GrudgeTarget = people[Math.Min(people.Count - 1, (int)((2 * v2 - 1) * people.Count))].Id; }
                }
                if (kind == LeverKind.Inspire)
                {
                    var beliefs = new List<int>();
                    foreach (var idea in c.W.Ideas) if (!idea.Extinct && idea.ExtinctSeason == 0 && idea.Holders > 0) beliefs.Add(idea.Id);
                    int k = (int)(v2 * (beliefs.Count + 1));
                    plan.Idea = k >= beliefs.Count ? 0 : beliefs[k];
                }
                break;
            }
            case LeverTarget.Polity:
            {
                if (pols.Count == 0) return null;
                plan.Polity = pols[Math.Min(pols.Count - 1, (int)(v * pols.Count))].Id;
                if (pols.Count > 1)
                {
                    int j = Math.Min(pols.Count - 2, (int)(v2 * (pols.Count - 1)));
                    var other = pols[j >= pols.FindIndex(x => x.Id == plan.Polity) ? j + 1 : j];
                    plan.OtherPolity = other.Id;
                }
                break;
            }
            case LeverTarget.House:
            {
                if (houses.Count == 0) return null;
                plan.House = houses[Math.Min(houses.Count - 1, (int)(v * houses.Count))];
                break;
            }
        }
        // Fate and realm extras: a sign, a condition, a plan to carry out (meanings are the levers'; random here).
        plan.Sign = u[o + 5] < 0.5 ? 1 : -1;
        plan.Condition = (int)(u[o + 5] * 8);
        if (kind == LeverKind.Contingency)
            plan.Then = new InterventionPlan { Kind = u[o + 4] < 0.5 ? LeverKind.Bounty : LeverKind.EasePlague, Settlement = plan.Settlement, Strength = 0.5, Years = 1 };
        if (plan.Polity == 0 && pols.Count > 0 && d.Category == LeverCategory.Fate) plan.Polity = pols[Math.Min(pols.Count - 1, (int)(v2 * pols.Count))].Id;
        return plan;
    }

    /// <summary>Cheapens a plan until it fits the influence left: strength down (x 0.6, then 0.15), then one year,
    /// then no reach (as the storyteller does).</summary>
    public static void Fit(PlayCtx c, InterventionPlan plan)
    {
        if (c.Cost(plan) <= c.Influence) return;
        double s0 = plan.Strength;
        foreach (double s in new[] { s0 * 0.6, 0.15 })
        {
            plan.Strength = Math.Min(s0, s);
            if (c.Cost(plan) <= c.Influence) return;
        }
        if (PlayerSystem.Def(plan.Kind).MaxYears > 0) plan.Years = 1;
        if (c.Cost(plan) <= c.Influence) return;
        plan.Radius = 0;
    }
}

/// <summary>A candidate plan with the value a planner puts on it (in the scenario's own units, see Planner) and its
/// cost.</summary>
public sealed class PlayCandidate
{
    public InterventionPlan Plan;
    public double Value, Cost;
    public Forecast Forecast;
    public double Ratio { get { return Value / Math.Max(1e-9, Cost); } }
}

/// <summary>
/// Greedy: each spring, the scenario's planner lists plans that serve its goal, each valued (from Preview forecasts
/// for the levers that have them, from the state for the rest); the plan with the most value per influence is made if
/// it clears the planner's threshold, and then the next (at most MaxPerSpring). Thrifty: the same planner, but only in
/// an emergency (the planner's), and then only the single best plan. Draws: none (the planners are deterministic).
/// </summary>
public sealed class GreedyStrategy : PlayStrategy
{
    public const int MaxPerSpring = 2;
    private readonly Planner _planner; private readonly bool _thrifty;
    public GreedyStrategy(Planner planner, bool thrifty) { _planner = planner; _thrifty = thrifty; }
    public override string Name { get { return _thrifty ? "thrifty" : "greedy"; } }
    public override int Index { get { return _thrifty ? 6 : 5; } }

    public override void Act(PlayCtx c)
    {
        if (c.St.Outcome != 0) return;
        if (_thrifty && !_planner.Emergency(c)) return;
        int max = _thrifty ? 1 : MaxPerSpring;
        for (int k = 0; k < max; k++)
        {
            var list = new List<PlayCandidate>();
            _planner.Candidates(c, list);
            PlayCandidate best = null;
            foreach (var cand in list)
                if (cand.Value > 0 && cand.Ratio >= _planner.Threshold * (_thrifty ? 0.5 : 1) && (best == null || cand.Ratio > best.Ratio)) best = cand;
            if (best == null || c.Do(best.Plan, best.Forecast) == null) return;
        }
    }
}
