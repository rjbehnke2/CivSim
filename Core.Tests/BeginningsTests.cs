using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Core.Definitions;
using CivSim.Core.Player;
using CivSim.Core.Save;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

// The realism report's R5 (the reasons behind events), B2 (false shortages) and R6 (worlds that do not begin blank).
public static partial class Program
{
    static void BeginningsTests()
    {
        Run("Reasons: wars, breakaways, joinings and famines keep what the rules weighed", Test_ReasonsKept);
        Run("Reasons: nothing is weighed that was not there", Test_ReasonsTrue);
        Run("Reasons: an ambition's end never cites its own beginning", Test_ReasonsNoCircle);
        Run("Reasons: old games tell what can be told, and record nothing new", Test_ReasonsOldGames);
        Run("Shortages: only of what a town already wanted", Test_ShortagesWanted);
        Run("Beginnings: a few towns know, believe and rule; most are free and unlearned", Test_BeginningsWorld);
        Run("Beginnings: told as old, not as news", Test_BeginningsOld);
        Run("Beginnings: worlds of one to a few towns work", Test_BeginningsSmall);
        Run("Beginnings: every goal can start at year 60, and none is decided at once", Test_BeginningsGoals);
    }

    static World Lived(ulong seed, int years, int rules = World.CurrentRules)
    {
        var w = World.Create(DefaultDefs.Create(), new SimParams(), seed, rules);
        Simulator.Run(w, 4 * years);
        return w;
    }

    static readonly Lazy<World[]> LivedWorlds = new Lazy<World[]>(() => new[] { Lived(1, 200), Lived(2, 200), Lived(3, 200) });

    static bool HasReasons(WorldEvent e)
    {
        return e.Season >= 0 && (e.Type == WorldEventType.WarDeclared || e.Type == WorldEventType.Secession || e.Type == WorldEventType.PolityJoined || e.Type == WorldEventType.Famine);
    }

    static string WhyLine(StoryIndex x, WorldEvent e) { return Explain.Why(x, e.Id).Split('\n').First(l => l.StartsWith("Why:")); }

    static void Test_ReasonsKept()
    {
        var count = new Dictionary<WorldEventType, (int all, int told)>();
        bool said = true, silent = false;
        foreach (var w in LivedWorlds.Value)
        {
            var x = new StoryIndex(w);
            foreach (var e in w.Chronicle.Where(HasReasons))
            {
                string reasons = Reasons.Of(x, e, out bool known);
                count.TryGetValue(e.Type, out var c);
                count[e.Type] = (c.all + 1, c.told + (known ? 1 : 0));
                string why = Explain.Why(x, e.Id);
                if (reasons != null && !why.Contains(reasons)) said = false;
                if (why.Contains("records no cause for it")) silent = true;
            }
        }
        Check(count.Count == 4 && count.All(c => c.Value.all >= 10), "the worlds have some of each");
        foreach (var c in count.OrderBy(c => c.Key))
            Check(c.Value.told >= (c.Key == WorldEventType.PolityJoined ? 0.5 : 0.85) * c.Value.all, c.Key + ": " + c.Value.told + " of " + c.Value.all + " have a reason that was weighed");
        Check(said && !silent, "'Why?' tells them, and never says that no cause is recorded");
        var one = LivedWorlds.Value[0];
        var copy = CivSim.Core.Save.Snapshot.Clone(one);
        var war = one.Chronicle.First(e => e.Type == WorldEventType.WarDeclared);
        Check(Explain.Why(new StoryIndex(one), war.Id) == Explain.Why(new StoryIndex(copy), war.Id), "a snapshot keeps them");
    }

    static void Test_ReasonsTrue()
    {
        bool war = true, home = true, taken = true, famine = true; int faiths = 0, conquests = 0;
        foreach (var w in LivedWorlds.Value)
        {
            var x = new StoryIndex(w);
            foreach (var e in w.Chronicle.Where(e => HasReasons(e) && e.Weighed != null))
                foreach (var r in e.Weighed)
                {
                    if (r.Kind == WeighedKind.RivalFaith) { faiths++; if (r.A == r.B || r.A <= 0 || r.B <= 0) war = false; }
                    if (r.Kind == WeighedKind.Lack && w.Settlements[r.B - 1].PolityId == e.Polity && w.Settlements[r.B - 1].JoinedSeason <= e.Season) home = false; // it may join later
                    if (r.Kind == WeighedKind.Conquered)
                    {
                        conquests++;
                        var c = x.Event((ulong)r.A);
                        if (c == null || c.Type != WorldEventType.Conquest || c.Settlement != e.Settlement || c.Season > e.Season) taken = false;
                    }
                    if (r.Kind == WeighedKind.Looted) { var c = x.Event((ulong)r.A); if (c == null || c.Settlement != e.Settlement || c.Season > e.Season) famine = false; }
                }
        }
        Check(faiths > 0 && war, "a war names rival faiths only where there are two (" + faiths + ")");
        Check(home, "goods wanted are the enemy's, not its own");
        Check(conquests > 0 && taken, "a breakaway over a conquest names the town's own conquest (" + conquests + ")");
        Check(famine, "a famine after looting names a raid or conquest of that town");
    }

