using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Player;
using CivSim.Core.Simulation;

/// <summary>
/// A scenario's greedy heuristic: plans that serve its goal, each with a value in the scenario's own units (Feed:
/// famines averted; Flame: towns won or kept for the faith; Unite: settlements gained; No dark age: technique losses
/// averted; City: share of the growth still needed; Peace: wars averted; Dynasty: throne losses averted). Values come
/// from Preview forecasts where the lever has one (the change in famine risk and deaths), and otherwise from simple
/// readings of the state (standing, shares, war urges, plots). Threshold: the least value per influence worth paying
/// for. Emergency: when the thrifty player steps in. Levers that are not possible yet (M14's realm and fate levers in
/// the skeleton) are planned anyway where they fit, so the planners use them as soon as Check lets them.
/// </summary>
public abstract class Planner
{
    public abstract double Threshold { get; }
    public abstract void Candidates(PlayCtx c, List<PlayCandidate> list);
    public abstract bool Emergency(PlayCtx c);

    public static Planner For(string scenario)
    {
        switch (scenario)
        {
            case Scenarios.Feed: return new FeedPlanner();
            case Scenarios.Flame: return new FlamePlanner();
            case Scenarios.Unite: return new UnitePlanner();
            case Scenarios.DarkAge: return new DarkAgePlanner();
            case Scenarios.City: return new CityPlanner();
            case Scenarios.Peace: return new PeacePlanner();
            case Scenarios.Dynasty: return new DynastyPlanner();
        }
        throw new ArgumentException("no planner for " + scenario);
    }

    /// <summary>A settlement lever with a forecast: checked, previewed and valued from the forecast.</summary>
    protected static PlayCandidate Env(PlayCtx c, List<PlayCandidate> list, LeverKind k, int settlement, double strength, int years, int radius, Func<Forecast, double> value, int other = 0)
    {
        var d = PlayerSystem.Def(k);
        var plan = new InterventionPlan { Kind = k, Settlement = settlement, Other = other, Strength = strength, Years = d.MaxYears == 0 ? 0 : Math.Min(years, d.MaxYears), Radius = Math.Min(radius, d.MaxRadius) };
        if (c.Cost(plan) > c.Influence) return null; // not affordable: not even worth asking
        if (!c.Can(plan)) return null;
        var f = c.Preview(plan);
        if (f == null) return null;
        var cand = new PlayCandidate { Plan = plan, Forecast = f, Cost = c.Cost(plan), Value = value(f) };
        list.Add(cand);
        return cand;
    }

    /// <summary>A plan valued from the state (no forecast needed to choose; one is still taken when it is made).</summary>
    protected static PlayCandidate Plain(PlayCtx c, List<PlayCandidate> list, InterventionPlan plan, double value)
    {
        if (value <= 0) return null;
        if (c.Cost(plan) > c.Influence) return null;
        if (!c.Can(plan)) return null;
        var cand = new PlayCandidate { Plan = plan, Cost = c.Cost(plan), Value = value };
        list.Add(cand);
        return cand;
    }

    protected static double Weight(CharacterRole r, CharacterRole best, double bestW)
    {
        return r == best ? bestW : 1;
    }

    /// <summary>Deaths averted per head (positive when the forecast expects fewer deaths).</summary>
    protected static double Saved(Forecast f, Settlement s) { return Math.Max(0, -f.Deaths) / Math.Max(1, s.Population); }
}

/// <summary>Feed them all: good years (one or two, alone or over one or two rings of neighbours) and rested soil where famine risk is highest, sickness eased
/// where an outbreak is on its way. Value: famine chance averted at the target (forecast), plus a little for plague
/// deaths averted. Emergency: famines already past 60% of what the whole span allows.</summary>
public sealed class FeedPlanner : Planner
{
    public override double Threshold { get { return 0.003; } }

