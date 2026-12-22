using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CivSim.Core.Characters;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

// Player agency (M13, DESIGN 6.24): Consequence tests. Interventions told in two voices (natural in the chronicle,
// the player's own in player views), consequence reports over the causal graph, Why? reaching the player's hand,
// timeline scores and marks, forecasts in words, and biographies of the nudged. Built on hand-made interventions and
// events, so they don't depend on which levers can be applied.
public static partial class Program
{
    static void ConsequenceTests()
    {
        Run("Consequences: every lever renders in both voices with names and no ids", Test_ConsText);
        Run("Consequences: a report finds direct and indirect consequences and counts deaths once", Test_ConsReport);
        Run("Consequences: reports respect their depth and size bounds and survive cycles", Test_ConsBounds);
        Run("Consequences: Why? reaches the intervention, natural by default and the player's in the player view", Test_ConsWhy);
        Run("Consequences: timeline scores interventions like the events they resemble, and marks them for the player", Test_ConsTimeline);
        Run("Consequences: forecasts read as plain text", Test_ConsForecast);
        Run("Consequences: biographies tell visions, whispers and rises naturally", Test_ConsBiography);
        Run("Consequences: the player's hand over the world counts each event once", Test_ConsHand);
        Run("Consequences: telling consequences leaves the world unchanged", Test_ConsReadOnly);
    }

    static readonly Regex HandWords = new Regex(@"\b(you|your|yours|player|players|storyteller|storyteller's|intervention|interventions|influence)\b", RegexOptions.IgnoreCase);

    /// <summary>An intervention made by hand (as PlayerSystem.Apply would record it), with its chronicle event.</summary>
    static Intervention ConsIv(World w, LeverKind kind, int year, int settlement, Action<InterventionPlan> plan = null, bool storyteller = false, int[] reach = null)
    {
        var d = PlayerSystem.Def(kind);
        var p = new InterventionPlan { Kind = kind, Settlement = settlement, Strength = 0.7, Years = d.MaxYears > 0 ? 3 : 0 };
        plan?.Invoke(p);
        var iv = new Intervention { Id = w.Player.Interventions.Count + 1, Plan = p, Season = 4 * year, Cost = 20, ByStoryteller = storyteller };
        iv.EndSeason = d.MaxYears > 0 ? iv.Season + 4 * p.Years - 1 : iv.Season;
        int at = settlement;
        if (d.Target == LeverTarget.Character) at = w.CharacterById(p.Character).Settlement;
        if (reach != null) iv.Settlements.AddRange(reach); else iv.Settlements.Add(at);
        var e = AddEvent(w, WorldEventType.Intervention, iv.Season, at);
        e.Severity = p.Strength; e.Action = kind.ToString(); e.Reason = storyteller ? "storyteller" : "player";
        if (d.Target == LeverTarget.Character) e.CharacterId = p.Character;
        if (d.Target == LeverTarget.Link) e.OtherParty = p.Other;
        if (d.MaxYears > 0) e.EndSeason = iv.EndSeason;
        iv.Event = e.Id;
        w.Player.Interventions.Add(iv);
        return iv;
    }

    static World ConsWorld()
    {
        var w = ArcWorld();
        w.Settlements[0].PolityId = 1; w.Settlements[1].PolityId = 1;
        return w;
    }

