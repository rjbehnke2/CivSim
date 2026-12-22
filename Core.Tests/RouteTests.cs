using System;
using System.Collections.Generic;
using CivSim.Core.Simulation;

// Trade routes (M11, DESIGN 6.22): roads, caravans, bandits and seasons (RouteSystem).
public static partial class Program
{
    static void RouteTests()
    {
        Run("Routes: winter and bad years slow trade", Test_RouteSeasons);
        Run("Routes: busy links become roads, roads raise access", Test_RouteRoads);
        Run("Routes: soldiers and patrols hold bandits down; losses stay small", Test_RouteBandits);
        Run("Routes: caravans travel 2+ links, record each hop and carry contacts", Test_RouteCaravans);
        Run("Routes: chronicle (first caravans once per pair, causes, no raw ids) and determinism", Test_RouteChronicle);
    }

    /// <summary>A small world with busy routes and eager caravans, run for some years.</summary>
    static World RouteWorld(ulong seed, int years, Action<SimParams> tweak = null)
    {
        var w = SmallWorld(seed, 20, p =>
        {
            p.RoadShare = 0.08; p.RoadYears = 5; p.CaravanMerchantShare = 0; p.CaravanRate = 1;
            p.UniteStanding = 0.3; p.UniteRate = 0.3;
            tweak?.Invoke(p);
        });
        Simulator.Run(w, 4 * years);
        return w;
    }

    /// <summary>The first link with a living, populated settlement at both ends, or -1.</summary>
    static int LiveEdge(World w, Func<Settlement, Settlement, bool> where = null)
    {
        for (int i = 0; i < w.Edges.Count; i++)
        {
            var a = Links.At(w, w.Edges[i].A); var b = Links.At(w, w.Edges[i].B);
            if (a != null && b != null && a.Alive && b.Alive && a.Population > 0 && b.Population > 0 && (where == null || where(a, b))) return i;
        }
        return -1;
    }

    static void Test_RouteSeasons()
    {
        var w = SmallWorld(31, 6);
        int ei = LiveEdge(w);
        var a = Links.At(w, w.Edges[ei].A); var b = Links.At(w, w.Edges[ei].B);
        a.Climate = 0; b.Climate = 0;
        int season0 = w.Season;
        var f = new double[4];
        for (int s = 0; s < 4; s++) { w.Season = 4 * 10 + s; f[s] = RouteSystem.SeasonFactor(w, a, b); }
        Check(f[3] < f[1] && f[3] < f[0] && f[3] < f[2], "winter trade is the slowest (" + string.Join(", ", f) + ")");
        Near((f[0] + f[1] + f[2] + f[3]) / 4, 1, 0.05, "the seasons average about 1");
        w.Season = 4 * 10 + 1;
        double fair = RouteSystem.SeasonFactor(w, a, b);
        a.Climate = -2; b.Climate = -2;
        double bad = RouteSystem.SeasonFactor(w, a, b);
        a.Climate = -50; b.Climate = -50;
        double awful = RouteSystem.SeasonFactor(w, a, b);
        a.Climate = 2; b.Climate = 2;
        double good = RouteSystem.SeasonFactor(w, a, b);
        Check(bad < fair, "a bad year slows trade");
        Near(awful, fair * w.Params.WeatherFloor, 1e-12, "weather never slows it below the floor");
        Near(good, fair, 1e-12, "a good year doesn't speed it up");
        w.Params.RoutesEnabled = false;
        Near(RouteSystem.SeasonFactor(w, a, b), 1, 0, "routes off: no seasons");
        w.Params.RoutesEnabled = true;
        w.Season = season0;

        // In a running world, links carry less in winter than in summer.
        var w2 = SmallWorld(32, 10);
        Simulator.Run(w2, 4 * 20);
        double summer = 0, winter = 0;
        for (int y = 0; y < 10; y++)
            for (int s = 0; s < 4; s++)
            {
                double before = 0; foreach (var r in w2.Routes) before += r.ValueYear;
                bool spring = World.SeasonOfYear(w2.Season) == 0;
                Simulator.Step(w2);
                double after = 0; foreach (var r in w2.Routes) after += r.ValueYear;
                if (spring) continue; // the spring step resets the year's values
                if (World.SeasonOfYear(w2.Season - 1) == 1) summer += after - before;
                if (World.SeasonOfYear(w2.Season - 1) == 3) winter += after - before;
            }
        Console.WriteLine("  value moved over 10 years: summer " + summer.ToString("F0") + ", winter " + winter.ToString("F0"));
        Check(winter < summer, "winter trade is below summer's");
    }

