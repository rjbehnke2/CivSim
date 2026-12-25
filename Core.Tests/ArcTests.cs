using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

// Character AI (M12, DESIGN 6.23): Arc tests. The story of people's choices: decisions, ambitions, ties and
// assassinations told in words with their reasons, Why? reaching back through motives, biographies with arcs.
// Built on hand-made characters and events, so they don't depend on how often the simulation produces them.
public static partial class Program
{
    static void ArcTests()
    {
        Run("Arcs: every new event type renders a sentence with names and no ids", Test_ArcEventText);
        Run("Arcs: Why? on a decision reaches its ambition's cause, its grudge and its patron", Test_ArcWhy);
        Run("Arcs: timeline scores keep routine decisions low and drama high", Test_ArcTimeline);
        Run("Arcs: an ambitious life reads as goal, struggle, outcome and verdict", Test_ArcBiography);
        Run("Arcs: lives without ambitions keep their shape, plus their ties", Test_ArcPlainShape);
        Run("Arcs: telling the story of people's choices leaves the world unchanged", Test_ArcReadOnly);
    }

    static readonly Regex RawId = new Regex(@"#\d|character \d|polity \d|settlement \d|System\.|\(null\)");

    /// <summary>A synthetic world (3 settlements, empty chronicle, year 300) with one chiefdom over settlements 1-2.</summary>
    static World ArcWorld()
    {
        var w = SyntheticStoryWorld();
        var pol = new Polity { Id = w.Polities.Count + 1, Government = Government.Chiefdom, Capital = 1, Origin = 1, FoundedSeason = 0 };
        pol.Members.Add(1); pol.Members.Add(2);
        w.Polities.Add(pol);
        return w;
    }

    static Character ArcChar(World w, int settlement, int birthYear, CharacterRole role = CharacterRole.Rebel)
    {
        var d = w.Defs;
        var c = new Character
        {
            Id = w.Characters.Count + 1, CohortOrigin = new CohortKey(settlement, 3, 0, 0, 0), Settlement = settlement,
            BirthSeason = 4 * birthYear, RoseSeason = 4 * (birthYear + 20), AgeYears = (w.Season - 4 * birthYear) / 4, Role = role,
            BaseAxes = new double[d.Axes.Length], Traits = new int[0], SkillLevels = new double[d.Skills.Length], Passions = new byte[d.Skills.Length],
        };
        w.Characters.Add(c);
        return c;
    }

    static WorldEvent ArcEvent(World w, WorldEventType type, int year, Character actor, params ulong[] causes)
    {
        var e = AddEvent(w, type, 4 * year, actor != null ? actor.Settlement : 1, causes);
        e.Severity = 0;
        if (actor != null) e.CharacterId = actor.Id;
        return e;
    }

    static bool CleanText(string s) { return s.Length > 8 && !RawId.IsMatch(s) && !s.Contains("  ") && !s.Contains(" ,") && !s.Contains(".."); }

