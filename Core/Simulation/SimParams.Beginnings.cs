namespace CivSim.Core.Simulation
{
    /// <summary>How a new world begins (Beginnings, DESIGN 6.41): what some of its towns have known, believed and belonged
    /// to since before memory. Under rules 4 only; all 0 begins blank, as before.</summary>
    public sealed partial class SimParams
    {
        /// <summary>Cradles of each common technique (pottery, the plough) per starting town, times 0.5 to 1.5 by luck; and
        /// the chance that any other simple technique (tier 1) has one cradle.</summary>
        public double StartCradles = 0.05, StartOtherTech = 0.25;
        /// <summary>What a cradle knows or a holy town believes has reached each neighbouring town with this chance, and
        /// that town's neighbours with its square.</summary>
        public double StartReach = 0.5;
        /// <summary>Old faiths, and old realms, per starting town, times 0.5 to 1.5 by luck. A realm has one to
        /// StartRealmTowns towns, mostly one or two, and StartCouncils of those with two or more are leagues. More or
        /// larger ones get so long a start that a few empires hold half the world by year 260.</summary>
        public double StartFaiths = 0.05, StartRealms = 0.04, StartCouncils = 0.3;
        public int StartRealmTowns = 4;
    }
}
