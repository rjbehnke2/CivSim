using System.Collections.Generic;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;

namespace CivSim.Core.Characters
{
    /// <summary>Where a notable is in their life (M3). Returned = folded back into their cohort (demoted).</summary>
    public enum CharacterStatus { Active, Imprisoned, Returned, Dead }

    /// <summary>How a notable rose (M7): riot leaders, high priests of a temple, or prophets raised by a crisis. Only
    /// rebels lead riots and movements. Rulers (M9) head chiefdoms; a rebel or general who takes power becomes one. Generals (M10) rise in war.</summary>
    public enum CharacterRole { Rebel, Priest, Prophet, Ruler, General, Merchant }

    /// <summary>A fully simulated individual. Cohort statistics are over BaseAxes; trait modifiers are layered on top.</summary>
    public sealed class Character
    {
        public int Id;
        public string Name;
        public int AgeYears;
        public int BirthSeason;
        public CohortKey CohortOrigin;

        // ---- Lifecycle (M3) ----
        public int Settlement;
        /// <summary>Season of promotion.</summary>
        public int RoseSeason;
        public CharacterStatus Status = CharacterStatus.Active;
        /// <summary>0..1: the following a leader commands. Grows with grievance and riots led, decays when things are quiet.</summary>
        public double Standing, PeakStanding;
        /// <summary>Consecutive seasons with standing below the fade threshold.</summary>
        public int QuietSeasons;
        public int RiotsLed;
        /// <summary>Season an imprisoned character is released.</summary>
        public int ReleaseSeason;
        /// <summary>Season of death or return; meaningful once Status is Dead or Returned.</summary>
        public int EndSeason;
        /// <summary>Dynasty: the house this character belongs to (the founding character's id), or -1.</summary>
        public int HouseId = -1;
        /// <summary>The house member this character is heir to, or -1.</summary>
        public int HeirOf = -1;
        /// <summary>The faction this character leads (World.Groups id), or -1 (M4).</summary>
        public int FactionGroup = -1;
        /// <summary>Ideas this character holds (M6), sorted; and the one they founded, or -1.</summary>
        public List<int> Ideas = new List<int>();
        public int FoundedIdea = -1;
        public CharacterRole Role = CharacterRole.Rebel;

        public bool Alive { get { return Status == CharacterStatus.Active || Status == CharacterStatus.Imprisoned; } }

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
