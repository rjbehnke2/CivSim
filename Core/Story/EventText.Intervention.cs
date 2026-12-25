using System;
using System.Collections.Generic;
using System.Globalization;
using CivSim.Core.Characters;
using CivSim.Core.Player;
using CivSim.Core.Simulation;

namespace CivSim.Core.Story
{
    /// <summary>
    /// Text for interventions (M13, DESIGN 6.24) in two voices. The player is an unseen force: in the ordinary chronicle
    /// an intervention reads as a natural event ("A drought settled on Velmor and its neighbours for 3 years", "Pera of
    /// Lunvale dreamed of ruling the chiefdom of Lunvale"), and nothing in that voice names the player or the
    /// storyteller. The player view tells it as the player's doing ("You sent a drought on Velmor and its neighbours for
    /// 3 years (strength 0.7)"), or the storyteller's when Reason is "storyteller".
    /// </summary>
    public static partial class EventText
    {
        /// <summary>The lever an Intervention event records (Action), if it names one.</summary>
        public static bool TryLever(WorldEvent e, out LeverKind k)
        {
            k = default;
            if (e == null || e.Type != WorldEventType.Intervention || string.IsNullOrEmpty(e.Action)) return false;
            return Enum.TryParse(e.Action, false, out k) && Enum.IsDefined(typeof(LeverKind), k);
        }

        /// <summary>True when an Intervention event was the storyteller's rather than the player's.</summary>
        public static bool ByStoryteller(WorldEvent e) { return e != null && e.Reason == "storyteller"; }

        /// <summary>"you" or "the storyteller" (the player view's subject), capitalised on request.</summary>
        internal static string Hand(WorldEvent e, bool cap)
        {
            string s = ByStoryteller(e) ? "the storyteller" : "you";
            return cap ? Text.Cap(s) : s;
        }

        /// <summary>"your" or "the storyteller's".</summary>
        internal static string Whose(WorldEvent e) { return ByStoryteller(e) ? "the storyteller's" : "your"; }

