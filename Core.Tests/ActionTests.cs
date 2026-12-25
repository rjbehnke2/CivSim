using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CivSim.Core.Characters;
using CivSim.Core.Definitions;
using CivSim.Core.Rng;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

// Character AI (M12, DESIGN 6.23): Action tests. Situations are staged in a world grown without the mind (so
// nothing but the test presses on it): notables are moved, given roles, standing, wealth, beliefs and grudges.
public static partial class Program
{
    static void ActionTests()
    {
        Run("Actions: each is impossible without its situation and possible with it; Evaluate changes nothing", Test_ActionsEvaluate);
        Run("Actions: political moves press on coups, laws, legitimacy and ties", Test_ActionsPolitical);
        Run("Actions: economic and faith moves move wealth, food, temples, zeal and beliefs", Test_ActionsEconomyFaith);
        Run("Actions: war and violence: urging war, raids, assassination, defection", Test_ActionsViolence);
        Run("Actions: a 300-year run has decisions of many kinds, chronicled by convention, and is deterministic", Test_ActionsLoop);
    }

    // ---------- fixtures ----------

    /// <summary>A world grown 150 years without the mind, with polities (and wars off, so neighbours stay apart).</summary>
    static World ActionWorld(ulong seed, Action<SimParams> tweak = null)
    {
        var w = SmallWorld(seed, 16, p => { p.MindEnabled = false; p.WarEnabled = false; p.UniteStanding = 0.3; p.UniteRate = 0.3; p.JoinRate = 0.03; tweak?.Invoke(p); });
        Simulator.Run(w, 4 * 150);
        return w;
    }

    static List<Character> ActiveNotables(World w)
    {
        return w.Settlements.SelectMany(s => s.Notables).Where(c => c.Status == CharacterStatus.Active).OrderBy(c => c.Id).ToList();
    }

    /// <summary>Moves a notable to a town (test staging) and sets their role and standing.</summary>
    static Character Stage(World w, Character ch, Settlement to, CharacterRole role, double standing)
    {
        var from = w.Settlements[ch.Settlement - 1];
        if (from != to) { from.Notables.Remove(ch); to.Notables.Add(ch); ch.Settlement = to.Id; }
        ch.Role = role; ch.Standing = standing;
        foreach (var pol in w.Polities) if (pol.Ruler == ch.Id) pol.Ruler = -1;
        return ch;
    }

    /// <summary>A notable not needed elsewhere: active, not a ruler or high priest, not in the list given.</summary>
    static Character Spare(World w, params Character[] not)
    {
        foreach (var c in ActiveNotables(w))
        {
            if (not.Contains(c)) continue;
            if (w.Polities.Any(p => !p.Ended && p.Ruler == c.Id)) continue;
            if (w.Temples.Any(t => !t.Closed && t.HighPriest == c.Id)) continue;
            return c;
        }
        return MakeNotable(w, w.Settlements.First(s => s.Alive && s.Population > 0));
    }

    /// <summary>A new notable (test staging, when the world has too few): average personality, no traits, aged 35.</summary>
    static Character MakeNotable(World w, Settlement s)
    {
        var d = w.Defs;
        var home = s.Main(3);
        var ch = new Character
        {
            Id = w.NextCharacterId++, Name = "Staged " + w.NextCharacterId, AgeYears = 35, BirthSeason = w.Season - 140, CohortOrigin = home.Key,
            Settlement = s.Id, RoseSeason = w.Season, Standing = 0.3, PeakStanding = 0.3,
            BaseAxes = Enumerable.Range(0, d.Axes.Length).Select(i => home.AxisMean(i)).ToArray(), Traits = new int[0],
            SkillLevels = new double[d.Skills.Length], Passions = new byte[d.Skills.Length],
        };
        w.Characters.Add(ch); s.Notables.Add(ch); w.LivingNotables++;
        return ch;
    }

    /// <summary>A member settlement of a polity that is linked to a settlement of another polity.</summary>
    static (Settlement s, Settlement o) BorderPair(World w)
    {
        foreach (var s in w.Settlements)
        {
            if (!s.Alive || s.PolityId <= 0) continue;
            foreach (var (o, _) in Links.Neighbours(w, s))
                if (o.PolityId > 0 && o.PolityId != s.PolityId) return (s, o);
        }
        return (null, null);
    }

    static double Eval(World w, Character ch, ActionKind k) { return ActionSystem.Evaluate(w, ch, k, out _); }

    static void SetGrievance(Settlement s, double g) { foreach (var c in s.AllCohorts) c.Grievance = g; }

    // ---------- Evaluate ----------