    static void Test_ConsText()
    {
        var w = ConsWorld();
        var pera = ArcChar(w, 1, 260); var asha = ArcChar(w, 2, 262);
        string p1 = Names.Settlement(w, 1), p2 = Names.Settlement(w, 2), p3 = Names.Settlement(w, 3), peraName = Names.Given(w, pera.Id), ashaName = Names.Given(w, asha.Id);
        var ivs = new List<Intervention>();
        foreach (LeverKind k in Enum.GetValues(typeof(LeverKind)))
        {
            var d = PlayerSystem.Def(k);
            for (int st = 0; st < 2; st++)
            {
                var iv = ConsIv(w, k, 280 + st, 1, p =>
                {
                    if (d.Target == LeverTarget.Character) p.Character = pera.Id;
                    if (d.Target == LeverTarget.Link) p.Other = 2;
                    if (k == LeverKind.Vision) p.Ambition = AmbitionKind.Power;
                    if (k == LeverKind.Whisper) { p.GrudgeKind = st == 0 ? GrudgeTarget.Character : GrudgeTarget.Polity; p.GrudgeTarget = st == 0 ? asha.Id : 1; }
                    if (k == LeverKind.RevealDeposit || k == LeverKind.ExhaustDeposit) p.Commodity = 1;
                    p.Radius = d.MaxRadius > 0 ? 1 : 0;
                }, storyteller: st == 1, reach: d.Target == LeverTarget.Settlement && d.MaxRadius > 0 ? (st == 0 ? new[] { 1, 2, 3 } : new[] { 1, 2 }) : null);
                ivs.Add(iv);
            }
        }
        var raiseNone = ConsIv(w, LeverKind.Raise, 285, 3); w.Chronicle.Last().Detail = "no one rose";
        var raised = ConsIv(w, LeverKind.Raise, 286, 2);
        var promo = ArcEvent(w, WorldEventType.Promotion, 286, asha, raised.Event);
        var x = new StoryIndex(w);
        bool natClean = true, natNoHand = true, plClean = true, plHand = true, named = true, nounsOk = true;
        var samples = new List<string>();
        foreach (var iv in w.Player.Interventions)
        {
            var e = x.Event(iv.Event);
            string nat = EventText.Sentence(x, e), pl = EventText.Sentence(x, e, playerView: true);
            string nn = EventText.Noun(x, e), pn = EventText.Noun(x, e, playerView: true), ns = EventText.Short(x, e);
            if (!CleanText(nat) || !CleanText(nn)) { natClean = false; Console.WriteLine("  unclean: " + nat + " | " + nn); }
            if (HandWords.IsMatch(nat) || HandWords.IsMatch(nn) || HandWords.IsMatch(ns)) { natNoHand = false; Console.WriteLine("  natural voice names a hand: " + nat + " | " + nn); }
            if (!CleanText(pl) || !CleanText(pn)) { plClean = false; Console.WriteLine("  unclean: " + pl + " | " + pn); }
            string who = iv.ByStoryteller ? "The storyteller " : "You ";
            if (!pl.StartsWith(who) || !pl.Contains("(strength 0.7)") || !pn.StartsWith(iv.ByStoryteller ? "the storyteller's " : "your ")) { plHand = false; Console.WriteLine("  player voice: " + pl + " | " + pn); }
            var d = PlayerSystem.Def(iv.Plan.Kind);
            bool hasName = d.Target == LeverTarget.Character ? nat.Contains(peraName) && pl.Contains(peraName) : nat.Contains(Names.Settlement(w, e.Settlement)) && pl.Contains(Names.Settlement(w, e.Settlement));
            if (d.Target == LeverTarget.Link) hasName &= nat.Contains(p2) && pl.Contains(p2);
            if (!hasName) { named = false; Console.WriteLine("  unnamed: " + nat + " | " + pl); }
            if (nn.Length < 6 || pn == nn) nounsOk = false;
            if (samples.Count < 40 && !iv.ByStoryteller) samples.Add(nat + "  //  " + pl);
            else if (iv.ByStoryteller && iv.Plan.Kind == LeverKind.Drought) samples.Add(pl);
        }
        foreach (var s in samples) Console.WriteLine("    " + s);
        Check(natClean, "every lever's natural sentence and noun are clean (no ids, no stray spaces)");
        Check(natNoHand, "the natural voice never mentions you, the player, the storyteller or influence");
        Check(plClean, "every lever's player-view sentence and noun are clean");
        Check(plHand, "the player view says You or The storyteller, gives the strength, and owns the noun");
        Check(named, "both voices name the place (both ends of a link) or the person");
        Check(nounsOk, "each voice has its own noun");

        string Nat(Intervention iv) { return EventText.Sentence(x, x.Event(iv.Event)); }
        string Pl(Intervention iv) { return EventText.Sentence(x, x.Event(iv.Event), playerView: true); }
        var drought = ivs[0];
        Check(Nat(drought) == "A drought settled on " + p1 + " and its neighbours for 3 years.", "a drought over three towns: " + Nat(drought));
        Check(Pl(drought) == "You sent a drought on " + p1 + " and its neighbours for 3 years (strength 0.7).", "the player's drought: " + Pl(drought));
        Check(Nat(ivs[1]).Contains(p1 + " and " + p2) && Pl(ivs[1]).StartsWith("The storyteller sent a drought"), "the storyteller's drought over two towns names both: " + Pl(ivs[1]));
        var plague = ivs[2 * (int)LeverKind.Plague];
        Check(Nat(plague).StartsWith("A sickness broke out in " + p1), "a plague reads as a sickness: " + Nat(plague));
        var reveal = ivs[2 * (int)LeverKind.RevealDeposit];
        Check(Nat(reveal) == "A vein of copper was found near " + p1 + ".", "a deposit revealed: " + Nat(reveal));
        x.Event(reveal.Event).Detail = "revealed tin";
        Check(Nat(reveal) == "A vein of tin was found near " + p1 + "." && !Nat(reveal).Contains("revealed"), "the lever's Detail names the commodity, told once: " + Nat(reveal));
        var close = ivs[2 * (int)LeverKind.ClosePass];
        Check(Nat(close).StartsWith("A landslide cut the road between " + p1 + " and " + p2), "a closed pass reads as a landslide: " + Nat(close));
        var vision = ivs[2 * (int)LeverKind.Vision];
        Check(Nat(vision) == Names.Character(w, pera.Id) + " dreamed of ruling " + Names.Polity(w, 1) + ".", "a vision reads as a dream of the goal: " + Nat(vision));
        Check(Pl(vision).StartsWith("You sent " + Names.Character(w, pera.Id) + " a vision of ruling"), "the player sent the vision: " + Pl(vision));
        var whisper = ivs[2 * (int)LeverKind.Whisper];
        Check(Nat(whisper).Contains("came to resent " + Names.Character(w, asha.Id)), "a whisper names its target: " + Nat(whisper));
        Check(Nat(ivs[2 * (int)LeverKind.Whisper + 1]).Contains("came to resent " + Names.Polity(w, 1)), "a whisper against a polity names the polity");
        Check(Nat(raised).Contains(ashaName + " of " + p2 + " rose from obscurity in " + p2), "a raise names who rose: " + Nat(raised));
        Check(Nat(raiseNone).Contains("came to nothing") && Pl(raiseNone).Contains("no one rose") && !Pl(raiseNone).Contains(": no one rose"), "a raise where no one rose: " + Pl(raiseNone));
        Check(EventText.When(x.Event(drought.Event)) == "years 280-282", "a lasting intervention spans its years");
        // Lasting and still in force: told as still going.
        var now = ConsIv(w, LeverKind.Drought, 299, 2);
        var x2 = new StoryIndex(w);
        Check(EventText.Sentence(x2, x2.Event(now.Event)).Contains("still going") && EventText.Sentence(x2, x2.Event(now.Event), playerView: true).Contains("still in force"), "a drought still in force says so");
    }

