using System;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;
using CivSim.Core.Promotion;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// A settlement's economy (M5, DESIGN 4.9): three occupations, each working by its primary skill.
    ///   farmers (farming)  -> food: land x (1 - exp(-BaseProductivity x farm labor x tools / land)) x climate
    ///   artisans (crafting) -> goods: GoodsProductivity x craft labor x materials; goods are tools and wealth
    ///   soldiers (combat)  -> defense against raids
    /// Effective labor = sum over people of labor share x (ProductivityFloor + ProductivityPerSkill x skill). It is linear
    /// in individuals, so a cohort's output equals the sum of its members' outputs, and promoting someone moves their
    /// part exactly from the cohort to the character (the output-equivalence test). Notables work by their own skill,
    /// minus the time they spend agitating.
    /// People change jobs each spring: artisans follow income (goods at the local price vs farming's average product),
    /// soldiers follow raid pressure. Movers are selected for the new job's skill.
    /// </summary>
    public static class Economy
    {
        public const int Farmer = World.Occupation, Artisan = 2, Soldier = 3, Merchant = 4;
        public static readonly int[] Occupations = { Farmer, Artisan, Soldier, Merchant };

        public static int PrimarySkill(int occupation)
        {
            return occupation == Artisan ? DefaultDefs.Crafting : occupation == Soldier ? DefaultDefs.Combat : occupation == Merchant ? DefaultDefs.Leadership : DefaultDefs.Farming;
        }

        public static string Name(int occupation)
        {
            return occupation == Artisan ? "artisan" : occupation == Soldier ? "soldier" : occupation == Merchant ? "merchant" : "farmer";
        }

        /// <summary>A notable's share of a working day: their band's labor share, less agitation; none in prison.</summary>
        public static double NotableWork(World w, Character ch)
        {
            if (ch.Status != CharacterStatus.Active) return 0;
            var p = w.Params;
            int band = Math.Max(0, Math.Min(p.AgeBandCount - 1, ch.AgeYears / AgeBands.Width));
            return p.LaborShare[band] * (1 - p.NotableAgitation * ch.Standing);
        }

        /// <summary>Effective labor of one occupation: cohorts plus (optionally) the notables who belong to it.</summary>
        public static double EffectiveLabor(World w, Settlement s, int occupation, bool notables = true)
        {
            var p = w.Params;
            int sk = PrimarySkill(occupation);
            double e = 0;
            for (int b = 0; b < s.BandCount; b++)
                foreach (var c in s.Bands[b])
                    if (c.Key.Occupation == occupation)
                        e += p.LaborShare[b] * (p.ProductivityFloor * c.Count + p.ProductivityPerSkill * c.Skills[sk].Sum);
            if (notables)
                foreach (var ch in s.Notables)
                    if (ch.CohortOrigin.Occupation == occupation)
                        e += NotableWork(w, ch) * (p.ProductivityFloor + p.ProductivityPerSkill * ch.SkillLevels[sk]);
            return e;
        }

        /// <summary>Raw labor (people x labor share) of one occupation, cohorts only.</summary>
        public static double Labor(World w, Settlement s, int occupation)
        {
            double l = 0;
            for (int b = 0; b < s.BandCount; b++) l += s.CountInOccupation(b, occupation) * w.Params.LaborShare[b];
            return l;
        }

        public static double GoodsPerCapita(Settlement s)
        {
            long pop = s.Population;
            return pop > 0 ? s.Goods / pop : 0;
        }

        public static double ToolMultiplier(World w, Settlement s)
        {
            double g = GoodsPerCapita(s);
            return 1 + w.Params.ToolBonus * g / (g + w.Params.ToolHalf);
        }

        /// <summary>Local price of goods in food: dear where goods are scarce and food plentiful.</summary>
        public static double GoodsPrice(World w, Settlement s) { return GoodsPrice(w, s, s.Population); }

        /// <summary>GoodsPrice with the settlement's population already known (callers that cache it).</summary>
        internal static double GoodsPrice(World w, Settlement s, long pop)
        {
            var p = w.Params;
            double g = Math.Max(0.05, pop > 0 ? s.Goods / pop : 0);
            double food = Math.Max(0.3, s.Prosperity) / p.InitialProsperity * Math.Max(0.2, s.FoodSatisfaction);
            return p.GoodsValue * food * Math.Pow(p.ToolHalf / g, p.PriceElasticity);
        }

        /// <summary>Share of raid severity the settlement fends off: everyone's combat skill, plus its soldiers.</summary>
        public static double Defense(World w, Settlement s, double militiaSkill)
        {
            var p = w.Params;
            double labor = 0;
            for (int b = 0; b < s.BandCount; b++) labor += s.CountInBand(b) * p.LaborShare[b];
            double aid = PolitySystem.Aid(w, s, out double conscription); // soldiers sent by the polity's other members (M9)
            double soldiers = labor > 0 ? Math.Min(1, (EffectiveLabor(w, s, Soldier) + aid) / labor) : 0;
            return Math.Min(p.RaidDefenseMax, p.RaidDefensePerSkill * militiaSkill + p.SoldierDefense * soldiers + s.TechDefense + conscription);
        }

        /// <summary>The year's harvest and goods (in the harvest season). Returns the harvest.</summary>
        public static double Produce(World w, Settlement s)
        {
            var p = w.Params;
            double eF = EffectiveLabor(w, s, Farmer) * (1 - s.Levy), eA = EffectiveLabor(w, s, Artisan), eS = EffectiveLabor(w, s, Soldier);
            double vol = s.ClimateVolatility;
            double climate = Math.Exp(vol * s.Climate - 0.5 * vol * vol);
            double harvest = s.Land * (1 - Math.Exp(-p.BaseProductivity * eF * ToolMultiplier(w, s) / s.Land)) * climate * s.TechYield * LocalFigures.Yield(w, s);
            double made = p.GoodsProductivity * eA * s.Materials * s.TechCraft;
            s.FoodStores += harvest;
            s.Goods = s.Goods * (1 - p.GoodsDecay) + made;
            TradeSystem.Produce(w, s, s.Population); // M11: deposits worked by artisans
            s.LastHarvest = harvest; s.LastGoodsMade = made; s.HarvestWeather = climate;
            s.FarmLabor = eF; s.CraftLabor = eA; s.SoldierLabor = eS;
            return harvest;
        }

        /// <summary>Artisans' income relative to farmers' (1 = equal): goods made per unit of effective labor at the local
        /// price, against the farm's average product.</summary>
        public static double CraftPremium(World w, Settlement s)
        {
            var p = w.Params;
            double yF = s.FarmLabor > 0 ? s.LastHarvest / s.FarmLabor : 0;
            double yA = p.GoodsProductivity * s.Materials * s.TechCraft * GoodsPrice(w, s);
            return yF > 0 ? yA / yF : 1;
        }

        /// <summary>Each spring: people change jobs. Own RNG (trait rounding only).</summary>
        public static void ShiftOccupations(World w, Settlement s, Pcg32 rng)
        {
            var p = w.Params;
            int nS = w.Defs.Skills.Length;
            s.RaidPressure += p.RaidPressureSmoothing * (s.RaidsThisYear - s.RaidPressure);
            s.RaidsThisYear = 0;

            // Settlement-wide target shares; every band moves toward them, so the young (all raised on the farm)
            // take up their parents' trades.
            double r = Math.Max(-p.MaxOccupationShift, Math.Min(p.MaxOccupationShift, p.OccupationMobility * (CraftPremium(w, s) - 1)));
            s.ArtisanTarget = Math.Min(0.5, Math.Max(p.MinOccupationSeed, s.ArtisanTarget * (1 + r)));
            double artTarget = s.ArtisanTarget;
            double solTarget = Math.Min(p.SoldierShareMax, p.SoldierShareMin + p.SoldierShareRaid * s.RaidPressure);
            // Merchants (M11) follow their income against farmers', like artisans.
            double rm = Math.Max(-p.MaxOccupationShift, Math.Min(p.MaxOccupationShift, p.OccupationMobility * (TradeSystem.MerchantPremium(w, s) - 1)));
            s.MerchantTarget = p.TradeEnabled ? Math.Min(p.MerchantShareMax, Math.Max(p.MinOccupationSeed, s.MerchantTarget * (1 + rm))) : 0;
            double merTarget = s.MerchantTarget;
            var leadUp = Shift(nS, DefaultDefs.Leadership, p.SelectionZ);
            var leadDown = Shift(nS, DefaultDefs.Leadership, -p.SelectionZ);
            var craftUp = Shift(nS, DefaultDefs.Crafting, p.SelectionZ);
            var craftDown = Shift(nS, DefaultDefs.Crafting, -p.SelectionZ);
            var combatUp = Shift(nS, DefaultDefs.Combat, p.SelectionZ);
            var combatDown = Shift(nS, DefaultDefs.Combat, -p.SelectionZ);
            for (int b = 1; b < s.BandCount; b++)
            {
                var farm = s.Main(b);
                if (b > p.ShiftBandMax)
                {
                    // Old soldiers retire to the farm.
                    var old = s.Find(b, 0, Soldier);
                    if (old != null && old.Count > 0) Move(old, farm, Simulator.StochasticRound(p.RetireRate * old.Count, rng), null, rng);
                    continue;
                }
                var artC = Simulator.GroupCohort(w, s, b, 0, Artisan);
                var sol = Simulator.GroupCohort(w, s, b, 0, Soldier);
                var mer = Simulator.GroupCohort(w, s, b, 0, Merchant);
                long band = farm.Count + artC.Count + sol.Count + mer.Count;
                if (band <= 0) continue;
                double gapA = artTarget * band - artC.Count;
                long ka = Simulator.StochasticRound(p.JobCatchUp * Math.Abs(gapA), rng);
                if (gapA > 0) Move(farm, artC, Math.Min(ka, farm.Count - 1), craftUp, rng);
                else Move(artC, farm, ka, craftDown, rng);

                double gap = solTarget * band - sol.Count;
                long ks = Simulator.StochasticRound(p.JobCatchUp * Math.Abs(gap), rng);
                if (gap > 0) Move(farm, sol, Math.Min(ks, farm.Count - 1), combatUp, rng);
                else Move(sol, farm, ks, combatDown, rng);

                double gapM = merTarget * band - mer.Count;
                long km = Simulator.StochasticRound(p.JobCatchUp * Math.Abs(gapM), rng);
                if (gapM > 0) Move(farm, mer, Math.Min(km, farm.Count - 1), leadUp, rng);
                else Move(mer, farm, km, leadDown, rng);
            }
        }

        /// <summary>Starting jobs (World.Create): carve artisans and soldiers out of each working band's farmers, with the
        /// skill they would have learned (cumulative OccupationSkillBonus).</summary>
        public static void SetupOccupations(World w, Settlement s, Pcg32 rng)
        {
            var p = w.Params;
            int nS = w.Defs.Skills.Length;
            for (int b = 1; b < s.BandCount; b++)
            {
                double bonus = 0;
                for (int j = 1; j <= b; j++) bonus += p.OccupationSkillBonus[j];
                var farm = s.Main(b);
                long n = farm.Count;
                for (int o = 1; o < Occupations.Length; o++)
                {
                    int occ = Occupations[o];
                    if (occ == Soldier && b > p.ShiftBandMax) continue;
                    long k = (long)Math.Round(p.InitialOccupationShare[o] * n);
                    if (k <= 0 || k >= farm.Count) continue;
                    var slice = Splitter.TakeShifted(farm, k, null, Shift(nS, PrimarySkill(occ), p.SelectionZ), rng);
                    slice.Skills[PrimarySkill(occ)].Shift(bonus, 0);
                    Simulator.GroupCohort(w, s, b, 0, occ).Absorb(slice);
                }
            }
            s.Goods = p.GoodsProductivity * EffectiveLabor(w, s, Artisan) * s.Materials / p.GoodsDecay;
        }

        private static void Move(Cohort from, Cohort to, long k, double[] skillShift, Pcg32 rng)
        {
            if (k <= 0 || from.Count <= 0) return;
            Splitter.MoveShifted(from, to, Math.Min(k, from.Count), null, skillShift, rng);
        }

        private static double[] Shift(int n, int index, double z)
        {
            var a = new double[n];
            a[index] = z;
            return a;
        }
    }
}
