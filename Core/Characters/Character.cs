using System.Collections.Generic;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;

namespace CivSim.Core.Characters
{
    /// <summary>A fully simulated individual. Cohort statistics are over BaseAxes; trait modifiers are layered on top.</summary>
    public sealed class Character
    {
        public int Id;
        public string Name;
        public int AgeYears;
        public int BirthSeason;
        public CohortKey CohortOrigin;

        public double[] BaseAxes;
        public int[] Traits;          // sorted trait indices
        public double[] SkillLevels;  // 0..SkillMax
        public byte[] Passions;       // 0 none, 1 minor, 2 major

        public List<string> Biography = new List<string>();
        /// <summary>Cohort events that marked this person while young, oldest first (formative history).</summary>
        public List<FormativeExperience> Backstory = new List<FormativeExperience>();

        public double[] EffectiveAxes(WorldDefs defs)
        {
            var e = (double[])BaseAxes.Clone();
            for (int k = 0; k < Traits.Length; k++)
            {
                var mod = defs.Traits[Traits[k]].AxisModifier;
                for (int i = 0; i < e.Length; i++) e[i] += mod[i];
            }
            return e;
        }
    }
}
