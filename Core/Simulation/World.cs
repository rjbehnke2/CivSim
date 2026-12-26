using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;
using CivSim.Core.Promotion;
using CivSim.Core.Rng;
using CivSim.Core.Stats;

namespace CivSim.Core.Simulation
{
    /// <summary>The whole simulated world. Advance it with Simulator.Step. Deterministic for a given seed and params.</summary>
    public sealed class World
    {
        public const int Occupation = 1, Culture = 1, Faith = 1;

        public readonly WorldDefs Defs;
        public readonly SimParams Params;
        public readonly ulong Seed;
        public readonly Promoter Promoter;
        public readonly List<Settlement> Settlements = new List<Settlement>();
        public readonly List<Character> Characters = new List<Character>();
        public readonly List<WorldEvent> Chronicle = new List<WorldEvent>();
        /// <summary>Notables' named children by id (Children[id - 1]), the dead and the risen too (Families, rules 4).</summary>
        public readonly List<Child> Children = new List<Child>();
        /// <summary>Chronicle index up to which MindSystem has read events for characters' grudges (M12).</summary>
        public int MindCursor;
        /// <summary>The player (M13): influence, interventions, storyteller and scenario.</summary>
        public readonly Player.PlayerState Player = new Player.PlayerState();
        /// <summary>The rules a new world is made under: the save version that brought them (SaveGame.FormatVersion).
        /// 2: the first. 3: notables left in an emptied town with no neighbour die with it (Links.Abandon). 4: the
        /// realism rules (DESIGN 6.41). 5: One land is won by holding the land, not by reaching the share (DESIGN 6.42).</summary>
        public const int CurrentRules = 5;
        /// <summary>The rules this world runs under. A game keeps those it was begun under, however long it is played on,
        /// so that its log replays to the same world: a rule that changes what happens asks here first. Kept by the
        /// save's version (SaveGame.Of, Replay) and not in snapshots.</summary>
        [NonSerialized] public int Rules = CurrentRules;
        /// <summary>A game begun before save version 3: an emptied town's notables stay there undying.</summary>
        public bool OldEmptyTowns { get { return Rules < 3; } }
        /// <summary>Whether the realism rules (DESIGN 6.41) hold here.</summary>
        public bool Realism { get { return Rules >= 4; } }
        /// <summary>Whether One land must be held for ScenarioUniteHoldYears, as the largest realm (DESIGN 6.42).</summary>
        public bool UniteHeld { get { return Rules >= 5; } }
        /// <summary>The notable budget's bookkeeping (M13).</summary>
        public readonly NotableLedger Budget = new NotableLedger();
        /// <summary>The map (M5): sites by id (Sites[id - 1]) and every link once.</summary>
        public List<Site> Sites = new List<Site>();
        public List<Edge> Edges = new List<Edge>();
        /// <summary>Ideas by id (Ideas[id - 1]), M6.</summary>
        public readonly List<Idea> Ideas = new List<Idea>();
        public Idea IdeaById(int id) { return Ideas[id - 1]; }
        /// <summary>Temples by id (Temples[id - 1]), and the faith pair each pair of rival settlements was last chronicled
        /// for (M7).</summary>
        public readonly List<Temple> Temples = new List<Temple>();
        public readonly Dictionary<long, long> Rivalries = new Dictionary<long, long>();
        /// <summary>Per technology: inventions and losses so far, and the first invention's event (M8).</summary>
        public readonly int[] TechInventions = new int[Techs.Count], TechLosses = new int[Techs.Count];
        public readonly ulong[] TechFirst = new ulong[Techs.Count];
        /// <summary>Polities by id (Polities[id - 1]), M9.</summary>
        public readonly List<Polity> Polities = new List<Polity>();
        /// <summary>Wars by id (Wars[id - 1]), enmity of one polity for another (key from x 1e6 + to), and truces (key
        /// low x 1e6 + high: until a season), M10.</summary>
        public readonly List<War> Wars = new List<War>();
        public readonly Dictionary<long, double> Enmity = new Dictionary<long, double>();
        public readonly Dictionary<long, int> Truces = new Dictionary<long, int>();
        /// <summary>Trade (M11): one route per edge (Routes[i] for Edges[i]), and trade pacts and embargoes between
        /// polities (key low x 1e6 + high).</summary>
        public readonly List<TradeRoute> Routes = new List<TradeRoute>();
        public readonly Dictionary<long, TradeAccord> Accords = new Dictionary<long, TradeAccord>();
        /// <summary>Settlement pairs (low x 1e6 + high id) a caravan has travelled between, for first-caravan events.</summary>
        public readonly HashSet<long> CaravanPairs = new HashSet<long>();
        private Dictionary<long, int> _edgeIndex;
        /// <summary>Call after adding to Edges (M13: a pass opened by the player), so EdgeIndex sees the new link.</summary>
        public void EdgesChanged() { _edgeIndex = null; }
        /// <summary>The index in Edges (and Routes) of the link between two sites, or -1.</summary>
        public int EdgeIndex(int siteA, int siteB)
        {
            if (_edgeIndex == null)
            {
                var index = new Dictionary<long, int>();
                for (int i = 0; i < Edges.Count; i++) index[(long)Edges[i].A * 1_000_000 + Edges[i].B] = i;
                _edgeIndex = index; // whole: a snapshot may be reading the world on another thread
            }
            long key = (long)Math.Min(siteA, siteB) * 1_000_000 + Math.Max(siteA, siteB);
            return _edgeIndex.TryGetValue(key, out int ix) ? ix : -1;
        }
        /// <summary>Riots this season, for contagion to neighbours (cleared by Links.Step).</summary>
        public readonly List<WorldEvent> RiotsThisSeason = new List<WorldEvent>();