    /// <summary>A drought with a tree of consequences: two famines (1,000 and 240 dead), a riot citing both, a rise from
    /// the riot, a migration and a founding from the second famine, an assassination (1 dead) from the risen; and an
    /// unrelated famine (500 dead).</summary>
    static Intervention ConsTree(World w, out Dictionary<string, WorldEvent> ev, bool storyteller = false)
    {
        ev = new Dictionary<string, WorldEvent>();
        var pera = ArcChar(w, 1, 250);
        var victim = ArcChar(w, 2, 240);
        var iv = ConsIv(w, LeverKind.Drought, 280, 1, null, storyteller, new[] { 1, 2 });
        var f1 = AddEvent(w, WorldEventType.Famine, 4 * 281, 1, iv.Event); f1.Deaths = 1000; f1.EndSeason = f1.Season + 3; ev["f1"] = f1;
        var f2 = AddEvent(w, WorldEventType.Famine, 4 * 281, 2, iv.Event); f2.Deaths = 240; ev["f2"] = f2;
        var death = ArcEvent(w, WorldEventType.Death, 281, victim, f1.Id); death.Detail = "died of hunger aged 41"; ev["death"] = death;
        var riot = AddEvent(w, WorldEventType.Riot, 4 * 282, 1, f1.Id, f2.Id); riot.CharacterId = pera.Id; ev["riot"] = riot;
        var promo = ArcEvent(w, WorldEventType.Promotion, 282, pera, riot.Id); ev["promo"] = promo;
        var mig = AddEvent(w, WorldEventType.Migration, 4 * 282, 2, f2.Id); mig.OtherParty = 3; mig.Detail = "400 people"; mig.Severity = 0.1; ev["mig"] = mig;
        var found = AddEvent(w, WorldEventType.Founding, 4 * 283, 3, mig.Id); found.OtherParty = 2; ev["found"] = found;
        var kill = ArcEvent(w, WorldEventType.Assassination, 285, pera, promo.Id); kill.OtherCharacter = victim.Id; kill.Detail = "killed"; kill.Deaths = 1; ev["kill"] = kill;
        var other = AddEvent(w, WorldEventType.Famine, 4 * 281, 3); other.Deaths = 500; ev["other"] = other;
        return iv;
    }

