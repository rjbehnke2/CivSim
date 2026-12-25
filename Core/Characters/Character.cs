using System.Collections.Generic;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;

namespace CivSim.Core.Characters
{
    /// <summary>Where a notable is in their life (M3). Returned = folded back into their cohort (demoted).</summary>
    public enum CharacterStatus { Active, Imprisoned, Returned, Dead }

    /// <summary>How a notable rose (M7): riot leaders, high priests of a temple, or prophets raised by a crisis. Only
    /// rebels lead riots and movements. Rulers (M9) head chiefdoms; a rebel or general who takes power becomes one. Generals (M10) rise in war.
    /// Governors, landowners and scholars are the local figures (LocalFigures).</summary>
    public enum CharacterRole { Rebel, Priest, Prophet, Ruler, General, Merchant, Governor, Landowner, Scholar }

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

        // ---- Mind (M12) ----
        /// <summary>Needs (Need order, 0 unmet .. 1 met) and mood (-1 miserable .. 1 content), updated each spring.</summary>
        public double[] Needs = { 0.5, 0.5, 0.5, 0.5 };
        public double Mood;
        /// <summary>Life goal, its target (a polity, character or settlement id by kind; 0 = none), when and why it was
        /// taken up (event), progress (0..1) and outcome (0 pursuing, 1 achieved, -1 failed or given up).</summary>
        public AmbitionKind Ambition;
        public int AmbitionTarget, AmbitionSince, AmbitionOutcome;
        /// <summary>What AmbitionTarget names: a polity (Power, Revenge on a polity), a character (Revenge on a person); for
        /// Faith it is an idea id and for Protect a settlement id (kind left at Polity).</summary>
        public GrudgeTarget AmbitionTargetKind;
        public ulong AmbitionEvent;
        public double AmbitionProgress;
        /// <summary>Where the goal started (Wealth: the fortune to multiply; Faith: towns the faith already led).</summary>
        public double AmbitionBase;
        /// <summary>Personal fortune (goods), apart from the settlement's.</summary>
        public double Wealth;
        /// <summary>Old wrongs remembered, strongest first is not guaranteed; at most a few.</summary>
        public readonly List<Grudge> Grudges = new List<Grudge>();
        /// <summary>Ties to other characters (lazy), sorted by the other's id. Use RelationSystem to read and change them.</summary>
        public readonly List<Relation> Relations = new List<Relation>();
        /// <summary>Patron (character id or -1), spouse (-1), clients (ids), and the last season a decision was taken.</summary>
        public int PatronId = -1, SpouseId = -1;
        public readonly List<int> Clients = new List<int>();
        public int LastDecisionSeason = int.MinValue / 2, Decisions;
        /// <summary>The child this notable was (World.Children id), if they grew up on the record; else 0 (rules 4).</summary>
        public int ChildId;
        /// <summary>When their latest child was born, and how many they have had.</summary>
        public int LastBirth = int.MinValue / 2, Children;

        /// <summary>Whole years lived at a season: what the stories tell. AgeYears, which the rules use, goes up every spring
        /// and so may be a year ahead (never print it).</summary>
        public int AgeAt(int season) { return (season - BirthSeason) / 4; }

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

        /// <summary>EffectiveAxes(defs)[axis] without the array (M16 performance): the same additions in the same order.</summary>
        public double EffectiveAxis(WorldDefs defs, int axis)
        {
            double e = BaseAxes[axis];
            for (int k = 0; k < Traits.Length; k++) e += defs.Traits[Traits[k]].AxisModifier[axis];
            return e;
        }
    }
}
