using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

// Trade (M11, DESIGN 6.22): commodities and markets, merchants and their houses, market towns, tolls, monopolies,
// pacts and embargoes, shortages and wars over trade. Routes, caravans, bandits and seasons are in RouteTests.cs.
public static partial class Program
{
    static void TradeTests()
    {
        Run("Trade: deposits, prices and metal and salt supply", Test_TradeSupply);
        Run("Trade: exchange moves commodities from cheap to dear, paid in goods", Test_TradeExchange);
        Run("Trade: merchants, markets, houses, accords, tolls and shortages over 250 years", Test_LoopTrade);
    }

    static void Test_TradeSupply()
    {
        var w = SmallWorld(31, 12);
        while (w.Season < 0) Simulator.Step(w);
        int deposits = w.Sites.Sum(s => s.Deposits.Count(d => d));
        Check(deposits > 0, "sites have deposits (" + deposits + ")");
        var s0 = w.Settlements[0];
        long pop = s0.Population;
        s0.Wanted[(int)Commodity.Salt] = 1;
        s0.Stock[(int)Commodity.Salt] = 0.1 * TradeSystem.Need(w, s0, (int)Commodity.Salt, pop);
        double dear = TradeSystem.Price(w, s0, (int)Commodity.Salt, pop);
        s0.Stock[(int)Commodity.Salt] = 3 * TradeSystem.Need(w, s0, (int)Commodity.Salt, pop);
        double cheap = TradeSystem.Price(w, s0, (int)Commodity.Salt, pop);
        Check(dear > cheap, "scarce salt is dear (" + dear.ToString("F2") + " vs " + cheap.ToString("F2") + ")");

        TechSystem.Ensure(s0);
        s0.Techs[Techs.Pottery] = true; s0.Techs[Techs.Bronze] = true;
        s0.Supply[(int)Commodity.Copper] = 1; s0.Supply[(int)Commodity.Tin] = 1; s0.Supply[(int)Commodity.Salt] = 1;
        TechSystem.Recompute(s0, w.Params);
        double craftFull = s0.TechCraft, spoilFull = s0.TechSpoilage;
        s0.Supply[(int)Commodity.Tin] = 0; s0.Supply[(int)Commodity.Salt] = 0;
        TechSystem.Recompute(s0, w.Params);
        Check(s0.TechCraft < craftFull && s0.TechCraft > 1.1, "bronze needs tin: without it bronze works only in part (" + s0.TechCraft.ToString("F3") + " vs " + craftFull.ToString("F3") + ")");
        Check(s0.TechSpoilage > spoilFull, "salt keeps food: without it more spoils");
        TechSystem.Recompute(s0);
        Check(Math.Abs(s0.TechCraft - craftFull) < 1e-12, "without params (no trade) techniques work in full");
    }

    static void Test_TradeExchange()
    {
        var w = SmallWorld(32, 6);
        while (w.Season < 0) Simulator.Step(w);
        var a = w.Settlements[0]; var b = w.Settlements[1];
        long pa = a.Population, pb = b.Population;
        int k = (int)Commodity.Salt;
        a.Stock[k] = 5 * TradeSystem.Need(w, a, k, pa); b.Stock[k] = 0;
        b.Goods = Math.Max(b.Goods, 1000);
        double goodsA = a.Goods, goodsB = b.Goods, stockA = a.Stock[k], incomeA = a.MerchantIncomeYear, incomeB = b.MerchantIncomeYear;
        double v = TradeSystem.Exchange(w, a, b, 1, 0.9, 0, pa, pb);
        Check(v > 0 && a.Stock[k] < stockA && b.Stock[k] > 0, "salt moves from where it is plentiful to where there is none");
        Near(b.Stock[k], 0.9 * (stockA - a.Stock[k]), 1e-6, "what arrives is what was sent, less the share lost on the way");
        Check(b.Goods < goodsB && a.Goods > goodsA, "the buyer pays in goods");
        Check(a.MerchantIncomeYear + b.MerchantIncomeYear > incomeA + incomeB, "merchants keep a cut");
        double paid = goodsB - b.Goods, got = a.Goods - goodsA;
        Near(got, paid, 1e-6 * Math.Max(1, paid), "the payment is conserved: what the buyer paid (less its own merchants' cut) the seller and its merchants got (no tolls here)");
    }

    static World _tradeWorld;
    static World TradeWorld()
    {
        if (_tradeWorld != null) return _tradeWorld;
        var w = SmallWorld(94, 24, p => { p.UniteStanding = 0.3; p.UniteRate = 0.3; p.JoinRate = 0.03; p.MarketThreshold = 2.0; p.PactRate = 0.1; p.EmbargoRate = 0.3; });
        Simulator.Run(w, 4 * 250);
        return _tradeWorld = w;
    }

