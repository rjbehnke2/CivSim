using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using CivSim.Core.Characters;
using CivSim.Core.Simulation;

namespace CivSim.Core.Story
{
    /// <summary>
    /// Plain-language text for chronicle entries, shared by explanations, biographies and timelines. Two forms:
    /// a noun phrase to cite an event inside a sentence ("the famine in Velmor (years 110-111; food 40% short at its
    /// worst; 2,300 dead)") and a sentence for lists ("Famine in Velmor lasting 3 seasons: food 40% short at its
    /// worst, 2,300 dead."). Built from the event's structured fields; Detail is parsed only for counts the event
    /// carries nowhere else.
    /// </summary>
    public static partial class EventText
    {
        /// <summary>The event as a noun phrase with its date and facts in parentheses. playerView: interventions (M13)
        /// are told as the player's (or the storyteller's) doing instead of as natural events.</summary>
        public static string Noun(StoryIndex x, WorldEvent e, int context = -1, bool playerView = false)
        {
            Parts(x, e, context, out var noun, out _, out var facts, playerView);
            return noun + " (" + When(e) + (facts.Count > 0 ? "; " + string.Join("; ", facts) : "") + ")";
        }

        /// <summary>The event as a short noun phrase, no date or facts ("the riot in Velmor led by Asha").</summary>
        public static string Short(StoryIndex x, WorldEvent e, int context = -1, bool playerView = false)
        {
            Parts(x, e, context, out var noun, out _, out _, playerView);
            return noun;
        }

        /// <summary>The event as a sentence with its facts, no date ("The Red Jackals raided Velmor: 181 dead.").</summary>
        public static string Sentence(StoryIndex x, WorldEvent e, int context = -1, bool playerView = false)
        {
            Parts(x, e, context, out _, out var sentence, out var facts, playerView);
            return Text.Cap(sentence) + (facts.Count > 0 ? ": " + string.Join(", ", facts) : "") + ".";
        }

        /// <summary>"year 112", "years 110-111" for a famine across a new year, "from year 110" while still going.</summary>
        public static string When(WorldEvent e)
        {
            if (e.Type == WorldEventType.Famine)
            {
                if (e.IsOpen) return "from " + Names.Year(e.Season) + ", still going";
                int a = World.YearOf(e.Season), b = World.YearOf(e.EndSeason);
                if (b > a) return "years " + a + "-" + b;
            }
            if (e.Type == WorldEventType.Intervention && e.EndSeason > e.Season)
            {
                int a = World.YearOf(e.Season), b = World.YearOf(e.EndSeason);
                if (b > a) return "years " + a + "-" + b;
            }
            if (Old(e)) return BeforeMemory;
            return Names.Year(e.Season);
        }

        /// <summary>True for settlements on sites in the top third of climate volatility.</summary>
        public static bool HarshClimate(World w, int settlement)
        {
            if (settlement < 1 || settlement > w.Settlements.Count) return false;
            int site = w.Settlements[settlement - 1].SiteId;
            if (site < 1 || site > w.Sites.Count) return false;
            var p = w.Params;
            return w.Sites[site - 1].ClimateVolatility > p.ClimateVolatilityMin + 2.0 / 3 * (p.ClimateVolatilityMax - p.ClimateVolatilityMin);
        }

        /// <summary>", founder of Orithism," or ", leader of 3 riots," or "": who a person was, for news of their end.</summary>
        private static string Epithet(StoryIndex x, int characterId)
        {
            var c = Names.Find(x.World, characterId);
            if (c == null) return "";
            if (c.FoundedIdea >= 0 && x.Idea(c.FoundedIdea) is Idea i) return ", founder of " + i.Name + ",";
            if (c.HeirOf >= 0 && c.HouseId >= 0) return ", heir to " + Names.House(x.World, c.HouseId) + ",";
            if (c.RiotsLed >= 2) return ", leader of " + c.RiotsLed + " riots,";
            return "";
        }

        /// <summary>How old an event's character was, from their birth, as every other line of the story counts it (the
        /// chronicle's own note may be a year ahead: Character.AgeAt); -1 if unknown.</summary>
        private static int AgeThen(World w, WorldEvent e) { var c = Names.Find(w, e.CharacterId); return c != null ? c.AgeAt(e.Season) : -1; }

        [ThreadStatic] private static int _nest;

        private static void Parts(StoryIndex x, WorldEvent e, int ctx, out string noun, out string sentence, out List<string> facts, bool playerView = false)
        {
            // Character-AI text cites other events (an ambition's cause, a revenge's wrong); a bounded nesting depth
            // keeps hand-built or cyclic chronicles from recursing without end.
            if (_nest >= 4)
            {
                facts = new List<string>();
                noun = "an earlier " + Text.Words(e.Type.ToString());
                sentence = noun;
                return;
            }
            _nest++;
            try { PartsInner(x, e, ctx, out noun, out sentence, out facts, playerView); }
            finally { _nest--; }
        }

