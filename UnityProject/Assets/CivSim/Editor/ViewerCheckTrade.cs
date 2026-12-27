using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using CivSim.Viewer;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace CivSim.Editor
{
    /// <summary>
    /// The viewer check's seventh pass: trade (M11). Everything is compared with Core's state as it is, so the checks
    /// hold whether Core's trade parts are still stubs (no roads, danger, markets, accords or merchant notables) or
    /// filled in: Core's trade bookkeeping, the Trade and Resources map modes (trade lines, roads, danger lines, pact
    /// and embargo markers, market coins, deposit dots, disc colours, legends), every settlement's Trade section and
    /// its links, the Trade tab and its clicks, merchants among the notables, the trade history series (each sample
    /// is also checked as it is taken, in SampleMismatch) and hover text; and none of it changes the state hash.
    /// </summary>
    public static partial class ViewerCheck
    {
        static string T1(double v) { return v.ToString("#,0.0", Inv); }
        static string T2(double v) { return v.ToString("0.00", Inv); }
        static string TP(double v) { return (v * 100).ToString("0", Inv) + "%"; }
        static string TP1(double v) { return (v * 100).ToString("0.0", Inv) + "%"; }
        static string TGoods(int k) { return k >= 0 && k < Commodities.Count ? Commodities.All[k].Name : "food and goods"; }
        static bool SameF(float a, float b) { return a == b || (float.IsNaN(a) && float.IsNaN(b)); }

        /// <summary>The trade part of a history sample against the world when it was taken.</summary>
        static string TradeSampleMismatch(World w, HistoryRecorder h)
        {
            int i = h.Count - 1;
            float value = (float)w.Routes.Sum(r => r.ValueYear);
            if (h.TradeValue.Count != h.Count || h.TradeValue[i] != value) return "trade value " + (h.TradeValue.Count > i ? h.TradeValue[i] : float.NaN) + " vs " + value;
            int roads = w.Routes.Count(r => r.Road);
            if (h.Roads[i] != roads) return "roads " + h.Roads[i] + " vs " + roads;
            int markets = w.Settlements.Count(s => s.Alive && s.Market);
            if (h.MarketTowns[i] != markets) return "market towns " + h.MarketTowns[i] + " vs " + markets;
            float salt = MeanWantedSupply(w, new[] { 0 }), metal = MeanWantedSupply(w, new[] { 1, 2, 3 });
            if (!SameF(h.SaltSupply[i], salt)) return "salt supply " + h.SaltSupply[i] + " vs " + salt;
            if (!SameF(h.MetalSupply[i], metal)) return "metal supply " + h.MetalSupply[i] + " vs " + metal;
            foreach (var s in w.Settlements)
            {
                if (!h.SettlementMarket.TryGetValue(s.Id, out var m) || m.Count != h.Count) return Names.Settlement(w, s.Id) + " market not recorded";
                if (m[i] != (s.Alive && s.Market ? 1f : 0f)) return Names.Settlement(w, s.Id) + " market";
            }
            return null;
        }

        static float MeanWantedSupply(World w, int[] ks) { return (float)MeanWantedSupplyD(w, ks); }

        static double MeanWantedSupplyD(World w, int[] ks)
        {
            int n = 0; double sum = 0;
            foreach (var s in w.Settlements.Where(s => s.Alive))
                foreach (int k in ks) if (s.Wanted[k] > 0) { n++; sum += s.Supply[k]; }
            return n > 0 ? sum / n : double.NaN;
        }

        /// <summary>The edge between two sites by a scan of w.Edges (independent of World.EdgeIndex), or -1.</summary>
        static int FindEdge(World w, int a, int b)
        {
            for (int i = 0; i < w.Edges.Count; i++) if ((w.Edges[i].A == a && w.Edges[i].B == b) || (w.Edges[i].A == b && w.Edges[i].B == a)) return i;
            return -1;
        }

        static int TradeStandingOf(World w, Settlement s) { return s != null && s.Alive && s.PolityId > 0 && !w.Polities[s.PolityId - 1].Ended ? s.PolityId : 0; }

        /// <summary>1 pact, 2 embargo, 0 none: live ends in two standing polities with an entry in World.Accords.</summary>
        static int ExpectedAccord(World w, Edge e)
        {
            var a = Links.At(w, e.A); var b = Links.At(w, e.B);
            int pa = TradeStandingOf(w, a), pb = TradeStandingOf(w, b);
            if (pa == 0 || pb == 0 || pa == pb) return 0;
            long key = (long)Math.Min(pa, pb) * 1_000_000 + Math.Max(pa, pb);
            return w.Accords.TryGetValue(key, out var acc) ? (acc.Embargo ? 2 : 1) : 0;
        }

        static void CheckTrade(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            var map = app.Map;
            ulong hashBefore = w.StateHash();
            int nk = Commodities.Count;
            var live = w.Settlements.Where(s => s.Alive).ToList();

            // Core's trade bookkeeping: one route per edge, arrays everywhere, EdgeIndex, accord keys, suppliers.
            int bad = 0;
            string firstBad = null;
            Action<string> fail = why => { bad++; firstBad = firstBad ?? why; };
            if (w.Routes.Count != w.Edges.Count) fail("routes " + w.Routes.Count + " vs edges " + w.Edges.Count);
            foreach (var site in w.Sites) if (site.Deposits == null || site.Deposits.Length != nk) fail("site " + site.Id + " deposits");
            foreach (var s in w.Settlements)
                if (s.Stock == null || s.Supply == null || s.Wanted == null || s.Price == null || s.LastSupplier == null || s.Stock.Length != nk || s.LastSupplier.Length != nk)
                    fail(Names.Settlement(w, s.Id) + " trade arrays");
                else
                    for (int k = 0; k < nk; k++)
                        if (s.LastSupplier[k] < 0 || s.LastSupplier[k] > w.Settlements.Count || s.LastSupplier[k] == s.Id) fail(Names.Settlement(w, s.Id) + " supplier " + s.LastSupplier[k]);
            for (int i = 0; i < w.Edges.Count; i++)
                if (w.EdgeIndex(w.Edges[i].A, w.Edges[i].B) != i || w.EdgeIndex(w.Edges[i].B, w.Edges[i].A) != i) fail("EdgeIndex of edge " + i);
            foreach (var kv in w.Accords)
            {
                int lo = (int)(kv.Key / 1_000_000), hi = (int)(kv.Key % 1_000_000);
                if (lo <= 0 || hi <= lo || hi > w.Polities.Count || TradeSystem.Key(hi, lo) != kv.Key) fail("accord key " + kv.Key);
            }
            int deposits = w.Sites.Sum(site => site.Deposits != null ? site.Deposits.Count(d => d) : 0);
            int busy = w.Routes.Count(r => r.Level > 0), roads = w.Routes.Count(r => r.Road), dangerous = w.Routes.Count(r => r.Danger > 0);
            int markets = live.Count(s => s.Market), merchants = w.Characters.Count(c => c.Role == CharacterRole.Merchant);
            int suppliers = live.Sum(s => s.LastSupplier.Count(x => x > 0));
            Check(bad == 0 && deposits > 0 && busy > 0, "trade bookkeeping: " + w.Routes.Count + " routes for " + w.Edges.Count + " links (" + busy + " with trade, " + roads + " roads, "
                + dangerous + " with danger), " + deposits + " deposits on " + w.Sites.Count + " sites, " + markets + " market towns, " + w.Accords.Count + " accords, " + merchants
                + " merchant notables, " + suppliers + " supplier links last year; EdgeIndex, accord keys and suppliers consistent" + (firstBad != null ? "; " + bad + " wrong, first " + firstBad : ""));

            // Trade map mode.
            ui.SetMapMode(MapView.MapMode.Trade);
            CheckMap(app, "in Trade mode");
            double max = w.Routes.Count > 0 ? w.Routes.Max(r => r.Level) : 0;
            int lines = 0, roadsShown = 0, dangers = 0, pacts = 0, embargoes = 0, wrong = 0;
            string firstWrong = null;
            Action<string> miss = why => { wrong++; firstWrong = firstWrong ?? why; };
            for (int i = 0; i < w.Edges.Count; i++)
            {
                var r = w.Routes[i];
                double t = max > 0 && r.Level > 0 ? Math.Min(1, r.Level / max) : 0;
                bool line = !r.Road && t >= MapView.TradeShownMin;
                if (map.TradeLineShown(i) != line) miss("edge " + i + " trade line " + map.TradeLineShown(i) + " vs " + line);
                else if (line)
                {
                    lines++;
                    float width = MapView.TradeMinWidth + MapView.TradeWidthScale * (float)t;
                    if (Mathf.Abs(map.TradeLineWidth(i) - width) > 1e-4f) miss("edge " + i + " trade width " + map.TradeLineWidth(i) + " vs " + width);
                }
                if (map.RoadShown(i) != r.Road) miss("edge " + i + " road " + map.RoadShown(i) + " vs " + r.Road);
                else if (r.Road)
                {
                    roadsShown++;
                    var want = r.Goods >= 0 && r.Goods < nk ? MapView.CommodityColor(r.Goods) : MapView.StaplesColor;
                    float width = MapView.RoadMinWidth + MapView.RoadWidthScale * (float)t;
                    if (map.RoadColor(i) != want || Mathf.Abs(map.RoadWidth(i) - width) > 1e-4f) miss("edge " + i + " road colour or width");
                }
                bool danger = r.Danger >= MapView.DangerShownMin;
                if (map.DangerShown(i) != danger) miss("edge " + i + " danger " + map.DangerShown(i) + " vs " + r.Danger);
                else if (danger)
                {
                    dangers++;
                    if (map.DangerDashCount(i) != MapView.DangerDashes || Mathf.Abs(map.DangerWidth(i) - (MapView.DangerMinWidth + MapView.DangerWidthScale * Mathf.Clamp01((float)r.Danger))) > 1e-4f)
                        miss("edge " + i + " danger line");
                }
                int kind = ExpectedAccord(w, w.Edges[i]);
                if (map.PactShown(i) != (kind == 1) || map.EmbargoShown(i) != (kind == 2)) miss("edge " + i + " accord marker vs " + kind);
                if (kind == 1) pacts++; else if (kind == 2) embargoes++;
                if (map.RivalryLineShown(i)) miss("edge " + i + " rivalry shown in Trade mode");
            }
            int marketsShown = 0, dots = 0;
            for (int i = 0; i < w.Sites.Count; i++)
            {
                var s = MapView.SettlementAt(w, w.Sites[i]);
                bool market = s != null && s.Market;
                if (map.MarketShown(i) != market) miss("site " + (i + 1) + " market coin");
                if (market) marketsShown++;
                var want = Enumerable.Range(0, nk).Where(k => w.Sites[i].Deposits[k]).ToList();
                var shown = map.DepositDotsShown(i);
                if (!shown.SequenceEqual(want)) miss("site " + (i + 1) + " deposits " + string.Join(",", shown) + " vs " + string.Join(",", want));
                foreach (int k in shown) if (map.DepositDotColor(i, k) != MapView.CommodityColor(k)) miss("site " + (i + 1) + " deposit colour " + k);
                dots += shown.Count;
            }
            Check(wrong == 0 && lines + roadsShown > 0 && dots == deposits, "Trade map: " + lines + " trade lines (width by level against the busiest link's), " + roadsShown + " roads in their commodity's colour, "
                + dangers + " danger lines, " + pacts + " pact and " + embargoes + " embargo markers on border links, " + marketsShown + " market coins, " + dots + " deposit dots; rivalries hidden"
                + (firstWrong != null ? "; " + wrong + " wrong, first " + firstWrong : ""));

            var legend = ui.LegendItemTexts.ToList();
            int pactN = w.Accords.Values.Count(a => !a.Embargo), embN = w.Accords.Count - pactN;
            var wantLegend = Enumerable.Range(0, nk).Select(k => Commodities.All[k].Name + " (" + w.Sites.Count(site => site.Deposits[k]) + ")").ToList();
            bool legendOk = ui.LegendText.StartsWith("colour = merchants' share") && wantLegend.All(legend.Contains)
                && legend.Contains("road, in its main commodity's colour (" + roads + ")") && legend.Contains("market town (" + markets + ")")
                && legend.Contains("dangerous link (" + w.Routes.Count(r => r.Danger >= MapView.DangerShownMin) + ")")
                && legend.Contains("trade pact (" + pactN + ")") && legend.Contains("embargo (" + embN + ")");
            Check(legendOk, "Trade legend: " + string.Join(", ", legend));

            ui.SetMapMode(MapView.MapMode.State);
            bool hidden = Enumerable.Range(0, w.Edges.Count).All(i => !map.TradeLineShown(i) && !map.RoadShown(i) && !map.DangerShown(i) && !map.PactShown(i) && !map.EmbargoShown(i))
                && Enumerable.Range(0, w.Sites.Count).All(i => !map.MarketShown(i) && map.DepositDotsShown(i).Count == 0);
            Check(hidden, "State mode hides every trade layer");

            // Resources mode: shortfall against supply and wants, legend bands and mean supplies.
            ui.SetMapMode(MapView.MapMode.Resources);
            CheckMap(app, "in Resources mode");
            int sfWrong = 0, wanting = 0;
            var bands = new int[ViewerUI.ShortfallBands.Length - 1];
            foreach (var s in live)
            {
                double want = 0, sh = 0;
                for (int k = 0; k < nk; k++) if (s.Wanted[k] > 0) { want += s.Wanted[k]; sh += s.Wanted[k] * (1 - Math.Max(0, Math.Min(1, s.Supply[k]))); }
                double f = want > 0 ? sh / want : -1;
                if (Math.Abs(MapView.Shortfall(s) - f) > 1e-12) sfWrong++;
                if (f < 0) continue;
                wanting++;
                for (int b = 0; b < bands.Length; b++) if (f >= ViewerUI.ShortfallBands[b] && (f < ViewerUI.ShortfallBands[b + 1] || b == bands.Length - 1)) { bands[b]++; break; }
            }
            legend = ui.LegendItemTexts.ToList();
            bool bandsOk = Enumerable.Range(0, bands.Length).All(b => legend.Contains(TP(ViewerUI.ShortfallBands[b]) + "-" + TP(ViewerUI.ShortfallBands[b + 1]) + " (" + bands[b] + ")"));
            bool supOk = Enumerable.Range(0, nk).All(k => { double m = MeanWantedSupplyD(w, new[] { k }); return legend.Contains(Commodities.All[k].Name + " " + (double.IsNaN(m) ? "-" : TP(m))); });
            Check(sfWrong == 0 && bandsOk && supOk && ui.LegendText.StartsWith("colour = shortfall"), "Resources map: " + wanting + " settlements with wants coloured by shortfall (bands "
                + string.Join("/", bands) + "), " + sfWrong + " shortfalls differ; legend " + string.Join(", ", legend));
            ui.SetMapMode(MapView.MapMode.State);

            CheckTradeSections(app, ui, live);
            CheckTradeTab(app, ui, live);
            CheckTradeHistory(app, ui);

            // Merchants among the notables, and hover text.
            var mer = w.Characters.FirstOrDefault(c => c.Role == CharacterRole.Merchant && c.Alive && c.Settlement > 0 && w.Settlements[c.Settlement - 1].Notables.Contains(c));
            if (mer != null)
            {
                var at = w.Settlements[mer.Settlement - 1];
                app.Select(at.Id);
                CheckNotableRoles(app, ui, at);
                Check(ui.NotableGroupTexts.Any(t => t.StartsWith("Merchants (")), "merchants grouped under 'Merchants' in " + Names.Settlement(w, at.Id) + "'s notables");
            }
            else Check(ViewerUI.RoleGroup(CharacterRole.Merchant) == "Merchants", "no merchant notable living yet; the Merchants group heading is ready");
            int hoverWrong = live.Count(s => ui.HoverText(s.Id).Contains(", market town") != s.Market);
            Check(hoverWrong == 0, "hover text names market towns (" + markets + "), " + hoverWrong + " wrong");

            Check(w.StateHash() == hashBefore, "trade views leave the world's state hash unchanged (" + hashBefore.ToString("x16") + ")");
            app.Select(0);
            ui.SelectTab(ViewerUI.Tab.Chronicle);
            ui.CloseWhy();
            ui.ShowCharacter(-1);
        }

        static string ExpectCommodityRow(World w, Settlement s, int k)
        {
            string t = Commodities.All[k].Name + ": stock " + T1(s.Stock[k]) + ", supply " + TP(s.Supply[k]) + ", price " + T2(s.Price[k]) + ", wanted " + TP(s.Wanted[k]);
            if (w.Sites[s.SiteId - 1].Deposits[k]) t += ", deposit here";
            if (s.LastSupplier[k] > 0) t += "; main supplier last year " + Names.Settlement(w, s.LastSupplier[k]);
            return t;
        }

        static void CheckTradeSections(ViewerApp app, ViewerUI ui, List<Settlement> live)
        {
            var w = app.World;
            int wrong = 0, links = 0, supplied = 0, marketEvents = 0, contacts = 0;
            string first = null;
            Action<string> miss = why => { wrong++; first = first ?? why; };
            Settlement withSupplier = null, withMarketEvent = null;
            foreach (var s in live)
            {
                app.Select(s.Id);
                string text = ui.SettlementTradeText;
                var dep = Enumerable.Range(0, Commodities.Count).Where(k => w.Sites[s.SiteId - 1].Deposits[k]).Select(k => Commodities.All[k].Name).ToList();
                string marketLine = s.Market ? "Market town since " + (s.MarketSince < 0 ? "before memory" : "year " + World.YearOf(s.MarketSince)) + ", market score " + T2(s.MarketScore) : "Not a market town (market score " + T2(s.MarketScore) + ")";
                if (!text.StartsWith("Merchants " + TP1(s.MerchantShare) + " of labor (target " + TP1(s.MerchantTarget) + "), income " + T1(s.MerchantIncome) + " goods a year")
                    || !text.Contains(marketLine) || !text.Contains("Inequality " + T2(s.Inequality)) || !text.Contains("Commodity trade this year " + T1(s.CommodityTradeYear))
                    || !text.EndsWith("Deposits here: " + (dep.Count > 0 ? string.Join(", ", dep) : "none")))
                    miss(Names.Settlement(w, s.Id) + " summary: " + text.Replace("\n", " | "));
                var rows = ui.SettlementCommodityTexts.ToList();
                for (int k = 0; k < Commodities.Count; k++)
                    if (rows.Count != Commodities.Count || rows[k] != ExpectCommodityRow(w, s, k)) { miss(Names.Settlement(w, s.Id) + " " + Commodities.All[k].Name + ": '" + (rows.Count > k ? rows[k] : "") + "'"); break; }
                if (!ui.SettlementSupplierIds.SequenceEqual(s.LastSupplier)) miss(Names.Settlement(w, s.Id) + " suppliers");
                supplied += s.LastSupplier.Count(x => x > 0);
                if (withSupplier == null && s.LastSupplier.Any(x => x > 0)) withSupplier = s;

                // Links: live neighbours in site-link order, the edge by scan, and the row's facts.
                var nb = new List<(int id, int edge)>();
                foreach (var l in w.Sites[s.SiteId - 1].Links)
                {
                    var o = Links.At(w, l.To);
                    if (o != null && o.Alive) nb.Add((o.Id, FindEdge(w, s.SiteId, l.To)));
                }
                if (!ui.SettlementLinkIds.SequenceEqual(nb.Select(x => x.id)) || !ui.SettlementLinkEdges.SequenceEqual(nb.Select(x => x.edge))) miss(Names.Settlement(w, s.Id) + " links");
                else
                {
                    var lt = ui.SettlementLinkTexts.ToList();
                    for (int i = 0; i < nb.Count; i++)
                    {
                        var r = w.Routes[nb[i].edge];
                        var o = w.Settlements[nb[i].id - 1];
                        string row = lt[i];
                        bool okRow = row.StartsWith(Names.Settlement(w, o.Id) + ": " + T1(r.ValueYear) + " this year, level " + T1(r.Level))
                            && row.Contains(", road since year ") == r.Road && (!r.Road || row.Contains("carrying " + TGoods(r.Goods)))
                            && row.Contains(", danger ") == (r.Danger > 0) && row.Contains("closed (war or embargo)") == !TradeSystem.Open(w, s, o);
                        if (!okRow) { miss(Names.Settlement(w, s.Id) + " link row '" + row + "'"); break; }
                    }
                    links += nb.Count;
                }
                string ct = s.Contacts.Count == 0 ? "Contacts this year: none"
                    : "Contacts this year: " + string.Join(", ", s.Contacts.Take(ViewerUI.ContactsShown).Select(c => Names.Settlement(w, c.from) + " " + TP(c.strength)))
                      + (s.Contacts.Count > ViewerUI.ContactsShown ? " and " + (s.Contacts.Count - ViewerUI.ContactsShown) + " more" : "");
                if (ui.SettlementContactsText != ct) miss(Names.Settlement(w, s.Id) + " contacts '" + ui.SettlementContactsText + "'");
                contacts += s.Contacts.Count;
                ulong me = s.Market && s.MarketEvent != 0 && w.Chronicle.Any(e => e.Id == s.MarketEvent) ? s.MarketEvent : 0;
                if (ui.MarketEventShown != me) miss(Names.Settlement(w, s.Id) + " market event " + ui.MarketEventShown + " vs " + me);
                if (me != 0) { marketEvents++; if (withMarketEvent == null) withMarketEvent = s; }
            }
            Check(wrong == 0, "Trade section of all " + live.Count + " live settlements: merchants, market town, inequality, deposits, " + Commodities.Count + " commodity rows each ("
                + supplied + " with a supplier), " + links + " links with value, level, road, danger and closure, " + contacts + " contacts, " + marketEvents + " market-town events"
                + (first != null ? "; " + wrong + " wrong, first " + first : ""));

            // Clicks: a supplier selects it, a link selects the neighbour, the market event opens Why?.
            if (withSupplier != null)
            {
                app.Select(withSupplier.Id);
                int k = Array.FindIndex(withSupplier.LastSupplier, x => x > 0);
                int sup = withSupplier.LastSupplier[k];
                ui.ClickTradeSupplier(k);
                Check(app.SelectedSettlement == sup, "clicking " + Names.Settlement(w, withSupplier.Id) + "'s " + Commodities.All[k].Name + " row selects its main supplier " + Names.Settlement(w, sup));
            }
            else Check(true, "no settlement had a main supplier last year (nothing to click)");
            var linked = live.FirstOrDefault(s => w.Sites[s.SiteId - 1].Links.Any(l => Links.At(w, l.To) != null && Links.At(w, l.To).Alive));
            if (linked != null)
            {
                app.Select(linked.Id);
                int to = ui.SettlementLinkIds[0];
                ui.ClickTradeLink(0);
                Check(app.SelectedSettlement == to, "clicking a link row of " + Names.Settlement(w, linked.Id) + " selects " + Names.Settlement(w, to));
            }
            if (withMarketEvent != null)
            {
                app.Select(withMarketEvent.Id);
                ui.ClickMarketEvent();
                Check(ui.WhyVisible && ui.WhyEventId == withMarketEvent.MarketEvent, "clicking " + Names.Settlement(w, withMarketEvent.Id) + "'s market-town row opens Why? on it");
                ui.CloseWhy();
            }
            else Check(ui.MarketEventShown == 0, "no market-town events yet: none linked");
        }

        static void CheckTradeTab(ViewerApp app, ViewerUI ui, List<Settlement> live)
        {
            var w = app.World;
            app.Select(0);
            ui.SelectTab(ViewerUI.Tab.Trade);
            int nk = Commodities.Count;

            // Commodities, recomputed here.
            var want = new List<string>();
            for (int k = 0; k < nk; k++)
            {
                int dep = w.Sites.Count(site => site.Deposits[k]), settled = live.Count(s => w.Sites[s.SiteId - 1].Deposits[k]);
                double stock = live.Sum(s => s.Stock[k]);
                var wanting = live.Where(s => s.Wanted[k] > 0).ToList();
                string name = Commodities.All[k].Name;
                string t = char.ToUpperInvariant(name[0]) + name.Substring(1) + ": " + dep + (dep == 1 ? " deposit (" : " deposits (") + settled + " settled); stock " + T1(stock) + "; "
                    + (wanting.Count > 0 ? "supply " + TP(wanting.Sum(s => s.Supply[k]) / wanting.Count) + " on average where wanted (" + wanting.Count + (wanting.Count == 1 ? " settlement" : " settlements")
                        + "), price " + T2(wanting.Min(s => s.Price[k])) + "-" + T2(wanting.Max(s => s.Price[k])) : "not wanted anywhere yet");
                want.Add(t);
            }
            Check(ui.TradeCommodityTexts.SequenceEqual(want), "Trade tab commodities: " + string.Join(" | ", ui.TradeCommodityTexts));

            var markets = live.OrderByDescending(s => s.Market).ThenByDescending(s => s.MarketScore).ThenByDescending(s => s.CommodityTradeYear)
                .ThenByDescending(s => s.Population).ThenBy(s => s.Id).Take(ViewerUI.TopMarketsShown).Select(s => s.Id).ToList();
            Check(ui.TradeMarketIds.SequenceEqual(markets), "Trade tab top markets (market towns first, then score, trade, people): " + string.Join(", ", markets.Select(id => Names.Settlement(w, id))));
            var roads = Enumerable.Range(0, w.Routes.Count).Where(i => w.Routes[i].Road).OrderBy(i => w.Routes[i].RoadSince).ThenBy(i => i).Take(ViewerUI.RoadsShown).ToList();
            var accords = w.Accords.OrderBy(kv => kv.Value.Since).ThenBy(kv => kv.Key).Select(kv => kv.Key).ToList();
            var merchants = w.Characters.Where(c => c.Role == CharacterRole.Merchant).OrderByDescending(c => c.Alive).ThenByDescending(c => c.Standing).ThenBy(c => c.Id)
                .Take(ViewerUI.MerchantsShown).Select(c => c.Id).ToList();
            bool roadText = ui.TradeRoadTexts.Select((t, i) => t.Contains("since year " + World.YearOf(w.Routes[roads[i]].RoadSince) + ", carries " + TGoods(w.Routes[roads[i]].Goods))).All(b => b);
            bool accordText = ui.TradeAccordTexts.Select((t, i) => t.StartsWith(w.Accords[accords[i]].Embargo ? "Embargo " : "Trade pact ") && t.Contains("since year " + World.YearOf(w.Accords[accords[i]].Since))).All(b => b);
            bool merchantText = ui.TradeMerchantTexts.Select((t, i) => t.StartsWith(Names.Character(w, merchants[i]) + ", ")).All(b => b);
            Check(ui.TradeRoadEdges.SequenceEqual(roads) && ui.TradeAccordKeys.SequenceEqual(accords) && ui.TradeMerchantIds.SequenceEqual(merchants) && roadText && accordText && merchantText,
                "Trade tab lists " + roads.Count + " roads (oldest first), " + accords.Count + " pacts and embargoes, " + merchants.Count + " merchant notables (living first, by standing)");
            int pacts = w.Accords.Values.Count(a => !a.Embargo);
            string header = ui.TradeHeaderText;
            Check(header.StartsWith("This year " + T1(w.Routes.Sum(r => r.ValueYear)) + " in food moved along " + w.Routes.Count(r => r.ValueYear > 0) + " of " + w.Routes.Count + " links; "
                + w.Routes.Count(r => r.Road) + " roads, " + live.Count(s => s.Market) + " market towns, " + pacts + " trade pacts, " + (w.Accords.Count - pacts) + " embargoes"), "Trade tab header: " + header);

            // Clicks.
            if (markets.Count > 0) { ui.ClickTradeMarketRow(0); Check(app.SelectedSettlement == markets[0], "clicking the top market selects " + Names.Settlement(w, markets[0])); }
            int ri = ui.TradeRoadEdges.ToList().FindIndex(e => w.Routes[e].RoadEvent != 0 && MapView.EventById(w, w.Routes[e].RoadEvent) != null);
            if (ri >= 0)
            {
                ulong ev = w.Routes[ui.TradeRoadEdges[ri]].RoadEvent;
                ui.ClickTradeRoadRow(ri);
                Check(ui.WhyVisible && ui.WhyEventId == ev, "clicking a road opens Why? on its founding");
                ui.CloseWhy();
            }
            else Check(true, "no road with a founding event to click yet (" + ui.TradeRoadEdges.Count + " roads)");
            int ai = ui.TradeAccordKeys.ToList().FindIndex(key => w.Accords[key].Event != 0);
            if (ai >= 0)
            {
                ui.ClickTradeAccordRow(ai);
                Check(ui.WhyVisible && ui.WhyEventId == w.Accords[ui.TradeAccordKeys[ai]].Event, "clicking an accord opens Why? on it");
                ui.CloseWhy();
            }
            if (merchants.Count > 0)
            {
                ui.ClickTradeMerchantRow(0);
                Check(ui.CharacterTitleText == Names.Character(w, merchants[0]), "clicking a merchant opens " + ui.CharacterTitleText + "'s biography");
                ui.ShowCharacter(-1);
            }
            ui.SelectTab(ViewerUI.Tab.Chronicle);
        }

        static void CheckTradeHistory(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            var h = app.History;
            int n = h.Count;
            bool lengths = new[] { h.TradeValue, h.Roads, h.MarketTowns, h.SaltSupply, h.MetalSupply, h.Banditry }.All(l => l.Count == n)
                && h.SettlementMarket.Count == h.SettlementPopulation.Count && h.SettlementMarket.Values.All(l => l.Count == n);
            int wrong = 0;
            long bandits = 0;
            for (int i = 0; i < n; i++)
            {
                int y = h.Years[i], span = h.Spans[i];
                int b = w.Chronicle.Count(e => e.Type == WorldEventType.Banditry && World.YearOf(e.Season) <= y && World.YearOf(e.Season) > y - span);
                if (h.Banditry[i] != b) wrong++;
                bandits += b;
            }
            Check(lengths && wrong == 0 && h.TradeValue.Any(v => v > 0), "trade history: " + n + " samples of trade value (last " + T1(h.TradeValue[n - 1]) + "), roads, market towns, salt and metal supply, "
                + "banditry (" + bandits + " events, matching the chronicle by year; " + wrong + " wrong) and each settlement's market");

            var big = w.Settlements.Where(s => s.Alive && h.SettlementMarket.ContainsKey(s.Id)).OrderByDescending(s => s.Population).First();
            app.Select(big.Id);
            ui.SelectTab(ViewerUI.Tab.History);
            int last = n - 1;
            ui.TradeValueChart.SetHover(last); ui.RoadsMarketsChart.SetHover(last); ui.SupplyChart.SetHover(last); ui.BanditryChart.SetHover(last); ui.SettlementMarketChart.SetHover(last);
            string y0 = "Y" + h.Years[last] + ": ";
            string strip = h.SettlementMarket[big.Id][last] > 0 ? "market town" : "no market";
            bool ok = ui.TradeValueChart.ReadoutText.StartsWith(y0 + "value ") && ui.RoadsMarketsChart.ReadoutText.StartsWith(y0 + "roads ") && ui.RoadsMarketsChart.ReadoutText.Contains("market towns ")
                && ui.SupplyChart.ReadoutText.StartsWith(y0 + "salt ") && ui.SupplyChart.ReadoutText.Contains("metals ") && ui.BanditryChart.ReadoutText.StartsWith(y0 + "banditry ")
                && ui.SettlementMarketChart.IsStrip && ui.SettlementMarketChart.ReadoutText == y0 + strip
                && new[] { ui.TradeValueChart, ui.RoadsMarketsChart, ui.SupplyChart, ui.BanditryChart, ui.SettlementMarketChart }.All(c => c.SampleCount == n);
            Check(ok, "trade charts: '" + ui.TradeValueChart.ReadoutText + "', '" + ui.RoadsMarketsChart.ReadoutText + "', '" + ui.SupplyChart.ReadoutText + "', '" + ui.BanditryChart.ReadoutText
                + "', " + Names.Settlement(w, big.Id) + " '" + ui.SettlementMarketChart.ReadoutText + "'");
            ui.SelectTab(ViewerUI.Tab.Chronicle);
        }
    }
}