    static void Test_ConsReport()
    {
        var w = ConsWorld();
        var iv = ConsTree(w, out var ev);
        var x = new StoryIndex(w);
        var r = Consequences.Of(x, iv);
        Check(r.Event != null && r.Event.Id == iv.Event, "the report holds the intervention's event");
        Check(r.Direct.Select(e => e.Id).SequenceEqual(new[] { ev["f1"].Id, ev["f2"].Id }), "direct: the two famines that cite it");
        var ind = r.Indirect.Select(e => e.Id).ToList();
        Check(ind.Contains(ev["riot"].Id) && ind.Contains(ev["promo"].Id) && ind.Contains(ev["mig"].Id) && ind.Contains(ev["found"].Id) && ind.Contains(ev["kill"].Id) && ind.Contains(ev["death"].Id),
            "indirect: the riot, the rise, the death, the migration, the founding and the assassination");
        Check(ind.Count == ind.Distinct().Count() && ind.Count(i => i == ev["riot"].Id) == 1, "the riot citing both famines is listed once");
        Check(!r.Events.Any(e => e.Id == ev["other"].Id), "an unrelated famine is not a consequence");
        Check(r.Deaths == 1241 && r.FamineDeaths == 1240, "deaths counted once each: 1,000 + 240 + 1 (got " + r.Deaths + ")");
        Check(r.Famines == 2 && r.Riots == 1 && r.Risings == 1 && r.Migrations == 1 && r.Foundings == 1 && r.Plagues == 0 && r.Wars == 0, "counts by kind");
        Console.WriteLine("    " + r.Summary);
        string pera = Names.Given(w, ev["promo"].CharacterId);
        Check(r.Summary.StartsWith("Your drought on " + Names.Settlement(w, 1) + " and " + Names.Settlement(w, 2) + " led to 2 famines that killed 1,240 people"), "the summary leads with the famines and their dead");
        Check(r.Summary.Contains("a riot") && r.Summary.Contains("a migration") && r.Summary.Contains("the rise of " + pera) && r.Summary.Contains("refugees founded " + Names.Settlement(w, 3)), "and names the riot, the migration, the rise and the town refugees founded");
        Check(r.Summary.Contains("In all, 1,241 people died"), "and the deaths beyond the famines");
        Check(!RawId.IsMatch(r.Summary), "the summary has no raw ids");
        string text = Consequences.Describe(x, r);
        Console.WriteLine(string.Join("\n", text.Split('\n').Select(l => "    | " + l)));
        Check(text.Contains("What it led to directly:") && text.Contains("Further down the chain:") && HasId(text, ev["found"].Id), "the full report lists the direct and the further consequences");

        // A storyteller's intervention, a harsh winter that killed by itself, and one with nothing after it.
        var w2 = ConsWorld();
        var st = ConsTree(w2, out _, storyteller: true);
        var winter = ConsIv(w2, LeverKind.HarshWinter, 270, 2, p => p.Years = 1);
        w2.Chronicle.Last().Deaths = 120;
        var soil = ConsIv(w2, LeverKind.EnrichSoil, 275, 3);
        var x2 = new StoryIndex(w2);
        Check(Consequences.Of(x2, st).Summary.StartsWith("The storyteller's drought"), "the storyteller's report says so");
        var rw = Consequences.Of(x2, winter);
        Check(rw.Deaths == 120 && rw.DirectDeaths == 120 && rw.Summary.Contains("killed 120 people"), "deaths counted to the intervention itself: " + rw.Summary);
        var rs = Consequences.Of(x2, soil);
        Check(rs.Direct.Count == 0 && rs.Summary.Contains("nothing the chronicle records"), "an intervention with no consequences says so: " + rs.Summary);
        var all = Consequences.All(x2);
        Check(all.Count == w2.Player.Interventions.Count && all.All(a => a.Summary.Length > 0), "All gives a report for every intervention");
    }

