using System;
using System.Collections;
using System.Diagnostics;
using System.Threading.Tasks;
using CivSim.Core.Definitions;
using CivSim.Core.Simulation;
using UnityEngine;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;

namespace CivSim.Viewer
{
    /// <summary>
    /// The viewer: owns the world, steps it on the main thread through a SimClock, and keeps the map (MapView) and the
    /// UI Toolkit panels (ViewerUI) in sync. Also the API the editor check drives (NewWorld, StepSeasons, Select).
    ///
    /// Command line (player builds): [-civsimSeed N] starts with that world. -civsimCapture &lt;file.png&gt; [-civsimCaptureSeasons N | -civsimYears N] steps N seasons
    /// (default 100) or N years, selects the settlement with the most notables and shows the first one's biography, turns
    /// on the Faith map mode, opens the Faiths tab and the "Why?" panel of the most recent conversion (or the latest event
    /// with causes), saves a screenshot, then switches to the Timeline tab and saves &lt;file&gt;-timeline.png, and quits.
    /// </summary>
    public sealed class ViewerApp : MonoBehaviour
    {
        public UIDocument Document;
        public MapView Map;
        [Tooltip("Seed of the first world.")]
        public long StartSeed = 1;

        public World World { get; private set; }
        public ulong Seed { get; private set; }
        public readonly SimClock Clock = new SimClock();
        public int SelectedSettlement { get; private set; }
        public ViewerUI UI { get; private set; }
        public double LastCreateMs { get; private set; }
        /// <summary>True while a world is being built on a worker thread (NewWorldAsync).</summary>
        public bool Generating { get { return pending != null; } }

        Task<World> pending;
        ulong pendingSeed;
        Stopwatch pendingWatch;

        public Settlement SelectedSettlementObject
        {
            get { return World != null && SelectedSettlement > 0 && SelectedSettlement <= World.Settlements.Count ? World.Settlements[SelectedSettlement - 1] : null; }
        }

        void Start()
        {
            if (Document != null && Document.rootVisualElement != null) BindUI(Document.rootVisualElement);
            ulong seed = ulong.TryParse(Arg("-civsimSeed"), out ulong argSeed) ? argSeed : (ulong)Math.Max(0, StartSeed);
            NewWorldAsync(seed);
            string capture = Arg("-civsimCapture");
            if (capture != null)
            {
                Application.runInBackground = true;
                int seasons = int.TryParse(Arg("-civsimCaptureSeasons"), out int n) ? n : 100;
                if (int.TryParse(Arg("-civsimYears"), out int years)) seasons = 4 * years;
                StartCoroutine(CaptureAndQuit(capture, seasons));
            }
        }

        void Update()
        {
            if (pending != null)
            {
                if (!pending.IsCompleted) return;
                var task = pending;
                pending = null;
                if (task.IsFaulted) { Debug.LogException(task.Exception); if (UI != null) UI.OnNewWorld(); return; }
                Install(task.Result, pendingSeed, pendingWatch.Elapsed.TotalMilliseconds);
            }
            int stepped = Clock.Advance(World, Time.unscaledDeltaTime);
            if (stepped > 0) Map.Refresh(World, SelectedSettlement);
            if (UI != null) UI.Tick(Time.unscaledDeltaTime, stepped > 0);
        }

        /// <summary>Bind the panels to a tree cloned from Viewer.uxml (the UIDocument's, or the editor check's).</summary>
        public ViewerUI BindUI(VisualElement root)
        {
            UI = new ViewerUI(root, this);
            if (World != null) UI.OnNewWorld();
            return UI;
        }

        /// <summary>Build a new world (it runs its prehistory, so this takes a moment) and redraw everything.</summary>
        public void NewWorld(ulong seed)
        {
            var sw = Stopwatch.StartNew();
            var w = World.Create(DefaultDefs.Create(), new SimParams(), seed);
            Install(w, seed, sw.Elapsed.TotalMilliseconds);
        }

        /// <summary>
        /// Build a new world on a worker thread, keeping the UI responsive; it replaces the current one when done.
        /// Safe because a world shares no mutable state with anything else (Core has no static mutable state); all
        /// stepping stays on the main thread. Ignored while another world is being built.
        /// </summary>
        public void NewWorldAsync(ulong seed)
        {
            if (pending != null) return;
            Clock.Playing = false;
            pendingSeed = seed;
            pendingWatch = Stopwatch.StartNew();
            pending = Task.Run(() => World.Create(DefaultDefs.Create(), new SimParams(), seed));
            if (UI != null) UI.OnGenerating(seed);
        }

