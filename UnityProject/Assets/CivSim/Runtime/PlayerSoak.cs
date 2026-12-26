using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using UnityEngine;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;

namespace CivSim.Viewer
{
    /// <summary>
    /// A long automatic playtest inside a built player (6.37; tools/soak.sh builds and runs it):
    /// <c>Kleio -kleioSoak &lt;report.txt&gt; [-kleioSoakMinutes N] [-kleioSoakYears N: one long game to that year instead] [-kleioSoakSeed N] [-kleioSoakSave &lt;save.json&gt;] [-kleioSoakFrame ms]
    /// [-kleioSoakHeavy ms] [-batchmode]</c>.
    /// It goes through every goal, every tab and every map view, wins and loses, saves, loads and rewinds; then plays at
    /// random, pressing whatever buttons are on the screen; then runs one world for centuries as fast as it goes; then makes
    /// the same game again and again to see whether memory comes back. It fails (exit code 1) on any exception or error in
    /// the log, on an ordinary frame over the limit (default OrdinaryMs), on a frame that loads, saves, rewinds or sets a
    /// world up over HeavyMs, on more frames a second than PaceFrames allows, and on memory that keeps growing. Its saves and
    /// logs go to a folder beside the report, never the player's.
    /// </summary>
    public static class PlayerSoak
    {
        public const string Flag = "-kleioSoak";
        public const double OrdinaryMs = 250, HeavyMs = 1000;
        const double LeakMB = 60;

        /// <summary>Before anything reads the save folder: point it beside the report.</summary>
        public static void Prepare()
        {
            string report = Arg(Flag);
            if (report == null) return;
            ViewerApp.SaveFolderOverride = Path.ChangeExtension(Path.GetFullPath(report), null) + "-saves";
            if (Directory.Exists(ViewerApp.SaveFolderOverride)) foreach (var f in Directory.GetFiles(ViewerApp.SaveFolderOverride, "kleio-*")) File.Delete(f);
            Directory.CreateDirectory(ViewerApp.SaveFolderOverride);
        }

        public static bool TryStart(ViewerApp app)
        {
            string report = Arg(Flag);
            if (report == null) return false;
            Application.runInBackground = true;
            app.StartCoroutine(new Run(app, report).Go());
            return true;
        }

        sealed class Run
        {
            readonly ViewerApp app;
            readonly string reportPath;
            readonly StringBuilder text = new StringBuilder();
            readonly System.Random random;
            readonly double ordinary, heavyLimit;
            int years;
            readonly List<float> times = new List<float>(1 << 18), phaseTimes = new List<float>();
            readonly Dictionary<string, (int count, double worst)> slow = new Dictionary<string, (int, double)>();
            readonly Dictionary<string, int> did = new Dictionary<string, int>();
            readonly List<string> errors = new List<string>();
            int errorCount, failed, framesOver;
            long lastFrame;
            string doing = "starting"; bool heavy;
            double phaseWorst; string phaseWorstWhat = "";

            public Run(ViewerApp app, string reportPath)
            {
                this.app = app; this.reportPath = reportPath;
                random = new System.Random(int.TryParse(Arg("-kleioSoakSeed"), out int s) ? s : 1);
                ordinary = Number("-kleioSoakFrame", OrdinaryMs); heavyLimit = Number("-kleioSoakHeavy", HeavyMs);
                Application.logMessageReceived += OnLog;
            }

            ViewerUI UI { get { return app.UI; } }
            World W { get { return app.World; } }

            void OnLog(string message, string stack, LogType type)
            {
                if (type == LogType.Log || type == LogType.Warning && !message.Contains("[CivSim viewer]")) return;
                errorCount++;
                if (errors.Count < 40) errors.Add(type + " while " + doing + ": " + message + (string.IsNullOrEmpty(stack) ? "" : "\n      " + string.Join("\n      ", stack.Trim().Split('\n').Take(8))));
            }