    static void Test_ConsBounds()
    {
        var w = ConsWorld();
        var iv = ConsIv(w, LeverKind.Plague, 280, 1);
        // A chain 30 deep.
        ulong prev = iv.Event;
        var chain = new List<WorldEvent>();
        for (int i = 0; i < 30; i++) { var e = AddEvent(w, WorldEventType.Riot, 4 * 281 + i, 1, prev); chain.Add(e); prev = e.Id; }
        var x = new StoryIndex(w);
        var r = Consequences.Of(x, iv, maxDepth: 5);
        Check(r.Direct.Count == 1 && r.Indirect.Count == 4 && r.Truncated, "a deep chain is followed to the depth cap and marked truncated");
        var full = Consequences.Of(x, iv);
        Check(full.Direct.Count + full.Indirect.Count == Consequences.DefaultDepth && full.Truncated, "the default depth cap holds");
        // A wide fan.
        for (int i = 0; i < 1000; i++) AddEvent(w, WorldEventType.Migration, 4 * 282, 2, iv.Event);
        x = new StoryIndex(w);
        r = Consequences.Of(x, iv, maxEvents: 50);
        Check(r.Direct.Count + r.Indirect.Count == 50 && r.Truncated && r.Summary.Contains("beyond what is counted"), "a wide fan stops at the size bound and says so");
        r = Consequences.Of(x, iv);
        Check(r.Direct.Count + r.Indirect.Count <= Consequences.DefaultMaxEvents, "the default size bound holds");
        // A cycle (hand-built chronicles can hold one).
        var w2 = ConsWorld();
        var iv2 = ConsIv(w2, LeverKind.Drought, 280, 1);
        var a = AddEvent(w2, WorldEventType.Famine, 4 * 281, 1, iv2.Event);
        var b = AddEvent(w2, WorldEventType.Riot, 4 * 281, 1, a.Id);
        a.Causes.Add(b.Id);
        var c = AddEvent(w2, WorldEventType.Riot, 4 * 282, 1, b.Id, iv2.Event);
        iv2 = w2.Player.Interventions[0];
        x = new StoryIndex(w2);
        r = Consequences.Of(x, iv2);
        Check(r.Direct.Count == 2 && r.Indirect.Count == 1 && !r.Truncated, "a cycle is walked once; an event citing the intervention directly and indirectly is direct");
        Check(Consequences.Roots(x, c.Id).Count == 1 && Consequences.Roots(x, b.Id).Count == 1, "Roots is safe on cycles");
    }

