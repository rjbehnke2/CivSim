using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;
using CivSim.Core.Promotion;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// Local figures (realism, DESIGN 6.41), once a year in spring before the notables' minds:
    ///   governors  hold a realm's important towns for its ruler: order there, and the town's loyalty as far as they are
    ///              loyal themselves (their opinion of the ruler). They leave office when the town leaves the realm or
    ///              becomes its capital, when they move, or when a new ruling house dismisses them
    ///   landowners rise on good land with full stores: better kept fields, and more inequality
    ///   scholars   rise in towns of learning that know writing: inventions, teaching and keeping techniques
    /// All fade like other notables when what they stand on is gone (Drive). Only under World.Realism; the lookups find
    /// nobody in older worlds, so their factors are exactly 1 there.
    /// </summary>
    public static class LocalFigures
    {
        public const ulong LocalStreamTag = 0x10CA1;

        public static void Step(World w)
        {
            if (!w.Realism || w.Season < 0) return;
            var p = w.Params;
            var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)(uint)w.Season, LocalStreamTag));
            foreach (var s in w.Settlements)
            {
                double uDismiss = rng.NextDouble(), uLand = rng.NextDouble(), uScholar = rng.NextDouble();
                Office(w, s, uDismiss);
                if (!s.Alive || s.Population <= 0) continue;
                if (uLand < p.LandownerRise * LandDrive(w, s) && Of(s, CharacterRole.Landowner) == null) Rise(w, s, CharacterRole.Landowner, rng);
                if (uScholar < p.ScholarRise * LearningDrive(w, s) && !ScholarNear(w, s)) Rise(w, s, CharacterRole.Scholar, rng);
            }
            foreach (var pol in w.Polities) if (!pol.Ended) Appoint(w, pol, rng);
        }

        // ---------- governors ----------

        /// <summary>The governor in office here, or null.</summary>
        public static Character Governor(World w, Settlement s) { return s.Governor > 0 ? w.CharacterById(s.Governor) : null; }

        /// <summary>Ends an office that no longer stands.</summary>
        private static void Office(World w, Settlement s, double uDismiss)
        {
            var g = Governor(w, s);
            if (g == null) return;
            if (!g.Alive || g.Role != CharacterRole.Governor || g.Settlement != s.Id) { s.Governor = 0; return; }
            var pol = PolitySystem.Of(w, s);
            string why = pol == null || s.JoinedSeason >= g.RoseSeason ? "the town left the realm"
                : pol.Capital == s.Id ? "the court moved there"
                : pol.DynastySince >= w.Season - 4 && pol.DynastySince >= g.RoseSeason && uDismiss < w.Params.GovernorDismiss ? "dismissed by the new rulers" : null;
            if (why == null) return;
            s.Governor = 0;
            g.Standing *= 0.5;
            var ev = w.NewEvent(WorldEventType.GovernorOut, s, 0);
            ev.CharacterId = g.Id; ev.Detail = why;
            if (pol != null) ev.Polity = pol.Id;
            g.Biography.Add("Season " + w.Season + ": lost the office of governor (event " + ev.Id + ").");
        }

        /// <summary>A realm fills at most one empty office a year: its largest town without a governor.</summary>
        private static void Appoint(World w, Polity pol, Pcg32 rng)
        {
            var p = w.Params;
            double u = rng.NextDouble();
            if (pol.Members.Count < p.GovernorMembers || u >= p.GovernorRate) return;
            int have = 0; Settlement best = null; long most = 0;
            foreach (int id in pol.Members)
            {
                var s = w.Settlements[id - 1];
                if (s.Governor > 0) { have++; continue; }
                long n = s.Population;
                if (id != pol.Capital && s.Alive && n > most) { most = n; best = s; }
            }
            if (best == null || have >= Math.Max(1, (int)(p.GovernorShare * pol.Members.Count))) return;
            Rise(w, best, CharacterRole.Governor, rng);
        }

        /// <summary>How much a governor raises the riot threshold.</summary>
        public static double Order(World w, Settlement s)
        {
            var g = Governor(w, s);
            return g != null && g.Status == CharacterStatus.Active ? w.Params.GovernorOrder * g.Standing : 0;
        }

        /// <summary>The factor on the chance that a town breaks away: below 1 under a loyal governor, above it under one who
        /// has turned against the ruler.</summary>
        public static double Hold(World w, Polity pol, Settlement s)
        {
            var g = Governor(w, s);
            if (g == null || g.Status != CharacterStatus.Active) return 1;
            double opinion = pol.Ruler > 0 ? RelationSystem.Opinion(g, pol.Ruler) : 0;
            return 1 - w.Params.GovernorLoyalty * g.Standing * Math.Max(-0.5, Math.Min(1, 0.5 + opinion));
        }

        // ---------- landowners ----------

        /// <summary>0..1: how well land pays here (none on poor land).</summary>
        private static double LandDrive(World w, Settlement s)
        {
            var p = w.Params;
            if (w.Sites[s.SiteId - 1].Fertility < p.LandownerFertility) return 0;
            return Math.Max(0, Math.Min(1, s.FoodStores / Math.Max(1, Simulator.AnnualConsumption(s, p)) / p.LandownerStores));
        }

        /// <summary>The factor on the harvest of a town with a great landowner.</summary>
        public static double Yield(World w, Settlement s) { return 1 + w.Params.LandownerYield * Standing(s, CharacterRole.Landowner); }

        public static double Inequality(World w, Settlement s) { return w.Params.LandownerInequality * Standing(s, CharacterRole.Landowner); }

        // ---------- scholars ----------

        /// <summary>0..1: how learned the town is (none before writing).</summary>
        private static double LearningDrive(World w, Settlement s)
        {
            return TechSystem.Knows(s, Techs.Writing) ? Math.Min(1, TechSystem.General(w, s) / w.Params.ScholarLearning) : 0;
        }

        private static bool ScholarNear(World w, Settlement s)
        {
            if (Of(s, CharacterRole.Scholar) != null) return true;
            foreach (var (o, _) in Links.Neighbours(w, s)) if (Of(o, CharacterRole.Scholar) != null) return true;
            return false;
        }

        /// <summary>The factor on the town's rate of invention.</summary>
        public static double Invention(World w, Settlement s) { return 1 + w.Params.ScholarInvention * Standing(s, CharacterRole.Scholar); }

        /// <summary>The factor on the chance that a technique passes between two towns (the better teacher of the two).</summary>
        public static double Teaching(World w, Settlement a, Settlement b)
        {
            return 1 + w.Params.ScholarTeach * Math.Max(Standing(a, CharacterRole.Scholar), Standing(b, CharacterRole.Scholar));
        }

        /// <summary>How many years of decline it takes the town to forget a technique.</summary>
        public static double LossYears(World w, Settlement s)
        {
            return w.Params.TechLossYears * (Of(s, CharacterRole.Scholar) != null ? 1 + w.Params.ScholarKeep : 1);
        }

        /// <summary>An invention that would not have come without the town's scholar is theirs.</summary>
        internal static void Invented(World w, Settlement s, WorldEvent ev)
        {
            var ch = Of(s, CharacterRole.Scholar);
            if (ch == null) return;
            ev.CharacterId = ch.Id;
            ch.Standing += w.Params.ScholarRenown * (1 - ch.Standing);
            ch.PeakStanding = Math.Max(ch.PeakStanding, ch.Standing);
            ch.Biography.Add("Season " + w.Season + ": worked out " + ev.Detail + " (event " + ev.Id + ").");
        }

        // ---------- common ----------

        /// <summary>The active notable of a local role here (the one of highest standing), or null.</summary>
        public static Character Of(Settlement s, CharacterRole role)
        {
            Character best = null;
            foreach (var ch in s.Notables)
                if (ch.Role == role && ch.Status == CharacterStatus.Active && (best == null || ch.Standing > best.Standing)) best = ch;
            return best;
        }

        private static double Standing(Settlement s, CharacterRole role) { var ch = Of(s, role); return ch != null ? ch.Standing : 0; }

        /// <summary>What a local figure's standing grows on each season (Simulator.StepNotables).</summary>
        internal static double Drive(World w, Settlement s, Character ch)
        {
            if (ch.Role == CharacterRole.Landowner) return LandDrive(w, s);
            if (ch.Role == CharacterRole.Scholar) return LearningDrive(w, s);
            var pol = s.Governor == ch.Id ? PolitySystem.Of(w, s) : null;
            return pol != null ? pol.Legitimacy : 0;
        }

        private static void Rise(World w, Settlement s, CharacterRole role, Pcg32 rng)
        {
            var p = w.Params;
            if (!NotableBudget.Allow(w, s, role)) return;
            var from = Grown(s, p, rng.NextDouble());
            if (from == null) return;
            bool governor = role == CharacterRole.Governor, land = role == CharacterRole.Landowner;
            var pol = PolitySystem.Of(w, s);
            ulong cause = governor ? pol.FoundedEvent : land ? 0 : s.TechEvent[Techs.Writing];
            var ch = w.Promoter.Promote(from, new PromotionRequest
            {
                CohortKey = from.Key, CauseEventId = cause, Season = w.Season, CharacterId = w.NextCharacterId++,
                Temperature = p.RebelTemperature, Candidates = p.RebelCandidates,
                Profile = governor ? Profiles.Governor(w.Defs) : land ? Profiles.Landowner(w.Defs) : Profiles.Scholar(w.Defs),
            });
            IdeaSystem.TakeIdeas(w, from, ch, rng);
            ch.Role = role; ch.Settlement = s.Id; ch.RoseSeason = w.Season;
            ch.Standing = ch.PeakStanding = governor ? p.GovernorInitialStanding : land ? p.LandownerInitialStanding : p.ScholarInitialStanding;
            w.Characters.Add(ch); s.Notables.Add(ch); w.LivingNotables++; NotableBudget.Admitted(w, ch);
            var ev = w.NewEvent(governor ? WorldEventType.Governor : land ? WorldEventType.Landowner : WorldEventType.Scholar, s, 0);
            ev.CharacterId = ch.Id;
            if (cause != 0) ev.Causes.Add(cause);
            if (governor)
            {
                s.Governor = ch.Id;
                ev.Polity = pol.Id;
                if (pol.Ruler > 0) RelationSystem.Change(w, ch, w.CharacterById(pol.Ruler), p.GovernorFavour, ev.Id, false);
            }
            ch.Biography.Add("Season " + w.Season + ": " + (governor ? "was made governor of" : land ? "became a great landowner in" : "won a name as a scholar in") + " settlement " + s.Id + " (event " + ev.Id + ").");
        }

        /// <summary>A main cohort of people of 30 to 59, drawn by headcount.</summary>
        private static Cohort Grown(Settlement s, SimParams p, double u)
        {
            long total = 0;
            for (int pass = 0; ; pass++)
            {
                long x = (long)(u * total);
                for (int b = Math.Max(p.AdultBandMin, 3); b <= Math.Min(p.AdultBandMax, 5); b++)
                    foreach (var c in s.Bands[b])
                    {
                        if (c.Count <= 1) continue;
                        if (pass == 0) { total += c.Count; continue; }
                        if (x < c.Count) return c;
                        x -= c.Count;
                    }
                if (total == 0 || pass == 1) return null;
            }
        }
    }
}
