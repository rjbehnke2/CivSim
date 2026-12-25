using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Definitions;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

// Character AI (M12, DESIGN 6.23): needs, mood, wealth, grudges, ambitions, fit and reasons, the decision budget.
// Actions are in ActionTests.cs, relationships in RelationTests.cs, the chronicle and biographies in ArcTests.cs.
public static partial class Program
{
    static void MindTests()
    {
        Run("Mind: needs, mood and wealth stay in range; grudges are valid and bounded", Test_MindNeeds);
        Run("Mind: grudges from conquest, renewal, the cap and fading", Test_MindGrudges);
        Run("Mind: ambitions are taken up, pursued and end, each in the chronicle", Test_MindAmbitions);
        Run("Mind: fit follows personality, ambition and needs; reasons name why", Test_MindFit);
        Run("Mind: the decision budget holds, and the mind can be switched off", Test_MindBudget);
    }

    static World _mindWorld;
    static World MindWorld()
    {
        if (_mindWorld != null) return _mindWorld;
        var w = SmallWorld(95, 24, p => { p.UniteStanding = 0.3; p.UniteRate = 0.3; p.JoinRate = 0.03; });
        Simulator.Run(w, 4 * 250);
        return _mindWorld = w;
    }

    static void Test_MindNeeds()
    {
        var w = MindWorld();
        var active = w.Characters.Where(c => c.Status == CharacterStatus.Active).ToList();
        Check(active.Count > 0, "there are active notables (" + active.Count + ")");
        Check(active.All(c => c.Needs.All(n => n >= 0 && n <= 1)), "needs within 0..1");
        Check(active.All(c => c.Mood >= -1 && c.Mood <= 1), "mood within -1..1");
        Check(w.Characters.All(c => c.Wealth >= 0), "wealth never negative");
        Check(active.Any(c => c.Wealth > 0), "notables earn a personal fortune");
        double rulers = active.Where(c => c.Role == CharacterRole.Ruler).Select(c => c.Wealth).DefaultIfEmpty(0).Average();
        double rebels = active.Where(c => c.Role == CharacterRole.Rebel).Select(c => c.Wealth).DefaultIfEmpty(0).Average();
        Console.WriteLine("  mean wealth: rulers " + rulers.ToString("F1") + ", rebels " + rebels.ToString("F1") + "; mean mood " + active.Average(c => c.Mood).ToString("F2"));
        if (active.Any(c => c.Role == CharacterRole.Ruler) && active.Any(c => c.Role == CharacterRole.Rebel)) Check(rulers > rebels, "rulers are richer than rebels");
        Check(active.Select(c => c.Mood).Distinct().Count() > active.Count / 2, "moods differ between notables");
        Check(w.Characters.All(c => c.Grudges.Count <= 4), "at most four grudges each");
        foreach (var c in w.Characters)
            foreach (var g in c.Grudges)
            {
                Check(g.Strength > 0 && g.Strength <= 1 && g.Cause != 0 && g.Target > 0, "a grudge has a strength, a target and a cause");
                if (g.Kind == GrudgeTarget.Character) Check(g.Target != c.Id && g.Target <= w.Characters.Count, "a grudge against a person names another character");
                if (g.Kind == GrudgeTarget.Polity) Check(g.Target <= w.Polities.Count, "a grudge against a polity names a polity");
            }
        Check(w.Characters.Any(c => c.Grudges.Count > 0), "some notables hold grudges");
    }

