namespace CivSim.Core.Simulation
{
    /// <summary>Levers parameters (M13, section 6.24): what the environment levers do (Player/Levers.cs).</summary>
    public sealed partial class SimParams
    {
        // ---- Reach ----
        /// <summary>Each ring of reach away from the target feels LeverRingFalloff of the ring inside it (climate,
        /// hazards, plague, ease, soil, flood): 1, 0.6, 0.36 ...</summary>
        public double LeverRingFalloff = 0.6;

        // ---- Climate ----
        /// <summary>Drought and good years: every harvest within the span sees its climate shifted by -/+
        /// (LeverClimateBase + LeverClimatePerStrength x strength) standard units (the harvest is x exp(volatility x
        /// shift), so a strength-1 drought is a one-in-a-century dry year, every year). Shifts from several
        /// interventions on one settlement add, within +/- LeverClimateCap.</summary>
        public double LeverClimateBase = 0.5, LeverClimatePerStrength = 2.0, LeverClimateCap = 3.5;
        /// <summary>Harsh winter: harvests within the span are shifted by -LeverWinterClimate x strength (late frosts),
        /// and each winter within it adds an extra death rate of LeverWinterDeathBase + LeverWinterDeathPerStrength x
        /// strength (all ages; counted to the intervention).</summary>
        public double LeverWinterClimate = 1.0, LeverWinterDeathBase = 0.002, LeverWinterDeathPerStrength = 0.008;
        /// <summary>Flood (at once): LeverFloodSpoil x strength of the food stores and LeverFloodGoods x strength of
        /// the goods are lost, LeverFloodDeath x strength of the people drown, the silt raises soil quality by
        /// LeverFloodSilt x strength (never above 1), and if this year's harvest is still to come its climate falls by
        /// LeverFloodClimate x strength (drowned fields).</summary>
        public double LeverFloodSpoil = 0.6, LeverFloodGoods = 0.2, LeverFloodDeath = 0.006, LeverFloodSilt = 0.08, LeverFloodClimate = 1.0;

        /// <summary>A famine opening within LeverFamineAfter seasons after a drought, harsh winter, flood or exhausted
        /// soil touched the settlement cites it (Levers.FamineCause), as does one opening under a dry shift.</summary>
        public int LeverFamineAfter = 6;

        // ---- Disease ----
        /// <summary>Plague (at once): an outbreak this season of severity LeverPlagueSeverityMin + (LeverPlagueSeverityMax
        /// - LeverPlagueSeverityMin) x strength at the target; with reach, each ring breaks out a season later and x
        /// LeverRingFalloff weaker.</summary>
        public double LeverPlagueSeverityMin = 0.1, LeverPlagueSeverityMax = 0.5;
        /// <summary>Ease sickness: plague mortality x (1 - ease), ease = LeverEaseMin + (LeverEaseMax - LeverEaseMin) x
        /// strength (x ring falloff); several eases combine as 1 - the product of (1 - each).</summary>
        public double LeverEaseMin = 0.25, LeverEaseMax = 0.8;

        // ---- Land ----
        /// <summary>Enrich or exhaust the soil (at once): soil quality +/- (LeverSoilBase + LeverSoilPerStrength x
        /// strength) x ring falloff, kept within SoilFloor..1 as the soil model keeps it.</summary>
        public double LeverSoilBase = 0.05, LeverSoilPerStrength = 0.25;
        /// <summary>Open a pass: the two places must be within LeverPassHops links of each other or LeverPassDistance
        /// apart on the map (one site per unit area; neighbours are about 1 apart).</summary>
        public int LeverPassHops = 2;
        public double LeverPassDistance = 2.0;

        // ---- Forecast ----
        /// <summary>Forecasts look over the span and LeverForecastAfter years after it (instant levers: that many years),
        /// simulating LeverForecastScenarios fixed climate paths (quasi-random quantiles, no RNG) of a settlement's food,
        /// hunger and grievance.</summary>
        public int LeverForecastAfter = 1, LeverForecastScenarios = 48;
    }
}
