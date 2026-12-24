using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using CivSim.Core.Save;
using CivSim.Core.Simulation;

/// <summary>
/// Saves on the command line (M14, DESIGN 6.25; snapshots M16, 6.27):
///   civsim run ... --save file [--snapshots K]   write a save of the world at the end (with a snapshot there, and
///                                                one every K years for rewinding: the run is replayed once for them)
///   civsim load <file> [--years Y] [--save file] [--snapshots K] [--replay full]
///                                                load a save (from its latest snapshot, or replaying every season with
///                                                --replay full), go on Y years (a snapshot every K years), save again
///   civsim rewind <file> --year Y --out file [--replay full]
///                                                cut a save at the start of year Y (from the nearest earlier snapshot)
/// </summary>
public static class SaveCommands
{
    public static bool TakesFile(string[] args)
    {
        return args.Length > 1 && (args[0] == "load" || args[0] == "rewind") && !args[1].StartsWith("--");
    }

    public static void Usage()
    {
        Console.WriteLine("civsim load <file> [--years Y] [--save file] [--snapshots K] [--replay full]");
        Console.WriteLine("                                               load a save (from its latest snapshot), go on Y years, save again");
        Console.WriteLine("civsim rewind <file> --year Y --out file [--replay full]   cut a save at the start of year Y");
        Console.WriteLine("  (civsim run ... --save file [--snapshots K] writes a save at the end, with a snapshot every K years)");
        Console.WriteLine("  --replay full: replay every season from the start, ignoring snapshots (checks this build's rules)");
    }

    /// <summary>Writes a save of the world with a snapshot at its season. Snapshots every K years for rewinding come
    /// from --snapshots K on the command line (the run is replayed once to take them), or `everyYears`.</summary>
    public static void Save(World w, string path, int everyYears = -1)
    {
        if (everyYears < 0) everyYears = CommandLineInt("--snapshots", 0);
        Save(w, path, everyYears, null);
    }

    static void Save(World w, string path, int everyYears, IEnumerable<Snapshot> earlier)
    {
        var sw = Stopwatch.StartNew();
        var g = SaveGame.Of(w, null, null, true, earlier);
        double take = sw.Elapsed.TotalMilliseconds;
        if (everyYears > 0) Replay.AddSnapshots(g, everyYears);
        var text = g.Write();
        File.WriteAllText(path, text);
        Console.WriteLine("Saved " + path + " (year " + w.Year + ", " + w.Player.Log.Count + " choices, hash " + w.StateHash().ToString("x16") + "; "
            + Describe(g) + ", " + Kb(text.Length) + " on disk; snapshot taken in " + take.ToString("F0") + " ms"
            + (everyYears > 0 ? ", the others in " + (sw.Elapsed.TotalMilliseconds - take).ToString("F0") + " ms" : "") + ")");
    }

    static string Describe(SaveGame g)
    {
        if (g.Snapshots.Count == 0) return "no snapshots";
        long raw = 0, packed = 0;
        foreach (var s in g.Snapshots) { raw += s.RawBytes; packed += s.Data.Length; }
        return g.Snapshots.Count + " snapshot" + (g.Snapshots.Count == 1 ? "" : "s") + " (years " + World.YearOf(g.Snapshots[0].Season)
            + (g.Snapshots.Count > 1 ? ".." + World.YearOf(g.Snapshots[g.Snapshots.Count - 1].Season) : "") + "; " + Kb(raw) + " raw, " + Kb(packed) + " deflated)";
    }

    static string Kb(long bytes) { return bytes >= 1 << 20 ? (bytes / 1048576.0).ToString("F1", CultureInfo.InvariantCulture) + " MB" : (bytes / 1024.0).ToString("F0", CultureInfo.InvariantCulture) + " KB"; }

