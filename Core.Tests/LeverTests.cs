using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

// Player agency (M13, DESIGN 6.24): Lever tests. The environment levers (Player/Levers.cs): what each one can be aimed
// at, what it does against a twin world without it, the causal trail back to the Intervention event, hooks cleared
// when it ends, forecasts against outcomes, interactions, determinism, and no change without interventions.
public static partial class Program
{
    static void LeverTests()
    {
        Run("Levers: what each lever can be aimed at, and why not", Test_LeverValid);
        Run("Levers: drought raises famines that cite it, good years lower them, forecasts near outcomes", Test_LeverClimate);
        Run("Levers: a harsh winter kills, counted to the intervention, and its hooks clear", Test_LeverWinter);
        Run("Levers: a flood spoils stores, drowns some, leaves silt; famines after it cite it", Test_LeverFlood);
        Run("Levers: plague breaks out citing the intervention and spreads; easing it spares lives", Test_LeverPlague);
        Run("Levers: deposits revealed and exhausted, and trade sees them", Test_LeverDeposits);
        Run("Levers: soil enriched and exhausted within its bounds", Test_LeverSoil);
        Run("Levers: a closed pass stops trade for its span; an opened pass carries trade", Test_LeverPasses);
        Run("Levers: several interventions on one place combine, whatever their order", Test_LeverInteractions);
        Run("Levers: determinism, and a world without interventions is unchanged", Test_LeverDeterminism);
    }

    static World LeverWorld(ulong seed, int years = 20, Action<SimParams> tweak = null, int settlements = 12)
    {
        var w = SmallWorld(seed, settlements, p => { p.PlayerInfluenceStart = 1e6; p.PlayerInfluenceMax = 1e6; tweak?.Invoke(p); });
        while (w.Season < 4 * years) Simulator.Step(w);
        return w;
    }

    static InterventionPlan LeverPlan(LeverKind k, int s, double str = 1, int years = 1, int radius = 0, int other = 0, int commodity = -1)
    {
        return new InterventionPlan { Kind = k, Settlement = s, Strength = str, Years = PlayerSystem.Def(k).MaxYears == 0 ? 1 : years, Radius = radius, Other = other, Commodity = commodity };
    }

    static WorldEvent LeverEvent(World w, Intervention iv) { return w.Chronicle[(int)iv.Event - 1]; }

    /// <summary>Two linked settlements (lowest edge whose ends are both alive and populated), or (0, 0).</summary>
    static (int a, int b) LeverLinked(World w, Func<int, bool> pick = null)
    {
        for (int i = 0; i < w.Edges.Count; i++)
        {
            var a = Links.At(w, w.Edges[i].A); var b = Links.At(w, w.Edges[i].B);
            if (a == null || b == null || !a.Alive || !b.Alive || a.Population <= 0 || b.Population <= 0) continue;
            if (pick == null || pick(i)) return (a.Id, b.Id);
        }
        return (0, 0);
    }

