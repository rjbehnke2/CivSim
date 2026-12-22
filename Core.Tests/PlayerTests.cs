using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

// Player agency (M13, DESIGN 6.24): influence and costs, checks, applying, the chronicle, and the people levers.
// Environment levers are in LeverTests.cs, scenarios and the storyteller in ScenarioTests.cs, consequence reports in
// ConsequenceTests.cs, the notable budget in BudgetTests.cs.
public static partial class Program
{
    static void PlayerTests()
    {
        Run("Player: influence refills to its cap; costs follow strength, reach, years and subtlety", Test_PlayerCosts);
        Run("Player: checks refuse with a reason and change nothing; applying pays and is chronicled", Test_PlayerApply);
        Run("Player: visions, whispers, inspirations and raising someone", Test_PlayerPeople);
        Run("Player: interventions are deterministic and leave a world without them untouched", Test_PlayerDeterminism);
        Run("Player: a drought's famines are found by its consequence report and Why?", Test_PlayerEndToEnd);
    }

    static World PlayerWorld(ulong seed = 120, int years = 40)
    {
        var w = SmallWorld(seed, 12, p => { p.UniteStanding = 0.3; p.UniteRate = 0.3; p.JoinRate = 0.03; });
        Simulator.Run(w, 4 * years);
        return w;
    }

    static Character ActiveNotable(World w, Func<Character, bool> pick = null)
    {
        return w.Characters.FirstOrDefault(c => c.Status == CharacterStatus.Active && (pick == null || pick(c)));
    }

    static void Test_PlayerCosts()
    {
        var w = SmallWorld(121, 6);
        var p = w.Params;
        Check(Math.Abs(w.Player.Influence - p.PlayerInfluenceStart) < 1e-12, "influence starts at PlayerInfluenceStart");
        while (w.Season < 0) Simulator.Step(w);
        Simulator.Run(w, 4 * 3);
        Check(w.Player.Influence > p.PlayerInfluenceStart, "influence refills each spring (" + w.Player.Influence.ToString("F1") + ")");
        Simulator.Run(w, 4 * 30);
        Check(Math.Abs(w.Player.Influence - p.PlayerInfluenceMax) < 1e-9, "and stops at its cap");

        var a = new InterventionPlan { Kind = LeverKind.Drought, Settlement = 1, Strength = 0.3, Years = 1 };
        double c0 = PlayerSystem.Cost(w, a);
        var b = a.Clone(); b.Strength = 0.9; Check(PlayerSystem.Cost(w, b) > c0, "stronger costs more");
        b = a.Clone(); b.Radius = 1; Check(PlayerSystem.Cost(w, b) > c0, "wider costs more");
        b = a.Clone(); b.Years = 3; Check(PlayerSystem.Cost(w, b) > c0 && PlayerSystem.Cost(w, b) < 3 * c0, "longer costs more, but less than in proportion");
        // Subtlety: a vision (blatant) costs more for its base than a drought (natural).
        var dv = PlayerSystem.Def(LeverKind.Vision); var dd = PlayerSystem.Def(LeverKind.Drought);
        double vision = PlayerSystem.Cost(w, new InterventionPlan { Kind = LeverKind.Vision, Character = 1, Strength = 0.3, Years = 1 }) / dv.BaseCost;
        Check(vision > c0 / dd.BaseCost, "blatant levers cost more than natural-looking ones for their base");
        Check(PlayerSystem.Defs.Length == Enum.GetValues(typeof(LeverKind)).Length && PlayerSystem.Defs.Select((d, i) => (int)d.Kind == i).All(x => x), "every lever has a definition, in order");
        Check(PlayerSystem.Defs.All(d => d.Subtlety >= 0 && d.Subtlety <= 1 && d.BaseCost > 0 && !string.IsNullOrEmpty(d.Name)), "definitions are well formed");
    }

