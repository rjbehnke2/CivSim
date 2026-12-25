using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CivSim.Core.Characters;
using CivSim.Core.Definitions;
using CivSim.Core.Promotion;
using CivSim.Core.Save;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using WorldSnapshot = CivSim.Core.Save.Snapshot;

// The lives of notable people (rules 4, DESIGN 6.41): ages in office, named children, heirs, marriages that last, and
// the words for all of it.
public static partial class Program
{
    static void PeopleTests()
    {
        Run("People: an office is filled from its ages, and the cohort keeps exact books", Test_OfficeAges);
        Run("People: office holders in a running world are of their office's ages", Test_OfficeAgesLoop);
        Run("People: a couple's children are born, live with them and may die young", Test_Children);
        Run("People: the eldest grown child follows a ruler, keeping name, birth, parents and house", Test_HeirChild);
        Run("People: an emptied town's children go with its people", Test_ChildrenEmptiedTown);
        Run("People: nobody remarries while their spouse lives", Test_NoRemarriage);
        Run("People: the living are not told as dead, and one death has one age", Test_LifeTexts);
        Run("People: worlds with children snapshot and replay exactly", Test_ChildrenSaved);
    }

    static void Test_OfficeAges()
    {
        var w = RelWorld(911);
        var s = w.Settlements[0]; var p = w.Params;
        bool inRange = true, books = true; var ages = new List<int>();
        for (int i = 0; i < 120; i++)
        {
            w.Season += 1;
            var from = Offices.Pick(w, s, CharacterRole.Priest, s.Main(2), Offices.Everyone, out int lo, out int hi);
            Check(ReferenceEquals(from, Offices.Pick(w, s, CharacterRole.Priest, s.Main(2), Offices.Everyone, out _, out _)), "the same question has the same answer");
            long n = from.Count; double sum = from.Axes[0].Sum; long pop = s.Population;
            var ch = w.Promoter.Promote(from, new PromotionRequest { CohortKey = from.Key, Season = w.Season, CharacterId = i + 1, MinAge = lo, MaxAge = hi });
            ages.Add(ch.AgeYears);
            inRange &= ch.AgeYears >= p.OfficeAgeMin[1] && ch.AgeYears <= p.OfficeAgeMax[1] && ch.AgeYears / 10 == from.Key.AgeBand && ch.AgeAt(w.Season) == ch.AgeYears;
            books &= from.Count == n - 1 && s.Population == pop - 1 && Math.Abs(from.Axes[0].Sum - (sum - ch.BaseAxes[0])) < 1e-6 * Math.Max(1, Math.Abs(sum));
            w.Promoter.Demote(from, ch);
            books &= from.Count == n && Math.Abs(from.Axes[0].Sum - sum) < 1e-6 * Math.Max(1, Math.Abs(sum));
        }
        Check(inRange, "every priest is of the office's ages, in the band they were taken from");
        Check(books, "each rise takes exactly one person out, with their values, and each return puts them back");
        Check(ages.Distinct().Count() > 15 && ages.Average() > 40 && ages.Average() < 50, "ages are spread over the range (mean " + ages.Average().ToString("F1") + ")");
        // Nobody of the ages: as before.
        var young = s.Main(2);
        for (int b = 3; b < s.BandCount; b++) foreach (var c in s.Bands[b]) c.TakeAll();
        Check(ReferenceEquals(Offices.Pick(w, s, CharacterRole.Priest, young, Offices.Everyone, out int l0, out int h0), young) && l0 == 0 && h0 == 0, "a town with nobody of the ages falls back to those it has");
        var old = World.Create(w.Defs, new SimParams { Settlements = 4 }, 911, 3);
        Check(ReferenceEquals(Offices.Pick(old, old.Settlements[0], CharacterRole.Priest, old.Settlements[0].Main(2), Offices.Everyone, out l0, out h0), old.Settlements[0].Main(2)) && h0 == 0, "older rules choose as they did");
    }