    static void Test_ReasonsNoCircle()
    {
        int ends = 0; string bad = null;
        foreach (var w in LivedWorlds.Value)
        {
            var x = new StoryIndex(w);
            foreach (var e in w.Chronicle)
            {
                if (e.Type != WorldEventType.Ambition || e.Detail == "took up" || !e.Causes.Any(c => x.Event(c) is WorldEvent b && b.Type == WorldEventType.Ambition && b.CharacterId == e.CharacterId)) continue;
                ends++;
                string own = EventText.Short(x, x.Event(e.Causes.First(c => x.Event(c).Type == WorldEventType.Ambition)));
                if (WhyLine(x, e).Contains(own) || EventText.Sentence(x, e).Contains(": after " + own)) bad = WhyLine(x, e);
            }
        }
        Check(ends > 50 && bad == null, ends + " ends of ambitions, none explained by having begun (" + bad + ")");
    }

    static void Test_ReasonsOldGames()
    {
        var w = Lived(1, 200, 3);
        var x = new StoryIndex(w);
        Check(w.Chronicle.All(e => e.Season >= 0 || e.Weighed == null || e.Type == WorldEventType.Famine), "only hardship before year 0 in an old game");
        foreach (var e in w.Chronicle) e.Weighed = null; // as an old save opens
        var wars = w.Chronicle.Where(e => e.Type == WorldEventType.WarDeclared).ToList();
        var left = w.Chronicle.Where(e => e.Type == WorldEventType.Secession).ToList();
        Check(wars.Count > 0 && left.Count > 0, "an old game with wars and breakaways");
        Check(wars.All(e => !WhyLine(x, e).Contains("records no cause")), "an old war tells what weighed most");
        Check(left.All(e => Reasons.Of(x, e, out bool known) is string s && !known && s.Contains("not recorded")), "an old breakaway tells how angry the town was, and that its reasons were not recorded");
    }

    /// <summary>Shortages, and those of a good the town had not wanted the year before.</summary>
    static (int all, int early) CountShortages(ulong seed, int years, int rules)
    {
        var w = World.Create(DefaultDefs.Create(), new SimParams(), seed, rules);
        int all = 0, early = 0;
        var before = new Dictionary<int, double[]>();
        for (int y = 0; y < years; y++)
        {
            int from = w.Chronicle.Count;
            Simulator.Run(w, 4);
            for (int i = from; i < w.Chronicle.Count; i++)
            {
                var e = w.Chronicle[i];
                if (e.Type != WorldEventType.Shortage) continue;
                all++;
                if (!before.TryGetValue(e.Settlement, out var b) || b[e.Commodity] < 0.5) early++;
            }
            foreach (var s in w.Settlements) if (s.Wanted != null) before[s.Id] = (double[])s.Wanted.Clone();
        }
        return (all, early);
    }

    static void Test_ShortagesWanted()
    {
        var old = CountShortages(7, 250, 3); var now = CountShortages(7, 250, World.CurrentRules);
        Check(old.early > old.all / 4, "old games record many in the first year a good is wanted (" + old.early + " of " + old.all + ")");
        Check(now.all > 0 && now.early == 0, "a new game records shortages, none of them such (" + now.early + " of " + now.all + ")");
    }

    static World Newborn(ulong seed, int settlements = 50, int rules = World.CurrentRules)
    {
        return World.Create(DefaultDefs.Create(), new SimParams { Settlements = settlements }, seed, rules);
    }