            void Line(string s) { text.AppendLine(s); Debug.Log("[Kleio soak] " + s); }
            void Check(bool ok, string what) { if (!ok) failed++; Line((ok ? "PASS " : "FAIL ") + what); }

            /// <summary>Do something, then let a frame pass and hold it to the limit.</summary>
            IEnumerator Do(string what, Action action, bool isHeavy = false)
            {
                doing = what; heavy = isHeavy;
                did.TryGetValue(what, out int n); did[what] = n + 1;
                Watchdog.Doing = "soak: " + what;
                try { action(); }
                catch (Exception e) { errorCount++; if (errors.Count < 40) errors.Add("threw while " + what + ": " + e); }
                yield return Frame();
                doing = "after " + what; heavy = false;
            }

            object Frame() { return Measured(); }

            IEnumerator Measured()
            {
                yield return null;
                long now = Stopwatch.GetTimestamp();
                double ms = (now - lastFrame) * 1000.0 / Stopwatch.Frequency;
                lastFrame = now;
                times.Add((float)ms); phaseTimes.Add((float)ms);
                string what = doing + (app.SlowestMs > ms / 2 ? " (" + app.SlowestPart + " " + app.SlowestMs.ToString("0") + " ms)" : "");
                if (ms > phaseWorst) { phaseWorst = ms; phaseWorstWhat = what; }
                if (ms > (heavy ? heavyLimit : ordinary))
                {
                    framesOver++;
                    string key = heavy ? doing : doing + (app.SlowestMs > ms / 2 ? " / " + app.SlowestPart : "");
                    slow.TryGetValue(key, out var s); slow[key] = (s.count + 1, Math.Max(s.worst, ms));
                }
            }

            IEnumerator Play(int frames) { for (int i = 0; i < frames; i++) yield return Frame(); }
            IEnumerator PlayFor(double seconds) { var w = Stopwatch.StartNew(); while (w.Elapsed.TotalSeconds < seconds) yield return Frame(); }
            IEnumerator WaitBuilt() { heavy = true; var w = Stopwatch.StartNew(); while (app.Generating && w.Elapsed.TotalSeconds < 300) yield return Frame(); if (app.Generating) Check(false, "a world was built within five minutes"); doing = "after a new world"; heavy = false; }
            IEnumerator Rewind(int year) { yield return WaitBuilt(); yield return Do("rewinding", () => app.RewindAsync(year, null)); yield return WaitBuilt(); }
            IEnumerator Load(string path, bool full, string what, Action<bool> done = null) { yield return WaitBuilt(); yield return Do(what, () => app.OpenAsync(path, full, true, done)); heavy = true; yield return WaitBuilt(); heavy = false; }
            void Unmeasured() { lastFrame = Stopwatch.GetTimestamp(); }

            void EndPhase(string name)
            {
                phaseTimes.Sort();
                float At(double q) { return phaseTimes.Count == 0 ? 0 : phaseTimes[Math.Min(phaseTimes.Count - 1, (int)(q * phaseTimes.Count))]; }
                double sum = 0; foreach (var t in phaseTimes) sum += t;
                Line("     " + name + ": " + phaseTimes.Count + " frames, " + (1000 * phaseTimes.Count / Math.Max(1, sum)).ToString("0") + " a second; median " + At(0.5).ToString("0.0") + " ms, 99th percentile " + At(0.99).ToString("0.0") + " ms, worst "
                    + phaseWorst.ToString("0") + " ms (" + phaseWorstWhat + "); year " + (W != null ? W.Year : 0) + ", " + GC.GetTotalMemory(false) / 1048576 + " MB managed");
                phaseTimes.Clear(); phaseWorst = 0; phaseWorstWhat = "";
                SaveReport();
            }

