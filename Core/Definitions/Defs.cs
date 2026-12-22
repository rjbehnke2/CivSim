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
    /// A kind of notable cohort event that can shape people who live through it young (famine, plague, conquest...).
    /// Nudges are mean-zero across the cohort: the exposed fraction gets +nudge*(1-p), everyone else -nudge*p,
    /// so cohort statistics are preserved and history only changes WHO a promotion selects.
    /// </summary>
    public sealed class FormativeEventDef
    {
        public string Id;
        public string Name;
        /// <summary>Biography phrase, e.g. "survived a famine". Completed as "Age 12 (season 340): survived a famine."</summary>
        public string Phrase;
        /// <summary>Fraction of the cohort deeply marked by the event at severity 1. Exposure p = severity * Exposure.</summary>
        public double Exposure = 0.5;
        /// <summary>Per-axis nudge for the marked, in units of the cohort's axis std (before mean-zero centering).</summary>
        public double[] AxisNudge;
        /// <summary>Per-trait odds multiplier for the marked (1 = no effect), normalized so the cohort frequency is kept.</summary>
        public double[] TraitFactor;
        /// <summary>Per-skill nudge for the marked, in units of the cohort's skill std (before centering).</summary>
        public double[] SkillNudge;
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
        public readonly FormativeEventDef[] Events;

        public int MaxTraits = 4;
        /// <summary>Minimum base frequency used when drafting, so very rare traits can still appear.</summary>
        public double TraitFloor = 0.002;
        public double SkillMax = 20.0;

        /// <summary>Ages (in years, inclusive) at which a cohort event can shape a person.</summary>
        public int FormativeMinAge = 5, FormativeMaxAge = 25;
        /// <summary>At most this many formative events are written into a promoted character's biography.</summary>
        public int MaxBiographyEvents = 3;
        /// <summary>Cap on exposure p, so 'unmarked' never becomes an empty group.</summary>
        public double MaxExposure = 0.95;

        public WorldDefs(AxisDef[] axes, TraitDef[] traits, SkillDef[] skills, double[,] correlation,
            FormativeEventDef[] events = null)
        {
            Axes = axes; Traits = traits; Skills = skills; Correlation = correlation;
            Events = events ?? new FormativeEventDef[0];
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

            foreach (var e in Events)
            {
                if (e.AxisNudge == null) e.AxisNudge = new double[n];
                if (e.SkillNudge == null) e.SkillNudge = new double[skills.Length];
                if (e.TraitFactor == null) { e.TraitFactor = new double[traits.Length]; for (int t = 0; t < traits.Length; t++) e.TraitFactor[t] = 1.0; }
                if (e.AxisNudge.Length != n || e.SkillNudge.Length != skills.Length || e.TraitFactor.Length != traits.Length)
                    throw new ArgumentException("Event " + e.Id + " has wrong vector length.");
                foreach (var f in e.TraitFactor) if (!(f > 0)) throw new ArgumentException("Event " + e.Id + " trait factors must be > 0.");
                if (e.Exposure < 0 || e.Exposure > 1) throw new ArgumentException("Event " + e.Id + " exposure must be in [0, 1].");
            }
        }

        public int EventIndex(string id)
        {
            for (int i = 0; i < Events.Length; i++) if (Events[i].Id == id) return i;
            return -1;
        }
    }

    /// <summary>Placeholder definitions in code. Replace with JSON-loaded data in the Unity layer.</summary>
    public static class DefaultDefs
    {
        // Axis order: ambition, empathy, orthodoxy, curiosity, aggression, patience
        public const int Ambition = 0, Empathy = 1, Orthodoxy = 2, Curiosity = 3, Aggression = 4, Patience = 5;
        // Skill order: farming, crafting, combat, scholarship, leadership
        public const int Farming = 0, Crafting = 1, Combat = 2, Scholarship = 3, Leadership = 4;
        // Trait order: the built-in traits the rules refer to; a data pack may add traits after them (M16), which act
        // through their frequency, exclusion group, affinity, modifier, event factors and action bonuses only.
        public const int Zealot = 0, Visionary = 1, Defiant = 2, Kind = 3, Cruel = 4, Brave = 5, Craven = 6, Hoarder = 7;
        /// <summary>How many traits the code defines (the constants above); WorldDefs.Traits may hold more.</summary>
        public const int BuiltinTraitCount = 8; // M16 data: added traits come after the built-in ones
        // Formative event order
        public const int Famine = 0, Plague = 1, Conquest = 2, Migration = 3, HarshTax = 4, Raid = 5;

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
            // Placeholder formative events (DESIGN 4.5). Values are first guesses for tuning, not research.
            var events = new[]
            {
                E("famine", "Famine", "survived a famine", 0.6,
                    V(Patience, 0.3, Empathy, -0.15), F(Hoarder, 2.5, Cruel, 1.3), S(Farming, 0.3)),
                E("plague", "Plague", "lived through a plague", 0.5,
                    V(Orthodoxy, 0.3, Curiosity, -0.15), F(Zealot, 1.8, Craven, 1.3), null),
                E("conquest", "Conquest", "saw their home conquered", 0.7,
                    V(Aggression, 0.3, Ambition, 0.1, Orthodoxy, -0.1), F(Defiant, 2.0, Brave, 1.3, Cruel, 1.2), S(Combat, 0.3)),
                E("migration", "Migration", "migrated with their people", 0.8,
                    V(Curiosity, 0.3, Orthodoxy, -0.2), F(Visionary, 1.5), S(Crafting, 0.1)),
                E("harsh_tax", "Harsh tax", "endured a crushing tax", 0.5,
                    V(Ambition, 0.15, Empathy, -0.1), F(Defiant, 1.6, Hoarder, 1.4), null),
                E("raid", "Raid", "survived a raid", 0.6,
                    V(Aggression, 0.25, Patience, -0.1), F(Brave, 1.4, Craven, 1.4, Cruel, 1.2), S(Combat, 0.25)),
            };
            return new WorldDefs(axes, traits, skills, r, events);
        }

        private static TraitDef T(string id, string name, int group, double[] affinity, double[] modifier)
        {
            return new TraitDef { Id = id, Name = name, ExclusionGroup = group, AxisAffinity = affinity, AxisModifier = modifier };
        }

        private static FormativeEventDef E(string id, string name, string phrase, double exposure,
            double[] axisNudge, double[] traitFactor, double[] skillNudge)
        {
            return new FormativeEventDef { Id = id, Name = name, Phrase = phrase, Exposure = exposure,
                AxisNudge = axisNudge, TraitFactor = traitFactor, SkillNudge = skillNudge };
        }

        /// <summary>Sparse trait-factor helper: F(trait, factor, ...); unlisted traits get 1.</summary>
        private static double[] F(params double[] pairs)
        {
            var v = new double[BuiltinTraitCount]; // M16 data: the built-in events' factors cover the built-in traits (DataPack pads them for added ones)
            for (int i = 0; i < v.Length; i++) v[i] = 1.0;
            for (int i = 0; i < pairs.Length; i += 2) v[(int)pairs[i]] = pairs[i + 1];
            return v;
        }

        /// <summary>Sparse skill-nudge helper: S(skill, value, ...).</summary>
        private static double[] S(params double[] pairs)
        {
            var v = new double[5];
            for (int i = 0; i < pairs.Length; i += 2) v[(int)pairs[i]] = pairs[i + 1];
            return v;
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
