using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CivSim.Core.Characters;
using CivSim.Core.Definitions;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

// Player agency (M13, DESIGN 6.24): Scenario tests (goals and score; the storyteller).
public static partial class Program
{
    static void ScenarioTests()
    {
        Run("Scenarios: the catalogue, sensible targets in several worlds, scores in range, outcomes final", Test_ScenarioStart);
        Run("Scenarios: progress and outcomes follow constructed situations", Test_ScenarioOutcomes);
        Run("Scenarios: thrift, the storyteller's pool not counted, and Describe without raw ids", Test_ScenarioScore);
        Run("Scenarios: the storyteller off (and Plan) changes nothing; with no lever possible it changes only its pool", Test_StorytellerOff);
        Run("Scenarios: storyteller modes plan the intended kinds, within the pool, deterministically", Test_StorytellerPlans);
    }

    /// <summary>A world after burn-in and some years of history, with polities forming readily.</summary>
    static World ScenarioWorld(ulong seed, int years, Action<SimParams> tweak = null)
    {
        var w = SmallWorld(seed, 16, p => { p.UniteStanding = 0.3; p.UniteRate = 0.3; p.JoinRate = 0.03; tweak?.Invoke(p); });
        while (w.Season < 0) Simulator.Step(w);
        Simulator.Run(w, 4 * years);
        return w;
    }

    static readonly Regex ScenarioRawId = new Regex(@"#|\bid\b|\b(polity|settlement|faith|idea|house|character|person|war|tech) \d", RegexOptions.IgnoreCase);