        /// <summary>World-wide AR(1) climate state (standard units), updated each spring.</summary>
        public double GlobalClimate;

        /// <summary>Absolute season index of the next step (4 per year).</summary>
        public int Season;
        public ulong NextEventId = 1;
        public int NextCharacterId = 1;
        /// <summary>Cohort groups (factions, statistical splits) by id; ids start at 1 (0 = main cohorts).</summary>
        public readonly Dictionary<int, CohortGroup> Groups = new Dictionary<int, CohortGroup>();
        public int NextGroupId = 1;
        public readonly Splitter Splitter;

        /// <summary>Characters are stored in id order (ids start at 1).</summary>
        public Character CharacterById(int id) { return Characters[id - 1]; }
        /// <summary>Notables alive (active or imprisoned); the notable budget counts these.</summary>
        public int LivingNotables;

        private World(WorldDefs defs, SimParams p, ulong seed)
        {
            Defs = defs; Params = p; Seed = seed;
            Promoter = new Promoter(defs, seed);
            Splitter = new Splitter(defs, Promoter);
        }

        public int Year { get { return YearOf(Season); } }

        /// <summary>Year of an absolute season (floor division, so prehistory seasons map to negative years).</summary>
        public static int YearOf(int season) { return (int)Math.Floor(season / 4.0); }
        /// <summary>Season within the year, 0 (spring) .. 3 (winter), also for negative seasons.</summary>
        public static int SeasonOfYear(int season) { return ((season % 4) + 4) % 4; }

        public long Population
        {
            get { long n = 0; foreach (var s in Settlements) n += s.Population; return n; }
        }

        /// <summary>A chronicle entry for a settlement, or for the whole world when s is null (Settlement = 0).</summary>
        public WorldEvent NewEvent(WorldEventType type, Settlement s, double severity)
        {
            var e = new WorldEvent { Id = NextEventId++, Type = type, Season = Season, EndSeason = Season, Settlement = s != null ? s.Id : 0, Severity = severity };
            Chronicle.Add(e);
            return e;
        }

        /// <summary>
        /// Build a world: settlements with a stationary-ish age pyramid, per-settlement land, climate, raid exposure,
        /// and personality offsets. Skills per band follow the same growth table the loop uses for aging.
        /// </summary>
        public static World Create(WorldDefs defs, SimParams p, ulong seed) { return Create(defs, p, seed, CurrentRules); }

