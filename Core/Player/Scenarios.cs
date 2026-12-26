using System;
using System.Collections.Generic;
using System.Text;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

namespace CivSim.Core.Player
{
    /// <summary>What a scenario is aimed at: nothing in particular (the whole world), a faith (idea id), a polity, a
    /// settlement or a ruling house (its founder's character id).</summary>
    public enum ScenarioTarget { World, Faith, Polity, Settlement, House, Region }

    /// <summary>One scenario in the catalogue: its id (stable, for saves and the viewer), name, a one-line description,
    /// what it is aimed at and how the target is chosen, and how it is won or lost.</summary>
    public sealed class ScenarioDef
    {
        public string Id, Name, Description, TargetRule, WinRule;
        public ScenarioTarget Target;
    }

    /// <summary>One spring's reading of a scenario (the viewer draws these; nothing goes into the chronicle).</summary>
    public struct ScenarioRecord
    {
        public int Season;
        public double Value, Progress, Score;
    }

    /// <summary>
    /// Goals and scenarios (M13, DESIGN 6.24): optional objectives the player plays toward as an unseen force, with a
    /// score and an outcome, read each spring (PlayerSystem.Step, before the year's systems run, so it sees last year's
    /// world). World.Player.Scenario is null when none is being played (a free run).
    ///
    /// Every scenario has a progress meter, 0..1 (how well it stands if judged now), and
    ///   score = ScenarioGoalPoints x progress + ScenarioThriftPoints x progress x thrift   (0..100 with the defaults)
    /// where thrift is the share of the influence the player had during the scenario (influence at its start plus
    /// PlayerInfluenceRate a year) that was left unspent: winning with a light hand scores higher. The storyteller's own
    /// pool never counts against thrift; a scenario played while the storyteller was on is marked Assisted. A won
    /// scenario's progress is 1; a lost one keeps the progress it had when it was lost. Outcomes are final.
    ///
    /// Survival goals (Keep the flame, No dark age, Peace in our time, A dynasty, Feed them all) are won when their span
    /// ends with the goal kept, and their progress grows with time kept; reaching goals (One land, The great city) are
    /// won the spring the goal is reached, and lost when their span ends first. One land's goal, from rules 5, is reached
    /// once the share has been held for ScenarioUniteHoldYears.
    /// </summary>
    public static class Scenarios
    {
        public const string Flame = "flame", Unite = "unite", DarkAge = "darkage", City = "city", Peace = "peace", Dynasty = "dynasty", Feed = "feed";

        /// <summary>The catalogue, in display order.</summary>
        public static readonly ScenarioDef[] All =
        {
            new ScenarioDef { Id = Flame, Name = "Keep the flame", Target = ScenarioTarget.Faith,
                Description = "A small faith must survive, and be the faith of several towns, when its span ends.",
                TargetRule = "among living faiths that are the faith of most people in fewer than ScenarioFlameTowns towns, the one with the fewest believers that is still the faith of most people somewhere (else the most widely held of them); none if every faith already holds that many towns",
                WinRule = "won if, after ScenarioFlameYears, the faith is still held and is the majority faith of at least ScenarioFlameTowns settlements; lost at once if it dies out" },
            // Its WinRule tells the rule before rules 5 (World.UniteHeld). Leave the words: a save's snapshots only fit the
            // definitions they were made with, so a new word has every old save replayed from its first year.
            new ScenarioDef { Id = Unite, Name = "One land", Target = ScenarioTarget.Polity,
                Description = "One realm must come to rule most of the settled world.",
                TargetRule = "the polity with the most member settlements",
                WinRule = "won the spring the polity holds ScenarioUniteShare of the living settlements; lost if the polity ends or ScenarioUniteYears pass first" },
            new ScenarioDef { Id = DarkAge, Name = "No dark age", Target = ScenarioTarget.Region,
                Description = "A land of learning must not forget what it knows.",
                TargetRule = "a region (M17): the realm whose towns know the most techniques between them (at least ScenarioRegionMin towns), its towns when the scenario starts; with no such realm, the most learned town and the towns within ScenarioRegionLinks links of it",
                WinRule = "won after ScenarioDarkYears; lost the moment the region's towns between them have forgotten ScenarioDarkLostTechs techniques they knew, or ScenarioDarkTownShare of its towns have each lost a technique they knew (an abandoned town counts as having lost)" },
            new ScenarioDef { Id = City, Name = "The great city", Target = ScenarioTarget.Settlement,
                Description = "The greatest town must grow into a city.",
                TargetRule = "the most populous living settlement; the goal is ScenarioCityGrowth times its people (at least ScenarioCityMin)",
                WinRule = "won the spring it reaches the goal; lost if it is abandoned or ScenarioCityYears pass first" },
            new ScenarioDef { Id = Peace, Name = "Peace in our time", Target = ScenarioTarget.Region,
                Description = "A land must be kept out of war for a lifetime.",
                TargetRule = "a region (M17): the realm with the most towns (at least ScenarioRegionMin), its towns when the scenario starts; with no such realm, the largest town and the towns within ScenarioRegionLinks links of it",
                WinRule = "won after ScenarioPeaceYears with at most ScenarioPeaceWars new wars fought by a realm holding one of the region's towns; lost the moment one more begins" },
            new ScenarioDef { Id = Dynasty, Name = "A dynasty", Target = ScenarioTarget.House,
                Description = "A ruling house must keep a throne for generations.",
                TargetRule = "the house ruling the chiefdom or kingdom with the most members; if none rules yet (M17), the scenario waits up to ScenarioDynastyWaitYears for the first house to take a throne",
                WinRule = "won if the house still rules somewhere after ScenarioDynastyGenerations generations of ScenarioGenerationYears from the day it is chosen; lost the moment it rules nowhere, or if no house takes a throne while it waits" },
            new ScenarioDef { Id = Feed, Name = "Feed them all", Target = ScenarioTarget.Region,
                Description = "Famine must become rare in a hungry land.",
                TargetRule = "a region (M17): the realm with the most famines per town over the past ScenarioFeedLookYears (at least ScenarioRegionMin towns), its towns when the scenario starts; with no such realm, the hungriest town and the towns within ScenarioRegionLinks links of it",
                WinRule = "won after ScenarioFeedYears with at most ScenarioFeedRate famines per settlement-century in the region's towns; lost early once the famines already exceed what that rate allows over the whole span" },
        };

