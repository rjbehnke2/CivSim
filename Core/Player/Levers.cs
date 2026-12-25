using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using CivSim.Core.Definitions;
using CivSim.Core.Rng;
using CivSim.Core.Simulation;
using CivSim.Core.Stats;

namespace CivSim.Core.Player
{
    /// <summary>
    /// The environment levers (M13, DESIGN 6.24): climate and weather (drought, good years, harsh winter, flood), disease
    /// (start a plague, ease one) and resources and land (reveal or exhaust a deposit, enrich or exhaust soil, open or
    /// close a pass). Hooks into the loop: Settlement.PlayerClimate / PlayerClimateEvent (added to the climate each
    /// spring; a famine then cites the event), PlagueEase / PlagueEaseEvent, PlayerHazard / PlayerHazardEvent (an extra
    /// seasonal death rate whose deaths are counted to the event), Settlement.PendingOutbreaks (a plague citing the
    /// event), Site.Deposits, Settlement.SoilQuality, and links. Lever RNG: stream SeedMix.Of(w.Seed, iv.Id, season,
    /// LeverStreamTag), fixed draws.
    ///
    /// Several interventions on one settlement: the hooks are never owned by one intervention. Each time a hook is set
    /// (Begin, Step, End) it is recomputed from every intervention in force that touches the settlement, so they combine
    /// whatever order they came in and an ending one only takes away its own part:
    ///   climate: the shifts add (a drought and good years of equal strength cancel), within +/- LeverClimateCap; the
    ///            event famines cite is the intervention with the largest shift in the direction of the total (ties:
    ///            the earlier);
    ///   hazard:  the death rates add; the deaths are counted to the largest contributor;
    ///   ease:    1 - the product of (1 - each); the largest contributor is the event.
    /// Climate shifts apply to the harvests that fall within the span (an N-year drought hits N harvests, whenever in
    /// the year it starts): set each spring, or at once for this year's harvest when applied after spring and before
    /// it. A famine opening while the shift is negative cites the intervention, and so does one opening up to
    /// LeverFamineAfter seasons after a drought, harsh winter, flood or exhausted soil touched the place (FamineCause:
    /// hunger lags the harvest, often past the span).
    /// Passes: OpenPass adds a real map link (site links, World.Edges and a TradeRoute appended, the edge index
    /// rebuilt), so everything that walks links sees it; ClosePass leaves the map alone and TradeSystem.Open asks
    /// Closed, so no trade or caravan crosses it for its span (migrants and unrest still do; ideas and
    /// techniques that travel with trade slow as its trade falls to nothing).
    /// </summary>
    public static class Levers
    {
        public const ulong LeverStreamTag = 0x1E7E;

        // ---------- checks ----------

        /// <summary>Whether this environment lever can be aimed here (e.g. a deposit to exhaust, a link to close), and if not why.</summary>
        public static bool Valid(World w, InterventionPlan plan, out string why)
        {
            why = null;
            var p = w.Params;
            var d = PlayerSystem.Def(plan.Kind);
            if (d.Category == LeverCategory.People) { why = "not a lever of land, weather or sickness"; return false; }
            var s = Live(w, plan.Settlement);
            if (s == null) { why = "no such settlement"; return false; }
            if (d.Target == LeverTarget.Settlement && s.Population <= 0) { why = "no one lives there"; return false; }
            if (d.MaxYears > 0 && d.Target == LeverTarget.Settlement)
                foreach (var iv in w.Player.Interventions)
                    if (!iv.Ended && iv.Plan.Kind == plan.Kind && iv.Plan.Settlement == plan.Settlement && w.Season <= iv.EndSeason)
                    { why = Nm(w, s) + " is already under " + d.Name; return false; }
            switch (plan.Kind)
            {
                case LeverKind.RevealDeposit:
                case LeverKind.ExhaustDeposit:
                {
                    var dep = w.Sites[s.SiteId - 1].Deposits;
                    if (dep == null) { why = "the land there holds nothing to work"; return false; }
                    bool reveal = plan.Kind == LeverKind.RevealDeposit;
                    if (plan.Commodity >= Commodities.Count || plan.Commodity < -1) { why = "no such resource"; return false; }
                    if (plan.Commodity >= 0)
                    {
                        if (reveal && dep[plan.Commodity]) { why = Nm(w, s) + " already has " + Commodities.Name(plan.Commodity); return false; }
                        if (!reveal && !dep[plan.Commodity]) { why = "there is no " + Commodities.Name(plan.Commodity) + " at " + Nm(w, s) + " to exhaust"; return false; }
                    }
                    else if (ChooseCommodity(w, s, reveal) < 0) { why = reveal ? "every vein at " + Nm(w, s) + " is already known" : Nm(w, s) + " has no deposits to exhaust"; return false; }
                    return true;
                }
                case LeverKind.EnrichSoil:
                case LeverKind.ExhaustSoil:
                {
                    bool enrich = plan.Kind == LeverKind.EnrichSoil, any = false;
                    foreach (int id in PlayerSystem.Reach(w, plan))
                    {
                        var o = w.Settlements[id - 1];
                        if (enrich ? o.SoilQuality < 1 - 1e-9 : o.SoilQuality > p.SoilFloor + 1e-9) { any = true; break; }
                    }
                    if (!any) { why = enrich ? "the fields are already as rich as they can be" : "the fields are already worn out"; return false; }
                    return true;
                }
                case LeverKind.OpenPass:
                case LeverKind.ClosePass:
                {
                    var o = Live(w, plan.Other);
                    if (o == null) { why = "no such settlement at the other end"; return false; }
                    if (o.Id == s.Id) { why = "a way needs two places"; return false; }
                    bool linked = w.EdgeIndex(s.SiteId, o.SiteId) >= 0;
                    if (plan.Kind == LeverKind.ClosePass)
                    {
                        if (!linked) { why = "no way joins " + Nm(w, s) + " and " + Nm(w, o); return false; }
                        if (Closed(w, s, o)) { why = "the way between " + Nm(w, s) + " and " + Nm(w, o) + " is already closed"; return false; }
                        return true;
                    }
                    if (linked) { why = Nm(w, s) + " and " + Nm(w, o) + " are already joined"; return false; }
                    double dist = Map.Dist(w.Sites[s.SiteId - 1], w.Sites[o.SiteId - 1]);
                    if (dist > p.LeverPassDistance && Hops(w, s.SiteId, o.SiteId, p.LeverPassHops) < 0)
                    { why = "too far apart: a pass can join places within " + p.LeverPassHops + " links or " + p.LeverPassDistance.ToString("0.#") + " apart"; return false; }
                    return true;
                }
            }
            return true;
        }

        // ---------- the intervention's life ----------

