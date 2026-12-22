using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

namespace CivSim.Viewer
{
    /// <summary>
    /// A small history the viewer records for itself while the world runs (Core keeps no time series). Call AfterStep
    /// after every season; when a year completes it takes one sample: world population, live settlements, standing
    /// temples and the famines, riots and raids that began that year; the holders of every idea that has ever been
    /// among the most held (TrackedIdeas at a sample); and each settlement's population, food stores (in years of
    /// need) and majority belief. Technology (M8): the mean techniques known per live settlement, the median soil
    /// quality of live settlements, the inventions and losses that year, and each settlement's techniques known and
    /// soil quality. Polities (M9): polities standing, the share of live settlements in a standing polity, the mean
    /// legitimacy of standing polities, and each settlement's polity (0: independent). Wars (M10): wars going on, the
    /// battles, conquests and battle deaths (Battle events' Deaths) of each year, and per settlement the war its
    /// polity is in (0: peace) and how many times it was conquered that year. Trade (M11): the value moved along all
    /// links in the year (TradeRoute.ValueYear, read after the year's last season), roads, market towns, the mean
    /// supply of salt and of metals where wanted, banditry events that year, and per settlement whether it is a market
    /// town. Character AI (M12): decisions taken that year by category (Decision events, the category of their
    /// ActionKind), assassinations (Assassination events), ambitions achieved and failed (Ambition events with Detail
    /// "achieved", or "failed" / "gave up"), and the mean mood of active notables at the sample. Player agency (M13):
    /// the player's influence and the storyteller's pool at the sample, interventions made that year by lever group
    /// (Intervention events, the category of the LeverKind named in Action), the deaths in events traced back to the
    /// player's interventions (Consequences.Hand: each event counted once) at the sample, and the scenario's score and
    /// progress (NaN with none). Read-only over the world: no RNG, no state changes.
    ///
    /// Memory is bounded: when Capacity samples are held, neighbouring pairs merge (levels keep the later value, counts
    /// add up) and each later sample covers twice as many years (Stride). So below Capacity years there is exactly one
    /// sample per simulated year. Values are floats; float.NaN marks "not recorded" (an idea before it was tracked, a
    /// settlement before it was founded).
    /// </summary>
    public sealed class HistoryRecorder
    {
        public const int Capacity = 1000;
        /// <summary>The most held ideas at each sample start being tracked (and stay tracked).</summary>
        public const int TrackedIdeas = 10;