            public IEnumerator Go()
            {
                double minutes = Number("-kleioSoakMinutes", 10);
                years = (int)Number("-kleioSoakYears", 1000);
                Line("Kleio soak, " + Application.productName + " " + Application.version + ", " + minutes + " minutes, " + (Application.isBatchMode ? "no window" : "window " + Screen.width + "x" + Screen.height) + ", vsync " + QualitySettings.vSyncCount + ", at most "
                    + Application.targetFrameRate + " frames a second, limits " + ordinary + " ms (ordinary) and " + heavyLimit + " ms (loading and the like); saves in " + ViewerApp.SaveFolderOverride);
                Check(QualitySettings.vSyncCount > 0 && Application.targetFrameRate > 0 && Application.targetFrameRate <= ViewerApp.MostFrames, "frames are drawn in step with the screen");
                yield return null;
                Unmeasured();
                app.NewWorldAsync(1);
                UI.ShowMenu();
                doing = "the first world"; heavy = true;
                yield return WaitBuilt();
                yield return PlayFor(2);
                EndPhase("start");
                yield return ClicksReachTowns();
                EndPhase("clicks on the map");

                if (years > 1000) { yield return Centuries(1e9); EndPhase("centuries"); Finish(); yield break; } // -kleioSoakYears: one long game only
                yield return Tour();
                EndPhase("the tour");
                string save = Arg("-kleioSoakSave");
                if (save != null) { yield return FromSave(save, minutes * 60 * 0.15); EndPhase("the given save"); }
                yield return AtRandom(minutes * 60 * 0.4);
                EndPhase("play at random");
                yield return Centuries(minutes * 60 * 0.3);
                EndPhase("centuries");
                yield return SameAgain();
                EndPhase("the same game again");
                Finish();
            }

            IEnumerator NewGame(int card, string seed)
            {
                yield return Do("leaving the game", () => { UI.HideGuide(); UI.HideSettings(); UI.HidePause(false); app.LeaveGame(); }, true);
                yield return Do("opening the start screen", UI.ShowMenu);
                yield return Do("opening the new game page", UI.ShowNewGame);
                yield return Do("starting a new game", () => { UI.SelectGameCard(card); UI.StartNewGame(seed); }, true);
                heavy = true;
                yield return WaitBuilt();
                heavy = false;
            }

            // In every skin a click on a town must reach the map: the vase's timeline once lay over it and took them all.
            IEnumerator ClicksReachTowns()
            {
                bool persist = SoundSettings.Persist; SoundSettings.Persist = false;
                var was = Skins.Current;
                yield return NewGame(0, "5");
                foreach (var skin in Skins.All)
                {
                    yield return Do("putting on a skin", () => { UI.PickSkin(skin); app.Clock.Playing = false; UI.HideHint(); }, true);
                    heavy = true;
                    var wait = Stopwatch.StartNew(); while (app.SkinPending && wait.Elapsed.TotalSeconds < 30) yield return Frame(); // it goes on a moment later
                    heavy = false;
                    yield return Play(20);
                    int towns = 0, reached = 0; var over = new HashSet<string>();
                    for (int i = 0; i < W.Sites.Count; i++)
                    {
                        if (app.Map.PickSettlement(W, app.Map.DiscCentre(i)) <= 0) continue;
                        towns++;
                        var e = UI.InTheWay(i);
                        if (e == null) reached++; else over.Add(string.IsNullOrEmpty(e.name) ? e.GetType().Name : e.name);
                    }
                    Check(Skins.Current == skin && towns > 0 && reached >= 0.9 * towns, skin.Name + ": a click on a town reaches the map (" + reached + " of " + towns + (over.Count > 0 ? "; in the way: " + string.Join(", ", over) : "") + ")");
                }
                yield return Do("putting on a skin", () => UI.PickSkin(was), true);
                heavy = true; while (app.SkinPending) yield return Frame(); heavy = false;
                SoundSettings.Persist = persist;
            }