        private static void PartsInner(StoryIndex x, WorldEvent e, int ctx, out string noun, out string sentence, out List<string> facts, bool playerView)
        {
            var w = x.World;
            facts = new List<string>();
            string place = Names.Settlement(w, e.Settlement);
            string who = e.CharacterId >= 0 ? Names.CharacterIn(w, e.CharacterId, ctx >= 0 ? ctx : e.Settlement) : null;
            string other = e.OtherParty > 0 && e.OtherParty <= w.Settlements.Count ? Names.Settlement(w, e.OtherParty) : null;
            string agent = who ?? "someone";
            var idea = x.IdeaOf(e);
            string ideaName = idea != null ? idea.Name : null;
            if (Old(e)) { OldParts(x, e, place, agent, out noun, out sentence, facts); return; }
            switch (e.Type)
            {
                case WorldEventType.Famine:
                {
                    noun = "the famine in " + place;
                    int seasons = e.EndSeason - e.Season + 1;
                    sentence = "famine in " + place + (!e.IsOpen && seasons >= 2 ? " lasting " + seasons + " seasons" : "");
                    facts.Add(e.Severity >= 0.95 ? "the granaries ran empty" : "food " + Text.Pct(e.Severity) + " short at its worst");
                    if (HarshClimate(w, e.Settlement)) facts.Add("in a harsh climate");
                    if (e.IsOpen) facts.Add("still going");
                    break;
                }
                case WorldEventType.Plague:
                {
                    var cause = e.Causes.Count > 0 ? x.Event(e.Causes[0]) : null;
                    bool pandemic = cause != null && cause.Type == WorldEventType.Pandemic;
                    noun = pandemic ? "the pandemic's arrival in " + place : "the plague in " + place;
                    sentence = pandemic ? "the pandemic reached " + place : "plague struck " + place;
                    if (e.Severity >= 0.5) facts.Add("a severe outbreak");
                    break;
                }
                case WorldEventType.Pandemic:
                {
                    noun = "the pandemic of " + Names.Year(e.Season);
                    sentence = "a pandemic swept the world";
                    int reached = 0; long dead = 0;
                    foreach (var o in x.Effects(e.Id)) if (o.Type == WorldEventType.Plague) { reached++; dead += o.Deaths; }
                    if (reached > 0) facts.Add("reached " + reached + " settlement" + (reached == 1 ? "" : "s"));
                    if (dead > 0) facts.Add(Text.Num(dead) + " dead in all");
                    break;
                }
                case WorldEventType.Raid:
                {
                    string band = e.OtherParty >= 0 ? Names.Raiders(w, e.OtherParty) : "raiders";
                    noun = "the raid on " + place + " by " + band;
                    sentence = band + " raided " + place;
                    if (e.Severity >= 0.6) facts.Add("a heavy raid");
                    if (e.Deaths > 0) { facts.Add(Text.Num(e.Deaths) + " dead, about " + RealmText.OneIn(RealmText.RaidToll(w, e)) + " of its people"); return; } // 6.41
                    break;
                }
                case WorldEventType.Riot:
                    noun = "the riot in " + place + (who != null ? " led by " + who : "");
                    sentence = who != null ? who + " led a riot in " + place : "riot in " + place;
                    facts.Add("unrest at " + Text.Pct(e.Severity));
                    break;
                case WorldEventType.Promotion:
                {
                    noun = "the rise of " + agent;
                    var ch = Names.Find(w, e.CharacterId);
                    bool heir = ch != null && ch.HeirOf >= 0 && ch.HouseId >= 0;
                    sentence = agent + (heir ? ", heir to " + Names.House(w, ch.HouseId) + "," : "") + " rose to lead the discontented of " + place;
                    int took = Text.IntAfter(e.Detail, "movement of character ");
                    if (took > 0) facts.Add("taking over the movement of " + Names.Character(w, took));
                    break;
                }
                case WorldEventType.Suppression:
                {
                    string whoFull = agent + Epithet(x, e.CharacterId);
                    if (e.Detail == "executed") { noun = "the execution of " + agent; sentence = whoFull + " was executed in " + place; }
                    else
                    {
                        int years = Text.FirstInt(e.Detail);
                        noun = "the imprisonment of " + agent;
                        sentence = whoFull + " was imprisoned in " + place + (years > 0 ? " for " + years + " years" : "");
                    }
                    break;
                }
                case WorldEventType.Death:
                {
                    string how = Text.AgedAt(e.Detail ?? "died", AgeThen(w, e));
                    noun = "the death of " + agent;
                    sentence = agent + Epithet(x, e.CharacterId) + (Text.Passive(how) ? " was " : " ") + how;
                    break;
                }
                case WorldEventType.Return:
                    noun = agent + "'s return to private life";
                    sentence = agent + Epithet(x, e.CharacterId) + " " + Text.AgedAt(e.Detail ?? "faded back into the population", AgeThen(w, e));
                    break;
                case WorldEventType.Faction:
                {
                    var g = x.GroupOf(e);
                    int n = Text.FirstInt(e.Detail);
                    bool branch = (g != null && g.ParentGroup >= 0) || (e.Detail != null && e.Detail.StartsWith("branch", StringComparison.Ordinal));
                    if (branch)
                    {
                        string from = g != null && w.Groups.TryGetValue(g.ParentGroup, out var parent) ? Names.Settlement(w, parent.Settlement) : null;
                        noun = "the spread of " + agent + "'s movement to " + place;
                        sentence = agent + "'s movement spread " + (from != null ? "from " + from + " " : "") + "to " + place;
                    }
                    else
                    {
                        noun = "the movement " + agent + " founded in " + place;
                        sentence = agent + " founded a movement in " + place;
                    }
                    if (n > 0) facts.Add(Text.Num(n) + " followers");
                    break;
                }
                case WorldEventType.FactionEnd:
                {
                    var g = x.GroupOf(e);
                    int founder = g != null ? g.FounderId : Text.IntAfter(e.Detail, "character ");
                    string whose = founder > 0 ? Names.CharacterIn(w, founder, e.Settlement) + "'s movement" : "a movement";
                    noun = "the end of " + whose + " in " + place;
                    sentence = whose + " in " + place + " dissolved" + (g != null ? " after " + Text.Plural((g.DissolvedSeason - g.FormedSeason) / 4, "year") : "");
                    if (g != null) facts.Add("at its peak " + Text.Num(g.PeakSize) + " followers");
                    break;
                }
                case WorldEventType.Split:
                {
                    string axis = Text.WordAfter(e.Detail, "split on ");
                    noun = "a rift among the people of " + place;
                    sentence = "the people of " + place + " split" + (axis != null ? " over " + Text.AxisTopic(axis) : "");
                    break;
                }
                case WorldEventType.Merge:
                    noun = "a splinter group rejoining the rest of " + place;
                    sentence = "a splinter group in " + place + " merged back";
                    break;
                case WorldEventType.Migration:
                {
                    int n = Text.FirstInt(e.Detail);
                    string people = n > 0 ? Text.Num(n) + " people" : "people";
                    noun = "the departure of " + people + " from " + place + (other != null ? " for " + other : "");
                    sentence = people + " left " + place + (other != null ? " for " + other : "");
                    if (e.Severity > 0) facts.Add(Text.Pct(e.Severity) + " of the town");
                    break;
                }
                case WorldEventType.Founding:
                {
                    int n = Text.FirstInt(e.Detail);
                    noun = "the founding of " + place;
                    sentence = (other != null ? "settlers from " + other : "settlers") + " founded " + place;
                    if (n > 0) facts.Add(Text.Num(n) + " settlers");
                    break;
                }
                case WorldEventType.Abandonment:
                {
                    int n = Text.IntAfter(e.Detail, "with ");
                    noun = "the abandonment of " + place;
                    sentence = place + " was abandoned" + (other != null ? " and its people moved to " + other : "");
                    if (n >= 0) facts.Add(Text.Num(n) + " people left");
                    break;
                }
                case WorldEventType.IdeaFounded:
                {
                    string kind = idea != null ? (idea.IsBelief ? "belief" : "custom") : null;
                    string name = ideaName ?? "a new idea";
                    noun = "the founding of " + name + (who != null ? " by " + who : "");
                    sentence = (who ?? "someone") + " founded " + name + (kind == "belief" ? ", a new belief," : "") + " in " + place;
                    break;
                }
                case WorldEventType.Schism:
                {
                    var parent = idea != null && idea.Parents.Count > 0 ? x.Idea(idea.Parents[0]) : null;
                    string name = ideaName ?? "a new idea", from = parent != null ? parent.Name : "the old faith";
                    if (who != null)
                    {
                        noun = who + "'s break from " + from + " to found " + name;
                        sentence = who + " broke from " + from + " and founded " + name + " in " + place;
                    }
                    else
                    {
                        noun = "the rise of " + name + ", a variant of " + from;
                        sentence = name + " arose in " + place + " as a local variant of " + from;
                    }
                    break;
                }
                case WorldEventType.Syncretism:
                {
                    var a = idea != null && idea.Parents.Count > 0 ? x.Idea(idea.Parents[0]) : null;
                    var b = idea != null && idea.Parents.Count > 1 ? x.Idea(idea.Parents[1]) : null;
                    string name = ideaName ?? "a new belief";
                    string both = a != null && b != null ? a.Name + " and " + b.Name : "two faiths";
                    noun = "the blending of " + both + " into " + name;
                    sentence = name + " arose in " + place + ", blending " + both;
                    break;
                }
                case WorldEventType.Conversion:
                {
                    string name = ideaName ?? Text.After(e.Detail, "hold ") ?? "a new faith";
                    noun = "the conversion of " + place + " to " + name;
                    sentence = "most people in " + place + " came to hold " + name;
                    if (e.Severity > 0) facts.Add(Text.Pct(e.Severity) + " of the people");
                    break;
                }
                case WorldEventType.IdeaExtinct:
                {
                    string name = ideaName ?? "an idea";
                    noun = "the end of " + name;
                    sentence = name + " died out";
                    if (idea != null) facts.Add("at its height " + Text.Num(idea.PeakHolders) + " followers in " + Text.Plural(idea.PeakSettlements, "settlement"));
                    break;
                }
                case WorldEventType.TempleFounded:
                {
                    // Detail: "a temple of X[, its first: X becomes a religion]"
                    string name = Text.Between(e.Detail, "a temple of ", ",") ?? Text.After(e.Detail, "a temple of ") ?? "a faith";
                    bool first = e.Detail != null && e.Detail.Contains("becomes a religion");
                    noun = "the temple of " + name + " in " + place;
                    sentence = "a temple of " + name + " was founded in " + place;
                    if (first) facts.Add("its first: " + name + " became a religion");
                    if (e.Severity > 0) facts.Add(Text.Pct(e.Severity) + " of the people held the faith");
                    break;
                }
                case WorldEventType.TempleClosed:
                {
                    // Detail: "the temple of X closed: why[ (most now hold Y)]"
                    string name = Text.Between(e.Detail, "the temple of ", " closed") ?? "a faith";
                    noun = "the closing of the temple of " + name + " in " + place;
                    sentence = "the temple of " + name + " in " + place + " closed";
                    string why = Text.After(e.Detail, "closed: ");
                    if (why != null) facts.Add(why);
                    break;
                }
                case WorldEventType.Rivalry:
                {
                    // Detail: "X against Y in settlement N"
                    string a = e.Detail != null && e.Detail.Contains(" against ") ? e.Detail.Substring(0, e.Detail.IndexOf(" against ")) : "one faith";
                    string b = Text.Between(e.Detail, " against ", " in settlement") ?? "another";
                    noun = "the rivalry of " + place + " and " + (other ?? "a neighbour");
                    sentence = place + " (" + a + ") and " + (other ?? "a neighbour") + " (" + b + ") became rivals in faith";
                    break;
                }
                case WorldEventType.TechInvented:
                {
                    string tech = e.Detail ?? "a new technique";
                    noun = "the invention of " + tech + " in " + place;
                    sentence = place + " invented " + tech;
                    if (who != null) facts.Add("the work of " + who);
                    int t = Array.FindIndex(Techs.All, d => d.Name == e.Detail);
                    if (t >= 0)
                    {
                        if (w.TechFirst[t] == e.Id) facts.Add("the first anywhere");
                        int knowers = 0, alive = 0;
                        foreach (var s in w.Settlements) if (s.Alive) { alive++; if (TechSystem.Knows(s, t)) knowers++; }
                        if (knowers > 1) facts.Add("in time " + Text.Plural(knowers, "settlement") + " knew it");
                    }
                    break;
                }
                case WorldEventType.TechLost:
                {
                    string tech = e.Detail ?? "a technique";
                    noun = "the loss of " + tech + " in " + place;
                    sentence = place + " forgot " + tech + ": too few were left to keep it";
                    break;
                }
                case WorldEventType.RealmSplit:
                    RealmText.Split(x, e, who, ctx >= 0 ? ctx : e.Settlement, out noun, out sentence, facts); // 6.41
                    break;
                case WorldEventType.PolityFounded:
                {
                    string pol = Names.Polity(w, e.Polity);
                    noun = "the founding of " + pol;
                    if (RealmText.Founding(x, e, who, pol, place) is string claimed) { sentence = claimed; break; } // 6.41: a part of a broken realm
                    if (who != null) sentence = agent + " founded " + pol + " at " + place;
                    else sentence = pol + " was founded at " + place;
                    if (e.Detail != null) facts.Add(e.Detail);
                    break;
                }
                case WorldEventType.PolityJoined:
                {
                    string pol = Names.Polity(w, e.Polity);
                    noun = place + " joining " + pol;
                    sentence = place + " joined " + pol;
                    if (e.Detail == "as a colony") sentence = place + " was founded as a colony of " + pol;
                    else if (e.Detail == "brought under rule") sentence = place + " was brought under the rule of " + pol + (who != null ? " by " + who : "");
                    break;
                }
                case WorldEventType.Secession:
                {
                    string pol = Names.Polity(w, e.Polity);
                    noun = "the secession of " + place + " from " + pol;
                    sentence = place + " broke away from " + pol;
                    if (who != null) facts.Add("led by " + who);
                    break;
                }
                case WorldEventType.Succession:
                {
                    string pol = Names.Polity(w, e.Polity);
                    noun = (who != null ? who + " taking power in " : "a change of rule in ") + pol;
                    sentence = who != null ? agent + " came to rule " + pol : pol + " changed hands";
                    if (e.Detail != null) facts.Add(e.Detail);
                    if (Families.Of(w, Names.Find(w, e.CharacterId)) is Child heir && e.Detail == "heir of the house") facts.Add("child of " + Family.Parents(w, heir, ctx >= 0 ? ctx : e.Settlement));
                    break;
                }
                case WorldEventType.Birth:
                {
                    var c = Family.ChildOf(w, e);
                    string child = c != null ? Names.ChildGiven(w, c.Id) : "a child", parents = c != null ? Family.Parents(w, c, ctx >= 0 ? ctx : e.Settlement) : agent;
                    noun = "the birth of " + child + " to " + parents;
                    sentence = child + " was born to " + parents + " in " + place;
                    if (c != null) facts.Add("a child of " + Names.House(w, c.HouseId));
                    break;
                }
                case WorldEventType.Coup:
                {
                    string pol = Names.Polity(w, e.Polity);
                    noun = "the coup in " + pol + (who != null ? " by " + who : "");
                    sentence = agent + " seized power in " + pol;
                    break;
                }
                case WorldEventType.Law:
                {
                    string pol = Names.Polity(w, e.Polity);
                    string what = e.Detail ?? "a law";
                    noun = pol + " having " + what;
                    sentence = Text.Cap(pol) + " " + what;
                    if (who != null) facts.Add("under " + who);
                    break;
                }
                case WorldEventType.PolityEnded:
                {
                    string pol = Names.Polity(w, e.Polity);
                    noun = "the end of " + pol;
                    sentence = pol + " came to an end";
                    if (e.Detail != null) facts.Add(e.Detail);
                    break;
                }
                case WorldEventType.WarDeclared:
                {
                    var war = e.War > 0 && e.War <= w.Wars.Count ? w.Wars[e.War - 1] : null;
                    string att = Names.Polity(w, e.Polity), def = war != null ? Names.Polity(w, war.Defender) : "its neighbour";
                    noun = Names.War(w, e.War);
                    sentence = att + " went to war against " + def;
                    if (e.Detail == "hunger") facts.Add("driven by hunger");
                    else if (e.Detail == "faith") facts.Add("a war of faith");
                    else if (e.Detail == "revenge") facts.Add("for revenge");
                    else if (e.Detail == "trade") facts.Add("over trade");
                    else if (e.Detail == "claim") facts.Add("over the rule of the realm they had been");
                    else facts.Add("out of ambition");
                    if (who != null) facts.Add("under " + who);
                    if (war != null && war.Ended) facts.Add("it ended in " + Names.Year(war.EndSeason) + " (" + war.Outcome + ")");
                    break;
                }
                case WorldEventType.Battle:
                {
                    noun = "the battle of " + place;
                    bool att = e.Detail == "the attackers won";
                    sentence = (att ? "The attackers won the battle of " : "The defenders held at the battle of ") + place;
                    if (who != null) facts.Add("won under " + who);
                    break;
                }
                case WorldEventType.Conquest:
                {
                    string win = Names.Polity(w, e.Polity), lose = Names.Polity(w, e.OtherParty);
                    noun = "the conquest of " + place + " by " + win;
                    sentence = win + " took " + place + " from " + lose;
                    if (e.Detail != null) facts.Add(e.Detail);
                    break;
                }
                case WorldEventType.Peace:
                {
                    noun = "the peace ending " + Names.War(w, e.War);
                    string win = e.Polity > 0 ? Names.Polity(w, e.Polity) : null, lose = e.OtherParty > 0 ? Names.Polity(w, e.OtherParty) : null;
                    sentence = Text.Cap(Names.War(w, e.War)) + " ended";
                    if (e.Detail != null && e.Detail.StartsWith("tribute") && win != null && lose != null) facts.Add(lose + " pays " + win + " " + e.Detail);
                    else if (e.Detail == "conquest" && win != null) facts.Add("in conquest by " + win);
                    else if (e.Detail != null) facts.Add(e.Detail);
                    break;
                }
                case WorldEventType.General:
                {
                    noun = agent + " taking command";
                    sentence = agent + " took command of the army of " + Names.Polity(w, e.Polity) + " at " + place;
                    if (e.War > 0) facts.Add("in " + Names.War(w, e.War));
                    break;
                }
                case WorldEventType.MarketTown:
                {
                    noun = "the rise of the market at " + place;
                    sentence = place + " became a market town";
                    if (e.Detail != null) facts.Add("with " + e.Detail);
                    break;
                }
                case WorldEventType.MarketLost:
                {
                    noun = "the decline of the market at " + place;
                    sentence = "The market at " + place + " declined";
                    break;
                }
                case WorldEventType.Merchant:
                {
                    var ch = Names.Find(w, e.CharacterId);
                    noun = "the rise of the merchant " + agent;
                    sentence = agent + " rose as a merchant in " + place;
                    if (e.Detail == "heir to a merchant house" && ch != null && ch.HouseId >= 0) facts.Add("heir to " + Names.House(w, ch.HouseId));
                    else if (ch != null && ch.HouseId >= 0) facts.Add("founding " + Names.House(w, ch.HouseId));
                    break;
                }
                case WorldEventType.Route:
                {
                    string road = Names.Road(w, e.Settlement, e.OtherParty, e.Commodity);
                    noun = "the opening of " + road;
                    sentence = Text.Cap(road) + " became a trade route";
                    break;
                }
                case WorldEventType.RouteLost:
                {
                    string road = Names.Road(w, e.Settlement, e.OtherParty, e.Commodity);
                    noun = "the decline of " + road;
                    sentence = Text.Cap(road) + " fell out of use";
                    break;
                }
                case WorldEventType.Caravan:
                {
                    noun = "the first caravan from " + place + " to " + (other ?? "afar");
                    sentence = "The first caravan from " + place + " reached " + (other ?? "a distant market");
                    if (e.Commodity >= 0) facts.Add("carrying " + Names.Commodity(e.Commodity));
                    break;
                }
                case WorldEventType.Banditry:
                {
                    string road = other != null ? Names.Road(w, e.Settlement, e.OtherParty) : "the roads near " + place;
                    noun = "banditry on " + road;
                    sentence = "Bandits " + (e.Detail != null && e.Detail.Contains("caravan") ? "took a caravan on " : "infested ") + road;
                    break;
                }
                case WorldEventType.TradePact:
                case WorldEventType.Embargo:
                {
                    string a = Names.Polity(w, e.Polity), b = Names.Polity(w, e.OtherParty);
                    bool pact = e.Type == WorldEventType.TradePact;
                    if (e.Detail == "pact broken by war") { noun = "the end of the trade pact between " + a + " and " + b; sentence = "War broke the trade pact between " + a + " and " + b; }
                    else if (e.Detail == "embargo ended by war") { noun = "the end of " + a + "'s embargo on " + b; sentence = "War ended " + a + "'s embargo on " + b; }
                    else if (e.Detail == "embargo lifted") { noun = "the lifting of " + a + "'s embargo on " + b; sentence = Text.Cap(a) + " lifted its embargo on " + b; }
                    else if (pact) { noun = "the trade pact between " + a + " and " + b; sentence = Text.Cap(a) + " and " + b + " signed a trade pact"; if (who != null && e.Detail == "urged by a merchant") facts.Add("urged by " + who); }
                    else { noun = a + "'s embargo on " + b; sentence = Text.Cap(a) + " placed an embargo on " + b; }
                    break;
                }
                case WorldEventType.Shortage:
                {
                    string what = Names.Commodity(e.Commodity);
                    noun = "the " + what + " shortage in " + place;
                    sentence = Text.Cap(what) + " ran short in " + place;
                    facts.Add(Text.Pct(1 - e.Severity) + " of need met");
                    if (other != null) facts.Add("once supplied by " + other);
                    break;
                }
                case WorldEventType.HighPriest:
                {
                    string name = Text.After(e.Detail, "high priest of ") ?? "the faith";
                    noun = "the ordination of " + agent;
                    sentence = agent + " became high priest of " + name + " in " + place;
                    if (e.Causes.Count > 1) facts.Add("known for feeding the hungry");
                    break;
                }
                case WorldEventType.Governor:
                {
                    noun = "the appointment of " + agent + " as governor of " + place;
                    sentence = agent + " became governor of " + place + (e.Polity > 0 ? " for " + Names.Polity(w, e.Polity) : "");
                    break;
                }
                case WorldEventType.GovernorOut:
                {
                    noun = "the end of " + agent + "'s rule as governor of " + place;
                    sentence = agent + " lost the office of governor of " + place;
                    if (e.Detail != null) facts.Add(e.Detail);
                    break;
                }
                case WorldEventType.Landowner:
                {
                    noun = "the rise of the landowner " + agent;
                    sentence = agent + " became the greatest landowner of " + place;
                    break;
                }
                case WorldEventType.Scholar:
                {
                    noun = "the rise of the scholar " + agent;
                    sentence = agent + " won a name as a scholar in " + place;
                    break;
                }
                case WorldEventType.Prophet:
                {
                    noun = "the rise of the prophet " + agent;
                    sentence = agent + " rose as a prophet in " + place;
                    string after = Text.After(e.Detail, "after the ");
                    if (after != null) facts.Add("after the " + after);
                    break;
                }
                case WorldEventType.Decision:
                    Decision(x, e, ctx, agent, place, out noun, out sentence, facts);
                    break;
                case WorldEventType.Intervention:
                    Intervention(x, e, ctx, playerView, out noun, out sentence, facts);
                    break;
                case WorldEventType.Ambition:
                {
                    var c = Names.Find(w, e.CharacterId);
                    string goal = Arcs.Goal(x, c, Arcs.ArcFor(x, e));
                    var cause = e.Causes.Count > 0 ? x.Event(e.Causes[0]) : null;
                    if (cause != null && Reasons.OwnBeginning(e, cause)) cause = null; // it would run in a circle
                    switch (e.Detail)
                    {
                        case "achieved":
                            noun = "the fulfilment of " + agent + "'s ambition " + goal;
                            sentence = agent + " achieved the ambition " + goal;
                            if (cause != null) facts.Add("through " + CauseShort(x, cause, ctx));
                            break;
                        case "failed":
                            noun = "the failure of " + agent + "'s ambition " + goal;
                            sentence = agent + " failed in the ambition " + goal;
                            if (cause != null) facts.Add("after " + CauseShort(x, cause, ctx));
                            break;
                        case "gave up":
                            noun = agent + "'s giving up the ambition " + goal;
                            sentence = agent + " gave up the ambition " + goal;
                            if (cause != null) facts.Add("after " + CauseShort(x, cause, ctx));
                            break;
                        case "took up":
                        case null:
                            noun = agent + "'s ambition " + goal;
                            sentence = agent + " set out " + goal;
                            break;
                        default:
                            noun = agent + "'s ambition " + goal;
                            sentence = agent + " had the ambition " + goal;
                            facts.Add(e.Detail);
                            break;
                    }
                    break;
                }
                case WorldEventType.Bond:
                {
                    string b = e.OtherCharacter >= 0 ? Names.CharacterIn(w, e.OtherCharacter, ctx >= 0 ? ctx : e.Settlement) : "another";
                    switch (e.Detail)
                    {
                        case "friends": noun = "the friendship of " + agent + " and " + b; sentence = agent + " and " + b + " became friends"; break;
                        case "rivals": noun = "the rivalry between " + agent + " and " + b; sentence = agent + " and " + b + " became rivals"; break;
                        case "married": noun = "the marriage of " + agent + " and " + b; sentence = agent + " married " + b; break;
                        case "patron":
                        {
                            // CharacterId is the client and OtherCharacter the patron, unless the data says otherwise.
                            var ca = Names.Find(w, e.CharacterId); var cb = Names.Find(w, e.OtherCharacter);
                            bool aIsPatron = cb != null && ca != null && cb.PatronId == ca.Id && ca.PatronId != cb.Id;
                            string patron = aIsPatron ? agent : b, client = aIsPatron ? b : agent;
                            noun = patron + "'s patronage of " + client;
                            sentence = client + " became a client of " + patron;
                            break;
                        }
                        case "widowed": noun = "the death of " + agent + "'s spouse " + b; sentence = agent + " was widowed when " + b + " died in ordinary life"; break;
                        case "feud inherited":
                        {
                            noun = "the feud between " + agent + " and " + b;
                            sentence = agent + " inherited a feud with " + b;
                            var ca = Names.Find(w, e.CharacterId);
                            if (ca != null && ca.HeirOf >= 0 && ca.HeirOf != ca.Id) facts.Add("as heir to " + Names.CharacterIn(w, ca.HeirOf, ctx >= 0 ? ctx : e.Settlement));
                            break;
                        }
                        case "betrayed": noun = agent + "'s betrayal of " + b; sentence = agent + " betrayed " + b; break;
                        case "reconciled": noun = "the reconciliation of " + agent + " and " + b; sentence = agent + " and " + b + " were reconciled"; break;
                        default:
                            noun = "the tie between " + agent + " and " + b; sentence = agent + " and " + b + " formed a tie";
                            if (e.Detail != null) facts.Add(e.Detail);
                            break;
                    }
                    break;
                }
                case WorldEventType.Assassination:
                {
                    string victim = e.OtherCharacter >= 0 ? Names.CharacterIn(w, e.OtherCharacter, ctx >= 0 ? ctx : e.Settlement) : "a rival";
                    if (e.Detail == "killed")
                    {
                        noun = "the assassination of " + victim + (who != null ? " by " + who : "");
                        sentence = (who != null ? who + " had " + victim + " killed" : victim + " was assassinated") + " in " + place;
                    }
                    else
                    {
                        noun = "the attempt on the life of " + victim + (who != null ? " by " + who : "");
                        sentence = (who != null ? who + "'s" : "an") + " attempt on the life of " + victim + " in " + place + " failed";
                        if (e.Detail == "failed and was executed") sentence += ", and " + (who ?? "the assassin") + " was executed";
                        else if (e.Detail != null && e.Detail != "failed") facts.Add(e.Detail);
                    }
                    break;
                }
                default:
                    noun = "the " + Text.Words(e.Type.ToString()) + (e.Settlement > 0 ? " in " + place : "");
                    sentence = Text.Words(e.Type.ToString()) + (e.Settlement > 0 ? " in " + place : "");
                    if (who != null) facts.Add(who);
                    if (e.Detail != null) facts.Add(e.Detail);
                    break;
            }
            // Hindsight for ideas that caught on: how far the new idea went.
            if (idea != null && (e.Type == WorldEventType.IdeaFounded || e.Type == WorldEventType.Schism || e.Type == WorldEventType.Syncretism) && idea.PeakSettlements >= 3)
                facts.Add("in time it reached " + Text.Plural(idea.PeakSettlements, "settlement"));
            if (e.Deaths > 0 && e.Type != WorldEventType.Pandemic && e.Type != WorldEventType.Death && e.Type != WorldEventType.Suppression && e.Type != WorldEventType.Assassination)
                facts.Add(Text.Num(e.Deaths) + " dead");
        }

