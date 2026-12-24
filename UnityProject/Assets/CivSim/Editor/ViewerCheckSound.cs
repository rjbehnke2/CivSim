using System;
using System.IO;
using System.Linq;
using System.Text;
using CivSim.Core.Simulation;
using CivSim.Viewer;
using UnityEngine;

namespace CivSim.Editor
{
    /// <summary>
    /// Sound and motion. The sounds: none clips, is silent or has a gap at its loop's seam, and they are the same each
    /// time. The cues: every weight in range, no intervention shown. The map: rings and lights come and go, everything
    /// stands where Refresh puts it once motion stops, and the world is not touched. The settings page. With
    /// -kleioSoundOut &lt;folder&gt; the sounds are also written there as WAV files, a folder for each skin.
    /// </summary>
    public static partial class ViewerCheck
    {
        static bool soundsChecked;

        static void CheckSound(ViewerApp app, ViewerUI ui)
        {
            var w = app.World; var map = app.Map;
            if (!soundsChecked) { soundsChecked = true; foreach (var s in Skins.All) CheckSynth(s); }

            int cues = 0, bad = 0;
            foreach (var e in w.Chronicle)
            {
                if (!WorldCues.TryGet(w, e, out var c, out float weight)) continue;
                cues++;
                int site = WorldCues.SiteOf(w, e);
                if (!(weight > 0 && weight <= 1) || c >= Cue.Hand || site < 0 || site > w.Sites.Count || e.Type == WorldEventType.Intervention) bad++;
            }
            float trouble = WorldCues.Trouble(w);
            Check(cues > 0 && bad == 0 && trouble >= 0 && trouble <= 1, "cues: " + cues + " of " + w.Chronicle.Count + " events show on the map, each with a strength and a place (" + bad + " wrong), none an intervention; trouble " + trouble.ToString("0.00", Inv));

            ulong hash = w.StateHash();
            map.Refresh(w, app.SelectedSettlement);
            var cam = map.MapCamera; float size = cam.orthographicSize; var at = cam.transform.position;
            map.Pulse(1, Color.red, 1);
            bool offQuiet = map.LivePulses == 0;
            map.Motion = true;
            for (int i = 0; i < 100; i++) map.Pulse(1 + i % w.Sites.Count, Color.red, i / 100f);
            map.Pulse(0, Color.white, 1);
            int live = map.LivePulses, motes = 0;
            map.FitCamera(new Rect(0.3f, 0.2f, 0.4f, 0.6f));
            bool glides = map.CameraGliding && cam.orthographicSize == size;
            for (int i = 0; i < 600; i++) { map.Animate(w, 1 / 60f, true); motes = Math.Max(motes, map.LiveMotes); }
            bool arrived = !map.CameraGliding && cam.orthographicSize > size;
            int after = map.LivePulses;
            bool routes = w.Routes.Any(r => r.Level > 0);
            map.FitCamera(new Rect(0, 0, 1, 1));
            map.StopMotion();
            bool still = !map.CameraGliding && Mathf.Abs(cam.orthographicSize - size) < 1e-4f && (cam.transform.position - at).magnitude < 1e-3f && map.LiveMotes == 0;
            Check(offQuiet && live == MapView.MaxPulses && after == 0 && (motes > 0) == routes && motes <= MapView.MaxMotes, "motion: no rings while off, at most " + live + " at once, all gone after ten seconds; up to " + motes + " lights on the trade routes");
            Check(glides && arrived && still && w.StateHash() == hash, "motion: the camera glides to a new space and arrives, stopping puts it and the map back in place, and the world is unchanged");

            bool persist = SoundSettings.Persist;
            SoundSettings.Persist = false; SoundSettings.Reset();
            ui.ShowSettings();
            bool shown = ui.SettingsShown && ui.MusicSetting == SoundSettings.DefaultMusic && ui.SoundsSetting == SoundSettings.DefaultSounds && ui.MotionSetting;
            ui.MusicSetting = 0.25f; ui.SoundsSetting = 0; ui.MotionSetting = false;
            bool set = SoundSettings.Music == 0.25f && SoundSettings.Sounds == 0 && !SoundSettings.Motion;
            ui.OnEscape();
            bool keys = !ui.SettingsShown && ui.SoundKey(KeyCode.M, false) && SoundSettings.Muted && !ui.SoundKey(KeyCode.M, true) && SoundSettings.Muted && ui.SoundKey(KeyCode.M, false) && !SoundSettings.Muted;
            SoundSettings.Reset(); ui.ShowSettings(); ui.MotionSetting = true; ui.HideSettings();
            SoundSettings.Reset(); SoundSettings.Persist = persist;
            Check(shown && set && keys, "settings: the page shows and sets both volumes and motion, Esc closes it, M mutes and unmutes but not while typing");
        }

        static void CheckSynth(Skin skin)
        {
            string dir = null;
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-kleioSoundOut") dir = args[i + 1];
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var all = new[] { ("music", skin.Sounds.Music(), 2, SoundSynth.MusicRate), ("trouble", skin.Sounds.Tension(), 2, SoundSynth.MusicRate) }
                .Concat(Enum.GetValues(typeof(Cue)).Cast<Cue>().Select(c => (c.ToString(), skin.Sounds.Cue(c), 1, SoundSynth.CueRate))).ToList();
            long ms = watch.ElapsedMilliseconds;
            foreach (var (name, d, _, _) in all) soundPrints[skin.Id + " " + name] = Print(d); // for CheckSkins: no two skins alike
            var wrong = new System.Collections.Generic.List<string>();
            foreach (var (name, d, ch, rate) in all)
            {
                float peak = d.Max(v => Mathf.Abs(v)), rms = Mathf.Sqrt(d.Average(v => v * v)), mean = d.Average();
                float step = 0; for (int i = ch; i < d.Length; i++) step = Mathf.Max(step, Mathf.Abs(d[i] - d[i - ch]));
                float seam = Mathf.Max(Mathf.Abs(d[0] - d[d.Length - ch]), Mathf.Abs(d[ch - 1] - d[d.Length - 1]));
                if (d.Any(float.IsNaN) || peak > 0.9f || rms < 0.005f || Mathf.Abs(mean) > 0.01f || seam > step) wrong.Add(name + " peak " + peak + " rms " + rms + " mean " + mean + " seam " + seam);
                if (dir != null) WriteWav(Path.Combine(dir, skin.Id, name + ".wav"), d, ch, rate);
            }
            Check(wrong.Count == 0 && all[0].Item2.Length == all[1].Item2.Length, skin.Name + " sounds: " + all.Count + " made in " + ms + " ms, none clipped, silent or broken at its seam" + (wrong.Count > 0 ? ": " + string.Join("; ", wrong) : ""));
            Check(skin.Sounds.Cue(Cue.Unrest).SequenceEqual(skin.Sounds.Cue(Cue.Unrest)), skin.Name + " sounds: the same each time");
        }

        static void WriteWav(string path, float[] d, int channels, int rate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var o = new BinaryWriter(File.Create(path)))
            {
                o.Write(Encoding.ASCII.GetBytes("RIFF")); o.Write(36 + d.Length * 2); o.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); o.Write(16);
                o.Write((short)1); o.Write((short)channels); o.Write(rate); o.Write(rate * channels * 2); o.Write((short)(channels * 2)); o.Write((short)16);
                o.Write(Encoding.ASCII.GetBytes("data")); o.Write(d.Length * 2);
                foreach (float v in d) o.Write((short)(Mathf.Clamp(v, -1, 1) * 32767));
            }
        }
    }
}
