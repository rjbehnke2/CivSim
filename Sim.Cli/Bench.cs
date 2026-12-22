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
        var o = new Dictionary<string, string>();
        for (int a = 1; a + 1 < args.Length; a += 2) o[args[a].TrimStart('-')] = args[a + 1];
        DataCommands.Use(o);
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
        var w = World.Create(DefaultDefs.Create(), p, 7);
        Simulator.Run(w, 400);
        var gp = new SimParams { Settlements = 10, PopulationPerSettlement = 10_000, LandPerPerson = 0.6, PreventiveLow = 0.6, PreventiveHigh = 0.8,
                                 FactionStanding = 0.5, SplitStdRatio = 0.95, SplitCheckYears = 5 };
        var g = World.Create(DefaultDefs.Create(), gp, 11);
        Simulator.Run(g, 400);
        Console.WriteLine("loop   " + w.StateHash().ToString("x16") + " (reference 37c64e3c06998bc0)");
        Console.WriteLine("groups " + g.StateHash().ToString("x16") + " (reference 42809229dbe85832)");
        return w.StateHash() == 0x37c64e3c06998bc0UL && g.StateHash() == 0x42809229dbe85832UL ? 0 : 1;
    }

    static int Int(Dictionary<string, string> o, string k, int def) { return o.TryGetValue(k, out var v) ? int.Parse(v, CultureInfo.InvariantCulture) : def; }
}