            // Every goal; in each, every tab over every map view, levers, a save, a load, a rewind, an ending.
            IEnumerator Tour()
            {
                var tabs = (ViewerUI.Tab[])Enum.GetValues(typeof(ViewerUI.Tab));
                var modes = (MapView.MapMode[])Enum.GetValues(typeof(MapView.MapMode));
                var levers = PlayerSystem.Defs.Select(d => d.Kind).ToArray();
                for (int card = 0; card < UI.GameCardIds.Count; card++)
                {
                    yield return NewGame(card, (100 + card).ToString());
                    foreach (var t in tabs) { yield return Do("tab " + t, () => UI.SelectTab(t)); yield return Play(8); }
                    foreach (var m in modes) { yield return Do("map " + m, () => UI.SetMapMode(m)); yield return Play(5); }
                    for (int i = 0; i < 6; i++) yield return Lever(levers[(card * 6 + i) % levers.Length]);
                    yield return Do("saving", () => { UI.ShowPauseSave(); UI.ClickNewSave(); UI.HidePause(); });
                    app.Clock.SeasonsPerSecond = 24;
                    yield return PlayFor(3);
                    int year = W.Year;
                    yield return Rewind(year - 5);
                    Check(W.Year == year - 5, "rewound to year " + W.Year);
                    yield return Load(ViewerApp.NewestManualSave(), false, "loading");
                    yield return Play(20);
                    yield return Do("an ending", () => { var st = W.Player.Scenario; if (st != null) { st.Outcome = random.Next(2) * 2 - 1; st.OutcomeSeason = W.Season; } });
                    yield return Play(20);
                    if (random.Next(2) == 0) yield return Do("dismissing the banner", UI.DismissBanner);
                }
            }

            IEnumerator Lever(LeverKind k)
            {
                yield return Do("lever " + k, () => { UI.SelectTab(ViewerUI.Tab.Player); UI.SelectLever(k); Aim(); UI.Act(); });
                yield return Play(3);
            }

            void Aim()
            {
                var live = W.Settlements.Where(s => s.Alive).ToList();
                if (live.Count == 0) return;
                var town = live[random.Next(live.Count)];
                app.Select(town.Id); UI.SetPlanSettlement(town.Id);
                if (town.Notables.Count > 0) UI.SetPlanCharacter(town.Notables[random.Next(town.Notables.Count)].Id);
                UI.SetPlanStrength(random.NextDouble());
            }

            IEnumerator FromSave(string path, double seconds)
            {
                string mine = Path.Combine(ViewerApp.SaveFolder, "kleio-save-20000101-000000.json");
                File.Copy(path, mine, true);
                for (int round = 0; round < 3; round++)
                {
                    bool ok = false;
                    yield return Load(mine, false, "loading the given save", loaded => ok = loaded);
                    Check(ok, "the given save loads" + (ok ? ": year " + W.Year + ", seed " + app.Seed : ""));
                    if (!ok) yield break;
                    if (round == 1) app.Clock.SeasonsPerSecond = 24;
                    if (round == 2) app.Clock.FastForward = true;
                    var w = Stopwatch.StartNew();
                    while (w.Elapsed.TotalSeconds < seconds / 3) { yield return Act(); yield return Play(random.Next(5, 40)); }
                }
                yield return Load(mine, true, "loading with history");
                yield return PlayFor(2);
            }

            IEnumerator AtRandom(double seconds)
            {
                yield return NewGame(3, "7");
                var w = Stopwatch.StartNew();
                while (w.Elapsed.TotalSeconds < seconds) { yield return Act(); yield return Play(random.Next(1, 25)); if (app.Generating) { heavy = true; yield return WaitBuilt(); heavy = false; } }
            }