    static void Test_ArcEventText()
    {
        var w = ArcWorld();
        var a = ArcChar(w, 1, 240); var b = ArcChar(w, 2, 245); var patron = ArcChar(w, 1, 230, CharacterRole.Merchant);
        a.PatronId = patron.Id; patron.Clients.Add(a.Id);
        string pol = Names.Polity(w, 1), town2 = Names.Settlement(w, 2), aName = Names.Given(w, a.Id), bName = Names.Given(w, b.Id), pName = Names.Given(w, patron.Id);
        var raid = AddEvent(w, WorldEventType.Raid, 4 * 250, 1); raid.OtherParty = w.Params.RaiderPartyBase + 3; raid.Deaths = 40;
        var amb = ArcEvent(w, WorldEventType.Ambition, 255, a, raid.Id); amb.Reason = "power"; amb.Detail = "took up"; amb.Polity = 1;
        var pdec = ArcEvent(w, WorldEventType.Decision, 256, patron); pdec.Action = "BackRuler"; pdec.Reason = "temperament"; pdec.Polity = 1;

        // Decisions: every action, every reason, every kind of target and outcome.
        var reasons = new[] { "ambition", "revenge", "need of safety", "need of wealth", "need of status", "need of belonging", "temperament", "loyalty", "fear", null };
        var details = new[] { null, "failed", "succeeded", "with 1,200 settlers", "the law passed" };
        bool decOk = true, targetsOk = true, reasonsOk = true; int n = 0;
        var samples = new List<string>();
        foreach (ActionKind k in Enum.GetValues(typeof(ActionKind)))
            for (int ri = 0; ri < reasons.Length; ri++)
            {
                var e = ArcEvent(w, WorldEventType.Decision, 260, a);
                e.Action = k.ToString(); e.Reason = reasons[ri]; e.Detail = details[(ri + (int)k) % details.Length];
                int t = (ri + (int)k) % 3;
                if (t == 0) e.Polity = 1; else if (t == 1) e.OtherParty = 2; else e.OtherCharacter = b.Id;
                if (e.Reason == "ambition") e.Causes.Add(amb.Id);
                else if (e.Reason == "revenge") e.Causes.Add(raid.Id);
                else if (e.Reason == "loyalty") e.Causes.Add(pdec.Id);
                var x = new StoryIndex(w);
                string s = EventText.Sentence(x, e), no = EventText.Noun(x, e), sh = EventText.Short(x, e);
                n++;
                decOk &= CleanText(s) && CleanText(no) && CleanText(sh) && s.Contains(aName) && no.Contains(aName);
                if (!(CleanText(s) && CleanText(no))) Console.WriteLine("  BAD: " + s + " | " + no);
                // Targets are named where the action takes one.
                bool takesChar = k == ActionKind.Marry || k == ActionKind.Assassinate || k == ActionKind.PlotCoup || k == ActionKind.BackRuler;
                bool takesPol = k == ActionKind.SeekPower || k == ActionKind.PushLaw || k == ActionKind.UrgeWar || k == ActionKind.Defect || k == ActionKind.PlotCoup || k == ActionKind.BackRuler || k == ActionKind.LeadRaid;
                bool takesTown = k == ActionKind.RallyUnrest || k == ActionKind.Recruit || k == ActionKind.Invest || k == ActionKind.LeadSettlers || k == ActionKind.FundTemple
                    || k == ActionKind.GiveAlms || k == ActionKind.Preach || k == ActionKind.FoundFaith || k == ActionKind.Persecute || k == ActionKind.LeadRaid || k == ActionKind.SeekPower;
                if (t == 2 && takesChar) targetsOk &= s.Contains(bName);
                if (t == 0 && takesPol) targetsOk &= s.Contains(pol);
                if (t == 1 && takesTown) targetsOk &= s.Contains(town2);
                switch (e.Reason)
                {
                    case "ambition": reasonsOk &= s.Contains("out of ambition to rule " + pol); break;
                    case "revenge": reasonsOk &= s.Contains("in revenge for the raid on") && s.Contains(Names.Raiders(w, raid.OtherParty)); break;
                    case "need of safety": reasonsOk &= s.Contains("for want of safety"); break;
                    case "need of belonging": reasonsOk &= s.Contains("for want of belonging"); break;
                    case "temperament": reasonsOk &= s.Contains("by temperament"); break;
                    case "loyalty": reasonsOk &= s.Contains("out of loyalty to " + pName); break;
                    case "fear": reasonsOk &= s.Contains("out of fear"); break;
                }
                if (e.Detail == "failed") reasonsOk &= s.Contains("it failed");
                if ((k == ActionKind.PlotCoup || k == ActionKind.Marry || k == ActionKind.Preach || k == ActionKind.Defect) && ri < 2 || (k == ActionKind.GiveAlms && ri == 8)) samples.Add(s);
            }
        Check(decOk, "all " + n + " decisions (20 actions x 10 reasons) have a clean sentence and noun naming the actor");
        Check(targetsOk, "their targets (people, polities, towns) are named");
        Check(reasonsOk, "reasons read as facts: out of ambition to rule.., in revenge for.., for want of.., by temperament, out of loyalty to.., out of fear");
        var unknown = ArcEvent(w, WorldEventType.Decision, 261, a); unknown.Action = "Juggle"; unknown.Reason = "whim";
        Check(CleanText(EventText.Sentence(new StoryIndex(w), unknown)), "an unknown action or reason still reads");

        // Ambitions: every kind, every outcome.
        bool ambOk = true;
        var kinds = new[] { "power", "wealth", "faith", "revenge", "glory", "protect" };
        var outcomes = new[] { "took up", "achieved", "gave up", "failed" };
        var coup = ArcEvent(w, WorldEventType.Coup, 270, a); coup.Polity = 1;
        foreach (var kind in kinds)
            foreach (var oc in outcomes)
            {
                var e = ArcEvent(w, WorldEventType.Ambition, 265, a, oc == "took up" ? raid.Id : coup.Id);
                e.Reason = kind; e.Detail = oc;
                if (kind == "power") e.Polity = 1;
                if (kind == "revenge") e.OtherCharacter = b.Id;
                if (kind == "protect") e.OtherParty = 2;
                var x = new StoryIndex(w);
                string s = EventText.Sentence(x, e), no = EventText.Noun(x, e);
                bool good = CleanText(s) && CleanText(no) && s.Contains(aName);
                good &= kind == "power" ? s.Contains("to rule " + pol) : kind == "wealth" ? s.Contains("to grow rich") : kind == "faith" ? s.Contains("to spread")
                    : kind == "revenge" ? (oc == "took up" ? s.Contains("to avenge the raid on") : s.Contains("to avenge the raid on") || s.Contains("to take revenge on " + Names.Character(w, b.Id))) : kind == "glory" ? s.Contains("to win glory") : s.Contains("to protect " + town2);
                good &= oc == "took up" ? s.Contains(" set out ") : oc == "achieved" ? s.Contains("achieved the ambition") && s.Contains("through the coup")
                    : oc == "gave up" ? s.Contains("gave up the ambition") : s.Contains("failed in the ambition");
                if (!good) Console.WriteLine("  BAD: " + s);
                ambOk &= good;
                if (oc == "took up" || (kind == "power" && oc == "achieved")) samples.Add(s);
            }
        Check(ambOk, "every ambition (6 kinds x 4 outcomes) reads with its goal and outcome");

        // Bonds and assassinations: every Detail.
        bool bondOk = true;
        foreach (var d in new[] { "friends", "rivals", "married", "patron", "feud inherited", "betrayed", "reconciled", "sworn brothers" })
        {
            var e = ArcEvent(w, WorldEventType.Bond, 266, a); e.OtherCharacter = b.Id; e.Detail = d;
            var x = new StoryIndex(w);
            string s = EventText.Sentence(x, e), no = EventText.Noun(x, e);
            bondOk &= CleanText(s) && CleanText(no) && s.Contains(aName) && s.Contains(bName) && no.Contains(aName) && no.Contains(bName);
            samples.Add(s);
        }
        Check(bondOk, "every bond names both people");
        bool assOk = true;
        foreach (var d in new[] { "killed", "failed", "failed and was executed" })
        {
            var e = ArcEvent(w, WorldEventType.Assassination, 267, a); e.OtherCharacter = b.Id; e.Detail = d; e.Deaths = d == "killed" ? 1 : 0;
            var x = new StoryIndex(w);
            string s = EventText.Sentence(x, e), no = EventText.Noun(x, e);
            assOk &= CleanText(s) && CleanText(no) && s.Contains(aName) && s.Contains(bName) && (d == "killed" ? s.Contains("killed") : s.Contains("failed")) && (d != "failed and was executed" || s.Contains("was executed"));
            samples.Add(s);
        }
        Check(assOk, "every assassination outcome names plotter and victim");
        var death = ArcEvent(w, WorldEventType.Death, 267, b); death.Detail = "assassinated aged 22";
        Check(EventText.Sentence(new StoryIndex(w), death).Contains("was assassinated at 22"), "an assassination death reads in the passive");
        // No character recorded at all: still fine.
        var orphan = AddEvent(w, WorldEventType.Assassination, 4 * 268, 1); orphan.Detail = "killed";
        Check(CleanText(EventText.Sentence(new StoryIndex(w), orphan)), "an assassination with nobody recorded still reads");
        foreach (var s in samples.Take(40).Where((s, i) => i % 3 == 0)) Console.WriteLine("  e.g. " + s);
    }

