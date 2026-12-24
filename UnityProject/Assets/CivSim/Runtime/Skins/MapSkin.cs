using System;
using System.Collections.Generic;
using CivSim.Core.Simulation;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>One town or empty site as the map wants it shown: what it stands for, not how it looks.</summary>
    public struct TownLook
    {
        /// <summary>World.Sites index (0-based).</summary>
        public int Site;
        /// <summary>The live town there, or null for an empty site.</summary>
        public Settlement Town;
        /// <summary>Its colour in this view, and the disc's diameter in map units (already set on the disc).</summary>
        public Color Color;
        public float Diameter;
        /// <summary>The capital of a standing realm; the town selected.</summary>
        public bool Capital, Selected;
    }

    /// <summary>Where the camera is, in map units: the whole window, and the part of it free of cards.</summary>
    public struct MapSpace
    {
        public Rect Window, Free;
        /// <summary>Map units a screen pixel covers.</summary>
        public float Pixel;
    }

    /// <summary>
    /// How a skin draws the map. MapView keeps what the map means: a disc per site, a line per link, and the layers over
    /// them (temples, wars, trade, people, the player's marks), in the palette's colours. A MapSkin draws the ground they
    /// stand on (Build, under Root), dresses the discs, links, capitals and realm lines, and may bend the map's shape (At).
    ///
    /// Its pictures are drawn in code by DrawSprites, on a worker thread (so no Unity objects there), and turned into
    /// sprites when the skin is put on. All it makes through New, Draw and MapLand is let go of when the skin is taken off;
    /// anything else must be destroyed in Release.
    ///
    /// The sizes, places and rotations of the renderers it is handed belong to MapView, which reads them back: change their
    /// sprite, colour, or enabled, or add children, and leave the transform alone.
    /// Sorting orders: scenery -20 to -2, discs' surroundings -1, links 0, lines over links and pulses 1, discs 2, rings 3,
    /// marks 4 to 13.
    /// </summary>
    public class MapSkin
    {
        /// <summary>The pictures every skin must have, which MapView's own layers use. A skin may draw any of them again
        /// under the same name, and more of its own. Each is white (or shaded) and one map unit across.</summary>
        public const string Disc = "disc", Square = "square", Ring = "ring", Star = "star", Triangle = "triangle", Glow = "glow", Reticle = "reticle", Pulse = "pulse";

        sealed class Picture { public int Width, Height; public Color32[] Pixels; public Sprite Sprite; }

        readonly Dictionary<string, Picture> pictures = new Dictionary<string, Picture>();
        readonly List<IDisposable> owned = new List<IDisposable>();
        bool prepared;

        protected MapView View { get; private set; }
        protected Skin Skin { get; private set; }
        /// <summary>The scenery's parent, emptied before each Build.</summary>
        protected Transform Root { get; private set; }

        // ---------- what a skin may set ----------

        /// <summary>How wide links are, in map units.</summary>
        public virtual float LinkWidth { get { return 0.014f; } }
        /// <summary>Half the height and width of the map the camera must fit in the free space, for a map square of this side.</summary>
        public virtual float HalfExtent(float side) { return side * 0.5f + 0.35f; }
        /// <summary>Where a site is drawn: its place in the square (0 to side both ways) to map units. Everything on the
        /// map follows. Keep neighbours neighbours, and the middle in the middle.</summary>
        public virtual Vector2 At(Vector2 site, float side) { return site; }
        /// <summary>A town's diameter; people is its population against an ordinary town's.</summary>
        public virtual float TownDiameter(float people) { return Mathf.Clamp(MapView.MinDiameter + 0.13f * Mathf.Sqrt(people), MapView.MinDiameter, 0.42f); }
        public virtual float EmptyDiameter { get { return 0.05f; } }
        /// <summary>The selection ring: how much wider than the disc, and how fast it turns (degrees a second).</summary>
        public virtual float SelectionMargin { get { return 0.45f; } }
        public virtual float SelectionTurn { get { return 9; } }

        /// <summary>A new map (a world was made, links were added, or the skin was put on): put the scenery under Root.</summary>
        protected virtual void Build(World w) { }
        /// <summary>A disc was made: add children to it here, or change its sprite.</summary>
        public virtual void MakeTown(int site, SpriteRenderer disc) { }
        /// <summary>The world, view or selection changed: show a town (or an empty site).</summary>
        public virtual void ShowTown(in TownLook t, SpriteRenderer disc) { disc.color = t.Color; }
        /// <summary>A link's line was made, this long.</summary>
        public virtual void MakeLink(SpriteRenderer line, float length) { }
        /// <summary>Realms and Wars views: a capital's square (mark) over its edge (outline); Realms view: the line over a
        /// link inside a realm. Turn off the renderers (enabled) to show them another way.</summary>
        public virtual void ShowCapital(SpriteRenderer outline, SpriteRenderer mark, Color realm) { mark.color = realm; }
        public virtual void ShowRealmLine(SpriteRenderer line, Color realm) { line.color = realm; }
        /// <summary>Any other sprite of MapView's was made; layer is its group's name ("Temples", "HolySites", "WarRings",
        /// "Fronts", "TradeLinks", "Roads", "Markets", "People", "Reach", ...). Its colour is set after this.</summary>
        public virtual void Dress(string layer, SpriteRenderer sr) { }
        /// <summary>The whole map was refreshed: recolour land and the like (View.TownColor and View.IsTown tell each site's).</summary>
        public virtual void Refreshed(World w) { }
        /// <summary>The camera moved (each frame of a glide): scenery that fills the window follows it here.</summary>
        public virtual void Place(MapSpace space) { }
        /// <summary>Every frame, whatever the settings: take in what workers have finished.</summary>
        public virtual void Tick() { }
        /// <summary>Wait for work still going on, so that the picture is whole (the check and captures).</summary>
        public virtual void Finish() { }
        /// <summary>One frame, only while the player's Motion setting is on.</summary>
        public virtual void Animate(World w, float dt, float clock, bool playing) { }
        /// <summary>Motion was turned off: everything where it belongs, at once.</summary>
        public virtual void Still() { }
        /// <summary>The skin is coming off: destroy what New, Draw and Own did not make.</summary>
        protected virtual void Release() { }

        /// <summary>Draw the pictures with Draw and Plot. Runs on a worker thread; call the base first.</summary>
        protected virtual void DrawSprites()
        {
            Plot(Disc, 64, (x, y) => Circle(x, y, 64, 0));
            Plot(Ring, 64, (x, y) => Circle(x, y, 64, 0.78f));
            Plot(Star, 64, StarPixel(64));
            Plot(Triangle, 64, TrianglePixel(64));
            Plot(Square, 4, (x, y) => new Color32(255, 255, 255, 255));
            Draw(Glow, 128, 128, (x, y) => { float d = Mathf.Clamp01(1 - Mathf.Sqrt(x * x + y * y)); return new Color(1, 1, 1, d * d * d); });
            Draw(Reticle, 256, 256, (x, y) =>
            {
                float d = Mathf.Sqrt(x * x + y * y), px = 1 / 128f;
                float ring = Mathf.Clamp01((0.026f - Mathf.Abs(d - 0.66f)) / px + 0.5f);
                float along = Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)), across = Mathf.Min(Mathf.Abs(x), Mathf.Abs(y));
                float tick = Mathf.Clamp01((0.026f - across) / px + 0.5f) * Mathf.Clamp01((along - 0.78f) / px + 0.5f) * Mathf.Clamp01((0.97f - along) / px + 0.5f);
                return new Color(1, 1, 1, Mathf.Max(ring, tick));
            });
            Draw(Pulse, 256, 256, (x, y) =>
            {
                float d = Mathf.Sqrt(x * x + y * y), edge = Mathf.Abs(d - 0.9f) / 0.05f, inner = d < 0.9f ? Mathf.Pow(d / 0.9f, 5) * 0.3f : 0;
                return new Color(1, 1, 1, d >= 1 ? 0 : Mathf.Clamp01(Mathf.Exp(-edge * edge) + inner));
            });
        }

        // ---------- tools for skins ----------

        /// <summary>A picture from a colour at each point (x and y from -1 to 1, y up), dithered: a slow gradient shows its
        /// steps without it. Its width is one map unit.</summary>
        protected void Draw(string name, int width, int height, Func<float, float, Color> at)
        {
            var px = new Color32[width * height];
            var dither = new System.Random(1);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    var c = at((x + 0.5f) / width * 2 - 1, (y + 0.5f) / height * 2 - 1) * 255f;
                    float n = (float)dither.NextDouble();
                    px[y * width + x] = new Color32((byte)Mathf.Clamp(c.r + n, 0, 255), (byte)Mathf.Clamp(c.g + n, 0, 255), (byte)Mathf.Clamp(c.b + n, 0, 255), (byte)Mathf.Clamp(c.a, 0, 255));
                }
            pictures[name] = new Picture { Width = width, Height = height, Pixels = px };
        }

        /// <summary>A small square picture, pixel by pixel.</summary>
        protected void Plot(string name, int size, Func<int, int, Color32> at)
        {
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) px[y * size + x] = at(x, y);
            pictures[name] = new Picture { Width = size, Height = size, Pixels = px };
        }

        /// <summary>A picture's sprite, one map unit wide.</summary>
        public Sprite Sprite(string name)
        {
            var p = pictures[name];
            if (p.Sprite != null) return p.Sprite;
            var tex = new Texture2D(p.Width, p.Height, TextureFormat.RGBA32, false)
            { name = "Kleio " + Skin.Id + " " + name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(p.Pixels); tex.Apply(false, true);
            p.Pixels = null;
            p.Sprite = UnityEngine.Sprite.Create(tex, new Rect(0, 0, p.Width, p.Height), new Vector2(0.5f, 0.5f), p.Width, 0, SpriteMeshType.FullRect);
            p.Sprite.name = tex.name;
            return p.Sprite;
        }

        /// <summary>A renderer with one of the pictures, under a parent (Root, or a renderer handed to the skin).</summary>
        protected SpriteRenderer New(string name, Transform parent, string picture, int order) { return View.MakeSprite(name, parent, Sprite(picture), order); }

        /// <summary>Lay a picture end to end along a line: a child of the line's renderer, whose own is
        /// turned off. It is this high, in map units, and keeps its proportions.</summary>
        protected SpriteRenderer Tile(SpriteRenderer line, float length, string picture, float height)
        {
            var sr = New("Tiles", line.transform, picture, line.sortingOrder);
            var s = Sprite(picture);
            float tall = s.rect.height / s.rect.width, k = height / tall; // map units a picture is wide
            sr.drawMode = SpriteDrawMode.Tiled;
            sr.size = new Vector2(length / k, tall);
            var scale = line.transform.localScale;
            sr.transform.localScale = new Vector3(k / scale.x, k / scale.y, 1);
            line.enabled = false;
            return sr;
        }

        /// <summary>Something to dispose of when the skin comes off (a MapLand, say).</summary>
        protected T Own<T>(T thing) where T : IDisposable { owned.Add(thing); return thing; }

        // ---------- MapView's side ----------

        /// <summary>Draw the pictures. Safe on a worker thread; the only slow part of putting a skin on.</summary>
        public void Prepare(Skin skin)
        {
            if (prepared) return;
            Skin = skin;
            DrawSprites();
            prepared = true;
        }

        internal void Attach(MapView view, Skin skin) { Prepare(skin); View = view; }

        internal void Rebuild(World w, Transform root)
        {
            foreach (var o in owned) o.Dispose();
            owned.Clear();
            Root = root;
            Build(w);
        }

        internal void Detach()
        {
            Release();
            foreach (var o in owned) o.Dispose();
            owned.Clear();
            foreach (var p in pictures.Values)
            {
                if (p.Sprite == null) continue;
                var tex = p.Sprite.texture;
                MapView.Discard(p.Sprite); MapView.Discard(tex);
            }
            pictures.Clear();
        }

        // ---------- the shared shapes ----------

        /// <summary>A white circle (or ring, when inner > 0), anti-aliased at the edge.</summary>
        protected static Color32 Circle(int x, int y, int size, float inner)
        {
            float c = (size - 1) * 0.5f, r = size * 0.5f - 1f;
            float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
            float a = Mathf.Clamp01(r - d + 0.5f);
            if (inner > 0) a *= Mathf.Clamp01(d - inner * r + 0.5f);
            return new Color32(255, 255, 255, (byte)(a * 255));
        }

        /// <summary>A white five-pointed star with a dark rim, anti-aliased.</summary>
        static Func<int, int, Color32> StarPixel(int size)
        {
            float outer = size * 0.5f - 1f, inner = outer * 0.45f;
            var verts = new Vector2[10]; // straight lines between the outer and inner points
            for (int k = 0; k < 10; k++)
            {
                float a = Mathf.PI / 2 + k * Mathf.PI / 5, r = k % 2 == 0 ? outer : inner;
                verts[k] = new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r);
            }
            return (x, y) => PolygonPixel(x, y, size, verts, 3.5f);
        }

        /// <summary>A white downward triangle with a dark rim, anti-aliased.</summary>
        static Func<int, int, Color32> TrianglePixel(int size)
        {
            float r = size * 0.5f - 1f;
            var verts = new[] { new Vector2(-r, r * 0.8f), new Vector2(r, r * 0.8f), new Vector2(0, -r) };
            return (x, y) => PolygonPixel(x, y, size, verts, 4f);
        }

        /// <summary>A white polygon (corners in pixels from the middle) with a dark rim this many pixels wide.</summary>
        protected static Color32 PolygonPixel(int x, int y, int size, Vector2[] verts, float rimWidth)
        {
            float c = (size - 1) * 0.5f, d = float.MaxValue;
            var p = new Vector2(x - c, y - c);
            for (int k = 0; k < verts.Length; k++) d = Mathf.Min(d, SegmentDistance(p, verts[k], verts[(k + 1) % verts.Length]));
            float sd = Inside(p, verts) ? d : -d; // signed: positive inside
            float a = Mathf.Clamp01(sd + 0.5f), rim = Mathf.Clamp01(sd - rimWidth + 0.5f); // rim: 1 well inside, 0 on it
            byte v = (byte)(40 + 215 * rim);
            return new Color32(v, v, v, (byte)(a * 255));
        }

        protected static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return Vector2.Distance(p, a + t * ab);
        }

        protected static bool Inside(Vector2 p, Vector2[] poly)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                if ((poly[i].y > p.y) != (poly[j].y > p.y) && p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x)
                    inside = !inside;
            return inside;
        }
    }
}