    static void Test_ScenarioStart()
    {
        Check(Scenarios.All.Length >= 6, "at least six scenarios (" + Scenarios.All.Length + ")");
        Check(Scenarios.All.Select(d => d.Id).Distinct().Count() == Scenarios.All.Length, "scenario ids are unique");
        Check(Scenarios.All.All(d => d.Name.Length > 0 && d.Description.Length > 0 && d.TargetRule.Length > 0 && d.WinRule.Length > 0), "every scenario has a name, description, target rule and win rule");
        var p0 = new SimParams();
        Check(Scenarios.All.All(d => Scenarios.Years(p0, d.Id) > 0), "every scenario has a span");
        Check(Scenarios.Start(SmallWorld(1, 4), "no such") == null, "an unknown scenario does not start");

        var started = new Dictionary<string, int>();
        foreach (ulong seed in new ulong[] { 301, 302, 303 })
        {
            var w = ScenarioWorld(seed, 100);
            foreach (var d in Scenarios.All)
            {
                int t = Scenarios.Choose(w, d.Id);
                Check(t == Scenarios.Choose(w, d.Id), d.Name + ": the target choice is deterministic");
                if (!Scenarios.Available(w, d.Id, out string why)) { Check(!string.IsNullOrEmpty(why) && t < 0, d.Name + ": unavailable only without a target, and says why"); continue; }
                var st = Scenarios.Start(w, d.Id);
                Check(st != null && w.Player.Scenario == st && st.Target == t, d.Name + ": starts with the chosen target");
                if (st == null) continue;
                started[d.Id] = started.TryGetValue(d.Id, out int k) ? k + 1 : 1;
                switch (d.Target)
                {
                    case ScenarioTarget.World: Check(st.Target == 0, d.Name + ": world-wide"); break;
                    case ScenarioTarget.Region: // M17
                    {
                        var c = w.Settlements[st.Target - 1];
                        bool fromRealm = st.RegionPolity > 0;
                        Check(c.Alive && st.Region.Count > 0 && st.Region.Distinct().Count() == st.Region.Count && st.TownKnew.Count == st.Region.Count
                            && (fromRealm ? st.Region.All(id => w.Settlements[id - 1].PolityId == st.RegionPolity) && st.Region.Count >= w.Params.ScenarioRegionMin : st.Region.Contains(st.Target)),
                            d.Name + ": a region of " + st.Region.Count + " towns, " + (fromRealm ? "a realm's" : "around a town") + " (" + Scenarios.RegionName(w, st) + ")");
                        break;
                    }
                    case ScenarioTarget.Faith:
                    {
                        var idea = w.IdeaById(st.Target);
                        Check(idea.IsBelief && !idea.Extinct && idea.Holders > 0, d.Name + ": the target is a living faith");
                        int goal = w.Params.ScenarioFlameTowns;
                        int TownsOf(int id) => w.Settlements.Count(s => s.Alive && s.MajorityBelief == id);
                        Check(TownsOf(st.Target) < goal, d.Name + ": the target faith does not already hold the goal's towns (M14)");
                        bool anyTown = w.Ideas.Any(i => i.IsBelief && !i.Extinct && i.Holders > 0 && TownsOf(i.Id) > 0 && TownsOf(i.Id) < goal);
                        if (anyTown) Check(TownsOf(st.Target) > 0, d.Name + ": the target faith holds a town when any small faith does");
                        break;
                    }
                    case ScenarioTarget.Polity:
                    {
                        var pol = w.Polities[st.Target - 1];
                        Check(!pol.Ended && w.Polities.Where(q => !q.Ended).All(q => q.Members.Count(m => w.Settlements[m - 1].Alive) <= pol.Members.Count(m => w.Settlements[m - 1].Alive)), d.Name + ": the target is the largest realm");
                        break;
                    }
                    case ScenarioTarget.Settlement:
                        Check(w.Settlements.Where(s => s.Alive).All(s => s.Population <= w.Settlements[st.Target - 1].Population), d.Name + ": the target is the largest settlement");
                        Check(st.Goal > w.Settlements[st.Target - 1].Population, d.Name + ": the goal is above its people now");
                        break;
                    case ScenarioTarget.House:
                        Check(w.Polities.Any(q => !q.Ended && q.Dynasty == st.Target && q.Ruler > 0), d.Name + ": the target house rules a realm");
                        break;
                }
                Check(st.Score >= 0 && st.Score <= 100 && st.Progress >= 0 && st.Progress <= 1, d.Name + ": score and progress in range at the start");
                string text = Scenarios.Describe(w, st);
                Check(!ScenarioRawId.IsMatch(text) && text.Contains(d.Name), d.Name + ": Describe names it and shows no raw ids");
            }

            // Play one scenario on and check range and finality.
            if (seed != 301) continue; // one world plays them all (time)
            foreach (var d in Scenarios.All)
            {
                var w2 = ScenarioWorld(seed, 100, p => { p.ScenarioFlameYears = p.ScenarioUniteYears = p.ScenarioDarkYears = p.ScenarioCityYears = p.ScenarioPeaceYears = p.ScenarioFeedYears = 10; p.ScenarioGenerationYears = 3; p.ScenarioDynastyGenerations = 4; });
                var st = Scenarios.Start(w2, d.Id);
                if (st == null) continue;
                int outcomeSeason = 0; double final = 0; int records = 0, outcome = 0;
                for (int y = 0; y < 16; y++)
                {
                    Simulator.Run(w2, 4);
                    Check(st.Score >= 0 && st.Score <= 100.0001 && st.Progress >= 0 && st.Progress <= 1, d.Name + ": score within 0..100");
                    if (outcome != 0)
                    {
                        Check(st.Outcome == outcome && st.OutcomeSeason == outcomeSeason && st.Score == final && st.History.Count == records, d.Name + ": the outcome is final");
                    }
                    else if (st.Outcome != 0) { outcome = st.Outcome; outcomeSeason = st.OutcomeSeason; final = st.Score; records = st.History.Count; }
                }
                Check(st.Outcome != 0, d.Name + ": decided once its span has passed (" + st.Status + ")");
                Check(st.Outcome != 1 || st.Progress == 1, d.Name + ": a won scenario has full progress");
                Check(!ScenarioRawId.IsMatch(Scenarios.Describe(w2, st)), d.Name + ": Describe at the end shows no raw ids");
                Console.WriteLine("  " + d.Name + ": " + (st.Outcome == 1 ? "won" : "lost") + " (" + st.Status + "), score " + st.Score.ToString("F0"));
            }
        }
        foreach (var d in Scenarios.All)
        {
            int n = started.TryGetValue(d.Id, out int k) ? k : 0;
            Check(n >= (d.Target == ScenarioTarget.World || d.Target == ScenarioTarget.Settlement ? 3 : 1), d.Name + " starts in the worlds (" + n + " of 3)");
        }
    }