    static void Test_ActionsEvaluate()
    {
        var w = ActionWorld(301);
        var p = w.Params;
        var pol = w.Polities.Where(x => !x.Ended).OrderByDescending(x => x.Members.Count).FirstOrDefault();
        Check(pol != null, "the staging world has a polity");
        if (pol == null) return;
        var cap = w.Settlements[pol.Capital - 1];
        var a = Spare(w); var b = Spare(w, a);
        Check(a != null && b != null, "the staging world has spare notables");
        if (a == null || b == null) return;
        Stage(w, a, cap, CharacterRole.Rebel, 0.6); Stage(w, b, cap, CharacterRole.Rebel, 0.2);

        // Evaluate changes no state and draws nothing: hash, chronicle and relation counts are the same after every action for every notable.
        ulong h0 = w.StateHash(); int ev0 = w.Chronicle.Count; int rel0 = w.Characters.Sum(c => c.Relations.Count);
        foreach (var c in ActiveNotables(w)) for (int k = 0; k < Actions.Count; k++) ActionSystem.Evaluate(w, c, (ActionKind)k, out _);
        Check(w.StateHash() == h0 && w.Chronicle.Count == ev0 && w.Characters.Sum(c => c.Relations.Count) == rel0, "Evaluate changes no state (hash, chronicle and ties unchanged)");

        // Imprisoned characters can do nothing.
        a.Status = CharacterStatus.Imprisoned;
        Check(Enumerable.Range(0, Actions.Count).All(k => Eval(w, a, (ActionKind)k) == 0), "an imprisoned notable can do nothing");
        a.Status = CharacterStatus.Active;

        // PlotCoup: a chiefdom's capital at low legitimacy; not a ruler, not at high legitimacy, not in a council.
        pol.Government = Government.Chiefdom; pol.Legitimacy = 0.2;
        Check(Eval(w, a, ActionKind.PlotCoup) > 0, "plotting is possible in a weak chiefdom's capital");
        pol.Legitimacy = 0.9; Check(Eval(w, a, ActionKind.PlotCoup) == 0, "no plots against a legitimate ruler");
        pol.Legitimacy = 0.2; pol.Government = Government.Council; Check(Eval(w, a, ActionKind.PlotCoup) == 0, "no coup plots in a council");
        pol.Government = Government.Chiefdom; int oldRuler = pol.Ruler; pol.Ruler = a.Id;
        Check(Eval(w, a, ActionKind.PlotCoup) == 0 && Eval(w, a, ActionKind.Defect) == 0, "a ruler doesn't plot against themself or defect");
        pol.Ruler = oldRuler;
        double plotRebel = Eval(w, a, ActionKind.PlotCoup); a.Role = CharacterRole.Priest;
        Check(Eval(w, a, ActionKind.PlotCoup) < plotRebel, "priests are less inclined to plot");
        Check(Eval(w, a, ActionKind.SeekPower) == 0, "a priest doesn't seek power (their standing is the temple's)");
        a.Role = CharacterRole.Rebel;
        Check(Eval(w, a, ActionKind.SeekPower) > 0, "a rebel can seek power");

        // PushLaw: a famine-scarred town whose polity can change a law soon.
        cap.FamineMemory = 0.9; pol.StateGranary = false; pol.LawSeason = int.MinValue / 2;
        Check(Eval(w, a, ActionKind.PushLaw) > 0, "a famine-scarred town presses for the state granary");
        pol.LawSeason = w.Season; Check(Eval(w, a, ActionKind.PushLaw) == 0, "no pressing while the law can't change for years");
        pol.LawSeason = int.MinValue / 2;

        // RallyUnrest: needs grievance.
        SetGrievance(cap, 0.3); Check(Eval(w, a, ActionKind.RallyUnrest) > 0, "an angry town can be stirred up");
        SetGrievance(cap, 0); Check(Eval(w, a, ActionKind.RallyUnrest) == 0, "a content town can't");

        // BackRuler: needs a living ruler.
        var ruler = pol.Ruler > 0 ? w.CharacterById(pol.Ruler) : null;
        if (ruler == null || !ruler.Alive) { var r = Spare(w, a, b); Stage(w, r, cap, CharacterRole.Ruler, 0.5); pol.Ruler = r.Id; ruler = r; }
        pol.Support = 0;
        Check(Eval(w, a, ActionKind.BackRuler) > 0, "a notable can back a living ruler");
        int keep = pol.Ruler; pol.Ruler = -1; Check(Eval(w, a, ActionKind.BackRuler) == 0, "no ruler, nobody to back"); pol.Ruler = keep;

        // Marry: two unmarried notables of different houses here.
        a.SpouseId = -1; b.SpouseId = -1; a.AgeYears = 30; b.AgeYears = 28; a.HouseId = -1; b.HouseId = -1;
        Check(ActionSystem.Evaluate(w, a, ActionKind.Marry, out int mt) > 0 && mt > 0, "an unmarried notable finds a match");
        a.AgeYears = 80; Check(Eval(w, a, ActionKind.Marry) == 0, "too old to marry"); a.AgeYears = 30;

        // Recruit: a weaker notable without a patron.
        b.PatronId = -1;
        Check(ActionSystem.Evaluate(w, a, ActionKind.Recruit, out int rt) > 0 && rt > 0, "a stronger notable can recruit a weaker one");
        double sa = a.Standing; a.Standing = 0; Check(Eval(w, a, ActionKind.Recruit) == 0, "nobody follows a notable without standing"); a.Standing = sa;

        // Invest, FundTemple, GiveAlms need wealth; Hoard needs standing and goods.
        a.Wealth = 0; cap.MerchantShare = Math.Max(cap.MerchantShare, 0.05);
        Check(Eval(w, a, ActionKind.Invest) == 0 && Eval(w, a, ActionKind.GiveAlms) == 0 && Eval(w, a, ActionKind.FundTemple) == 0, "no wealth: no ventures, alms or endowments");
        a.Wealth = 10;
        Check(Eval(w, a, ActionKind.Invest) > 0, "wealth can be invested where there are merchants");
        Check(Eval(w, a, ActionKind.GiveAlms) > 0, "wealth can be given to the poor");
        cap.Goods = Math.Max(cap.Goods, 10_000);
        Check(Eval(w, a, ActionKind.Hoard) > 0, "a notable of standing can hoard the town's goods");
        a.Standing = 0; Check(Eval(w, a, ActionKind.Hoard) == 0, "without standing nobody hoards"); a.Standing = sa;

        // LeadSettlers: a crowded town with an empty linked site.
        var crowded = w.Settlements.FirstOrDefault(s => s.Alive && s.Population > 0 && w.Sites[s.SiteId - 1].Links.Any(l => w.Sites[l.To - 1].SettlementId == 0));
        Check(crowded != null, "some town has an empty linked site");
        if (crowded != null)
        {
            var c = Spare(w, a, b, ruler); Stage(w, c, crowded, CharacterRole.Rebel, 0.5);
            long minPop = p.FoundingMinPop; double fp = p.FoundingProsperity;
            p.FoundingMinPop = 100; p.FoundingProsperity = 10;
            Check(ActionSystem.Evaluate(w, c, ActionKind.LeadSettlers, out int site) > 0 && site > 0 && w.Sites[site - 1].SettlementId == 0, "a crowded town's notable can lead settlers to an empty site");
            p.FoundingMinPop = 1_000_000_000;
            Check(Eval(w, c, ActionKind.LeadSettlers) == 0, "an uncrowded town sends no settlers");
            p.FoundingMinPop = minPop; p.FoundingProsperity = fp;
        }

        // Faith: preach a held belief; found a faith when visionary; persecute and endow under one's temple; convert to the majority.
        var belief = w.Ideas.FirstOrDefault(i => i.IsBelief && !i.Extinct);
        Check(belief != null, "the world has a belief");
        a.Ideas.Clear();
        Check(Eval(w, a, ActionKind.Preach) == 0, "nothing to preach without a belief");
        if (belief != null) { IdeaSystem.Hold(w, a, belief.Id); Check(Eval(w, a, ActionKind.Preach) > 0, "a believer can preach"); }
        a.FoundedIdea = -1; a.Traits = new[] { DefaultDefs.Visionary };
        Check(Eval(w, a, ActionKind.FoundFaith) > 0, "a visionary can found a faith");
        a.FoundedIdea = belief != null ? belief.Id : 1; Check(Eval(w, a, ActionKind.FoundFaith) == 0, "one founding a life");
        a.FoundedIdea = -1; a.Traits = new int[0];
        var templeTown = w.Settlements.FirstOrDefault(s => s.Alive && ReligionSystem.TempleOf(w, s) != null);
        Check(templeTown != null, "the world has a temple");
        if (templeTown != null)
        {
            var t = ReligionSystem.TempleOf(w, templeTown);
            var z = Spare(w, a, b, ruler); Stage(w, z, templeTown, CharacterRole.Rebel, 0.5);
            z.Ideas.Clear(); z.Traits = new[] { DefaultDefs.Zealot }; z.Wealth = 5; templeTown.Zeal = 0;
            Check(Eval(w, z, ActionKind.Persecute) == 0 && Eval(w, z, ActionKind.FundTemple) == 0, "no persecution or endowment by an outsider to the temple's faith");
            IdeaSystem.Hold(w, z, t.Faith);
            Check(Eval(w, z, ActionKind.FundTemple) > 0, "a believer with wealth can endow the temple");
            double minority = p.PersecuteMinority; p.PersecuteMinority = 0;
            Check(Eval(w, z, ActionKind.Persecute) > 0, "a zealot can rouse the temple against unbelievers");
            p.PersecuteMinority = minority;
        }
        var majTown = w.Settlements.FirstOrDefault(s => s.Alive && s.MajorityBelief > 0);
        if (majTown != null)
        {
            var c = Spare(w, a, b, ruler); Stage(w, c, majTown, CharacterRole.Rebel, 0.3);
            c.Ideas.Clear(); c.FoundedIdea = -1;
            double cs = p.ConvertShare; p.ConvertShare = 0;
            Check(Eval(w, c, ActionKind.Convert) > 0, "a notable outside the majority faith can convert");
            c.Role = CharacterRole.Priest; Check(Eval(w, c, ActionKind.Convert) == 0, "priests keep their faith");
            c.Role = CharacterRole.Rebel; IdeaSystem.Hold(w, c, majTown.MajorityBelief); Check(Eval(w, c, ActionKind.Convert) == 0, "nothing to convert to when already of the majority");
            p.ConvertShare = cs;
        }

        // War and violence.
        var (bs, bo) = BorderPair(w);
        Check(bs != null, "two polities share a border");
        if (bs != null)
        {
            var g = Spare(w, a, b, ruler); Stage(w, g, bs, CharacterRole.Rebel, 0.5);
            var mine = w.Polities[bs.PolityId - 1]; var theirs = w.Polities[bo.PolityId - 1];
            p.WarEnabled = true; mine.AtWar = 0; theirs.AtWar = 0; w.Truces.Clear(); g.Grudges.Clear();
            Check(Eval(w, g, ActionKind.UrgeWar) == 0, "no cause, no call for war");
            g.Grudges.Add(new Grudge { Kind = GrudgeTarget.Polity, Target = theirs.Id, Strength = 0.9 });
            Check(ActionSystem.Evaluate(w, g, ActionKind.UrgeWar, out int ut) > 0 && ut > 0 && ut != mine.Id, "a grudge against a neighbouring polity is a cause for war");
            mine.AtWar = 99; Check(Eval(w, g, ActionKind.UrgeWar) == 0, "no urging war while already at war"); mine.AtWar = 0;
            Check(ActionSystem.Evaluate(w, g, ActionKind.LeadRaid, out int rtg) > 0 && rtg > 0, "a notable of standing can lead a raid across the border");
            g.Role = CharacterRole.Priest; Check(Eval(w, g, ActionKind.LeadRaid) == 0, "priests don't lead raids"); g.Role = CharacterRole.Rebel;
            mine.Legitimacy = 0.1; g.Needs[(int)Need.Safety] = 0.1;
            Check(ActionSystem.Evaluate(w, g, ActionKind.Defect, out int dt) > 0 && dt > 0 && w.Settlements[dt - 1].PolityId != mine.Id, "a notable of a failing polity can defect across the border");
            mine.Legitimacy = 0.9; Check(Eval(w, g, ActionKind.Defect) == 0, "nobody defects from a legitimate polity at peace");
            p.WarEnabled = false;
        }
        Check(Eval(w, a, ActionKind.Assassinate) == 0, "no hatred, no assassination");
        RelationSystem.Change(w, a, b, -0.9, 0, false);
        Check(ActionSystem.Evaluate(w, a, ActionKind.Assassinate, out int at) > 0 && at == b.Id, "a hated rival in reach can be targeted");
        b.Status = CharacterStatus.Imprisoned; Check(Eval(w, a, ActionKind.Assassinate) == 0, "a rival in prison is out of reach"); b.Status = CharacterStatus.Active;
    }

