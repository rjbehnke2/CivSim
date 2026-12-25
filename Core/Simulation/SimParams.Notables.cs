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

        // ---- Leading priests (ReligionSystem.Leading) ----
        /// <summary>Besides holy sites, faiths' seats and realm capitals, the temples with the largest flocks have a
        /// notable high priest: this share of all standing temples.</summary>
        public double PriestGreatShare = 0.1;
        /// <summary>The unnamed priest of an ordinary temple becomes known with chance PriestFameRate a year when the temple
        /// gave at least PriestFameRelief of the town's yearly need from its stores in the past year.</summary>
        public double PriestFameRate = 0.25, PriestFameRelief = 0.03;

        // ---- Local figures (LocalFigures) ----
        /// <summary>The place local figures take in the notable budget (as BudgetRoleShare): with riot leaders, the first
        /// to be refused.</summary>
        public double BudgetLocalShare = 0.7;
        /// <summary>Governors: a realm of at least GovernorMembers towns keeps one for every 1 / GovernorShare members, in
        /// its largest towns but the capital; an empty office is filled with chance GovernorRate a year. Standing in
        /// office follows the realm's legitimacy.</summary>
        public int GovernorMembers = 3;
        public double GovernorShare = 0.34, GovernorRate = 0.3, GovernorInitialStanding = 0.4;
        /// <summary>A governor raises the riot threshold by GovernorOrder x standing, and changes the chance that the town
        /// breaks away by the factor 1 - GovernorLoyalty x standing x loyalty, where loyalty (-0.5..1) is 0.5 + their
        /// opinion of the ruler: one who hates the ruler makes it likelier. Appointment adds GovernorFavour to that
        /// opinion. A new ruling house dismisses each with chance GovernorDismiss.</summary>
        public double GovernorOrder = 0.03, GovernorLoyalty = 0.5, GovernorFavour = 0.2, GovernorDismiss = 0.5;
        /// <summary>Great landowners: rise with chance LandownerRise x drive a year, one a town, where the land is good (site
        /// fertility at least LandownerFertility). Drive (and so standing) follows the town's food stores, in years of
        /// need, up to LandownerStores. Harvests are (1 + LandownerYield x standing) as large, and inequality rises by
        /// LandownerInequality x standing.</summary>
        public double LandownerRise = 0.075, LandownerFertility = 1.1, LandownerStores = 2, LandownerInitialStanding = 0.3;
        public double LandownerYield = 0.03, LandownerInequality = 0.08;
        /// <summary>Scholars: rise with chance ScholarRise x drive a year in towns that know writing, unless they or a
        /// linked town have one. Drive follows the town's learning (TechSystem.General) up to ScholarLearning. Their
        /// town invents (1 + ScholarInvention x standing) as fast, techniques pass along its links (1 + ScholarTeach x
        /// standing) as easily, and it takes (1 + ScholarKeep) x TechLossYears to forget one. An invention that is
        /// theirs adds ScholarRenown x (1 - standing).</summary>
        public double ScholarRise = 0.04, ScholarLearning = 6, ScholarInitialStanding = 0.3;
        public double ScholarInvention = 2, ScholarTeach = 0.5, ScholarKeep = 1, ScholarRenown = 0.3;

        /// <summary>Whether a role is one of the local figures (governor, landowner, scholar).</summary>
        public static bool LocalRole(Characters.CharacterRole r)
        {
            return r == Characters.CharacterRole.Governor || r == Characters.CharacterRole.Landowner || r == Characters.CharacterRole.Scholar;
        }
    }
}
