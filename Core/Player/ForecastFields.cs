namespace CivSim.Core.Player
{
    /// <summary>M15: what a chance is measured against. ChanceWithout (0..1) is the chance of the same thing as things
    /// stand, without the lever (Provoke: a war between the two realms within ProvokeMemoryYears; -1 = not given), so
    /// Chance - ChanceWithout is what the lever adds.</summary>
    public sealed partial class Forecast
    {
        public double ChanceWithout = -1;
    }
}