    static void Test_OfficeAgesLoop()
    {
        var p = new SimParams();
        var by = new Dictionary<CharacterRole, List<int>>();
        foreach (ulong seed in new ulong[] { 921, 922 })
        {
            var w = World.Create(DefaultDefs.Create(), p, seed);
            Simulator.Run(w, 4 * 150);
            foreach (var e in w.Chronicle)
            {
                CharacterRole r;
                if (e.Type == WorldEventType.HighPriest) r = CharacterRole.Priest;
                else if (e.Type == WorldEventType.General) r = CharacterRole.General;
                else if (e.Type == WorldEventType.Merchant && e.Detail == "founded a merchant house") r = CharacterRole.Merchant;
                else if (e.Type == WorldEventType.Prophet) r = CharacterRole.Prophet;
                else continue;
                if (!by.TryGetValue(r, out var l)) by[r] = l = new List<int>();
                l.Add(w.CharacterById(e.CharacterId).AgeAt(e.Season));
            }
        }
        foreach (var kv in by)
        {
            int lo = p.OfficeAgeMin[(int)kv.Key], hi = p.OfficeAgeMax[(int)kv.Key], ok = kv.Value.Count(a => a >= lo && a <= hi);
            Console.WriteLine("  " + kv.Key + ": " + kv.Value.Count + ", mean age " + kv.Value.Average().ToString("F1"));
            // The rest are towns with nobody to spare of the ages (a poor town's few soldiers).
            Check(ok >= 0.9 * kv.Value.Count, kv.Key + "s come to office at " + lo + "-" + hi + " (" + ok + " of " + kv.Value.Count + ")");
        }
        Check(by.Count == 4, "all four kinds rose");
    }

    /// <summary>Two notables of a town, married, both of an age for children.</summary>
    static (Character a, Character b) Couple(World w, Settlement s, int ageA = 28, int ageB = 25)
    {
        var a = RelNotable(w, s.Id, 0.6); var b = RelNotable(w, s.Id, 0.4);
        a.AgeYears = ageA; b.AgeYears = ageB; a.BirthSeason = w.Season - 4 * ageA; b.BirthSeason = w.Season - 4 * ageB;
        a.CohortOrigin = b.CohortOrigin = s.Main(2).Key;
        a.Children = b.Children = 0; a.RoseSeason = a.BirthSeason; b.RoseSeason = b.BirthSeason; // no family from before
        RelationSystem.Marry(w, a, b, 0);
        return (a, b);
    }

