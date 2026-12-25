using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

// Character AI (M12, DESIGN 6.23): Relation tests. Until the actions track is merged no decisions happen, so the
// scenarios call RelationSystem directly on hand-made notables, and the world runs check meetings and invariants.
public static partial class Program
{
    static void RelationTests()
    {
        Run("Relations: lazy ties only between characters who met", Test_RelationsLazy);
        Run("Relations: opinion bounded and symmetric-ish, drifting to the baseline", Test_RelationsOpinion);
        Run("Relations: friends and rivals with hysteresis, chronicled for notable pairs", Test_RelationsBonds);
        Run("Relations: marriage links houses; best match", Test_RelationsMarriage);
        Run("Relations: killings make kin rivals, and feuds pass to heirs", Test_RelationsFeuds);
        Run("Relations: patrons and clients, favours and betrayal", Test_RelationsPatrons);
        Run("Relations: bounded tie lists", Test_RelationsBounded);
        Run("Relations: a 150-year world: invariants, meetings and determinism", Test_RelationsLoop);
    }

    /// <summary>A world at season 0 (no notables yet), for hand-made scenarios.</summary>
    static World RelWorld(ulong seed)
    {
        var w = SmallWorld(seed, 10, p => p.MindEnabled = false);
        while (w.Season < 0) Simulator.Step(w);
        return w;
    }

    /// <summary>A hand-made active notable in a settlement.</summary>
    static Character RelNotable(World w, int settlement, double standing, double[] axes = null, int[] traits = null, int house = -1)
    {
        var ch = new Character
        {
            Id = w.Characters.Count + 1, Name = "Test " + (w.Characters.Count + 1), AgeYears = 30, Settlement = settlement,
            RoseSeason = w.Season, Standing = standing, PeakStanding = standing, HouseId = house,
            BaseAxes = axes ?? new double[w.Defs.Axes.Length], Traits = traits ?? new int[0],
            SkillLevels = new double[w.Defs.Skills.Length], Passions = new byte[w.Defs.Skills.Length],
        };
        w.Characters.Add(ch); w.NextCharacterId = ch.Id + 1;
        w.Settlements[settlement - 1].Notables.Add(ch); w.LivingNotables++;
        return ch;
    }

    /// <summary>Two settlements neither linked nor in one polity.</summary>
    static (int, int) FarApart(World w)
    {
        var a = w.Settlements[0];
        foreach (var s in w.Settlements)
        {
            if (s.Id == a.Id || (s.PolityId > 0 && s.PolityId == a.PolityId)) continue;
            if (Links.Neighbours(w, a).Any(n => n.s.Id == s.Id)) continue;
            return (a.Id, s.Id);
        }
        return (a.Id, -1);
    }

    static int Bonds(World w, string detail) { return w.Chronicle.Count(e => e.Type == WorldEventType.Bond && e.Detail == detail); }

    static void Test_RelationsLazy()
    {
        var w = RelWorld(301);
        var (home, far) = FarApart(w);
        Check(far > 0, "two settlements far apart");
        var a = RelNotable(w, home, 0.5); var b = RelNotable(w, home, 0.4); var c = RelNotable(w, far, 0.5);
        Check(a.Relations.Count == 0 && b.Relations.Count == 0, "no ties before anyone meets");
        RelationSystem.Step(w);
        Check(RelationSystem.Get(a, b.Id) != null && RelationSystem.Get(b, a.Id) != null, "two notables of one town meet (both sides keep a tie)");
        Check(RelationSystem.Get(a, c.Id) == null && RelationSystem.Get(c, a.Id) == null && c.Relations.Count == 0, "a notable far away is a stranger");
        Check(RelationSystem.Opinion(a, c.Id) == 0, "a stranger's opinion is 0");
        Check(!RelationSystem.InReach(w, a, c) && RelationSystem.InReach(w, a, b), "reach: one town yes, far apart no");
        var r = RelationSystem.Get(a, b.Id);
        Check(r.Since == w.Season && r.LastSeason == w.Season, "the tie is dated by the meeting");
        Near(RelationSystem.Get(a, b.Id).Opinion, RelationSystem.Get(b, a.Id).Opinion, 1e-12, "a first meeting gives both the same opinion (fit and chemistry are symmetric)");
    }