        /// <summary>A cited event's short noun (the decisive event of an ambition, a revenge's wrong).</summary>
        private static string CauseShort(StoryIndex x, WorldEvent cause, int ctx)
        {
            Parts(x, cause, ctx, out var noun, out _, out _);
            return noun;
        }

        /// <summary>Outcomes (WorldEvent.Detail of a Decision) that say the deed itself was never done.</summary>
        private static readonly HashSet<string> NeverDone = new HashSet<string>
        {
            "found no match", "was refused", "found no follower", "had nothing to invest", "found no land to settle", "found no temple to endow", "had no faith to preach",
            "had already founded a way", "found no temple to rouse", "found no faith to take up", "found no one to raid", "found nowhere to go", "was caught", "found no ruler to back",
        };

        /// <summary>A deed that was never done is told as tried: someone refused did not marry.</summary>
        private static void Tried(ActionKind kind, string whom, string side, string town, string place, ref string verb, ref string what)
        {
            switch (kind)
            {
                case ActionKind.BackRuler: verb = "looked for a ruler to back"; what = "search for a ruler to back"; break;
                case ActionKind.Marry: verb = whom != null ? "asked to marry " + whom : "looked for a match"; what = whom != null ? "proposal to " + whom : "search for a match"; break;
                case ActionKind.Recruit: verb = "looked for followers in " + town; what = "search for followers in " + town; break;
                case ActionKind.Invest: verb = "hoped to invest in a trade venture"; what = "hope of a trade venture"; break;
                case ActionKind.LeadSettlers: verb = "hoped to lead settlers out of " + place; what = "hope of leading settlers from " + place; break;
                case ActionKind.FundTemple: verb = "hoped to endow a temple in " + town; what = "hope of endowing a temple in " + town; break;
                case ActionKind.Preach: verb = "hoped to preach in " + town; what = "hope of preaching in " + town; break;
                case ActionKind.FoundFaith: verb = "hoped to teach a new way in " + town; what = "hope of a new teaching in " + town; break;
                case ActionKind.Persecute: verb = "tried to rouse " + town + " against unbelievers"; what = "call against unbelievers in " + town; break;
                case ActionKind.Convert: verb = "looked for another faith in " + place; what = "search for another faith in " + place; break;
                case ActionKind.LeadRaid: verb = "hoped to lead a raid"; what = "hope of a raid"; break;
                case ActionKind.Defect: verb = "tried to go over to " + side; what = "attempt to go over to " + side; break;
            }
        }

