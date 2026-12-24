using System;
using System.Collections.Generic;
using CivSim.Core.Player;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>The skin on the panels: its style sheet, layout and timeline, put on and taken off with the game going on, and
    /// the picker on the settings page.</summary>
    public sealed partial class ViewerUI
    {
        SkinPanels panels;
        Skin worn;
        StyleSheet sheet;
        VisualElement panelRoot; // drop-down lists hang here, outside the viewer's own tree
        readonly List<(VisualElement e, int category, bool edge)> categoryTints = new List<(VisualElement, int, bool)>();
        readonly List<Button> skinButtons = new List<Button>();
        Label skinAbout;

        /// <summary>The skin the panels wear, and what lays them out.</summary>
        public Skin SkinWorn { get { return worn; } }
        public SkinPanels Panels { get { return panels; } }
        /// <summary>The style sheets on the viewer (the check: switching must not pile them up).</summary>
        public int SheetCount { get { return viewerRoot.styleSheets.count; } }

        /// <summary>What wears the sheet and the classes "kleio-skin" (which the sheet hangs its colours on) and
        /// "skin-(id)": the viewer, the guide over it, and the panel itself, for the lists that drop down.</summary>
        readonly List<VisualElement> dressed = new List<VisualElement>();

        void InitSkin()
        {
            dressed.Add(viewerRoot); dressed.Add(guideOverlay);
            WearSkin(Skins.Current);
            viewerRoot.RegisterCallback<AttachToPanelEvent>(e => DressPanel(e.destinationPanel));
            viewerRoot.RegisterCallback<DetachFromPanelEvent>(_ => DressPanel(null));
            if (viewerRoot.panel != null) DressPanel(viewerRoot.panel);
        }

        /// <summary>Put a skin on (Skins.Current is already it). Nothing the player has open or typed changes.</summary>
        internal void WearSkin(Skin s)
        {
            if (panels != null) panels.Detach();
            foreach (var e in dressed) Undress(e);
            worn = s;
            sheet = Resources.Load<StyleSheet>(s.StylePath);
            if (sheet == null) Debug.LogError("[CivSim viewer] no style sheet Resources/" + s.StylePath + ".uss");
            foreach (var e in dressed) Dress(e);

            panels = s.NewPanels();
            var old = timeline;
            timeline = s.NewTimeline();
            timeline.Describe = DescribeEvent;
            timeline.Clicked = ShowWhy;
            if (old != null) old.RemoveFromHierarchy();
            Q<VisualElement>("timelineHost").Add(timeline);
            townLevers.Clear(); personLevers.Clear();
            panels.Attach(this, app, viewerRoot);

            foreach (var t in categoryTints) Tint(t.e, t.category, t.edge);
            influenceFill.style.backgroundColor = Skins.Palette.InfluenceBar;
            notablesKey = timelineKey = faithsKey = historyKey = techKey = settlementTechKey = polityKey = warKey = tradeKey = peopleKey = mindKey = playerKey = choicesKey = null;
            timelineSeason = int.MinValue;
            if (GuideShown) ShowGuide(GuidePage);
            foreach (var c in root.Query<LineChart>().ToList()) c.MarkDirtyRepaint();
            townSpark.MarkDirtyRepaint(); playButton.MarkDirtyRepaint();
            FitPanels();
            if (app.World != null && app.UI == this) RefreshAll();
            ShowSkinPicked();
        }

        void Dress(VisualElement e)
        {
            if (sheet != null) e.styleSheets.Add(sheet);
            e.AddToClassList("kleio-skin"); e.AddToClassList(worn.StyleClass);
        }

        void Undress(VisualElement e)
        {
            if (sheet != null) e.styleSheets.Remove(sheet);
            e.RemoveFromClassList("kleio-skin");
            if (worn != null) e.RemoveFromClassList(worn.StyleClass);
        }

        void DressPanel(IPanel p)
        {
            var top = p != null ? p.visualTree : null;
            if (top == panelRoot) return;
            if (panelRoot != null) { Undress(panelRoot); dressed.Remove(panelRoot); }
            panelRoot = top;
            if (panelRoot != null) { Dress(panelRoot); dressed.Add(panelRoot); }
        }

        /// <summary>Colour a lever group's heading or its levers' edge, now and whenever the skin changes.</summary>
        void CategoryTint(VisualElement e, int category, bool edge) { categoryTints.Add((e, category, edge)); Tint(e, category, edge); }

        static void Tint(VisualElement e, int category, bool edge)
        {
            var c = MapView.CategoryColors[category];
            if (edge) e.style.borderLeftColor = c; else e.style.color = c;
        }

        /// <summary>A legend mark's colour, for those that show a colour of the map's.</summary>
        static void TintMark(VisualElement mark, string kind)
        {
            var p = Skins.Palette;
            Color? fill = null, edge = null;
            switch (kind)
            {
                case "holy": fill = p.HolySite; break;
                case "rivalry": fill = Solid(p.Rivalry); break;
                case "knower": edge = p.KnowerRing; break;
                case "first": edge = p.FirstInventorRing; break;
                case "member": edge = Solid(p.PolityRing); break;
                case "attacker": edge = p.Attacker; break;
                case "defender": edge = p.Defender; break;
                case "front": edge = p.Front; break;
                case "conquered": fill = p.Conquest; break;
                case "tribute": edge = Solid(p.Tribute); break;
                case "trade": fill = new Color(p.TradeLink.r, p.TradeLink.g, p.TradeLink.b, 0.8f); break;
                case "road": fill = p.Staples; edge = Solid(p.RoadRim); break;
                case "danger": edge = Solid(p.Danger); break;
                case "market": fill = p.Market; break;
                case "pact": fill = p.Pact; break;
                case "embargo": edge = p.Embargo; break;
                case "tie-spouse": fill = Solid(p.SpouseTie); break;
                case "tie-patron": fill = Solid(p.PatronTie); break;
                case "tie-rival": fill = Solid(p.RivalTie); break;
                case "tie-friend": fill = Solid(p.FriendTie); break;
                case "tie-kin": fill = Solid(p.KinTie); break;
            }
            if (fill.HasValue) mark.style.backgroundColor = fill.Value;
            if (edge.HasValue) mark.style.borderTopColor = mark.style.borderRightColor = mark.style.borderBottomColor = mark.style.borderLeftColor = edge.Value;
        }

        static Color Solid(Color c) { return new Color(c.r, c.g, c.b); }

        // ---------- what a skin's own elements may call ----------

        /// <summary>The world's clock: start or stop it, a season on, and how fast it runs (max: as fast as it can).</summary>
        public void TogglePlay() { if (!app.Generating) app.Clock.Playing = !app.Clock.Playing; RefreshControls(); }
        public void Step() { app.StepSeasons(1); }
        public void SetSpeed(int seasonsPerSecond, bool max) { speedSlider.value = seasonsPerSecond; fastForwardToggle.value = max; }

        // ---------- the picker ----------

        void AddSkinPicker(VisualElement box)
        {
            var row = new VisualElement(); row.AddToClassList("skin-row"); box.Add(row);
            foreach (var s in Skins.All)
            {
                var skin = s;
                var b = new Button(() => PickSkin(skin)) { name = "skin-" + s.Id, text = s.Name };
                b.AddToClassList("skin-button"); b.AddToClassList("mode-button");
                skinButtons.Add(b); row.Add(b);
            }
            skinAbout = new Label(); skinAbout.AddToClassList("menu-hint"); skinAbout.AddToClassList("skin-about"); box.Add(skinAbout);
        }

        /// <summary>The player's pick: kept for the next time, and put on at once.</summary>
        public void PickSkin(Skin s) { Skins.Save(s); app.UseSkin(s); ShowSkinPicked(); }

        void ShowSkinPicked()
        {
            for (int i = 0; i < skinButtons.Count; i++) skinButtons[i].EnableInClassList("selected", Skins.All[i] == app.SkinWanted);
            if (skinAbout != null) skinAbout.text = app.SkinWanted.About;
        }
    }
}