        /// <summary>Starts an intervention (its event written): instant effects, and hooks for lasting ones.</summary>
        public static void Begin(World w, Intervention iv, WorldEvent ev)
        {
            var p = w.Params; var plan = iv.Plan;
            var s = w.Settlements[plan.Settlement - 1];
            double str = Clamp01(plan.Strength);
            int soy = World.SeasonOfYear(w.Season);
            bool harvestAhead = soy >= 1 && soy <= p.HarvestSeason; // this year's climate is set and its harvest still to come
            switch (plan.Kind)
            {
                case LeverKind.Drought:
                case LeverKind.Bounty:
                case LeverKind.HarshWinter:
                    foreach (int id in iv.Settlements)
                    {
                        var o = w.Settlements[id - 1];
                        double before = o.PlayerClimate;
                        RefreshClimate(w, o, null);
                        if (harvestAhead) o.Climate += o.PlayerClimate - before;
                    }
                    break;

                case LeverKind.Flood:
                {
                    var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)iv.Id, (ulong)(uint)w.Season, LeverStreamTag));
                    long drowned = 0; double lost = 0, stores = 0;
                    foreach (int id in iv.Settlements)
                    {
                        var o = w.Settlements[id - 1];
                        double wt = Weight(p, Ring(w, iv, id));
                        stores += o.FoodStores;
                        double spoil = Clamp01(p.LeverFloodSpoil * str * wt);
                        lost += o.FoodStores * spoil;
                        o.FoodStores *= 1 - spoil;
                        o.Goods *= 1 - Clamp01(p.LeverFloodGoods * str * wt);
                        double q = p.LeverFloodDeath * str * wt;
                        for (int b = 0; b < o.BandCount; b++)
                            foreach (var c in o.Bands[b])
                            {
                                long k = Simulator.StochasticRound(c.Count * q, rng); // one draw per cohort, then the take's own
                                if (k <= 0) continue;
                                k = Math.Min(k, c.Count);
                                c.TakeInto(k, rng, null);
                                drowned += k;
                            }
                        AddSoil(w, o, p.LeverFloodSilt * str * wt);
                        if (harvestAhead) o.Climate -= p.LeverFloodClimate * str * wt;
                    }
                    ev.Deaths += drowned;
                    ev.Detail = drowned + " drowned, " + Pct(stores > 0 ? lost / stores : 0) + " of the stores spoiled";
                    break;
                }

                case LeverKind.Plague:
                {
                    double sev0 = PlagueSeverity(p, str);
                    foreach (int id in iv.Settlements)
                    {
                        int ring = Ring(w, iv, id);
                        w.Settlements[id - 1].PendingOutbreaks.Add(new PendingOutbreak { Season = w.Season + ring, Severity = Math.Min(1, sev0 * Weight(p, ring)), Cause = iv.Event });
                    }
                    ev.Detail = "a sickness of severity " + sev0.ToString("F2");
                    break;
                }

                case LeverKind.EasePlague:
                    foreach (int id in iv.Settlements) RefreshEase(w, w.Settlements[id - 1], null);
                    break;

                case LeverKind.RevealDeposit:
                case LeverKind.ExhaustDeposit:
                {
                    bool reveal = plan.Kind == LeverKind.RevealDeposit;
                    int k = plan.Commodity >= 0 ? plan.Commodity : ChooseCommodity(w, s, reveal);
                    if (k < 0) break;
                    w.Sites[s.SiteId - 1].Deposits[k] = reveal; // TradeSystem reads Site.Deposits directly (production, monopolies, lures): nothing cached
                    plan.Commodity = k; ev.Commodity = k;
                    ev.Detail = reveal ? "revealed " + Commodities.Name(k) : "exhausted the " + Commodities.Name(k);
                    break;
                }

                case LeverKind.EnrichSoil:
                case LeverKind.ExhaustSoil:
                {
                    double sign = plan.Kind == LeverKind.EnrichSoil ? 1 : -1, q0 = s.SoilQuality;
                    foreach (int id in iv.Settlements)
                        AddSoil(w, w.Settlements[id - 1], sign * (p.LeverSoilBase + p.LeverSoilPerStrength * str) * Weight(p, Ring(w, iv, id)));
                    ev.Detail = "soil " + q0.ToString("F2") + " to " + s.SoilQuality.ToString("F2");
                    break;
                }

                case LeverKind.OpenPass:
                {
                    var o = w.Settlements[plan.Other - 1];
                    double dist = AddLink(w, s.SiteId, o.SiteId);
                    ev.Detail = "a way opened, " + dist.ToString("F1") + " long";
                    break;
                }

