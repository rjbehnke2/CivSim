using System;
using System.Collections.Generic;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

// Storytelling layer (DESIGN 7, Phase 3): names, why-explanations, biographies and timelines. All read-only.
public static partial class Program
{
    static void StoryTests()
    {
        Run("Story: names are deterministic and mostly distinct", Test_StoryNames);
        Run("Story: explanations cover every direct cause and stay bounded on deep and cyclic graphs", Test_StoryExplain);
        Run("Story: timelines are bounded and sorted", Test_StoryTimeline);
        Run("Story: every character's biography and every event's explanation in a 150-year world", Test_StoryBiographies);
        Run("Story: telling the story leaves the world unchanged", Test_StoryReadOnly);
    }

    static World _storyWorld;

    /// <summary>A default-size 150-year world with ideas, movements and heirs (shared by the story tests, which only read it).</summary>
    static World StoryWorld()
    {
        if (_storyWorld != null) return _storyWorld;
        _storyWorld = World.Create(CivSim.Core.Definitions.DefaultDefs.Create(), new SimParams { IdeaFoundRate = 0.05 }, 41);
        Simulator.Run(_storyWorld, 4 * 150);
        return _storyWorld;
    }

    /// <summary>A tiny world with no prehistory and an empty chronicle, for hand-built event graphs.</summary>
    static World SyntheticStoryWorld()
    {
        var w = SmallWorld(3, 2, p => { p.BurnInYears = 0; });
        w.Chronicle.Clear();
        w.Season = 4 * 300;
        return w;
    }

    static WorldEvent AddEvent(World w, WorldEventType type, int season, int settlement = 1, params ulong[] causes)
    {
        var e = new WorldEvent { Id = w.NextEventId++, Type = type, Season = season, EndSeason = season, Settlement = settlement, Severity = 0.5 };
        e.Causes.AddRange(causes);
        w.Chronicle.Add(e);
        return e;
    }

    static bool HasId(string text, ulong id) { return text.Contains("#" + id + "\n") || text.Contains("#" + id + " "); }

    static void Test_StoryNames()
    {
        Check(Names.Place(7, 12) == Names.Place(7, 12) && Names.Person(7, 40) == Names.Person(7, 40) && Names.Family(7, 3) == Names.Family(7, 3),
            "same seed and id, same name");
        var places = new HashSet<string>(); var families = new HashSet<string>(); var bands = new HashSet<string>(); var people = new HashSet<string>();
        bool wellFormed = true;
        for (int i = 1; i <= 500; i++)
        {
            string p = Names.Place(7, i);
            places.Add(p);
            wellFormed &= p.Length >= 3 && char.IsUpper(p[0]);
        }
        for (int i = 1; i <= 200; i++) families.Add(Names.Family(7, i));
        for (int i = 0; i < 20; i++) bands.Add(Names.Band(7, i));
        for (int i = 1; i <= 300; i++) { string n = Names.Person(7, i); people.Add(n); wellFormed &= n.Length >= 2 && char.IsUpper(n[0]); }
        Console.WriteLine("  e.g. " + Names.Person(7, 1) + ", " + Names.Person(7, 2) + ", " + Names.Person(7, 3) + "; " + Names.Place(7, 1) + ", " + Names.Place(7, 2)
            + "; the house of " + Names.Family(7, 1) + "; the " + Names.Band(7, 0) + ". Distinct: places " + places.Count + "/500, people " + people.Count + "/300");
        Check(wellFormed, "names are capitalized and not too short");
        Check(places.Count == 500, "the first 500 settlements have distinct names");
        Check(families.Count == 200, "the first 200 houses have distinct names");
        Check(bands.Count == 20, "the raider bands have distinct names");
        Check(people.Count >= 255, "given names are mostly distinct (" + people.Count + " of 300)");
        int differ = 0;
        for (int i = 1; i <= 100; i++) if (Names.Place(7, i) != Names.Place(8, i)) differ++;
        Check(differ >= 90, "another seed names the world differently (" + differ + " of 100)");

        var w = StoryWorld();
        var full = new HashSet<string>();
        foreach (var c in w.Characters) full.Add(Names.Character(w, c.Id));
        Check(w.Characters.Count > 0 && full.Count >= 0.95 * w.Characters.Count, "characters' full names are distinct (" + full.Count + " of " + w.Characters.Count + ")");
        Check(Names.Settlement(w, 0) == "the world" && Names.Settlement(w, 3) == Names.Place(w.Seed, 3), "settlement helper");
        Check(Names.Raiders(w, w.Params.RaiderPartyBase + 2) == "the " + Names.Band(w.Seed, 2), "raider helper");
        Check(Names.Season(4 * 112 + 1) == "summer of year 112", "season text");
    }

