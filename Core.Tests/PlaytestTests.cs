using System;
using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

// Faults found by playing the game (docs/qa/reports), a test for each.
public static partial class Program
{
    static void PlaytestTests()
    {
        Run("Playtest: what a decision led to is not told twice in a sentence", Test_DecisionToldOnce);
        Run("Playtest: a deed that was never done is not told as done", Test_UndoneDeeds);
        Run("Playtest: a vision they already have gives nothing up", Test_SameVision);
    }

    static void Test_DecisionToldOnce()
    {
        var w = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), new SimParams { Settlements = 50 }, 42);
        Simulator.Run(w, 4 * 150);
        var x = new StoryIndex(w);
        var told = w.Chronicle.Where(e => e.Type == WorldEventType.Decision).ToList();
        var wed = told.FirstOrDefault(e => e.Detail == "married");
        Check(wed != null, "a marriage decided on in 150 years");
        if (wed != null) Check(!EventText.Sentence(x, wed).TrimEnd('.').EndsWith(": married", StringComparison.Ordinal), "a marriage is told once: " + EventText.Sentence(x, wed));
        // Defections are rarer: the same decision, as if it had gone so.
        var some = told.First(e => e.Action == ActionKind.Defect.ToString() || e.Detail == "married");
        string was = some.Detail;
        foreach (string d in new[] { "went over to the enemy", "went over to a neighbouring polity" })
        {
            some.Detail = d;
            Check(!EventText.Sentence(x, some).Contains(d), "a defection is told once: " + EventText.Sentence(x, some));
        }
        some.Detail = was;
    }

    static void Test_UndoneDeeds()
    {
        var done = new System.Collections.Generic.Dictionary<string, string>
        {
            { "Marry", "married" }, { "Recruit", "gathered followers" }, { "Invest", "invested in" }, { "LeadSettlers", "led settlers" }, { "FundTemple", "endowed the" }, { "Preach", "preached" },
            { "FoundFaith", "began to teach" }, { "Persecute", "persecuted" }, { "Convert", "took up the faith" }, { "LeadRaid", "led a raid" }, { "Defect", "went over" }, { "BackRuler", "backed" },
        };
        string[] never = { "found no", "found nowhere", "was refused", "was caught", "had no", "had already" };
        int told = 0; string wrong = null;
        foreach (ulong seed in new ulong[] { 42, 7 })
        {
            var w = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), new SimParams { Settlements = 50 }, seed);
            Simulator.Run(w, 4 * 150);
            var x = new StoryIndex(w);
            foreach (var e in w.Chronicle.Where(e => e.Type == WorldEventType.Decision && e.Detail != null && e.Action != null && done.ContainsKey(e.Action)))
            {
                if (!never.Any(n => e.Detail.StartsWith(n, StringComparison.Ordinal))) continue;
                told++;
                string s = EventText.Sentence(x, e);
                if (s.Contains(" " + done[e.Action])) wrong = wrong ?? s;
            }
        }
        Check(told > 0 && wrong == null, told + " deeds that came to nothing are told as tried" + (wrong != null ? ", but: " + wrong : ""));
    }

    static void Test_SameVision()
    {
        var w = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), new SimParams { Settlements = 12 }, 7);
        Simulator.Run(w, 4 * 60);
        var ch = w.Characters.First(c => c.Alive);
        ch.Ambition = AmbitionKind.Faith; ch.AmbitionOutcome = 0;
        string same = string.Join("; ", PlayerSystem.Preview(w, new InterventionPlan { Kind = LeverKind.Vision, Character = ch.Id, Ambition = AmbitionKind.Faith }).Notes);
        string other = string.Join("; ", PlayerSystem.Preview(w, new InterventionPlan { Kind = LeverKind.Vision, Character = ch.Id, Ambition = AmbitionKind.Glory }).Notes);
        Check(!same.Contains("giving up") && other.Contains("giving up"), "only another ambition is given up (" + same + " / " + other + ")");
    }
}
