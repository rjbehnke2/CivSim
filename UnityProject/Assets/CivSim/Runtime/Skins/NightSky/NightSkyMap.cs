using CivSim.Core.Simulation;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>The night sky's map: a deep blue sky with small faint stars that never change, and towns that shine: a glow in
    /// their colour, which breathes and eases from one colour to the next, and a pale heart.</summary>
    public sealed class NightSkyMap : MapSkin
    {
        const float GlowSize = 5f, GlowAlpha = 0.36f, HeartSize = 0.5f;
        const string Night = "night";

        Transform sky;
        SpriteRenderer[] glows, hearts;
        Color[] want;
        float[] size;

        protected override void DrawSprites()
        {
            base.DrawSprites();
            Draw(Night, 256, 256, (x, y) =>
            {
                float d = Mathf.Clamp01(Mathf.Sqrt((x + 0.1f) * (x + 0.1f) + (y - 0.1f) * (y - 0.1f)) / 1.35f);
                return Color.Lerp(new Color(0.105f, 0.15f, 0.375f), new Color(0.04f, 0.063f, 0.16f), d * d * (3 - 2 * d));
            });
        }

        protected override void Build(World w)
        {
            int n = w.Sites.Count;
            glows = new SpriteRenderer[n]; hearts = new SpriteRenderer[n]; want = new Color[n]; size = new float[n];
            sky = new GameObject("Sky").transform;
            sky.SetParent(Root, false);
            New("Night", sky, Night, -20);
            var rng = new System.Random(9);
            for (int i = 0; i < 260; i++)
            {
                var star = New("Star", sky, Disc, -19);
                float d = 0.0012f + 0.0022f * (float)rng.NextDouble();
                star.transform.localPosition = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, 0);
                star.transform.localScale = new Vector3(d * 0.6f, d, 1);
                star.color = new Color(0.85f, 0.9f, 1f, 0.12f + 0.4f * (float)rng.NextDouble());
            }
        }

        public override void Place(MapSpace space)
        {
            if (sky == null) return;
            sky.localPosition = new Vector3(space.Window.center.x, space.Window.center.y, 1);
            sky.localScale = new Vector3(space.Window.width, space.Window.height, 1);
        }

        public override void MakeTown(int site, SpriteRenderer disc)
        {
            glows[site] = New("Glow", Root, Glow, -1);
            glows[site].transform.localPosition = disc.transform.localPosition;
            hearts[site] = New("Heart", disc.transform, Disc, 2);
            hearts[site].transform.localPosition = new Vector3(0, 0, -0.01f);
            hearts[site].transform.localScale = new Vector3(HeartSize, HeartSize, 1);
            hearts[site].color = new Color(1, 1, 1, 0.6f);
        }

        public override void ShowTown(in TownLook t, SpriteRenderer disc)
        {
            disc.color = t.Color;
            glows[t.Site].gameObject.SetActive(t.Town != null);
            hearts[t.Site].gameObject.SetActive(t.Town != null);
            if (t.Town != null) Shine(t.Site, new Color(t.Color.r, t.Color.g, t.Color.b, GlowAlpha), t.Diameter * GlowSize);
        }

        void Shine(int site, Color c, float across)
        {
            want[site] = c; size[site] = across;
            if (View.Motion && glows[site].transform.localScale.x != 1) return; // drawn before (a new sprite's scale is 1): Animate takes it there
            glows[site].color = c;
            glows[site].transform.localScale = new Vector3(across, across, 1);
        }

        public override void Still() { for (int i = 0; i < size.Length; i++) if (size[i] > 0) Shine(i, want[i], size[i]); }

        public override void Animate(World w, float dt, float clock, bool playing)
        {
            float ease = 1 - Mathf.Exp(-6 * dt);
            for (int i = 0; i < glows.Length; i++)
            {
                if (!glows[i].gameObject.activeSelf) continue;
                float breath = Mathf.Sin(clock * (0.7f + 0.13f * (i % 7)) + i * 2.4f), k = 1 + 0.07f * breath;
                var c = want[i]; c.a *= 1 + 0.2f * breath;
                glows[i].color = Color.Lerp(glows[i].color, c, ease);
                float across = Mathf.Lerp(glows[i].transform.localScale.x, size[i] * k, ease);
                glows[i].transform.localScale = new Vector3(across, across, 1);
            }
        }
    }
}