    static void Test_MindGrudges()
    {
        var w = SmallWorld(96, 8);
        w = World.Create(w.Defs, w.Params, w.Seed, 3); // this small world has an active notable at year 40 under these rules
        while (w.Season < 0) Simulator.Step(w);
        Simulator.Run(w, 4 * 40);
        var ch = w.Characters.FirstOrDefault(c => c.Status == CharacterStatus.Active);
        if (ch == null) { Check(false, "a notable to test with"); return; }
        ch.Grudges.Clear();
        double mood = ch.Mood;
        MindSystem.AddGrudge(w, ch, GrudgeTarget.Raiders, 7, 0.4, 1);
        Check(ch.Grudges.Count == 1 && ch.Mood < mood, "a new grudge is held and darkens the mood");
        MindSystem.AddGrudge(w, ch, GrudgeTarget.Raiders, 7, 0.4, 2);
        Check(ch.Grudges.Count == 1 && ch.Grudges[0].Strength > 0.4 && ch.Grudges[0].Cause == 2, "a renewed wrong strengthens the old grudge and cites the new cause");
        MindSystem.AddGrudge(w, ch, GrudgeTarget.Character, ch.Id, 0.9, 3);
        Check(ch.Grudges.Count == 1, "no grudge against oneself");
        for (int k = 0; k < 6; k++) MindSystem.AddGrudge(w, ch, GrudgeTarget.Raiders, 20 + k, 0.1 + 0.1 * k, 10UL + (ulong)k);
        Check(ch.Grudges.Count == 4 && ch.Grudges.Min(g => g.Strength) >= 0.3 - 1e-9, "the cap keeps the strongest four");

        // A conquest: the conquered town's notables hold it against the conqueror.
        var mw = MindWorld();
        var conq = mw.Chronicle.Where(e => e.Type == WorldEventType.Conquest).ToList();
        Console.WriteLine("  conquests " + conq.Count + "; grudges against polities " + mw.Characters.Sum(c => c.Grudges.Count(g => g.Kind == GrudgeTarget.Polity))
            + ", persons " + mw.Characters.Sum(c => c.Grudges.Count(g => g.Kind == GrudgeTarget.Character)) + ", raiders " + mw.Characters.Sum(c => c.Grudges.Count(g => g.Kind == GrudgeTarget.Raiders)));
        if (conq.Count > 0)
        {
            var w2 = SmallWorld(97, 24, p => { p.UniteStanding = 0.3; p.UniteRate = 0.3; p.JoinRate = 0.03; });
            Simulator.Run(w2, 4 * 80);
            var s = w2.Settlements.FirstOrDefault(x => x.Alive && x.Notables.Any(c => c.Status == CharacterStatus.Active && c.Role != CharacterRole.Ruler));
            var other = s == null ? null : w2.Polities.FirstOrDefault(q => !q.Ended && q.Id != s.PolityId);
            if (s != null && other != null)
            {
                var n = s.Notables.First(c => c.Status == CharacterStatus.Active && c.Role != CharacterRole.Ruler);
                var ev = w2.NewEvent(WorldEventType.Conquest, s, 0); ev.Polity = other.Id;
                n.Grudges.Clear();
                Simulator.Run(w2, 4);
                Check(!n.Alive || n.Grudges.Any(g => g.Kind == GrudgeTarget.Polity && g.Target == other.Id && g.Cause == ev.Id), "a conquered town's notables hold it against the conqueror");
            }
        }
        // Fading.
        var f = w.Characters.First(c => c.Status == CharacterStatus.Active);
        f.Grudges.Clear(); MindSystem.AddGrudge(w, f, GrudgeTarget.Raiders, 99, 0.5, 5);
        for (int y = 0; y < 3; y++) Simulator.Run(w, 4);
        Check(!f.Alive || f.Grudges.All(g => g.Target != 99 || g.Strength < 0.5), "grudges fade");
    }

