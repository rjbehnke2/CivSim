using System;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;
using CivSim.Core.Promotion;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// The M2b seasonal loop (DESIGN 4.8), per settlement:
    ///   1. environment: climate (each spring), plague, raids
    ///   2. food: harvest (once a year), consumption, spoilage, famine episodes
    ///   3. demography: deaths (baseline, hunger, plague, raid), births, aging between bands
    ///   4. needs: safety recovery, cohort grievance from hunger and insecurity
    ///   5. riots, and a rebel leader promoted from the angriest adult cohort
    /// Settlements are independent and stepped in list order, each with its own RNG stream per season.
    /// </summary>
    public static class Simulator
    {
        private const ulong StreamTag = 0x5EA5, WorldStreamTag = 0xC11A;

        public static void Step(World w)
        {
            StepWorld(w);
            foreach (var s in w.Settlements)
            {
                var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)s.Id, (ulong)(uint)w.Season, StreamTag));
                StepSettlement(w, s, rng);
            }
            w.Season++;
        }

        public static void Run(World w, int seasons)
        {
            for (int i = 0; i < seasons; i++) Step(w);
        }

        /// <summary>World-level environment: the shared climate (each spring) and pandemics. Own RNG stream per season.</summary>
        private static void StepWorld(World w)
        {
            var p = w.Params;
            var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)(uint)w.Season, WorldStreamTag));
            if (World.SeasonOfYear(w.Season) == 0)
            {
                double rho = p.ClimatePersistence;
                w.GlobalClimate = rho * w.GlobalClimate + Math.Sqrt(1 - rho * rho) * rng.NextGaussian();
            }
            double u = rng.NextDouble(), sevDraw = rng.NextDouble();
            if (u >= p.PandemicRate) return;
            var pandemic = w.NewEvent(WorldEventType.Pandemic, null, p.PandemicSeverityMin + (1 - p.PandemicSeverityMin) * sevDraw);
            foreach (var s in w.Settlements)
            {
                double reach = rng.NextDouble(), local = rng.NextDouble();
                int delay = rng.NextInt(Math.Max(1, p.PandemicSpreadSeasons));
                if (reach >= p.PandemicReach) continue;
                s.PendingOutbreaks.Add(new PendingOutbreak { Season = w.Season + delay, Severity = pandemic.Severity * (0.5 + 0.5 * local), Cause = pandemic.Id });
            }
        }

        /// <summary>The climate a settlement's harvest sees: shared and local states mixed so the variance stays 1.</summary>
        public static double MixClimate(double global, double local, SimParams p)
        {
            return Math.Sqrt(p.ClimateShared) * global + Math.Sqrt(1 - p.ClimateShared) * local;
        }

        public static double AnnualConsumption(Settlement s, SimParams p)
        {
            double c = 0;
            for (int b = 0; b < s.Cohorts.Length; b++) c += s.Cohorts[b].Count * p.ConsumptionShare[b];
            return c;
        }

        private static void StepSettlement(World w, Settlement s, Pcg32 rng)
        {
            var p = w.Params;
            var d = w.Defs;
            int season = w.Season;
            int nB = s.Cohorts.Length;
            long pop = s.Population;
            if (pop <= 0) return;

            // ---- 1. Environment ----
            if (World.SeasonOfYear(season) == 0)
            {
                double rho = p.ClimatePersistence;
                s.ClimateState = rho * s.ClimateState + Math.Sqrt(1 - rho * rho) * rng.NextGaussian();
                s.Climate = MixClimate(w.GlobalClimate, s.ClimateState, p);
            }

            // Fixed draw order below (plague roll, plague severity, raid roll, raid severity, raider band), so the
            // stream doesn't depend on outcomes.
            double uPlague = rng.NextDouble(), plagueSevDraw = rng.NextDouble();
            double uRaid = rng.NextDouble(), raidSevDraw = rng.NextDouble();
            int raider = p.RaiderPartyBase + rng.NextInt(Math.Max(1, p.RaiderBands));

            // A pandemic arriving this season takes the place of a local outbreak.
            WorldEvent plague = null;
            int due = s.PendingOutbreaks.FindIndex(o => o.Season <= season);
            if (due >= 0)
            {
                var o = s.PendingOutbreaks[due];
                s.PendingOutbreaks.RemoveAt(due);
                plague = w.NewEvent(WorldEventType.Plague, s, o.Severity);
                plague.Causes.Add(o.Cause);
            }
            else if (uPlague < p.PlagueRate)
            {
                // Heavy tail: Pareto severity, capped at 1.
                plague = w.NewEvent(WorldEventType.Plague, s, Math.Min(1.0, p.PlagueSeverityMin * Math.Pow(1 - plagueSevDraw, -1.0 / p.PlagueTailIndex)));
            }
            if (plague != null)
            {
                Remember(s, plague, p);
                s.History.Record(new CohortEvent { Id = plague.Id, Type = DefaultDefs.Plague, Season = season, Severity = plague.Severity, OtherParty = -1 });
            }

            WorldEvent raid = null;
            double storesPerCapita = s.FoodStores / pop;
            double raidChance = s.RaidRate * (p.RaidLureFloor + Math.Min(storesPerCapita, p.RaidLureCap));
            if (uRaid < raidChance)
            {
                double defense = Math.Min(p.RaidDefenseMax, p.RaidDefensePerSkill * MeanSkill(s, DefaultDefs.Combat, p.LaborShare));
                double sev = (0.1 + 0.9 * raidSevDraw) * (1 - defense);
                raid = w.NewEvent(WorldEventType.Raid, s, sev);
                raid.OtherParty = raider;
                Remember(s, raid, p);
                s.History.Record(new CohortEvent { Id = raid.Id, Type = DefaultDefs.Raid, Season = season, Severity = sev, OtherParty = raider });
                s.FoodStores *= 1 - p.RaidLoot * sev;
                s.Safety *= 1 - p.RaidSafetyHit * sev;
            }

            // ---- 2. Food ----
            if (World.SeasonOfYear(season) == p.HarvestSeason)
            {
                double labor = 0;
                for (int b = 0; b < nB; b++) labor += s.Cohorts[b].Count * p.LaborShare[b];
                double prod = p.BaseProductivity * (p.ProductivityFloor + p.ProductivityPerSkill * MeanSkill(s, DefaultDefs.Farming, p.LaborShare));
                double vol = s.ClimateVolatility;
                double climate = Math.Exp(vol * s.Climate - 0.5 * vol * vol);
                double harvest = s.Land * (1 - Math.Exp(-labor * Math.Max(0, prod) / s.Land)) * climate;
                s.FoodStores += harvest;
                double ratio = harvest / Math.Max(1e-9, AnnualConsumption(s, p));
                s.Prosperity += p.ProsperitySmoothing * (ratio - s.Prosperity);
            }
            double need = AnnualConsumption(s, p) / 4.0;
            double sat = need > 0 ? Math.Min(1.0, s.FoodStores / need) : 1.0;
            s.FoodStores = Math.Max(0.0, s.FoodStores - need) * (1 - p.Spoilage);
            s.FoodSatisfaction = sat;

            // Famine episodes: open below FamineStart, close (and enter cohort history) once food is back.
            if (sat < p.FamineStart)
            {
                if (s.OpenFamine == null)
                {
                    s.OpenFamine = w.NewEvent(WorldEventType.Famine, s, 0);
                    s.OpenFamine.IsOpen = true;
                    Remember(s, s.OpenFamine, p);
                }
                s.OpenFamine.Severity = Math.Max(s.OpenFamine.Severity, Math.Min(1.0, (1 - sat) / p.FamineFullShortfall));
            }
            else if (s.OpenFamine != null && sat >= p.FamineEnd)
            {
                var f = s.OpenFamine;
                f.EndSeason = season;
                f.IsOpen = false;
                s.History.Record(new CohortEvent { Id = f.Id, Type = DefaultDefs.Famine, Season = season, Severity = f.Severity, OtherParty = -1 });
                s.OpenFamine = null;
            }

            // ---- 3. Demography ----
            double hunger = 1 - sat;
            double hungerQ = p.HungerMortality * Math.Pow(hunger, p.HungerMortalityPower);
            double plagueQ = plague != null ? p.PlagueMortality * plague.Severity : 0;
            double raidQ = raid != null ? p.RaidDeathRate * raid.Severity : 0;
            for (int b = 0; b < nB; b++)
            {
                var c = s.Cohorts[b];
                long n = c.Count;
                double qBase = 1 - Math.Pow(1 - p.MortalityAnnual[b], 0.25);
                double qHunger = hungerQ * p.HungerVulnerability[b];
                double qPlague = plagueQ * p.PlagueVulnerability[b];
                double qRaid = (b >= 1 && b <= p.AdultBandMax) ? raidQ : 0;
                double q = Math.Min(0.9, qBase + qHunger + qPlague + qRaid);
                long k = StochasticRound(n * q, rng);
                if (k <= 0) continue;
                c.Take(k, rng);
                double extra = qHunger + qPlague + qRaid;
                if (extra > 0)
                {
                    // Attribute the deaths above baseline to their causes, in proportion.
                    double excess = k * extra / q;
                    if (s.OpenFamine != null) s.OpenFamine.Deaths += (long)Math.Round(excess * qHunger / extra);
                    if (plague != null) plague.Deaths += (long)Math.Round(excess * qPlague / extra);
                    if (raid != null) raid.Deaths += (long)Math.Round(excess * qRaid / extra);
                }
            }

            // Births: newborns take the adults' personality distribution and trait frequencies, and childhood skills.
            double births = 0;
            for (int b = 0; b < nB; b++) births += s.Cohorts[b].Count * p.FertilityAnnual[b] / 4.0;
            births *= Math.Pow(sat, p.FertilityFoodPower);
            double preventive = (s.Prosperity - p.PreventiveLow) / (p.PreventiveHigh - p.PreventiveLow);
            births *= Math.Max(p.PreventiveMin, Math.Min(1.0, preventive));
            long nBorn = StochasticRound(births, rng);
            if (nBorn > 0) s.Cohorts[0].Absorb(Newborns(s, d, p, nBorn, rng));

            // Aging: 1/40 of each band moves up per season (uniform ages within a band), oldest first so nobody moves twice.
            for (int b = nB - 2; b >= 0; b--)
            {
                long k = StochasticRound(s.Cohorts[b].Count / (double)(AgeBands.Width * 4), rng);
                if (k <= 0) continue;
                var slice = s.Cohorts[b].Take(k, rng);
                for (int sk = 0; sk < slice.Skills.Length; sk++) slice.Skills[sk].Shift(p.SkillGrowth[b + 1][sk], p.SkillGrowthVar[b + 1][sk]);
                s.Cohorts[b + 1].Absorb(slice);
            }

            // ---- 4. Needs ----
            double insecurity = 1 - s.Safety;
            for (int b = 0; b < nB; b++)
            {
                var c = s.Cohorts[b];
                double gain = p.GrievanceAgeFactor[b] * (p.GrievanceFromHunger * hunger + p.GrievanceFromInsecurity * insecurity);
                c.Grievance = Clamp01(c.Grievance + gain * (1 - c.Grievance) - p.GrievanceDecay * c.Grievance);
            }
            s.Safety += (1 - s.Safety) * p.SafetyRecovery;

            // ---- 5. Riots ----
            double uRiot = rng.NextDouble(), uLeader = rng.NextDouble();
            if (season - s.LastRiotSeason < p.RiotCooldownSeasons) return;
            double gSum = 0, agg = 0, pat = 0; long adults = 0;
            for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
            {
                var c = s.Cohorts[b];
                gSum += c.Grievance * c.Count; adults += c.Count;
                agg += c.AxisMean(DefaultDefs.Aggression) * c.Count; pat += c.AxisMean(DefaultDefs.Patience) * c.Count;
            }
            if (adults <= 0) return;
            double g = gSum / adults;
            if (g <= p.RiotThreshold) return;
            double temperament = Math.Exp(p.RiotTemperament * (agg - pat) / adults);
            double riotChance = Math.Min(1.0, p.RiotRate * (g - p.RiotThreshold) / (1 - p.RiotThreshold) * temperament);
            if (uRiot >= riotChance) return;

            var riot = w.NewEvent(WorldEventType.Riot, s, g);
            foreach (var e in s.Recent)
            {
                bool kind = e.Type != WorldEventType.Riot && e.Type != WorldEventType.Promotion;
                bool recent = e.IsOpen || season - e.EndSeason <= p.RiotCauseWindow;
                if (kind && recent && !riot.Causes.Contains(e.Id)) riot.Causes.Add(e.Id);
            }
            Remember(s, riot, p);
            s.LastRiotSeason = season;

            // Leader: from an adult cohort, weighted by count x grievance (before the riot vents it).
            Cohort from = null;
            double pick = uLeader * gSum, acc = 0;
            for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
            {
                var c = s.Cohorts[b];
                acc += c.Grievance * c.Count;
                if (c.Count > 0) from = c;
                if (pick < acc && c.Count > 0) break;
            }
            foreach (var c in s.Cohorts) c.Grievance *= 1 - p.RiotRelief;

            if (from == null || w.Characters.Count >= p.NotableBudget || season < 0) return; // no notables in prehistory
            var req = new PromotionRequest
            {
                CohortKey = from.Key, CauseEventId = riot.Id, Season = season, CharacterId = w.NextCharacterId++,
                Temperature = p.RebelTemperature, Candidates = p.RebelCandidates, Profile = Profiles.Rebel(d),
            };
            var ch = w.Promoter.Promote(from, req);
            ch.Biography.Add("Season " + season + ": led a riot in settlement " + s.Id + " (event " + riot.Id + ").");
            w.Characters.Add(ch);
            var promo = w.NewEvent(WorldEventType.Promotion, s, 0);
            promo.CharacterId = ch.Id;
            promo.Causes.Add(riot.Id);
        }

        private static PopulationSlice Newborns(Settlement s, WorldDefs d, SimParams p, long n, Pcg32 rng)
        {
            int nA = d.Axes.Length, nS = d.Skills.Length, nT = d.Traits.Length;
            var slice = PopulationSlice.Empty(nA, nS, nT);
            // Pool the parent generation (fertile bands) for personality and traits.
            var pooled = new Stats.RunningStats[nA];
            for (int i = 0; i < nA; i++) pooled[i] = new Stats.RunningStats();
            var traits = new double[nT]; long parents = 0;
            for (int b = 0; b < s.Cohorts.Length; b++)
            {
                if (p.FertilityAnnual[b] <= 0) continue;
                var c = s.Cohorts[b];
                for (int i = 0; i < nA; i++) pooled[i].Merge(c.Axes[i]);
                for (int t = 0; t < nT; t++) traits[t] += c.TraitCounts[t];
                parents += c.Count;
            }
            for (int i = 0; i < nA; i++)
                slice.Axes[i] = Stats.RunningStats.FromMoments(n, pooled[i].Mean, pooled[i].StdDev);
            for (int k = 0; k < nS; k++)
                slice.Skills[k] = Stats.RunningStats.FromMoments(n, p.ChildSkillMean[k], Math.Sqrt(p.ChildSkillVar[k]));
            for (int t = 0; t < nT; t++)
            {
                double freq = parents > 0 ? Math.Max(0, traits[t]) / parents : 0;
                slice.TraitCounts[t] = StochasticRound(n * freq, rng);
            }
            return slice;
        }

        /// <summary>Labor-weighted mean skill of the working population.</summary>
        private static double MeanSkill(Settlement s, int skill, double[] weight)
        {
            double sum = 0, wsum = 0;
            for (int b = 0; b < s.Cohorts.Length; b++)
            {
                double wt = s.Cohorts[b].Count * weight[b];
                sum += wt * s.Cohorts[b].SkillMean(skill); wsum += wt;
            }
            return wsum > 0 ? sum / wsum : 0;
        }

        private static void Remember(Settlement s, WorldEvent e, SimParams p)
        {
            s.Recent.Add(e);
            s.Recent.RemoveAll(x => !x.IsOpen && e.Season - x.EndSeason > p.RiotCauseWindow);
        }

        /// <summary>floor(x) plus 1 with probability frac(x): integer counts that are right in expectation. One draw.</summary>
        public static long StochasticRound(double x, Pcg32 rng)
        {
            double u = rng.NextDouble();
            if (x <= 0) return 0;
            double f = Math.Floor(x);
            return (long)f + (u < x - f ? 1 : 0);
        }

        private static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }
    }

    /// <summary>Promotion profiles for the loop's triggers.</summary>
    public static class Profiles
    {
        /// <summary>Riot leader: ambitious, aggressive, impatient; defiant, not craven.</summary>
        public static PromotionProfile Rebel(WorldDefs d)
        {
            var p = PromotionProfile.Zeros(d);
            p.AxisWeights[DefaultDefs.Ambition] = 1.0; p.AxisWeights[DefaultDefs.Aggression] = 1.0; p.AxisWeights[DefaultDefs.Patience] = -0.5;
            p.SkillWeights[DefaultDefs.Leadership] = 0.5;
            p.TraitTilts[DefaultDefs.Defiant] = 3.0; p.TraitTilts[DefaultDefs.Craven] = 0.2;
            return p;
        }
    }
}
