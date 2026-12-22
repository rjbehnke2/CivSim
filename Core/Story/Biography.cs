using System;
using System.Collections.Generic;
using System.Text;
using CivSim.Core.Characters;
using CivSim.Core.Simulation;

namespace CivSim.Core.Story
{
    /// <summary>
    /// A readable life story for any character, built from structured data: birth and trade, temperament, the
    /// formative events that marked them young, their rise and the riot that caused it, prison, riots led, movements,
    /// ideas founded and held, house and heirs, and fate. Falls back to Character.Biography lines for anything the
    /// chronicle does not hold (a character created outside the seasonal loop). Read-only over the world.
    /// </summary>
    public static class Biography
    {
        public static string Of(World w, int characterId) { return Of(new StoryIndex(w), characterId); }

        public static string Of(StoryIndex x, int characterId)
        {
            var w = x.World;
            var c = Names.Find(w, characterId);
            if (c == null) return "There is no character #" + characterId + " (the world has " + Text.Num(w.Characters.Count) + ").\n";
            string name = Names.Character(w, c.Id), given = Names.Given(w, c.Id);
            int home = c.CohortOrigin.Settlement;
            var sb = new StringBuilder();
            var events = x.OfCharacter(c.Id);

            // ---- header ----
            int born = World.YearOf(c.BirthSeason);
            string span = c.Alive ? "born year " + born : "year " + born + " - " + World.YearOf(c.EndSeason);
            sb.AppendLine(name + "  (#" + c.Id + ", " + span + ")");
            var intro = new List<string>();
            string trade = Trade(c.CohortOrigin.Occupation);
            intro.Add("Born in " + Names.Year(c.BirthSeason) + (trade != null ? ", " + trade + " of " : " in ") + Names.Settlement(w, home) + ".");
            string temper = Temperament(w, c);
            if (temper != null) intro.Add(temper);
            if (c.HeirOf >= 0 && c.HouseId >= 0)
            {
                string h = "Of " + Names.House(w, c.HouseId);
                var prev = c.HeirOf != c.Id ? Names.Find(w, c.HeirOf) : null;
                if (prev != null)
                {
                    string deeds = Explain.Deeds(x, prev);
                    h += ", heir to " + Names.Character(w, prev.Id) + (deeds != null ? ", who " + deeds : "");
                }
                intro.Add(h + ".");
            }
            else if (IsHouseFounder(w, c)) intro.Add("Founder of " + Names.House(w, c.Id) + ".");
            sb.AppendLine(string.Join(" ", intro));

            // ---- early life ----
            var early = new List<string>();
            foreach (var f in c.Backstory)
            {
                if (!f.InBiography) continue;
                var ev = x.Event(f.EventId);
                string what;
                string phrase = f.EventType >= 0 && f.EventType < w.Defs.Events.Length ? w.Defs.Events[f.EventType].Phrase : "lived through hard times";
                if (ev != null)
                {
                    string verb = ev.Type == WorldEventType.Raid ? "survived " : ev.Type == WorldEventType.Famine || ev.Type == WorldEventType.Plague ? "lived through " : null;
                    what = verb != null ? verb + EventText.Noun(x, ev, home) : phrase + " (" + EventText.Noun(x, ev, home) + ")";
                }
                else what = phrase;
                early.Add("At " + f.AgeYears + ", " + what + ".");
            }
            if (early.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Early life");
                foreach (var l in early) sb.AppendLine("  " + l);
            }

            // ---- life, from the chronicle ----
            var life = new List<(int season, ulong id, string text)>();
            WorldEvent promo = null, death = null, ret = null;
            foreach (var e in events) if (e.Type == WorldEventType.Promotion || e.Type == WorldEventType.HighPriest || e.Type == WorldEventType.Prophet || e.Type == WorldEventType.Succession || e.Type == WorldEventType.General || e.Type == WorldEventType.Merchant) { promo = e; break; }
            int riots = 0;
            foreach (var e in events)
            {
                int age = (e.Season - c.BirthSeason) / 4;
                string at = "In " + Names.Year(e.Season) + ", aged " + age + ", ";
                switch (e.Type)
                {
                    case WorldEventType.Promotion:
                    {
                        if (e != promo) break;
                        var riot = e.Causes.Count > 0 ? x.Event(e.Causes[0]) : null;
                        string why = riot != null ? Drivers(x, riot, home) : null;
                        string text = at + given + " rose to lead a riot in " + Names.Settlement(w, e.Settlement) + (why != null ? ", driven by " + why : "") + ".";
                        int took = Text.IntAfter(e.Detail, "movement of character ");
                        if (took > 0) text += " " + given + " took up the leaderless movement of " + Names.Character(w, took) + ".";
                        life.Add((e.Season, riot != null ? riot.Id : e.Id, text));
                        break;
                    }
                    case WorldEventType.HighPriest:
                    {
                        // Detail: "high priest of <faith>"; the cause is the temple's founding.
                        string faith = e.Detail != null && e.Detail.StartsWith("high priest of ") ? e.Detail.Substring("high priest of ".Length) : "the faith";
                        var temple = e.Causes.Count > 0 ? x.Event(e.Causes[0]) : null;
                        bool founding = temple != null && temple.Season == e.Season;
                        life.Add((e.Season, e.Id, at + given + " became high priest of " + faith + " in " + Names.Settlement(w, e.Settlement)
                            + (founding ? ", at the founding of its temple" : temple != null ? ", at its temple founded in " + Names.Year(temple.Season) : "") + "."));
                        break;
                    }
                    case WorldEventType.Succession:
                    case WorldEventType.Coup:
                    case WorldEventType.Secession:
                    case WorldEventType.Law:
                    case WorldEventType.PolityFounded:
                    case WorldEventType.General:
                    case WorldEventType.Battle:
                    case WorldEventType.Conquest:
                    case WorldEventType.WarDeclared:
                    case WorldEventType.Merchant:
                    case WorldEventType.TradePact:
                    case WorldEventType.Embargo:
                        // Rulers (M9): taking power, seizing it, leading a secession, laws.
                        if (e.Type == WorldEventType.Law && e.Detail == null) break;
                        life.Add((e.Season, e.Id, at + EventText.Sentence(x, e, home).TrimEnd('.') + "."));
                        break;
                    case WorldEventType.Prophet:
                    {
                        var crisis = e.Causes.Count > 0 ? x.Event(e.Causes[0]) : null;
                        life.Add((e.Season, e.Id, at + given + " rose as a prophet in " + Names.Settlement(w, e.Settlement)
                            + (crisis != null ? ", in the wake of the " + (crisis.Type == WorldEventType.Famine ? "famine" : "plague") + " of " + Names.Year(crisis.Season) : "") + "."));
                        break;
                    }
                    case WorldEventType.Riot:
                        riots++;
                        if (promo == null || !promo.Causes.Contains(e.Id))
                        {
                            string why = Drivers(x, e, home);
                            life.Add((e.Season, e.Id, at + "led another riot in " + Names.Settlement(w, e.Settlement) + (why != null ? ", over " + why : "") + "."));
                        }
                        break;
                    case WorldEventType.Suppression:
                        if (e.Detail == "executed") break; // told as the fate
                        {
                            int years = Text.FirstInt(e.Detail);
                            int release = e.Season + 4 * Math.Max(0, years);
                            bool released = years > 0 && (c.Alive ? w.Season > release : c.EndSeason >= release);
                            string after = years <= 0 ? "" : released ? "; released in " + Names.Year(release) : c.Alive ? "; still held in " + Names.Year(w.Season) : "; never released";
                            life.Add((e.Season, e.Id, at + "imprisoned" + (years > 0 ? " for " + years + " years" : "") + after + "."));
                        }
                        break;
                    case WorldEventType.Faction:
                    {
                        var g = x.GroupOf(e);
                        int n = Text.FirstInt(e.Detail);
                        bool branch = g != null && g.ParentGroup >= 0;
                        if (branch) life.Add((e.Season, e.Id, at + "saw the movement spread to " + Names.Settlement(w, e.Settlement) + (n > 0 ? " (" + Text.Num(n) + " followers)" : "") + "."));
                        else
                        {
                            string fate = g == null ? "" : g.Dissolved
                                ? "; it lasted " + Text.Plural((g.DissolvedSeason - g.FormedSeason) / 4, "year") + " and grew to " + Text.Num(g.PeakSize)
                                : "; it still stands, at its peak " + Text.Num(g.PeakSize) + " strong";
                            life.Add((e.Season, e.Id, at + "founded a movement of " + (n > 0 ? Text.Num(n) + " " : "") + "followers in " + Names.Settlement(w, e.Settlement) + fate + "."));
                        }
                        break;
                    }
                    case WorldEventType.FactionEnd:
                        if (c.Alive || e.Season < c.EndSeason) life.Add((e.Season, e.Id, at + "saw " + (x.GroupOf(e) is CohortGroup eg && eg.ParentGroup >= 0 ? "the branch in " + Names.Settlement(w, e.Settlement) : "the movement") + " dissolve."));
                        break;
                    case WorldEventType.IdeaFounded:
                    case WorldEventType.Schism:
                    {
                        var idea = x.IdeaOf(e);
                        if (idea == null) break;
                        string text = at + given + " " + (e.Type == WorldEventType.Schism && idea.Parents.Count > 0 && x.Idea(idea.Parents[0]) is Idea par ? "broke from " + par.Name + " and founded " : "founded ") + idea.Name
                            + (idea.IsBelief ? ", a new belief" : "") + ". " + IdeaFate(w, idea);
                        life.Add((e.Season, e.Id, text));
                        break;
                    }
                    case WorldEventType.Death: death = e; break;
                    case WorldEventType.Return: ret = e; break;
                }
            }
            // Moves: a notable whose settlement changed went with an abandonment.
            if (c.Settlement != home && c.Settlement > 0)
                foreach (var e in w.Chronicle)
                    if (e.Type == WorldEventType.Abandonment && e.OtherParty == c.Settlement && e.Season >= c.RoseSeason && (c.Alive || e.Season <= c.EndSeason))
                    {
                        life.Add((e.Season, e.Id, "In " + Names.Year(e.Season) + ", moved to " + Names.Settlement(w, c.Settlement) + " when " + Names.Settlement(w, e.Settlement) + " was abandoned."));
                        break;
                    }
            life.Sort((a, b) => a.season != b.season ? a.season.CompareTo(b.season) : a.id.CompareTo(b.id));

            if (promo == null && life.Count == 0)
            {
                // Not from the seasonal loop: tell the raw record.
                sb.AppendLine();
                sb.AppendLine("Record");
                foreach (var l in c.Biography) sb.AppendLine("  " + l);
                return sb.ToString();
            }
            sb.AppendLine();
            sb.AppendLine("Life");
            foreach (var l in life) sb.AppendLine("  " + l.text + "  #" + l.id);
            if (c.Ideas.Count > 0)
            {
                var held = new List<string>();
                foreach (var id in c.Ideas) if (x.Idea(id) is Idea i) held.Add(i.Name);
                if (held.Count > 0) sb.AppendLine("  " + (c.Alive ? "Holds " : "Held ") + Text.Join(held) + ".");
            }

            // ---- fate ----
            sb.AppendLine();
            sb.AppendLine("Fate");
            if (death != null)
            {
                int age = (death.Season - c.BirthSeason) / 4;
                string how = death.Detail ?? "died";
                int aged = how.IndexOf(" aged ", StringComparison.Ordinal);
                if (aged >= 0) how = how.Substring(0, aged);
                var cause = death.Causes.Count > 0 ? x.Event(death.Causes[0]) : null;
                string because = null;
                if (cause != null && cause.Type == WorldEventType.Suppression)
                {
                    var riot = cause.Causes.Count > 0 ? x.Event(cause.Causes[0]) : null;
                    because = riot != null ? " after the riot of " + Names.Year(riot.Season) : null;
                }
                else if (cause != null) because = ", during " + EventText.Short(x, cause, home);
                bool passive = how.StartsWith("executed", StringComparison.Ordinal) || how.StartsWith("killed", StringComparison.Ordinal);
                sb.AppendLine("  In " + Names.Year(death.Season) + ", aged " + age + ", " + given + (passive ? " was " : " ") + how + (because ?? "") + ".  #" + death.Id);
            }
            else if (ret != null)
                sb.AppendLine("  In " + Names.Year(ret.Season) + ", aged " + (ret.Season - c.BirthSeason) / 4 + ", " + given + "'s following had faded, and " + given + " went back to ordinary life.  #" + ret.Id);
            else if (c.Status == CharacterStatus.Imprisoned)
                sb.AppendLine("  In prison in " + Names.Year(w.Season) + ", aged " + c.AgeYears + ".");
            else if (c.Status == CharacterStatus.Active)
                sb.AppendLine("  Still leading in " + Names.Year(w.Season) + ", aged " + c.AgeYears + ", with " + Standing(c.Standing) + " following.");
            else sb.AppendLine("  " + Text.Cap(Explain.Fate(x, c) ?? "unknown") + ".");

            // ---- legacy ----
            var legacy = new List<string>();
            legacy.Add("Led " + Text.Plural(Math.Max(riots, c.RiotsLed), "riot") + " and at the peak commanded " + Standing(c.PeakStanding) + " following.");
            var heirs = new List<string>();
            foreach (var o in w.Characters)
                if (o.HeirOf == c.Id && o.Id != c.Id) heirs.Add(Names.Character(w, o.Id) + " (rose in " + Names.Year(o.RoseSeason) + ")");
            if (heirs.Count > 0) legacy.Add("Followed as heir by " + Text.Join(heirs) + ".");
            if (c.HeirOf >= 0 || IsHouseFounder(w, c))
            {
                int house = c.HouseId >= 0 ? c.HouseId : c.Id, members = 0;
                foreach (var o in w.Characters) if (o.Id == house || (o.HouseId == house && o.HeirOf >= 0)) members++;
                if (members > 1) legacy.Add(Text.Cap(Names.House(w, house)) + " has had " + members + " notable members.");
            }
            sb.AppendLine();
            sb.AppendLine("Legacy");
            foreach (var l in legacy) sb.AppendLine("  " + l);
            return sb.ToString();
        }