    static void Test_LeverValid()
    {
        var w = LeverWorld(901, 5);
        var s = w.Settlements[0];
        string why;
        Check(Levers.Valid(w, LeverPlan(LeverKind.Drought, 1), out why), "a drought can fall on a settlement (" + why + ")");
        Check(!Levers.Valid(w, LeverPlan(LeverKind.Drought, 0), out why) && why == "no such settlement", "not on no settlement (" + why + ")");
        Check(!Levers.Valid(w, LeverPlan(LeverKind.Vision, 1), out why), "people levers are not environment levers (" + why + ")");
        var iv = PlayerSystem.Apply(w, LeverPlan(LeverKind.Drought, 1, 0.5, 2));
        Check(iv != null, "a drought is applied");
        Check(!PlayerSystem.Check(w, LeverPlan(LeverKind.Drought, 1), out why) && why.Contains("already under"), "no second drought on the same place while one lasts (" + why + ")");
        Check(PlayerSystem.Check(w, LeverPlan(LeverKind.Bounty, 1), out why), "good years may still be sent there (" + why + ")");
        foreach (var k in new[] { LeverKind.HarshWinter, LeverKind.Flood, LeverKind.Plague, LeverKind.EasePlague })
            Check(PlayerSystem.Check(w, LeverPlan(k, 2), out why), k + " can be aimed at a settlement (" + why + ")");

        // Deposits.
        var dep = w.Sites[s.SiteId - 1].Deposits;
        int has = Array.IndexOf(dep, true), missing = Array.IndexOf(dep, false);
        if (has < 0) { dep[0] = true; has = 0; missing = Array.IndexOf(dep, false); }
        if (missing < 0) { dep[Commodities.Count - 1] = false; missing = Commodities.Count - 1; }
        Check(!Levers.Valid(w, LeverPlan(LeverKind.RevealDeposit, 1, commodity: has), out why) && why.Contains("already has"), "no revealing what is there (" + why + ")");
        Check(Levers.Valid(w, LeverPlan(LeverKind.RevealDeposit, 1, commodity: missing), out why), "revealing what is missing (" + why + ")");
        Check(!Levers.Valid(w, LeverPlan(LeverKind.ExhaustDeposit, 1, commodity: missing), out why) && why.Contains("to exhaust"), "no exhausting what is not there (" + why + ")");
        Check(Levers.Valid(w, LeverPlan(LeverKind.ExhaustDeposit, 1, commodity: has), out why), "exhausting what is there (" + why + ")");
        Check(!Levers.Valid(w, LeverPlan(LeverKind.RevealDeposit, 1, commodity: 9), out why) && why == "no such resource", "no such resource (" + why + ")");
        var saved = (bool[])dep.Clone();
        for (int k = 0; k < dep.Length; k++) dep[k] = true;
        Check(!Levers.Valid(w, LeverPlan(LeverKind.RevealDeposit, 1), out why) && why.Contains("every vein"), "nothing left to reveal (" + why + ")");
        for (int k = 0; k < dep.Length; k++) dep[k] = false;
        Check(!Levers.Valid(w, LeverPlan(LeverKind.ExhaustDeposit, 1), out why) && why.Contains("no deposits"), "nothing to exhaust (" + why + ")");
        Array.Copy(saved, dep, dep.Length);

        // Soil.
        double q = s.SoilQuality;
        s.SoilQuality = 1;
        Check(!Levers.Valid(w, LeverPlan(LeverKind.EnrichSoil, 1), out why) && why.Contains("already as rich"), "rich soil cannot be enriched (" + why + ")");
        Check(Levers.Valid(w, LeverPlan(LeverKind.ExhaustSoil, 1), out why), "rich soil can be exhausted (" + why + ")");
        s.SoilQuality = w.Params.SoilFloor;
        Check(!Levers.Valid(w, LeverPlan(LeverKind.ExhaustSoil, 1), out why) && why.Contains("worn out"), "worn soil cannot be exhausted (" + why + ")");
        Check(Levers.Valid(w, LeverPlan(LeverKind.EnrichSoil, 1), out why), "worn soil can be enriched (" + why + ")");
        s.SoilQuality = q;

        // Passes.
        var (a, b) = LeverLinked(w);
        Check(!Levers.Valid(w, LeverPlan(LeverKind.OpenPass, a, other: b), out why) && why.Contains("already joined"), "no opening what is open (" + why + ")");
        Check(!Levers.Valid(w, LeverPlan(LeverKind.OpenPass, a, other: a), out why) && why.Contains("two places"), "a pass needs two ends (" + why + ")");
        Check(!Levers.Valid(w, LeverPlan(LeverKind.OpenPass, a, other: 0), out why) && why.Contains("other end"), "and a real other end (" + why + ")");
        Check(Levers.Valid(w, LeverPlan(LeverKind.ClosePass, a, other: b), out why), "a link can be closed (" + why + ")");
        var (n2a, n2b) = TwoHops(w);
        Check(n2a > 0 && Levers.Valid(w, LeverPlan(LeverKind.OpenPass, n2a, other: n2b), out why), "places sharing a neighbour can be joined (" + why + ")");
        Check(!Levers.Valid(w, LeverPlan(LeverKind.ClosePass, n2a, other: n2b), out why) && why.Contains("no way joins"), "no closing what isn't there (" + why + ")");
        int far = 0; double best = 0;
        foreach (var o in w.Settlements)
        {
            double d = Map.Dist(w.Sites[a - 1 >= 0 ? w.Settlements[a - 1].SiteId - 1 : 0], w.Sites[o.SiteId - 1]);
            if (o.Alive && d > best) { best = d; far = o.Id; }
        }
        Check(best > w.Params.LeverPassDistance && !Levers.Valid(w, LeverPlan(LeverKind.OpenPass, a, other: far), out why) && why.Contains("too far"), "no pass across the map (" + why + ")");
        Check(PlayerSystem.Apply(w, LeverPlan(LeverKind.ClosePass, a, years: 2, other: b)) != null, "a pass is closed");
        Check(!Levers.Valid(w, LeverPlan(LeverKind.ClosePass, b, other: a), out why) && why.Contains("already closed"), "it can't be closed twice (" + why + ")");
        var fc = PlayerSystem.Preview(w, LeverPlan(LeverKind.ClosePass, b, other: a));
        Check(fc.Notes.Count == 1 && fc.Notes[0].StartsWith("not possible"), "a forecast of the impossible says so");
    }

