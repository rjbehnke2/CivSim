using System;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// Who comes to an office, by age (DESIGN 6.41). Before the realism rules they came from the largest suitable cohort,
    /// nearly always people in their twenties. Now one is drawn from the suitable cohorts of the office's ages, in
    /// proportion to how many of their people are of those ages, and the promoter is told the ages (a band is ten years).
    /// RNG: one draw from a stream of the town, the season and the role.
    /// </summary>
    public static class Offices
    {
        public const ulong OfficeStreamTag = 0x0FF1;

        /// <summary>The cohort the next holder of an office rises from. before: what the older rules choose, taken as it
        /// is under them, without a role range, or when the town has nobody suitable of the office's ages (then min = max
        /// = 0: any age of that cohort). suitable: how many of a cohort's people would do (its Count, its faithful).</summary>
        public static Cohort Pick(World w, Settlement s, CharacterRole role, Cohort before, Func<Cohort, double> suitable, out int min, out int max)
        {
            var p = w.Params;
            int r = (int)role;
            min = max = 0;
            if (r < 0 || r >= p.OfficeAgeMin.Length) return before;
            return Pick(w, s, p.OfficeAgeMin[r], p.OfficeAgeMax[r], (ulong)r, before, suitable, out min, out max);
        }

        /// <summary>As above, for given ages; tag tells the streams of one town and season apart.</summary>
        public static Cohort Pick(World w, Settlement s, int from, int to, ulong tag, Cohort before, Func<Cohort, double> suitable, out int min, out int max)
        {
            min = max = 0;
            if (!w.Realism) return before;
            double total = 0;
            for (int b = from / AgeBands.Width; b <= to / AgeBands.Width && b < s.BandCount; b++)
                foreach (var c in s.Bands[b]) total += Weight(c, from, to, suitable);
            if (total <= 0) return before;
            double pick = new Pcg32(SeedMix.Of(w.Seed, (ulong)s.Id, (ulong)(uint)w.Season, OfficeStreamTag + (tag << 16))).NextDouble() * total, acc = 0;
            Cohort best = null;
            for (int b = from / AgeBands.Width; b <= to / AgeBands.Width && b < s.BandCount; b++)
                foreach (var c in s.Bands[b])
                {
                    double x = Weight(c, from, to, suitable);
                    if (x <= 0 || (best != null && pick < acc)) continue;
                    acc += x; best = c;
                }
            min = from; max = to;
            return best;
        }

        private static double Weight(Cohort c, int from, int to, Func<Cohort, double> suitable)
        {
            if (c.Count < 2) return 0; // as ever, a cohort isn't emptied by a rise
            int b = c.Key.AgeBand, years = Math.Min(to, AgeBands.Max(b)) - Math.Max(from, AgeBands.Min(b)) + 1;
            return years <= 0 ? 0 : Math.Max(0, suitable(c)) * years / AgeBands.Width;
        }

        public static double Everyone(Cohort c) { return c.Count; }
    }
}