    static void Test_RouteRoads()
    {
        var w = RouteWorld(41, 150);
        int roads = 0, live = 0, better = 0;
        double busyRoad = 0, busyOther = 0; int nOther = 0;
        for (int i = 0; i < w.Routes.Count; i++)
        {
            var r = w.Routes[i];
            var x = Links.At(w, w.Edges[i].A); var y = Links.At(w, w.Edges[i].B);
            if (x == null || y == null || !x.Alive || !y.Alive) continue;
            live++;
            if (r.Road)
            {
                roads++; busyRoad += r.Level;
                if (RouteSystem.Access(w, i) > Map.Access(w.Edges[i].Distance, w.Params)) better++;
            }
            else { busyOther += r.Level; nOther++; }
        }
        int formed = 0;
        foreach (var e in w.Chronicle) if (e.Type == WorldEventType.Route) formed++;
        Console.WriteLine("  after 150 years: " + roads + " roads of " + live + " inhabited links, " + formed + " route events");
        Check(roads > 0 && formed > 0, "busy links become roads");
        Check(better == roads, "roads raise access");
        Check(roads > 0 && nOther > 0 && busyRoad / roads > busyOther / nOther, "roads carry more than other links");
        Check(roads < live, "not every link is a road");
        foreach (var r in w.Routes) if (r.Road && (r.RoadEvent == 0 || w.Chronicle[(int)r.RoadEvent - 1].Type != WorldEventType.Route)) { Check(false, "every road has its route event"); break; }

        // Access along a link: unchanged when it isn't a road or routes are off.
        int ei = LiveEdge(w);
        var rt = w.Routes[ei]; bool was = rt.Road;
        rt.Road = false; double plain = RouteSystem.Access(w, ei);
        rt.Road = true; double road = RouteSystem.Access(w, ei);
        w.Params.RoutesEnabled = false; double off = RouteSystem.Access(w, ei); w.Params.RoutesEnabled = true;
        rt.Road = was;
        Near(plain, Map.Access(w.Edges[ei].Distance, w.Params), 1e-12, "a plain link keeps M5 access");
        Near(off, plain, 1e-12, "routes off: roads don't count");
        Near(road, Map.Access(w.Edges[ei].Distance * (1 - w.Params.RoadBonus), w.Params), 1e-12, "a road shortens the link by RoadBonus");

        // Routes off: no roads at all.
        var w0 = RouteWorld(41, 60, p => p.RoutesEnabled = false);
        Check(RouteSystem.Roads(w0) == 0, "routes off: no roads");
    }