    static void Test_ArcWhy()
    {
        var w = ArcWorld();
        var a = ArcChar(w, 1, 240); var patron = ArcChar(w, 2, 230, CharacterRole.Merchant); var client = ArcChar(w, 2, 250);
        var kara = ArcChar(w, 1, 210); a.HeirOf = kara.Id; a.HouseId = kara.Id;
        var raid = AddEvent(w, WorldEventType.Raid, 4 * 250, 1); raid.OtherParty = w.Params.RaiderPartyBase + 1; raid.Deaths = 300;
        var famine = AddEvent(w, WorldEventType.Famine, 4 * 249, 1);
        raid.Causes.Add(famine.Id);
        var amb = ArcEvent(w, WorldEventType.Ambition, 255, a, raid.Id); amb.Reason = "power"; amb.Detail = "took up"; amb.Polity = 1;
        var dec = ArcEvent(w, WorldEventType.Decision, 258, a, amb.Id); dec.Action = "PlotCoup"; dec.Reason = "ambition"; dec.Polity = 1;
        var x = new StoryIndex(w);
        string why = Explain.Why(x, dec.Id);
        Check(HasId(why, amb.Id) && HasId(why, raid.Id) && HasId(why, famine.Id), "Why? on a decision lists its ambition, the ambition's cause and what lay behind it");
        Check(why.Contains("Motive: " + Names.Given(w, a.Id) + " acted out of ambition to rule " + Names.Polity(w, 1)) && why.Contains("had taken up that ambition in year 255, after the raid on"),
            "and says the motive in words, back to the ambition's cause");
        Console.WriteLine("  " + string.Join("\n  ", why.Split('\n').Take(5)));

        // Revenge for a forebear's assassination, through a revenge ambition.
        var killer = ArcChar(w, 3, 235);
        var ass = ArcEvent(w, WorldEventType.Assassination, 252, killer); ass.OtherCharacter = kara.Id; ass.Detail = "killed"; ass.Deaths = 1; ass.Settlement = 1;
        var kd = ArcEvent(w, WorldEventType.Death, 252, kara, ass.Id); kd.Detail = "assassinated aged 42";
        var rev = ArcEvent(w, WorldEventType.Ambition, 253, a, ass.Id); rev.Reason = "revenge"; rev.Detail = "took up"; rev.OtherCharacter = killer.Id;
        var strike = ArcEvent(w, WorldEventType.Decision, 260, a, rev.Id); strike.Action = "Assassinate"; strike.Reason = "revenge"; strike.OtherCharacter = killer.Id; strike.Detail = "failed";
        x = new StoryIndex(w);
        string rs = EventText.Sentence(x, rev), ss = EventText.Sentence(x, strike), rwhy = Explain.Why(x, strike.Id);
        Check(rs.Contains("to avenge their forebear " + Names.Given(w, kara.Id)), "a revenge ambition names the forebear: " + rs);
        Check(ss.Contains("in revenge for the assassination of " + Names.Given(w, kara.Id)), "and the act of revenge names the wrong: " + ss);
        Check(HasId(rwhy, ass.Id) && HasId(rwhy, rev.Id), "Why? on the act of revenge reaches the original killing");

        // Loyalty: a client acts for a patron.
        client.PatronId = patron.Id;
        var pd = ArcEvent(w, WorldEventType.Decision, 270, patron); pd.Action = "UrgeWar"; pd.Reason = "temperament"; pd.Polity = 1;
        var cd = ArcEvent(w, WorldEventType.Decision, 270, client, pd.Id); cd.Action = "UrgeWar"; cd.Reason = "loyalty"; cd.Polity = 1;
        string lwhy = Explain.Why(new StoryIndex(w), cd.Id);
        Check(lwhy.Contains("out of loyalty to " + Names.Given(w, patron.Id)) && HasId(lwhy, pd.Id) && lwhy.Contains("came first"), "a client's decision explains itself through the patron's");

        // No recorded cause: the motive is the explanation.
        var lone = ArcEvent(w, WorldEventType.Decision, 271, client); lone.Action = "GiveAlms"; lone.Reason = "temperament";
        string lw = Explain.Why(new StoryIndex(w), lone.Id);
        Check(lw.Contains("Why: the chronicle names no earlier event. Motive:") && lw.Contains("by temperament"), "a decision without causes is explained by its motive");
        // Who: the ambition at the time.
        Check(Explain.Why(new StoryIndex(w), strike.Id).Contains("had set out"), "Who mentions the ambition the person was pursuing");
    }

