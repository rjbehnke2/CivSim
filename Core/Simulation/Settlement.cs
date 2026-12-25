using System.Collections.Generic;
using CivSim.Core.Cohorts;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// A place and its people: cohorts by age band, occupation and group (single culture and faith for now), sharing
    /// one event history. Sits on a map site (M5) and trades, swaps migrants and spreads unrest along the site's links.
    /// </summary>
    public sealed class Settlement
    {
        public int Id;
        /// <summary>The map site (M5).</summary>
        public int SiteId;
        /// <summary>Food per year at saturating labor (the land's carrying capacity).</summary>
        public double Land;
        /// <summary>Craft resources here (the site's), multiplying artisans' output.</summary>
        public double Materials = 1.0;
        /// <summary>Goods: tools and wealth (M5). Raise farm output, lure raiders, trade for food.</summary>
        public double Goods;
        /// <summary>The share of working people the settlement wants in crafts (moves with artisans' relative income).</summary>
        public double ArtisanTarget = 0.1;
        /// <summary>Last harvest and goods made, and the effective labor of farmers, artisans and soldiers then.</summary>
        public double LastHarvest, LastGoodsMade, FarmLabor, CraftLabor, SoldierLabor;
        /// <summary>What the weather made of the last harvest (a factor; 0 before the first), for "Why?" only.</summary>
        public double HarvestWeather;
        /// <summary>Raid severity summed over the current year, and its smoothed yearly value (drives soldiering).</summary>
        public double RaidsThisYear, RaidPressure;
        /// <summary>Flows this year (reset each spring) and their totals since the start, for analysis.</summary>
        public double FoodTradedYear, GoodsTradedYear, TradeVolume;
        public long MigrantsIn, MigrantsOut;
        /// <summary>Founded during the run (season and parent settlement), or 0 for the starting settlements.</summary>
        public int FoundedSeason = int.MinValue, FoundedFrom;
        public bool Abandoned;
        /// <summary>Share-weighted effects of the ideas held here, per axis (updated each spring, M6), and the belief that
        /// last held a majority (0 = none).</summary>
        public double[] IdeaEffect;
        public int MajorityBelief;
        /// <summary>Ideas that have reached this settlement at least once (a newcomer idea may arrive as a variant, but
        /// only the first time).</summary>
        public readonly HashSet<int> SeenIdeas = new HashSet<int>();
        /// <summary>Religion (M7): the standing temple here (World.Temples id, 0 = none), this year's tithe, the last
        /// famine or plague (for prophets and crises of faith), rivalry with linked settlements of other faiths (and the
        /// event that began the latest), and pilgrims' offerings this year.</summary>
        public int TempleId;
        public double TitheYear, Rivalry, PilgrimGoodsYear;
        public WorldEvent LastCrisis;
        public int LastCrisisSeason = int.MinValue / 2;
        public ulong RivalryEvent;
        /// <summary>Technology (M8): known techs (Techs.All order), years below the keep threshold, when and from where
        /// each was learned (from = this settlement's own id when invented here), and the invention event behind it.</summary>
        public bool[] Techs;
        public int[] TechDeficit, TechSince, TechFrom;
        public ulong[] TechEvent;
        /// <summary>Cached technology effects (1 / 0 with no technology).</summary>
        public double TechYield = 1, TechCraft = 1, TechSpoilage = 1, TechPlague = 1, TechInvention = 1, TechDegrade = 1, TechDefense = 0;
        /// <summary>Decaying memories of hardship (by severity) that drive invention.</summary>
        public double FamineMemory, RaidMemory, PlagueMemory;
        public int NeedsSeenUntil = int.MinValue / 2;
        /// <summary>Soil: Land = LandBase x SoilQuality; SoilIntensity is last year's share of the land's potential used.</summary>
        public double LandBase, SoilQuality = 1, SoilIntensity;
        /// <summary>Polity (M9): the polity this settlement belongs to (0 = independent), since when, and the seasonal
        /// grievance gain from its taxes and conscription (set each spring).</summary>
        public int PolityId, JoinedSeason;
        public double PolityBurden;
        /// <summary>War (M10): the share of adult farmers levied this season, and the season's grievance gain from war.</summary>
        public double Levy, WarBurden;
        /// <summary>Trade (M11): commodity stocks, last year's supply against need (0..1), how much each is wanted
        /// (0..1), local prices (food per unit), this year's imports, the largest single supplier this year and last,
        /// and the shortage each began (Commodities.All order).</summary>
        public double[] Stock, Supply, PrevSupply, Wanted, Price, ImportYear, BestImport;
        public int[] MainSupplier, LastSupplier;
        public ulong[] ShortageEvent;
        public int[] ShortageSeason;
        /// <summary>Merchants: their labor share (each spring), target share, this year's and smoothed income (goods),
        /// commodity trade value and deposit output this year (food).</summary>
        public double MerchantShare, MerchantTarget = 0.02, MerchantIncomeYear, MerchantIncome, CommodityTradeYear, MadeYear;
        /// <summary>A market town (since a season, with its event), its smoothed trade score, and inequality (0..1).</summary>
        public bool Market;
        public int MarketSince;
        public ulong MarketEvent;
        public double MarketScore, Inequality;
        /// <summary>Caravans and distant traders this year (origin settlement, strength 0..1), for ideas and techniques.</summary>
        public readonly List<(int from, double strength)> Contacts = new List<(int from, double strength)>();
        /// <summary>Characters' pressure (M12, fading each spring): agitation (added to adults' grievance each season),
        /// preaching (an idea id and strength, added to its exposure here) and zeal (multiplies persecution).</summary>
        public double Agitation, PreachStrength, Zeal;
        public int PreachIdea;
        /// <summary>The town's faith as MindSystem saw it this spring (its temple's, else the most held belief; 0 = none).</summary>
        public int TownFaith;
        /// <summary>The player's hand (M13, set by the levers each season, cleared when their intervention ends): a shift
        /// to this year's climate z (added each spring) and the intervention event famines then cite; a share by which
        /// plague mortality is eased; an extra seasonal death rate (cold, flood) and the event its deaths are counted to.</summary>
        public double PlayerClimate, PlagueEase, PlayerHazard;
        public ulong PlayerClimateEvent, PlagueEaseEvent, PlayerHazardEvent;
        public int AbandonedSeason;
        /// <summary>The governor who holds this town for its realm (character id, 0 = none; LocalFigures).</summary>
        public int Governor;
        public double ClimateVolatility;
        /// <summary>Local AR(1) climate state in standard units, updated each spring.</summary>
        public double ClimateState;
        /// <summary>The climate the harvest sees, in standard units: the shared world state and the local state mixed
        /// by SimParams.ClimateShared. Updated each spring.</summary>
        public double Climate;
        /// <summary>Pandemic outbreaks scheduled to reach this settlement.</summary>
        public readonly List<PendingOutbreak> PendingOutbreaks = new List<PendingOutbreak>();
        public double RaidRate;

        public double FoodStores;
        /// <summary>0..1; 1 = secure. Hit by raids, recovers over time.</summary>
        public double Safety = 1.0;
        /// <summary>Smoothed harvest / annual need (drives the preventive check on fertility).</summary>
        public double Prosperity = 1.3;
        /// <summary>Fraction of food need met last season.</summary>
        public double FoodSatisfaction = 1.0;

        public CohortHistory History;
        /// <summary>Index = age band; each band holds one or more cohorts (M4). Bands[b][0] is always the main cohort
        /// (group 0); others are factions or statistical splits, in creation order.</summary>
        public List<Cohort>[] Bands;

        public int BandCount { get { return Bands.Length; } }
        public Cohort Main(int band) { return Bands[band][0]; }

        /// <summary>Every cohort, band by band, main first.</summary>
        public IEnumerable<Cohort> AllCohorts
        {
            get { foreach (var list in Bands) foreach (var c in list) yield return c; }
        }

        public long CountInBand(int band) { var list = Bands[band]; long n = 0; for (int i = 0; i < list.Count; i++) n += list[i].Count; return n; }

        /// <summary>The cohort of a group in a band, or null. Group 0 means the main (farming) cohort.</summary>
        public Cohort Find(int band, int group) { return group == 0 ? Bands[band][0] : Find(band, group, World.Occupation); }

        /// <summary>The cohort of a group and occupation in a band, or null.</summary>
        public Cohort Find(int band, int group, int occupation)
        {
            foreach (var c in Bands[band]) if (c.Key.Group == group && c.Key.Occupation == occupation) return c;
            return null;
        }

        /// <summary>People in a band with an occupation (all groups).</summary>
        public long CountInOccupation(int band, int occupation)
        {
            var list = Bands[band];
            long n = 0;
            for (int i = 0; i < list.Count; i++) { var c = list[i]; if (c.Key.Occupation == occupation) n += c.Count; }
            return n;
        }

        /// <summary>The ongoing famine, if any.</summary>
        public WorldEvent OpenFamine;
        public int LastRiotSeason = int.MinValue / 2;
        /// <summary>Recent chronicle events here, for riot causes (pruned to the cause window).</summary>
        public readonly List<WorldEvent> Recent = new List<WorldEvent>();
        /// <summary>Living notables here (active or imprisoned), in promotion order.</summary>
        public readonly List<Characters.Character> Notables = new List<Characters.Character>();
        /// <summary>Notables' named children living here who have not risen (Families, rules 4), eldest record first.</summary>
        public readonly List<Characters.Child> Children = new List<Characters.Child>();
        /// <summary>Live cohort groups here (factions, statistical splits), in creation order (M4).</summary>
        public readonly List<int> GroupIds = new List<int>();
        public bool Alive { get { return !Abandoned; } }
        /// <summary>Remembered houses of former leaders (M3 lazy heirs), oldest first.</summary>
        public readonly List<House> Houses = new List<House>();

        public long Population
        {
            get
            {
                var bands = Bands;
                long n = 0;
                for (int b = 0; b < bands.Length; b++) { var list = bands[b]; for (int i = 0; i < list.Count; i++) n += list[i].Count; }
                return n;
            }
        }
    }

    public enum GroupKind { Faction, Split }

    /// <summary>A sub-group of a settlement's population (M4), spanning the bands its members are in: a movement's
    /// faction (led by LeaderId, -1 when leaderless) or one side of a statistical split.</summary>
    public sealed class CohortGroup
    {
        public int Id;
        public GroupKind Kind;
        public int Settlement;
        public int LeaderId = -1;
        public int FounderId = -1;
        public int FormedSeason, DissolvedSeason;
        public ulong FormedEvent;
        public long PeakSize;
        public bool Dissolved;
        /// <summary>For a branch in another settlement (M5): the home faction's id, else -1.</summary>
        public int ParentGroup = -1;
        /// <summary>A home faction's branches (group ids), in founding order.</summary>
        public readonly List<int> Branches = new List<int>();
    }

    /// <summary>A remembered leader whose heirs may rise later (Q-D8, lazy heirs). One entry per house, updated when a
    /// later member ends.</summary>
    public sealed class House
    {
        /// <summary>The founding character's id.</summary>
        public int Id;
        /// <summary>The most recent member who ended (died or returned).</summary>
        public int LastMember;
        public int Season;
        public double[] BaseAxes;
        public double PeakStanding;
        /// <summary>A merchant house (M11) rather than a rebel dynasty.</summary>
        public bool Merchant;
    }

    /// <summary>A pandemic's arrival at one settlement.</summary>
    public struct PendingOutbreak
    {
        public int Season;
        public double Severity;
        public ulong Cause;
    }
}
