using CivSim.Core.Simulation;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>The atlas's map: a page ruled in squares, realms as areas in their colours, towns as dots edged in ink. A
    /// beginning: letters and figures along the frame, dotted links and capitals of its own are still to come.</summary>
    public sealed class AtlasMap : MapSkin
    {
        const int Across = 8, Down = 6;
        const float Reach = 0.95f, Edge = 0.04f; // map units; a town's edge is a share of its disc

        static readonly Color Page = SkinPalette.Rgb(0xeef0e4), Ink = SkinPalette.Rgb(0x1c2b36);

        MapLand land;
        Transform page;
        SpriteRenderer[] across, down;
        Color[] colors;

        protected override void Build(World w)
        {
            colors = new Color[w.Sites.Count];
            var at = new Vector2[w.Sites.Count];
            for (int i = 0; i < at.Length; i++) at[i] = View.At(w.Sites[i]);
            land = Own(new MapLand(View, Root, at, Reach, 0.12f, -10));
            page = new GameObject("Page").transform;
            page.SetParent(Root, false);
            New("Paper", page, Square, -20).color = Page;
            across = new SpriteRenderer[Down - 1]; down = new SpriteRenderer[Across - 1];
            for (int i = 0; i < across.Length; i++) across[i] = Rule(-0.5f + (i + 1f) / Down, true);
            for (int i = 0; i < down.Length; i++) down[i] = Rule(-0.5f + (i + 1f) / Across, false);
        }

        SpriteRenderer Rule(float at, bool level)
        {
            var sr = New("Rule", page, Square, -9);
            sr.transform.localPosition = level ? new Vector3(0, at, 0) : new Vector3(at, 0, 0);
            sr.color = new Color(Ink.r, Ink.g, Ink.b, 0.12f);
            return sr;
        }

        public override void Place(MapSpace space)
        {
            if (page == null) return;
            page.localPosition = new Vector3(space.Window.center.x, space.Window.center.y, 1);
            page.localScale = new Vector3(space.Window.width, space.Window.height, 1);
            foreach (var r in across) r.transform.localScale = new Vector3(1, space.Pixel / space.Window.height, 1); // a pixel wide
            foreach (var r in down) r.transform.localScale = new Vector3(space.Pixel / space.Window.width, 1, 1);
        }

        public override void MakeTown(int site, SpriteRenderer disc)
        {
            var edge = New("Edge", disc.transform, Disc, 1);
            edge.transform.localPosition = new Vector3(0, 0, 0.01f);
            edge.transform.localScale = new Vector3(1 + 4 * Edge, 1 + 4 * Edge, 1);
            edge.color = Ink;
        }

        public override void ShowTown(in TownLook t, SpriteRenderer disc)
        {
            disc.color = t.Color;
            disc.transform.GetChild(0).gameObject.SetActive(t.Town != null);
        }

        public override void Refreshed(World w)
        {
            bool realms = View.Mode == MapView.MapMode.Polity || View.Mode == MapView.MapMode.Wars;
            for (int i = 0; i < colors.Length; i++) colors[i] = Color.clear;
            if (realms)
                foreach (var s in w.Settlements)
                {
                    int pol = s.Alive ? HistoryRecorder.PolityOfLive(w, s) : 0;
                    if (pol > 0) { var c = Skin.Palette.Polity(pol); c.a = 0.6f; colors[s.SiteId - 1] = c; }
                }
            land.Show(colors, Color.clear);
        }

        public override void Tick() { if (land != null) land.Tick(); }
        public override void Finish() { if (land != null) land.Finish(); }
    }
}