    /// <summary>Two settlements that share a neighbour but are not linked, or (0, 0).</summary>
    static (int, int) TwoHops(World w)
    {
        foreach (var s in w.Settlements)
        {
            if (!s.Alive || s.Population <= 0) continue;
            foreach (var (m, _) in Links.Neighbours(w, s))
                foreach (var (o, _) in Links.Neighbours(w, m))
                    if (o.Id != s.Id && w.EdgeIndex(s.SiteId, o.SiteId) < 0) return (s.Id, o.Id);
        }
        return (0, 0);
    }

    /// <summary>Runs a world and its twin (the same seed, no intervention) for a number of seasons, returning whether
    /// each was in famine at the target at some season.</summary>
    static (bool with, bool without) LeverTwinFamine(World a, World b, int target, int seasons)
    {
        bool fa = false, fb = false;
        for (int t = 0; t < seasons; t++)
        {
            Simulator.Step(a); Simulator.Step(b);
            fa |= a.Settlements[target - 1].OpenFamine != null; fb |= b.Settlements[target - 1].OpenFamine != null;
        }
        return (fa, fb);
    }

    static void Test_LeverClimate()
    {
        // Drought: 3 dry years at strength 1, against twins, over 16 worlds; famines cite it; forecast against outcome.
        int n = 16, with = 0, without = 0, famines = 0, citing = 0, cleared = 0;
        double forecast = 0, deathsFc = 0, deathsWith = 0, deathsWithout = 0, harvestWith = 0, harvestWithout = 0;
        for (int i = 0; i < n; i++)
        {
            ulong seed = 920 + (ulong)i;
            var a = LeverWorld(seed); var b = LeverWorld(seed);
            int target = 1 + i % a.Settlements.Count;
            var plan = LeverPlan(LeverKind.Drought, target, 1, 3);
            var fc = PlayerSystem.Preview(a, plan);
            var iv = PlayerSystem.Apply(a, plan);
            int s0 = a.Season;
            var (fa, fb) = LeverTwinFamine(a, b, target, 16);
            with += fa ? 1 : 0; without += fb ? 1 : 0; forecast += fc.FamineRisk; deathsFc += fc.Deaths;
            deathsWith += a.Chronicle.Where(e => e.Type == WorldEventType.Famine && e.Season >= s0 && e.Settlement == target).Sum(e => (double)e.Deaths);
            deathsWithout += b.Chronicle.Where(e => e.Type == WorldEventType.Famine && e.Season >= s0 && e.Settlement == target).Sum(e => (double)e.Deaths);
            foreach (var e in a.Chronicle.Where(e => e.Type == WorldEventType.Famine && e.Season >= s0 && e.Settlement == target))
            {
                famines++;
                if (e.Causes.Contains(iv.Event)) citing++;
            }
            var st = a.Settlements[target - 1];
            if (iv.Ended && st.PlayerClimate == 0 && st.PlayerClimateEvent == 0) cleared++;
            harvestWith += a.Settlements[target - 1].Prosperity; harvestWithout += b.Settlements[target - 1].Prosperity;
        }
        double diff = (with - without) / (double)n, fcMean = forecast / n;
        Console.WriteLine("    drought s1 x3 years: in famine " + with + "/" + n + " vs " + without + "/" + n + " in twins; forecast +" + fcMean.ToString("F2")
            + " vs +" + diff.ToString("F2") + "; famine deaths +" + ((deathsWith - deathsWithout) / n).ToString("F0") + " vs forecast " + (deathsFc / n).ToString("F0") + "; " + citing + "/" + famines + " famines cite it");
        Check(with >= without + 4, "a strong drought raises famines clearly (" + with + " vs " + without + " of " + n + ")");
        Check(famines > 0 && citing == famines, "every famine at the target in and just after it cites the drought (" + citing + "/" + famines + ")");
        Check(cleared == n, "the climate hook is cleared when it ends (" + cleared + "/" + n + ")");
        Check(diff > 0 && fcMean > diff / 2 && fcMean < diff * 2, "forecast famine risk within a factor 2 of the outcome (" + fcMean.ToString("F2") + " vs " + diff.ToString("F2") + ")");
        double dd = (deathsWith - deathsWithout) / n, df = deathsFc / n;
        Check(dd > 0 && df > dd / 2.5 && df < dd * 2.5, "forecast deaths near the outcome (" + df.ToString("F0") + " vs " + dd.ToString("F0") + ")");
        Check(harvestWith < harvestWithout, "prosperity falls under a drought");

        // Good years in scarce worlds: fewer famines, more food.
        int bw = 0, bo = 0; double pw = 0, po = 0, bfc = 0;
        for (int i = 0; i < 12; i++)
        {
            ulong seed = 940 + (ulong)i;
            Action<SimParams> scarce = p => { p.LandPerPerson = 0.6; p.PreventiveLow = 0.6; p.PreventiveHigh = 0.8; };
            var a = LeverWorld(seed, 20, scarce, 10); var b = LeverWorld(seed, 20, scarce, 10);
            int target = 1 + i % a.Settlements.Count;
            var plan = LeverPlan(LeverKind.Bounty, target, 1, 3);
            bfc += PlayerSystem.Preview(a, plan).FamineRisk;
            PlayerSystem.Apply(a, plan);
            for (int k = 0; k < 12; k++)
            {
                Simulator.Step(a); Simulator.Step(b);
                bw += a.Settlements[target - 1].OpenFamine != null ? 1 : 0; bo += b.Settlements[target - 1].OpenFamine != null ? 1 : 0;
            }
            pw += a.Settlements[target - 1].Prosperity; po += b.Settlements[target - 1].Prosperity;
        }
        Console.WriteLine("    good years s1 x3 in scarce worlds: seasons in famine " + bw + " vs " + bo + " in twins; forecast " + (bfc / 12).ToString("F2") + "; prosperity " + (pw / 12).ToString("F2") + " vs " + (po / 12).ToString("F2"));
        Check(bw < 0.7 * bo, "good years shorten famines (" + bw + " vs " + bo + " seasons)");
        Check(pw > po * 1.1, "and raise prosperity");
        Check(bfc <= 0, "the forecast says famine grows no likelier");
    }