    static void Test_ArcTimeline()
    {
        var w = ArcWorld();
        var a = ArcChar(w, 1, 240, CharacterRole.Ruler); var b = ArcChar(w, 2, 240, CharacterRole.Ruler);
        var plot = ArcEvent(w, WorldEventType.Decision, 260, a); plot.Action = "PlotCoup"; plot.Reason = "ambition"; plot.Polity = 1;
        var coup = ArcEvent(w, WorldEventType.Coup, 261, a, plot.Id); coup.Polity = 1;
        var plot2 = ArcEvent(w, WorldEventType.Decision, 262, b); plot2.Action = "PlotCoup"; plot2.Reason = "ambition"; plot2.Polity = 1;
        var alms = ArcEvent(w, WorldEventType.Decision, 262, b); alms.Action = "GiveAlms"; alms.Reason = "temperament";
        var defect = ArcEvent(w, WorldEventType.Decision, 263, b); defect.Action = "Defect"; defect.Reason = "fear"; defect.Polity = 1;
        var ach = ArcEvent(w, WorldEventType.Ambition, 261, a, coup.Id); ach.Reason = "power"; ach.Detail = "achieved"; ach.Polity = 1;
        var took = ArcEvent(w, WorldEventType.Ambition, 255, a); took.Reason = "power"; took.Detail = "took up"; took.Polity = 1;
        var kill = ArcEvent(w, WorldEventType.Assassination, 264, b); kill.OtherCharacter = a.Id; kill.Detail = "killed"; kill.Deaths = 1;
        var miss = ArcEvent(w, WorldEventType.Assassination, 264, b); miss.OtherCharacter = a.Id; miss.Detail = "failed";
        var friends = ArcEvent(w, WorldEventType.Bond, 264, b); friends.OtherCharacter = a.Id; friends.Detail = "friends";
        var x = new StoryIndex(w);
        double S(WorldEvent e) => Timeline.Significance(x, e);
        Console.WriteLine("  scores: coup plot that worked " + S(plot).ToString("F2") + ", plot " + S(plot2).ToString("F2") + ", alms " + S(alms).ToString("F2") + ", defection " + S(defect).ToString("F2")
            + ", ruler's ambition achieved " + S(ach).ToString("F2") + ", taken up " + S(took).ToString("F2") + ", assassination " + S(kill).ToString("F2") + ", failed attempt " + S(miss).ToString("F2") + ", friends " + S(friends).ToString("F2"));
        Check(S(alms) <= 0.3 && S(plot2) <= 0.5 && S(friends) <= 0.3 && S(took) < 1, "routine decisions, ties and ambitions taken up score low");
        Check(S(plot) >= 2 && S(defect) >= 1.4 && S(ach) >= 2 && S(kill) >= 2.2 && S(kill) > S(miss), "plots that became coups, defections, rulers' ambitions achieved and assassinations score high");
        var sec = Timeline.Build(x, new TimelineOptions { FromYear = 250, ToYear = 269, BucketYears = 20 });
        Check(sec.Count == 1 && sec[0].Summary.Contains("2 assassinations and attempts") && sec[0].Summary.Contains("notables' decisions") && sec[0].Summary.Contains("ambitions"),
            "section summaries count them: " + sec[0].Summary);
        var picks = sec[0].Entries.Select(t => t.Event).ToList();
        Check(picks.Contains(kill) && picks.Contains(plot) && sec[0].Entries.All(t => CleanText(t.Text)), "the timeline picks the dramatic ones and tells them cleanly");
    }