        /// <summary>Last year each sample covers, and how many years it covers.</summary>
        public readonly List<int> Years = new List<int>();
        public readonly List<int> Spans = new List<int>();
        public readonly List<float> Population = new List<float>();
        public readonly List<float> Settlements = new List<float>();
        public readonly List<float> Temples = new List<float>();
        /// <summary>Events that began in the years a sample covers (divide by Spans for a yearly rate).</summary>
        public readonly List<float> Famines = new List<float>();
        public readonly List<float> Riots = new List<float>();
        public readonly List<float> Raids = new List<float>();
        public readonly List<float> Inventions = new List<float>();
        public readonly List<float> Losses = new List<float>();
        /// <summary>Mean techniques known per live settlement, and the median soil quality of live settlements.</summary>
        public readonly List<float> MeanTechs = new List<float>();
        public readonly List<float> MedianSoil = new List<float>();
        /// <summary>Standing polities, the share (0..1) of live settlements in one, and their mean legitimacy (NaN: none).</summary>
        public readonly List<float> PolitiesStanding = new List<float>();
        public readonly List<float> InPolityShare = new List<float>();
        public readonly List<float> MeanLegitimacy = new List<float>();
        /// <summary>Wars going on at the sample; battles, conquests and battle deaths in the years it covers.</summary>
        public readonly List<float> WarsActive = new List<float>();
        public readonly List<float> Battles = new List<float>();
        public readonly List<float> Conquests = new List<float>();
        public readonly List<float> BattleDeaths = new List<float>();
        /// <summary>Trade (M11): value moved along all links in the sample's last year (in food), roads, live market towns,
        /// mean salt and metal supply where wanted (0..1; NaN when none wanted), and Banditry events in the years covered.</summary>
        public readonly List<float> TradeValue = new List<float>();
        public readonly List<float> Roads = new List<float>();
        public readonly List<float> MarketTowns = new List<float>();
        public readonly List<float> SaltSupply = new List<float>();
        public readonly List<float> MetalSupply = new List<float>();
        public readonly List<float> Banditry = new List<float>();
        /// <summary>Character AI (M12): Decision events per ActionCategory (Political, Economic, Faith, War order) in the
        /// years covered; Assassination events; Ambition events achieved and failed (or given up); and the mean Mood of
        /// active notables at the sample (NaN when there are none).</summary>
        public readonly List<float>[] Decisions = { new List<float>(), new List<float>(), new List<float>(), new List<float>() };
        public readonly List<float> Assassinations = new List<float>();
        public readonly List<float> AmbitionsAchieved = new List<float>();
        public readonly List<float> AmbitionsFailed = new List<float>();
        public readonly List<float> MeanMood = new List<float>();
        /// <summary>Player agency (M13): influence and the storyteller's pool at the sample; Intervention events per
        /// LeverCategory (Climate, Disease, Land, People, Realm, Fate order) in the years covered, by the player and the storyteller
        /// together; deaths in events traced back to the player's interventions (Consequences.Hand) at the sample; the
        /// scenario's score and progress (NaN: none).</summary>
        public readonly List<float> Influence = new List<float>();
        public readonly List<float> StorytellerPool = new List<float>();
        public readonly List<float>[] Interventions = NewSeries(Categories);
        static List<float>[] NewSeries(int n) { var a = new List<float>[n]; for (int i = 0; i < n; i++) a[i] = new List<float>(); return a; }
        public readonly List<float> InterventionDeaths = new List<float>();
        public readonly List<float> ScenarioScore = new List<float>();
        public readonly List<float> ScenarioProgress = new List<float>();
        /// <summary>Holders per tracked idea id, aligned with Years.</summary>
        public readonly Dictionary<int, List<float>> IdeaHolders = new Dictionary<int, List<float>>();
        /// <summary>Per settlement id, aligned with Years.</summary>
        public readonly Dictionary<int, List<float>> SettlementPopulation = new Dictionary<int, List<float>>();
        public readonly Dictionary<int, List<float>> SettlementFood = new Dictionary<int, List<float>>();
        public readonly Dictionary<int, List<float>> SettlementFaith = new Dictionary<int, List<float>>();
        public readonly Dictionary<int, List<float>> SettlementTechs = new Dictionary<int, List<float>>();
        public readonly Dictionary<int, List<float>> SettlementSoil = new Dictionary<int, List<float>>();
        /// <summary>Per settlement id: its polity id (0 independent or abandoned).</summary>
        public readonly Dictionary<int, List<float>> SettlementPolity = new Dictionary<int, List<float>>();
        /// <summary>Per settlement id: the war its standing polity is in at the sample (0: at peace or none), and the
        /// conquests of it (Conquest events there) in the years the sample covers.</summary>
        public readonly Dictionary<int, List<float>> SettlementWar = new Dictionary<int, List<float>>();
        public readonly Dictionary<int, List<float>> SettlementConquests = new Dictionary<int, List<float>>();
        /// <summary>Per settlement id: 1 while a live market town, else 0.</summary>
        public readonly Dictionary<int, List<float>> SettlementMarket = new Dictionary<int, List<float>>();

        public int Count { get { return Years.Count; } }
        /// <summary>Years per new sample (1 until the first merge).</summary>
        public int Stride { get; private set; } = 1;
        /// <summary>The year the world was at when recording began.</summary>
        public int StartYear { get; private set; }
        /// <summary>Completed years not yet in a sample (always 0 while Stride is 1).</summary>
        public int PendingYears { get; private set; }
        /// <summary>Bumped whenever samples change, so charts know when to redraw.</summary>
        public int Version { get; private set; }

