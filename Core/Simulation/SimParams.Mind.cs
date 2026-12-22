namespace CivSim.Core.Simulation
{
    /// <summary>Character AI parameters (M12, section 6.23): needs, mood, ambitions, memory and the decision budget
    /// (MindSystem), and how characters' pressure reaches the other systems.</summary>
    public sealed partial class SimParams
    {
        public bool MindEnabled = true;

        // ---- decisions ----
        /// <summary>Decisions a year for the whole world (budget); a notable decides at most once every DecisionYears.</summary>
        public int DecisionBudget = 12, DecisionYears = 2;
        /// <summary>Utility noise (std of a Gaussian added to each action's score) and the score an action must pass.</summary>
        public double DecisionNoise = 0.3, DecisionBar = 0.5;
        /// <summary>Fit weights: personality (per z), traits, ambition fit, unmet needs, mood, and risk x caution.</summary>
        public double MotiveAxis = 0.3, MotiveTrait = 0.3, MotiveAmbition = 1, MotiveNeed = 1, MotiveMood = 1, MotiveRisk = 1;

        /// <summary>Pressure on other systems: a plot raises the coup bar by PlotLegitimacy x plot and the coup chance
        /// by PlotCoupRate x plot; urging war multiplies the declaration rate by 1 + WarUrgeWeight x urge; a pressed law
        /// passes at LawUrgeBar; preaching adds PreachExposure x strength to an idea's exposure.</summary>
        public double PlotLegitimacy = 0.2, PlotCoupRate = 2, WarUrgeWeight = 2, LawUrgeBar = 0.5, PreachExposure = 0.05;

        // ---- wealth ----
        /// <summary>Personal income a year: WealthIncome x (0.2 + standing) x town goods per head (capped at
        /// WealthGoodsCap) x role; WealthDecay of wealth is spent each year.</summary>
        public double WealthIncome = 1, WealthGoodsCap = 3, WealthDecay = 0.05;

        // ---- needs and mood ----
        /// <summary>Safety is 1 minus these weights x the town's raid, famine and plague memories, war (doubled at the
        /// front), and a rival's hatred (-opinion).</summary>
        public double SafetyRaid = 0.6, SafetyFamine = 0.4, SafetyPlague = 0.4, SafetyWar = 0.2, SafetyRival = 0.3;
        /// <summary>Wealth need met at WealthRef x want (half met); status met at standing StatusRef x want.</summary>
        public double WealthRef = 10, StatusRef = 0.5;
        /// <summary>Belonging: a base, sharing the town's faith (lost and reversed under a zealous temple for an
        /// unbeliever), a house, a spouse, friends and patrons (two or more for the full share).</summary>
        public double BelongBase = 0.2, BelongFaith = 0.3, BelongHouse = 0.15, BelongSpouse = 0.15, BelongFriends = 0.2;
        /// <summary>Mood moves this share of the way to its target each year; temperament shifts the target (kind +,
        /// defiant -); grudges darken it (x strength); an ambition achieved lifts it (failed or given up lowers it).</summary>
        public double MoodSmoothing = 0.4, MoodTemper = 0.15, GrudgeMood = 0.3, AchievedMood = 0.4;

        // ---- memory ----
        /// <summary>Grudge strengths: from the formative backstory (x severity), a town conquered (its notables; half for
        /// the losing polity's rulers and generals), a suppression (against the polity and its ruler), a raid of at least
        /// RaidGrudgeSeverity (x severity, against the band), kin killed by a person. Grudges fade GrudgeDecay a year.</summary>
        public double BackstoryGrudge = 0.5, ConquestGrudge = 0.7, SuppressionGrudge = 0.7, RaidGrudge = 0.5, RaidGrudgeSeverity = 0.3, KinGrudge = 0.9, GrudgeDecay = 0.06;

        // ---- ambitions ----
        /// <summary>Yearly chance of taking up an ambition (x more for the ambitious), the age after which none are taken
        /// up, and the rest after an outcome.</summary>
        public double AmbitionRate = 0.1;
        public int AmbitionMaxAge = 65, AmbitionRestYears = 10;
        /// <summary>A grudge strong enough to become a Revenge ambition.</summary>
        public double RevengeGrudge = 0.3;
        /// <summary>Goals: power progress against standing PowerStanding; wealth at max(WealthGoal, WealthGoalGrowth x
        /// fortune when taken up); faith leading FaithSpread more towns; glory at peak standing GloryStanding; protect for
        /// ProtectYears.</summary>
        public double PowerStanding = 0.8, WealthGoal = 40, WealthGoalGrowth = 3, GloryStanding = 0.75;
        public int FaithSpread = 2;
        public int ProtectYears = 25;
        /// <summary>After AmbitionPatienceYears a goal may be given up: GiveUpRate x (1 - progress) a year.</summary>
        public int AmbitionPatienceYears = 20;
        public double GiveUpRate = 0.1;
    }
}