    /// <summary>A synthetic life: a rebel who rose in a riot, set out to rule the chiefdom, married, made a rival,
    /// plotted, took power in a coup and so achieved the ambition.</summary>
    static Character ArcRuler(World w, out Character rival)
    {
        var a = ArcChar(w, 1, 230);
        rival = ArcChar(w, 2, 232);
        var spouse = ArcChar(w, 2, 235);
        var riot = AddEvent(w, WorldEventType.Riot, 4 * 250, 1); riot.CharacterId = a.Id;
        var promo = ArcEvent(w, WorldEventType.Promotion, 250, a, riot.Id);
        var took = ArcEvent(w, WorldEventType.Ambition, 252, a, promo.Id); took.Reason = "power"; took.Detail = "took up"; took.Polity = 1;
        a.Ambition = AmbitionKind.Power; a.AmbitionTarget = 1; a.AmbitionSince = took.Season; a.AmbitionEvent = took.Id;
        var marry = ArcEvent(w, WorldEventType.Decision, 254, a, took.Id); marry.Action = "Marry"; marry.Reason = "ambition"; marry.OtherCharacter = spouse.Id;
        var wed = ArcEvent(w, WorldEventType.Bond, 254, a, marry.Id); wed.OtherCharacter = spouse.Id; wed.Detail = "married";
        RelationSystem.Marry(w, a, spouse, wed.Id);
        var riv = ArcEvent(w, WorldEventType.Bond, 255, a); riv.OtherCharacter = rival.Id; riv.Detail = "rivals";
        RelationSystem.Ensure(w, a, rival).Bonds |= Bond.Rival; RelationSystem.Get(a, rival.Id).Opinion = -0.7;
        for (int y = 256; y < 262; y++) { var alms = ArcEvent(w, WorldEventType.Decision, y, a, took.Id); alms.Action = "Recruit"; alms.Reason = "ambition"; }
        var seek = ArcEvent(w, WorldEventType.Decision, 262, a, took.Id); seek.Action = "SeekPower"; seek.Reason = "ambition"; seek.Polity = 1;
        var plot = ArcEvent(w, WorldEventType.Decision, 264, a, took.Id); plot.Action = "PlotCoup"; plot.Reason = "ambition"; plot.Polity = 1;
        var coup = ArcEvent(w, WorldEventType.Coup, 265, a, plot.Id); coup.Polity = 1;
        var ach = ArcEvent(w, WorldEventType.Ambition, 265, a, coup.Id); ach.Reason = "power"; ach.Detail = "achieved"; ach.Polity = 1;
        a.Role = CharacterRole.Ruler; a.AmbitionOutcome = 1; a.AmbitionProgress = 1;
        w.Polities[0].Ruler = a.Id;
        return a;
    }