        World world;
        int lastYear, chronicleSeen;
        float pendingFamines, pendingRiots, pendingRaids, pendingInventions, pendingLosses, pendingBattles, pendingConquests, pendingBattleDeaths, pendingBanditry;
        // Famine, riot, raid, invention, loss, battle, conquest counts, then battle deaths, then banditry; then (M12)
        // decisions by category (4), assassinations, ambitions achieved, ambitions failed; then (M13) interventions by
        // lever category (4).
        /// <summary>Lever categories (M14: six).</summary>
        public static readonly int Categories = System.Enum.GetValues(typeof(LeverCategory)).Length;
        static readonly int EventKinds = 16 + Categories; // after Categories: static fields initialise in order
        readonly float[] pendingMind = new float[7];
        readonly float[] pendingPlayer = new float[Categories];
        // Conquests per settlement by the year they happened, for years not yet sampled, and those pending a sample.
        readonly Dictionary<int, Dictionary<int, int>> conquestsByYear = new Dictionary<int, Dictionary<int, int>>();
        readonly Dictionary<int, int> pendingSettlementConquests = new Dictionary<int, int>();
        // Event counts by the year they began, for years not yet sampled.
        readonly Dictionary<int, float[]> eventsByYear = new Dictionary<int, float[]>();

        /// <summary>Forget everything and start recording this world from where it is now.</summary>
        public void Reset(World w)
        {
            world = w;
            Years.Clear(); Spans.Clear(); Population.Clear(); Settlements.Clear(); Temples.Clear();
            Famines.Clear(); Riots.Clear(); Raids.Clear(); Inventions.Clear(); Losses.Clear(); MeanTechs.Clear(); MedianSoil.Clear();
            PolitiesStanding.Clear(); InPolityShare.Clear(); MeanLegitimacy.Clear(); SettlementPolity.Clear();
            WarsActive.Clear(); Battles.Clear(); Conquests.Clear(); BattleDeaths.Clear(); SettlementWar.Clear(); SettlementConquests.Clear();
            conquestsByYear.Clear(); pendingSettlementConquests.Clear();
            TradeValue.Clear(); Roads.Clear(); MarketTowns.Clear(); SaltSupply.Clear(); MetalSupply.Clear(); Banditry.Clear(); SettlementMarket.Clear();
            foreach (var l in Decisions) l.Clear();
            Assassinations.Clear(); AmbitionsAchieved.Clear(); AmbitionsFailed.Clear(); MeanMood.Clear();
            Array.Clear(pendingMind, 0, pendingMind.Length);
            Influence.Clear(); StorytellerPool.Clear(); InterventionDeaths.Clear(); ScenarioScore.Clear(); ScenarioProgress.Clear();
            foreach (var l in Interventions) l.Clear();
            Array.Clear(pendingPlayer, 0, pendingPlayer.Length);
            IdeaHolders.Clear(); SettlementPopulation.Clear(); SettlementFood.Clear(); SettlementFaith.Clear();
            SettlementTechs.Clear(); SettlementSoil.Clear();
            eventsByYear.Clear();
            Stride = 1;
            PendingYears = 0;
            pendingFamines = pendingRiots = pendingRaids = pendingInventions = pendingLosses = pendingBattles = pendingConquests = pendingBattleDeaths = pendingBanditry = 0;
            StartYear = lastYear = w != null ? w.Year : 0;
            chronicleSeen = w != null ? w.Chronicle.Count : 0;
            Version++;
        }