            // One thing a player might do.
            IEnumerator Act()
            {
                if (W == null || app.Generating) { yield return Frame(); yield break; }
                int k = random.Next(100);
                if (k < 40) yield return Press();
                else if (k < 48) { float x = (float)random.NextDouble(), y = (float)random.NextDouble(); yield return Do("clicking the map", () => app.OnMapClicked(new Vector2(x * Screen.width, y * Screen.height))); }
                else if (k < 56) { int c = random.Next(1, W.Characters.Count + 1); yield return Do("opening a person", () => { if (c <= W.Characters.Count) UI.ShowCharacter(c); }); }
                else if (k < 62) { string q = new string((char)('a' + random.Next(26)), 1) + (random.Next(2) == 0 ? "e" : ""); yield return Do("searching", () => UI.SearchText = q); if (random.Next(2) == 0) yield return Do("a search result", () => UI.ClickSearchResult(0)); }
                else if (k < 68) yield return Do("why an event", () => { if (W.Chronicle.Count > 0) UI.ShowWhy(W.Chronicle[random.Next(W.Chronicle.Count)].Id); });
                else if (k < 74) yield return Lever(PlayerSystem.Defs[random.Next(PlayerSystem.Defs.Length)].Kind);
                else if (k < 82) yield return Do("the clock", () => { app.Clock.Playing = !UI.PauseShown && random.Next(5) > 0; app.Clock.FastForward = random.Next(4) == 0; app.Clock.SeasonsPerSecond = random.Next(1, 25); });
                else if (k < 90) yield return Do("Esc", UI.OnEscape);
                else if (k < 93) yield return Do("saving", () => app.SaveAsync(ViewerApp.NewSavePath(), _ => { }));
                else if (k < 95) { var f = ViewerApp.SaveFiles(); if (f.Count > 0) yield return Load(f[random.Next(f.Count)], false, "loading"); }
                else if (k < 97) yield return Rewind(Math.Max(0, W.Year - random.Next(1, 40)));
                else if (k < 98) yield return Do("the storyteller", () => UI.SetStoryteller((StorytellerMode)random.Next(4)));
                else if (k < 99) { bool on = random.Next(2) == 0; yield return Do("the selected town filter", () => UI.FilterBySelection = on); }
                else yield return Do("the chronicle, filtered people", () => { UI.SelectTab(ViewerUI.Tab.People); UI.PeopleTownFilter = ViewerUI.SelectedTown; });
                if (app.InGame && !UI.PauseShown && !UI.MenuShown && !app.Clock.Playing && random.Next(3) == 0) app.Clock.Playing = true; // time mostly runs
            }

            static readonly string[] Never = { "menuQuitButton", "pauseQuitButton" };

            // Press a button that is on the screen, whatever it is (not one that closes the app or opens another).
            IEnumerator Press()
            {
                var there = new List<Button>();
                app.Document.rootVisualElement.Query<Button>().ForEach(b =>
                {
                    if (Never.Contains(b.name) || !b.enabledInHierarchy || b.text != null && (b.text.Contains("folder") || b.text.Contains("Folder"))) return;
                    for (VisualElement e = b; e != null; e = e.parent) if (e.resolvedStyle.display == DisplayStyle.None) return;
                    there.Add(b);
                });
                if (there.Count == 0) { yield return Frame(); yield break; }
                var pick = there[random.Next(there.Count)];
                string label = (pick.name ?? "").Length > 0 ? pick.name : (pick.text ?? "").Split('\n')[0];
                if (label.Length > 28 || label.Any(char.IsDigit)) label = "a row of " + (pick.GetFirstAncestorOfType<ScrollView>()?.name ?? pick.parent.name);
                bool big = label.Contains("oad") || label.Contains("ave") || label.Contains("ew") || label.Contains("ontinue") || label.Contains("ain") || label.StartsWith("a row") || label.Contains("pack") || label.Contains("built");
                yield return Do("button " + label, () => { using (var e = NavigationSubmitEvent.GetPooled()) { e.target = pick; pick.SendEvent(e); } }, big);
            }

