using System;
using System.Collections.Generic;
using System.IO;
using CivSim.Core.Save;
using CivSim.Core.Simulation;

/// <summary>
/// Replay saves on the command line (M14, DESIGN 6.25):
///   civsim run ... --save file        write a save of the world at the end
///   civsim load <file> [--years Y] [--save file]    replay a save (checking its hash), go on Y years, save again
///   civsim rewind <file> --year Y --out file       cut a save at the start of year Y (to branch from)
/// </summary>
public static class SaveCommands
{
    public static bool TakesFile(string[] args)
    {
        return args.Length > 1 && (args[0] == "load" || args[0] == "rewind") && !args[1].StartsWith("--");
    }

    public static void Usage()
    {
        Console.WriteLine("civsim load <file> [--years Y] [--save file]   replay a save, go on Y years, save again");
        Console.WriteLine("civsim rewind <file> --year Y --out file       cut a save at the start of year Y");
        Console.WriteLine("  (civsim run ... --save file writes a save at the end)");
    }

    public static void Save(World w, string path)
    {
        File.WriteAllText(path, SaveGame.Of(w).Write());
        Console.WriteLine("Saved " + path + " (year " + w.Year + ", " + w.Player.Log.Count + " choices, hash " + w.StateHash().ToString("x16") + ")");
    }

    public static int Run(string command, string file, Dictionary<string, string> o)
    {
        if (file == null) { Console.Error.WriteLine(command + " needs a save file"); return 2; }
        var g = SaveGame.Parse(File.ReadAllText(file));
        switch (command)
        {
            case "load":
            {
                var w = Replay.Load(g);
                Console.WriteLine("Loaded " + file + ": seed " + g.Seed + ", year " + w.Year + ", " + g.Log.Count + " choices; replayed to hash " + w.StateHash().ToString("x16") + " (matches the save)");
                int years = o.TryGetValue("years", out var y) ? int.Parse(y) : 0;
                if (years > 0) { Simulator.Run(w, 4 * years); Console.WriteLine("Ran on " + years + " years to year " + w.Year + ", hash " + w.StateHash().ToString("x16")); }
                if (o.TryGetValue("save", out var outPath)) Save(w, outPath);
                return 0;
            }
            case "rewind":
            {
                if (!o.TryGetValue("year", out var ys) || !o.TryGetValue("out", out var outPath)) { Console.Error.WriteLine("rewind needs --year and --out"); return 2; }
                int year = int.Parse(ys);
                var cut = Replay.Rewind(g, 4 * year);
                File.WriteAllText(outPath, cut.Write());
                Console.WriteLine("Rewound " + file + " to year " + year + ": " + cut.Log.Count + " of " + g.Log.Count + " choices kept; wrote " + outPath);
                return 0;
            }
        }
        return 2;
    }
}