    public override void Candidates(PlayCtx c, List<PlayCandidate> list)
    {
        var towns = c.RegionLiving();
        towns.Sort((a, b) => { double ha = c.Hunger(a), hb = c.Hunger(b); return ha != hb ? hb.CompareTo(ha) : a.Id.CompareTo(b.Id); });
        for (int i = 0; i < towns.Count && i < 5; i++)
        {
            var s = towns[i];
            Env(c, list, LeverKind.Bounty, s.Id, 0.6, 1, 0, f => -f.FamineRisk);
            Env(c, list, LeverKind.Bounty, s.Id, 0.6, 2, 0, f => -f.FamineRisk);
            // wider good years: the forecast's famine risk is the target's; the ring around it counts at about half
            foreach (int radius in new[] { 1, 2 })
            {
                var probe = new InterventionPlan { Kind = LeverKind.Bounty, Settlement = s.Id, Radius = radius, Years = 1, Strength = 0.6 };
                int reach = PlayerSystem.Reach(c.W, probe).Count;
                Env(c, list, LeverKind.Bounty, s.Id, 0.6, 1, radius, f => -f.FamineRisk * (1 + 0.5 * (reach - 1)));
            }
            if (s.SoilQuality < 0.85) Env(c, list, LeverKind.EnrichSoil, s.Id, 0.6, 0, 0, f => -2 * f.FamineRisk); // soil lasts beyond the forecast
        }
        var sick = new List<Settlement>();
        foreach (var s in towns) if (s.PendingOutbreaks.Count > 0 && s.PlagueEase <= 0) sick.Add(s);
        sick.Sort((a, b) => b.Population != a.Population ? b.Population.CompareTo(a.Population) : a.Id.CompareTo(b.Id));
        for (int i = 0; i < sick.Count && i < 2; i++)
        {
            var s = sick[i];
            Env(c, list, LeverKind.EasePlague, s.Id, 0.6, 1, 0, f => 2 * Saved(f, s));
        }
    }

    public override bool Emergency(PlayCtx c)
    {
        var st = c.St;
        int alive = c.RegionLiving().Count;
        double remaining = Math.Max(0, (st.EndSeason - c.W.Season) / 4.0);
        double allowed = st.Goal * (st.SettlementYears + alive * remaining) / 100.0;
        return st.Count >= 0.6 * allowed;
    }
}

/// <summary>Keep the flame: inspire notables near the faith (priests, prophets and rulers first) to take it up, give
/// its believers a vision of spreading it, send drought on contested towns held by rival faiths (a crisis of faith),
/// and shield the faith's own towns from famine and plague. Values in towns won or kept, scaled up when the faith is
/// short of its goal. Emergency: fewer towns than the goal, or believers fallen below half.</summary>
public sealed class FlamePlanner : Planner
{
    private long _startHolders = -1;
    public override double Threshold { get { return 0.0015; } }

    private double Urgency(PlayCtx c, int towns)
    {
        double goal = c.St.Goal;
        double u = towns >= goal + 2 ? 0.3 : towns >= goal + 1 ? 0.6 : towns >= goal ? 1 : 1.5;
        var idea = c.W.IdeaById(c.St.Target);
        if (_startHolders > 0 && idea.Holders < _startHolders / 2) u *= 1.5;
        return u;
    }

