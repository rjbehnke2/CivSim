using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;
using CivSim.Core.Promotion;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// What flows between settlements along the map's links (M5), once per season after every settlement has stepped:
    ///   abandonment: a settlement below AbandonPopulation moves everyone to its most attractive neighbour
    ///   trade: food from full granaries to empty ones (paid in goods when the buyer can), goods from where they are
    ///          cheap to where they are dear (paid in food)
    ///   contagion: this season's riots raise neighbours' grievance and become citable causes there
    ///   each spring: occupations shift, people migrate toward more attractive neighbours, crowded settlements found
    ///          new ones on empty sites, and strong movements open branches next door
    /// Links are processed in a fixed order (edges sorted by site ids), so results are deterministic.
    /// </summary>
    public static class Links
    {
        public const ulong LinkStreamTag = 0x1A4C, EconStreamTag = 0xEC05;

        public static void Step(World w)
        {
            int season = w.Season;
            bool spring = World.SeasonOfYear(season) == 0;
            var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)(uint)season, LinkStreamTag));
            Abandon(w);
            Trade(w);
            Contagion(w);
            w.RiotsThisSeason.Clear();
            if (!spring) return;
            foreach (var s in w.Settlements)
            {
                if (!s.Alive) continue;
                Economy.ShiftOccupations(w, s, new Pcg32(SeedMix.Of(w.Seed, (ulong)s.Id, (ulong)(uint)season, EconStreamTag)));
            }
            Migrate(w, rng);
            if (season >= 0)
            {
                Found(w, rng);
                Spread(w, rng);
            }
        }

        public static Settlement At(World w, int siteId)
        {
            int id = w.Sites[siteId - 1].SettlementId;
            return id > 0 ? w.Settlements[id - 1] : null;
        }

        /// <summary>Linked, inhabited neighbours of a settlement, with their distance.</summary>
        public static IEnumerable<(Settlement s, double d)> Neighbours(World w, Settlement s)
        {
            foreach (var l in w.Sites[s.SiteId - 1].Links)
            {
                var o = At(w, l.To);
                if (o != null && o.Alive && o.Population > 0) yield return (o, l.Distance);
            }
        }

        // ---------- trade ----------

        public static void Trade(World w)
        {
            var p = w.Params;
            if (World.SeasonOfYear(w.Season) == 0)
                foreach (var s in w.Settlements) { s.FoodTradedYear = 0; s.GoodsTradedYear = 0; }
            // Trade moves only food and goods, never people: each settlement's population and consumption are fixed
            // for the whole pass, so compute them once (integer counts; consumption by the same expression).
            int nSet = w.Settlements.Count;
            var pop = new long[nSet];
            var need = new double[nSet];
            for (int i = 0; i < nSet; i++)
            {
                var s = w.Settlements[i];
                pop[i] = s.Population;
                if (s.Alive && pop[i] > 0) need[i] = Simulator.AnnualConsumption(s, p);
            }
            for (int ei = 0; ei < w.Edges.Count; ei++)
            {
                var e = w.Edges[ei];
                var a = At(w, e.A); var b = At(w, e.B);
                if (a == null || b == null || !a.Alive || !b.Alive || pop[a.Id - 1] <= 0 || pop[b.Id - 1] <= 0) continue;
                long popA = pop[a.Id - 1], popB = pop[b.Id - 1];
                double access = Map.Access(e.Distance, p), arrive = Math.Max(0, 1 - p.TradeLoss * (p.TradeEnabled ? RouteSystem.Distance(w, ei) : e.Distance)), lost = 0; // roads (M11) shorten the way
                if (p.TradeEnabled)
                {
                    // M11: closed by war or embargo; merchants, roads and the season scale the flows; bandits take a share.
                    if (!TradeSystem.Open(w, a, b)) continue;
                    access = RouteSystem.Access(w, ei) * TradeSystem.Capacity(w, a, b) * RouteSystem.SeasonFactor(w, a, b);
                    lost = RouteSystem.Loss(w, ei);
                    TradeSystem.Exchange(w, a, b, access, arrive, lost, popA, popB, ei);
                    arrive *= 1 - lost;
                }

                // Food: toward the settlement with fewer years of stores.
                double na = need[a.Id - 1], nb = need[b.Id - 1];
                var giver = a; var taker = b; double ng = na, nt = nb; long popG = popA, popT = popB;
                if (a.FoodStores / na < b.FoodStores / nb) { giver = b; taker = a; ng = nb; nt = na; popG = popB; popT = popA; }
                double f = p.FoodTradeRate * access * 0.5 * (giver.FoodStores / ng - taker.FoodStores / nt) * Math.Min(ng, nt);
                f = Math.Min(f, Math.Max(0, giver.FoodStores - p.FoodKeepYears * ng));
                if (f > 0)
                {
                    double price = 0.5 * (Economy.GoodsPrice(w, giver, popG) + Economy.GoodsPrice(w, taker, popT));
                    double paid = Math.Min(f / price, p.PayShare * taker.Goods);
                    double gift = Math.Max(0, Math.Min(1, p.FoodGiftShare * (1 + p.IdeaCharity * IdeaSystem.Effect(giver, DefaultDefs.Empathy))));
                    double food = paid * price + (f - paid * price) * gift;
                    giver.FoodStores -= food; taker.FoodStores += food * arrive;
                    taker.Goods -= paid; giver.Goods += paid * arrive;
                    giver.FoodTradedYear += food; taker.FoodTradedYear += food; giver.TradeVolume += food; taker.TradeVolume += food;
                    if (p.TradeEnabled) { TradeSystem.PayMerchants(w, giver, taker, paid * p.MerchantCut * arrive); giver.Goods -= paid * p.MerchantCut * arrive; RouteSystem.Record(w, ei, food); }
                }

                // Goods: from where they are cheap to where they are dear, paid in food.
                double pa = Economy.GoodsPrice(w, a, popA), pb = Economy.GoodsPrice(w, b, popB);
                var seller = a; var buyer = b; double pc = pa, pd = pb, nbuy = nb;
                if (pa > pb) { seller = b; buyer = a; pc = pb; pd = pa; nbuy = na; }
                if (pd <= pc) continue;
                double mid = 0.5 * (pc + pd);
                double q = p.GoodsTradeRate * access * (1 - pc / pd) * seller.Goods;
                q = Math.Min(q, Math.Max(0, buyer.FoodStores - p.GoodsPayKeepYears * nbuy) / mid);
                if (q <= 0) continue;
                seller.Goods -= q; buyer.Goods += q * arrive;
                buyer.FoodStores -= q * mid; seller.FoodStores += q * mid * arrive;
                seller.GoodsTradedYear += q; buyer.GoodsTradedYear += q; seller.TradeVolume += q * mid; buyer.TradeVolume += q * mid;
                if (p.TradeEnabled) { double cut = q * p.MerchantCut; seller.Goods -= cut; TradeSystem.PayMerchants(w, seller, buyer, cut); RouteSystem.Record(w, ei, q * mid); }
            }
        }

        // ---------- unrest ----------

        /// <summary>Riots spark unrest next door: neighbours' adults grow angrier, and may cite the riot later.</summary>
        public static void Contagion(World w)
        {
            var p = w.Params;
            foreach (var riot in w.RiotsThisSeason)
            {
                var s = w.Settlements[riot.Settlement - 1];
                foreach (var (o, d) in Neighbours(w, s))
                {
                    var ts = ReligionSystem.TempleOf(w, s); var to = ReligionSystem.TempleOf(w, o);
                    bool rivals = ts != null && to != null && ts.Faith != to.Faith;
                    double bump = p.RiotContagion * Map.Access(d, p) * riot.Severity * (rivals ? 1 + p.RivalryContagion : 1);
                    for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
                        foreach (var c in o.Bands[b]) c.Grievance = Math.Min(1, c.Grievance + bump * (1 - c.Grievance));
                    Simulator.Remember(o, riot, p);
                }
            }
        }

        /// <summary>Each spring, a movement with a strong leader may open a branch in a linked settlement.</summary>
        public static void Spread(World w, Pcg32 rng)
        {
            var p = w.Params;
            int nSettlements = w.Settlements.Count;
            for (int si = 0; si < nSettlements; si++)
            {
                var s = w.Settlements[si];
                if (!s.Alive) continue;
                var ids = new List<int>(s.GroupIds);
                foreach (var gid in ids)
                {
                    var g = w.Groups[gid];
                    if (g.Kind != GroupKind.Faction || g.Dissolved || g.ParentGroup >= 0 || g.LeaderId < 0) continue;
                    var leader = w.CharacterById(g.LeaderId);
                    if (leader.Status != CharacterStatus.Active || leader.Standing < p.FactionSpreadStanding) continue;
                    foreach (var (o, d) in Neighbours(w, s))
                    {
                        double u = rng.NextDouble();
                        if (u >= p.FactionSpreadRate * Map.Access(d, p)) continue;
                        bool has = false;
                        foreach (var bid in g.Branches) { var bg = w.Groups[bid]; if (!bg.Dissolved && bg.Settlement == o.Id) has = true; }
                        if (!has) Groups.Branch(w, o, g, leader, rng);
                    }
                }
            }
        }

        // ---------- people ----------

        /// <summary>How much people want to live here (migration pull, the abandonment destination).</summary>
        public static double Attractiveness(World w, Settlement s)
        {
            var p = w.Params;
            long pop = s.Population;
            double room = pop > 0 ? Math.Max(-1, Math.Min(1, Math.Log(s.Land / (pop * p.LandPerPerson)))) : 1;
            return p.MigFood * Math.Min(s.Prosperity, 1.6) + p.MigSafety * s.Safety - p.MigGrievance * Simulator.AdultGrievance(w, s) + p.MigRoom * room
                + (s.Market ? p.MarketAttraction : 0); // M11: market towns draw people in
        }

        public static void Migrate(World w, Pcg32 rng)
        {
            var p = w.Params;
            int n = w.Settlements.Count;
            var att = new double[n];
            // Nobody moves until the flows are known: populations are fixed through the rate pass.
            var pop = new long[n];
            for (int i = 0; i < n; i++) pop[i] = w.Settlements[i].Population;
            for (int i = 0; i < n; i++) if (w.Settlements[i].Alive && pop[i] > 0) att[i] = Attractiveness(w, w.Settlements[i]);
            // Rates from the state at the start of the step, then capped per source.
            var flows = new List<(int from, int to, double rate)>();
            var outRate = new double[n];
            foreach (var e in w.Edges)
            {
                var a = At(w, e.A); var b = At(w, e.B);
                if (a == null || b == null || !a.Alive || !b.Alive || pop[a.Id - 1] <= 0 || pop[b.Id - 1] <= 0) continue;
                double access = Map.Access(e.Distance, p);
                double gap = att[b.Id - 1] - att[a.Id - 1];
                if (Math.Abs(gap) <= p.MigrationThreshold) continue;
                var (from, to) = gap > 0 ? (a, b) : (b, a);
                double rate = p.MigrationRate * access * (Math.Abs(gap) - p.MigrationThreshold);
                flows.Add((from.Id, to.Id, rate));
                outRate[from.Id - 1] += rate;
            }
            var axisShift = MigrantShift(w);
            foreach (var (fromId, toId, rate0) in flows)
            {
                var from = w.Settlements[fromId - 1]; var to = w.Settlements[toId - 1];
                double rate = rate0 * Math.Min(1, p.MigrationMax / Math.Max(1e-12, outRate[fromId - 1]));
                long popFrom = from.Population;
                long moved = MovePeople(w, from, to, rate, axisShift, rng);
                if (moved <= 0) continue;
                double food = from.FoodStores * moved / Math.Max(1, popFrom);
                from.FoodStores -= food; to.FoodStores += food;
                from.MigrantsOut += moved; to.MigrantsIn += moved;
                if (moved < p.MigrationEventMin) continue;
                var ev = w.NewEvent(WorldEventType.Migration, from, (double)moved / Math.Max(1, popFrom));
                ev.OtherParty = to.Id;
                ev.Detail = moved + " people moved";
                ev.Deaths = 0;
                CiteRecent(from, ev, p);
            }
        }

        /// <summary>Move a share of every band's farmers (by MigrationAgeWeight), tilted toward curious, ambitious people.</summary>
        internal static long MovePeople(World w, Settlement from, Settlement to, double rate, double[] axisShift, Pcg32 rng)
        {
            var p = w.Params;
            long moved = 0;
            for (int b = 0; b < from.BandCount; b++)
            {
                var c = from.Main(b);
                long k = Simulator.StochasticRound(rate * p.MigrationAgeWeight[b] * c.Count, rng);
                if (k <= 0 || c.Count <= 1) continue;
                long kk = Math.Min(k, c.Count - 1);
                Splitter.MoveShifted(c, to.Main(b), kk, axisShift, null, rng); // M16: TakeShifted + Absorb without allocating
                moved += c.Axes.Length > 0 ? kk : 0; // the slice's count
            }
            return moved;
        }

        private static double[] MigrantShift(World w)
        {
            var p = w.Params;
            var a = new double[w.Defs.Axes.Length];
            a[DefaultDefs.Curiosity] = p.MigrantCuriosity; a[DefaultDefs.Ambition] = p.MigrantAmbition; a[DefaultDefs.Orthodoxy] = p.MigrantOrthodoxy;
            return a;
        }

        /// <summary>Each spring, crowded settlements may found a new one on an empty linked site (best land first).</summary>
        public static void Found(World w, Pcg32 rng)
        {
            var p = w.Params;
            int n = w.Settlements.Count;
            for (int i = 0; i < n; i++)
            {
                var a = w.Settlements[i];
                double u = rng.NextDouble();
                if (!a.Alive || a.Population < p.FoundingMinPop || a.Prosperity >= p.FoundingProsperity || u >= p.FoundingRate) continue;
                Site best = null; double bestScore = 0;
                foreach (var l in w.Sites[a.SiteId - 1].Links)
                {
                    var site = w.Sites[l.To - 1];
                    if (site.SettlementId != 0) continue;
                    double score = site.Fertility * Map.Access(l.Distance, p);
                    if (best == null || score > bestScore) { best = site; bestScore = score; }
                }
                if (best == null) continue;
                var s = w.AddSettlement(best, rng);
                s.FoundedSeason = w.Season; s.FoundedFrom = a.Id;
                long before = a.Population;
                var axisShift = MigrantShift(w);
                long moved = 0;
                for (int b = 0; b < a.BandCount; b++)
                {
                    var c = a.Main(b);
                    long k = (long)Math.Round(p.FoundingShare * c.Count);
                    if (k <= 0 || c.Count <= 1) continue;
                    var slice = Splitter.TakeShifted(c, Math.Min(k, c.Count - 1), axisShift, null, rng);
                    moved += slice.Count;
                    s.Main(b).Absorb(slice);
                }
                double food = Math.Min(a.FoodStores, p.FoundingStoresYears * Simulator.AnnualConsumption(s, p));
                a.FoodStores -= food; s.FoodStores += food;
                TechSystem.Inherit(w, s, a); // settlers take their home's knowledge
                double goods = a.Goods * moved / Math.Max(1, before);
                a.Goods -= goods; s.Goods += goods;
                a.MigrantsOut += moved; s.MigrantsIn += moved;
                var ev = w.NewEvent(WorldEventType.Founding, s, 0);
                ev.OtherParty = a.Id;
                ev.Detail = "founded by " + moved + " settlers";
                CiteRecent(a, ev, p);
                PolitySystem.Colony(w, s, a, ev); // a colony keeps allegiance to home (M9)
            }
        }

        /// <summary>A settlement too small to go on is abandoned: its groups dissolve, and everyone (notables too) moves
        /// to the most attractive neighbour with the food and goods left. One nobody lives in any more and no neighbour
        /// is left to is abandoned too, and any notables still there die (nothing steps an empty town, so they would
        /// otherwise live, and count against the notable budget, for ever; in older saves they do: World.OldEmptyTowns).</summary>
        public static void Abandon(World w)
        {
            var p = w.Params;
            int n = w.Settlements.Count;
            for (int i = 0; i < n; i++)
            {
                var s = w.Settlements[i];
                if (!s.Alive) continue;
                long pop = s.Population;
                if (pop >= p.AbandonPopulation) continue;
                Settlement dest = null; double best = 0;
                foreach (var (o, _) in Neighbours(w, s))
                {
                    double a = Attractiveness(w, o);
                    if (dest == null || a > best) { dest = o; best = a; }
                }
                if (dest == null && pop > 0) continue; // nowhere to go
                Groups.DissolveAll(w, s);
                var ev = w.NewEvent(WorldEventType.Abandonment, s, 0);
                if (dest != null)
                {
                    for (int b = 0; b < s.BandCount; b++)
                        foreach (var c in s.Bands[b])
                            if (c.Count > 0) Simulator.GroupCohort(w, dest, b, 0, c.Key.Occupation).AbsorbAll(c);
                    dest.FoodStores += s.FoodStores; dest.Goods += s.Goods;
                    foreach (var ch in s.Notables)
                    {
                        ch.Settlement = dest.Id;
                        dest.Notables.Add(ch);
                        ch.Biography.Add("Season " + w.Season + ": moved to settlement " + dest.Id + " when settlement " + s.Id + " was abandoned (event " + ev.Id + ").");
                    }
                    s.Notables.Clear();
                    dest.MigrantsIn += pop; s.MigrantsOut += pop;
                    ev.OtherParty = dest.Id;
                }
                else if (!w.OldEmptyTowns) // no one is left and there is nowhere to go: the last notables die with the town
                    foreach (var ch in s.Notables.ToArray()) Simulator.Kill(w, s, ch, ev, "died, the last of an abandoned town, aged " + ch.AgeYears);
                Families.Abandon(w, s, dest, ev);
                s.FoodStores = 0; s.Goods = 0;
                if (s.OpenFamine != null) { s.OpenFamine.IsOpen = false; s.OpenFamine.EndSeason = w.Season; s.OpenFamine = null; }
                ev.Detail = "abandoned with " + pop + " people left";
                CiteRecent(s, ev, p);
                s.Abandoned = true;
                s.AbandonedSeason = w.Season;
                w.Sites[s.SiteId - 1].SettlementId = 0;
            }
        }

        /// <summary>Cite the settlement's recent shocks (famine, plague, raid, riot) as an event's causes.</summary>
        private static void CiteRecent(Settlement s, WorldEvent ev, SimParams p)
        {
            foreach (var e in s.Recent)
            {
                bool kind = e.Type == WorldEventType.Famine || e.Type == WorldEventType.Plague || e.Type == WorldEventType.Raid || e.Type == WorldEventType.Riot;
                if (kind && (e.IsOpen || ev.Season - e.EndSeason <= p.RiotMemoryWindow) && !ev.Causes.Contains(e.Id)) ev.Causes.Add(e.Id);
            }
        }
    }
}