    static int CommandLineInt(string flag, int def)
    {
        var a = Environment.GetCommandLineArgs();
        for (int i = 0; i + 1 < a.Length; i++) if (a[i] == flag && int.TryParse(a[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) return v;
        return def;
    }

    /// <summary>Where a load or rewind to `season` starts: the snapshot's year, or "the start", and why one was passed over.</summary>
    static string From(SaveGame g, int season, bool snapshots, out World start, out double ms)
    {
        var sw = Stopwatch.StartNew();
        start = Replay.Start(g, season, snapshots, out string refused, out Snapshot used);
        ms = sw.Elapsed.TotalMilliseconds;
        string from = used != null ? "restored the snapshot at year " + start.Year + " (season " + start.Season + ") in " + ms.ToString("F0") + " ms"
            : "built a new world in " + ms.ToString("F0") + " ms";
        if (refused != null) from += "; passed over " + refused;
        return from;
    }

    public static int Run(string command, string file, Dictionary<string, string> o)
    {
        if (file == null) { Console.Error.WriteLine(command + " needs a save file"); return 2; }
        var total = Stopwatch.StartNew();
        var g = SaveGame.Parse(File.ReadAllText(file));
        double parse = total.Elapsed.TotalMilliseconds;
        bool snapshots = !(o.TryGetValue("replay", out var rp) && rp == "full");
        Console.WriteLine("Read " + file + " (version " + g.Version + ", " + Describe(g) + ") in " + parse.ToString("F0") + " ms");
        switch (command)
        {
            case "load":
            {
                var from = From(g, g.Season, snapshots, out var w, out _);
                int seasons = g.Season - w.Season;
                var sw = Stopwatch.StartNew();
                Replay.To(g, g.Season, w, Simulator.Step);
                if (g.Hash != 0 && w.Season == g.Season && w.StateHash() != g.Hash) { Console.Error.WriteLine("the save does not replay to the same world (another build or data pack?)"); return 1; }
                Console.WriteLine("Loaded " + file + ": seed " + g.Seed + ", year " + w.Year + ", " + g.Log.Count + " choices; " + from + ", then replayed " + seasons + " seasons in "
                    + sw.Elapsed.TotalMilliseconds.ToString("F0") + " ms; hash " + w.StateHash().ToString("x16") + " (matches the save); " + total.Elapsed.TotalMilliseconds.ToString("F0") + " ms in all");
                int years = o.TryGetValue("years", out var y) ? int.Parse(y, CultureInfo.InvariantCulture) : 0;
                int every = o.TryGetValue("snapshots", out var k) ? int.Parse(k, CultureInfo.InvariantCulture) : 0;
                var keeper = new SnapshotKeeper(every) { Thinning = false }; // as many as asked for
                if (years > 0)
                {
                    for (int i = 0; i < 4 * years; i++) { keeper.Step(w); Simulator.Step(w); }
                    Console.WriteLine("Ran on " + years + " years to year " + w.Year + ", hash " + w.StateHash().ToString("x16") + (every > 0 ? " (" + keeper.Taken.Count + " snapshots taken)" : ""));
                }
                if (o.TryGetValue("save", out var outPath))
                {
                    var earlier = new List<Snapshot>(g.Snapshots);
                    earlier.AddRange(keeper.Taken);
                    Save(w, outPath, 0, earlier);
                }
                return 0;
            }
            case "rewind":
            {
                if (!o.TryGetValue("year", out var ys) || !o.TryGetValue("out", out var outPath)) { Console.Error.WriteLine("rewind needs --year and --out"); return 2; }
                int year = int.Parse(ys, CultureInfo.InvariantCulture);
                int season = Math.Min(4 * year, g.Season);
                var from = From(g, season, snapshots, out var w, out _);
                int seasons = season - w.Season;
                var sw = Stopwatch.StartNew();
                Replay.To(g, season, w, Simulator.Step);
                double replay = sw.Elapsed.TotalMilliseconds;
                var cut = SaveGame.Of(w, g.Data, g.Name, true, g.Snapshots);
                File.WriteAllText(outPath, cut.Write());
                Console.WriteLine("Rewound " + file + " to year " + w.Year + ": " + from + ", then replayed " + seasons + " seasons in " + replay.ToString("F0") + " ms; "
                    + cut.Log.Count + " of " + g.Log.Count + " choices kept, " + Describe(cut) + "; wrote " + outPath + "; " + total.Elapsed.TotalMilliseconds.ToString("F0") + " ms in all");
                return 0;
            }
        }
        return 2;
    }
}
