using System;
using CivSim.Core.Characters;
using CivSim.Core.Definitions;
using CivSim.Core.Rng;
using CivSim.Core.Stats;

namespace CivSim.Core.Cohorts
{
    /// <summary>
    /// A statistical group. Stores sufficient statistics, so individuals can be removed (promotion) and
    /// added back (demotion) exactly. Trait counts are signed on purpose: a rare trait drafted from a
    /// cohort that holds none goes to -1 on removal and back to 0 on return, preserving the round trip.
    /// </summary>
    public sealed class Cohort
    {
        public const double MinStd = 1e-6;

        public readonly CohortKey Key;
        public readonly RunningStats[] Axes;
        public readonly long[] TraitCounts;
        public readonly RunningStats[] Skills;
        /// <summary>Notable events this cohort lived through; read by promotion for formative history. Cohorts of
        /// one settlement can share a single history: the formative window is age-based, so each person only
        /// "sees" the events from when they were young.</summary>
        public readonly CohortHistory History;

        /// <summary>Collective discontent, 0..1 (DESIGN 4.3). Driven by unmet needs; drives riots.</summary>
        public double Grievance;
        /// <summary>Holders of each idea (M6).</summary>
        public readonly IdeaSet Ideas = new IdeaSet();

        public Cohort(WorldDefs defs, CohortKey key, CohortHistory history = null)
        {
            Key = key;
            History = history ?? new CohortHistory();
            Axes = new RunningStats[defs.Axes.Length];
            for (int i = 0; i < Axes.Length; i++) Axes[i] = new RunningStats();
            TraitCounts = new long[defs.Traits.Length];
            Skills = new RunningStats[defs.Skills.Length];
            for (int i = 0; i < Skills.Length; i++) Skills[i] = new RunningStats();
        }

        public long Count { get { return Axes[0].N; } }

        public double AxisMean(int i) { return Axes[i].Mean; }
        public double AxisStd(int i) { return Math.Max(Axes[i].StdDev, MinStd); }
        public double AxisZ(int i, double x) { return (x - AxisMean(i)) / AxisStd(i); }

        public double SkillMean(int i) { return Skills[i].Mean; }
        public double SkillStd(int i) { return Math.Max(Skills[i].StdDev, MinStd); }
        public double SkillZ(int i, double x) { return (x - SkillMean(i)) / SkillStd(i); }

        public double TraitFrequency(int t)
        {
            if (Count <= 0) return 0.0;
            return Math.Min(1.0, Math.Max(0.0, (double)TraitCounts[t] / Count));
        }

        public static Cohort CreateSynthetic(WorldDefs defs, CohortKey key, long count,
            double[] axisMean, double[] axisStd, double[] traitFreq, double[] skillMean, double[] skillStd)
        {
            var c = new Cohort(defs, key);
            for (int i = 0; i < c.Axes.Length; i++) c.Axes[i] = RunningStats.FromMoments(count, axisMean[i], axisStd[i]);
            for (int i = 0; i < c.Skills.Length; i++) c.Skills[i] = RunningStats.FromMoments(count, skillMean[i], skillStd[i]);
            for (int t = 0; t < c.TraitCounts.Length; t++) c.TraitCounts[t] = (long)Math.Round(traitFreq[t] * count);
            return c;
        }

        /// <summary>Demotion: fold a character back into the cohort.</summary>
        public void Add(Character ch)
        {
            Check(ch);
            for (int i = 0; i < Axes.Length; i++) Axes[i].Add(ch.BaseAxes[i]);
            for (int i = 0; i < Skills.Length; i++) Skills[i].Add(ch.SkillLevels[i]);
            for (int k = 0; k < ch.Traits.Length; k++) TraitCounts[ch.Traits[k]]++;
        }

        /// <summary>Promotion: take a character out of the cohort's statistics.</summary>
        public void Remove(Character ch)
        {
            Check(ch);
            if (Count <= 0) throw new InvalidOperationException("Cohort is empty.");
            for (int i = 0; i < Axes.Length; i++) Axes[i].Remove(ch.BaseAxes[i]);
            for (int i = 0; i < Skills.Length; i++) Skills[i].Remove(ch.SkillLevels[i]);
            for (int k = 0; k < ch.Traits.Length; k++) TraitCounts[ch.Traits[k]]--;
            if (Count == 0) Array.Clear(TraitCounts, 0, TraitCounts.Length);
        }