    static void Test_ArcBiography()
    {
        var w = ArcWorld();
        var a = ArcRuler(w, out var rival);
        // An avenger who died with the work undone.
        var kara = ArcChar(w, 2, 200); var v = ArcChar(w, 2, 238); v.HeirOf = kara.Id; v.HouseId = kara.Id;
        var vpromo = ArcEvent(w, WorldEventType.Promotion, 258, v);
        var ass = ArcEvent(w, WorldEventType.Assassination, 259, rival); ass.OtherCharacter = kara.Id; ass.Detail = "killed"; ass.Deaths = 1; ass.Settlement = 2;
        var kd = ArcEvent(w, WorldEventType.Death, 259, kara, ass.Id); kd.Detail = "assassinated aged 59"; kara.Status = CharacterStatus.Dead; kara.EndSeason = kd.Season;
        var rev = ArcEvent(w, WorldEventType.Ambition, 260, v, ass.Id); rev.Reason = "revenge"; rev.Detail = "took up"; rev.OtherCharacter = rival.Id;
        v.Ambition = AmbitionKind.Revenge; v.AmbitionTarget = rival.Id; v.AmbitionTargetKind = GrudgeTarget.Character; v.AmbitionEvent = rev.Id; v.AmbitionSince = rev.Season;
        var feud = ArcEvent(w, WorldEventType.Bond, 260, v, ass.Id); feud.OtherCharacter = rival.Id; feud.Detail = "feud inherited";
        var urge = ArcEvent(w, WorldEventType.Decision, 262, v, rev.Id); urge.Action = "RallyUnrest"; urge.Reason = "revenge";
        var tryk = ArcEvent(w, WorldEventType.Assassination, 266, v); tryk.OtherCharacter = rival.Id; tryk.Detail = "failed and was executed";
        var vd = ArcEvent(w, WorldEventType.Death, 266, v, tryk.Id); vd.Detail = "executed aged 28"; v.Status = CharacterStatus.Dead; v.EndSeason = vd.Season;
        var x = new StoryIndex(w);

        string bio = Biography.Of(x, a.Id);
        int iGoal = bio.IndexOf("The goal\n"), iStr = bio.IndexOf("The struggle\n"), iOut = bio.IndexOf("The outcome\n"), iFate = bio.IndexOf("Fate\n"), iVer = bio.IndexOf("Verdict\n");
        Check(iGoal > 0 && iStr > iGoal && iOut > iStr && iFate > iOut && iVer > iFate, "the ruler's biography has goal, struggle, outcome, fate and verdict in order");
        string goal = bio.Substring(iGoal, iStr - iGoal), str = bio.Substring(iStr, iOut - iStr), outc = bio.Substring(iOut, iFate - iOut), verdict = bio.Substring(iVer);
        Check(goal.Contains("set out to rule " + Names.Polity(w, 1)) && goal.Contains("soon after rising in year 250"), "the goal says what and why");
        Check(str.Contains("plotted against the ruler") && str.Contains("seized power") && str.Contains("married") && str.Contains("Rivals of " + Names.Character(w, rival.Id)),
            "the struggle tells the plot, the coup, the marriage and names the rival");
        Check(str.Contains("lesser deed") && str.Split('\n').Count(l => l.Contains("gathered followers")) < 6, "and keeps to the most significant deeds");
        int iPlot = str.IndexOf("plotted against"), iWed = str.IndexOf("married");
        Check(iWed >= 0 && iPlot > iWed, "struggle lines are told oldest first");
        Check(outc.Contains("achieved the ambition to rule") && outc.Contains("through the coup"), "the outcome says it was achieved and how");
        Check(verdict.Contains("Remembered as the rebel who seized " + Names.Polity(w, 1)), "the verdict: " + verdict.Trim().Split('\n').Last().Trim());
        Check(bio.IndexOf("Rise\n") > 0 && bio.IndexOf("Rise\n") < iGoal && !RawId.IsMatch(bio.Substring(bio.IndexOf('\n')).Replace("  #", "")), "the rise comes first and nothing prints raw ids");
        Console.WriteLine(Indent(bio));

        string vb = Biography.Of(x, v.Id);
        Check(vb.Contains("set out to avenge their forebear " + Names.Given(w, kara.Id)) && vb.Contains("inherited a feud with") && vb.Contains("attempt on the life of"),
            "the avenger's goal and struggle");
        Check(vb.Contains("was still pursuing it at the end") && vb.Contains("Died with their revenge unfinished."), "the avenger died with the revenge unfinished");
        Console.WriteLine(Indent(vb));

        // Every ambition kind and outcome gives a one-line verdict.
        bool verdicts = true; var seen = new HashSet<string>();
        foreach (AmbitionKind k in Enum.GetValues(typeof(AmbitionKind)))
            foreach (int oc in new[] { 1, -1, -2, 0 })
                foreach (bool alive in new[] { true, false })
                {
                    var c = ArcChar(w, 1, 250, k == AmbitionKind.Wealth ? CharacterRole.Merchant : CharacterRole.General);
                    if (!alive) { c.Status = CharacterStatus.Dead; c.EndSeason = 4 * 290; }
                    var arc = new Arc { Kind = k, Season = 4 * 270, Outcome = oc, Polity = 1, Town = 2, Other = rival.Id };
                    string s = Arcs.Verdict(new StoryIndex(w), c, arc);
                    verdicts &= CleanText(s) && s.EndsWith(".") && !s.Contains("\n");
                    seen.Add(s);
                }
        Check(verdicts && seen.Count >= 30, "every ambition x outcome x fate has a one-line verdict (" + seen.Count + " distinct)");
        Check(Names.Ambition(x, a) == "to rule " + Names.Polity(w, 1) && Names.Ambition(w, v).StartsWith("to avenge"), "Names.Ambition gives the goal");

        // Built from the fields alone (no Ambition events): still an arc.
        var f = ArcChar(w, 3, 250); ArcEvent(w, WorldEventType.Promotion, 270, f);
        f.Ambition = AmbitionKind.Protect; f.AmbitionTarget = 3; f.AmbitionSince = 4 * 271; f.AmbitionProgress = 0.5;
        string fb = Biography.Of(new StoryIndex(w), f.Id);
        Check(fb.Contains("set out to protect " + Names.Settlement(w, 3)) && fb.Contains("is still pursuing it, well on the way") && fb.Contains("Still standing guard over " + Names.Settlement(w, 3)),
            "an ambition known only from the character's fields is told too");
    }