    static void Test_LeverWinter()
    {
        var w = LeverWorld(951);
        int target = 3;
        var s = w.Settlements[target - 1];
        var plan = LeverPlan(LeverKind.HarshWinter, target, 1, 1, 1);
        var fc = PlayerSystem.Preview(w, plan);
        var iv = PlayerSystem.Apply(w, plan);
        var ev = LeverEvent(w, iv);
        Check(iv.Settlements.Count > 1 && iv.Settlements.Contains(target), "a winter with reach touches neighbours");
        long popWinter = 0; double hazard = 0; bool otherSeasons = true;
        while (w.Season <= iv.EndSeason)
        {
            Simulator.Step(w);
            int done = w.Season - 1;
            if (World.SeasonOfYear(done) == 3) { popWinter = s.Population; hazard = s.PlayerHazard; }
            else if (s.PlayerHazard != 0) otherSeasons = false;
        }
        double expected = popWinter * (w.Params.LeverWinterDeathBase + w.Params.LeverWinterDeathPerStrength);
        Console.WriteLine("    harsh winter: " + ev.Deaths + " deaths on the event (target alone ~" + expected.ToString("F0") + "), forecast " + fc.Deaths.ToString("F0"));
        Check(hazard > 0.009 && otherSeasons, "the cold is felt in winter only (" + hazard.ToString("F4") + ")");
        Check(ev.Deaths > expected * 0.8, "the dead of the cold are counted to the intervention (" + ev.Deaths + ")");
        Check(fc.Deaths > ev.Deaths / 2.0 && fc.Deaths < ev.Deaths * 2.5, "forecast deaths near the outcome (" + fc.Deaths.ToString("F0") + " vs " + ev.Deaths + ")");
        Simulator.Step(w);
        Check(iv.Ended && iv.Settlements.All(id => w.Settlements[id - 1].PlayerHazard == 0 && w.Settlements[id - 1].PlayerHazardEvent == 0 && w.Settlements[id - 1].PlayerClimate == 0),
            "hooks are cleared after it ends");
    }

    static void Test_LeverFlood()
    {
        var w = LeverWorld(961);
        int target = 2;
        var s = w.Settlements[target - 1];
        s.SoilQuality = 0.8; s.Land = s.LandBase * 0.8;
        double stores = s.FoodStores, soil = s.SoilQuality; long pop = s.Population;
        var plan = LeverPlan(LeverKind.Flood, target, 1);
        var fc = PlayerSystem.Preview(w, plan);
        var iv = PlayerSystem.Apply(w, plan);
        var ev = LeverEvent(w, iv);
        Near(s.FoodStores, stores * (1 - w.Params.LeverFloodSpoil), 1e-6 * stores + 1e-9, "the flood spoils its share of the stores");
        Check(s.SoilQuality > soil && s.SoilQuality <= 1, "silt enriches the soil (" + soil.ToString("F2") + " to " + s.SoilQuality.ToString("F2") + ")");
        Check(Math.Abs(s.Land - s.LandBase * s.SoilQuality) < 1e-6, "the land follows the soil");
        Check(ev.Deaths > 0 && pop - s.Population == ev.Deaths && Math.Abs(ev.Deaths - pop * w.Params.LeverFloodDeath) < 0.25 * pop * w.Params.LeverFloodDeath + 10,
            "some drown, counted on the event (" + ev.Deaths + " of " + pop + ")");
        Check(ev.Detail != null && ev.Detail.Contains("drowned"), "the event says what happened (" + ev.Detail + ")");
        Check(iv.Ended && s.PlayerHazard == 0 && s.PlayerClimate == 0, "a flood leaves no hooks behind");
        Check(fc.Deaths >= ev.Deaths * 0.8, "the forecast counts the drowned (" + fc.Deaths.ToString("F0") + ")");
        Check(fc.FamineRisk >= 0 && fc.Notes.Count > 0, "and the risk of hunger");
        // Famines after floods cite them (several worlds; a full-strength flood with little in store).
        int famines = 0, citing = 0;
        for (int i = 0; i < 8; i++)
        {
            var x = LeverWorld(962 + (ulong)i);
            int t = 1 + i;
            x.Settlements[t - 1].FoodStores *= 0.5;
            var fiv = PlayerSystem.Apply(x, LeverPlan(LeverKind.Flood, t, 1));
            int s0 = x.Season;
            for (int k = 0; k < 6; k++) Simulator.Step(x);
            foreach (var e in x.Chronicle.Where(e => e.Type == WorldEventType.Famine && e.Season >= s0 && e.Settlement == t)) { famines++; if (e.Causes.Contains(fiv.Event)) citing++; }
        }
        Check(famines > 0 && citing == famines, "famines after a flood cite it (" + citing + "/" + famines + ")");
    }