    static void Test_RelationsOpinion()
    {
        var w = RelWorld(302);
        int s = w.Settlements[0].Id;
        var axes = new double[w.Defs.Axes.Length];
        var far = (double[])axes.Clone(); for (int i = 0; i < far.Length; i++) far[i] = i % 2 == 0 ? 2.5 : -2.5;
        var a = RelNotable(w, s, 0.5, axes, new[] { CivSim.Core.Definitions.DefaultDefs.Kind });
        var twin = RelNotable(w, s, 0.5, axes, new[] { CivSim.Core.Definitions.DefaultDefs.Kind });
        var odd = RelNotable(w, s, 0.5, far, new[] { CivSim.Core.Definitions.DefaultDefs.Cruel });
        double fitTwin = RelationSystem.Fit(w, a, twin, a.EffectiveAxes(w.Defs), twin.EffectiveAxes(w.Defs));
        double fitOdd = RelationSystem.Fit(w, a, odd, a.EffectiveAxes(w.Defs), odd.EffectiveAxes(w.Defs));
        Check(fitTwin > 0.4 && fitOdd < -0.4, "like personalities fit, unlike ones (and kind against cruel) clash (" + fitTwin.ToString("F2") + ", " + fitOdd.ToString("F2") + ")");
        a.Ambition = AmbitionKind.Power; odd.Ambition = AmbitionKind.Power;
        a.AmbitionTarget = odd.AmbitionTarget = 7; a.AmbitionTargetKind = odd.AmbitionTargetKind = GrudgeTarget.Polity;
        Check(RelationSystem.Competing(w, a, odd) > 0 && RelationSystem.Competing(w, a, twin) == 0, "the same ambition with the same target competes");
        a.Ambition = AmbitionKind.None; odd.Ambition = AmbitionKind.None;
        RelationSystem.Step(w);
        Check(RelationSystem.Opinion(a, twin.Id) > RelationSystem.Opinion(a, odd.Id), "first opinions follow the fit");
        // Drift: a pushed opinion returns toward the baseline, bounded.
        RelationSystem.Change(w, a, odd, 5, 0);
        Check(RelationSystem.Opinion(a, odd.Id) == 1 && RelationSystem.Opinion(odd, a.Id) == 1, "opinion is capped at 1 (mutual change)");
        RelationSystem.Change(w, a, twin, -5, 0, false);
        Check(RelationSystem.Opinion(a, twin.Id) == -1 && RelationSystem.Opinion(twin, a.Id) > 0, "a one-sided change moves only my view, capped at -1");
        double o0 = RelationSystem.Opinion(a, odd.Id), t0 = RelationSystem.Opinion(a, twin.Id);
        for (int y = 0; y < 10; y++) { w.Season += 4; RelationSystem.Step(w); }
        double o1 = RelationSystem.Opinion(a, odd.Id), t1 = RelationSystem.Opinion(a, twin.Id);
        Check(o1 < o0 - 0.4, "an opinion above the baseline drifts down (" + o0.ToString("F2") + " -> " + o1.ToString("F2") + ")");
        Check(t1 > t0 && t1 - t0 < o0 - o1, "one below drifts up, more slowly (old wrongs fade slower: " + t0.ToString("F2") + " -> " + t1.ToString("F2") + ")");
    }

