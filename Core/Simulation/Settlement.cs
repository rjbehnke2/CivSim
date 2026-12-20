using System.Collections.Generic;
using CivSim.Core.Cohorts;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// A place and its people: one cohort per age band (single occupation, culture and faith for now), sharing one
    /// event history. Settlements are independent in M2b (no graph, migration or trade).
    /// </summary>
    public sealed class Settlement
    {
        public int Id;
        /// <summary>Food per year at saturating labor (the land's carrying capacity).</summary>
        public double Land;
        public double ClimateVolatility;
        /// <summary>Local AR(1) climate state in standard units, updated each spring.</summary>
        public double ClimateState;
        /// <summary>The climate the harvest sees, in standard units: the shared world state and the local state mixed
        /// by SimParams.ClimateShared. Updated each spring.</summary>
        public double Climate;
        /// <summary>Pandemic outbreaks scheduled to reach this settlement.</summary>
        public readonly List<PendingOutbreak> PendingOutbreaks = new List<PendingOutbreak>();
        public double RaidRate;

        public double FoodStores;
        /// <summary>0..1; 1 = secure. Hit by raids, recovers over time.</summary>
        public double Safety = 1.0;
        /// <summary>Smoothed harvest / annual need (drives the preventive check on fertility).</summary>
        public double Prosperity = 1.3;
        /// <summary>Fraction of food need met last season.</summary>
        public double FoodSatisfaction = 1.0;

        public CohortHistory History;
        /// <summary>Index = age band.</summary>
        public Cohort[] Cohorts;

        /// <summary>The ongoing famine, if any.</summary>
        public WorldEvent OpenFamine;
        public int LastRiotSeason = int.MinValue / 2;
        /// <summary>Recent chronicle events here, for riot causes (pruned to the cause window).</summary>
        public readonly List<WorldEvent> Recent = new List<WorldEvent>();
        /// <summary>Living notables here (active or imprisoned), in promotion order.</summary>
        public readonly List<Characters.Character> Notables = new List<Characters.Character>();
        /// <summary>Remembered houses of former leaders (M3 lazy heirs), oldest first.</summary>
        public readonly List<House> Houses = new List<House>();

        public long Population
        {
            get { long n = 0; foreach (var c in Cohorts) n += c.Count; return n; }
        }
    }

    /// <summary>A remembered leader whose heirs may rise later (Q-D8, lazy heirs). One entry per house, updated when a
    /// later member ends.</summary>
    public sealed class House
    {
        /// <summary>The founding character's id.</summary>
        public int Id;
        /// <summary>The most recent member who ended (died or returned).</summary>
        public int LastMember;
        public int Season;
        public double[] BaseAxes;
        public double PeakStanding;
    }

    /// <summary>A pandemic's arrival at one settlement.</summary>
    public struct PendingOutbreak
    {
        public int Season;
        public double Severity;
        public ulong Cause;
    }
}