        public static ScenarioDef Def(string id)
        {
            foreach (var d in All) if (d.Id == id) return d;
            return null;
        }

        /// <summary>The span of a scenario in years (from the parameters).</summary>
        public static int Years(SimParams p, string id)
        {
            switch (id)
            {
                case Flame: return p.ScenarioFlameYears;
                case Unite: return p.ScenarioUniteYears;
                case DarkAge: return p.ScenarioDarkYears;
                case City: return p.ScenarioCityYears;
                case Peace: return p.ScenarioPeaceYears;
                case Dynasty: return p.ScenarioDynastyGenerations * p.ScenarioGenerationYears;
                case Feed: return p.ScenarioFeedYears;
                default: return 0;
            }
        }

        // ---------- targets ----------

        /// <summary>The target the scenario would choose now (deterministic: no RNG), 0 for world-wide scenarios, or -1
        /// if it can't be played in this world now (no faith, polity, ruled realm...).</summary>
        public static int Choose(World w, string id)
        {
            switch (id)
            {
                case Flame:
                {
                    // M14: only a faith that does not yet hold the goal's towns is "small" (the playtester found the
                    // dominant faith chosen, and the scenario won without effort, in most worlds)
                    int goal = w.Params.ScenarioFlameTowns;
                    int best = -1; long low = long.MaxValue; bool bestTown = false; long high = -1; int widest = -1;
                    foreach (var idea in w.Ideas)
                    {
                        if (!FaithAlive(idea)) continue;
                        int towns = Towns(w, idea.Id);
                        if (towns >= goal) continue;
                        if (idea.Holders > high) { high = idea.Holders; widest = idea.Id; }
                        if (towns == 0) continue;
                        if (idea.Holders < low) { low = idea.Holders; best = idea.Id; bestTown = true; }
                    }
                    return bestTown ? best : widest;
                }
                case Unite:
                {
                    int best = -1, most = 0;
                    foreach (var pol in w.Polities)
                        if (!pol.Ended && LivingMembers(w, pol) > most) { most = LivingMembers(w, pol); best = pol.Id; }
                    return best;
                }
                case City:
                {
                    int best = -1; long most = 0;
                    foreach (var s in w.Settlements)
                        if (s.Alive && s.Population > most) { most = s.Population; best = s.Id; }
                    return best;
                }
                case Dynasty:
                {
                    int best = -1, most = 0;
                    foreach (var pol in w.Polities)
                        if (Ruled(pol) && LivingMembers(w, pol) > most) { most = LivingMembers(w, pol); best = pol.Dynasty; }
                    return best;
                }
                case DarkAge: case Peace: case Feed: return ChooseRegion(w, id);
                default: return -1;
            }
        }

        /// <summary>Whether a target is a fit one for the scenario now, and if not why.</summary>
        public static bool Valid(World w, string id, int target, out string why)
        {
            why = null;
            var d = Def(id);
            if (d == null) { why = "no such scenario"; return false; }
            switch (d.Target)
            {
                case ScenarioTarget.World:
                    if (target != 0) { why = "this scenario is about the whole world"; return false; }
                    return true;
                case ScenarioTarget.Faith:
                    if (target <= 0 || target > w.Ideas.Count || !w.IdeaById(target).IsBelief) { why = "no such faith"; return false; }
                    if (!FaithAlive(w.IdeaById(target))) { why = "that faith is no longer held"; return false; }
                    return true;
                case ScenarioTarget.Polity:
                    if (target <= 0 || target > w.Polities.Count || w.Polities[target - 1].Ended) { why = "no such realm"; return false; }
                    return true;
                case ScenarioTarget.Settlement:
                    if (target <= 0 || target > w.Settlements.Count || !w.Settlements[target - 1].Alive || w.Settlements[target - 1].Population <= 0) { why = "no such settlement"; return false; }
                    return true;
                case ScenarioTarget.House:
                    if (target <= 0 || Thrones(w, target) == 0) { why = "that house rules nowhere"; return false; }
                    return true;
                case ScenarioTarget.Region:
                    if (target <= 0 || target > w.Settlements.Count || !w.Settlements[target - 1].Alive || w.Settlements[target - 1].Population <= 0) { why = "no such settlement to centre the region on"; return false; }
                    return true;
            }
            return false;
        }