    static string Indent(string s) { return "    " + s.TrimEnd().Replace("\n", "\n    "); }

    static void Test_ArcPlainShape()
    {
        // In a real run, characters without ambitions have the same sections as before M12.
        var rw = SmallWorld(31, 8, p => { p.IdeaFoundRate = 0.05; p.AmbitionRate = 0; }); // nobody takes up an ambition
        rw = World.Create(rw.Defs, rw.Params, rw.Seed, 3); // rules 4 add a Family section (PeopleTests)
        Simulator.Run(rw, 4 * 80);
        var rx = new StoryIndex(rw);
        int plain = 0, shaped = 0;
        foreach (var c in rw.Characters)
        {
            if (Arcs.Of(rx, c).Count > 0) continue;
            plain++;
            string bio = Biography.Of(rx, c.Id);
            var heads = bio.Split('\n').Where(l => l.Length > 0 && !l.StartsWith(" ") && !l.Contains("(#") && l == l.TrimEnd() && !l.Contains(".")).ToList();
            bool old = bio.Contains("Record\n") ? heads.SequenceEqual(new[] { "Record" }) || heads.Count <= 2
                : heads.Where(h => h != "Ties").SequenceEqual(heads.Contains("Early life") ? new[] { "Early life", "Life", "Fate", "Legacy" } : new[] { "Life", "Fate", "Legacy" });
            if (old && !bio.Contains("The goal") && !bio.Contains("Verdict")) shaped++;
            else Console.WriteLine("  odd shape: " + string.Join("|", heads));
        }
        Check(plain > 0 && shaped == plain, "biographies without ambitions keep the old sections (" + shaped + " of " + plain + ")");

        // Ties are told by name, between Life and Fate.
        var w = ArcWorld();
        var a = ArcChar(w, 1, 240); var f = ArcChar(w, 2, 241); var r = ArcChar(w, 3, 242); var p = ArcChar(w, 1, 220, CharacterRole.Merchant);
        ArcEvent(w, WorldEventType.Promotion, 260, a);
        string before = Biography.Of(w, a.Id);
        Check(!before.Contains("Ties"), "no ties, no Ties section");
        RelationSystem.Ensure(w, a, f).Bonds |= Bond.Friend; RelationSystem.Get(a, f.Id).Opinion = 0.8;
        RelationSystem.Ensure(w, a, r).Bonds |= Bond.Rival; RelationSystem.Get(a, r.Id).Opinion = -0.6;
        RelationSystem.SetPatron(w, a, p, 0);
        var fb = ArcEvent(w, WorldEventType.Bond, 262, a); fb.OtherCharacter = f.Id; fb.Detail = "friends";
        var alms = ArcEvent(w, WorldEventType.Decision, 263, a); alms.Action = "GiveAlms"; alms.Reason = "temperament";
        string bio2 = Biography.Of(w, a.Id);
        int iLife = bio2.IndexOf("Life\n"), iTies = bio2.IndexOf("Ties\n"), iFate = bio2.IndexOf("Fate\n");
        Check(iLife > 0 && iTies > iLife && iFate > iTies && bio2.Contains("Friends with " + Names.Character(w, f.Id)) && bio2.Contains("Rivals of " + Names.Character(w, r.Id))
            && bio2.Contains("Client of " + Names.Character(w, p.Id)), "ties name the friend, the rival and the patron, between Life and Fate");
        Check(bio2.Contains("gave alms to the poor") && bio2.Contains("became friends") && !bio2.Contains("Verdict"), "their choices and bonds join the life story, with no verdict");
        Check(Biography.Of(w, p.Id).Contains("Patron of " + Names.Character(w, a.Id)), "and the patron's side names the client");
    }