        /// <summary>Called after each season: counts the new chronicle entries, and samples when a year has passed.</summary>
        public void AfterStep(World w)
        {
            if (w == null) return;
            if (w != world) Reset(w);
            for (int i = chronicleSeen; i < w.Chronicle.Count; i++)
            {
                var e = w.Chronicle[i];
                int k = e.Type == WorldEventType.Famine ? 0 : e.Type == WorldEventType.Riot ? 1 : e.Type == WorldEventType.Raid ? 2
                    : e.Type == WorldEventType.TechInvented ? 3 : e.Type == WorldEventType.TechLost ? 4
                    : e.Type == WorldEventType.Battle ? 5 : e.Type == WorldEventType.Conquest ? 6 : e.Type == WorldEventType.Banditry ? 8
                    : e.Type == WorldEventType.Intervention ? (LeverCategoryOf(e) is LeverCategory lc ? 16 + (int)lc : -1) : MindKind(e);
                if (k < 0) continue;
                int y = World.YearOf(e.Season);
                if (!eventsByYear.TryGetValue(y, out var c)) eventsByYear[y] = c = new float[EventKinds];
                c[k]++;
                if (k == 5) c[7] += e.Deaths;
                if (k == 6 && e.Settlement > 0)
                {
                    if (!conquestsByYear.TryGetValue(y, out var at)) conquestsByYear[y] = at = new Dictionary<int, int>();
                    at.TryGetValue(e.Settlement, out int n);
                    at[e.Settlement] = n + 1;
                }
            }
            chronicleSeen = w.Chronicle.Count;
            while (w.Year > lastYear)
            {
                if (eventsByYear.TryGetValue(lastYear, out var c))
                {
                    pendingFamines += c[0]; pendingRiots += c[1]; pendingRaids += c[2]; pendingInventions += c[3]; pendingLosses += c[4];
                    pendingBattles += c[5]; pendingConquests += c[6]; pendingBattleDeaths += c[7]; pendingBanditry += c[8];
                    for (int j = 0; j < pendingMind.Length; j++) pendingMind[j] += c[9 + j];
                    for (int j = 0; j < pendingPlayer.Length; j++) pendingPlayer[j] += c[16 + j];
                    eventsByYear.Remove(lastYear);
                }
                if (conquestsByYear.TryGetValue(lastYear, out var at))
                {
                    foreach (var kv in at) { pendingSettlementConquests.TryGetValue(kv.Key, out int n); pendingSettlementConquests[kv.Key] = n + kv.Value; }
                    conquestsByYear.Remove(lastYear);
                }
                lastYear++;
                PendingYears++;
                if (PendingYears >= Stride) Sample(w);
            }
        }

        void Sample(World w)
        {
            int n = Count;
            Years.Add(lastYear - 1);
            Spans.Add(PendingYears);
            Population.Add(w.Population);
            int alive = 0;
            foreach (var s in w.Settlements) if (s.Alive) alive++;
            Settlements.Add(alive);
            Temples.Add(StandingTemples(w));
            Famines.Add(pendingFamines); Riots.Add(pendingRiots); Raids.Add(pendingRaids);
            Inventions.Add(pendingInventions); Losses.Add(pendingLosses);
            Battles.Add(pendingBattles); Conquests.Add(pendingConquests); BattleDeaths.Add(pendingBattleDeaths);
            Banditry.Add(pendingBanditry);
            for (int j = 0; j < 4; j++) Decisions[j].Add(pendingMind[j]);
            Assassinations.Add(pendingMind[4]); AmbitionsAchieved.Add(pendingMind[5]); AmbitionsFailed.Add(pendingMind[6]);
            Array.Clear(pendingMind, 0, pendingMind.Length);
            MeanMood.Add((float)MeanNotableMood(w));
            for (int j = 0; j < Interventions.Length; j++) Interventions[j].Add(pendingPlayer[j]);
            Array.Clear(pendingPlayer, 0, pendingPlayer.Length);
            Influence.Add((float)w.Player.Influence);
            StorytellerPool.Add((float)w.Player.StorytellerInfluence);
            InterventionDeaths.Add(ReportedDeaths(w));
            ScenarioScore.Add(w.Player.Scenario != null ? (float)w.Player.Scenario.Score : float.NaN);
            ScenarioProgress.Add(w.Player.Scenario != null ? (float)w.Player.Scenario.Progress : float.NaN);
            TradeValue.Add((float)TotalTradeValue(w));
            Roads.Add(RoadCount(w));
            MarketTowns.Add(MarketTownCount(w));
            SaltSupply.Add((float)MeanSupply(w, SaltOnly));
            MetalSupply.Add((float)MeanSupply(w, Metals));
            pendingFamines = pendingRiots = pendingRaids = pendingInventions = pendingLosses = pendingBattles = pendingConquests = pendingBattleDeaths = pendingBanditry = 0;
            WarsActive.Add(ActiveWars(w));
            MeanTechs.Add((float)MeanTechsKnown(w));
            MedianSoil.Add((float)MedianSoilQuality(w));
            PolitiesStanding.Add(StandingPolities(w));
            InPolityShare.Add((float)ShareInPolity(w));
            MeanLegitimacy.Add((float)MeanPolityLegitimacy(w));
            PendingYears = 0;

            foreach (var idea in TopIdeas(w, TrackedIdeas))
                if (!IdeaHolders.ContainsKey(idea.Id)) IdeaHolders[idea.Id] = Padded(n);
            foreach (var kv in IdeaHolders)
            {
                var idea = w.IdeaById(kv.Key);
                kv.Value.Add(idea.Extinct ? 0f : idea.Holders);
            }

            var p = w.Params;
            foreach (var s in w.Settlements)
            {
                if (!SettlementPopulation.TryGetValue(s.Id, out var pop))
                {
                    SettlementPopulation[s.Id] = pop = Padded(n);
                    SettlementFood[s.Id] = Padded(n);
                    SettlementFaith[s.Id] = Padded(n);
                    SettlementTechs[s.Id] = Padded(n);
                    SettlementSoil[s.Id] = Padded(n);
                    SettlementPolity[s.Id] = Padded(n);
                    SettlementWar[s.Id] = Padded(n);
                    SettlementConquests[s.Id] = Padded(n);
                    SettlementMarket[s.Id] = Padded(n);
                }
                double need = s.Alive ? Simulator.AnnualConsumption(s, p) : 0;
                pop.Add(s.Alive ? s.Population : 0);
                SettlementFood[s.Id].Add(need > 0 ? (float)(s.FoodStores / need) : 0f);
                SettlementFaith[s.Id].Add(s.Alive ? s.MajorityBelief : 0);
                SettlementTechs[s.Id].Add(s.Alive ? TechSystem.KnownCount(s) : 0);
                SettlementSoil[s.Id].Add(s.Alive ? (float)s.SoilQuality : float.NaN);
                SettlementPolity[s.Id].Add(PolityOfLive(w, s));
                SettlementWar[s.Id].Add(WarOfLive(w, s));
                pendingSettlementConquests.TryGetValue(s.Id, out int taken);
                SettlementConquests[s.Id].Add(taken);
                SettlementMarket[s.Id].Add(s.Alive && s.Market ? 1f : 0f);
            }
            pendingSettlementConquests.Clear();
            Version++;
            if (Count >= Capacity) Compact();
        }