    static void Test_RelationsBonds()
    {
        var w = RelWorld(303);
        int s = w.Settlements[0].Id;
        int n = w.Defs.Axes.Length;
        var zero = new double[n]; var alt = new double[n]; var half = new double[n];
        for (int i = 0; i < n; i++) { alt[i] = i % 2 == 0 ? 1.2 : -1.2; half[i] = i < n / 2 ? 1.2 : -1.2; }
        var a = RelNotable(w, s, 0.8, zero); var b = RelNotable(w, s, 0.8, alt); var c = RelNotable(w, s, 0.8, half);
        RelationSystem.Step(w);
        Check(!RelationSystem.HasBond(a, b.Id, Bond.Friend | Bond.Rival) && !RelationSystem.HasBond(a, c.Id, Bond.Friend | Bond.Rival), "middling fits start without bonds");
        void Set(Character x, Character y, double v) { RelationSystem.Get(x, y.Id).Opinion = v; RelationSystem.Get(y, x.Id).Opinion = v; }
        int friends0 = Bonds(w, "friends"), rivals0 = Bonds(w, "rivals");
        Set(a, b, 0.6); Set(a, c, -0.6);
        w.Season += 4; RelationSystem.Step(w);
        Check(RelationSystem.HasBond(a, b.Id, Bond.Friend) && RelationSystem.HasBond(b, a.Id, Bond.Friend), "friends above FriendOpinion (both sides)");
        Check(RelationSystem.HasBond(a, c.Id, Bond.Rival) && RelationSystem.HasBond(c, a.Id, Bond.Rival), "rivals below -FriendOpinion");
        Check(Bonds(w, "friends") == friends0 + 1 && Bonds(w, "rivals") == rivals0 + 1, "a notable pair's new bonds are chronicled once each");
        var ev = w.Chronicle.Last(e => e.Type == WorldEventType.Bond && e.Detail == "friends");
        Check(ev.CharacterId == a.Id && ev.OtherCharacter == b.Id, "the Bond event names both characters");
        Set(a, b, 0.42); Set(a, c, -0.42);
        w.Season += 4; RelationSystem.Step(w);
        Check(RelationSystem.HasBond(a, b.Id, Bond.Friend) && RelationSystem.HasBond(a, c.Id, Bond.Rival), "hysteresis: bonds hold just inside the bar");
        Check(Bonds(w, "friends") == friends0 + 1, "no second chronicle entry while the bond holds");
        Set(a, b, 0.1); Set(a, c, -0.1);
        w.Season += 4; RelationSystem.Step(w);
        Check(!RelationSystem.HasBond(a, b.Id, Bond.Friend) && !RelationSystem.HasBond(a, c.Id, Bond.Rival), "bonds end well inside the bar");
        Check(Bonds(w, "reconciled") >= 1, "an ended rivalry of a notable pair is chronicled as reconciled");
        // A minor pair's friendship is not chronicled.
        var d = RelNotable(w, s, 0.1, zero); var e2 = RelNotable(w, s, 0.1, alt);
        RelationSystem.Step(w);
        Set(d, e2, 0.7);
        int before = Bonds(w, "friends");
        w.Season += 4; RelationSystem.Step(w);
        Check(RelationSystem.HasBond(d, e2.Id, Bond.Friend) && Bonds(w, "friends") == before, "minor notables become friends without a chronicle entry");
        var f = RelationSystem.Friend(w, a);
        Check(f != null && RelationSystem.Rival(w, d) != a, "Friend and Rival helpers answer");
    }

