using System;
using System.Linq;
using CivSim.Core.Cohorts;
using CivSim.Core.Simulation;

// Ideas that die (M18): the holder floor, faiths kept by temples, notables keeping ideas alive, customs crowding each
// other out, and ideas per cohort staying bounded.
public static partial class Program
{
    static void IdeaDeathTests()
    {
        Run("Ideas die: below the floor an idea is dropped from a settlement and goes extinct, the Idea kept", Test_IdeaFloor);
        Run("Ideas die: temples, holy sites and notables keep a faith alive; pull from outside keeps an idea", Test_IdeaFloorKeeps);
        Run("Ideas die: customs crowd each other out", Test_CustomCrowding);
        Run("Ideas die: over a long run ideas go extinct and fewer are held per cohort than without the rules", Test_IdeasBounded);
    }

    /// <summary>A quiet world for the floor: no founding, no variants, no blends, ideas don't drop by themselves.</summary>
    static World FloorWorld(ulong seed, Action<SimParams> tweak = null)
    {
        return SmallWorld(seed, 8, p =>
        {
            p.IdeaFoundRate = 0; p.IdeaVariantChance = 0; p.SyncretismRate = 0; p.IdeaDropRate = 0; p.IdeaSpreadRate = 0;
            tweak?.Invoke(p);
        }, 3); // rules 3: no faith but those the tests give
    }

    /// <summary>Give an idea to share of every cohort of a settlement; share 0 gives it to one person.</summary>
    static void Seed(Settlement s, Idea idea, double share)
    {
        foreach (var c in s.AllCohorts)
        {
            if (c.Count <= 0) continue;
            if (share <= 0) { c.Ideas.Add(idea.Id, idea.IsBelief, 1); return; }
            c.Ideas.Add(idea.Id, idea.IsBelief, (long)(share * c.Count));
        }
    }

    static long CohortHolders(World w, int id)
    {
        long n = 0;
        foreach (var s in w.Settlements) foreach (var c in s.AllCohorts) n += c.Ideas.Get(id);
        return n;
    }

    static void Test_IdeaFloor()
    {
        var w = FloorWorld(181);
        int nA = w.Defs.Axes.Length;
        var weak = AddIdea(w, IdeaKind.Belief, new double[nA]);
        var strong = AddIdea(w, IdeaKind.Belief, new double[nA]);
        var custom = AddIdea(w, IdeaKind.Custom, new double[nA]);
        var a = w.Settlements[0];
        Seed(a, weak, 0); // one holder: well under the floor
        Seed(a, strong, 0.4);
        Seed(a, custom, 0.3);
        Check(IdeaSystem.Share(a, weak.Id) < w.Params.IdeaFloorShare, "the weak belief starts below the floor (" + IdeaSystem.Share(a, weak.Id).ToString("F4") + ")");
        int ideas = w.Ideas.Count, start = w.Chronicle.Count;
        IdeaSystem.Step(w);
        Check(CohortHolders(w, weak.Id) == 0, "an idea below the floor is dropped from every cohort");
        Check(weak.Extinct && weak.Holders == 0 && weak.ExtinctSeason == w.Season, "an idea no one holds goes extinct");
        Check(w.Ideas.Count == ideas && w.IdeaById(weak.Id) == weak && weak.Name.Length > 0, "the extinct idea stays, so its id still resolves");
        Check(!strong.Extinct && strong.Holders > 0 && IdeaSystem.Share(a, strong.Id) >= 0.39, "an idea above the floor keeps its holders");
        Check(!custom.Extinct && custom.Holders > 0, "a custom above the floor keeps its holders");
        Check(!w.Chronicle.Skip(start).Any(e => e.Type == WorldEventType.IdeaExtinct), "a small idea dies without a chronicle entry");
        Check(IdeasConsistent(w, out var bad), "idea counts stay consistent (" + bad + ")");

        // An extinct idea is dropped wherever it turns up again (a returning character, say) and stays extinct.
        Seed(a, weak, 0.3);
        IdeaSystem.Step(w);
        Check(CohortHolders(w, weak.Id) == 0 && weak.Extinct && weak.Holders == 0, "an extinct idea that turns up again is dropped and stays extinct");

        // With the floor off, ideas linger at any share.
        var off = FloorWorld(181, p => p.IdeaFloorShare = 0);
        var tiny = AddIdea(off, IdeaKind.Belief, new double[nA]);
        Seed(off.Settlements[0], tiny, 0);
        long before = CohortHolders(off, tiny.Id);
        IdeaSystem.Step(off);
        Check(CohortHolders(off, tiny.Id) == before && !tiny.Extinct, "with IdeaFloorShare 0 nothing is dropped");

        // A big idea that dies is chronicled.
        var w2 = FloorWorld(182);
        var big = AddIdea(w2, IdeaKind.Custom, new double[nA]);
        big.PeakHolders = 5 * w2.Params.ChronicleIdeaMin;
        Seed(w2.Settlements[0], big, 0);
        int s2 = w2.Chronicle.Count;
        IdeaSystem.Step(w2);
        Check(big.Extinct && w2.Chronicle.Skip(s2).Any(e => e.Type == WorldEventType.IdeaExtinct), "an idea that was once large is chronicled when it dies");
    }