        static List<float> Padded(int n)
        {
            var l = new List<float>(Math.Max(16, n + 1));
            for (int i = 0; i < n; i++) l.Add(float.NaN);
            return l;
        }

        /// <summary>Merge neighbouring samples: half as many, each later one covering twice the years.</summary>
        void Compact()
        {
            int half = Count / 2;
            for (int i = 0; i < half; i++)
            {
                int a = 2 * i, b = 2 * i + 1;
                Years[i] = Years[b];
                Spans[i] = Spans[a] + Spans[b];
                Famines[i] = Famines[a] + Famines[b];
                Riots[i] = Riots[a] + Riots[b];
                Raids[i] = Raids[a] + Raids[b];
                Inventions[i] = Inventions[a] + Inventions[b];
                Losses[i] = Losses[a] + Losses[b];
                MeanTechs[i] = MeanTechs[b];
                MedianSoil[i] = MedianSoil[b];
                PolitiesStanding[i] = PolitiesStanding[b];
                InPolityShare[i] = InPolityShare[b];
                MeanLegitimacy[i] = MeanLegitimacy[b];
                WarsActive[i] = WarsActive[b];
                Battles[i] = Battles[a] + Battles[b];
                Conquests[i] = Conquests[a] + Conquests[b];
                BattleDeaths[i] = BattleDeaths[a] + BattleDeaths[b];
                Banditry[i] = Banditry[a] + Banditry[b];
                foreach (var l in Decisions) l[i] = l[a] + l[b];
                Assassinations[i] = Assassinations[a] + Assassinations[b];
                AmbitionsAchieved[i] = AmbitionsAchieved[a] + AmbitionsAchieved[b];
                AmbitionsFailed[i] = AmbitionsFailed[a] + AmbitionsFailed[b];
                MeanMood[i] = MeanMood[b];
                foreach (var l in Interventions) l[i] = l[a] + l[b];
                Influence[i] = Influence[b];
                StorytellerPool[i] = StorytellerPool[b];
                InterventionDeaths[i] = InterventionDeaths[b];
                ScenarioScore[i] = ScenarioScore[b];
                ScenarioProgress[i] = ScenarioProgress[b];
                TradeValue[i] = TradeValue[b];
                Roads[i] = Roads[b];
                MarketTowns[i] = MarketTowns[b];
                SaltSupply[i] = SaltSupply[b];
                MetalSupply[i] = MetalSupply[b];
                Population[i] = Population[b];
                Settlements[i] = Settlements[b];
                Temples[i] = Temples[b];
            }
            Trim(Years, half); Trim(Spans, half); Trim(Famines, half); Trim(Riots, half); Trim(Raids, half);
            Trim(Population, half); Trim(Settlements, half); Trim(Temples, half);
            Trim(Inventions, half); Trim(Losses, half); Trim(MeanTechs, half); Trim(MedianSoil, half);
            Trim(PolitiesStanding, half); Trim(InPolityShare, half); Trim(MeanLegitimacy, half);
            Trim(WarsActive, half); Trim(Battles, half); Trim(Conquests, half); Trim(BattleDeaths, half);
            foreach (var l in Decisions) Trim(l, half);
            foreach (var l in Interventions) Trim(l, half);
            Trim(Influence, half); Trim(StorytellerPool, half); Trim(InterventionDeaths, half); Trim(ScenarioScore, half); Trim(ScenarioProgress, half);
            Trim(Assassinations, half); Trim(AmbitionsAchieved, half); Trim(AmbitionsFailed, half); Trim(MeanMood, half);
            Trim(Banditry, half); Trim(TradeValue, half); Trim(Roads, half); Trim(MarketTowns, half); Trim(SaltSupply, half); Trim(MetalSupply, half);
            foreach (var d in new[] { IdeaHolders, SettlementPopulation, SettlementFood, SettlementFaith, SettlementTechs, SettlementSoil, SettlementPolity, SettlementWar, SettlementMarket })
                foreach (var l in d.Values) { for (int i = 0; i < half; i++) l[i] = l[2 * i + 1]; Trim(l, half); }
            // Conquest counts add up (a settlement founded in the later half of a pair has NaN in the earlier one).
            foreach (var l in SettlementConquests.Values)
            {
                for (int i = 0; i < half; i++)
                {
                    float x = l[2 * i], y = l[2 * i + 1];
                    l[i] = float.IsNaN(x) ? y : float.IsNaN(y) ? x : x + y;
                }
                Trim(l, half);
            }
            Stride *= 2;
            Version++;
        }

