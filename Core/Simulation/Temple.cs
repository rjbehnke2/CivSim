namespace CivSim.Core.Simulation
{
    /// <summary>
    /// A religious institution (M7): a faith's temple and priesthood in one settlement. A belief with at least one
    /// temple is a religion. The temple collects a tithe of food, gives it back in hard times, and lends the
    /// settlement's order its authority; its high priest is a notable.
    /// </summary>
    public sealed class Temple
    {
        public int Id;
        /// <summary>The belief (idea id) this temple serves.</summary>
        public int Faith;
        public int Settlement;
        public int FoundedSeason;
        public ulong FoundedEvent;
        /// <summary>Food in the temple's stores (tithes, given out as relief).</summary>
        public double Food;
        /// <summary>0..1: grows toward the faith's share of the settlement while the temple stands.</summary>
        public double Authority;
        /// <summary>The current high priest (character id), or -1.</summary>
        public int HighPriest = -1;
        public double ReliefGiven;
        public bool Closed;
        public int ClosedSeason;
    }
}
