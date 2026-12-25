using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CivSim.Core.Characters;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>
    /// Trade (M11) in the viewer: the settlement panel's Trade section (merchants, market town, inequality, deposits,
    /// every commodity's stock, supply, price, how much it is wanted and last year's main supplier, the links with this
    /// year's value, route level, road and danger, and this year's contacts), the Trade tab (commodities, top markets,
    /// roads, pacts and embargoes, merchant notables), the Trade and Resources map legends and the trade series in the
    /// History tab. Built against Core's public trade state; where Core has nothing yet (no roads, markets, accords or
    /// merchant notables) the lists say so.
    /// </summary>
    public sealed partial class ViewerUI
    {
        /// <summary>Rows in the Trade tab: top markets, roads, merchant notables; contacts named in the settlement panel.</summary>
        public const int TopMarketsShown = 10, RoadsShown = 30, MerchantsShown = 20, ContactsShown = 6;
        const string TradeLegend = "colour = merchants' share; thicker links carry more; dots = deposits:";
        const string ResourceLegend = "colour = shortfall of wants (green ok, red short); dots = deposits:";

        Button tradeModeButton, resourceModeButton, tradeTabButton;
        Label settlementTradeTitle, settlementTrade, tradeHeader;
        VisualElement settlementTradeList, tradeTab;
        ScrollView tradeScroll;
        LineChart tradeValueChart, roadsMarketsChart, supplyChart, banditryChart, sMarketChart;
        string tradeKey;
        Label marketEventRow;
        ulong marketEventShown;
        readonly List<int> settlementSupplierIds = new List<int>();
        readonly List<Label> settlementCommodityRows = new List<Label>();
        readonly List<int> settlementLinkIds = new List<int>();
        readonly List<int> settlementLinkEdges = new List<int>();
        readonly List<Label> settlementLinkRows = new List<Label>();
        string settlementContactsText = "";
        readonly List<string> tradeCommodityTexts = new List<string>();
        readonly List<int> tradeMarketIds = new List<int>();
        readonly List<Label> tradeMarketRows = new List<Label>();
        readonly List<int> tradeRoadEdges = new List<int>();
        readonly List<Label> tradeRoadRows = new List<Label>();
        readonly List<long> tradeAccordKeys = new List<long>();
        readonly List<Label> tradeAccordRows = new List<Label>();
        readonly List<int> tradeMerchantIds = new List<int>();
        readonly List<Button> tradeMerchantRows = new List<Button>();

        /// <summary>Settlement panel, Trade section: the summary text; per commodity row (Commodities.All order) its text
        /// and the supplier it links to (0: none); the links listed (neighbour ids, edge indices, texts); the contacts
        /// line; the market-town event linked (0: none).</summary>
        public string SettlementTradeText { get { return settlementTrade.text; } }
        public IReadOnlyList<int> SettlementSupplierIds { get { return settlementSupplierIds; } }
        public IEnumerable<string> SettlementCommodityTexts { get { foreach (var l in settlementCommodityRows) yield return l.text; } }
        public IReadOnlyList<int> SettlementLinkIds { get { return settlementLinkIds; } }
        public IReadOnlyList<int> SettlementLinkEdges { get { return settlementLinkEdges; } }
        public IEnumerable<string> SettlementLinkTexts { get { foreach (var l in settlementLinkRows) yield return l.text; } }
        public string SettlementContactsText { get { return settlementContactsText; } }
        public ulong MarketEventShown { get { return marketEventShown; } }
        /// <summary>Trade tab: header, commodity lines, top markets (settlement ids), roads (edge indices), accords (keys)
        /// and merchant notables (character ids), with their texts.</summary>
        public string TradeHeaderText { get { return tradeHeader.text; } }
        public IReadOnlyList<string> TradeCommodityTexts { get { return tradeCommodityTexts; } }
        public IReadOnlyList<int> TradeMarketIds { get { return tradeMarketIds; } }
        public IEnumerable<string> TradeMarketTexts { get { foreach (var l in tradeMarketRows) yield return l.text; } }
        public IReadOnlyList<int> TradeRoadEdges { get { return tradeRoadEdges; } }
        public IEnumerable<string> TradeRoadTexts { get { foreach (var l in tradeRoadRows) yield return l.text; } }
        public IReadOnlyList<long> TradeAccordKeys { get { return tradeAccordKeys; } }
        public IEnumerable<string> TradeAccordTexts { get { foreach (var l in tradeAccordRows) yield return l.text; } }
        public IReadOnlyList<int> TradeMerchantIds { get { return tradeMerchantIds; } }
        public IEnumerable<string> TradeMerchantTexts { get { foreach (var b in tradeMerchantRows) yield return b.text; } }
        public LineChart TradeValueChart { get { return tradeValueChart; } }
        public LineChart RoadsMarketsChart { get { return roadsMarketsChart; } }
        public LineChart SupplyChart { get { return supplyChart; } }
        public LineChart BanditryChart { get { return banditryChart; } }
        public LineChart SettlementMarketChart { get { return sMarketChart; } }

        void InitTrade()
        {
            tradeModeButton = Q<Button>("tradeModeButton");
            resourceModeButton = Q<Button>("resourceModeButton");
            tradeTabButton = Q<Button>("tradeTabButton");
            settlementTradeTitle = Q<Label>("settlementTradeTitle");
            settlementTrade = Q<Label>("settlementTrade");
            settlementTradeList = Q<VisualElement>("settlementTradeList");
            tradeTab = Q<VisualElement>("tradeTab");
            tradeHeader = Q<Label>("tradeHeader");
            tradeScroll = Q<ScrollView>("tradeScroll");
            tradeModeButton.clicked += () => SetMapMode(MapView.MapMode.Trade);
            resourceModeButton.clicked += () => SetMapMode(MapView.MapMode.Resources);
            tradeTabButton.clicked += () => SelectTab(Tab.Trade);
        }

        // ---------- settlement panel ----------

        static string F1(double v) { return v.ToString("#,0.0", Inv); }
        /// <summary>A share with one decimal: "2.1%".</summary>
        public static string Pct1(double v) { return (v * 100).ToString("0.0", Inv) + "%"; }
        /// <summary>A road's main commodity: its name, or "food and goods" for -1.</summary>
        public static string GoodsName(int k) { return k >= 0 && k < Commodities.Count ? Commodities.Name(k) : "food and goods"; }

        /// <summary>Commodity names with a deposit at a settlement's site, in Commodities.All order.</summary>
        public static List<string> DepositNames(World w, Settlement s)
        {
            var l = new List<string>();
            var d = w.Sites[s.SiteId - 1].Deposits;
            if (d != null) for (int k = 0; k < d.Length && k < Commodities.Count; k++) if (d[k]) l.Add(Commodities.Name(k));
            return l;
        }

        /// <summary>The Trade section's summary: merchants, market town, inequality, this year's trade and deposits.</summary>
        public static string TradeSectionText(World w, Settlement s)
        {
            if (!s.Alive) return "Abandoned.";
            var sb = new StringBuilder();
            sb.Append("Merchants ").Append(Pct1(s.MerchantShare)).Append(" of labor (target ").Append(Pct1(s.MerchantTarget)).Append("), income ")
              .Append(F1(s.MerchantIncome)).Append(" goods a year (this year so far ").Append(F1(s.MerchantIncomeYear)).Append(")\n");
            sb.Append(s.Market ? "Market town since year " + World.YearOf(s.MarketSince) + ", market score " + F2(s.MarketScore)
                : "Not a market town (market score " + F2(s.MarketScore) + ")").Append('\n');
            sb.Append("Inequality ").Append(F2(s.Inequality)).Append('\n');
            sb.Append("Commodity trade this year ").Append(F1(s.CommodityTradeYear)).Append(" (in food); deposits worked ").Append(F1(s.MadeYear)).Append('\n');
            var dep = DepositNames(w, s);
            sb.Append("Deposits here: ").Append(dep.Count > 0 ? string.Join(", ", dep) : "none");
            return sb.ToString();
        }

        /// <summary>"salt: stock 12.3, supply 85%, price 2.41, wanted 100%, deposit here; main supplier last year Ulby".</summary>
        public static string CommodityRowText(World w, Settlement s, int k)
        {
            var sb = new StringBuilder(Commodities.Name(k));
            if (s.Stock == null) return sb.Append(": -").ToString();
            sb.Append(": stock ").Append(F1(s.Stock[k])).Append(", supply ").Append(Pct(s.Supply[k])).Append(", price ").Append(F2(s.Price[k]))
              .Append(", wanted ").Append(Pct(s.Wanted[k]));
            if (TradeSystem.HasDeposit(w, s, k)) sb.Append(", deposit here");
            int sup = s.LastSupplier != null ? s.LastSupplier[k] : 0;
            if (sup > 0) sb.Append("; main supplier last year ").Append(Names.Settlement(w, sup));
            return sb.ToString();
        }

        /// <summary>The live settlements linked to a settlement (in its site's link order), with the edge index of each link.</summary>
        public static List<(Settlement o, int edge)> TradeLinksOf(World w, Settlement s)
        {
            var l = new List<(Settlement, int)>();
            foreach (var link in w.Sites[s.SiteId - 1].Links)
            {
                var o = Links.At(w, link.To);
                if (o == null || !o.Alive) continue;
                l.Add((o, w.EdgeIndex(s.SiteId, link.To)));
            }
            return l;
        }

        /// <summary>"Ulby: 120.0 this year, level 98.5, road since year 90 carrying salt, danger 12%, 3 caravans".</summary>
        public static string LinkRowText(World w, Settlement s, Settlement o, int edge)
        {
            var sb = new StringBuilder(Names.Settlement(w, o.Id)).Append(": ");
            if (edge < 0 || edge >= w.Routes.Count) return sb.Append("-").ToString();
            var r = w.Routes[edge];
            sb.Append(F1(r.ValueYear)).Append(" this year, level ").Append(F1(r.Level));
            if (r.Road) sb.Append(", road since year ").Append(World.YearOf(r.RoadSince)).Append(" carrying ").Append(GoodsName(r.Goods));
            if (r.Danger > 0) sb.Append(", danger ").Append(Pct(r.Danger));
            if (r.Caravans > 0) sb.Append(", ").Append(r.Caravans).Append(r.Caravans == 1 ? " caravan" : " caravans");
            if (s.Alive && !TradeSystem.Open(w, s, o)) sb.Append(", closed (war or embargo)");
            return sb.ToString();
        }

        /// <summary>"Contacts this year: Ulby 40%, Peloby 12%" (first ContactsShown, in Core's order), or "none".</summary>
        public static string ContactsText(World w, Settlement s)
        {
            var c = s.Contacts;
            if (c.Count == 0) return "Contacts this year: none";
            var parts = new List<string>();
            for (int i = 0; i < c.Count && i < ContactsShown; i++) parts.Add(Names.Settlement(w, c[i].from) + " " + Pct(c[i].strength));
            return "Contacts this year: " + string.Join(", ", parts) + (c.Count > ContactsShown ? " and " + (c.Count - ContactsShown) + " more" : "");
        }

        void RefreshTradeSection(World w, Settlement s)
        {
            settlementTradeList.Clear();
            settlementSupplierIds.Clear(); settlementCommodityRows.Clear();
            settlementLinkIds.Clear(); settlementLinkEdges.Clear(); settlementLinkRows.Clear();
            marketEventRow = null; marketEventShown = 0;
            settlementContactsText = "";
            if (w == null || s == null) { settlementTrade.text = ""; return; }
            settlementTrade.text = TradeSectionText(w, s);
            if (!s.Alive) return;
            var x = Story;
            if (s.Market && s.MarketEvent != 0)
            {
                var e = MapView.EventById(w, s.MarketEvent);
                if (e != null)
                {
                    ulong id = e.Id;
                    marketEventRow = new Label("Y" + World.YearOf(e.Season) + "  " + EventText.Sentence(x, e, s.Id));
                    marketEventRow.AddToClassList("tech-row");
                    marketEventRow.AddToClassList("link");
                    Action open = () => ShowWhy(id);
                    marketEventRow.userData = open;
                    marketEventRow.AddManipulator(new Clickable(open));
                    settlementTradeList.Add(marketEventRow);
                    marketEventShown = id;
                }
            }
            var head = new Label("Commodities (stock, supply against need, price in food, how much wanted):");
            head.AddToClassList("tech-domain");
            head.style.whiteSpace = WhiteSpace.Normal;
            settlementTradeList.Add(head);
            for (int k = 0; k < Commodities.Count; k++)
            {
                int sup = s.LastSupplier != null ? s.LastSupplier[k] : 0;
                var row = new Label(CommodityRowText(w, s, k));
                row.AddToClassList("tech-row");
                row.AddToClassList("commodity-row");
                row.style.borderLeftColor = MapView.CommodityColor(k);
                if (sup > 0)
                {
                    row.AddToClassList("link");
                    Action open = () => app.Select(sup);
                    row.userData = open;
                    row.AddManipulator(new Clickable(open));
                }
                settlementTradeList.Add(row);
                settlementCommodityRows.Add(row);
                settlementSupplierIds.Add(sup);
            }
            var links = TradeLinksOf(w, s);
            var lh = new Label(links.Count == 0 ? "No links to live settlements." : "Links (" + links.Count + "): value moved this year and route level, in food:");
            lh.AddToClassList("tech-domain");
            lh.style.whiteSpace = WhiteSpace.Normal;
            settlementTradeList.Add(lh);
            foreach (var (o, edge) in links)
            {
                int oid = o.Id;
                var row = new Label(LinkRowText(w, s, o, edge));
                row.AddToClassList("tech-row");
                row.AddToClassList("link");
                if (edge >= 0 && edge < w.Routes.Count && w.Routes[edge].Danger >= MapView.DangerShownMin) row.AddToClassList("danger");
                Action open = () => app.Select(oid);
                row.userData = open;
                row.AddManipulator(new Clickable(open));
                settlementTradeList.Add(row);
                settlementLinkIds.Add(oid);
                settlementLinkEdges.Add(edge);
                settlementLinkRows.Add(row);
            }
            settlementContactsText = ContactsText(w, s);
            var cl = new Label(settlementContactsText);
            cl.AddToClassList("tech-row");
            settlementTradeList.Add(cl);
        }

        /// <summary>Click commodity row k (select its main supplier), link row i (select the neighbour), or the market-town
        /// event (Why?).</summary>
        public void ClickTradeSupplier(int k) { if (settlementCommodityRows[k].userData is Action a) a(); }
        public void ClickTradeLink(int i) { ((Action)settlementLinkRows[i].userData)(); }
        public void ClickMarketEvent() { if (marketEventRow != null) ((Action)marketEventRow.userData)(); }
        public void ScrollToTrade() { Reveal(settlementScroll, settlementTradeList); }

        // ---------- Trade tab ----------

        /// <summary>A commodity across the world: deposits (and how many are settled), total stock, mean supply where
        /// wanted and the price range there.</summary>
        public static string CommoditySummary(World w, int k)
        {
            int deposits = 0, settled = 0, wantN = 0;
            double stock = 0, supply = 0, lo = double.MaxValue, hi = double.MinValue;
            foreach (var site in w.Sites) if (site.Deposits != null && site.Deposits[k]) deposits++;
            foreach (var s in w.Settlements)
            {
                if (!s.Alive || s.Stock == null) continue;
                if (TradeSystem.HasDeposit(w, s, k)) settled++;
                stock += s.Stock[k];
                if (s.Wanted[k] <= 0) continue;
                wantN++; supply += s.Supply[k];
                lo = Math.Min(lo, s.Price[k]); hi = Math.Max(hi, s.Price[k]);
            }
            return Cap(Commodities.Name(k)) + ": " + deposits + (deposits == 1 ? " deposit (" : " deposits (") + settled + " settled); stock " + F1(stock) + "; "
                + (wantN > 0 ? "supply " + Pct(supply / wantN) + " on average where wanted (" + wantN + (wantN == 1 ? " settlement" : " settlements") + "), price " + F2(lo) + "-" + F2(hi)
                    : "not wanted anywhere yet");
        }

        /// <summary>Live settlements as markets: market towns first, then by market score, commodity trade this year,
        /// people (ties: lower id); at most max.</summary>
        public static List<Settlement> TopMarkets(World w, int max)
        {
            var l = w.Settlements.Where(s => s.Alive).ToList();
            l.Sort((a, b) => a.Market != b.Market ? (a.Market ? -1 : 1) : a.MarketScore != b.MarketScore ? b.MarketScore.CompareTo(a.MarketScore)
                : a.CommodityTradeYear != b.CommodityTradeYear ? b.CommodityTradeYear.CompareTo(a.CommodityTradeYear)
                : a.Population != b.Population ? b.Population.CompareTo(a.Population) : a.Id.CompareTo(b.Id));
            if (l.Count > max) l.RemoveRange(max, l.Count - max);
            return l;
        }

        public static string MarketLine(World w, Settlement s)
        {
            return Names.Settlement(w, s.Id) + ": " + (s.Market ? "market town since year " + World.YearOf(s.MarketSince) : "not a market town") + ", score " + F2(s.MarketScore)
                + ", commodity trade this year " + F1(s.CommodityTradeYear) + ", merchants " + Pct1(s.MerchantShare);
        }

        /// <summary>The settlement at a site for naming a link's end: its name (abandoned marked), or "an empty site".</summary>
        public static string EndName(World w, int siteId)
        {
            var s = Links.At(w, siteId);
            return s == null ? "an empty site" : Names.Settlement(w, s.Id) + (s.Alive ? "" : " (abandoned)");
        }

        /// <summary>Roads (edge indices), oldest first (ties: lower index).</summary>
        public static List<int> RoadEdges(World w)
        {
            var l = new List<int>();
            for (int i = 0; i < w.Routes.Count; i++) if (w.Routes[i].Road) l.Add(i);
            l.Sort((a, b) => w.Routes[a].RoadSince != w.Routes[b].RoadSince ? w.Routes[a].RoadSince.CompareTo(w.Routes[b].RoadSince) : a.CompareTo(b));
            return l;
        }

        public static string RoadLine(World w, int edge)
        {
            var e = w.Edges[edge]; var r = w.Routes[edge];
            return EndName(w, e.A) + " - " + EndName(w, e.B) + ": since year " + World.YearOf(r.RoadSince) + ", carries " + GoodsName(r.Goods) + ", level " + F1(r.Level)
                + ", danger " + Pct(r.Danger) + (r.Caravans > 0 ? ", " + r.Caravans + (r.Caravans == 1 ? " caravan" : " caravans") : "");
        }

        /// <summary>Accord keys (World.Accords), oldest first (ties: lower key).</summary>
        public static List<long> AccordKeys(World w)
        {
            var l = w.Accords.Keys.ToList();
            l.Sort((a, b) => w.Accords[a].Since != w.Accords[b].Since ? w.Accords[a].Since.CompareTo(w.Accords[b].Since) : a.CompareTo(b));
            return l;
        }

        /// <summary>"Trade pact between A and B, since year 120" or "Embargo by A on B, since year 130, until year 140".</summary>
        public static string AccordLine(World w, long key, TradeAccord acc)
        {
            int lo = (int)(key / 1_000_000), hi = (int)(key % 1_000_000);
            string text;
            if (!acc.Embargo) text = "Trade pact between " + Names.Polity(w, lo) + " and " + Names.Polity(w, hi);
            else if (acc.By == lo || acc.By == hi) text = "Embargo by " + Names.Polity(w, acc.By) + " on " + Names.Polity(w, acc.By == lo ? hi : lo);
            else text = "Embargo between " + Names.Polity(w, lo) + " and " + Names.Polity(w, hi);
            return text + ", since year " + World.YearOf(acc.Since) + (acc.Until > acc.Since ? ", until year " + World.YearOf(acc.Until) : "");
        }

        /// <summary>Merchant notables (CharacterRole.Merchant): living first, then by standing (ties: lower id).</summary>
        public static List<Character> MerchantNotables(World w)
        {
            var l = w.Characters.Where(c => c.Role == CharacterRole.Merchant).ToList();
            l.Sort((a, b) => a.Alive != b.Alive ? (a.Alive ? -1 : 1) : a.Standing != b.Standing ? b.Standing.CompareTo(a.Standing) : a.Id.CompareTo(b.Id));
            return l;
        }

        public static string MerchantLine(World w, Character ch)
        {
            return Names.Character(w, ch.Id) + ", " + ch.AgeAt(ch.Alive ? w.Season : ch.EndSeason) + ", " + (ch.Alive ? "in " : "of ") + Names.Settlement(w, ch.Settlement) + (ch.Alive ? "" : " (" + ch.Status.ToString().ToLowerInvariant() + ")")
                + ", standing " + F2(ch.Standing);
        }

        public static string TradeHeader(World w)
        {
            int pacts = w.Accords.Values.Count(a => !a.Embargo), embargoes = w.Accords.Count - pacts;
            return "This year " + F1(HistoryRecorder.TotalTradeValue(w)) + " in food moved along " + w.Routes.Count(r => r.ValueYear > 0) + " of " + w.Routes.Count + " links; "
                + HistoryRecorder.RoadCount(w) + " roads, " + HistoryRecorder.MarketTownCount(w) + " market towns, " + pacts + " trade pacts, " + embargoes + " embargoes, "
                + w.Characters.Count(c => c.Role == CharacterRole.Merchant && c.Alive) + " merchant notables living. Click a row to open it.";
        }

        void RefreshTradeTab(bool force)
        {
            var w = app.World;
            if (w == null) return;
            string key = w.GetHashCode() + ":" + w.Season + ":" + w.Chronicle.Count;
            if (!force && key == tradeKey) return;
            tradeKey = key;
            tradeScroll.Clear();
            tradeCommodityTexts.Clear();
            tradeMarketIds.Clear(); tradeMarketRows.Clear();
            tradeRoadEdges.Clear(); tradeRoadRows.Clear();
            tradeAccordKeys.Clear(); tradeAccordRows.Clear();
            tradeMerchantIds.Clear(); tradeMerchantRows.Clear();
            tradeHeader.text = TradeHeader(w);

            AddTradeGroup("Commodities");
            for (int k = 0; k < Commodities.Count; k++)
            {
                string text = CommoditySummary(w, k);
                var row = new VisualElement();
                row.AddToClassList("faith-row");
                var swatch = new VisualElement();
                swatch.AddToClassList("faith-swatch");
                swatch.style.backgroundColor = MapView.CommodityColor(k);
                row.Add(swatch);
                var l = new Label(text);
                l.AddToClassList("faith-row-text");
                row.Add(l);
                tradeScroll.Add(row);
                tradeCommodityTexts.Add(text);
            }

            var markets = TopMarkets(w, TopMarketsShown);
            AddTradeGroup("Top markets (" + HistoryRecorder.MarketTownCount(w) + " market towns)");
            foreach (var s in markets)
            {
                int id = s.Id;
                var row = TradeRow(MarketLine(w, s), () => app.Select(id));
                tradeMarketIds.Add(id); tradeMarketRows.Add(row);
            }

            var roads = RoadEdges(w);
            AddTradeGroup("Roads (" + roads.Count + (roads.Count > RoadsShown ? ", oldest " + RoadsShown + " shown" : "") + ")");
            if (roads.Count == 0) AddTradeNote("No roads yet: busy links become named routes.");
            for (int i = 0; i < roads.Count && i < RoadsShown; i++)
            {
                int edge = roads[i];
                ulong ev = w.Routes[edge].RoadEvent;
                var row = TradeRow(RoadLine(w, edge), () => { if (ev != 0) ShowWhy(ev); });
                row.style.borderLeftColor = MapView.CommodityColor(w.Routes[edge].Goods);
                row.AddToClassList("commodity-row");
                tradeRoadEdges.Add(edge); tradeRoadRows.Add(row);
            }

            var accords = AccordKeys(w);
            AddTradeGroup("Pacts and embargoes (" + accords.Count + ")");
            if (accords.Count == 0) AddTradeNote("No trade pacts or embargoes between polities.");
            foreach (long k in accords)
            {
                var acc = w.Accords[k];
                ulong ev = acc.Event;
                var row = TradeRow(AccordLine(w, k, acc), () => { if (ev != 0) ShowWhy(ev); });
                row.AddToClassList(acc.Embargo ? "embargo" : "pact");
                tradeAccordKeys.Add(k); tradeAccordRows.Add(row);
            }

            var merchants = MerchantNotables(w);
            AddTradeGroup("Merchants (" + merchants.Count + (merchants.Count > MerchantsShown ? ", " + MerchantsShown + " shown" : "") + ")");
            if (merchants.Count == 0) AddTradeNote("No merchant notables yet.");
            for (int i = 0; i < merchants.Count && i < MerchantsShown; i++)
            {
                var ch = merchants[i];
                int id = ch.Id;
                Action open = () => ShowCharacter(id);
                var b = new Button(open) { text = MerchantLine(w, ch) };
                b.userData = open;
                b.AddToClassList("notable-button");
                b.EnableInClassList("inactive", !ch.Alive);
                tradeScroll.Add(b);
                tradeMerchantIds.Add(id); tradeMerchantRows.Add(b);
            }
        }

        void AddTradeGroup(string text)
        {
            var head = new Label(text);
            head.AddToClassList("faith-group");
            tradeScroll.Add(head);
        }

        void AddTradeNote(string text)
        {
            var l = new Label(text);
            l.AddToClassList("tech-row");
            tradeScroll.Add(l);
        }

        Label TradeRow(string text, Action open)
        {
            var row = new Label(text);
            row.AddToClassList("tech-row");
            row.AddToClassList("link");
            row.userData = open;
            row.AddManipulator(new Clickable(open));
            tradeScroll.Add(row);
            return row;
        }

        /// <summary>Click Trade-tab rows: a top market (select it), a road (Why? of its founding), an accord (Why?), a
        /// merchant (biography).</summary>
        public void ClickTradeMarketRow(int i) { ((Action)tradeMarketRows[i].userData)(); }
        public void ClickTradeRoadRow(int i) { ((Action)tradeRoadRows[i].userData)(); }
        public void ClickTradeAccordRow(int i) { ((Action)tradeAccordRows[i].userData)(); }
        public void ClickTradeMerchantRow(int i) { ((Action)tradeMerchantRows[i].userData)(); }

        // ---------- legends ----------

        void TradeLegendItems(World w)
        {
            int dangers = w.Routes.Count(r => r.Danger >= MapView.DangerShownMin);
            int pacts = w.Accords.Values.Count(a => !a.Embargo), embargoes = w.Accords.Count - pacts;
            var markers = LegendRow(null);
            AddMarker(markers, "trade", "trade (thicker = busier)");
            AddMarker(markers, "road", "road, in its main commodity's colour (" + HistoryRecorder.RoadCount(w) + ")");
            AddMarker(markers, "danger", "dangerous link (" + dangers + ")");
            AddMarker(markers, "market", "market town (" + HistoryRecorder.MarketTownCount(w) + ")");
            AddMarker(markers, "pact", "trade pact (" + pacts + ")");
            AddMarker(markers, "embargo", "embargo (" + embargoes + ")");
            CommodityLegendRow(w);
        }

        void CommodityLegendRow(World w)
        {
            var row = LegendRow("Deposits:");
            for (int k = 0; k < Commodities.Count; k++)
                AddLegendItem(MapView.CommodityColor(k), Commodities.Name(k) + " (" + DepositSites(w, k) + ")", row);
            AddLegendItem(MapView.StaplesColor, "food and goods (roads)", row);
        }

        /// <summary>Sites with a deposit of a commodity.</summary>
        public static int DepositSites(World w, int k) { return w.Sites.Count(site => site.Deposits != null && site.Deposits[k]); }

        /// <summary>The Resources legend's shortfall bands: [0, 0.1), [0.1, 0.25), [0.25, 0.5), [0.5, 1].</summary>
        public static readonly double[] ShortfallBands = { 0, 0.1, 0.25, 0.5, 1 };

        void ResourceLegendItems(World w)
        {
            var row = LegendRow("Short of wants:");
            var live = w.Settlements.Where(s => s.Alive).ToList();
            for (int b = 0; b + 1 < ShortfallBands.Length; b++)
            {
                double lo = ShortfallBands[b], hi = ShortfallBands[b + 1];
                int n = live.Count(s => { double f = MapView.Shortfall(s); return f >= lo && (f < hi || (hi >= 1 && f <= 1)); });
                AddLegendItem(MapView.ResourceColor((lo + hi) / 2), Pct(lo) + "-" + Pct(hi) + " (" + n + ")", row);
            }
            int none = live.Count(s => MapView.Shortfall(s) < 0);
            if (none > 0) AddLegendItem(MapView.NoWantColor, "wants nothing yet (" + none + ")", row);
            var sup = LegendRow("Supply where wanted:");
            for (int k = 0; k < Commodities.Count; k++)
            {
                double m = HistoryRecorder.MeanSupply(w, new[] { k });
                AddLegendItem(MapView.CommodityColor(k), Commodities.Name(k) + " " + (double.IsNaN(m) ? "-" : Pct(m)), sup);
            }
            CommodityLegendRow(w);
        }

        // ---------- history ----------

        static Color TradeLineColor { get { return Skins.Palette.LineTrade; } }
        static Color RoadLineColor { get { return Skins.Palette.LineRoads; } }
        static Color MarketLineColor { get { return Skins.Palette.LineMarkets; } }
        static Color MetalLineColor { get { return Skins.Palette.LineMetal; } }

        void BuildTradeCharts(VisualElement parent)
        {
            tradeValueChart = AddChart("Trade value per year (in food)", parent);
            roadsMarketsChart = AddChart("Roads and market towns", parent);
            supplyChart = AddChart("Salt and metal supply where wanted (%)", parent);
            banditryChart = AddChart("Banditry per year", parent);
        }

        void BuildTradeSettlementCharts(VisualElement parent)
        {
            sMarketChart = AddChart("Market town", parent);
            sMarketChart.AddToClassList("strip");
        }

        /// <summary>The settlement market strip: gold while a market town, dim otherwise, nothing before founding or once abandoned.</summary>
        public static Color MarketStripColor(float market, float population)
        {
            if (float.IsNaN(market)) return new Color(0, 0, 0, 0);
            if (market > 0) return MapView.MarketColor;
            return population > 0 ? StripPeaceColor : new Color(0, 0, 0, 0);
        }

        public static string MarketStripText(float market, float population)
        {
            if (float.IsNaN(market)) return "not yet founded";
            if (market > 0) return "market town";
            return population > 0 ? "no market" : "abandoned";
        }

        void RefreshTradeHistory(HistoryRecorder h, int n, Func<int, int> year)
        {
            tradeValueChart.SetLines(n, year, new[] { L("value", TradeLineColor, i => h.TradeValue[i]) });
            roadsMarketsChart.SetLines(n, year, new[] { L("roads", RoadLineColor, i => h.Roads[i]), L("market towns", MarketLineColor, i => h.MarketTowns[i]) });
            supplyChart.SetLines(n, year, new[]
            {
                L("salt", MapView.CommodityColor((int)Commodity.Salt), i => 100f * h.SaltSupply[i]),
                L("metals", MetalLineColor, i => 100f * h.MetalSupply[i]),
            }, "%");
            banditryChart.SetLines(n, year, new[] { L("banditry", MapView.DangerColor, i => h.PerYear(h.Banditry, i)) });
        }

        void RefreshTradeSettlementHistory(HistoryRecorder h, int n, Func<int, int> year, Settlement s, List<float> pop)
        {
            var market = h.SettlementMarket[s.Id];
            sMarketChart.SetStrip(n, year, i => MarketStripColor(market[i], pop[i]), i => MarketStripText(market[i], pop[i]));
        }

        public void ScrollHistoryToTrade() { Reveal(historyScroll, banditryChart.ReadoutLabel); }
    }
}