    public override void Candidates(PlayCtx c, List<PlayCandidate> list)
    {
        int faith = c.St.Target;
        if (_startHolders < 0) _startHolders = c.W.IdeaById(faith).Holders;
        var towns = c.Living();
        var mine = new HashSet<int>();
        foreach (var s in towns) if (s.MajorityBelief == faith) mine.Add(s.Id);
        double urg = Urgency(c, mine.Count);
        // contested towns: not the faith's, with some believers or next to a faith town
        var near = new Dictionary<int, double>();
        foreach (var s in towns)
        {
            if (mine.Contains(s.Id)) continue;
            double share = IdeaSystem.Share(s, faith);
            bool adj = false;
            foreach (var o in c.LinkedTo(s)) if (mine.Contains(o.Id)) { adj = true; break; }
            if (share > 0.05 || adj) near[s.Id] = share + (adj ? 0.15 : 0);
        }
        // inspire notables in contested towns
        foreach (var ch in c.W.Characters)
        {
            if (ch.Status != CharacterStatus.Active || ch.Ideas.Contains(faith)) continue;
            if (!near.TryGetValue(ch.Settlement, out double closeness)) continue;
            double roleW = ch.Role == CharacterRole.Priest || ch.Role == CharacterRole.Prophet ? 1.5 : ch.Role == CharacterRole.Ruler ? 1.3 : 1;
            double v = urg * 0.3 * (0.3 + ch.Standing) * (0.3 + closeness) * roleW;
            Plain(c, list, new InterventionPlan { Kind = LeverKind.Inspire, Character = ch.Id, Idea = faith, Strength = 0.7 }, v);
        }
        // a vision of spreading the faith for its own notables
        foreach (var ch in c.W.Characters)
        {
            if (ch.Status != CharacterStatus.Active || ch.Ambition == AmbitionKind.Faith) continue;
            if (MindSystem.FaithOf(c.W, ch) != faith) continue;
            double roleW = ch.Role == CharacterRole.Priest || ch.Role == CharacterRole.Prophet ? 1.5 : 1;
            Plain(c, list, new InterventionPlan { Kind = LeverKind.Vision, Character = ch.Id, Ambition = AmbitionKind.Faith, Strength = 0.5 }, urg * 0.25 * (0.3 + ch.Standing) * roleW);
        }
        // drought on the most contested rival towns
        var rivals = new List<(Settlement s, double share)>();
        foreach (var s in towns)
            if (near.TryGetValue(s.Id, out double cl) && s.MajorityBelief != 0 && s.MajorityBelief != faith) rivals.Add((s, cl));
        rivals.Sort((a, b) => a.share != b.share ? b.share.CompareTo(a.share) : a.s.Id.CompareTo(b.s.Id));
        for (int i = 0; i < rivals.Count && i < 3; i++)
        {
            var (s, cl) = rivals[i];
            Env(c, list, LeverKind.Drought, s.Id, 0.6, 1, 0, f => urg * 1.5 * Math.Max(0, f.FamineRisk) * cl);
        }
        // shield the faith's towns
        var own = new List<Settlement>();
        foreach (var s in towns) if (mine.Contains(s.Id)) own.Add(s);
        own.Sort((a, b) => { double ha = c.Hunger(a), hb = c.Hunger(b); return ha != hb ? hb.CompareTo(ha) : a.Id.CompareTo(b.Id); });
        double keep = mine.Count <= c.St.Goal ? 1.0 : 0.3;
        for (int i = 0; i < own.Count && i < 3; i++)
        {
            var s = own[i];
            Env(c, list, LeverKind.Bounty, s.Id, 0.6, 1, 0, f => keep * 0.5 * -f.FamineRisk);
            if (s.PendingOutbreaks.Count > 0) Env(c, list, LeverKind.EasePlague, s.Id, 0.6, 1, 0, f => keep * 3 * Saved(f, s));
            // M14: a prophecy where the faith holds, foretelling what its forecast says is likeliest to come (a fulfilled
            // prophecy wins believers)
            InterventionPlan best = null; double bestChance = 0;
            for (int cond = 1; cond <= 7; cond++)
            {
                var pp = new InterventionPlan { Kind = LeverKind.Prophecy, Settlement = s.Id, Condition = cond, Strength = 0.5, Years = 5 };
                if (!PlayerSystem.Check(c.W, pp, out _)) continue;
                var f = c.Preview(pp);
                if (f != null && f.Chance > bestChance) { bestChance = f.Chance; best = pp; }
            }
            if (best != null) Plain(c, list, best, urg * 0.3 * bestChance);
        }
    }

    public override bool Emergency(PlayCtx c)
    {
        int towns = 0;
        foreach (var s in c.W.Settlements) if (s.Alive && s.Population > 0 && s.MajorityBelief == c.St.Target) towns++;
        if (_startHolders < 0) _startHolders = c.W.IdeaById(c.St.Target).Holders;
        return towns < c.St.Goal || c.W.IdeaById(c.St.Target).Holders < _startHolders / 2;
    }
}

/// <summary>One land: whisper to the realm's ruler and generals a grudge against the weakest neighbour, when the realm
/// is at least half as large again (war urge, then conquest), whisper against rival rulers among their own notables, send drought on
/// an enemy's capital in war; M14: a border incident with the weakest neighbour, a
/// rival ruler's death, an omen. Values in settlements gained. Emergency: behind schedule (share below the goal times
/// the time passed, after a third of the span).</summary>
public sealed class UnitePlanner : Planner
{
    public override double Threshold { get { return 0.004; } }

