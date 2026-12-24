using System;
using System.Collections.Generic;
using CivSim.Core.Simulation;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>
    /// The 2D map: one disc per site (child of "Sites", in site order) and one thin quad per link (child of "Edges", in
    /// w.Edges order), seen by an orthographic camera. Settled sites are sized by population and coloured by state;
    /// empty sites are small and dim. Map units are the simulation's (the square of side about sqrt(site count)).
    /// Religion (M7) has three more layers, one object per site or link, shown only where they apply: a temple marker
    /// (a diamond in its faith's colour, "Temples"), a holy-site marker (a gold star, "HolySites") and a red rivalry
    /// line over a link whose two settlements have temples of different faiths, thicker with the rivalry's strength
    /// ("Rivalries").
    /// Technology (M8): the Technology mode colours discs by known techniques (TechColor, a sequential scale) and the
    /// Soil mode by soil quality (SoilColor, 0.5 to 1). Selecting a technique (HighlightTech) rings every settlement
    /// that knows it ("TechRings", one per site) and marks its first inventor with a larger gold ring.
    /// Polities (M9): the Polity mode colours discs by polity (PolityColor, a stable hue per polity id; independents
    /// grey), marks each standing polity's capital with a square in its colour ("Capitals", one per site), and draws a
    /// thick line in the polity's colour over every link between two live members of the same polity ("Realms", one
    /// per link); rivalry lines are hidden in this mode so the realms read cleanly. Selecting a polity
    /// (HighlightPolity) rings its members ("PolityRings", one per site) in any mode.
    /// Wars (M10): the Wars mode mutes the polity colours and shows at full colour the settlements of polities at war,
    /// ringed by side ("WarRings": attackers red, defenders blue); each active war's front gets a red cross ("Fronts")
    /// and a red line from the nearest attacking member ("FrontLines", both one per site, since a settlement is the
    /// front of at most one war); settlements conquered in the last RecentConquestYears get a dark red triangle
    /// ("Conquests"); and each tribute owed is a dashed gold line from the payer's capital to the receiver's
    /// ("Tributes", one per site: the payer's capital). Capitals show as in Polity mode; rivalry lines are hidden.
    /// Selecting a war (HighlightWar) rings only its two sides and shows its front, in any mode.
    /// Trade (M11): the Trade and Resources modes, with their layers in MapViewTrade.cs.
    /// Character AI (M12): the People mode (notables around their settlements, ties between them), in MapViewPeople.cs.
    /// </summary>
    public sealed partial class MapView : MonoBehaviour
    {
        [Tooltip("Orthographic camera that shows the map.")]
        public Camera MapCamera;
        [Tooltip("Optional sprite material (unlit). Left empty, sprites use Unity's default sprite material.")]
        public Material SpriteMaterial;

        public static readonly Color EmptyColor = new Color(0.56f, 0.63f, 0.9f, 0.4f);
        public static readonly Color NormalColor = new Color(0.5f, 0.88f, 0.69f);
        public static readonly Color FamineColor = new Color(1f, 0.42f, 0.36f);
        public static readonly Color RiotColor = new Color(1f, 0.82f, 0.35f);
        public static readonly Color EdgeColor = new Color(0.56f, 0.63f, 0.9f, 0.24f);
        public static readonly Color SelectionColor = Color.white;
        /// <summary>Faith mode: a settlement where no belief holds a majority.</summary>
        public static readonly Color NoFaithColor = new Color(0.72f, 0.75f, 0.86f);
        public static readonly Color HolySiteColor = new Color(1f, 0.84f, 0.3f);
        public static readonly Color RivalryColor = new Color(0.95f, 0.22f, 0.2f, 0.85f);
        static readonly Color MarkerOutline = new Color(0.05f, 0.07f, 0.18f, 0.95f);

        public enum MapMode { State, Faith, Technology, Soil, Polity, Wars, Trade, Resources, People }
        /// <summary>What the disc colours show: settlement state (default), majority belief, known techniques, soil quality or polity.</summary>
        public MapMode Mode = MapMode.State;

        /// <summary>The polity whose members are ringed (polity id), or 0 for none.</summary>
        public int HighlightPolity;
        /// <summary>Polity mode: a settlement in no polity.</summary>
        public static readonly Color IndependentColor = new Color(0.87f, 0.9f, 1f);
        public static readonly Color PolityRingColor = new Color(1f, 1f, 1f, 0.9f);
        /// <summary>Realm lines (links inside a polity) in map units, and the capital marker's size.</summary>
        public const float RealmWidth = 0.035f, CapitalSize = 0.14f;

        /// <summary>The war whose two sides are ringed and whose front is marked in any mode (war id), or 0 for none.</summary>
        public int HighlightWar;
        public static readonly Color AttackerColor = new Color(0.97f, 0.36f, 0.25f);
        public static readonly Color DefenderColor = new Color(0.38f, 0.62f, 1f);
        public static readonly Color FrontColor = new Color(0.95f, 0.12f, 0.12f);
        public static readonly Color FrontLineColor = new Color(0.95f, 0.15f, 0.15f, 0.9f);
        public static readonly Color ConquestColor = new Color(0.62f, 0.05f, 0.1f);
        public static readonly Color TributeColor = new Color(1f, 0.82f, 0.32f, 0.95f);
        /// <summary>Wars mode: what peaceful discs are blended toward (they read as muted).</summary>
        public static readonly Color MuteColor = new Color(0.16f, 0.2f, 0.42f);
        public const float MuteAmount = 0.62f;
        /// <summary>A conquest this recent (years) is marked in Wars mode.</summary>
        public const int RecentConquestYears = 25;
        /// <summary>Front lines, tribute lines (map units), dashes per tribute line, and the front and conquest marker sizes.</summary>
        public const float FrontLineWidth = 0.06f, TributeWidth = 0.05f, FrontSize = 0.3f, ConquestSize = 0.16f;
        public const int TributeDashes = 9;

        /// <summary>The technique whose knowers are ringed (Techs.All index), or -1 for none.</summary>
        public int HighlightTech = -1;
        public static readonly Color KnowerRingColor = new Color(0.45f, 0.9f, 1f);
        public static readonly Color FirstInventorRingColor = new Color(1f, 0.75f, 0.2f);
        /// <summary>Soil mode's scale: SoilColor(SoilScaleMin) is the poorest colour (Core's SoilFloor default is 0.5).</summary>
        public const double SoilScaleMin = 0.5;

        /// <summary>A riot within this many seasons counts as recent.</summary>
        public const int RecentRiotSeasons = 4;
        const float EmptyDiameter = 0.05f, MinDiameter = 0.12f, MaxDiameter = 0.42f, EdgeWidth = 0.014f;

        /// <summary>Rivalry line width in map units: at least the minimum, plus the scale times the strength.</summary>
        public const float RivalryMinWidth = 0.035f, RivalryWidthScale = 0.12f;

        Transform sitesRoot, edgesRoot, templesRoot, holyRoot, rivalryRoot, techRoot, realmRoot, capitalRoot, polityRingRoot,
            warRingRoot, frontRoot, frontLineRoot, conquestRoot, tributeRoot;
        SpriteRenderer[] warRings = Array.Empty<SpriteRenderer>();
        Transform[] frontMarks = Array.Empty<Transform>();
        SpriteRenderer[] frontLines = Array.Empty<SpriteRenderer>();
        Transform[] conquestMarks = Array.Empty<Transform>();
        Transform[] tributeLines = Array.Empty<Transform>();
        int[] frontFrom = Array.Empty<int>(), tributeTo = Array.Empty<int>(), warRingWar = Array.Empty<int>();
        SpriteRenderer[] realmLines = Array.Empty<SpriteRenderer>();
        SpriteRenderer[] capitalMarks = Array.Empty<SpriteRenderer>();
        Transform[] capitalOutlines = Array.Empty<Transform>();
        SpriteRenderer[] polityRings = Array.Empty<SpriteRenderer>();
        SpriteRenderer[] techRings = Array.Empty<SpriteRenderer>();
        SpriteRenderer[] discs = Array.Empty<SpriteRenderer>();
        SpriteRenderer[] templeMarks = Array.Empty<SpriteRenderer>();
        Transform[] templeOutlines = Array.Empty<Transform>();
        SpriteRenderer[] holyMarks = Array.Empty<SpriteRenderer>();
        SpriteRenderer[] rivalryLines = Array.Empty<SpriteRenderer>();
        SpriteRenderer[] glows = Array.Empty<SpriteRenderer>(), cores = Array.Empty<SpriteRenderer>();
        const float GlowSize = 5f, GlowAlpha = 0.36f, CoreSize = 0.5f;
        Transform selection, glowRoot;
        float side = 1f;
        /// <summary>The map square's side, in map units.</summary>
        public float Side { get { return side; } }
        static Sprite discSprite, squareSprite, ringSprite, starSprite, triangleSprite, glowSprite, reticleSprite, skySprite;

        public int SiteObjectCount { get { return sitesRoot != null ? sitesRoot.childCount : 0; } }
        public int EdgeObjectCount { get { return edgesRoot != null ? edgesRoot.childCount : 0; } }
        public Transform SitesRoot { get { return sitesRoot; } }
        public Transform EdgesRoot { get { return edgesRoot; } }
        public Transform TemplesRoot { get { return templesRoot; } }
        public Transform HolySitesRoot { get { return holyRoot; } }
        public Transform RivalriesRoot { get { return rivalryRoot; } }
        public Transform TechRingsRoot { get { return techRoot; } }
        public Transform RealmsRoot { get { return realmRoot; } }
        public Transform CapitalsRoot { get { return capitalRoot; } }
        public Transform PolityRingsRoot { get { return polityRingRoot; } }
        public Transform WarRingsRoot { get { return warRingRoot; } }
        public Transform FrontsRoot { get { return frontRoot; } }
        public Transform FrontLinesRoot { get { return frontLineRoot; } }
        public Transform ConquestsRoot { get { return conquestRoot; } }
        public Transform TributesRoot { get { return tributeRoot; } }

        /// <summary>Site indices (0-based) with a visible war ring (its colour, and the war it is drawn for), front cross,
        /// front line (and the settlement it is drawn from), conquest triangle, or tribute line (and the polity paid).</summary>
        public bool WarRingShown(int site) { return site >= 0 && site < warRings.Length && warRings[site].gameObject.activeSelf; }
        public Color WarRingColor(int site) { return warRings[site].color; }
        public int WarRingWar(int site) { return warRingWar[site]; }
        public bool FrontMarkerShown(int site) { return site >= 0 && site < frontMarks.Length && frontMarks[site].gameObject.activeSelf; }
        public bool FrontLineShown(int site) { return site >= 0 && site < frontLines.Length && frontLines[site].gameObject.activeSelf; }
        public int FrontLineFrom(int site) { return frontFrom[site]; }
        public float FrontLineLength(int site) { return frontLines[site].transform.localScale.x; }
        public Vector2 FrontLineCentre(int site) { return frontLines[site].transform.localPosition; }
        public bool ConquestMarkerShown(int site) { return site >= 0 && site < conquestMarks.Length && conquestMarks[site].gameObject.activeSelf; }
        public bool TributeLineShown(int site) { return site >= 0 && site < tributeLines.Length && tributeLines[site].gameObject.activeSelf; }
        public int TributeLineTo(int site) { return tributeTo[site]; }
        public float TributeLineLength(int site) { return tributeLines[site].localScale.x; }
        public int TributeDashCount(int site) { return tributeLines[site].childCount; }

        /// <summary>Edge indices with a visible realm line, its colour and width; site indices with a capital marker or a
        /// polity ring.</summary>
        public bool RealmLineShown(int edge) { return edge >= 0 && edge < realmLines.Length && realmLines[edge].gameObject.activeSelf; }
        public Color RealmLineColor(int edge) { return realmLines[edge].color; }
        public float RealmLineWidth(int edge) { return realmLines[edge].transform.localScale.y; }
        public bool CapitalMarkerShown(int site) { return site >= 0 && site < capitalOutlines.Length && capitalOutlines[site].gameObject.activeSelf; }
        public Color CapitalMarkerColor(int site) { return capitalMarks[site].color; }
        public bool PolityRingShown(int site) { return site >= 0 && site < polityRings.Length && polityRings[site].gameObject.activeSelf; }

        /// <summary>Site indices (0-based) with a visible technique ring, its colour and its diameter.</summary>
        public bool TechRingShown(int site) { return site >= 0 && site < techRings.Length && techRings[site].gameObject.activeSelf; }
        public Color TechRingColor(int site) { return techRings[site].color; }
        public float TechRingSize(int site) { return techRings[site].transform.localScale.x; }

        /// <summary>Site indices (0-based) with a visible temple marker, and its colour.</summary>
        public bool TempleMarkerShown(int site) { return site >= 0 && site < templeOutlines.Length && templeOutlines[site].gameObject.activeSelf; }
        public Color TempleMarkerColor(int site) { return templeMarks[site].color; }
        public float TempleMarkerSize(int site) { return templeOutlines[site].localScale.x; }
        public bool HolySiteMarkerShown(int site) { return site >= 0 && site < holyMarks.Length && holyMarks[site].gameObject.activeSelf; }
        /// <summary>Edge indices (w.Edges order) with a visible rivalry line, and its width in map units.</summary>
        public bool RivalryLineShown(int edge) { return edge >= 0 && edge < rivalryLines.Length && rivalryLines[edge].gameObject.activeSelf; }
        public float RivalryLineWidth(int edge) { return rivalryLines[edge].transform.localScale.y; }

        /// <summary>Throw away the old map and build one for this world.</summary>
        public void Build(World w)
        {
            DestroyChild(sitesRoot); DestroyChild(edgesRoot); DestroyChild(selection);
            DestroyChild(glowRoot);
            DestroyChild(templesRoot); DestroyChild(holyRoot); DestroyChild(rivalryRoot); DestroyChild(techRoot);
            DestroyChild(realmRoot); DestroyChild(capitalRoot); DestroyChild(polityRingRoot);
            DestroyChild(warRingRoot); DestroyChild(frontRoot); DestroyChild(frontLineRoot); DestroyChild(conquestRoot); DestroyChild(tributeRoot);
            DestroyTradeLayers();
            DestroyPeopleLayers();
            DestroyPlayerLayers();
            EnsureSprites();

            edgeCountBuilt = w.Edges.Count;
            HighlightTech = -1;
            HighlightPolity = 0;
            HighlightWar = 0;
            HighlightCharacter = 0;
            side = 1f;
            foreach (var s in w.Sites) side = Mathf.Max(side, (float)s.X, (float)s.Y);

            edgesRoot = NewChild("Edges", transform).transform;
            foreach (var e in w.Edges)
            {
                var a = w.Sites[e.A - 1]; var b = w.Sites[e.B - 1];
                var pa = new Vector2((float)a.X, (float)a.Y); var pb = new Vector2((float)b.X, (float)b.Y);
                var sr = NewSprite("Edge " + e.A + "-" + e.B, edgesRoot, squareSprite, 0);
                sr.color = EdgeColor;
                var t = sr.transform;
                t.localPosition = (pa + pb) * 0.5f;
                var d = pb - pa;
                t.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
                t.localScale = new Vector3(d.magnitude, EdgeWidth, 1);
            }

            rivalryRoot = NewChild("Rivalries", transform).transform;
            rivalryLines = new SpriteRenderer[w.Edges.Count];
            for (int i = 0; i < w.Edges.Count; i++)
            {
                var e = w.Edges[i];
                var edge = edgesRoot.GetChild(i);
                var sr = NewSprite("Rivalry " + e.A + "-" + e.B, rivalryRoot, squareSprite, 1);
                sr.color = RivalryColor;
                sr.transform.localPosition = edge.localPosition;
                sr.transform.localRotation = edge.localRotation;
                sr.transform.localScale = new Vector3(edge.localScale.x, RivalryMinWidth, 1);
                sr.gameObject.SetActive(false);
                rivalryLines[i] = sr;
            }

            realmRoot = NewChild("Realms", transform).transform;
            realmLines = new SpriteRenderer[w.Edges.Count];
            for (int i = 0; i < w.Edges.Count; i++)
            {
                var e = w.Edges[i];
                var edge = edgesRoot.GetChild(i);
                var sr = NewSprite("Realm " + e.A + "-" + e.B, realmRoot, squareSprite, 1);
                sr.transform.localPosition = edge.localPosition;
                sr.transform.localRotation = edge.localRotation;
                sr.transform.localScale = new Vector3(edge.localScale.x, RealmWidth, 1);
                sr.gameObject.SetActive(false);
                realmLines[i] = sr;
            }

            sitesRoot = NewChild("Sites", transform).transform;
            glowRoot = NewChild("Glows", transform).transform;
            discs = new SpriteRenderer[w.Sites.Count];
            glows = new SpriteRenderer[w.Sites.Count]; cores = new SpriteRenderer[w.Sites.Count];
            for (int i = 0; i < w.Sites.Count; i++)
            {
                var s = w.Sites[i];
                var sr = NewSprite("Site " + s.Id, sitesRoot, discSprite, 2);
                sr.transform.localPosition = new Vector2((float)s.X, (float)s.Y);
                discs[i] = sr;
                glows[i] = NewSprite("Glow " + s.Id, glowRoot, glowSprite, -1);
                glows[i].transform.localPosition = sr.transform.localPosition;
                cores[i] = NewSprite("Heart", sr.transform, discSprite, 2);
                cores[i].transform.localPosition = new Vector3(0, 0, -0.01f);
                cores[i].transform.localScale = new Vector3(CoreSize, CoreSize, 1);
                cores[i].color = new Color(1, 1, 1, 0.6f);
            }

            templesRoot = NewChild("Temples", transform).transform;
            holyRoot = NewChild("HolySites", transform).transform;
            templeMarks = new SpriteRenderer[w.Sites.Count];
            templeOutlines = new Transform[w.Sites.Count];
            holyMarks = new SpriteRenderer[w.Sites.Count];
            for (int i = 0; i < w.Sites.Count; i++)
            {
                var s = w.Sites[i];
                // A diamond (a square turned 45 degrees) over a slightly larger dark one, so light faiths stay visible.
                var outline = NewSprite("Temple " + s.Id, templesRoot, squareSprite, 4);
                outline.color = MarkerOutline;
                outline.transform.localRotation = Quaternion.Euler(0, 0, 45);
                var mark = NewSprite("Mark", outline.transform, squareSprite, 5);
                mark.transform.localScale = new Vector3(0.68f, 0.68f, 1);
                outline.gameObject.SetActive(false);
                templeOutlines[i] = outline.transform;
                templeMarks[i] = mark;
                var holy = NewSprite("Holy site " + s.Id, holyRoot, starSprite, 6);
                holy.color = HolySiteColor;
                holy.gameObject.SetActive(false);
                holyMarks[i] = holy;
            }

            techRoot = NewChild("TechRings", transform).transform;
            techRings = new SpriteRenderer[w.Sites.Count];
            for (int i = 0; i < w.Sites.Count; i++)
            {
                var ring = NewSprite("Tech ring " + w.Sites[i].Id, techRoot, ringSprite, 3);
                ring.transform.localPosition = new Vector2((float)w.Sites[i].X, (float)w.Sites[i].Y);
                ring.gameObject.SetActive(false);
                techRings[i] = ring;
            }

            capitalRoot = NewChild("Capitals", transform).transform;
            polityRingRoot = NewChild("PolityRings", transform).transform;
            capitalMarks = new SpriteRenderer[w.Sites.Count];
            capitalOutlines = new Transform[w.Sites.Count];
            polityRings = new SpriteRenderer[w.Sites.Count];
            for (int i = 0; i < w.Sites.Count; i++)
            {
                var s = w.Sites[i];
                // A square in the polity's colour over a slightly larger dark one, at the disc's centre.
                var outline = NewSprite("Capital " + s.Id, capitalRoot, squareSprite, 7);
                outline.color = MarkerOutline;
                outline.transform.localPosition = new Vector2((float)s.X, (float)s.Y);
                outline.transform.localScale = new Vector3(CapitalSize, CapitalSize, 1);
                var mark = NewSprite("Mark", outline.transform, squareSprite, 8);
                mark.transform.localScale = new Vector3(0.62f, 0.62f, 1);
                outline.gameObject.SetActive(false);
                capitalOutlines[i] = outline.transform;
                capitalMarks[i] = mark;
                var ring = NewSprite("Polity ring " + s.Id, polityRingRoot, ringSprite, 3);
                ring.color = PolityRingColor;
                ring.transform.localPosition = new Vector2((float)s.X, (float)s.Y);
                ring.gameObject.SetActive(false);
                polityRings[i] = ring;
            }

            BuildWarLayers(w);
            BuildTradeLayers(w);
            BuildPeopleLayers(w);
            BuildPlayerLayers(w);
            BuildMotionLayers(w);

            var sel = NewSprite("Selection", transform, reticleSprite, 3);
            sel.color = SelectionColor;
            selection = sel.transform;
            selection.gameObject.SetActive(false);

            EnsureSky();
            FitCamera(viewport);
        }

        int edgeCountBuilt = -1;
        /// <summary>Times the map was rebuilt because links were added (a pass opened, M13).</summary>
        public int LinkRebuilds { get; private set; }

        /// <summary>Links were added since the map was built (OpenPass appends to World.Edges and World.Routes): rebuild
        /// every layer for the new count, keeping the highlights and the plan's reach.</summary>
        void RebuildForNewLinks(World w)
        {
            int tech = HighlightTech, polity = HighlightPolity, war = HighlightWar, character = HighlightCharacter;
            var reach = new List<int>(ReachShown);
            bool allowed = ReachAllowed;
            Build(w);
            HighlightTech = tech; HighlightPolity = polity; HighlightWar = war; HighlightCharacter = character;
            ReachShown.AddRange(reach); ReachAllowed = allowed;
            LinkRebuilds++;
        }

        /// <summary>Update every disc's size and colour, and the selection ring, from the world's current state.</summary>
        public void Refresh(World w, int selectedSettlement)
        {
            if (discs.Length != w.Sites.Count) return;
            if (edgeCountBuilt != w.Edges.Count) RebuildForNewLinks(w);
            double reference = Math.Max(1, w.Params.PopulationPerSettlement);
            for (int i = 0; i < discs.Length; i++)
            {
                var s = SettlementAt(w, w.Sites[i]);
                float d;
                Color c;
                if (s == null) { d = EmptyDiameter; c = EmptyColor; }
                else
                {
                    d = Mathf.Clamp(MinDiameter + 0.13f * Mathf.Sqrt((float)(s.Population / reference)), MinDiameter, MaxDiameter);
                    c = ColorFor(w, s, Mode);
                }
                discs[i].transform.localScale = new Vector3(d, d, 1);
                discs[i].color = c;
                // A town shines: a glow in its colour and a pale heart.
                glows[i].gameObject.SetActive(s != null);
                cores[i].gameObject.SetActive(s != null);
                if (s != null) WantGlow(i, new Color(c.r, c.g, c.b, GlowAlpha), d * GlowSize);
            }
            RefreshReligion(w);
            RefreshTechRings(w);
            RefreshPolities(w);
            RefreshWars(w);
            RefreshTrade(w);
            RefreshPeople(w);
            RefreshPlayer(w);

            var sel = selectedSettlement > 0 && selectedSettlement <= w.Settlements.Count ? w.Settlements[selectedSettlement - 1] : null;
            var at = sel != null ? discs[sel.SiteId - 1].transform : null;
            WantSelection(at != null ? at.localPosition : Vector3.zero, at != null ? Mathf.Max(at.localScale.x, MinDiameter) + 0.45f : 0, at != null);
        }

        /// <summary>Temple and holy-site markers beside each disc, and rivalry lines over links.</summary>
        void RefreshReligion(World w)
        {
            if (templeMarks.Length != w.Sites.Count || rivalryLines.Length != w.Edges.Count) return;
            bool faith = Mode == MapMode.Faith;
            var holy = HolySites(w);
            for (int i = 0; i < discs.Length; i++)
            {
                var s = SettlementAt(w, w.Sites[i]);
                var t = s != null ? StandingTemple(w, s) : null;
                var outline = templeOutlines[i];
                float r = discs[i].transform.localScale.x * 0.5f;
                Vector2 c = discs[i].transform.localPosition;
                outline.gameObject.SetActive(t != null);
                if (t != null)
                {
                    // In faith mode temples are larger and sit on the disc's rim, so they read at a glance.
                    float size = faith ? 0.15f : 0.1f;
                    templeMarks[i].color = FaithColor(t.Faith);
                    outline.localScale = new Vector3(size, size, 1);
                    outline.localPosition = c + new Vector2(r * 0.75f, r * 0.75f);
                }
                bool isHoly = s != null && holy.Contains(s.Id);
                holyMarks[i].gameObject.SetActive(isHoly);
                if (isHoly)
                {
                    float size = faith ? 0.24f : 0.18f;
                    holyMarks[i].transform.localScale = new Vector3(size, size, 1);
                    holyMarks[i].transform.localPosition = c + new Vector2(-r * 0.75f, r * 0.75f);
                }
            }
            for (int i = 0; i < rivalryLines.Length; i++)
            {
                double k = RivalryStrength(w, w.Edges[i]);
                var line = rivalryLines[i];
                bool on = k >= 0 && Mode != MapMode.Polity && Mode != MapMode.Wars && Mode != MapMode.Trade && Mode != MapMode.Resources && Mode != MapMode.People;
                line.gameObject.SetActive(on);
                if (on) line.transform.localScale = new Vector3(line.transform.localScale.x, RivalryWidth(k), 1);
            }
        }

        /// <summary>Rings on the settlements that know the highlighted technique; the first inventor's is gold and larger.</summary>
        void RefreshTechRings(World w)
        {
            if (techRings.Length != w.Sites.Count) return;
            int t = HighlightTech >= 0 && HighlightTech < Techs.Count ? HighlightTech : -1;
            int first = t >= 0 ? FirstInventor(w, t) : 0;
            for (int i = 0; i < techRings.Length; i++)
            {
                var s = SettlementAt(w, w.Sites[i]);
                bool knows = s != null && t >= 0 && TechSystem.Knows(s, t);
                bool isFirst = s != null && t >= 0 && s.Id == first;
                var ring = techRings[i];
                ring.gameObject.SetActive(knows || isFirst);
                if (!knows && !isFirst) continue;
                float r = Mathf.Max(discs[i].transform.localScale.x, MinDiameter) + (isFirst ? 0.2f : 0.08f);
                ring.color = isFirst ? FirstInventorRingColor : KnowerRingColor;
                ring.transform.localScale = new Vector3(r, r, 1);
            }
        }

        /// <summary>Polity layers: realm lines and capitals (Polity mode only), and rings on the highlighted polity's members.</summary>
        void RefreshPolities(World w)
        {
            if (realmLines.Length != w.Edges.Count || capitalOutlines.Length != w.Sites.Count) return;
            bool mode = Mode == MapMode.Polity;
            bool capitals = mode || Mode == MapMode.Wars;
            for (int i = 0; i < realmLines.Length; i++)
            {
                int pol = mode ? RealmOf(w, w.Edges[i]) : 0;
                realmLines[i].gameObject.SetActive(pol > 0);
                if (pol > 0) realmLines[i].color = PolityColor(pol);
            }
            var hl = HighlightPolity > 0 && HighlightPolity <= w.Polities.Count ? w.Polities[HighlightPolity - 1] : null;
            for (int i = 0; i < capitalOutlines.Length; i++)
            {
                var s = SettlementAt(w, w.Sites[i]);
                var pol = s != null ? PolitySystem.Of(w, s) : null;
                bool capital = capitals && pol != null && !pol.Ended && pol.Capital == s.Id;
                capitalOutlines[i].gameObject.SetActive(capital);
                if (capital) capitalMarks[i].color = PolityColor(pol.Id);
                bool ringed = hl != null && s != null && s.PolityId == hl.Id;
                polityRings[i].gameObject.SetActive(ringed);
                if (ringed)
                {
                    float r = Mathf.Max(discs[i].transform.localScale.x, MinDiameter) + 0.14f;
                    polityRings[i].transform.localScale = new Vector3(r, r, 1);
                }
            }
        }

        // ---------- wars ----------

        void BuildWarLayers(World w)
        {
            int n = w.Sites.Count;
            warRingRoot = NewChild("WarRings", transform).transform;
            frontLineRoot = NewChild("FrontLines", transform).transform;
            frontRoot = NewChild("Fronts", transform).transform;
            conquestRoot = NewChild("Conquests", transform).transform;
            tributeRoot = NewChild("Tributes", transform).transform;
            warRings = new SpriteRenderer[n]; frontMarks = new Transform[n]; frontLines = new SpriteRenderer[n];
            conquestMarks = new Transform[n]; tributeLines = new Transform[n];
            frontFrom = new int[n]; tributeTo = new int[n]; warRingWar = new int[n];
            for (int i = 0; i < n; i++)
            {
                var s = w.Sites[i];
                var pos = new Vector2((float)s.X, (float)s.Y);
                var ring = NewSprite("War ring " + s.Id, warRingRoot, ringSprite, 3);
                ring.transform.localPosition = pos;
                ring.gameObject.SetActive(false);
                warRings[i] = ring;

                var line = NewSprite("Front line " + s.Id, frontLineRoot, squareSprite, 1);
                line.color = FrontLineColor;
                line.gameObject.SetActive(false);
                frontLines[i] = line;

                // Crossed swords: two red bars at +-45 degrees over slightly larger dark ones.
                var front = NewChild("Front " + s.Id, frontRoot).transform;
                front.localPosition = pos;
                front.localScale = new Vector3(FrontSize, FrontSize, 1);
                foreach (float angle in new[] { 45f, -45f })
                {
                    var dark = NewSprite("Outline", front, squareSprite, 9);
                    dark.color = MarkerOutline;
                    dark.transform.localRotation = Quaternion.Euler(0, 0, angle);
                    dark.transform.localScale = new Vector3(1f, 0.28f, 1);
                }
                foreach (float angle in new[] { 45f, -45f })
                {
                    var bar = NewSprite("Bar", front, squareSprite, 10);
                    bar.color = FrontColor;
                    bar.transform.localRotation = Quaternion.Euler(0, 0, angle);
                    bar.transform.localScale = new Vector3(0.9f, 0.15f, 1);
                }
                front.gameObject.SetActive(false);
                frontMarks[i] = front;

                var conquest = NewSprite("Conquest " + s.Id, conquestRoot, triangleSprite, 6);
                conquest.color = ConquestColor;
                conquest.transform.localScale = new Vector3(ConquestSize, ConquestSize, 1);
                conquest.gameObject.SetActive(false);
                conquestMarks[i] = conquest.transform;

                // A dashed line: TributeDashes dashes along the parent's local x (-0.5..0.5); the parent is scaled to
                // the line's length and width.
                var tribute = NewChild("Tribute " + s.Id, tributeRoot).transform;
                for (int k = 0; k < TributeDashes; k++)
                {
                    var dash = NewSprite("Dash", tribute, squareSprite, 2);
                    dash.color = TributeColor;
                    float step = 1f / TributeDashes;
                    dash.transform.localPosition = new Vector3(-0.5f + step * (k + 0.5f), 0, 0);
                    dash.transform.localScale = new Vector3(step * 0.55f, 1, 1);
                }
                tribute.gameObject.SetActive(false);
                tributeLines[i] = tribute;
            }
        }

        /// <summary>War layers: rings by side, fronts and their lines, recent conquests and tribute lines.</summary>
        void RefreshWars(World w)
        {
            if (warRings.Length != w.Sites.Count) return;
            bool mode = Mode == MapMode.Wars;
            var hw = HighlightWar > 0 && HighlightWar <= w.Wars.Count ? w.Wars[HighlightWar - 1] : null;
            var recent = mode ? RecentlyConquered(w) : null;
            for (int i = 0; i < warRings.Length; i++)
            {
                var s = SettlementAt(w, w.Sites[i]);
                float d = Mathf.Max(discs[i].transform.localScale.x, MinDiameter);
                Vector2 c = discs[i].transform.localPosition;

                // Rings: the highlighted war's sides (any mode), else in Wars mode every member of a polity at war.
                int pid = s != null ? HistoryRecorder.PolityOfLive(w, s) : 0;
                War war = null;
                if (hw != null) { if (pid > 0 && (pid == hw.Attacker || pid == hw.Defender)) war = hw; }
                else if (mode && pid > 0) war = WarSystem.Of(w, w.Polities[pid - 1]);
                warRings[i].gameObject.SetActive(war != null);
                warRingWar[i] = war != null ? war.Id : 0;
                if (war != null)
                {
                    warRings[i].color = pid == war.Attacker ? AttackerColor : DefenderColor;
                    float r = d + 0.2f;
                    warRings[i].transform.localScale = new Vector3(r, r, 1);
                }

                // Front: shown for active wars (all in Wars mode, the highlighted one in any mode).
                var fw = s != null ? FrontWarOf(w, s) : null;
                bool front = fw != null && (mode || fw == hw);
                frontMarks[i].gameObject.SetActive(front);
                int from = front ? FrontSource(w, fw) : 0;
                frontFrom[i] = from;
                frontLines[i].gameObject.SetActive(from > 0);
                if (from > 0)
                {
                    var a = w.Sites[w.Settlements[from - 1].SiteId - 1];
                    PlaceLine(frontLines[i].transform, new Vector2((float)a.X, (float)a.Y), c, FrontLineWidth);
                }

                bool conquered = mode && s != null && recent.Contains(s.Id);
                conquestMarks[i].gameObject.SetActive(conquered);
                if (conquered) conquestMarks[i].localPosition = c + new Vector2(0, -d * 0.5f - ConquestSize * 0.35f);

                // Tribute: from a standing polity's capital to the capital of the polity it pays.
                var pol = s != null && pid > 0 ? w.Polities[pid - 1] : null;
                int to = mode && pol != null && pol.Capital == s.Id && TributeActive(w, pol) ? pol.TributeTo : 0;
                tributeTo[i] = to;
                tributeLines[i].gameObject.SetActive(to > 0);
                if (to > 0)
                {
                    var b = w.Sites[w.Settlements[w.Polities[to - 1].Capital - 1].SiteId - 1];
                    PlaceLine(tributeLines[i], c, new Vector2((float)b.X, (float)b.Y), TributeWidth);
                }
            }
        }

        static void PlaceLine(Transform t, Vector2 a, Vector2 b, float width)
        {
            var d = b - a;
            t.localPosition = (a + b) * 0.5f;
            t.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            t.localScale = new Vector3(d.magnitude, width, 1);
        }

        /// <summary>Wars mode: a settlement of a polity at war in its polity's full colour; others muted.</summary>
        public static Color WarsColor(World w, Settlement s)
        {
            int pid = HistoryRecorder.PolityOfLive(w, s);
            var c = PolityColor(pid);
            return pid > 0 && w.Polities[pid - 1].AtWar > 0 ? c : Muted(c);
        }

        public static Color Muted(Color c) { return Color.Lerp(c, MuteColor, MuteAmount); }

        /// <summary>The active war whose front is this live settlement (War.Front), or null.</summary>
        public static War FrontWarOf(World w, Settlement s)
        {
            if (s == null || !s.Alive) return null;
            foreach (var war in w.Wars) if (!war.Ended && war.Front == s.Id) return war;
            return null;
        }

        /// <summary>
        /// Where a front line starts: the live attacking member (not the front itself) linked to the front and nearest
        /// it, else the nearest live attacking member anywhere (ties: lower id); 0 when the war has no front or the
        /// attacker no other member.
        /// </summary>
        public static int FrontSource(World w, War war)
        {
            if (war == null || war.Front <= 0 || war.Front > w.Settlements.Count) return 0;
            var front = w.Settlements[war.Front - 1];
            var fs = w.Sites[front.SiteId - 1];
            int best = 0; bool bestLinked = false; double bestD = double.MaxValue;
            var linked = new HashSet<int>();
            foreach (var (o, _) in Links.Neighbours(w, front)) linked.Add(o.Id);
            foreach (var s in w.Settlements)
            {
                if (!s.Alive || s.Id == front.Id || s.PolityId != war.Attacker) continue;
                var site = w.Sites[s.SiteId - 1];
                double dx = site.X - fs.X, dy = site.Y - fs.Y, d = dx * dx + dy * dy;
                bool isLinked = linked.Contains(s.Id);
                if (best == 0 || (isLinked && !bestLinked) || (isLinked == bestLinked && d < bestD)) { best = s.Id; bestLinked = isLinked; bestD = d; }
            }
            return best;
        }

        /// <summary>A polity pays tribute now: standing, owing a standing polity, before TributeUntil.</summary>
        public static bool TributeActive(World w, Polity pol)
        {
            return pol != null && !pol.Ended && pol.TributeTo > 0 && pol.TributeTo <= w.Polities.Count && w.Season < pol.TributeUntil && !w.Polities[pol.TributeTo - 1].Ended;
        }

        /// <summary>Live settlements conquered (a Conquest event) within RecentConquestYears, from the end of the chronicle back.</summary>
        public static HashSet<int> RecentlyConquered(World w)
        {
            var set = new HashSet<int>();
            int since = w.Season - 4 * RecentConquestYears;
            for (int i = w.Chronicle.Count - 1; i >= 0; i--)
            {
                var e = w.Chronicle[i];
                if (e.Season < since) break;
                if (e.Type == WorldEventType.Conquest && e.Settlement > 0 && w.Settlements[e.Settlement - 1].Alive) set.Add(e.Settlement);
            }
            return set;
        }

        /// <summary>The polity both live ends of a link belong to, or 0 (a realm line is drawn over it in Polity mode).</summary>
        public static int RealmOf(World w, Edge e)
        {
            var a = Links.At(w, e.A); var b = Links.At(w, e.B);
            if (a == null || b == null || !a.Alive || !b.Alive || a.PolityId <= 0 || a.PolityId != b.PolityId) return 0;
            return w.Polities[a.PolityId - 1].Ended ? 0 : a.PolityId;
        }

        /// <summary>A stable colour per polity id (golden-ratio hue steps from another start than FaithColor), grey for 0.</summary>
        public static Color PolityColor(int polityId)
        {
            if (polityId <= 0) return IndependentColor;
            float h = (float)((polityId * 0.6180339887 + 0.53) % 1.0);
            float sat = polityId % 3 == 0 ? 0.42f : polityId % 3 == 1 ? 0.52f : 0.62f, val = polityId % 2 == 0 ? 1f : 0.92f;
            return Color.HSVToRGB(h, sat, val);
        }

        /// <summary>The settlement where a technique was first invented (the settlement of World.TechFirst's event), or 0.</summary>
        public static int FirstInventor(World w, int tech)
        {
            ulong id = w.TechFirst[tech];
            if (id == 0) return 0;
            var e = EventById(w, id);
            return e != null ? e.Settlement : 0;
        }

        /// <summary>A chronicle event by id (the chronicle is in id order), or null.</summary>
        public static WorldEvent EventById(World w, ulong id)
        {
            var c = w.Chronicle;
            int lo = 0, hi = c.Count - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (c[mid].Id == id) return c[mid];
                if (c[mid].Id < id) lo = mid + 1; else hi = mid - 1;
            }
            return null;
        }

        /// <summary>The width a rivalry of strength k (0..1) is drawn at.</summary>
        public static float RivalryWidth(double k) { return RivalryMinWidth + RivalryWidthScale * Mathf.Clamp01((float)k); }

        /// <summary>A settlement's standing temple, or null.</summary>
        public static Temple StandingTemple(World w, Settlement s)
        {
            var t = ReligionSystem.TempleOf(w, s);
            return t != null && !t.Closed ? t : null;
        }

        /// <summary>Live settlements that are a religion's holy site (an idea with temples names them).</summary>
        public static HashSet<int> HolySites(World w)
        {
            var set = new HashSet<int>();
            foreach (var idea in w.Ideas)
                if (!idea.Extinct && idea.Temples > 0 && idea.HolySite > 0 && w.Settlements[idea.HolySite - 1].Alive) set.Add(idea.HolySite);
            return set;
        }

        /// <summary>
        /// The rivalry over a link: -1 when its two ends aren't live settlements with standing temples of different
        /// faiths; otherwise the strength ReligionSystem gives it (access over the link times the weaker authority).
        /// </summary>
        public static double RivalryStrength(World w, Edge e)
        {
            var a = Links.At(w, e.A); var b = Links.At(w, e.B);
            if (a == null || b == null || !a.Alive || !b.Alive) return -1;
            var ta = StandingTemple(w, a); var tb = StandingTemple(w, b);
            if (ta == null || tb == null || ta.Faith == tb.Faith) return -1;
            return Map.Access(e.Distance, w.Params) * Math.Min(ta.Authority, tb.Authority);
        }

        /// <summary>The live settlement on a site, or null.</summary>
        public static Settlement SettlementAt(World w, Site site)
        {
            if (site.SettlementId <= 0) return null;
            var s = w.Settlements[site.SettlementId - 1];
            return s.Alive ? s : null;
        }

        public enum SettlementState { Normal, Famine, RecentRiot }

        public static SettlementState StateOf(World w, Settlement s)
        {
            if (s.OpenFamine != null) return SettlementState.Famine;
            if (w.Season - s.LastRiotSeason < RecentRiotSeasons) return SettlementState.RecentRiot;
            return SettlementState.Normal;
        }

        public static Color StateColor(World w, Settlement s)
        {
            switch (StateOf(w, s))
            {
                case SettlementState.Famine: return FamineColor;
                case SettlementState.RecentRiot: return RiotColor;
                default: return NormalColor;
            }
        }

        /// <summary>A disc's colour in a map mode.</summary>
        public static Color ColorFor(World w, Settlement s, MapMode mode)
        {
            switch (mode)
            {
                case MapMode.Faith: return FaithColor(s.MajorityBelief);
                case MapMode.Technology: return TechColor(TechSystem.KnownCount(s));
                case MapMode.Soil: return SoilColor(s.SoilQuality);
                case MapMode.Polity: return PolityColor(s.PolityId > 0 && !w.Polities[s.PolityId - 1].Ended ? s.PolityId : 0);
                case MapMode.Wars: return WarsColor(w, s);
                case MapMode.Trade: return TradeColor(s.MerchantShare / Math.Max(1e-9, w.Params.MerchantShareMax));
                case MapMode.Resources: return ResourceColor(Shortfall(s));
                case MapMode.People: return PeopleDiscColor(LivingNotablesAt(s));
                default: return StateColor(w, s);
            }
        }

        static readonly Color[] TechStops = { new Color(0.22f, 0.25f, 0.42f), new Color(0.2f, 0.55f, 0.66f), new Color(0.55f, 0.82f, 0.5f), new Color(0.98f, 0.92f, 0.45f) };
        static readonly Color[] SoilStops = { new Color(0.62f, 0.33f, 0.18f), new Color(0.8f, 0.66f, 0.3f), new Color(0.36f, 0.72f, 0.34f) };

        /// <summary>Technology mode: a sequential scale from none known (dark blue) to all Techs.Count (pale yellow).</summary>
        public static Color TechColor(int known) { return Ramp(TechStops, Mathf.Clamp01(known / (float)Math.Max(1, Techs.Count))); }

        /// <summary>Soil mode: worn (SoilScaleMin or below, brown) through ochre to full quality (1, green).</summary>
        public static Color SoilColor(double quality) { return Ramp(SoilStops, Mathf.Clamp01((float)((quality - SoilScaleMin) / (1 - SoilScaleMin)))); }

        internal static Color Ramp(Color[] stops, float t)
        {
            float x = t * (stops.Length - 1);
            int i = Mathf.Min(stops.Length - 2, (int)x);
            return Color.Lerp(stops[i], stops[i + 1], x - i);
        }

        /// <summary>A stable colour per idea id (golden-ratio hue steps, so neighbouring ids differ), grey for 0.</summary>
        public static Color FaithColor(int ideaId)
        {
            if (ideaId <= 0) return NoFaithColor;
            float h = (float)((ideaId * 0.6180339887 + 0.07) % 1.0);
            float sat = ideaId % 3 == 1 ? 0.42f : 0.58f, val = ideaId % 2 == 0 ? 1f : 0.9f;
            return Color.HSVToRGB(h, sat, val);
        }

        /// <summary>A site's disc diameter in map units, and its centre.</summary>
        public float DiscDiameter(int siteIndex) { return siteIndex >= 0 && siteIndex < discs.Length ? discs[siteIndex].transform.localScale.x : 0f; }
        public Vector2 DiscCentre(int siteIndex) { return discs[siteIndex].transform.localPosition; }

        /// <summary>A map point to screen pixels (origin bottom left).</summary>
        public Vector2 MapToScreen(Vector2 mapPoint)
        {
            Vector3 p = MapCamera.WorldToScreenPoint(transform.position + new Vector3(mapPoint.x, mapPoint.y, 0));
            return new Vector2(p.x, p.y);
        }

        /// <summary>The live settlement whose disc is under a map point (generous for small discs), or 0.</summary>
        public int PickSettlement(World w, Vector2 mapPoint)
        {
            int best = 0;
            float bestD = float.MaxValue;
            for (int i = 0; i < w.Sites.Count && i < discs.Length; i++)
            {
                var s = SettlementAt(w, w.Sites[i]);
                if (s == null) continue;
                float radius = Mathf.Max(discs[i].transform.localScale.x * 0.5f, 0.24f);
                float d = Vector2.Distance(mapPoint, discs[i].transform.localPosition);
                if (d <= radius && d < bestD) { bestD = d; best = s.Id; }
            }
            return best;
        }

        Rect viewport = new Rect(0, 0, 1, 1);
        Transform sky;

        /// <summary>The camera fills the window; place it so that the whole map square, with a margin, fits the part of the
        /// window that is free of cards (in normalized screen coordinates, origin bottom left).</summary>
        public void FitCamera(Rect free)
        {
            if (MapCamera == null) return;
            if (free.width <= 0.01f || free.height <= 0.01f) free = new Rect(0, 0, 1, 1);
            viewport = free;
            MapCamera.orthographic = true;
            float half = side * 0.5f + 0.35f;
            float aspect = Mathf.Max(0.1f, MapCamera.aspect);
            // Half the window's height in map units: large enough for the square in the free part both ways.
            float size = Mathf.Max(half / free.height, half / (free.width * aspect));
            WantCamera(size, new Vector2((free.center.x - 0.5f) * 2 * size * aspect, (free.center.y - 0.5f) * 2 * size));
        }

        void PlaceCamera(float size, Vector2 off)
        {
            camSize = size; camOff = off;
            float aspect = Mathf.Max(0.1f, MapCamera.aspect);
            MapCamera.orthographicSize = size;
            MapCamera.transform.position = transform.position + new Vector3(side * 0.5f - off.x, side * 0.5f - off.y, -10f);
            MapCamera.transform.rotation = Quaternion.identity;
            if (sky != null)
            {
                sky.localPosition = new Vector3(side * 0.5f - off.x, side * 0.5f - off.y, 1);
                sky.localScale = new Vector3(2 * size * aspect, 2 * size, 1);
            }
        }

        /// <summary>The night behind the map: a deep blue sky, and small faint stars that never change (they are scenery).</summary>
        void EnsureSky()
        {
            if (sky != null) return;
            sky = NewChild("Sky", transform).transform;
            var back = NewSprite("Night", sky, skySprite, -20);
            back.transform.localScale = Vector3.one;
            var rng = new System.Random(9);
            for (int i = 0; i < 260; i++)
            {
                var star = NewSprite("Star", sky, discSprite, -19);
                float d = 0.0012f + 0.0022f * (float)rng.NextDouble();
                star.transform.localPosition = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, 0);
                star.transform.localScale = new Vector3(d * 0.6f, d, 1);
                star.color = new Color(0.85f, 0.9f, 1f, 0.12f + 0.4f * (float)rng.NextDouble());
            }
        }

        /// <summary>A screen pixel position (origin bottom left) to map units.</summary>
        public Vector2 ScreenToMap(Vector2 screen)
        {
            Vector3 p = MapCamera.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 10f)) - transform.position;
            return new Vector2(p.x, p.y);
        }

        // ---------- helpers ----------

        SpriteRenderer NewSprite(string name, Transform parent, Sprite sprite, int order)
        {
            var sr = NewChild(name, parent).AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingOrder = order;
            if (SpriteMaterial != null) sr.sharedMaterial = SpriteMaterial;
            return sr;
        }

        static GameObject NewChild(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go;
        }

        static void DestroyChild(Component c)
        {
            if (c == null) return;
            if (Application.isPlaying) Destroy(c.gameObject); else DestroyImmediate(c.gameObject);
        }

        static void EnsureSprites()
        {
            if (discSprite == null) discSprite = MakeCircle("CivSim disc", 64, 0f);
            if (ringSprite == null) ringSprite = MakeCircle("CivSim ring", 64, 0.78f);
            if (starSprite == null) starSprite = MakeStar("CivSim star", 64);
            if (triangleSprite == null) triangleSprite = MakeTriangle("CivSim triangle", 64);
            if (glowSprite == null) glowSprite = MakeShade("CivSim glow", 128, 128, (x, y) => { float d = Mathf.Clamp01(1 - Mathf.Sqrt(x * x + y * y)); return new Color(1, 1, 1, d * d * d); });
            if (skySprite == null) skySprite = MakeShade("CivSim sky", 256, 256, (x, y) =>
            {
                float d = Mathf.Clamp01(Mathf.Sqrt((x + 0.1f) * (x + 0.1f) + (y - 0.1f) * (y - 0.1f)) / 1.35f);
                return Color.Lerp(new Color(0.105f, 0.15f, 0.375f), new Color(0.04f, 0.063f, 0.16f), d * d * (3 - 2 * d));
            });
            if (reticleSprite == null) reticleSprite = MakeShade("CivSim reticle", 256, 256, (x, y) =>
            {
                float d = Mathf.Sqrt(x * x + y * y), px = 1 / 128f;
                float ring = Mathf.Clamp01((0.026f - Mathf.Abs(d - 0.66f)) / px + 0.5f);
                float along = Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)), across = Mathf.Min(Mathf.Abs(x), Mathf.Abs(y));
                float tick = Mathf.Clamp01((0.026f - across) / px + 0.5f) * Mathf.Clamp01((along - 0.78f) / px + 0.5f) * Mathf.Clamp01((0.97f - along) / px + 0.5f);
                return new Color(1, 1, 1, Mathf.Max(ring, tick));
            });
            if (squareSprite == null)
            {
                var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = "CivSim square", filterMode = FilterMode.Bilinear };
                var px = new Color32[16];
                for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, 255);
                tex.SetPixels32(px); tex.Apply();
                squareSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
            }
        }

        /// <summary>A sprite one map unit across from a colour at each point (x and y from -1 to 1).</summary>
        static Sprite MakeShade(string name, int width, int height, Func<float, float, Color> at)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false) { name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[width * height];
            var dither = new System.Random(1); // a slow gradient shows its steps without it
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    var c = at((x + 0.5f) / width * 2 - 1, (y + 0.5f) / height * 2 - 1) * 255f;
                    float n = (float)dither.NextDouble();
                    px[y * width + x] = new Color32((byte)Mathf.Min(255, c.r + n), (byte)Mathf.Min(255, c.g + n), (byte)Mathf.Min(255, c.b + n), (byte)Mathf.Clamp(c.a, 0, 255));
                }
            tex.SetPixels32(px); tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), width);
        }

        /// <summary>A white five-pointed star one map unit across, with a dark rim, anti-aliased.</summary>
        static Sprite MakeStar(string name, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[size * size];
            float c = (size - 1) * 0.5f, outer = size * 0.5f - 1f, inner = outer * 0.45f;
            // The star's edge in polar form: straight lines between the outer and inner vertices.
            var verts = new Vector2[10];
            for (int k = 0; k < 10; k++)
            {
                float a = Mathf.PI / 2 + k * Mathf.PI / 5, r = k % 2 == 0 ? outer : inner;
                verts[k] = new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r);
            }
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    var p = new Vector2(x - c, y - c);
                    // Signed distance: positive inside, using the distance to the nearest edge.
                    float d = float.MaxValue;
                    for (int k = 0; k < 10; k++) d = Mathf.Min(d, SegmentDistance(p, verts[k], verts[(k + 1) % 10]));
                    bool inside = Inside(p, verts);
                    float sd = inside ? d : -d;
                    float a = Mathf.Clamp01(sd + 0.5f);
                    float rim = Mathf.Clamp01(sd - 3.5f + 0.5f); // 1 well inside, 0 on the rim
                    byte v = (byte)(40 + 215 * rim);
                    px[y * size + x] = new Color32(v, v, v, (byte)(a * 255));
                }
            tex.SetPixels32(px); tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        }

        /// <summary>A white downward triangle one map unit across, with a dark rim, anti-aliased.</summary>
        static Sprite MakeTriangle(string name, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[size * size];
            float c = (size - 1) * 0.5f, r = size * 0.5f - 1f;
            var verts = new[] { new Vector2(-r, r * 0.8f), new Vector2(r, r * 0.8f), new Vector2(0, -r) };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    var p = new Vector2(x - c, y - c);
                    float d = float.MaxValue;
                    for (int k = 0; k < 3; k++) d = Mathf.Min(d, SegmentDistance(p, verts[k], verts[(k + 1) % 3]));
                    float sd = Inside(p, verts) ? d : -d;
                    float a = Mathf.Clamp01(sd + 0.5f);
                    float rim = Mathf.Clamp01(sd - 4f + 0.5f);
                    byte v = (byte)(40 + 215 * rim);
                    px[y * size + x] = new Color32(v, v, v, (byte)(a * 255));
                }
            tex.SetPixels32(px); tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        }

        static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return Vector2.Distance(p, a + t * ab);
        }

        static bool Inside(Vector2 p, Vector2[] poly)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                if ((poly[i].y > p.y) != (poly[j].y > p.y) && p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x)
                    inside = !inside;
            return inside;
        }

        /// <summary>A white circle (or ring, when inner > 0) one map unit across, anti-aliased at the edge.</summary>
        static Sprite MakeCircle(string name, int size, float inner)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[size * size];
            float c = (size - 1) * 0.5f, r = size * 0.5f - 1f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                    float a = Mathf.Clamp01(r - d + 0.5f);
                    if (inner > 0) a *= Mathf.Clamp01(d - inner * r + 0.5f);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            tex.SetPixels32(px); tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        }
    }
}