        private static void Intervention(StoryIndex x, WorldEvent e, int ctx, bool player, out string noun, out string sentence, List<string> facts)
        {
            var w = x.World;
            var iv = x.InterventionOf(e);
            string place = Names.Settlement(w, e.Settlement);
            string whose = Whose(e), hand = Hand(e, false);
            if (!TryLever(e, out var k))
            {
                noun = player ? whose + " hand in " + place : "a strange turn of events in " + place;
                sentence = player ? hand + " intervened in " + place : "something strange happened in " + place;
                if (e.Detail != null) facts.Add(e.Detail);
                return;
            }
            var d = PlayerSystem.Def(k);
            string reach = Reach(w, e, iv);
            string other = e.OtherParty > 0 && e.OtherParty <= w.Settlements.Count ? Names.Settlement(w, e.OtherParty)
                : iv != null && iv.Plan.Other > 0 && iv.Plan.Other <= w.Settlements.Count ? Names.Settlement(w, iv.Plan.Other) : "a neighbour";
            int years = d.MaxYears > 0 ? Years(e, iv) : 0;
            string span = years > 0 ? " for " + Text.Plural(years, "year") : "";
            bool inForce = d.MaxYears > 0 && w.Season <= e.EndSeason;
            bool detailTold = false;
            string who = e.CharacterId >= 0 ? (ctx >= 0 ? Names.CharacterIn(w, e.CharacterId, ctx) : Names.Character(w, e.CharacterId)) : null;
            string person = who ?? "someone in " + place;
            string nat, nNoun, pVerb, pNoun;
            switch (k)
            {
                case LeverKind.Drought:
                    nat = "a drought settled on " + reach + span; nNoun = "the drought in " + reach;
                    pVerb = "sent a drought on " + reach + span; pNoun = whose + " drought on " + reach; break;
                case LeverKind.Bounty:
                    nat = (years > 1 ? "good years came to " : "a good year came to ") + reach + (years > 1 ? span : ""); nNoun = (years > 1 ? "the good years in " : "the good year in ") + reach;
                    pVerb = "sent good years to " + reach + span; pNoun = whose + " good years in " + reach; break;
                case LeverKind.HarshWinter:
                    nat = (years > 1 ? "bitter winters gripped " : "a bitter winter gripped ") + reach + (years > 1 ? span : ""); nNoun = (years > 1 ? "the hard winters in " : "the hard winter in ") + reach;
                    pVerb = "sent a harsh winter on " + reach + span; pNoun = whose + " harsh winter on " + reach; break;
                case LeverKind.Flood:
                    nat = "the rivers rose and flooded " + reach; nNoun = "the flood at " + reach;
                    pVerb = "flooded " + reach; pNoun = whose + " flood at " + reach; break;
                case LeverKind.Plague:
                    nat = "a sickness broke out in " + reach; nNoun = "the outbreak of sickness in " + reach;
                    pVerb = "sent a plague on " + reach; pNoun = whose + " plague on " + reach; break;
                case LeverKind.EasePlague:
                    nat = "sickness spared " + reach + " more than it might have" + span; nNoun = "the mild sicknesses in " + reach;
                    pVerb = "eased sickness in " + reach + span; pNoun = whose + " easing of sickness in " + reach; break;
                case LeverKind.RevealDeposit:
                {
                    string c = CommodityOf(e, iv, "revealed ", out detailTold) ?? "ore";
                    nat = "a vein of " + c + " was found near " + place; nNoun = "the finding of " + c + " near " + place;
                    pVerb = "revealed a vein of " + c + " near " + place; pNoun = whose + " vein of " + c + " near " + place; break;
                }
                case LeverKind.ExhaustDeposit:
                {
                    string c = CommodityOf(e, iv, "exhausted ", out detailTold);
                    string mine = c != null ? "the " + c + " at " + place : "the mine at " + place;
                    nat = mine + " ran out"; nNoun = "the failing of " + mine;
                    pVerb = "exhausted " + mine; pNoun = whose + " exhausting of " + mine; break;
                }
                case LeverKind.EnrichSoil:
                    nat = "silt and rest renewed the fields of " + reach; nNoun = "the renewal of the fields of " + reach;
                    pVerb = "enriched the soil of " + reach; pNoun = whose + " enriching of the soil of " + reach; break;
                case LeverKind.ExhaustSoil:
                    nat = "the fields of " + reach + " grew tired"; nNoun = "the tiring of the fields of " + reach;
                    pVerb = "exhausted the soil of " + reach; pNoun = whose + " exhausting of the soil of " + reach; break;
                case LeverKind.OpenPass:
                    nat = "a way opened between " + place + " and " + other; nNoun = "the opening of a way between " + place + " and " + other;
                    pVerb = "opened a way between " + place + " and " + other; pNoun = whose + " way between " + place + " and " + other; break;
                case LeverKind.ClosePass:
                    nat = "a landslide cut the road between " + place + " and " + other + span; nNoun = "the landslide between " + place + " and " + other;
                    pVerb = "closed the road between " + place + " and " + other + span; pNoun = whose + " closing of the road between " + place + " and " + other; break;
                case LeverKind.Vision:
                {
                    string dream = Gerund(VisionGoal(x, e, iv));
                    nat = person + " dreamed of " + dream; nNoun = (who != null ? who + "'s" : "a") + " dream of " + dream;
                    pVerb = "sent " + person + " a vision of " + dream; pNoun = whose + " vision for " + person; break;
                }
                case LeverKind.Whisper:
                {
                    string target = GrudgeOf(x, e, iv, ctx);
                    nat = person + " came to resent " + target; nNoun = (who != null ? who + "'s" : "a") + " resentment of " + target;
                    pVerb = "whispered to " + person + " against " + target; pNoun = whose + " whisper to " + person; break;
                }
                case LeverKind.Inspire:
                {
                    var idea = iv != null && iv.Plan.Idea > 0 ? x.Idea(iv.Plan.Idea) : null;
                    Idea born = null;
                    foreach (var o in x.Effects(e.Id))
                        if ((o.Type == WorldEventType.IdeaFounded || o.Type == WorldEventType.Schism) && x.IdeaOf(o) is Idea i) { born = i; break; }
                    if (idea != null)
                    {
                        nat = person + " was struck by the truth of " + idea.Name; nNoun = (who != null ? who + "'s" : "an") + " awakening to " + idea.Name;
                        pVerb = "inspired " + person + " with " + idea.Name;
                    }
                    else
                    {
                        nat = person + " was struck by a new idea"; nNoun = (who != null ? who + "'s" : "a") + " sudden inspiration";
                        pVerb = "inspired " + person + " with a new idea";
                        if (born != null) facts.Add("from it came " + born.Name);
                    }
                    pNoun = whose + " inspiration of " + person; break;
                }
                // ---- Realms and fate (M14) ----
                case LeverKind.RulerDeath:
                {
                    string pol = RealmName(x, e, iv, false);
                    if (who != null)
                    {
                        nat = "the ruler of " + pol + ", " + who + ", fell ill and died"; nNoun = "the sudden death of " + who;
                        pVerb = "struck down " + who + ", ruler of " + pol; pNoun = whose + " striking down of " + who;
                    }
                    else
                    {
                        nat = "the ruler of " + pol + " fell ill and died"; nNoun = "the sudden death of the ruler of " + pol;
                        pVerb = "struck down the ruler of " + pol; pNoun = whose + " striking down of the ruler of " + pol;
                    }
                    nat = AtPlace(nat, " in ", place); pVerb = AtPlace(pVerb, " in ", place);
                    detailTold = true; break;
                }
                case LeverKind.Mutiny:
                {
                    string side = e.Polity > 0 && e.Polity <= w.Polities.Count ? Names.Polity(w, e.Polity) : null;
                    string army = side != null ? "the army of " + side : "the army at " + place;
                    nat = "the soldiers of " + (side ?? place) + " mutinied and killed their general, " + person; nNoun = "the mutiny against " + person;
                    pVerb = "turned " + army + " against its general, " + person; pNoun = whose + " mutiny against " + person;
                    if (e.War > 0 && e.War <= w.Wars.Count) facts.Add("in " + Names.War(w, e.War));
                    detailTold = true; break;
                }
                case LeverKind.Provoke:
                {
                    string a = RealmName(x, e, iv, false), b = RealmName(x, e, iv, true);
                    nat = "a quarrel on the border set " + a + " against " + b; nNoun = "the border incident between " + a + " and " + b;
                    pVerb = "provoked a border incident between " + a + " and " + b; pNoun = whose + " border incident between " + a + " and " + b;
                    nat = AtPlace(nat, ", near ", place); pVerb = AtPlace(pVerb, ", near ", place);
                    if (e.Detail == "the truce was broken" || e.Detail == "the truce held") facts.Add(e.Detail);
                    detailTold = true; break;
                }
                case LeverKind.Omen:
                {
                    string pol = RealmName(x, e, iv, false);
                    bool ill = (iv != null && iv.Plan.Sign < 0) || e.Detail == "read as doom";
                    int faith = e.Polity > 0 && e.Polity <= w.Polities.Count ? PolitySystem.FaithOf(w, w.Polities[e.Polity - 1]) : 0;
                    string readers = faith > 0 && faith <= w.Ideas.Count ? "the faithful of " + w.IdeaById(faith).Name : "the people";
                    nat = "a sign in the sky over " + place + " was read by " + readers + " as " + (ill ? "doom for " : "favour for ") + pol;
                    nNoun = "the " + (ill ? "ill" : "good") + " omen over " + place;
                    pVerb = "sent " + (ill ? "an ill omen" : "a good omen") + " over " + place + " for " + pol; pNoun = whose + " " + (ill ? "ill" : "good") + " omen over " + place;
                    detailTold = true; break;
                }
                case LeverKind.Prophecy:
                {
                    int cond = iv != null ? iv.Plan.Condition : 0;
                    string what = FateLevers.What(w, e.Settlement, cond);
                    string seerName = e.CharacterId >= 0 ? Names.CharacterIn(w, e.CharacterId, e.Settlement) : null;
                    string seer = seerName != null ? "a seer in " + place + ", " + seerName + "," : "a seer in " + place;
                    nat = seer + " foretold " + what; nNoun = "the prophecy of " + what + " in " + place;
                    pVerb = "had a seer in " + place + (seerName != null ? ", " + seerName + "," : "") + " foretell " + what + (years > 0 ? " within " + Text.Plural(years, "year") : "");
                    pNoun = whose + " prophecy of " + what + " in " + place;
                    FateFacts(w, iv, facts, "it came to pass in ", "it never came to pass");
                    if (iv != null && iv.Outcome != 0) inForce = false;
                    detailTold = true; break;
                }
                case LeverKind.Curse:
                {
                    string house = iv != null && iv.Plan.House > 0 ? Names.House(w, iv.Plan.House) : "a house";
                    nat = "ill luck dogged " + house + " of " + place + span; nNoun = "the ill luck of " + house;
                    pVerb = "cursed " + house + " of " + place + span; pNoun = whose + " curse on " + house;
                    if (iv != null && iv.CurseDeaths > 0) facts.Add(Text.Plural(iv.CurseDeaths, "member") + " died of it");
                    else if (iv != null && iv.Misfortunes > 0) facts.Add(Text.Plural(iv.Misfortunes, "misfortune"));
                    detailTold = true; break;
                }
                case LeverKind.Contingency:
                {
                    int cond = iv != null ? iv.Plan.Condition : 0;
                    string what = FateLevers.What(w, e.Settlement, cond);
                    string then = iv != null && iv.Plan.Then != null ? PlayerSystem.Def(iv.Plan.Then.Kind).Name : "something";
                    nat = "a sense of foreboding settled over " + place; nNoun = "the foreboding over " + place;
                    pVerb = "set a standing order on " + place + ": if " + IfWhat(w, e.Settlement, cond) + (years > 0 ? " within " + Text.Plural(years, "year") : "") + ", then " + then;
                    pNoun = whose + " standing order on " + place;
                    FateFacts(w, iv, facts, player ? "it fired in " : "it was borne out in ", player ? "it lapsed" : "it passed");
                    if (iv != null && iv.Outcome != 0) inForce = false;
                    detailTold = true; break;
                }
                case LeverKind.Raise:
                default:
                {
                    int raised = RaisedOf(x, e);
                    string rn = raised >= 0 ? (ctx >= 0 ? Names.CharacterIn(w, raised, ctx) : Names.Character(w, raised)) : null;
                    bool none = rn == null && e.Detail != null && e.Detail.StartsWith("no one", StringComparison.Ordinal);
                    if (rn != null)
                    {
                        nat = rn + " rose from obscurity in " + place; nNoun = "the rise of " + rn + " from obscurity";
                        pVerb = "raised " + rn + " to notice in " + place; pNoun = whose + " raising of " + rn;
                    }
                    else if (none)
                    {
                        nat = "a stir among the people of " + place + " came to nothing"; nNoun = "a stir in " + place;
                        pVerb = "tried to raise someone in " + place + ", but no one rose"; pNoun = whose + " attempt to raise someone in " + place;
                        detailTold = true;
                    }
                    else
                    {
                        nat = "someone in " + place + " began to rise to notice"; nNoun = "a stir in " + place;
                        pVerb = "raised someone to notice in " + place; pNoun = whose + " raising of someone in " + place;
                    }
                    break;
                }
            }
            if (player)
            {
                noun = pNoun;
                sentence = hand + " " + pVerb + " (strength " + e.Severity.ToString("0.##", CultureInfo.InvariantCulture) + ")";
                if (inForce) facts.Add("still in force");
            }
            else
            {
                noun = nNoun;
                sentence = nat;
                if (inForce) facts.Add("still going");
            }
            if (e.Detail != null && !detailTold) facts.Add(e.Detail);
        }