    public override void Candidates(PlayCtx c, List<PlayCandidate> list)
    {
        var T = c.Pol(c.St.Target);
        if (T == null) return;
        int tm = Math.Max(1, c.LivingMembers(T));
        var nb = c.Neighbours(T);
        Polity weakest = null; double bestOdds = 0;
        foreach (var b in nb)
        {
            int bm = Math.Max(1, c.LivingMembers(b));
            double odds = (double)tm / (tm + bm) * Math.Min(2, bm);
            if (odds > bestOdds) { bestOdds = odds; weakest = b; }
        }
        bool atWar = T.AtWar > 0;
        if (weakest != null && tm >= 1.5 * Math.Max(1, c.LivingMembers(weakest))) // only pick fights the realm should win
        {
            foreach (var ch in c.NotablesIn(T.Id))
            {
                if (ch.Role != CharacterRole.Ruler && ch.Role != CharacterRole.General) continue;
                bool held = false;
                foreach (var g in ch.Grudges) if (g.Kind == GrudgeTarget.Polity && g.Target == weakest.Id && g.Strength >= 0.5) held = true;
                if (held) continue;
                double v = (atWar ? 0.1 : 0.3) * bestOdds * (0.5 + ch.Standing);
                Plain(c, list, new InterventionPlan { Kind = LeverKind.Whisper, Character = ch.Id, GrudgeKind = GrudgeTarget.Polity, GrudgeTarget = weakest.Id, Strength = 0.6 }, v);
            }
            // (a vision of glory for the ruler was tried and dropped: its twins showed it losing more realms than it won)
            // M14 levers
            Plain(c, list, new InterventionPlan { Kind = LeverKind.Provoke, Polity = T.Id, OtherPolity = weakest.Id, Strength = 0.6 }, atWar ? 0 : 0.35 * bestOdds);
            Plain(c, list, new InterventionPlan { Kind = LeverKind.Omen, Polity = weakest.Id, Sign = -1, Strength = 0.6 }, 0.08 * bestOdds);
        }
        foreach (var b in nb)
        {
            var br = c.Active(b.Ruler);
            int bm = Math.Max(1, c.LivingMembers(b));
            if (br != null)
            {
                // whisper against the rival ruler among their own notables
                foreach (var ch in c.NotablesIn(b.Id))
                {
                    if (ch.Id == br.Id || ch.Standing < 0.3) continue;
                    Plain(c, list, new InterventionPlan { Kind = LeverKind.Whisper, Character = ch.Id, GrudgeKind = GrudgeTarget.Character, GrudgeTarget = br.Id, Strength = 0.6 }, 0.06 * Math.Min(3, bm) * ch.Standing);
                    break;
                }
                Plain(c, list, new InterventionPlan { Kind = LeverKind.RulerDeath, Polity = b.Id, Strength = 0.6 }, 0.12 * Math.Min(3, bm) * (c.Enemy(T) == b.Id ? 2 : 1));
            }
            if (c.Enemy(T) == b.Id && b.Capital > 0 && c.Town(b.Capital) != null)
            {
                Env(c, list, LeverKind.Drought, b.Capital, 0.6, 1, 1, f => 1.0 * Math.Max(0, f.FamineRisk) * Math.Min(2, bm));
                var gen = c.WarOf(T);
                int general = gen == null ? -1 : gen.Attacker == b.Id ? gen.AttackerGeneral : gen.DefenderGeneral;
                if (c.Active(general) != null) Plain(c, list, new InterventionPlan { Kind = LeverKind.Mutiny, Character = general, Strength = 0.6 }, 0.3 * Math.Min(2, bm));
            }
        }
        // (good years at home were tried and dropped: their twins lost progress, -0.4 per 100 influence; a prosperous
        // realm draws attack)
        Plain(c, list, new InterventionPlan { Kind = LeverKind.Omen, Polity = T.Id, Sign = 1, Strength = 0.6 }, 0.05 * Math.Min(3, tm) * (1 - T.Legitimacy));
    }

    public override bool Emergency(PlayCtx c)
    {
        var T = c.Pol(c.St.Target);
        if (T == null) return false;
        double t = (c.W.Season - c.St.Since) / (4.0 * Math.Max(1, c.St.Years));
        return t > 0.33 && c.St.Value < c.St.Goal * t;
    }
}

