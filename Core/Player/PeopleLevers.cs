using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Promotion;
using CivSim.Core.Rng;
using CivSim.Core.Simulation;

namespace CivSim.Core.Player
{
    /// <summary>
    /// Nudging people (M13, DESIGN 6.24), all instant, each citing the Intervention event:
    /// - Vision: a notable takes up an ambition (MindSystem.StartAmbition; a pursued one is given up), and their mood
    ///   lifts by VisionMood x strength. Power is not for rulers; faith needs a belief; revenge needs a grudge to aim at.
    /// - Whisper: a notable comes to resent a polity or another person: a grudge of WhisperGrudge x (0.5 + strength), and,
    ///   against a person, their opinion falls by WhisperOpinion x strength.
    /// - Inspire: a notable takes up an existing idea (and preaches it at home, PreachStrength + InspirePreach x
    ///   strength), or, with Idea 0, founds a new belief (IdeaSystem.Found).
    /// - Raise: an ordinary adult of the town rises to notice (a rebel's profile, standing RaiseStanding x (0.5 +
    ///   strength)), under the notable budget (NotableBudget.Allow with player = true).
    /// Forecast notes what the person is likely to do with it.
    /// </summary>
    public static class PeopleLevers
    {
        public const ulong PeopleStreamTag = 0x9E09;

        public static bool Valid(World w, InterventionPlan plan, out string why)
        {
            why = null;
            switch (plan.Kind)
            {
                case LeverKind.Vision:
                {
                    var ch = w.CharacterById(plan.Character);
                    if (plan.Ambition == AmbitionKind.None) { why = "choose what they should dream of"; return false; }
                    if (ch.Ambition == plan.Ambition && ch.AmbitionOutcome == 0) { why = "they already pursue that"; return false; }
                    if (plan.Ambition == AmbitionKind.Power && ch.Role == CharacterRole.Ruler) { why = "they already rule"; return false; }
                    if (plan.Ambition == AmbitionKind.Faith && MindSystem.FaithOf(w, ch) == 0) { why = "they hold no faith to spread"; return false; }
                    if (plan.Ambition == AmbitionKind.Revenge && RevengeGrudge(ch) == null) { why = "they bear no grudge against a polity or a person"; return false; }
                    return true;
                }
                case LeverKind.Whisper:
                {
                    var ch = w.CharacterById(plan.Character);
                    if (plan.GrudgeKind == GrudgeTarget.Polity)
                    {
                        if (plan.GrudgeTarget <= 0 || plan.GrudgeTarget > w.Polities.Count || w.Polities[plan.GrudgeTarget - 1].Ended) { why = "no such polity"; return false; }
                        if (ch.Role == CharacterRole.Ruler && w.Settlements[ch.Settlement - 1].PolityId == plan.GrudgeTarget) { why = "a ruler will not resent their own realm"; return false; }
                        return true;
                    }
                    if (plan.GrudgeKind == GrudgeTarget.Character)
                    {
                        if (plan.GrudgeTarget <= 0 || plan.GrudgeTarget > w.Characters.Count || !w.CharacterById(plan.GrudgeTarget).Alive) { why = "no such person living"; return false; }
                        if (plan.GrudgeTarget == ch.Id) { why = "they cannot resent themselves"; return false; }
                        return true;
                    }
                    why = "a grudge must be against a polity or a person"; return false;
                }
                case LeverKind.Inspire:
                {
                    var ch = w.CharacterById(plan.Character);
                    if (plan.Idea == 0) return true;
                    if (plan.Idea < 0 || plan.Idea > w.Ideas.Count || w.IdeaById(plan.Idea).ExtinctSeason > 0) { why = "no such idea alive"; return false; }
                    if (ch.Ideas.Contains(plan.Idea)) { why = "they already hold it"; return false; }
                    return true;
                }
                case LeverKind.Raise:
                {
                    var s = w.Settlements[plan.Settlement - 1];
                    if (s.Population <= 0 || w.Season < 0) { why = "no one lives there"; return false; }
                    if (Adults(w, s) == null) { why = "no one there to raise"; return false; }
                    string refused = NotableBudget.Why(w, s, CharacterRole.Rebel, true); if (refused != null) { why = refused; return false; }
                    return true;
                }
            }
            why = "not a people lever"; return false;
        }