        /// <summary>Whether the scenario can be played now (a target exists), and if not why.</summary>
        public static bool Available(World w, string id, out string why)
        {
            if (Def(id) == null) { why = "no such scenario"; return false; }
            int t = Choose(w, id);
            if (t < 0 && id == Dynasty && w.Params.ScenarioDynastyWaitYears > 0) { why = null; return true; } // M17: it waits for a throne
            if (t < 0) { why = NoTarget(id); return false; }
            return Valid(w, id, t, out why);
        }

        private static string NoTarget(string id)
        {
            switch (id)
            {
                case Flame: return "no small faith to keep: every faith is held, or already holds enough towns";
                case Unite: return "no realm stands yet";
                case City: return "no settlement stands";
                case Dynasty: return "no house rules a realm yet, and the scenario may not wait (ScenarioDynastyWaitYears 0)";
                default: return "not possible now";
            }
        }

        // ---------- playing ----------

        /// <summary>Starts a scenario now (World.Player.Scenario), aimed at target (0 = let the scenario choose; world-wide
        /// scenarios always take 0). Returns the state, or null (and changes nothing) if the scenario is unknown or has
        /// no fit target. Replaces any scenario being played.</summary>
        public static ScenarioState Start(World w, string id, int target = 0)
        {
            var d = Def(id);
            if (d == null) return null;
            if (target == 0 && d.Target != ScenarioTarget.World) target = Choose(w, id);
            bool waiting = id == Dynasty && target <= 0 && w.Params.ScenarioDynastyWaitYears > 0; // M17: no house rules yet
            if (waiting) target = 0;
            else if (!Valid(w, id, target, out _)) return null;
            var p = w.Params;
            var st = new ScenarioState
            {
                Id = id, Target = target, Since = w.Season, Years = Years(p, id), Cursor = w.Chronicle.Count,
                InfluenceStart = w.Player.Influence, Assisted = w.Player.Storyteller != StorytellerMode.Off,
            };
            st.SpanStart = st.Since;
            st.EndSeason = st.Since + 4 * st.Years;
            if (waiting) { st.Waiting = true; st.EndSeason = st.Since + 4 * p.ScenarioDynastyWaitYears; }
            if (d.Target == ScenarioTarget.Region) BuildRegion(w, st, target);
            switch (id)
            {
                case Flame: st.Goal = p.ScenarioFlameTowns; break;
                case Unite: st.Goal = p.ScenarioUniteShare; if (w.UniteHeld) st.HoldYears = p.ScenarioUniteHoldYears; break;
                case DarkAge: st.Goal = p.ScenarioDarkLostTechs; break;
                case City:
                    st.StartValue = w.Settlements[target - 1].Population;
                    st.Goal = Math.Max(p.ScenarioCityMin, Math.Ceiling(p.ScenarioCityGrowth * st.StartValue / 1000.0) * 1000);
                    if (st.Goal <= st.StartValue) st.Goal = st.StartValue + 1000;
                    break;
                case Peace: st.Goal = p.ScenarioPeaceWars; st.Cursor = w.Wars.Count; break;
                case Dynasty: st.Goal = st.Years; break;
                case Feed: st.Goal = p.ScenarioFeedRate; break;
            }
            w.Player.Scenario = st;
            w.Player.Log.Add(new PlayerAction { Season = w.Season, Kind = PlayerActionKind.StartScenario, ScenarioId = id, Target = target });
            Evaluate(w, st, false);
            return st;
        }

        /// <summary>Stops the scenario being played (a free run again).</summary>
        public static void Stop(World w)
        {
            if (w.Player.Scenario == null) return;
            w.Player.Scenario = null;
            w.Player.Log.Add(new PlayerAction { Season = w.Season, Kind = PlayerActionKind.StopScenario });
        }

        /// <summary>Each spring (PlayerSystem.Step): read and score the scenario being played, if any, and decide its
        /// outcome. Nothing changes once it is won or lost.</summary>
        public static void Step(World w)
        {
            var st = w.Player.Scenario;
            if (st == null || st.Outcome != 0) return;
            if (w.Player.Storyteller != StorytellerMode.Off) st.Assisted = true;
            Evaluate(w, st, true);
        }

        /// <summary>One land: whether no other realm has more living towns (a tie will do).</summary>
        private static bool Largest(World w, Polity pol, int members)
        {
            foreach (var other in w.Polities) if (other != pol && !other.Ended && LivingMembers(w, other) > members) return false;
            return true;
        }

        /// <summary>One land from rules 5: for how many years the realm has held its share without a break (0 while it doesn't).</summary>
        public static double YearsHeld(World w, ScenarioState st)
        {
            return st.Holding ? Math.Max(0, (st.Outcome != 0 ? st.OutcomeSeason : w.Season) - st.HeldSince) / 4.0 : 0;
        }

