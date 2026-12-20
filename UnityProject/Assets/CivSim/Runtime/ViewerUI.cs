using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using CivSim.Core.Characters;
using CivSim.Core.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>
    /// Binds Viewer.uxml to a ViewerApp: time controls, seed and new-world, the settlement panel with its notables,
    /// the character (biography) panel, and the chronicle (newest first, optionally filtered by the selected
    /// settlement). Plain class over a root element, so it also works on a cloned tree with no panel (ViewerCheck).
    /// </summary>
    public sealed class ViewerUI
    {
        public const int ChronicleLimit = 300;
        static readonly string[] SeasonNames = { "Spring", "Summer", "Autumn", "Winter" };
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        readonly ViewerApp app;
        readonly VisualElement root, mapArea, notablesList, characterPanel;
        readonly Button playButton, stepButton, newWorldButton, closeCharacterButton;
        readonly SliderInt speedSlider;
        readonly Toggle fastForwardToggle, chronicleFilterToggle;
        readonly TextField seedField;
        readonly Label dateLabel, speedLabel, settlementTitle, settlementStats, characterTitle, characterBody, chronicleCount, worldStats;
        readonly ListView chronicleList;

        readonly List<WorldEvent> chronicleItems = new List<WorldEvent>();
        int chronicleSeen = -1, chronicleFilterFor = -1;
        string notablesKey;
        int shownCharacter = -1;
        float refreshTimer;
        bool dirty;

        public IReadOnlyList<WorldEvent> ChronicleItems { get { return chronicleItems; } }
        public int NotableButtonCount { get { return notablesList.childCount; } }
        public string SettlementStatsText { get { return settlementStats.text; } }
        public string CharacterText { get { return characterBody.text; } }
        public string DateText { get { return dateLabel.text; } }
        public VisualElement MapArea { get { return mapArea; } }

        public ViewerUI(VisualElement root, ViewerApp app)
        {
            this.root = root;
            this.app = app;
            playButton = Q<Button>("playButton");
            stepButton = Q<Button>("stepButton");
            newWorldButton = Q<Button>("newWorldButton");
            closeCharacterButton = Q<Button>("closeCharacterButton");
            speedSlider = Q<SliderInt>("speedSlider");
            fastForwardToggle = Q<Toggle>("fastForwardToggle");
            chronicleFilterToggle = Q<Toggle>("chronicleFilterToggle");
            seedField = Q<TextField>("seedField");
            dateLabel = Q<Label>("dateLabel");
            speedLabel = Q<Label>("speedLabel");
            settlementTitle = Q<Label>("settlementTitle");
            settlementStats = Q<Label>("settlementStats");
            characterTitle = Q<Label>("characterTitle");
            characterBody = Q<Label>("characterBody");
            chronicleCount = Q<Label>("chronicleCount");
            worldStats = Q<Label>("worldStats");
            mapArea = Q<VisualElement>("mapArea");
            notablesList = Q<VisualElement>("notablesList");
            characterPanel = Q<VisualElement>("characterPanel");
            chronicleList = Q<ListView>("chronicleList");

            playButton.clicked += () => { if (!app.Generating) app.Clock.Playing = !app.Clock.Playing; RefreshControls(); };
            stepButton.clicked += () => app.StepSeasons(1);
            newWorldButton.clicked += OnNewWorldClicked;
            closeCharacterButton.clicked += () => ShowCharacter(-1);
            speedSlider.value = Mathf.RoundToInt(app.Clock.SeasonsPerSecond);
            speedSlider.RegisterValueChangedCallback(e => { app.Clock.SeasonsPerSecond = e.newValue; RefreshControls(); });
            fastForwardToggle.RegisterValueChangedCallback(e => { app.Clock.FastForward = e.newValue; RefreshControls(); });
            chronicleFilterToggle.RegisterValueChangedCallback(e => RefreshChronicle(true));
            seedField.value = app.Seed.ToString(Inv);

            chronicleList.itemsSource = chronicleItems;
            chronicleList.makeItem = () =>
            {
                var l = new Label();
                l.AddToClassList("chronicle-item");
                return l;
            };
            chronicleList.bindItem = (el, i) =>
            {
                var e = chronicleItems[i];
                var l = (Label)el;
                l.text = Describe(e);
                l.EnableInClassList("with-character", e.CharacterId >= 0);
            };
            chronicleList.selectionChanged += OnChronicleSelection;

            mapArea.RegisterCallback<PointerDownEvent>(OnMapPointerDown);
            mapArea.RegisterCallback<GeometryChangedEvent>(_ => app.OnMapAreaResized());
        }

        T Q<T>(string name) where T : VisualElement
        {
            var e = root.Q<T>(name);
            if (e == null) throw new InvalidOperationException("Viewer.uxml has no " + typeof(T).Name + " named '" + name + "'");
            return e;
        }

        // ---------- refresh ----------

        /// <summary>Called every frame; panels refresh at most a few times a second unless forced.</summary>
        public void Tick(float dt, bool worldChanged)
        {
            refreshTimer -= dt;
            dirty |= worldChanged;
            if (!dirty || refreshTimer > 0) return;
            refreshTimer = 0.2f;
            dirty = false;
            RefreshAll();
        }

        /// <summary>The chronicle's "selected settlement only" filter.</summary>
        public bool FilterBySelection
        {
            get { return chronicleFilterToggle.value; }
            set { chronicleFilterToggle.SetValueWithoutNotify(value); RefreshChronicle(true); }
        }

        public void RefreshAll()
        {
            RefreshControls();
            RefreshSettlement();
            RefreshChronicle(false);
            if (shownCharacter >= 0) ShowCharacter(shownCharacter);
        }

        /// <summary>A new world was made: forget per-world state and redraw everything.</summary>
        /// <summary>A world is being built in the background: say so and block a second request.</summary>
        public void OnGenerating(ulong seed)
        {
            newWorldButton.SetEnabled(false);
            RefreshControls();
            dateLabel.text = "Building world " + seed.ToString(Inv) + "...";
        }

        public void OnNewWorld()
        {
            newWorldButton.SetEnabled(true);
            chronicleSeen = -1;
            notablesKey = null;
            shownCharacter = -1;
            characterPanel.AddToClassList("hidden");
            chronicleList.ClearSelection();
            seedField.SetValueWithoutNotify(app.Seed.ToString(Inv));
            RefreshAll();
        }

        public void OnSelectionChanged()
        {
            notablesKey = null;
            RefreshSettlement();
            RefreshChronicle(false);
        }

        void RefreshControls()
        {
            var w = app.World;
            playButton.text = app.Clock.Playing ? "Pause" : "Play";
            speedLabel.text = app.Clock.FastForward ? "max" : app.Clock.SeasonsPerSecond.ToString("0", Inv);
            if (app.Generating) { dateLabel.text = "Building world " + seedField.value + "..."; return; }
            if (w == null) return;
            dateLabel.text = "Year " + w.Year + ", " + SeasonNames[World.SeasonOfYear(w.Season)];
            int alive = 0;
            foreach (var s in w.Settlements) if (s.Alive) alive++;
            worldStats.text = "Population " + N(w.Population) + " in " + alive + " settlements (" + w.Sites.Count + " sites)   "
                + "notables " + w.LivingNotables + "   events " + N(w.Chronicle.Count) + "   last step "
                + app.Clock.LastStepMs.ToString("0.0", Inv) + " ms";
        }

        void RefreshSettlement()
        {
            var w = app.World;
            var s = app.SelectedSettlementObject;
            if (w == null || s == null)
            {
                settlementTitle.text = "No settlement selected";
                settlementStats.text = "Click a settlement on the map.";
                SetNotables(w, null);
                return;
            }
            var state = MapView.StateOf(w, s);
            settlementTitle.text = "Settlement " + s.Id + (s.Alive ? "" : " (abandoned)")
                + (state == MapView.SettlementState.Famine ? "  [famine]" : state == MapView.SettlementState.RecentRiot ? "  [riot]" : "");

            var sb = new StringBuilder();
            var p = w.Params;
            double need = Simulator.AnnualConsumption(s, p);
            sb.Append("Site ").Append(s.SiteId).Append(", fertility ").Append(F2(w.Sites[s.SiteId - 1].Fertility))
              .Append(", materials ").Append(F2(s.Materials)).Append('\n');
            sb.Append("Population ").Append(N(s.Population)).Append('\n');
            sb.Append("Food: ").Append(Pct(s.FoodSatisfaction)).Append(" of need met, stores ")
              .Append(need > 0 ? (s.FoodStores / need).ToString("0.00", Inv) : "-").Append(" years, prosperity ").Append(F2(s.Prosperity)).Append('\n');
            sb.Append("Safety ").Append(Pct(s.Safety)).Append(", raid pressure ").Append(F2(s.RaidPressure)).Append('\n');
            sb.Append("Goods ").Append(s.Goods.ToString("N0", Inv)).Append(" (").Append(Economy.GoodsPerCapita(s).ToString("0.00", Inv)).Append(" per head)\n");
            sb.Append("Jobs (people / labor):\n");
            foreach (int occ in Economy.Occupations)
            {
                long people = 0;
                for (int b = 0; b < s.BandCount; b++) people += s.CountInOccupation(b, occ);
                sb.Append("  ").Append(Economy.Name(occ)).Append("s ").Append(N(people)).Append(" / ").Append(Economy.Labor(w, s, occ).ToString("N0", Inv)).Append('\n');
            }
            sb.Append("Groups ").Append(s.GroupIds.Count).Append(", migrants in/out ").Append(N(s.MigrantsIn)).Append(" / ").Append(N(s.MigrantsOut));
            if (s.FoundedFrom > 0) sb.Append("\nFounded year ").Append(World.YearOf(s.FoundedSeason)).Append(" from settlement ").Append(s.FoundedFrom);
            settlementStats.text = sb.ToString();
            SetNotables(w, s);
        }

        /// <summary>Rebuild the notable buttons only when the set changes, so a click in progress is not lost.</summary>
        void SetNotables(World w, Settlement s)
        {
            var key = new StringBuilder();
            if (s != null) foreach (var ch in s.Notables) key.Append(ch.Id).Append(ch.Status == CharacterStatus.Active ? 'a' : 'i').Append(',');
            string k = (s != null ? s.Id : 0) + ":" + key;
            if (k == notablesKey)
            {
                // Same people: just update standing in the labels.
                if (s != null) for (int i = 0; i < s.Notables.Count && i < notablesList.childCount; i++) ((Button)notablesList[i]).text = NotableLine(s.Notables[i]);
                return;
            }
            notablesKey = k;
            notablesList.Clear();
            if (s == null) return;
            if (s.Notables.Count == 0) { notablesList.Add(new Label("(none)")); return; }
            foreach (var ch in s.Notables)
            {
                int id = ch.Id;
                var b = new Button(() => ShowCharacter(id)) { text = NotableLine(ch) };
                b.AddToClassList("notable-button");
                b.EnableInClassList("inactive", ch.Status != CharacterStatus.Active);
                notablesList.Add(b);
            }
        }

        static string NotableLine(Character ch)
        {
            return NameOf(ch) + ", " + ch.AgeYears + (ch.Status == CharacterStatus.Imprisoned ? ", imprisoned" : "")
                + (ch.FactionGroup >= 0 ? ", faction leader" : "") + "  (standing " + ch.Standing.ToString("0.00", Inv) + ")";
        }

        void RefreshChronicle(bool force)
        {
            var w = app.World;
            if (w == null) return;
            int filterFor = chronicleFilterToggle.value ? app.SelectedSettlement : 0;
            if (!force && chronicleSeen == w.Chronicle.Count && filterFor == chronicleFilterFor) return;
            chronicleSeen = w.Chronicle.Count;
            chronicleFilterFor = filterFor;

            chronicleItems.Clear();
            int matched = 0;
            for (int i = w.Chronicle.Count - 1; i >= 0; i--)
            {
                var e = w.Chronicle[i];
                if (filterFor > 0 && e.Settlement != filterFor) continue;
                matched++;
                if (chronicleItems.Count < ChronicleLimit) chronicleItems.Add(e);
            }
            chronicleCount.text = (chronicleFilterToggle.value
                    ? (app.SelectedSettlement > 0 ? "Settlement " + app.SelectedSettlement + ": " : "No settlement selected: ")
                    : "All settlements: ")
                + N(matched) + " events" + (matched > chronicleItems.Count ? ", newest " + chronicleItems.Count + " shown" : "")
                + ". Blue rows name a character: click to see them.";
            chronicleList.ClearSelection();
            chronicleList.RefreshItems();
        }

        string Describe(WorldEvent e)
        {
            string s = e.ToString();
            if (e.CharacterId >= 0 && app.World != null && e.CharacterId <= app.World.Characters.Count)
                s += " (" + NameOf(app.World.CharacterById(e.CharacterId)) + ")";
            return s;
        }

        void OnChronicleSelection(IEnumerable<object> selected)
        {
            foreach (var o in selected)
                if (o is WorldEvent e && e.CharacterId >= 0) { ShowCharacter(e.CharacterId); return; }
        }

        /// <summary>Show a character's biography (id &lt; 0 hides the panel).</summary>
        public void ShowCharacter(int id)
        {
            var w = app.World;
            if (id < 0 || w == null || id > w.Characters.Count)
            {
                shownCharacter = -1;
                characterPanel.AddToClassList("hidden");
                return;
            }
            shownCharacter = id;
            characterPanel.RemoveFromClassList("hidden");
            var ch = w.CharacterById(id);
            characterTitle.text = NameOf(ch) + " (#" + ch.Id + ")";

            var sb = new StringBuilder();
            sb.Append(ch.Status).Append(", age ").Append(ch.AgeYears).Append(", settlement ").Append(ch.Settlement)
              .Append(", rose year ").Append(World.YearOf(ch.RoseSeason)).Append('\n');
            sb.Append("Standing ").Append(F2(ch.Standing)).Append(" (peak ").Append(F2(ch.PeakStanding)).Append("), riots led ").Append(ch.RiotsLed).Append('\n');
            sb.Append("Occupation ").Append(Economy.Name(ch.CohortOrigin.Occupation)).Append('\n');
            if (ch.Traits != null && ch.Traits.Length > 0)
            {
                sb.Append("Traits: ");
                for (int i = 0; i < ch.Traits.Length; i++) sb.Append(i > 0 ? ", " : "").Append(w.Defs.Traits[ch.Traits[i]].Name);
                sb.Append('\n');
            }
            if (ch.BaseAxes != null)
            {
                sb.Append("Axes: ");
                for (int i = 0; i < ch.BaseAxes.Length && i < w.Defs.Axes.Length; i++)
                    sb.Append(i > 0 ? ", " : "").Append(w.Defs.Axes[i].Name).Append(' ').Append(ch.BaseAxes[i].ToString("+0.0;-0.0", Inv));
                sb.Append('\n');
            }
            sb.Append("\nBiography:\n");
            if (ch.Biography.Count == 0) sb.Append("(empty)");
            foreach (var line in ch.Biography) sb.Append("- ").Append(line).Append('\n');
            characterBody.text = sb.ToString().TrimEnd();
        }

        // ---------- input ----------

        void OnNewWorldClicked()
        {
            if (!ulong.TryParse(seedField.value.Trim(), NumberStyles.Integer, Inv, out ulong seed))
            {
                seedField.SetValueWithoutNotify(app.Seed.ToString(Inv));
                return;
            }
            app.NewWorldAsync(seed);
        }

        void OnMapPointerDown(PointerDownEvent e)
        {
            if (e.button != 0) return;
            // Panel coordinates (origin top left, panel scale) to screen pixels (origin bottom left).
            var rb = root.worldBound;
            if (rb.width <= 0 || rb.height <= 0) return;
            float x = (e.position.x - rb.x) / rb.width * Screen.width;
            float y = Screen.height - (e.position.y - rb.y) / rb.height * Screen.height;
            app.OnMapClicked(new Vector2(x, y));
        }

        /// <summary>The map area in normalized screen coordinates (origin bottom left), for the camera's viewport.</summary>
        public Rect MapViewport()
        {
            var rb = root.worldBound;
            var mb = mapArea.worldBound;
            if (rb.width <= 0 || rb.height <= 0 || mb.width <= 0 || mb.height <= 0) return new Rect(0, 0, 1, 1);
            return new Rect((mb.x - rb.x) / rb.width, 1 - (mb.yMax - rb.y) / rb.height, mb.width / rb.width, mb.height / rb.height);
        }

        // ---------- formatting ----------

        /// <summary>Core does not name characters yet; fall back to the id.</summary>
        public static string NameOf(Character ch)
        {
            return string.IsNullOrEmpty(ch.Name) ? "Character #" + ch.Id : ch.Name;
        }

        static string N(long v) { return v.ToString("N0", Inv); }
        static string F2(double v) { return v.ToString("0.00", Inv); }
        static string Pct(double v) { return (v * 100).ToString("0", Inv) + "%"; }
    }
}