        /// <summary>A notable's decision (M12): what they did and to whom, why (the reason as a fact of the
        /// sentence), and how it went (Detail).</summary>
        private static void Decision(StoryIndex x, WorldEvent e, int ctx, string agent, string place, out string noun, out string sentence, List<string> facts)
        {
            var w = x.World;
            int here = ctx >= 0 ? ctx : e.Settlement;
            string tc = e.OtherCharacter >= 0 ? Names.CharacterIn(w, e.OtherCharacter, here) : null;
            string tp = e.Polity > 0 && e.Polity <= w.Polities.Count ? Names.Polity(w, e.Polity) : null;
            string ts = e.OtherParty > 0 && e.OtherParty <= w.Settlements.Count ? Names.Settlement(w, e.OtherParty) : null;
            string town = ts ?? place;
            string verb, what;
            if (!Arcs.TryAction(e, out var kind)) { verb = "made a fateful choice"; what = "decision"; }
            else switch (kind)
            {
                case ActionKind.PlotCoup:
                {
                    string target = tc != null ? tc + (tp != null ? ", ruler of " + tp : "") : "the ruler of " + (tp ?? place);
                    verb = "plotted against " + target; what = "plot against " + target; break;
                }
                case ActionKind.SeekPower: verb = "sought power in " + (tp ?? town); what = "bid for power in " + (tp ?? town); break;
                case ActionKind.PushLaw: verb = "pressed " + (tp ?? "the rulers of " + place) + " for a new law"; what = "push for a new law in " + (tp ?? place); break;
                case ActionKind.RallyUnrest: verb = "stirred up the people of " + town; what = "stirring of unrest in " + town; break;
                case ActionKind.BackRuler:
                {
                    string target = tc != null ? tc + (tp != null ? ", ruler of " + tp : "") : "the ruler of " + (tp ?? place);
                    verb = "backed " + target; what = "support for " + target; break;
                }
                case ActionKind.Marry: verb = tc != null ? "married " + tc : "married into another house"; what = tc != null ? "marriage to " + tc : "marriage"; break;
                case ActionKind.Recruit: verb = "gathered followers in " + town; what = "gathering of followers in " + town; break;
                case ActionKind.Invest: verb = "invested in a trade venture" + (ts != null ? " with " + ts : ""); what = "trade venture" + (ts != null ? " with " + ts : ""); break;
                case ActionKind.LeadSettlers: verb = "led settlers out of " + place + (ts != null && e.OtherParty != e.Settlement ? " to found " + ts : " to found a new town"); what = "settling party from " + place; break;
                case ActionKind.FundTemple: verb = "endowed the temple of " + town; what = "endowment of the temple of " + town; break;
                case ActionKind.Hoard: verb = "hoarded wealth in " + place; what = "hoarding in " + place; break;
                case ActionKind.GiveAlms: verb = "gave alms to the poor of " + town; what = "alms to the poor of " + town; break;
                case ActionKind.Preach:
                {
                    string faith = Arcs.FaithOf(x, Names.Find(w, e.CharacterId)) ?? "the faith";
                    verb = "preached " + faith + " in " + town; what = "preaching in " + town; break;
                }
                case ActionKind.FoundFaith: verb = "began to teach a new way in " + town; what = "new teaching in " + town; break;
                case ActionKind.Persecute: verb = "persecuted unbelievers in " + town; what = "persecution of unbelievers in " + town; break;
                case ActionKind.Convert: verb = "took up the faith of their neighbours in " + place; what = "conversion in " + place; break;
                case ActionKind.UrgeWar: verb = "urged war" + (tp != null ? " on " + tp : ""); what = "call for war" + (tp != null ? " on " + tp : ""); break;
                case ActionKind.LeadRaid: verb = "led a raid on " + (ts ?? tp ?? "a neighbour"); what = "raid on " + (ts ?? tp ?? "a neighbour"); break;
                case ActionKind.Assassinate: verb = "plotted to kill " + (tc ?? "a rival"); what = "plot to kill " + (tc ?? "a rival"); break;
                case ActionKind.Defect: verb = "went over to " + (tp ?? "the other side"); what = "defection to " + (tp ?? "the other side"); break;
                default: verb = Actions.Of(kind).Verb; what = "decision"; break;
            }
            if (NeverDone.Contains(e.Detail ?? "")) Tried(kind, tc, tp ?? "the other side", town, place, ref verb, ref what);
            noun = agent + "'s " + what;
            string why = Arcs.Reason(x, e);
            sentence = agent + " " + verb + (why.Length > 0 ? " " + why : "");
            switch (e.Detail)
            {
                case null: break;
                case "married": case "went over to a neighbouring polity": break; // the sentence has said so
                case "went over to the enemy": facts.Add("the enemy in war"); break;
                case "failed": facts.Add("it failed"); break;
                case "succeeded": facts.Add("it worked"); break;
                default: facts.Add(e.Detail); break;
            }
        }
    }