        /// <summary>As Create, under the rules given (Rules): for replaying a save, and for tests of older rules.</summary>
        public static World Create(WorldDefs defs, SimParams p, ulong seed, int rules)
        {
            p.Validate();
            var w = new World(defs, p, seed) { Rules = rules };
            w.Player.Influence = p.PlayerInfluenceStart; w.Player.InfluenceMax = p.PlayerInfluenceMax;
            int nA = defs.Axes.Length, nS = defs.Skills.Length, nB = p.AgeBandCount;
            w.GlobalClimate = new Pcg32(SeedMix.Of(seed, 0xC11A)).NextGaussian();

            // Age pyramid from baseline survival (zero growth): share_b proportional to survival to the band's midpoint.
            var share = new double[nB];
            double surv = 1, total = 0;
            for (int b = 0; b < nB; b++)
            {
                double m = p.MortalityAnnual[b], q = 1 - m;
                // Mean survival across the band's years (-> 1 as mortality -> 0); the open last band holds about
                // 1/m years of people, capped at one band width.
                share[b] = m < 1e-9 ? surv : surv * (1 - Math.Pow(q, AgeBands.Width)) / m / AgeBands.Width;
                if (b == nB - 1) share[b] = surv * Math.Min(1.0, 1.0 / Math.Max(1e-9, m) / AgeBands.Width);
                surv *= Math.Pow(q, AgeBands.Width);
                total += share[b];
            }

            // Skill mean/var per band by accumulating the growth table from childhood.
            var skillMean = new double[nB][];
            var skillVar = new double[nB][];
            for (int b = 0; b < nB; b++)
            {
                skillMean[b] = new double[nS]; skillVar[b] = new double[nS];
                for (int k = 0; k < nS; k++)
                {
                    skillMean[b][k] = (b == 0 ? p.ChildSkillMean[k] : skillMean[b - 1][k] + p.SkillGrowth[b][k]);
                    skillVar[b][k] = (b == 0 ? p.ChildSkillVar[k] : skillVar[b - 1][k] + p.SkillGrowthVar[b][k]);
                }
            }

            w.Sites = Map.Generate(p, seed, out var edges);
            w.Edges = edges;
            TradeSystem.Setup(w);
            RouteSystem.Setup(w);
            var initial = Map.InitialSites(w.Sites, p, seed);
            for (int si = 0; si < initial.Count; si++)
            {
                var rng = new Pcg32(SeedMix.Of(seed, 0x6E6E, (ulong)si));
                var s = w.AddSettlement(initial[si], rng);
                double size = initial[si].Land / p.LandPerPerson;
                var axisMean = new double[nA];
                for (int i = 0; i < nA; i++) axisMean[i] = p.CultureSpread * rng.NextGaussian();
                for (int b = 0; b < nB; b++)
                {
                    long count = (long)Math.Round(size * share[b] / total);
                    var c = s.Main(b);
                    for (int i = 0; i < nA; i++) c.Axes[i] = RunningStats.FromMoments(count, axisMean[i], p.InitialAxisStd[i]);
                    for (int k = 0; k < nS; k++) c.Skills[k] = RunningStats.FromMoments(count, skillMean[b][k], Math.Sqrt(skillVar[b][k]));
                    for (int t = 0; t < c.TraitCounts.Length; t++) c.TraitCounts[t] = (long)Math.Round(p.InitialTraitFreq[t] * count);
                }
                s.Prosperity = p.InitialProsperity;
                Economy.SetupOccupations(w, s, rng);
                s.FoodStores = p.InitialStoresYears * Simulator.AnnualConsumption(s, p);
            }

            // Prehistory: run the loop from -BurnInYears to year 0.
            w.Season = -4 * Math.Max(0, p.BurnInYears);
            Simulator.Run(w, -w.Season);
            if (w.Realism) Beginnings.Setup(w); // what some towns have known, believed and belonged to since before memory
            return w;
        }

