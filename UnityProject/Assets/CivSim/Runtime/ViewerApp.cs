using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CivSim.Core.Characters;
using CivSim.Core.Data;
using CivSim.Core.Definitions;
using CivSim.Core.Player;
using CivSim.Core.Save;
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
    /// (default 100) or N years, selects a settlement with a temple (a holy site with rivals if there is one) and shows
    /// its high priest's biography, turns on the Faith map mode, opens the Faiths tab, scrolls the settlement panel to its
    /// temple and saves a screenshot; then saves the Timeline tab as &lt;file&gt;-timeline.png and the History tab (with a
    /// hover readout on the ideas chart) as &lt;file&gt;-history.png and its selected-settlement charts as
    /// &lt;file&gt;-history-settlement.png; then the Technology map and tab with a technique ringed and the settlement
    /// panel's Technology section as &lt;file&gt;-tech.png, and the Soil map with the technology history as
    /// &lt;file&gt;-soil.png; then the Polity map with the largest polity ringed, its capital selected (the settlement
    /// panel scrolled to its Polity section) and its detail open in the Polities tab as &lt;file&gt;-polities.png, and the
    /// polity history charts as &lt;file&gt;-polities-history.png; then the Wars map with the newest war going on (else the
    /// latest war) open in the Wars tab, its front selected (the settlement panel scrolled to its War section) as
    /// &lt;file&gt;-wars.png, and the war history charts as &lt;file&gt;-wars-history.png; trade, resources and people
    /// captures follow; then (M13) the storyteller on Drama, a drought, a plague and a vision aimed through the plan
    /// editor, two years on, the Player tab as &lt;file&gt;-player.png, its interventions as
    /// &lt;file&gt;-player-interventions.png and the player history as &lt;file&gt;-player-history.png, and quits.
    /// M19: a normal launch opens the start screen (ShowMenuOnStart) over a backdrop world of a random seed; the game
    /// loop (NewGameAsync, StartGame, LoadGame, Continue, autosave) is below. -kleioMenuCapture &lt;file.png&gt; captures
    /// the start screen, the cards, the pause menu and a win banner (MenuCaptureAndQuit).
    /// </summary>
    public sealed partial class ViewerApp : MonoBehaviour
    {
        public UIDocument Document;
        public MapView Map;
        [Tooltip("Seed of the first world (when the start screen is off; with it on, the backdrop world's seed is random).")]
        public long StartSeed = 1;
        /// <summary>M19: show the start screen (ViewerUI.ShowMenu) when the scene starts, over a backdrop world that runs
        /// slowly. False in capture mode (-civsimCapture), the build track's self-test and the editor check (which never
        /// runs Start).</summary>
        [Tooltip("Show the start screen at launch (off for captures and self-tests).")]
        public bool ShowMenuOnStart = true;

        public World World { get; private set; }
        public ulong Seed { get; private set; }
        public readonly SimClock Clock = new SimClock();
        /// <summary>Per-year series the viewer records while the world runs (the History tab); reset on a new world.</summary>
        public HistoryRecorder History { get; private set; } = new HistoryRecorder();
        public int SelectedSettlement { get; private set; }
        public ViewerUI UI { get; private set; }
        public double LastCreateMs { get; private set; }
        /// <summary>True while a world is being built or loaded on a worker thread (NewWorldAsync, NewGameAsync, OpenAsync).</summary>
        public bool Generating { get { return pending != null || opening != null; } }
        /// <summary>True while a save is being loaded, or the game rewound, on a worker (OpenAsync, RewindAsync).</summary>
        public bool Opening { get { return opening != null; } }

        Task<World> pending;
        // M18: the years before a fast load's snapshot, replayed on a worker for the history charts (Backfilling).
        sealed class Backfill { public Task<HistoryRecorder> Task; public World For; public volatile bool Cancel; public string Took; }
        Backfill backfill;
        ulong pendingSeed;
        Stopwatch pendingWatch;

        public Settlement SelectedSettlementObject
        {
            get { return World != null && SelectedSettlement > 0 && SelectedSettlement <= World.Settlements.Count ? World.Settlements[SelectedSettlement - 1] : null; }
        }

        void Awake() { Clock.AfterStep = w => History.AfterStep(w); }
        void OnDestroy() { CancelBackfill(); FinishAutosave(); Watchdog.Stop(); }

        /// <summary>The most frames a second drawn.</summary>
        public const int MostFrames = 60;

        /// <summary>Draw in step with the screen, at most MostFrames a second. Never without: presenting as fast as the
        /// graphics card can hung the display driver of an Intel Mac, and macOS then ended the player's session (6.37).</summary>
        public static void PaceFrames()
        {
            double hz = Screen.currentResolution.refreshRateRatio.value;
            QualitySettings.vSyncCount = Mathf.Clamp(Mathf.RoundToInt((float)(hz / MostFrames)), 1, 4); // 1 at 60 Hz, 2 at 120
            Application.targetFrameRate = MostFrames; // where there is no screen to wait for
        }

        /// <summary>The sounds, or null (batch runs and the editor check have none).</summary>
        public SoundPlayer Sound { get; private set; }

        /// <summary>Follow the player's motion setting (a running app only; the editor check's map never moves by itself).</summary>
        public void ApplyMotion()
        {
            if (Map == null || !Application.isPlaying) return;
            if (SoundSettings.Motion) Map.Motion = true; else if (Map.Motion) Map.StopMotion();
        }

        World cueWorld;
        int cueSeen;
        float troubleAge;
        readonly List<(int site, Cue cue, float weight)> cueBatch = new List<(int, Cue, float)>();
        const int PulsesAFrame = 6;

        /// <summary>Show and sound the events since the last look: the strongest few as rings on the map, the strongest of
        /// all as a sound (in a game only, not behind the start menu).</summary>
        void FeedCues()
        {
            var w = World;
            if (w != cueWorld || w.Chronicle.Count < cueSeen) { cueWorld = w; cueSeen = w.Chronicle.Count; return; }
            cueBatch.Clear();
            for (; cueSeen < w.Chronicle.Count; cueSeen++)
                if (WorldCues.TryGet(w, w.Chronicle[cueSeen], out var cue, out float weight)) cueBatch.Add((WorldCues.SiteOf(w, w.Chronicle[cueSeen]), cue, weight));
            if (cueBatch.Count == 0) return;
            cueBatch.Sort((a, b) => b.weight.CompareTo(a.weight));
            for (int i = 0; i < cueBatch.Count && i < PulsesAFrame; i++) Map.Pulse(cueBatch[i].site, WorldCues.ColorOf(cueBatch[i].cue), cueBatch[i].weight);
            if (Sound == null || UI == null || UI.MenuShown) return;
            float least = Clock.FastForward || Clock.SeasonsPerSecond > WorldCues.FastSeasons ? WorldCues.FastSoundWeight : WorldCues.SoundWeight;
            foreach (var c in cueBatch) if (c.weight < least || Sound.Play(c.cue, c.weight, PanOf(c.site))) break;
        }

        float PanOf(int site) { return site > 0 ? (float)(World.Sites[site - 1].X / Map.Side * 2 - 1) * 0.6f : 0; }

        /// <summary>The scenario ended: its sound, and for a win a ring from every town, outward from the selected one.</summary>
        public void CueOutcome(bool won)
        {
            if (Sound != null) Sound.Play(won ? Cue.Won : Cue.Lost);
            if (won) { var s = SelectedSettlementObject; Map.Ripple(World, s != null ? s.SiteId : 0, WorldCues.ColorOf(Cue.Won)); }
        }

        void CueHand(InterventionPlan plan)
        {
            int s = plan.Settlement;
            if (PlayerSystem.Def(plan.Kind).Target == LeverTarget.Character && plan.Character > 0 && plan.Character <= World.Characters.Count) s = World.CharacterById(plan.Character).Settlement;
            int site = s > 0 && s <= World.Settlements.Count ? World.Settlements[s - 1].SiteId : 0;
            if (site > 0) for (int i = 0; i < 3; i++) Map.Pulse(site, WorldCues.ColorOf(Cue.Hand), 0.9f - 0.2f * i, 0.25f * i);
            if (Sound != null) Sound.Play(Cue.Hand, 1, PanOf(site));
        }

        void AnimateFrame()
        {
            Map.Animate(World, Time.unscaledDeltaTime, Clock.Playing);
            if (UI != null && UI.Panels != null) UI.Panels.Tick(Time.unscaledDeltaTime);
            if (Map.CameraGliding && UI != null) UI.RefreshMapLabels();
            if (Sound == null || World == null) return;
            Sound.Ducked = UI != null && UI.PauseShown;
            if ((troubleAge += Time.unscaledDeltaTime) > 0.5f) { troubleAge = 0; Sound.Trouble = UI != null && UI.MenuShown ? 0 : WorldCues.Trouble(World); }
        }

        void Start()
        {
            bool scripted = Environment.GetCommandLineArgs().Any(a => a.StartsWith("-kleio", StringComparison.Ordinal) || a.StartsWith("-civsim", StringComparison.Ordinal));
            if (scripted) { SoundSettings.Persist = false; AudioListener.volume = 0; } // silent, with the default settings
            PaceFrames();
            PlayerSoak.Prepare(); // a soak's saves and logs go to a folder of its own
            PlayerRemote.Prepare();
            Watchdog.Start(Path.Combine(SaveFolder, "logs"));
            if (!Application.isBatchMode) Sound = gameObject.AddComponent<SoundPlayer>();
            Skins.Current = Skins.Chosen();
            if (Sound != null) Sound.Use(Skins.Current.Sounds);
            if (Document != null && Document.rootVisualElement != null) BindUI(Document.rootVisualElement);
            if (PlayerSelfTest.TryStart(this) || PlayerSoak.TryStart(this) || SkinCapture.TryStart(this)) return;
            PlayerRemote.TryStart(this); // the game goes on as for a player
            string capture = Arg("-civsimCapture");
            string menuCapture = Arg("-kleioMenuCapture");
            if (capture != null || menuCapture != null) ShowMenuOnStart = false;
            bool argGiven = ulong.TryParse(Arg("-civsimSeed"), out ulong argSeed);
            ulong seed = argGiven ? argSeed : ShowMenuOnStart ? ClockSeed() : (ulong)Math.Max(0, StartSeed);
            NewWorldAsync(seed, ShowMenuOnStart);
            if (ShowMenuOnStart && UI != null) UI.ShowMenu();
            if (menuCapture != null)
            {
                Application.runInBackground = true;
                StartCoroutine(MenuCaptureAndQuit(menuCapture));
            }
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
            Watchdog.Beat(Seed, World != null ? World.Season : 0);
            Frame(Time.unscaledDeltaTime);
            Watchdog.Doing = "drawing";
        }

        /// <summary>One frame. Its parts are kept apart: a fault in one is logged and the others go on, so an error in a panel
        /// or in the map's scenery cannot stop time, nor one in the simulation the menus.</summary>
        public void Frame(float dt)
        {
            SlowestMs = 0; SlowestPart = "";
            Part("moving the map", AnimateFrame);
            if (pending != null)
            {
                if (!pending.IsCompleted) { if (UI != null) UI.TickGenerating(BuildProgress); return; } // the current world does not step meanwhile
                bool built = false;
                Part("putting a new world in place", () => built = FinishGenerating());
                if (!built) return;
            }
            if (opening != null)
            {
                if (!opening.Task.IsCompleted) { if (UI != null) UI.TickGenerating(opening.Progress); return; }
                Part("putting a loaded world in place", FinishOpening);
            }
            if (backfill != null && backfill.Task.IsCompleted) Part("joining the history", () => FinishBackfill());
            if (autosaving != null && autosaving.IsCompleted) Part("finishing an autosave", () => FinishAutosave());
            // In an old world a season, an autosave's copy and the panels can each take a while: they take turns, a frame each.
            bool saved = false; int stepped = 0;
            if (Clock.Playing && !WorldBroken) Part("autosaving", () => saved = MaybeAutosave());
            if (saved || panelsTurn) { panelsTurn = false; }
            else if (Clock.Playing && !WorldBroken)
            {
                Watchdog.Doing = "running the world";
                long from = Stopwatch.GetTimestamp();
                try { stepped = Clock.Advance(World, dt); }
                catch (Exception e) { OnWorldFault(e); }
                Timed(stepped > 0 ? "running the world, most of it " + Clock.LongestWhat : "running the world", from);
            }
            else Clock.Advance(null, dt);
            if (stepped > 0) { Part("drawing the map", RefreshMap); Part("showing events", FeedCues); }
            if (UI == null) return;
            bool hold = saved || SlowestMs > LongMs;
            Part("filling the panels", () => panelsTurn = UI.Tick(dt, stepped > 0, hold));
            Part("the menus", UI.TickMenu);
        }

        const double LongMs = 80; // a part of a frame this long leaves the panels to the next frame
        bool panelsTurn;

        void OnApplicationQuit() { Watchdog.Doing = "saving before closing"; if (InGame) Autosave(); FinishAutosave(); Watchdog.Stop(); } // M19: the game in progress is kept
        void OnApplicationFocus(bool focus) { if (!focus && !Application.runInBackground) Watchdog.Away(); }
        void OnApplicationPause(bool paused) { if (paused) Watchdog.Away(); }

        void RefreshMap() { Map.Refresh(World, SelectedSettlement); }

        /// <summary>Faults caught in Frame since the start (the soak fails on any).</summary>
        public int Faults { get; private set; }

        void Part(string what, Action part)
        {
            Watchdog.Doing = what;
            long from = Stopwatch.GetTimestamp();
            try { part(); }
            catch (Exception e) { Faults++; Debug.LogError("[CivSim viewer] a fault while " + what + ":"); Debug.LogException(e); }
            Timed(what, from);
        }

        void Timed(string what, long from)
        {
            double ms = (Stopwatch.GetTimestamp() - from) * 1000.0 / Stopwatch.Frequency;
            if (ms > SlowestMs) { SlowestMs = ms; SlowestPart = what; }
        }

        /// <summary>The part of the last frame that took longest, and how long (the soak's report).</summary>
        public string SlowestPart { get; private set; } = "";
        public double SlowestMs { get; private set; }

        /// <summary>A season failed half way: the world is not to be run on or saved any more. An earlier save is whole.</summary>
        public bool WorldBroken { get; private set; }

        void OnWorldFault(Exception e)
        {
            Faults++; WorldBroken = true; Clock.Playing = false;
            Debug.LogError("[CivSim viewer] the world failed in season " + World.Season + ", seed " + Seed + ":");
            Debug.LogException(e);
            if (UI != null) UI.ShowProblem("Something went wrong in year " + World.Year + " and time has stopped. Press Esc and load your last save: it was made before the trouble.");
        }

        /// <summary>Bind the panels to a tree cloned from Viewer.uxml (the UIDocument's, or the editor check's).</summary>
        public ViewerUI BindUI(VisualElement root)
        {
            UI = new ViewerUI(root, this);
            if (World != null) UI.OnNewWorld();
            return UI;
        }

        /// <summary>Build a new world (it runs its prehistory, so this takes a moment) and redraw everything. It is
        /// made with the data pack in force (Pack; the built-in definitions when none).</summary>
        public void NewWorld(ulong seed)
        {
            var sw = Stopwatch.StartNew();
            var w = World.Create(PackDefs(), PackParams(), seed);
            Install(w, seed, sw.Elapsed.TotalMilliseconds);
        }

        /// <summary>Wait for a world being built on the worker thread and put it in place (the editor check; Update
        /// does the same once the task is done). False if none was pending or it failed.</summary>
        public bool FinishGenerating()
        {
            if (pending == null) return false;
            var task = pending;
            try { task.Wait(); } catch (AggregateException) { }
            pending = null; backdrop = false;
            bool game = pendingGame; pendingGame = false;
            if (task.IsFaulted) { Debug.LogException(task.Exception); if (UI != null) { UI.OnNewWorld(); if (game) UI.OnGameFailed("Something went wrong while shaping the world."); } return false; }
            if (task.Result == null) // M19: a new game for which no world in NewGameTries had a place
            {
                Debug.Log("[CivSim viewer] new game: " + pendingFail);
                if (UI != null) UI.OnGameFailed(pendingFail);
                return false;
            }
            double shown = pendingWatch.Elapsed.TotalMilliseconds; // longer than the build when no frames are drawn: the app starting, or not in front
            Install(task.Result, pendingSeed, buildMs);
            Debug.Log("[CivSim viewer] the build took " + buildMs.ToString("F0") + " ms, shown after " + shown.ToString("F0") + " ms");
            if (game) StartGame(pendingScenario);
            else if (InGame) { GameId = Stamp(); LastAutosaveYear = World.Year; } // a fresh world played on is another game
            return true;
        }

        // ---------- data packs (M15) ----------

        /// <summary>The data pack the world was made with (null: the built-in definitions). A pack is process-wide
        /// (DataPack.Apply installs its tables), so the viewer keeps exactly one in force, the world's: this is always
        /// DataPack.Current. It changes only with the world (UsePack, ResetPack, Load), never while a world is being
        /// built on the worker thread or a season is being stepped, so neither ever runs under another pack.</summary>
        public JsonValue Pack { get; private set; }
        /// <summary>The file the pack in force was read from ("" for none, or one that came with a save).</summary>
        public string PackFile { get; private set; } = "";

        WorldDefs PackDefs() { return Pack == null ? DefaultDefs.Create() : DataPack.Check(Pack); }
        SimParams PackParams() { return Pack == null ? new SimParams() : DataPack.Params(Pack, new SimParams()); }

        /// <summary>The repository's data folder (holding builtin.json) above the project, or null (a built player).</summary>
        public static string PackFolder
        {
            get
            {
                var dir = new DirectoryInfo(Application.dataPath);
                for (int i = 0; i < 4 && dir != null; i++, dir = dir.Parent)
                {
                    string d = Path.Combine(dir.FullName, "data");
                    if (File.Exists(Path.Combine(d, "builtin.json"))) return d;
                }
                return null;
            }
        }

        /// <summary>M18: the player's own packs folder, "packs" in the persistent data folder (saves live beside it, so
        /// they are never listed as packs). EnsureUserPackFolder creates it with the built-in pack as a template.</summary>
        public static string UserPackFolder { get { return Path.Combine(Application.persistentDataPath, "packs"); } }

        /// <summary>Create UserPackFolder if it is missing, with builtin-template.json (the built-in definitions as a pack)
        /// to copy and edit; returns the folder.</summary>
        public static string EnsureUserPackFolder()
        {
            string d = UserPackFolder;
            try
            {
                Directory.CreateDirectory(d);
                string template = Path.Combine(d, "builtin-template.json");
                if (!File.Exists(template)) File.WriteAllText(template, DataPack.Builtin().Write(true) + "\n");
            }
            catch (IOException e) { Debug.LogWarning("[CivSim viewer] can't make the packs folder: " + e.Message); }
            catch (UnauthorizedAccessException e) { Debug.LogWarning("[CivSim viewer] can't make the packs folder: " + e.Message); }
            return d;
        }

        /// <summary>The .json files in PackFolder (if there is one), then those in UserPackFolder, each by name.</summary>
        public static List<string> PackFiles()
        {
            var l = new List<string>();
            foreach (var folder in new[] { PackFolder, UserPackFolder })
            {
                if (folder == null || !Directory.Exists(folder)) continue;
                var here = new List<string>();
                try { here.AddRange(Directory.GetFiles(folder, "*.json")); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                here.Sort(StringComparer.Ordinal);
                l.AddRange(here);
            }
            return l;
        }

        /// <summary>Read a pack file and start a new world with it (UsePack). False, with every problem in why, if the
        /// file can't be read or parsed or the pack doesn't validate; nothing changes then.</summary>
        public bool UsePackFile(string path, ulong seed, out string why, bool async = false)
        {
            JsonValue pack;
            try { pack = JsonValue.Parse(File.ReadAllText(path)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is FormatException || e is ArgumentException || e is NotSupportedException)
            { why = "could not read " + Path.GetFileName(path) + ": " + e.Message; return false; }
            bool ok = UsePack(pack, seed, out why, async);
            if (ok) PackFile = path;
            return ok;
        }

        /// <summary>Install a pack (DataPack.Apply) and start a new world with it: World.Create(DataPack.Apply(pack),
        /// DataPack.Params(pack, new SimParams()), seed). Refused while a world is being built or a season stepped; a
        /// pack that does not validate changes nothing (why lists its errors). Async builds on the worker thread, as
        /// NewWorldAsync does; the pack is installed first and stays until that world is in place.</summary>
        public bool UsePack(JsonValue pack, ulong seed, out string why, bool async = false)
        {
            why = null;
            if (pack == null) { why = "no pack"; return false; }
            if (Generating || Clock.Stepping) { why = "a world is being built; try again when it is done"; return false; }
            WorldDefs defs; SimParams p;
            try
            {
                CancelBackfill(); // its worker must not run under another pack
                DataPack.Check(pack); // validates; throws before anything is installed
                p = DataPack.Params(pack, new SimParams());
                if (InGame) Autosave(); // the game being left, still under its own pack
                defs = DataPack.Apply(pack);
            }
            catch (DataPackException e) { why = string.Join("; ", e.Errors); return false; }
            catch (FormatException e) { why = e.Message; return false; }
            Pack = pack; PackFile = "";
            if (async) StartBuild(seed, defs, p);
            else
            {
                var sw = Stopwatch.StartNew();
                Install(World.Create(defs, p, seed), seed, sw.Elapsed.TotalMilliseconds);
            }
            return true;
        }

        /// <summary>Back to the built-in definitions (DataPack.Reset) with a new world of this seed, since the old one
        /// was made with the pack. Refused while a world is being built or a season stepped.</summary>
        public bool ResetPack(ulong seed, bool async = false)
        {
            if (Generating || Clock.Stepping) return false;
            CancelBackfill();
            if (InGame) Autosave(); // the game being left, still under its own pack
            DataPack.Reset();
            Pack = null; PackFile = "";
            if (async) StartBuild(seed, PackDefs(), PackParams()); else NewWorld(seed);
            return true;
        }

        /// <summary>
        /// Build a new world on a worker thread, keeping the UI responsive; it replaces the current one when done.
        /// Safe because a world shares no mutable state with anything else (Core has no static mutable state); all
        /// stepping stays on the main thread. Ignored while another world is being built.
        /// </summary>
        public void NewWorldAsync(ulong seed, bool asBackdrop = false)
        {
            if (pending != null) return;
            if (InGame) AutosaveSoon(); // the game being left
            StartBuild(seed, PackDefs(), PackParams()); // the definitions are read here, on the main thread, under the world's pack
            backdrop = asBackdrop;
        }

        static volatile bool snapshotsWarm;

        void StartBuild(ulong seed, WorldDefs defs, SimParams p)
        {
            Clock.Playing = false;
            pendingSeed = seed;
            pendingWatch = Stopwatch.StartNew();
            pending = Task.Run(() =>
            {
                var own = Stopwatch.StartNew();
                var w = World.Create(defs, p, seed);
                buildMs = own.Elapsed.TotalMilliseconds;
                // The first snapshot compiles its writers, half a second: here, not in the middle of play.
                if (!snapshotsWarm) { try { Snapshot.Take(w); } catch (SnapshotException) { } snapshotsWarm = true; }
                return w;
            });
            if (UI != null) UI.OnGenerating(seed);
        }

        void Install(World w, ulong seed, double ms, HistoryRecorder history = null, SnapshotKeeper keeper = null)
        {
            DropBackfill(); // a new world: the old one's early years are no use
            Seed = seed;
            World = w; WorldBroken = false;
            LastCreateMs = ms;
            History = history ?? new HistoryRecorder();
            Clock.AfterStep = w2 => History.AfterStep(w2);
            Clock.StopAtEnding = () => InGame;
            Keeper = keeper ?? new SnapshotKeeper(SnapshotYears); // M16: snapshots while playing, for fast saves, loads and rewinds
            Clock.BeforeStep = stepping =>
            {
                var taken = Keeper.Step(stepping);
                if (taken != null) Task.Run(() => taken.Data); // deflated on a worker, not in this frame
            };
            if (history == null) History.Reset(w);
            SelectedSettlement = 0;
            Map.Build(World);
            Map.Refresh(World, 0);
            OnMapAreaResized();
            if (UI != null) UI.OnNewWorld();
            Debug.Log("[CivSim viewer] new world, seed " + seed + ": " + World.Sites.Count + " sites, " + World.Edges.Count
                + " links, " + World.Settlements.Count + " settlements, built in " + LastCreateMs.ToString("0") + " ms");
        }

        // ---------- saves (M14) ----------

        // Each game (from New game to its end, however often it is saved and loaded) has an id, kept in its saves, and one
        // autosave file named by it; manual saves are files of their own. Files from before there were several:
        // kleio-save.json, a manual save, and kleio-autosave.json, the autosave of the game with the id "".
        const string ManualPrefix = "kleio-save", AutoPrefix = "kleio-autosave";
        /// <summary>Autosaves kept: those of the games played last.</summary>
        public const int AutosavesKept = 5;

        /// <summary>The id of the game being played (or last played).</summary>
        public string GameId { get; private set; } = "";
        /// <summary>This game's autosave, written every AutosaveYears and on leaving and quitting.</summary>
        public string AutosavePath { get { return Path.Combine(SaveFolder, AutoPrefix + (GameId.Length > 0 ? "-" + GameId : "") + ".json"); } }
        public static bool IsAutosave(string path) { return Path.GetFileName(path).StartsWith(AutoPrefix, StringComparison.Ordinal); }

        static string lastStamp; static int stamps;
        /// <summary>The time as a name, different every time it is asked.</summary>
        static string Stamp()
        {
            string t = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            stamps = t == lastStamp ? stamps + 1 : 1; lastStamp = t;
            return stamps > 1 ? t + "-" + stamps : t;
        }

        /// <summary>A file for a new manual save.</summary>
        public static string NewSavePath()
        {
            string p;
            do p = Path.Combine(SaveFolder, ManualPrefix + "-" + Stamp() + ".json"); while (File.Exists(p));
            return p;
        }

        /// <summary>Every save there is, newest first (any autosave being written is waited for).</summary>
        public static List<string> SaveFiles()
        {
            if (!Application.isPlaying) WaitForAutosave(); // the game lists what is there (files are replaced whole) and lists again when it is written (UI.OnAutosaved)
            return FilesNewestFirst(SaveFolder, ManualPrefix).Concat(FilesNewestFirst(SaveFolder, AutoPrefix)).OrderByDescending(File.GetLastWriteTimeUtc).ToList();
        }

        static List<string> FilesNewestFirst(string folder, string prefix)
        {
            if (!Directory.Exists(folder)) return new List<string>();
            return Directory.GetFiles(folder, prefix + "*.json").Where(f => { string n = Path.GetFileName(f); return n == prefix + ".json" || n.StartsWith(prefix + "-", StringComparison.Ordinal); })
                .OrderByDescending(File.GetLastWriteTimeUtc).ThenByDescending(f => f, StringComparer.Ordinal).ToList();
        }

        /// <summary>The newest manual save, or null (the Player tab's Load).</summary>
        public static string NewestManualSave() { return FilesNewestFirst(SaveFolder, ManualPrefix).FirstOrDefault(); }

        /// <summary>Delete a save (the load list). False if it can't be.</summary>
        public bool DeleteSave(string path)
        {
            FinishAutosave();
            keptWorld = null; // the game's state may have been in that file alone
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Debug.LogWarning("[CivSim viewer] can't delete " + path + ": " + e.Message); return false; }
            Debug.Log("[CivSim viewer] deleted " + path);
            return true;
        }

        // The world as a manual save holds it: leaving a game just saved or loaded, with nothing done since, writes no
        // autosave, so looking into an old save doesn't replace the later autosave of its game.
        World keptWorld; int keptSeason, keptChoices;
        void KeptIn(string path) { if (IsAutosave(path)) return; keptWorld = World; keptSeason = World.Season; keptChoices = World.Player.Log.Count; }

        /// <summary>The folder of the saves: the persistent data folder, unless the editor check points it elsewhere.</summary>
        public static string SaveFolder { get { return SaveFolderOverride ?? Application.persistentDataPath; } }
        /// <summary>Set by the editor check and the menu capture so they never touch the player's own saves.</summary>
        public static string SaveFolderOverride;

        /// <summary>Years between the snapshots kept while playing (M16).</summary>
        public const int SnapshotYears = 20;

        /// <summary>The snapshots taken while this world was played (and those a loaded save brought), for rewinding.</summary>
        public SnapshotKeeper Keeper { get; private set; } = new SnapshotKeeper(SnapshotYears);

        /// <summary>How the last load went: "snapshot at year Y, then N seasons replayed", or "replayed N seasons" (and why
        /// a snapshot was passed over).</summary>
        public string LastLoad { get; private set; }

        /// <summary>A save of the world as it stands (SaveGame.Of: seed, parameters, the player's log, a snapshot of now
        /// and the ones kept while playing).</summary>
        public SaveGame Save()
        {
            if (World == null) return null;
            var g = SaveGame.Of(World, null, null, true, Keeper.Taken);
            if (InGame) g.Game = GameId;
            return g;
        }

        public bool SaveTo(string path)
        {
            if (World == null || Generating || Clock.Stepping || WorldBroken) return false;
            FinishAutosave();
            string error = WriteSave(Save(), path);
            if (error != null) { Debug.LogWarning("[CivSim viewer] can't save " + path + ": " + error); return false; }
            KeptIn(path);
            Debug.Log("[CivSim viewer] saved " + path + " (year " + World.Year + ", " + World.Player.Log.Count + " choices)");
            return true;
        }

        /// <summary>Write a save's file (on any thread: a SaveGame shares nothing the world changes). It is written beside
        /// the old one and then takes its place, so a crash half way leaves the old save whole. Returns what went wrong, or null.</summary>
        static string WriteSave(SaveGame g, string path) { return WriteWhole(g.Write(), path); }

        /// <summary>Write a text file whole or not at all, as WriteSave says.</summary>
        internal static string WriteWhole(string text, string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string part = path + "." + System.Diagnostics.Process.GetCurrentProcess().Id + ".part"; // two copies of the app may write the same game
                File.WriteAllText(part, text);
                if (File.Exists(path)) File.Replace(part, path, null); else File.Move(part, path);
                return null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return e.Message; }
        }

        /// <summary>Whether an id read from a save can name a file.</summary>
        static bool IsGameId(string id) { return id != null && id.Length <= 40 && id.All(c => c == '-' || (c >= '0' && c <= '9')); }

        /// <summary>Load a save's file (Load). The game it belongs to becomes the one played; if another was being played,
        /// that is autosaved first.</summary>
        public bool LoadFrom(string path, bool full = false)
        {
            FinishAutosave(); // it may be the file asked for
            if (Generating || Clock.Stepping || path == null) return false;
            KeepGameLeft(path);
            CancelBackfill(); // Read installs the save's pack
            var l = new Loading { Path = path, Full = full };
            Read(l);
            return Place(l);
        }

        /// <summary>
        /// Load a save: its latest snapshot at or before its season restored (M16), else a new world from its seed and
        /// parameters, then the rest of its log replayed (its history recorded on the way, so the charts fill from
        /// there); the state hash must match the save's, or nothing changes (false). Full: replay every season from
        /// the start instead, so the charts cover the whole history (as slow as running the years was).
        /// </summary>
        public bool Load(SaveGame g, bool full = false)
        {
            if (Generating || Clock.Stepping || g == null) return false;
            CancelBackfill(); // Read installs the save's pack
            var l = new Loading { G = g, Full = full };
            Read(l);
            return Place(l);
        }

        /// <summary>The game a save belongs to (a new id for one from before games had them), or null if it can't be read.</summary>
        static string GameOf(string path)
        {
            if (IsAutosave(path)) return Path.GetFileNameWithoutExtension(path).Substring(AutoPrefix.Length).TrimStart('-');
            try { using (var r = new StreamReader(path)) { var g = SaveGame.ReadHead(r); return IsGameId(g.Game) ? g.Game : Stamp(); } }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is FormatException || e is ArgumentException || e is InvalidOperationException) { return null; }
        }

        static volatile string wanted; // the file about to be loaded: the autosave of the game being left must not crowd it out

        /// <summary>The game being left for another's save keeps its last years; done first, while its own data pack is in force.</summary>
        void KeepGameLeft(string path) { wanted = path; if (InGame && path != null) { string game = GameOf(path); if (game != null && game != GameId) AutosaveSoon(); } }

        /// <summary>A load under way: Read fills it (on any thread), Place puts its world in place (on the main one).</summary>
        sealed class Loading
        {
            public Task Task; public Action<bool> Done;
            public string Path; public bool Newest, Full; public SaveGame G; public int CutAt = int.MinValue;
            public World W; public HistoryRecorder History; public SnapshotKeeper Keeper;
            public Snapshot Used; public string Refused, Error; public int Replayed; public double Ms;
            public volatile int Season; public volatile int Goal;
            public Backfill Before; public Task Writing;
            public string Progress { get { int s = Season, g = Goal; return g > s && s > 0 ? "year " + World.YearOf(s) + " of " + World.YearOf(g) : ""; } }
        }
        Loading opening;

        /// <summary>Load a save's file (null: the newest) as LoadFrom does, on a worker, the window alive meanwhile (Opening,
        /// UI.TickGenerating); play: as the game being played (LoadGame). Done hears whether it worked, on the main thread.
        /// False, and Done is not called, if a world is being built or loaded already.</summary>
        public bool OpenAsync(string path, bool full, bool play, Action<bool> done)
        {
            DropBackdrop();
            if (Generating || Clock.Stepping) return false;
            KeepGameLeft(path);
            return StartOpening(new Loading
            {
                Path = path, Newest = path == null, Full = full,
                Done = ok => { if (ok && play) { BeginPlaying(); if (UI != null) UI.OnGameLoaded(loadedPath); } if (done != null) done(ok); },
            });
        }

        /// <summary>RewindTo on a worker.</summary>
        public bool RewindAsync(int year, Action<bool> done)
        {
            if (World == null || Generating || Clock.Stepping || WorldBroken || 4 * year >= World.Season) return false;
            return StartOpening(new Loading { G = Save(), CutAt = 4 * year, Done = done });
        }

        string loadedPath;

        bool StartOpening(Loading l)
        {
            Clock.Playing = false;
            l.Before = backfill; if (backfill != null) backfill.Cancel = true; backfill = null; // it stops before the save's pack is installed
            l.Writing = autosaving; // it may be the file asked for
            opening = l;
            l.Task = Task.Run(() =>
            {
                try { if (l.Before != null) l.Before.Task.Wait(); } catch (AggregateException) { }
                try { if (l.Writing != null) l.Writing.Wait(); } catch (AggregateException) { }
                Read(l);
            });
            if (UI != null) UI.OnOpening();
            return true;
        }

        void FinishOpening()
        {
            var l = opening; opening = null;
            if (l.Task.IsFaulted) l.Error = l.Task.Exception.InnerException.Message; // Read reports what it expects itself
            bool ok = false;
            try { ok = Place(l); }
            finally
            {
                if (UI != null) UI.OnOpened();
                if (l.Done != null) l.Done(ok);
                if (World == null && !Generating) NewWorldAsync(ClockSeed(), true); // the start screen wants its backdrop
            }
        }

        /// <summary>Wait for a load under way and put it in place (the editor check; Frame does the same once it is done).</summary>
        public void WaitForOpening() { if (opening == null) return; try { opening.Task.Wait(); } catch (AggregateException) { } FinishOpening(); }

        /// <summary>Read and replay a save: everything of a load but showing it. Any thread; the world being shown is not touched.
        /// Its data pack is installed (Replay.Start), so nothing else may be running then.</summary>
        static void Read(Loading l)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                if (l.Newest) l.Path = FilesNewestFirst(SaveFolder, ManualPrefix).Concat(FilesNewestFirst(SaveFolder, AutoPrefix)).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
                if (l.G == null)
                {
                    if (l.Path == null || !File.Exists(l.Path)) { l.Error = "there is no such file"; return; }
                    l.G = SaveGame.Parse(File.ReadAllText(l.Path));
                }
                if (l.CutAt != int.MinValue) l.G = l.G.Cut(l.CutAt);
                var g = l.G;
                l.Goal = g.Season;
                var w = Replay.Start(g, g.Season, !l.Full, out l.Refused, out l.Used); // installs the save's pack (or resets to the built-ins)
                int from = w.Season;
                l.Keeper = new SnapshotKeeper(SnapshotYears);
                foreach (var s in g.Snapshots) if (s.Season <= w.Season) l.Keeper.Taken.Add(s); // kept for rewinding (oldest first)
                l.History = new HistoryRecorder();
                l.History.Reset(w);
                Replay.To(g, g.Season, w, x => { l.Keeper.Step(x); Simulator.Step(x); l.History.AfterStep(x); l.Season = x.Season; });
                l.Replayed = g.Season - from;
                if (g.Hash != 0 && w.StateHash() != g.Hash) { l.Error = "it does not replay to the same world"; return; }
                l.W = w;
            }
            // A save that is damaged, from another build, or whose choices no longer apply.
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is FormatException || e is ArgumentException || e is InvalidOperationException) { l.Error = e.Message; }
            finally { l.Ms = sw.Elapsed.TotalMilliseconds; }
        }

        /// <summary>Show a world Read has made, or, if it failed, keep the present one, with its data pack.</summary>
        bool Place(Loading l)
        {
            if (l.W == null)
            {
                Debug.LogWarning("[CivSim viewer] can't load " + (l.Path ?? "the save") + ": " + l.Error + "; kept the current world");
                if (!ReferenceEquals(DataPack.Current, Pack)) DataPack.Apply(Pack); // the kept world's pack again (null: the built-ins)
                return false;
            }
            var g = l.G;
            string game = l.Path == null ? GameId : GameOf(l.Path) ?? Stamp();
            Clock.Playing = false;
            Pack = g.Data; PackFile = "";
            Install(l.W, g.Seed, l.Ms, l.History, l.Keeper);
            LastLoad = (l.Used != null ? "snapshot at year " + World.YearOf(l.Used.Season) + ", then " : "") + "replayed " + l.Replayed + " seasons"
                + (l.Refused != null ? " (" + l.Refused + ")" : "") + " in " + l.Ms.ToString("F0") + " ms";
            Debug.Log("[CivSim viewer] loaded: " + LastLoad);
            LastAutosaveYear = World.Year;
            GameId = game;
            loadedPath = l.Path;
            if (l.Path != null) KeptIn(l.Path);
            if (l.Used != null && !l.Full) StartBackfill(g, l.Used.Season);
            if (UI != null) UI.RefreshAll();
            return true;
        }

        // ---------- the game loop (M19) ----------

        /// <summary>Years a new game's world runs before its scenario starts: the playtester's warm-up (civsim play
        /// --warmup, default 60), so the start-screen difficulty words (measured there) hold, and realms, faiths and
        /// houses exist to aim a scenario at.</summary>
        public const int WarmupYears = 60;
        /// <summary>Seeds a new game tries (the one asked for, then the next ones) before telling the player none has a
        /// place for the scenario (Scenarios.Available).</summary>
        public const int NewGameTries = 12;
        /// <summary>Years between autosaves while a game is played.</summary>
        public const int AutosaveYears = 25;
        /// <summary>How many years early or late an autosave may come to share a rewind snapshot (MaybeAutosave).</summary>
        public const int AutosaveSlack = 2;
        /// <summary>Seasons a second while playing (one year a second) and behind the start screen.</summary>
        public const int PlaySpeed = 4, BackdropSpeed = 2;

        /// <summary>True while a game is being played (started from the start screen, continued or loaded); false for the
        /// start screen's backdrop world. Only a game autosaves and shows the win/lose banner.</summary>
        public bool InGame { get; private set; }
        /// <summary>The year of the last autosave (or of the game's start or load).</summary>
        public int LastAutosaveYear { get; private set; }
        /// <summary>Seeds the last new game tried (1 if the first world fitted).</summary>
        public int LastGameTries { get; private set; }

        double buildMs; // the worker's own time, read once it has ended
        bool backdrop; // the world being built is only the start screen's backdrop: a game asked for meanwhile goes first
        void DropBackdrop() { if (backdrop && pending != null && !pendingGame) pending = null; backdrop = false; }

        volatile int buildTry, buildSeason;
        /// <summary>How far the world being built has come: "" while its prehistory runs, then its year, and which world it is
        /// when the first had no place for the goal.</summary>
        public string BuildProgress
        {
            get
            {
                int t = buildTry, s = buildSeason;
                return !pendingGame || t == 0 ? "" : (t > 1 ? "world " + t + " of at most " + NewGameTries + ", " : "") + (s > 0 ? "year " + World.YearOf(s) + " of " + WarmupYears : "its first people");
            }
        }

        bool pendingGame;
        string pendingScenario, pendingFail;

        /// <summary>A seed from the clock (the start screen's backdrop, a new game with no seed given).</summary>
        public static ulong ClockSeed() { return (ulong)(DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond % 1000000000L); }

        /// <summary>
        /// A new game (the start screen's cards): on a worker, build the world for `seed`, run it WarmupYears, and if the
        /// scenario has no place there (Scenarios.Available) try seed+1, seed+2... up to NewGameTries; then, back on the
        /// main thread (FinishGenerating), put it in place and start the scenario (StartGame). A null scenario is free
        /// play. The UI hears UI.OnGameStarted, or UI.OnGameFailed if no world fits. False if a world is being built.
        /// </summary>
        public bool NewGameAsync(string scenarioId, ulong seed)
        {
            DropBackdrop();
            if (Generating || Clock.Stepping) return false;
            if (scenarioId != null && Scenarios.Def(scenarioId) == null) return false;
            var defs = PackDefs(); var p = PackParams(); // read here, on the main thread, under the pack in force
            buildTry = 0; pendingGame = true; pendingScenario = scenarioId; pendingFail = null;
            Clock.Playing = false;
            pendingSeed = seed;
            pendingWatch = Stopwatch.StartNew();
            pending = Task.Run(() => BuildGame(defs, p, seed, scenarioId));
            if (UI != null) UI.OnGenerating(seed);
            return true;
        }

        World BuildGame(WorldDefs defs, SimParams p, ulong seed, string scenarioId)
        {
            var own = Stopwatch.StartNew();
            string why = null;
            for (int i = 0; i < NewGameTries; i++)
            {
                ulong s = seed + (ulong)i;
                buildSeason = 0; buildTry = i + 1;
                var w = World.Create(defs, p, s);
                while (w.Season < 4 * WarmupYears) { Simulator.Step(w); buildSeason = w.Season; }
                if (scenarioId == null || Scenarios.Available(w, scenarioId, out why))
                {
                    pendingSeed = s; LastGameTries = i + 1; // read on the main thread after the task ends
                    buildMs = own.Elapsed.TotalMilliseconds;
                    return w;
                }
            }
            LastGameTries = NewGameTries;
            pendingFail = "None of " + NewGameTries + " worlds (seeds " + seed + " to " + (seed + (ulong)NewGameTries - 1) + ") had a place for "
                + Scenarios.Def(scenarioId).Name + (why != null ? " (" + why + ")" : "") + ". Try another seed or another goal.";
            return null;
        }

        /// <summary>The world just put in place becomes a game: its warm-up years replayed on a worker for the history
        /// charts, the scenario started (none for free play), the clock running at PlaySpeed. Returns whether the
        /// scenario started (true for free play).</summary>
        public bool StartGame(string scenarioId)
        {
            if (World == null || Generating) return false;
            if (World.Season > 0) StartBackfill(SaveGame.Of(World, null, null, false), World.Season); // years 0 to the warm-up's end, for the charts
            GameId = Stamp();
            bool started = scenarioId == null || StartScenario(scenarioId);
            BeginPlaying();
            // The outcome check starts from the scenario as it begins, before any season runs, so one lost at once shows its banner.
            if (UI != null) { UI.OnGameStarted(scenarioId, started); UI.CheckOutcome(); }
            return started;
        }

        void BeginPlaying()
        {
            InGame = true;
            LastAutosaveYear = World.Year;
            Clock.FastForward = false;
            Clock.SeasonsPerSecond = PlaySpeed;
            Clock.Playing = true;
        }

        /// <summary>Load a save as the game being played (Continue, Load): the clock runs at PlaySpeed afterwards. False if
        /// there is no such save or it does not load (nothing changes then).</summary>
        public bool LoadGame(string path)
        {
            if (!LoadFrom(path)) return false;
            BeginPlaying();
            if (UI != null) UI.OnGameLoaded(path);
            return true;
        }

        /// <summary>The save written last, manual or automatic, or null if there is none.</summary>
        public static string NewestSave() { return SaveFiles().FirstOrDefault(); }

        /// <summary>Continue: load the newest save (NewestSave). False if there is none or it does not load.</summary>
        public bool Continue() { string p = NewestSave(); return p != null && LoadGame(p); }

        /// <summary>Write the autosave now and wait for it (a game only): on leaving and quitting.</summary>
        public bool Autosave()
        {
            if (!InGame || World == null) return false;
            if (World == keptWorld && World.Season == keptSeason && World.Player.Log.Count == keptChoices) return true; // a manual save has it all
            bool ok = SaveTo(AutosavePath);
            if (ok) { LastAutosaveYear = World.Year; PruneAutosaves(AutosavePath); }
            return ok;
        }

        /// <summary>Delete the autosaves past the AutosavesKept newest, never `written` (any thread).</summary>
        static void PruneAutosaves(string written)
        {
            try
            {
                foreach (var f in FilesNewestFirst(Path.GetDirectoryName(written), AutoPrefix).Where(f => Path.GetFileName(f) != Path.GetFileName(written)).Skip(AutosavesKept - 1)) if (f != wanted) File.Delete(f);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // tried again after the next autosave
        }

        // The autosave being written on a worker while the game runs on (one at a time). Static, as the save files are:
        // NewestSave and the load lists wait for it, so none sees the save before.
        static Task<string> autosaving;
        int autosavingYear, autosavingSeason, autosavingChoices;
        string autosavingPath;
        World autosavingFor;
        Action<bool> autosavingDone; // a manual save's: who asked for it hears how it went

        /// <summary>True while an autosave is being written on a worker.</summary>
        public bool Autosaving { get { return autosaving != null; } }

        /// <summary>Wait for an autosave being written, if any (it takes a fraction of a second).</summary>
        public static void WaitForAutosave() { if (autosaving != null) try { autosaving.Wait(); } catch (AggregateException) { } }

        /// <summary>Wait for the autosave being written, if any, and report it (Update calls this once it is done). One that
        /// failed is tried again after a year. False if there was none or it failed.</summary>
        public bool FinishAutosave()
        {
            if (autosaving == null) return false;
            WaitForAutosave();
            var task = autosaving; autosaving = null;
            var of = autosavingFor; autosavingFor = null;
            var done = autosavingDone; autosavingDone = null;
            string error = task.IsFaulted ? task.Exception.InnerException.Message : task.Result, kind = done != null ? "save" : "autosave";
            if (error == null) Debug.Log("[CivSim viewer] " + kind + "d " + autosavingPath + " (year " + autosavingYear + ", " + autosavingChoices + " choices)");
            else Debug.LogWarning("[CivSim viewer] can't " + kind + " " + autosavingPath + ": " + error);
            if (done != null)
            {
                if (error == null) { keptWorld = of; keptSeason = autosavingSeason; keptChoices = autosavingChoices; }
                done(error == null);
            }
            else if (error != null && of == World) LastAutosaveYear = World.Year - AutosaveYears + 1;
            if (UI != null) UI.OnAutosaved();
            return error == null;
        }

        /// <summary>Copy the world now and write it to a file on a worker (FinishAutosave reports it). Done: a manual save's asker.</summary>
        void WriteSoon(string path, Action<bool> done)
        {
            FinishAutosave(); // one at a time
            var g = Save();
            autosavingPath = path; autosavingYear = World.Year; autosavingSeason = World.Season; autosavingChoices = World.Player.Log.Count; autosavingFor = World; autosavingDone = done;
            autosaving = Task.Run(() => { string error = WriteSave(g, path); if (error == null && done == null) PruneAutosaves(path); return error; });
        }

        /// <summary>SaveTo on a worker: the window stays alive while the file is packed and written. Done hears how it went. False
        /// (and Done is not called) when the world can't be saved now.</summary>
        public bool SaveAsync(string path, Action<bool> done)
        {
            if (World == null || Generating || Clock.Stepping || WorldBroken) return false;
            WriteSoon(path, done);
            return true;
        }

        /// <summary>Autosave without waiting for the file: on leaving a game.</summary>
        void AutosaveSoon()
        {
            if (!InGame || World == null || Generating || Clock.Stepping || WorldBroken) return;
            if (World == keptWorld && World.Season == keptSeason && World.Player.Log.Count == keptChoices) return; // a manual save has it all
            LastAutosaveYear = World.Year;
            WriteSoon(AutosavePath, null);
        }

        /// <summary>Autosave if AutosaveYears have passed since the last one (Update calls it after the clock steps). Only
        /// the copy of the world is made in this frame; packing and writing it are a worker's. When a snapshot for rewinding falls
        /// due around then, the autosave comes with it (up to AutosaveSlack years early or late) and the two share one copy.</summary>
        public bool MaybeAutosave()
        {
            if (!InGame || World == null || Generating || Clock.Stepping || autosaving != null || WorldBroken) return false;
            int since = World.Year - LastAutosaveYear;
            bool snapshotNow = Keeper.Due(World);
            if (since < AutosaveYears - AutosaveSlack || (since < AutosaveYears && !snapshotNow)) return false;
            int next = SnapshotYears - World.Year % SnapshotYears; // years to the next snapshot
            if (!snapshotNow && Keeper.EveryYears > 0 && World.Year >= 0 && since + next <= AutosaveYears + AutosaveSlack) return false;
            Keeper.Step(World); // taken now if due; Save finds it among the keeper's
            LastAutosaveYear = World.Year;
            WriteSoon(AutosavePath, null);
            return true;
        }

        /// <summary>Back to the start screen: the game is autosaved and its world runs on as the backdrop.</summary>
        public void LeaveGame()
        {
            if (InGame) AutosaveSoon();
            InGame = false;
        }

        /// <summary>Quit the app, autosaving the game first.</summary>
        public void QuitGame()
        {
            LeaveGame();
            Application.Quit();
        }

        /// <summary>The settlement to select for a scenario: its town, its region's centre, a realm's capital, a town where
        /// the faith is held by most, a capital of the house's realm; 0 when there is none (a dynasty waiting).</summary>
        public static int ScenarioFocus(World w, ScenarioState st)
        {
            if (w == null || st == null) return 0;
            var d = Scenarios.Def(st.Id);
            if (d == null) return 0;
            bool Live(int id) { return id > 0 && id <= w.Settlements.Count && w.Settlements[id - 1].Alive; }
            switch (d.Target)
            {
                case ScenarioTarget.Settlement:
                case ScenarioTarget.Region:
                    return Live(st.Target) ? st.Target : st.Region.Count > 0 && Live(st.Region[0]) ? st.Region[0] : 0;
                case ScenarioTarget.Polity:
                    return st.Target > 0 && st.Target <= w.Polities.Count && Live(w.Polities[st.Target - 1].Capital) ? w.Polities[st.Target - 1].Capital : 0;
                case ScenarioTarget.Faith:
                {
                    Settlement best = null;
                    foreach (var s in w.Settlements)
                        if (s.Alive && s.MajorityBelief == st.Target && (best == null || s.Population > best.Population)) best = s;
                    if (best == null) // it leads no town yet: where it is strongest
                        foreach (var s in w.Settlements)
                            if (s.Alive && IdeaSystem.Share(s, st.Target) > (best == null ? 0 : IdeaSystem.Share(best, st.Target))) best = s;
                    return best != null ? best.Id : 0;
                }
                case ScenarioTarget.House:
                    if (st.Target <= 0) return 0;
                    foreach (var pol in w.Polities)
                        if (!pol.Ended && pol.Dynasty == st.Target && Live(pol.Capital)) return pol.Capital;
                    return 0;
            }
            return 0;
        }

        // ---------- the history before a snapshot (M18) ----------

        /// <summary>True while the years before a fast load's snapshot are being replayed for the history charts.</summary>
        public bool Backfilling { get { return backfill != null; } }
        /// <summary>The history's first year after the last backfill joined (or failed to), and how long it took.</summary>
        public string LastBackfill { get; private set; }

        /// <summary>Replay the save from its start to `season` on a worker, recording a history of its own, and join it in
        /// front of the History when done (FinishBackfill, from Update). The worker builds its world from the defs in
        /// force without installing a pack (DataPack is process-wide), and never touches the played world; any change
        /// of world or pack cancels it first (CancelBackfill).</summary>
        void StartBackfill(SaveGame g, int season)
        {
            DropBackfill();
            var defs = PackDefs();
            var p = Replay.Params(g);
            var b = new Backfill { For = World };
            var sw = Stopwatch.StartNew();
            b.Task = Task.Run(() =>
            {
                var rec = new HistoryRecorder();
                var w = World.Create(defs, p, g.Seed);
                if (b.Cancel) throw new OperationCanceledException();
                try { Snapshot.Take(w); } catch (SnapshotException) { } // compiles the snapshot writers here, not in the game's first snapshot
                rec.Reset(w);
                Replay.To(g, season, w, s =>
                {
                    if (b.Cancel) throw new OperationCanceledException();
                    Simulator.Step(s);
                    rec.AfterStep(s);
                });
                b.Took = "replayed to year " + World.YearOf(season) + " in " + sw.Elapsed.TotalMilliseconds.ToString("F0") + " ms";
                return rec;
            });
            backfill = b;
        }

        /// <summary>Join a finished backfill to the History (on the main thread), if it is still for this world.</summary>
        public bool FinishBackfill()
        {
            if (backfill == null) return false;
            var b = backfill; backfill = null;
            var task = b.Task;
            try { task.Wait(); } catch (AggregateException) { }
            LastBackfill = b.Took ?? LastBackfill;
            bool ok = !task.IsFaulted && !task.IsCanceled && b.For == World && History.Prepend(task.Result);
            if (task.IsFaulted && !(task.Exception.InnerException is OperationCanceledException)) Debug.LogException(task.Exception);
            if (ok) { Debug.Log("[CivSim viewer] history before the snapshot " + LastBackfill + "; charts from year " + History.StartYear); if (UI != null) UI.RefreshAll(); }
            return ok;
        }

        /// <summary>Stop a backfill and wait for its worker, which reads the data pack (before a pack changes).</summary>
        void CancelBackfill()
        {
            var b = backfill;
            DropBackfill();
            if (b != null) try { b.Task.Wait(); } catch (AggregateException) { }
        }

        /// <summary>Stop a backfill without waiting (it shares nothing with any other world; only a change of pack must wait).</summary>
        void DropBackfill() { if (backfill != null) backfill.Cancel = true; backfill = null; }

        /// <summary>Go back to the start of `year` (from the nearest snapshot kept before it, replaying this world's own log
        /// from there); the choices made after it are dropped, so playing on is a branch. Returns false if there is nothing
        /// to go back to.</summary>
        public bool RewindTo(int year)
        {
            if (World == null || Generating || Clock.Stepping) return false;
            int season = 4 * year;
            if (season >= World.Season || WorldBroken) return false;
            return Load(Save().Cut(Math.Max(season, int.MinValue / 2)));
        }

        /// <summary>Step a number of seasons now (the Step button, the editor check), then redraw.</summary>
        public void StepSeasons(int seasons)
        {
            if (World == null || Generating) return;
            for (int i = 0; i < seasons; i++) Clock.Step(World);
            Map.Refresh(World, SelectedSettlement);
            if (UI != null) UI.RefreshAll();
        }

        // ---------- the player (M13) ----------

        /// <summary>
        /// Carry out an intervention through PlayerSystem.Apply, between seasons: the viewer steps on the main thread, so
        /// a click is always at a step boundary; should one arrive while a season is being stepped it waits for the step
        /// to end (SimClock.Defer) and null is returned. Returns the intervention, or null if Core refused it.
        /// </summary>
        public Intervention Act(InterventionPlan plan)
        {
            if (World == null || Generating || plan == null) return null;
            if (Clock.Stepping) { var copy = plan.Clone(); Clock.Defer(() => Act(copy)); return null; }
            var iv = PlayerSystem.Apply(World, plan);
            Map.Refresh(World, SelectedSettlement);
            if (iv != null && Application.isPlaying) CueHand(plan);
            return iv;
        }

        /// <summary>The storyteller's mode (PlayerState.Storyteller), set between seasons.</summary>
        public void SetStoryteller(StorytellerMode mode)
        {
            if (World == null || Generating) return;
            var w = World;
            Clock.Defer(() => CivSim.Core.Player.PlayerSystem.SetStoryteller(w, mode)); // M14: recorded in the player log (saves)
        }

        /// <summary>Start a scenario from Core's catalogue (Scenarios.Start, the scenario choosing its target), between seasons.</summary>
        public bool StartScenario(string id)
        {
            if (World == null || Generating || id == null || Clock.Stepping) return false;
            bool started = Scenarios.Start(World, id) != null;
            Map.Refresh(World, SelectedSettlement);
            return started;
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
            Map.MapCamera.rect = new Rect(0, 0, 1, 1); // the scenery fills the window; the map fits the space between the cards
            Map.FitCamera(UI != null ? UI.MapViewport() : new Rect(0, 0, 1, 1));
        }

        // ---------- verification hook ----------

        IEnumerator CaptureAndQuit(string path, int seasons)
        {
            while (World == null || Generating) yield return null;
            StepSeasons(seasons);
            // A settlement with a temple (a holy site first, then most rivals, most notables, most people), so the
            // temple panel has something to show; otherwise the one with the most notables.
            Settlement best = null;
            var holy = MapView.HolySites(World);
            Func<Settlement, long> score = s => (MapView.StandingTemple(World, s) != null ? 1L << 50 : 0) + (holy.Contains(s.Id) ? 1L << 45 : 0)
                + ((long)ViewerUI.Rivals(World, s).Count << 40) + ((long)s.Notables.Count << 30) + s.Population;
            foreach (var s in World.Settlements)
                if (s.Alive && (best == null || score(s) > score(best))) best = s;
            Select(best != null ? best.Id : 0);
            var sel = SelectedSettlementObject;
            if (UI != null && sel != null)
            {
                var t = MapView.StandingTemple(World, sel);
                if (t != null && t.HighPriest > 0) UI.ClickHighPriest();
                else if (sel.Notables.Count > 0) UI.ShowCharacter(sel.Notables[0].Id);
            }
            if (UI != null)
            {
                UI.SetMapMode(MapView.MapMode.Faith);
                UI.SelectTab(ViewerUI.Tab.Faiths);
                UI.RefreshAll();
            }
            for (int i = 0; i < 20; i++) yield return null;
            if (UI != null) UI.ScrollToTemple();
            for (int i = 0; i < 20; i++) yield return null;
            ScreenCapture.CaptureScreenshot(path);
            int ideas = 0, majorities = 0, religions = 0, temples = HistoryRecorder.StandingTemples(World), rivalries = 0;
            foreach (var idea in World.Ideas) { if (!idea.Extinct) ideas++; if (ViewerUI.IsReligion(idea)) religions++; }
            foreach (var s in World.Settlements) if (s.Alive && s.MajorityBelief > 0) majorities++;
            foreach (var e in World.Edges) if (MapView.RivalryStrength(World, e) >= 0) rivalries++;
            Debug.Log("[CivSim viewer] capture: year " + World.Year + ", selected settlement " + SelectedSettlement + ", map " + Map.SiteObjectCount
                + " site objects / " + Map.EdgeObjectCount + " edge objects, mode " + Map.Mode + ", " + ideas + " ideas, " + religions + " religions, "
                + temples + " temples, " + holy.Count + " holy sites, " + rivalries + " rivalry lines, " + majorities
                + " settlements with a majority belief, screenshot " + path);
            if (UI != null) Debug.Log("[CivSim viewer] capture: temple panel: " + UI.TempleText.Replace("\n", " | ") + " | " + UI.HighPriestText + " | " + UI.RivalsText.Replace("\n", " | "));
            for (int i = 0; i < 10; i++) yield return null;
            if (UI != null)
            {
                UI.SelectTab(ViewerUI.Tab.Timeline);
                for (int i = 0; i < 30; i++) yield return null;
                string second = System.IO.Path.ChangeExtension(path, null) + "-timeline.png";
                ScreenCapture.CaptureScreenshot(second);
                Debug.Log("[CivSim viewer] capture: timeline tab with " + UI.TimelineRowCount + " entries, screenshot " + second);
                for (int i = 0; i < 10; i++) yield return null;

                UI.CloseWhy();
                UI.ShowCharacter(-1);
                UI.SelectTab(ViewerUI.Tab.History);
                for (int i = 0; i < 20; i++) yield return null;
                // A hover readout on the ideas chart, two thirds of the way along.
                var chart = UI.IdeasChart;
                chart.SetHover(chart.SampleCount * 2 / 3);
                for (int i = 0; i < 20; i++) yield return null;
                string third = System.IO.Path.ChangeExtension(path, null) + "-history.png";
                ScreenCapture.CaptureScreenshot(third);
                Debug.Log("[CivSim viewer] capture: history tab, " + History.Count + " samples, ideas readout '" + chart.ReadoutText + "', screenshot " + third);
                for (int i = 0; i < 10; i++) yield return null;

                UI.ScrollHistoryToSettlement();
                UI.SettlementPopulationChart.SetHover(UI.SettlementPopulationChart.SampleCount / 2);
                for (int i = 0; i < 20; i++) yield return null;
                string fourth = System.IO.Path.ChangeExtension(path, null) + "-history-settlement.png";
                ScreenCapture.CaptureScreenshot(fourth);
                Debug.Log("[CivSim viewer] capture: settlement history, population readout '" + UI.SettlementPopulationChart.ReadoutText + "', faith now '"
                    + UI.SettlementFaithChart.ReadoutText + "', screenshot " + fourth);
                for (int i = 0; i < 10; i++) yield return null;

                // Technology: the settlement knowing most techniques, the Technology map and tab, the most widely known
                // invented technique of the highest tier ringed on the map.
                Settlement tech = null;
                foreach (var s in World.Settlements)
                    if (s.Alive && (tech == null || TechSystem.KnownCount(s) > TechSystem.KnownCount(tech)
                        || (TechSystem.KnownCount(s) == TechSystem.KnownCount(tech) && s.Population > tech.Population))) tech = s;
                Select(tech != null ? tech.Id : 0);
                int ring = -1, ringKnowers = -1;
                for (int t = 0; t < Techs.Count; t++)
                {
                    if (World.TechFirst[t] == 0) continue;
                    int k = 0;
                    foreach (var s in World.Settlements) if (s.Alive && TechSystem.Knows(s, t)) k++;
                    if (ring < 0 || Techs.All[t].Tier > Techs.All[ring].Tier || (Techs.All[t].Tier == Techs.All[ring].Tier && k > ringKnowers)) { ring = t; ringKnowers = k; }
                }
                UI.SetMapMode(MapView.MapMode.Technology);
                UI.SelectTab(ViewerUI.Tab.Technology);
                UI.HighlightTech(ring);
                UI.RefreshAll();
                for (int i = 0; i < 20; i++) yield return null;
                UI.ScrollToTechnology();
                for (int i = 0; i < 20; i++) yield return null;
                string fifth = System.IO.Path.ChangeExtension(path, null) + "-tech.png";
                ScreenCapture.CaptureScreenshot(fifth);
                Debug.Log("[CivSim viewer] capture: technology, selected " + SelectedSettlement + " knowing " + (tech != null ? TechSystem.KnownCount(tech) : 0) + " techniques, ringed '"
                    + (ring >= 0 ? Techs.All[ring].Name : "-") + "' (" + ringKnowers + " knowers), legend '" + UI.LegendText + "', panel: " + UI.SettlementTechText.Replace("\n", " | ")
                    + " | " + UI.SettlementSoilText.Replace("\n", " | ") + ", screenshot " + fifth);
                for (int i = 0; i < 10; i++) yield return null;

                UI.HighlightTech(-1);
                UI.SetMapMode(MapView.MapMode.Soil);
                UI.SelectTab(ViewerUI.Tab.History);
                for (int i = 0; i < 20; i++) yield return null;
                UI.ScrollHistoryToTechnology();
                UI.TechEventsChart.SetHover(UI.TechEventsChart.SampleCount / 2);
                for (int i = 0; i < 20; i++) yield return null;
                string sixth = System.IO.Path.ChangeExtension(path, null) + "-soil.png";
                ScreenCapture.CaptureScreenshot(sixth);
                Debug.Log("[CivSim viewer] capture: soil map and technology history, '" + UI.TechsChart.ReadoutText + "', '" + UI.SoilChart.ReadoutText + "', '"
                    + UI.TechEventsChart.ReadoutText + "', screenshot " + sixth);
                for (int i = 0; i < 10; i++) yield return null;

                // Polities: the largest standing polity, its capital selected and its ruler's biography open.
                var standing = ViewerUI.StandingPolities(World);
                var big = standing.Count > 0 ? standing[0] : null;
                Select(big != null ? big.Capital : 0);
                UI.SetMapMode(MapView.MapMode.Polity);
                UI.SelectTab(ViewerUI.Tab.Polities);
                if (big != null) UI.SelectPolity(big.Id);
                UI.ShowCharacter(big != null && big.Ruler > 0 ? big.Ruler : -1);
                UI.RefreshAll();
                for (int i = 0; i < 20; i++) yield return null;
                UI.ScrollToPolity();
                for (int i = 0; i < 20; i++) yield return null;
                string seventh = System.IO.Path.ChangeExtension(path, null) + "-polities.png";
                ScreenCapture.CaptureScreenshot(seventh);
                Debug.Log("[CivSim viewer] capture: polities, " + standing.Count + " standing, selected " + UI.PolityDetailTitle + " (" + UI.PolityMemberIds.Count + " members, "
                    + UI.PolityEventIds.Count + " events shown), legend '" + string.Join(", ", UI.LegendItemTexts) + "', panel: " + UI.PolityButtonText + " | "
                    + UI.SettlementPolityText.Replace("\n", " | ") + " | " + UI.RulerText + ", screenshot " + seventh);
                for (int i = 0; i < 10; i++) yield return null;

                UI.ShowCharacter(-1);
                UI.SelectTab(ViewerUI.Tab.History);
                for (int i = 0; i < 20; i++) yield return null;
                UI.ScrollHistoryToPolities();
                UI.PolityShareChart.SetHover(UI.PolityShareChart.SampleCount * 2 / 3);
                for (int i = 0; i < 20; i++) yield return null;
                string eighth = System.IO.Path.ChangeExtension(path, null) + "-polities-history.png";
                ScreenCapture.CaptureScreenshot(eighth);
                Debug.Log("[CivSim viewer] capture: polity history, '" + UI.PolitiesChart.ReadoutText + "', '" + UI.PolityShareChart.ReadoutText + "', screenshot " + eighth);
                for (int i = 0; i < 10; i++) yield return null;

                // Wars: the newest war going on (else the latest), its front (else the attacker's capital) selected.
                UI.SelectPolity(0);
                var active = ViewerUI.ActiveWars(World);
                var war = active.Count > 0 ? active[0] : World.Wars.Count > 0 ? World.Wars[World.Wars.Count - 1] : null;
                int at = war == null ? 0 : !war.Ended && war.Front > 0 ? war.Front : World.Polities[war.Attacker - 1].Capital;
                Select(at);
                UI.SetMapMode(MapView.MapMode.Wars);
                if (war != null) UI.OpenWar(war.Id); else UI.SelectTab(ViewerUI.Tab.Wars);
                int general = war == null ? -1 : war.AttackerGeneral > 0 ? war.AttackerGeneral : war.DefenderGeneral;
                UI.ShowCharacter(general);
                UI.RefreshAll();
                for (int i = 0; i < 20; i++) yield return null;
                UI.ScrollToWar();
                for (int i = 0; i < 20; i++) yield return null;
                string ninth = System.IO.Path.ChangeExtension(path, null) + "-wars.png";
                ScreenCapture.CaptureScreenshot(ninth);
                Debug.Log("[CivSim viewer] capture: wars, " + active.Count + " going on of " + World.Wars.Count + ", selected " + UI.WarDetailTitle + " (" + UI.WarEventIds.Count
                    + " events shown), legend '" + string.Join(", ", UI.LegendItemTexts) + "', panel: " + UI.WarButtonText + " | " + UI.SettlementWarText.Replace("\n", " | ")
                    + " | " + string.Join(" | ", UI.SettlementBattleTexts) + ", screenshot " + ninth);
                for (int i = 0; i < 10; i++) yield return null;

                UI.ShowCharacter(-1);
                UI.SelectTab(ViewerUI.Tab.History);
                for (int i = 0; i < 20; i++) yield return null;
                UI.ScrollHistoryToWars();
                UI.BattlesChart.SetHover(UI.BattlesChart.SampleCount * 2 / 3);
                for (int i = 0; i < 20; i++) yield return null;
                string tenth = System.IO.Path.ChangeExtension(path, null) + "-wars-history.png";
                ScreenCapture.CaptureScreenshot(tenth);
                Debug.Log("[CivSim viewer] capture: war history, '" + UI.WarsChart.ReadoutText + "', '" + UI.BattleDeathsChart.ReadoutText + "', '" + UI.BattlesChart.ReadoutText
                    + "', strip '" + UI.SettlementWarChart.ReadoutText + "', screenshot " + tenth);
                for (int i = 0; i < 10; i++) yield return null;

                // Trade: the top market selected, the Trade map and tab, its Trade section in view.
                UI.SelectWar(0);
                var markets = ViewerUI.TopMarkets(World, 1);
                Select(markets.Count > 0 ? markets[0].Id : 0);
                UI.SetMapMode(MapView.MapMode.Trade);
                UI.SelectTab(ViewerUI.Tab.Trade);
                UI.RefreshAll();
                for (int i = 0; i < 20; i++) yield return null;
                UI.ScrollToTrade();
                for (int i = 0; i < 20; i++) yield return null;
                string eleventh = System.IO.Path.ChangeExtension(path, null) + "-trade.png";
                ScreenCapture.CaptureScreenshot(eleventh);
                Debug.Log("[CivSim viewer] capture: trade, selected " + SelectedSettlement + ", legend '" + string.Join(", ", UI.LegendItemTexts) + "', header '" + UI.TradeHeaderText
                    + "', panel: " + UI.SettlementTradeText.Replace("\n", " | ") + " | " + string.Join(" | ", UI.SettlementCommodityTexts) + ", screenshot " + eleventh);
                for (int i = 0; i < 10; i++) yield return null;

                UI.SetMapMode(MapView.MapMode.Resources);
                UI.SelectTab(ViewerUI.Tab.History);
                for (int i = 0; i < 20; i++) yield return null;
                UI.ScrollHistoryToTrade();
                UI.SupplyChart.SetHover(UI.SupplyChart.SampleCount * 2 / 3);
                for (int i = 0; i < 20; i++) yield return null;
                string twelfth = System.IO.Path.ChangeExtension(path, null) + "-resources.png";
                ScreenCapture.CaptureScreenshot(twelfth);
                Debug.Log("[CivSim viewer] capture: resources map and trade history, '" + UI.TradeValueChart.ReadoutText + "', '" + UI.RoadsMarketsChart.ReadoutText + "', '"
                    + UI.SupplyChart.ReadoutText + "', '" + UI.BanditryChart.ReadoutText + "', legend '" + string.Join(", ", UI.LegendItemTexts) + "', screenshot " + twelfth);
                for (int i = 0; i < 10; i++) yield return null;

                // People: the living notable with the most ties (else the most standing), the People map and tab, their Mind.
                Character who = null;
                foreach (var c in World.Characters)
                    if (c.Alive && (who == null || MapView.TieCandidates(c).Count > MapView.TieCandidates(who).Count
                        || (MapView.TieCandidates(c).Count == MapView.TieCandidates(who).Count && c.Standing > who.Standing))) who = c;
                Select(who != null ? who.Settlement : 0);
                UI.SetMapMode(MapView.MapMode.People);
                UI.SelectTab(ViewerUI.Tab.People);
                UI.RefreshAll();
                if (who != null) UI.ShowCharacter(who.Id);
                for (int i = 0; i < 30; i++) yield return null;
                string thirteenth = System.IO.Path.ChangeExtension(path, null) + "-people.png";
                ScreenCapture.CaptureScreenshot(thirteenth);
                Debug.Log("[CivSim viewer] capture: people, character " + (who != null ? CivSim.Core.Story.Names.Character(World, who.Id) : "none") + ", mind '" + UI.CharacterMindText.Replace("\n", " | ")
                    + "', " + UI.CharacterTieIds.Count + " ties, " + Map.TiesShown.Count + " drawn, legend '" + string.Join(", ", UI.LegendItemTexts) + "', header '" + UI.PeopleHeaderText
                    + "', screenshot " + thirteenth);
                for (int i = 0; i < 10; i++) yield return null;

                // The same tab filtered to the town they live in.
                UI.PeopleTownFilter = who != null ? who.Settlement : ViewerUI.SelectedTown;
                for (int i = 0; i < 10; i++) yield return null;
                ScreenCapture.CaptureScreenshot(System.IO.Path.ChangeExtension(path, null) + "-people-town.png");
                Debug.Log("[CivSim viewer] capture: people filtered, '" + UI.PeopleGroupText + "'");
                for (int i = 0; i < 10; i++) yield return null;
                UI.ClickClearPeopleFilters();

                UI.ShowCharacter(-1);
                UI.SelectTab(ViewerUI.Tab.History);
                for (int i = 0; i < 20; i++) yield return null;
                UI.ScrollHistoryToMinds();
                UI.DecisionsChart.SetHover(UI.DecisionsChart.SampleCount * 2 / 3);
                for (int i = 0; i < 20; i++) yield return null;
                string fourteenth = System.IO.Path.ChangeExtension(path, null) + "-people-history.png";
                ScreenCapture.CaptureScreenshot(fourteenth);
                Debug.Log("[CivSim viewer] capture: people map (strongest ties) and character history, '" + UI.DecisionsChart.ReadoutText + "', '" + UI.MoodChart.ReadoutText + "', '"
                    + UI.MindEventsChart.ReadoutText + "', " + Map.TiesShown.Count + " ties drawn, screenshot " + fourteenth);
                for (int i = 0; i < 10; i++) yield return null;

                // Player: the storyteller on Drama, a drought, a plague and a vision aimed through the plan editor
                // (where Core allows them), two years on, then the Player tab with the newest report open and the hand shown.
                UI.SetStoryteller(StorytellerMode.Drama);
                Settlement target = null;
                foreach (var s in World.Settlements) if (s.Alive && (target == null || s.Population > target.Population)) target = s;
                Select(target != null ? target.Id : 0);
                UI.SelectTab(ViewerUI.Tab.Player);
                var acts = new List<string>();
                foreach (var k in new[] { LeverKind.Drought, LeverKind.Plague, LeverKind.Vision })
                {
                    UI.SelectLever(k);
                    if (PlayerSystem.Def(k).Target == LeverTarget.Character && target != null && target.Notables.Count > 0) UI.ShowCharacter(target.Notables[0].Id);
                    else if (target != null) UI.SetPlanSettlement(target.Id);
                    UI.SetPlanStrength(0.6);
                    UI.Act();
                    acts.Add(k + ": " + UI.ActText);
                }
                StepSeasons(8);
                UI.ShowCharacter(-1);
                UI.SelectLever(LeverKind.Drought);
                if (target != null) UI.SetPlanSettlement(target.Id);
                UI.SetPlanRadius(1);
                UI.PlayerView = true;
                if (UI.InterventionIds.Count > 0 && UI.ExpandedIntervention != UI.InterventionIds[0]) UI.ClickIntervention(UI.InterventionIds[0]);
                UI.CloseWhy();
                UI.RefreshAll();
                for (int i = 0; i < 30; i++) yield return null;
                string fifteenth = System.IO.Path.ChangeExtension(path, null) + "-player.png";
                ScreenCapture.CaptureScreenshot(fifteenth);
                Debug.Log("[CivSim viewer] capture: player, '" + UI.InfluenceText + "', '" + UI.StorytellerText + "', plan '" + UI.PlanTitleText + "' " + UI.TargetText + ", '" + UI.CostText
                    + "', '" + UI.CheckText + "', '" + UI.ForecastShownText.Replace("\n", " | ") + "', reach " + UI.PlanReach.Count + ", acts [" + string.Join("; ", acts) + "], "
                    + UI.InterventionIds.Count + " interventions listed, screenshot " + fifteenth);
                for (int i = 0; i < 10; i++) yield return null;

                UI.ScrollToInterventions();
                for (int i = 0; i < 20; i++) yield return null;
                string sixteenth = System.IO.Path.ChangeExtension(path, null) + "-player-interventions.png";
                ScreenCapture.CaptureScreenshot(sixteenth);
                Debug.Log("[CivSim viewer] capture: interventions, rows [" + string.Join(" | ", UI.InterventionRowTexts) + "], reports [" + string.Join(" | ", UI.ReportTexts).Replace("\n", " / ")
                    + "], screenshot " + sixteenth);
                for (int i = 0; i < 10; i++) yield return null;

                UI.SelectTab(ViewerUI.Tab.History);
                for (int i = 0; i < 20; i++) yield return null;
                UI.ScrollHistoryToPlayer();
                UI.InfluenceChart.SetHover(UI.InfluenceChart.SampleCount - 1);
                for (int i = 0; i < 20; i++) yield return null;
                string seventeenth = System.IO.Path.ChangeExtension(path, null) + "-player-history.png";
                ScreenCapture.CaptureScreenshot(seventeenth);
                Debug.Log("[CivSim viewer] capture: player history, '" + UI.InfluenceChart.ReadoutText + "', '" + UI.InterventionsChart.ReadoutText + "', '" + UI.HandDeathsChart.ReadoutText
                    + "', '" + UI.ScenarioChart.ReadoutText + "', screenshot " + seventeenth);
                for (int i = 0; i < 10; i++) yield return null;
            }
            Application.Quit();
        }

        /// <summary>
        /// M19 verification hook: -kleioMenuCapture &lt;file.png&gt; [-civsimSeed N] shows the start screen over its backdrop
        /// world and saves &lt;file&gt;-start.png, the new-game cards (The great city picked) as &lt;file&gt;-cards.png, starts
        /// that game (seed N, default 7), opens the pause menu as &lt;file&gt;-pause.png, then forces the scenario won and
        /// saves the banner as &lt;file&gt;-banner.png, and quits. Saves go to a folder beside the file, never the player's.
        /// </summary>
        IEnumerator MenuCaptureAndQuit(string path)
        {
            string stem = Path.ChangeExtension(path, null);
            SaveFolderOverride = stem + "-saves";
            if (UI == null) { Application.Quit(); yield break; }
            UI.ShowMenu();
            while (World == null || Generating) yield return null;
            UI.ShowMenu(); // the backdrop's clock, now there is a world
            for (int i = 0; i < 120; i++) yield return null; // the backdrop runs
            ScreenCapture.CaptureScreenshot(stem + "-start.png");
            Debug.Log("[CivSim viewer] menu capture: start screen, menu shown " + UI.MenuShown + ", backdrop year " + World.Year + ", clock playing " + Clock.Playing);
            for (int i = 0; i < 10; i++) yield return null;

            UI.ClickMenuButton("menuCardsButton");
            for (int i = 0; i < 30; i++) yield return null;
            for (int i = 0; i < UI.CardsShown.Count; i++) UI.CardsShown[i].Point(new Vector2(0.15f + 0.3f * i, 0.2f));
            for (int i = 0; i < 90; i++) yield return null;
            ScreenCapture.CaptureScreenshot(stem + "-cardpage.png");
            for (int i = 0; i < 10; i++) yield return null;
            UI.ScrollCards(9999);
            for (int i = 0; i < 30; i++) yield return null;
            ScreenCapture.CaptureScreenshot(stem + "-cardpage2.png");
            for (int i = 0; i < 10; i++) yield return null;

            UI.ShowNewGame();
            int city = -1;
            for (int i = 0; i < UI.GameCardIds.Count; i++) if (UI.GameCardIds[i] == Scenarios.City) city = i;
            UI.SelectGameCard(Math.Max(0, city));
            for (int i = 0; i < 30; i++) yield return null;
            ScreenCapture.CaptureScreenshot(stem + "-cards.png");
            Debug.Log("[CivSim viewer] menu capture: cards [" + string.Join(" | ", UI.GameCardTexts).Replace("\n", " / ") + "]");
            for (int i = 0; i < 10; i++) yield return null;

            ulong seed = ulong.TryParse(Arg("-civsimSeed"), out ulong s) ? s : 7;
            UI.StartNewGame(seed.ToString());
            for (int i = 0; i < 5; i++) yield return null;
            Debug.Log("[CivSim viewer] menu capture: while building, '" + UI.NewGameStatusText + "'");
            while (Generating) yield return null;
            for (int i = 0; i < 90; i++) yield return null; // time runs
            UI.OnEscape();
            for (int i = 0; i < 30; i++) yield return null;
            ScreenCapture.CaptureScreenshot(stem + "-pause.png");
            Debug.Log("[CivSim viewer] menu capture: pause shown " + UI.PauseShown + ", clock playing " + Clock.Playing + ", '" + UI.PauseInfoText + "'");
            for (int i = 0; i < 10; i++) yield return null;
            UI.ShowPauseSave(); UI.ClickNewSave();
            for (int k = 0; k < 7; k++) { StepSeasons(40); UI.ShowPauseSave(); UI.ClickNewSave(); }
            StepSeasons(4); Autosave();
            foreach (var page in new[] { "save", "load" })
            {
                if (page == "save") UI.ShowPauseSave(); else UI.ShowPauseLoad();
                for (int i = 0; i < 30; i++) yield return null;
                ScreenCapture.CaptureScreenshot(stem + "-" + page + ".png");
                for (int i = 0; i < 10; i++) yield return null;
                UI.OnEscape();
            }
            Debug.Log("[CivSim viewer] menu capture: saves [" + string.Join(" | ", UI.LoadRowTexts) + "]");
            UI.OnEscape();

            // The night sky layout: a view with the book closed, the search list, a quick lever, the guide.
            {
                UI.HidePause();
                int most = 0, frames = 0; float until = Time.realtimeSinceStartup + 12;
                Clock.Playing = true;
                UI.ClickQuickLever(LeverKind.Bounty, false); UI.Act(); UI.CloseBook();
                for (int i = 0; i < 25; i++) yield return null;
                ScreenCapture.CaptureScreenshot(stem + "-hand.png");
                bool shot1 = false;
                while (Time.realtimeSinceStartup < until)
                {
                    frames++; most = Math.Max(most, Map.LivePulses);
                    if (!shot1 && Map.LivePulses >= 5) { shot1 = true; ScreenCapture.CaptureScreenshot(stem + "-pulses.png"); }
                    yield return null;
                }
                Debug.Log("[CivSim viewer] menu capture: sound ready " + (Sound != null && Sound.Ready) + ", music playing " + (Sound != null && Sound.MusicPlaying) + ", trouble "
                    + (Sound != null ? Sound.Trouble.ToString("0.00") + " at volume " + Sound.TroubleVolume.ToString("0.00") + ", cues " + string.Join(" ", Sound.Played.Select((n, i) => (Cue)i + ":" + n)) : "") + "; most rings at once " + most + ", lights " + Map.LiveMotes + ", " + frames / 12 + " frames a second");
                UI.ShowPause(); UI.ShowSettings();
                for (int i = 0; i < 40; i++) yield return null;
                ScreenCapture.CaptureScreenshot(stem + "-settings.png");
                for (int i = 0; i < 10; i++) yield return null;
                UI.HideSettings(); UI.HidePause();
            }
            foreach (var shot in new[] { "game", "realms", "search", "lever", "guide" })
            {
                if (shot == "game") { StepSeasons(4); UI.CloseBook(); }
                if (shot == "realms") UI.SetMapMode(MapView.MapMode.Polity);
                if (shot == "search") UI.SearchText = "or";
                if (shot == "lever") { UI.SearchText = ""; UI.SetMapMode(MapView.MapMode.State); UI.ClickQuickLever(LeverKind.Bounty, false); }
                if (shot == "guide") { UI.CloseBook(); UI.ShowGuide("map"); }
                for (int i = 0; i < 60; i++) yield return null;
                ScreenCapture.CaptureScreenshot(stem + "-" + shot + ".png");
                for (int i = 0; i < 10; i++) yield return null;
            }
            UI.HideGuide();

            var st = World.Player.Scenario;
            if (st != null && st.Outcome == 0) { st.Outcome = 1; st.OutcomeSeason = World.Season; st.Status = "it became a great city"; } // forced, for the picture
            for (int i = 0; i < 60; i++) yield return null;
            ScreenCapture.CaptureScreenshot(stem + "-banner.png");
            Debug.Log("[CivSim viewer] menu capture: banner shown " + UI.BannerShown + ": '" + UI.BannerTitleText + "' '" + UI.BannerText + "', year " + World.Year + ", clock playing " + Clock.Playing);
            for (int i = 0; i < 10; i++) yield return null;
            InGame = false; // no autosave on the way out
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
