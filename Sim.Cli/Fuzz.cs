using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using CivSim.Core.Data;
using CivSim.Core.Save;

// civsim fuzz (DESIGN 6.36): random and adversarial games looking for hangs, crashes, broken worlds and slow steps.
//
//   civsim fuzz [--seeds N] [--first-seed N] [--years Y] [--minutes M] [--threads T] [--limit S] [--slow MS]
//               [--scenario id|free] [--settlements N] [--profile normal|rich] [--save file] [--data pack]
//               [--replay off] [--out dir]
//
// Each seed is one game (FuzzGame): what it does follows from the seed and the options alone, so a failure's command
// line plays it again. --minutes goes on to new seeds until the time is up (a soak). --save plays on from a save. A
// step longer than --limit seconds is a hang. Exits with 1 if any game failed.
public static class Fuzz
{
    public static int Run(string[] args)
    {
        var o = new Dictionary<string, string>();
        for (int a = 1; a < args.Length; a += 2)
        {
            if (!args[a].StartsWith("--") || a + 1 >= args.Length) { Console.Error.WriteLine("fuzz: --option value, not " + args[a]); return 2; }
            o[args[a].Substring(2)] = args[a + 1];
        }
        string S(string k) { return o.TryGetValue(k, out var v) ? v : null; }
        double D(string k, double def) { return S(k) != null ? double.Parse(S(k), CultureInfo.InvariantCulture) : def; }
        double minutes = D("minutes", 0), limit = D("limit", 60), slow = D("slow", 1000);
        int seeds = (int)D("seeds", minutes > 0 ? int.MaxValue : 20), years = (int)D("years", 200), threads = (int)D("threads", 1);
        ulong first = S("first-seed") != null ? ulong.Parse(S("first-seed"), CultureInfo.InvariantCulture) : 1;
        DataCommands.Use(o);
        SaveGame from = S("save") != null ? SaveGame.Parse(File.ReadAllText(S("save"))) : null;
        if (from?.Data != null) DataPack.Apply(from.Data);

        var clock = Stopwatch.StartNew();
        var gate = new object();
        var total = new SortedDictionary<string, FuzzGame.Timing>(StringComparer.Ordinal);
        int next = 0, games = 0, failed = 0, hung = 0; long seasons = 0, acted = 0, refused = 0, forecasts = 0, loads = 0, rewinds = 0;
        void Work()
        {
            while (true)
            {
                int i;
                lock (gate) { if (next >= seeds || hung >= threads || (minutes > 0 && clock.Elapsed.TotalMinutes >= minutes)) return; i = next++; }
                ulong seed = first + (ulong)i;
                var g = new FuzzGame(new FuzzOptions
                {
                    Seed = seed, Years = years, Scenario = S("scenario"), Settlements = (int)D("settlements", 0), Profile = S("profile"), Pack = from != null ? from.Data : DataPack.Current,
                    LimitSeconds = limit, From = from, Replay = S("replay") != "off",
                });
                var sw = Stopwatch.StartNew();
                bool ok = g.Run();
                lock (gate)
                {
                    games++; seasons += g.Seasons; acted += g.Acted; refused += g.Refused; forecasts += g.Forecasts; loads += g.Loads; rewinds += g.Rewinds;
                    if (g.Hung) hung++;
                    if (!g.Hung) // a hung game's thread may still be writing its own
                        foreach (var kv in g.Times)
                        {
                            if (!total.TryGetValue(kv.Key, out var t)) total[kv.Key] = t = new FuzzGame.Timing();
                            t.N += kv.Value.N; t.Total += kv.Value.Total;
                            if (kv.Value.Worst > t.Worst) { t.Worst = kv.Value.Worst; t.When = "seed " + seed + " " + kv.Value.When; }
                        }
                    Console.WriteLine((ok ? "ok    " : "FAIL  ") + g.Title + " | to year " + g.EndYear + ", " + g.Seasons + " seasons, " + g.Acted + " acts, " + g.Loads + " loads, " + g.Rewinds + " rewinds, save "
                        + (g.SaveBytes / 1048576.0).ToString("F1") + " MB, heap " + g.HeapBytes / 1048576 + " MB, " + sw.Elapsed.TotalSeconds.ToString("F0") + " s, hash " + g.Hash.ToString("x16"));
                    if (!g.Hung) foreach (var kv in g.Times.Where(x => x.Value.Worst > slow)) Console.WriteLine("      slow: " + kv.Key + " " + kv.Value.Worst.ToString("F0") + " ms at " + kv.Value.When);
                    if (!ok) { failed++; Report(g, seed, args, S("out")); }
                }
            }
        }
        var pool = new List<Thread>();
        for (int t = 0; t < Math.Max(1, threads); t++) { var th = new Thread(Work); th.Start(); pool.Add(th); }
        foreach (var th in pool) th.Join();

        Console.WriteLine();
        Console.WriteLine(games + " games, " + seasons.ToString("N0") + " seasons (" + (seasons / 4).ToString("N0") + " years), " + acted.ToString("N0") + " acts, " + refused.ToString("N0") + " refused, "
            + forecasts.ToString("N0") + " forecasts, " + loads + " loads, " + rewinds + " rewinds in " + clock.Elapsed.TotalMinutes.ToString("F1") + " minutes");
        Console.WriteLine("  step                   times    mean ms   worst ms  when");
        foreach (var kv in total) Console.WriteLine(string.Format("  {0,-18} {1,9:N0} {2,10:F2} {3,10:F1}  {4}", kv.Key, kv.Value.N, kv.Value.Total / kv.Value.N, kv.Value.Worst, kv.Value.When));
        Console.WriteLine(failed == 0 ? "No failures." : failed + " FAILED.");
        Console.Out.Flush();
        if (hung > 0) Environment.Exit(1); // a hung game's thread can't be stopped
        return failed == 0 ? 0 : 1;
    }