        /// <summary>True if a later character is heir to this one's house (houses are named for their founder).</summary>
        private static bool IsHouseFounder(World w, Character c)
        {
            foreach (var o in w.Characters) if (o.HouseId == c.Id && o.Id != c.Id) return true;
            return false;
        }

        /// <summary>What drove a riot, as a short list of its causes ("the famine in Velmor (year 110) and ...").</summary>
        private static string Drivers(StoryIndex x, WorldEvent riot, int home)
        {
            var parts = new List<string>();
            foreach (var cid in riot.Causes)
            {
                var c = x.Event(cid);
                if (c == null) continue;
                if (c.Type == WorldEventType.Riot && c.CharacterId == riot.CharacterId) continue; // their own earlier riot
                if (parts.Count == 3) { parts.Add("more"); break; }
                parts.Add(EventText.Short(x, c, home) + " (" + EventText.When(c) + ")");
            }
            return parts.Count > 0 ? Text.Join(parts) : null;
        }

        private static string IdeaFate(World w, Idea idea)
        {
            string reach = idea.PeakSettlements <= 1 ? "never spread beyond " + Names.Settlement(w, idea.OriginSettlement) : "spread to " + Text.Plural(idea.PeakSettlements, "settlement");
            if (idea.Extinct) return "It " + reach + " and died out in " + Names.Year(idea.ExtinctSeason) + ".";
            long pop = Math.Max(1, w.Population);
            return "It " + reach + "; in " + Names.Year(w.Season) + ", " + Text.Num(idea.Holders) + " people (" + Text.Pct((double)idea.Holders / pop) + " of the world) hold it.";
        }