    static void Test_ScenarioOutcomes()
    {
        // Keep the flame: the faith dies out -> lost at once, progress 0; final even if it "returns".
        {
            var w = ScenarioWorld(312, 100);
            var st = Scenarios.Start(w, Scenarios.Flame);
            Check(st != null, "a faith to keep in this world");
            if (st != null)
            {
                var idea = w.IdeaById(st.Target);
                long holders = idea.Holders;
                Scenarios.Step(w);
                Check(st.Outcome == 0, "the flame is in play while the faith lives");
                idea.Extinct = true; idea.Holders = 0;
                Scenarios.Step(w);
                Check(st.Outcome == -1 && st.Progress == 0 && st.Score == 0, "the faith dying out loses Keep the flame");
                Check(Scenarios.Describe(w, st).Contains("Lost"), "Describe says it was lost");
                idea.Extinct = false; idea.Holders = holders;
                Scenarios.Step(w);
                Check(st.Outcome == -1 && st.Score == 0, "and the loss is final");
            }
        }
        // Peace in our time: progress grows with peaceful years; a war breaks it.
        {
            var w = ScenarioWorld(312, 30, p => { p.WarEnabled = false; p.ScenarioPeaceWars = 0; p.ScenarioPeaceYears = 20; });
            var st = Scenarios.Start(w, Scenarios.Peace);
            double before = st.Progress;
            Simulator.Run(w, 4 * 5);
            Check(st.Outcome == 0 && st.Progress > before, "peaceful years raise progress (" + before.ToString("F2") + " -> " + st.Progress.ToString("F2") + ")");
            var inside = new HashSet<int>(st.Region.Select(id => w.Settlements[id - 1].PolityId).Where(x => x > 0));
            var outside = w.Polities.Where(q => !q.Ended && !inside.Contains(q.Id)).Select(q => q.Id).Take(2).ToList();
            if (outside.Count == 2)
            {
                w.Wars.Add(new War { Id = w.Wars.Count + 1, Attacker = outside[0], Defender = outside[1], StartSeason = w.Season });
                Scenarios.Step(w);
                Check(st.Outcome == 0 && st.Count == 0, "a war between two realms outside the region leaves its peace (M17)");
            }
            int home = inside.Count > 0 ? inside.First() : 1;
            w.Wars.Add(new War { Id = w.Wars.Count + 1, Attacker = home, Defender = home == 1 ? 2 : 1, StartSeason = w.Season });
            double mid = st.Progress;
            Scenarios.Step(w);
            Check(st.Outcome == -1 && st.Progress < mid, "a war fought by the region's realm breaks the peace");
            var w2 = ScenarioWorld(312, 30, p => { p.WarEnabled = false; p.ScenarioPeaceYears = 5; });
            var st2 = Scenarios.Start(w2, Scenarios.Peace);
            Simulator.Run(w2, 4 * 6 + 1);
            Check(st2.Outcome == 1 && st2.Progress == 1 && st2.Score >= w2.Params.ScenarioGoalPoints, "without war the peace holds and is won (score " + st2.Score.ToString("F0") + ")");
        }
        // The great city: reaching the goal wins; abandonment loses.
        {
            var w = ScenarioWorld(313, 60);
            var st = Scenarios.Start(w, Scenarios.City);
            st.Goal = w.Settlements[st.Target - 1].Population; // constructed: the goal is reached
            Scenarios.Step(w);
            Check(st.Outcome == 1 && st.Progress == 1, "reaching the goal wins The great city");
            var st2 = Scenarios.Start(w, Scenarios.City);
            w.Settlements[st2.Target - 1].Abandoned = true;
            Scenarios.Step(w);
            Check(st2.Outcome == -1 && st2.Progress == 0, "abandonment loses it");
            w.Settlements[st2.Target - 1].Abandoned = false;
        }
        // One land: a polity that ends loses; a low bar is won.
        {
            var w = ScenarioWorld(314, 100, p => p.ScenarioUniteShare = 0.01);
            var st = Scenarios.Start(w, Scenarios.Unite);
            Check(st != null, "a realm to grow in this world");
            if (st != null)
            {
                Scenarios.Step(w);
                Check(st.Outcome == 0 && st.Holding && st.HoldYears == 10, "reaching the share doesn't win One land by itself");
                int since = st.HeldSince;
                w.Season = since + 39; Scenarios.Step(w);
                Check(st.Outcome == 0 && st.Progress < 1, "nor does holding it a season short of ten years");
                st.Goal = 2; w.Season = since + 40; Scenarios.Step(w);
                Check(st.Outcome == 0 && !st.Holding, "losing the share breaks the hold");
                st.Goal = 0.01; w.Season = since + 44; Scenarios.Step(w);
                Check(st.Outcome == 0 && st.HeldSince == since + 44, "and the ten years begin again");
                var rival = new Polity { Id = w.Polities.Count + 1 }; // constructed: a realm of more towns
                foreach (var s in w.Settlements) if (s.Alive && s.Population > 0) rival.Members.Add(s.Id);
                rival.Members.Add(rival.Members[0]);
                w.Polities.Add(rival);
                w.Season = since + 48; Scenarios.Step(w);
                Check(rival.Members.Count > st.Count && !st.Holding && Scenarios.Describe(w, st).Contains("another realm is larger"), "a larger realm breaks the hold too");
                w.Polities.Remove(rival);
                w.Season = since + 52; Scenarios.Step(w);
                w.Season = since + 92; Scenarios.Step(w);
                Check(st.Outcome == 1 && st.Progress == 1 && st.Status.Contains("held"), "ten years as the largest realm wins One land");
                // M18: the first of a few seeds where the realm holds part of the goal (ideas dying changed seed 314's).
                World w2 = null; ScenarioState st2 = null;
                for (ulong seed = 314; seed < 334; seed++)
                {
                    w2 = ScenarioWorld(seed, 100);
                    st2 = Scenarios.Start(w2, Scenarios.Unite);
                    if (st2 == null) continue;
                    Scenarios.Step(w2);
                    if (st2.Outcome == 0 && st2.Progress > 0 && st2.Progress < 1) break;
                }
                Check(st2.Outcome == 0 && st2.Progress > 0 && st2.Progress < 1, "One land in play with partial progress (" + st2.Progress.ToString("F2") + ")");
                w2.Polities[st2.Target - 1].Ended = true;
                Scenarios.Step(w2);
                Check(st2.Outcome == -1, "the realm ending loses One land");
            }
        }
        // A dynasty: losing every throne loses; time held raises progress.
        {
            var w = ScenarioWorld(315, 100);
            var st = Scenarios.Start(w, Scenarios.Dynasty);
            Check(st != null, "a ruling house in this world");
            if (st != null)
            {
                Scenarios.Step(w);
                Check(st.Outcome == 0 && st.Rulers.Count >= 1, "the house rules, with its ruler counted");
                foreach (var pol in w.Polities) if (pol.Dynasty == st.Target) pol.Dynasty = 999_999;
                Scenarios.Step(w);
                Check(st.Outcome == -1, "losing every throne loses A dynasty");
            }
        }
        // A dynasty that waits (M17): with no ruling house, it starts waiting; the first house to rule is chosen then,
        // and the span runs from that spring; no house in time loses.
        {
            var w = ScenarioWorld(315, 100);
            var houses = w.Polities.ToDictionary(q => q.Id, q => q.Dynasty);
            foreach (var q in w.Polities) q.Dynasty = 0; // constructed: no house rules
            Check(Scenarios.Available(w, Scenarios.Dynasty, out _), "A dynasty is available before any house rules (it waits)");
            var st = Scenarios.Start(w, Scenarios.Dynasty);
            Check(st != null && st.Waiting && st.Target == 0 && st.Progress == 0 && Scenarios.Describe(w, st).Contains("Waiting for a throne"),
                "it starts waiting: " + (st != null ? Scenarios.Describe(w, st).Split('\n')[1] : "none"));
            Scenarios.Step(w);
            Check(st != null && st.Waiting && st.Outcome == 0, "it keeps waiting while no house rules");
            foreach (var q in w.Polities) q.Dynasty = houses[q.Id];
            Simulator.Run(w, 4);
            Check(st != null && !st.Waiting && st.Target > 0 && st.SpanStart >= st.Since && st.EndSeason == st.SpanStart + 4 * st.Years && st.Outcome == 0
                && w.Polities.Any(q => q.Dynasty == st.Target && q.Ruler > 0),
                "the first house to rule is chosen and the span starts then (" + (st != null && st.Target > 0 ? Names.House(w, st.Target) + ", year " + World.YearOf(st.SpanStart) : "none") + ")");
            var w2 = ScenarioWorld(315, 100, p => p.ScenarioDynastyWaitYears = 1);
            foreach (var q in w2.Polities) q.Dynasty = 0;
            var st2 = Scenarios.Start(w2, Scenarios.Dynasty);
            for (int k = 0; k < 4 * 2; k++) { foreach (var q in w2.Polities) q.Dynasty = 0; Scenarios.Step(w2); w2.Season++; }
            Check(st2 != null && st2.Outcome == -1 && st2.Status == "no house took a throne in time", "no house in time loses A dynasty (" + (st2 != null ? st2.Status : "none") + ")");
        }
        // No dark age: a technique vanishing from the world loses.
        {
            var w = ScenarioWorld(316, 100);
            var st = Scenarios.Start(w, Scenarios.DarkAge);
            int k = Enumerable.Range(0, Techs.Count).FirstOrDefault(t => w.Settlements.Any(s => s.Alive && s.Techs != null && s.Techs[t]));
            bool any = w.Settlements.Any(s => s.Alive && s.Techs != null && s.Techs[k]);
            Check(any, "some technique is known");
            Scenarios.Step(w);
            Check(st.Outcome == 0, "no dark age while all is kept");
            int kr = Enumerable.Range(0, Techs.Count).FirstOrDefault(t => st.Region.Any(id => TechSystem.Knows(w.Settlements[id - 1], t)));
            foreach (int id in st.Region) { var s = w.Settlements[id - 1]; if (s.Techs != null) s.Techs[kr] = false; }
            Scenarios.Step(w);
            Check(st.Outcome == -1 && st.Status.Contains(Techs.All[kr].Name), "the region forgetting " + Techs.All[kr].Name + " loses No dark age, though it is known elsewhere (" + st.Status + ")");
            // M17: half the region's towns each losing a technique (here: abandoned) loses it too
            var w3 = ScenarioWorld(316, 100, p => p.ScenarioDarkLostTechs = 99);
            var st3 = Scenarios.Start(w3, Scenarios.DarkAge);
            int half = (int)Math.Ceiling(st3.Region.Count * w3.Params.ScenarioDarkTownShare);
            for (int i = 0; i < half; i++) w3.Settlements[st3.Region[i] - 1].Abandoned = true;
            Scenarios.Step(w3);
            Check(st3.Outcome == -1 && st3.Value >= w3.Params.ScenarioDarkTownShare, "half the region's towns lost loses No dark age (" + st3.Status + ", " + half + " of " + st3.Region.Count + ")");
            for (int i = 0; i < half; i++) w3.Settlements[st3.Region[i] - 1].Abandoned = false;
        }
        // Feed them all: a wave of famines loses.
        {
            var w = ScenarioWorld(317, 60);
            var st = Scenarios.Start(w, Scenarios.Feed);
            Scenarios.Step(w);
            Check(st.Outcome == 0, "Feed them all in play");
            foreach (var s in w.Settlements.Where(s => s.Alive))
                for (int i = 0; i < 2; i++) w.NewEvent(WorldEventType.Famine, s, 0.5);
            Scenarios.Step(w);
            Check(st.Outcome == -1 && st.Count >= 2 * st.Region.Count(id => w.Settlements[id - 1].Alive) && st.Count < 2 * w.Settlements.Count(s => s.Alive),
                "two famines in every town at once lose Feed them all, counting only the region's (" + st.Count + " of " + 2 * w.Settlements.Count(s => s.Alive) + ")");
        }
    }