    static void Test_MindAmbitions()
    {
        var w = MindWorld();
        var amb = w.Chronicle.Where(e => e.Type == WorldEventType.Ambition).ToList();
        var names = new HashSet<string> { "power", "wealth", "faith", "revenge", "glory", "protect" };
        var details = new HashSet<string> { "took up", "achieved", "gave up", "failed" };
        Console.WriteLine("  ambitions: " + string.Join(", ", amb.GroupBy(e => e.Reason + " " + e.Detail).OrderBy(g => g.Key).Select(g => g.Key + " " + g.Count())));
        Check(amb.Count > 0, "ambitions are taken up");
        Check(amb.All(e => names.Contains(e.Reason) && details.Contains(e.Detail) && e.CharacterId > 0), "every ambition event names its goal, its stage and its character");
        Check(amb.Select(e => e.Reason).Distinct().Count() >= 4, "several kinds of ambition appear");
        Check(amb.Any(e => e.Detail == "achieved"), "some ambitions are achieved");
        Check(amb.Any(e => e.Detail != "took up" && e.Detail != "achieved"), "some ambitions fail or are given up");
        // Each outcome cites its taking-up, by the same character; one goal at a time.
        var byId = w.Chronicle.ToDictionary(e => e.Id);
        foreach (var e in amb.Where(e => e.Detail != "took up"))
        {
            var start = e.Causes.Select(c => byId[c]).LastOrDefault(c => c.Type == WorldEventType.Ambition && c.Detail == "took up");
            Check(start != null && start.CharacterId == e.CharacterId && start.Reason == e.Reason, "an ambition's outcome cites its taking-up");
        }
        foreach (var g in amb.GroupBy(e => e.CharacterId))
        {
            int open = 0; bool ok = true;
            foreach (var e in g.OrderBy(e => e.Id)) { open += e.Detail == "took up" ? 1 : -1; if (open < 0 || open > 1) ok = false; }
            Check(ok, "a character pursues one ambition at a time");
        }
        foreach (var c in w.Characters.Where(c => c.Ambition != AmbitionKind.None))
        {
            Check(c.AmbitionEvent != 0 && byId[c.AmbitionEvent].Detail == "took up" && byId[c.AmbitionEvent].CharacterId == c.Id, "a pursued ambition has its event");
            Check(c.AmbitionProgress >= 0 && c.AmbitionProgress <= 1, "progress within 0..1");
            if (c.Ambition == AmbitionKind.Revenge) Check(c.AmbitionTarget > 0, "revenge has a target");
            if (c.Ambition == AmbitionKind.Faith) Check(c.AmbitionTarget > 0 && w.IdeaById(c.AmbitionTarget).IsBelief, "a faith ambition names a belief");
        }
        Check(!w.Characters.Any(c => c.Ambition == AmbitionKind.Power && c.Role == CharacterRole.Ruler && c.Alive && c.Status == CharacterStatus.Active
            && w.Season - c.AmbitionSince > 8), "a ruler does not keep pursuing power");
        foreach (var e in amb.Where(e => e.Reason == "revenge" && e.Detail == "took up"))
            Check(e.Polity > 0 || e.OtherCharacter > 0, "revenge names its target");
    }