        /// <summary>Reads the world into the state: value, progress, score and (when judging) the outcome.</summary>
        private static void Evaluate(World w, ScenarioState st, bool judge)
        {
            var p = w.Params;
            double t = st.Years <= 0 || st.Waiting ? 0 : Clamp01((w.Season - st.SpanStart) / (4.0 * st.Years));
            bool timeUp = w.Season >= st.EndSeason;
            int outcome = 0; string why = null;
            double progress = 0;

            switch (st.Id)
            {
                case Flame:
                {
                    var idea = w.IdeaById(st.Target);
                    int towns = Towns(w, st.Target);
                    st.Value = towns; st.Count = (int)Math.Min(int.MaxValue, Math.Max(0, idea.Holders));
                    if (!FaithAlive(idea)) { progress = 0; outcome = -1; why = "the faith died out"; break; }
                    double held = Math.Min(1, towns / Math.Max(1.0, st.Goal));
                    progress = 0.5 * t + 0.5 * held;
                    if (timeUp) { if (towns >= st.Goal) { outcome = 1; why = "the faith endured"; } else { outcome = -1; why = "the faith endured, but in too few towns"; } }
                    break;
                }
                case Unite:
                {
                    var pol = w.Polities[st.Target - 1];
                    int alive = LivingSettlements(w);
                    double share = pol.Ended || alive == 0 ? 0 : (double)LivingMembers(w, pol) / alive;
                    st.Value = share; st.Count = pol.Ended ? 0 : LivingMembers(w, pol);
                    st.Peak = Math.Max(st.Peak, share);
                    progress = Math.Min(1, share / Math.Max(1e-9, st.Goal));
                    if (st.HoldYears > 0)
                    {
                        bool holds = !pol.Ended && share >= st.Goal && Largest(w, pol, st.Count);
                        if (holds && !st.Holding) st.HeldSince = w.Season;
                        st.Holding = holds;
                        progress = 0.75 * progress + 0.25 * Clamp01(YearsHeld(w, st) / st.HoldYears);
                    }
                    if (pol.Ended) { outcome = -1; why = "the realm fell"; progress = 0; }
                    else if (st.HoldYears > 0 && YearsHeld(w, st) >= st.HoldYears) { outcome = 1; why = "the land was united, and held"; }
                    else if (st.HoldYears > 0) { if (timeUp) { outcome = -1; why = "time ran out"; } }
                    else if (share >= st.Goal) { outcome = 1; why = "the land was united"; }
                    else if (timeUp) { outcome = -1; why = "time ran out"; }
                    break;
                }
                case DarkAge:
                {
                    // M17: the region's towns, each against what it has known since the start; the region against what
                    // its towns have known between them
                    int nT = Techs.Count, lostTowns = 0, known = 0;
                    if (st.RegionKnew == null || st.RegionKnew.Length < nT) st.RegionKnew = Grow(st.RegionKnew, nT);
                    var now = new bool[nT];
                    for (int i = 0; i < st.Region.Count; i++)
                    {
                        var town = w.Settlements[st.Region[i] - 1];
                        if (st.TownKnew[i].Length < nT) st.TownKnew[i] = Grow(st.TownKnew[i], nT);
                        var knew = st.TownKnew[i];
                        bool alive = town.Alive && town.Population > 0, lost = !alive;
                        for (int k = 0; k < nT; k++)
                        {
                            bool has = alive && TechSystem.Knows(town, k);
                            if (has) { knew[k] = true; now[k] = true; st.RegionKnew[k] = true; }
                            else if (knew[k]) lost = true;
                        }
                        if (lost) lostTowns++;
                    }
                    int forgotten = 0, firstLost = -1;
                    for (int k = 0; k < nT; k++)
                    {
                        if (now[k]) known++;
                        else if (st.RegionKnew[k]) { forgotten++; if (firstLost < 0) firstLost = k; }
                    }
                    double townShare = st.Region.Count == 0 ? 0 : (double)lostTowns / st.Region.Count;
                    st.Value = townShare; st.Count = known; st.Lost = forgotten; st.Peak = Math.Max(st.Peak, known);
                    double harm = Math.Max(forgotten / Math.Max(1.0, st.Goal), townShare / Math.Max(1e-9, p.ScenarioDarkTownShare));
                    progress = t * (0.5 + 0.5 * Clamp01(1 - harm));
                    if (forgotten >= st.Goal) { outcome = -1; why = (forgotten == 1 ? Techs.All[firstLost].Name + " was" : forgotten + " techniques were") + " forgotten in the land"; }
                    else if (townShare >= p.ScenarioDarkTownShare) { outcome = -1; why = "the land's towns fell into a dark age"; }
                    else if (timeUp) { outcome = 1; why = "knowledge was kept"; }
                    break;
                }
                case City:
                {
                    var s = w.Settlements[st.Target - 1];
                    long pop = s.Alive ? s.Population : 0;
                    st.Value = pop; st.Peak = Math.Max(st.Peak, pop);
                    progress = Clamp01((pop - st.StartValue) / Math.Max(1.0, st.Goal - st.StartValue));
                    if (!s.Alive || pop <= 0) { outcome = -1; why = "the town was abandoned"; progress = 0; }
                    else if (pop >= st.Goal) { outcome = 1; why = "it became a great city"; }
                    else if (timeUp) { outcome = -1; why = "time ran out"; }
                    break;
                }
                case Peace:
                {
                    // M17: wars fought by a realm that holds one of the region's towns when the war is first seen
                    for (; st.Cursor < w.Wars.Count; st.Cursor++)
                    {
                        var war = w.Wars[st.Cursor];
                        if (war.StartSeason >= st.Since && (HoldsRegion(w, st, war.Attacker) || HoldsRegion(w, st, war.Defender))) st.Count++;
                    }
                    int wars = st.Count;
                    st.Value = wars;
                    progress = t * (1 - Math.Min(1, wars / (st.Goal + 1)));
                    if (wars > st.Goal) { outcome = -1; why = wars == 1 ? "a war broke the peace" : "too many wars broke the peace"; }
                    else if (timeUp) { outcome = 1; why = "the peace held"; }
                    break;
                }
                case Dynasty:
                {
                    if (st.Waiting)
                    {
                        // M17: waiting for a house to take a throne; the span starts the spring one does
                        int house = Choose(w, Dynasty);
                        if (house > 0)
                        {
                            st.Waiting = false; st.Target = house; st.SpanStart = w.Season; st.EndSeason = w.Season + 4 * st.Years;
                            timeUp = false;
                        }
                        else
                        {
                            st.Value = 0; st.Count = 0; progress = 0;
                            if (timeUp) { outcome = -1; why = "no house took a throne in time"; }
                            else why = "waiting for a house to take a throne";
                            break;
                        }
                    }
                    int thrones = Thrones(w, st.Target);
                    foreach (var pol in w.Polities)
                        if (Ruled(pol) && pol.Dynasty == st.Target && !st.Rulers.Contains(pol.Ruler)) st.Rulers.Add(pol.Ruler);
                    st.Value = (w.Season - st.SpanStart) / 4.0; st.Count = thrones;
                    progress = t;
                    if (thrones == 0) { outcome = -1; why = "the house lost its last throne"; }
                    else if (timeUp) { outcome = 1; why = "the house endured"; }
                    break;
                }
                case Feed:
                {
                    for (; st.Cursor < w.Chronicle.Count; st.Cursor++)
                    {
                        var e = w.Chronicle[st.Cursor];
                        if (e.Type == WorldEventType.Famine && e.Season >= st.Since && st.Region.Contains(e.Settlement)) st.Count++; // M17: the region's
                    }
                    int alive = 0;
                    foreach (int id in st.Region) { var town = w.Settlements[id - 1]; if (town.Alive && town.Population > 0) alive++; }
                    if (judge && World.SeasonOfYear(w.Season) == 0 && w.Season > st.Since) st.SettlementYears += alive;
                    double remaining = Math.Max(0, (st.EndSeason - w.Season) / 4.0);
                    double allowed = st.Goal * (st.SettlementYears + alive * remaining) / 100.0;
                    st.Value = st.Count * 100.0 / Math.Max(alive, st.SettlementYears);
                    progress = t * (1 - 0.5 * Math.Min(1, st.Count / Math.Max(1e-9, allowed)));
                    if (st.Count > allowed) { outcome = -1; why = "famine stalked the land"; }
                    else if (timeUp) { outcome = 1; why = "the people were fed"; }
                    break;
                }
            }

            if (outcome == 1) progress = 1;
            st.Progress = Clamp01(progress);
            double years = Math.Max(0, (w.Season - st.Since) / 4.0);
            st.Spent = 0; st.HelpedBy = 0;
            foreach (var iv in w.Player.Interventions)
            {
                if (iv.Season < st.Since) continue;
                if (iv.ByStoryteller) st.HelpedBy++; else st.Spent += iv.Cost;
            }
            double had = st.InfluenceStart + p.PlayerInfluenceRate * years;
            st.Thrift = had <= 0 ? 1 : Clamp01(1 - st.Spent / had);
            st.GoalScore = p.ScenarioGoalPoints * st.Progress;
            st.ThriftScore = p.ScenarioThriftPoints * st.Progress * st.Thrift;
            st.Score = st.GoalScore + st.ThriftScore;
            st.Status = why;
            if (judge && outcome != 0) { st.Outcome = outcome; st.OutcomeSeason = w.Season; }
            st.History.Add(new ScenarioRecord { Season = w.Season, Value = st.Value, Progress = st.Progress, Score = st.Score });
        }

