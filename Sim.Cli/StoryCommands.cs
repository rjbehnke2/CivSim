using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CivSim.Core.Definitions;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

// The storytelling commands (DESIGN 7, Phase 3). Each runs the world, then tells part of its story:
//
//   civsim why <eventId>        [--seed N] [--years Y] [--settlements S]
//   civsim bio [characterId]    [--seed N] [--years Y] [--settlements S]   (no id: list the most notable people)
//   civsim timeline             [--seed N] [--years Y] [--settlements S] [--settlement N|name] [--by decade|century|years]
//                               [--entries K] [--from Y] [--to Y]
public static class StoryCommands
{
    /// <summary>True when the command takes a positional id (why 3071, bio 12) that the option parser must skip.</summary>
    public static bool TakesId(string[] args)
    {
        return args.Length > 1 && (args[0] == "why" || args[0] == "bio") && !args[1].StartsWith("--");
    }

    public static void Usage()
    {
        Console.WriteLine("civsim why <eventId>     [--seed N] [--years Y] [--settlements S]");
        Console.WriteLine("civsim bio [characterId] [--seed N] [--years Y] [--settlements S]");
        Console.WriteLine("civsim timeline [--seed N] [--years Y] [--settlement N|name] [--by decade|century|years] [--entries K] [--from Y] [--to Y]");
    }

    public static int Run(string command, string id, Dictionary<string, string> o)
    {
        ulong seed = (ulong)Int(o, "seed", 1);
        int years = Int(o, "years", 300), settlements = Int(o, "settlements", 50);
        var w = World.Create(DefaultDefs.Create(), new SimParams { Settlements = settlements }, seed);
        Simulator.Run(w, 4 * years);
        var x = new StoryIndex(w);
        switch (command)
        {
            case "why":
                if (id == null) { Console.Error.WriteLine("Which event? Usage: civsim why <eventId>. Find ids with civsim timeline."); return 2; }
                Console.Write(Explain.Why(x, ulong.Parse(id, CultureInfo.InvariantCulture)));
                return 0;
            case "bio":
                if (id == null) return ListPeople(x);
                Console.Write(Biography.Of(x, int.Parse(id, CultureInfo.InvariantCulture)));
                return 0;
            default:
                var opt = new TimelineOptions
                {
                    Settlement = SettlementId(w, o.TryGetValue("settlement", out var s) ? s : null),
                    MaxEntries = Int(o, "entries", 60),
                    FromYear = Int(o, "from", 0),
                    ToYear = Int(o, "to", int.MaxValue),
                };
                if (opt.Settlement < 0) { Console.Error.WriteLine("No settlement called " + s + "."); return 2; }
                if (o.TryGetValue("by", out var by)) opt.BucketYears = by == "decade" ? 10 : by == "century" ? 100 : int.Parse(by, CultureInfo.InvariantCulture);
                Console.Write(Timeline.Render(x, opt));
                return 0;
        }
    }

    /// <summary>The people with the most to tell: riots led, peak following, ideas founded, heirs.</summary>
    static int ListPeople(StoryIndex x)
    {
        var w = x.World;
        double Score(CivSim.Core.Characters.Character c) => c.RiotsLed + 3 * c.PeakStanding + (c.FoundedIdea >= 0 ? 3 : 0) + (c.HeirOf >= 0 ? 1 : 0) + 0.2 * c.Biography.Count;
        var top = w.Characters.OrderByDescending(Score).ThenBy(c => c.Id).Take(15).ToList();
        Console.WriteLine(w.Characters.Count + " notable people in " + w.Year + " years. The most storied (civsim bio <id> for a life story):");
        foreach (var c in top)
        {
            string fate = Explain.FateOf(x, c);
            Console.WriteLine("  #" + c.Id.ToString().PadRight(5) + Names.Character(w, c.Id).PadRight(26) + " rose year " + World.YearOf(c.RoseSeason).ToString().PadRight(4)
                + " led " + c.RiotsLed + (c.RiotsLed == 1 ? " riot" : " riots") + (c.FoundedIdea >= 0 ? ", founded " + w.IdeaById(c.FoundedIdea).Name : "")
                + (fate != null ? "; " + fate : "; still leading"));
        }
        return 0;
    }

    static int SettlementId(World w, string s)
    {
        if (s == null) return 0;
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) return id >= 1 && id <= w.Settlements.Count ? id : -1;
        for (int i = 1; i <= w.Settlements.Count; i++) if (string.Equals(Names.Settlement(w, i), s, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    static int Int(Dictionary<string, string> o, string k, int def) { return o.TryGetValue(k, out var v) ? int.Parse(v, CultureInfo.InvariantCulture) : def; }
}
