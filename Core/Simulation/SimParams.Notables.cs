namespace CivSim.Core.Simulation
{
    /// <summary>Who is notable, and how new faiths come by their pull (realism, DESIGN 6.41).</summary>
    public sealed partial class SimParams
    {
        /// <summary>A variant or a blend takes its parents' appeal to this power, times its own luck, so its pull falls
        /// back toward an ordinary idea's (1). At 1 (the rule before) nothing pulled it back: only faiths that spread
        /// have children, so appeal climbed for ever, to 20-30 in old worlds; there every faith converts at the 0.9 a
        /// year ceiling whatever its share, a town's faiths level out, none leads it and its temple closes.</summary>
        public double AppealKeep = 0.5;
    }
}
