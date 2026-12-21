using System.Collections.Generic;

namespace CivSim.Core.Simulation
{
    public enum IdeaKind { Belief, Custom }

    /// <summary>
    /// A belief or custom (M6, DESIGN 4.7). Holders behave as if their personality axes were shifted by Effects (in std
    /// units): the shift changes riot temperament, how fast anger fades, charity in food trade, and openness to other
    /// ideas, but not the stored personality statistics. Beliefs are exclusive; customs combine freely.
    /// </summary>
    public sealed class Idea
    {
        public int Id;
        public IdeaKind Kind;
        public string Name;
        public double[] Effects;
        /// <summary>Multiplies the spread rate (log-normal, so most ideas are weak and a few catch on).</summary>
        public double Appeal;
        /// <summary>The founding character, or -1 for a variant that arose as the idea spread.</summary>
        public int FounderId = -1;
        public int OriginSettlement;
        /// <summary>One parent for a schism or variant, two for syncretism, none for a new idea.</summary>
        public readonly List<int> Parents = new List<int>();
        public int FoundedSeason;
        public ulong FoundedEvent;
        public long Holders, PeakHolders;
        public int PeakSettlements;
        public bool Extinct;
        /// <summary>Standing temples of this faith (M7); a belief with any is a religion. Its holy site (a settlement id,
        /// fixed when its first temple is founded) draws pilgrims.</summary>
        public int Temples, HolySite;
        public int ExtinctSeason;

        public bool IsBelief { get { return Kind == IdeaKind.Belief; } }
        /// <summary>A local variant (one parent, no founder).</summary>
        public bool IsVariant { get { return FounderId < 0 && Parents.Count == 1; } }
    }
}