    static void Test_ScenarioScore()
    {
        var w = ScenarioWorld(321, 30, p => p.WarEnabled = false);
        var st = Scenarios.Start(w, Scenarios.Peace);
        Simulator.Run(w, 4 * 10);
        double score = st.Score, thrift = st.Thrift;
        Check(thrift == 1 && st.Spent == 0, "nothing spent: full thrift");
        Near(st.Score, st.Progress * (w.Params.ScenarioGoalPoints + w.Params.ScenarioThriftPoints), 1e-9, "score = progress x (goal + thrift points) when nothing is spent");
        var byStory = new Intervention { Id = w.Player.Interventions.Count + 1, Plan = new InterventionPlan(), Season = w.Season, EndSeason = w.Season, Cost = 40, ByStoryteller = true, Ended = true };
        w.Player.Interventions.Add(byStory);
        Scenarios.Step(w);
        Check(st.Thrift == 1 && st.HelpedBy == 1, "the storyteller's spending doesn't count against thrift, but is noted");
        var mine = new Intervention { Id = w.Player.Interventions.Count + 1, Plan = new InterventionPlan(), Season = w.Season, EndSeason = w.Season, Cost = 40, Ended = true };
        w.Player.Interventions.Add(mine);
        double progress = st.Progress;
        Scenarios.Step(w);
        Check(st.Spent == 40 && st.Thrift < 1 && st.Score < progress * (w.Params.ScenarioGoalPoints + w.Params.ScenarioThriftPoints), "spending influence lowers thrift and the score (" + st.Thrift.ToString("F2") + ", " + st.Score.ToString("F1") + ")");
        Check(st.GoalScore + st.ThriftScore == st.Score, "the score is its parts");
        string text = Scenarios.Describe(w, st);
        Console.WriteLine("  " + text.Replace("\n", "\n  "));
        Check(text.Contains("thrift") && text.Contains("40 spent") && text.Contains("storyteller"), "Describe explains the score");
        Check(!ScenarioRawId.IsMatch(text), "Describe has no raw ids");
        Check(Scenarios.Describe(w, null).Contains("free run"), "no scenario: a free run");
        w.Player.Interventions.Remove(mine); w.Player.Interventions.Remove(byStory);
        // Names, not ids, for targeted scenarios.
        var w2 = ScenarioWorld(323, 100); // a house already rules here
        foreach (var d in Scenarios.All)
        {
            var s2 = Scenarios.Start(w2, d.Id);
            if (s2 == null) continue;
            string t2 = Scenarios.Describe(w2, s2);
            Check(!ScenarioRawId.IsMatch(t2), d.Name + ": no raw ids");
            if (d.Target == ScenarioTarget.Settlement) Check(t2.Contains(Names.Settlement(w2, s2.Target)), "The great city names its town");
            if (d.Target == ScenarioTarget.Faith) Check(t2.Contains(w2.IdeaById(s2.Target).Name.Substring(1)), "Keep the flame names its faith");
            if (d.Target == ScenarioTarget.Polity) Check(t2.Contains(Names.Polity(w2, s2.Target).Substring(1)), "One land names its realm");
            if (d.Target == ScenarioTarget.House) Check(t2.Contains(Names.House(w2, s2.Target).Substring(1)), "A dynasty names its house");
        }
    }