    static void Test_IdeaFloorKeeps()
    {
        var w = FloorWorld(183);
        int nA = w.Defs.Axes.Length;
        var a = w.Settlements[0]; var b = w.Settlements[1]; var c = w.Settlements[2];

        // A faith with a standing temple in the settlement is kept there below the floor.
        var templed = AddIdea(w, IdeaKind.Belief, new double[nA]);
        Seed(a, templed, 0);
        var t = new Temple { Id = w.Temples.Count + 1, Faith = templed.Id, Settlement = a.Id, FoundedSeason = w.Season };
        w.Temples.Add(t); a.TempleId = t.Id; templed.Temples = 1; templed.HolySite = c.Id;
        // ... and at its holy site while it has a temple.
        Seed(c, templed, 0);
        // A faith held by a notable lives on in the notable when its cohorts drop it.
        var kept = AddIdea(w, IdeaKind.Belief, new double[nA]);
        Seed(b, kept, 0);
        var ch = MakeNotable(w, b);
        ch.Ideas.Clear(); IdeaSystem.Hold(w, ch, kept.Id);
        IdeaSystem.Step(w);
        Check(IdeaSystem.Share(a, templed.Id) > 0, "a faith is not dropped where it has a standing temple");
        Check(IdeaSystem.Share(c, templed.Id) > 0, "a faith with a temple is not dropped at its holy site");
        Check(CohortHolders(w, kept.Id) == 0, "cohorts drop a faith below the floor even if a notable holds it");
        Check(!kept.Extinct && kept.Holders == 1 && ch.Ideas.Contains(kept.Id), "the notable keeps it, so it is not extinct (Holders 1)");
        bool alive = kept.IsBelief && !kept.Extinct && kept.Holders > 0;
        Check(alive, "a scenario's FaithAlive (belief, not extinct, holders > 0) still sees it");

        // When the temple closes, the floor applies again.
        t.Closed = true; templed.Temples = 0; a.TempleId = 0;
        IdeaSystem.Step(w);
        Check(CohortHolders(w, templed.Id) == 0 && templed.Extinct, "with its temples gone a faith below the floor dies");

        // Pull from outside keeps a small idea: a neighbour where most hold it.
        var w2 = FloorWorld(184, p => p.IdeaContactRate = 0.5);
        Settlement x = null, y = null;
        foreach (var s in w2.Settlements) { foreach (var (o, _) in Links.Neighbours(w2, s)) { x = s; y = o; break; } if (x != null) break; }
        var pulled = AddIdea(w2, IdeaKind.Custom, new double[nA]);
        Seed(y, pulled, 0.8);
        Seed(x, pulled, 0);
        long here = 0; foreach (var co in x.AllCohorts) here += co.Ideas.Get(pulled.Id);
        IdeaSystem.Step(w2);
        long after = 0; foreach (var co in x.AllCohorts) after += co.Ideas.Get(pulled.Id);
        Check(here > 0 && after == here, "an idea below the floor locally but pulled in by a neighbour is kept");
    }