        /// <summary>M14: the realm a realm lever names: the event's polity (or the plan's; other = the plan's
        /// OtherPolity), else the realm of the place.</summary>
        private static string RealmName(StoryIndex x, WorldEvent e, Intervention iv, bool other)
        {
            var w = x.World;
            int id = other ? (iv != null ? iv.Plan.OtherPolity : 0) : (e.Polity > 0 ? e.Polity : iv != null ? iv.Plan.Polity : 0);
            if (id > 0 && id <= w.Polities.Count) return Names.Polity(w, id);
            if (other) return "a neighbouring realm";
            int s = e.Settlement;
            if (s > 0 && s <= w.Settlements.Count && w.Settlements[s - 1].PolityId is int pid && pid > 0 && pid <= w.Polities.Count) return Names.Polity(w, pid);
            return "the realm of " + Names.Settlement(w, s);
        }

        /// <summary>Appends where it happened unless the text already names the place.</summary>
        private static string AtPlace(string text, string how, string place) { return text.Contains(place) ? text : text + how + place; }

        /// <summary>A condition after "if": "famine comes", "raiders come", "Osby grows great".</summary>
        private static string IfWhat(World w, int settlement, int cond)
        {
            switch ((FateCondition)cond)
            {
                case FateCondition.Growth: return Names.Settlement(w, settlement) + " grows great";
                case FateCondition.Raid: return "raiders come";
                case FateCondition.RulerFall: return "the ruler falls";
                case FateCondition.None: return "the hour comes";
                default: return FateLevers.What(w, settlement, cond) + " comes";
            }
        }