    /// <summary>Small text helpers (invariant culture throughout).</summary>
    internal static class Text
    {
        public static string Num(long n) { return n.ToString("N0", CultureInfo.InvariantCulture); }
        public static string Pct(double share) { return share > 0 && share < 0.005 ? "under 1%" : Math.Round(100 * share).ToString("0", CultureInfo.InvariantCulture) + "%"; }
        public static string Plural(long n, string word) { return Num(n) + " " + word + (n == 1 ? "" : "s"); }
        /// <summary>True for fates told in the passive ("executed", "killed in battle", "assassinated", "deposed and killed").</summary>
        public static bool Passive(string how)
        {
            return how.StartsWith("executed", StringComparison.Ordinal) || how.StartsWith("killed", StringComparison.Ordinal)
                || how.StartsWith("assassinated", StringComparison.Ordinal) || how.StartsWith("deposed", StringComparison.Ordinal);
        }

        public static string Cap(string s) { return string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }

        /// <summary>"a", "a and b", "a, b and c".</summary>
        public static string Join(IList<string> items)
        {
            if (items.Count == 0) return "";
            if (items.Count == 1) return items[0];
            var head = new string[items.Count - 1];
            for (int i = 0; i < head.Length; i++) head[i] = items[i];
            return string.Join(", ", head) + " and " + items[items.Count - 1];
        }