        static void Trim<T>(List<T> l, int n) { if (l.Count > n) l.RemoveRange(n, l.Count - n); }

        /// <summary>
        /// Put an earlier recording of the same world in front of this one (M18: after a fast load, the years before the
        /// snapshot are replayed on a worker and prepended): earlier must end the year before this one starts. The two are
        /// brought to the same Stride first, series that only one side has are padded with NaN, and the result is
        /// compacted below Capacity as recording would. False (and nothing changed) if they don't join.
        /// </summary>
        public bool Prepend(HistoryRecorder earlier)
        {
            if (earlier == null || earlier.Count == 0) return false;
            if (Count > 0 && earlier.Years[earlier.Count - 1] >= Years[0]) return false;
            if (Count == 0 && earlier.Years[earlier.Count - 1] >= StartYear) return false;
            while (earlier.Stride < Stride) earlier.Compact();
            while (Stride < earlier.Stride) Compact();
            int nA = earlier.Count, nB = Count;
            foreach (var f in typeof(HistoryRecorder).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public))
            {
                object mine = f.GetValue(this), theirs = f.GetValue(earlier);
                if (mine is List<int> li) li.InsertRange(0, (List<int>)theirs);
                else if (mine is List<float> lf) lf.InsertRange(0, (List<float>)theirs);
                else if (mine is List<float>[] la) for (int k = 0; k < la.Length; k++) la[k].InsertRange(0, ((List<float>[])theirs)[k]);
                else if (mine is Dictionary<int, List<float>> d)
                {
                    var e = (Dictionary<int, List<float>>)theirs;
                    foreach (var kv in d) kv.Value.InsertRange(0, e.TryGetValue(kv.Key, out var before) ? before : Filled(nA));
                    foreach (var kv in e) if (!d.ContainsKey(kv.Key)) { var l = new List<float>(kv.Value); l.AddRange(Filled(nB)); d[kv.Key] = l; }
                }
            }
            StartYear = earlier.StartYear;
            while (Count >= Capacity) Compact();
            Version++;
            return true;
        }