    static void Test_Children()
    {
        var w = RelWorld(931);
        var p = w.Params; p.BirthChance = 0.4;
        p.MortalityAnnual = p.MortalityAnnual.Select((m, i) => i >= 2 && i <= 4 ? 0 : m).ToArray(); // the parents live to have them
        var s = w.Settlements[0];
        var (a, b) = Couple(w, s);
        Check(w.Children.Count == 0, "a new couple has no children");
        for (int i = 0; i < 4 * 12; i++) { Simulator.Step(w); a.Standing = 0.6; b.Standing = 0.4; if (!a.Alive || !b.Alive) break; }
        var mine = w.Children.Where(c => c.Parent == a.Id).ToList();
        Check(mine.Count >= 2 && mine.All(c => c.OtherParent == b.Id && c.HouseId == a.HouseId && c.Birthplace == s.Id), "children are born to the couple, of the parent of more standing's house (" + mine.Count + ")");
        bool gaps = true; for (int i = 1; i < mine.Count; i++) gaps &= mine[i].BirthSeason - mine[i - 1].BirthSeason >= p.BirthGapSeasons;
        Check(gaps && a.Children == mine.Count && b.Children == mine.Count, "births are spaced and counted");
        Check(mine.All(c => c.Dead != s.Children.Contains(c)), "the living are on their town's list, the dead are not");
        Check(!w.Chronicle.Any(e => e.Type == WorldEventType.Birth && e.CharacterId == a.Id), "a child outside the ruling houses is not news");
        string bio = Biography.Of(w, a.Id);
        Check(mine.All(c => bio.Contains(Names.ChildGiven(w, c.Id) + ", born in " + Names.Year(c.BirthSeason))), "the life story names them all");
        // Too old, and too old together.
        var w2 = RelWorld(932); w2.Params.BirthChance = 1;
        var late = Couple(w2, w2.Settlements[0], 50, 46); var elder = Couple(w2, w2.Settlements[0], 70, 30);
        Simulator.Run(w2, 8);
        Check(new[] { late.a, late.b, elder.a, elder.b }.All(c => c.Children == 0), "no births past believable ages");
        // The parent moves: the small ones follow.
        var kid = mine.FirstOrDefault(c => !c.Dead && c.AgeAt(w.Season) < 14);
        if (kid != null && a.Alive)
        {
            var t = w.Settlements.First(o => o != s && o.Alive);
            s.Notables.Remove(a); t.Notables.Add(a); a.Settlement = t.Id;
            Simulator.Run(w, 5);
            Check(kid.Dead || !a.Alive || (kid.Settlement == t.Id && t.Children.Contains(kid) && !s.Children.Contains(kid)), "young children live where their parent lives");
        }
        // Believable numbers over a whole world.
        var big = World.Create(DefaultDefs.Create(), new SimParams(), 933);
        Simulator.Run(big, 4 * 200);
        var grownUp = big.Children.Where(c => c.OtherParent > 0 && big.Season - c.BirthSeason >= 64).ToList();
        double lived = grownUp.Count(c => !c.Dead || c.AgeAt(c.EndSeason) >= 16) / (double)Math.Max(1, grownUp.Count);
        Console.WriteLine("  " + big.Children.Count + " children in 200 years, " + big.Children.Count(c => c.CharacterId > 0) + " rose; " + grownUp.Count + " born to couples, of whom " + lived.ToString("P0") + " reached 16");
        Check(big.Children.Count > 50 && grownUp.Count > 10 && lived > 0.25 && lived < 0.8, "some die young, others grow up");
        var births = big.Chronicle.Count(e => e.Type == WorldEventType.Birth);
        Check(births < 0.01 * big.Chronicle.Count, "births don't flood the chronicle (" + births + " of " + big.Chronicle.Count + ")");
    }

