using System;

namespace CivSim.Core.Simulation
{
    /// <summary>The lives of notable people under the realism rules (DESIGN 6.41): ages in office (Offices) and named
    /// children (Families).</summary>
    public sealed partial class SimParams
    {
        /// <summary>The ages between which people come to each office, by CharacterRole: rebel (only those the player
        /// raises; riots draw by anger as ever), priest, prophet, ruler of a new house, general, merchant, governor,
        /// landowner, scholar. A role beyond
        /// the arrays' end has no range of its own.</summary>
        public int[] OfficeAgeMin = { 18, 35, 25, 30, 30, 28, 35, 30, 30 }, OfficeAgeMax = { 59, 60, 55, 55, 50, 55, 60, 65, 65 };
        /// <summary>An heir of the house who is nobody's named child (a sibling, a nephew) is of these ages.</summary>
        public int KinAgeMin = 18, KinAgeMax = 50;

        /// <summary>A couple's chance of a named child each season while the younger is between BirthAgeMin and
        /// BirthAgeFull; it falls to nothing at BirthAgeEnd. The elder is at most BirthElderMax, births are at least
        /// BirthGapSeasons apart, and nobody has more than ChildrenMax.</summary>
        public double BirthChance = 0.09;
        public int BirthAgeMin = 17, BirthAgeFull = 34, BirthAgeEnd = 44, BirthElderMax = 60, BirthGapSeasons = 5, ChildrenMax = 8;
        /// <summary>From this age a child may rise as heir; until then they live where their parent lives.</summary>
        public int GrownAge = 16;

        private void ValidatePeople()
        {
            if (OfficeAgeMin.Length != OfficeAgeMax.Length) throw new ArgumentException("OfficeAgeMin and OfficeAgeMax must be as long as each other.");
            for (int i = 0; i < OfficeAgeMin.Length; i++) if (OfficeAgeMin[i] < 0 || OfficeAgeMax[i] < OfficeAgeMin[i]) throw new ArgumentException("An office's ages must run from low to high.");
            if (KinAgeMin < 0 || KinAgeMax < KinAgeMin) throw new ArgumentException("KinAgeMin must not be above KinAgeMax.");
            if (BirthAgeEnd <= BirthAgeFull) throw new ArgumentException("BirthAgeEnd must be above BirthAgeFull.");
        }
    }
}