    static void Test_BeginningsWorld()
    {
        int knowing = 0, towns = 0, pairs = 0, near = 0, inRealm = 0, faithful = 0, realms = 0, faiths = 0, rulers = 0, heirs = 0;
        bool prereqs = true, sizes = true, ruled = true, sound = true; var shapes = new HashSet<string>();
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var w = Newborn(seed);
            var live = w.Settlements.Where(s => s.Alive).ToList();
            towns += live.Count; knowing += live.Count(s => TechSystem.KnownCount(s) > 0);
            inRealm += live.Count(s => s.PolityId > 0); faithful += live.Count(s => s.MajorityBelief > 0);
            faiths += w.Ideas.Count; realms += w.Polities.Count;
            foreach (var s in live)
                for (int t = 0; t < Techs.Count; t++)
                {
                    if (!TechSystem.Knows(s, t)) continue;
                    if (Techs.All[t].Prereqs.Any(q => !TechSystem.Knows(s, q))) prereqs = false;
                    foreach (var (o, _) in Links.Neighbours(w, s)) { pairs++; if (TechSystem.Knows(o, t)) near++; }
                }
            foreach (var pol in w.Polities)
            {
                if (pol.Members.Count < 1 || pol.Members.Count > w.Params.StartRealmTowns) sizes = false;
                if (pol.Government == Government.Council) continue;
                var ruler = pol.Ruler > 0 ? w.CharacterById(pol.Ruler) : null;
                int r = (int)CivSim.Core.Characters.CharacterRole.Ruler;
                if (ruler == null || !ruler.Alive || ruler.AgeAt(w.Season) < w.Params.OfficeAgeMin[r] - 1 || ruler.AgeAt(w.Season) > w.Params.OfficeAgeMax[r] + 1) { ruled = false; continue; }
                rulers++; heirs += w.Children.Count(c => c.Parent == ruler.Id);
            }
            if (w.Season != 0 || w.LivingNotables != w.Characters.Count(c => c.Alive)) sound = false;
            shapes.Add(knowing + "/" + faithful + "/" + inRealm);
            if (seed == 1) Check(Newborn(1).StateHash() == w.StateHash(), "the same seed begins the same");
        }
        double known = (double)knowing / towns;
        Check(known > 0.1 && known < 0.5, "some towns know something, most nothing (" + known.ToString("P0") + ")");
        Check(prereqs, "nothing is known without what it rests on");
        Check(near > 0.25 * pairs, "what is known lies in clusters: a neighbour knows it too in " + ((double)near / pairs).ToString("P0"));
        Check(faiths >= 20 && faithful > 0 && faithful < 0.3 * towns, "a few old faiths, in few towns (" + faiths + " in 20 worlds)");
        Check(realms >= 20 && sizes && ruled && inRealm < 0.3 * towns, "a few small realms with rulers, most towns free (" + realms + " in 20 worlds, " + ((double)inRealm / towns).ToString("P0") + " of towns)");
        Check(rulers > 0 && heirs > 0, "their rulers are of an age to rule, and have families (" + heirs + " children of " + rulers + ")");
        Check(shapes.Count > 15 && sound, "worlds differ, and start at season 0");
        var old = Newborn(1, 50, 3);
        Check(old.Ideas.Count == 0 && old.Polities.Count == 0 && old.Characters.Count == 0 && old.Settlements.All(s => TechSystem.KnownCount(s) == 0), "a world of rules 3 still begins blank");
    }

    static void Test_BeginningsOld()
    {
        int n = 0; string bad = null; var types = new HashSet<WorldEventType>();
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var w = Newborn(seed); var x = new StoryIndex(w);
            foreach (var e in w.Chronicle.Where(EventText.Old))
            {
                n++; types.Add(e.Type);
                string s = EventText.Sentence(x, e), why = Explain.Why(x, e.Id);
                if (!s.Contains("since before memory") && !s.Contains("when memory begins")) bad = s;
                if (why.Contains("year -") || why.Contains("invented") || why.Contains("records no cause")) bad = why;
            }
        }
        Check(n > 50 && types.Count == 6 && bad == null, n + " old things of " + types.Count + " kinds are told as old (" + bad + ")");
    }

    static void Test_BeginningsSmall()
    {
        int something = 0;
        foreach (int towns in new[] { 1, 2, 3, 5, 8 })
            for (ulong seed = 1; seed <= 6; seed++)
            {
                var w = Newborn(seed, towns);
                if (w.Settlements.Any(s => TechSystem.KnownCount(s) > 0) || w.Ideas.Count > 0 || w.Polities.Count > 0) something++;
                Simulator.Run(w, 80);
                Check(w.Season == 80 && w.Population > 0, towns + " towns, seed " + seed + ": twenty years pass");
            }
        Check(something > 0, "some small worlds begin with something (" + something + " of 30)");
    }

    static void Test_BeginningsGoals()
    {
        for (ulong seed = 1; seed <= 4; seed++)
        {
            var at60 = Lived(seed, 60);
            foreach (var d in Scenarios.All)
            {
                var w = CivSim.Core.Save.Snapshot.Clone(at60);
                var st = Scenarios.Start(w, d.Id);
                Check(st != null, "seed " + seed + ": " + d.Id + " can start");
                if (st == null) continue;
                Scenarios.Step(w);
                Simulator.Run(w, 4);
                Check(w.Player.Scenario != null && w.Player.Scenario.Outcome == 0, "seed " + seed + ": " + d.Id + " is still open a year on");
            }
        }
    }
}