    static void Test_RouteBandits()
    {
        var w = RouteWorld(51, 200);
        var p = w.Params;
        // Soldiers at the ends lower the danger a link is heading for.
        int ei = LiveEdge(w);
        var a = Links.At(w, w.Edges[ei].A); var b = Links.At(w, w.Edges[ei].B);
        double sa = a.SoldierLabor, sb = b.SoldierLabor, fa = a.Safety, fb = b.Safety;
        a.Safety = 0.3; b.Safety = 0.3;
        a.SoldierLabor = 0; b.SoldierLabor = 0;
        double bare = RouteSystem.DangerTarget(w, ei);
        a.SoldierLabor = 0.2 * (a.FarmLabor + a.CraftLabor); b.SoldierLabor = 0.2 * (b.FarmLabor + b.CraftLabor);
        double guarded = RouteSystem.DangerTarget(w, ei);
        a.Safety = 1; b.Safety = 1;
        double safe = RouteSystem.DangerTarget(w, ei);
        a.SoldierLabor = sa; b.SoldierLabor = sb; a.Safety = fa; b.Safety = fb;
        Check(bare > 0 && guarded < bare, "soldiers at the ends hold bandits down (" + bare.ToString("F3") + " -> " + guarded.ToString("F3") + ")");
        Check(safe < guarded, "secure ends breed fewer bandits");

        // Patrols: both ends in one polity at peace.
        int pe = LiveEdge(w, (x, y) => x.PolityId != 0 && x.PolityId == y.PolityId && WarSystem.Of(w, PolitySystem.Of(w, x)) == null);
        Check(pe >= 0, "some link lies inside a polity at peace");
        if (pe >= 0)
        {
            var x = Links.At(w, w.Edges[pe].A); var y = Links.At(w, w.Edges[pe].B);
            double patrolled = RouteSystem.DangerTarget(w, pe);
            int keep = y.PolityId; y.PolityId = 0;
            double alone = RouteSystem.DangerTarget(w, pe);
            y.PolityId = keep;
            Check(patrolled < alone, "patrols inside a polity lower danger (" + alone.ToString("F3") + " -> " + patrolled.ToString("F3") + ")");
        }

        // Loss stays small: a few percent at most, under one percent on average.
        double maxLoss = 0, sum = 0, maxDanger = 0; int n = 0;
        for (int i = 0; i < w.Routes.Count; i++)
        {
            var u0 = Links.At(w, w.Edges[i].A); var v0 = Links.At(w, w.Edges[i].B);
            if (u0 == null || v0 == null || !u0.Alive || !v0.Alive) continue;
            double l = RouteSystem.Loss(w, i);
            maxLoss = Math.Max(maxLoss, l); sum += l; n++;
            maxDanger = Math.Max(maxDanger, w.Routes[i].Danger);
            if (w.Routes[i].Danger < 0 || w.Routes[i].Danger > 1) { Check(false, "danger stays within 0..1"); break; }
        }
        Console.WriteLine("  after 200 years: mean loss " + (sum / Math.Max(1, n)).ToString("P2") + ", max " + maxLoss.ToString("P2") + ", max danger " + maxDanger.ToString("F2"));
        Check(maxLoss <= p.BanditLoss + 1e-12 && maxLoss <= 0.05, "bandits take a few percent at most");
        Check(sum / Math.Max(1, n) < 0.015, "and much less on average");
        w.Params.RoutesEnabled = false;
        Check(RouteSystem.Loss(w, ei) == 0, "routes off: no bandits");
        w.Params.RoutesEnabled = true;
    }

    static void Test_RouteCaravans()
    {
        var w = RouteWorld(61, 80);
        // One caravan season by hand: Step resets the year's values first, so what is on the links afterwards is caravans'.
        var before = new int[w.Routes.Count];
        for (int i = 0; i < w.Routes.Count; i++) before[i] = w.Routes[i].Caravans;
        var had = new int[w.Settlements.Count];
        int contacts0 = 0; foreach (var s in w.Settlements) { had[s.Id - 1] = s.Contacts.Count; contacts0 += s.Contacts.Count; }
        long events0 = w.Chronicle.Count;
        RouteSystem.Step(w);
        int hops = 0; bool recorded = true, onlyCaravans = true;
        for (int i = 0; i < w.Routes.Count; i++)
        {
            int d = w.Routes[i].Caravans - before[i];
            hops += d;
            if (d > 0 && w.Routes[i].ValueYear <= 0) recorded = false;
            if (d == 0 && w.Routes[i].ValueYear != 0) onlyCaravans = false;
        }
        int contacts = 0; foreach (var s in w.Settlements) contacts += s.Contacts.Count;
        Console.WriteLine("  one spring: " + hops + " caravan hops, " + (contacts - contacts0) + " new contacts");
        Check(hops > 0, "caravans travel");
        Check(recorded, "a caravan records its value on every hop");
        Check(onlyCaravans, "and only on its path");
        Check(contacts > contacts0, "caravans bring contacts (ideas and techniques travel)");
        Check(contacts - contacts0 <= hops, "two contacts per caravan of 2+ hops at most");
        bool far = true;
        foreach (var s in w.Settlements)
            for (int ci = had[s.Id - 1]; ci < s.Contacts.Count; ci++)
            {
                var (from, strength) = s.Contacts[ci];
                var o = w.Settlements[from - 1];
                if (w.EdgeIndex(s.SiteId, o.SiteId) >= 0) far = false;
                if (strength <= 0 || strength > 1) far = false;
            }
        Check(far, "caravans reach settlements 2+ links away, not neighbours");

        // Over a run every first caravan is between non-neighbours.
        bool notNext = true; int first = 0;
        foreach (var e in w.Chronicle)
        {
            if (e.Type != WorldEventType.Caravan) continue;
            first++;
            var a = w.Settlements[e.Settlement - 1]; var b = w.Settlements[e.OtherParty - 1];
            if (w.EdgeIndex(a.SiteId, b.SiteId) >= 0) notNext = false;
        }
        Check(first > 0, "first caravans enter the chronicle");
        Check(notNext, "first caravans join settlements that aren't neighbours");

        // Escorts: an origin full of soldiers loses fewer caravans (same worlds, more soldiers' weight).
        int taken0 = 0, taken1 = 0;
        var wr = RouteWorld(62, 120, p => { p.CaravanRisk = 1; p.CaravanEscort = 0; });
        var we = RouteWorld(62, 120, p => { p.CaravanRisk = 1; p.CaravanEscort = 1000; p.EscortMax = 1; });
        foreach (var e in wr.Chronicle) if (e.Type == WorldEventType.Banditry && e.Detail == "a caravan was taken on the road") taken0++;
        foreach (var e in we.Chronicle) if (e.Type == WorldEventType.Banditry && e.Detail == "a caravan was taken on the road") taken1++;
        Console.WriteLine("  caravans taken in 120 years: " + taken0 + " unescorted, " + taken1 + " fully escorted");
        Check(taken0 > 0, "bandits take caravans");
        Check(taken1 < taken0, "escorts protect caravans");
    }

