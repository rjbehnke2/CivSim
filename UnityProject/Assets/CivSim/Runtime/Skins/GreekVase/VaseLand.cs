using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>
    /// The painted land in the bowl. As MapLand, each site holds the ground nearest it and sites that belong together join
    /// into one area with round corners, painted on a worker; but every area here also has a painter's pattern and a dark
    /// outline inside a thin line of bare clay, so that many realms can be told apart with few colours.
    /// </summary>
    public sealed class VaseLand : IDisposable
    {
        public const int Patterns = 9;
        const int Size = 1024;

        /// <summary>What a site's land is painted as: which area it is part of (0: none), its colour, its pattern (0: plain)
        /// and how dark its lines are.</summary>
        public struct Paint : IEquatable<Paint>
        {
            public int Area, Pattern; public Color Color; public float Ink;
            public bool Equals(Paint o) { return Area == o.Area && Pattern == o.Pattern && Ink == o.Ink && Color.Equals(o.Color); }
        }

        readonly Vector2[] sites; // in pixels
        readonly float reach;
        readonly int round;
        readonly SpriteRenderer face;
        readonly Texture2D texture;
        readonly Sprite sprite;
        short[] owner;
        RectInt[] boxes;
        float[] mask, spare;
        Color32[] pixels;
        Task painting;
        Paint[] shown, wanted;
        bool disposed, viewNew;
        int viewShown = -1;

        /// <summary>sites: where each is, from the middle of the bowl; bowl: its radius; reach and round in the same units.</summary>
        public VaseLand(MapView view, Transform root, Vector3 middle, Vector2[] sites, float bowl, float reach, float round, int order)
        {
            float k = Size / (2 * bowl);
            this.sites = new Vector2[sites.Length];
            for (int i = 0; i < sites.Length; i++) this.sites[i] = sites[i] * k + new Vector2(Size / 2f, Size / 2f);
            this.reach = reach * k; this.round = Mathf.Max(1, Mathf.RoundToInt(round * k));
            texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { name = "Kleio vase land", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            sprite = Sprite.Create(texture, new Rect(0, 0, Size, Size), new Vector2(0.5f, 0.5f), k, 0, SpriteMeshType.FullRect);
            sprite.name = texture.name;
            face = view.MakeSprite("Land", root, sprite, order);
            face.transform.localPosition = middle;
            face.enabled = false;
        }

        /// <summary>Paint this, unless it is what is there. While one picture is being painted the newest waits its turn.
        /// view: what the colours stand for; the lands of another view are taken off at once, since they would mislead.</summary>
        public void Show(Paint[] land, int view)
        {
            if (view != viewShown) { viewShown = view; viewNew = true; face.enabled = false; }
            var now = wanted ?? shown;
            if (now != null && Same(now, land)) { if (painting == null && viewNew) { viewNew = false; face.enabled = !Array.TrueForAll(shown, p => p.Area == 0); } return; }
            wanted = (Paint[])land.Clone();
            Start();
        }

        static bool Same(Paint[] a, Paint[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (!a[i].Equals(b[i])) return false;
            return true;
        }

        void Start()
        {
            if (painting != null || wanted == null || disposed) return;
            shown = wanted; wanted = null;
            var land = shown;
            painting = Task.Run(() => Draw(land));
        }

        public void Tick()
        {
            if (painting == null || !painting.IsCompleted) return;
            var done = painting; painting = null;
            if (done.IsFaulted) Debug.LogException(done.Exception);
            else if (!disposed) { texture.SetPixels32(pixels); texture.Apply(false); if (wanted == null) viewNew = false; face.enabled = !viewNew && !Array.TrueForAll(shown, p => p.Area == 0); }
            Start();
        }

        public void Finish() { while (painting != null) { try { painting.Wait(); } catch (AggregateException) { } Tick(); } }

        public void Dispose()
        {
            disposed = true; wanted = null; // a worker still painting ends by itself and touches no Unity object
            MapView.Discard(sprite); MapView.Discard(texture);
        }

        // ---------- on the worker ----------

        void Draw(Paint[] land)
        {
            if (owner == null) { FindOwners(); mask = new float[Size * Size]; spare = new float[Size * Size]; pixels = new Color32[Size * Size]; }
            Array.Clear(pixels, 0, pixels.Length);
            var seen = new HashSet<int>();
            for (int i = 0; i < land.Length; i++) if (land[i].Area != 0 && seen.Add(land[i].Area)) Area(land, land[i]);
        }

        void FindOwners()
        {
            var own = new short[Size * Size];
            boxes = new RectInt[sites.Length];
            var lo = new Vector2Int[sites.Length]; var hi = new Vector2Int[sites.Length];
            for (int s = 0; s < sites.Length; s++) { lo[s] = new Vector2Int(Size, Size); hi[s] = new Vector2Int(-1, -1); }
            float c = Size / 2f;
            var near = new List<int>();
            for (int y = 0; y < Size; y++)
            {
                near.Clear();
                for (int s = 0; s < sites.Length; s++) if (Mathf.Abs(sites[s].y - y) <= reach) near.Add(s);
                for (int x = 0; x < Size; x++)
                {
                    float best = reach * reach; int who = -1;
                    if ((x - c) * (x - c) + (y - c) * (y - c) < c * c)
                        foreach (int s in near) { float dx = sites[s].x - x, dy = sites[s].y - y, d = dx * dx + dy * dy; if (d < best) { best = d; who = s; } }
                    own[y * Size + x] = (short)who;
                    if (who < 0) continue;
                    if (x < lo[who].x) lo[who].x = x; if (y < lo[who].y) lo[who].y = y; if (x > hi[who].x) hi[who].x = x; if (y > hi[who].y) hi[who].y = y;
                }
            }
            for (int s = 0; s < sites.Length; s++) boxes[s] = new RectInt(lo[s].x, lo[s].y, hi[s].x - lo[s].x, hi[s].y - lo[s].y);
            owner = own;
        }

        void Area(Paint[] land, Paint p)
        {
            int x0 = Size, x1 = -1, y0 = Size, y1 = -1;
            var mine = new bool[land.Length];
            for (int i = 0; i < land.Length; i++)
            {
                if (land[i].Area != p.Area || boxes[i].width < 0) continue;
                mine[i] = true;
                x0 = Mathf.Min(x0, boxes[i].xMin); x1 = Mathf.Max(x1, boxes[i].xMax); y0 = Mathf.Min(y0, boxes[i].yMin); y1 = Mathf.Max(y1, boxes[i].yMax);
            }
            if (x1 < 0) return;
            int r = round, m = 2 * r + 2;
            x0 = Mathf.Max(0, x0 - m); y0 = Mathf.Max(0, y0 - m); x1 = Mathf.Min(Size - 1, x1 + m); y1 = Mathf.Min(Size - 1, y1 + m);
            for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) { int o = owner[y * Size + x]; mask[y * Size + x] = o >= 0 && mine[o] ? 1 : 0; }
            for (int pass = 0; pass < 2; pass++) { Blur(mask, spare, x0, x1, y0, y1, 1, Size, r); Blur(spare, mask, y0, y1, x0, x1, Size, 1, r); }
            // How far a point is inside the edge, near it, in pixels: the softened mask is a slope there.
            const float Bare = 1.6f, Line = 3.2f;
            Color ink = new Color(0.09f, 0.067f, 0.055f);
            float c = Size / 2f;
            Parallel.For(y0, y1 + 1, y =>
            {
                for (int x = x0; x <= x1; x++)
                {
                    if (mask[y * Size + x] < 0.4f) continue;
                    float far = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                    float d = Mathf.Min((mask[y * Size + x] - 0.5f) * 1.7f * r, c - far) - Bare;
                    float a = Mathf.Clamp01(d + 0.5f);
                    if (a <= 0) continue;
                    float edge = Mathf.Clamp01(Line - d + 0.5f) * 1.6f, lines = p.Pattern > 0 ? Pattern(p.Pattern, x, y) : 0;
                    var col = Color.Lerp(p.Color, ink, Mathf.Clamp01(Mathf.Max(edge, lines) * p.Ink));
                    col.a = a * p.Color.a;
                    pixels[y * Size + x] = col;
                }
            });
        }

        static float Stripe(float v, float period, float width) { float f = Mathf.Abs(Mathf.Repeat(v, period) - period / 2); return Mathf.Clamp01(width / 2 - f + 0.5f); }

        /// <summary>The painters' stock: how much of a pattern's ink is at a pixel, 0 to 1.</summary>
        static float Pattern(int kind, int x, int y)
        {
            const float Pen = 2.2f;
            switch (kind)
            {
                case 1: return Stripe((x + y) * 0.7071f, 13, Pen); // hatching
                case 2: { float px = x + (Mathf.FloorToInt(y / 13f) % 2) * 7.5f, dx = Mathf.Repeat(px, 15) - 7.5f, dy = Mathf.Repeat(y, 13) - 6.5f; return Mathf.Clamp01(2.9f - Mathf.Sqrt(dx * dx + dy * dy)); } // dots
                case 3: return Stripe(y + 3.6f * Mathf.Sin(x * 0.32f), 15, Pen); // waves
                case 4: return Mathf.Max(Stripe((x + y) * 0.7071f, 17, Pen * 0.8f), Stripe((x - y) * 0.7071f, 17, Pen * 0.8f)); // a net
                case 5: return Stripe(x, 12, Pen); // upright lines
                case 6: return Stripe(y + 0.8f * Mathf.Abs(Mathf.Repeat(x, 18) - 9), 15, Pen); // zigzag
                case 7: return Stripe((x - y) * 0.7071f, 13, Pen); // hatching the other way
                case 8: // scales
                {
                    int row = Mathf.FloorToInt(y / 9f); float best = 0;
                    for (int k = 0; k < 2; k++)
                    {
                        float cy = (row + k) * 9f, dx = Mathf.Repeat(x + (row + k) % 2 * 9f, 18) - 9, dy = y - cy;
                        if (dy <= 0) best = Mathf.Max(best, Mathf.Clamp01(Pen / 2 + 0.5f - Mathf.Abs(Mathf.Sqrt(dx * dx + dy * dy) - 9f)));
                    }
                    return best;
                }
                default: return 0;
            }
        }

        /// <summary>The mean over 2r + 1 pixels along lines a0 to a1 (step da apart), for each line b0 to b1 (db apart).</summary>
        static void Blur(float[] from, float[] to, int a0, int a1, int b0, int b1, int da, int db, int r)
        {
            float k = 1f / (2 * r + 1);
            Parallel.For(b0, b1 + 1, b =>
            {
                int row = b * db; float sum = 0;
                for (int a = a0; a <= Mathf.Min(a1, a0 + r); a++) sum += from[row + a * da];
                for (int a = a0; a <= a1; a++)
                {
                    to[row + a * da] = sum * k;
                    if (a + r + 1 <= a1) sum += from[row + (a + r + 1) * da];
                    if (a - r >= a0) sum -= from[row + (a - r) * da];
                }
            });
        }

        /// <summary>A sherd of a land for the legend: its colour with its pattern and edge, drawn small.</summary>
        internal static void DrawSwatch(UnityEngine.UIElements.Painter2D p, Rect r, int pattern)
        {
            p.strokeColor = new Color(0.09f, 0.067f, 0.055f, 0.75f); p.lineWidth = 1.2f;
            void Line(float ax, float ay, float bx, float by) { p.BeginPath(); p.MoveTo(new Vector2(ax, ay)); p.LineTo(new Vector2(bx, by)); p.Stroke(); }
            float w = r.width, h = r.height;
            switch (pattern)
            {
                case 1: for (float x = 0; x < w + h; x += 5) Line(Mathf.Min(x, w), Mathf.Max(0, x - w), Mathf.Max(0, x - h), Mathf.Min(x, h)); break;
                case 7: for (float x = 0; x < w + h; x += 5) Line(w - Mathf.Min(x, w), Mathf.Max(0, x - w), w - Mathf.Max(0, x - h), Mathf.Min(x, h)); break;
                case 4: for (float x = 0; x < w + h; x += 6) { Line(Mathf.Min(x, w), Mathf.Max(0, x - w), Mathf.Max(0, x - h), Mathf.Min(x, h)); Line(w - Mathf.Min(x, w), Mathf.Max(0, x - w), w - Mathf.Max(0, x - h), Mathf.Min(x, h)); } break;
                case 5: for (float x = 3; x < w; x += 4) Line(x, 0, x, h); break;
                case 2: p.fillColor = p.strokeColor; for (int k = 0; k < 6; k++) { p.BeginPath(); p.Arc(new Vector2(3 + 3 * k, k % 2 == 0 ? h * 0.3f : h * 0.72f), 1.3f, 0, 360); p.Fill(); } break;
                case 3: case 6: case 8:
                    for (float y = h * 0.33f; y < h; y += h * 0.42f)
                    {
                        p.BeginPath(); p.MoveTo(new Vector2(0, y));
                        for (float x = 1; x <= w; x++) p.LineTo(new Vector2(x, y + (pattern == 3 ? 1.6f * Mathf.Sin(x * 0.9f) : pattern == 6 ? 0.8f * Mathf.Abs(Mathf.Repeat(x, 6) - 3) - 1 : 2f * Mathf.Abs(Mathf.Sin(x * 0.52f)) - 1)));
                        p.Stroke();
                    }
                    break;
            }
        }
    }
}
