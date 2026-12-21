using System;
using CivSim.Core.Simulation;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>
    /// The 2D map: one disc per site (child of "Sites", in site order) and one thin quad per link (child of "Edges", in
    /// w.Edges order), seen by an orthographic camera. Settled sites are sized by population and coloured by state;
    /// empty sites are small and dim. Map units are the simulation's (the square of side about sqrt(site count)).
    /// </summary>
    public sealed class MapView : MonoBehaviour
    {
        [Tooltip("Orthographic camera that shows the map.")]
        public Camera MapCamera;
        [Tooltip("Optional sprite material (unlit). Left empty, sprites use Unity's default sprite material.")]
        public Material SpriteMaterial;

        public static readonly Color EmptyColor = new Color(0.45f, 0.47f, 0.5f, 0.35f);
        public static readonly Color NormalColor = new Color(0.42f, 0.78f, 0.45f);
        public static readonly Color FamineColor = new Color(0.93f, 0.35f, 0.22f);
        public static readonly Color RiotColor = new Color(0.98f, 0.8f, 0.2f);
        public static readonly Color EdgeColor = new Color(0.55f, 0.6f, 0.68f, 0.35f);
        public static readonly Color SelectionColor = Color.white;
        /// <summary>Faith mode: a settlement where no belief holds a majority.</summary>
        public static readonly Color NoFaithColor = new Color(0.62f, 0.63f, 0.66f);

        public enum MapMode { State, Faith }
        /// <summary>What the disc colours show: settlement state (default) or majority belief.</summary>
        public MapMode Mode = MapMode.State;

        /// <summary>A riot within this many seasons counts as recent.</summary>
        public const int RecentRiotSeasons = 4;
        const float EmptyDiameter = 0.1f, MinDiameter = 0.12f, MaxDiameter = 0.6f, EdgeWidth = 0.025f;

        Transform sitesRoot, edgesRoot;
        SpriteRenderer[] discs = Array.Empty<SpriteRenderer>();
        Transform selection;
        float side = 1f;
        static Sprite discSprite, squareSprite, ringSprite;

        public int SiteObjectCount { get { return sitesRoot != null ? sitesRoot.childCount : 0; } }
        public int EdgeObjectCount { get { return edgesRoot != null ? edgesRoot.childCount : 0; } }
        public Transform SitesRoot { get { return sitesRoot; } }
        public Transform EdgesRoot { get { return edgesRoot; } }

        /// <summary>Throw away the old map and build one for this world.</summary>
        public void Build(World w)
        {
            DestroyChild(sitesRoot); DestroyChild(edgesRoot); DestroyChild(selection);
            EnsureSprites();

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

            sitesRoot = NewChild("Sites", transform).transform;
            discs = new SpriteRenderer[w.Sites.Count];
            for (int i = 0; i < w.Sites.Count; i++)
            {
                var s = w.Sites[i];
                var sr = NewSprite("Site " + s.Id, sitesRoot, discSprite, 1);
                sr.transform.localPosition = new Vector2((float)s.X, (float)s.Y);
                discs[i] = sr;
            }

            var sel = NewSprite("Selection", transform, ringSprite, 2);
            sel.color = SelectionColor;
            selection = sel.transform;
            selection.gameObject.SetActive(false);

            FitCamera();
        }

        /// <summary>Update every disc's size and colour, and the selection ring, from the world's current state.</summary>
        public void Refresh(World w, int selectedSettlement)
        {
            if (discs.Length != w.Sites.Count) return;
            double reference = Math.Max(1, w.Params.PopulationPerSettlement);
            for (int i = 0; i < discs.Length; i++)
            {
                var s = SettlementAt(w, w.Sites[i]);
                float d;
                Color c;
                if (s == null) { d = EmptyDiameter; c = EmptyColor; }
                else
                {
                    d = Mathf.Clamp(MinDiameter + 0.25f * Mathf.Sqrt((float)(s.Population / reference)), MinDiameter, MaxDiameter);
                    c = ColorFor(w, s, Mode);
                }
                discs[i].transform.localScale = new Vector3(d, d, 1);
                discs[i].color = c;
            }

            var sel = selectedSettlement > 0 && selectedSettlement <= w.Settlements.Count ? w.Settlements[selectedSettlement - 1] : null;
            selection.gameObject.SetActive(sel != null);
            if (sel != null)
            {
                var disc = discs[sel.SiteId - 1].transform;
                selection.localPosition = disc.localPosition;
                float r = Mathf.Max(disc.localScale.x, MinDiameter) + 0.12f;
                selection.localScale = new Vector3(r, r, 1);
            }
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
            return mode == MapMode.Faith ? FaithColor(s.MajorityBelief) : StateColor(w, s);
        }

        /// <summary>A stable colour per idea id (golden-ratio hue steps, so neighbouring ids differ), grey for 0.</summary>
        public static Color FaithColor(int ideaId)
        {
            if (ideaId <= 0) return NoFaithColor;
            float h = (float)((ideaId * 0.6180339887 + 0.07) % 1.0);
            float sat = ideaId % 3 == 1 ? 0.55f : 0.75f, val = ideaId % 2 == 0 ? 0.95f : 0.8f;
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
                float radius = Mathf.Max(discs[i].transform.localScale.x * 0.5f, 0.2f);
                float d = Vector2.Distance(mapPoint, discs[i].transform.localPosition);
                if (d <= radius && d < bestD) { bestD = d; best = s.Id; }
            }
            return best;
        }

        /// <summary>Centre the camera on the map and fit the whole square in its view, with a margin.</summary>
        public void FitCamera()
        {
            if (MapCamera == null) return;
            MapCamera.orthographic = true;
            float half = side * 0.5f + 0.6f;
            float aspect = Mathf.Max(0.1f, MapCamera.aspect);
            MapCamera.orthographicSize = Mathf.Max(half, half / aspect);
            MapCamera.transform.position = transform.position + new Vector3(side * 0.5f, side * 0.5f, -10f);
            MapCamera.transform.rotation = Quaternion.identity;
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
            if (squareSprite == null)
            {
                var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = "CivSim square", filterMode = FilterMode.Bilinear };
                var px = new Color32[16];
                for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, 255);
                tex.SetPixels32(px); tex.Apply();
                squareSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
            }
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
