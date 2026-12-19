using System;
using CivSim.Core.Rng;

namespace CivSim.Core.Cohorts
{
    public static class AgeBands
    {
        public const int Width = 10;
        public static int Min(int band) { return band * Width; }
        public static int Max(int band) { return band * Width + Width - 1; }
    }

    public readonly struct CohortKey : IEquatable<CohortKey>
    {
        public readonly int Settlement, AgeBand, Occupation, Culture, Faith;

        public CohortKey(int settlement, int ageBand, int occupation, int culture, int faith)
        {
            Settlement = settlement; AgeBand = ageBand; Occupation = occupation; Culture = culture; Faith = faith;
        }

        /// <summary>Stable across runs and platforms (unlike string/object hash codes). Used for seeding.</summary>
        public ulong StableHash()
        {
            ulong h = SeedMix.SplitMix64((ulong)(uint)Settlement);
            h = SeedMix.Combine(h, (ulong)(uint)AgeBand);
            h = SeedMix.Combine(h, (ulong)(uint)Occupation);
            h = SeedMix.Combine(h, (ulong)(uint)Culture);
            h = SeedMix.Combine(h, (ulong)(uint)Faith);
            return h;
        }

        public bool Equals(CohortKey o)
        {
            return Settlement == o.Settlement && AgeBand == o.AgeBand && Occupation == o.Occupation
                && Culture == o.Culture && Faith == o.Faith;
        }
        public override bool Equals(object obj) { return obj is CohortKey k && Equals(k); }
        public override int GetHashCode() { return unchecked((int)StableHash()); }
        public override string ToString()
        {
            return "Cohort(settlement=" + Settlement + ", age=" + AgeBand + ", occ=" + Occupation
                + ", culture=" + Culture + ", faith=" + Faith + ")";
        }
    }
}