/// <summary>No dark age: protect the towns that hold rare techniques (known in two places or fewer; more so if they
/// are already slipping): good years and rested soil where hunger looms, sickness eased, and a pass opened to a town
/// without the technique so it can spread. Values in technique losses averted. Emergency: a technique known in one
/// place only and slipping there, or learning well down from its height.</summary>
public sealed class DarkAgePlanner : Planner
{
    public override double Threshold { get { return 0.0015; } }

    private static int[] Counts(PlayCtx c, List<Settlement> towns)
    {
        var n = new int[Techs.Count];
        foreach (var s in towns) if (s.Techs != null) for (int k = 0; k < Techs.Count; k++) if (s.Techs[k]) n[k]++;
        return n;
    }

    private static double Risk(Settlement s, int[] n, out int rare)
    {
        double r = 0; rare = -1;
        if (s.Techs == null) return 0;
        for (int k = 0; k < n.Length; k++)
        {
            if (!s.Techs[k] || n[k] > 2) continue;
            double slip = s.TechDeficit != null ? Math.Min(3, s.TechDeficit[k]) : 0;
            r += (1.0 / n[k]) * (1 + slip);
            rare = k;
        }
        return r;
    }

    public override void Candidates(PlayCtx c, List<PlayCandidate> list)
    {
        var towns = c.RegionLiving();
        var n = Counts(c, towns);
        var risky = new List<(Settlement s, double risk, int rare)>();
        foreach (var s in towns) { double r = Risk(s, n, out int rare); if (r > 0) risky.Add((s, r, rare)); }
        risky.Sort((a, b) => a.risk != b.risk ? b.risk.CompareTo(a.risk) : a.s.Id.CompareTo(b.s.Id));
        for (int i = 0; i < risky.Count && i < 4; i++)
        {
            var (s, risk, rare) = risky[i];
            Env(c, list, LeverKind.Bounty, s.Id, 0.6, 2, 0, f => risk * (0.6 * -f.FamineRisk + 3 * Saved(f, s)));
            if (s.SoilQuality < 0.85) Env(c, list, LeverKind.EnrichSoil, s.Id, 0.6, 0, 0, f => risk * 1.2 * -f.FamineRisk);
            if (s.PendingOutbreaks.Count > 0) Env(c, list, LeverKind.EasePlague, s.Id, 0.6, 1, 0, f => risk * 5 * Saved(f, s));
            var other = c.TwoAway(s, o => o.Techs != null && !o.Techs[rare]);
            if (other != null) Plain(c, list, new InterventionPlan { Kind = LeverKind.OpenPass, Settlement = s.Id, Other = other.Id, Strength = 0.5 }, 0.2 * risk);
        }
    }

    public override bool Emergency(PlayCtx c)
    {
        var towns = c.RegionLiving();
        var n = Counts(c, towns);
        foreach (var s in towns)
            if (s.Techs != null && s.TechDeficit != null)
                for (int k = 0; k < n.Length; k++) if (s.Techs[k] && n[k] == 1 && s.TechDeficit[k] > 0) return true;
        return c.St.Peak > 0 && c.St.Value < c.St.Peak * (1 - 0.6 * c.St.Goal);
    }
}

/// <summary>The great city: good years (one to three, alone or with its neighbours), rested soil, sickness eased and
/// a new vein revealed, all at the target. Values as a share of the growth still needed: extra food grows a town
/// (about 1.5% of its people a year of good years at strength 0.6), deaths averted, famine averted. Emergency: below
/// its starting size, starving or a sickness on the way.</summary>
public sealed class CityPlanner : Planner
{
    public override double Threshold { get { return 0.001; } }