    static void Test_StoryExplain()
    {
        // Every kind of event can be told, with and without a (missing) character.
        var w = SyntheticStoryWorld();
        bool told = true;
        foreach (WorldEventType t in Enum.GetValues(typeof(WorldEventType)))
        {
            var e = AddEvent(w, t, 40, t == WorldEventType.Pandemic ? 0 : 1);
            e.Detail = "something 12 happened"; e.OtherParty = 2; e.Deaths = 5;
            var x0 = new StoryIndex(w);
            string a = EventText.Sentence(x0, e), b = EventText.Noun(x0, e);
            e.CharacterId = 999;
            string c = EventText.Sentence(new StoryIndex(w), e) + Explain.Why(w, e.Id);
            told &= a.Length > 5 && b.Length > 5 && c.Length > 5 && !c.Contains("System.");
        }
        Check(told, "every event type has a sentence, a noun phrase and an explanation");

        // Every direct cause is in the explanation, oldest first in the chain.
        w = SyntheticStoryWorld();
        var famine = AddEvent(w, WorldEventType.Famine, 400);
        var raid = AddEvent(w, WorldEventType.Raid, 401); raid.OtherParty = w.Params.RaiderPartyBase + 4; raid.Deaths = 120;
        var plague = AddEvent(w, WorldEventType.Plague, 402); plague.Deaths = 900;
        var older = AddEvent(w, WorldEventType.Raid, 380);
        famine.Causes.Add(older.Id);
        var direct = new List<WorldEvent> { famine, raid, plague };
        for (int i = 0; i < 6; i++) direct.Add(AddEvent(w, WorldEventType.Riot, 403 + i, 2));
        var causes = new List<ulong>();
        foreach (var d in direct) causes.Add(d.Id);
        var riot = AddEvent(w, WorldEventType.Riot, 410, 1, causes.ToArray());
        riot.Causes.Add(987654); // a cause no longer in the record
        var x = new StoryIndex(w);
        var graph = Explain.CauseGraph(x, riot.Id, maxBreadth: 2);
        int depth1 = 0;
        foreach (var n in graph) if (n.Depth == 1) depth1++;
        Check(depth1 == direct.Count, "all " + direct.Count + " direct causes are in the graph despite a breadth limit of 2 (got " + depth1 + ")");
        bool sorted = true;
        for (int i = 1; i < graph.Count; i++) sorted &= graph[i - 1].Event.Season <= graph[i].Event.Season;
        Check(sorted && graph[0].Event == older, "the graph is oldest first");
        string why = Explain.Why(x, riot.Id);
        bool all = true;
        foreach (var d in direct) all &= HasId(why, d.Id);
        Check(all && HasId(why, older.Id), "the explanation lists every direct cause and the cause behind the famine");
        Check(why.Contains(Names.Settlement(w, 1)) && why.Contains(Names.Raiders(w, raid.OtherParty)) && why.Contains("120 dead"), "it names places, raiders and deaths");
        Check(why.Contains("no longer in the record"), "a missing cause is mentioned, not fatal");
        Console.WriteLine("  " + why.Split('\n')[3]);

        // A deep chain: bounded depth and size, and fast.
        w = SyntheticStoryWorld();
        ulong prev = 0;
        for (int i = 0; i < 5000; i++) prev = (prev == 0 ? AddEvent(w, WorldEventType.Riot, i / 10) : AddEvent(w, WorldEventType.Riot, i / 10, 1, prev)).Id;
        x = new StoryIndex(w);
        graph = Explain.CauseGraph(x, prev);
        int maxDepth = 0;
        foreach (var n in graph) maxDepth = Math.Max(maxDepth, n.Depth);
        Check(graph.Count == Explain.DefaultDepth + 1 && maxDepth == Explain.DefaultDepth, "a 5,000-deep chain stops at the depth limit (" + graph.Count + " events)");
        Check(Explain.Why(x, prev).Length < 5000, "and its explanation is short");

        // A wide graph: every cause has many causes of its own.
        w = SyntheticStoryWorld();
        var wide = new List<ulong>();
        for (int i = 0; i < 5; i++)
        {
            var sub = new List<ulong>();
            for (int k = 0; k < 100; k++) sub.Add(AddEvent(w, WorldEventType.Raid, 10 + k).Id);
            wide.Add(AddEvent(w, WorldEventType.Famine, 200 + i, 1, sub.ToArray()).Id);
        }
        var top = AddEvent(w, WorldEventType.Riot, 300, 1, wide.ToArray());
        graph = Explain.CauseGraph(new StoryIndex(w), top.Id);
        Check(graph.Count <= Explain.DefaultNodes + 1, "a wide graph stays within the node limit (" + graph.Count + ")");

        // Cycles and self-causes terminate, each event once.
        w = SyntheticStoryWorld();
        var a1 = AddEvent(w, WorldEventType.Riot, 100);
        var b1 = AddEvent(w, WorldEventType.Riot, 101, 1, a1.Id);
        var c1 = AddEvent(w, WorldEventType.Riot, 102, 1, b1.Id);
        a1.Causes.Add(c1.Id); a1.Causes.Add(a1.Id); b1.Causes.Add(b1.Id);
        x = new StoryIndex(w);
        graph = Explain.CauseGraph(x, c1.Id);
        Check(graph.Count == 3, "a cycle is visited once (" + graph.Count + " events)");
        string cyc = Explain.Why(x, c1.Id);
        Check(HasId(cyc, a1.Id) && HasId(cyc, b1.Id), "and explained");
        Check(Explain.Why(x, 123456).Contains("no event"), "an unknown id is reported, not fatal");
    }