    static void Test_HeirChild()
    {
        var w = World.Create(DefaultDefs.Create(), new SimParams(), 7);
        Polity pol = null; Character ruler = null;
        while (pol == null && w.Year < 200)
        {
            Simulator.Run(w, 4);
            pol = w.Polities.Find(q => !q.Ended && q.Government == Government.Chiefdom && q.Members.Count >= 2 && q.Ruler > 0 && w.CharacterById(q.Ruler).Alive);
        }
        ruler = w.CharacterById(pol.Ruler);
        var cap = w.Settlements[pol.Capital - 1]; var other = w.Settlements[pol.Members.First(id => id != pol.Capital) - 1];
        var abroad = w.Settlements.First(s => s.Alive && s.PolityId != pol.Id);
        foreach (var s in w.Settlements) s.Children.RemoveAll(c => c.HouseId == pol.Dynasty || c.Parent == ruler.Id);
        Child Kid(int parent, int years, Settlement at)
        {
            var c = new Child { Id = w.Children.Count + 1, Parent = parent, HouseId = pol.Dynasty, BirthSeason = w.Season - 4 * years, Birthplace = at.Id, Settlement = at.Id };
            w.Children.Add(c); at.Children.Add(c); if (parent == ruler.Id) ruler.Children++; return c;
        }
        Kid(ruler.Id, 40, abroad); Kid(ruler.Id, 10, cap);
        Check(Families.Claimants(w, pol).Count == 0, "a small child, and one living under another realm, have no claim");
        var nephew = Kid(1000000, 45, cap); nephew.Parent = w.Characters.First(c => c.Id != ruler.Id).Id;
        var second = Kid(ruler.Id, 20, cap); var eldest = Kid(ruler.Id, 24, other);
        var claims = Families.Claimants(w, pol);
        Check(claims.Select(c => c.Child).SequenceEqual(new[] { eldest, second, nephew }) && claims[0].OfRuler && !claims[2].OfRuler, "the ruler's children come first, the eldest before the younger, then the rest of the house");
        // The ruler dies; try until the succession is undisputed (its own chance).
        pol.Legitimacy = 1; w.Params.SuccessionDispute = 0;
        Dies(w, ruler);
        string name = Names.Child(w, eldest.Id);
        long people = other.Population; int living = w.LivingNotables;
        PolitySystem.Step(w);
        var heir = w.CharacterById(pol.Ruler);
        Check(heir.Id != ruler.Id && heir.ChildId == eldest.Id && eldest.CharacterId == heir.Id, "the eldest grown child follows");
        Check(heir.BirthSeason == eldest.BirthSeason && heir.AgeYears == 24 && heir.HouseId == eldest.HouseId && heir.HeirOf == ruler.Id && Names.Character(w, heir.Id) == name, "with their own name, birth and house (" + name + ")");
        Check(other.Population == people - 1 && !other.Children.Contains(eldest) && w.LivingNotables >= living + 1 && cap.Notables.Contains(heir), "they leave the town and cohort they were counted in for the capital's notables");
        var e = w.Chronicle.Last(q => q.Type == WorldEventType.Succession && q.CharacterId == heir.Id);
        string why = Explain.Why(w, e.Id), bio = Biography.Of(w, heir.Id);
        Check(why.Contains("child of " + Names.Given(w, ruler.Id)) && bio.Contains("the child of " + Names.Given(w, ruler.Id)), "\"Why?\" and the life story say whose child they are");
        Check(Biography.Of(w, ruler.Id).Contains(Names.ChildGiven(w, eldest.Id) + ", born in " + Names.Year(eldest.BirthSeason) + ", who rules "), "and the parent's story says what became of them");
        Check(Families.CloseKin(w, heir, ruler), "parent and child may not marry");
        // One already risen takes the throne as they are.
        var risen = w.Promoter.Promote(Families.Prepare(w, second, new PromotionRequest()), PreparedFor(w, second));
        risen.Role = CharacterRole.General; risen.Settlement = cap.Id; risen.RoseSeason = w.Season; risen.HouseId = pol.Dynasty; w.Characters.Add(risen); cap.Notables.Add(risen); w.LivingNotables++;
        Families.Risen(w, second, risen);
        Dies(w, heir);
        cap.Children.Remove(nephew);
        int before = w.Characters.Count;
        w.Season += 4; PolitySystem.Step(w);
        Check(pol.Ruler == risen.Id && risen.Role == CharacterRole.Ruler && risen.HeirOf == heir.Id, "an heir who has risen already is crowned as they are");
    }

    static void Dies(World w, Character ch)
    {
        ch.Status = CharacterStatus.Dead; ch.EndSeason = w.Season;
        w.Settlements[ch.Settlement - 1].Notables.Remove(ch); w.LivingNotables--;
        var e = w.NewEvent(WorldEventType.Death, w.Settlements[ch.Settlement - 1], 0); e.CharacterId = ch.Id; e.Detail = "died aged " + ch.AgeYears;
        RelationSystem.OnEnd(w, ch);
    }

    static PromotionRequest PreparedFor(World w, Child c)
    {
        var req = new PromotionRequest { Season = w.Season, CharacterId = w.NextCharacterId++ };
        Families.Prepare(w, c, req);
        return req;
    }