        // ---------- telling ----------

        /// <summary>Plain text for the player: the goal (with names), how far along it is, the score and how it is made
        /// up, and the outcome.</summary>
        public static string Describe(World w, ScenarioState st)
        {
            if (st == null) return "No scenario: a free run.";
            var d = Def(st.Id); var p = w.Params;
            var sb = new StringBuilder();
            sb.Append(d.Name).Append(": ").Append(Goal(w, st)).Append('\n');
            int end = World.YearOf(st.EndSeason), elapsed = st.Waiting ? 0 : Math.Max(0, (Math.Min(w.Season, st.Outcome != 0 ? st.OutcomeSeason : w.Season) - st.SpanStart) / 4);
            if (st.Waiting) sb.Append("Waiting for a throne until year ").Append(end).Append(".\n");
            else sb.Append("Year ").Append(elapsed).Append(" of ").Append(st.Years).Append(" (from year ").Append(World.YearOf(st.SpanStart)).Append(" to year ").Append(end).Append(").\n");
            sb.Append("Now: ").Append(Now(w, st)).Append('\n');
            sb.Append("Progress ").Append(Pct(st.Progress)).Append(".\n");
            sb.Append("Score ").Append(st.Score.ToString("F0")).Append(": goal ").Append(st.GoalScore.ToString("F0"))
              .Append(" (").Append(p.ScenarioGoalPoints.ToString("F0")).Append(" x ").Append(Pct(st.Progress)).Append(" progress), thrift ")
              .Append(st.ThriftScore.ToString("F0")).Append(" (").Append(p.ScenarioThriftPoints.ToString("F0")).Append(" x progress x ")
              .Append(Pct(st.Thrift)).Append(" of your influence unspent: ").Append(st.Spent.ToString("F0")).Append(" spent).\n");
            if (st.Outcome == 1) sb.Append("Won in year ").Append(World.YearOf(st.OutcomeSeason)).Append(": ").Append(st.Status).Append('.');
            else if (st.Outcome == -1) sb.Append("Lost in year ").Append(World.YearOf(st.OutcomeSeason)).Append(": ").Append(st.Status).Append('.');
            else sb.Append("In play.");
            if (st.Assisted || st.HelpedBy > 0)
                sb.Append("\nThe storyteller was at work during this scenario").Append(st.HelpedBy > 0 ? " (" + st.HelpedBy + (st.HelpedBy == 1 ? " intervention)" : " interventions)") : "").Append('.');
            return sb.ToString();
        }