    // ---------- Apply: political ----------

    static WorldEvent ApplyAs(World w, Character ch, ActionKind k, ulong seed = 1, string reason = "ambition")
    {
        double v = ActionSystem.Evaluate(w, ch, k, out int target);
        Check(v > 0, k + " is possible here");
        return ActionSystem.Apply(w, ch, k, target, reason, 0, new Pcg32(seed));
    }

    static bool ByConvention(WorldEvent e, ActionKind k, Character ch)
    {
        return e.Type == WorldEventType.Decision && e.Action == k.ToString() && e.Reason != null && e.CharacterId == ch.Id && e.Settlement > 0 && e.Detail != null;
    }

    static void Test_ActionsPolitical()
    {
        var w = ActionWorld(312);
        var p = w.Params;
        var pol = w.Polities.Where(x => !x.Ended).OrderByDescending(x => x.Members.Count).First();
        var cap = w.Settlements[pol.Capital - 1];
        var a = Spare(w); var b = Spare(w, a);
        Stage(w, a, cap, CharacterRole.Rebel, 0.9); Stage(w, b, cap, CharacterRole.Rebel, 0.1);
        foreach (var n in cap.Notables.ToList()) if (n != a && n != b && n.Status == CharacterStatus.Active && n.Role == CharacterRole.Rebel) n.Standing = 0; // a is the strongest rebel

        // A plot raises CoupPlot and names the plotter; then coups happen at a legitimacy where none would without it.
        pol.Government = Government.Chiefdom; pol.Legitimacy = 0.3; pol.CoupPlot = 0; p.PlotDiscovery = 0;
        var plot = ApplyAs(w, a, ActionKind.PlotCoup);
        Check(ByConvention(plot, ActionKind.PlotCoup, a) && plot.Reason == "ambition" && plot.Polity == pol.Id, "a plot is a Decision event with its action, reason, actor and target polity");
        Check(pol.CoupPlot > 0 && pol.Plotter == a.Id && pol.PlotEvent == plot.Id, "the plot raises the polity's coup plot and names its leader");
        int CoupsAt(bool plotted)
        {
            int n = 0;
            for (int i = 0; i < 40; i++)
            {
                if (a.Status != CharacterStatus.Active || pol.Ruler == a.Id) break;
                pol.Government = Government.Chiefdom; pol.Legitimacy = 0.5; a.Standing = 0.9;
                if (plotted) { pol.CoupPlot = 1; pol.Plotter = a.Id; pol.PlotEvent = plot.Id; } else { pol.CoupPlot = 0; pol.Plotter = -1; }
                int before = w.Chronicle.Count;
                PolitySystem.Step(w);
                n += w.Chronicle.Skip(before).Count(e => e.Type == WorldEventType.Coup && e.Polity == pol.Id);
                w.Season += 4;
            }
            return n;
        }
        int control = CoupsAt(false);
        Check(control == 0, "without a plot no coup comes at legitimacy 0.5 (above the coup bar)");
        int start = w.Chronicle.Count;
        int plotted = CoupsAt(true);
        Check(plotted > 0, "with a plot the bar is higher and a coup comes (" + plotted + ")");
        var coup = w.Chronicle.Skip(start).FirstOrDefault(e => e.Type == WorldEventType.Coup);
        Check(coup != null && coup.CharacterId == a.Id && coup.Causes.Contains(plot.Id), "the plotter leads the coup, which cites the plot");

        // A discovered plot: the plotter is executed or imprisoned, citing the decision.
        var w2 = ActionWorld(303);
        var pol2 = w2.Polities.Where(x => !x.Ended).OrderByDescending(x => x.Members.Count).First();
        var cap2 = w2.Settlements[pol2.Capital - 1];
        var c = Stage(w2, Spare(w2), cap2, CharacterRole.Rebel, 0.5);
        pol2.Government = Government.Chiefdom; pol2.Legitimacy = 0.5; w2.Params.PlotDiscovery = 100;
        var found = ApplyAs(w2, c, ActionKind.PlotCoup);
        var death = w2.Chronicle.LastOrDefault(e => e.Type == WorldEventType.Death && e.CharacterId == c.Id);
        Check(found.Detail == "discovered" && (c.Status == CharacterStatus.Imprisoned || (c.Status == CharacterStatus.Dead && death != null && death.Detail.StartsWith("executed") && death.Causes[0] == found.Id)),
              "a discovered plot ends in prison or an execution citing the plot (" + c.Status + ")");

        // SeekPower in a council's capital: the strongest seeker can take the lead.
        var w3 = ActionWorld(304);
        var pol3 = w3.Polities.Where(x => !x.Ended).OrderByDescending(x => x.Members.Count).First();
        var cap3 = w3.Settlements[pol3.Capital - 1];
        var d = Stage(w3, Spare(w3), cap3, CharacterRole.Rebel, 0.95);
        pol3.Government = Government.Council; pol3.Ruler = -1;
        bool led = false;
        for (ulong k = 1; k <= 10 && !led; k++) { var e = ApplyAs(w3, d, ActionKind.SeekPower, k); led = e.Detail == "took the lead of the council"; }
        Check(led && pol3.Ruler == d.Id, "a strong notable takes the lead of a council");
        Check(w3.Chronicle.Any(e => e.Type == WorldEventType.Succession && e.CharacterId == d.Id && e.Detail == "took the lead of the council"), "the lead is a Succession event");
        var e2 = Stage(w3, Spare(w3, d), w3.Settlements.First(s => s.Alive && s.PolityId != pol3.Id), CharacterRole.Rebel, 0.3);
        double s0 = e2.Standing;
        var seek = ApplyAs(w3, e2, ActionKind.SeekPower, 7);
        Check(ByConvention(seek, ActionKind.SeekPower, e2) && (seek.Detail == "gained a following" ? e2.Standing > s0 : e2.Standing < s0), "elsewhere seeking power moves standing (" + seek.Detail + ")");

        // PushLaw sets the urge; the law passes when the polity next can change a law.
        cap.FamineMemory = 0.9; pol.StateGranary = false; pol.LawSeason = int.MinValue / 2; pol.LawUrge = null; pol.LawUrgeStrength = 0;
        if (a.Status != CharacterStatus.Active) { a = Stage(w, Spare(w, b), cap, CharacterRole.Rebel, 0.9); }
        if (pol.Ruler == a.Id) pol.Ruler = -1;
        a.Role = CharacterRole.Rebel; a.Standing = 0.9;
        var law = ApplyAs(w, a, ActionKind.PushLaw);
        Check(ByConvention(law, ActionKind.PushLaw, a) && law.Detail == "for the state granary" && pol.LawUrge == "the state granary" && pol.LawUrgeStrength > 0 && pol.LawUrgeEvent == law.Id, "pressing for a law sets the polity's law urge");
        pol.LawUrgeStrength = Math.Max(pol.LawUrgeStrength, p.LawUrgeBar); cap.FamineMemory = 0; foreach (var id in pol.Members) w.Settlements[id - 1].FamineMemory = 0;
        int before2 = w.Chronicle.Count;
        PolitySystem.Step(w);
        var passed = w.Chronicle.Skip(before2).FirstOrDefault(e => e.Type == WorldEventType.Law && e.Polity == pol.Id);
        Check(passed != null && passed.Detail == "adopted the state granary" && passed.Causes.Contains(law.Id) && pol.StateGranary, "the pressed law passes, citing the decision");

        // RallyUnrest raises agitation; BackRuler raises support and opinion.
        cap.Agitation = 0; SetGrievance(cap, 0.3);
        var rally = ApplyAs(w, a, ActionKind.RallyUnrest);
        Check(ByConvention(rally, ActionKind.RallyUnrest, a) && cap.Agitation > 0 && cap.Agitation <= p.RallyAgitationMax, "stirring up the people adds agitation (within its cap)");
        if (pol.Ruler <= 0 || !w.CharacterById(pol.Ruler).Alive) { var r = Stage(w, Spare(w, a, b), cap, CharacterRole.Ruler, 0.5); pol.Ruler = r.Id; }
        if (pol.Plotter == b.Id) pol.Plotter = -1;
        pol.Support = 0;
        RelationSystem.Change(w, b, w.CharacterById(pol.Ruler), 0, 0, false); // they have met: a first impression may be cool
        foreach (var r in b.Relations) if (r.Other == pol.Ruler) r.Opinion = Math.Max(r.Opinion, 0);
        b.Grudges.Clear();
        double op0 = RelationSystem.Opinion(b, pol.Ruler);
        var back = ApplyAs(w, b, ActionKind.BackRuler);
        Check(ByConvention(back, ActionKind.BackRuler, b) && back.OtherCharacter == pol.Ruler && pol.Support > 0 && RelationSystem.Opinion(b, pol.Ruler) > op0, "backing the ruler adds support and warms them to each other");

        // Marry and Recruit.
        var m1 = Spare(w, a, b); var m2 = Spare(w, a, b, m1);
        Stage(w, m1, cap, CharacterRole.Rebel, 0.5); Stage(w, m2, cap, CharacterRole.Rebel, 0.5);
        foreach (var n in w.Settlements.SelectMany(x => x.Notables)) if (n != m1 && n != m2) n.AgeYears = Math.Max(n.AgeYears, 70); // the only match is m2
        m1.SpouseId = m2.SpouseId = -1; m1.AgeYears = 30; m2.AgeYears = 30; m1.HouseId = -1; m2.HouseId = -1; p.MarryAccept = 5;
        var wed = ApplyAs(w, m1, ActionKind.Marry);
        Check(ByConvention(wed, ActionKind.Marry, m1) && wed.Detail == "married" && wed.OtherCharacter == m2.Id && m1.SpouseId == m2.Id && m2.SpouseId == m1.Id, "a marriage joins two notables");
        m2.Standing = 0.05; m2.PatronId = -1; m1.Standing = 0.9; p.RecruitAccept = 5;
        foreach (var n in cap.Notables) if (n != m1 && n != m2) n.PatronId = n.Id; // only m2 is free to follow
        var rec = ApplyAs(w, m1, ActionKind.Recruit);
        Check(ByConvention(rec, ActionKind.Recruit, m1) && rec.Detail == "gained a follower" && m2.PatronId == m1.Id && m1.Clients.Contains(m2.Id), "recruiting makes a client of a weaker notable");
    }