    static void Test_ChildrenEmptiedTown()
    {
        var w = RelWorld(951);
        w.Params.BirthChance = 1;
        var s = w.Settlements.First(q => Links.Neighbours(w, q).Any());
        var (a, _) = Couple(w, s);
        Simulator.Run(w, 1);
        var kid = w.Children.Single(c => c.Parent == a.Id);
        w.Params.AbandonPopulation = (int)s.Population + 1; // this town and any smaller are given up
        Links.Abandon(w);
        Check(!s.Alive && s.Children.Count == 0 && kid.Settlement != s.Id && w.Settlements[kid.Settlement - 1].Children.Contains(kid) && !kid.Dead, "they move with the people");
        Check(w.Settlements[kid.Settlement - 1].Alive || w.Settlements[kid.Settlement - 1].Children.Contains(kid), "and are on their new town's list");
        // Nowhere to go and nobody left: the last die with the town.
        var ev = w.NewEvent(WorldEventType.Abandonment, s, 0);
        var home = w.Settlements[kid.Settlement - 1];
        Families.Abandon(w, home, null, ev);
        Check(kid.Dead && kid.EndCause == ev.Id && home.Children.Count == 0, "or die with it");
    }

    /// <summary>Weddings of someone whose earlier spouse had neither died nor been told as dead.</summary>
    static int Bigamies(World w, out int weddings)
    {
        int n = 0; weddings = 0; var spouse = new Dictionary<int, int>();
        foreach (var e in w.Chronicle)
        {
            if (e.Type != WorldEventType.Bond) continue;
            if (e.Detail == "widowed") { spouse.Remove(e.CharacterId); spouse.Remove(e.OtherCharacter); }
            if (e.Detail != "married") continue;
            weddings++;
            foreach (int id in new[] { e.CharacterId, e.OtherCharacter })
                if (spouse.TryGetValue(id, out int old) && (w.CharacterById(old).Status != CharacterStatus.Dead || w.CharacterById(old).EndSeason > e.Season)) n++;
            spouse[e.CharacterId] = e.OtherCharacter; spouse[e.OtherCharacter] = e.CharacterId;
        }
        return n;
    }

    static void Test_NoRemarriage()
    {
        var before = World.Create(DefaultDefs.Create(), new SimParams(), 1, 3); Simulator.Run(before, 1200);
        Check(Bigamies(before, out _) > 0, "older rules let people remarry while a spouse lived in ordinary life");
        int n = 0, all = 0;
        foreach (ulong seed in new ulong[] { 1, 2 }) { var w = World.Create(DefaultDefs.Create(), new SimParams(), seed); Simulator.Run(w, 1200); n += Bigamies(w, out int wed); all += wed; }
        Check(n == 0 && all > 50, "now nobody does (" + n + " of " + all + " weddings)");
        var v = RelWorld(961);
        var (a, b) = Couple(v, v.Settlements[0]);
        b.Status = CharacterStatus.Returned; b.EndSeason = v.Season; v.Settlements[0].Notables.Remove(b); v.LivingNotables--;
        RelationSystem.OnEnd(v, b);
        Check(a.SpouseId == b.Id && !Families.Unmarried(v, a), "a spouse who goes back to ordinary life is still married");
        v.Params.MortalityAnnual = v.Params.MortalityAnnual.Select((m, i) => i == b.AgeAt(v.Season) / 10 ? 0.9 : m).ToArray();
        int until = v.Season + 40;
        while (a.SpouseId > 0 && a.Alive && v.Season < until) { a.BirthSeason = v.Season - 4 * 45; a.AgeYears = 45; Simulator.Step(v); }
        Check(a.SpouseId < 0 && v.Chronicle.Any(e => e.Type == WorldEventType.Bond && e.Detail == "widowed" && e.CharacterId == a.Id && e.OtherCharacter == b.Id) && Families.Unmarried(v, a), "until they die there, which the chronicle notes");
    }

