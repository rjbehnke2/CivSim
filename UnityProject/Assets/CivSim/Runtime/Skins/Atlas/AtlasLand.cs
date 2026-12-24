using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>
    /// The atlas's land: pale ground round every site, and over it areas washed in colour as if by hand, a little stronger
    /// where the brush stopped at an edge and uneven like paper. Each site holds the ground nearest to it, as far as Reach;
    /// sites of one colour join. Painted on a worker into one picture that replaces the last when it is ready. MapLand does
    /// the plain version of this for any skin; this one is finer, and looks only at the part of the picture an area is in,
    /// so its cost follows the land and not the number of realms.
    /// </summary>
    public sealed class AtlasLand : IDisposable
    {
        const int Size = 1280;
        const float Reach = 0.8f, Round = 0.11f; // map units

        readonly float left, span;
        readonly Vector2[] sites;
        readonly Color ground;
        readonly SpriteRenderer face;
        readonly Texture2D texture;
        readonly Sprite sprite;
        // The worker's, kept from one picture to the next.
        short[] owner; RectInt[] boxes; float[] mask, spare, grain; Color32[] bare, pixels;
        Task painting;
        Color[] shown, wanted;
        bool disposed;

        /// <summary>How long the last picture took to paint, and to hand to Unity (ms).</summary>
        public double PaintMs { get; private set; }
        public double UploadMs { get; private set; }

        public AtlasLand(MapView view, Transform root, Vector2[] sites, Color ground, int order)
        {
            this.sites = sites; this.ground = ground;
            left = -Reach - 0.1f; span = view.Side - 2 * left;
            texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { name = "Kleio atlas land", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            sprite = Sprite.Create(texture, new Rect(0, 0, Size, Size), new Vector2(0.5f, 0.5f), Size / span, 0, SpriteMeshType.FullRect);
            sprite.name = texture.name;
            face = view.MakeSprite("Land", root, sprite, order);
            face.transform.localPosition = new Vector3(left + span / 2, left + span / 2, 0);
            face.enabled = false; // nothing painted yet
        }

        /// <summary>Paint each site's land in its colour (alpha 0: bare). Nothing happens when nothing changed; while a
        /// picture is being painted only the newest wish waits.</summary>
        public void Show(Color[] colors)
        {
            var now = wanted ?? shown;
            if (now != null && Same(now, colors)) return;
            wanted = (Color[])colors.Clone();
            Start();
        }

        static bool Same(Color[] a, Color[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        void Start()
        {
            if (painting != null || wanted == null || disposed) return;
            var colors = shown = wanted; wanted = null;
            painting = Task.Run(() => Paint(colors));
        }

        public void Tick()
        {
            if (painting == null || !painting.IsCompleted) return;
            var done = painting; painting = null;
            if (done.IsFaulted) Debug.LogException(done.Exception);
            else if (!disposed)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                texture.SetPixelData(pixels, 0); texture.Apply(false); face.enabled = true;
                UploadMs = watch.Elapsed.TotalMilliseconds;
            }
            Start();
        }

        /// <summary>Wait for the picture asked for (the check, and captures).</summary>
        public void Finish()
        {
            while (painting != null) { try { painting.Wait(); } catch (AggregateException) { } Tick(); }
        }

        public void Dispose()
        {
            disposed = true; wanted = null; // a worker still painting ends by itself and touches no Unity object
            MapView.Discard(sprite); MapView.Discard(texture);
        }

        // ---------- on the worker ----------

        void Paint(Color[] colors)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int r = Mathf.Max(1, Mathf.RoundToInt(Round / span * Size));
            if (owner == null) Survey(r);
            Array.Copy(bare, pixels, bare.Length);
            var groups = new List<Color>();
            foreach (var c in colors) if (c.a > 0 && !groups.Contains(c)) groups.Add(c);
            var mine = new bool[sites.Length];
            foreach (var c in groups)
            {
                RectInt box = default; bool any = false;
                for (int i = 0; i < mine.Length; i++)
                {
                    mine[i] = colors[i] == c;
                    if (mine[i] && boxes[i].width > 0) { box = any ? Union(box, boxes[i]) : boxes[i]; any = true; }
                }
                if (any) Wash(c, mine, box, r);
            }
            PaintMs = watch.Elapsed.TotalMilliseconds;
        }

        static RectInt Union(RectInt a, RectInt b)
        {
            int x = Math.Min(a.x, b.x), y = Math.Min(a.y, b.y);
            return new RectInt(x, y, Math.Max(a.xMax, b.xMax) - x, Math.Max(a.yMax, b.yMax) - y);
        }

        /// <summary>Whose each pixel is, where each site's land lies, the bare ground and the paper's grain: once a map.</summary>
        void Survey(int r)
        {
            int n = Size * Size;
            mask = new float[n]; spare = new float[n]; pixels = new Color32[n]; bare = new Color32[n];
            var own = new short[n];
            var x0 = new int[sites.Length]; var x1 = new int[sites.Length]; var y0 = new int[sites.Length]; var y1 = new int[sites.Length];
            for (int i = 0; i < sites.Length; i++) { x0[i] = y0[i] = Size; x1[i] = y1[i] = -1; }
            float step = span / Size, far = Reach * Reach;
            var near = new List<int>();
            for (int y = 0; y < Size; y++)
            {
                float py = left + (y + 0.5f) * step;
                near.Clear();
                for (int s = 0; s < sites.Length; s++) if (Mathf.Abs(sites[s].y - py) <= Reach) near.Add(s);
                for (int x = 0; x < Size; x++)
                {
                    float px = left + (x + 0.5f) * step, best = far; int who = -1;
                    for (int k = 0; k < near.Count; k++)
                    {
                        var at = sites[near[k]];
                        float dx = at.x - px, dy = at.y - py, d = dx * dx + dy * dy;
                        if (d < best) { best = d; who = near[k]; }
                    }
                    own[y * Size + x] = (short)who;
                    if (who < 0) continue;
                    if (x < x0[who]) x0[who] = x; if (x > x1[who]) x1[who] = x; if (y < y0[who]) y0[who] = y; if (y > y1[who]) y1[who] = y;
                }
            }
            boxes = new RectInt[sites.Length];
            for (int i = 0; i < sites.Length; i++) boxes[i] = x1[i] < 0 ? default : new RectInt(x0[i], y0[i], x1[i] - x0[i] + 1, y1[i] - y0[i] + 1);

            // Uneven like a wash on paper: two sizes of soft blotches.
            grain = new float[n];
            var rng = new System.Random(4);
            foreach (var (cells, amount) in new[] { (28, 0.55f), (90, 0.45f) })
            {
                var g = new float[(cells + 2) * (cells + 2)];
                for (int i = 0; i < g.Length; i++) g[i] = (float)rng.NextDouble() * 2 - 1;
                for (int y = 0; y < Size; y++)
                {
                    float gy = (float)y / Size * cells; int iy = (int)gy; float fy = gy - iy; fy = fy * fy * (3 - 2 * fy);
                    for (int x = 0; x < Size; x++)
                    {
                        float gx = (float)x / Size * cells; int ix = (int)gx; float fx = gx - ix; fx = fx * fx * (3 - 2 * fx);
                        int k = iy * (cells + 2) + ix;
                        grain[y * Size + x] += amount * Mathf.Lerp(Mathf.Lerp(g[k], g[k + 1], fx), Mathf.Lerp(g[k + cells + 2], g[k + cells + 3], fx), fy);
                    }
                }
            }
            owner = own;

            for (int i = 0; i < n; i++) mask[i] = own[i] >= 0 ? 1 : 0;
            Soften(0, Size - 1, 0, Size - 1, 2 * r);
            float sharp = 2 * r * 0.9f;
            Color32 c = ground;
            for (int i = 0; i < n; i++) { c.a = (byte)(255 * Mathf.Clamp01((mask[i] - 0.5f) * 2 * sharp + 0.5f)); bare[i] = c; }
        }

        /// <summary>One area over what is painted: its pixels softened, then sharpened again, which rounds the corners; what
        /// is left of the softness says how near the edge a point is.</summary>
        void Wash(Color c, bool[] mine, RectInt box, int r)
        {
            int x0 = Math.Max(0, box.x - 2 * r), y0 = Math.Max(0, box.y - 2 * r), x1 = Math.Min(Size - 1, box.xMax - 1 + 2 * r), y1 = Math.Min(Size - 1, box.yMax - 1 + 2 * r);
            for (int y = y0; y <= y1; y++)
                for (int i = y * Size + x0, end = y * Size + x1; i <= end; i++) { int o = owner[i]; mask[i] = o >= 0 && mine[o] ? 1 : 0; }
            Soften(x0, x1, y0, y1, r);
            float sharp = Mathf.Max(1, r * 0.9f);
            float cr = c.r * 255, cg = c.g * 255, cb = c.b * 255;
            for (int y = y0; y <= y1; y++)
                for (int i = y * Size + x0, end = y * Size + x1; i <= end; i++)
                {
                    float m = mask[i], a = (m - 0.5f) * 2 * sharp + 0.5f;
                    if (a <= 0) continue;
                    if (a > 1) a = 1;
                    float inner = Mathf.Clamp01((m - 0.5f) * 2); // 0 at the edge, 1 well inside
                    float deep = 1 - inner; deep *= deep * deep;
                    a *= Mathf.Clamp01(c.a * (0.95f + 0.05f * grain[i] + 0.2f * deep));
                    var u = pixels[i];
                    float dark = 1 - 0.07f * deep, ua = u.a / 255f, all = a + ua * (1 - a), k = a / all, q = ua * (1 - a) / all;
                    pixels[i] = new Color32((byte)(cr * dark * k + u.r * q + 0.5f), (byte)(cg * dark * k + u.g * q + 0.5f), (byte)(cb * dark * k + u.b * q + 0.5f), (byte)(all * 255 + 0.5f));
                }
        }

        void Soften(int x0, int x1, int y0, int y1, int r)
        {
            for (int pass = 0; pass < 2; pass++) { Blur(mask, spare, x0, x1, y0, y1, 1, Size, r); Blur(spare, mask, y0, y1, x0, x1, Size, 1, r); }
        }

        /// <summary>The mean over 2r + 1 pixels along lines a0 to a1 (step da apart), for each line b0 to b1 (db apart).</summary>
        static void Blur(float[] from, float[] to, int a0, int a1, int b0, int b1, int da, int db, int r)
        {
            float k = 1f / (2 * r + 1);
            for (int b = b0; b <= b1; b++)
            {
                int row = b * db; float sum = 0;
                for (int a = a0; a <= Math.Min(a1, a0 + r); a++) sum += from[row + a * da];
                for (int a = a0; a <= a1; a++)
                {
                    to[row + a * da] = sum * k;
                    if (a + r + 1 <= a1) sum += from[row + (a + r + 1) * da];
                    if (a - r >= a0) sum -= from[row + (a - r) * da];
                }
            }
        }
    }
}
