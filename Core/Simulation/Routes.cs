using System;
using System.Collections.Generic;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// The trade state of one map link (M11), World.Routes[i] for World.Edges[i]: how much moves along it, whether it
    /// has become a named route (a road), and how dangerous it is.
    /// </summary>
    public sealed class TradeRoute
    {
        /// <summary>Value moved along the link this year (food, goods and commodities, in food), and its smoothed level.</summary>
        public double ValueYear, Level;
        /// <summary>A named route (road) since a season, its founding event, and its main commodity (-1 = staples).</summary>
        public bool Road;
        public int RoadSince, Goods = -1;
        public ulong RoadEvent;
        /// <summary>Bandit danger (0..1) and the latest banditry event on this link.</summary>
        public double Danger;
        public ulong BanditEvent;
        /// <summary>Caravans that passed along this link (since the start).</summary>
        public int Caravans;
        /// <summary>This year's value moved by commodity (Commodities.All order; staples are not split out).</summary>
        public readonly double[] CommodityYear = new double[Commodities.Count];
        /// <summary>The link's level against its two ends' yearly consumption (set each spring; 0 when an end is empty).</summary>
        public double Busy;
        /// <summary>Consecutive years the level has been above the road threshold (or, for a road, below the keep threshold).</summary>
        public int RoadCount, LostCount;
        /// <summary>Roads formed and lost on this link (since the start), for flip-flop checks.</summary>
        public int RoadsFormed, RoadsLost;
        /// <summary>The first caravan event that used this link, citable by the road it may become.</summary>
        public ulong CaravanEvent;
        /// <summary>Whether danger has fallen back below the re-arm level since the last banditry event.</summary>
        public bool BanditArmed = true;
    }

    /// <summary>
    /// Routes (M11, DESIGN 6.22): roads emerging from busy links, long-distance caravans, bandits, and the seasons.
    /// Called by Links.Trade (Access, Loss, SeasonFactor, Record) and once a year from Simulator (Step).
    ///   seasons: trade along links scales by SeasonTrade[season] (slow in winter) and slows in bad years (the two
    ///            ends' mean climate below 0), down to WeatherFloor
    ///   roads: a link whose smoothed yearly value stays above RoadShare of its ends' consumption for RoadYears becomes
    ///          a road (shorter effective distance); one that stays below RoadKeep of that for RouteLostYears is lost
    ///   bandits: each link's danger moves toward a target set by insecurity, grievance, poverty, traffic and war,
    ///            held down by soldiers and patrols (both ends in one polity at peace); bandits take BanditLoss x danger
    ///   caravans: merchant towns send caravans up to CaravanHops links away, to the reachable settlement (not a
    ///             neighbour) with the best price gap; bandits may take them, escorts protect them
    /// Access, Loss and SeasonFactor are called per link per season, so they only read cached values.
    /// </summary>
    public static class RouteSystem
    {
        public const ulong RouteStreamTag = 0x40AD, CaravanStreamTag = 0xCA7A;

        /// <summary>One TradeRoute per edge (World.Create).</summary>
        public static void Setup(World w)
        {
            w.Routes.Clear();
            for (int i = 0; i < w.Edges.Count; i++) w.Routes.Add(new TradeRoute());
        }

        static bool On(World w) { return w.Params.RoutesEnabled && w.Params.TradeEnabled; }

        /// <summary>A link's effective distance: a road shortens it by RoadBonus.</summary>
        public static double Distance(World w, int edge)
        {
            double d = w.Edges[edge].Distance;
            return On(w) && w.Routes[edge].Road ? d * (1 - w.Params.RoadBonus) : d;
        }

        /// <summary>Share of a flow along a link that gets through to the other end's market (roads raise it).</summary>
        public static double Access(World w, int edge)
        {
            return Map.Access(Distance(w, edge), w.Params);
        }

        /// <summary>Share of what is sent along a link this season that bandits take.</summary>
        public static double Loss(World w, int edge)
        {
            return On(w) ? w.Params.BanditLoss * w.Routes[edge].Danger : 0;
        }

        /// <summary>This season's trade multiplier between two settlements (winter, bad weather).</summary>
        public static double SeasonFactor(World w, Settlement a, Settlement b)
        {
            var p = w.Params;
            if (!On(w)) return 1;
            double f = p.SeasonTrade[World.SeasonOfYear(w.Season)];
            double c = 0.5 * (a.Climate + b.Climate);
            if (c < 0) f *= Math.Max(p.WeatherFloor, 1 + p.WeatherTrade * c);
            return f;
        }

        /// <summary>Value moved along a link (Links.Trade, Exchange and caravans call it), with its commodity (-1 = food
        /// or goods).</summary>
        public static void Record(World w, int edge, double value, int commodity = -1)
        {
            if (edge < 0 || value <= 0) return;
            var r = w.Routes[edge];
            r.ValueYear += value;
            if (commodity >= 0) r.CommodityYear[commodity] += value;
        }

        /// <summary>Roads standing now.</summary>
        public static int Roads(World w) { int n = 0; foreach (var r in w.Routes) if (r.Road) n++; return n; }

        /// <summary>Links with a living, populated settlement at both ends.</summary>
        public static int InhabitedLinks(World w)
        {
            int n = 0;
            foreach (var e in w.Edges) { var a = Links.At(w, e.A); var b = Links.At(w, e.B); if (Live(a) && Live(b)) n++; }
            return n;
        }

        static bool Live(Settlement s) { return s != null && s.Alive && s.Population > 0; }

        /// <summary>Each spring (after TradeSystem.Step reads last year's values): roads form and decay, bandits rise and
        /// fall, caravans travel. Resets ValueYear.</summary>
        public static void Step(World w)
        {
            var p = w.Params;
            if (!On(w))
            {
                foreach (var r in w.Routes) { r.Level += p.RouteSmoothing * (r.ValueYear - r.Level); r.ValueYear = 0; Array.Clear(r.CommodityYear, 0, r.CommodityYear.Length); }
                return;
            }
            int nSet = w.Settlements.Count;
            var need = new double[nSet];
            var grievance = new double[nSet];
            var soldiers = new double[nSet];
            for (int i = 0; i < nSet; i++)
            {
                var s = w.Settlements[i];
                if (!Live(s)) continue;
                need[i] = Simulator.AnnualConsumption(s, p);
                grievance[i] = Simulator.AdultGrievance(w, s);
                soldiers[i] = SoldierShare(s);
            }
            Roads(w, need);
            Bandits(w, need, grievance, soldiers);
            foreach (var r in w.Routes) { r.ValueYear = 0; Array.Clear(r.CommodityYear, 0, r.CommodityYear.Length); }
            Caravans(w, soldiers);
        }

        /// <summary>Soldiers' share of the settlement's effective labor at the last harvest.</summary>
        public static double SoldierShare(Settlement s)
        {
            double all = s.FarmLabor + s.CraftLabor + s.SoldierLabor;
            return all > 0 ? s.SoldierLabor / all : 0;
        }

        // ---------- roads ----------

        static void Roads(World w, double[] need)
        {
            var p = w.Params;
            for (int ei = 0; ei < w.Edges.Count; ei++)
            {
                var e = w.Edges[ei]; var r = w.Routes[ei];
                r.Level += p.RouteSmoothing * (r.ValueYear - r.Level);
                var a = Links.At(w, e.A); var b = Links.At(w, e.B);
                bool live = Live(a) && Live(b);
                r.Busy = live ? r.Level / Math.Max(1, need[a.Id - 1] + need[b.Id - 1]) : 0;
                if (!r.Road)
                {
                    r.RoadCount = live && r.Busy >= p.RoadShare ? r.RoadCount + 1 : 0;
                    if (r.RoadCount >= p.RoadYears) Found(w, ei, a, b);
                }
                else
                {
                    r.LostCount = r.Busy < p.RoadShare * p.RoadKeep ? r.LostCount + 1 : 0;
                    if (r.LostCount >= p.RouteLostYears) Lose(w, ei, a, b);
                }
            }
        }

        static void Found(World w, int ei, Settlement a, Settlement b)
        {
            var p = w.Params; var r = w.Routes[ei];
            r.Road = true; r.RoadSince = w.Season; r.RoadCount = 0; r.LostCount = 0; r.RoadsFormed++;
            double total = 0, best = 0; int k = -1;
            for (int i = 0; i < Commodities.Count; i++) { total += r.CommodityYear[i]; if (r.CommodityYear[i] > best) { best = r.CommodityYear[i]; k = i; } }
            r.Goods = k >= 0 && best >= p.RoadGoodsShare * Math.Max(r.ValueYear, 1e-12) ? k : -1;
            // The larger end names the road; the cause is a market town at either end, else the first caravan along it.
            var at = a.Population >= b.Population ? a : b; var other = at == a ? b : a;
            var ev = w.NewEvent(WorldEventType.Route, at, Math.Min(1, r.Busy / Math.Max(1e-9, p.RoadShare) / 4));
            ev.OtherParty = other.Id; ev.Commodity = r.Goods; ev.Polity = at.PolityId == other.PolityId ? at.PolityId : 0;
            if (at.Market && at.MarketEvent != 0) ev.Causes.Add(at.MarketEvent);
            else if (other.Market && other.MarketEvent != 0) ev.Causes.Add(other.MarketEvent);
            else if (r.CaravanEvent != 0) ev.Causes.Add(r.CaravanEvent);
            r.RoadEvent = ev.Id;
        }

        static void Lose(World w, int ei, Settlement a, Settlement b)
        {
            var r = w.Routes[ei];
            r.Road = false; r.LostCount = 0; r.RoadCount = 0; r.RoadsLost++;
            var at = a != null && a.Alive ? a : b != null && b.Alive ? b : a;
            var other = at == a ? b : a;
            var ev = w.NewEvent(WorldEventType.RouteLost, at, r.Danger);
            if (other != null) ev.OtherParty = other.Id;
            ev.Commodity = r.Goods;
            if (r.RoadEvent != 0) ev.Causes.Add(r.RoadEvent);
            // What emptied it: a war between or at the ends, the bandits on it, or the end's abandonment.
            var war = WarNear(w, a, b, out _);
            if (war != null) { ev.Causes.Add(war.LastEvent != 0 ? war.LastEvent : war.StartEvent); ev.War = war.Id; }
            else if (r.BanditEvent != 0 && r.Danger >= w.Params.BanditRearm) ev.Causes.Add(r.BanditEvent);
            r.RoadEvent = 0; r.Goods = -1;
        }

        // ---------- bandits ----------

        /// <summary>A war involving either end's polity, preferring one between the two ends (between = true).</summary>
        static War WarNear(World w, Settlement a, Settlement b, out bool between)
        {
            between = false;
            var wa = a != null ? WarSystem.Of(w, PolitySystem.Of(w, a)) : null;
            var wb = b != null ? WarSystem.Of(w, PolitySystem.Of(w, b)) : null;
            if (wa != null && b != null && b.PolityId != 0 && (wa.Attacker == b.PolityId || wa.Defender == b.PolityId) && b.PolityId != a.PolityId) { between = true; return wa; }
            return wa ?? wb;
        }

        static void Bandits(World w, double[] need, double[] grievance, double[] soldiers)
        {
            var p = w.Params;
            var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)(uint)w.Season, RouteStreamTag));
            for (int ei = 0; ei < w.Edges.Count; ei++)
            {
                var e = w.Edges[ei]; var r = w.Routes[ei];
                double u = rng.NextDouble(); // one draw per link a year, whatever happens
                var a = Links.At(w, e.A); var b = Links.At(w, e.B);
                if (!Live(a) || !Live(b)) { r.Danger *= 1 - p.BanditAdjust; continue; }
                double target = Target(w, a, b, r, grievance, soldiers, out var war);
                target *= 1 + p.BanditNoise * (2 * u - 1);
                r.Danger = Math.Max(0, Math.Min(1, r.Danger + p.BanditAdjust * (target - r.Danger)));
                if (r.Danger < p.BanditRearm) r.BanditArmed = true;
                if (r.BanditArmed && r.Danger >= p.BanditEventDanger)
                {
                    r.BanditArmed = false;
                    var at = a.Safety <= b.Safety ? a : b; var other = at == a ? b : a;
                    var ev = w.NewEvent(WorldEventType.Banditry, at, r.Danger);
                    ev.OtherParty = other.Id; ev.Detail = "bandits on the road";
                    if (war != null) { ev.War = war.Id; ev.Causes.Add(war.LastEvent != 0 ? war.LastEvent : war.StartEvent); }
                    else
                    {
                        var why = LatestUnrest(at) ?? LatestUnrest(other);
                        if (why != null) ev.Causes.Add(why.Id);
                    }
                    r.BanditEvent = ev.Id;
                }
            }
        }

        /// <summary>Where a link's danger is heading: insecurity, grievance, poverty, traffic and war at the ends, divided
        /// by soldiers and patrols.</summary>
        static double Target(World w, Settlement a, Settlement b, TradeRoute r, double[] grievance, double[] soldiers, out War war)
        {
            var p = w.Params;
            double unsafeEnds = 1 - Math.Min(a.Safety, b.Safety);
            double g = 0.5 * (grievance[a.Id - 1] + grievance[b.Id - 1]);
            double poor = Math.Max(0, Math.Min(1, (p.BanditProsperity - 0.5 * (a.Prosperity + b.Prosperity)) / 0.3));
            double traffic = Math.Min(1, r.Busy / Math.Max(1e-9, p.RoadShare));
            war = WarNear(w, a, b, out bool between);
            double t = p.BanditBase + p.BanditUnsafe * unsafeEnds + p.BanditGrievance * g + p.BanditPoverty * poor + p.BanditTraffic * traffic
                + (war == null ? 0 : between ? p.BanditWar : 0.5 * p.BanditWar);
            double guard = p.BanditSoldiers * 0.5 * (soldiers[a.Id - 1] + soldiers[b.Id - 1]);
            if (a.PolityId != 0 && a.PolityId == b.PolityId) guard += war == null ? p.BanditPatrol : 0.5 * p.BanditPatrol;
            return Math.Min(1, t / (1 + guard));
        }

        /// <summary>Where a link's danger is heading now (without the yearly noise), for analysis and tests; 0 when an
        /// end is empty.</summary>
        public static double DangerTarget(World w, int edge)
        {
            var e = w.Edges[edge];
            var a = Links.At(w, e.A); var b = Links.At(w, e.B);
            if (!Live(a) || !Live(b)) return 0;
            int n = w.Settlements.Count;
            var g = new double[n]; var sol = new double[n];
            foreach (var s in new[] { a, b }) { g[s.Id - 1] = Simulator.AdultGrievance(w, s); sol[s.Id - 1] = SoldierShare(s); }
            return Target(w, a, b, w.Routes[edge], g, sol, out _);
        }

        static WorldEvent LatestUnrest(Settlement s)
        {
            for (int i = s.Recent.Count - 1; i >= 0; i--)
            {
                var e = s.Recent[i];
                if (e.Type == WorldEventType.Raid || e.Type == WorldEventType.Riot || e.Type == WorldEventType.Famine) return e;
            }
            return null;
        }

        // ---------- caravans ----------

        static void Caravans(World w, double[] soldiers)
        {
            var p = w.Params;
            int nSites = w.Sites.Count;
            var depth = new int[nSites + 1];
            var viaEdge = new int[nSites + 1];
            var from = new int[nSites + 1];
            var stamp = new int[nSites + 1];
            var near = new int[nSites + 1]; // the origin's direct neighbours (open or not) are never reached by a longer path
            var queue = new List<int>();
            var path = new List<int>();
            int mark = 0;
            int nSet = w.Settlements.Count; // caravans don't found settlements, but keep the loop bound fixed
            for (int i = 0; i < nSet; i++)
            {
                var o = w.Settlements[i];
                // Fixed draws per settlement a year (own stream), whatever happens: send, risk, loss.
                var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)o.Id, (ulong)(uint)w.Season, CaravanStreamTag));
                double uSend = rng.NextDouble(), uRisk = rng.NextDouble();
                if (!Live(o) || o.Stock == null || o.Price == null) continue;
                bool merchants = o.MerchantShare >= p.CaravanMerchantShare;
                if (!o.Market && !merchants) continue;
                double chance = p.CaravanRate * Math.Min(p.CaravanMerchantCap, o.MerchantShare / Math.Max(1e-9, p.MerchantRef)) * (o.Market ? p.CaravanMarket : 1);
                if (uSend >= Math.Min(1, chance)) continue;

                // Breadth-first over open links through living settlements, up to CaravanHops away.
                mark++;
                queue.Clear(); queue.Add(o.SiteId); stamp[o.SiteId] = mark; depth[o.SiteId] = 0; viaEdge[o.SiteId] = -1; from[o.SiteId] = 0;
                foreach (var l0 in w.Sites[o.SiteId - 1].Links) near[l0.To] = mark;
                long popO = o.Population;
                Settlement best = null; double bestGain = 0; int bestK = -1;
                for (int qi = 0; qi < queue.Count; qi++)
                {
                    int site = queue[qi];
                    if (depth[site] >= p.CaravanHops) continue;
                    var here = Links.At(w, site);
                    foreach (var l in w.Sites[site - 1].Links)
                    {
                        if (stamp[l.To] == mark || (depth[site] >= 1 && near[l.To] == mark)) continue;
                        var next = Links.At(w, l.To);
                        if (!Live(next) || next.Stock == null || !TradeSystem.Open(w, here, next)) continue;
                        stamp[l.To] = mark; depth[l.To] = depth[site] + 1; viaEdge[l.To] = w.EdgeIndex(site, l.To); from[l.To] = site;
                        queue.Add(l.To);
                        if (depth[l.To] < 2) continue;
                        double gain = Gain(o, next, out int k);
                        if (gain > bestGain) { bestGain = gain; best = next; bestK = k; }
                    }
                }
                if (best == null) continue;

                path.Clear();
                for (int site = best.SiteId; viaEdge[site] >= 0; site = from[site]) path.Add(viaEdge[site]);
                double arrive = 1, keep = 1, danger = 0; ulong banditCause = 0;
                foreach (int ei in path)
                {
                    var r = w.Routes[ei];
                    arrive *= Math.Max(0, 1 - p.TradeLoss * Distance(w, ei));
                    keep *= 1 - Loss(w, ei);
                    if (r.Danger > danger) { danger = r.Danger; banditCause = r.BanditEvent; }
                }
                double escort = Math.Min(p.EscortMax, p.CaravanEscort * soldiers[i]);
                if (uRisk < p.CaravanRisk * danger * (1 - escort))
                {
                    // Taken on the road: part of the cargo is lost, nothing is traded.
                    for (int k = 0; k < Commodities.Count; k++) o.Stock[k] *= 1 - p.CaravanCargo;
                    o.Goods *= 1 - p.CaravanCargo * p.CaravanGoods;
                    var ev = w.NewEvent(WorldEventType.Banditry, o, danger);
                    ev.OtherParty = best.Id; ev.Commodity = bestK; ev.Detail = "a caravan was taken on the road";
                    if (banditCause != 0) ev.Causes.Add(banditCause);
                    foreach (int ei in path) if (w.Routes[ei].Danger >= danger) { w.Routes[ei].BanditEvent = ev.Id; break; }
                    continue;
                }
                double cap = p.CaravanCapacity * TradeSystem.Capacity(w, o, best) * SeasonFactor(w, o, best);
                double value = TradeSystem.Exchange(w, o, best, cap, arrive, 1 - keep, popO, best.Population);
                if (value <= 0) continue;
                long key = TradeSystem.Key(o.Id, best.Id);
                WorldEvent first = null;
                if (w.CaravanPairs.Add(key))
                {
                    first = w.NewEvent(WorldEventType.Caravan, o, Math.Min(1, path.Count / (double)p.CaravanHops));
                    first.OtherParty = best.Id; first.Commodity = bestK;
                    if (o.Market && o.MarketEvent != 0) first.Causes.Add(o.MarketEvent);
                }
                foreach (int ei in path)
                {
                    var r = w.Routes[ei];
                    Record(w, ei, value, bestK);
                    r.Caravans++;
                    if (first != null && r.CaravanEvent == 0) r.CaravanEvent = first.Id;
                }
                TradeSystem.Contact(w, best, o, p.CaravanContact);
                TradeSystem.Contact(w, o, best, p.CaravanContact);
            }
        }

        /// <summary>What a caravan stands to gain between two markets: price gaps times what the cheap side holds, both
        /// ways; k is the commodity with the largest gain.</summary>
        public static double Gain(Settlement o, Settlement d, out int k)
        {
            double sum = 0, best = 0; k = -1;
            for (int i = 0; i < Commodities.Count; i++)
            {
                double gap = d.Price[i] - o.Price[i];
                double g = gap > 0 ? gap * o.Stock[i] : -gap * d.Stock[i];
                sum += g;
                if (g > best) { best = g; k = i; }
            }
            return sum;
        }
    }
}
