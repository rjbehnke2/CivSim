namespace CivSim.Core.Simulation
{
    /// <summary>Player parameters (M13, section 6.24): influence and what levers cost (PlayerSystem).</summary>
    public sealed partial class SimParams
    {
        /// <summary>Influence at the start, the most it can hold, and how much returns each year.</summary>
        public double PlayerInfluenceStart = 30, PlayerInfluenceMax = 100, PlayerInfluenceRate = 9; // M14 playtest: 6 left greedy play moving no outcome but City's
        /// <summary>Cost: x (1 + PlayerRadiusCost x radius) x years^PlayerYearsPower x (1 + PlayerBlatant x (1 - subtlety)).</summary>
        public double PlayerRadiusCost = 0.8 /* M14 playtest: was 1.5 */, PlayerYearsPower = 0.8, PlayerBlatant = 1.5;
        /// <summary>People levers: a vision lifts mood by VisionMood x strength; a whisper's grudge is WhisperGrudge x
        /// (0.5 + strength) and, against a person, opinion falls WhisperOpinion x strength; an inspiration adds
        /// InspirePreach x strength to preaching at home; a raised person starts at standing RaiseStanding x (0.5 + strength).</summary>
        public double VisionMood = 0.3, WhisperGrudge = 0.5, WhisperOpinion = 0.6, InspirePreach = 1, RaiseStanding = 0.3;
    }
}