        /// <summary>How a prophecy or standing order ended (fulfilled or fired: when; lapsed), if it has.</summary>
        private static void FateFacts(World w, Intervention iv, List<string> facts, string came, string lapsed)
        {
            if (iv == null || iv.Outcome == 0) return;
            if (iv.Outcome < 0) { facts.Add(lapsed); return; }
            var t = iv.Trigger != 0 ? MindSystem.EventById(w, iv.Trigger) : null;
            int season = t != null ? t.Season : iv.OutcomeEvent != 0 && MindSystem.EventById(w, iv.OutcomeEvent) is WorldEvent o ? o.Season : iv.EndSeason;
            facts.Add(came + Names.Year(season));
        }

        /// <summary>Where an intervention fell: "Velmor", "Velmor and Ulby", or "Velmor and its neighbours".</summary>
        private static string Reach(World w, WorldEvent e, Intervention iv)
        {
            string place = Names.Settlement(w, e.Settlement);
            if (iv == null || iv.Settlements.Count <= 1) return place;
            if (iv.Settlements.Count == 2)
                foreach (int id in iv.Settlements) if (id != e.Settlement) return place + " and " + Names.Settlement(w, id);
            return place + " and its neighbours";
        }

        /// <summary>Years a lasting intervention runs: the plan's, else from the event's span.</summary>
        private static int Years(WorldEvent e, Intervention iv)
        {
            if (iv != null && iv.Plan.Years > 0) return iv.Plan.Years;
            return Math.Max(1, (e.EndSeason - e.Season + 4) / 4);
        }