        private static string Goal(World w, ScenarioState st)
        {
            var p = w.Params;
            switch (st.Id)
            {
                case Flame: return Cap(w.IdeaById(st.Target).Name) + " must still be held in year " + World.YearOf(st.EndSeason) + ", the faith of most people in at least " + st.Goal.ToString("F0") + " towns.";
                case Unite: return Cap(Names.Polity(w, st.Target)) + " must rule " + Pct(st.Goal) + " of the settlements" + (st.HoldYears > 0 ? ", as the largest realm, for " + st.HoldYears + " years in a row," : "") + " by year " + World.YearOf(st.EndSeason) + ".";
                case DarkAge: return "Until year " + World.YearOf(st.EndSeason) + ", " + RegionName(w, st) + " may not forget " + (st.Goal <= 1 ? "any technique it knows" : st.Goal.ToString("F0") + " techniques it knows") + ", and fewer than " + Pct(p.ScenarioDarkTownShare) + " of its towns may lose one.";
                case City: return Names.Settlement(w, st.Target) + " must grow to " + st.Goal.ToString("N0") + " people by year " + World.YearOf(st.EndSeason) + ".";
                case Peace: return "Until year " + World.YearOf(st.EndSeason) + ", " + (st.Goal == 0 ? "no war may begin" : "at most " + st.Goal.ToString("F0") + (st.Goal == 1 ? " war" : " wars") + " may begin") + " for " + RegionName(w, st) + ".";
                case Dynasty:
                    if (st.Waiting) return "A house must take a throne by year " + World.YearOf(st.EndSeason) + ", then keep one for " + p.ScenarioDynastyGenerations + " generations.";
                    return Cap(Names.House(w, st.Target)) + " must still rule in year " + World.YearOf(st.EndSeason) + ", " + p.ScenarioDynastyGenerations + " generations on.";
                case Feed: return "Until year " + World.YearOf(st.EndSeason) + ", famines in " + RegionName(w, st) + " must stay at or below " + st.Goal.ToString("F1") + " per town a century.";
            }
            return "";
        }

        private static string Now(World w, ScenarioState st)
        {
            switch (st.Id)
            {
                case Flame:
                {
                    var towns = new List<string>();
                    foreach (var s in w.Settlements) if (s.Alive && s.Population > 0 && s.MajorityBelief == st.Target) towns.Add(Names.Settlement(w, s.Id));
                    if (st.Outcome == -1 && st.Value == 0 && !FaithAlive(w.IdeaById(st.Target))) return "no one holds it any more.";
                    return "held by " + st.Count.ToString("N0") + " people; the faith of " + Plural((int)st.Value, "town") + (towns.Count > 0 ? " (" + List(towns, 6) + ")" : "") + ".";
                }
                case Unite: return "it rules " + Plural(st.Count, "settlement") + ", " + Pct(st.Value) + " of those standing (at most " + Pct(st.Peak) + ")"
                    + (st.Holding ? "; held since year " + World.YearOf(st.HeldSince) : st.HoldYears > 0 && st.Count > 0 && st.Value >= st.Goal ? "; but another realm is larger" : "") + ".";
                case DarkAge:
                    return Plural(st.Count, "technique") + " known in the land (at most " + st.Peak.ToString("F0") + "); " + Plural((int)st.Lost, "technique") + " forgotten; "
                        + Pct(st.Value) + " of its towns have lost one.";
                case City: return st.Value.ToString("N0") + " people (from " + st.StartValue.ToString("N0") + "; at most " + st.Peak.ToString("N0") + ").";
                case Peace: return st.Count == 0 ? "no war has begun." : Plural(st.Count, "war") + " begun.";
                case Dynasty:
                {
                    if (st.Waiting) return "no house rules yet.";
                    var thrones = new List<string>();
                    foreach (var pol in w.Polities) if (Ruled(pol) && pol.Dynasty == st.Target) thrones.Add(Names.Polity(w, pol.Id));
                    return (thrones.Count == 0 ? "it rules nowhere" : "it rules " + List(thrones, 4)) + "; " + Plural(st.Rulers.Count, "ruler") + " of the house so far.";
                }
                case Feed: return Plural(st.Count, "famine") + " so far in the land, " + st.Value.ToString("F2") + " per town a century.";
            }
            return "";
        }

