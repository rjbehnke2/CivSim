using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Promotion;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// How a world begins (rules 4, DESIGN 6.41): some towns have known a simple technique, held a faith or stood in a small
    /// realm since before memory; most have not. Run once, at the end of the burn-in (World.Create). Techniques come first,
    /// in clusters around a few cradles, so spreading still matters; faiths and realms are likelier where something is
    /// known. All of it is chronicled in the last season before year 0, and told as old (EventText.Old), not as news.
    /// </summary>
    public static class Beginnings
    {
        private const ulong BeginningsTag = 0xBE61;
        private static readonly int[] Common = { Techs.Pottery, Techs.Plough };

        internal static void Setup(World w)
        {
            var p = w.Params;
            var towns = new List<Settlement>();
            foreach (var s in w.Settlements) if (s.Alive && s.Population > 0) { TechSystem.Ensure(s); towns.Add(s); }
            if (towns.Count == 0) return;
            var rng = new Pcg32(SeedMix.Of(w.Seed, BeginningsTag));
            int now = w.Season;
            w.Season = -1;

            for (int t = 0; t < Techs.Count; t++)
            {
                var d = Techs.All[t];
                bool common = Array.IndexOf(Common, t) >= 0;
                int cradles = common ? Number(p.StartCradles * towns.Count, rng) : rng.NextDouble() < p.StartOtherTech && towns.Count >= 6 ? 1 : 0;
                if (d.Tier != 1 || d.Disabled) continue;
                for (int i = 0; i < cradles; i++)
                {
                    var cradle = Pick(towns, rng, s => TechSystem.Knows(s, t) ? 0 : TechSystem.StartWeight(w, s, d));
                    if (cradle == null) break;
                    foreach (var (s, _) in Around(w, cradle, p.StartReach, rng)) TechSystem.KnowOfOld(w, s, t, cradle);
                }
            }
            foreach (var s in towns) TechSystem.Recompute(s, p);

            int faiths = Number(p.StartFaiths * towns.Count, rng);
            for (int i = 0; i < faiths; i++)
            {
                var holy = Pick(towns, rng, s => IdeaSystem.Faithless(s) ? Cradle(s) : 0);
                if (holy == null) break;
                IdeaSystem.OldFaith(w, holy, Around(w, holy, p.StartReach, rng), rng);
            }
            if (w.Ideas.Count > 0) IdeaSystem.Bookkeeping(w);

            int realms = p.PolitiesEnabled ? Number(p.StartRealms * towns.Count, rng) : 0;
            for (int i = 0; i < realms; i++)
            {
                var capital = Pick(towns, rng, s => Free(w, s) ? Cradle(s) * s.Population : 0);
                if (capital == null) break;
                var members = new List<Settlement> { capital };
                // The smaller of two draws: most old realms are of one or two towns.
                int most = Math.Max(1, p.StartRealmTowns), size = 1 + Math.Min(rng.NextInt(most), rng.NextInt(most));
                while (members.Count < size)
                {
                    // The nearest free neighbour of the towns it has.
                    Settlement next = null; double near = double.MaxValue;
                    foreach (var m in members)
                        foreach (var (o, dist) in Links.Neighbours(w, m))
                            if (o.Alive && o.Population > 0 && o.PolityId == 0 && !members.Contains(o) && (dist < near || (dist == near && o.Id < next.Id))) { next = o; near = dist; }
                    if (next == null) break;
                    members.Add(next);
                }
                PolitySystem.OldRealm(w, members, rng);
            }
            w.Season = now;
        }

        /// <summary>A mean number, times 0.5 to 1.5 by luck, rounded by a draw. A small world may well get none.</summary>
        private static int Number(double mean, Pcg32 rng) { return (int)Simulator.StochasticRound(mean * (0.5 + rng.NextDouble()), rng); }

        /// <summary>Old lands of learning draw faiths and realms: three times as likely where any technique is known.</summary>
        private static double Cradle(Settlement s) { return TechSystem.KnownCount(s) > 0 ? 3 : 1; }

        /// <summary>In no realm, nor next to one, so that old realms stand apart.</summary>
        private static bool Free(World w, Settlement s)
        {
            if (s.PolityId != 0) return false;
            foreach (var (o, _) in Links.Neighbours(w, s)) if (o.PolityId != 0) return false;
            return true;
        }

        private static Settlement Pick(List<Settlement> towns, Pcg32 rng, Func<Settlement, double> weight)
        {
            double total = 0;
            var at = new double[towns.Count];
            for (int i = 0; i < at.Length; i++) total += at[i] = weight(towns[i]);
            double x = rng.NextDouble() * total;
            if (total <= 0) return null;
            for (int i = 0; i < at.Length; i++) { if (x < at[i]) return towns[i]; x -= at[i]; }
            for (int i = at.Length - 1; ; i--) if (at[i] > 0) return towns[i];
        }

        /// <summary>A town (0 links off) and those within two links that something from it has reached.</summary>
        private static List<(Settlement town, int links)> Around(World w, Settlement centre, double reach, Pcg32 rng)
        {
            var list = new List<(Settlement town, int links)> { (centre, 0) };
            var seen = new HashSet<int> { centre.Id };
            for (int i = 0; i < list.Count; i++)
            {
                var (at, links) = list[i];
                if (links == 2) break;
                foreach (var (o, _) in Links.Neighbours(w, at))
                    if (o.Alive && o.Population > 0 && seen.Add(o.Id) && rng.NextDouble() < (links == 0 ? reach : reach * reach)) list.Add((o, links + 1));
            }
            return list;
        }
    }

    public static partial class TechSystem
    {
        internal static double StartWeight(World w, Settlement s, TechDef d) { return ResourceFactor(w, s, d, w.Params); }

        /// <summary>A town has known a technique (and what it rests on) since before memory, from its cradle, where it
        /// is chronicled once.</summary>
        internal static void KnowOfOld(World w, Settlement s, int t, Settlement cradle)
        {
            if (s.Techs[t]) return;
            foreach (var q in Techs.All[t].Prereqs) KnowOfOld(w, s, q, cradle);
            Learn(w, s, t, cradle.Id);
            if (s != cradle) { s.TechEvent[t] = cradle.TechEvent[t]; return; }
            var ev = w.NewEvent(WorldEventType.TechInvented, s, 0);
            ev.Detail = Techs.All[t].Name;
            s.TechEvent[t] = ev.Id;
            w.TechInventions[t]++;
            if (w.TechFirst[t] == 0) w.TechFirst[t] = ev.Id;
        }
    }

    public static partial class IdeaSystem
    {
        internal static bool Faithless(Settlement s)
        {
            foreach (var c in s.AllCohorts) if (c.Ideas.BeliefTotal() > 0) return false;
            return true;
        }

        /// <summary>An old faith: founded as any is (Found), by someone long dead and forgotten, and held by most people in
        /// its town and by fewer the further off.</summary>
        internal static void OldFaith(World w, Settlement holy, List<(Settlement town, int links)> reached, Pcg32 rng)
        {
            var p = w.Params;
            Cohort from = null;
            for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++) { var c = holy.Main(b); if (c.Count > 1 && (from == null || c.Count > from.Count)) from = c; }
            if (from == null) return;
            // Drawn from the people but never taken from them: the founder is not in the world.
            var founder = w.Promoter.Draft(from, new PromotionRequest { CohortKey = from.Key, Season = w.Season, Profile = Profiles.Prophet(w.Defs) }, rng);
            var idea = Found(w, holy, founder, from, rng, true);
            idea.FounderId = -1;
            MindSystem.EventById(w, idea.FoundedEvent).CharacterId = -1;
            foreach (var (s, links) in reached)
            {
                double share = (links == 0 ? 0.6 : links == 1 ? 0.4 : 0.15) + 0.3 * rng.NextDouble();
                foreach (var c in s.AllCohorts) Convert(c, idea, Simulator.StochasticRound(share * c.Count, rng) - c.Ideas.Get(idea.Id), rng);
            }
        }
    }

    public static partial class PolitySystem
    {
        /// <summary>An old realm of these towns, the first its capital: a chiefdom under a ruler of
        /// an age for it and with a family (Offices, Families), or a league. It is as old as its legitimacy says: 20 to 80
        /// years, its house 5 to 20.</summary>
        internal static void OldRealm(World w, List<Settlement> towns, Pcg32 rng)
        {
            var p = w.Params;
            var cap = towns[0];
            double uKind = rng.NextDouble();
            int age = 20 + rng.NextInt(61), reign = 5 + rng.NextInt(16);
            var from = Offices.Pick(w, cap, CharacterRole.Ruler, Largest(cap, p), Offices.Everyone, out int minAge, out int maxAge);
            bool council = towns.Count > 1 && uKind < p.StartCouncils;
            if (!council && (from == null || !NotableBudget.Allow(w, cap, CharacterRole.Ruler))) return;
            var pol = Create(w, cap, council ? Government.Council : Government.Chiefdom, WorldEventType.PolityFounded, 0, p.PolityInitialLegitimacy);
            pol.FoundedSeason = -4 * age;
            for (int i = 1; i < towns.Count; i++)
            {
                AddMember(w, pol, towns[i]);
                var ev = w.NewEvent(WorldEventType.PolityJoined, towns[i], 0);
                ev.Polity = pol.Id; ev.Detail = "of old"; ev.Causes.Add(pol.FoundedEvent);
            }
            pol.PeakMembers = pol.Members.Count;
            if (council) return;
            var ch = w.Promoter.Promote(from, new PromotionRequest
            {
                CohortKey = from.Key, CauseEventId = pol.FoundedEvent, Season = w.Season, CharacterId = w.NextCharacterId++,
                Temperature = p.RebelTemperature, Candidates = p.RebelCandidates, Profile = Profiles.Ruler(w.Defs), MinAge = minAge, MaxAge = maxAge,
            });
            IdeaSystem.TakeIdeas(w, from, ch, rng);
            ch.Role = CharacterRole.Ruler; ch.Settlement = cap.Id; ch.RoseSeason = w.Season;
            w.Characters.Add(ch); cap.Notables.Add(ch); w.LivingNotables++; NotableBudget.Admitted(w, ch);
            Crown(w, pol, ch, pol.FoundedEvent, "of a house older than memory");
            pol.DynastySince = -4 * reign;
        }
    }
}
