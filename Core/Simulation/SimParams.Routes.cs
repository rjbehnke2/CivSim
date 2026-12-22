namespace CivSim.Core.Simulation
{
    /// <summary>Route parameters (M11, section 6.22): roads, caravans, bandits and seasons (RouteSystem).</summary>
    public sealed partial class SimParams
    {
        /// <summary>Routes off (for comparisons): no roads, bandits, caravans or seasons; links trade as in M5.</summary>
        public bool RoutesEnabled = true;
        /// <summary>Smoothing of a link's yearly trade value into its level.</summary>
        public double RouteSmoothing = 0.3;

        // ---- Seasons and weather ----
        /// <summary>Trade along links by season (spring, summer, autumn, winter), averaging 1: roads are good in summer
        /// and poor in winter, when stores have to carry a settlement.</summary>
        public double[] SeasonTrade = { 1.1, 1.3, 1.05, 0.55 };
        /// <summary>Bad years slow trade: x (1 + WeatherTrade x the ends' mean climate) when it is below 0 (standard
        /// units), never below WeatherFloor. Good years don't speed it up.</summary>
        public double WeatherTrade = 0.2, WeatherFloor = 0.3;

        // ---- Roads ----
        /// <summary>A link becomes a road when its smoothed yearly value stays at RoadShare or more of its two ends'
        /// yearly consumption for RoadYears years in a row; a road stays one until its level stays below RoadKeep x
        /// RoadShare for RouteLostYears. Roads shorten the link's effective distance by RoadBonus (more access, less
        /// lost on the way for caravans). A road carries a commodity when it is at least RoadGoodsShare of the year's
        /// value, else staples.</summary>
        public double RoadShare = 0.18, RoadKeep = 0.4, RoadBonus = 0.3, RoadGoodsShare = 0.3;
        public int RoadYears = 10, RouteLostYears = 10;

        // ---- Bandits ----
        /// <summary>Each spring a link's danger moves BanditAdjust of the way to a target: (BanditBase + BanditUnsafe x
        /// (1 - the lower safety of the ends) + BanditGrievance x their adult grievance + BanditPoverty x poverty
        /// (prosperity below BanditProsperity, over 0.3) + BanditTraffic x traffic (its level against RoadShare, at most
        /// 1) + BanditWar for a war between the ends (half for one at either end)) / (1 + BanditSoldiers x the ends'
        /// soldier share + BanditPatrol when both ends are in one polity, half at war), x (1 +- BanditNoise).
        /// Bandits take BanditLoss x danger of everything sent along it. Danger at BanditEventDanger enters the
        /// chronicle; again only after falling below BanditRearm.</summary>
        public double BanditAdjust = 0.3, BanditBase = 0.04, BanditUnsafe = 0.3, BanditGrievance = 0.2, BanditPoverty = 0.2, BanditProsperity = 1.1;
        public double BanditTraffic = 0.15, BanditWar = 0.5, BanditSoldiers = 8, BanditPatrol = 1, BanditNoise = 0.3;
        public double BanditLoss = 0.04, BanditEventDanger = 0.5, BanditRearm = 0.3;

        // ---- Caravans ----
        /// <summary>Each spring a market town, or a settlement whose merchants are at least CaravanMerchantShare of its
        /// labor, sends a caravan with chance CaravanRate x (merchant share / MerchantRef, at most CaravanMerchantCap) x
        /// CaravanMarket for a market town. It goes up to CaravanHops links along open links to the settlement (not a
        /// neighbour) with the largest price gain, trading there at CaravanCapacity x the pair's merchant capacity, losing
        /// TradeLoss x distance per hop on the way and the bandits' share on every hop. Ideas and techniques travel with it
        /// both ways at CaravanContact.</summary>
        public double CaravanRate = 0.25, CaravanMerchantShare = 0.03, CaravanMerchantCap = 3, CaravanMarket = 2, CaravanCapacity = 1.5, CaravanContact = 0.5;
        public int CaravanHops = 3;
        /// <summary>Bandits take a caravan with chance CaravanRisk x the worst danger on its path x (1 - escort), escort =
        /// CaravanEscort x the origin's soldier share (at most EscortMax); the origin then loses CaravanCargo of its
        /// commodity stocks and CaravanCargo x CaravanGoods of its goods.</summary>
        public double CaravanRisk = 0.15, CaravanEscort = 8, EscortMax = 0.8, CaravanCargo = 0.1, CaravanGoods = 0.1;
    }
}