    static void Test_ConsWhy()
    {
        var w = ConsWorld();
        var iv = ConsTree(w, out var ev);
        var x = new StoryIndex(w);
        string nat = Explain.Why(x, ev["promo"].Id);
        string pl = Explain.Why(x, ev["promo"].Id, playerView: true);
        Check(nat.Contains("A drought settled on " + Names.Settlement(w, 1)) && !HandWords.IsMatch(nat), "the default Why? tells the drought as a natural cause and names no hand");
        string famineWhy = Explain.Why(x, ev["f1"].Id);
        Check(famineWhy.Contains("Why: it happened because of the drought in " + Names.Settlement(w, 1)) && !HandWords.IsMatch(famineWhy), "a famine's Why? names the drought as its cause");
        Check(pl.Contains("Your hand: this traces back to your drought on " + Names.Settlement(w, 1)) && pl.Contains("(your hand)"), "the player view names the player's hand");
        string own = Explain.Why(x, iv.Event);
        string ownPl = Explain.Why(x, iv.Event, playerView: true);
        Check(!HandWords.IsMatch(own) && own.Contains("Why: the weather turns as it will"), "Why? on the drought itself: the weather, in the natural voice");
        Check(ownPl.Contains("Why: you chose it.") && ownPl.Contains("What followed:"), "and the player's choice, with what followed, in the player view");
        Check(Consequences.TracesTo(x, ev["kill"].Id, iv) && !Consequences.TracesTo(x, ev["other"].Id, iv), "TracesTo follows the chain and only the chain");

        // A chain deeper than Why?'s graph: the natural view still names the far root, as a natural event.
        var w2 = ConsWorld();
        var iv2 = ConsIv(w2, LeverKind.ExhaustSoil, 270, 2);
        ulong prev = iv2.Event;
        WorldEvent last = null;
        for (int i = 0; i < 9; i++) { last = AddEvent(w2, i % 2 == 0 ? WorldEventType.Famine : WorldEventType.Riot, 4 * (271 + i), 2, prev); prev = last.Id; }
        var x2 = new StoryIndex(w2);
        string far = Explain.Why(x2, last.Id);
        Check(far.Contains("Further back: it traces to the tiring of the fields of " + Names.Settlement(w2, 2)) && !HandWords.IsMatch(far), "beyond the graph, the natural view names the root naturally");
        string farPl = Explain.Why(x2, last.Id, playerView: true);
        Check(farPl.Contains("Your hand: this traces back to your exhausting of the soil of " + Names.Settlement(w2, 2)), "and the player view names it as the player's");
        // Storyteller roots are told apart.
        var st = ConsIv(w2, LeverKind.Plague, 290, 2, null, storyteller: true);
        var pl2 = AddEvent(w2, WorldEventType.Plague, 4 * 290 + 1, 2, st.Event, last.Id);
        x2 = new StoryIndex(w2);
        string both = Explain.Why(x2, pl2.Id, playerView: true);
        Check(both.Contains("and the storyteller's plague on") && both.Contains("(the storyteller's hand)") && both.Contains("Your hand: this traces back to your exhausting"), "the storyteller's hand is told apart from the player's");
        var deeper = AddEvent(w2, WorldEventType.Riot, 4 * 291, 2, pl2.Id);
        x2 = new StoryIndex(w2);
        Check(Explain.Why(x2, deeper.Id, playerView: true).Contains("The storyteller's hand: this traces back to the storyteller's plague"), "and named on its own line when it is further back");
    }

    static void Test_ConsTimeline()
    {
        var w = ConsWorld();
        var iv = ConsTree(w, out var ev);
        var plague = ConsIv(w, LeverKind.Plague, 290, 2);
        var st = ConsIv(w, LeverKind.Flood, 291, 3, null, storyteller: true);
        var x = new StoryIndex(w);
        var famine = new WorldEvent { Type = WorldEventType.Famine, Severity = 0.7, Settlement = 1, Season = 0, EndSeason = 0 };
        var plg = new WorldEvent { Type = WorldEventType.Plague, Severity = 0.7, Settlement = 1, Season = 0, EndSeason = 0 };
        Near(Timeline.Significance(x, x.Event(iv.Event)), Timeline.Significance(x, famine), 1e-9, "a drought scores like a famine year as bad");
        Near(Timeline.Significance(x, x.Event(plague.Event)), Timeline.Significance(x, plg), 1e-9, "a plague scores like a plague");
        bool allScored = true;
        foreach (LeverKind k in Enum.GetValues(typeof(LeverKind)))
        {
            var e = new WorldEvent { Type = WorldEventType.Intervention, Action = k.ToString(), Severity = 0.5, Settlement = 1 };
            double s = Timeline.Significance(x, e);
            allScored &= s > 0 && s < 6;
        }
        Check(allScored, "every lever has a score in range");

        var o = new TimelineOptions { FromYear = 270, BucketYears = 10, MaxEntries = 100 };
        string nat = Timeline.Render(x, o);
        var sections = Timeline.Build(x, o);
        Check(sections.SelectMany(s => s.Entries).Any(e => e.Event.Id == iv.Event && e.Intervention && !e.ByStoryteller)
              && sections.SelectMany(s => s.Entries).Any(e => e.Event.Id == st.Event && e.ByStoryteller), "entries for interventions are flagged (the storyteller's apart)");
        Check(!HandWords.IsMatch(nat), "the ordinary timeline names no hand");
        Check(nat.Contains("A drought settled on") && nat.Contains("1 drought") && nat.Contains("1 outbreak of sickness") && nat.Contains("1 flood"), "and tells and counts interventions as the natural events they look like");
        o.PlayerView = true;
        string pl = Timeline.Render(x, o);
        Check(pl.Contains("You sent a drought on") && pl.Contains("(your hand)") && pl.Contains("(the storyteller's hand)"), "the player's timeline marks the hand");
        Check(pl.Contains("1 intervention of yours") && pl.Contains("1 intervention by the storyteller"), "and its summaries count interventions");
    }