    static void Test_LeverPlague()
    {
        var w = LeverWorld(971);
        int target = 4;
        var plan = LeverPlan(LeverKind.Plague, target, 1, radius: 1);
        var fc = PlayerSystem.Preview(w, plan);
        var iv = PlayerSystem.Apply(w, plan);
        int s0 = w.Season;
        for (int k = 0; k < 3; k++) Simulator.Step(w);
        var plagues = w.Chronicle.Where(e => e.Type == WorldEventType.Plague && e.Season >= s0 && e.Causes.Contains(iv.Event)).ToList();
        var at = plagues.FirstOrDefault(e => e.Settlement == target);
        Check(at != null && at.Season == s0, "a plague breaks out at the target this season, citing the intervention");
        var next = plagues.Where(e => e.Settlement != target).ToList();
        Check(next.Count == iv.Settlements.Count - 1 && next.All(e => e.Season == s0 + 1 && e.Severity < at.Severity), "and in its neighbours a season later, weaker (" + next.Count + ")");
        double deaths = plagues.Sum(e => (double)e.Deaths);
        Console.WriteLine("    plague s1 r1: " + plagues.Count + " outbreaks, " + deaths + " dead; forecast " + fc.Deaths.ToString("F0"));
        Check(fc.Deaths > deaths / 2 && fc.Deaths < deaths * 2, "forecast deaths within a factor 2 (" + fc.Deaths.ToString("F0") + " vs " + deaths + ")");

        // Easing: the same plague, with and without an ease in force.
        double eased = 0, plain = 0, fcSaved = 0; bool cleared = true;
        for (int i = 0; i < 4; i++)
        {
            ulong seed = 972 + (ulong)i;
            var a = LeverWorld(seed); var b = LeverWorld(seed);
            var ease = LeverPlan(LeverKind.EasePlague, 2, 1, 1);
            PlayerSystem.Apply(b, LeverPlan(LeverKind.Plague, 2, 1)); // the plague first in both, so they are twins
            PlayerSystem.Apply(a, LeverPlan(LeverKind.Plague, 2, 1));
            fcSaved -= PlayerSystem.Preview(a, ease).Deaths;
            var ive = PlayerSystem.Apply(a, ease);
            int t0 = a.Season;
            for (int k = 0; k < 2; k++) { Simulator.Step(a); Simulator.Step(b); }
            eased += a.Chronicle.Where(e => e.Type == WorldEventType.Plague && e.Season >= t0 && e.Settlement == 2).Sum(e => (double)e.Deaths);
            plain += b.Chronicle.Where(e => e.Type == WorldEventType.Plague && e.Season >= t0 && e.Settlement == 2).Sum(e => (double)e.Deaths);
            while (!ive.Ended) Simulator.Step(a);
            cleared &= a.Settlements[1].PlagueEase == 0 && a.Settlements[1].PlagueEaseEvent == 0;
        }
        double share = plain > 0 ? 1 - eased / plain : 0;
        Console.WriteLine("    ease s1: plague deaths " + eased + " vs " + plain + " (" + (100 * share).ToString("F0") + "% spared); forecast spares " + (fcSaved / 4).ToString("F0") + " vs " + ((plain - eased) / 4).ToString("F0"));
        Check(share > w.Params.LeverEaseMax - 0.15 && share < w.Params.LeverEaseMax + 0.1, "an ease spares about its share (" + share.ToString("F2") + ")");
        Check(fcSaved > 0.5 * (plain - eased) && fcSaved < 2 * (plain - eased), "the forecast sees the coming plague and the lives spared");
        Check(cleared, "the ease is cleared when it ends");
    }

