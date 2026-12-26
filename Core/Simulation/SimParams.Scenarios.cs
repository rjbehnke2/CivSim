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
        /// settlements within ScenarioUniteYears; it is lost if the polity ends.
        /// From rules 5 (World.UniteHeld) it must hold the share for ScenarioUniteHoldYears in a row, all that time with no
        /// larger realm: of 186 worlds with no player 28% were won so, against 34% for reaching it on one spring.</summary>
        public int ScenarioUniteYears = 150, ScenarioUniteHoldYears = 10;
        public double ScenarioUniteShare = 0.3; // M14 playtest: the largest realm's peak share is p50 0.12, p90 0.28 (was 0.6: never won)

        // ---- regions (M17: No dark age, Peace in our time, Feed them all) ----
        /// <summary>A regional scenario's towns, fixed when it starts: a realm's living members (a realm needs at least
        /// ScenarioRegionMin of them to be chosen), or, with none, a town and those within ScenarioRegionLinks links.</summary>
        public int ScenarioRegionMin = 3, ScenarioRegionLinks = 2;

        // ---- No dark age ----
        /// <summary>For ScenarioDarkYears, the region's towns between them may not forget ScenarioDarkLostTechs
        /// techniques they knew (known by none of its towns any more), and fewer than ScenarioDarkTownShare of its towns
        /// may each lose a technique they knew (an abandoned town counts as having lost). M17: the world-wide version
        /// could not be lost (no technique was ever lost world-wide in the M14 playtest).</summary>
        public int ScenarioDarkYears = 200; // M17 playtest (24 seeds): no player wins 71%, the greedy bot 54% (at 100 years and 0.5, 100%)
        public double ScenarioDarkLostTechs = 1, ScenarioDarkTownShare = 0.2;

        // ---- The great city ----
        /// <summary>The largest settlement must reach ScenarioCityGrowth x its people at the start (at least
        /// ScenarioCityMin, rounded up to a thousand) within ScenarioCityYears; lost if it is abandoned.</summary>
        public int ScenarioCityYears = 100;
        public double ScenarioCityGrowth = 1.45; // M14 playtest: peak growth p50 1.17, p90 1.44
        public long ScenarioCityMin = 20_000;

        // ---- Peace in our time ----
        /// <summary>At most ScenarioPeaceWars wars may begin in ScenarioPeaceYears that are fought by a realm holding one
        /// of the region's towns (M17; was anywhere); one more loses.</summary>
        public int ScenarioPeaceYears = 100, ScenarioPeaceWars = 0; // M17 playtest, the region: no player wins 33% (at 60 years, 67%)

        // ---- A dynasty ----
        /// <summary>The house ruling the largest ruled polity must still hold a throne after ScenarioDynastyGenerations x
        /// ScenarioGenerationYears; lost the moment it holds none. M17: if no house rules when it starts, it waits up to
        /// ScenarioDynastyWaitYears for one to take a throne (0: unavailable, as before); the span starts then.</summary>
        public int ScenarioDynastyWaitYears = 40;
        public int ScenarioDynastyGenerations = 7 /* M14 playtest: was 4, held all 100 years in most games */, ScenarioGenerationYears = 25;

        // ---- Feed them all ----
        /// <summary>Over ScenarioFeedYears, famines per settlement-century in the region's towns (M17; was the world)
        /// must stay at or below ScenarioFeedRate (the world's usual rate is about 1.3), counted over the settlement-years
        /// lived (projected to the end from the towns standing); it is lost early once the famines exceed what that rate
        /// allows over the whole span, and progress loses up to half as the famines approach that allowance. The region
        /// is the realm with the most famines per town over the past ScenarioFeedLookYears.</summary>
        public int ScenarioFeedLookYears = 30;
        public int ScenarioFeedYears = 100;
        public double ScenarioFeedRate = 0.5; // M17 playtest, the region: famines per town-century p25 0.63, p50 1.53; no player wins 25%, greedy 75%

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