        /// <summary>Remove k average members and return them as a slice (deaths, aging, migration). Trait counts are
        /// split by stochastic rounding so they stay integers and are right in expectation.</summary>
        public PopulationSlice Take(long k, Pcg32 rng)
        {
            long n = Count;
            if (k <= 0 || n <= 0) return PopulationSlice.Empty(Axes.Length, Skills.Length, TraitCounts.Length);
            if (k > n) k = n;
            var slice = new PopulationSlice
            {
                Axes = new RunningStats[Axes.Length],
                Skills = new RunningStats[Skills.Length],
                TraitCounts = new long[TraitCounts.Length],
                Grievance = Grievance,
            };
            double f = (double)k / n;
            for (int t = 0; t < TraitCounts.Length; t++)
            {
                double x = TraitCounts[t] * f;
                double fl = Math.Floor(x);
                long m = (long)fl + (rng.NextDouble() < x - fl ? 1 : 0); // always one draw per trait
                slice.TraitCounts[t] = m;
                TraitCounts[t] -= m;
            }
            slice.Ideas = Ideas.TakeShare(k, n, rng);
            for (int i = 0; i < Axes.Length; i++) slice.Axes[i] = Axes[i].TakeAverage(k);
            for (int i = 0; i < Skills.Length; i++) slice.Skills[i] = Skills[i].TakeAverage(k);
            if (Count == 0) { Array.Clear(TraitCounts, 0, TraitCounts.Length); Ideas.Clear(); }
            return slice;
        }

        /// <summary>Take without allocating: same arithmetic and draws as Take(k, rng), with the people written into
        /// <paramref name="into"/> (a slice of this cohort's shape, overwritten) or discarded when it is null (deaths).
        /// Returns false, leaving <paramref name="into"/> untouched, when nobody is taken (where Take returns an empty slice).</summary>
        public bool TakeInto(long k, Pcg32 rng, PopulationSlice into)
        {
            long n = Count;
            if (k <= 0 || n <= 0) return false;
            if (k > n) k = n;
            double f = (double)k / n;
            var tc = TraitCounts;
            for (int t = 0; t < tc.Length; t++)
            {
                double x = tc[t] * f;
                double fl = Math.Floor(x);
                long m = (long)fl + (rng.NextDouble() < x - fl ? 1 : 0); // always one draw per trait
                if (into != null) into.TraitCounts[t] = m;
                tc[t] -= m;
            }
            // Same draws as Take, for deaths too; the holders are written into the slice's own set (M16: no allocation).
            if (into != null) { if (into.Ideas == null) into.Ideas = new IdeaSet(); into.Grievance = Grievance; }
            Ideas.TakeShareInto(k, n, rng, into?.Ideas);
            for (int i = 0; i < Axes.Length; i++) TakeAverage(Axes[i], k, n, f, into != null ? into.Axes[i] : null);
            for (int i = 0; i < Skills.Length; i++) TakeAverage(Skills[i], k, n, f, into != null ? into.Skills[i] : null);
            if (Count == 0) { Array.Clear(tc, 0, tc.Length); Ideas.Clear(); }
            return true;
        }

        /// <summary>RunningStats.TakeAverage(k) for k > 0, written into <paramref name="into"/> (or discarded), reusing f = k / n when the stats hold n members
        /// (they always should; otherwise the quotient is computed as there).</summary>
        private static void TakeAverage(RunningStats st, long k, long n, double f, RunningStats into)
        {
            long sn = st.N;
            if (k >= sn)
            {
                if (into != null) { into.N = sn; into.Sum = st.Sum; into.SumSq = st.SumSq; }
                st.N = 0; st.Sum = 0; st.SumSq = 0; return;
            }
            double fi = sn == n ? f : (double)k / sn;
            double ps = st.Sum * fi, pq = st.SumSq * fi;
            if (into != null) { into.N = k; into.Sum = ps; into.SumSq = pq; }
            st.N = sn - k; st.Sum -= ps; st.SumSq -= pq;
        }

        /// <summary>Add a slice of people. Grievance becomes the count-weighted mix.</summary>
        public void Absorb(PopulationSlice s)
        {
            long n = Count, k = s.Count;
            if (k <= 0) return;
            Grievance = (Grievance * n + s.Grievance * k) / (n + k);
            for (int i = 0; i < Axes.Length; i++) Axes[i].Merge(s.Axes[i]);
            for (int i = 0; i < Skills.Length; i++) Skills[i].Merge(s.Skills[i]);
            for (int t = 0; t < TraitCounts.Length; t++) TraitCounts[t] += s.TraitCounts[t];
            Ideas.Merge(s.Ideas);
        }