    static void Test_ConsForecast()
    {
        var d = PlayerSystem.Def(LeverKind.Drought);
        var f = new Forecast { Deaths = 312, FamineRisk = 0.35, UnrestRisk = 0.6, Grievance = 0.05 };
        string s = Consequences.DescribeForecast(f, d);
        Console.WriteLine("    " + s);
        Check(s == "Likely: about 300 deaths; famine risk up 35 points; more anger; unrest likely (over its span).", "a drought's forecast: " + s);
        string b = Consequences.DescribeForecast(f, d, 0.05);
        Check(b.Contains("famine risk up from 5% to 40%"), "with a baseline, the famine risk reads from-to: " + b);
        var g = new Forecast { Deaths = -45, FamineRisk = -0.2, UnrestRisk = 0.1, Grievance = -0.15 };
        g.Notes.Add("harvests rich for two years");
        string gs = Consequences.DescribeForecast(g, PlayerSystem.Def(LeverKind.Bounty));
        Check(gs.Contains("about 45 lives spared") && gs.Contains("famine risk down 20 points") && gs.Contains("much less anger") && gs.Contains("a small chance of unrest") && gs.Contains("harvests rich for two years"), "a kind forecast: " + gs);
        Check(Consequences.DescribeForecast(new Forecast(), PlayerSystem.Def(LeverKind.Whisper)) == "Likely: little that anyone would notice.", "an empty forecast");
        Check(Consequences.DescribeForecast(new Forecast { Deaths = 1 }, PlayerSystem.Def(LeverKind.Flood)) == "Likely: about 1 death.", "one death, singular");
        Check(Consequences.DescribeForecast(new Forecast { Deaths = 2345 }, PlayerSystem.Def(LeverKind.Plague)) == "Likely: about 2,300 deaths.", "large counts are rounded");
        var w = ConsWorld();
        ulong h = w.StateHash();
        string viaPlan = Consequences.DescribeForecast(w, new InterventionPlan { Kind = LeverKind.Drought, Settlement = 1, Years = 2 });
        Check(viaPlan.StartsWith("Likely:") && w.StateHash() == h, "a plan's forecast in words changes nothing");
    }

    static void Test_ConsBiography()
    {
        var w = ConsWorld();
        var pera = ArcChar(w, 1, 250, CharacterRole.Merchant);
        var vision = ConsIv(w, LeverKind.Vision, 280, 0, p => { p.Character = pera.Id; p.Ambition = AmbitionKind.Power; });
        var amb = ArcEvent(w, WorldEventType.Ambition, 280, pera, vision.Event); amb.Reason = "power"; amb.Detail = "took up"; amb.Polity = 1;
        pera.Ambition = AmbitionKind.Power;
        var x = new StoryIndex(w);
        string bio = Biography.Of(x, pera.Id);
        Check(bio.Contains("set out to rule " + Names.Polity(w, 1) + ", after dreaming of it."), "a vision is told with the goal it gave");
        Check(!HandWords.IsMatch(bio) && !bio.Contains("vision"), "and names no hand");
        Check(EventText.Sentence(x, x.Event(vision.Event)) == Names.Character(w, pera.Id) + " dreamed of ruling " + Names.Polity(w, 1) + ".", "the vision's sentence uses the ambition it started");

        var asha = ArcChar(w, 2, 255);
        var whisper = ConsIv(w, LeverKind.Whisper, 282, 0, p => { p.Character = asha.Id; p.GrudgeKind = GrudgeTarget.Character; p.GrudgeTarget = pera.Id; });
        x = new StoryIndex(w);
        string ab = Biography.Of(x, asha.Id);
        Check(ab.Contains("In year 282, aged 27, " + Names.Given(w, asha.Id) + " came to resent " + Names.Character(w, pera.Id) + ".") && !HandWords.IsMatch(ab), "a whisper is told as a resentment: " + ab.Split('\n').FirstOrDefault(l => l.Contains("resent")));

        var kai = ArcChar(w, 3, 258);
        var raise = ConsIv(w, LeverKind.Raise, 284, 3);
        ArcEvent(w, WorldEventType.Promotion, 284, kai, raise.Event);
        w.Chronicle.First(e => e.Id == raise.Event).CharacterId = kai.Id;
        x = new StoryIndex(w);
        string kb = Biography.Of(x, kai.Id);
        Check(kb.Contains(Names.Given(w, kai.Id) + " rose from obscurity to lead the discontented of " + Names.Settlement(w, 3)) && !HandWords.IsMatch(kb), "a raised person's rise reads as a rise from obscurity");
        Check(kb.Split('\n').Count(l => l.Contains("obscurity")) == 1, "told once, not again as the raise itself");
    }