            // One world run for as long as there is time, tabs and views turning: what grows with the years.
            IEnumerator Centuries(double seconds)
            {
                yield return NewGame(UI.GameCardIds.Count - 1, "11"); // free play
                yield return Do("running fast", () => { app.Clock.FastForward = true; app.Clock.Playing = true; });
                var tabs = (ViewerUI.Tab[])Enum.GetValues(typeof(ViewerUI.Tab));
                var w = Stopwatch.StartNew(); int i = 0, mark = 100;
                while (w.Elapsed.TotalSeconds < seconds && W.Year < years)
                {
                    var t = tabs[i++ % tabs.Length];
                    yield return Do("tab " + t, () => UI.SelectTab(t));
                    yield return PlayFor(1.5);
                    if (!app.Clock.Playing) { Check(false, "time runs on in year " + W.Year); yield break; }
                    if (W.Year >= mark) { EndPhase("centuries, to year " + W.Year); mark = W.Year / 100 * 100 + 100; }
                }
            }

            // The same game made over and over: what the ones before held must come back.
            IEnumerator SameAgain()
            {
                double first = 0, last = 0; int objects = 0, elements = 0, objectsNow = 0, elementsNow = 0;
                const int times = 7;
                for (int i = 0; i < times; i++)
                {
                    yield return NewGame(UI.GameCardIds.Count - 1, "5");
                    yield return Do("tab charts", () => UI.SelectTab(ViewerUI.Tab.History));
                    while (app.Backfilling) yield return Frame();
                    app.Clock.Playing = false;
                    yield return Play(5);
                    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                    last = GC.GetTotalMemory(true) / 1048576.0;
                    objectsNow = Resources.FindObjectsOfTypeAll<UnityEngine.Object>().Length;
                    elementsNow = 0; app.Document.rootVisualElement.Query<VisualElement>().ForEach(_ => elementsNow++);
                    if (i == 1) { first = last; objects = objectsNow; elements = elementsNow; }
                    yield return null; Unmeasured();
                }
                Check(last - first < LeakMB, "memory comes back: " + first.ToString("0") + " MB managed after 2 games, " + last.ToString("0") + " after " + times);
                Check(objectsNow < objects * 1.1 + 200 && elementsNow < elements * 1.1 + 200, "so do the things on the screen: " + objects + " objects and " + elements + " elements, then " + objectsNow + " and " + elementsNow);
            }

            void Finish()
            {
                times.Sort();
                double sum = 0; foreach (var t in times) sum += t;
                float At(double q) { return times[Math.Min(times.Count - 1, (int)(q * times.Count))]; }
                Line("all: " + times.Count + " frames in " + (sum / 60000).ToString("0.0") + " minutes, " + (1000 * times.Count / sum).ToString("0") + " a second; median " + At(0.5).ToString("0.0") + " ms, 99th percentile " + At(0.99).ToString("0.0")
                    + " ms, 99.9th " + At(0.999).ToString("0.0") + " ms, worst " + times[times.Count - 1].ToString("0") + " ms");
                Line("did: " + string.Join(", ", did.OrderByDescending(d => d.Value).Select(d => d.Key + " " + d.Value)));
                Check(1000 * times.Count / sum < ViewerApp.MostFrames * 1.1, "no more than " + ViewerApp.MostFrames + " frames a second");
                foreach (var s in slow.OrderByDescending(s => s.Value.worst)) Line("     over the limit: " + s.Key + ", " + s.Value.count + " times, worst " + s.Value.worst.ToString("0") + " ms");
                Check(framesOver == 0, framesOver + " frames over the limit");
                foreach (var e in errors) Line("     " + e);
                Check(errorCount == 0 && app.Faults == 0, errorCount + " errors and exceptions, " + app.Faults + " faults caught in a frame");
                Check(Watchdog.Stalls == 0, "the watchdog saw " + Watchdog.Stalls + " stalls");
                Line(failed == 0 ? "PASSED" : "FAILED: " + failed + " checks");
                SaveReport();
                app.LeaveGame();
                Application.Quit(failed == 0 ? 0 : 1);
            }

            void SaveReport() { Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportPath))); File.WriteAllText(reportPath, text.ToString()); }
        }

        static double Number(string name, double otherwise) { return double.TryParse(Arg(name), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : otherwise; }

        static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
            return null;
        }
    }
}