        public static void Begin(World w, Intervention iv, WorldEvent ev)
        {
            var p = w.Params; var plan = iv.Plan;
            var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)iv.Id, (ulong)(uint)w.Season, PeopleStreamTag));
            ulong sub = ((ulong)rng.NextUInt() << 32) | rng.NextUInt(); // two draws, always: a stream for whatever follows
            switch (plan.Kind)
            {
                case LeverKind.Vision:
                {
                    var ch = w.CharacterById(plan.Character);
                    MindSystem.StartAmbition(w, ch, plan.Ambition, plan.Ambition == AmbitionKind.Revenge ? RevengeGrudge(ch) : MindSystem.Strongest(ch), ev.Id);
                    ch.Mood = Math.Min(1, ch.Mood + p.VisionMood * plan.Strength);
                    ev.Detail = "dreamed of " + Dream(plan.Ambition);
                    break;
                }
                case LeverKind.Whisper:
                {
                    var ch = w.CharacterById(plan.Character);
                    MindSystem.AddGrudge(w, ch, plan.GrudgeKind, plan.GrudgeTarget, p.WhisperGrudge * (0.5 + plan.Strength), ev.Id);
                    if (plan.GrudgeKind == GrudgeTarget.Character)
                    {
                        ev.OtherCharacter = plan.GrudgeTarget;
                        RelationSystem.Change(w, ch, w.CharacterById(plan.GrudgeTarget), -p.WhisperOpinion * plan.Strength, ev.Id, false);
                    }
                    else ev.Polity = plan.GrudgeTarget;
                    ev.Detail = "came to resent";
                    break;
                }
                case LeverKind.Inspire:
                {
                    var ch = w.CharacterById(plan.Character);
                    var s = w.Settlements[ch.Settlement - 1];
                    if (plan.Idea > 0)
                    {
                        IdeaSystem.Hold(w, ch, plan.Idea);
                        if (s.PreachIdea == 0 || s.PreachIdea == plan.Idea) { s.PreachIdea = plan.Idea; s.PreachStrength = Math.Min(2, s.PreachStrength + p.InspirePreach * plan.Strength); }
                        ev.Detail = "took up " + w.IdeaById(plan.Idea).Name;
                    }
                    else
                    {
                        var idea = IdeaSystem.Found(w, s, ch, MindSystem.Home(w, ch), new Pcg32(sub), true, ev);
                        ev.Detail = idea != null ? "founded " + idea.Name : "found no new way";
                    }
                    break;
                }
                case LeverKind.Raise:
                {
                    var s = w.Settlements[plan.Settlement - 1];
                    var ch = Raise(w, s, ev, plan.Strength, new Pcg32(sub));
                    ev.CharacterId = ch != null ? ch.Id : -1;
                    ev.Detail = ch != null ? "rose to notice" : "no one rose";
                    break;
                }
            }
        }

        /// <summary>An adult of the town rises: the largest adult cohort's best candidate for a rebel's profile.</summary>
        private static Character Raise(World w, Settlement s, WorldEvent ev, double strength, Pcg32 rng)
        {
            var p = w.Params;
            var from = Adults(w, s);
            if (from == null) return null;
            from = Offices.Pick(w, s, CharacterRole.Rebel, from, Offices.Everyone, out int minAge, out int maxAge);
            var req = new PromotionRequest
            {
                CohortKey = from.Key, CauseEventId = ev.Id, Season = w.Season, CharacterId = w.NextCharacterId++,
                Temperature = p.RebelTemperature, Candidates = p.RebelCandidates, Profile = Profiles.Rebel(w.Defs), MinAge = minAge, MaxAge = maxAge,
            };
            var ch = w.Promoter.Promote(from, req);
            IdeaSystem.TakeIdeas(w, from, ch, rng);
            ch.Settlement = s.Id;
            ch.RoseSeason = w.Season;
            ch.Standing = ch.PeakStanding = Math.Min(1, p.RaiseStanding * (0.5 + strength));
            ch.Biography.Add("Season " + w.Season + ": rose to notice in settlement " + s.Id + " (event " + ev.Id + ").");
            w.Characters.Add(ch);
            s.Notables.Add(ch);
            w.LivingNotables++;
            NotableBudget.Admitted(w, ch);
            var promo = w.NewEvent(WorldEventType.Promotion, s, 0);
            promo.CharacterId = ch.Id;
            promo.Causes.Add(ev.Id);
            promo.Detail = "rose from obscurity";
            return ch;
        }

        private static Cohort Adults(World w, Settlement s)
        {
            var p = w.Params;
            Cohort best = null;
            for (int b = p.AdultBandMin; b <= p.AdultBandMax && b < s.BandCount; b++)
                foreach (var c in s.Bands[b]) if (c.Count > 1 && (best == null || c.Count > best.Count)) best = c;
            return best;
        }

        private static Grudge RevengeGrudge(Character ch)
        {
            Grudge best = null;
            foreach (var g in ch.Grudges) if (g.Kind != GrudgeTarget.Raiders && (best == null || g.Strength > best.Strength)) best = g;
            return best;
        }

        private static string Dream(AmbitionKind k)
        {
            switch (k)
            {
                case AmbitionKind.Power: return "power";
                case AmbitionKind.Wealth: return "wealth";
                case AmbitionKind.Faith: return "spreading their faith";
                case AmbitionKind.Revenge: return "revenge";
                case AmbitionKind.Glory: return "glory";
                case AmbitionKind.Protect: return "protecting their town";
                default: return "something";
            }
        }

        /// <summary>What the person is likely to do with it (no state change, no RNG): plain notes, and for a whisper
        /// against the ruler or a vision of power, a rough chance of unrest.</summary>
        public static Forecast Forecast(World w, InterventionPlan plan)
        {
            var f = new Forecast();
            if (plan.Kind == LeverKind.Raise)
            {
                if (plan.Settlement <= 0 || plan.Settlement > w.Settlements.Count) return f; // no town chosen yet
                f.Notes.Add("an ordinary person rises to notice; they may lead the discontented");
                var s = w.Settlements[plan.Settlement - 1];
                f.UnrestRisk = Math.Min(1, Simulator.AdultGrievance(w, s) * (0.5 + plan.Strength));
                return f;
            }
            if (plan.Character <= 0 || plan.Character > w.Characters.Count) return f;
            var ch = w.CharacterById(plan.Character);
            var pol = PolitySystem.Of(w, w.Settlements[ch.Settlement - 1]);
            string name = Story.Names.Character(w, ch.Id); // Character.Name is never set: names come from the seed
            switch (plan.Kind)
            {
                case LeverKind.Vision:
                    f.Notes.Add(name + " will pursue " + Dream(plan.Ambition) + (ch.Ambition != AmbitionKind.None && ch.AmbitionOutcome == 0 && ch.Ambition != plan.Ambition ? ", giving up " + Dream(ch.Ambition) : ""));
                    if (plan.Ambition == AmbitionKind.Power && pol != null) { f.UnrestRisk = Math.Min(1, 0.3 * (1 - pol.Legitimacy) * (0.5 + ch.Standing)); f.Notes.Add("a plot against the ruler is possible"); }
                    if (plan.Ambition == AmbitionKind.Revenge) f.Notes.Add("violence is possible");
                    break;
                case LeverKind.Whisper:
                    if (plan.GrudgeKind == GrudgeTarget.Character && plan.GrudgeTarget > 0 && plan.GrudgeTarget <= w.Characters.Count)
                    {
                        f.Notes.Add(name + " will resent " + Story.Names.Character(w, plan.GrudgeTarget) + "; a rivalry may follow" + (plan.Strength > 0.6 ? ", even violence" : ""));
                        if (pol != null && pol.Ruler == plan.GrudgeTarget) f.UnrestRisk = Math.Min(1, 0.4 * plan.Strength * (0.5 + ch.Standing));
                    }
                    else if (plan.GrudgeTarget > 0 && plan.GrudgeTarget <= w.Polities.Count) f.Notes.Add(name + " will resent " + CivSim.Core.Story.Names.Polity(w, plan.GrudgeTarget) + " and may urge war on it");
                    break;
                case LeverKind.Inspire:
                    f.Notes.Add(plan.Idea > 0 && plan.Idea <= w.Ideas.Count ? name + " will take up " + w.IdeaById(plan.Idea).Name + " and preach it" : name + " will found a new faith");
                    break;
            }
            return f;
        }
    }
}