    static void Test_LeverDeposits()
    {
        var a = LeverWorld(981); var b = LeverWorld(981);
        // A settlement missing salt; reveal it (named) in one twin.
        var s = a.Settlements.First(x => x.Alive && !TradeSystem.HasDeposit(a, x, (int)Commodity.Salt));
        int k = (int)Commodity.Salt;
        var iv = PlayerSystem.Apply(a, LeverPlan(LeverKind.RevealDeposit, s.Id, commodity: k));
        var ev = LeverEvent(a, iv);
        Check(TradeSystem.HasDeposit(a, s, k) && ev.Detail == "revealed salt" && ev.Commodity == k, "salt is revealed (" + ev.Detail + ")");
        double madeA = 0, madeB = 0, soldA = 0, soldB = 0;
        for (int t = 0; t < 8; t++)
        {
            Simulator.Step(a); Simulator.Step(b);
            if (World.SeasonOfYear(a.Season - 1) == a.Params.HarvestSeason) { madeA += a.Settlements[s.Id - 1].MadeYear; madeB += b.Settlements[s.Id - 1].MadeYear; }
            foreach (var l in a.Sites[s.SiteId - 1].Links) { int ei = a.EdgeIndex(s.SiteId, l.To); soldA += a.Routes[ei].CommodityYear[k]; soldB += b.Routes[ei].CommodityYear[k]; }
        }
        Check(madeA > madeB, "its artisans work the new salt (" + madeA.ToString("F0") + " vs " + madeB.ToString("F0") + ")");
        Check(soldA > soldB, "and it trades along its links (" + soldA.ToString("F1") + " vs " + soldB.ToString("F1") + ")");

        // Exhaust: let the lever choose (the dearest it has).
        var c = a.Settlements.First(x => x.Alive && x.Population > 0 && a.Sites[x.SiteId - 1].Deposits.Any(d => d));
        var fc = PlayerSystem.Preview(a, LeverPlan(LeverKind.ExhaustDeposit, c.Id));
        var iv2 = PlayerSystem.Apply(a, LeverPlan(LeverKind.ExhaustDeposit, c.Id));
        int gone = iv2.Plan.Commodity;
        Check(gone >= 0 && !TradeSystem.HasDeposit(a, c, gone) && LeverEvent(a, iv2).Detail == "exhausted the " + Commodities.Name(gone), "a deposit is exhausted (" + LeverEvent(a, iv2).Detail + ")");
        Check(fc.Notes.Any(x => x.Contains(Commodities.Name(gone))), "the forecast names what is lost (" + string.Join("; ", fc.Notes) + ")");
        double before = c.Stock[gone];
        while (World.SeasonOfYear(a.Season) != a.Params.HarvestSeason) Simulator.Step(a);
        Simulator.Step(a);
        Check(!TradeSystem.HasDeposit(a, c, gone) && iv2.Ended, "it stays exhausted");
        Check(PlayerSystem.Preview(a, LeverPlan(LeverKind.RevealDeposit, c.Id, commodity: gone)).Notes.Count >= 2, "a reveal's forecast gives notes");
        Check(c.Stock[gone] <= before * 1.0001 + 1e-9 || c.ImportYear[gone] > 0, "the harvest brings no more of it from its own land");
    }

    static void Test_LeverSoil()
    {
        var w = LeverWorld(985);
        var p = w.Params;
        var s = w.Settlements[0];
        s.SoilQuality = 0.7; s.Land = s.LandBase * 0.7;
        var fcE = PlayerSystem.Preview(w, LeverPlan(LeverKind.EnrichSoil, 1, 1));
        var iv = PlayerSystem.Apply(w, LeverPlan(LeverKind.EnrichSoil, 1, 1));
        Near(s.SoilQuality, 0.7 + p.LeverSoilBase + p.LeverSoilPerStrength, 1e-9, "enriched by its amount");
        Check(Math.Abs(s.Land - s.LandBase * s.SoilQuality) < 1e-6 && LeverEvent(w, iv).Detail.StartsWith("soil 0.70"), "land follows, the event says so (" + LeverEvent(w, iv).Detail + ")");
        Check(fcE.Notes.Any(n => n.Contains("from the soil")) && fcE.FamineRisk <= 0, "the forecast sees richer harvests");
        PlayerSystem.Apply(w, LeverPlan(LeverKind.EnrichSoil, 1, 1));
        Check(s.SoilQuality == 1, "never above 1");
        var iv2 = PlayerSystem.Apply(w, LeverPlan(LeverKind.ExhaustSoil, 1, 1, radius: 1));
        Near(s.SoilQuality, 1 - p.LeverSoilBase - p.LeverSoilPerStrength, 1e-9, "exhausted by its amount");
        var o = w.Settlements[iv2.Settlements.First(id => id != 1) - 1];
        Check(o.SoilQuality < 1 && o.SoilQuality > s.SoilQuality, "neighbours less so");
        for (int i = 0; i < 4; i++) PlayerSystem.Apply(w, LeverPlan(LeverKind.ExhaustSoil, 1, 1));
        Check(s.SoilQuality == p.SoilFloor, "never below the floor");
        Simulator.Run(w, 8);
        Check(s.SoilQuality > p.SoilFloor && s.SoilQuality <= 1, "the soil model takes over again (recovery " + s.SoilQuality.ToString("F3") + ")");
    }