        /// <summary>A new, empty settlement on a site (World.Create, founding): one empty main cohort per band, the site's
        /// land, materials and climate volatility, and a local climate state and raid rate from the given RNG.</summary>
        public Settlement AddSettlement(Site site, Pcg32 rng)
        {
            var p = Params;
            int nB = p.AgeBandCount;
            var s = new Settlement
            {
                Id = Settlements.Count + 1,
                SiteId = site.Id,
                Land = site.Land,
                Materials = site.Materials,
                Prosperity = p.InitialProsperity,
                ArtisanTarget = p.InitialOccupationShare[1],
                MerchantTarget = p.InitialOccupationShare[3],
                ClimateVolatility = site.ClimateVolatility,
                ClimateState = rng.NextGaussian(),
                RaidRate = p.RaidRate * (1 + p.RaidRateSpread * (2 * rng.NextDouble() - 1)),
                History = new CohortHistory(p.HistoryCapacity),
                Bands = new List<Cohort>[nB],
            };
            for (int b = 0; b < nB; b++) s.Bands[b] = new List<Cohort> { new Cohort(Defs, new CohortKey(s.Id, b, Occupation, Culture, Faith), s.History) };
            s.Climate = Simulator.MixClimate(GlobalClimate, s.ClimateState, p);
            TradeSystem.Init(s);
            site.SettlementId = s.Id;
            Settlements.Add(s);
            return s;
        }