    // ---------- Apply: economic and faith ----------

    static void Test_ActionsEconomyFaith()
    {
        var w = ActionWorld(305);
        var p = w.Params;
        var town = w.Settlements.Where(s => s.Alive && s.Population > 0).OrderByDescending(s => s.Population).First();
        var a = Stage(w, Spare(w), town, CharacterRole.Rebel, 0.6);

        // Hoard: goods from the town into the notable's wealth; resentment.
        town.Goods = Math.Max(town.Goods, 10_000); town.Agitation = 0;
        double g0 = town.Goods, w0 = a.Wealth;
        var hoard = ApplyAs(w, a, ActionKind.Hoard);
        Check(ByConvention(hoard, ActionKind.Hoard, a) && a.Wealth > w0 && Math.Abs((g0 - town.Goods) - (a.Wealth - w0)) < 1e-9 && town.Agitation > 0, "hoarding moves the town's goods into personal wealth, and the town resents it");

        // GiveAlms: wealth into food; agitation down; standing up.
        a.Wealth = 10; double f0 = town.FoodStores, st0 = a.Standing, ag0 = town.Agitation;
        var alms = ApplyAs(w, a, ActionKind.GiveAlms);
        Check(ByConvention(alms, ActionKind.GiveAlms, a) && a.Wealth < 10 && town.FoodStores > f0 && town.Agitation < ag0 && a.Standing > st0, "alms turn wealth into food, calm the town and raise standing");

        // Invest: the stake moves wealth up or down.
        town.MerchantShare = Math.Max(town.MerchantShare, 0.05); a.Wealth = 10;
        var inv = ApplyAs(w, a, ActionKind.Invest);
        Check(ByConvention(inv, ActionKind.Invest, a) && (inv.Detail == "the venture prospered" ? a.Wealth > 10 : a.Wealth < 10), "a venture prospers or fails (" + inv.Detail + ")");

        // FundTemple: wealth to the temple's stores and authority.
        var tt = w.Settlements.FirstOrDefault(s => s.Alive && ReligionSystem.TempleOf(w, s) != null);
        if (tt != null)
        {
            var t = ReligionSystem.TempleOf(w, tt);
            var z = Stage(w, Spare(w, a), tt, CharacterRole.Rebel, 0.5);
            z.Ideas.Clear(); IdeaSystem.Hold(w, z, t.Faith); z.Wealth = 10; t.Authority = Math.Min(t.Authority, 0.5);
            double tf = t.Food, ta = t.Authority;
            var fund = ApplyAs(w, z, ActionKind.FundTemple);
            Check(ByConvention(fund, ActionKind.FundTemple, z) && t.Food > tf && t.Authority > ta && z.Wealth < 10, "an endowment fills the temple's stores and raises its authority");
            z.Traits = new[] { DefaultDefs.Zealot }; tt.Zeal = 0; p.PersecuteMinority = 0;
            var pers = ApplyAs(w, z, ActionKind.Persecute);
            Check(ByConvention(pers, ActionKind.Persecute, z) && tt.Zeal > 0 && tt.Zeal <= p.PersecuteZealMax, "persecution raises the town's zeal");
        }
        else Check(false, "the world has a temple");

        // Convert: the actor takes up the majority's belief.
        var mt = w.Settlements.FirstOrDefault(s => s.Alive && s.MajorityBelief > 0);
        if (mt != null)
        {
            var c = Stage(w, Spare(w, a), mt, CharacterRole.Rebel, 0.3);
            c.Ideas.Clear(); c.FoundedIdea = -1;
            var other = w.Ideas.FirstOrDefault(i => i.IsBelief && i.Id != mt.MajorityBelief);
            if (other != null) IdeaSystem.Hold(w, c, other.Id);
            p.ConvertShare = 0;
            var conv = ApplyAs(w, c, ActionKind.Convert);
            Check(ByConvention(conv, ActionKind.Convert, c) && c.Ideas.Contains(mt.MajorityBelief) && c.Ideas.Count(i => w.IdeaById(i).IsBelief) == 1, "conversion: the majority's belief, and only one belief");
        }

        // FoundFaith: a visionary founds a belief citing the decision.
        var v = Stage(w, Spare(w, a), town, CharacterRole.Rebel, 0.5);
        v.FoundedIdea = -1; v.Traits = new[] { DefaultDefs.Visionary };
        int ideas0 = w.Ideas.Count;
        var ff = ApplyAs(w, v, ActionKind.FoundFaith);
        Check(ByConvention(ff, ActionKind.FoundFaith, v) && w.Ideas.Count == ideas0 + 1 && v.FoundedIdea == w.Ideas.Count && w.IdeaById(v.FoundedIdea).IsBelief, "a visionary founds a new belief");
        Check(w.Chronicle.Any(e => (e.Type == WorldEventType.IdeaFounded || e.Type == WorldEventType.Schism) && e.CharacterId == v.Id && e.Causes.Contains(ff.Id)), "the founding cites the decision");

        // LeadSettlers: a new town; the leader moves there.
        var crowded = w.Settlements.FirstOrDefault(s => s.Alive && s.Population > 0 && w.Sites[s.SiteId - 1].Links.Any(l => w.Sites[l.To - 1].SettlementId == 0));
        if (crowded != null)
        {
            var l = Stage(w, Spare(w, a, v), crowded, CharacterRole.Rebel, 0.5);
            p.FoundingMinPop = 100; p.FoundingProsperity = 10;
            int n0 = w.Settlements.Count; long pop0 = crowded.Population;
            var go = ApplyAs(w, l, ActionKind.LeadSettlers);
            var ns = w.Settlements.Last();
            Check(ByConvention(go, ActionKind.LeadSettlers, l) && w.Settlements.Count == n0 + 1 && go.OtherParty == ns.Id && ns.Population > 0 && crowded.Population < pop0, "settlers found a new town (" + go.Detail + ")");
            Check(l.Settlement == ns.Id && ns.Notables.Contains(l) && !crowded.Notables.Contains(l), "the leader moves to the new town");
            Check(w.Chronicle.Any(e => e.Type == WorldEventType.Founding && e.Settlement == ns.Id && e.CharacterId == l.Id && e.Causes.Contains(go.Id)), "the founding names the leader and cites the decision");
        }
        else Check(false, "some town has an empty linked site");

        // Preaching raises exposure: the same world with and without a preacher, ideas spreading for ten years.
        var wa = ActionWorld(306, q => q.PreachExposure = 1); var wb = ActionWorld(306, q => q.PreachExposure = 1);
        var idea = wa.Ideas.Where(i => i.IsBelief && !i.Extinct).OrderByDescending(i => i.Holders).FirstOrDefault();
        Check(idea != null, "the twin worlds have a belief");
        if (idea == null) return;
        var townA = wa.Settlements.Where(s => s.Alive && s.Population > 0).OrderBy(s => IdeaSystem.Share(s, idea.Id)).First();
        var pr = Stage(wa, Spare(wa), townA, CharacterRole.Prophet, 0.8);
        pr.Ideas.Clear(); IdeaSystem.Hold(wa, pr, idea.Id);
        double v0 = ActionSystem.Evaluate(wa, pr, ActionKind.Preach, out int where);
        var preach = ActionSystem.Apply(wa, pr, ActionKind.Preach, where, "need of belonging", 0, new Pcg32(9));
        var at = wa.Settlements[where - 1];
        Check(ByConvention(preach, ActionKind.Preach, pr) && at.PreachIdea == idea.Id && at.PreachStrength > 0, "preaching sets the town's preached idea and strength");
        // Mirror the staging in the twin (without the preaching), then spread for ten years (no mind: the pressure stays).
        var prB = wb.CharacterById(pr.Id); Stage(wb, prB, wb.Settlements[townA.Id - 1], CharacterRole.Prophet, 0.8); prB.Ideas.Clear(); IdeaSystem.Hold(wb, prB, idea.Id);
        Simulator.Run(wa, 40); Simulator.Run(wb, 40);
        double shareA = IdeaSystem.Share(at, idea.Id), shareB = IdeaSystem.Share(wb.Settlements[where - 1], idea.Id);
        Check(shareA > shareB, "preaching spreads the belief faster (" + shareA.ToString("P1") + " vs " + shareB.ToString("P1") + " without)");
    }

