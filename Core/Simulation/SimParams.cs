using System;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// Every tunable of the M2b seasonal loop in one place. Values are first guesses meant to be tuned with
    /// Sim.Cli batch runs, not research. Per-band arrays are indexed by age band (10 years each; the last band is open).
    /// Rates marked "annual" are converted to per season inside the loop.
    /// </summary>
    public sealed partial class SimParams
    {
        // ---- World generation ----
        public int Settlements = 50;
        /// <summary>Mean settlement size. Each settlement gets PopulationPerSettlement x U(1 - SizeSpread, 1 + SizeSpread)
        /// people and land in proportion, so every settlement starts at the same land per person.</summary>
        public long PopulationPerSettlement = 20_000;
        public double SizeSpread = 0.2;
        /// <summary>Std of per-settlement personality offsets (cohort-z units), so settlements differ in temperament.</summary>
        public double CultureSpread = 0.3;
        /// <summary>Land (food per year at saturating labor) = starting population x this. 1.3 is about where the
        /// preventive check balances births and deaths, so settlements start near equilibrium instead of starving
        /// down or booming for the first decades.</summary>
        public double LandPerPerson = 1.3;
        /// <summary>Starting food stores in years of consumption, and starting smoothed harvest ratio: the steady-state
        /// values at the start of a year (measured over years 50-250 with default params).</summary>
        public double InitialStoresYears = 1.5, InitialProsperity = 1.25;
        /// <summary>Years of "prehistory" simulated before year 0, so the world starts in its steady state (the spread
        /// of settlements near and far from their limits) and the founding generation has a formative history.
        /// Prehistory events stay in the chronicle with negative seasons; nobody is promoted before year 0.</summary>
        public int BurnInYears = 60;
        public double[] InitialAxisStd = { 1, 1, 1, 1, 1, 1 };
        /// <summary>Each trait's share of the starting population, in WorldDefs.Traits order: one entry per trait. The
        /// default covers the 8 built-in traits; a data pack that adds traits lengthens it (DataPack.Params), and a world
        /// whose WorldDefs hold more traits than this has entries cannot be made.</summary>
        public double[] InitialTraitFreq = { 0.08, 0.03, 0.10, 0.12, 0.06, 0.10, 0.08, 0.10 }; // M16 data: sized by the traits, not fixed at 8

        // ---- Demography ----
        public int AgeBandCount = 10;
        public double[] MortalityAnnual = { 0.06, 0.008, 0.011, 0.014, 0.019, 0.028, 0.05, 0.10, 0.20, 0.35 };
        /// <summary>Annual births per person in the band (no sexes modeled), at full food.</summary>
        public double[] FertilityAnnual = { 0, 0.02, 0.21, 0.15, 0.03, 0, 0, 0, 0, 0 };
        /// <summary>Births scale with food satisfaction^FertilityFoodPower.</summary>
        public double FertilityFoodPower = 2.0;
        /// <summary>Preventive check (late marriage when land is scarce): fertility x clamp((r - Low) / (High - Low),
        /// Min, 1), where r is the smoothed ratio of harvest to annual need. Keeps population below the land's limit
        /// with a buffer, so not every bad harvest is a famine.</summary>
        public double PreventiveLow = 0.96, PreventiveHigh = 1.41, PreventiveMin = 0.2;
        /// <summary>Weight of the newest harvest in the smoothed ratio.</summary>
        public double ProsperitySmoothing = 0.3;

        // ---- Skills (newborns, then learning when aging into the next band) ----
        public double[] ChildSkillMean = { 0.3, 0.3, 0.2, 0.1, 0.1 };
        public double[] ChildSkillVar = { 0.1, 0.1, 0.05, 0.02, 0.02 };
        /// <summary>[band entered][skill]: mean skill gained on entering the band (negative = decline).</summary>
        public double[][] SkillGrowth =
        {
            new double[] { 0, 0, 0, 0, 0 },
            new[] { 2.5, 1.0, 0.8, 0.3, 0.2 },
            new[] { 3.0, 2.0, 2.2, 0.8, 0.8 },
            new[] { 1.0, 1.0, 0.5, 0.4, 0.8 },
            new[] { 0.5, 0.5, -0.3, 0.3, 0.6 },
            new[] { 0.0, 0.2, -0.8, 0.2, 0.4 },
            new[] { -0.8, -0.3, -1.2, 0.2, 0.2 },
            new[] { -1.5, -0.8, -1.2, 0.0, -0.3 },
            new[] { -1.5, -1.0, -0.8, -0.3, -0.5 },
            new[] { -1.0, -1.0, -0.5, -0.5, -0.5 },
        };
        /// <summary>[band entered][skill]: variance added on entering the band (individual differences in learning).</summary>
        public double[][] SkillGrowthVar =
        {
            new double[] { 0, 0, 0, 0, 0 },
            new[] { 1.5, 0.8, 0.6, 0.3, 0.2 },
            new[] { 3.0, 2.5, 2.5, 1.0, 0.8 },
            new[] { 1.0, 1.0, 0.5, 0.3, 0.6 },
            new[] { 0.5, 0.5, 0.2, 0.2, 0.4 },
            new[] { 0.2, 0.2, 0.2, 0.1, 0.2 },
            new double[] { 0, 0, 0, 0, 0 },
            new double[] { 0, 0, 0, 0, 0 },
            new double[] { 0, 0, 0, 0, 0 },
            new double[] { 0, 0, 0, 0, 0 },
        };

        // ---- Food (placeholder until the M5 economy) ----
        /// <summary>Share of a band's people who work the fields.</summary>
        public double[] LaborShare = { 0, 0.5, 1, 1, 1, 0.9, 0.5, 0.2, 0, 0 };
        /// <summary>Food eaten per person per year, relative to an adult.</summary>
        public double[] ConsumptionShare = { 0.6, 0.9, 1, 1, 1, 1, 0.9, 0.8, 0.8, 0.8 };
        /// <summary>Food per worker-year at the reference farming skill, before land saturation.</summary>
        public double BaseProductivity = 4.0;
        /// <summary>Productivity multiplier = ProductivityFloor + ProductivityPerSkill * mean farming skill of workers.</summary>
        public double ProductivityFloor = 0.4, ProductivityPerSkill = 0.1;
        /// <summary>Harvest happens once a year, in this season of the year (0 spring .. 3 winter).</summary>
        public int HarvestSeason = 2;
        /// <summary>Fraction of stores lost per season.</summary>
        public double Spoilage = 0.04;
        /// <summary>Climate: yearly AR(1) state, harvest x exp(vol * state - vol^2 / 2).</summary>
        public double ClimatePersistence = 0.4, ClimateVolatilityMin = 0.12, ClimateVolatilityMax = 0.28;
        /// <summary>Share of climate variance that is world-wide (one shared AR(1) state), so bad years hit many
        /// settlements at once and worlds get good and bad eras. 0 = every settlement on its own.</summary>
        public double ClimateShared = 0.5;

        // ---- Hunger, famine ----
        /// <summary>Extra per-season death probability at total starvation, times the band's vulnerability.</summary>
        public double HungerMortality = 0.10;
        public double HungerMortalityPower = 1.5;
        public double[] HungerVulnerability = { 1.5, 1.0, 0.8, 0.8, 0.9, 1.0, 1.3, 1.6, 2.0, 2.0 };
        /// <summary>A famine starts when food satisfaction falls below this, ends when it is back above FamineEnd.</summary>
        public double FamineStart = 0.8, FamineEnd = 0.95;
        /// <summary>Peak shortfall (1 - satisfaction) that counts as severity 1.</summary>
        public double FamineFullShortfall = 1.0;

        // ---- Plague ----
        /// <summary>Local outbreaks per settlement per season. Severity is heavy-tailed (Pareto):
        /// min(1, PlagueSeverityMin x u^(-1 / PlagueTailIndex)), so most outbreaks are modest and a few are catastrophic.
        /// Extra deaths in the season = PlagueMortality x severity x the band's vulnerability.</summary>
        public double PlagueRate = 0.003;
        public double PlagueSeverityMin = 0.1, PlagueTailIndex = 1.6;
        public double PlagueMortality = 0.5;
        /// <summary>Pandemics: a world-wide chance per season. Each settlement is reached with probability PandemicReach,
        /// after 0..PandemicSpreadSeasons-1 seasons, with severity = pandemic severity x U(0.5, 1).
        /// Pandemic severity ~ U(PandemicSeverityMin, 1).</summary>
        public double PandemicRate = 0.001, PandemicReach = 0.75, PandemicSeverityMin = 0.4;
        public int PandemicSpreadSeasons = 4;
        public double[] PlagueVulnerability = { 1.5, 0.8, 0.7, 0.8, 1.0, 1.2, 1.5, 2.0, 2.5, 2.5 };

        // ---- Raids (the safety need) ----
        /// <summary>Base per-season raid chance = RaidRate x U(1 - RaidRateSpread, 1 + RaidRateSpread) per settlement,
        /// scaled by (RaidLureFloor + min(stores per capita, RaidLureCap)): full granaries attract raiders.</summary>
        public double RaidRate = 0.012, RaidRateSpread = 0.5, RaidLureFloor = 0.5, RaidLureCap = 1.5;
        /// <summary>Defense = min(RaidDefenseMax, RaidDefensePerSkill x mean combat skill of fighters); severity x (1 - defense).</summary>
        public double RaidDefensePerSkill = 0.04, RaidDefenseMax = 0.6;
        public double RaidDeathRate = 0.02, RaidLoot = 0.5, RaidSafetyHit = 0.7;
        /// <summary>Raider bands are abstract outside parties; ids RaiderPartyBase .. +RaiderBands-1.</summary>
        public int RaiderBands = 20, RaiderPartyBase = 1000;
        /// <summary>Safety recovers toward 1 by this fraction of the gap per season.</summary>
        public double SafetyRecovery = 0.05;

        // ---- Grievance and riots ----
        public double GrievanceFromHunger = 0.6, GrievanceFromInsecurity = 0.15, GrievanceDecay = 0.08;
        public double[] GrievanceAgeFactor = { 0, 0.6, 1.2, 1.1, 1.0, 0.9, 0.8, 0.7, 0.6, 0.6 };
        /// <summary>Riots: when adult grievance exceeds the threshold, per-season chance =
        /// RiotRate x (g - threshold) / (1 - threshold) x exp(RiotTemperament x (adult aggression - adult patience)).</summary>
        public double RiotThreshold = 0.40, RiotRate = 0.5, RiotTemperament = 0.5;
        public int RiotCooldownSeasons = 8;
        /// <summary>A riot vents this fraction of every cohort's grievance.</summary>
        public double RiotRelief = 0.4;
        /// <summary>Events in the settlement within this many seasons are listed as a riot's causes.</summary>
        public int RiotCauseWindow = 8;
        /// <summary>If nothing falls in the cause window, a riot cites the most recent famine, plague, raid or
        /// suppression within this longer window (grievance lingers, longer in factions). Chronicle only.</summary>
        public int RiotMemoryWindow = 16;
        /// <summary>Adult bands considered for riots and rebel leaders (inclusive).</summary>
        public int AdultBandMin = 2, AdultBandMax = 5;

        // ---- Promotion ----
        /// <summary>The hard cap on living notables (DESIGN 4.10): no one rises past it, the state and the player included.
        /// The scaled budget and the promotion-storm caps are in SimParams.Budget.cs (M13).</summary>
        public int NotableBudget = 2000;
        public double RebelTemperature = 1.2;
        public int RebelCandidates = 32;

        // ---- Character lifecycle (M3) ----
        /// <summary>Standing: new leaders start at LeaderInitialStanding. Each season standing decays by StandingDecay
        /// and grows by StandingGain x max(0, (g - StandingGrievanceFloor) / (1 - floor)) x (1 - standing), where g is
        /// adult grievance. Leading a riot adds StandingRiotBoost x (1 - standing).</summary>
        public double LeaderInitialStanding = 0.5, StandingDecay = 0.03, StandingGain = 0.1, StandingGrievanceFloor = 0.25, StandingRiotBoost = 0.3;
        /// <summary>A leader whose standing stays below DemoteStanding for DemoteQuietYears returns to their cohort (Q-D2).</summary>
        public double DemoteStanding = 0.15;
        public int DemoteQuietYears = 5;
        /// <summary>The strongest active leader (standing S) lowers the riot threshold by LeaderThresholdDrop x S and
        /// multiplies the riot chance by 1 + LeaderRiotBoost x S. They lead the riot if S >= LeaderMinStanding.</summary>
        public double LeaderThresholdDrop = 0.1, LeaderRiotBoost = 1.0, LeaderMinStanding = 0.2;
        /// <summary>After each riot: suppression chance = SuppressionRate x (0.5 + S) x exp(SuppressionAggression x aggression z),
        /// capped at 0.95. Execution with probability ExecutionShare (a martyr: adult grievance += MartyrGrievance x (1 - g)),
        /// else prison for PrisonYearsMin..PrisonYearsMax years.</summary>
        public double SuppressionRate = 0.2, SuppressionAggression = 0.3, ExecutionShare = 0.35, MartyrGrievance = 0.15;
        public int PrisonYearsMin = 3, PrisonYearsMax = 12;
        /// <summary>Lazy heirs (Q-D8): a new leader is an heir with probability HeirChance when the settlement remembers a
        /// house (kept HouseMemoryYears after its last member ended), chosen in proportion to peak standing.</summary>
        public double HeirChance = 0.35, Heritability = 0.4;
        public int HouseMemoryYears = 100;

        // ---- Cohort groups (M4) ----
        /// <summary>A leader with standing >= FactionStanding founds a faction: FactionShare of each adult band's main
        /// cohort, drafted with the follower profile at FactionTemperature, grievance + FactionGrievanceBoost x (1 - g).
        /// Each spring a leader still above FactionStanding recruits FactionRecruitShare more per band, up to
        /// MaxFactionShare of the band.</summary>
        public double FactionStanding = 0.55, FactionShare = 0.06, FactionRecruitShare = 0.02, MaxFactionShare = 0.3;
        public double FactionTemperature = 1.0, FactionGrievanceBoost = 0.3;
        /// <summary>Per season, members return to the main cohort at FactionAttrition x (1 - standing) with an active
        /// leader, else FactionLeaderlessAttrition.</summary>
        public double FactionAttrition = 0.04, FactionLeaderlessAttrition = 0.08;
        /// <summary>Faction members count 1 + FactionMilitancy times in the riot grievance, and their grievance decays at
        /// FactionGrievanceDecay x the normal rate.</summary>
        public double FactionMilitancy = 1.0, FactionGrievanceDecay = 0.5;
        /// <summary>Non-main cohorts below MinCohortSize merge into the main cohort; a faction below MinFactionSize in
        /// total dissolves; statistical splits also merge back when within MergeDistance (largest axis-mean gap in pooled
        /// std units). Each half of a statistical split needs at least MinSplitSize people.</summary>
        public long MinCohortSize = 50, MinFactionSize = 100, MinSplitSize = 500;
        public double MergeDistance = 0.25;
        /// <summary>Statistical split (Q-D9): checked every SplitCheckYears; a cohort with at least 2 x MinSplitSize
        /// people and an axis std above SplitStdRatio x InitialAxisStd splits by 2-means on SplitDraws drafts.
        /// At most MaxCohortsPerBand cohorts per band.</summary>
        public double SplitStdRatio = 1.5;
        public int SplitCheckYears = 10, SplitDraws = 200, MaxCohortsPerBand = 6;

        // ---- Map (M5) ----
        /// <summary>Sites = Settlements x (1 + SiteSurplus); the rest start empty and can be founded. Sites keep at least
        /// SiteMinDistance apart (one site per unit area) and link to their LinkNeighbours nearest plus a spanning tree.</summary>
        public double SiteSurplus = 0.5, SiteMinDistance = 0.6;
        public int LinkNeighbours = 3;
        /// <summary>Log std of site fertility (land per site) and of craft materials.</summary>
        public double FertilitySpread = 0.25, MaterialsSpread = 0.5;

        // ---- Occupations and goods (M5) ----
        /// <summary>Starting shares of farmers, artisans and soldiers in the working bands (1 and up; children farm).</summary>
        public double[] InitialOccupationShare = { 0.83, 0.10, 0.05, 0.02 };
        /// <summary>Artisans and soldiers learn their trade: extra growth of their primary skill (crafting, combat) on
        /// entering each band.</summary>
        public double[] OccupationSkillBonus = { 0, 1.0, 1.5, 0.8, 0.3, 0, 0, 0, 0, 0 };
        /// <summary>People who change jobs are selected: the mover's primary-skill mean is SelectionZ std above the
        /// cohort's (exponential tilt, Splitter.TakeShifted).</summary>
        public double SelectionZ = 0.5;
        /// <summary>Goods per unit of artisans' effective labor x site materials. Goods decay GoodsDecay a year. Tools:
        /// farm output x (1 + ToolBonus x gpc / (gpc + ToolHalf)), gpc = goods per person.</summary>
        public double GoodsProductivity = 1.4, GoodsDecay = 0.1, ToolBonus = 0.35, ToolHalf = 1.0;
        /// <summary>Local goods price in food = GoodsValue x (prosperity / InitialProsperity) x food satisfaction x
        /// (ToolHalf / gpc)^PriceElasticity.</summary>
        public double GoodsValue = 1.7, PriceElasticity = 0.5;
        /// <summary>Each spring, the settlement's target artisan share is multiplied by 1 + OccupationMobility x (artisan
        /// income / farmer income - 1), the change capped at MaxOccupationShift, the share at least MinOccupationSeed.
        /// Every band 1..ShiftBandMax closes JobCatchUp of its gap to the artisan and soldier targets a year.</summary>
        public double OccupationMobility = 0.2, MaxOccupationShift = 0.15, MinOccupationSeed = 0.01, JobCatchUp = 0.3;
        public int ShiftBandMax = 5;
        /// <summary>Soldiers: target share = SoldierShareMin + SoldierShareRaid x raid pressure (smoothed yearly raid
        /// severity, weight RaidPressureSmoothing), capped at SoldierShareMax. Older soldiers (above ShiftBandMax) retire
        /// to farming at RetireRate a year.</summary>
        public double SoldierShareMin = 0.02, SoldierShareRaid = 0.4, SoldierShareMax = 0.12, RaidPressureSmoothing = 0.2, RetireRate = 0.25;
        /// <summary>Defense = min(RaidDefenseMax, militia (RaidDefensePerSkill x mean combat skill) + SoldierDefense x
        /// soldiers' effective labor / all labor).</summary>
        public double SoldierDefense = 4.0;
        /// <summary>Notables work by their own skill, minus NotableAgitation x standing of their time.</summary>
        public double NotableAgitation = 0.5;
        /// <summary>Goods per person add GoodsLure x gpc to the raid lure; raids loot goods like food.</summary>
        public double GoodsLure = 0.1;

        // ---- Trade (M5) ----
        /// <summary>Along each link, per season, a share Access = exp(-distance / TradeRange) of the flow gets through,
        /// and TradeLoss x distance of what is sent is lost on the way. Food: FoodTradeRate x access x half the gap in
        /// years of stores, the giver keeping FoodKeepYears; paid in goods (up to PayShare of the buyer's goods), and
        /// FoodGiftShare of the unpaid part still goes (kin, credit). Goods: GoodsTradeRate x access x (1 - cheap price /
        /// dear price) of the seller's goods, paid in food at the mean price from the buyer's spare stores.</summary>
        public double TradeRange = 1.0, TradeLoss = 0.05, FoodTradeRate = 0.15, FoodKeepYears = 0.5, PayShare = 0.5, FoodGiftShare = 0.3, GoodsTradeRate = 0.1;
        /// <summary>Food spent on goods only comes out of stores above this many years of need: people don't sell their
        /// granary reserve for tools.</summary>
        public double GoodsPayKeepYears = 1.0;

        // ---- Migration, founding, abandonment (M5) ----
        /// <summary>Each spring, people move along links toward more attractive neighbours: rate = MigrationRate x access
        /// x (attractiveness gap - MigrationThreshold), at most MigrationMax a year out of a settlement. Attractiveness =
        /// MigFood x min(prosperity, 1.6) + MigSafety x safety - MigGrievance x adult grievance + MigRoom x room
        /// (log of land per person vs LandPerPerson, clamped to +-1). Bands move by MigrationAgeWeight.</summary>
        public double MigrationRate = 0.05, MigrationMax = 0.03, MigrationThreshold = 0.1;
        public double MigFood = 1.0, MigSafety = 0.5, MigGrievance = 1.0, MigRoom = 0.3;
        public double[] MigrationAgeWeight = { 0.8, 1.2, 1.5, 1.0, 0.6, 0.3, 0.2, 0.1, 0.1, 0.1 };
        /// <summary>Migrants (and founders) lean curious and ambitious, less orthodox (z shifts of their axis means).</summary>
        public double MigrantCuriosity = 0.3, MigrantAmbition = 0.2, MigrantOrthodoxy = -0.2;
        /// <summary>Moves of at least this many people enter the chronicle.</summary>
        public long MigrationEventMin = 300;
        /// <summary>Each spring a crowded settlement (population >= FoundingMinPop, prosperity below FoundingProsperity)
        /// with an empty linked site founds a new settlement with probability FoundingRate: FoundingShare of its people
        /// leave with FoundingStoresYears of their food.</summary>
        public double FoundingRate = 0.02, FoundingProsperity = 1.05, FoundingShare = 0.08, FoundingStoresYears = 1.0;
        public long FoundingMinPop = 8000;
        /// <summary>A settlement below AbandonPopulation is abandoned: everyone moves to its most attractive neighbour.</summary>
        public long AbandonPopulation = 300;

        // ---- Spreading unrest (M5) ----
        /// <summary>A riot raises linked settlements' adult grievance by RiotContagion x access x severity x (1 - g).</summary>
        public double RiotContagion = 0.1;
        /// <summary>Each spring a movement whose leader has standing >= FactionSpreadStanding opens a branch in a linked
        /// settlement with probability FactionSpreadRate x access (BranchShare x FactionShare of its adults).</summary>
        public double FactionSpreadStanding = 0.55, FactionSpreadRate = 0.25, BranchShare = 0.5;

        // ---- Ideas (M6) ----
        /// <summary>Each spring an active notable founds an idea with probability IdeaFoundRate x exp(IdeaFoundCuriosity
        /// x curiosity z) x (VisionaryBoost if Visionary) x (0.5 + standing); one idea per character. Zealots, the
        /// orthodox (z > 0.5) and believers found beliefs (a believer's is a schism of their belief); others customs.</summary>
        public double IdeaFoundRate = 0.01, IdeaFoundCuriosity = 0.8, VisionaryBoost = 3.0;
        /// <summary>A new idea's effects: IdeaEffectScale x tanh(founder z / 2) per axis, plus noise; beliefs add
        /// BeliefOrthodoxy to orthodoxy. Appeal = exp(AppealSpread x N(0,1)). Variants and syncretic ideas mix their
        /// parents' effects and add IdeaMutationNoise.</summary>
        public double IdeaEffectScale = 0.6, IdeaEffectNoise = 0.15, BeliefOrthodoxy = 0.3, AppealSpread = 0.5, IdeaMutationNoise = 0.2;
        /// <summary>The founder's first followers: DiscipleShare of their settlement's adults (FactionDiscipleShare of
        /// their movement's members when they lead one).</summary>
        public double DiscipleShare = 0.01, FactionDiscipleShare = 0.3;
        /// <summary>Spread each spring, per cohort: non-holders adopt at IdeaSpreadRate x appeal x h x receptivity, where h
        /// is the settlement's share of holders plus exposure from neighbours; believers of another faith switch at
        /// BeliefSwitch x that rate x exp(-its orthodoxy effect); holders drop the idea at IdeaDropRate.
        /// Receptivity = exp(IdeaOpenness x (curiosity - orthodoxy, holders' effects included)) x (1 + IdeaHardship x
        /// grievance). In a movement's cohorts the leader's ideas spread FactionIdeaBoost times faster.</summary>
        public double IdeaSpreadRate = 0.3, IdeaDropRate = 0.08, BeliefSwitch = 0.3, IdeaOpenness = 0.5, IdeaHardship = 1.0, FactionIdeaBoost = 2.0;
        /// <summary>Exposure from a linked settlement = IdeaContactRate x access x (1 + IdeaTradeWeight x trade intensity)
        /// x its share of holders. When an idea first reaches a settlement it arrives as a variant with probability
        /// IdeaVariantChance (a schism without a founder; variants themselves don't vary further).</summary>
        public double IdeaContactRate = 0.01, IdeaTradeWeight = 1.0, IdeaVariantChance = 0.05;
        /// <summary>Two beliefs each held by at least SyncretismShare of a settlement merge into a new one with probability
        /// SyncretismRate a year; SyncretismConvert of each's holders there take it up.</summary>
        public double SyncretismShare = 0.25, SyncretismRate = 0.005, SyncretismConvert = 0.2;
        /// <summary>Effects of holders' ideas (settlement-wide share-weighted effects, averaged once the shares add up to
        /// more than 1): riot temperament + IdeaTemperament x
        /// (aggression - patience); grievance decay x (1 + IdeaConsolation x patience, if positive: founders are mostly rebels, and an
        /// impatient creed slowing every grievance's fade raised riots by a fifth); food gifts x
        /// (1 + IdeaCharity x empathy).</summary>
        public double IdeaTemperament = 0.5, IdeaConsolation = 0.5, IdeaCharity = 0.5;
        /// <summary>A belief holding at least MajorityShare of a settlement enters the chronicle (conversion); ideas whose
        /// peak reached ChronicleIdeaMin holders are chronicled when they die out.</summary>
        public double MajorityShare = 0.5;
        public long ChronicleIdeaMin = 1000;
        /// <summary>Ideas die (M18): each spring, an idea whose holders' share of a settlement plus its pull from outside
        /// (the exposure above: neighbours, caravans, preaching, an official faith) is below IdeaFloorShare is dropped
        /// from every cohort there and can't be taken up there that year. A faith is never dropped where it has a
        /// standing temple or, while it has any temple, at its holy site. Notables keep the ideas they hold, so an idea is
        /// extinct only when no cohort and no notable holds it. 0 turns the floor off (ideas linger at any share).</summary>
        public double IdeaFloorShare = 0.002;
        /// <summary>Customs crowd each other out (M18): holders drop a custom at IdeaDropRate x exp(CustomCrowding x
        /// max(0, the cohort's other customs' shares, summed, - CustomRoom)), so where customs pile up the less held
        /// ones fade below the floor and only the strongest keep their place. Without it every custom whose spread beats
        /// the drop rate reaches about 70% of everyone, so customs never die and their number grows with the run.
        /// Beliefs are exclusive and compete already. CustomCrowding 0 turns it off.</summary>
        public double CustomRoom = 1, CustomCrowding = 1.5;

        // ---- Religion (M7) ----
        /// <summary>Temples: a belief holding MajorityShare of a settlement founds a temple there with probability TempleRate
        /// a year; it closes when the faith falls below TempleCloseShare. Authority moves toward the faith's share at
        /// AuthorityGrowth a year.</summary>
        public double TempleRate = 0.05, TempleCloseShare = 0.15, AuthorityGrowth = 0.1;
        /// <summary>Tithe: Tithe x the faith's share x a year's need, from stores above GoodsPayKeepYears, while the temple
        /// holds less than TempleStoreYears x share x a year's need; temple stores spoil TempleSpoilage a year. Relief:
        /// when stores won't cover a season, the temple gives ReliefShare x the shortfall (x 1 + IdeaCharity x the faith's
        /// empathy), up to what it holds.</summary>
        public double Tithe = 0.03, TempleStoreYears = 0.5, TempleSpoilage = 0.05, ReliefShare = 0.5;
        /// <summary>Order: the riot threshold rises by TempleOrder x authority; suppression is (1 + TempleLegitimacy x
        /// authority) times as likely. Persecution: other believers' grievance rises Persecution x authority x
        /// (0.5 + the faith's orthodoxy) x their share of the cohort, per season.</summary>
        public double TempleOrder = 0.03, TempleLegitimacy = 0.5, Persecution = 0.05;
        /// <summary>Priests and prophets: promoted at this temperature (closer to the archetype than a random person). A
        /// famine or plague of severity >= ProphetSeverity raises a prophet within a year with probability ProphetRate x
        /// severity; prophets start at ProphetInitialStanding and found a belief at once.</summary>
        public double PriestTemperature = 1.0, ProphetRate = 0.15, ProphetSeverity = 0.3, ProphetInitialStanding = 0.4;
        /// <summary>Holy sites: each linked settlement sends PilgrimGoods x access x its share of the faithful x its goods a
        /// year; the faith's contact rate along the holy site's links is (1 + HolySiteContact) times higher.</summary>
        public double PilgrimGoods = 0.01, HolySiteContact = 2.0;
        /// <summary>Rivalry (linked settlements with temples of different faiths; strength = access x the lower authority):
        /// raid chance x (1 + RivalryRaid x rivalry); riot contagion between rivals x (1 + RivalryContagion).</summary>
        public double RivalryRaid = 0.5, RivalryContagion = 1.0;
        /// <summary>Crises of faith: for CrisisYears after a famine or plague, beliefs with an orthodoxy effect above
        /// CrisisOrthodoxy deepen (holders drop them CrisisDeepen times as often) and the rest are tested (1 + CrisisDoubt
        /// times as often); people are (1 + CrisisOpenness) times as receptive, unless the majority faith is orthodox.</summary>
        public double CrisisYears = 3, CrisisOrthodoxy = 0.3, CrisisDeepen = 0.5, CrisisDoubt = 1.0, CrisisOpenness = 0.5;

        // ---- Technology (M8) ----
        /// <summary>Invention, per settlement, technology and year (prerequisites known): TechBase x TechTierFactor^(tier-1)
        /// x general x need x resource. General = exp(TechCuriosity x adult curiosity) x (1 + TechScholarship x mean
        /// scholarship skill) x (population / PopulationPerSettlement)^TechScale x (1 + TechContact x trade intensity) x
        /// knowledge techs. Need = TechNeedFloor + TechNeedWeight x the memory of the matching hardship (severity summed,
        /// x TechNeedMemory a year). Resource = (fertility or materials)^TechResourcePower.</summary>
        public double TechBase = 0.0002, TechTierFactor = 0.4, TechCuriosity = 0.5, TechScholarship = 0.2, TechScale = 0.5, TechContact = 1.0;
        public double TechNeedFloor = 0.5, TechNeedWeight = 1.5, TechNeedMemory = 0.8, TechResourcePower = 1.0;
        /// <summary>Spread: each teachable technology passes along a link with probability TechSpread x access x (1 +
        /// TechTradeWeight x trade intensity) a year (at most one per link and direction).</summary>
        public double TechSpread = 0.05, TechTradeWeight = 1.0;
        /// <summary>Loss: a settlement below TechKeepPopulation[tier - 1] x PopulationPerSettlement people (craft techs:
        /// also below TechKeepArtisans of its people in crafts) for TechLossYears forgets the technology, unless a known
        /// technology depends on it.</summary>
        public double[] TechKeepPopulation = { 0.1, 0.3, 0.5 };
        public double TechKeepArtisans = 0.03;
        public int TechLossYears = 20;
        /// <summary>Soil: when the share of the land's potential used (intensity) exceeds SoilSustainable, quality falls by
        /// SoilDegrade x the excess x technique a year (relative); below it, it recovers by SoilRecovery x the slack toward
        /// 1. Quality never falls below SoilFloor.</summary>
        public double SoilSustainable = 0.88, SoilDegrade = 0.1, SoilRecovery = 0.1, SoilFloor = 0.5;

        // ---- Polities (M9) ----
        /// <summary>Polities off: no states form (for comparisons).</summary>
        public bool PolitiesEnabled = true;
        /// <summary>Formation: a rebel at standing >= UniteStanding (a high priest at temple authority >= PriestUniteAuthority)
        /// in an independent settlement founds a polity with chance UniteRate (PriestUniteRate) x standing a year. An independent settlement joins a linked polity with chance
        /// access x legitimacy x (JoinRate x (1 + JoinFaith x shared faith + JoinTrade x trade + JoinThreat x raid
        /// memory) + AnnexRate x the ruler's standing).</summary>
        public double UniteStanding = 0.45, UniteRate = 0.1, PriestUniteAuthority = 0.8, PriestUniteRate = 0.02, JoinRate = 0.01, JoinFaith = 1.0, JoinTrade = 1.0, JoinThreat = 1.0, AnnexRate = 0.04;
        public double PolityInitialLegitimacy = 0.5;
        /// <summary>Secession: a member whose adult grievance exceeds SecessionGrievance leaves with chance SecessionRate x
        /// excess x (1 - legitimacy) a year (citing riots and famines of the last SecessionMemoryYears); the polity loses
        /// SecessionLegitimacy. Coup: a strong rebel in the capital seizes power when legitimacy is below CoupLegitimacy,
        /// with chance CoupRate x standing x shortfall; legitimacy starts again at CoupLegitimacyAfter.</summary>
        public double SecessionGrievance = 0.3, SecessionRate = 0.3, SecessionLegitimacy = 0.05;
        public int SecessionMemoryYears = 5;
        public double CoupLegitimacy = 0.4, CoupRate = 0.3, CoupLegitimacyAfter = 0.3;
        /// <summary>Succession in a chiefdom is disputed (a new house, legitimacy - DisputeLegitimacy) with chance
        /// SuccessionDispute x (1 - legitimacy).</summary>
        public double SuccessionDispute = 0.4, DisputeLegitimacy = 0.15;
        /// <summary>Taxes each spring: TaxGoods of goods and TaxFood of food above a year's need (the capital pays
        /// CapitalTaxShare as much; the state granary law doubles the food tax). CourtShare of the goods goes to the capital;
        /// the rest to the treasury (TreasuryDecay a year). The granary holds up to GranaryYears of the polity's need
        /// (GranarySpoilage a year). Taxes add TaxGrievance a season to members' grievance gain.</summary>
        public double TaxGoods = 0.05, TaxFood = 0.05, CapitalTaxShare = 0.5, CourtShare = 0.3, TreasuryDecay = 0.1;
        public double GranaryYears = 0.3, GranarySpoilage = 0.1, TaxGrievance = 0.003;
        /// <summary>Powers: relief covers PolityRelief of a member's shortfall from the granary (GranaryLawRelief under the
        /// law); riot threshold + PolityOrder x legitimacy; suppression x (1 + PolitySuppression x legitimacy), executions
        /// cost ExecutionLegitimacy; other members send PolityAid of their soldiers' labor to a raid (scaled by the
        /// treasury against AidTreasury goods per member).</summary>
        public double PolityRelief = 0.3, GranaryLawRelief = 0.5, PolityOrder = 0.03, PolitySuppression = 0.5, ExecutionLegitimacy = 0.02;
        public double PolityAid = 0.1, AidTreasury = 1000;
        /// <summary>Laws: the state granary once members' mean famine memory exceeds GranaryLawFamine; conscription (defense
        /// + ConscriptionDefense, grievance + ConscriptionGrievance a season) above ConscriptionRaids of mean raid memory,
        /// repealed below ConscriptionRepeal; an official faith (spreads from the capital at OfficialFaithExposure;
        /// its temples persecute 1 + OfficialPersecution times as hard).</summary>
        public double GranaryLawFamine = 0.6, ConscriptionRaids = 0.6, ConscriptionRepeal = 0.1, ConscriptionDefense = 0.05, ConscriptionGrievance = 0.003;
        public double OfficialFaithExposure = 0.02, OfficialPersecution = 0.5;
        public int LawYears = 20;
        /// <summary>Legitimacy moves LegitAdjust of the way to a target each year: LegitBase + performance (LegitPerformance x
        /// (prosperity - LegitProsperity) / 0.3 clipped to +-1, - LegitFamine x share in famine - LegitRaid x raid memory)
        /// + faith (LegitFaith x (2 x share holding the polity's faith - 1) + LegitTemple x the capital temple's authority)
        /// + lineage (LegitAge x age / LegitAgeYears + LegitDynasty x the house's years / LegitDynastyYears, each capped at 1)
        /// + fairness (- LegitTax - LegitGrievance x members' grievance - LegitConscription under conscription).</summary>
        public double LegitAdjust = 0.2, LegitBase = 0.45, LegitPerformance = 0.15, LegitProsperity = 1.1, LegitFamine = 0.3, LegitRaid = 0.1;
        public double LegitFaith = 0.1, LegitTemple = 0.05, LegitAge = 0.1, LegitAgeYears = 100, LegitDynasty = 0.1, LegitDynastyYears = 50;
        public double LegitTax = 0.05, LegitGrievance = 0.4, LegitConscription = 0.05;

        // ---- War and conquest (M10) ----
        /// <summary>Wars off (for comparisons).</summary>
        public bool WarEnabled = true;
        /// <summary>Declaration, per neighbouring polity a year: WarRate x temperament x (2 x own strength / both)^WarOpportunity
        /// x (1 + WarScarcity x scarcity + WarFaith x faith + WarEnmity x enmity). Temperament = calm x exp(WarAmbition x the
        /// ruler's mean ambition and aggression); calm is 1 for chiefdoms, WarTheocracy, WarCouncil (half without a ruler).
        /// Scarcity = (WarProsperity - prosperity) / 0.3 clipped to [0, 1] + famine memory. Faith = 1 for rival religions +
        /// mean rivalry. Enmity is capped at EnmityCap and fades by EnmityDecay a year.</summary>
        public double WarRate = 0.01, WarOpportunity = 3.0, WarAmbition = 0.5, WarCouncil = 0.5, WarTheocracy = 0.7;
        public double WarScarcity = 1.0, WarProsperity = 1.15, WarFaith = 1.0, WarEnmity = 1.0, EnmityCap = 3.0, EnmityDecay = 0.95;
        /// <summary>Campaigns: a battle with chance BattleRate a season; the attacker commits CommitShare of its strength, the
        /// defender has the front's own plus DefendShare of the rest (walls: + WallsBonus with palisades). Attackers win
        /// with Sa^BattlePower / (Sa^BattlePower + Sd^BattlePower). Strength = (soldiers + LevyStrength x levies) x (1 + WarTech
        /// x technology defense) x (1 + GeneralBonus x (standing + combat skill / max)). The weaker side levies LevyShare
        /// of its adult farmers (their farm work is lost). Losers lose LoserLoss of their men, winners WinnerLoss.</summary>
        public double BattleRate = 0.5, CommitShare = 0.6, DefendShare = 0.3, WallsBonus = 0.3, BattlePower = 1.5;
        public double LevyShare = 0.1, LevyStrength = 0.4, WarTech = 3.0, GeneralBonus = 0.2, LoserLoss = 0.15, WinnerLoss = 0.05;
        /// <summary>The war score moves BattleScore x (1.5 - the winner's odds) per battle. At ConquerScore a won battle takes
        /// the front (score then drops by ConsolidateShare x ConquerScore): SackLoot of its food and goods go to the
        /// winner's capital, SackDeaths of its people die, RefugeeShare flee to the loser's largest linked settlement, and
        /// adult grievance rises by ConquestGrievance. Taking the capital ends the polity: each member joins the winner with
        /// chance AbsorbShare, else goes its own way.</summary>
        public double BattleScore = 0.15, ConquerScore = 0.3, ConsolidateShare = 0.5, SackLoot = 0.4, SackDeaths = 0.03, RefugeeShare = 0.05;
        public double ConquestGrievance = 0.3, ConquestSeverity = 0.8, AbsorbShare = 0.6, ConquestEnmity = 1.0, DefeatEnmity = 1.0;
        /// <summary>Peace each spring: tribute once |score| >= PeaceScore; otherwise with chance PeaceRate x years /
        /// WarWearyYears x (1 + both sides' lack of legitimacy), or after WarMaxYears; the loser pays tribute if |score| >=
        /// TributeScore (TributeShare of treasury and granary and TributeGoods of members' goods a year for TributeYears,
        /// costing TributeLegitimacy a year). Truce for TruceYears.</summary>
        public double PeaceScore = 0.7, PeaceRate = 0.15, TributeScore = 0.25, TributeShare = 0.2, TributeGoods = 0.02, TributeLegitimacy = 0.01;
        public int WarMaxYears = 15, TributeYears = 10, TruceYears = 15;
        /// <summary>Weariness: members' grievance gain WarGrievance x (1 + years / WarWearyYears) a season, legitimacy -
        /// WarLegitimacy x the same a year; battles move legitimacy by BattleLegitimacy.</summary>
        public double WarGrievance = 0.003, WarWearyYears = 5, WarLegitimacy = 0.03, BattleLegitimacy = 0.02;
        /// <summary>Generals: promoted from the soldiers at a war's first battle (standing GeneralInitialStanding; + GeneralWinStanding
        /// x (1 - standing) per victory, x (1 - GeneralLossStanding) per defeat, killed with chance GeneralDeath in a lost battle);
        /// their standing is driven by GeneralWarDrive while their polity is at war, and fades in peace.</summary>
        public double GeneralInitialStanding = 0.35, GeneralWinStanding = 0.15, GeneralLossStanding = 0.15, GeneralDeath = 0.1, GeneralWarDrive = 0.3;

        // ---- Trade (M11, section 6.22; routes, caravans, bandits and seasons are in SimParams.Routes.cs) ----
        public bool TradeEnabled = true;
        /// <summary>Deposits: each site has each commodity with its DepositChance x DepositScale. A deposit worked by
        /// DepositArtisans of the labor in crafts yields DepositOutput x the settlement's own need a year (up to
        /// DepositArtisanCap times that with more artisans).</summary>
        public double DepositScale = 1, DepositOutput = 5, DepositArtisans = 0.1, DepositArtisanCap = 1.5;
        /// <summary>Commodity markets: price = value x (need / stock)^CommodityElasticity within [PriceFloor, PriceCap];
        /// each season a share CommodityTradeRate x capacity x (1 - cheap / dear price) of the seller's stock moves,
        /// when the dear price is above CommodityMargin x the cheap one. Luxuries are fully wanted at LuxuryWealth goods
        /// per person.</summary>
        public double CommodityElasticity = 0.7, PriceFloor = 0.2, PriceCap = 5, CommodityTradeRate = 0.15, CommodityMargin = 1.1, LuxuryWealth = 3;
        /// <summary>Metals: bronze and bronze arms work in proportion to the supply of copper and tin (the lesser), iron
        /// to iron's, with MetalFloor of the effect even without any. Salt cuts spoilage by SaltPreserve at full supply.</summary>
        public double MetalFloor = 0.3, SaltPreserve = 0.15;
        /// <summary>Merchants: capacity of a link = MerchantBase + MerchantGain x the ends' mean merchant labor share (at
        /// most MerchantCapMax), x MarketCapacity at each market town; merchants keep MerchantCut of payments. Their job
        /// share follows their income against farmers' (MerchantSeedPremium where there are none); MerchantRef is a
        /// typical merchant share; ideas travel up to MerchantIdeas x faster on links busy with merchants.</summary>
        public double MerchantBase = 0.6, MerchantGain = 15, MerchantCapMax = 2.5, MerchantCut = 0.1, MerchantSeedPremium = 1.2, MerchantRef = 0.02, MerchantIdeas = 1;
        public double MerchantSmoothing = 0.3, MerchantShareMax = 0.12;
        public double MarketCapacity = 1.3;
        /// <summary>Market towns: links' trade value against the town's consumption, smoothed by MarketSmoothing, passes
        /// MarketThreshold x the median settlement's (at least MarketFloor) with MarketPartners links each carrying MarketPartnerShare of consumption, in a town of at
        /// least MarketMinPopulation x the starting size; lost below MarketKeep x the threshold. They draw migrants
        /// (MarketAttraction added to attractiveness).</summary>
        public double MarketPartnerShare = 0.02, MarketSmoothing = 0.3, MarketThreshold = 3.5, MarketFloor = 0.3, MarketMinPopulation = 0.5, MarketKeep = 0.5, MarketAttraction = 0.1;
        public int MarketPartners = 3;
        /// <summary>Merchant houses: a merchant's drive is the town's merchant income against MerchantWealth x its
        /// consumption; above MerchantRiseDrive a merchant rises with chance MerchantRise x drive a year (an heir of a
        /// remembered merchant house with MerchantHeirChance), at MerchantInitialStanding, in market towns only. A merchant of standing
        /// MerchantCouncil in a council's capital leads the council. MerchantInequality x standing adds to inequality.</summary>
        public double MerchantWealth = 0.02, MerchantRiseDrive = 0.3, MerchantRise = 0.08, MerchantHeirChance = 0.5, MerchantInitialStanding = 0.3, MerchantCouncil = 0.5, MerchantInequality = 0.1;
        /// <summary>Inequality adds InequalityGrievance x inequality to non-merchants' grievance each season.</summary>
        public double InequalityGrievance = 0.03;
        /// <summary>Pacts and embargoes between neighbouring polities, each spring: pact chance PactRate x border trade
        /// (value against PactTradeRef x the smaller side's consumption, at most 1) x (1 + PactMerchant x merchants'
        /// standing) x (1 - enmity) x (1 - faith feud); embargo chance EmbargoRate x hostility (enmity + faith feud,
        /// x1.5 for theocracies) x (1 - trade / 2), lasting EmbargoYears. A pact cuts war declarations by PactPeace;
        /// merchants hold their polity back by MerchantPeace x standing x border trade.</summary>
        public double PactTradeRef = 0.05, PactRate = 0.03, PactMerchant = 1, EmbargoRate = 0.02, PactPeace = 0.5, MerchantPeace = 0.5;
        public int EmbargoYears = 10;
        /// <summary>Tolls: a polity adopts them (a law) when its members' links carry TollAdopt x their consumption a
        /// year and drops them below half that; each side of a border takes TollShare of commodity payments, none under
        /// a pact. A polity holding MonopolyHold of the settled deposits of a commodity (two or more) adds MonopolyDuty on
        /// its exports.</summary>
        public double TollAdopt = 0.3, TollShare = 0.05, MonopolyHold = 0.5, MonopolyDuty = 0.2;
        /// <summary>A shortage is chronicled when a needed commodity's supply falls below ShortageLow after at least
        /// ShortageHigh the year before, at most once in ShortageYears per commodity.</summary>
        public double ShortageLow = 0.35, ShortageHigh = 0.8;
        public int ShortageYears = 20;
        /// <summary>Trade as a cause of war (WarTrade x lure), luxuries at the capital in legitimacy (LuxuryLegitimacy x
        /// (supply - 0.5)), and how strongly caravans' contacts carry ideas and techniques (ContactIdeas x a link's).</summary>
        public double WarTrade = 0.7, LuxuryLegitimacy = 0.06, ContactIdeas = 1;
        /// <summary>A link's trade for ideas and techniques: LinkTradeScale x its value against a tenth of the pair's
        /// consumption (3 matches the M5-M10 measure, which used each town's total trade).</summary>
        public double LinkTradeScale = 3;

        /// <summary>History buffer shared by a settlement's cohorts. Must cover the formative windows of everyone alive.</summary>
        public int HistoryCapacity = 256;

        public void Validate()
        {
            int b = AgeBandCount;
            if (b < AdultBandMax + 1) throw new ArgumentException("AgeBandCount too small.");
            foreach (var a in new[] { MortalityAnnual, FertilityAnnual, LaborShare, ConsumptionShare, HungerVulnerability,
                                       PlagueVulnerability, GrievanceAgeFactor, OccupationSkillBonus, MigrationAgeWeight })
                if (a.Length != b) throw new ArgumentException("Per-band arrays must have AgeBandCount entries.");
            if (InitialOccupationShare.Length != 4) throw new ArgumentException("InitialOccupationShare needs farmers, artisans, soldiers, merchants.");
            if (SkillGrowth.Length != b || SkillGrowthVar.Length != b) throw new ArgumentException("Skill growth tables need AgeBandCount rows.");
            ValidatePeople();
        }
    }
}