    public override void Candidates(PlayCtx c, List<PlayCandidate> list)
    {
        var s = c.Town(c.St.Target);
        if (s == null) return;
        double gap = Math.Max(500, c.St.Goal - s.Population);
        long pop = s.Population;
        foreach (var (years, radius) in new[] { (1, 0), (3, 0), (2, 1) })
            Env(c, list, LeverKind.Bounty, s.Id, 0.6, years, radius, f => (pop * 0.025 * years * 0.6 * (1 + 0.3 * radius) + Math.Max(0, -f.Deaths) + pop * 0.05 * -f.FamineRisk) / gap);
        if (s.SoilQuality < 0.95)
        {
            double dq = Math.Min(1 - s.SoilQuality, c.P.LeverSoilBase + c.P.LeverSoilPerStrength * 0.6);
            Env(c, list, LeverKind.EnrichSoil, s.Id, 0.6, 0, 0, f => (pop * 0.4 * dq + pop * 0.05 * -f.FamineRisk) / gap);
        }
        if (s.PendingOutbreaks.Count > 0) Env(c, list, LeverKind.EasePlague, s.Id, 0.6, 1, 0, f => Math.Max(0, -f.Deaths) / gap);
        Plain(c, list, new InterventionPlan { Kind = LeverKind.RevealDeposit, Settlement = s.Id, Commodity = -1, Strength = 0.5 }, pop * 0.01 / gap);
    }

    public override bool Emergency(PlayCtx c)
    {
        var s = c.Town(c.St.Target);
        if (s == null) return false;
        return s.Population < c.St.StartValue || s.OpenFamine != null || s.PendingOutbreaks.Count > 0;
    }
}

/// <summary>Peace in our time: where a realm's war urge or enmity toward a neighbour rises, send good years to its
/// capital (scarcity drives wars), give its ruler a vision of protecting their own (it
/// replaces glory, revenge or power), close the pass its armies would cross, and (M14) an ill omen or a ruler's death
/// for the most warlike. Values in wars averted, doubled when one more war would lose. Emergency: one more war would
/// lose and some realm's urge is past half.</summary>
public sealed class PeacePlanner : Planner
{
    public override double Threshold { get { return 0.002; } }

    /// <summary>How near a realm is to war, and with whom: its notables' war urge, or its enmity toward a
    /// neighbour (as a share of EnmityCap), whichever is higher.</summary>
    private static (double urge, int target) Urge(PlayCtx c, Polity pol)
    {
        double u = 0; int t = 0;
        foreach (var kv in pol.WarUrge) if (kv.Value > u || (kv.Value == u && kv.Key < t)) { u = kv.Value; t = kv.Key; }
        foreach (var b in c.Neighbours(pol))
        {
            double e = Math.Min(1, WarSystem.Enmity(c.W, pol.Id, b.Id) / Math.Max(1e-9, c.P.EnmityCap));
            if (e > u) { u = e; t = b.Id; }
        }
        return (u, t);
    }

    public override void Candidates(PlayCtx c, List<PlayCandidate> list)
    {
        double last = c.St.Count >= c.St.Goal ? 2 : 1;
        var mine = c.RegionPolities(); // M17: only wars fought by a realm holding the region's towns count
        foreach (var pol in c.W.Polities)
        {
            if (pol.Ended || pol.AtWar > 0) continue;
            var (u, t) = Urge(c, pol);
            if (u < 0.05) continue;
            if (!mine.Contains(pol.Id) && !mine.Contains(t)) continue;
            u = Math.Min(1, u);
            var ruler = c.Active(pol.Ruler);
            if (ruler != null && ruler.Ambition != AmbitionKind.Protect)
            {
                double am = ruler.Ambition == AmbitionKind.Glory || ruler.Ambition == AmbitionKind.Revenge ? 1 : ruler.Ambition == AmbitionKind.Power ? 0.7 : 0.4;
                Plain(c, list, new InterventionPlan { Kind = LeverKind.Vision, Character = ruler.Id, Ambition = AmbitionKind.Protect, Strength = 0.5 }, last * 0.4 * u * am);
                Plain(c, list, new InterventionPlan { Kind = LeverKind.RulerDeath, Polity = pol.Id, Strength = 0.5 }, last * 0.25 * u * am);
            }
            Plain(c, list, new InterventionPlan { Kind = LeverKind.Omen, Polity = pol.Id, Sign = -1, Strength = 0.5 }, last * 0.1 * u);
            // a hungry realm reaches for its neighbour's stores: good years at its capital
            var cap = c.Town(pol.Capital);
            if (cap != null) Env(c, list, LeverKind.Bounty, cap.Id, 0.6, 2, 1, f => last * u * (0.1 + 0.5 * -f.FamineRisk));
            // the pass between the two realms, if a single link joins them
            var other = c.Pol(t);
            if (other == null) continue;
            int a = 0, b = 0, joins = 0;
            foreach (int m in pol.Members)
            {
                var s = c.Town(m); if (s == null) continue;
                foreach (var o in c.LinkedTo(s)) if (o.PolityId == other.Id) { joins++; a = s.Id; b = o.Id; }
            }
            if (joins == 1) Plain(c, list, new InterventionPlan { Kind = LeverKind.ClosePass, Settlement = a, Other = b, Strength = 0.5, Years = 5 }, last * 0.15 * u);
        }
    }