    static void Test_StoryTimeline()
    {
        var w = StoryWorld();
        var x = new StoryIndex(w);
        foreach (int max in new[] { 10, 40 })
        {
            var opt = new TimelineOptions { MaxEntries = max };
            var sections = Timeline.Build(x, opt);
            int n = 0; bool ordered = true, inRange = true;
            for (int s = 0; s < sections.Count; s++)
            {
                var sec = sections[s];
                if (s > 0) ordered &= sections[s - 1].ToYear < sec.FromYear;
                n += sec.Entries.Count;
                for (int i = 0; i < sec.Entries.Count; i++)
                {
                    int y = World.YearOf(sec.Entries[i].Event.Season);
                    inRange &= y >= sec.FromYear && y <= sec.ToYear;
                    if (i > 0) ordered &= sec.Entries[i - 1].Event.Season <= sec.Entries[i].Event.Season;
                }
            }
            Check(sections.Count == 15, "150 years in decades (" + sections.Count + " sections)");
            Check(n <= max && n >= Math.Min(max, 10), "at most " + max + " entries (" + n + ")");
            Check(ordered && inRange, "sections and entries are in order");
            string text = Timeline.Render(x, opt);
            Check(text.Split('\n').Length <= max + 2 * sections.Count + 6 && !text.Contains("System."), "the rendered page is bounded too");
        }
        bool settlementsOk = true;
        for (int s = 1; s <= w.Settlements.Count; s++)
        {
            var sections = Timeline.Build(x, new TimelineOptions { Settlement = s, MaxEntries = 20 });
            int n = 0;
            foreach (var sec in sections) { n += sec.Entries.Count; foreach (var e in sec.Entries) settlementsOk &= Timeline.InScope(e.Event, s); }
            settlementsOk &= n <= 20 && Timeline.Render(x, new TimelineOptions { Settlement = s, MaxEntries = 20 }).Contains(Names.Settlement(w, s));
        }
        Check(settlementsOk, "each settlement's timeline is bounded and only about that settlement");
        var century = Timeline.Build(x, new TimelineOptions { BucketYears = 100 });
        Check(century.Count == 2 && century[0].FromYear == 0 && century[1].FromYear == 100, "grouping by century");

        // 20,000 synthetic events over 300 years still give one page.
        var sw = SyntheticStoryWorld();
        for (int i = 0; i < 20000; i++)
        {
            var e = AddEvent(sw, (WorldEventType)(i % 4 == 0 ? (int)WorldEventType.Famine : (int)WorldEventType.Raid), (i * 7919) % (4 * 300), 1 + i % 2);
            e.Deaths = (i * 31) % 3000;
        }
        var big = Timeline.Build(sw, new TimelineOptions());
        int total = 0;
        foreach (var sec in big) total += sec.Entries.Count;
        Check(big.Count == 3 && total <= 60, "300 years and 20,000 events: 3 centuries, " + total + " entries");
    }

