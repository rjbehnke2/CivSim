namespace CivSim.Core.Simulation
{
    /// <summary>Scenarios parameters (M13, section 6.24): goals and their score (Scenarios), and the storyteller's
    /// rules (Storyteller).</summary>
    public sealed partial class SimParams
    {
        // ---- scoring (every scenario) ----
        /// <summary>Score = ScenarioGoalPoints x progress + ScenarioThriftPoints x progress x thrift, where progress is
        /// 0..1 and thrift is the share of the influence the player had during the scenario (influence at the start +
        /// PlayerInfluenceRate a year) left unspent. The storyteller's own pool never counts.</summary>
        public double ScenarioGoalPoints = 80, ScenarioThriftPoints = 20;

        // ---- Keep the flame ----
        /// <summary>The faith must still be held after ScenarioFlameYears and be the majority faith of at least
        /// ScenarioFlameTowns settlements; it is lost at once if the faith dies out.</summary>
        public int ScenarioFlameYears = 100, ScenarioFlameTowns = 3;

        // ---- One land ----
        /// <summary>The chosen polity (the largest when the scenario starts) must hold ScenarioUniteShare of the living
        /// settlements within ScenarioUniteYears; it is lost if the polity ends.</summary>
        public int ScenarioUniteYears = 150;
        public double ScenarioUniteShare = 0.6;

        // ---- No dark age ----
        /// <summary>For ScenarioDarkYears, no technique known somewhere may vanish from the whole world, and the mean
        /// number of techniques known per settlement may not fall more than ScenarioDarkFall below its peak.</summary>
        public int ScenarioDarkYears = 100;
        public double ScenarioDarkFall = 0.2;

        // ---- The great city ----
        /// <summary>The largest settlement must reach ScenarioCityGrowth x its people at the start (at least
        /// ScenarioCityMin, rounded up to a thousand) within ScenarioCityYears; lost if it is abandoned.</summary>
        public int ScenarioCityYears = 100;
        public double ScenarioCityGrowth = 1.5;
        public long ScenarioCityMin = 20_000;

        // ---- Peace in our time ----
        /// <summary>At most ScenarioPeaceWars wars may begin anywhere in ScenarioPeaceYears; one more loses.</summary>
        public int ScenarioPeaceYears = 60, ScenarioPeaceWars = 2;

        // ---- A dynasty ----
        /// <summary>The house ruling the largest ruled polity must still hold a throne after ScenarioDynastyGenerations x
        /// ScenarioGenerationYears; lost the moment it holds none.</summary>
        public int ScenarioDynastyGenerations = 4, ScenarioGenerationYears = 25;

        // ---- Feed them all ----
        /// <summary>Over ScenarioFeedYears, famines per settlement-century must stay at or below ScenarioFeedRate (the
        /// world's usual rate is about 1.3), counted over the settlement-years lived (projected to the end from the
        /// settlements standing); it is lost early once the famines exceed what that rate allows over the whole span,
        /// and progress loses up to half as the famines approach that allowance.</summary>
        public int ScenarioFeedYears = 100;
        public double ScenarioFeedRate = 0.8;

        // ---- the storyteller ----
        /// <summary>Its own pool: refilled each spring by StorytellerRate[mode] (Off, Calm, Drama, Chaos), up to
        /// StorytellerMax; it intervenes at most once every StorytellerYears[mode] years, trying at most StorytellerTries
        /// plans a spring (the next one when a lever turns out impossible).</summary>
        public double[] StorytellerRate = { 0, 5, 6, 10 };
        public int[] StorytellerYears = { 0, 2, 3, 1 };
        public double StorytellerMax = 60;
        public int StorytellerTries = 3;
        /// <summary>Calm: ease a plague seen within StorytellerPlagueSeasons (or one on its way); good years where food
        /// satisfaction is below StorytellerHunger or a famine is open; enrich soil below StorytellerSoil.</summary>
        public int StorytellerPlagueSeasons = 4;
        public double StorytellerHunger = 0.9, StorytellerSoil = 0.6;
        /// <summary>Drama: a whisper between notables whose opinion of each other is at or below -StorytellerRivalry; a
        /// vision for an unambitious notable of ambition z at least StorytellerAmbitious and standing at least
        /// StorytellerStanding; a drought on a proud polity (legitimacy at least StorytellerProud, StorytellerProudMembers
        /// members or more) when the world's climate isn't already poor (above -0.5).</summary>
        public double StorytellerRivalry = 0.3, StorytellerAmbitious = 1.0, StorytellerStanding = 0.3, StorytellerProud = 0.7;
        public int StorytellerProudMembers = 3;
        /// <summary>Chaos: the chance it acts in a spring it may, and the strength range of its levers.</summary>
        public double StorytellerChaosRate = 0.6, StorytellerChaosMin = 0.3, StorytellerChaosMax = 0.9;
    }
}