    static void Test_RelationsMarriage()
    {
        var w = RelWorld(304);
        int s = w.Settlements[0].Id;
        var a1 = RelNotable(w, s, 0.6); a1.HouseId = a1.Id;
        var a2 = RelNotable(w, s, 0.3, null, null, a1.Id);
        var b1 = RelNotable(w, s, 0.7); b1.HouseId = b1.Id;
        var b2 = RelNotable(w, s, 0.2, null, null, b1.Id);
        var loner = RelNotable(w, s, 0.1);
        RelationSystem.OnRise(w, a2); RelationSystem.OnRise(w, b2);
        Check(RelationSystem.HasBond(a2, a1.Id, Bond.Kin) && RelationSystem.HasBond(a1, a2.Id, Bond.Kin), "a rising member is kin to their house");
        RelationSystem.Step(w);
        var m = RelationSystem.BestMatch(w, a1);
        Check(m != null && m.HouseId != a1.HouseId, "the best match is of another house");
        Check(m == b1, "and prefers standing (the head of the other house)");
        int married0 = Bonds(w, "married");
        RelationSystem.Marry(w, a1, b1, 0);
        Check(a1.SpouseId == b1.Id && b1.SpouseId == a1.Id, "spouses both ways");
        Check(RelationSystem.HasBond(a1, b1.Id, Bond.Spouse | Bond.Kin), "spouse bond");
        Check(RelationSystem.HasBond(a2, b2.Id, Bond.Kin) && RelationSystem.HasBond(b2, a2.Id, Bond.Kin) && RelationSystem.HasBond(a2, b1.Id, Bond.Kin), "the two houses become kin");
        Check(!RelationSystem.HasBond(loner, a1.Id, Bond.Kin), "outsiders are not kin");
        Check(Bonds(w, "married") == married0 + 1, "the marriage is chronicled");
        Check(RelationSystem.BestMatch(w, a1) == null, "a married character has no match");
        var mm = RelationSystem.BestMatch(w, loner);
        Check(mm == null || (mm.SpouseId <= 0 && mm != loner), "matches are unmarried");
        Check(RelationSystem.Kin(w, a2).Contains(b2) && RelationSystem.Loyal(w, a2, a1), "Kin and Loyal follow the marriage");
        // A widow: the spouse's end clears the marriage on the living side.
        b1.Status = CharacterStatus.Dead; b1.EndSeason = w.Season; w.Settlements[s - 1].Notables.Remove(b1); w.LivingNotables--;
        RelationSystem.OnEnd(w, b1);
        Check(a1.SpouseId == -1, "the spouse is widowed");
    }

    static void Test_RelationsFeuds()
    {
        var w = RelWorld(305);
        int s = w.Settlements[0].Id;
        var set = w.Settlements[s - 1];
        var victim = RelNotable(w, s, 0.8); victim.HouseId = victim.Id;
        var brother = RelNotable(w, s, 0.6, null, null, victim.Id);
        var hostile = new double[w.Defs.Axes.Length]; for (int i = 0; i < hostile.Length; i++) hostile[i] = i % 2 == 0 ? 1.85 : -1.85;
        var killer = RelNotable(w, s, 0.8, hostile); killer.HouseId = killer.Id;
        var nephew = RelNotable(w, s, 0.3, null, null, killer.Id);
        RelationSystem.OnRise(w, brother);
        RelationSystem.Step(w);
        // An assassination, as ActionSystem and Simulator.Kill record it.
        var asn = w.NewEvent(WorldEventType.Assassination, set, 0); asn.CharacterId = killer.Id; asn.OtherCharacter = victim.Id; asn.Detail = "killed";
        victim.Status = CharacterStatus.Dead; victim.EndSeason = w.Season;
        var death = w.NewEvent(WorldEventType.Death, set, 0); death.CharacterId = victim.Id; death.Causes.Add(asn.Id);
        set.Notables.Remove(victim); w.LivingNotables--;
        int rivals0 = Bonds(w, "rivals");
        RelationSystem.OnEnd(w, victim);
        var vr = RelationSystem.Get(victim, killer.Id);
        Check(vr != null && vr.Opinion == -1 && vr.Cause == asn.Id, "the victim's last view of the killer is hatred, citing the killing");
        Check(RelationSystem.Opinion(brother, killer.Id) <= -0.5 && RelationSystem.HasBond(brother, killer.Id, Bond.Rival), "the victim's kin turn on the killer");
        var rv = w.Chronicle.LastOrDefault(e => e.Type == WorldEventType.Bond && e.Detail == "rivals");
        Check(Bonds(w, "rivals") == rivals0 + 1 && rv.CharacterId == brother.Id && rv.OtherCharacter == killer.Id && rv.Causes.Contains(asn.Id), "the new rivalry is chronicled, citing the killing");
        // An heir rising later inherits the feud.
        w.Season += 40;
        var heir = RelNotable(w, s, 0.4, null, null, victim.Id); heir.HeirOf = victim.Id;
        int feud0 = Bonds(w, "feud inherited");
        RelationSystem.OnRise(w, heir);
        Check(RelationSystem.Opinion(heir, killer.Id) <= w.Params.FeudInherit * -1 + 1e-9, "the heir inherits the house's feud with the killer (" + RelationSystem.Opinion(heir, killer.Id).ToString("F2") + ")");
        Check(RelationSystem.Opinion(killer, heir.Id) < 0, "and the killer distrusts the heir");
        Check(Bonds(w, "feud inherited") > feud0, "the inherited feud is chronicled");
        var fe = w.Chronicle.Last(e => e.Type == WorldEventType.Bond && e.Detail == "feud inherited");
        Check(fe.Causes.Contains(asn.Id), "citing the old wrong");
        Check(RelationSystem.Feuds(w, heir).Contains(killer), "Feuds lists the wrongdoer");
        // With the killer dead, the feud passes to the killer's house.
        killer.Status = CharacterStatus.Dead; killer.EndSeason = w.Season; set.Notables.Remove(killer); w.LivingNotables--;
        RelationSystem.OnEnd(w, killer);
        var heir2 = RelNotable(w, s, 0.4, null, null, victim.Id);
        RelationSystem.OnRise(w, heir2);
        Check(RelationSystem.Opinion(heir2, nephew.Id) < -0.3, "with the wrongdoer dead the feud falls on their house's living members");
        Check(!RelationSystem.Feuds(w, heir2).Any(x => x.HouseId == heir2.HouseId), "no feud within one's own house");
    }