        /// <summary>The commodity a deposit lever touched: from Detail ("revealed copper"), the event, or the plan.</summary>
        private static string CommodityOf(WorldEvent e, Intervention iv, string marker, out bool fromDetail)
        {
            fromDetail = false;
            string named = Text.After(e.Detail, marker);
            if (!string.IsNullOrEmpty(named)) { fromDetail = true; return named; }
            if (e.Commodity >= 0 && e.Commodity < Commodities.Count) return Commodities.Name(e.Commodity);
            if (iv != null && iv.Plan.Commodity >= 0 && iv.Plan.Commodity < Commodities.Count) return Commodities.Name(iv.Plan.Commodity);
            return null;
        }

        /// <summary>The goal a vision gave ("to rule the chiefdom of Lunvale"): from the ambition it started, else the plan.</summary>
        private static string VisionGoal(StoryIndex x, WorldEvent e, Intervention iv)
        {
            var w = x.World;
            var c = e.CharacterId >= 0 ? Names.Find(w, e.CharacterId) : null;
            foreach (var o in x.Effects(e.Id))
                if (o.Type == WorldEventType.Ambition && o.CharacterId == e.CharacterId)
                    return Arcs.Goal(x, c, Arcs.FromEvent(x, o));
            var kind = iv != null ? iv.Plan.Ambition : AmbitionKind.None;
            if (kind == AmbitionKind.None && c != null) kind = c.Ambition;
            var a = new Arc { Kind = kind, Season = e.Season };
            if (c != null && c.Settlement > 0 && c.Settlement <= w.Settlements.Count)
            {
                var s = w.Settlements[c.Settlement - 1];
                a.Polity = s.PolityId; a.Town = c.Settlement;
            }
            if (kind == AmbitionKind.Faith && iv != null && iv.Plan.Idea > 0) a.Idea = iv.Plan.Idea;
            return Arcs.Goal(x, c, a);
        }