    static void Test_StorytellerOff()
    {
        // Off (toggled on and back off, with Plan and Describe read each spring) leaves the world exactly as a run without.
        var a = ScenarioWorld(331, 20);
        var b = ScenarioWorld(331, 20);
        b.Player.Storyteller = StorytellerMode.Chaos; b.Player.Storyteller = StorytellerMode.Off;
        for (int y = 0; y < 30; y++)
        {
            Check(Storyteller.Plan(b) == null, "off: no plan");
            Simulator.Run(a, 4); Simulator.Run(b, 4);
        }
        Check(a.StateHash() == b.StateHash() && b.Player.StorytellerInfluence == 0, "the storyteller off changes nothing");
        // Plan reads only: calling it every spring in Chaos mode changes nothing.
        b.Player.Storyteller = StorytellerMode.Chaos;
        ulong h = b.StateHash();
        for (int i = 0; i < 5; i++) Storyteller.Plan(b);
        Check(b.StateHash() == h, "Plan changes nothing");

        // With each mode on: the pool refills within bounds, and if no lever is possible (the skeleton) the world is
        // otherwise untouched; with levers, every intervention is the storyteller's and the pool never goes below zero.
        foreach (var mode in new[] { StorytellerMode.Calm, StorytellerMode.Drama, StorytellerMode.Chaos })
        {
            var x = ScenarioWorld(332, 20);
            var y = ScenarioWorld(332, 20);
            y.Player.Storyteller = mode;
            bool bounded = true;
            for (int yr = 0; yr < 30; yr++)
            {
                Simulator.Run(x, 4); Simulator.Run(y, 4);
                if (y.Player.StorytellerInfluence < -1e-9 || y.Player.StorytellerInfluence > y.Params.StorytellerMax + 1e-9) bounded = false;
            }
            Check(bounded, mode + ": the pool stays within 0..StorytellerMax");
            Check(y.Player.Influence == x.Player.Influence, mode + ": the player's own influence is untouched");
            if (y.Player.Interventions.Count == 0)
            {
                Check(Math.Abs(y.Player.StorytellerInfluence - Math.Min(y.Params.StorytellerMax, 30 * y.Params.StorytellerRate[(int)mode])) < 1e-9, mode + ": the pool refilled each spring");
                y.Player.StorytellerInfluence = x.Player.StorytellerInfluence;
                var keep = y.Player.Storyteller; y.Player.Storyteller = x.Player.Storyteller;
                bool same = x.StateHash() == y.StateHash(); y.Player.Storyteller = keep;
                Check(same, mode + ": no lever possible, so nothing but the pool changed");
            }
            else
            {
                Check(y.Player.Interventions.All(iv => iv.ByStoryteller), mode + ": every intervention is the storyteller's");
                var seasons = y.Player.Interventions.Select(iv => iv.Season).ToList();
                int gap = 4 * y.Params.StorytellerYears[(int)mode];
                Check(seasons.Zip(seasons.Skip(1), (s, t) => t - s).All(dd => dd >= gap), mode + ": at most one intervention every " + y.Params.StorytellerYears[(int)mode] + " years");
                Console.WriteLine("  " + mode + ": " + y.Player.Interventions.Count + " interventions in 30 years");
            }
        }
    }