        // ---------- helpers ----------

        private static bool FaithAlive(Idea idea) { return idea.IsBelief && !idea.Extinct && idea.Holders > 0; }

        private static int Towns(World w, int faith)
        {
            int n = 0;
            foreach (var s in w.Settlements) if (s.Alive && s.Population > 0 && s.MajorityBelief == faith) n++;
            return n;
        }

        private static int LivingSettlements(World w)
        {
            int n = 0;
            foreach (var s in w.Settlements) if (s.Alive && s.Population > 0) n++;
            return n;
        }

        private static int LivingMembers(World w, Polity pol)
        {
            int n = 0;
            foreach (int id in pol.Members) { var s = w.Settlements[id - 1]; if (s.Alive && s.Population > 0) n++; }
            return n;
        }

        private static bool Ruled(Polity pol) { return !pol.Ended && pol.Government == Government.Chiefdom && pol.Ruler > 0 && pol.Dynasty > 0; }

        private static int Thrones(World w, int house)
        {
            int n = 0;
            foreach (var pol in w.Polities) if (Ruled(pol) && pol.Dynasty == house) n++;
            return n;
        }

        // ---------- regions (M17) ----------

        /// <summary>The settlement a regional scenario centres on (see each one's TargetRule), or -1 if none stands.</summary>
        private static int ChooseRegion(World w, string id)
        {
            var p = w.Params;
            Polity bestPol = null; double bestScore = double.NegativeInfinity;
            Dictionary<int, int> famines = null;
            if (id == Feed)
            {
                famines = new Dictionary<int, int>();
                int since = w.Season - 4 * p.ScenarioFeedLookYears;
                for (int i = w.Chronicle.Count - 1; i >= 0 && w.Chronicle[i].Season >= since; i--)
                {
                    var e = w.Chronicle[i];
                    if (e.Type == WorldEventType.Famine && e.Settlement > 0) famines[e.Settlement] = (famines.TryGetValue(e.Settlement, out int f) ? f : 0) + 1;
                }
            }
            foreach (var pol in w.Polities)
            {
                if (pol.Ended) continue;
                int members = LivingMembers(w, pol);
                if (members < p.ScenarioRegionMin) continue;
                double score;
                if (id == DarkAge) score = UnionKnown(w, pol.Members);
                else if (id == Feed) { int f = 0; foreach (int m in pol.Members) f += famines.TryGetValue(m, out int c) ? c : 0; score = (double)f / members; }
                else score = members;
                if (score > bestScore) { bestScore = score; bestPol = pol; }
            }
            if (bestPol != null)
            {
                var cap = bestPol.Capital > 0 && bestPol.Capital <= w.Settlements.Count ? w.Settlements[bestPol.Capital - 1] : null;
                if (cap != null && cap.Alive && cap.Population > 0) return cap.Id;
                foreach (int m in bestPol.Members) { var t = w.Settlements[m - 1]; if (t.Alive && t.Population > 0) return t.Id; }
            }
            int best = -1; double most = double.NegativeInfinity;
            foreach (var town in w.Settlements)
            {
                if (!town.Alive || town.Population <= 0) continue;
                double score = id == DarkAge ? TechSystem.KnownCount(town) * 1e9 + town.Population
                    : id == Feed ? (famines.TryGetValue(town.Id, out int c) ? c : 0) * 1e9 + town.Population : town.Population;
                if (score > most) { most = score; best = town.Id; }
            }
            return best;
        }

