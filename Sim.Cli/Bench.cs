using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using CivSim.Core.Definitions;
using CivSim.Core.Simulation;

// civsim bench (M16 performance track): how the simulation's cost grows with settlements and years.
//
//   civsim bench [--scales 50,100,200,400] [--seeds N] [--first-seed N] [--years Y] [--every K] [--systems on]
//   civsim bench hashes        the two reference hashes (6.7 setup, groups reference world)
//   civsim bench start [--seeds N] [--first-seed N]    what a new game costs: building the world, its 60 warm-up years,
//                              and how many seeds each scenario has to try before one has a place for it
//   civsim bench old [--seeds N] [--first-seed N] [--marks 100,500,1000] [--settlements 50]
//                              what stalls a frame as a world grows old: single seasons (with the part that took the
//                              time), the snapshot, the story index and the timeline; the size of the rewind snapshots, and the dearest rewind
//
// Each world runs on one thread, one after another, so the timings are comparable. Per run it prints seconds per
// simulated year, managed allocation, the heap after a full collection, living notables, characters ever,
// chronicle size, groups and ideas; with --every K it also prints a growth row every K years; with --systems on, the
// time and allocation of each part of Simulator.Step (through Simulator.Probe).
public static class Bench
{
    public static int Run(string[] args)
    {
        if (args.Length > 1 && args[1] == "hashes") return Hashes();
        bool start = args.Length > 1 && args[1] == "start", old = args.Length > 1 && args[1] == "old";
        var o = new Dictionary<string, string>();
        for (int a = start || old ? 2 : 1; a + 1 < args.Length; a += 2) o[args[a].TrimStart('-')] = args[a + 1];
        DataCommands.Use(o);
        if (start) return Start(Int(o, "seeds", 100), Int(o, "first-seed", 1));
        if (old) return Old(o);
        var scales = (o.TryGetValue("scales", out var sc) ? sc : "50,100,200,400").Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        int seeds = Int(o, "seeds", 3), first = Int(o, "first-seed", 1), years = Int(o, "years", 300), every = Int(o, "every", 0);
        bool systems = o.TryGetValue("systems", out var sy) && sy == "on";
        Console.WriteLine("scale seed  years  s/year  total_s  alloc_MB  heap_MB  living  chars  chronicle  groups  ideas  hash");
        foreach (int n in scales)
        {
            double sumSec = 0;
            for (int i = 0; i < seeds; i++)
            {
                ulong seed = (ulong)(first + i);
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                var p = new SimParams { Settlements = n };
                var sw = Stopwatch.StartNew();
                var w = World.Create(DataCommands.Defs(p), p, seed);
                double setup = sw.Elapsed.TotalSeconds;
                long alloc0 = GC.GetAllocatedBytesForCurrentThread();
                var parts = new Dictionary<string, (double sec, long bytes)>();
                var order = new List<string>();
                if (systems)
                {
                    var lap = Stopwatch.StartNew(); long lastAlloc = GC.GetAllocatedBytesForCurrentThread();
                    Simulator.Probe = name =>
                    {
                        long a = GC.GetAllocatedBytesForCurrentThread();
                        if (!parts.TryGetValue(name, out var v)) order.Add(name);
                        parts[name] = (v.sec + lap.Elapsed.TotalSeconds, v.bytes + a - lastAlloc);
                        lap.Restart(); lastAlloc = GC.GetAllocatedBytesForCurrentThread();
                    };
                }
                var chunk = Stopwatch.StartNew();
                for (int y = 1; y <= years; y++)
                {
                    Simulator.Run(w, 4);
                    if (every > 0 && y % every == 0)
                    {
                        Console.WriteLine("  growth scale " + n + " seed " + seed + " year " + y + ": " + (chunk.Elapsed.TotalSeconds / every).ToString("F4") + " s/year, living "
                            + w.LivingNotables + ", chars " + w.Characters.Count + ", chronicle " + w.Chronicle.Count + ", groups " + w.Groups.Count
                            + ", ideas " + w.Ideas.Count + ", settlements " + w.Settlements.Count(s => s.Alive) + "/" + w.Settlements.Count + ", pop " + w.Population.ToString("N0")
                            + ", cohorts " + Cohorts(w, out double ideasPer) + " (" + ideasPer.ToString("F1") + " ideas each)"
                            + ", heap " + (GC.GetTotalMemory(false) / 1048576.0).ToString("F0") + " MB");
                        chunk.Restart();
                    }
                }
                Simulator.Probe = null;
                double run = sw.Elapsed.TotalSeconds - setup;
                long alloc = GC.GetAllocatedBytesForCurrentThread() - alloc0;
                ulong h = w.StateHash();
                long heap = GC.GetTotalMemory(true);
                sumSec += run;
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0,5} {1,4} {2,6} {3,7:F4} {4,8:F1} {5,9:F0} {6,8:F0} {7,7} {8,6} {9,10} {10,7} {11,6}  {12:x16}",
                    n, seed, years, run / years, run, alloc / 1048576.0, heap / 1048576.0,
                    w.LivingNotables, w.Characters.Count, w.Chronicle.Count, w.Groups.Count, w.Ideas.Count, h));
                if (systems)
                {
                    double tot = parts.Values.Sum(v => v.sec);
                    foreach (var name in order.OrderByDescending(x => parts[x].sec))
                        Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "    {0,-14} {1,7:F2} s {2,5:P0}  {3,8:F0} MB", name, parts[name].sec, parts[name].sec / tot, parts[name].bytes / 1048576.0));
                }
            }
            Console.WriteLine("  scale " + n + ": mean " + (sumSec / seeds / years).ToString("F4") + " s/year");
        }
        return 0;
    }

    /// <summary>One world a seed, played with a rewind snapshot every 20 years as the viewer takes them. The 20 years up
    /// to each mark are timed season by season; at the mark the story and the snapshot are, five times each.</summary>
    static int Old(Dictionary<string, string> o)
    {
        var marks = (o.TryGetValue("marks", out var ms) ? ms : "100,500,1000").Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        string F(double v) { return v.ToString("F0", CultureInfo.InvariantCulture).PadLeft(5); }
        for (int i = 0, first = Int(o, "first-seed", 1); i < Int(o, "seeds", 1); i++)
        {
            var p = new SimParams { Settlements = Int(o, "settlements", 50) };
            var w = World.Create(DataCommands.Defs(p), p, (ulong)(first + i));
            var keeper = new CivSim.Core.Save.SnapshotKeeper(20);
            foreach (int mark in marks)
            {
                var all = new List<double>(); double worst = 0; string where = "";
                var parts = new Dictionary<string, double>(); var sums = new Dictionary<string, double>();
                var lap = new Stopwatch();
                while (w.Year < mark)
                {
                    keeper.Step(w);
                    if (w.Year < mark - 20) { Simulator.Step(w); continue; }
                    parts.Clear(); int gc = GC.CollectionCount(0), gc2 = GC.CollectionCount(GC.MaxGeneration);
                    Simulator.Probe = name => { parts[name] = lap.Elapsed.TotalMilliseconds; lap.Restart(); };
                    var sw = Stopwatch.StartNew(); lap.Restart();
                    Simulator.Step(w);
                    double t = sw.Elapsed.TotalMilliseconds; Simulator.Probe = null;
                    all.Add(t);
                    foreach (var kv in parts) { sums.TryGetValue(kv.Key, out double v); sums[kv.Key] = v + kv.Value; }
                    if (t > worst)
                    {
                        worst = t;
                        where = string.Join(", ", parts.OrderByDescending(kv => kv.Value).Take(3).Select(kv => kv.Key + F(kv.Value))) + "; collections " + (GC.CollectionCount(0) - gc) + "/" + (GC.CollectionCount(GC.MaxGeneration) - gc2);
                    }
                }
                Console.WriteLine("seed " + w.Seed + " year " + mark + ": " + w.Chronicle.Count + " events, " + w.Characters.Count + " characters, " + w.Ideas.Count + " ideas; hash " + w.StateHash().ToString("x16"));
                all.Sort();
                Console.WriteLine("  season        median " + F(all[all.Count / 2]) + " ms, 95% " + F(all[(int)(0.95 * all.Count)]) + ", worst " + F(worst) + " (" + where + ")");
                Console.WriteLine("                by part, ms a year: " + string.Join(", ", sums.OrderByDescending(kv => kv.Value).Take(6).Select(kv => kv.Key + F(kv.Value / 20))));
                void Time(string name, Action a)
                {
                    var t = new List<double>();
                    for (int k = 0; k < 5; k++) { var sw = Stopwatch.StartNew(); a(); t.Add(sw.Elapsed.TotalMilliseconds); }
                    double once = t[0]; t.Sort();
                    Console.WriteLine("  " + name.PadRight(13) + " median " + F(t[2]) + " ms, worst " + F(t[4]) + ", first " + F(once));
                }
                CivSim.Core.Story.StoryIndex x = null; CivSim.Core.Save.Snapshot snap = null;
                Time("story index", () => x = new CivSim.Core.Story.StoryIndex(w));
                Time("timeline", () => CivSim.Core.Story.Timeline.Build(x, new CivSim.Core.Story.TimelineOptions { MaxEntries = 60 }));
                int town = w.Settlements.OrderByDescending(s => s.Population).First().Id;
                Time("town's", () => CivSim.Core.Story.Timeline.Build(x, new CivSim.Core.Story.TimelineOptions { Settlement = town, MaxEntries = 60 }));
                Time("state hash", () => w.StateHash());
                Time("snapshot", () => snap = CivSim.Core.Save.Snapshot.Take(w));
                var save = CivSim.Core.Save.SaveGame.Of(w, null, null, true, keeper.Taken);
                var write = Stopwatch.StartNew(); int chars = save.Write().Length;
                Console.WriteLine("  snapshots     " + save.Snapshots.Count + ", " + (save.Snapshots.Sum(s => (double)s.Data.Length) / 1048576).ToString("F1", CultureInfo.InvariantCulture) + " MB deflated (now " + (snap.RawBytes / 1048576.0).ToString("F1", CultureInfo.InvariantCulture)
                    + " raw, " + (snap.Data.Length / 1048576.0).ToString("F1", CultureInfo.InvariantCulture) + " deflated); save " + (chars / 1048576.0).ToString("F1", CultureInfo.InvariantCulture) + " MB; written in" + F(write.Elapsed.TotalMilliseconds) + " ms");
                // The dearest rewind: to the last season before the snapshot that ends the longest gap, latest of the equals.
                int to = 0, gap = -1;
                for (int k = 0; k < save.Snapshots.Count; k++)
                {
                    int end = k + 1 < save.Snapshots.Count ? save.Snapshots[k + 1].Season : w.Season, len = end - save.Snapshots[k].Season;
                    if (len >= gap && len > 0) { gap = len; to = end - 1; }
                }
                var back = Stopwatch.StartNew();
                var start = CivSim.Core.Save.Replay.Start(save, to); double restored = back.Elapsed.TotalMilliseconds; int from = start.Season;
                CivSim.Core.Save.Replay.To(save, to, start, Simulator.Step);
                Console.WriteLine("  rewind        to year " + World.YearOf(to) + ", " + (to - from) + " seasons past a snapshot:" + F(back.Elapsed.TotalMilliseconds) + " ms (" + F(restored).Trim() + " to restore it)");
            }
        }
        return 0;
    }

    /// <summary>What the viewer's new game does (ViewerApp.BuildGame), timed: World.Create, then the warm-up, for each
    /// seed; and from which seeds each scenario can start, so how many in a row a new game may have to build.</summary>
    static int Start(int seeds, int first)
    {
        const int warmup = 60, tries = 12;
        var create = new List<double>(); var warm = new List<double>();
        var ids = CivSim.Core.Player.Scenarios.All.Select(d => d.Id).ToArray();
        var can = ids.ToDictionary(id => id, id => new bool[seeds]);
        for (int i = 0; i < seeds; i++)
        {
            var p = new SimParams();
            var defs = DataCommands.Defs(p);
            var sw = Stopwatch.StartNew();
            var w = World.Create(defs, p, (ulong)(first + i));
            create.Add(sw.Elapsed.TotalMilliseconds); sw.Restart();
            Simulator.Run(w, 4 * warmup);
            warm.Add(sw.Elapsed.TotalMilliseconds);
            foreach (var id in ids) can[id][i] = CivSim.Core.Player.Scenarios.Available(w, id, out _);
        }
        void Row(string name, List<double> v)
        {
            int worst = v.IndexOf(v.Max()); var s = v.OrderBy(x => x).ToList();
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0,-22} median {1,6:F0} ms, 90% {2,6:F0} ms, worst {3,6:F0} ms (seed {4})", name, s[s.Count / 2], s[(int)(0.9 * (s.Count - 1))], v[worst], first + worst));
        }
        Row("World.Create", create);
        Row("60 warm-up years", warm);
        double one = create.Zip(warm, (a, b) => a + b).Average();
        Console.WriteLine("scenario   has a place   worlds built: mean, worst   (at most " + tries + ")");
        foreach (var id in ids)
        {
            double sum = 0; int worst = 0, n = 0;
            for (int i = 0; i + tries <= seeds; i++)
            {
                int k = 0; while (k < tries && !can[id][i + k]) k++;
                int built = Math.Min(tries, k + 1);
                sum += built; worst = Math.Max(worst, built); n++;
            }
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0,-10} {1,11:P0}   {2,18:F2}, {3,5}   {4,6:F1} s mean, {5:F1} s worst", id, (double)can[id].Count(x => x) / seeds, n > 0 ? sum / n : 0, worst, n > 0 ? sum / n * one / 1000 : 0, worst * one / 1000));
        }
        return 0;
    }

    static int Cohorts(World w, out double ideasPer)
    {
        int n = 0; long ideas = 0;
        foreach (var s in w.Settlements) foreach (var c in s.AllCohorts) { n++; ideas += c.Ideas.Count; }
        ideasPer = n > 0 ? (double)ideas / n : 0;
        return n;
    }

    static int Hashes()
    {
        var p = new SimParams { Settlements = 8, PopulationPerSettlement = 10_000 };
        var w = World.Create(DefaultDefs.Create(), p, 7, 3);
        Simulator.Run(w, 400);
        var gp = new SimParams { Settlements = 10, PopulationPerSettlement = 10_000, LandPerPerson = 0.6, PreventiveLow = 0.6, PreventiveHigh = 0.8,
                                 FactionStanding = 0.5, SplitStdRatio = 0.95, SplitCheckYears = 5 };
        var g = World.Create(DefaultDefs.Create(), gp, 11, 3);
        Simulator.Run(g, 400);
        Console.WriteLine("loop   " + w.StateHash().ToString("x16") + " (reference 37c64e3c06998bc0)");
        Console.WriteLine("groups " + g.StateHash().ToString("x16") + " (reference 42809229dbe85832)");
        return w.StateHash() == 0x37c64e3c06998bc0UL && g.StateHash() == 0x42809229dbe85832UL ? 0 : 1;
    }

    static int Int(Dictionary<string, string> o, string k, int def) { return o.TryGetValue(k, out var v) ? int.Parse(v, CultureInfo.InvariantCulture) : def; }
}