    static void Test_MindFit()
    {
        var w = SmallWorld(98, 6);
        while (w.Season < 0) Simulator.Step(w);
        Simulator.Run(w, 4 * 20);
        var ch = w.Characters.First(c => c.Status == CharacterStatus.Active);
        var keep = (int[])ch.Traits.Clone();
        var preach = Actions.Of(ActionKind.Preach);
        ch.Traits = keep.Where(t => t != DefaultDefs.Zealot).ToArray();
        double plain = MindSystem.Fit(w, ch, preach);
        ch.Traits = keep.Where(t => t != DefaultDefs.Zealot).Append(DefaultDefs.Zealot).OrderBy(t => t).ToArray();
        double zealot = MindSystem.Fit(w, ch, preach);
        Check(zealot > plain, "a zealot is likelier to preach (" + zealot.ToString("F2") + " vs " + plain.ToString("F2") + ")");
        ch.Traits = keep;

        var invest = Actions.Of(ActionKind.Invest);
        var before = (AmbitionKind)ch.Ambition; var needs = (double[])ch.Needs.Clone();
        ch.Ambition = AmbitionKind.None; double none = MindSystem.Fit(w, ch, invest);
        ch.Ambition = AmbitionKind.Wealth; double rich = MindSystem.Fit(w, ch, invest);
        Check(rich > none, "an ambition for wealth favours investing");
        ch.Ambition = AmbitionKind.None;
        ch.Needs[(int)Need.Wealth] = 1; double full = MindSystem.Fit(w, ch, invest);
        ch.Needs[(int)Need.Wealth] = 0; double poor = MindSystem.Fit(w, ch, invest);
        Check(poor > full, "an unmet need for wealth favours investing");
        double mood = ch.Mood;
        ch.Mood = 0.8; double content = MindSystem.Fit(w, ch, Actions.Of(ActionKind.RallyUnrest));
        ch.Mood = -0.8; double angry = MindSystem.Fit(w, ch, Actions.Of(ActionKind.RallyUnrest));
        Check(angry > content, "a bad mood favours stirring up the people");
        ch.Mood = mood;
        Check(Actions.All.All(d => MindSystem.Fit(w, ch, d) >= 0), "fit is never negative");

        // Reasons.
        ch.Needs = new double[] { 1, 1, 1, 1 };
        ch.Ambition = AmbitionKind.Wealth; ch.AmbitionEvent = 42;
        Check(MindSystem.Reason(w, ch, invest, 0, out ulong cause) == "ambition" && cause == 42, "an action serving the ambition is done out of ambition, citing it");
        ch.Ambition = AmbitionKind.Revenge; ch.AmbitionTarget = 5; ch.AmbitionTargetKind = GrudgeTarget.Polity;
        ch.Grudges.Clear(); ch.Grudges.Add(new Grudge { Kind = GrudgeTarget.Polity, Target = 5, Strength = 0.8, Cause = 77 });
        Check(MindSystem.Reason(w, ch, Actions.Of(ActionKind.UrgeWar), 5, out cause) == "revenge" && cause == 77, "revenge cites the wrong");
        ch.Ambition = AmbitionKind.None; ch.Grudges.Clear();
        ch.Needs[(int)Need.Safety] = 0.1;
        Check(MindSystem.Reason(w, ch, Actions.Of(ActionKind.Defect), 0, out cause) == "fear", "fleeing when unsafe is out of fear");
        ch.Needs = new double[] { 1, 0.1, 1, 1 };
        Check(MindSystem.Reason(w, ch, Actions.Of(ActionKind.Hoard), 0, out cause) == "need of wealth", "hoarding when poor is for want of wealth");
        ch.Needs = new double[] { 1, 1, 1, 1 };
        Check(MindSystem.Reason(w, ch, Actions.Of(ActionKind.GiveAlms), 0, out cause) == "temperament", "otherwise, temperament");
        ch.Needs = needs; ch.Ambition = before;
    }

    static void Test_MindBudget()
    {
        var w = MindWorld();
        var dec = w.Chronicle.Where(e => e.Type == WorldEventType.Decision).ToList();
        foreach (var g in dec.GroupBy(e => e.Season / 4))
            Check(g.Count() <= w.Params.DecisionBudget, "at most the budget of decisions a year");
        foreach (var g in dec.GroupBy(e => e.CharacterId))
        {
            var seasons = g.Select(e => e.Season).OrderBy(x => x).ToList();
            bool spaced = true;
            for (int i = 1; i < seasons.Count; i++) if (seasons[i] - seasons[i - 1] < 4 * w.Params.DecisionYears) spaced = false;
            Check(spaced, "a notable decides at most once every " + w.Params.DecisionYears + " years");
        }
        Check(w.Characters.Sum(c => c.Decisions) == dec.Count, "each decision is in the chronicle");

        var off = SmallWorld(95, 24, p => { p.UniteStanding = 0.3; p.UniteRate = 0.3; p.JoinRate = 0.03; p.MindEnabled = false; });
        Simulator.Run(off, 4 * 100);
        var types = new[] { WorldEventType.Ambition, WorldEventType.Decision, WorldEventType.Assassination };
        Check(!off.Chronicle.Any(e => types.Contains(e.Type)), "with the mind off there are no ambitions or decisions");
        Check(off.Characters.All(c => c.Ambition == AmbitionKind.None && c.Wealth == 0), "with the mind off characters have no goals or fortunes");

        var again = SmallWorld(95, 24, p => { p.UniteStanding = 0.3; p.UniteRate = 0.3; p.JoinRate = 0.03; });
        Simulator.Run(again, 4 * 250);
        Check(again.StateHash() == w.StateHash(), "the mind is deterministic");
    }
}