    // ---------- Apply: war and violence ----------

    static void Test_ActionsViolence()
    {
        var w = ActionWorld(308);
        var p = w.Params;
        var (bs, bo) = BorderPair(w);
        Check(bs != null, "two polities share a border");
        if (bs == null) return;
        var mine = w.Polities[bs.PolityId - 1]; var theirs = w.Polities[bo.PolityId - 1];

        // UrgeWar raises the war urge, and with it declarations: twin worlds with and without the urge.
        var g = Stage(w, Spare(w), bs, CharacterRole.Rebel, 0.6);
        p.WarEnabled = true; w.Truces.Clear(); mine.AtWar = 0; theirs.AtWar = 0;
        g.Grudges.Add(new Grudge { Kind = GrudgeTarget.Polity, Target = theirs.Id, Strength = 0.9 });
        var urge = ApplyAs(w, g, ActionKind.UrgeWar);
        Check(ByConvention(urge, ActionKind.UrgeWar, g) && urge.Polity > 0 && mine.WarUrge.TryGetValue(urge.Polity, out var u) && u > 0, "urging war raises the polity's war urge against the target");
        int target = urge.Polity;
        int Declarations(World x, bool urged)
        {
            var pa = x.Polities[mine.Id - 1];
            int n = 0;
            x.Params.WarEnabled = true; x.Params.WarRate = 0.02;
            for (int i = 0; i < 200; i++)
            {
                foreach (var q in x.Polities) q.AtWar = 0;
                x.Truces.Clear();
                pa.WarUrge.Clear(); if (urged) pa.WarUrge[target] = 1;
                int before = x.Wars.Count;
                WarSystem.Step(x);
                n += x.Wars.Skip(before).Count(wr => wr.Attacker == pa.Id && wr.Defender == target);
                x.Season += 4;
            }
            return n;
        }
        var x1 = ActionWorld(308); var x2 = ActionWorld(308);
        int urged = Declarations(x1, true), plain = Declarations(x2, false);
        Check(urged > plain, "an urged polity declares war on its target more often (" + urged + " vs " + plain + ")");
        p.WarEnabled = false;

        // LeadRaid: plunder, deaths and enmity, or the leader's fall.
        var r = Stage(w, Spare(w, g), bs, CharacterRole.Rebel, 0.9);
        p.RaidLeadOdds = 5; p.RaidLeadDeath = 0;
        double en0 = WarSystem.Enmity(w, theirs.Id, mine.Id);
        bool took = false; WorldEvent raid = null;
        for (ulong k = 1; k <= 20 && !took; k++)
        {
            double v = ActionSystem.Evaluate(w, r, ActionKind.LeadRaid, out int rt);
            if (v <= 0) break;
            var victim = w.Settlements[rt - 1]; double goods0 = victim.Goods; long pop0 = victim.Population;
            raid = ActionSystem.Apply(w, r, ActionKind.LeadRaid, rt, "need of wealth", 0, new Pcg32(k));
            took = raid.Detail == "took plunder";
            if (took) Check(victim.Goods < goods0 && victim.Population <= pop0 && raid.OtherParty == victim.Id && victim.Population == pop0 - raid.Deaths, "a raid takes goods and kills (" + raid.Deaths + " dead)");
        }
        Check(took && ByConvention(raid, ActionKind.LeadRaid, r), "a raid led by a notable is a Decision event");
        if (took && raid.Polity == theirs.Id) Check(WarSystem.Enmity(w, theirs.Id, mine.Id) > en0, "the raided polity's enmity rises");

        // Assassination: kills, cites, and the victim's death cites it.
        var a = Stage(w, Spare(w, g, r), bs, CharacterRole.Rebel, 0.9); var b = Stage(w, Spare(w, g, r, a), bs, CharacterRole.Rebel, 0.1);
        RelationSystem.Ensure(w, a, b).Opinion = -0.95; // set outright: a first meeting already sets an opinion (M12 relations)
        p.AssassinOdds = 5; p.AssassinFoundFailed = 0;
        WorldEvent hit = null;
        for (ulong k = 1; k <= 20 && b.Alive; k++) hit = ApplyAs(w, a, ActionKind.Assassinate, k, "revenge");
        var ass = w.Chronicle.LastOrDefault(e => e.Type == WorldEventType.Assassination && e.OtherCharacter == b.Id && e.Detail == "killed");
        var death = w.Chronicle.LastOrDefault(e => e.Type == WorldEventType.Death && e.CharacterId == b.Id);
        Check(b.Status == CharacterStatus.Dead && ass != null && ass.CharacterId == a.Id && ass.Deaths == 1 && ass.Settlement == b.Settlement && ass.Causes.Contains(hit.Id), "an assassination kills the victim and cites the decision");
        Check(hit.OtherCharacter == b.Id && hit.Reason == "revenge", "the decision names the victim and the reason");
        Check(death != null && death.Detail.StartsWith("assassinated aged") && ass != null && death.Causes.Contains(ass.Id), "the victim's death cites the assassination");
        Check(!bs.Notables.Contains(b), "the dead leave the town's notables");

        // Defection: the character moves consistently.
        var d = Stage(w, Spare(w, g, r, a), bs, CharacterRole.General, 0.5);
        mine.Legitimacy = 0.1; p.DefectCaught = 0; d.Needs[(int)Need.Safety] = 0.1;
        var from = w.Settlements[d.Settlement - 1];
        var def = ApplyAs(w, d, ActionKind.Defect);
        var to = def.OtherParty > 0 ? w.Settlements[def.OtherParty - 1] : null;
        Check(ByConvention(def, ActionKind.Defect, d) && to != null && to.PolityId != mine.Id && def.Polity == to.PolityId, "a defection is chronicled with the polity gone over to");
        Check(to != null && d.Settlement == to.Id && to.Notables.Contains(d) && !from.Notables.Contains(d) && w.Settlements.Count(s => s.Notables.Contains(d)) == 1, "the defector is in exactly one town's notables, the new one");
        Check(w.Wars.All(x => x.Ended || (x.AttackerGeneral != d.Id && x.DefenderGeneral != d.Id)) && w.Polities.All(x => x.Plotter != d.Id), "a defector commands no army and leads no plot at home");
    }