    static void Test_StorytellerPlans()
    {
        var w = ScenarioWorld(341, 100);
        Check(World.SeasonOfYear(w.Season) == 0, "plans are made in spring");
        w.Player.Storyteller = StorytellerMode.Calm;
        w.Player.StorytellerInfluence = 50; // a few years saved up
        var big = w.Settlements.Where(s => s.Alive && s.Population > 0).OrderByDescending(s => s.Population).ThenBy(s => s.Id).First();

        // Calm: calm the world, then add one crisis at a time.
        foreach (var s in w.Settlements) { s.PendingOutbreaks.Clear(); s.PlagueEase = 0; s.FoodSatisfaction = 1; s.OpenFamine = null; s.SoilQuality = 1; s.Recent.RemoveAll(e => e.Type == WorldEventType.Plague); }
        Check(Storyteller.Plan(w) == null, "Calm: a calm world needs nothing");
        big.PendingOutbreaks.Add(new PendingOutbreak { Season = w.Season + 1, Severity = 0.5 });
        var plan = Storyteller.Plan(w, out string why);
        Check(plan != null && plan.Kind == LeverKind.EasePlague && plan.Settlement == big.Id, "Calm: a coming plague is eased (" + why + ")");
        big.PendingOutbreaks.Clear();
        big.FoodSatisfaction = 0.5;
        plan = Storyteller.Plan(w, out why);
        Check(plan != null && plan.Kind == LeverKind.Bounty && plan.Settlement == big.Id, "Calm: good years where hunger looms (" + why + ")");
        Check(why != null && why.Contains(Names.Settlement(w, big.Id)) && !ScenarioRawId.IsMatch(why), "the reason names the place");
        big.FoodSatisfaction = 1; big.SoilQuality = 0.3;
        plan = Storyteller.Plan(w);
        Check(plan != null && plan.Kind == LeverKind.EnrichSoil && plan.Settlement == big.Id, "Calm: tired soil is enriched");
        // Within the pool, and not when not due.
        var all = Storyteller.Candidates(w, 1000);
        Check(Storyteller.Candidates(w, 0).Count == 0, "nothing fits an empty pool");
        foreach (double pool in new double[] { 2, 5, 10, 30 })
            Check(Storyteller.Candidates(w, pool).All(c => PlayerSystem.Cost(w, c.plan) <= pool + 1e-9), "every plan fits a pool of " + pool);
        var mark = new Intervention { Id = w.Player.Interventions.Count + 1, Plan = new InterventionPlan(), Season = w.Season - 4, EndSeason = w.Season - 4, ByStoryteller = true, Ended = true };
        w.Player.Interventions.Add(mark);
        Check(!Storyteller.Due(w) && Storyteller.Plan(w) == null, "Calm: not due a year after its last intervention");
        mark.Season = w.Season - 4 * w.Params.StorytellerYears[(int)StorytellerMode.Calm];
        Check(Storyteller.Due(w) && Storyteller.Plan(w) != null, "Calm: due again after StorytellerYears");
        w.Player.Interventions.Remove(mark);

        // Drama: rivals get a whisper, the ambitious a vision, a proud realm a drought.
        w.Player.Storyteller = StorytellerMode.Drama;
        var active = w.Characters.Where(c => c.Status == CharacterStatus.Active).ToList();
        Check(active.Count >= 3, "notables to work with (" + active.Count + ")");
        if (active.Count >= 3)
        {
            foreach (var c in active) { foreach (var r in c.Relations) r.Opinion = Math.Max(r.Opinion, 0); c.Ambition = AmbitionKind.Power; }
            w.Params.StorytellerProudMembers = 99;
            Check(Storyteller.Candidates(w, 1000).Count == 0, "Drama: no tension, no plan");
            var (a, b, v) = (active[0], active[1], active[2]);
            a.Relations.RemoveAll(r => r.Other == b.Id);
            a.Relations.Add(new Relation { Other = b.Id, Opinion = -0.9 });
            a.Grudges.RemoveAll(g => g.Kind == GrudgeTarget.Character && g.Target == b.Id);
            v.Ambition = AmbitionKind.None; v.BaseAxes[DefaultDefs.Ambition] = 3; v.Standing = 1;
            w.Params.StorytellerProudMembers = 1; w.GlobalClimate = 0;
            var proud = w.Polities.Where(q => !q.Ended && w.Settlements[q.Capital - 1].Alive).OrderByDescending(q => q.Members.Count).FirstOrDefault(); // the proudest is the largest of the well ruled
            if (proud != null) { proud.Legitimacy = 0.99; w.Settlements[proud.Capital - 1].PlayerClimate = 0; }
            var cands = Storyteller.Candidates(w, 1000);
            Check(cands.Any(c => c.plan.Kind == LeverKind.Whisper && c.plan.Character == a.Id && c.plan.GrudgeKind == GrudgeTarget.Character && c.plan.GrudgeTarget == b.Id), "Drama: a whisper between rivals");
            Check(cands.Any(c => c.plan.Kind == LeverKind.Vision && c.plan.Character == v.Id && c.plan.Ambition == Storyteller.AmbitionFor(v.Role)), "Drama: a vision for the ambitious");
            if (proud != null) Check(cands.Any(c => c.plan.Kind == LeverKind.Drought && c.plan.Settlement == proud.Capital), "Drama: a drought on a proud realm");
            Check(cands.All(c => c.plan.Kind == LeverKind.Whisper || c.plan.Kind == LeverKind.Vision || c.plan.Kind == LeverKind.Drought), "Drama: only the intended kinds");
            w.GlobalClimate = -1;
            Check(!Storyteller.Candidates(w, 1000).Any(c => c.plan.Kind == LeverKind.Drought), "Drama: no drought when the climate is already poor");
            w.GlobalClimate = 0;
            // The rotation by a draw varies which comes first across springs.
            int season0 = w.Season;
            var firsts = new HashSet<LeverKind>();
            for (int i = 0; i < 20; i++) { w.Season = season0 + 4 * i; var c0 = Storyteller.Candidates(w, 1000); if (c0.Count > 0) firsts.Add(c0[0].plan.Kind); }
            w.Season = season0;
            Check(firsts.Count >= 2, "Drama: which tension it plays on first varies (" + string.Join(", ", firsts) + ")");
        }

        // Chaos: random levers at random valid targets, sometimes nothing; deterministic.
        w.Player.Storyteller = StorytellerMode.Chaos;
        int s0 = w.Season, idle = 0;
        var kinds = new HashSet<LeverKind>();
        bool valid = true, inRange = true, same = true;
        for (int i = 0; i < 60; i++)
        {
            w.Season = s0 + 4 * i;
            var cands = Storyteller.Candidates(w, 1000);
            var again = Storyteller.Candidates(w, 1000);
            if (cands.Count != again.Count || cands.Zip(again, (x, y) => x.plan.Kind == y.plan.Kind && x.plan.Settlement == y.plan.Settlement && x.plan.Character == y.plan.Character && x.plan.Strength == y.plan.Strength).Any(ok => !ok)) same = false;
            if (cands.Count == 0) idle++;
            Check(cands.Count <= w.Params.StorytellerTries, "Chaos: at most StorytellerTries plans");
            foreach (var (pl, _) in cands)
            {
                kinds.Add(pl.Kind);
                var d = PlayerSystem.Def(pl.Kind);
                if (pl.Strength < w.Params.StorytellerChaosMin - 1e-9 || pl.Strength > w.Params.StorytellerChaosMax + 1e-9) inRange = false;
                if (pl.Radius < 0 || pl.Radius > d.MaxRadius || (d.MaxYears == 0 ? pl.Years != 1 : pl.Years < 1 || pl.Years > d.MaxYears)) inRange = false;
                if (d.Target == LeverTarget.Character) { if (w.CharacterById(pl.Character).Status != CharacterStatus.Active) valid = false; if (pl.Kind == LeverKind.Whisper && pl.GrudgeTarget == pl.Character) valid = false; }
                else if (!w.Settlements[pl.Settlement - 1].Alive) valid = false;
                if (pl.Kind == LeverKind.ClosePass && !Links.Neighbours(w, w.Settlements[pl.Settlement - 1]).Any(n => n.s.Id == pl.Other)) valid = false;
                if (pl.Kind == LeverKind.OpenPass && (pl.Other == pl.Settlement || Links.Neighbours(w, w.Settlements[pl.Settlement - 1]).Any(n => n.s.Id == pl.Other))) valid = false;
            }
        }
        w.Season = s0;
        Check(valid, "Chaos: targets are living settlements, links, places two links away and active notables");
        Check(inRange, "Chaos: strength, span and reach within the lever's bounds");
        Check(same, "Chaos: deterministic");
        Check(kinds.Count >= 6, "Chaos: many kinds of lever (" + kinds.Count + ")");
        Check(idle > 5 && idle < 55, "Chaos: sometimes it does nothing (" + idle + " of 60 springs)");

        // Deterministic across identical worlds.
        var w1 = ScenarioWorld(342, 60); var w2 = ScenarioWorld(342, 60);
        w1.Player.Storyteller = w2.Player.Storyteller = StorytellerMode.Chaos;
        var p1 = Storyteller.Plan(w1); var p2 = Storyteller.Plan(w2);
        Check((p1 == null) == (p2 == null) && (p1 == null || (p1.Kind == p2.Kind && p1.Settlement == p2.Settlement && p1.Character == p2.Character && p1.Strength == p2.Strength)), "the same world gives the same plan");
    }
}