    static void Test_ConsHand()
    {
        var w = ConsWorld();
        var iv = ConsTree(w, out var ev);
        var second = ConsIv(w, LeverKind.Plague, 281, 1);
        // The riot also cites the plague: shared by both interventions, counted once.
        ev["riot"].Causes.Add(second.Event);
        var pl = AddEvent(w, WorldEventType.Plague, 4 * 281 + 1, 1, second.Event); pl.Deaths = 300;
        var st = ConsIv(w, LeverKind.Bounty, 283, 3, null, storyteller: true);
        var x = new StoryIndex(w);
        var h = Consequences.Hand(x);
        Console.WriteLine("    " + h.Summary);
        Check(h.Interventions == 2 && h.StorytellerInterventions == 1 && h.Reports.Count == 2, "the player's interventions, the storyteller's apart");
        Check(h.InfluenceSpent == 40 && h.StorytellerSpent == 20, "influence spent");
        Check(h.Deaths == 1541, "deaths over the world counted once each (1,241 + 300; got " + h.Deaths + ")");
        Check(h.Riots == 1 && h.Famines == 2 && h.Plagues == 1, "a shared consequence counted once");
        Check(h.Summary.StartsWith("You have intervened twice, spending 40 influence.") && h.Summary.Contains("1,541 people died of it") && h.Summary.Contains("The storyteller has intervened once"), "the summary of the hand");
        Check(h.Notable.Count > 0 && h.Notable.Count <= 5 && !RawId.IsMatch(h.Summary), "notable consequences, no ids");
        Check(Consequences.Hand(new StoryIndex(ConsWorld())).Summary == "You have not intervened in this world.", "no hand yet");
    }

    static void Test_ConsReadOnly()
    {
        var w = ConsWorld();
        ConsTree(w, out _);
        var pera = ArcChar(w, 1, 260);
        ConsIv(w, LeverKind.Vision, 290, 0, p => { p.Character = pera.Id; p.Ambition = AmbitionKind.Faith; });
        ConsIv(w, LeverKind.ClosePass, 291, 1, p => p.Other = 2);
        ulong before = w.StateHash(); int n = w.Chronicle.Count; int ivs = w.Player.Interventions.Count;
        var x = new StoryIndex(w);
        foreach (var c in w.Characters) Biography.Of(x, c.Id);
        foreach (var e in w.Chronicle) { Explain.Why(x, e.Id); Explain.Why(x, e.Id, playerView: true); EventText.Sentence(x, e, playerView: true); }
        Consequences.All(x); Consequences.Hand(x);
        foreach (var r in Consequences.All(x)) Consequences.Describe(x, r);
        Timeline.Render(x, new TimelineOptions { PlayerView = true }); Timeline.Render(x, new TimelineOptions());
        Check(w.StateHash() == before && w.Chronicle.Count == n && w.Player.Interventions.Count == ivs, "the synthetic world's hash is unchanged after every report");

        var a = SmallWorld(31, 6); var b = SmallWorld(31, 6);
        Simulator.Run(a, 4 * 40); Simulator.Run(b, 4 * 40);
        before = a.StateHash();
        var ax = new StoryIndex(a);
        Consequences.Hand(ax); Consequences.All(ax);
        foreach (var e in a.Chronicle) Explain.Why(ax, e.Id, playerView: true);
        Timeline.Render(ax, new TimelineOptions { PlayerView = true });
        foreach (LeverKind k in Enum.GetValues(typeof(LeverKind)))
            Consequences.DescribeForecast(a, new InterventionPlan { Kind = k, Settlement = 1, Character = a.Characters.Count > 0 ? 1 : 0, Other = 2, Years = PlayerSystem.Def(k).MaxYears > 0 ? 1 : 0 });
        Check(a.StateHash() == before, "a real world's hash is unchanged");
        Simulator.Run(a, 4 * 5); Simulator.Run(b, 4 * 5);
        Check(a.StateHash() == b.StateHash(), "and it runs on exactly like its untold twin");
    }
}