                case LeverKind.ClosePass:
                    ev.Detail = "the way is cut";
                    break;
            }
        }

        /// <summary>Each season while in force (from its first season): set the hooks for the season.</summary>
        public static void Step(World w, Intervention iv)
        {
            bool spring = World.SeasonOfYear(w.Season) == 0;
            switch (iv.Plan.Kind)
            {
                case LeverKind.Drought:
                case LeverKind.Bounty:
                    if (spring) foreach (int id in iv.Settlements) RefreshClimate(w, w.Settlements[id - 1], null);
                    break;
                case LeverKind.HarshWinter:
                    foreach (int id in iv.Settlements)
                    {
                        var o = w.Settlements[id - 1];
                        if (spring) RefreshClimate(w, o, null);
                        RefreshHazard(w, o, null);
                    }
                    break;
                case LeverKind.EasePlague:
                    foreach (int id in iv.Settlements) RefreshEase(w, w.Settlements[id - 1], null);
                    break;
            }
        }

        /// <summary>When its span is over (or at once for instant levers): clear its hooks (its own part only; others
        /// in force keep theirs).</summary>
        public static void End(World w, Intervention iv)
        {
            switch (iv.Plan.Kind)
            {
                case LeverKind.Drought:
                case LeverKind.Bounty:
                    foreach (int id in iv.Settlements) RefreshClimate(w, w.Settlements[id - 1], iv);
                    break;
                case LeverKind.HarshWinter:
                    foreach (int id in iv.Settlements) { var o = w.Settlements[id - 1]; RefreshClimate(w, o, iv); RefreshHazard(w, o, iv); }
                    break;
                case LeverKind.EasePlague:
                    foreach (int id in iv.Settlements) RefreshEase(w, w.Settlements[id - 1], iv);
                    break;
            }
        }

        /// <summary>The intervention a famine opening now at a settlement cites (Simulator, when a famine opens), or 0:
        /// the dry shift on this year's climate (PlayerClimateEvent while PlayerClimate is below 0), else the latest
        /// drought, harsh winter, flood or exhausted soil that touched it and was in force within the last
        /// LeverFamineAfter seasons (hunger follows a bad harvest by a year or more, often after the span).</summary>
        public static ulong FamineCause(World w, Settlement s)
        {
            if (s.PlayerClimate < 0 && s.PlayerClimateEvent != 0) return s.PlayerClimateEvent;
            var list = w.Player.Interventions;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var iv = list[i]; var k = iv.Plan.Kind;
                if (k != LeverKind.Drought && k != LeverKind.HarshWinter && k != LeverKind.Flood && k != LeverKind.ExhaustSoil) continue;
                if (iv.Season > w.Season || w.Season - iv.EndSeason > w.Params.LeverFamineAfter || iv.Settlements.BinarySearch(s.Id) < 0) continue;
                return iv.Event;
            }
            return 0;
        }

        // ---------- passes ----------

        private sealed class ClosedCache { public int Count = -1, Season; public readonly Dictionary<long, ulong> Pairs = new Dictionary<long, ulong>(); }
        private static readonly ConditionalWeakTable<PlayerState, ClosedCache> _closed = new ConditionalWeakTable<PlayerState, ClosedCache>();

        /// <summary>Whether the player has closed the way between two settlements for now (TradeSystem.Open consults it:
        /// no trade along the link, no caravans through it). Fast: nothing to do without interventions; otherwise a set
        /// of closed pairs rebuilt when the season or the number of interventions changes (it depends on nothing else).</summary>
        public static bool Closed(World w, Settlement a, Settlement b) { return ClosedBy(w, a, b) != 0; }

        /// <summary>The ClosePass intervention event closing the way between two settlements now, or 0.</summary>
        public static ulong ClosedBy(World w, Settlement a, Settlement b)
        {
            var list = w.Player.Interventions;
            if (list.Count == 0 || a == null || b == null) return 0;
            var c = _closed.GetValue(w.Player, _ => new ClosedCache());
            if (c.Count != list.Count || c.Season != w.Season)
            {
                c.Pairs.Clear(); c.Count = list.Count; c.Season = w.Season;
                foreach (var iv in list)
                    if (iv.Plan.Kind == LeverKind.ClosePass && !iv.Ended && iv.Season <= w.Season && w.Season <= iv.EndSeason)
                    {
                        long key = TradeSystem.Key(iv.Plan.Settlement, iv.Plan.Other);
                        if (!c.Pairs.ContainsKey(key)) c.Pairs[key] = iv.Event;
                    }
            }
            return c.Pairs.Count > 0 && c.Pairs.TryGetValue(TradeSystem.Key(a.Id, b.Id), out var ev) ? ev : 0;
        }

        /// <summary>A new link between two sites (OpenPass): added to both sites' links (kept sorted), appended to
        /// World.Edges with its TradeRoute appended to World.Routes (so every existing edge keeps its index), and the
        /// edge index rebuilt. Returns its length.</summary>
        private static double AddLink(World w, int siteA, int siteB)
        {
            var sa = w.Sites[siteA - 1]; var sb = w.Sites[siteB - 1];
            double d = Map.Dist(sa, sb);
            Insert(sa.Links, new SiteLink { To = siteB, Distance = d });
            Insert(sb.Links, new SiteLink { To = siteA, Distance = d });
            w.Edges.Add(new Edge { A = Math.Min(siteA, siteB), B = Math.Max(siteA, siteB), Distance = d });
            if (w.Routes.Count == w.Edges.Count - 1) w.Routes.Add(new TradeRoute());
            w.EdgesChanged();
            return d;
        }

        private static void Insert(List<SiteLink> links, SiteLink l)
        {
            int i = 0;
            while (i < links.Count && links[i].To < l.To) i++;
            links.Insert(i, l);
        }

        /// <summary>Links between two sites along the map (BFS), or -1 if more than maxHops.</summary>
        private static int Hops(World w, int from, int to, int maxHops)
        {
            var depth = new Dictionary<int, int> { [from] = 0 };
            var q = new Queue<int>(); q.Enqueue(from);
            while (q.Count > 0)
            {
                int x = q.Dequeue();
                if (x == to) return depth[x];
                if (depth[x] >= maxHops) continue;
                foreach (var l in w.Sites[x - 1].Links) if (!depth.ContainsKey(l.To)) { depth[l.To] = depth[x] + 1; q.Enqueue(l.To); }
            }
            return -1;
        }

        // ---------- hooks ----------

        /// <summary>The climate shift an intervention gives a settlement's harvest of a year: only harvests within its
        /// span, faded by ring.</summary>
        private static double ClimateShift(World w, Intervention iv, int settlement, int year)
        {
            var k = iv.Plan.Kind;
            if (k != LeverKind.Drought && k != LeverKind.Bounty && k != LeverKind.HarshWinter) return 0;
            var p = w.Params;
            int harvest = 4 * year + p.HarvestSeason;
            if (harvest < iv.Season || harvest > iv.EndSeason || iv.Settlements.BinarySearch(settlement) < 0) return 0;
            double str = Clamp01(iv.Plan.Strength);
            double z = k == LeverKind.HarshWinter ? -p.LeverWinterClimate * str : (k == LeverKind.Drought ? -1 : 1) * (p.LeverClimateBase + p.LeverClimatePerStrength * str);
            return z * Weight(p, Ring(w, iv, settlement));
        }

        /// <summary>Sets PlayerClimate and PlayerClimateEvent for this year from every intervention in force (except one
        /// that is ending).</summary>
        private static void RefreshClimate(World w, Settlement s, Intervention ending)
        {
            var p = w.Params;
            int year = World.YearOf(w.Season);
            double total = 0, lo = 0, hi = 0; ulong loEv = 0, hiEv = 0;
            foreach (var iv in w.Player.Interventions)
            {
                if (iv.Ended || iv == ending) continue;
                double z = ClimateShift(w, iv, s.Id, year);
                if (z == 0) continue;
                total += z;
                if (z < lo) { lo = z; loEv = iv.Event; }
                if (z > hi) { hi = z; hiEv = iv.Event; }
            }
            total = Math.Max(-p.LeverClimateCap, Math.Min(p.LeverClimateCap, total));
            if (Math.Abs(total) < 1e-12) total = 0;
            s.PlayerClimate = total;
            s.PlayerClimateEvent = total < 0 ? loEv : total > 0 ? hiEv : 0;
        }

        /// <summary>Sets PlayerHazard and PlayerHazardEvent for this season: harsh winters in force, in winter.</summary>
        private static void RefreshHazard(World w, Settlement s, Intervention ending)
        {
            var p = w.Params;
            double total = 0, best = 0; ulong bestEv = 0;
            if (World.SeasonOfYear(w.Season) == 3)
                foreach (var iv in w.Player.Interventions)
                {
                    if (iv.Ended || iv == ending || iv.Plan.Kind != LeverKind.HarshWinter || w.Season < iv.Season || w.Season > iv.EndSeason) continue;
                    if (iv.Settlements.BinarySearch(s.Id) < 0) continue;
                    double q = WinterRate(p, iv.Plan.Strength) * Weight(p, Ring(w, iv, s.Id));
                    total += q;
                    if (q > best) { best = q; bestEv = iv.Event; }
                }
            s.PlayerHazard = total;
            s.PlayerHazardEvent = total > 0 ? bestEv : 0;
        }

        /// <summary>Sets PlagueEase and PlagueEaseEvent for this season from every ease in force.</summary>
        private static void RefreshEase(World w, Settlement s, Intervention ending)
        {
            var p = w.Params;
            double keep = 1, best = 0; ulong bestEv = 0;
            foreach (var iv in w.Player.Interventions)
            {
                if (iv.Ended || iv == ending || iv.Plan.Kind != LeverKind.EasePlague || w.Season < iv.Season || w.Season > iv.EndSeason) continue;
                if (iv.Settlements.BinarySearch(s.Id) < 0) continue;
                double e = EaseShare(p, iv.Plan.Strength) * Weight(p, Ring(w, iv, s.Id));
                keep *= 1 - e;
                if (e > best) { best = e; bestEv = iv.Event; }
            }
            s.PlagueEase = 1 - keep;
            s.PlagueEaseEvent = s.PlagueEase > 0 ? bestEv : 0;
        }

        private static void AddSoil(World w, Settlement s, double delta)
        {
            var p = w.Params;
            if (s.LandBase <= 0) s.LandBase = s.Land / Math.Max(1e-9, s.SoilQuality); // as TechSystem's soil model would set it
            s.SoilQuality = Math.Max(p.SoilFloor, Math.Min(1, s.SoilQuality + delta));
            s.Land = s.LandBase * s.SoilQuality;
        }

        /// <summary>A settlement's ring in an intervention's reach: links from the target through touched settlements
        /// (BFS over the map now), 0 for the target; the radius when no longer connected.</summary>
        private static int Ring(World w, Intervention iv, int settlement)
        {
            return Ring(w, iv.Plan.Settlement, iv.Plan.Radius, iv.Settlements, settlement);
        }

        private static int Ring(World w, int target, int radius, List<int> touched, int settlement)
        {
            if (settlement == target || radius <= 0) return 0;
            var seen = new HashSet<int> { target };
            var frontier = new List<int> { target };
            for (int r = 1; r <= radius && frontier.Count > 0; r++)
            {
                var next = new List<int>();
                foreach (int id in frontier)
                    foreach (var l in w.Sites[w.Settlements[id - 1].SiteId - 1].Links)
                    {
                        int o = w.Sites[l.To - 1].SettlementId;
                        if (o <= 0 || touched.BinarySearch(o) < 0 || !seen.Add(o)) continue;
                        if (o == settlement) return r;
                        next.Add(o);
                    }
                frontier = next;
            }
            return radius;
        }

        private static double Weight(SimParams p, int ring) { return Math.Pow(p.LeverRingFalloff, ring); }
        private static double WinterRate(SimParams p, double str) { return p.LeverWinterDeathBase + p.LeverWinterDeathPerStrength * Clamp01(str); }
        private static double EaseShare(SimParams p, double str) { return p.LeverEaseMin + (p.LeverEaseMax - p.LeverEaseMin) * Clamp01(str); }
        private static double PlagueSeverity(SimParams p, double str) { return p.LeverPlagueSeverityMin + (p.LeverPlagueSeverityMax - p.LeverPlagueSeverityMin) * Clamp01(str); }

        /// <summary>The commodity a deposit lever picks when none is named: the dearest here (local price, else its
        /// value) among those missing (reveal) or present (exhaust); -1 if none.</summary>
        private static int ChooseCommodity(World w, Settlement s, bool reveal)
        {
            var dep = w.Sites[s.SiteId - 1].Deposits;
            if (dep == null) return -1;
            int best = -1; double bestV = -1;
            for (int k = 0; k < Commodities.Count; k++)
            {
                if (dep[k] == reveal) continue;
                double v = s.Price != null && s.Price[k] > 0 ? s.Price[k] : Commodities.All[k].Value;
                if (v > bestV) { bestV = v; best = k; }
            }
            return best;
        }

        // ---------- forecast ----------

        /// <summary>
        /// A rough preview (no state change, no RNG). Climate levers, floods and soil: each touched settlement's food,
        /// hunger and grievance are run forward over ForecastSeasons (the span and LeverForecastAfter years; instant
        /// levers LeverForecastAfter + 1 years; the soil levers LeverForecastSoilYears) along LeverForecastScenarios
        /// fixed climate paths (AR(1) from its present climate; quantiles on a lattice), with and without the lever:
        /// famine risk is the change in the chance the target is in famine at some season, deaths the change in hunger
        /// (and cold, flood) deaths summed over the reach, grievance the change in the target's mean adult grievance,
        /// unrest the change in the chance of a riot. Each run (Outlook) has the settlement's neighbours run beside it
        /// (they eat, harvest under the lever where it reaches them, and trade food either way as Links.Trade does,
        /// paid in goods), the temple's and the realm's relief, and the soil wearing or recovering. It leaves out raids,
        /// migrants, the neighbours' other trade, other interventions to come, and (SimParams.ForecastPeople) the
        /// people's own births and deaths. Plague: deaths = mortality x severity x vulnerability x people; ease: the
        /// deaths it would spare from outbreaks known to be coming and from the usual rate. Deposits and passes: notes.
        /// Measured against twins in SimParams.Forecast.
        /// </summary>
        public static Forecast Forecast(World w, InterventionPlan plan)
        {
            var f = new Forecast();
            var p = w.Params;
            if (!Valid(w, plan, out string why)) { f.Notes.Add("not possible: " + why); return f; }
            var d = PlayerSystem.Def(plan.Kind);
            var s = w.Settlements[plan.Settlement - 1];
            double str = Clamp01(plan.Strength);
            var reach = PlayerSystem.Reach(w, plan);
            int years = d.MaxYears == 0 ? 0 : Math.Max(1, plan.Years);
            int end = d.MaxYears == 0 ? w.Season : w.Season + 4 * years - 1;
            int horizon = ForecastSeasons(p, plan);
            var pseudo = new Intervention { Id = 0, Plan = plan, Season = w.Season, EndSeason = end };
            pseudo.Settlements.AddRange(reach);
            int soy = World.SeasonOfYear(w.Season);
            bool harvestAhead = soy >= 1 && soy <= p.HarvestSeason;

            switch (plan.Kind)
            {
                case LeverKind.Drought:
                case LeverKind.Bounty:
                case LeverKind.HarshWinter:
                case LeverKind.Flood:
                case LeverKind.EnrichSoil:
                case LeverKind.ExhaustSoil:
                {
                    foreach (int id in reach)
                    {
                        var o = w.Settlements[id - 1];
                        if (o.Population <= 0) continue;
                        double wt = Weight(p, Ring(w, plan.Settlement, plan.Radius, reach, id));
                        var lever = new Scenario { Seasons = horizon };
                        switch (plan.Kind)
                        {
                            case LeverKind.Drought:
                            case LeverKind.Bounty:
                            case LeverKind.HarshWinter:
                                lever.Shift = y => ClimateShift(w, pseudo, id, y);
                                int yFirst = World.YearOf(w.Season) + (soy > p.HarvestSeason ? 1 : 0);
                                if (p.ForecastNeighbours != 0) lever.NeighbourShift = (n, y, now) => ClimateShift(w, pseudo, n, y);
                                else lever.Neighbour = n => Math.Exp(n.ClimateVolatility * ClimateShift(w, pseudo, n.Id, yFirst));
                                if (plan.Kind == LeverKind.HarshWinter)
                                    lever.Hazard = t => World.SeasonOfYear(t) == 3 && t <= end ? WinterRate(p, str) * wt : 0;
                                break;
                            case LeverKind.Flood:
                                lever.Stores = 1 - Clamp01(p.LeverFloodSpoil * str * wt);
                                lever.Neighbour = n => reach.BinarySearch(n.Id) < 0 ? 1 : 1 - Clamp01(p.LeverFloodSpoil * str * Weight(p, Ring(w, plan.Settlement, plan.Radius, reach, n.Id)));
                                lever.Instant = o.Population * p.LeverFloodDeath * str * wt;
                                lever.Soil = p.LeverFloodSilt * str * wt;
                                int y0 = World.YearOf(w.Season);
                                if (harvestAhead) lever.Shift = y => y == y0 ? -p.LeverFloodClimate * str * wt : 0;
                                lever.NeighbourHarvest = n => reach.BinarySearch(n.Id) < 0 ? 1 : HarvestWithSoil(w, n, p.LeverFloodSilt * str * Weight(p, Ring(w, plan.Settlement, plan.Radius, reach, n.Id)));
                                if (harvestAhead) lever.NeighbourShift = (n, y, now) => y == y0 && reach.BinarySearch(n) >= 0 ? -p.LeverFloodClimate * str * Weight(p, Ring(w, plan.Settlement, plan.Radius, reach, n)) : 0;
                                break;
                            default:
                            {
                                double sign = plan.Kind == LeverKind.EnrichSoil ? 1 : -1, delta = sign * (p.LeverSoilBase + p.LeverSoilPerStrength * str);
                                lever.Soil = delta * wt;
                                lever.NeighbourHarvest = n => reach.BinarySearch(n.Id) < 0 ? 1 : HarvestWithSoil(w, n, delta * Weight(p, Ring(w, plan.Settlement, plan.Radius, reach, n.Id)));
                                break;
                            }
                        }
                        // The realm's granary is shared by its members the lever touches (they go hungry together).
                        double share = 1;
                        if (o.PolityId > 0)
                        {
                            double mine = Simulator.AnnualConsumption(o, p), all = 0;
                            foreach (int m in reach) { var x = w.Settlements[m - 1]; if (x.PolityId == o.PolityId) all += Simulator.AnnualConsumption(x, p); }
                            share = all > 0 ? mine / all : 1;
                        }
                        lever.Granary = share;
                        var with = Outlook(w, o, lever);
                        var without = Outlook(w, o, new Scenario { Seasons = horizon, Granary = share });
                        f.Deaths += with.Deaths - without.Deaths;
                        if (id == plan.Settlement)
                        {
                            f.FamineRisk = with.Famine - without.Famine;
                            f.Grievance = with.Grievance - without.Grievance;
                            f.UnrestRisk = with.Riot - without.Riot;
                            f.Notes.Add("famine at " + Nm(w, s) + " within " + horizon / 4 + " years: " + Pct(without.Famine) + " as things stand, " + Pct(with.Famine) + " with this");
                            if (lever.Soil != 0) f.Notes.Add("harvests x" + HarvestWithSoil(w, o, lever.Soil).ToString("F2") + " from the soil" + (plan.Kind == LeverKind.Flood ? "" : ", for years to come"));
                            double z0 = ClimateShift(w, pseudo, id, World.YearOf(w.Season)), z1 = ClimateShift(w, pseudo, id, World.YearOf(w.Season) + 1), z = z0 != 0 ? z0 : z1;
                            if (z != 0) f.Notes.Add("harvests x" + Math.Exp(o.ClimateVolatility * z).ToString("F2") + " in each year of it");
                            double c = Simulator.AnnualConsumption(o, p);
                            f.Notes.Add("stores hold " + (c > 0 ? o.FoodStores * lever.Stores / c : 0).ToString("F1") + " years of food");
                        }
                    }
                    if (plan.Kind == LeverKind.Flood) f.Notes.Add("silt will enrich the fields");
                    if (plan.Kind == LeverKind.HarshWinter) f.Notes.Add("the cold kills about " + Pct(WinterRate(p, str)) + " each winter");
                    if (reach.Count > 1) f.Notes.Add("reaches " + reach.Count + " settlements, weaker further out");
                    break;
                }

                case LeverKind.Plague:
                {
                    double sev0 = PlagueSeverity(p, str);
                    foreach (int id in reach)
                    {
                        var o = w.Settlements[id - 1];
                        double sev = Math.Min(1, sev0 * Weight(p, Ring(w, plan.Settlement, plan.Radius, reach, id)));
                        f.Deaths += PlagueDeaths(w, o, sev) * (1 - o.PlagueEase);
                    }
                    f.Notes.Add("a sickness of severity " + sev0.ToString("F2") + " at " + Nm(w, s) + (reach.Count > 1 ? ", spreading to " + (reach.Count - 1) + " more a season later, weaker" : ""));
                    if (s.TechPlague < 1) f.Notes.Add("their sanitation will blunt it");
                    break;
                }

                case LeverKind.EasePlague:
                {
                    double mPareto = p.PlagueSeverityMin, a = p.PlagueTailIndex;
                    double meanSev = mPareto + (Math.Pow(mPareto, a) - mPareto) / (1 - a); // E[min(1, Pareto)]
                    int seasons = end - w.Season + 1;
                    double known = 0;
                    foreach (int id in reach)
                    {
                        var o = w.Settlements[id - 1];
                        double e = EaseShare(p, str) * Weight(p, Ring(w, plan.Settlement, plan.Radius, reach, id));
                        double comingDeaths = 0;
                        foreach (var po in o.PendingOutbreaks) if (po.Season <= end) { comingDeaths += PlagueDeaths(w, o, po.Severity); known++; }
                        double usual = seasons * p.PlagueRate * PlagueDeaths(w, o, meanSev);
                        f.Deaths -= e * (comingDeaths + usual);
                    }
                    f.Notes.Add(known > 0 ? known + " outbreaks are on their way within its span" : "no outbreak is known to be coming: it guards against chance");
                    break;
                }

                case LeverKind.RevealDeposit:
                case LeverKind.ExhaustDeposit:
                {
                    bool reveal = plan.Kind == LeverKind.RevealDeposit;
                    int k = plan.Commodity >= 0 ? plan.Commodity : ChooseCommodity(w, s, reveal);
                    string name = Commodities.Name(k);
                    long pop = s.Population;
                    double perYear = p.DepositOutput * Commodities.All[k].Need * pop * Math.Min(p.DepositArtisanCap, ArtisanShare(w, s) / p.DepositArtisans) * s.TechCraft;
                    double price = s.Price != null ? s.Price[k] : Commodities.All[k].Value;
                    if (reveal)
                    {
                        f.Notes.Add(name + " at " + Nm(w, s) + ": its artisans could work about " + perYear.ToString("F0") + " a year, " + (pop > 0 ? perYear / Math.Max(1e-9, Commodities.All[k].Need * pop) : 0).ToString("F1") + " times its own need");
                        f.Notes.Add(name + " sells there for " + price.ToString("F1") + " (worth " + Commodities.All[k].Value.ToString("F0") + " where supply meets need)");
                        if (s.Wanted != null && s.Wanted[k] < 0.5) f.Notes.Add("few there want " + name + " yet: it will be traded away");
                    }
                    else
                    {
                        int buyers = 0; bool bronze = false;
                        foreach (var o in w.Settlements)
                        {
                            if (!o.Alive || o.LastSupplier == null || o.Id == s.Id || o.LastSupplier[k] != s.Id) continue;
                            buyers++;
                            if ((k == (int)Commodity.Tin || k == (int)Commodity.Copper) && TechSystem.Knows(o, Techs.Bronze)) bronze = true;
                        }
                        f.Notes.Add(Nm(w, s) + " loses its " + name + " (about " + perYear.ToString("F0") + " a year); " + buyers + " other towns bought most of theirs from it");
                        if (bronze || ((k == (int)Commodity.Tin || k == (int)Commodity.Copper) && TechSystem.Knows(s, Techs.Bronze))) f.Notes.Add("bronze working may falter without " + name);
                        if (k == (int)Commodity.Iron && TechSystem.Knows(s, Techs.Iron)) f.Notes.Add("iron working may falter");
                        if (k == (int)Commodity.Salt) f.Notes.Add("without salt more food spoils");
                        f.Notes.Add("shortages may follow where it was bought");
                    }
                    break;
                }

                case LeverKind.OpenPass:
                {
                    var o = w.Settlements[plan.Other - 1];
                    double dist = Map.Dist(w.Sites[s.SiteId - 1], w.Sites[o.SiteId - 1]);
                    f.Notes.Add("a way " + dist.ToString("F1") + " long between " + Nm(w, s) + " and " + Nm(w, o) + ": trade along it at " + Pct(Map.Access(dist, p)) + " of a short link's");
                    f.Notes.Add("food, goods, ideas, techniques and people will travel it");
                    break;
                }

                case LeverKind.ClosePass:
                {
                    var o = w.Settlements[plan.Other - 1];
                    int ei = w.EdgeIndex(s.SiteId, o.SiteId);
                    var r = w.Routes[ei];
                    double need = Simulator.AnnualConsumption(s, p) + Simulator.AnnualConsumption(o, p);
                    double all = TradeSystem.LinkValue(w, s, out _);
                    f.Notes.Add("this way carries about " + Pct(need > 0 ? r.Level / need : 0) + " of the two towns' food in trade a year" + (r.Road ? " (a road)" : ""));
                    if (all > 0) f.Notes.Add(Pct(r.ValueYear / all) + " of " + Nm(w, s) + "'s trade this year went along it");
                    f.Notes.Add("no trade or caravans along it for " + years + " years; shortages may follow");
                    break;
                }
            }
            return f;
        }

        /// <summary>How far a forecast looks, in seasons: the span and LeverForecastAfter years; instant levers
        /// LeverForecastAfter + 1 years; the soil levers LeverForecastSoilYears (what they do to the fields lasts).</summary>
        public static int ForecastSeasons(SimParams p, InterventionPlan plan)
        {
            var d = PlayerSystem.Def(plan.Kind);
            if (plan.Kind == LeverKind.EnrichSoil || plan.Kind == LeverKind.ExhaustSoil) return 4 * Math.Max(1, p.LeverForecastSoilYears);
            int years = d.MaxYears == 0 ? 0 : Math.Max(1, plan.Years);
            return years > 0 ? 4 * (years + p.LeverForecastAfter) : 4 * (p.LeverForecastAfter + 1);
        }

        private sealed class Scenario
        {
            public int Seasons;
            public Func<int, double> Shift; // by year
            public Func<int, double> Hazard; // by absolute season
            public Func<Settlement, double> Neighbour; // multiplies a neighbour's stores (it is in the reach too)
            public Func<Settlement, double> NeighbourHarvest; // multiplies a neighbour's harvests (soil, silt)
            public Func<int, int, bool, double> NeighbourShift; // the lever's climate shift on a neighbour's harvest: (id, year, this year's set)
            public double Stores = 1, Instant;
            public double Granary = 1; // the share of the realm's granary this settlement may draw on
            public double Soil; // the change to the soil's quality now (it then wears or recovers as TechSystem's soil model has it)
        }

        /// <summary>A neighbour as the forecast runs it: trade rate and what arrives, its consumption, stores, expected
        /// harvest, climate, spoilage, price, and the share given unpaid (its own kindness, and the target's).</summary>
        private sealed class Nb
        {
            public int Id;
            public double Rate, Arrive, Cons, Stores, Harvest, Vol, ClimateNow, Spoil, Price, Gift, Kind;
        }

        private struct Result { public double Famine, Deaths, Grievance, Riot; }

        /// <summary>A settlement's food, hunger, deaths and grievance run forward along fixed climate paths (see
        /// Forecast). Averages over the paths.</summary>
        private static Result Outlook(World w, Settlement s, Scenario sc)
        {
            var p = w.Params;
            var r = new Result();
            long pop = s.Population;
            if (pop <= 0) return r;
            double cons = Simulator.AnnualConsumption(s, p), need = cons / 4;
            if (need <= 0) return r;
            double sp = p.Spoilage * s.TechSpoilage, vol = s.ClimateVolatility, rho = p.ClimatePersistence;
            // The land year by year: the soil (with the lever's change) wears or recovers each spring as TechSystem's
            // soil model has it, at today's farm labor, so a change to the soil lasts. The harvest is Economy.Produce's
            // without climate, its labor following the people (with ForecastPeople, below).
            int y0 = World.YearOf(w.Season), nYears = World.YearOf(w.Season + Math.Max(1, sc.Seasons) - 1) - y0 + 1;
            var landYear = new double[nYears];
            double work = s.Land > 0 ? p.BaseProductivity * Economy.EffectiveLabor(w, s, Economy.Farmer) * (1 - s.Levy) * Economy.ToolMultiplier(w, s) : 0;
            {
                double q0 = Math.Max(1e-9, s.SoilQuality), lb = s.LandBase > 0 ? s.LandBase : s.Land / q0;
                double q = Math.Max(p.SoilFloor, Math.Min(1, q0 + sc.Soil));
                double over = 1 - Math.Exp(-p.BaseProductivity * s.FarmLabor * Economy.ToolMultiplier(w, s) / Math.Max(1e-9, lb)) - p.SoilSustainable;
                for (int k = 0; k < nYears; k++)
                {
                    if (k > 0 || World.SeasonOfYear(w.Season) == 0) // this spring's wear is still to come
                    {
                        if (over > 0) q -= p.SoilDegrade * over * s.TechDegrade * q;
                        else q += p.SoilRecovery * (-over) * (1 - q);
                        q = Math.Max(p.SoilFloor, Math.Min(1, q));
                    }
                    landYear[k] = lb * q;
                }
            }
            // The people: hunger kills (HungerMortality x hunger^power x the vulnerable share), the old die, and births
            // follow food and prosperity (Simulator's fertility and preventive check), so over years of want there are
            // fewer to feed and fewer to die; the composition by age stays as it is. Only with ForecastPeople (off: the
            // people stay as they are now, as in M14; see SimParams.Forecast).
            double vuln = 0, births0 = 0, qBase = 0;
            for (int b = 0; b < s.BandCount; b++)
            {
                long n = s.CountInBand(b);
                vuln += n * p.HungerVulnerability[b]; births0 += n * p.FertilityAnnual[b]; qBase += n * (1 - Math.Pow(1 - p.MortalityAnnual[b], 0.25));
            }
            vuln /= pop; births0 /= pop; qBase /= pop;
            double g0 = Simulator.AdultGrievance(w, s), decay = p.GrievanceDecay;
            double baseGain = Math.Max(0, decay * g0 / Math.Max(1e-6, 1 - g0) - p.GrievanceFromHunger * (1 - s.FoodSatisfaction));
            double thr = p.RiotThreshold + ReligionSystem.Order(w, s) + PolitySystem.Order(w, s) + LocalFigures.Order(w, s);
            double zNat = s.Climate - s.PlayerClimate, extraNow = s.PlayerClimate;
            int K = Math.Max(1, p.LeverForecastScenarios);
            const double Golden = 0.6180339887498949;
            // Neighbours (Links.Trade): the rate along the link, what arrives, and each one's food as it is now. With
            // ForecastNeighbours each is run alongside: it eats, spoils and harvests (the lever's shift on it too, every
            // year of the span) and trades either way, so a drought over the reach drains the stores the target buys
            // from; without, its spare stores and years of stores stay as they are now (M14).
            var nb = new List<Nb>();
            foreach (var (o, dist) in Links.Neighbours(w, s))
            {
                double co = Simulator.AnnualConsumption(o, p);
                if (co <= 0) continue;
                int ei = w.EdgeIndex(s.SiteId, o.SiteId);
                double access = Map.Access(dist, p), arrive = Math.Max(0, 1 - p.TradeLoss * dist);
                if (p.TradeEnabled && ei >= 0)
                {
                    if (!TradeSystem.Open(w, s, o)) continue;
                    access = RouteSystem.Access(w, ei) * TradeSystem.Capacity(w, s, o);
                    arrive = Math.Max(0, 1 - p.TradeLoss * RouteSystem.Distance(w, ei)) * (1 - RouteSystem.Loss(w, ei));
                }
                double nf = sc.Neighbour != null ? sc.Neighbour(o) : 1; // the lever's hand on the neighbour's stores
                nb.Add(new Nb
                {
                    Id = o.Id, Rate = p.FoodTradeRate * access, Arrive = arrive, Cons = co, Stores = nf * o.FoodStores,
                    Harvest = ExpectedHarvest(w, o, o.Land) * (sc.NeighbourHarvest != null ? sc.NeighbourHarvest(o) : 1), Vol = o.ClimateVolatility, ClimateNow = o.Climate,
                    Spoil = p.Spoilage * o.TechSpoilage, Price = Economy.GoodsPrice(w, o), Gift = Math.Max(0, Math.Min(1, p.FoodGiftShare * (1 + p.IdeaCharity * IdeaSystem.Effect(o, DefaultDefs.Empathy)))),
                    Kind = Math.Max(0, Math.Min(1, p.FoodGiftShare * (1 + p.IdeaCharity * IdeaSystem.Effect(s, DefaultDefs.Empathy)))),
                });
            }
            bool dynamic = p.ForecastNeighbours != 0, pay = p.ForecastPayment != 0, relief = p.ForecastRelief != 0, people = p.ForecastPeople != 0;
            double cs = p.ClimateShared;
            double price = Economy.GoodsPrice(w, s), goodsMade = s.LastGoodsMade;
            var temple = ReligionSystem.TempleOf(w, s);
            double templeShare = temple != null ? Math.Min(1, p.ReliefShare * Math.Max(0, 1 + p.IdeaCharity * w.IdeaById(temple.Faith).Effects[DefaultDefs.Empathy])) : 0;
            var pol = PolitySystem.Of(w, s);
            double polShare = pol != null ? (pol.StateGranary ? p.GranaryLawRelief : p.PolityRelief) : 0;
            var nStores = new double[nb.Count];
            for (int i = 0; i < K; i++)
            {
                double stores = s.FoodStores * sc.Stores, z = zNat, g = g0, deaths = sc.Instant, gSum = 0, calm = 1, goods = s.Goods;
                double m = Math.Max(0, 1 - sc.Instant / pop), pros = s.Prosperity; // people as a share of now; prosperity
                double tFood = relief && temple != null ? temple.Food : 0, granary = relief && pol != null ? pol.Granary * sc.Granary : 0;
                for (int n = 0; n < nb.Count; n++) nStores[n] = nb[n].Stores;
                bool famine = s.OpenFamine != null;
                for (int t = 0; t < sc.Seasons; t++)
                {
                    int season = w.Season + t, soy = World.SeasonOfYear(season), year = World.YearOf(season);
                    if (soy == 0)
                    {
                        double u = (i + 0.5) / K + (year - y0 + 1) * Golden;
                        u -= Math.Floor(u);
                        z = rho * z + Math.Sqrt(1 - rho * rho) * NormalMath.Quantile(Math.Min(1 - 1e-9, Math.Max(1e-9, u)));
                    }
                    if (soy == p.HarvestSeason)
                    {
                        bool now = year == y0 && World.SeasonOfYear(w.Season) != 0; // this year's climate is already set
                        double c = z + (now ? extraNow : 0) + (sc.Shift != null ? sc.Shift(year) : 0);
                        double land = landYear[year - y0];
                        double harvest = land > 0 ? land * (1 - Math.Exp(-work * m / land)) * s.TechYield * Math.Exp(vol * c - 0.5 * vol * vol) : 0;
                        stores += harvest;
                        pros += p.ProsperitySmoothing * (harvest / Math.Max(1e-9, cons * m) - pros);
                        goods = goods * (1 - p.GoodsDecay) + goodsMade;
                        if (dynamic)
                            for (int n = 0; n < nb.Count; n++)
                            {
                                var o = nb[n];
                                // Its climate: this year's if already set, else what the target's path implies for it
                                // (the shared part, ClimateShared; the mean kept).
                                double cn = (now ? o.ClimateNow : cs * z) + (sc.NeighbourShift != null ? sc.NeighbourShift(o.Id, year, now) : 0);
                                nStores[n] += o.Harvest * Math.Exp(o.Vol * cn - 0.5 * o.Vol * o.Vol * (now ? 1 : cs * cs));
                            }
                    }
                    double needM = need * m, consM = cons * m;
                    if (needM <= 0) break;
                    if (stores < needM && tFood > 0) { double give = Math.Min(tFood, (needM - stores) * templeShare); tFood -= give; stores += give; }
                    if (stores < needM && granary > 0) { double give = Math.Min(granary, (needM - stores) * polShare); granary -= give; stores += give; }
                    double sat = Math.Min(1, stores / needM);
                    stores = Math.Max(0, stores - needM) * (1 - sp);
                    if (dynamic)
                        for (int n = 0; n < nb.Count; n++)
                        {
                            var o = nb[n];
                            nStores[n] = Math.Max(0, nStores[n] - o.Cons / 4) * (1 - o.Spoil);
                            // Food toward the one with fewer years of stores, the giver keeping FoodKeepYears; paid in goods.
                            double yS = stores / consM, yN = nStores[n] / o.Cons;
                            if (yN > yS)
                            {
                                double f = Math.Min(o.Rate * 0.5 * (yN - yS) * Math.Min(o.Cons, consM), Math.Max(0, nStores[n] - p.FoodKeepYears * o.Cons));
                                if (f <= 0) continue;
                                double pr = 0.5 * (o.Price + price), food = f;
                                if (pay) { double paid = Math.Min(f / pr, p.PayShare * goods); food = paid * pr + (f - paid * pr) * o.Gift; goods -= paid; }
                                nStores[n] -= food; stores += food * o.Arrive;
                            }
                            else
                            {
                                double f = Math.Min(o.Rate * 0.5 * (yS - yN) * Math.Min(o.Cons, consM), Math.Max(0, stores - p.FoodKeepYears * consM));
                                if (f <= 0) continue;
                                double food = pay ? f * (0.5 + 0.5 * o.Kind) : f; // their goods are not followed: about half is paid for
                                stores -= food; nStores[n] += food * o.Arrive;
                            }
                        }
                    else
                        for (int n = 0; n < nb.Count; n++) // M14: food bought from neighbours with more years of stores, as they are now
                        {
                            var o = nb[n];
                            double spare = Math.Max(0, o.Stores - p.FoodKeepYears * o.Cons);
                            stores += Math.Min(spare, o.Rate * o.Arrive * 0.5 * Math.Max(0, o.Stores / o.Cons - stores / consM) * Math.Min(o.Cons, consM));
                        }
                    if (sat < p.FamineStart) famine = true;
                    double hunger = 1 - sat;
                    double q = p.HungerMortality * Math.Pow(hunger, p.HungerMortalityPower) * vuln + (sc.Hazard != null ? sc.Hazard(season) : 0);
                    deaths += pop * m * q;
                    double prev = Math.Max(p.PreventiveMin, Math.Min(1.0, (pros - p.PreventiveLow) / (p.PreventiveHigh - p.PreventiveLow)));
                    if (people) m *= Math.Max(0, 1 + births0 / 4 * Math.Pow(sat, p.FertilityFoodPower) * prev - qBase - q);
                    g = Math.Max(0, Math.Min(1, g + (p.GrievanceFromHunger * hunger + baseGain) * (1 - g) - decay * g));
                    gSum += g;
                    if (g > thr) calm *= 1 - Math.Min(1, p.RiotRate * (g - thr) / (1 - thr));
                }
                r.Famine += famine ? 1 : 0; r.Deaths += deaths; r.Grievance += gSum / Math.Max(1, sc.Seasons); r.Riot += 1 - calm;
            }
            r.Famine /= K; r.Deaths /= K; r.Grievance /= K; r.Riot /= K;
            return r;
        }

        /// <summary>The harvest in an average year with the land as given (Economy.Produce without climate).</summary>
        private static double ExpectedHarvest(World w, Settlement s, double land)
        {
            var p = w.Params;
            if (land <= 0) return 0;
            double eF = Economy.EffectiveLabor(w, s, Economy.Farmer) * (1 - s.Levy);
            return land * (1 - Math.Exp(-p.BaseProductivity * eF * Economy.ToolMultiplier(w, s) / land)) * s.TechYield;
        }

        /// <summary>The harvest's multiplier from a change in soil quality (bounded as the soil model bounds it).</summary>
        private static double HarvestWithSoil(World w, Settlement s, double delta)
        {
            var p = w.Params;
            double q = Math.Max(1e-9, s.SoilQuality), q1 = Math.Max(p.SoilFloor, Math.Min(1, q + delta));
            double h0 = ExpectedHarvest(w, s, s.Land);
            return h0 > 0 ? ExpectedHarvest(w, s, s.Land * q1 / q) / h0 : 1;
        }

        private static double PlagueDeaths(World w, Settlement s, double severity)
        {
            var p = w.Params;
            double n = 0;
            for (int b = 0; b < s.BandCount; b++) n += s.CountInBand(b) * Math.Min(0.9, p.PlagueMortality * severity * s.TechPlague * p.PlagueVulnerability[b]);
            return n;
        }

        private static double ArtisanShare(World w, Settlement s)
        {
            var p = w.Params;
            double labor = 0, craft = 0;
            for (int b = 0; b < s.BandCount; b++) { labor += s.CountInBand(b) * p.LaborShare[b]; craft += s.CountInOccupation(b, Economy.Artisan) * p.LaborShare[b]; }
            return labor > 0 ? craft / labor : 0;
        }

        // ---------- small helpers ----------

        private static Settlement Live(World w, int id)
        {
            if (id <= 0 || id > w.Settlements.Count) return null;
            var s = w.Settlements[id - 1];
            return s.Alive ? s : null;
        }

        private static string Nm(World w, Settlement s) { return Story.Names.Settlement(w, s.Id); }
        private static string Pct(double x) { return (100 * x).ToString("F0") + "%"; }
        private static double Clamp01(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
    }
}