        static List<float> Filled(int n) { var l = new List<float>(n); for (int i = 0; i < n; i++) l.Add(float.NaN); return l; }

        // ---------- shared definitions (the check uses these too) ----------

        /// <summary>An Intervention event's lever group (the LeverKind named in Action), or null if it names none.</summary>
        public static LeverCategory? LeverCategoryOf(WorldEvent e)
        {
            if (e.Type != WorldEventType.Intervention || e.Action == null) return null;
            if (!Enum.TryParse(e.Action, false, out LeverKind k) || !Enum.IsDefined(typeof(LeverKind), k) || e.Action != k.ToString()) return null;
            return PlayerSystem.Def(k).Category;
        }

        /// <summary>Deaths in events traced back to the player's interventions (Consequences.Hand: each event counted
        /// once however many interventions reach it; the storyteller's apart and not counted); 0 with none.</summary>
        public static float ReportedDeaths(World w)
        {
            if (w.Player.Interventions.Count == 0) return 0f;
            return Consequences.Hand(new StoryIndex(w)).Deaths;
        }

        /// <summary>The M12 slot of an event in the yearly counts (9-12 decisions by category, 13 assassination, 14
        /// ambition achieved, 15 ambition failed or given up), or -1.</summary>
        static int MindKind(WorldEvent e)
        {
            if (e.Type == WorldEventType.Decision) { var c = DecisionCategory(e); return c.HasValue ? 9 + (int)c.Value : -1; }
            if (e.Type == WorldEventType.Assassination) return 13;
            if (e.Type == WorldEventType.Ambition) return AmbitionAchieved(e) ? 14 : AmbitionFailed(e) ? 15 : -1;
            return -1;
        }

        /// <summary>A Decision event's category (Actions.Of(ActionKind named in Action).Category), or null if it names none.</summary>
        public static ActionCategory? DecisionCategory(WorldEvent e)
        {
            if (e == null || e.Action == null || !Enum.TryParse(e.Action, out ActionKind k) || !Enum.IsDefined(typeof(ActionKind), k)) return null;
            return Actions.Of(k).Category;
        }

        public static bool AmbitionAchieved(WorldEvent e) { return e.Type == WorldEventType.Ambition && e.Detail == "achieved"; }
        public static bool AmbitionFailed(WorldEvent e) { return e.Type == WorldEventType.Ambition && (e.Detail == "failed" || e.Detail == "gave up"); }

        /// <summary>The mean Mood of active notables (Status Active), NaN when there are none.</summary>
        public static double MeanNotableMood(World w)
        {
            int n = 0; double sum = 0;
            foreach (var ch in w.Characters) if (ch.Status == CharacterStatus.Active) { n++; sum += ch.Mood; }
            return n > 0 ? sum / n : double.NaN;
        }

        public static int StandingTemples(World w)
        {
            int n = 0;
            foreach (var t in w.Temples) if (!t.Closed) n++;
            return n;
        }

        /// <summary>Polities not ended.</summary>
        public static int StandingPolities(World w)
        {
            int n = 0;
            foreach (var p in w.Polities) if (!p.Ended) n++;
            return n;
        }

        public static readonly int[] SaltOnly = { (int)Commodity.Salt };
        public static readonly int[] Metals = { (int)Commodity.Copper, (int)Commodity.Tin, (int)Commodity.Iron };

        /// <summary>Value moved along all links this year so far (the sum of TradeRoute.ValueYear).</summary>
        public static double TotalTradeValue(World w)
        {
            double v = 0;
            foreach (var r in w.Routes) v += r.ValueYear;
            return v;
        }

        /// <summary>Links that are named routes (TradeRoute.Road).</summary>
        public static int RoadCount(World w)
        {
            int n = 0;
            foreach (var r in w.Routes) if (r.Road) n++;
            return n;
        }

        /// <summary>Live market towns (Settlement.Market).</summary>
        public static int MarketTownCount(World w)
        {
            int n = 0;
            foreach (var s in w.Settlements) if (s.Alive && s.Market) n++;
            return n;
        }