    static void Test_RelationsPatrons()
    {
        var w = RelWorld(306);
        int s = w.Settlements[0].Id;
        var pa = RelNotable(w, s, 0.9); var c1 = RelNotable(w, s, 0.3); var c2 = RelNotable(w, s, 0.2);
        RelationSystem.Step(w);
        RelationSystem.Get(c1, pa.Id).Opinion = 0.3; RelationSystem.Get(c2, pa.Id).Opinion = 0.2;
        var pr = RelationSystem.Prospect(w, pa);
        Check(pr == c1, "the prospect is a weaker notable who likes the patron (best first)");
        RelationSystem.SetPatron(w, c1, pa, 0);
        RelationSystem.SetPatron(w, c2, pa, 0);
        Check(c1.PatronId == pa.Id && pa.Clients.Contains(c1.Id) && pa.Clients.Contains(c2.Id), "client.PatronId and patron.Clients agree");
        Check(RelationSystem.HasBond(c1, pa.Id, Bond.Patron) && RelationSystem.HasBond(pa, c1.Id, Bond.Client), "Patron and Client bonds from each side");
        Check(RelationSystem.Prospect(w, pa) == null, "clients are not prospects again");
        RelationSystem.SetPatron(w, pa, c1, 0);
        Check(pa.PatronId == -1, "no patronage cycles");
        Check(RelationSystem.Patron(w, c1) == pa && RelationSystem.Clients(w, pa).Count == 2, "Patron and Clients helpers");
        Check(RelationSystem.Backers(w, pa) >= c1.Standing + c2.Standing - 1e-9, "backers count the clients' standing");
        Check(RelationSystem.Loyal(w, c1, pa), "a client is loyal to a liked patron");
        // Favours paid.
        pa.Wealth = 100;
        double op0 = RelationSystem.Opinion(c1, pa.Id);
        w.Season += 4; RelationSystem.Step(w);
        Check(c1.Wealth > 0 && c2.Wealth > 0 && pa.Wealth < 100, "a rich patron pays favours (" + c1.Wealth.ToString("F1") + " each)");
        Near(100 - pa.Wealth, c1.Wealth + c2.Wealth, 1e-9, "the favours are conserved");
        Check(RelationSystem.Opinion(c1, pa.Id) > op0 && c1.PatronId == pa.Id, "paid clients like the patron more and stay");
        // Unpaid: regard falls until a client turns.
        pa.Wealth = 0;
        RelationSystem.Get(c1, pa.Id).Opinion = -0.35;
        int betrayed0 = Bonds(w, "betrayed");
        double pv0 = RelationSystem.Opinion(pa, c1.Id);
        w.Season += 4; RelationSystem.Step(w);
        Check(c1.PatronId == -1 && !pa.Clients.Contains(c1.Id), "an unpaid client who turns on the patron leaves");
        Check(!RelationSystem.HasBond(c1, pa.Id, Bond.Patron) && !RelationSystem.HasBond(pa, c1.Id, Bond.Client), "and the bonds are cleared both ways");
        Check(Bonds(w, "betrayed") == betrayed0 + 1, "the betrayal is chronicled");
        Check(RelationSystem.Opinion(pa, c1.Id) < pv0 + w.Params.BetrayedOpinion / 2, "the patron resents it (" + pv0.ToString("F2") + " -> " + RelationSystem.Opinion(pa, c1.Id).ToString("F2") + ")");
        int years = 0;
        while (c2.PatronId == pa.Id && years < 40) { w.Season += 4; RelationSystem.Step(w); years++; }
        Check(c2.PatronId == -1 && pa.Clients.Count == 0, "a patron who never pays loses every client (" + years + " years)");
        // A patron's end frees the clients.
        RelationSystem.SetPatron(w, c2, pa, 0);
        pa.Status = CharacterStatus.Dead; pa.EndSeason = w.Season; w.Settlements[s - 1].Notables.Remove(pa); w.LivingNotables--;
        RelationSystem.OnEnd(w, pa);
        Check(c2.PatronId == -1 && !RelationSystem.HasBond(c2, pa.Id, Bond.Patron), "a dead patron's clients are free");
    }

