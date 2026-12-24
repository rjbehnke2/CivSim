using System.Collections.Generic;
using CivSim.Core.Simulation;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>The vase's map: the world's square pressed into the round bowl of a cup, towns as black figures on the clay,
    /// the lands of realms and faiths in slips of a few colours with a pattern each (VaseLand), and round it the band of
    /// keys that fills as time runs out (VaseRing).</summary>
    public sealed class GreekVaseMap : MapSkin
    {
        const float Spread = 1.12f; // the radius the sites reach, against the square's half side
        const float Inset = 0.905f; // the same against the bowl's radius: names and discs keep off its edge
        const float HeartSize = 0.64f, CapitalSize = 0.6f;
        const string Ware = "ware", Key = "key", Edged = "edged", Cased = "cased", Band = "band", Glaze = "glaze";
        const float KeyWidth = 43, KeyTall = 35; // what the key's strokes are drawn in

        static readonly Color Black = SkinPalette.Rgb(0x17110e), Clay = SkinPalette.Rgb(0xdd7a44), Waiting = SkinPalette.Rgb(0x5a3524);

        Transform backdrop;
        VaseLand land;
        VaseLand.Paint[] paint;
        readonly Dictionary<int, int> realmPatterns = new Dictionary<int, int>(), faithPatterns = new Dictionary<int, int>();
        SpriteRenderer[] keys, hearts, capitals;
        SpriteRenderer newest;
        VaseRing.Span span;
        World world;

        /// <summary>The bowl's radius and the map's middle, in map units.</summary>
        public float Bowl { get; private set; }
        public Vector2 Middle { get; private set; }

        /// <summary>The square to a circle: the middles of its sides stay, its corners come in.</summary>
        public override Vector2 At(Vector2 site, float side)
        {
            float h = side * 0.5f, x = site.x / h - 1, y = site.y / h - 1;
            return new Vector2(h + h * Spread * x * Mathf.Sqrt(Mathf.Max(0, 1 - y * y / 2)), h + h * Spread * y * Mathf.Sqrt(Mathf.Max(0, 1 - x * x / 2)));
        }

        static float BowlOf(float side) { return side * 0.5f * Spread / Inset; }
        public override float HalfExtent(float side) { return BowlOf(side) * VaseRing.Outside; }
        public override float LinkWidth { get { return 0.02f; } }
        public override float EmptyDiameter { get { return 0.055f; } }
        public override float SelectionMargin { get { return 0.24f; } }
        public override float SelectionTurn { get { return 0; } }
        public override float TownDiameter(float people) { return Mathf.Clamp(MapView.MinDiameter + 0.15f * Mathf.Sqrt(people), 0.16f, 0.4f); }

        // ---------- the vessel ----------

        protected override void Build(World w)
        {
            world = w; realmPatterns.Clear(); faithPatterns.Clear();
            float side = View.Side;
            Bowl = BowlOf(side); Middle = new Vector2(side * 0.5f, side * 0.5f);
            int n = w.Sites.Count;
            hearts = new SpriteRenderer[n]; capitals = new SpriteRenderer[n];

            // The camera clears to the clay (what names are read against); the black of the vase is laid over all of it.
            var sr = New("Glaze", Root, Glaze, -20); backdrop = sr.transform;
            sr = New("Rim", Root, Band, -18); Put(sr, 2 * Bowl * (VaseRing.Rim + VaseRing.RimWidth / 2)); sr.color = SkinPalette.Rgb(0xd9743f);
            sr = New("Bowl", Root, Ware, -17); Put(sr, 2 * Bowl * WareEdge);

            var sites = new Vector2[n];
            for (int i = 0; i < n; i++) sites[i] = View.At(w.Sites[i]) - Middle;
            float spread = Bowl * Inset;
            land = Own(new VaseLand(View, Root, new Vector3(Middle.x, Middle.y, 0), sites, Bowl, spread * 0.185f, spread * 0.019f, -10));
            paint = new VaseLand.Paint[n];
            keys = new SpriteRenderer[0]; span = default(VaseRing.Span); newest = null;
        }

        const float WareEdge = 1.01f; // the picture against the bowl

        void Put(SpriteRenderer sr, float across) { sr.transform.localPosition = new Vector3(Middle.x, Middle.y, 1); sr.transform.localScale = new Vector3(across, across, 1); }

        public override void Place(MapSpace space)
        {
            if (backdrop == null) return;
            backdrop.localPosition = new Vector3(space.Window.center.x, space.Window.center.y, 2);
            backdrop.localScale = new Vector3(space.Window.width * 1.02f, space.Window.height * 1.02f, 1);
        }

        /// <summary>Years stand in place of some keys while the panels are there to write them.</summary>
        public bool YearsWritten { get { return yearsWritten; } set { if (yearsWritten != value) { yearsWritten = value; ShowRing(true); } } }
        bool yearsWritten;

        void ShowRing(bool again)
        {
            if (world == null || Root == null) return;
            var s = VaseRing.Of(world);
            if (s.Count != keys.Length)
            {
                foreach (var k in keys) MapView.Discard(k.gameObject);
                keys = new SpriteRenderer[s.Count];
                float tall = Bowl * VaseRing.KeyHeight, wide = tall * KeyWidth / KeyTall;
                for (int i = 0; i < s.Count; i++)
                {
                    var k = keys[i] = New("Key", Root, Key, -16);
                    var to = VaseRing.Toward((float)i / s.Count);
                    k.transform.localPosition = new Vector3(Middle.x + to.x * Bowl * VaseRing.Keys, Middle.y + to.y * Bowl * VaseRing.Keys, 0);
                    k.transform.localRotation = Quaternion.Euler(0, 0, -360f * i / s.Count);
                    k.transform.localScale = new Vector3(wide, wide, 1);
                }
                again = true;
            }
            if (!again && s.Now == span.Now && s.To == span.To && s.From == span.From) return;
            span = s;
            float now = s.Share(s.Now) * s.Count;
            newest = null;
            for (int i = 0; i < keys.Length; i++)
            {
                bool past = i < now;
                keys[i].enabled = !(yearsWritten && s.IsYear(i));
                keys[i].color = past ? Clay : Waiting;
                if (past && keys[i].enabled) newest = keys[i];
            }
        }

        // ---------- what stands on it ----------

        public override void MakeTown(int site, SpriteRenderer disc)
        {
            hearts[site] = Child("Heart", disc.transform, Disc, HeartSize);
            capitals[site] = Child("Capital", disc.transform, Ring, CapitalSize);
            capitals[site].color = SkinPalette.Rgb(0xe9a672);
        }

        SpriteRenderer Child(string name, Transform disc, string picture, float across)
        {
            var sr = New(name, disc, picture, 2);
            sr.transform.localPosition = new Vector3(0, 0, -0.01f); sr.transform.localScale = new Vector3(across, across, 1);
            sr.enabled = false;
            return sr;
        }

        /// <summary>Views whose colours are the land's: the towns on it stay black.</summary>
        static bool Painted(MapView.MapMode m) { return m == MapView.MapMode.Polity || m == MapView.MapMode.Faith || m == MapView.MapMode.Wars; }

        public override void ShowTown(in TownLook t, SpriteRenderer disc)
        {
            bool realms = View.Mode == MapView.MapMode.Polity || View.Mode == MapView.MapMode.Wars;
            disc.color = t.Town == null ? new Color(Black.r, Black.g, Black.b, 0.7f) : t.Selected ? Skin.Palette.Selection : Black;
            var heart = hearts[t.Site];
            heart.enabled = t.Town != null && !Painted(View.Mode) && t.Color != Skin.Palette.Normal;
            heart.color = t.Color;
            if (t.Selected && !heart.enabled) { heart.enabled = true; heart.color = Black; }
            capitals[t.Site].enabled = t.Town != null && realms && t.Capital;
        }

        public override void ShowCapital(SpriteRenderer outline, SpriteRenderer mark, Color realm) { outline.enabled = mark.enabled = false; }
        public override void ShowRealmLine(SpriteRenderer line, Color realm) { line.color = Black; }

        /// <summary>Marks and lines in light colours over the clay get a black edge, as a painter would give them.</summary>
        public override void Dress(string layer, SpriteRenderer sr)
        {
            switch (layer)
            {
                case "Rivalries": case "FrontLines": case "TradeLinks": case "Ties": case "Tributes": case "Dangers": case "ClosedPasses": if (sr.sprite == Sprite(Square)) sr.sprite = Sprite(Cased); break;
                case "People": if (sr.sprite == Sprite(Disc)) sr.sprite = Sprite(Edged); break;
                case "Deposits": sr.sprite = Sprite(Edged); break;
            }
        }

        public override void Refreshed(World w)
        {
            world = w;
            var mode = View.Mode;
            ShareOut(w);
            for (int i = 0; i < paint.Length; i++)
            {
                var s = MapView.SettlementAt(w, w.Sites[i]);
                var p = default(VaseLand.Paint);
                if (s != null)
                {
                    int realm = mode == MapView.MapMode.Polity || mode == MapView.MapMode.Wars ? HistoryRecorder.PolityOfLive(w, s) : 0;
                    int area = mode == MapView.MapMode.Faith ? s.MajorityBelief : realm;
                    bool quiet = mode == MapView.MapMode.Wars && realm > 0 && w.Polities[realm - 1].AtWar <= 0;
                    if (area > 0) p = new VaseLand.Paint { Area = area, Color = View.TownColor(i), Pattern = quiet ? 0 : PatternFor(area, mode == MapView.MapMode.Faith), Ink = quiet ? 0.18f : 0.44f };
                    else if (mode == MapView.MapMode.Soil) { var c = MapView.SoilColor(Mathf.Round((float)s.SoilQuality * 12) / 12); p = new VaseLand.Paint { Area = 1 + Mathf.RoundToInt((float)s.SoilQuality * 12), Color = c, Ink = 0.16f }; }
                    else if (mode == MapView.MapMode.Technology && TechSystem.KnownCount(s) > 0) { int k = TechSystem.KnownCount(s); p = new VaseLand.Paint { Area = k, Color = MapView.TechColor(k), Ink = 0.16f }; }
                }
                paint[i] = p;
            }
            land.Show(paint, (int)mode);
            ShowRing(false);
        }

        /// <summary>The pattern of a realm's or a faith's land. It is the id's own (GreekVaseSkin.PatternOf) unless one with
        /// the same slip already wears that; and it is kept as long as the area has a town.</summary>
        public int PatternFor(int id, bool faith) { return (faith ? faithPatterns : realmPatterns).TryGetValue(id, out int p) ? p : GreekVaseSkin.PatternOf(id); }

        void ShareOut(World w)
        {
            var realms = new SortedSet<int>(); var faiths = new SortedSet<int>();
            foreach (var s in w.Settlements)
            {
                if (!s.Alive) continue;
                int realm = HistoryRecorder.PolityOfLive(w, s);
                if (realm > 0) realms.Add(realm);
                if (s.MajorityBelief > 0) faiths.Add(s.MajorityBelief);
            }
            Share(realms, realmPatterns); Share(faiths, faithPatterns);
        }

        public static void Share(SortedSet<int> alive, Dictionary<int, int> worn)
        {
            var gone = new List<int>();
            foreach (int id in worn.Keys) if (!alive.Contains(id)) gone.Add(id);
            foreach (int id in gone) worn.Remove(id);
            foreach (int id in alive)
            {
                if (worn.ContainsKey(id)) continue;
                int pattern = GreekVaseSkin.PatternOf(id);
                bool found = false;
                for (int strict = 1; strict >= 0 && !found; strict--) // first one unlike all of theirs, then any not theirs
                    for (int k = 0; k < GreekVaseSkin.PatternCount && !found; k++)
                    {
                        int p = GreekVaseSkin.PatternOf(id + k); bool free = true;
                        foreach (var other in worn)
                            if ((other.Value == p || strict == 1 && GreekVaseSkin.NearlyAlike(other.Value, p)) && GreekVaseSkin.SameSlip(id, other.Key)) { free = false; break; }
                        if (free) { pattern = p; found = true; }
                    }
                worn[id] = pattern;
            }
        }

        public override void Tick() { if (land != null) land.Tick(); }
        public override void Finish() { if (land != null) land.Finish(); }

        // ---------- motion ----------

        /// <summary>The key being filled warms and cools while time runs: the only thing here that moves by itself.</summary>
        public override void Animate(World w, float dt, float clock, bool playing)
        {
            if (newest != null) newest.color = playing ? Color.Lerp(Clay, SkinPalette.Rgb(0xffc890), 0.5f - 0.5f * Mathf.Cos(clock * 2.2f)) : Clay;
        }

        public override void Still() { if (newest != null) newest.color = Clay; }

        // ---------- the pictures ----------

        static float Soft(float d) { return Mathf.Clamp01(d + 0.5f); }

        protected override void DrawSprites()
        {
            base.DrawSprites();
            // The bowl: fired clay, a little darker toward its edge, with a fine line of glaze just inside it.
            const int N = 1400;
            var inner = SkinPalette.Rgb(0xdf7d47); var outer = SkinPalette.Rgb(0xcf6a36); var line = SkinPalette.Rgb(0x17110e);
            Draw(Ware, N, N, (x, y) =>
            {
                float d = Mathf.Sqrt(x * x + y * y) * WareEdge, px = 2 * WareEdge / N;
                var c = Color.Lerp(inner, outer, Mathf.Clamp01((d - 0.6f) / 0.4f));
                c *= 1 + 0.005f * Mathf.Sin(d * 190 + 3 * Mathf.Sin(x * 3 + y * 2)); // the wheel's marks
                c = Color.Lerp(c, line, 0.75f * Soft((0.0022f - Mathf.Abs(d - 0.984f)) / px));
                c.a = Soft((1 - d) / (1.2f * px));
                return c;
            });
            Plot(Glaze, 4, (x, y) => Black); // as a picture: a tint this dark is rounded to a redder black
            Draw(Band, N, N, (x, y) =>
            {
                float d = Mathf.Sqrt(x * x + y * y), px = 2f / N;
                float wide = VaseRing.RimWidth / (VaseRing.Rim + VaseRing.RimWidth / 2);
                return new Color(1, 1, 1, Soft((1 - d) / px - 1) * Soft((d - (1 - wide)) / px));
            });
            // One key of the band: up, over, down, back and into itself.
            var turn = new[] { new Vector2(2.5f, 34), new Vector2(2.5f, 5), new Vector2(40.5f, 5), new Vector2(40.5f, 27), new Vector2(16.5f, 27), new Vector2(16.5f, 16), new Vector2(29, 16) };
            Draw(Key, (int)KeyWidth * 2, (int)KeyTall * 2, (x, y) =>
            {
                var p = new Vector2((x + 1) / 2 * KeyWidth, (1 - y) / 2 * KeyTall);
                float d = 99;
                for (int i = 0; i + 1 < turn.Length; i++)
                {
                    Vector2 a = Vector2.Min(turn[i], turn[i + 1]), b = Vector2.Max(turn[i], turn[i + 1]);
                    float dx = Mathf.Max(a.x - p.x, p.x - b.x), dy = Mathf.Max(a.y - p.y, p.y - b.y);
                    d = Mathf.Min(d, Mathf.Max(dx, dy)); // square ends and corners
                }
                float edge = Mathf.Min(Mathf.Min(p.x, KeyWidth - p.x), Mathf.Min(p.y, KeyTall - p.y));
                return new Color(1, 1, 1, Soft((2.4f - d) * 2) * Soft(edge * 2 - 0.5f));
            });
            // White with a black edge, so that any tint stands off the clay (a tint leaves black black).
            Color Mixed(float white, float all) { return new Color(white, white, white, all); }
            Draw(Edged, 64, 64, (x, y) => { float d = Mathf.Sqrt(x * x + y * y); return Mixed(Soft((0.7f - d) * 32), Soft((0.97f - d) * 32)); });
            Draw(Ring, 128, 128, (x, y) =>
            {
                float d = Mathf.Sqrt(x * x + y * y);
                return Mixed(Soft((0.075f - Mathf.Abs(d - 0.86f)) * 64), Soft((0.125f - Mathf.Abs(d - 0.86f)) * 64));
            });
            Draw(Reticle, 128, 128, (x, y) =>
            {
                float d = Mathf.Sqrt(x * x + y * y);
                return Mixed(Soft((0.075f - Mathf.Abs(d - 0.87f)) * 64), Soft((0.115f - Mathf.Abs(d - 0.87f)) * 64));
            });
            Draw(Cased, 32, 32, (x, y) => Mixed(Mathf.Abs(y) < 0.56f ? 1 : 0, 1));
            Draw(Glow, 64, 64, (x, y) => { float d = Mathf.Sqrt(x * x + y * y); return Mixed(Soft((0.34f - d) * 32), Soft((0.5f - d) * 32)); });
            Draw(Pulse, 256, 256, (x, y) =>
            {
                float d = Mathf.Sqrt(x * x + y * y);
                return Mixed(Soft((0.028f - Mathf.Abs(d - 0.93f)) * 128), Soft((0.045f - Mathf.Abs(d - 0.93f)) * 128));
            });
        }
    }
}
