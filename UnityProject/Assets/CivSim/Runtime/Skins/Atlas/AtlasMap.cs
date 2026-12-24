using CivSim.Core.Simulation;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>
    /// The atlas's map: a grey-green sea, pale land, and what the view shows washed over it in colour (realms, realms at
    /// war, faiths, learning, soil); towns as paper discs edged in ink, capitals as black squares, links as dotted lines.
    /// Over all of it a grid of squares that belongs to the land, not the window, so a town's square (Square) never
    /// changes; AtlasPanels letters it along the frame.
    /// </summary>
    public sealed class AtlasMap : MapSkin
    {
        const string Town = "town", Capital = "capital", CapitalPicked = "capital picked", Dots = "dots";
        const float DotStep = 0.06f; // map units from dot to dot
        const int DotsAcross = 8, Lines = 40;
        /// <summary>Squares down the map, and columns left of its middle: the land lies in C to H.</summary>
        public const int Rows = 6, ColumnsLeft = 5;
        const float Beyond = 0.5f; // map units of sea round the outermost sites

        static readonly Color Ground = SkinPalette.Rgb(0xeef0e4), Paper = SkinPalette.Rgb(0xf6f6ee), Ink = SkinPalette.Rgb(0x1c2b36), Red = SkinPalette.Rgb(0xa8321f);

        AtlasLand land;
        SpriteRenderer[] across, down;
        Color[] colors;

        public AtlasLand Land { get { return land; } }

        public override float HalfExtent(float side) { return side * 0.5f + Beyond; }
        public override float EmptyDiameter { get { return 0.055f; } }
        public override float SelectionMargin { get { return 0.15f; } }
        public override float SelectionTurn { get { return 0; } }

        // ---------- the squares ----------

        /// <summary>A square's side, and where the lines between A and what is left of it, and over row 1, are.</summary>
        public static float SquareSide(float side) { return (side + 2 * Beyond) / Rows; }
        public static Vector2 Corner(float side) { float s = SquareSide(side); return new Vector2(side * 0.5f - ColumnsLeft * s, side * 0.5f + Rows * 0.5f * s); }

        /// <summary>The square a place is in, as an index has it: "G4".</summary>
        public static string SquareOf(Vector2 at, float side)
        {
            float s = SquareSide(side); var c = Corner(side);
            return Column(Mathf.FloorToInt((at.x - c.x) / s)) + (1 + Mathf.FloorToInt((c.y - at.y) / s));
        }

        public static string Column(int i) { return i < 0 ? "" : i < 26 ? ((char)('A' + i)).ToString() : Column(i / 26 - 1) + (char)('A' + i % 26); }

        // ---------- pictures ----------

        protected override void DrawSprites()
        {
            base.DrawSprites();
            Plot(Town, 64, (x, y) => // white, so that it takes the town's colour; the edge stays ink
            {
                float d = Mathf.Sqrt((x - 31.5f) * (x - 31.5f) + (y - 31.5f) * (y - 31.5f));
                return Rim(Mathf.Clamp01(31 - d + 0.5f), Mathf.Clamp01(d - 26.5f + 0.5f));
            });
            Plot(Capital, 64, (x, y) => Seat(x, y, Ink));
            Plot(CapitalPicked, 64, (x, y) => Seat(x, y, Red));
            Draw(Reticle, 128, 128, (x, y) => { float d = Mathf.Sqrt(x * x + y * y); return new Color(1, 1, 1, Mathf.Clamp01((0.065f - Mathf.Abs(d - 0.92f)) * 64 + 0.5f)); });
            Draw(Dots, DotsAcross * 10, 10, (x, y) =>
            {
                float px = (x + 1) * 0.5f * DotsAcross * 10 % 10 - 5, py = y * 5;
                return new Color(1, 1, 1, Mathf.Clamp01(1.75f - Mathf.Sqrt(px * px + py * py) + 0.5f));
            });
        }

        static Color32 Rim(float alpha, float ink)
        {
            Color c = Color.Lerp(Color.white, Ink, ink); c.a = alpha;
            return c;
        }

        static Color32 Seat(int x, int y, Color square)
        {
            float dx = Mathf.Abs(x - 31.5f), dy = Mathf.Abs(y - 31.5f), d = Mathf.Sqrt(dx * dx + dy * dy);
            Color c = Color.Lerp(square, Paper, Mathf.Clamp01(10.5f - d + 0.5f));
            c.a = Mathf.Clamp01(28 - Mathf.Max(dx, dy) + 0.5f);
            return c;
        }

        // ---------- the map ----------

        protected override void Build(World w)
        {
            colors = new Color[w.Sites.Count];
            var at = new Vector2[w.Sites.Count];
            for (int i = 0; i < at.Length; i++) at[i] = View.At(w.Sites[i]);
            land = Own(new AtlasLand(View, Root, at, Ground, -10));
            across = new SpriteRenderer[Lines]; down = new SpriteRenderer[Lines];
            for (int i = 0; i < Lines; i++) { across[i] = Rule(); down[i] = Rule(); }
        }

        SpriteRenderer Rule()
        {
            var sr = New("Rule", Root, MapSkin.Square, -9);
            sr.color = new Color(Ink.r, Ink.g, Ink.b, 0.2f);
            return sr;
        }

        public override void Place(MapSpace space)
        {
            if (across == null || across.Length == 0 || across[0] == null) return;
            float s = SquareSide(View.Side), thin = 1.1f * space.Pixel; var c = Corner(View.Side); var win = space.Window;
            int x = Mathf.CeilToInt((win.xMin - c.x) / s), y = Mathf.CeilToInt((win.yMin - c.y) / s);
            for (int i = 0; i < Lines; i++)
            {
                float lx = c.x + (x + i) * s, ly = c.y + (y + i) * s;
                Put(down[i], lx < win.xMax, new Vector2(lx, win.center.y), new Vector2(thin, win.height));
                Put(across[i], ly < win.yMax, new Vector2(win.center.x, ly), new Vector2(win.width, thin));
            }
        }

        static void Put(SpriteRenderer r, bool on, Vector2 at, Vector2 size)
        {
            if (r.enabled != on) r.enabled = on;
            if (!on) return;
            r.transform.localPosition = at; r.transform.localScale = new Vector3(size.x, size.y, 1);
        }

        /// <summary>Links as dotted lines.</summary>
        public override void MakeLink(SpriteRenderer line, float length)
        {
            var c = line.color;
            Tile(line, length, Dots, DotStep).color = c;
        }

        /// <summary>Towns are blank where the land under them has the colour, and coloured where it has not.</summary>
        bool Areas { get { return View.Mode == MapView.MapMode.Polity || View.Mode == MapView.MapMode.Wars; } }

        public override void ShowTown(in TownLook t, SpriteRenderer disc)
        {
            if (t.Town == null) { disc.sprite = Sprite(Disc); disc.color = new Color(Ink.r, Ink.g, Ink.b, 0.45f); return; }
            bool seat = t.Capital && Areas;
            disc.sprite = Sprite(seat ? t.Selected ? CapitalPicked : Capital : Town);
            disc.color = seat ? Color.white : Areas ? t.Selected ? Red : Paper : t.Color;
        }

        /// <summary>The town's own disc is the square.</summary>
        public override void ShowCapital(SpriteRenderer outline, SpriteRenderer mark, Color realm) { outline.enabled = mark.enabled = false; }

        /// <summary>A thin line in the realm's colour, darkened: the land already joins its towns.</summary>
        public override void ShowRealmLine(SpriteRenderer line, Color realm)
        {
            Color.RGBToHSV(realm, out float h, out float s, out float v);
            var c = Color.HSVToRGB(h, Mathf.Min(1, s * 1.35f), v * 0.62f); c.a = 0.55f;
            line.color = c;
        }

        public override void Refreshed(World w)
        {
            for (int i = 0; i < colors.Length; i++) colors[i] = Color.clear;
            foreach (var s in w.Settlements)
            {
                if (!s.Alive) continue;
                int i = s.SiteId - 1;
                switch (View.Mode)
                {
                    case MapView.MapMode.Polity:
                    {
                        int pol = HistoryRecorder.PolityOfLive(w, s);
                        if (pol > 0) colors[i] = Tint(Skin.Palette.Polity(pol), 0.86f);
                        break;
                    }
                    case MapView.MapMode.Wars:
                    {
                        int pol = HistoryRecorder.PolityOfLive(w, s);
                        if (pol > 0) colors[i] = w.Polities[pol - 1].AtWar > 0 ? Tint(Skin.Palette.Polity(pol), 0.9f) : Tint(Skin.Palette.Polity(pol), 0.22f);
                        break;
                    }
                    case MapView.MapMode.Faith: if (s.MajorityBelief > 0) colors[i] = Tint(View.TownColor(i), 0.5f); break;
                    case MapView.MapMode.Technology: colors[i] = Tint(View.TownColor(i), 0.62f); break;
                    // Soil wears a little every year: in the legend's bands the land is painted again only when one is crossed.
                    case MapView.MapMode.Soil: colors[i] = Tint(MapView.SoilColor(Mathf.Clamp(Mathf.Floor((float)s.SoilQuality * 10), 5, 9) / 10 + 0.05f), 0.62f); break;
                }
            }
            land.Show(colors);
        }

        static Color Tint(Color c, float a) { c.a = a; return c; }

        public override void Tick() { if (land != null) land.Tick(); }
        public override void Finish() { if (land != null) land.Finish(); }
    }
}