    static void Test_RelationsBounded()
    {
        var w = RelWorld(307);
        var p = w.Params;
        int s = w.Settlements[0].Id;
        var a = RelNotable(w, s, 0.9);
        var kin = RelNotable(w, s, 0.1); a.HouseId = a.Id; kin.HouseId = a.Id; RelationSystem.OnRise(w, kin);
        var others = new List<Character>();
        for (int i = 0; i < 25; i++) { var o = RelNotable(w, w.Settlements[1 + i % (w.Settlements.Count - 1)].Id, 0.2); others.Add(o); RelationSystem.Ensure(w, a, o); }
        Check(a.Relations.Count > p.MaxTies, "many ties before trimming (" + a.Relations.Count + ")");
        w.Season += 4 * (p.ForgetYears + 1);
        RelationSystem.Step(w);
        Check(a.Relations.Count <= p.MaxTies, "trimmed to MaxTies (" + a.Relations.Count + ")");
        Check(RelationSystem.HasBond(a, kin.Id, Bond.Kin), "kin ties are kept");
        Check(a.Relations.Select(r => r.Other).SequenceEqual(a.Relations.Select(r => r.Other).OrderBy(x => x)), "ties stay sorted");
        // A crowded town: everyone meets at most TownMeetCap others there.
        var w2 = RelWorld(308);
        int t = w2.Settlements[0].Id;
        var crowd = new List<Character>();
        for (int i = 0; i < 20; i++) crowd.Add(RelNotable(w2, t, 0.05 * i));
        RelationSystem.Step(w2);
        Check(crowd.All(c => c.Relations.Count <= Math.Max(p.TownMeetCap - 1, 0)), "a crowded town's meetings are capped");
        Check(crowd.Count(c => c.Relations.Count == 0) == 20 - p.TownMeetCap, "only the strongest meet");
    }

    static World _relWorldA, _relWorldB;