    private static void Report(FuzzGame g, ulong seed, string[] args, string dir)
    {
        var sb = new StringBuilder();
        sb.AppendLine(g.Failure);
        var again = new List<string> { "civsim", "fuzz", "--seeds", "1", "--first-seed", seed.ToString() };
        for (int a = 1; a + 1 < args.Length; a += 2) if (!new[] { "--seeds", "--first-seed", "--minutes", "--threads", "--out" }.Contains(args[a])) { again.Add(args[a]); again.Add(args[a + 1]); }
        sb.AppendLine("  again: " + string.Join(" ", again));
        List<string> log;
        lock (g.Actions) log = new List<string>(g.Actions);
        sb.AppendLine("  the last of " + log.Count + " actions" + (dir == null ? " (--out <dir> writes them all)" : "") + ":");
        foreach (var l in log.Skip(Math.Max(0, log.Count - 12))) sb.AppendLine("    " + l);
        Console.Write("      " + sb.ToString().Replace("\n", "\n      ").TrimEnd() + "\n");
        if (dir == null) return;
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "fuzz-" + seed + ".txt");
        File.WriteAllText(path, sb + "\nAll actions:\n" + string.Join("\n", log) + "\n");
        Console.WriteLine("      wrote " + path);
        if (g.LastSave != null) { File.WriteAllText(Path.Combine(dir, "fuzz-" + seed + "-before.json"), g.LastSave.Write()); }
    }

    public static void Usage()
    {
        Console.WriteLine("civsim fuzz   [--seeds N] [--first-seed N] [--years Y] [--minutes M] [--threads T] [--limit S] [--slow MS] [--scenario id|free]");
        Console.WriteLine("              [--settlements N] [--profile normal|rich] [--save file] [--data pack] [--replay off] [--out dir]");
        Console.WriteLine("                                               random and hostile games: hangs, crashes, broken worlds, slow steps");
    }
}