    static void Test_CustomCrowding()
    {
        // Eight customs, each held by 60% of everyone: with crowding, holders drop them much faster.
        long Total(double crowding, out World w)
        {
            w = FloorWorld(185, p => { p.IdeaDropRate = 0.08; p.CustomCrowding = crowding; });
            int nA = w.Defs.Axes.Length;
            var ids = new int[8];
            for (int k = 0; k < 8; k++) ids[k] = AddIdea(w, IdeaKind.Custom, new double[nA]).Id;
            foreach (var s in w.Settlements) foreach (var id in ids) Seed(s, w.IdeaById(id), 0.6);
            IdeaSystem.Step(w);
            long n = 0; foreach (var id in ids) n += CohortHolders(w, id);
            return n;
        }
        long crowded = Total(new SimParams().CustomCrowding, out var wc), free = Total(0, out var wf);
        Check(crowded < 0.8 * free, "customs piled up crowd each other out (" + crowded + " holders vs " + free + " without crowding)");
        Check(IdeasConsistent(wc, out var bad), "idea counts stay consistent (" + bad + ")");

        // A single custom has room: crowding changes nothing.
        long One(double crowding)
        {
            var w = FloorWorld(186, p => { p.IdeaDropRate = 0.08; p.CustomCrowding = crowding; });
            var idea = AddIdea(w, IdeaKind.Custom, new double[w.Defs.Axes.Length]);
            foreach (var s in w.Settlements) Seed(s, idea, 0.6);
            IdeaSystem.Step(w);
            return CohortHolders(w, idea.Id);
        }
        Check(One(new SimParams().CustomCrowding) == One(0), "a custom with room is dropped at the plain rate");
    }

    static void Test_IdeasBounded()
    {
        World Long(bool rules)
        {
            var w = SmallWorld(187, 12, p =>
            {
                p.IdeaFoundRate = 0.05; p.ProphetRate = 0;
                if (!rules) { p.IdeaFloorShare = 0; p.CustomCrowding = 0; }
            });
            Simulator.Run(w, 4 * 300);
            return w;
        }
        double PerCohort(World w)
        {
            long n = 0, e = 0;
            foreach (var s in w.Settlements) foreach (var c in s.AllCohorts) { n++; e += c.Ideas.Count; }
            return (double)e / Math.Max(1, n);
        }
        var on = Long(true); var off = Long(false);
        int extinctOn = on.Ideas.Count(i => i.Extinct), extinctOff = off.Ideas.Count(i => i.Extinct);
        Console.WriteLine("  300 years, 12 settlements: ideas per cohort " + PerCohort(on).ToString("F1") + " (without the rules " + PerCohort(off).ToString("F1")
            + "), extinct " + extinctOn + " of " + on.Ideas.Count + " (" + extinctOff + " of " + off.Ideas.Count + ")");
        Check(PerCohort(on) < PerCohort(off), "fewer ideas are held per cohort with the floor and crowding");
        Check(extinctOn > 0, "ideas go extinct");
        Check(on.Ideas.Where(i => i.Extinct).All(i => i.Holders == 0), "extinct ideas have no holders");
        bool noneHeld = true;
        foreach (var s in on.Settlements)
        {
            foreach (var c in s.AllCohorts) for (int i = 0; i < c.Ideas.Count; i++) if (on.IdeaById(c.Ideas.IdAt(i)).Extinct) noneHeld = false;
            foreach (var ch in s.Notables) foreach (var id in ch.Ideas) if (on.IdeaById(id).Extinct) noneHeld = false;
        }
        Check(noneHeld, "no cohort or notable holds an extinct idea");
        Check(on.Ideas.Any(i => !i.Extinct && i.Holders > 0), "some ideas live");
        Check(IdeasConsistent(on, out var bad), "idea counts stay consistent (" + bad + ")");
        Check(Long(true).StateHash() == on.StateHash(), "same seed, same ideas");
    }
}
