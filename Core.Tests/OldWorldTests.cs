using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CivSim.Core.Rng;
using CivSim.Core.Save;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using WorldSnapshot = CivSim.Core.Save.Snapshot;

// DESIGN 6.37: what a viewer does between frames must not grow into a stall as a world ages, and doing it faster must
// not change it. Costs are counted (candidates looked at, bytes allocated) rather than timed: a busy machine can't fail them.
public static partial class Program
{
    static void OldWorldTests()
    {
        Run("Old worlds: the timeline picks what looking through everything for each pick would", Test_TimelinePicks);
        Run("Old worlds: a timeline looks at each event a few times, not once per entry", Test_TimelineCost);
        Run("Old worlds: a snapshot allocates little more than its size", Test_SnapshotCost);
        Run("Old worlds: a snapshot can be taken on a worker while the world is read", Test_SnapshotOnWorker);
        Run("Old worlds: rewind snapshots thin out as they age", Test_SnapshotThinning);
        Run("Old worlds: rewinding into a thinned stretch gives the world a full replay gives", Test_ThinnedRewind);
    }

    /// <summary>A 40-year world given a chronicle of `events` more over 1,000 years. Many score alike, so ties count.</summary>
    static World ManyEvents(ulong seed, int events)
    {
        var w = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), new SimParams { Settlements = 12 }, seed);
        Simulator.Run(w, 4 * 40);
        var types = new[] { WorldEventType.Famine, WorldEventType.Raid, WorldEventType.Migration, WorldEventType.Pandemic, WorldEventType.Law, WorldEventType.Conquest, WorldEventType.Coup, WorldEventType.Split };
        var rng = new Pcg32(seed);
        int from = w.Season;
        for (int i = 0; i < events; i++)
        {
            w.Season = from + (int)((4000L - from) * i / events);
            var e = w.NewEvent(types[rng.NextInt(types.Length)], w.Settlements[rng.NextInt(w.Settlements.Count)], rng.NextInt(5) / 4.0);
            e.Deaths = 100 * rng.NextInt(6);
        }
        w.Season = 4000;
        return w;
    }

    /// <summary>The picks as they were made before 6.37, the reference: every candidate looked at for every pick.</summary>
    static List<List<ulong>> SlowPicks(World w, TimelineOptions o, List<TimelineSection> sections)
    {
        var x = new StoryIndex(w);
        var cand = new List<(WorldEvent e, double score, int sec)>();
        foreach (var e in w.Chronicle)
        {
            int year = World.YearOf(e.Season);
            int sec = sections.FindIndex(s => year >= s.FromYear && year <= s.ToYear);
            if (sec < 0 || !Timeline.InScope(e, o.Settlement) || (o.Settlement > 0 && e.Type == WorldEventType.Pandemic)) continue;
            double score = Timeline.Significance(x, e);
            if (score > 0) cand.Add((e, score, sec));
        }
        int budget = Math.Max(1, o.MaxEntries), cap = Math.Max(3, (int)Math.Ceiling(2.0 * budget / sections.Count)), picked = 0;
        var taken = new bool[cand.Count]; var perSection = new int[sections.Count]; var same = new Dictionary<(int, WorldEventType), int>();
        void Take(int i)
        {
            taken[i] = true; picked++; perSection[cand[i].sec]++;
            same.TryGetValue((cand[i].sec, cand[i].e.Type), out int k); same[(cand[i].sec, cand[i].e.Type)] = k + 1;
        }
        for (int sec = 0; sec < sections.Count && picked < budget; sec++)
        {
            int best = -1;
            for (int i = 0; i < cand.Count; i++)
                if (cand[i].sec == sec && (best < 0 || cand[i].score > cand[best].score || (cand[i].score == cand[best].score && cand[i].e.Id < cand[best].e.Id))) best = i;
            if (best >= 0) Take(best);
        }
        while (picked < budget)
        {
            int best = -1; double top = 0;
            for (int i = 0; i < cand.Count; i++)
            {
                if (taken[i] || perSection[cand[i].sec] >= cap) continue;
                same.TryGetValue((cand[i].sec, cand[i].e.Type), out int k);
                double s = cand[i].score * Math.Pow(0.6, k);
                if (best < 0 || s > top || (s == top && cand[i].e.Id < cand[best].e.Id)) { best = i; top = s; }
            }
            if (best < 0) break;
            Take(best);
        }
        var lists = sections.Select(_ => new List<ulong>()).ToList();
        for (int i = 0; i < cand.Count; i++) if (taken[i]) lists[cand[i].sec].Add(cand[i].e.Id);
        return lists;
    }

    static void Test_TimelinePicks()
    {
        var played = PlayedWorld(1701, 160);
        var made = ManyEvents(1702, 3000);
        int same = 0, all = 0, entries = 0;
        foreach (var w in new[] { played, made })
            foreach (int town in new[] { 0, 1 })
                foreach (int most in new[] { 1, 7, 60, 400 })
                    foreach (int bucket in new[] { 0, 1, 10, 100 })
                    {
                        var o = new TimelineOptions { Settlement = town, MaxEntries = most, BucketYears = bucket };
                        var t = Timeline.Build(w, o);
                        var slow = SlowPicks(w, o, t);
                        all++; entries += t.Sum(s => s.Entries.Count);
                        // Entries are in the order of season, then id.
                        if (t.Select((s, i) => s.Entries.Select(e => e.Event.Id).SequenceEqual(slow[i].OrderBy(id => w.Chronicle.First(e => e.Id == id).Season).ThenBy(id => id))).All(b => b)) same++;
                        else Console.WriteLine("  differs: town " + town + ", " + most + " entries, " + bucket + " years a section");
                    }
        Check(same == all && entries > 1000, same + " of " + all + " timelines pick the same events in the same order (" + entries + " entries)");
    }

    static void Test_TimelineCost()
    {
        var w = ManyEvents(1703, 40000);
        Timeline.Looked = 0;
        var t = Timeline.Build(w, new TimelineOptions { MaxEntries = 60 });
        double each = (double)Timeline.Looked / w.Chronicle.Count;
        Check(t.Sum(s => s.Entries.Count) == 60 && Timeline.Looked > 0 && each < 5, "60 entries of " + w.Chronicle.Count + " events: each looked at " + each.ToString("F1") + " times on average");
    }

    static void Test_SnapshotCost()
    {
        var w = ManyEvents(1704, 20000);
        WorldSnapshot.Take(w); // compiles, and learns the size
        long before = GC.GetAllocatedBytesForCurrentThread();
        var s = WorldSnapshot.Take(w);
        double times = (double)(GC.GetAllocatedBytesForCurrentThread() - before) / s.RawBytes;
        Check(times > 1 && times < 6, "a snapshot of " + s.RawBytes + " bytes allocates " + times.ToString("F1") + " times that");
        Check(WorldSnapshot.Take(w, false).Data.SequenceEqual(s.Data), "and is byte for byte what reflection writes");
    }

    static void Test_SnapshotOnWorker()
    {
        var w = PlayedWorld(1705, 60);
        var alone = WorldSnapshot.Take(w).Data;
        string told = Timeline.Render(w, new TimelineOptions());
        ulong hash = w.StateHash();
        bool same = true;
        for (int i = 0; i < 5; i++)
        {
            var worker = Task.Run(() => WorldSnapshot.Take(w));
            do same &= w.StateHash() == hash && Timeline.Render(w, new TimelineOptions()) == told; while (!worker.IsCompleted);
            same &= worker.Result.Data.SequenceEqual(alone);
        }
        Check(same, "five snapshots taken on a worker, the story told meanwhile, are the same bytes");
    }

    static void Test_SnapshotThinning()
    {
        // A keeper's list over 1,000 years, one every 20, thinned as it goes and all at once.
        var going = new List<WorldSnapshot>(); var full = new List<WorldSnapshot>();
        bool same = true, gaps = true; int most = 0;
        for (int year = 0; year <= 1000; year += 20)
        {
            going.Add(new WorldSnapshot { Season = 4 * year }); full.Add(new WorldSnapshot { Season = 4 * year });
            SnapshotKeeper.Thin(going, 4 * year, 20);
            var once = new List<WorldSnapshot>(full); SnapshotKeeper.Thin(once, 4 * year, 20);
            same &= once.Select(s => s.Season).SequenceEqual(going.Select(s => s.Season));
            most = Math.Max(most, going.Count);
            for (int i = 1; i < going.Count; i++)
            {
                int age = year - going[i - 1].Season / 4, gap = (going[i].Season - going[i - 1].Season) / 4;
                if (gap > (age <= 100 ? 20 : age <= 300 ? 40 : 80)) gaps = false;
            }
            gaps &= going[0].Season == 0 && going[going.Count - 1].Season == 4 * year;
        }
        Check(same, "thinning as time goes by and all at once keep the same snapshots");
        Check(gaps, "gaps are at most 20 years in the last 100, 40 in the last 300 and 80 before; the first and last stay");
        Check(most <= 20 && going.Count >= 15, "a 1,000-year game holds " + going.Count + " snapshots (at most " + most + " on the way) of " + full.Count);
        // Others in between (a loaded save's own) go the same way.
        var odd = new List<WorldSnapshot>(); for (int s = 3; s < 4000; s += 7) odd.Add(new WorldSnapshot { Season = s });
        SnapshotKeeper.Thin(odd, 4000, 20); int n = odd.Count; SnapshotKeeper.Thin(odd, 4000, 20);
        Check(odd.Count == n && odd[0].Season == 3 && odd.Count(s => s.Season < 4000 - 1200) <= 9, "snapshots at odd seasons are thinned too, once and for all (" + n + ")");
    }

    static void Test_ThinnedRewind()
    {
        var w = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), new SimParams { Settlements = 12 }, 1706);
        var keeper = new SnapshotKeeper(2); // 60 years of these are as 600 of the viewer's
        while (w.Year < 60) { keeper.Step(w); Simulator.Step(w); }
        var g = SaveGame.Parse(SaveGame.Of(w, null, null, true, keeper.Taken).Write());
        Check(g.Snapshots.Count < 20 && g.Snapshots.Zip(g.Snapshots.Skip(1), (a, b) => b.Season - a.Season).Max() == 4 * 8, "the save holds " + g.Snapshots.Count + " snapshots, up to 8 years apart");
        bool same = true; int longest = 0;
        for (int season = 5; season <= g.Season; season += 23)
        {
            longest = Math.Max(longest, season - g.Nearest(season).Season);
            same &= SnapSameBytes(Replay.To(g, season), Replay.To(g, season, false));
        }
        Check(same && longest > 16 && longest < 32, "rewinding all over it gives every field a full replay gives (up to " + longest + " seasons replayed)");
        // Playing on from a rewind: the later ones go, and new ones are taken.
        var back = Replay.To(g, 4 * 30 + 1); keeper.Cut(back.Season);
        while (back.Year < 60) { keeper.Step(back); Simulator.Step(back); }
        Check(back.StateHash() == w.StateHash() && SaveGame.Of(back, null, null, true, keeper.Taken).Snapshots.Select(s => s.Season).SequenceEqual(g.Snapshots.Select(s => s.Season)), "and playing on from one takes the later snapshots again");
    }
}