        /// <summary>Remove a sub-group whose statistics were estimated elsewhere (a tilted or clustered split): this
        /// cohort keeps exactly the rest. Grievance stays count-weighted: the rest's grievance is solved so that the
        /// mix of rest and slice equals the old value (clamped to 0..1).</summary>
        public void Carve(PopulationSlice s)
        {
            long n = Count, k = s.Count;
            if (k <= 0) return;
            if (k > n) throw new InvalidOperationException("Slice is larger than the cohort.");
            double g = Grievance;
            for (int i = 0; i < Axes.Length; i++) Axes[i].Subtract(s.Axes[i]);
            for (int i = 0; i < Skills.Length; i++) Skills[i].Subtract(s.Skills[i]);
            for (int t = 0; t < TraitCounts.Length; t++) TraitCounts[t] -= s.TraitCounts[t];
            Ideas.Subtract(s.Ideas);
            if (Count == 0) { Array.Clear(TraitCounts, 0, TraitCounts.Length); Ideas.Clear(); return; }
            double rest = (g * n - s.Grievance * k) / (n - k);
            Grievance = rest < 0 ? 0 : (rest > 1 ? 1 : rest);
        }

        /// <summary>Absorb(from.TakeAll()) without allocating: same arithmetic, in the same order. <paramref name="from"/>
        /// is left empty (stats zeroed, trait counts and ideas cleared, grievance kept), as TakeAll leaves it.</summary>
        public void AbsorbAll(Cohort from)
        {
            long k = from.Count;
            if (from == this)
            {
                // TakeAll empties the cohort, then Absorb merges everyone back into the empty stats.
                var held = Ideas.Clone(); Ideas.Clear();
                if (k <= 0) { ResetStats(); Array.Clear(TraitCounts, 0, TraitCounts.Length); return; }
                Grievance = (Grievance * 0 + Grievance * k) / (0 + k);
                for (int i = 0; i < Axes.Length; i++) ReMerge(Axes[i]);
                for (int i = 0; i < Skills.Length; i++) ReMerge(Skills[i]);
                Ideas.Merge(held);
                return;
            }
            if (k > 0)
            {
                long n = Count;
                Grievance = (Grievance * n + from.Grievance * k) / (n + k);
                for (int i = 0; i < Axes.Length; i++) Axes[i].Merge(from.Axes[i]);
                for (int i = 0; i < Skills.Length; i++) Skills[i].Merge(from.Skills[i]);
                for (int t = 0; t < TraitCounts.Length; t++) TraitCounts[t] += from.TraitCounts[t];
                Ideas.Merge(from.Ideas);
            }
            from.ResetStats();
            Array.Clear(from.TraitCounts, 0, from.TraitCounts.Length);
            from.Ideas.Clear();
        }

        private void ResetStats()
        {
            foreach (var st in Axes) { st.N = 0; st.Sum = 0; st.SumSq = 0; }
            foreach (var st in Skills) { st.N = 0; st.Sum = 0; st.SumSq = 0; }
        }

        /// <summary>A fresh RunningStats merged with st's old values (0 + x, as Merge into new stats computes).</summary>
        private static void ReMerge(RunningStats st)
        {
            long n = st.N; double sum = st.Sum, sq = st.SumSq;
            st.N = 0; st.Sum = 0; st.SumSq = 0;
            st.N += n; st.Sum += sum; st.SumSq += sq;
        }

        /// <summary>Take everyone (for merging this cohort into another).</summary>
        public PopulationSlice TakeAll()
        {
            var s = new PopulationSlice { Axes = new RunningStats[Axes.Length], Skills = new RunningStats[Skills.Length], TraitCounts = (long[])TraitCounts.Clone(), Grievance = Grievance, Ideas = Ideas.Clone() };
            Ideas.Clear();
            // The slice gets the cohort's stats objects and the cohort fresh empty ones, without cloning.
            for (int i = 0; i < Axes.Length; i++) { s.Axes[i] = Axes[i]; Axes[i] = new RunningStats(); }
            for (int i = 0; i < Skills.Length; i++) { s.Skills[i] = Skills[i]; Skills[i] = new RunningStats(); }
            Array.Clear(TraitCounts, 0, TraitCounts.Length);
            return s;
        }

        private void Check(Character ch)
        {
            if (ch.BaseAxes.Length != Axes.Length || ch.SkillLevels.Length != Skills.Length)
                throw new ArgumentException("Character shape does not match cohort definitions.");
        }
    }

    /// <summary>A group of anonymous people in transit between cohorts (sufficient statistics only).</summary>
    public sealed class PopulationSlice
    {
        public RunningStats[] Axes;
        public RunningStats[] Skills;
        public long[] TraitCounts;
        public double Grievance;
        public IdeaSet Ideas = new IdeaSet();

        public long Count { get { return Axes.Length > 0 ? Axes[0].N : 0; } }

        public static PopulationSlice Empty(int nAxes, int nSkills, int nTraits)
        {
            var s = new PopulationSlice { Axes = new RunningStats[nAxes], Skills = new RunningStats[nSkills], TraitCounts = new long[nTraits] };
            for (int i = 0; i < nAxes; i++) s.Axes[i] = new RunningStats();
            for (int i = 0; i < nSkills; i++) s.Skills[i] = new RunningStats();
            return s;
        }
    }
}