        /// <summary>Fixes the region's towns: the centre's realm's living members if it has one of at least
        /// ScenarioRegionMin towns, else the centre and the towns within ScenarioRegionLinks links; and what each knows.</summary>
        private static void BuildRegion(World w, ScenarioState st, int centre)
        {
            var p = w.Params;
            var c = w.Settlements[centre - 1];
            st.Region.Clear(); st.TownKnew.Clear();
            var pol = c.PolityId > 0 && c.PolityId <= w.Polities.Count ? w.Polities[c.PolityId - 1] : null;
            if (pol != null && !pol.Ended && LivingMembers(w, pol) >= p.ScenarioRegionMin)
            {
                st.RegionPolity = pol.Id;
                foreach (int m in pol.Members) { var t = w.Settlements[m - 1]; if (t.Alive && t.Population > 0) st.Region.Add(m); }
            }
            else
            {
                var seen = new HashSet<int> { c.Id };
                var frontier = new List<Settlement> { c };
                st.Region.Add(c.Id);
                for (int hop = 0; hop < p.ScenarioRegionLinks; hop++)
                {
                    var next = new List<Settlement>();
                    foreach (var t in frontier)
                        foreach (var (o, _) in Links.Neighbours(w, t))
                            if (seen.Add(o.Id)) { next.Add(o); st.Region.Add(o.Id); }
                    frontier = next;
                }
            }
            st.Region.Sort();
            int nT = Techs.Count;
            st.RegionKnew = new bool[nT];
            foreach (int id in st.Region)
            {
                var knew = new bool[nT];
                var t = w.Settlements[id - 1];
                for (int k = 0; k < nT; k++) if (TechSystem.Knows(t, k)) { knew[k] = true; st.RegionKnew[k] = true; }
                st.TownKnew.Add(knew);
            }
        }

        private static int UnionKnown(World w, List<int> towns)
        {
            int n = 0;
            for (int k = 0; k < Techs.Count; k++)
                foreach (int id in towns) { var t = w.Settlements[id - 1]; if (t.Alive && t.Population > 0 && TechSystem.Knows(t, k)) { n++; break; } }
            return n;
        }

        /// <summary>Whether a polity holds one of the region's towns now.</summary>
        private static bool HoldsRegion(World w, ScenarioState st, int polity)
        {
            if (polity <= 0) return false;
            foreach (int id in st.Region) if (w.Settlements[id - 1].PolityId == polity) return true;
            return false;
        }

        /// <summary>The region in words: "the lands of the Velesh league" or "the lands around Velmor".</summary>
        public static string RegionName(World w, ScenarioState st)
        {
            if (st.RegionPolity > 0) return "the lands of " + Names.Polity(w, st.RegionPolity);
            return st.Target > 0 && st.Target <= w.Settlements.Count ? "the lands around " + Names.Settlement(w, st.Target) : "the land";
        }

        private static bool[] Grow(bool[] a, int n)
        {
            var b = new bool[n];
            if (a != null) Array.Copy(a, b, Math.Min(a.Length, n));
            return b;
        }

        private static string Plural(int n, string word) { return n + " " + word + (n == 1 ? "" : "s"); }
        private static string Pct(double x) { return (100 * x).ToString("F0") + "%"; }
        private static string Cap(string s) { return string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }
        private static string List(List<string> items, int max)
        {
            if (items.Count <= max) return string.Join(", ", items);
            return string.Join(", ", items.GetRange(0, max)) + " and " + (items.Count - max) + " more";
        }
        private static double Clamp01(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
    }

    /// <summary>
    /// The scenario being played: which (Id), its target (a faith, polity, settlement or house id; 0 = the world), since
    /// when, its span (Years, EndSeason), its score and outcome (0 in play, 1 won, -1 lost; final once set, with
    /// OutcomeSeason and Status, the reason). Readings: Goal (the threshold), StartValue, Value (the current measure),
    /// Peak, Count (towns, wars, famines, thrones... per scenario), Progress 0..1, and the score's parts (GoalScore,
    /// ThriftScore, Thrift, Spent). History holds one ScenarioRecord a spring (no chronicle events are written).
    /// </summary>
    public sealed class ScenarioState
    {
        public string Id;
        public int Target, Since, Outcome;
        public double Score;
        public int Years, EndSeason, OutcomeSeason;
        public string Status;
        public double Goal, StartValue, Value, Peak, Progress;
        public int Count;
        public double GoalScore, ThriftScore, Thrift, Spent, InfluenceStart;
        /// <summary>Whether the storyteller was on at any time while this was played, and how many interventions it made.</summary>
        public bool Assisted;
        public int HelpedBy;
        /// <summary>Bookkeeping: the chronicle read so far (famines), settlement-years lived, techniques ever known and
        /// lost (bit per technique), the house's rulers seen.</summary>
        public int Cursor;
        public double SettlementYears;
        public long Known, Lost;
        /// <summary>M17: when the span began (Since, or for a dynasty that waited, the spring a house took a throne), and
        /// whether it is still waiting.</summary>
        public int SpanStart;
        /// <summary>One land from rules 5: how many years the share must be held (0 in older games: reaching it is enough),
        /// whether it is held now, and since which season.</summary>
        public int HoldYears, HeldSince;
        public bool Holding;
        public bool Waiting;
        /// <summary>M17: a regional scenario's towns (fixed at the start, by id, sorted), the realm they were taken from
        /// (0 if from links), the techniques the region and each town have known since the start.</summary>
        public readonly List<int> Region = new List<int>();
        public int RegionPolity;
        public bool[] RegionKnew;
        public readonly List<bool[]> TownKnew = new List<bool[]>();
        public readonly List<int> Rulers = new List<int>();
        public readonly List<ScenarioRecord> History = new List<ScenarioRecord>();
    }
}
