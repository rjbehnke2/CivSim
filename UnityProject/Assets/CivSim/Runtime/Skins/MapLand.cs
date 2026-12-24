using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>
    /// Coloured land around the towns, for skins that show realms (or any view's colours) as areas: each site holds the
    /// ground nearer to it than to any other, as far as Reach; sites of one colour join into one area with round corners.
    /// Painted on a worker thread into one picture, which replaces the last when it is ready (Tick, each frame).
    /// Make it in MapSkin.Build with Own, call Show in Refreshed and Tick from MapSkin.Tick.
    /// </summary>
    public sealed class MapLand : IDisposable
    {
        readonly int size;
        readonly float reach, round, left, span; // map units; the picture covers left to left + span both ways
        readonly Vector2[] sites;
        readonly Func<Vector2, float> cover;
        readonly SpriteRenderer face;
        readonly Texture2D texture;
        readonly Sprite sprite;
        short[] owner; // the site each pixel belongs to, -1 for none
        Color32[] pixels;
        Color[] mix; float[] mask, spare; // the worker's, kept from one picture to the next
        Task painting;
        Color[] shown, wanted;
        Color ground, wantedGround;
        bool disposed;

        /// <summary>The picture's renderer, to tint or fade.</summary>
        public SpriteRenderer Renderer { get { return face; } }
        /// <summary>Whether what was last asked for is on the map.</summary>
        public bool UpToDate { get { return painting == null && wanted == null; } }

        /// <summary>sites: where each site is drawn (MapView.At); reach: how far a site's land goes; round: how round the
        /// corners are (map units); cover: how much of the land shows at a point, 0 to 1 (null: all of it), called on a worker.</summary>
        public MapLand(MapView view, Transform root, Vector2[] sites, float reach, float round, int order, Func<Vector2, float> cover = null, int size = 768)
        {
            this.sites = sites; this.reach = reach; this.round = round; this.cover = cover; this.size = size;
            left = -reach - 0.1f; span = view.Side - 2 * left;
            texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Kleio land", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            sprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size / span, 0, SpriteMeshType.FullRect);
            sprite.name = texture.name;
            face = view.MakeSprite("Land", root, sprite, order);
            face.transform.localPosition = new Vector3(left + span / 2, left + span / 2, 0);
            face.enabled = false; // nothing painted yet
        }

        /// <summary>Paint each site's land in its colour (alpha 0: only the ground's), over ground under all of them.
        /// Does nothing when nothing changed; while one is being painted the newest waits its turn.</summary>
        public void Show(Color[] colors, Color under)
        {
            var now = wanted ?? shown;
            if (now != null && under == (wanted != null ? wantedGround : ground) && Same(now, colors)) return;
            wanted = (Color[])colors.Clone(); wantedGround = under;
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
            shown = wanted; ground = wantedGround; wanted = null;
            var colors = shown; var under = ground;
            painting = Task.Run(() => Paint(colors, under));
        }

        /// <summary>Put a finished picture on the map, and start on the next if there is one. Quick: call it every frame.</summary>
        public void Tick()
        {
            if (painting == null || !painting.IsCompleted) return;
            var done = painting; painting = null;
            if (done.IsFaulted) Debug.LogException(done.Exception);
            else if (!disposed) { texture.SetPixels32(pixels); texture.Apply(false); face.enabled = true; }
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

        void Paint(Color[] colors, Color under)
        {
            if (owner == null) FindOwners();
            if (mix == null) { mix = new Color[size * size]; mask = new float[size * size]; spare = new float[size * size]; pixels = new Color32[size * size]; }
            else Array.Clear(mix, 0, mix.Length);
            var px = mix; var o = pixels;
            int r = Mathf.Max(1, Mathf.RoundToInt(round / span * size));
            if (under.a > 0) Layer(px, under, r, i => true);
            var groups = new List<Color>();
            foreach (var c in colors) if (c.a > 0 && !groups.Contains(c)) groups.Add(c);
            foreach (var g in groups) { var c = g; Layer(px, c, r, i => colors[i] == c); }
            for (int i = 0; i < px.Length; i++)
            {
                var c = px[i];
                if (cover != null && c.a > 0) c.a *= Mathf.Clamp01(cover(new Vector2(left + (i % size + 0.5f) / size * span, left + (i / size + 0.5f) / size * span)));
                o[i] = c;
            }
        }

        void FindOwners()
        {
            var own = new short[size * size];
            float step = span / size, far = reach * reach;
            // Sites by the row their land can reach, so that each pixel looks at few.
            for (int y = 0; y < size; y++)
            {
                float py = left + (y + 0.5f) * step;
                var near = new List<int>();
                for (int s = 0; s < sites.Length; s++) if (Mathf.Abs(sites[s].y - py) <= reach) near.Add(s);
                for (int x = 0; x < size; x++)
                {
                    float px = left + (x + 0.5f) * step, best = far; int who = -1;
                    foreach (int s in near) { float dx = sites[s].x - px, dy = sites[s].y - py, d = dx * dx + dy * dy; if (d < best) { best = d; who = s; } }
                    own[y * size + x] = (short)who;
                }
            }
            owner = own;
        }

        /// <summary>One area over what is painted: its pixels, softened and then sharpened again, which rounds the corners.</summary>
        void Layer(Color[] px, Color c, int r, Func<int, bool> mine)
        {
            var has = new bool[sites.Length];
            for (int i = 0; i < has.Length; i++) has[i] = mine(i);
            int x0 = size, x1 = -1, y0 = size, y1 = -1;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int i = y * size + x; bool on = owner[i] >= 0 && has[owner[i]];
                    mask[i] = on ? 1 : 0;
                    if (!on) continue;
                    if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y;
                }
            if (x1 < 0) return;
            x0 = Mathf.Max(0, x0 - 2 * r); y0 = Mathf.Max(0, y0 - 2 * r); x1 = Mathf.Min(size - 1, x1 + 2 * r); y1 = Mathf.Min(size - 1, y1 + 2 * r);
            for (int pass = 0; pass < 2; pass++) { Blur(mask, spare, x0, x1, y0, y1, 1, size, r); Blur(spare, mask, y0, y1, x0, x1, size, 1, r); }
            float sharp = Mathf.Max(1, r * 0.9f);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int i = y * size + x;
                    float a = Mathf.Clamp01((mask[i] - 0.5f) * 2 * sharp + 0.5f) * c.a;
                    if (a <= 0) continue;
                    var u = px[i]; float all = a + u.a * (1 - a);
                    px[i] = new Color((c.r * a + u.r * u.a * (1 - a)) / all, (c.g * a + u.g * u.a * (1 - a)) / all, (c.b * a + u.b * u.a * (1 - a)) / all, all);
                }
        }

        /// <summary>The mean over 2r + 1 pixels along lines a0 to a1 (step da apart), for each line b0 to b1 (db apart).</summary>
        static void Blur(float[] from, float[] to, int a0, int a1, int b0, int b1, int da, int db, int r)
        {
            float k = 1f / (2 * r + 1);
            for (int b = b0; b <= b1; b++)
            {
                int row = b * db; float sum = 0;
                for (int a = a0; a <= Mathf.Min(a1, a0 + r); a++) sum += from[row + a * da];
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