        /// <summary>Whom a whisper turned someone against.</summary>
        private static string GrudgeOf(StoryIndex x, WorldEvent e, Intervention iv, int ctx)
        {
            var w = x.World;
            int here = ctx >= 0 ? ctx : e.Settlement;
            if (iv != null)
                switch (iv.Plan.GrudgeKind)
                {
                    case GrudgeTarget.Polity: if (iv.Plan.GrudgeTarget > 0 && iv.Plan.GrudgeTarget <= w.Polities.Count) return Names.Polity(w, iv.Plan.GrudgeTarget); break;
                    case GrudgeTarget.Character: if (Names.Find(w, iv.Plan.GrudgeTarget) != null) return Names.CharacterIn(w, iv.Plan.GrudgeTarget, here); break;
                    case GrudgeTarget.Raiders: return Names.Raiders(w, iv.Plan.GrudgeTarget);
                }
            if (e.OtherCharacter >= 0) return Names.CharacterIn(w, e.OtherCharacter, here);
            if (e.Polity > 0 && e.Polity <= w.Polities.Count) return Names.Polity(w, e.Polity);
            return "an old enemy";
        }

        /// <summary>The person a Raise intervention brought to notice: the event's character, else the first rise citing it.</summary>
        internal static int RaisedOf(StoryIndex x, WorldEvent e)
        {
            if (e.CharacterId >= 0) return e.CharacterId;
            foreach (var o in x.Effects(e.Id))
                if (o.CharacterId >= 0 && IsRising(o.Type)) return o.CharacterId;
            return -1;
        }

        /// <summary>Events that bring a person to notice: promotions, prophets, generals, merchants, high priests and
        /// local figures.</summary>
        internal static bool IsRising(WorldEventType t)
        {
            return t == WorldEventType.Promotion || t == WorldEventType.Prophet || t == WorldEventType.General || t == WorldEventType.Merchant || t == WorldEventType.HighPriest
                || t == WorldEventType.Governor || t == WorldEventType.Landowner || t == WorldEventType.Scholar;
        }

        /// <summary>"to rule X" -> "ruling X"; "to grow rich" -> "growing rich".</summary>
        internal static string Gerund(string goal)
        {
            if (goal == null) return "a life's purpose";
            string g = goal.StartsWith("to ", StringComparison.Ordinal) ? goal.Substring(3) : goal;
            int sp = g.IndexOf(' ');
            string verb = sp < 0 ? g : g.Substring(0, sp), rest = sp < 0 ? "" : g.Substring(sp);
            string ing;
            switch (verb)
            {
                case "win": ing = "winning"; break;
                case "be": ing = "being"; break;
                default: ing = verb.EndsWith("e", StringComparison.Ordinal) && !verb.EndsWith("ee", StringComparison.Ordinal) ? verb.Substring(0, verb.Length - 1) + "ing" : verb + "ing"; break;
            }
            return ing + rest;
        }
    }
}
