using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>
    /// What to read after a freeze (6.36). Each run of the app keeps a small log of its own, logs/session-&lt;time&gt;-&lt;pid&gt;.log
    /// beside the saves: what the viewer logged, warnings and exceptions (a repeated one is counted, not repeated), and a line
    /// a minute with the year, frame rate, worst frame and memory. The last SessionsKept are kept, so later launches do not
    /// overwrite the evidence as they do Unity's Player.log. A thread of its own watches the main thread's heartbeat (Beat,
    /// once a frame): when none comes for StallSeconds it writes what the app was doing, the seed and the season, and has
    /// macOS's own `sample` write every thread's stack beside the log. "closed" is the last line of a run that ended by
    /// itself; a run without it was killed (or the display server was), and the next one says so.
    /// Local files only: nothing is sent anywhere. Cost: a few field writes a frame.
    /// </summary>
    public static class Watchdog
    {
        public const double StallSeconds = 4;
        public const int SessionsKept = 10;
        const string Prefix = "session-", ClosedLine = "closed";

        /// <summary>What the main thread is doing now, for the log.</summary>
        public static volatile string Doing = "starting";
        public static string LogPath { get; private set; }
        public static bool Running { get { return thread != null; } }
        /// <summary>Stalls seen since the start.</summary>
        public static int Stalls { get { return stalls; } }
        /// <summary>The last session before this one that did not close, or null.</summary>
        public static string UnclosedBefore { get; private set; }

        static readonly ConcurrentQueue<string> lines = new ConcurrentQueue<string>();
        static Thread thread;
        static volatile bool stop, away;
        static long beat; // Stopwatch ticks of the last frame
        static long seed; static int season, frames, stalls;
        static long worstTicks;
        static double stallAfter;
        static bool sampling;
        static string lastLogged; static int repeats;

        /// <summary>Start watching (main thread). Folder: where the logs go.</summary>
        public static void Start(string folder, double stallSeconds = StallSeconds, bool sampleStacks = true)
        {
            if (thread != null) return;
            try
            {
                Directory.CreateDirectory(folder);
                Prune(folder);
                int pid = Process.GetCurrentProcess().Id;
                LogPath = Path.Combine(folder, Prefix + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + pid + ".log");
                Write("Kleio " + Application.version + ", Unity " + Application.unityVersion + ", " + SystemInfo.graphicsDeviceName + ", " + SystemInfo.operatingSystem + ", window " + Screen.width + "x" + Screen.height
                    + " " + Screen.fullScreenMode + ", vsync " + QualitySettings.vSyncCount + ", at most " + Application.targetFrameRate + " frames a second");
                if (UnclosedBefore != null) Write("an earlier session did not close by itself: " + Path.GetFileName(UnclosedBefore));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { UnityEngine.Debug.LogWarning("[CivSim viewer] no session log: " + e.Message); return; }
            stallAfter = stallSeconds; sampling = sampleStacks; stop = away = false; stalls = 0; lastLogged = null; repeats = 0;
            Interlocked.Exchange(ref beat, Stopwatch.GetTimestamp());
            Application.logMessageReceivedThreaded += OnLog;
            thread = new Thread(Watch) { IsBackground = true, Name = "Kleio watchdog" };
            thread.Start();
        }

        /// <summary>The app is closing by itself.</summary>
        public static void Stop()
        {
            if (thread == null) return;
            Application.logMessageReceivedThreaded -= OnLog;
            stop = true;
            thread.Join(2000);
            thread = null;
            Drain();
            Write(ClosedLine);
        }

        /// <summary>Once a frame, from the main thread.</summary>
        public static void Beat(ulong worldSeed, int worldSeason)
        {
            long now = Stopwatch.GetTimestamp(), last = Interlocked.Exchange(ref beat, now);
            if (!away) { if (now - last > Interlocked.Read(ref worstTicks)) Interlocked.Exchange(ref worstTicks, now - last); }
            away = false;
            Interlocked.Exchange(ref seed, unchecked((long)worldSeed)); season = worldSeason;
            Interlocked.Increment(ref frames);
        }

        /// <summary>The app is not in front, so Unity draws no frames until it is again: no stall.</summary>
        public static void Away() { away = true; }

        static double Seconds(long ticks) { return ticks / (double)Stopwatch.Frequency; }

        static void Watch()
        {
            const int step = 250;
            long lastLook = Stopwatch.GetTimestamp(), lastState = lastLook;
            bool stalled = false; double stalledFor = 0;
            while (!stop)
            {
                Thread.Sleep(step);
                long now = Stopwatch.GetTimestamp();
                // This thread was held up too: the computer slept, or everything stopped. Not the main thread's fault.
                if (Seconds(now - lastLook) > 2) Interlocked.Exchange(ref beat, now);
                lastLook = now;
                double silent = Seconds(now - Interlocked.Read(ref beat));
                if (!stalled && !away && silent > stallAfter)
                {
                    stalled = true; Interlocked.Increment(ref stalls);
                    Drain();
                    Write("STALL: no frame for " + silent.ToString("0.0") + " s while " + Doing + "; " + State());
                    if (sampling) Sample();
                }
                if (stalled && silent < stallAfter) { stalled = false; Write("the stall ended after about " + stalledFor.ToString("0.0") + " s"); }
                if (stalled) stalledFor = silent;
                Drain();
                if (Seconds(now - lastState) >= 60)
                {
                    double over = Seconds(now - lastState); lastState = now;
                    int n = Interlocked.Exchange(ref frames, 0); double worst = 1000 * Seconds(Interlocked.Exchange(ref worstTicks, 0));
                    if (n > 0) Write(State() + "; " + (n / over).ToString("0") + " frames a second, worst " + worst.ToString("0") + " ms");
                }
            }
        }

        static string State()
        {
            int s = season;
            return "seed " + unchecked((ulong)Interlocked.Read(ref seed)) + ", season " + s + " (year " + CivSim.Core.Simulation.World.YearOf(s) + "), " + GC.GetTotalMemory(false) / 1048576 + " MB managed";
        }

        /// <summary>Every thread's stack, by macOS's own tool (the main thread cannot tell: it is stuck).</summary>
        static void Sample()
        {
            try
            {
                const string tool = "/usr/bin/sample";
                if (!File.Exists(tool)) return;
                string to = Path.ChangeExtension(LogPath, null) + "-stack" + stalls + ".txt";
                Process.Start(new ProcessStartInfo(tool, Process.GetCurrentProcess().Id + " 1 -mayDie -file \"" + to + "\"") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true });
                Write("stacks in " + Path.GetFileName(to));
            }
            catch (Exception e) { Write("no stacks: " + e.Message); }
        }

        static void OnLog(string text, string stack, LogType type)
        {
            if (type == LogType.Log && !text.StartsWith("[", StringComparison.Ordinal)) return;
            string line = type == LogType.Log ? text : type + ": " + text + (string.IsNullOrEmpty(stack) ? "" : "\n    " + stack.Trim().Replace("\n", "\n    "));
            lock (lines)
            {
                if (line == lastLogged) { repeats++; return; }
                if (repeats > 0) lines.Enqueue("(the same " + repeats + " more times)");
                lastLogged = line; repeats = 0;
                if (lines.Count < 1000) lines.Enqueue(line);
            }
        }

        static void Drain()
        {
            if (lines.IsEmpty) return;
            var sb = new List<string>();
            while (lines.TryDequeue(out var l)) sb.Add(l);
            Write(string.Join("\n", sb));
        }

        static void Write(string text)
        {
            try { File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + "  " + text + "\n"); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // a full disk must not stop the game
        }

        static void Prune(string folder)
        {
            var old = Directory.GetFiles(folder, Prefix + "*.log").OrderByDescending(f => f, StringComparer.Ordinal).ToList();
            UnclosedBefore = old.FirstOrDefault(f => !Closed(f) && !StillRunning(f));
            foreach (var f in old.Skip(SessionsKept - 1))
            {
                string stem = Path.GetFileNameWithoutExtension(f);
                foreach (var g in Directory.GetFiles(folder, stem + "*")) File.Delete(g);
            }
        }

        static bool Closed(string file) { return File.ReadLines(file).LastOrDefault()?.EndsWith("  " + ClosedLine, StringComparison.Ordinal) ?? false; }

        static bool StillRunning(string file)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            if (!int.TryParse(name.Substring(name.LastIndexOf('-') + 1), out int pid)) return false;
            try { using (var p = Process.GetProcessById(pid)) return !p.HasExited; }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException) { return false; }
        }
    }
}