    // ---------- the loop ----------

    static void Test_ActionsLoop()
    {
        var w = SmallWorld(311, 24);
        Simulator.Run(w, 4 * 300);
        var dec = w.Chronicle.Where(e => e.Type == WorldEventType.Decision).ToList();
        var kinds = dec.GroupBy(e => e.Action).OrderByDescending(x => x.Count()).ToList();
        Console.WriteLine("  decisions in 300 years: " + dec.Count + " (" + string.Join(", ", kinds.Select(k => k.Key + " " + k.Count())) + ")");
        Check(kinds.Count >= 12, "decisions of many kinds (" + kinds.Count + " of " + Actions.Count + ")");
        Check(dec.Count <= w.Params.DecisionBudget * 300, "within the yearly budget");
        var reasons = new HashSet<string> { "ambition", "revenge", "need of safety", "need of wealth", "need of status", "need of belonging", "temperament", "loyalty", "fear" };
        Check(dec.All(e => Enum.TryParse<ActionKind>(e.Action, out _) && reasons.Contains(e.Reason) && e.CharacterId > 0 && e.Settlement > 0 && e.Detail != null), "every decision names a known action, a reason, the actor, the town and an outcome");
        var raw = new Regex(@"\b(settlement|character|polity|event|town|id)\s*#?\d", RegexOptions.IgnoreCase);
        var told = w.Chronicle.Where(e => e.Type == WorldEventType.Decision || e.Type == WorldEventType.Assassination).ToList();
        Check(told.All(e => e.Detail == null || !raw.IsMatch(e.Detail)), "no raw ids in decisions' and assassinations' details");
        Check(w.Chronicle.Where(e => e.Type == WorldEventType.Assassination).All(e => e.CharacterId > 0 && e.OtherCharacter > 0 && (e.Detail == "killed" ? e.Deaths == 1 : e.Deaths == 0)), "assassinations name both sides and count the dead");
        Check(w.Settlements.All(s => s.Notables.All(c => c.Settlement == s.Id)) && w.Characters.Where(c => c.Alive).All(c => w.Settlements[c.Settlement - 1].Notables.Contains(c)), "every living notable is listed where they live, once moved or not");
        Check(w.Settlements.All(s => s.Agitation <= w.Params.RallyAgitationMax + 1e-12 && s.Agitation >= -w.Params.AlmsCalmMax - 1e-12 && s.Zeal <= w.Params.PersecuteZealMax + 1e-12), "pressures stay within their caps");
        Check(w.Polities.All(x => x.CoupPlot >= 0 && x.CoupPlot <= 1 && x.WarUrge.Values.All(v => v > 0 && v <= 1)), "plots and urges within 0..1");
        var exp = Explain.Why(w, dec[dec.Count / 2].Id);
        Check(!string.IsNullOrEmpty(exp), "a decision can be explained by the story layer");

        // Determinism: the same seed gives the same world, decisions included.
        var u1 = SmallWorld(312, 12); Simulator.Run(u1, 4 * 120);
        var u2 = SmallWorld(312, 12); Simulator.Run(u2, 4 * 120);
        Check(u1.StateHash() == u2.StateHash() && u1.Chronicle.Count == u2.Chronicle.Count
              && u1.Chronicle.Where(e => e.Type == WorldEventType.Decision).Select(e => e.Action + e.Detail + e.CharacterId).SequenceEqual(u2.Chronicle.Where(e => e.Type == WorldEventType.Decision).Select(e => e.Action + e.Detail + e.CharacterId)),
              "the same seed gives the same decisions and the same world (hash " + u1.StateHash().ToString("x16") + ")");
    }
}
