using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace CivSim.Viewer
{
    /// <summary>
    /// Pictures of every skin of one world, and what changing between them costs in a running game:
    /// <c>Kleio.app/Contents/MacOS/Kleio -kleioSkinCapture &lt;dir&gt;/s.png [-kleioSkins atlas,vase] [-civsimSeed 7] [-civsimYears 80]
    /// -logFile &lt;log&gt;</c>. It writes s-(skin)-(view).png and logs lines beginning "[Kleio skins]"; it quits with 1
    /// when a change leaks, touches the world or leaves a skin without sounds. Silent and with the default settings, as
    /// all scripted runs, and it saves nothing.
    /// </summary>
    public static class SkinCapture
    {
        public const string Flag = "-kleioSkinCapture";

        public static bool TryStart(ViewerApp app)
        {
            string path = Arg(Flag);
            if (path == null) return false;
            Application.runInBackground = true;
            app.StartCoroutine(Run(app, path));
            return true;
        }

        static string Arg(string name) { var a = Environment.GetCommandLineArgs(); int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

        static int failed;
        static void Check(bool ok, string what) { if (!ok) failed++; Debug.Log("[Kleio skins] " + (ok ? "ok " : "FAILED ") + what); }

        /// <summary>How many Unity objects of each kind a skin makes there are.</summary>
        static int[] Count()
        {
            return new[] { Resources.FindObjectsOfTypeAll<Texture2D>().Length, Resources.FindObjectsOfTypeAll<Sprite>().Length, Resources.FindObjectsOfTypeAll<Mesh>().Length,
                Resources.FindObjectsOfTypeAll<AudioClip>().Length, Resources.FindObjectsOfTypeAll<AudioSource>().Length, Resources.FindObjectsOfTypeAll<GameObject>().Length };
        }
        static string Text(int[] n) { return n[0] + " textures, " + n[1] + " sprites, " + n[2] + " meshes, " + n[3] + " clips, " + n[4] + " sources, " + n[5] + " objects"; }

        static IEnumerator Wait(int frames) { for (int i = 0; i < frames; i++) yield return null; }

        /// <summary>Change skin and wait until its map, panels and sounds are there. frame: the longest frame meanwhile (ms).</summary>
        static IEnumerator Wear(ViewerApp app, Skin s, bool sounds, float[] frame)
        {
            var watch = Stopwatch.StartNew();
            app.UseSkin(s);
            while (app.SkinPending || (sounds && app.Sound != null && !app.Sound.Settled && watch.Elapsed.TotalSeconds < 120))
            {
                yield return null;
                frame[0] = Mathf.Max(frame[0], Time.unscaledDeltaTime * 1000);
            }
            for (int i = 0; i < 5; i++) { yield return null; frame[0] = Mathf.Max(frame[0], Time.unscaledDeltaTime * 1000); }
            frame[1] = (float)watch.Elapsed.TotalSeconds;
        }

        static IEnumerator Run(ViewerApp app, string path)
        {
            if (!ulong.TryParse(Arg("-civsimSeed"), out ulong seed)) seed = 7;
            if (!int.TryParse(Arg("-civsimYears"), out int years)) years = 80;
            string only = Arg("-kleioSkins");
            var skins = only == null ? Skins.All.ToList() : only.Split(',').Select(Skins.Find).Where(s => s != null).ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string Shot(string name) { return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFileNameWithoutExtension(path) + "-" + name + ".png"); }

            app.NewWorld(seed);
            var ui = app.UI; var w = app.World;
            app.StepSeasons(4 * years);
            app.Select(w.Settlements.Where(s => s.Alive).OrderByDescending(s => s.Population).First().Id);
            yield return Wait(10);
            foreach (var s in skins)
            {
                yield return Wear(app, s, false, new float[2]);
                foreach (var mode in new[] { MapView.MapMode.Polity, MapView.MapMode.State, MapView.MapMode.Wars, MapView.MapMode.Trade, MapView.MapMode.People, MapView.MapMode.Faith })
                {
                    ui.SetMapMode(mode);
                    yield return Wait(40); // the glide, and land painted on a worker
                    app.Map.Look.Finish();
                    yield return Wait(3);
                    ScreenCapture.CaptureScreenshot(Shot(s.Id + "-" + mode.ToString().ToLowerInvariant()));
                    yield return Wait(4);
                }
                foreach (var tab in new[] { ViewerUI.Tab.Chronicle, ViewerUI.Tab.Player, ViewerUI.Tab.History })
                {
                    ui.SelectTab(tab);
                    yield return Wait(40);
                    ScreenCapture.CaptureScreenshot(Shot(s.Id + "-book-" + tab.ToString().ToLowerInvariant()));
                    yield return Wait(4);
                }
                ui.CloseBook();
                ui.ShowGuide("map");
                yield return Wait(20);
                ScreenCapture.CaptureScreenshot(Shot(s.Id + "-guide"));
                yield return Wait(4);
                ui.HideGuide();
                ui.ShowSettings();
                yield return Wait(40);
                ScreenCapture.CaptureScreenshot(Shot(s.Id + "-settings"));
                yield return Wait(4);
                ui.HideSettings();
                ui.ShowMenu();
                yield return Wait(40);
                ScreenCapture.CaptureScreenshot(Shot(s.Id + "-menu"));
                yield return Wait(4);
                ui.HideMenu();
                app.Clock.Playing = false; // the start menu lets time run
                yield return Wait(10);
            }

            // Changing with time standing still, sounds and all; then again and again in quick succession.
            ulong hash = w.StateHash(); int season = w.Season;
            int[] first = null;
            for (int round = 0; round < 3; round++)
                foreach (var s in Skins.All)
                {
                    var frame = new float[2];
                    yield return Wear(app, s, true, frame);
                    yield return Wait(5);
                    Debug.Log("[Kleio skins] " + s.Id + ": all there after " + frame[1].ToString("0.0") + " s, longest frame " + frame[0].ToString("0") + " ms, " + app.LastSkinMs.ToString("0") + " ms of it the change; " + Text(Count()));
                    Check(frame[0] < 250, s.Id + ": no long stall");
                    if (app.Sound != null) Check(app.Sound.Settled && app.Sound.Ready, s.Id + ": its sounds are there");
                    if (s != Skins.All[Skins.All.Count - 1]) continue;
                    var now = Count();
                    if (first == null) { first = now; continue; } // the first round fills Unity's own caches
                    Check(!now.Where((n, i) => n > first[i] + (i == 5 ? 3 : 2)).Any(), "nothing left behind after round " + round + ": " + Text(now));
                }
            for (int i = 0; i < 20; i++) { app.UseSkin(Skins.All[i % Skins.All.Count]); yield return Wait(i % 4); }
            yield return Wear(app, Skins.All[Skins.All.Count - 1], true, new float[2]);
            yield return Wait(5);
            Check(Skins.Current == Skins.All[Skins.All.Count - 1], "the last skin asked for is the one worn");
            var end = Count();
            Check(!end.Where((n, i) => n > first[i] + (i == 5 ? 3 : 2)).Any(), "nothing left behind after changes on each other's heels: " + Text(end));
            Check(app.World == w && w.Season == season && w.StateHash() == hash, "the world is untouched");
            Debug.Log("[Kleio skins] " + (failed == 0 ? "PASSED" : "FAILED " + failed));
            Application.Quit(failed == 0 ? 0 : 1);
        }
    }
}