        private static string Trade(int occupation)
        {
            switch (occupation)
            {
                case Economy.Farmer: return "a farmer";
                case Economy.Artisan: return "an artisan";
                case Economy.Soldier: return "a soldier";
                case Economy.Merchant: return "a merchant";
                default: return null;
            }
        }

        private static string Standing(double s)
        {
            return s >= 0.75 ? "a vast" : s >= 0.5 ? "a large" : s >= 0.3 ? "a solid" : s >= 0.15 ? "a modest" : "a small";
        }

        private static readonly string[] High = { "ambitious", "compassionate", "devout", "curious", "fierce", "patient" };
        private static readonly string[] Low = { "unambitious", "hard-hearted", "irreverent", "incurious", "gentle", "hot-headed" };

        private static string TraitWord(string id, string name)
        {
            switch (id)
            {
                case "zealot": return "zealous";
                case "hoarder": return "grasping";
                default: return name.ToLowerInvariant();
            }
        }

        /// <summary>Traits and the two strongest leanings of temperament, e.g. "Brave and defiant; very ambitious and hot-headed."</summary>
        private static string Temperament(World w, Character c)
        {
            var d = w.Defs;
            var traits = new List<string>();
            if (c.Traits != null) foreach (var t in c.Traits) if (t >= 0 && t < d.Traits.Length) traits.Add(TraitWord(d.Traits[t].Id, d.Traits[t].Name));
            var leanings = new List<(double z, int axis)>();
            if (c.BaseAxes != null && c.Traits != null && d.Axes.Length == High.Length)
            {
                var eff = c.EffectiveAxes(d);
                for (int i = 0; i < eff.Length; i++) if (Math.Abs(eff[i]) >= 0.8) leanings.Add((eff[i], i));
                leanings.Sort((a, b) => Math.Abs(b.z).CompareTo(Math.Abs(a.z)));
            }
            var lean = new List<string>();
            for (int k = 0; k < leanings.Count && k < 2; k++)
            {
                var (z, i) = leanings[k];
                lean.Add((Math.Abs(z) >= 1.6 ? "very " : "") + (z > 0 ? High[i] : Low[i]));
            }
            if (traits.Count == 0 && lean.Count == 0) return null;
            string s = traits.Count > 0 ? Text.Cap(Text.Join(traits)) + (lean.Count > 0 ? "; " + Text.Join(lean) : "") : Text.Cap(Text.Join(lean));
            return s + ".";
        }
    }
}
