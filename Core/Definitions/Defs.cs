using System;
using CivSim.Core.Stats;

namespace CivSim.Core.Definitions
{
    public sealed class AxisDef
    {
        public string Id;
        public string Name;
        public AxisDef(string id, string name) { Id = id; Name = name; }
    }

    public sealed class SkillDef
    {
        public string Id;
        public string Name;
        public SkillDef(string id, string name) { Id = id; Name = name; }
    }

    public sealed class TraitDef
    {
        public string Id;
        public string Name;
        /// <summary>Traits sharing a non-negative group are mutually exclusive (kind/cruel).</summary>
        public int ExclusionGroup = -1;
        /// <summary>Per-axis weight; chance of holding the trait scales with exp(sum(a_i * z_i)), normalized to mean 1.</summary>
        public double[] AxisAffinity;
        /// <summary>Per-axis shift added to base axes to get effective axes (the RimWorld-style modifier).</summary>
        public double[] AxisModifier;
    }

    /// <summary>
    /// Immutable-by-convention bundle of all definitions for a world. Axis values are unbounded
    /// "standard-score-like" numbers; cohorts carry their own mean and std for each axis.
    /// </summary>
    public sealed class WorldDefs
    {
        public readonly AxisDef[] Axes;
        public readonly TraitDef[] Traits;
        public readonly SkillDef[] Skills;
        public readonly double[,] Correlation;
        public readonly double[,] CorrelationChol;
        public readonly double[] AffinityNorm;

        public int MaxTraits = 4;
        /// <summary>Minimum base frequency used when drafting, so very rare traits can still appear.</summary>
        public double TraitFloor = 0.002;
        public double SkillMax = 20.0;

        public WorldDefs(AxisDef[] axes, TraitDef[] traits, SkillDef[] skills, double[,] correlation)
        {
            Axes = axes; Traits = traits; Skills = skills; Correlation = correlation;
            int n = axes.Length;
            if (n == 0) throw new ArgumentException("At least one axis is required.");
            if (correlation.GetLength(0) != n || correlation.GetLength(1) != n)
                throw new ArgumentException("Correlation matrix must be axes x axes.");
            for (int i = 0; i < n; i++)
            {
                if (Math.Abs(correlation[i, i] - 1.0) > 1e-12) throw new ArgumentException("Correlation diagonal must be 1.");
                for (int j = 0; j < i; j++)
                    if (Math.Abs(correlation[i, j] - correlation[j, i]) > 1e-12) throw new ArgumentException("Correlation must be symmetric.");
            }
            CorrelationChol = Linear.Cholesky(correlation);

            AffinityNorm = new double[traits.Length];
            for (int t = 0; t < traits.Length; t++)
            {
                if (traits[t].AxisAffinity == null) traits[t].AxisAffinity = new double[n];
                if (traits[t].AxisModifier == null) traits[t].AxisModifier = new double[n];
                if (traits[t].AxisAffinity.Length != n || traits[t].AxisModifier.Length != n)
                    throw new ArgumentException("Trait " + traits[t].Id + " has wrong vector length.");
                // E[exp(a.z)] = exp(0.5 * a^T R a) for z ~ N(0, R). Dividing by it keeps mean affinity at 1,
                // so affinities redistribute traits across people without changing the cohort's trait frequency.
                double q = 0;
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < n; j++)
                        q += traits[t].AxisAffinity[i] * correlation[i, j] * traits[t].AxisAffinity[j];
                AffinityNorm[t] = 0.5 * q;
            }
        }
    }

    /// <summary>Placeholder definitions in code. Replace with JSON-loaded data in the Unity layer.</summary>
    public static class DefaultDefs
    {
        // Axis order: ambition, empathy, orthodoxy, curiosity, aggression, patience
        public const int Ambition = 0, Empathy = 1, Orthodoxy = 2, Curiosity = 3, Aggression = 4, Patience = 5;
        // Skill order: farming, crafting, combat, scholarship, leadership
        public const int Farming = 0, Crafting = 1, Combat = 2, Scholarship = 3, Leadership = 4;
        // Trait order
        public const int Zealot = 0, Visionary = 1, Defiant = 2, Kind = 3, Cruel = 4, Brave = 5, Craven = 6, Hoarder = 7;

        public static WorldDefs Create()
        {
            var axes = new[]
            {
                new AxisDef("ambition", "Ambition"), new AxisDef("empathy", "Empathy"),
                new AxisDef("orthodoxy", "Orthodoxy"), new AxisDef("curiosity", "Curiosity"),
                new AxisDef("aggression", "Aggression"), new AxisDef("patience", "Patience"),
            };
            var skills = new[]
            {
                new SkillDef("farming", "Farming"), new SkillDef("crafting", "Crafting"),
                new SkillDef("combat", "Combat"), new SkillDef("scholarship", "Scholarship"),
                new SkillDef("leadership", "Leadership"),
            };
            var traits = new[]
            {
                T("zealot", "Zealot", -1, V(Orthodoxy, 0.8), V(Orthodoxy, 0.5)),
                T("visionary", "Visionary", -1, V(Curiosity, 0.6, Orthodoxy, -0.3), V(Curiosity, 0.4)),
                T("defiant", "Defiant", -1, V(Ambition, 0.4, Aggression, 0.4, Orthodoxy, -0.4), V(Aggression, 0.3)),
                T("kind", "Kind", 0, V(Empathy, 0.7), V(Empathy, 0.5)),
                T("cruel", "Cruel", 0, V(Empathy, -0.7), V(Empathy, -0.5, Aggression, 0.2)),
                T("brave", "Brave", 1, V(Aggression, 0.3), V(Aggression, 0.2)),
                T("craven", "Craven", 1, V(Aggression, -0.4), V(Aggression, -0.3)),
                T("hoarder", "Hoarder", -1, V(Patience, 0.2), null),
            };
            var r = Identity(6);
            Set(r, Ambition, Aggression, 0.4);
            Set(r, Empathy, Aggression, -0.3);
            Set(r, Patience, Aggression, -0.3);
            Set(r, Curiosity, Orthodoxy, -0.3);
            Set(r, Empathy, Patience, 0.2);
            Set(r, Ambition, Patience, -0.1);
            return new WorldDefs(axes, traits, skills, r);
        }

        private static TraitDef T(string id, string name, int group, double[] affinity, double[] modifier)
        {
            return new TraitDef { Id = id, Name = name, ExclusionGroup = group, AxisAffinity = affinity, AxisModifier = modifier };
        }

        /// <summary>Sparse vector helper: V(axis, value, axis, value, ...).</summary>
        private static double[] V(params double[] pairs)
        {
            var v = new double[6];
            for (int i = 0; i < pairs.Length; i += 2) v[(int)pairs[i]] = pairs[i + 1];
            return v;
        }

        private static double[,] Identity(int n)
        {
            var m = new double[n, n];
            for (int i = 0; i < n; i++) m[i, i] = 1.0;
            return m;
        }

        private static void Set(double[,] m, int i, int j, double v) { m[i, j] = v; m[j, i] = v; }
    }
}