    static void Test_RouteChronicle()
    {
        var w = RouteWorld(71, 200, p => { p.BanditEventDanger = 0.3; p.BanditRearm = 0.2; });
        var pairs = new HashSet<long>();
        bool once = true, ids = true, parties = true, causes = true, lostCites = true, roadCites = true;
        int route = 0, lost = 0, caravan = 0, bandit = 0, routeCause = 0;
        foreach (var e in w.Chronicle)
        {
            var t = e.Type;
            if (t != WorldEventType.Route && t != WorldEventType.RouteLost && t != WorldEventType.Caravan && t != WorldEventType.Banditry) continue;
            if (t == WorldEventType.Route) { route++; if (e.Causes.Count > 0) routeCause++; }
            if (t == WorldEventType.RouteLost) lost++;
            if (t == WorldEventType.Caravan) { caravan++; if (!pairs.Add(TradeSystem.Key(e.Settlement, e.OtherParty))) once = false; }
            if (t == WorldEventType.Banditry) bandit++;
            if (e.Detail != null) foreach (char c in e.Detail) if (char.IsDigit(c)) ids = false;
            if (e.Settlement <= 0 || e.OtherParty <= 0 || e.OtherParty == e.Settlement) parties = false;
            foreach (var c in e.Causes) if (c == 0 || c >= e.Id) causes = false;
            if (t == WorldEventType.RouteLost && (e.Causes.Count == 0 || w.Chronicle[(int)e.Causes[0] - 1].Type != WorldEventType.Route)) lostCites = false;
            if (t == WorldEventType.Route)
                foreach (var c in e.Causes) { var ty = w.Chronicle[(int)c - 1].Type; if (ty != WorldEventType.Caravan && ty != WorldEventType.MarketTown) roadCites = false; }
        }
        Console.WriteLine("  200 years: " + route + " roads (" + routeCause + " citing a caravan or market), " + lost + " lost, " + caravan + " first caravans, " + bandit + " banditry, state hash " + w.StateHash().ToString("x16"));
        Check(route > 0 && caravan > 0 && bandit > 0, "roads, caravans and bandits enter the chronicle");
        Check(once, "a first caravan once per pair");
        Check(pairs.Count == w.CaravanPairs.Count, "every pair travelled has its first caravan");
        Check(ids, "route events never carry raw ids in Detail");
        Check(parties, "route events name both ends (Settlement and OtherParty)");
        Check(causes, "causes are earlier events");
        Check(lostCites, "a lost road cites its route event");
        Check(roadCites && routeCause > 0, "roads cite the first caravan along them (or a market town)");
        Check(RouteWorld(71, 200, p => { p.BanditEventDanger = 0.3; p.BanditRearm = 0.2; }).StateHash() == w.StateHash(), "same seed, same routes");
        var w0 = RouteWorld(71, 60, p => p.RoutesEnabled = false);
        int n0 = 0; foreach (var e in w0.Chronicle) if (e.Type == WorldEventType.Route || e.Type == WorldEventType.Caravan || e.Type == WorldEventType.Banditry) n0++;
        Check(n0 == 0, "routes off: no route events");
    }
}
