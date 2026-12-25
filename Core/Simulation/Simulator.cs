using System;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;
using CivSim.Core.Promotion;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// The seasonal loop (DESIGN 4.8), per settlement:
    ///   1. environment: climate (each spring), plague, raids (defense from militia and soldiers, M5)
    ///   2. food: harvest and goods (once a year, Economy.Produce), consumption, spoilage, famine episodes
    ///   3. demography: deaths (baseline, hunger, plague, raid), births, aging between bands
    ///   4. needs: safety recovery, cohort grievance from hunger and insecurity
    ///   5. notables (M3): aging, death, standing, release from prison, fading back into the cohort
    ///   6. riots, led by an active leader or a newly promoted one (possibly an heir), and suppression
    ///   7. cohort groups (M4)
    /// Settlements are stepped in list order, each with its own RNG streams per season (population, notables, groups).
    /// Then Links.Step (M5): abandonment, trade, riot contagion, and each spring job changes, migration, founding and
    /// the spread of movements, along the map's links.
    /// </summary>
    public static class Simulator
    {
        private const ulong StreamTag = 0x5EA5, WorldStreamTag = 0xC11A, CharacterStreamTag = 0xC4A2, GroupStreamTag = 0x6A0B;

        /// <summary>Adult grievance, weighted by count and militancy: faction members count 1 + FactionMilitancy times.</summary>
        public static double AdultGrievance(World w, Settlement s)
        {
            var p = w.Params;
            double gw = 0, mw = 0;
            for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
                foreach (var c in s.Bands[b])
                {
                    double m = c.Count * (IsFaction(w, c) ? 1 + p.FactionMilitancy : 1.0);
                    gw += c.Grievance * m; mw += m;
                }
            return mw > 0 ? gw / mw : 0;
        }

        public static bool IsFaction(World w, Cohort c)
        {
            return c.Key.Group != 0 && w.Groups.TryGetValue(c.Key.Group, out var g) && g.Kind == GroupKind.Faction;
        }

        /// <summary>The cohort of a group and occupation in a band, created (empty, sharing the settlement's history) if
        /// missing. Groups (factions, splits) are farmers; group 0 holds one cohort per occupation, farmers first.</summary>
        public static Cohort GroupCohort(World w, Settlement s, int band, int group, int occupation = World.Occupation)
        {
            var c = s.Find(band, group, occupation);
            if (c != null) return c;
            var k = s.Main(band).Key;
            c = new Cohort(w.Defs, new CohortKey(k.Settlement, band, occupation, k.Culture, k.Faith, group), s.History);
            s.Bands[band].Add(c);
            return c;
        }

        /// <summary>M16 performance: when set (on this thread), called after each part of Step with the part's name, so a
        /// harness can time the systems (civsim bench --systems). Null otherwise; it changes nothing.</summary>
        [ThreadStatic] public static Action<string> Probe;

        public static void Step(World w)
        {
            var probe = Probe;
            CivSim.Core.Player.PlayerSystem.Step(w); // M13: influence, the storyteller, interventions in force set their hooks
            StepWorld(w);
            probe?.Invoke("player+world");
            foreach (var s in w.Settlements)
            {
                var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)s.Id, (ulong)(uint)w.Season, StreamTag));
                StepSettlement(w, s, rng);
            }
            probe?.Invoke("settlements");
            // Ideas see last year's trade, so they run before the links step resets it.
            if (World.SeasonOfYear(w.Season) == 0)
            {
                TradeSystem.Consume(w); // M11: last year's commodities are used up; supplies and prices for the year
                probe?.Invoke("trade.consume");
                IdeaSystem.Step(w); probe?.Invoke("ideas");
                ReligionSystem.Step(w); probe?.Invoke("religion");
                TechSystem.Step(w); probe?.Invoke("tech");
                NotableBudget.Step(w);
                LocalFigures.Step(w);
                foreach (var hs in w.Settlements) hs.Houses.RemoveAll(x => w.Season - x.Season > 4 * w.Params.HouseMemoryYears); // houses forgotten even where nobody ends now (M12: notables move)
                probe?.Invoke("budget+houses");
                MindSystem.Step(w); // M12: notables' needs, ambitions, ties and decisions, which press on what follows
                probe?.Invoke("mind");
                PolitySystem.Step(w); probe?.Invoke("polities");
                WarSystem.Step(w); probe?.Invoke("war");
                TradeSystem.Step(w); probe?.Invoke("trade");
                RouteSystem.Step(w); // M11: merchants, markets, accords; then roads, bandits, caravans
                probe?.Invoke("routes");
            }
            WarSystem.Campaign(w); // every season of war (M10)
            probe?.Invoke("war.campaign");
            Links.Step(w);
            probe?.Invoke("links");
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
            for (int b = 0; b < s.BandCount; b++) c += s.CountInBand(b) * p.ConsumptionShare[b];
            return c;
        }

        private static void StepSettlement(World w, Settlement s, Pcg32 rng)
        {
            var p = w.Params;
            var d = w.Defs;
            int season = w.Season;
            int nB = s.BandCount;
            long pop = s.Population;
            if (pop <= 0) return;

            // ---- 1. Environment ----
            if (World.SeasonOfYear(season) == 0)
            {
                double rho = p.ClimatePersistence;
                s.ClimateState = rho * s.ClimateState + Math.Sqrt(1 - rho * rho) * rng.NextGaussian();
                s.Climate = MixClimate(w.GlobalClimate, s.ClimateState, p) + s.PlayerClimate; // M13: the player's hand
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
                s.LastCrisis = plague; s.LastCrisisSeason = season;
                Remember(s, plague, p);
                s.History.Record(new CohortEvent { Id = plague.Id, Type = DefaultDefs.Plague, Season = season, Severity = plague.Severity, OtherParty = -1 });
            }

            WorldEvent raid = null;
            double storesPerCapita = s.FoodStores / pop + p.GoodsLure * (s.Goods / pop); // = GoodsPerCapita (pop > 0, unchanged so far)
            double raidChance = s.RaidRate * (p.RaidLureFloor + Math.Min(storesPerCapita, p.RaidLureCap)) * (1 + p.RivalryRaid * s.Rivalry);
            if (w.Realism) raidChance *= 1 - PolitySystem.Guard(w, s); // 6.41: a strong realm keeps bandits down
            if (uRaid < raidChance)
            {
                double defense = Economy.Defense(w, s, MeanSkill(s, DefaultDefs.Combat, p.LaborShare));
                double sev = (0.1 + 0.9 * raidSevDraw) * (1 - defense);
                raid = w.NewEvent(WorldEventType.Raid, s, sev);
                raid.OtherParty = raider;
                if (s.Rivalry > 0 && s.RivalryEvent > 0) raid.Causes.Add(s.RivalryEvent);
                Remember(s, raid, p);
                s.History.Record(new CohortEvent { Id = raid.Id, Type = DefaultDefs.Raid, Season = season, Severity = sev, OtherParty = raider });
                s.FoodStores *= 1 - p.RaidLoot * sev;
                s.Goods *= 1 - p.RaidLoot * sev;
                s.Safety *= 1 - p.RaidSafetyHit * sev;
                s.RaidsThisYear += sev;
            }

            // ---- 2. Food ----
            if (World.SeasonOfYear(season) == p.HarvestSeason)
            {
                double harvest = Economy.Produce(w, s);
                double ratio = harvest / Math.Max(1e-9, AnnualConsumption(s, p));
                s.Prosperity += p.ProsperitySmoothing * (ratio - s.Prosperity);
            }
            double need = AnnualConsumption(s, p) / 4.0;
            ReligionSystem.Relief(w, s, need);
            PolitySystem.Relief(w, s, need);
            double sat = need > 0 ? Math.Min(1.0, s.FoodStores / need) : 1.0;
            s.FoodStores = Math.Max(0.0, s.FoodStores - need) * (1 - p.Spoilage * s.TechSpoilage);
            s.FoodSatisfaction = sat;

            // Famine episodes: open below FamineStart, close (and enter cohort history) once food is back.
            if (sat < p.FamineStart)
            {
                if (s.OpenFamine == null)
                {
                    s.OpenFamine = w.NewEvent(WorldEventType.Famine, s, 0);
                    s.OpenFamine.IsOpen = true;
                    s.OpenFamine.Weighed = Hunger.Weigh(w, s);
                    ulong lever = CivSim.Core.Player.Levers.FamineCause(w, s); if (lever != 0) s.OpenFamine.Causes.Add(lever); // M13: the player's hand // M13
                    s.LastCrisis = s.OpenFamine; s.LastCrisisSeason = season;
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
            double plagueQ = plague != null ? p.PlagueMortality * plague.Severity * s.TechPlague * (1 - s.PlagueEase) : 0; // M13: eased by the player
            var hazardEvent = s.PlayerHazard > 0 && s.PlayerHazardEvent != 0 ? MindSystem.EventById(w, s.PlayerHazardEvent) : null;
            double raidQ = raid != null ? p.RaidDeathRate * raid.Severity : 0;
            var hazard = new Hazard[nB];
            for (int b = 0; b < nB; b++)
            {
                double qBase = 1 - Math.Pow(1 - p.MortalityAnnual[b], 0.25);
                double qHunger = hungerQ * p.HungerVulnerability[b];
                double qPlague = plagueQ * p.PlagueVulnerability[b];
                double qRaid = (b >= 1 && b <= p.AdultBandMax) ? raidQ : 0;
                double qPlayer = hazardEvent != null ? s.PlayerHazard : 0;
                double q = Math.Min(0.9, qBase + qHunger + qPlague + qRaid + qPlayer);
                hazard[b] = new Hazard { Base = qBase, Hunger = qHunger, Plague = qPlague, Raid = qRaid, Total = q };
                foreach (var c in s.Bands[b])
                {
                    long k = StochasticRound(c.Count * q, rng);
                    if (k <= 0) continue;
                    c.TakeInto(k, rng, null); // the dead: same draws and arithmetic as Take, nothing allocated
                    double extra = qHunger + qPlague + qRaid + qPlayer;
                    if (extra > 0)
                    {
                        // Attribute the deaths above baseline to their causes, in proportion.
                        double excess = k * extra / q;
                        if (s.OpenFamine != null) s.OpenFamine.Deaths += (long)Math.Round(excess * qHunger / extra);
                        if (plague != null) plague.Deaths += (long)Math.Round(excess * qPlague / extra);
                        if (raid != null) raid.Deaths += (long)Math.Round(excess * qRaid / extra);
                        if (hazardEvent != null) hazardEvent.Deaths += (long)Math.Round(excess * qPlayer / extra);
                    }
                }
            }

            // Births: newborns take the adults' personality distribution and trait frequencies, and childhood skills.
            double births = 0;
            for (int b = 0; b < nB; b++) births += s.CountInBand(b) * p.FertilityAnnual[b] / 4.0;
            births *= Math.Pow(sat, p.FertilityFoodPower);
            double preventive = (s.Prosperity - p.PreventiveLow) / (p.PreventiveHigh - p.PreventiveLow);
            births *= Math.Max(p.PreventiveMin, Math.Min(1.0, preventive));
            long nBorn = StochasticRound(births, rng);
            if (nBorn > 0) s.Main(0).Absorb(Newborns(s, d, p, nBorn, rng));

            // Aging: 1/40 of each cohort moves up per season (uniform ages within a band), oldest first so nobody moves
            // twice. A group's members move into the same group's cohort in the next band (created when needed).
            var slice = _agingSlice; // reused (M16: across settlements too, on this thread): TakeInto overwrites it whole
            if (slice == null || slice.Axes.Length != d.Axes.Length || slice.Skills.Length != d.Skills.Length || slice.TraitCounts.Length != d.Traits.Length)
                _agingSlice = slice = PopulationSlice.Empty(d.Axes.Length, d.Skills.Length, d.Traits.Length);
            for (int b = nB - 2; b >= 0; b--)
            {
                var list = s.Bands[b];
                for (int ci = 0; ci < list.Count; ci++)
                {
                    var c = list[ci];
                    long k = StochasticRound(c.Count / (double)(AgeBands.Width * 4), rng);
                    if (k <= 0) continue;
                    c.TakeInto(k, rng, slice);
                    for (int sk = 0; sk < slice.Skills.Length; sk++) slice.Skills[sk].Shift(p.SkillGrowth[b + 1][sk], p.SkillGrowthVar[b + 1][sk]);
                    if (c.Key.Occupation != Economy.Farmer) slice.Skills[Economy.PrimarySkill(c.Key.Occupation)].Shift(p.OccupationSkillBonus[b + 1], 0);
                    GroupCohort(w, s, b + 1, c.Key.Group, c.Key.Occupation).Absorb(slice);
                }
            }

            // ---- 4. Needs ----
            double insecurity = 1 - s.Safety;
            double consolation = 1 + p.IdeaConsolation * Math.Max(0, IdeaSystem.Effect(s, DefaultDefs.Patience)); // ideas console, never embitter
            for (int b = 0; b < nB; b++)
            {
                double gain = p.GrievanceAgeFactor[b] * (p.GrievanceFromHunger * hunger + p.GrievanceFromInsecurity * insecurity);
                foreach (var c in s.Bands[b])
                {
                    double decay = p.GrievanceDecay * (IsFaction(w, c) ? p.FactionGrievanceDecay : 1.0) * consolation;
                    double g0 = gain + p.GrievanceAgeFactor[b] * (ReligionSystem.Persecution(w, s, c) + s.PolityBurden + s.WarBurden
                        + (c.Key.Occupation != Economy.Merchant ? p.InequalityGrievance * s.Inequality : 0) // M11: envy of the merchants
                        + s.Agitation); // M12: a notable stirring the people
                    c.Grievance = Clamp01(c.Grievance + g0 * (1 - c.Grievance) - decay * c.Grievance);
                }
            }
            s.Safety += (1 - s.Safety) * p.SafetyRecovery;

            // ---- 5. Notables, then cohort groups (factions, statistical splits, merges) ----
            var crng = new Pcg32(SeedMix.Of(w.Seed, (ulong)s.Id, (ulong)(uint)season, CharacterStreamTag));
            StepNotables(w, s, hazard, plague, raid, AdultGrievance(w, s), crng);
            Families.Step(w, s, hazard, plague, raid);
            if (s.GroupIds.Count > 0 || s.Notables.Count > 0 || World.SeasonOfYear(season) == 0)
                Groups.Step(w, s, new Pcg32(SeedMix.Of(w.Seed, (ulong)s.Id, (ulong)(uint)season, GroupStreamTag)));

            // Adults for riots: temperament and the leader draw; the riot grievance g is weighted by militancy.
            double gSum = 0, agg = 0, pat = 0; long adults = 0;
            for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
                foreach (var c in s.Bands[b])
                {
                    gSum += c.Grievance * c.Count; adults += c.Count;
                    agg += c.AxisMean(DefaultDefs.Aggression) * c.Count; pat += c.AxisMean(DefaultDefs.Patience) * c.Count;
                }
            double g = AdultGrievance(w, s);

            // ---- 6. Riots ----
            double uRiot = rng.NextDouble(), uLeader = rng.NextDouble();
            if (season - s.LastRiotSeason < p.RiotCooldownSeasons) return;
            if (adults <= 0) return;
            Character lead = null;
            foreach (var n in s.Notables)
                if (n.Status == CharacterStatus.Active && n.Role == CharacterRole.Rebel && (lead == null || n.Standing > lead.Standing)) lead = n;
            double S = lead != null ? lead.Standing : 0;
            double threshold = p.RiotThreshold - p.LeaderThresholdDrop * S + ReligionSystem.Order(w, s) + PolitySystem.Order(w, s) + LocalFigures.Order(w, s);
            if (g <= threshold) return;
            double temperament = Math.Exp(p.RiotTemperament * ((agg - pat) / adults
                + p.IdeaTemperament * (IdeaSystem.Effect(s, DefaultDefs.Aggression) - IdeaSystem.Effect(s, DefaultDefs.Patience))));
            double riotChance = Math.Min(1.0, p.RiotRate * (g - threshold) / (1 - threshold) * temperament * (1 + p.LeaderRiotBoost * S));
            if (uRiot >= riotChance) return;

            var riot = w.NewEvent(WorldEventType.Riot, s, g);
            WorldEvent older = null;
            foreach (var e in s.Recent)
            {
                bool kind = e.Type == WorldEventType.Famine || e.Type == WorldEventType.Plague || e.Type == WorldEventType.Raid
                         || e.Type == WorldEventType.Suppression || (e.Type == WorldEventType.Riot && e.Settlement != s.Id)
                         || (e.Type == WorldEventType.Faction && e.Settlement == s.Id && e.Detail != null && e.Detail.StartsWith("branch"));
                if (!kind) continue;
                bool recent = e.IsOpen || season - e.EndSeason <= p.RiotCauseWindow;
                if (recent) { if (!riot.Causes.Contains(e.Id)) riot.Causes.Add(e.Id); }
                else if (season - e.EndSeason <= p.RiotMemoryWindow && (older == null || e.EndSeason >= older.EndSeason)) older = e;
            }
            // Grievance outlasts the cause window: fall back to the latest older grievance.
            if (riot.Causes.Count == 0 && older != null) riot.Causes.Add(older.Id);
            // An established leader's agitation: their previous riot.
            if (lead != null && S >= p.LeaderMinStanding && season >= 0)
                for (int i = s.Recent.Count - 1; i >= 0; i--)
                    if (s.Recent[i].Type == WorldEventType.Riot && s.Recent[i].CharacterId == lead.Id) { riot.Causes.Add(s.Recent[i].Id); break; }
            Remember(s, riot, p);
            w.RiotsThisSeason.Add(riot);
            s.LastRiotSeason = season;
            double uHeir = crng.NextDouble(), uHouse = crng.NextDouble();

            // An established leader leads the riot; no one new rises.
            if (lead != null && S >= p.LeaderMinStanding && season >= 0)
            {
                foreach (var c in s.AllCohorts) c.Grievance *= 1 - p.RiotRelief;
                riot.CharacterId = lead.Id;
                lead.RiotsLed++;
                lead.Standing += p.StandingRiotBoost * (1 - lead.Standing);
                lead.PeakStanding = Math.Max(lead.PeakStanding, lead.Standing);
                lead.QuietSeasons = 0;
                lead.Biography.Add("Season " + season + ": led another riot in settlement " + s.Id + " (event " + riot.Id + ").");
                Suppress(w, s, lead, riot, crng);
                return;
            }

            // Otherwise a new leader: from an adult cohort, weighted by count x grievance (before the riot vents it).
            Cohort from = null;
            double pick = uLeader * gSum, acc = 0;
            for (int b = p.AdultBandMin; b <= p.AdultBandMax && !(from != null && pick < acc); b++)
                foreach (var c in s.Bands[b])
                {
                    acc += c.Grievance * c.Count;
                    if (c.Count > 0) from = c;
                    if (pick < acc && c.Count > 0) break;
                }
            foreach (var c in s.AllCohorts) c.Grievance *= 1 - p.RiotRelief;

            if (from == null || season < 0 || !NotableBudget.Allow(w, s, CharacterRole.Rebel)) return; // no notables in prehistory
            // Lazy heirs: if the settlement remembers a house, the new leader may be its heir.
            House house = null;
            if (s.Houses.Count > 0 && uHeir < p.HeirChance)
            {
                double tot = 0;
                foreach (var hh in s.Houses) if (!hh.Merchant) tot += hh.PeakStanding + 1e-9;
                double pickH = uHouse * tot, accH = 0;
                if (tot > 0) foreach (var hh in s.Houses) { if (hh.Merchant) continue; accH += hh.PeakStanding + 1e-9; house = hh; if (pickH < accH) break; }
            }
            var req = new PromotionRequest
            {
                CohortKey = from.Key, CauseEventId = riot.Id, Season = season, CharacterId = w.NextCharacterId++,
                Temperature = p.RebelTemperature, Candidates = p.RebelCandidates, Profile = Profiles.Rebel(d),
                InheritAxes = house != null ? house.BaseAxes : null, Heritability = p.Heritability,
            };
            var child = house != null ? Families.HeirIn(w, s, house.Id) : null; // a child of the house first
            if (child != null) from = Families.Prepare(w, child, req) ?? from;
            var ch = w.Promoter.Promote(from, req);
            if (req.Born.HasValue) Families.Risen(w, child, ch);
            IdeaSystem.TakeIdeas(w, from, ch, rng);
            ch.Settlement = s.Id;
            ch.RoseSeason = season;
            ch.Standing = ch.PeakStanding = p.LeaderInitialStanding;
            ch.RiotsLed = 1;
            if (house != null)
            {
                ch.HouseId = house.Id; ch.HeirOf = house.LastMember;
                ch.Biography.Add("Heir to the house of character " + house.Id + (house.LastMember != house.Id ? " (after character " + house.LastMember + ")" : "") + ".");
            }
            ch.Biography.Add("Season " + season + ": led a riot in settlement " + s.Id + " (event " + riot.Id + ").");
            w.Characters.Add(ch);
            s.Notables.Add(ch);
            w.LivingNotables++;
            NotableBudget.Admitted(w, ch);
            Families.Household(w, ch);
            riot.CharacterId = ch.Id;
            var promo = w.NewEvent(WorldEventType.Promotion, s, 0);
            promo.CharacterId = ch.Id;
            promo.Causes.Add(riot.Id);
            if (house != null) promo.Detail = "heir to house " + house.Id;
            var taken = Groups.TakeOver(w, s, ch);
            if (taken != null) promo.Detail = (promo.Detail != null ? promo.Detail + "; " : "") + "takes over the movement of character " + taken.FounderId;
            Suppress(w, s, ch, riot, crng);
        }

        /// <summary>A notable's mortality hazard this season, by cause.</summary>
        internal struct Hazard { public double Base, Hunger, Plague, Raid, Total; }

        /// <summary>Notables living here: death (same hazards as their age band), aging and skills (each spring), prison
        /// release, standing, and fading back into the cohort. Fixed draw order: two draws per notable, in promotion order.</summary>
        private static void StepNotables(World w, Settlement s, Hazard[] hazard, WorldEvent plague, WorldEvent raid, double g, Pcg32 crng)
        {
            var p = w.Params;
            int season = w.Season, nB = s.BandCount;
            bool spring = World.SeasonOfYear(season) == 0;
            double push = Math.Max(0, (g - p.StandingGrievanceFloor) / (1 - p.StandingGrievanceFloor));
            for (int i = 0; i < s.Notables.Count; i++)
            {
                var ch = s.Notables[i];
                double uDeath = crng.NextDouble(), uCause = crng.NextDouble();
                var hz = hazard[Band(ch, nB)];
                if (uDeath < hz.Total)
                {
                    // Cause in proportion to the hazard terms.
                    double x = uCause * (hz.Base + hz.Hunger + hz.Plague + hz.Raid);
                    WorldEvent cause = null; string how = "died aged " + ch.AgeYears;
                    if (x >= hz.Base)
                    {
                        x -= hz.Base;
                        if (x < hz.Hunger) { cause = s.OpenFamine; how = "died of hunger aged " + ch.AgeYears; }
                        else if (x < hz.Hunger + hz.Plague) { cause = plague; how = "died of plague aged " + ch.AgeYears; }
                        else { cause = raid; how = "killed in a raid aged " + ch.AgeYears; }
                        if (cause != null) cause.Deaths++;
                    }
                    Die(w, s, ch, cause, how);
                    i--;
                    continue;
                }
                if (spring)
                {
                    int before = Band(ch, nB);
                    ch.AgeYears++;
                    int after = Band(ch, nB);
                    if (after != before)
                        for (int k = 0; k < ch.SkillLevels.Length; k++)
                            ch.SkillLevels[k] = Math.Max(0, Math.Min(w.Defs.SkillMax, ch.SkillLevels[k] + p.SkillGrowth[after][k]));
                }
                if (ch.Status == CharacterStatus.Imprisoned)
                {
                    ch.Standing *= 1 - p.StandingDecay;
                    if (season < ch.ReleaseSeason) continue;
                    ch.Status = CharacterStatus.Active;
                    ch.QuietSeasons = 0;
                    ch.Biography.Add("Season " + season + ": released from prison.");
                }
                if (ch.Role == CharacterRole.Priest)
                {
                    // A high priest's standing is their temple's authority; without a temple they fade like anyone.
                    var t = ReligionSystem.TempleOf(w, s);
                    if (t != null && t.HighPriest == ch.Id) { ch.Standing = t.Authority; ch.PeakStanding = Math.Max(ch.PeakStanding, ch.Standing); ch.QuietSeasons = 0; continue; }
                }
                if (ch.Role == CharacterRole.Ruler)
                {
                    // A ruler's standing is their polity's legitimacy; rulers don't fade.
                    var pol = PolitySystem.Of(w, s);
                    if (pol != null && pol.Ruler == ch.Id) { ch.Standing = pol.Legitimacy; ch.PeakStanding = Math.Max(ch.PeakStanding, ch.Standing); ch.QuietSeasons = 0; continue; }
                }
                double drive = push;
                if (ch.Role == CharacterRole.Priest) drive = 0;
                else if (ch.Role == CharacterRole.General) drive = PolitySystem.Of(w, s) is Polity gp && gp.AtWar > 0 ? p.GeneralWarDrive : 0; // generals fade in peace
                else if (ch.Role == CharacterRole.Prophet) drive = ch.FoundedIdea > 0 ? Math.Min(1, 2 * IdeaSystem.Share(s, ch.FoundedIdea)) : 0;
                else if (ch.Role == CharacterRole.Merchant) drive = TradeSystem.MerchantDrive(w, s); // M11: a fortune rises and falls with trade
                else if (SimParams.LocalRole(ch.Role)) drive = LocalFigures.Drive(w, s, ch);
                ch.Standing = ch.Standing * (1 - p.StandingDecay) + p.StandingGain * drive * (1 - ch.Standing);
                ch.PeakStanding = Math.Max(ch.PeakStanding, ch.Standing);
                ch.QuietSeasons = ch.Standing < p.DemoteStanding ? ch.QuietSeasons + 1 : 0;
                if (ch.QuietSeasons >= 4 * p.DemoteQuietYears)
                {
                    Return(w, s, ch);
                    i--;
                }
            }
        }

        private static int Band(Character ch, int nB) { return Math.Max(0, Math.Min(nB - 1, ch.AgeYears / AgeBands.Width)); }

        /// <summary>After a riot: the authorities may suppress its leader (execution or prison).</summary>
        private static void Suppress(World w, Settlement s, Character ch, WorldEvent riot, Pcg32 crng)
        {
            var p = w.Params;
            double u = crng.NextDouble(), uExec = crng.NextDouble(), uYears = crng.NextDouble();
            var cohort = s.Main(Band(ch, s.BandCount));
            double aggZ = Math.Max(-3, Math.Min(3, cohort.AxisZ(DefaultDefs.Aggression, ch.EffectiveAxes(w.Defs)[DefaultDefs.Aggression])));
            var temple = ReligionSystem.TempleOf(w, s);
            double legitimacy = (1 + (temple != null ? p.TempleLegitimacy * temple.Authority : 0)) * PolitySystem.Suppression(w, s);
            double chance = Math.Min(0.95, p.SuppressionRate * (0.5 + ch.Standing) * Math.Exp(p.SuppressionAggression * aggZ) * legitimacy);
            if (u >= chance) return;
            var ev = w.NewEvent(WorldEventType.Suppression, s, ch.Standing);
            ev.CharacterId = ch.Id;
            ev.Causes.Add(riot.Id);
            Remember(s, ev, p);
            if (uExec < p.ExecutionShare)
            {
                ev.Detail = "executed";
                PolitySystem.Suppressed(w, s, true);
                Die(w, s, ch, ev, "executed aged " + ch.AgeYears);
                // A martyr: the settlement's adults are angrier.
                for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
                    foreach (var c in s.Bands[b]) c.Grievance = Clamp01(c.Grievance + p.MartyrGrievance * (1 - c.Grievance));
            }
            else
            {
                int years = p.PrisonYearsMin + (int)Math.Floor(uYears * (p.PrisonYearsMax - p.PrisonYearsMin + 1));
                years = Math.Min(years, p.PrisonYearsMax);
                ch.Status = CharacterStatus.Imprisoned;
                ch.ReleaseSeason = w.Season + 4 * years;
                ev.Detail = "imprisoned " + years + " years";
                ch.Biography.Add("Season " + w.Season + ": imprisoned for " + years + " years (event " + ev.Id + ").");
            }
        }

        /// <summary>Death by another's hand (a deposed ruler, M9).</summary>
        internal static void Kill(World w, Settlement s, Character ch, WorldEvent cause, string how) { Die(w, s, ch, cause, how); }

        private static void Die(World w, Settlement s, Character ch, WorldEvent cause, string how)
        {
            ch.Status = CharacterStatus.Dead;
            ch.EndSeason = w.Season;
            var ev = w.NewEvent(WorldEventType.Death, s, 0);
            ev.CharacterId = ch.Id;
            ev.Detail = how;
            if (cause != null) ev.Causes.Add(cause.Id);
            ch.Biography.Add("Season " + w.Season + ": " + how + " (event " + ev.Id + ").");
            End(w, s, ch);
        }

        /// <summary>Demotion (Q-D2): a faded leader rejoins their current age band with their current values (Q-D1).</summary>
        private static void Return(World w, Settlement s, Character ch)
        {
            var home = GroupCohort(w, s, Band(ch, s.BandCount), 0, ch.CohortOrigin.Occupation);
            w.Promoter.Demote(home, ch);
            IdeaSystem.ReturnIdeas(w, home, ch);
            ch.Status = CharacterStatus.Returned;
            ch.EndSeason = w.Season;
            var ev = w.NewEvent(WorldEventType.Return, s, 0);
            ev.CharacterId = ch.Id;
            ev.Detail = "faded back into the population aged " + ch.AgeYears;
            ch.Biography.Add("Season " + w.Season + ": " + ev.Detail + " (event " + ev.Id + ").");
            End(w, s, ch);
        }

        /// <summary>A leader's story ends: off the living list, and their house is remembered for later heirs.</summary>
        private static void End(World w, Settlement s, Character ch)
        {
            var p = w.Params;
            s.Notables.Remove(ch);
            w.LivingNotables--;
            RelationSystem.OnEnd(w, ch); // M12: clients lose a patron, feuds pass to the house
            var faction = Groups.LeadersFaction(w, ch);
            if (faction != null)
            {
                faction.LeaderId = -1; // the movement is leaderless; a later leader may take it over
                foreach (var bid in faction.Branches) if (w.Groups[bid].LeaderId == ch.Id) w.Groups[bid].LeaderId = -1;
            }
            if (ch.Role != CharacterRole.Rebel && ch.Role != CharacterRole.Merchant) { s.Houses.RemoveAll(x => w.Season - x.Season > 4 * p.HouseMemoryYears); return; } // houses are rebel dynasties and merchant houses (M11)
            int id = ch.HouseId >= 0 ? ch.HouseId : ch.Id;
            ch.HouseId = id;
            var house = s.Houses.Find(x => x.Id == id);
            if (house == null) { house = new House { Id = id, Merchant = ch.Role == CharacterRole.Merchant }; s.Houses.Add(house); }
            else { s.Houses.Remove(house); s.Houses.Add(house); }
            house.LastMember = ch.Id;
            house.Season = w.Season;
            house.BaseAxes = (double[])ch.BaseAxes.Clone();
            house.PeakStanding = Math.Max(house.PeakStanding, ch.PeakStanding);
            s.Houses.RemoveAll(x => w.Season - x.Season > 4 * p.HouseMemoryYears);
        }

        private static PopulationSlice Newborns(Settlement s, WorldDefs d, SimParams p, long n, Pcg32 rng)
        {
            int nA = d.Axes.Length, nS = d.Skills.Length, nT = d.Traits.Length;
            // M16 performance: the slice and the pools are scratch reused on this thread (the caller absorbs the slice at
            // once); each is reset to what a fresh one would hold, so the arithmetic is unchanged.
            var sc = _births;
            if (sc == null || sc.Slice.Axes.Length != nA || sc.Slice.Skills.Length != nS || sc.Slice.TraitCounts.Length != nT)
                _births = sc = new BirthScratch(nA, nS, nT);
            var slice = sc.Slice;
            var pooled = sc.Pooled;
            for (int i = 0; i < nA; i++) { pooled[i].N = 0; pooled[i].Sum = 0; pooled[i].SumSq = 0; }
            var traits = sc.Traits; Array.Clear(traits, 0, nT); long parents = 0;
            var ideas = sc.Ideas; ideas.Clear();
            for (int b = 0; b < s.BandCount; b++)
            {
                if (p.FertilityAnnual[b] <= 0) continue;
                foreach (var c in s.Bands[b])
                {
                    for (int i = 0; i < nA; i++) pooled[i].Merge(c.Axes[i]);
                    for (int t = 0; t < nT; t++) traits[t] += c.TraitCounts[t];
                    ideas.Merge(c.Ideas);
                    parents += c.Count;
                }
            }
            for (int i = 0; i < nA; i++)
                slice.Axes[i].SetMoments(n, pooled[i].Mean, pooled[i].StdDev);
            for (int k = 0; k < nS; k++)
                slice.Skills[k].SetMoments(n, p.ChildSkillMean[k], Math.Sqrt(p.ChildSkillVar[k]));
            for (int t = 0; t < nT; t++)
            {
                double freq = parents > 0 ? Math.Max(0, traits[t]) / parents : 0;
                slice.TraitCounts[t] = StochasticRound(n * freq, rng);
            }
            // Children are raised in their parents' beliefs and customs.
            if (parents > 0 && ideas.Count > 0) ideas.PortionInto(Math.Min(n, parents), parents, rng, slice.Ideas);
            else slice.Ideas.Clear();
            slice.Grievance = 0;
            return slice;
        }

        private sealed class BirthScratch
        {
            public readonly PopulationSlice Slice;
            public readonly Stats.RunningStats[] Pooled;
            public readonly double[] Traits;
            public readonly IdeaSet Ideas = new IdeaSet();
            public BirthScratch(int nA, int nS, int nT)
            {
                Slice = PopulationSlice.Empty(nA, nS, nT);
                Slice.Ideas = new IdeaSet();
                Pooled = new Stats.RunningStats[nA];
                for (int i = 0; i < nA; i++) Pooled[i] = new Stats.RunningStats();
                Traits = new double[nT];
            }
        }

        [ThreadStatic] private static BirthScratch _births;
        [ThreadStatic] private static PopulationSlice _agingSlice;

        /// <summary>Labor-weighted mean skill of the working population.</summary>
        private static double MeanSkill(Settlement s, int skill, double[] weight)
        {
            double sum = 0, wsum = 0;
            for (int b = 0; b < s.BandCount; b++)
                foreach (var c in s.Bands[b])
                {
                    double wt = c.Count * weight[b];
                    sum += wt * c.SkillMean(skill); wsum += wt;
                }
            return wsum > 0 ? sum / wsum : 0;
        }

        private static bool IsLivingLeader(Settlement s, int id)
        {
            foreach (var n in s.Notables) if (n.Id == id) return true;
            return false;
        }

        internal static void Remember(Settlement s, WorldEvent e, SimParams p)
        {
            s.Recent.Add(e);
            s.Recent.RemoveAll(x => !x.IsOpen && e.Season - x.EndSeason > Math.Max(p.RiotCauseWindow, p.RiotMemoryWindow)
                && !(x.Type == WorldEventType.Riot && x.CharacterId >= 0 && IsLivingLeader(s, x.CharacterId)));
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
        /// <summary>A movement's followers: aggressive, impatient, somewhat ambitious (milder than the leader's profile).</summary>
        public static PromotionProfile Follower(WorldDefs d)
        {
            var p = PromotionProfile.Zeros(d);
            p.AxisWeights[DefaultDefs.Aggression] = 0.6; p.AxisWeights[DefaultDefs.Patience] = -0.4; p.AxisWeights[DefaultDefs.Ambition] = 0.2;
            return p;
        }

        /// <summary>High priest (M7): orthodox, kind, patient; zealous, not cruel.</summary>
        public static PromotionProfile Priest(WorldDefs d)
        {
            var p = PromotionProfile.Zeros(d);
            p.AxisWeights[DefaultDefs.Orthodoxy] = 1.0; p.AxisWeights[DefaultDefs.Empathy] = 0.6; p.AxisWeights[DefaultDefs.Patience] = 0.4;
            p.SkillWeights[DefaultDefs.Leadership] = 0.3;
            p.TraitTilts[DefaultDefs.Zealot] = 2.0; p.TraitTilts[DefaultDefs.Cruel] = 0.5;
            return p;
        }

        /// <summary>Prophet (M7): curious and visionary or zealous, raised by a crisis.</summary>
        public static PromotionProfile Prophet(WorldDefs d)
        {
            var p = PromotionProfile.Zeros(d);
            p.AxisWeights[DefaultDefs.Curiosity] = 0.8; p.AxisWeights[DefaultDefs.Empathy] = 0.4; p.AxisWeights[DefaultDefs.Ambition] = 0.4;
            p.TraitTilts[DefaultDefs.Visionary] = 3.0; p.TraitTilts[DefaultDefs.Zealot] = 2.0;
            return p;
        }

        /// <summary>Ruler (M9): ambitious, able to lead, patient enough to hold power.</summary>
        public static PromotionProfile Ruler(WorldDefs d)
        {
            var p = PromotionProfile.Zeros(d);
            p.AxisWeights[DefaultDefs.Ambition] = 0.8; p.AxisWeights[DefaultDefs.Patience] = 0.3; p.AxisWeights[DefaultDefs.Aggression] = 0.2;
            p.SkillWeights[DefaultDefs.Leadership] = 0.8;
            p.TraitTilts[DefaultDefs.Craven] = 0.5;
            return p;
        }

        /// <summary>General (M10): skilled in combat and leadership, aggressive, brave.</summary>
        public static PromotionProfile General(WorldDefs d)
        {
            var p = PromotionProfile.Zeros(d);
            p.AxisWeights[DefaultDefs.Aggression] = 0.6; p.AxisWeights[DefaultDefs.Ambition] = 0.4;
            p.SkillWeights[DefaultDefs.Combat] = 1.0; p.SkillWeights[DefaultDefs.Leadership] = 0.6;
            p.TraitTilts[DefaultDefs.Brave] = 3.0; p.TraitTilts[DefaultDefs.Craven] = 0.2;
            return p;
        }

        /// <summary>Merchant (M11): ambitious, patient, curious; a leader's way with people.</summary>
        public static PromotionProfile Merchant(WorldDefs d)
        {
            var p = PromotionProfile.Zeros(d);
            p.AxisWeights[DefaultDefs.Ambition] = 0.8; p.AxisWeights[DefaultDefs.Patience] = 0.4; p.AxisWeights[DefaultDefs.Curiosity] = 0.4;
            p.SkillWeights[DefaultDefs.Leadership] = 0.6;
            return p;
        }

        /// <summary>Governor: able to lead, patient, ambitious enough to want office; keeps to the old ways.</summary>
        public static PromotionProfile Governor(WorldDefs d)
        {
            var p = PromotionProfile.Zeros(d);
            p.AxisWeights[DefaultDefs.Patience] = 0.6; p.AxisWeights[DefaultDefs.Ambition] = 0.4; p.AxisWeights[DefaultDefs.Orthodoxy] = 0.3;
            p.SkillWeights[DefaultDefs.Leadership] = 0.8;
            p.TraitTilts[DefaultDefs.Defiant] = 0.3;
            return p;
        }

        /// <summary>Great landowner: a skilled farmer, ambitious and patient; keeps what they have.</summary>
        public static PromotionProfile Landowner(WorldDefs d)
        {
            var p = PromotionProfile.Zeros(d);
            p.AxisWeights[DefaultDefs.Ambition] = 0.6; p.AxisWeights[DefaultDefs.Patience] = 0.5; p.AxisWeights[DefaultDefs.Empathy] = -0.3;
            p.SkillWeights[DefaultDefs.Farming] = 0.8;
            p.TraitTilts[DefaultDefs.Hoarder] = 2.0;
            return p;
        }

        /// <summary>Scholar: learned and curious, patient, not violent.</summary>
        public static PromotionProfile Scholar(WorldDefs d)
        {
            var p = PromotionProfile.Zeros(d);
            p.AxisWeights[DefaultDefs.Curiosity] = 1.0; p.AxisWeights[DefaultDefs.Patience] = 0.4; p.AxisWeights[DefaultDefs.Aggression] = -0.4;
            p.SkillWeights[DefaultDefs.Scholarship] = 1.0;
            return p;
        }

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