        void Install(World w, ulong seed, double ms)
        {
            Seed = seed;
            World = w;
            LastCreateMs = ms;
            SelectedSettlement = 0;
            Map.Build(World);
            Map.Refresh(World, 0);
            OnMapAreaResized();
            if (UI != null) UI.OnNewWorld();
            Debug.Log("[CivSim viewer] new world, seed " + seed + ": " + World.Sites.Count + " sites, " + World.Edges.Count
                + " links, " + World.Settlements.Count + " settlements, built in " + LastCreateMs.ToString("0") + " ms");
        }

        /// <summary>Step a number of seasons now (the Step button, the editor check), then redraw.</summary>
        public void StepSeasons(int seasons)
        {
            if (World == null || Generating) return;
            for (int i = 0; i < seasons; i++) Clock.Step(World);
            Map.Refresh(World, SelectedSettlement);
            if (UI != null) UI.RefreshAll();
        }

        /// <summary>Colour the map by settlement state or by majority belief.</summary>
        public void SetMapMode(MapView.MapMode mode)
        {
            Map.Mode = mode;
            if (World != null) Map.Refresh(World, SelectedSettlement);
        }

        public void Select(int settlementId)
        {
            SelectedSettlement = World != null && settlementId > 0 && settlementId <= World.Settlements.Count ? settlementId : 0;
            Map.Refresh(World, SelectedSettlement);
            if (UI != null) UI.OnSelectionChanged();
        }

        /// <summary>A click on the map area, in screen pixels: select the settlement under it, or clear the selection.</summary>
        public void OnMapClicked(Vector2 screen)
        {
            if (World == null || Map.MapCamera == null) return;
            Select(Map.PickSettlement(World, Map.ScreenToMap(screen)));
        }

        /// <summary>Fit the camera's viewport to the map area between the panels.</summary>
        public void OnMapAreaResized()
        {
            if (Map.MapCamera == null) return;
            if (UI != null) Map.MapCamera.rect = UI.MapViewport();
            Map.FitCamera();
        }

        // ---------- verification hook ----------

        IEnumerator CaptureAndQuit(string path, int seasons)
        {
            while (World == null || Generating) yield return null;
            StepSeasons(seasons);
            // The settlement with the most notables (ties: most people), so the biography panel has something to show.
            Settlement best = null;
            foreach (var s in World.Settlements)
                if (s.Alive && (best == null || s.Notables.Count > best.Notables.Count || (s.Notables.Count == best.Notables.Count && s.Population > best.Population))) best = s;
            Select(best != null ? best.Id : 0);
            var sel = SelectedSettlementObject;
            if (UI != null && sel != null && sel.Notables.Count > 0) UI.ShowCharacter(sel.Notables[0].Id);
            ulong why = 0;
            if (UI != null)
            {
                UI.SetMapMode(MapView.MapMode.Faith);
                UI.SelectTab(ViewerUI.Tab.Faiths);
                for (int i = World.Chronicle.Count - 1; i >= 0 && why == 0; i--)
                    if (World.Chronicle[i].Type == WorldEventType.Conversion && World.Chronicle[i].Causes.Count > 0) why = World.Chronicle[i].Id;
                for (int i = World.Chronicle.Count - 1; i >= 0 && why == 0; i--)
                    if (World.Chronicle[i].Causes.Count > 0) why = World.Chronicle[i].Id;
                if (why != 0) UI.ShowWhy(why);
                UI.RefreshAll();
            }
            for (int i = 0; i < 30; i++) yield return null;
            ScreenCapture.CaptureScreenshot(path);
            int ideas = 0, majorities = 0;
            foreach (var idea in World.Ideas) if (!idea.Extinct) ideas++;
            foreach (var s in World.Settlements) if (s.Alive && s.MajorityBelief > 0) majorities++;
            Debug.Log("[CivSim viewer] capture: year " + World.Year + ", selected settlement " + SelectedSettlement + ", map " + Map.SiteObjectCount
                + " site objects / " + Map.EdgeObjectCount + " edge objects, mode " + Map.Mode + ", " + ideas + " ideas, " + majorities
                + " settlements with a majority belief, why #" + why + ", screenshot " + path);
            for (int i = 0; i < 10; i++) yield return null;
            if (UI != null)
            {
                UI.SelectTab(ViewerUI.Tab.Timeline);
                for (int i = 0; i < 30; i++) yield return null;
                string second = System.IO.Path.ChangeExtension(path, null) + "-timeline.png";
                ScreenCapture.CaptureScreenshot(second);
                Debug.Log("[CivSim viewer] capture: timeline tab with " + UI.TimelineRowCount + " entries, screenshot " + second);
                for (int i = 0; i < 10; i++) yield return null;
            }
            Application.Quit();
        }

        static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
            return null;
        }
    }
}