    public override bool Emergency(PlayCtx c)
    {
        if (c.St.Count < c.St.Goal) return false;
        var mine = c.RegionPolities();
        foreach (var pol in c.W.Polities)
        {
            if (pol.Ended || pol.AtWar > 0) continue;
            var (u, t) = Urge(c, pol);
            if (u >= 0.5 && (mine.Contains(pol.Id) || mine.Contains(t))) return true;
        }
        return false;
    }
}

/// <summary>A dynasty: in each realm the house rules, turn a plotter's mind to wealth (a vision), feed a hungry
/// capital, ease a coming sickness there, send drought on an enemy's capital in war; M14: a good omen at home, a mutiny
/// in the enemy's army, an enemy ruler's death. Values in throne losses averted (more when it is the house's last
/// throne). Emergency: a plot past 0.3, a war, or a hungry capital, on the last throne.</summary>
public sealed class DynastyPlanner : Planner
{
    public override double Threshold { get { return 0.002; } }

    private static List<Polity> Thrones(PlayCtx c)
    {
        var l = new List<Polity>();
        foreach (var pol in c.W.Polities) if (PlayCtx.Ruled(pol) && pol.Dynasty == c.St.Target) l.Add(pol);
        return l;
    }

    public override void Candidates(PlayCtx c, List<PlayCandidate> list)
    {
        var thrones = Thrones(c);
        double single = thrones.Count <= 1 ? 1 : 0.4;
        foreach (var R in thrones)
        {
            var plotter = c.Active(R.Plotter);
            if (plotter != null && R.CoupPlot > 0.05 && plotter.Ambition != AmbitionKind.Wealth)
                Plain(c, list, new InterventionPlan { Kind = LeverKind.Vision, Character = plotter.Id, Ambition = AmbitionKind.Wealth, Strength = 0.6 }, single * 0.8 * R.CoupPlot);
            var cap = c.Town(R.Capital);
            if (cap != null)
            {
                if (c.Hunger(cap) > 0.2) Env(c, list, LeverKind.Bounty, cap.Id, 0.6, 1, 1, f => single * 0.4 * -f.FamineRisk);
                if (cap.PendingOutbreaks.Count > 0) Env(c, list, LeverKind.EasePlague, cap.Id, 0.6, 1, 0, f => single * 4 * Saved(f, cap));
            }
            Plain(c, list, new InterventionPlan { Kind = LeverKind.Omen, Polity = R.Id, Sign = 1, Strength = 0.6 }, single * 0.2 * (1 - R.Legitimacy));
            int enemy = c.Enemy(R);
            var E = c.Pol(enemy);
            if (E != null)
            {
                var ecap = c.Town(E.Capital);
                if (ecap != null) Env(c, list, LeverKind.Drought, ecap.Id, 0.6, 1, 1, f => single * 0.5 * Math.Max(0, f.FamineRisk));
                var war = c.WarOf(R);
                int general = war == null ? -1 : war.Attacker == E.Id ? war.AttackerGeneral : war.DefenderGeneral;
                if (c.Active(general) != null) Plain(c, list, new InterventionPlan { Kind = LeverKind.Mutiny, Character = general, Strength = 0.6 }, single * 0.3);
                Plain(c, list, new InterventionPlan { Kind = LeverKind.RulerDeath, Polity = E.Id, Strength = 0.6 }, single * 0.2);
            }
        }
    }

    public override bool Emergency(PlayCtx c)
    {
        var thrones = Thrones(c);
        if (thrones.Count != 1) return false;
        var R = thrones[0];
        var cap = c.Town(R.Capital);
        return R.CoupPlot > 0.3 || R.AtWar > 0 || (cap != null && c.Hunger(cap) > 0.5);
    }
}