    static void Test_StoryBiographies()
    {
        var w = StoryWorld();
        var x = new StoryIndex(w);
        int ok = 0, heirs = 0, founders = 0;
        foreach (var c in w.Characters)
        {
            string bio = Biography.Of(x, c.Id);
            if (bio.Contains(Names.Character(w, c.Id)) && bio.Contains("Fate") && !bio.Contains("System.")) ok++;
            if (c.HeirOf >= 0 && bio.Contains("heir to")) heirs++;
            if (c.FoundedIdea >= 0 && bio.Contains(w.IdeaById(c.FoundedIdea).Name)) founders++;
        }
        int nHeirs = 0, nFounders = 0;
        foreach (var c in w.Characters) { if (c.HeirOf >= 0) nHeirs++; if (c.FoundedIdea >= 0) nFounders++; }
        Console.WriteLine("  " + w.Characters.Count + " biographies (" + nHeirs + " heirs, " + nFounders + " idea founders)");
        Check(w.Characters.Count > 0 && ok == w.Characters.Count, "every character has a biography with their name and fate (" + ok + " of " + w.Characters.Count + ")");
        Check(heirs == nHeirs && founders == nFounders, "heirs' houses and founders' ideas are told");
        Check(Biography.Of(x, 99999).Contains("no character"), "an unknown id is reported, not fatal");

        bool whyOk = true;
        foreach (var e in w.Chronicle)
        {
            string s = Explain.Why(x, e.Id);
            whyOk &= s.Length > 0 && !s.Contains("System.");
            foreach (var cid in e.Causes) if (x.Event(cid) != null) whyOk &= HasId(s, cid);
        }
        Check(whyOk, "every event in the world can be explained and its direct causes are listed (" + w.Chronicle.Count + " events)");
    }

    static void Test_StoryReadOnly()
    {
        var a = SmallWorld(23, 12, p => { p.IdeaFoundRate = 0.05; });
        var b = SmallWorld(23, 12, p => { p.IdeaFoundRate = 0.05; });
        Simulator.Run(a, 4 * 100); Simulator.Run(b, 4 * 100);
        ulong before = a.StateHash();
        int chronicle = a.Chronicle.Count;
        var x = new StoryIndex(a);
        foreach (var c in a.Characters) { Names.Character(a, c.Id); Biography.Of(x, c.Id); }
        foreach (var e in a.Chronicle) Explain.Why(x, e.Id);
        Timeline.Render(x, new TimelineOptions());
        for (int s = 1; s <= a.Settlements.Count; s++) Timeline.Render(a, new TimelineOptions { Settlement = s });
        Check(a.StateHash() == before && a.Chronicle.Count == chronicle, "the state hash is unchanged after telling every story");
        bool unnamed = true;
        foreach (var c in a.Characters) unnamed &= c.Name == null;
        Check(unnamed, "Character.Name is never written");
        Simulator.Run(a, 4 * 20); Simulator.Run(b, 4 * 20);
        Check(a.StateHash() == b.StateHash(), "and the world goes on exactly as one that was never told");
    }
}