    static void Test_LeverPasses()
    {
        var w = LeverWorld(991);
        // Close the busiest link for 2 years.
        int busiest = -1; double top = 0;
        for (int i = 0; i < w.Edges.Count; i++) if (w.Routes[i].Level > top) { top = w.Routes[i].Level; busiest = i; }
        var a = Links.At(w, w.Edges[busiest].A); var b = Links.At(w, w.Edges[busiest].B);
        while (World.SeasonOfYear(w.Season) != 0) Simulator.Step(w);
        var fc = PlayerSystem.Preview(w, LeverPlan(LeverKind.ClosePass, a.Id, years: 2, other: b.Id));
        var iv = PlayerSystem.Apply(w, LeverPlan(LeverKind.ClosePass, a.Id, years: 2, other: b.Id));
        Check(iv != null && LeverEvent(w, iv).OtherParty == b.Id && fc.Notes.Count >= 2, "a pass is closed (" + string.Join("; ", fc.Notes) + ")");
        bool shut = true, closedFlag = true;
        while (w.Season <= iv.EndSeason)
        {
            Simulator.Step(w);
            if (w.Season <= iv.EndSeason) closedFlag &= !TradeSystem.Open(w, a, b) && Levers.Closed(w, b, a) && Levers.ClosedBy(w, a, b) == iv.Event;
            shut &= w.Routes[busiest].ValueYear == 0;
        }
        Check(closedFlag, "the way is closed in both directions while it lasts");
        Check(shut, "no trade or caravan passes along it for its span (busiest link, level " + top.ToString("F0") + ")");
        Check(TradeSystem.Open(w, a, b) || a.PolityId != b.PolityId, "it reopens after");
        double after = 0;
        for (int t = 0; t < 4; t++) { Simulator.Step(w); after = Math.Max(after, w.Routes[busiest].ValueYear); }
        Check(after > 0, "and trade flows again (" + after.ToString("F0") + ")");

        // Open a pass between two places sharing a neighbour.
        var (x, y) = TwoHops(w);
        int edges = w.Edges.Count;
        var sx = w.Settlements[x - 1]; var sy = w.Settlements[y - 1];
        var iv2 = PlayerSystem.Apply(w, LeverPlan(LeverKind.OpenPass, x, other: y));
        int ne = w.EdgeIndex(sx.SiteId, sy.SiteId);
        Check(iv2 != null && w.Edges.Count == edges + 1 && w.Routes.Count == w.Edges.Count && ne == edges, "a new link, appended to the edges with its route (" + ne + ")");
        Check(Links.Neighbours(w, sx).Any(n => n.s.Id == y) && Links.Neighbours(w, sy).Any(n => n.s.Id == x), "each end sees the other as a neighbour");
        bool sorted = w.Sites.All(site => site.Links.Zip(site.Links.Skip(1), (l1, l2) => l1.To < l2.To).All(v => v));
        Check(sorted, "site links stay sorted");
        double carried = 0;
        for (int t = 0; t < 12; t++) { Simulator.Step(w); carried = Math.Max(carried, w.Routes[ne].ValueYear); }
        Check(carried > 0, "the new pass carries trade (" + carried.ToString("F0") + ")");
        Check(!Levers.Valid(w, LeverPlan(LeverKind.OpenPass, x, other: y), out _), "and stays open");
    }

