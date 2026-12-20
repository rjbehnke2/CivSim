using System;
using CivSim.Core.Characters;
using CivSim.Core.Definitions;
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
        /// <summary>Notable events this cohort lived through; read by promotion for formative history.</summary>
        public readonly CohortHistory History = new CohortHistory();

        public Cohort(WorldDefs defs, CohortKey key)
        {
            Key = key;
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

        private void Check(Character ch)
        {
            if (ch.BaseAxes.Length != Axes.Length || ch.SkillLevels.Length != Skills.Length)
                throw new ArgumentException("Character shape does not match cohort definitions.");
        }
    }
}
