using System;
using System.Collections.Generic;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>
    /// Player agency (M13) layers of the map, shown in every mode:
    /// "Interventions": a small square badge at the lower left of each disc an intervention touches
    /// (Intervention.Settlements) while it is in force or was made within the last year (InterventionShown), in its
    /// lever category's colour (CategoryColor); where several touch one settlement the newest wins.
    /// "Reach": rings on the settlements the plan being edited would touch (PlayerSystem.Reach), set by the Player tab
    /// (ReachShown); ringed in ReachColor when the plan can be carried out, ReachBlockedColor when Check refuses it.
    /// "ClosedPasses": over each link a closed pass cuts while it is in force (Levers.ClosedBy), a dark red line with
    /// a bar across its middle. Links a pass opens are appended to World.Edges; MapView.Refresh rebuilds the layers
    /// when the count changes.
    /// Reads Core's public player state only.
    /// </summary>
    public sealed partial class MapView
    {
        /// <summary>Lever category colours (LeverCategory order: climate, disease, land, people, realm, fate).</summary>
        public static readonly Color[] CategoryColors =
        {
            new Color(0.4f, 0.75f, 1f),    // climate and weather
            new Color(0.72f, 0.9f, 0.25f), // disease
            new Color(0.85f, 0.6f, 0.3f),  // resources and land
            new Color(0.95f, 0.5f, 0.85f), // people
            new Color(0.95f, 0.82f, 0.3f), // realms (M14)
            new Color(0.62f, 0.5f, 1f),    // fate (M14)
        };
        public static readonly Color ReachColor = new Color(1f, 1f, 0.55f, 0.95f);
        public static readonly Color ReachBlockedColor = new Color(0.75f, 0.75f, 0.78f, 0.7f);
        public const float InterventionBadgeSize = 0.12f, ClosedPassWidth = 0.07f, ClosedBarLength = 0.22f, ClosedBarWidth = 0.05f;
        public static readonly Color ClosedPassColor = new Color(0.75f, 0.12f, 0.1f, 0.95f);
        /// <summary>Instant interventions stay marked this many seasons after they are made.</summary>
        public const int RecentInterventionSeasons = 4;

        public static Color CategoryColor(LeverCategory c) { return CategoryColors[(int)c]; }

        /// <summary>Settlements to ring as the plan's reach (set by the Player tab; empty = none), and whether it can be carried out.</summary>
        public readonly List<int> ReachShown = new List<int>();
        public bool ReachAllowed;

        Transform interventionRoot, reachRoot, closedRoot;
        Transform[] closedPasses = Array.Empty<Transform>();
        ulong[] closedBy = Array.Empty<ulong>();
        Transform[] interventionOutlines = Array.Empty<Transform>();
        SpriteRenderer[] interventionMarks = Array.Empty<SpriteRenderer>();
        SpriteRenderer[] reachRings = Array.Empty<SpriteRenderer>();
        int[] interventionAt = Array.Empty<int>();

        public Transform InterventionsRoot { get { return interventionRoot; } }
        public Transform ReachRoot { get { return reachRoot; } }
        public bool InterventionBadgeShown(int site) { return site >= 0 && site < interventionOutlines.Length && interventionOutlines[site].gameObject.activeSelf; }
        public Color InterventionBadgeColor(int site) { return interventionMarks[site].color; }
        /// <summary>The intervention (id) a site's badge shows, 0 for none.</summary>
        public int InterventionBadgeOf(int site) { return interventionAt[site]; }
        public Transform ClosedPassesRoot { get { return closedRoot; } }
        /// <summary>Whether link i (World.Edges index) is drawn as closed, and the ClosePass event closing it (0: open).</summary>
        public bool ClosedPassShown(int edge) { return edge >= 0 && edge < closedPasses.Length && closedPasses[edge].gameObject.activeSelf; }
        public ulong ClosedPassEvent(int edge) { return edge >= 0 && edge < closedBy.Length ? closedBy[edge] : 0; }
        public int EdgeLayerCount { get { return closedPasses.Length; } }
        public bool ReachRingShown(int site) { return site >= 0 && site < reachRings.Length && reachRings[site].gameObject.activeSelf; }
        public Color ReachRingColor(int site) { return reachRings[site].color; }

        /// <summary>Whether an intervention is marked on the map now: in force (not Ended), or made within RecentInterventionSeasons.</summary>
        public static bool InterventionShown(World w, Intervention iv) { return !iv.Ended || w.Season - iv.Season < RecentInterventionSeasons; }

        void DestroyPlayerLayers()
        {
            DestroyChild(interventionRoot); DestroyChild(reachRoot); DestroyChild(closedRoot);
            closedPasses = Array.Empty<Transform>(); closedBy = Array.Empty<ulong>();
            interventionOutlines = Array.Empty<Transform>(); interventionMarks = Array.Empty<SpriteRenderer>();
            reachRings = Array.Empty<SpriteRenderer>(); interventionAt = Array.Empty<int>();
            ReachShown.Clear();
        }

        void BuildPlayerLayers(World w)
        {
            interventionRoot = NewChild("Interventions", transform).transform;
            reachRoot = NewChild("Reach", transform).transform;
            closedRoot = NewChild("ClosedPasses", transform).transform;
            closedPasses = new Transform[w.Edges.Count];
            closedBy = new ulong[w.Edges.Count];
            for (int i = 0; i < w.Edges.Count; i++)
            {
                var e = w.Edges[i];
                var edge = edgesRoot.GetChild(i);
                var holder = NewChild("Closed " + e.A + "-" + e.B, closedRoot).transform;
                holder.localPosition = edge.localPosition;
                holder.localRotation = edge.localRotation;
                var line = NewSprite("Line", holder, squareSprite, 9);
                line.color = ClosedPassColor;
                line.transform.localScale = new Vector3(edge.localScale.x, ClosedPassWidth, 1);
                var bar = NewSprite("Bar", holder, squareSprite, 9);
                bar.color = ClosedPassColor;
                bar.transform.localScale = new Vector3(ClosedBarWidth, ClosedBarLength, 1);
                holder.gameObject.SetActive(false);
                closedPasses[i] = holder;
            }
            int n = w.Sites.Count;
            interventionOutlines = new Transform[n];
            interventionMarks = new SpriteRenderer[n];
            reachRings = new SpriteRenderer[n];
            interventionAt = new int[n];
            for (int i = 0; i < n; i++)
            {
                var s = w.Sites[i];
                var outline = NewSprite("Intervention " + s.Id, interventionRoot, squareSprite, 12);
                outline.color = MarkerOutline;
                outline.transform.localScale = new Vector3(InterventionBadgeSize, InterventionBadgeSize, 1);
                var mark = NewSprite("Mark", outline.transform, squareSprite, 13);
                mark.transform.localScale = new Vector3(0.66f, 0.66f, 1);
                outline.gameObject.SetActive(false);
                interventionOutlines[i] = outline.transform;
                interventionMarks[i] = mark;
                var ring = NewSprite("Reach " + s.Id, reachRoot, ringSprite, 3);
                ring.transform.localPosition = new Vector2((float)s.X, (float)s.Y);
                ring.gameObject.SetActive(false);
                reachRings[i] = ring;
            }
        }

        void RefreshPlayer(World w)
        {
            if (interventionOutlines.Length != w.Sites.Count) return;
            Array.Clear(interventionAt, 0, interventionAt.Length);
            var category = new LeverCategory[w.Sites.Count];
            if (w.Player != null)
                foreach (var iv in w.Player.Interventions)
                {
                    if (!InterventionShown(w, iv)) continue;
                    foreach (int id in iv.Settlements)
                    {
                        if (id <= 0 || id > w.Settlements.Count) continue;
                        int site = w.Settlements[id - 1].SiteId - 1;
                        if (site < 0 || site >= interventionAt.Length) continue;
                        interventionAt[site] = iv.Id; // later interventions overwrite earlier ones
                        category[site] = PlayerSystem.Def(iv.Plan.Kind).Category;
                    }
                }
            for (int i = 0; i < interventionOutlines.Length; i++)
            {
                bool on = interventionAt[i] > 0;
                var outline = interventionOutlines[i];
                outline.gameObject.SetActive(on);
                if (!on) continue;
                float r = discs[i].transform.localScale.x * 0.5f;
                outline.localPosition = (Vector2)discs[i].transform.localPosition + new Vector2(-r * 0.75f, -r * 0.75f);
                interventionMarks[i].color = CategoryColor(category[i]);
            }

            if (closedPasses.Length == w.Edges.Count)
                for (int i = 0; i < closedPasses.Length; i++)
                {
                    var e = w.Edges[i];
                    closedBy[i] = w.Player.Interventions.Count == 0 ? 0 : Levers.ClosedBy(w, Links.At(w, e.A), Links.At(w, e.B));
                    closedPasses[i].gameObject.SetActive(closedBy[i] != 0);
                }

            var reach = new HashSet<int>();
            foreach (int id in ReachShown)
                if (id > 0 && id <= w.Settlements.Count) reach.Add(w.Settlements[id - 1].SiteId - 1);
            for (int i = 0; i < reachRings.Length; i++)
            {
                bool on = reach.Contains(i);
                var ring = reachRings[i];
                ring.gameObject.SetActive(on);
                if (!on) continue;
                float r = Mathf.Max(discs[i].transform.localScale.x, MinDiameter) + 0.26f;
                ring.color = ReachAllowed ? ReachColor : ReachBlockedColor;
                ring.transform.localScale = new Vector3(r, r, 1);
            }
        }
    }
}
