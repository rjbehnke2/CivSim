using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>Traded resources besides food and goods (M11): the five built-in ones. Order is fixed: arrays on
    /// settlements use it. A data pack may add commodities after these (M16); they have no enum name, only an index.</summary>
    public enum Commodity { Salt, Copper, Tin, Iron, Luxury }

    /// <summary>How a commodity is wanted (M16 data): a staple always, as salt is; a metal once its technique is known
    /// (copper, tin and iron only: their rules are in code); a luxury with wealth, as fine goods are. Shortages are
    /// recorded for staples and metals, not luxuries. Added commodities are staples or luxuries; salt's preserving food,
    /// the metals' part in metalworking and fine goods' splendour at court stay those built-ins' own rules.</summary>
    public enum CommodityKind { Staple, Metal, Luxury } // M16 data

    /// <summary>A traded resource: found at some sites (deposits), worked by artisans, wanted by everyone (salt), by
    /// metalworkers (copper and tin for bronze, iron), or by the rich and powerful (luxuries).</summary>
    public sealed class CommodityDef
    {
        public Commodity Id;
        public string Name;
        /// <summary>Chance a site has a deposit (map generation).</summary>
        public double DepositChance;
        /// <summary>Units wanted per person per year when it is wanted at all.</summary>
        public double Need;
        /// <summary>Share of the stock lost each year.</summary>
        public double Decay;
        /// <summary>Price in food per unit where supply just meets need.</summary>
        public double Value;
        /// <summary>How it is wanted (staple, metal or luxury); see CommodityKind.</summary>
        public CommodityKind Kind; // M16 data: lets an added commodity behave like salt or like fine goods
    }

    public static class Commodities
    {
        /// <summary>How many commodities the code defines (the Commodity enum); added ones follow them.</summary>
        public const int BuiltinCount = 5; // M16 data
        /// <summary>How many commodities there are now: the built-in five and any a data pack adds.</summary>
        public static int Count { get { return All.Length; } } // M16 data: was the constant 5
        /// <summary>The commodity table (Commodities.All order is the arrays' order). DataPack.Apply replaces the whole
        /// array (M16), so a pack that adds commodities is installed before the worlds that use it are made.</summary>
        public static CommodityDef[] All = // M16 data: no longer readonly, so a pack can install a longer table
        {
            new CommodityDef { Id = Commodity.Salt, Name = "salt", DepositChance = 0.15, Need = 0.01, Decay = 0.1, Value = 3, Kind = CommodityKind.Staple },
            new CommodityDef { Id = Commodity.Copper, Name = "copper", DepositChance = 0.12, Need = 0.005, Decay = 0.1, Value = 6, Kind = CommodityKind.Metal },
            new CommodityDef { Id = Commodity.Tin, Name = "tin", DepositChance = 0.07, Need = 0.002, Decay = 0.1, Value = 10, Kind = CommodityKind.Metal },
            new CommodityDef { Id = Commodity.Iron, Name = "iron", DepositChance = 0.12, Need = 0.006, Decay = 0.1, Value = 6, Kind = CommodityKind.Metal },
            new CommodityDef { Id = Commodity.Luxury, Name = "fine goods", DepositChance = 0.10, Need = 0.003, Decay = 0.05, Value = 15, Kind = CommodityKind.Luxury },
        };
        public static string Name(int k) { return All[k].Name; }
    }

    /// <summary>A trade pact or an embargo between two polities (M11), keyed in World.Accords by low x 1e6 + high id.</summary>
    public sealed class TradeAccord
    {
        public bool Embargo;
        /// <summary>For an embargo, the polity that imposed it.</summary>
        public int By;
        public int Since, Until;
        public ulong Event;
    }

    /// <summary>
    /// Trade (M11, DESIGN 6.22): commodities and their markets, merchants and merchant houses, market towns, and the
    /// polities' part (tolls, monopolies, pacts, embargoes), plus shortages when supply is cut. Routes, caravans,
    /// bandits and seasons are in RouteSystem. Food and goods still move in Links.Trade, which calls Exchange for
    /// commodities on every link each season.
    /// </summary>
    public static class TradeSystem
    {
        public const ulong TradeStreamTag = 0x78AD, DepositStreamTag = 0xDE90;

        // ---------- setup ----------

        /// <summary>Deposits on every site (own stream, so the map itself is unchanged), and settlement arrays.</summary>
        public static void Setup(World w)
        {
            var p = w.Params;
            var rng = new Pcg32(SeedMix.Of(w.Seed, DepositStreamTag));
            foreach (var site in w.Sites)
            {
                site.Deposits = new bool[Commodities.Count];
                for (int k = 0; k < Commodities.Count; k++) site.Deposits[k] = rng.NextDouble() < Commodities.All[k].DepositChance * p.DepositScale;
            }
        }

        /// <summary>Per-settlement trade arrays (AddSettlement).</summary>
        public static void Init(Settlement s)
        {
            int n = Commodities.Count;
            s.Stock = new double[n]; s.Supply = new double[n]; s.Wanted = new double[n]; s.Price = new double[n];
            s.ImportYear = new double[n]; s.MainSupplier = new int[n]; s.BestImport = new double[n]; s.LastSupplier = new int[n];
            s.ShortageEvent = new ulong[n]; s.PrevSupply = new double[n]; s.ShortageSeason = new int[n];
            for (int k = 0; k < n; k++) { s.Supply[k] = 1; s.PrevSupply[k] = 1; s.ShortageSeason[k] = int.MinValue / 2; }
        }

        public static bool HasDeposit(World w, Settlement s, int k) { var d = w.Sites[s.SiteId - 1].Deposits; return d != null && d[k]; }

        // ---------- markets ----------

        /// <summary>How much of a commodity a settlement wants (0..1), by its kind: staples (salt) always, metals once
        /// their technique is known (copper and tin for bronze, iron for iron), luxuries with wealth.</summary>
        public static double Wanted(World w, Settlement s, int k)
        {
            switch (Commodities.All[k].Kind) // M16 data: by kind, so added staples and luxuries are wanted like salt and fine goods
            {
                case CommodityKind.Staple: return 1;
                case CommodityKind.Metal: return TechSystem.Knows(s, k == (int)Commodity.Iron ? Techs.Iron : Techs.Bronze) ? 1 : 0;
                default: return Math.Min(1, 0.3 + 0.7 * Economy.GoodsPerCapita(s) / w.Params.LuxuryWealth);
            }
        }

        /// <summary>Units of a commodity wanted this year.</summary>
        public static double Need(World w, Settlement s, int k, long pop) { return Commodities.All[k].Need * pop * Math.Max(0.05, s.Wanted[k]); }

        /// <summary>Local price in food per unit: dear where stocks are short of need.</summary>
        public static double Price(World w, Settlement s, int k, long pop)
        {
            var p = w.Params;
            double need = Need(w, s, k, pop);
            double ratio = need > 0 ? need / Math.Max(need * 0.02, s.Stock[k]) : 0; // nobody left, nothing wanted (not 0/0)
            return Commodities.All[k].Value * Math.Max(0.05, s.Wanted[k]) * Math.Max(p.PriceFloor, Math.Min(p.PriceCap, Math.Pow(ratio, p.CommodityElasticity)));
        }

        /// <summary>Merchants' capacity at a pair of settlements: MerchantBase + MerchantGain x their mean merchant share,
        /// times market towns' bonus. Scales every flow between them.</summary>
        public static double Capacity(World w, Settlement a, Settlement b)
        {
            var p = w.Params;
            double m = 0.5 * (a.MerchantShare + b.MerchantShare);
            double c = Math.Min(p.MerchantCapMax, p.MerchantBase + p.MerchantGain * m);
            if (a.Market) c *= p.MarketCapacity;
            if (b.Market) c *= p.MarketCapacity;
            return c;
        }

        /// <summary>Whether goods can pass between two settlements: not between polities at war with each other, nor
        /// across an embargo.</summary>
        public static bool Open(World w, Settlement a, Settlement b)
        {
            if (CivSim.Core.Player.Levers.Closed(w, a, b)) return false; // M13: a pass closed by the player's hand
            if (a.PolityId == 0 || b.PolityId == 0 || a.PolityId == b.PolityId) return true;
            var pa = w.Polities[a.PolityId - 1];
            if (pa.AtWar > 0)
            {
                var war = w.Wars[pa.AtWar - 1];
                if ((war.Attacker == a.PolityId && war.Defender == b.PolityId) || (war.Attacker == b.PolityId && war.Defender == a.PolityId)) return false;
            }
            var acc = Accord(w, a.PolityId, b.PolityId);
            return acc == null || !acc.Embargo;
        }

        public static TradeAccord Accord(World w, int pa, int pb)
        {
            if (pa == 0 || pb == 0 || pa == pb) return null;
            return w.Accords.TryGetValue(Key(pa, pb), out var acc) ? acc : null;
        }

        public static long Key(int a, int b) { return (long)Math.Min(a, b) * 1_000_000 + Math.Max(a, b); }

        /// <summary>Share of a payment taken in tolls when goods pass from one settlement to another (both directions
        /// of a border pay their own polity's toll), and credited to that polity. 0 inside a polity or under a pact.</summary>
        public static double Toll(World w, Settlement buyer, Settlement seller, int commodity = -1)
        {
            ExportToll(w, buyer, seller, commodity, out double ex);
            ImportToll(w, buyer, seller, out double im);
            return ex + im;
        }

        /// <summary>The seller's polity taxes exports (tolls, and a monopoly's duty on its commodity).</summary>
        private static Polity ExportToll(World w, Settlement buyer, Settlement seller, int k, out double share)
        {
            share = 0;
            if (seller.PolityId == 0 || seller.PolityId == buyer.PolityId) return null;
            var pol = w.Polities[seller.PolityId - 1];
            var acc = Accord(w, seller.PolityId, buyer.PolityId);
            bool pact = acc != null && !acc.Embargo;
            if (pol.Tolls && !pact) share += w.Params.TollShare;
            if (k >= 0 && (pol.Monopoly & (1 << k)) != 0) share += w.Params.MonopolyDuty;
            return share > 0 ? pol : null;
        }

        /// <summary>The buyer's polity taxes imports (tolls).</summary>
        private static Polity ImportToll(World w, Settlement buyer, Settlement seller, out double share)
        {
            share = 0;
            if (buyer.PolityId == 0 || seller.PolityId == buyer.PolityId) return null;
            var pol = w.Polities[buyer.PolityId - 1];
            var acc = Accord(w, seller.PolityId, buyer.PolityId);
            if (!pol.Tolls || (acc != null && !acc.Embargo)) return null;
            share = w.Params.TollShare;
            return pol;
        }

        /// <summary>
        /// Moves commodities between two settlements, from where each is cheap to where it is dear, paid in goods
        /// (M11). capacity scales the flow (merchants, seasons, roads), arrive is the share that gets through, and
        /// lost is the share taken by bandits on the way (of what was sent). Merchants of both ends keep MerchantCut
        /// of the payment; tolls go to polities. Returns the value moved, in food.
        /// Links.Trade calls it on every open link each season (edge given: the value is recorded on that route, by
        /// commodity); RouteSystem's caravans call it for distant pairs (edge -1: record the path themselves).
        /// </summary>
        public static double Exchange(World w, Settlement a, Settlement b, double capacity, double arrive, double lost, long popA, long popB, int edge = -1)
        {
            var p = w.Params;
            if (capacity <= 0 || a.Stock == null || b.Stock == null) return 0;
            double value = 0;
            double gpa = Economy.GoodsPrice(w, a, popA), gpb = Economy.GoodsPrice(w, b, popB), gp = 0.5 * (gpa + gpb);
            for (int k = 0; k < Commodities.Count; k++)
            {
                double pa = Price(w, a, k, popA), pb = Price(w, b, k, popB);
                var seller = a; var buyer = b; double pc = pa, pd = pb;
                if (pa > pb) { seller = b; buyer = a; pc = pb; pd = pa; }
                double toll = Toll(w, buyer, seller, k); // the seller's polity taxes exports, the buyer's imports
                if (pd <= pc * p.CommodityMargin * (1 + toll)) continue;
                double mid = 0.5 * (pc + pd);
                double q = p.CommodityTradeRate * capacity * (1 - pc / pd) * seller.Stock[k];
                double pay = q * mid / gp;
                double maxPay = p.PayShare * buyer.Goods;
                if (pay > maxPay) { q *= maxPay / Math.Max(1e-12, pay); pay = maxPay; }
                if (q <= 1e-9) continue;
                double through = arrive * (1 - lost);
                seller.Stock[k] -= q; buyer.Stock[k] += q * through;
                buyer.Goods -= pay;
                double cut = p.MerchantCut;
                double net = pay * (1 - cut - toll);
                seller.Goods += net;
                PayMerchants(w, seller, buyer, pay * cut);
                PayToll(w, buyer, seller, pay * toll, k);
                buyer.ImportYear[k] += q * through;
                if (q * through > buyer.BestImport[k]) { buyer.BestImport[k] = q * through; buyer.MainSupplier[k] = seller.Id; }
                double v = q * mid;
                value += v;
                if (edge >= 0) RouteSystem.Record(w, edge, v, k);
                a.CommodityTradeYear += v; b.CommodityTradeYear += v;
            }
            return value;
        }

        /// <summary>The merchants' cut of a payment, split between the two ends by their merchant share; it stays in
        /// the settlement as goods and counts as merchant income.</summary>
        internal static void PayMerchants(World w, Settlement a, Settlement b, double amount)
        {
            if (amount <= 0) return;
            double ma = a.MerchantShare + 1e-6, mb = b.MerchantShare + 1e-6;
            double ta = amount * ma / (ma + mb), tb = amount - ta;
            a.Goods += ta; a.MerchantIncomeYear += ta;
            b.Goods += tb; b.MerchantIncomeYear += tb;
        }

        internal static void PayToll(World w, Settlement buyer, Settlement seller, double amount, int k)
        {
            if (amount <= 0) return;
            var pe = ExportToll(w, buyer, seller, k, out double ex);
            var pi = ImportToll(w, buyer, seller, out double im);
            double tot = ex + im;
            if (tot <= 0) return;
            if (pe != null) { pe.Treasury += amount * ex / tot; pe.TollYear += amount * ex / tot; }
            if (pi != null) { pi.Treasury += amount * im / tot; pi.TollYear += amount * im / tot; }
        }

        /// <summary>How busy the link between two settlements is (0..1), for ideas and techniques that travel with
        /// traders: LinkTradeScale x last year's value moved along it against a tenth of the pair's consumption, raised
        /// or lowered by the ends' merchants against MerchantRef.</summary>
        public static double LinkTrade(World w, Settlement a, Settlement b)
        {
            var p = w.Params;
            int ei = w.EdgeIndex(a.SiteId, b.SiteId);
            if (ei < 0) return 0;
            double need = Simulator.AnnualConsumption(a, p) + Simulator.AnnualConsumption(b, p);
            double t = Math.Min(1, p.LinkTradeScale * w.Routes[ei].ValueYear / Math.Max(1, 0.1 * need));
            return Math.Min(1, t * (1 + p.MerchantIdeas * (a.MerchantShare + b.MerchantShare) / Math.Max(1e-6, 2 * p.MerchantRef)) / (1 + p.MerchantIdeas));
        }

        /// <summary>A caravan or trader from afar touched a settlement this year (RouteSystem): ideas and techniques of
        /// the origin reach it next spring with this strength (0..1).</summary>
        public static void Contact(World w, Settlement at, Settlement from, double strength)
        {
            if (strength <= 0) return;
            at.Contacts.Add((from.Id, Math.Min(1, strength)));
        }

        // ---------- yearly ----------

        /// <summary>Each harvest: deposits worked by artisans (called from Economy.Produce).</summary>
        public static void Produce(World w, Settlement s, long pop)
        {
            var p = w.Params;
            if (!p.TradeEnabled || s.Stock == null) return;
            double labor = 0, craft = 0;
            for (int b = 0; b < s.BandCount; b++) { labor += s.CountInBand(b) * p.LaborShare[b]; craft += s.CountInOccupation(b, Economy.Artisan) * p.LaborShare[b]; }
            double share = labor > 0 ? craft / labor : 0;
            for (int k = 0; k < Commodities.Count; k++)
            {
                if (!HasDeposit(w, s, k)) continue;
                double made = p.DepositOutput * Commodities.All[k].Need * pop * Math.Min(p.DepositArtisanCap, share / p.DepositArtisans) * s.TechCraft;
                s.Stock[k] += made;
                s.MadeYear += made * Commodities.All[k].Value;
            }
        }

        /// <summary>Each spring, before anything reads supplies: consume, set supply and prices, decay stocks.</summary>
        public static void Consume(World w)
        {
            var p = w.Params;
            foreach (var s in w.Settlements)
            {
                if (!s.Alive || s.Stock == null) continue;
                long pop = s.Population;
                for (int k = 0; k < Commodities.Count; k++)
                {
                    // A good not wanted last year counts as fully supplied (Supply 1), so the first year it was wanted read as
                    // a shortage of something the town had never had; nor was it supplied then (B2, DESIGN 6.41).
                    s.PrevSupply[k] = w.Realism && s.Wanted[k] < 0.5 ? 0 : s.Supply[k];
                    s.Wanted[k] = p.TradeEnabled ? Wanted(w, s, k) : 0;
                    double need = Commodities.All[k].Need * pop * s.Wanted[k];
                    double use = Math.Min(s.Stock[k], need);
                    s.Supply[k] = need > 0 ? use / need : 1;
                    s.Stock[k] = (s.Stock[k] - use) * (1 - Commodities.All[k].Decay);
                    s.Price[k] = Price(w, s, k, pop);
                }
                TechSystem.Recompute(s, p);
            }
        }

        /// <summary>Each spring after polities and wars: merchants, market towns, merchant houses, pacts and embargoes,
        /// inequality and shortages. Then resets the year's counters.</summary>
        public static void Step(World w)
        {
            var p = w.Params;
            if (!p.TradeEnabled) return;
            var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)(uint)w.Season, TradeStreamTag));
            foreach (var s in w.Settlements)
            {
                if (!s.Alive) continue;
                long pop = s.Population;
                double labor = 0, merch = 0;
                for (int b = 0; b < s.BandCount; b++) { labor += s.CountInBand(b) * p.LaborShare[b]; merch += s.CountInOccupation(b, Economy.Merchant) * p.LaborShare[b]; }
                s.MerchantShare = labor > 0 ? merch / labor : 0;
                s.MerchantIncome += p.MerchantSmoothing * (s.MerchantIncomeYear - s.MerchantIncome);
            }
            Markets(w);
            Merchants(w, rng);
            Inequality(w);
            Accords(w, rng);
            Monopolies(w);
            Shortages(w);
            foreach (var s in w.Settlements)
            {
                if (s.Stock == null) continue;
                s.MerchantIncomeYear = 0; s.CommodityTradeYear = 0; s.MadeYear = 0;
                for (int k = 0; k < Commodities.Count; k++) { s.ImportYear[k] = 0; s.BestImport[k] = 0; s.LastSupplier[k] = s.MainSupplier[k]; s.MainSupplier[k] = 0; }
                s.Contacts.Clear();
            }
            foreach (var pol in w.Polities) pol.TollYear = 0;
        }

        // ---------- market towns ----------

        /// <summary>Value moved along a settlement's links this year (food), and how many links carry real trade.</summary>
        public static double LinkValue(World w, Settlement s, out int partners)
        {
            double v = 0; partners = 0;
            double floor = w.Params.MarketPartnerShare * Simulator.AnnualConsumption(s, w.Params);
            foreach (var l in w.Sites[s.SiteId - 1].Links)
            {
                int ei = w.EdgeIndex(s.SiteId, l.To);
                if (ei < 0) continue;
                double x = w.Routes[ei].ValueYear;
                v += x;
                if (x > floor) partners++;
            }
            return v;
        }

        /// <summary>A settlement becomes a market town when the trade through it (its links' value against its own
        /// consumption, smoothed) passes MarketThreshold x the median settlement's (and MarketFloor) with MarketPartners
        /// busy links; it stops being one below MarketKeep x that bar. Relative to the median, so the number of markets
        /// doesn't swing with how much the whole world trades.</summary>
        private static void Markets(World w)
        {
            var p = w.Params;
            var partnersOf = new int[w.Settlements.Count];
            var scores = new List<double>();
            foreach (var s in w.Settlements)
            {
                if (!s.Alive) { if (s.Market) s.Market = false; continue; }
                double need = Simulator.AnnualConsumption(s, p);
                if (need <= 0) continue;
                double v = LinkValue(w, s, out int partners);
                partnersOf[s.Id - 1] = partners;
                s.MarketScore += p.MarketSmoothing * (v / need - s.MarketScore);
                scores.Add(s.MarketScore);
            }
            if (scores.Count == 0) return;
            scores.Sort();
            double bar = Math.Max(p.MarketFloor, p.MarketThreshold * scores[scores.Count / 2]);
            foreach (var s in w.Settlements)
            {
                if (!s.Alive || Simulator.AnnualConsumption(s, p) <= 0) continue;
                int partners = partnersOf[s.Id - 1];
                if (!s.Market && s.MarketScore >= bar && partners >= p.MarketPartners && s.Population >= p.MarketMinPopulation * p.PopulationPerSettlement)
                {
                    s.Market = true; s.MarketSince = w.Season;
                    var ev = w.NewEvent(WorldEventType.MarketTown, s, s.MarketScore);
                    ev.Detail = partners + " trading partners";
                    ulong road = BusiestRoad(w, s);
                    if (road != 0) ev.Causes.Add(road);
                    s.MarketEvent = ev.Id;
                }
                else if (s.Market && s.MarketScore < p.MarketKeep * bar)
                {
                    s.Market = false;
                    var ev = w.NewEvent(WorldEventType.MarketLost, s, s.MarketScore);
                    ev.Causes.Add(s.MarketEvent);
                    ulong why = TradeTrouble(w, s);
                    if (why != 0) ev.Causes.Add(why);
                }
            }
        }

        private static ulong BusiestRoad(World w, Settlement s)
        {
            double best = 0; ulong ev = 0;
            foreach (var l in w.Sites[s.SiteId - 1].Links)
            {
                int ei = w.EdgeIndex(s.SiteId, l.To);
                if (ei < 0) continue;
                var r = w.Routes[ei];
                if (r.Road && r.RoadEvent != 0 && r.ValueYear > best) { best = r.ValueYear; ev = r.RoadEvent; }
            }
            return ev;
        }

        /// <summary>Why a settlement's trade fell: its polity's war, an embargo on it, or bandits on its roads (latest).</summary>
        private static ulong TradeTrouble(World w, Settlement s)
        {
            ulong best = 0;
            var pol = PolitySystem.Of(w, s);
            if (pol != null && pol.AtWar > 0) best = w.Wars[pol.AtWar - 1].StartEvent;
            if (pol != null)
                foreach (var kv in w.Accords)
                    if (kv.Value.Embargo && (kv.Key / 1_000_000 == pol.Id || kv.Key % 1_000_000 == pol.Id) && kv.Value.Event > best) best = kv.Value.Event;
            foreach (var l in w.Sites[s.SiteId - 1].Links)
            {
                int ei = w.EdgeIndex(s.SiteId, l.To);
                if (ei >= 0 && w.Routes[ei].BanditEvent > best && w.Routes[ei].Danger > 0.3) best = w.Routes[ei].BanditEvent;
            }
            return best;
        }

        // ---------- merchant houses ----------

        /// <summary>A merchant's drive (0..1): their town's merchant income against MerchantWealth x its consumption.</summary>
        public static double MerchantDrive(World w, Settlement s)
        {
            var p = w.Params;
            double need = Simulator.AnnualConsumption(s, p);
            if (need <= 0) return 0;
            double gp = Economy.GoodsPrice(w, s);
            return Math.Min(1, s.MerchantIncome * gp / (p.MerchantWealth * need) * (s.Market ? 1.5 : 1));
        }

        public static Character MerchantOf(World w, Settlement s)
        {
            Character best = null;
            foreach (var ch in s.Notables)
                if (ch.Status == CharacterStatus.Active && ch.Role == CharacterRole.Merchant && (best == null || ch.Standing > best.Standing)) best = ch;
            return best;
        }

        /// <summary>Rich market towns raise merchant notables (chance MerchantRise x drive a year, one at a time per
        /// town), often an heir of a remembered merchant house. Fixed draws: three per settlement.</summary>
        private static void Merchants(World w, Pcg32 rng)
        {
            var p = w.Params;
            foreach (var s in w.Settlements)
            {
                double u = rng.NextDouble(), uHeir = rng.NextDouble(), uHouse = rng.NextDouble();
                if (!s.Alive || w.Season < 0) continue;
                double drive = MerchantDrive(w, s);
                if (!s.Market || drive < p.MerchantRiseDrive || MerchantOf(w, s) != null) continue;
                if (u >= p.MerchantRise * drive) continue;
                if (!NotableBudget.Allow(w, s, CharacterRole.Merchant)) continue;
                Cohorts.Cohort from = null;
                for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
                    foreach (var c in s.Bands[b]) if (c.Key.Occupation == Economy.Merchant && c.Count > 1 && (from == null || c.Count > from.Count)) from = c;
                if (from == null) continue;
                from = Offices.Pick(w, s, CharacterRole.Merchant, from, c => c.Key.Occupation == Economy.Merchant ? c.Count : 0, out int minAge, out int maxAge);
                House house = null;
                double tot = 0;
                foreach (var hh in s.Houses) if (hh.Merchant) tot += hh.PeakStanding + 1e-9;
                if (tot > 0 && uHeir < p.MerchantHeirChance)
                {
                    double pick = uHouse * tot, acc = 0;
                    foreach (var hh in s.Houses) { if (!hh.Merchant) continue; acc += hh.PeakStanding + 1e-9; house = hh; if (pick < acc) break; }
                }
                var req = new Promotion.PromotionRequest
                {
                    CohortKey = from.Key, CauseEventId = s.MarketEvent, Season = w.Season, CharacterId = w.NextCharacterId++,
                    Temperature = p.RebelTemperature, Candidates = p.RebelCandidates, Profile = Profiles.Merchant(w.Defs),
                    InheritAxes = house != null ? house.BaseAxes : null, Heritability = p.Heritability, MinAge = minAge, MaxAge = maxAge,
                };
                var child = house != null ? Families.HeirIn(w, s, house.Id) : null; // a child of the house first
                if (child != null) from = Families.Prepare(w, child, req) ?? from;
                var ch = w.Promoter.Promote(from, req);
                if (req.Born.HasValue) Families.Risen(w, child, ch);
                IdeaSystem.TakeIdeas(w, from, ch, new Pcg32(SeedMix.Of(w.Seed, (ulong)s.Id, (ulong)(uint)w.Season, TradeStreamTag + 1)));
                ch.Role = CharacterRole.Merchant; ch.Settlement = s.Id; ch.RoseSeason = w.Season;
                ch.Standing = ch.PeakStanding = p.MerchantInitialStanding;
                w.Characters.Add(ch); s.Notables.Add(ch); w.LivingNotables++; NotableBudget.Admitted(w, ch);
                var ev = w.NewEvent(WorldEventType.Merchant, s, 0);
                ev.CharacterId = ch.Id;
                if (s.MarketEvent != 0) ev.Causes.Add(s.MarketEvent);
                if (house != null)
                {
                    ch.HouseId = house.Id; ch.HeirOf = house.LastMember;
                    ev.Detail = "heir to a merchant house";
                    ch.Biography.Add("Heir to the merchant house of character " + house.Id + ".");
                }
                else { ch.HouseId = ch.Id; ev.Detail = "founded a merchant house"; }
                Families.Household(w, ch);
                ch.Biography.Add("Season " + w.Season + ": rose as a merchant in settlement " + s.Id + " (event " + ev.Id + ").");
            }
        }

        // ---------- inequality ----------

        /// <summary>Two-class inequality (Gini) between merchants and everyone else, from their incomes per worker, plus
        /// a merchant notable's fortune. Adds grievance (Simulator) and is shown in the viewer.</summary>
        private static void Inequality(World w)
        {
            var p = w.Params;
            foreach (var s in w.Settlements)
            {
                if (!s.Alive) { s.Inequality = 0; continue; }
                double labor = s.FarmLabor + s.CraftLabor + s.SoldierLabor;
                double a = s.MerchantShare;
                if (labor <= 0 || a <= 0) { s.Inequality = 0; continue; }
                double gp = Economy.GoodsPrice(w, s);
                double others = (s.LastHarvest + s.LastGoodsMade * gp) / Math.Max(1e-9, labor);
                double mine = s.MerchantIncome * gp / Math.Max(1e-9, a * labor / Math.Max(1e-9, 1 - a));
                double r = others > 0 ? mine / others : 1;
                double g = r > 1 ? a * (1 - a) * (r - 1) / (1 + a * (r - 1)) : 0;
                var m = MerchantOf(w, s);
                if (m != null) g += p.MerchantInequality * m.Standing;
                g += LocalFigures.Inequality(w, s);
                s.Inequality = Math.Min(1, g);
            }
        }

        // ---------- pacts and embargoes ----------

        /// <summary>Value moved across the border of two polities this year, and its share of the smaller side's
        /// consumption (scaled by PactTradeRef, at most 1).</summary>
        public static double BorderTrade(World w, Polity a, Polity b)
        {
            double v = 0;
            foreach (var id in a.Members)
            {
                var s = w.Settlements[id - 1];
                foreach (var l in w.Sites[s.SiteId - 1].Links)
                {
                    var o = Links.At(w, l.To);
                    if (o == null || o.PolityId != b.Id) continue;
                    int ei = w.EdgeIndex(s.SiteId, l.To);
                    if (ei >= 0) v += w.Routes[ei].ValueYear;
                }
            }
            double ca = 0, cb = 0;
            foreach (var id in a.Members) ca += Simulator.AnnualConsumption(w.Settlements[id - 1], w.Params);
            foreach (var id in b.Members) cb += Simulator.AnnualConsumption(w.Settlements[id - 1], w.Params);
            return Math.Min(1, v / Math.Max(1, w.Params.PactTradeRef * Math.Min(ca, cb)));
        }

        private static double MerchantVoice(World w, Polity pol)
        {
            double best = 0;
            foreach (var id in pol.Members) { var m = MerchantOf(w, w.Settlements[id - 1]); if (m != null) best = Math.Max(best, m.Standing); }
            return best;
        }

        /// <summary>Each spring: neighbouring polities that trade a lot sign pacts (no tolls, war less likely); hostile
        /// ones (enmity, rival faiths) impose embargoes (no trade across the border). Wars end pacts; embargoes lapse
        /// after EmbargoYears. Fixed draws: two per pair of polities, in id order.</summary>
        private static void Accords(World w, Pcg32 rng)
        {
            var p = w.Params;
            // Lapse and break.
            var keys = new List<long>(w.Accords.Keys);
            keys.Sort();
            foreach (var key in keys)
            {
                var acc = w.Accords[key];
                var pa = w.Polities[(int)(key / 1_000_000) - 1]; var pb = w.Polities[(int)(key % 1_000_000) - 1];
                bool war = pa.AtWar > 0 && pa.AtWar == pb.AtWar;
                if (pa.Ended || pb.Ended || war || (acc.Embargo && w.Season >= acc.Until))
                {
                    w.Accords.Remove(key);
                    if (pa.Ended || pb.Ended) continue;
                    var ev = w.NewEvent(acc.Embargo ? WorldEventType.Embargo : WorldEventType.TradePact, w.Settlements[(acc.Embargo ? w.Polities[acc.By - 1] : pa).Capital - 1], 0);
                    ev.Polity = acc.Embargo ? acc.By : pa.Id; ev.OtherParty = acc.Embargo ? (acc.By == pa.Id ? pb.Id : pa.Id) : pb.Id;
                    ev.Detail = war ? (acc.Embargo ? "embargo ended by war" : "pact broken by war") : "embargo lifted";
                    ev.Causes.Add(acc.Event);
                    if (war) { ev.War = pa.AtWar; ev.Causes.Add(w.Wars[pa.AtWar - 1].StartEvent); }
                }
            }
            int nP = w.Polities.Count;
            for (int i = 0; i < nP; i++)
            {
                var a = w.Polities[i];
                if (a.Ended || a.Members.Count == 0) continue;
                foreach (var b in WarSystem.Neighbours(w, a))
                {
                    if (b.Id <= a.Id) continue;
                    double uPact = rng.NextDouble(), uEmb = rng.NextDouble();
                    if (b.Ended || w.Accords.ContainsKey(Key(a.Id, b.Id))) continue;
                    if (a.AtWar > 0 && a.AtWar == b.AtWar) continue;
                    double trade = BorderTrade(w, a, b);
                    double enmity = Math.Min(1, WarSystem.Enmity(w, a.Id, b.Id) + WarSystem.Enmity(w, b.Id, a.Id));
                    double feudA = WarSystem.FaithFeud(w, a, b), feudB = WarSystem.FaithFeud(w, b, a);
                    double pact = p.PactRate * trade * (1 + p.PactMerchant * (MerchantVoice(w, a) + MerchantVoice(w, b))) * (1 - enmity) * (1 - Math.Min(1, 0.5 * (feudA + feudB)));
                    if (uPact < pact) { Sign(w, a, b, false, a.Id, 0); continue; }
                    // The more hostile side imposes the embargo.
                    double hostA = WarSystem.Enmity(w, a.Id, b.Id) + feudA * (a.Government == Government.Theocracy ? 1.5 : 1);
                    double hostB = WarSystem.Enmity(w, b.Id, a.Id) + feudB * (b.Government == Government.Theocracy ? 1.5 : 1);
                    var by = hostA >= hostB ? a : b;
                    double emb = p.EmbargoRate * Math.Min(2, Math.Max(hostA, hostB)) * (1 - 0.5 * trade);
                    if (uEmb < emb) Sign(w, a, b, true, by.Id, hostA >= hostB ? CauseOfHostility(w, a, b) : CauseOfHostility(w, b, a));
                }
            }
        }

        private static ulong CauseOfHostility(World w, Polity by, Polity other)
        {
            ulong last = WarSystem.LastWarBetween(w, by.Id, other.Id);
            if (last != 0) return last;
            ulong riv = WarSystem.LatestOf(w, by, WorldEventType.Rivalry);
            return riv;
        }

        private static void Sign(World w, Polity a, Polity b, bool embargo, int by, ulong cause)
        {
            var p = w.Params;
            var maker = w.Polities[by - 1]; var other = maker == a ? b : a;
            var acc = new TradeAccord { Embargo = embargo, By = by, Since = w.Season, Until = embargo ? w.Season + 4 * p.EmbargoYears : int.MaxValue };
            var ev = w.NewEvent(embargo ? WorldEventType.Embargo : WorldEventType.TradePact, w.Settlements[maker.Capital - 1], 0);
            ev.Polity = maker.Id; ev.OtherParty = other.Id;
            if (maker.Ruler > 0) ev.CharacterId = maker.Ruler;
            if (!embargo)
            {
                var m = MerchantOf(w, w.Settlements[maker.Capital - 1]) ?? MerchantOf(w, w.Settlements[other.Capital - 1]);
                if (m != null) { ev.CharacterId = m.Id; ev.Detail = "urged by a merchant"; }
                ulong road = BusiestRoad(w, w.Settlements[maker.Capital - 1]);
                if (road != 0) ev.Causes.Add(road);
            }
            if (cause != 0) ev.Causes.Add(cause);
            acc.Event = ev.Id;
            w.Accords[Key(a.Id, b.Id)] = acc;
        }

        // ---------- monopolies ----------

        /// <summary>A polity holding at least MonopolyHold of the settled deposits of a commodity (and two or more)
        /// declares a monopoly on it (a law, with an export duty); it lapses below 0.8 x that share.</summary>
        private static void Monopolies(World w)
        {
            var p = w.Params;
            var total = new int[Commodities.Count];
            foreach (var s in w.Settlements) if (s.Alive) for (int k = 0; k < Commodities.Count; k++) if (HasDeposit(w, s, k)) total[k]++;
            foreach (var pol in w.Polities)
            {
                if (pol.Ended) { pol.Monopoly = 0; continue; }
                for (int k = 0; k < Commodities.Count; k++)
                {
                    int held = 0;
                    foreach (var id in pol.Members) if (HasDeposit(w, w.Settlements[id - 1], k)) held++;
                    double share = total[k] > 0 ? held / (double)total[k] : 0;
                    bool has = (pol.Monopoly & (1 << k)) != 0;
                    if (!has && held >= 2 && share >= p.MonopolyHold) { pol.Monopoly |= 1 << k; PolitySystem.TradeLaw(w, pol, "a monopoly on " + Commodities.Name(k), true, 0, k); }
                    else if (has && (held < 2 || share < 0.8 * p.MonopolyHold)) { pol.Monopoly &= ~(1 << k); PolitySystem.TradeLaw(w, pol, "the monopoly on " + Commodities.Name(k), false, 0, k); }
                }
            }
        }

        // ---------- shortages ----------

        /// <summary>A settlement that had enough of a needed commodity (supply at least ShortageHigh the year before)
        /// and now has under ShortageLow records a shortage, citing why its main supplier stopped: war, embargo, bandits,
        /// the supplier's own trouble. Effects follow from supply (metalworking, salt).</summary>
        private static void Shortages(World w)
        {
            var p = w.Params;
            foreach (var s in w.Settlements)
            {
                if (!s.Alive || s.Stock == null) continue;
                for (int k = 0; k < Commodities.Count; k++)
                {
                    if (Commodities.All[k].Kind == CommodityKind.Luxury) continue; // M16 data: was k < Luxury (staples and metals only)
                    if (s.ShortageEvent[k] != 0 && s.Supply[k] >= p.ShortageHigh) s.ShortageEvent[k] = 0;
                    if (s.Wanted[k] < 0.5 || s.ShortageEvent[k] != 0 || s.Supply[k] >= p.ShortageLow || s.PrevSupply[k] < p.ShortageHigh || w.Season - s.ShortageSeason[k] < 4 * p.ShortageYears) continue;
                    var ev = w.NewEvent(WorldEventType.Shortage, s, 1 - s.Supply[k]);
                    ev.Commodity = k;
                    int sup = s.LastSupplier[k];
                    if (sup > 0 && sup != s.Id)
                    {
                        var o = w.Settlements[sup - 1];
                        ev.OtherParty = sup;
                        ulong why = 0;
                        if (!o.Alive) why = LastOfType(o, WorldEventType.Abandonment);
                        else if (!Open(w, s, o))
                        {
                            var pa = PolitySystem.Of(w, s);
                            if (pa != null && pa.AtWar > 0) why = w.Wars[pa.AtWar - 1].StartEvent;
                            var acc = Accord(w, s.PolityId, o.PolityId);
                            if (acc != null && acc.Embargo) why = acc.Event;
                        }
                        else
                        {
                            int ei = w.EdgeIndex(s.SiteId, o.SiteId);
                            if (ei >= 0 && w.Routes[ei].BanditEvent != 0 && w.Routes[ei].Danger > 0.3) why = w.Routes[ei].BanditEvent;
                            if (why == 0 && o.ShortageEvent != null && o.ShortageEvent[k] != 0) why = o.ShortageEvent[k];
                            if (why == 0) why = LastOfType(o, WorldEventType.Plague);
                            if (why == 0) why = LastOfType(o, WorldEventType.Famine);
                        }
                        if (why != 0) ev.Causes.Add(why);
                    }
                    s.ShortageEvent[k] = ev.Id; s.ShortageSeason[k] = w.Season;
                    Simulator.Remember(s, ev, p);
                }
            }
        }

        private static ulong LastOfType(Settlement s, WorldEventType t)
        {
            WorldEvent best = null;
            foreach (var e in s.Recent) if (e.Type == t && (best == null || e.Id > best.Id)) best = e;
            return best != null ? best.Id : 0;
        }

        // ---------- wars over trade ----------

        /// <summary>What a polity could gain by war on another (M11, a cause of war): the market towns and deposits on
        /// the other side of the border that it is short of, and an embargo against it.</summary>
        public static double TradeLure(World w, Polity a, Polity b) { return TradeLure(w, a, b, out _, out _, out _); }

        /// <summary>As above, telling which: the town on the border, the good it has most of what a lacks (-1: none a
        /// tenth short), whether b's embargo is part of it.</summary>
        internal static double TradeLure(World w, Polity a, Polity b, out int town, out int good, out bool embargo)
        {
            town = 0; good = -1; embargo = false;
            if (!w.Params.TradeEnabled) return 0;
            var lack = new double[Commodities.Count];
            int n = 0;
            foreach (var id in a.Members)
            {
                var s = w.Settlements[id - 1];
                if (s.Stock == null) continue;
                for (int k = 0; k < Commodities.Count; k++) lack[k] += s.Wanted[k] * (1 - s.Supply[k]);
                n++;
            }
            if (n == 0) return 0;
            double best = 0;
            foreach (var id in b.Members)
            {
                var o = w.Settlements[id - 1];
                if (!o.Alive) continue;
                bool border = false;
                foreach (var (x, _) in Links.Neighbours(w, o)) if (x.PolityId == a.Id) { border = true; break; }
                if (!border) continue;
                double v = o.Market ? 0.5 : 0;
                for (int k = 0; k < Commodities.Count; k++) if (HasDeposit(w, o, k)) v += lack[k] / n;
                if (v <= best) continue;
                best = v; town = o.Id; good = -1;
                for (int k = 0; k < Commodities.Count; k++) if (HasDeposit(w, o, k) && lack[k] / n >= (good < 0 ? 0.1 : lack[good] / n)) good = k;
            }
            var acc = Accord(w, a.Id, b.Id);
            if (acc != null && acc.Embargo && acc.By == b.Id) { best += 0.5; embargo = true; }
            return best;
        }

        /// <summary>The event a trade war cites: the embargo against the attacker, else a shortage among its members,
        /// else the target's market town.</summary>
        public static ulong TradeWarCause(World w, Polity a, Polity b)
        {
            var acc = Accord(w, a.Id, b.Id);
            if (acc != null && acc.Embargo && acc.By == b.Id) return acc.Event;
            ulong best = 0;
            foreach (var id in a.Members) { var s = w.Settlements[id - 1]; if (s.ShortageEvent != null) foreach (var e in s.ShortageEvent) if (e > best) best = e; }
            if (best != 0) return best;
            foreach (var id in b.Members) { var o = w.Settlements[id - 1]; if (o.Market && o.MarketEvent > best) best = o.MarketEvent; }
            return best;
        }

        /// <summary>How much a pact or a merchant lobby holds a polity back from war on another (multiplies the rate).</summary>
        public static double PeaceFactor(World w, Polity a, Polity b)
        {
            if (!w.Params.TradeEnabled) return 1;
            var acc = Accord(w, a.Id, b.Id);
            double f = acc != null && !acc.Embargo ? 1 - w.Params.PactPeace : 1;
            return f * (1 - w.Params.MerchantPeace * MerchantVoice(w, a) * BorderTrade(w, a, b));
        }

        /// <summary>Merchants' income relative to farmers' (1 = equal), for job changes.</summary>
        public static double MerchantPremium(World w, Settlement s)
        {
            var p = w.Params;
            double yF = s.FarmLabor > 0 ? s.LastHarvest / s.FarmLabor : 0;
            double mLabor = s.MerchantShare * Math.Max(1, s.FarmLabor + s.CraftLabor + s.SoldierLabor);
            double yM = mLabor > 0 ? s.MerchantIncome * Economy.GoodsPrice(w, s) / mLabor : p.MerchantSeedPremium * yF;
            return yF > 0 ? yM / yF : 1;
        }
    }
}