    static void Test_RelationsLoop()
    {
        var w = _relWorldA = SmallWorld(311, 20);
        Simulator.Run(w, 4 * 150);
        var p = w.Params;
        var notables = w.Characters.Where(c => c.RoseSeason >= 0).ToList();
        int ties = notables.Sum(c => c.Relations.Count);
        Check(ties > 0, "notables meet over 150 years (" + ties + " ties among " + notables.Count + ")");
        bool self = false, sorted = true, bounded = true, dated = true, consistent = true, kinOk = true;
        int asym = 0, pairs = 0; double diff = 0; int over = 0;
        foreach (var c in notables)
        {
            for (int i = 0; i < c.Relations.Count; i++)
            {
                var r = c.Relations[i];
                if (r.Other == c.Id) self = true;
                if (i > 0 && c.Relations[i - 1].Other >= r.Other) sorted = false;
                if (r.Opinion < -1 || r.Opinion > 1 || double.IsNaN(r.Opinion)) bounded = false;
                var o = w.CharacterById(r.Other);
                if (r.Since < Math.Max(c.RoseSeason, o.RoseSeason) - 4) dated = false;
                var q = RelationSystem.Get(o, c.Id);
                if (q != null && c.Alive && o.Alive && c.Id < o.Id) { pairs++; diff += Math.Abs(q.Opinion - r.Opinion); if (Math.Abs(q.Opinion - r.Opinion) > 0.5) asym++; }
                if ((r.Bonds & Bond.Kin) != 0 && q != null && (q.Bonds & Bond.Kin) == 0) kinOk = false;
            }
            if (c.Alive && c.Relations.Count(r => (r.Bonds & (Bond.Kin | Bond.Spouse | Bond.Patron | Bond.Client)) == 0) > p.MaxTies + 2) over++;
            if (c.Alive && c.PatronId > 0 && !w.CharacterById(c.PatronId).Clients.Contains(c.Id)) consistent = false;
            if (c.Alive) foreach (int id in c.Clients) { var cl = w.CharacterById(id); if (cl.Alive && cl.PatronId != c.Id) consistent = false; }
        }
        Check(!self && sorted && bounded, "no self ties; sorted; opinions within -1..1");
        Check(dated, "no tie predates both characters' rise (lazy)");
        Check(over == 0, "living notables' plain ties stay within MaxTies (plus the year's few new ones)");
        Check(consistent, "patrons and clients agree both ways");
        Check(kinOk, "kin ties are kin from both sides");
        Check(pairs == 0 || diff / pairs < 0.25, "opinions are symmetric-ish (mean gap " + (pairs > 0 ? diff / pairs : 0).ToString("F3") + " over " + pairs + " living pairs, " + asym + " above 0.5)");
        int bondsEv = w.Chronicle.Count(e => e.Type == WorldEventType.Bond);
        Check(bondsEv < 150, "the chronicle stays small (" + bondsEv + " Bond events in 150 years)");
        Check(w.Chronicle.Where(e => e.Type == WorldEventType.Bond).All(e => e.CharacterId > 0 && e.OtherCharacter > 0 && e.CharacterId != e.OtherCharacter && e.Detail != null && !e.Detail.Any(char.IsDigit)), "Bond events name two characters and keep ids out of Detail");
        var b = _relWorldB = SmallWorld(311, 20);
        Simulator.Run(b, 4 * 150);
        Check(w.StateHash() == b.StateHash(), "deterministic: same seed, same state (ties included in the hash)");
        var ea = w.Chronicle.Where(e => e.Type == WorldEventType.Bond).Select(e => e.Season + e.Detail + e.CharacterId + "/" + e.OtherCharacter);
        var eb = b.Chronicle.Where(e => e.Type == WorldEventType.Bond).Select(e => e.Season + e.Detail + e.CharacterId + "/" + e.OtherCharacter);
        Check(ea.SequenceEqual(eb), "the same Bond events");
        var off = SmallWorld(311, 20, q => q.RelationsEnabled = false);
        Simulator.Run(off, 4 * 150);
        Check(off.Characters.All(c => c.Relations.Count == 0 || c.Relations.All(r => (r.Bonds & (Bond.Friend | Bond.Rival)) == 0)) && off.Chronicle.Count(e => e.Type == WorldEventType.Bond && e.Detail != "married" && e.Detail != "widowed" && e.Detail != "patron" && e.Detail != "betrayed") == 0, "RelationsEnabled = false: no meetings, friendships or rivalries (marriages and patrons are decisions)");
    }
}