    static void Test_LeverInteractions()
    {
        // Drought and good years on one place: shifts add (they cancel at equal strength), order doesn't matter.
        double[] climate = new double[2]; ulong[] cite = new ulong[2]; double[] after = new double[2];
        for (int order = 0; order < 2; order++)
        {
            var w = LeverWorld(995);
            while (World.SeasonOfYear(w.Season) != 0) Simulator.Step(w);
            var d = LeverPlan(LeverKind.Drought, 1, 1, 1); var b = LeverPlan(LeverKind.Bounty, 1, 1, 2);
            Intervention ivD, ivB;
            if (order == 0) { ivD = PlayerSystem.Apply(w, d); ivB = PlayerSystem.Apply(w, b); }
            else { ivB = PlayerSystem.Apply(w, b); ivD = PlayerSystem.Apply(w, d); }
            Simulator.Step(w);
            var s = w.Settlements[0];
            climate[order] = s.PlayerClimate; cite[order] = s.PlayerClimateEvent;
            while (!ivD.Ended) Simulator.Step(w);
            while (World.SeasonOfYear(w.Season) != 1) Simulator.Step(w);
            after[order] = s.PlayerClimate;
            Check(s.PlayerClimateEvent == ivB.Event, "once the drought is over the good years own the hook");
            while (!ivB.Ended) Simulator.Step(w);
            Check(s.PlayerClimate == 0 && s.PlayerClimateEvent == 0, "and when they end too, nothing is left");
        }
        Check(climate[0] == 0 && climate[1] == 0 && cite[0] == 0, "equal drought and good years cancel, citing neither");
        Check(after[0] > 0 && after[0] == after[1], "the order they came in doesn't matter");

        // Two droughts reaching one place add, within the cap.
        var w2 = LeverWorld(996);
        while (World.SeasonOfYear(w2.Season) != 0) Simulator.Step(w2);
        var s1 = w2.Settlements[0];
        var (o, _) = Links.Neighbours(w2, s1).First();
        PlayerSystem.Apply(w2, LeverPlan(LeverKind.Drought, 1, 1, 1));
        var ivO = PlayerSystem.Apply(w2, LeverPlan(LeverKind.Drought, o.Id, 0.5, 1, 1));
        Simulator.Step(w2);
        var p = w2.Params;
        double one = p.LeverClimateBase + p.LeverClimatePerStrength, two = (p.LeverClimateBase + 0.5 * p.LeverClimatePerStrength) * p.LeverRingFalloff;
        Near(s1.PlayerClimate, -Math.Min(p.LeverClimateCap, one + two), 1e-9, "two droughts reaching one place add, within the cap");
        // A plague on a place under an ease: eased at once.
        var w3 = LeverWorld(997);
        PlayerSystem.Apply(w3, LeverPlan(LeverKind.EasePlague, 5, 1, 2));
        PlayerSystem.Apply(w3, LeverPlan(LeverKind.Plague, 5, 1));
        Check(w3.Settlements[4].PlagueEase > 0.7, "an ease set at once meets a plague sent after it");
    }

    static void Test_LeverDeterminism()
    {
        Func<World> run = () =>
        {
            var w = LeverWorld(1001, 10);
            var (a, b) = LeverLinked(w);
            PlayerSystem.Apply(w, LeverPlan(LeverKind.Drought, 2, 0.8, 2, 1));
            PlayerSystem.Apply(w, LeverPlan(LeverKind.Flood, 3, 0.7, radius: 1));
            PlayerSystem.Apply(w, LeverPlan(LeverKind.Plague, 4, 0.6, radius: 1));
            PlayerSystem.Apply(w, LeverPlan(LeverKind.ClosePass, a, years: 1, other: b));
            var (x, y) = TwoHops(w);
            PlayerSystem.Apply(w, LeverPlan(LeverKind.OpenPass, x, other: y));
            Simulator.Run(w, 20);
            PlayerSystem.Apply(w, LeverPlan(LeverKind.HarshWinter, 1, 1, 1, 2));
            PlayerSystem.Apply(w, LeverPlan(LeverKind.RevealDeposit, 5));
            Simulator.Run(w, 20);
            return w;
        };
        var w1 = run(); var w2 = run();
        Check(w1.StateHash() == w2.StateHash() && w1.Chronicle.Count == w2.Chronicle.Count, "same plans, same seed: the same world (" + w1.StateHash().ToString("x16") + ")");
        var plain = LeverWorld(1001, 10); Simulator.Run(plain, 40);
        Check(plain.StateHash() != w1.StateHash(), "and interventions change it");

        // No interventions: asking (Valid, Preview, Closed) changes nothing.
        var q = LeverWorld(1002, 10); var r = LeverWorld(1002, 10);
        for (int t = 0; t < 12; t++)
        {
            foreach (LeverKind k in Enum.GetValues(typeof(LeverKind)))
            {
                if (PlayerSystem.Def(k).Category == LeverCategory.People) continue;
                var plan = PlayerSystem.Def(k).Target == LeverTarget.Link ? LeverPlan(k, 1, other: 2) : LeverPlan(k, 1 + t % q.Settlements.Count, 0.7, 2, 1);
                Levers.Valid(q, plan, out _);
                PlayerSystem.Preview(q, plan);
            }
            Check(!Levers.Closed(q, q.Settlements[0], q.Settlements[1]), "nothing is closed");
            Simulator.Step(q); Simulator.Step(r);
        }
        Check(q.StateHash() == r.StateHash() && q.Chronicle.Count == r.Chronicle.Count, "forecasts and checks leave the world unchanged");
        Check(q.Settlements.All(s => s.PlayerClimate == 0 && s.PlayerHazard == 0 && s.PlagueEase == 0), "no hooks without interventions");
    }
}
