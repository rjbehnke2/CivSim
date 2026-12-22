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
        public double ScenarioUniteShare = 0.3; // M14 playtest: the largest realm's peak share is p50 0.12, p90 0.28 (was 0.6: never won)

        // ---- No dark age ----
        /// <summary>For ScenarioDarkYears, no technique known somewhere may vanish from the whole world, and the mean
        /// number of techniques known per settlement may not fall more than ScenarioDarkFall below its peak.</summary>
        public int ScenarioDarkYears = 100;
        public double ScenarioDarkFall = 0.0125; // M14 playtest: learning's deepest fall is p50 0.012, p90 0.034 (was 0.2: always won)

        // ---- The great city ----
        /// <summary>The largest settlement must reach ScenarioCityGrowth x its people at the start (at least
        /// ScenarioCityMin, rounded up to a thousand) within ScenarioCityYears; lost if it is abandoned.</summary>
        public int ScenarioCityYears = 100;
        public double ScenarioCityGrowth = 1.45; // M14 playtest: peak growth p50 1.17, p90 1.44
        public long ScenarioCityMin = 20_000;

        // ---- Peace in our time ----
        /// <summary>At most ScenarioPeaceWars wars may begin anywhere in ScenarioPeaceYears; one more loses.</summary>
        public int ScenarioPeaceYears = 60, ScenarioPeaceWars = 0; // M14 playtest: wars in 60 years p50 1, p75 3 (was 2)

        // ---- A dynasty ----
        /// <summary>The house ruling the largest ruled polity must still hold a throne after ScenarioDynastyGenerations x
        /// ScenarioGenerationYears; lost the moment it holds none.</summary>
        public int ScenarioDynastyGenerations = 7 /* M14 playtest: was 4, held all 100 years in most games */, ScenarioGenerationYears = 25;

        // ---- Feed them all ----
        /// <summary>Over ScenarioFeedYears, famines per settlement-century must stay at or below ScenarioFeedRate (the
        /// world's usual rate is about 1.3), counted over the settlement-years lived (projected to the end from the
        /// settlements standing); it is lost early once the famines exceed what that rate allows over the whole span,
        /// and progress loses up to half as the famines approach that allowance.</summary>
        public int ScenarioFeedYears = 100;
        public double ScenarioFeedRate = 0.7; // M14 playtest: famines per settlement-century p25 0.81, p50 1.33

        // ---- the storyteller ----
        /// <summary>Its own pool: refilled each spring by StorytellerRate[mode] (Off, Calm, Drama, Chaos), up to
        /// StorytellerMax; it intervenes at most once every StorytellerYears[mode] years, trying at most StorytellerTries
        /// plans a spring (the next one when a lever turns out impossible).</summary>
        public double[] StorytellerRate = { 0, 5, 10, 10 }; // M14 playtest: Drama was pool-bound at 6
        public int[] StorytellerYears = { 0, 2, 2, 1 };
        public double StorytellerMax = 60;
        public int StorytellerTries = 3;
        /// <summary>Calm: ease a plague seen within StorytellerPlagueSeasons (or one on its way); good years where food
        /// satisfaction is below StorytellerHunger or a famine is open; enrich soil below StorytellerSoil.</summary>
        public int StorytellerPlagueSeasons = 1; // M14 playtest: at 4 Calm was nearly all plague-easing after the fact
        public double StorytellerHunger = 0.9, StorytellerSoil = 0.9; // M14 playtest: soil p05 is 0.86, so 0.6 never fired
        /// <summary>Drama: a whisper between notables whose opinion of each other is at or below -StorytellerRivalry; a
        /// vision for an unambitious notable of ambition z at least StorytellerAmbitious and standing at least
        /// StorytellerStanding; a drought on a proud polity (legitimacy at least StorytellerProud, StorytellerProudMembers
        /// members or more) when the world's climate isn't already poor (above -0.5).</summary>
        public double StorytellerRivalry = 0.5 /* M14 playtest: was 0.3, whispers 83% of Drama */, StorytellerAmbitious = 1.0, StorytellerStanding = 0.3, StorytellerProud = 0.55; // M14 playtest: legitimacy p95 is 0.62
        public int StorytellerProudMembers = 3;
        /// <summary>Chaos: the chance it acts in a spring it may, and the strength range of its levers.</summary>
        public double StorytellerChaosRate = 0.6, StorytellerChaosMin = 0.3, StorytellerChaosMax = 0.9;
    }
}