        /// <summary>FNV-1a over the full simulation state. Equal hashes = identical worlds (for determinism checks).</summary>
        public ulong StateHash()
        {
            ulong h = 14695981039346656037UL;
            h = Mix(h, (ulong)(uint)Season); h = Mix(h, NextEventId); h = Mix(h, (ulong)NextCharacterId); h = Mix(h, Bits(GlobalClimate));
            foreach (var s in Settlements)
            {
                h = Mix(h, Bits(s.FoodStores)); h = Mix(h, Bits(s.Safety)); h = Mix(h, Bits(s.ClimateState));
                h = Mix(h, Bits(s.Goods)); h = Mix(h, Bits(s.ArtisanTarget)); h = Mix(h, (ulong)s.SiteId); h = Mix(h, s.Abandoned ? 1UL : 0UL);
                h = Mix(h, (ulong)s.History.Count); h = Mix(h, Bits(s.Climate)); h = Mix(h, (ulong)s.PendingOutbreaks.Count);
                foreach (var c in s.AllCohorts)
                {
                    h = Mix(h, (ulong)c.Count); h = Mix(h, Bits(c.Grievance));
                    if (c.Key.Group != 0 || c.Key.Occupation != Occupation) { h = Mix(h, (ulong)c.Key.Group); h = Mix(h, (ulong)c.Key.AgeBand); h = Mix(h, (ulong)c.Key.Occupation); }
                    foreach (var a in c.Axes) { h = Mix(h, Bits(a.Sum)); h = Mix(h, Bits(a.SumSq)); }
                    foreach (var k in c.Skills) { h = Mix(h, Bits(k.Sum)); h = Mix(h, Bits(k.SumSq)); }
                    foreach (var t in c.TraitCounts) h = Mix(h, (ulong)t);
                    for (int i = 0; i < c.Ideas.Count; i++) { h = Mix(h, (ulong)c.Ideas.IdAt(i)); h = Mix(h, (ulong)c.Ideas.CountAt(i)); }
                }
            }
            foreach (var idea in Ideas) { h = Mix(h, (ulong)idea.Id); h = Mix(h, Bits(idea.Appeal)); h = Mix(h, (ulong)idea.Holders); foreach (var x in idea.Effects) h = Mix(h, Bits(x)); }
            foreach (var s in Settlements)
            {
                if (s.Techs != null) { ulong m = 0; for (int i = 0; i < s.Techs.Length; i++) { if (i > 0 && (i & 63) == 0) { h = Mix(h, m); m = 0; } if (s.Techs[i]) m |= 1UL << i; } h = Mix(h, m); } // M16 data: 64 techniques a word, so 64 or fewer hash as before
                h = Mix(h, Bits(s.SoilQuality));
            }
            foreach (var pol in Polities)
            {
                h = Mix(h, Bits(pol.CoupPlot)); h = Mix(h, Bits(pol.Support));
                h = Mix(h, (ulong)pol.Members.Count); h = Mix(h, (ulong)(uint)pol.Ruler); h = Mix(h, (ulong)pol.Government);
                h = Mix(h, Bits(pol.Legitimacy)); h = Mix(h, Bits(pol.Treasury)); h = Mix(h, Bits(pol.Granary));
            }
            foreach (var war in Wars) { h = Mix(h, Bits(war.Score)); h = Mix(h, (ulong)war.Battles); h = Mix(h, (ulong)war.AttackerDeaths); h = Mix(h, (ulong)(war.Ended ? 1 : 0)); }
            foreach (var s in Settlements)
            {
                if (s.Stock != null) foreach (var x in s.Stock) h = Mix(h, Bits(x));
                h = Mix(h, Bits(s.MerchantTarget)); h = Mix(h, s.Market ? 1UL : 0UL);
            }
            foreach (var r in Routes) { h = Mix(h, Bits(r.Level)); h = Mix(h, Bits(r.Danger)); h = Mix(h, r.Road ? 1UL : 0UL); }
            foreach (var kv in Accords) { h = Mix(h, (ulong)kv.Key); h = Mix(h, kv.Value.Embargo ? 1UL : 0UL); h = Mix(h, (ulong)(uint)kv.Value.Since); }
            foreach (var t in Temples) { h = Mix(h, (ulong)t.Faith); h = Mix(h, Bits(t.Food)); h = Mix(h, Bits(t.Authority)); h = Mix(h, (ulong)(t.HighPriest + 1)); }
            foreach (var e in Chronicle) { h = Mix(h, e.Id); h = Mix(h, (ulong)e.Type); h = Mix(h, Bits(e.Severity)); h = Mix(h, (ulong)e.Deaths); }
            foreach (var ch in Characters)
            {
                h = Mix(h, (ulong)ch.Id); h = Mix(h, (ulong)ch.Status); h = Mix(h, Bits(ch.Standing)); h = Mix(h, (ulong)ch.AgeYears);
                h = Mix(h, (ulong)(uint)ch.HouseId); h = Mix(h, (ulong)(uint)ch.FactionGroup);
                foreach (var v in ch.SkillLevels) h = Mix(h, Bits(v));
                foreach (var v in ch.BaseAxes) h = Mix(h, Bits(v));
                foreach (var t in ch.Traits) h = Mix(h, (ulong)t);
                foreach (var t in ch.Ideas) h = Mix(h, (ulong)t);
                h = Mix(h, (ulong)ch.Role);
                h = Mix(h, Bits(ch.Mood)); h = Mix(h, Bits(ch.Wealth)); h = Mix(h, (ulong)ch.Ambition); h = Mix(h, (ulong)(uint)ch.PatronId); h = Mix(h, (ulong)(uint)ch.SpouseId);
                foreach (var r in ch.Relations) { h = Mix(h, (ulong)r.Other); h = Mix(h, Bits(r.Opinion)); h = Mix(h, (ulong)r.Bonds); }
                foreach (var g in ch.Grudges) { h = Mix(h, (ulong)g.Target); h = Mix(h, Bits(g.Strength)); }
                h = Mix(h, (ulong)ch.Backstory.Count);
            }
            h = Mix(h, Bits(Player.Influence)); h = Mix(h, Bits(Player.StorytellerInfluence)); h = Mix(h, (ulong)Player.Interventions.Count); h = Mix(h, (ulong)Player.Storyteller);
            foreach (var iv in Player.Interventions) { h = Mix(h, (ulong)iv.Plan.Kind); h = Mix(h, (ulong)(uint)iv.Season); h = Mix(h, iv.Ended ? 1UL : 0UL); }
            if (Player.Scenario != null) { h = Mix(h, Bits(Player.Scenario.Score)); h = Mix(h, Bits(Player.Scenario.Progress)); h = Mix(h, (ulong)(uint)Player.Scenario.Outcome); }
            if (Realism) h = Families.Hash(this, h);
            h = Budget.Hash(h);
            // Only those there are: older rules have none, and a world being restored doesn't know its rules yet.
            foreach (var s in Settlements) if (s.Governor != 0) { h = Mix(h, (ulong)s.Id); h = Mix(h, (ulong)s.Governor); }
            return h;
        }

        private static ulong Bits(double v) { return (ulong)BitConverter.DoubleToInt64Bits(v); }
        internal static ulong Mix(ulong h, ulong v) { unchecked { h ^= v; return h * 1099511628211UL; } }
    }
}