    static void Test_ArcReadOnly()
    {
        var w = ArcWorld();
        ArcRuler(w, out _);
        ulong before = w.StateHash(); int n = w.Chronicle.Count;
        var x = new StoryIndex(w);
        foreach (var c in w.Characters) { Biography.Of(x, c.Id); Names.Ambition(x, c); }
        foreach (var e in w.Chronicle) { Explain.Why(x, e.Id); EventText.Sentence(x, e); }
        Timeline.Render(x, new TimelineOptions());
        Check(w.StateHash() == before && w.Chronicle.Count == n && w.Characters.All(c => c.Name == null), "the synthetic world's hash is unchanged after telling every story");

        var a = SmallWorld(29, 8); var b = SmallWorld(29, 8);
        Simulator.Run(a, 4 * 60); Simulator.Run(b, 4 * 60);
        before = a.StateHash();
        var ax = new StoryIndex(a);
        foreach (var c in a.Characters) { Biography.Of(ax, c.Id); Names.Ambition(ax, c); }
        foreach (var e in a.Chronicle) Explain.Why(ax, e.Id);
        Check(a.StateHash() == before, "a real world's hash is unchanged");
        Simulator.Run(a, 4 * 10); Simulator.Run(b, 4 * 10);
        Check(a.StateHash() == b.StateHash(), "and it runs on exactly like its untold twin");
    }
}
