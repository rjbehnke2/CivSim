using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;

namespace CivSim.Core.Promotion
{
    /// <summary>Forces one axis into the tail (|z| >= MinAbsZ, on the given side) using exact Gaussian conditioning.
    /// The "escape hatch" for extreme triggers that would otherwise need huge candidate pools.</summary>
    public struct AxisPin
    {
        public int Axis;
        public int Sign;        // +1 upper tail, -1 lower tail
        public double MinAbsZ;
    }

    /// <summary>What a trigger wants. All arrays are optional (null = neutral).</summary>
    public sealed class PromotionProfile
    {
        public double[] AxisWeights;   // per axis; score += w * z(effective axis)
        public double[] SkillWeights;  // per skill; score += w * z(skill)
        public double[] TraitTilts;    // per trait multiplier on draw probability (default 1)
        public AxisPin? Pin;

        public static PromotionProfile Neutral() { return new PromotionProfile(); }

        public static PromotionProfile Zeros(WorldDefs d)
        {
            return new PromotionProfile
            {
                AxisWeights = new double[d.Axes.Length],
                SkillWeights = new double[d.Skills.Length],
                TraitTilts = Ones(d.Traits.Length),
            };
        }

        private static double[] Ones(int n) { var a = new double[n]; for (int i = 0; i < n; i++) a[i] = 1.0; return a; }
    }

    public sealed class PromotionRequest
    {
        public CohortKey CohortKey;
        public ulong CauseEventId;
        public int Season;           // absolute season index (4 per year)
        public int CharacterId;      // allocated by the caller
        /// <summary>Lower = closer to the ideal archetype, higher = closer to a random cohort member.</summary>
        public double Temperature = 1.0;
        public int Candidates = 32;
        public PromotionProfile Profile = PromotionProfile.Neutral();
        /// <summary>Heir promotion (M3): when set, the chosen person's base axes are pulled toward these (a house founder's),
        /// in cohort-relative z: z = Heritability * z_founder + sqrt(1 - Heritability^2) * z_drawn. Null = no pull.</summary>
        public double[] InheritAxes;
        public double Heritability;
        /// <summary>Only people of these ages (rules 4: Offices), as far as the cohort's band has them; both 0: any.</summary>
        public int MinAge, MaxAge;
        /// <summary>The season this very person was born (rules 4: a notable's child rises), or none.</summary>
        public int? Born;
    }
}
