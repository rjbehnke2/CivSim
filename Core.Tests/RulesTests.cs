using System;
using System.IO;
using System.Linq;
using CivSim.Core.Definitions;
using CivSim.Core.Save;
using CivSim.Core.Simulation;

// Games begun under older rules (World.Rules) stay the same worlds, whatever new rules do. Hashes and the save are from
// commit ba83b05, before rules 4: never record them anew. If one fails, a new rule or a changed SimParams default has
// reached old games.
public static partial class Program
{
    static void RulesTests()
    {
        Run("Rules: worlds under rules 3 are what they were", Test_OldRulesHashes);
        Run("Rules: a save from rules 3 opens from its snapshot, replays and plays on as it did", Test_OldRulesSave);
    }

    static void Test_OldRulesHashes()
    {
        foreach (var (seed, hash) in new[] { (1UL, 0x36746cf279948f8eUL), (42UL, 0xf0326b6a3f701a40UL) })
        {
            var w = World.Create(DefaultDefs.Create(), new SimParams(), seed, 3);
            Simulator.Run(w, 1200);
            Check(w.StateHash() == hash, "seed " + seed + " at year 300 (" + w.StateHash().ToString("x16") + ")");
        }
    }

    static string SavesFolder()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "Core.Tests", "Saves"))) return Path.Combine(d.FullName, "Core.Tests", "Saves");
        throw new DirectoryNotFoundException("Core.Tests/Saves");
    }

    static void Test_OldRulesSave()
    {
        const ulong at800 = 0x9798e2ec197e24b7UL, at1200 = 0x9fab2a28defa538aUL;
        var g = SaveGame.Parse(File.ReadAllText(Path.Combine(SavesFolder(), "v3.json")));
        Check(g.Version == 3 && g.Hash == at800 && g.Log.Count == 9, "the kept save is a version-3 game with choices in it");
        var w = Replay.Start(g, g.Season, true, out string refused, out var used);
        Check(refused == null && used != null && w.Season == 800 && w.StateHash() == at800, "its snapshot still opens, so loading is quick (" + (refused ?? "restored") + ")");
        Check(w.Rules == 3 && Replay.Load(g, true, false).StateHash() == at800, "a full replay gives the same world");
        Simulator.Run(w, 400);
        Check(w.StateHash() == at1200 && SaveGame.Of(w).Version == 3, "it plays on as it did, and stays a version-3 game (" + w.StateHash().ToString("x16") + ")");
        Check(SaveGame.Of(World.Create(DefaultDefs.Create(), new SimParams { Settlements = 4 }, 1)).Version == SaveGame.FormatVersion, "a new game has the new rules");
    }
}