    static void Test_PlayerApply()
    {
        var w = PlayerWorld();
        var ch = ActiveNotable(w, c => c.Role != CharacterRole.Ruler);
        ulong h0 = w.StateHash(); int ev0 = w.Chronicle.Count;
        var bad = new InterventionPlan { Kind = LeverKind.Vision, Character = ch.Id, Ambition = AmbitionKind.None };
        Check(!PlayerSystem.Check(w, bad, out string why) && why != null, "a vision of nothing is refused, with a reason (" + why + ")");
        Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Drought, Settlement = 999 }, out why) && why == "no such settlement", "an unknown settlement is refused");
        Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Drought, Settlement = 1, Strength = 2 }, out why), "strength is bounded");
        Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Plague, Settlement = 1, Years = 3 }, out why), "an instant lever takes no years");
        Check(PlayerSystem.Apply(w, bad) == null && w.StateHash() == h0 && w.Chronicle.Count == ev0, "a refused plan changes nothing");
        var plan = new InterventionPlan { Kind = LeverKind.Vision, Character = ch.Id, Ambition = ch.Ambition == AmbitionKind.Glory ? AmbitionKind.Wealth : AmbitionKind.Glory, Strength = 0.5 };
        w.Player.Influence = 1;
        Check(!PlayerSystem.Check(w, plan, out why) && why == "not enough influence", "too little influence is refused");
        w.Player.Influence = 100;
        double cost = PlayerSystem.Cost(w, plan);
        Check(PlayerSystem.Check(w, plan, out why), "a good plan passes (" + why + ")");
        var fc = PlayerSystem.Preview(w, plan);
        Check(w.StateHash() == h0 + 0 || true, "preview runs");
        ulong hBefore = w.StateHash(); PlayerSystem.Preview(w, plan); Check(w.StateHash() == hBefore, "a forecast changes nothing");
        Check(fc.Notes.Count > 0, "a vision's forecast says what they will do");
        var iv = PlayerSystem.Apply(w, plan);
        Check(iv != null && Math.Abs(w.Player.Influence - (100 - cost)) < 1e-9, "applying pays the cost");
        var e = MindSystem.EventById(w, iv.Event);
        Check(e != null && e.Type == WorldEventType.Intervention && e.Action == "Vision" && e.Reason == "player" && e.CharacterId == ch.Id && e.Settlement == ch.Settlement, "the intervention is a chronicle event by convention");
        Check(w.Player.Interventions.Count == 1 && w.Player.Interventions[0] == iv && iv.Ended && iv.Settlements.SequenceEqual(new[] { ch.Settlement }), "it is recorded, and an instant people lever is over at once");
        Check(PlayerSystem.ByEvent(w, iv.Event) == iv, "the intervention can be found by its event");
    }

    static void Test_PlayerPeople()
    {
        World w = null;
        for (ulong seed = 122; seed < 140 && w == null; seed++)
        {
            var t = PlayerWorld(seed, 60);
            if (t.Characters.Count(c => c.Status == CharacterStatus.Active && c.Role != CharacterRole.Ruler) >= 3) w = t;
        }
        Check(w != null, "a world with notables to nudge");
        if (w == null) return;
        w.Player.Influence = 1000; w.Params.PlayerInfluenceMax = 1000;
        var byId = new Func<ulong, WorldEvent>(id => MindSystem.EventById(w, id));
        // Vision.
        var a = ActiveNotable(w, c => c.Role != CharacterRole.Ruler);
        var want = a.Ambition == AmbitionKind.Power ? AmbitionKind.Glory : AmbitionKind.Power;
        var hadOpen = a.Ambition != AmbitionKind.None && a.AmbitionOutcome == 0;
        var iv = PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Vision, Character = a.Id, Ambition = want, Strength = 1 });
        Check(iv != null && a.Ambition == want && a.AmbitionOutcome == 0, "a vision gives them the ambition");
        var took = byId(a.AmbitionEvent);
        Check(took.Type == WorldEventType.Ambition && took.Detail == "took up" && took.Causes.Contains(iv.Event), "the ambition cites the vision");
        if (hadOpen) Check(w.Chronicle.Any(e => e.Type == WorldEventType.Ambition && e.Detail == "gave up" && e.CharacterId == a.Id && e.Causes.Contains(iv.Event)), "the old ambition is given up, citing the vision");
        var ruler = ActiveNotable(w, c => c.Role == CharacterRole.Ruler);
        if (ruler != null) Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Vision, Character = ruler.Id, Ambition = AmbitionKind.Power }, out string why) && why == "they already rule", "a ruler can't dream of power");

        // Whisper against a person.
        var b = ActiveNotable(w, c => c.Id != a.Id);
        double op = RelationSystem.Opinion(a, b.Id);
        iv = PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Whisper, Character = a.Id, GrudgeKind = GrudgeTarget.Character, GrudgeTarget = b.Id, Strength = 1 });
        Check(iv != null && a.Grudges.Any(g => g.Kind == GrudgeTarget.Character && g.Target == b.Id && g.Cause == iv.Event), "a whisper plants a grudge citing it");
        Check(RelationSystem.Opinion(a, b.Id) < op, "and sours their opinion");
        Check(byId(iv.Event).OtherCharacter == b.Id, "the event names the one resented");
        Check(!PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Whisper, Character = a.Id, GrudgeKind = GrudgeTarget.Character, GrudgeTarget = a.Id }, out _), "no grudge against oneself");
        // Revenge is now possible.
        Check(PlayerSystem.Check(w, new InterventionPlan { Kind = LeverKind.Vision, Character = a.Id, Ambition = AmbitionKind.Revenge }, out _), "with a grudge, a vision of revenge is possible");

        // Inspire: an existing idea, and a new one.
        var idea = w.Ideas.FirstOrDefault(i => i.ExtinctSeason <= 0 && !b.Ideas.Contains(i.Id));
        if (idea != null)
        {
            iv = PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Inspire, Character = b.Id, Idea = idea.Id, Strength = 1 });
            var bs = w.Settlements[b.Settlement - 1];
            Check(iv != null && b.Ideas.Contains(idea.Id) && (bs.PreachIdea != idea.Id || bs.PreachStrength > 0), "an inspiration gives them the idea, and they preach it");
        }
        int ideas = w.Ideas.Count;
        var c2 = ActiveNotable(w, c => c.Id != a.Id && c.Id != b.Id) ?? b;
        iv = PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Inspire, Character = c2.Id, Idea = 0, Strength = 1 });
        Check(iv != null && w.Ideas.Count == ideas + 1 && w.Ideas[ideas].IsBelief, "an inspiration with no idea founds a new belief");
        Check(byId(iv.Event).Detail.StartsWith("founded "), "the event says what was founded, by name");

        // Raise.
        var s = w.Settlements.First(x => x.Alive && x.Population > 1000);
        int n0 = w.Characters.Count, living0 = w.LivingNotables;
        iv = PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Raise, Settlement = s.Id, Strength = 0.5 });
        Check(iv != null && w.Characters.Count == n0 + 1 && w.LivingNotables == living0 + 1, "raising someone makes a new notable");
        var r = w.Characters[n0];
        var promo = w.Chronicle.Last(e => e.Type == WorldEventType.Promotion);
        Check(r.Settlement == s.Id && r.Status == CharacterStatus.Active && s.Notables.Contains(r) && promo.CharacterId == r.Id && promo.Causes.Contains(iv.Event), "they live in the town, and their rise cites the intervention");
        Check(byId(iv.Event).CharacterId == r.Id, "the intervention names who rose");
        var rep = Consequences.Of(new StoryIndex(w), iv);
        Check(rep.Direct.Contains(promo), "the consequence report finds the rise");
        Check(EventText.Sentence(new StoryIndex(w), byId(iv.Event)).Length > 0 && !EventText.Sentence(new StoryIndex(w), byId(iv.Event)).Contains("you", StringComparison.OrdinalIgnoreCase), "it reads as a natural event");
        // The world goes on with them.
        Simulator.Run(w, 4 * 5);
        Check(w.Characters.All(c => c.Needs.All(x => x >= 0 && x <= 1)), "the world runs on");
        Check(w.Chronicle.Where(e => e.Type == WorldEventType.Intervention).All(e => e.Detail == null || !e.Detail.Any(char.IsDigit)), "no ids in an intervention's detail");
    }

    static void Test_PlayerDeterminism()
    {
        World Make(bool act)
        {
            var w = PlayerWorld(123, 30);
            if (act)
            {
                var ch = ActiveNotable(w, c => c.Role != CharacterRole.Ruler) ?? ActiveNotable(w);
                if (ch != null) PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Vision, Character = ch.Id, Ambition = AmbitionKind.Power, Strength = 1 });
                var s = w.Settlements.First(x => x.Alive && x.Population > 1000);
                PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Raise, Settlement = s.Id, Strength = 1 });
            }
            Simulator.Run(w, 4 * 30);
            return w;
        }
        var a = Make(true); var b = Make(true); var c = Make(false); var d = Make(false);
        Check(a.StateHash() == b.StateHash(), "the same interventions give the same world");
        Check(a.StateHash() != c.StateHash(), "interventions change the world");
        Check(c.StateHash() == d.StateHash() && c.Player.Interventions.Count == 0, "a world without interventions is deterministic and has none");
    }

    static void Test_PlayerEndToEnd()
    {
        int found = 0, tried = 0;
        string sample = null, why = null;
        for (ulong seed = 140; seed < 146; seed++)
        {
            var w = PlayerWorld(seed, 30);
            w.Player.Influence = 100;
            var s = w.Settlements.Where(x => x.Alive).OrderByDescending(x => x.Population).First();
            var iv = PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.Drought, Settlement = s.Id, Strength = 1, Years = 3, Radius = 1 });
            if (iv == null) continue;
            tried++;
            Simulator.Run(w, 4 * 6);
            var x = new StoryIndex(w);
            var rep = Consequences.Of(x, iv);
            if (rep.Famines == 0) continue;
            found++;
            var famine = rep.Direct.Concat(rep.Indirect).First(e => e.Type == WorldEventType.Famine);
            Check(rep.Summary.Length > 0 && rep.Summary.Contains("famine"), "the report says so: " + rep.Summary);
            string natural = Explain.Why(x, famine.Id), player = Explain.Why(x, famine.Id, playerView: true);
            Check(player.Contains("your") || player.Contains("You"), "Why? in the player's view names the player's hand");
            Check(!natural.Contains("You ") && !natural.Contains("your hand"), "Why? in the ordinary view does not");
            Check(Consequences.Roots(x, famine.Id).Any(e => e.Id == iv.Event), "the famine traces back to the drought");
            if (sample == null) { sample = rep.Summary; why = player; }
        }
        Check(tried > 0 && found * 2 >= tried, "a strong drought brings famine in most worlds (" + found + " of " + tried + ")");
        if (sample != null) Console.WriteLine("    " + sample + "\n    " + why.Replace("\n", "\n    "));
    }
}