        /// <summary>"IdeaFounded" -> "idea founded".</summary>
        public static string Words(string camel)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < camel.Length; i++)
            {
                char c = camel[i];
                if (char.IsUpper(c) && i > 0) sb.Append(' ');
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        /// <summary>The first whole number in s, or -1.</summary>
        public static int FirstInt(string s)
        {
            if (s == null) return -1;
            for (int i = 0; i < s.Length; i++)
                if (char.IsDigit(s[i]))
                {
                    int j = i; long v = 0;
                    while (j < s.Length && char.IsDigit(s[j]) && v < int.MaxValue) v = v * 10 + (s[j++] - '0');
                    return (int)Math.Min(v, int.MaxValue);
                }
            return -1;
        }

        /// <summary>The whole number right after a marker in s, or -1.</summary>
        public static int IntAfter(string s, string marker)
        {
            if (s == null) return -1;
            int i = s.IndexOf(marker, StringComparison.Ordinal);
            return i < 0 ? -1 : FirstInt(s.Substring(i + marker.Length));
        }

        /// <summary>The rest of s after a marker, or null.</summary>
        public static string After(string s, string marker)
        {
            if (s == null) return null;
            int i = s.IndexOf(marker, StringComparison.Ordinal);
            return i < 0 ? null : s.Substring(i + marker.Length);
        }

        /// <summary>The text between two markers in s (the first after the start marker), or null.</summary>
        public static string Between(string s, string start, string end)
        {
            var rest = After(s, start);
            if (rest == null) return null;
            int j = rest.IndexOf(end, StringComparison.Ordinal);
            return j < 0 ? null : rest.Substring(0, j);
        }

        /// <summary>The word right after a marker in s, or null.</summary>
        public static string WordAfter(string s, string marker)
        {
            var rest = After(s, marker);
            if (rest == null) return null;
            int j = 0;
            while (j < rest.Length && char.IsLetter(rest[j])) j++;
            return j > 0 ? rest.Substring(0, j) : null;
        }

        /// <summary>"died of plague aged 61" -> "died of plague at 61"; age, when 0 or more, is told instead of the text's.</summary>
        public static string AgedAt(string s, int age = -1)
        {
            int i = s.IndexOf(" aged ", StringComparison.Ordinal);
            return i < 0 ? s : s.Substring(0, i) + " at " + (age >= 0 ? age.ToString(CultureInfo.InvariantCulture) : s.Substring(i + 6));
        }

        /// <summary>What a split along a personality axis was about.</summary>
        public static string AxisTopic(string axis)
        {
            switch (axis.ToLowerInvariant())
            {
                case "ambition": return "ambition";
                case "empathy": return "how far to care for others";
                case "orthodoxy": return "tradition and faith";
                case "curiosity": return "new ways";
                case "aggression": return "whether to fight";
                case "patience": return "how long to wait";
                default: return axis.ToLowerInvariant();
            }
        }
    }
}