    static void Test_LifeTexts()
    {
        // Text only, so for games begun under older rules too.
        var w = World.Create(DefaultDefs.Create(), new SimParams(), 7, 3); Simulator.Run(w, 1200);
        ulong hash = w.StateHash();
        var x = new StoryIndex(w);
        int died = 0, ages = 0, wrong = 0, noteAhead = 0;
        foreach (var c in w.Characters)
        {
            if (c.Alive) continue;
            if (c.Status == CharacterStatus.Returned && Regex.IsMatch(Biography.Of(x, c.Id), @"Verdict\s+Died")) died++;
            int age = (c.EndSeason - c.BirthSeason) / 4;
            foreach (var e in x.OfCharacter(c.Id))
            {
                if (e.Type != WorldEventType.Death && e.Type != WorldEventType.Return) continue;
                if (!e.Detail.EndsWith(" aged " + age)) noteAhead++;
                var m = Regex.Match(EventText.Sentence(x, e), @" at (\d+)\.$");
                if (m.Success) { ages++; if (int.Parse(m.Groups[1].Value) != age) wrong++; }
            }
        }
        Check(noteAhead > 0, "the chronicle's own note can be a year ahead (" + noteAhead + ")");
        Check(ages > 100 && wrong == 0, "a death is told at the age the life story counts (" + wrong + " of " + ages + " differ)");
        Check(died == 0, "nobody who went back to ordinary life is told as having died (" + died + ")");
        Check(w.StateHash() == hash, "telling changes nothing");
        var g = RelNotable(w, 1, 0.5); g.Ambition = AmbitionKind.Glory; g.Status = CharacterStatus.Returned; g.CohortOrigin = w.Settlements[0].Main(2).Key;
        var arc = Arcs.Of(new StoryIndex(w), g)[0];
        Check(Arcs.Verdict(new StoryIndex(w), g, arc).StartsWith("Went back to ordinary life still seeking glory"), "it says where they went");
        g.Status = CharacterStatus.Dead;
        Check(Arcs.Verdict(new StoryIndex(w), g, arc).StartsWith("Died still seeking glory"), "and still says who died");
    }

    static void Test_ChildrenSaved()
    {
        var w = World.Create(DefaultDefs.Create(), new SimParams { Settlements = 20 }, 971);
        Simulator.Run(w, 600);
        Check(w.Children.Any(c => c.CharacterId > 0) && w.Settlements.Any(s => s.Children.Count > 0), "the world has children, some of them risen");
        ulong hash = w.StateHash();
        var twin = WorldSnapshot.Take(w).Restore(w.Defs);
        Check(twin.StateHash() == hash && SnapTwinSteps(w, twin, 40) == int.MinValue, "a restored world goes on as the original");
        var living = w.Settlements.SelectMany(s => s.Children).ToList();
        Check(living.Count == w.Children.Count(c => !c.Dead && c.CharacterId < 0) && living.Distinct().Count() == living.Count && w.Settlements.All(s => s.Children.All(c => c.Settlement == s.Id && !c.Dead)), "each living child is on one town's list, their own");
        Check(w.Characters.All(c => c.ChildId == 0 || w.Children[c.ChildId - 1].CharacterId == c.Id), "and each risen one knows who they were");
        var again = World.Create(DefaultDefs.Create(), new SimParams { Settlements = 20 }, 971);
        Simulator.Run(again, 760);
        Check(again.StateHash() == w.StateHash(), "the same seed gives the same families");
        var kid = living[0]; hash = w.StateHash(); kid.BirthSeason--;
        Check(w.StateHash() != hash, "the state hash sees them");
        kid.BirthSeason++;
        var save = SaveGame.Parse(SaveGame.Of(w).Write());
        Check(save.Snapshots.Count > 0 && save.Snapshots.Last().Restore(w.Defs).StateHash() == w.StateHash(), "and a save's snapshot of them opens");
        var old = World.Create(DefaultDefs.Create(), new SimParams { Settlements = 20 }, 971, 3);
        Simulator.Run(old, 600);
        Check(old.Children.Count == 0 && old.Characters.All(c => c.Children == 0), "older rules have no named children");
    }
}
