using System;
using System.Collections.Generic;
using CivSim.Core.Simulation;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>
    /// Trade (M11) layers of the map, shown in the Trade and Resources modes:
    /// "TradeLinks" (one per link): a translucent gold line over every link that carries trade, thicker and brighter
    /// with its route level against the busiest link's (TradeIntensity); "Roads" (one per link): a named route drawn
    /// instead of the plain trade line, opaque in its main commodity's colour (CommodityColor; -1 = staples) over a
    /// dark rim; "Dangers" (one per link): red dashes over a link whose bandit danger is at least DangerShownMin,
    /// wider with the danger; "Accords" (one per link): a green diamond (trade pact) or a magenta cross (embargo) at
    /// the middle of a link between live settlements of two standing polities with an accord in World.Accords;
    /// "Markets" (one per site): a gold coin beside a market town's disc; "Deposits" (one per site, Commodities.Count
    /// dots each): a dot per deposit in the commodity's colour under the site's disc (empty sites too).
    /// Disc colours: the Trade mode by merchants' share of labor (TradeColor, up to SimParams.MerchantShareMax), the
    /// Resources mode by the shortfall of wanted commodities (ResourceColor of Shortfall). Rivalry lines are hidden in
    /// both. Everything reads Core's public state only; with no trade yet nothing is drawn.
    /// </summary>
    public sealed partial class MapView
    {
        /// <summary>Commodity colours (Commodities.All order) and the staples' (food and goods, a road's Goods = -1).</summary>
        public static readonly Color[] CommodityColors =
        {
            new Color(0.95f, 0.95f, 0.97f), // salt
            new Color(0.88f, 0.52f, 0.25f), // copper
            new Color(0.42f, 0.78f, 0.72f), // tin
            new Color(0.5f, 0.56f, 0.75f),  // iron
            new Color(0.78f, 0.45f, 0.92f), // fine goods
        };
        public static readonly Color StaplesColor = new Color(0.86f, 0.76f, 0.45f);
        public static readonly Color TradeLinkColor = new Color(1f, 0.86f, 0.5f);
        public static readonly Color RoadRimColor = new Color(0.08f, 0.08f, 0.1f, 0.95f);
        public static readonly Color DangerColor = new Color(0.95f, 0.15f, 0.12f, 0.95f);
        public static readonly Color PactColor = new Color(0.3f, 0.88f, 0.45f);
        public static readonly Color EmbargoColor = new Color(0.95f, 0.25f, 0.75f);
        public static readonly Color MarketColor = new Color(1f, 0.8f, 0.25f);
        /// <summary>Resources mode: a settlement that wants nothing yet.</summary>
        public static readonly Color NoWantColor = new Color(0.55f, 0.56f, 0.6f);

        /// <summary>A link is drawn as trade at TradeShownMin of the busiest link's level or more; its width and alpha.</summary>
        public const double TradeShownMin = 0.02;
        public const float TradeMinWidth = 0.025f, TradeWidthScale = 0.13f, RoadMinWidth = 0.07f, RoadWidthScale = 0.1f, RoadCore = 0.6f;
        /// <summary>Danger lines: shown from this danger (0..1) up, width min + scale x danger, dashes per line.</summary>
        public const double DangerShownMin = 0.05;
        public const float DangerMinWidth = 0.035f, DangerWidthScale = 0.08f;
        public const int DangerDashes = 7;
        public const float AccordSize = 0.15f, MarketSize = 0.14f, DepositSize = 0.075f;

        static readonly Color[] TradeStops = { new Color(0.22f, 0.24f, 0.3f), new Color(0.55f, 0.45f, 0.3f), new Color(0.95f, 0.75f, 0.3f), new Color(1f, 0.95f, 0.7f) };
        static readonly Color[] ResourceStops = { new Color(0.36f, 0.72f, 0.4f), new Color(0.92f, 0.82f, 0.3f), new Color(0.93f, 0.35f, 0.22f) };

        Transform tradeLinkRoot, roadRoot, dangerRoot, accordRoot, marketRoot, depositRoot;
        SpriteRenderer[] tradeLines = Array.Empty<SpriteRenderer>();
        Transform[] roadLines = Array.Empty<Transform>();
        SpriteRenderer[] roadCores = Array.Empty<SpriteRenderer>();
        Transform[] dangerLines = Array.Empty<Transform>();
        Transform[] pactMarks = Array.Empty<Transform>(), embargoMarks = Array.Empty<Transform>();
        Transform[] marketMarks = Array.Empty<Transform>();
        SpriteRenderer[][] depositDots = Array.Empty<SpriteRenderer[]>();

        public Transform TradeLinksRoot { get { return tradeLinkRoot; } }
        public Transform RoadsRoot { get { return roadRoot; } }
        public Transform DangersRoot { get { return dangerRoot; } }
        public Transform AccordsRoot { get { return accordRoot; } }
        public Transform MarketsRoot { get { return marketRoot; } }
        public Transform DepositsRoot { get { return depositRoot; } }

        /// <summary>Edge indices with a visible trade line (and its width and colour), road (width, core colour), danger
        /// line (width, dash count), pact or embargo marker; site indices with a market coin, and the deposit dots shown.</summary>
        public bool TradeLineShown(int edge) { return edge >= 0 && edge < tradeLines.Length && tradeLines[edge].gameObject.activeSelf; }
        public float TradeLineWidth(int edge) { return tradeLines[edge].transform.localScale.y; }
        public Color TradeLineColor(int edge) { return tradeLines[edge].color; }
        public bool RoadShown(int edge) { return edge >= 0 && edge < roadLines.Length && roadLines[edge].gameObject.activeSelf; }
        public float RoadWidth(int edge) { return roadLines[edge].localScale.y; }
        public Color RoadColor(int edge) { return roadCores[edge].color; }
        public bool DangerShown(int edge) { return edge >= 0 && edge < dangerLines.Length && dangerLines[edge].gameObject.activeSelf; }
        public float DangerWidth(int edge) { return dangerLines[edge].localScale.y; }
        public int DangerDashCount(int edge) { return dangerLines[edge].childCount; }
        public bool PactShown(int edge) { return edge >= 0 && edge < pactMarks.Length && pactMarks[edge].gameObject.activeSelf; }
        public bool EmbargoShown(int edge) { return edge >= 0 && edge < embargoMarks.Length && embargoMarks[edge].gameObject.activeSelf; }
        public bool MarketShown(int site) { return site >= 0 && site < marketMarks.Length && marketMarks[site].gameObject.activeSelf; }
        /// <summary>The commodities whose dot shows under a site, in Commodities.All order, with their colours.</summary>
        public List<int> DepositDotsShown(int site)
        {
            var l = new List<int>();
            if (site < 0 || site >= depositDots.Length) return l;
            if (!depositDots[site][0].transform.parent.gameObject.activeSelf) return l;
            for (int k = 0; k < Commodities.Count; k++) if (depositDots[site][k].gameObject.activeSelf) l.Add(k);
            return l;
        }
        public Color DepositDotColor(int site, int k) { return depositDots[site][k].color; }

        bool TradeMode { get { return Mode == MapMode.Trade || Mode == MapMode.Resources; } }

        void DestroyTradeLayers()
        {
            DestroyChild(tradeLinkRoot); DestroyChild(roadRoot); DestroyChild(dangerRoot); DestroyChild(accordRoot); DestroyChild(marketRoot); DestroyChild(depositRoot);
        }

        void BuildTradeLayers(World w)
        {
            int ne = w.Edges.Count, ns = w.Sites.Count;
            tradeLinkRoot = NewChild("TradeLinks", transform).transform;
            roadRoot = NewChild("Roads", transform).transform;
            dangerRoot = NewChild("Dangers", transform).transform;
            accordRoot = NewChild("Accords", transform).transform;
            marketRoot = NewChild("Markets", transform).transform;
            depositRoot = NewChild("Deposits", transform).transform;
            tradeLines = new SpriteRenderer[ne]; roadLines = new Transform[ne]; roadCores = new SpriteRenderer[ne]; dangerLines = new Transform[ne];
            pactMarks = new Transform[ne]; embargoMarks = new Transform[ne];
            for (int i = 0; i < ne; i++)
            {
                var e = w.Edges[i];
                var edge = edgesRoot.GetChild(i);
                var line = NewSprite("Trade " + e.A + "-" + e.B, tradeLinkRoot, squareSprite, 1);
                line.transform.localPosition = edge.localPosition;
                line.transform.localRotation = edge.localRotation;
                line.transform.localScale = new Vector3(edge.localScale.x, TradeMinWidth, 1);
                line.gameObject.SetActive(false);
                tradeLines[i] = line;

                // A road: a dark rim with its commodity's colour inside (the core sits slightly nearer the camera).
                var road = NewChild("Road " + e.A + "-" + e.B, roadRoot).transform;
                road.localPosition = edge.localPosition;
                road.localRotation = edge.localRotation;
                road.localScale = new Vector3(edge.localScale.x, RoadMinWidth, 1);
                var rim = NewSprite("Rim", road, squareSprite, 1);
                rim.color = RoadRimColor;
                var core = NewSprite("Core", road, squareSprite, 1);
                core.transform.localPosition = new Vector3(0, 0, -0.01f);
                core.transform.localScale = new Vector3(1, RoadCore, 1);
                road.gameObject.SetActive(false);
                roadLines[i] = road; roadCores[i] = core;

                var danger = NewChild("Danger " + e.A + "-" + e.B, dangerRoot).transform;
                danger.localPosition = (Vector3)(Vector2)edge.localPosition + new Vector3(0, 0, -0.02f);
                danger.localRotation = edge.localRotation;
                danger.localScale = new Vector3(edge.localScale.x, DangerMinWidth, 1);
                for (int k = 0; k < DangerDashes; k++)
                {
                    var dash = NewSprite("Dash", danger, squareSprite, 1);
                    dash.color = DangerColor;
                    float step = 1f / DangerDashes;
                    dash.transform.localPosition = new Vector3(-0.5f + step * (k + 0.5f), 0, 0);
                    dash.transform.localScale = new Vector3(step * 0.5f, 1, 1);
                }
                danger.gameObject.SetActive(false);
                dangerLines[i] = danger;

                var pact = NewSprite("Pact " + e.A + "-" + e.B, accordRoot, squareSprite, 6);
                pact.color = MarkerOutline;
                pact.transform.localPosition = (Vector2)edge.localPosition;
                pact.transform.localRotation = Quaternion.Euler(0, 0, 45);
                pact.transform.localScale = new Vector3(AccordSize, AccordSize, 1);
                var pm = NewSprite("Mark", pact.transform, squareSprite, 7);
                pm.color = PactColor;
                pm.transform.localScale = new Vector3(0.65f, 0.65f, 1);
                pact.gameObject.SetActive(false);
                pactMarks[i] = pact.transform;

                var emb = NewChild("Embargo " + e.A + "-" + e.B, accordRoot).transform;
                emb.localPosition = (Vector2)edge.localPosition;
                emb.localScale = new Vector3(AccordSize * 1.3f, AccordSize * 1.3f, 1);
                foreach (float angle in new[] { 45f, -45f })
                {
                    var dark = NewSprite("Outline", emb, squareSprite, 6);
                    dark.color = MarkerOutline;
                    dark.transform.localRotation = Quaternion.Euler(0, 0, angle);
                    dark.transform.localScale = new Vector3(1f, 0.32f, 1);
                }
                foreach (float angle in new[] { 45f, -45f })
                {
                    var bar = NewSprite("Bar", emb, squareSprite, 7);
                    bar.color = EmbargoColor;
                    bar.transform.localRotation = Quaternion.Euler(0, 0, angle);
                    bar.transform.localScale = new Vector3(0.9f, 0.17f, 1);
                }
                emb.gameObject.SetActive(false);
                embargoMarks[i] = emb;
            }

            marketMarks = new Transform[ns];
            depositDots = new SpriteRenderer[ns][];
            for (int i = 0; i < ns; i++)
            {
                var s = w.Sites[i];
                var coin = NewSprite("Market " + s.Id, marketRoot, discSprite, 6);
                coin.color = MarkerOutline;
                coin.transform.localScale = new Vector3(MarketSize, MarketSize, 1);
                var cm = NewSprite("Mark", coin.transform, discSprite, 6);
                cm.color = MarketColor;
                cm.transform.localPosition = new Vector3(0, 0, -0.01f);
                cm.transform.localScale = new Vector3(0.7f, 0.7f, 1);
                coin.gameObject.SetActive(false);
                marketMarks[i] = coin.transform;

                var group = NewChild("Deposits " + s.Id, depositRoot).transform;
                depositDots[i] = new SpriteRenderer[Commodities.Count];
                for (int k = 0; k < Commodities.Count; k++)
                {
                    var dot = NewSprite(Commodities.All[k].Name, group, discSprite, 4);
                    dot.color = CommodityColor(k); // M16: packs may add commodities
                    dot.transform.localScale = new Vector3(DepositSize, DepositSize, 1);
                    dot.gameObject.SetActive(false);
                    depositDots[i][k] = dot;
                }
                group.gameObject.SetActive(false);
            }
        }

        void RefreshTrade(World w)
        {
            if (tradeLines.Length != w.Edges.Count || marketMarks.Length != w.Sites.Count || w.Routes.Count != w.Edges.Count) return;
            bool mode = TradeMode, trade = Mode == MapMode.Trade;
            double max = MaxRouteLevel(w);
            for (int i = 0; i < tradeLines.Length; i++)
            {
                var r = w.Routes[i];
                double t = TradeIntensity(r, max);
                bool road = mode && r.Road;
                bool line = mode && !road && t >= TradeShownMin;
                tradeLines[i].gameObject.SetActive(line);
                if (line)
                {
                    var tr = tradeLines[i].transform;
                    tr.localScale = new Vector3(tr.localScale.x, TradeWidth(t), 1);
                    tradeLines[i].color = TradeLineTint(t);
                }
                roadLines[i].gameObject.SetActive(road);
                if (road)
                {
                    roadLines[i].localScale = new Vector3(roadLines[i].localScale.x, RoadWidthFor(t), 1);
                    roadCores[i].color = CommodityColor(r.Goods);
                }
                bool danger = trade && r.Danger >= DangerShownMin;
                dangerLines[i].gameObject.SetActive(danger);
                if (danger) dangerLines[i].localScale = new Vector3(dangerLines[i].localScale.x, DangerLineWidth(r.Danger), 1);
                int kind = trade ? AccordKind(w, w.Edges[i]) : 0;
                pactMarks[i].gameObject.SetActive(kind == 1);
                embargoMarks[i].gameObject.SetActive(kind == 2);
            }
            for (int i = 0; i < marketMarks.Length; i++)
            {
                var s = SettlementAt(w, w.Sites[i]);
                float d = Mathf.Max(discs[i].transform.localScale.x, MinDiameter);
                Vector2 c = discs[i].transform.localPosition;
                bool market = mode && s != null && s.Market;
                marketMarks[i].gameObject.SetActive(market);
                if (market) marketMarks[i].localPosition = c + new Vector2(d * 0.42f, -d * 0.42f);

                var dep = w.Sites[i].Deposits;
                int n = 0;
                if (dep != null) for (int k = 0; k < dep.Length && k < Commodities.Count; k++) if (dep[k]) n++;
                var group = depositDots[i][0].transform.parent;
                group.gameObject.SetActive(mode && n > 0);
                if (!mode || n == 0) continue;
                float step = DepositSize * 1.15f, y = c.y - d * 0.5f - DepositSize * 0.75f;
                int j = 0;
                for (int k = 0; k < Commodities.Count; k++)
                {
                    bool has = dep != null && k < dep.Length && dep[k];
                    depositDots[i][k].gameObject.SetActive(has);
                    if (!has) continue;
                    depositDots[i][k].transform.localPosition = new Vector2(c.x + (j - (n - 1) * 0.5f) * step, y);
                    j++;
                }
            }
        }

        // ---------- shared definitions (the UI and the check use these too) ----------

        /// <summary>A commodity's colour (Commodities.All index; one made up for a commodity a pack adds), or the staples' for -1
        /// (or anything out of range).</summary>
        public static Color CommodityColor(int k)
        {
            if (k >= 0 && k < CommodityColors.Length) return CommodityColors[k];
            // M16: a commodity a data pack adds gets its own colour, spread round the hue circle by the golden ratio
            if (k >= 0 && k < Commodities.Count) return Color.HSVToRGB((0.13f + 0.618034f * k) % 1f, 0.5f, 0.92f);
            return StaplesColor;
        }

        /// <summary>The busiest link's route level (TradeRoute.Level), 0 when none.</summary>
        public static double MaxRouteLevel(World w)
        {
            double max = 0;
            foreach (var r in w.Routes) if (r.Level > max) max = r.Level;
            return max;
        }

        /// <summary>A link's level against the busiest one's (0..1; 0 when nothing trades).</summary>
        public static double TradeIntensity(TradeRoute r, double max) { return max > 0 && r.Level > 0 ? Math.Min(1, r.Level / max) : 0; }

        /// <summary>Line widths grow linearly with the intensity (0..1); brightness with its square root, so quiet links stay visible.</summary>
        public static float TradeWidth(double t) { return TradeMinWidth + TradeWidthScale * Mathf.Clamp01((float)t); }
        public static float RoadWidthFor(double t) { return RoadMinWidth + RoadWidthScale * Mathf.Clamp01((float)t); }
        public static float DangerLineWidth(double danger) { return DangerMinWidth + DangerWidthScale * Mathf.Clamp01((float)danger); }
        public static Color TradeLineTint(double t)
        {
            var c = TradeLinkColor;
            c.a = 0.3f + 0.65f * Mathf.Sqrt(Mathf.Clamp01((float)t));
            return c;
        }

        /// <summary>
        /// The accord drawn over a link: 1 a trade pact, 2 an embargo, 0 none. Both ends must be live settlements of two
        /// different standing polities with an entry in World.Accords (TradeSystem.Accord), the same rule TradeSystem.Open
        /// uses to close a link.
        /// </summary>
        public static int AccordKind(World w, Edge e)
        {
            var a = Links.At(w, e.A); var b = Links.At(w, e.B);
            if (a == null || b == null) return 0;
            int pa = HistoryRecorder.PolityOfLive(w, a), pb = HistoryRecorder.PolityOfLive(w, b);
            if (pa == 0 || pb == 0 || pa == pb) return 0;
            var acc = TradeSystem.Accord(w, pa, pb);
            return acc == null ? 0 : acc.Embargo ? 2 : 1;
        }

        /// <summary>
        /// The shortfall of a settlement's wanted commodities: the sum over commodities of Wanted x (1 - Supply), over the
        /// sum of Wanted (0 fully supplied .. 1 nothing); -1 when it wants nothing (before its first spring).
        /// </summary>
        public static double Shortfall(Settlement s)
        {
            if (s.Wanted == null || s.Supply == null) return -1;
            double want = 0, short_ = 0;
            for (int k = 0; k < Commodities.Count && k < s.Wanted.Length; k++)
            {
                if (s.Wanted[k] <= 0) continue;
                want += s.Wanted[k];
                short_ += s.Wanted[k] * (1 - Math.Max(0, Math.Min(1, s.Supply[k])));
            }
            return want > 0 ? short_ / want : -1;
        }

        /// <summary>Trade mode: merchants' share of labor against SimParams.MerchantShareMax (0..1), dark to pale gold.</summary>
        public static Color TradeColor(double t) { return Ramp(TradeStops, Mathf.Clamp01((float)t)); }

        /// <summary>Resources mode: green (supplied) through yellow to red (nothing); grey when nothing is wanted.</summary>
        public static Color ResourceColor(double shortfall) { return shortfall < 0 ? NoWantColor : Ramp(ResourceStops, Mathf.Clamp01((float)shortfall)); }
    }
}