    static void Test_LoopTrade()
    {
        var w = TradeWorld();
        var ev = w.Chronicle.Where(e => e.Season >= 0).ToList();
        int Count(WorldEventType t) => ev.Count(e => e.Type == t);
        var live = w.Settlements.Where(s => s.Alive && s.Population > 0).ToList();
        double merch = live.Average(s => s.MerchantShare);
        Console.WriteLine("  trade after 250 years: merchants " + merch.ToString("P1") + ", " + Count(WorldEventType.MarketTown) + " market towns founded (" + live.Count(s => s.Market) + " now), "
            + Count(WorldEventType.Merchant) + " merchants, " + Count(WorldEventType.TradePact) + " pact events, " + Count(WorldEventType.Embargo) + " embargo events, "
            + Count(WorldEventType.Shortage) + " shortages, " + w.Wars.Count(x => x.Cause == "trade") + " trade wars, state hash " + w.StateHash().ToString("x16"));
        Check(merch > 0.005, "settlements have merchants");
        Check(live.All(s => s.Supply.All(x => x >= 0 && x <= 1 + 1e-9)) && live.All(s => s.Stock.All(x => x >= 0)), "supplies within 0..1 and stocks never negative");

        var markets = ev.Where(e => e.Type == WorldEventType.MarketTown).ToList();
        Check(markets.Count > 0, "market towns arise");
        Check(live.Where(s => s.Market).All(s => s.MarketEvent != 0 && s.MarketScore >= w.Params.MarketKeep * w.Params.MarketFloor), "every market town has its event and real trade");

        var merchants = w.Characters.Where(c => c.Role == CharacterRole.Merchant).ToList();
        Check(merchants.Count > 0, "merchants rise as notables");
        Check(ev.Where(e => e.Type == WorldEventType.Merchant).All(e => e.Causes.Count > 0 && w.Chronicle.First(x => x.Id == e.Causes[0]).Type == WorldEventType.MarketTown), "merchants rise in market towns, citing the market");
        Check(merchants.All(c => c.HouseId >= 0), "every merchant belongs to a house");
        Check(w.Settlements.All(s => s.Notables.Count(c => c.Alive && c.Role == CharacterRole.Merchant) <= 1), "one merchant notable per town at a time");

        var pacts = ev.Where(e => e.Type == WorldEventType.TradePact && e.Detail != "pact broken by war").ToList();
        Check(pacts.Count > 0, "polities sign trade pacts");
        foreach (var kv in w.Accords)
        {
            var pa = w.Polities[(int)(kv.Key / 1_000_000) - 1]; var pb = w.Polities[(int)(kv.Key % 1_000_000) - 1];
            Check(!(pa.AtWar > 0 && pa.AtWar == pb.AtWar), "no accord stands between polities at war with each other");
            Check(!pa.Ended && !pb.Ended, "accords are between standing polities");
        }
        // Embargoes are rare; any of a few worlds will do (event ids, and so promotions, shift with every new kind of event).
        bool embargo = ev.Any(e => e.Type == WorldEventType.Embargo);
        for (ulong seed = 95; !embargo && seed <= 97; seed++)
        {
            var o = SmallWorld(seed, 24, p => { p.UniteStanding = 0.3; p.UniteRate = 0.3; p.JoinRate = 0.03; p.MarketThreshold = 2.0; p.PactRate = 0.1; p.EmbargoRate = 0.3; });
            Simulator.Run(o, 4 * 250);
            embargo = o.Chronicle.Any(e => e.Type == WorldEventType.Embargo);
        }
        Check(embargo, "polities impose embargoes");
        var emb = w.Accords.FirstOrDefault(kv => kv.Value.Embargo);
        if (emb.Value != null)
        {
            int ia = (int)(emb.Key / 1_000_000), ib = (int)(emb.Key % 1_000_000);
            var sa = w.Settlements.First(s => s.PolityId == ia); var sb = w.Settlements.First(s => s.PolityId == ib);
            Check(!TradeSystem.Open(w, sa, sb), "an embargo closes the border to trade");
        }
        Check(ev.Any(e => e.Type == WorldEventType.Law && e.Detail == "adopted tolls"), "some polity adopts tolls");

        var shortages = ev.Where(e => e.Type == WorldEventType.Shortage).ToList();
        Check(shortages.Count > 0, "shortages happen");
        Check(shortages.All(e => e.Commodity >= 0 && e.Commodity < (int)Commodity.Luxury), "shortages name a needed commodity");
        Check(shortages.Any(e => e.Causes.Count > 0), "some shortages cite why their supply stopped");

        foreach (var war in w.Wars.Where(x => x.Cause == "trade"))
            Check(w.Chronicle.First(e => e.Id == war.StartEvent).Detail == "trade", "a trade war's declaration says so");

        // Every trade event reads as a sentence with names, not ids.
        var x = new StoryIndex(w);
        var types = new[] { WorldEventType.MarketTown, WorldEventType.MarketLost, WorldEventType.Merchant, WorldEventType.TradePact, WorldEventType.Embargo, WorldEventType.Shortage };
        bool named = ev.Where(e => types.Contains(e.Type)).All(e => { var t = EventText.Sentence(x, e); return t.Length > 10 && !t.Contains("settlement ") && !t.Contains("polity "); });
        Check(named, "trade events read as sentences with names");

        var again = SmallWorld(94, 24, p => { p.UniteStanding = 0.3; p.UniteRate = 0.3; p.JoinRate = 0.03; p.MarketThreshold = 2.0; p.PactRate = 0.1; p.EmbargoRate = 0.3; });
        Simulator.Run(again, 4 * 250);
        Check(again.StateHash() == w.StateHash(), "trade is deterministic");
    }
}
