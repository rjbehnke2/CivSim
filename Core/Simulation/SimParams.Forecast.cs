namespace CivSim.Core.Simulation
{
    /// <summary>Forecast parameters (M15): how the levers' previews (Player/Levers.cs, RealmLevers.cs, FateLevers.cs
    /// Forecast) run the world forward. None of these change what a lever does, only what its forecast says. Evidence:
    /// `civsim play --forecast` (Sim.Cli/PlayForecast.cs), each forecast against a twin world run without the lever.</summary>
    public sealed partial class SimParams
    {
        // ---- Weather and soil: the parts of the outlook (1 = in, 0 = left out) ----
        /// <summary>ForecastNeighbours: each neighbour is run beside the settlement (it eats, spoils, harvests under the
        /// lever's shift where the lever reaches it, and trades either way, its stores running down). M14's neighbours
        /// kept their stores as they were and sold the same each season; that was most of the shortfall in deaths:
        /// over 192 droughts on the hungriest quarter of towns, 874 forecast (M14) against 1,094 seen, 1,207 with this.
        /// ForecastPayment: food bought only as far as the buyer's goods pay for it, the rest at the giver's gift share
        /// (Links.Trade); it changed little (under 1%). ForecastRelief: the temple's and the realm's granary's relief
        /// (the granary shared by the realm's members in the reach); about -7% on a drought's deaths.
        /// ForecastPeople: births and deaths move the people (fewer to feed and to die after years of want). Measured,
        /// it put every weather lever's deaths 15-30% under the twins' (a drought 842 against 1,094), because the
        /// outlook also leaves out what else drains a hungry town and its neighbours (raids, other towns buying from
        /// the same neighbours, migrants); so it is left out, as in M14.</summary>
        public int ForecastNeighbours = 1, ForecastPayment = 1, ForecastRelief = 1, ForecastPeople = 0;

        /// <summary>The soil levers' forecasts look LeverForecastSoilYears ahead (the others: their span and
        /// LeverForecastAfter years). Soil a lever changes recovers or wears by a few percent of the gap a year (the
        /// outlook follows TechSystem's soil model), so it lasts, and so does its toll: against 192 twins, exhausting
        /// the soil killed 64 within 2 years and 205 within 4; M14's 2-year look forecast 48.</summary>
        public int LeverForecastSoilYears = 5;

        // ---- Fate ----
        /// <summary>A base rate (FateLevers' forecast) counts the events of its kind over the record: the last
        /// FateBaseYears years, or since the place (for wars and a ruler's fall, the realm) came to be if later, and at
        /// least FateMinRecordYears years. Over 60 years, realms a few decades old had their wars spread over years they
        /// didn't exist: a war within 5 years was forecast 0.018 against 0.068 seen (548 towns); with their own record
        /// 0.040 against 0.038 (920).</summary>
        public double FateMinRecordYears = 10;
        /// <summary>Growth as a condition (a town reaching 1 + ConditionGrowth of its people): Normal in the log of the
        /// growth needed against the town's growth path from its births and deaths now, with a spread of
        /// FateGrowthSpread x sqrt(years), plus FateGrowthFloor. Fitted over 2,740 towns: within 5 years 0.068 forecast
        /// against 0.049 seen, within 3 years 0.008 against 0.023 (the M14 rule from the land's room: 0.29 against 0.05).</summary>
        public double FateGrowthSpread = 0.025, FateGrowthFloor = 0.003;
    }
}