        /// <summary>The mean Supply (0..1) of the given commodities over live settlements and those commodities they want
        /// (Wanted above 0); NaN when none is wanted anywhere.</summary>
        public static double MeanSupply(World w, int[] commodities)
        {
            int n = 0; double sum = 0;
            foreach (var s in w.Settlements)
            {
                if (!s.Alive || s.Supply == null || s.Wanted == null) continue;
                foreach (int k in commodities) if (s.Wanted[k] > 0) { n++; sum += s.Supply[k]; }
            }
            return n > 0 ? sum / n : double.NaN;
        }

        /// <summary>Wars not ended.</summary>
        public static int ActiveWars(World w)
        {
            int n = 0;
            foreach (var war in w.Wars) if (!war.Ended) n++;
            return n;
        }

        /// <summary>The war a live settlement's standing polity is in (Polity.AtWar), or 0.</summary>
        public static int WarOfLive(World w, Settlement s)
        {
            int pid = PolityOfLive(w, s);
            return pid > 0 ? w.Polities[pid - 1].AtWar : 0;
        }

        /// <summary>A live settlement's standing polity id, or 0 (independent, or abandoned).</summary>
        public static int PolityOfLive(World w, Settlement s)
        {
            return s.Alive && s.PolityId > 0 && !w.Polities[s.PolityId - 1].Ended ? s.PolityId : 0;
        }

        /// <summary>The share of live settlements in a standing polity (0 when none live).</summary>
        public static double ShareInPolity(World w)
        {
            int n = 0, inside = 0;
            foreach (var s in w.Settlements) if (s.Alive) { n++; if (PolityOfLive(w, s) > 0) inside++; }
            return n > 0 ? inside / (double)n : 0;
        }

        /// <summary>The mean legitimacy of standing polities (unweighted; NaN when none stand).</summary>
        public static double MeanPolityLegitimacy(World w)
        {
            int n = 0; double sum = 0;
            foreach (var p in w.Polities) if (!p.Ended) { n++; sum += p.Legitimacy; }
            return n > 0 ? sum / n : double.NaN;
        }

        /// <summary>Mean TechSystem.KnownCount over live settlements (0 when none).</summary>
        public static double MeanTechsKnown(World w)
        {
            int n = 0; long k = 0;
            foreach (var s in w.Settlements) if (s.Alive) { n++; k += TechSystem.KnownCount(s); }
            return n > 0 ? k / (double)n : 0;
        }

        /// <summary>Median SoilQuality over live settlements (the mean of the middle two for an even count; NaN when none).</summary>
        public static double MedianSoilQuality(World w)
        {
            var q = new List<double>();
            foreach (var s in w.Settlements) if (s.Alive) q.Add(s.SoilQuality);
            if (q.Count == 0) return double.NaN;
            q.Sort();
            int m = q.Count / 2;
            return q.Count % 2 == 1 ? q[m] : 0.5 * (q[m - 1] + q[m]);
        }

        /// <summary>Live ideas by holders, most first (ties: lower id).</summary>
        public static List<Idea> TopIdeas(World w, int max)
        {
            var live = new List<Idea>();
            foreach (var i in w.Ideas) if (!i.Extinct && i.Holders > 0) live.Add(i);
            live.Sort((a, b) => a.Holders != b.Holders ? b.Holders.CompareTo(a.Holders) : a.Id.CompareTo(b.Id));
            if (live.Count > max) live.RemoveRange(max, live.Count - max);
            return live;
        }

        /// <summary>The tracked ideas with the most holders at the last sample, most first.</summary>
        public List<int> TopTrackedIdeas(int max)
        {
            var ids = new List<int>();
            if (Count == 0) return ids;
            foreach (var kv in IdeaHolders) if (kv.Value[Count - 1] > 0) ids.Add(kv.Key);
            ids.Sort((a, b) => { float x = IdeaHolders[a][Count - 1], y = IdeaHolders[b][Count - 1]; return x != y ? y.CompareTo(x) : a.CompareTo(b); });
            if (ids.Count > max) ids.RemoveRange(max, ids.Count - max);
            return ids;
        }

        /// <summary>A count series as a yearly rate (count / years covered).</summary>
        public float PerYear(List<float> counts, int i) { return counts[i] / Math.Max(1, Spans[i]); }
    }
}
