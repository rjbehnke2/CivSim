using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// Cohort splitting and merging in the loop (DESIGN 4.6, M4). Per settlement per season, with its own RNG stream:
    ///   1. factions: a leader with standing >= FactionStanding founds a faction (a tilted split of each adult band's
    ///      main cohort); each spring a strong leader recruits more
    ///   2. attrition: members drift back to the main cohort, faster when the leader is weak, gone or in prison
    ///   3. merging: a non-main cohort merges into its band's main cohort when it is small (MinCohortSize) or, for a
    ///      statistical split, close to it (MergeDistance); a group with no one left, or a faction below
    ///      MinFactionSize, is dissolved (its remaining members return to the main cohorts)
    ///   4. statistical splits (every SplitCheckYears, spring): a cohort whose axis spread is above SplitStdRatio x the
    ///      baseline splits by 2-means into a new group (hysteresis: halves are far apart, so they don't re-merge)
    /// Every operation moves people between cohorts without creating or losing anyone.
    /// </summary>
    public static class Groups
    {
        public static void Step(World w, Settlement s, Pcg32 rng)
        {
            var p = w.Params;
            int season = w.Season;
            bool spring = World.SeasonOfYear(season) == 0;

            // 1. Factions: found or recruit.
            if (season >= 0)
            {
                for (int i = 0; i < s.Notables.Count; i++)
                {
                    var leader = s.Notables[i];
                    if (leader.Status != CharacterStatus.Active || leader.Role != CharacterRole.Rebel) continue;
                    var own = LeadersFaction(w, leader);
                    if (own == null) { if (leader.Standing >= p.FactionStanding) Found(w, s, leader, rng); }
                    else if (spring && leader.Standing >= p.FactionStanding) Recruit(w, s, own, p.FactionRecruitShare, rng);
                }
            }

            // 2. Attrition back to the main cohort.
            foreach (var gid in s.GroupIds)
            {
                var grp = w.Groups[gid];
                if (grp.Kind != GroupKind.Faction) continue;
                Character leader = grp.LeaderId >= 0 ? w.CharacterById(grp.LeaderId) : null;
                double rate = leader != null && leader.Status == CharacterStatus.Active
                    ? p.FactionAttrition * (1 - leader.Standing) : p.FactionLeaderlessAttrition;
                for (int b = 0; b < s.BandCount; b++)
                {
                    var c = s.Find(b, gid);
                    if (c == null || c.Count == 0) continue;
                    long k = Simulator.StochasticRound(rate * c.Count, rng);
                    if (k > 0) s.Main(b).Absorb(c.Take(k, rng));
                }
            }

            // 3. Merge small or close cohorts into their band's main cohort; dissolve groups with nothing left.
            MergeBack(w, s);

            // 4. Statistical splits, staggered across settlements.
            if (spring && p.SplitCheckYears > 0 && Mod(World.YearOf(season) + s.Id, p.SplitCheckYears) == 0)
                StatisticalSplits(w, s, rng);

            foreach (var gid in s.GroupIds)
            {
                long n = GroupSize(s, gid);
                var grp = w.Groups[gid];
                if (n > grp.PeakSize) grp.PeakSize = n;
            }
        }

        /// <summary>The faction a leader currently leads, or null.</summary>
        public static CohortGroup LeadersFaction(World w, Character leader)
        {
            if (leader.FactionGroup < 0) return null;
            var g = w.Groups[leader.FactionGroup];
            return !g.Dissolved && g.LeaderId == leader.Id ? g : null;
        }

        public static long GroupSize(Settlement s, int gid)
        {
            long n = 0;
            for (int b = 0; b < s.BandCount; b++) { var c = s.Find(b, gid); if (c != null) n += c.Count; }
            return n;
        }

        /// <summary>A leader founds a faction: from each adult band's main cohort, FactionShare of its people, tilted
        /// toward the follower profile, with grievance raised by FactionGrievanceBoost (the rest's grievance falls so
        /// the band's total is unchanged).</summary>
        public static CohortGroup Found(World w, Settlement s, Character leader, Pcg32 rng)
        {
            var p = w.Params;
            var grp = new CohortGroup { Id = w.NextGroupId++, Kind = GroupKind.Faction, Settlement = s.Id, LeaderId = leader.Id, FounderId = leader.Id, FormedSeason = w.Season };
            w.Groups.Add(grp.Id, grp);
            s.GroupIds.Add(grp.Id);
            for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++) AddFollowers(w, s, grp, b, p.FactionShare, rng);
            long n = GroupSize(s, grp.Id);
            grp.PeakSize = n;
            var ev = w.NewEvent(WorldEventType.Faction, s, leader.Standing);
            ev.CharacterId = leader.Id;
            ev.Detail = "movement of " + n + " followers";
            for (int i = s.Recent.Count - 1; i >= 0; i--)
                if (s.Recent[i].Type == WorldEventType.Riot && s.Recent[i].CharacterId == leader.Id) { ev.Causes.Add(s.Recent[i].Id); break; }
            grp.FormedEvent = ev.Id;
            leader.FactionGroup = grp.Id;
            leader.Biography.Add("Season " + w.Season + ": founded a movement of " + n + " followers (event " + ev.Id + ").");
            return grp;
        }

        /// <summary>Each spring a strong leader draws more followers, while the faction is below MaxFactionShare of the band.</summary>
        public static void Recruit(World w, Settlement s, CohortGroup grp, double share, Pcg32 rng)
        {
            var p = w.Params;
            for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
            {
                var f = s.Find(b, grp.Id);
                long band = s.CountInBand(b);
                if (band <= 0 || (f != null && f.Count >= p.MaxFactionShare * band)) continue;
                AddFollowers(w, s, grp, b, share, rng);
            }
        }

        private static void AddFollowers(World w, Settlement s, CohortGroup grp, int b, double share, Pcg32 rng)
        {
            var p = w.Params;
            var main = s.Main(b);
            long k = (long)Math.Round(share * main.Count);
            if (k < 1 || main.Count - k < 1) return;
            double gMain = main.Grievance;
            var slice = w.Splitter.TakeTilted(main, k, Profiles.Follower(w.Defs), p.FactionTemperature, w.Season, p.SplitDraws, rng,
                gMain + p.FactionGrievanceBoost * (1 - gMain));
            if (slice != null) Simulator.GroupCohort(w, s, b, grp.Id).Absorb(slice);
        }

        /// <summary>A movement opens a branch in a linked settlement (M5): BranchShare x FactionShare of its adult bands,
        /// led by the same leader from home.</summary>
        public static CohortGroup Branch(World w, Settlement s, CohortGroup parent, Character leader, Pcg32 rng)
        {
            var p = w.Params;
            var grp = new CohortGroup { Id = w.NextGroupId++, Kind = GroupKind.Faction, Settlement = s.Id, LeaderId = leader.Id, FounderId = parent.FounderId, FormedSeason = w.Season, ParentGroup = parent.Id };
            w.Groups.Add(grp.Id, grp);
            s.GroupIds.Add(grp.Id);
            parent.Branches.Add(grp.Id);
            for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++) AddFollowers(w, s, grp, b, p.BranchShare * p.FactionShare, rng);
            long n = GroupSize(s, grp.Id);
            grp.PeakSize = n;
            var ev = w.NewEvent(WorldEventType.Faction, s, leader.Standing);
            ev.CharacterId = leader.Id;
            ev.Detail = "branch of the movement in settlement " + parent.Settlement + ", " + n + " followers";
            ev.Causes.Add(parent.FormedEvent);
            grp.FormedEvent = ev.Id;
            Simulator.Remember(s, ev, p);
            leader.Biography.Add("Season " + w.Season + ": the movement spread to settlement " + s.Id + " (" + n + " followers, event " + ev.Id + ").");
            return grp;
        }

        /// <summary>Dissolve every group of a settlement (before it is abandoned): members return to the main cohorts.</summary>
        public static void DissolveAll(World w, Settlement s)
        {
            foreach (var gid in s.GroupIds)
            {
                var grp = w.Groups[gid];
                for (int b = 0; b < s.BandCount; b++)
                {
                    var c = s.Find(b, gid);
                    if (c == null) continue;
                    if (c.Count > 0) s.Main(b).AbsorbAll(c);
                    s.Bands[b].Remove(c);
                }
                grp.Dissolved = true;
                grp.DissolvedSeason = w.Season;
            }
            s.GroupIds.Clear();
        }

        /// <summary>A new leader takes over the settlement's most recent leaderless faction, if any.</summary>
        public static CohortGroup TakeOver(World w, Settlement s, Character leader)
        {
            for (int i = s.GroupIds.Count - 1; i >= 0; i--)
            {
                var g = w.Groups[s.GroupIds[i]];
                if (g.Kind != GroupKind.Faction || g.Dissolved || g.LeaderId >= 0) continue;
                g.LeaderId = leader.Id;
                leader.FactionGroup = g.Id;
                leader.Biography.Add("Season " + w.Season + ": took up the movement founded by character " + g.FounderId + " (" + GroupSize(s, g.Id) + " followers).");
                return g;
            }
            return null;
        }

        /// <summary>Distance between two cohorts: the largest gap in axis means, in units of their pooled spread.</summary>
        public static double Distance(Cohort a, Cohort b)
        {
            double d = 0;
            for (int i = 0; i < a.Axes.Length; i++)
            {
                double pooled = Math.Sqrt(0.5 * (a.AxisStd(i) * a.AxisStd(i) + b.AxisStd(i) * b.AxisStd(i)));
                d = Math.Max(d, Math.Abs(a.AxisMean(i) - b.AxisMean(i)) / Math.Max(pooled, Cohort.MinStd));
            }
            return d;
        }

        public static void MergeBack(World w, Settlement s)
        {
            var p = w.Params;
            for (int b = 0; b < s.BandCount; b++)
            {
                var list = s.Bands[b];
                for (int ci = list.Count - 1; ci >= 1; ci--)
                {
                    var c = list[ci];
                    if (c.Key.Group == 0) continue; // an occupation's own cohort, not a group
                    var grp = w.Groups[c.Key.Group];
                    bool small = c.Count < p.MinCohortSize;
                    bool close = grp.Kind == GroupKind.Split && c.Count > 0 && list[0].Count > 0 && Distance(c, list[0]) < p.MergeDistance;
                    if (!small && !close) continue;
                    list[0].AbsorbAll(c);
                    list.RemoveAt(ci);
                }
            }
            for (int i = s.GroupIds.Count - 1; i >= 0; i--)
            {
                int gid = s.GroupIds[i];
                long size = GroupSize(s, gid);
                bool gone = size == 0 || (w.Groups[gid].Kind == GroupKind.Faction && size < p.MinFactionSize);
                if (!gone) continue;
                for (int b = 0; b < s.BandCount; b++) { var c = s.Find(b, gid); if (c != null && c.Count > 0) s.Main(b).AbsorbAll(c); }
                for (int b = 0; b < s.BandCount; b++) { var c = s.Find(b, gid); if (c != null) s.Bands[b].Remove(c); }
                var grp = w.Groups[gid];
                grp.Dissolved = true;
                grp.DissolvedSeason = w.Season;
                s.GroupIds.RemoveAt(i);
                var ev = w.NewEvent(grp.Kind == GroupKind.Faction ? WorldEventType.FactionEnd : WorldEventType.Merge, s, 0);
                ev.Causes.Add(grp.FormedEvent);
                string what = grp.ParentGroup >= 0 ? "branch of the movement of character " + grp.FounderId : "movement of character " + grp.FounderId;
                ev.Detail = grp.Kind == GroupKind.Faction ? what + " dissolved after " + (w.Season - grp.FormedSeason) / 4 + " years (peak " + grp.PeakSize + ")"
                                                          : "split group " + gid + " merged back";
                if (grp.LeaderId >= 0)
                {
                    var leader = w.CharacterById(grp.LeaderId);
                    ev.CharacterId = leader.Id;
                    if (leader.Alive) leader.Biography.Add("Season " + w.Season + ": " + (grp.ParentGroup >= 0 ? "the branch in settlement " + s.Id : "the movement") + " dissolved (event " + ev.Id + ").");
                }
            }
        }

        public static void StatisticalSplits(World w, Settlement s, Pcg32 rng)
        {
            var p = w.Params;
            int nA = w.Defs.Axes.Length;
            for (int b = 0; b < s.BandCount; b++)
            {
                var list = s.Bands[b];
                int count = list.Count;
                for (int ci = 0; ci < count; ci++)
                {
                    if (list.Count >= p.MaxCohortsPerBand) break;
                    var c = list[ci];
                    if (c.Count < 2 * p.MinSplitSize) continue;
                    double ratio = 0;
                    for (int i = 0; i < nA; i++) ratio = Math.Max(ratio, c.AxisStd(i) / p.InitialAxisStd[i]);
                    if (ratio <= p.SplitStdRatio) continue;
                    var slice = w.Splitter.SplitTwoMeans(c, p.InitialAxisStd, w.Season, p.SplitDraws, p.MinSplitSize, rng, out int axis);
                    if (slice == null) continue;
                    var grp = new CohortGroup { Id = w.NextGroupId++, Kind = GroupKind.Split, Settlement = s.Id, FormedSeason = w.Season, PeakSize = slice.Count };
                    w.Groups.Add(grp.Id, grp);
                    s.GroupIds.Add(grp.Id);
                    var child = new Cohort(w.Defs, c.Key.WithGroup(grp.Id), s.History);
                    child.Absorb(slice);
                    list.Add(child);
                    var ev = w.NewEvent(WorldEventType.Split, s, ratio);
                    ev.Detail = "band " + b + " split on " + w.Defs.Axes[axis].Name + " (spread " + ratio.ToString("F2") + "x baseline): " + c.Count + " / " + child.Count;
                    grp.FormedEvent = ev.Id;
                }
            }
        }

        private static int Mod(int a, int m) { int r = a % m; return r < 0 ? r + m : r; }
    }
}
