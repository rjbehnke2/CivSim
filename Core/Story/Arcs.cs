using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Simulation;

namespace CivSim.Core.Story
{
    /// <summary>One ambition in a character's life (M12): what they wanted, when and why they took it up, and how it
    /// ended. Built from the chronicle's Ambition events, or from the character's fields when the chronicle holds none.</summary>
    public sealed class Arc
    {
        public AmbitionKind Kind;
        /// <summary>The "took up" event and the outcome event (either may be null).</summary>
        public WorldEvent Start, End;
        public int Season;
        /// <summary>Targets: polity, character (-1 none), settlement (0 none), idea (0 none).</summary>
        public int Polity, Other = -1, Town, Idea;
        /// <summary>Why it was taken up (a grudge's cause, a promotion), or 0.</summary>
        public ulong Cause;
        /// <summary>0 still pursuing, 1 achieved, -1 failed, -2 given up.</summary>
        public int Outcome;
        public int EndSeason;
    }

    /// <summary>
    /// The character-AI side of the storytelling layer (M12): why a notable acted (the reason as a phrase), what an
    /// ambition was ("to rule the kingdom of Velmor"), a character's ambition arcs, and the one-line verdict on a life.
    /// Read-only over the world.
    /// </summary>
    public static class Arcs
    {
        [ThreadStatic] private static int _depth;

        public static AmbitionKind KindOf(string reason)
        {
            switch (reason)
            {
                case "power": return AmbitionKind.Power;
                case "wealth": return AmbitionKind.Wealth;
                case "faith": return AmbitionKind.Faith;
                case "revenge": return AmbitionKind.Revenge;
                case "glory": return AmbitionKind.Glory;
                case "protect": return AmbitionKind.Protect;
                default: return AmbitionKind.None;
            }
        }

        /// <summary>The action a Decision event records, if it names one.</summary>
        public static bool TryAction(WorldEvent e, out ActionKind k)
        {
            k = default;
            if (e == null || string.IsNullOrEmpty(e.Action)) return false;
            return Enum.TryParse(e.Action, false, out k) && Enum.IsDefined(typeof(ActionKind), k);
        }

        /// <summary>The faith a character holds or founded: its name, or null.</summary>
        internal static string FaithOf(StoryIndex x, Character c)
        {
            if (c == null) return null;
            if (c.FoundedIdea >= 0 && x.Idea(c.FoundedIdea) is Idea f && f.IsBelief) return f.Name;
            foreach (var id in c.Ideas) if (x.Idea(id) is Idea i && i.IsBelief) return i.Name;
            return null;
        }

        /// <summary>The goal of an ambition as an infinitive phrase: "to rule the kingdom of Velmor", "to grow rich",
        /// "to spread Orithism", "to avenge the raid on Velmor by the Red Jackals", "to win glory", "to protect Velmor".</summary>
        public static string Goal(StoryIndex x, Character c, Arc a)
        {
            var w = x.World;
            int ctx = c != null ? c.CohortOrigin.Settlement : -1;
            switch (a.Kind)
            {
                case AmbitionKind.Power:
                    if (a.Polity > 0) return "to rule " + Names.Polity(w, a.Polity);
                    return a.Town > 0 ? "to rule " + Names.Settlement(w, a.Town) : "to rule";
                case AmbitionKind.Wealth: return "to grow rich";
                case AmbitionKind.Faith:
                {
                    string faith = a.Idea > 0 && x.Idea(a.Idea) is Idea i ? i.Name : FaithOf(x, c);
                    return "to spread " + (faith ?? "their faith");
                }
                case AmbitionKind.Revenge:
                {
                    var wrong = a.Cause != 0 ? x.Event(a.Cause) : null;
                    if (wrong != null && c != null)
                    {
                        int victim = wrong.Type == WorldEventType.Assassination ? wrong.OtherCharacter : wrong.Type == WorldEventType.Death ? wrong.CharacterId : -1;
                        if (victim >= 0 && victim != c.Id)
                        {
                            string vn = Names.CharacterIn(w, victim, ctx);
                            if (Families.Of(w, c) is Child own && (own.Parent == victim || own.OtherParent == victim)) return "to avenge their parent " + vn;
                            if (victim == c.HeirOf) return "to avenge their forebear " + vn;
                            if (victim == c.SpouseId) return "to avenge their spouse " + vn;
                            if (RelationSystem.HasBond(c, victim, Bond.Kin)) return "to avenge their kin " + vn;
                            if (RelationSystem.HasBond(c, victim, Bond.Patron)) return "to avenge their patron " + vn;
                            return "to avenge " + vn;
                        }
                    }
                    if (wrong != null && _depth < 2 && wrong.Type != WorldEventType.Ambition)
                    {
                        _depth++;
                        try { return "to avenge " + EventText.Short(x, wrong, ctx); }
                        finally { _depth--; }
                    }
                    if (a.Other >= 0) return "to take revenge on " + Names.CharacterIn(w, a.Other, ctx);
                    if (a.Polity > 0) return "to take revenge on " + Names.Polity(w, a.Polity);
                    return "to take revenge for an old wrong";
                }
                case AmbitionKind.Glory: return "to win glory";
                case AmbitionKind.Protect:
                {
                    int town = a.Town > 0 ? a.Town : c != null ? c.Settlement : 0;
                    return town > 0 ? "to protect " + Names.Settlement(w, town) : "to protect their people";
                }
                default: return "to make a mark";
            }
        }

        /// <summary>An Ambition event as an arc fragment (targets and kind from its fields).</summary>
        internal static Arc FromEvent(StoryIndex x, WorldEvent e)
        {
            var w = x.World;
            var c = Names.Find(w, e.CharacterId);
            var a = new Arc { Kind = KindOf(e.Reason), Season = e.Season, Polity = e.Polity, Other = e.OtherCharacter };
            if (e.OtherParty > 0 && e.OtherParty <= w.Settlements.Count) a.Town = e.OtherParty;
            if (a.Kind == AmbitionKind.Faith && c != null && c.Ambition == AmbitionKind.Faith) a.Idea = c.AmbitionTarget;
            if (e.Detail == "took up" || e.Detail == null) { a.Start = e; if (e.Causes.Count > 0) a.Cause = e.Causes[0]; }
            return a;
        }

        /// <summary>A character's ambitions in order: from the chronicle's Ambition events, or from the character's
        /// fields when there are none.</summary>
        public static List<Arc> Of(StoryIndex x, Character c)
        {
            var arcs = new List<Arc>();
            if (c == null) return arcs;
            foreach (var e in x.OfCharacter(c.Id))
            {
                if (e.Type != WorldEventType.Ambition) continue;
                if (e.Detail == "took up" || e.Detail == null) { arcs.Add(FromEvent(x, e)); continue; }
                var kind = KindOf(e.Reason);
                Arc open = null;
                for (int i = arcs.Count - 1; i >= 0; i--) if (arcs[i].End == null && (arcs[i].Kind == kind || kind == AmbitionKind.None)) { open = arcs[i]; break; }
                if (open == null) { open = FromEvent(x, e); arcs.Add(open); }
                open.End = e; open.EndSeason = e.Season;
                open.Outcome = e.Detail == "achieved" ? 1 : e.Detail == "gave up" ? -2 : -1;
            }
            if (arcs.Count == 0 && c.Ambition != AmbitionKind.None)
            {
                var a = new Arc { Kind = c.Ambition, Season = c.AmbitionSince, EndSeason = c.Alive ? 0 : c.EndSeason };
                switch (c.Ambition)
                {
                    case AmbitionKind.Power: a.Polity = c.AmbitionTarget; break;
                    case AmbitionKind.Faith: a.Idea = c.AmbitionTarget; break;
                    case AmbitionKind.Protect: a.Town = c.AmbitionTarget; break;
                    case AmbitionKind.Revenge:
                        if (c.AmbitionTargetKind == GrudgeTarget.Character) a.Other = c.AmbitionTarget; else a.Polity = c.AmbitionTarget;
                        foreach (var g in c.Grudges) if (g.Target == c.AmbitionTarget && g.Kind == c.AmbitionTargetKind) { a.Cause = g.Cause; break; }
                        break;
                }
                var ev = c.AmbitionEvent != 0 ? x.Event(c.AmbitionEvent) : null;
                if (ev != null && ev.Type == WorldEventType.Ambition) { a.Start = ev; if (a.Cause == 0 && ev.Causes.Count > 0) a.Cause = ev.Causes[0]; }
                else if (a.Cause == 0) a.Cause = c.AmbitionEvent;
                a.Outcome = c.AmbitionOutcome > 0 ? 1 : c.AmbitionOutcome < 0 ? -1 : 0;
                arcs.Add(a);
            }
            return arcs;
        }

        /// <summary>The ambition a character was pursuing at a season (taken up by then, not yet ended), or null.</summary>
        public static Arc At(StoryIndex x, Character c, int season)
        {
            Arc best = null;
            foreach (var a in Of(x, c))
                if (a.Season <= season && (a.End == null && a.Outcome == 0 || a.EndSeason >= season)) best = a;
            return best;
        }

        /// <summary>Why a notable acted, as a phrase to follow the deed: "out of ambition to rule the kingdom of
        /// Velmor", "in revenge for the raid on Velmor", "for want of safety", "by temperament", "out of loyalty to
        /// Asha of Velmor", "out of fear". Empty if no reason is recorded.</summary>
        public static string Reason(StoryIndex x, WorldEvent e)
        {
            var w = x.World;
            string r = e.Reason;
            if (string.IsNullOrEmpty(r)) return "";
            var c = Names.Find(w, e.CharacterId);
            int ctx = c != null ? c.CohortOrigin.Settlement : e.Settlement;
            var first = e.Causes.Count > 0 ? x.Event(e.Causes[0]) : null;
            switch (r)
            {
                case "ambition":
                {
                    WorldEvent amb = null;
                    foreach (var cid in e.Causes) if (x.Event(cid) is WorldEvent ce && ce.Type == WorldEventType.Ambition) { amb = ce; break; }
                    if (amb != null) return "out of ambition " + Goal(x, c, ArcFor(x, amb));
                    var at = c != null ? At(x, c, e.Season) : null;
                    return at != null ? "out of ambition " + Goal(x, c, at) : "out of ambition";
                }
                case "revenge":
                {
                    var wrong = first;
                    if (wrong != null && wrong.Type == WorldEventType.Ambition) wrong = wrong.Causes.Count > 0 ? x.Event(wrong.Causes[0]) : null;
                    if (wrong != null && _depth < 2)
                    {
                        _depth++;
                        try { return "in revenge for " + EventText.Short(x, wrong, ctx); }
                        finally { _depth--; }
                    }
                    return "out of a thirst for revenge";
                }
                case "temperament": return "by temperament";
                case "fear": return "out of fear";
                case "loyalty":
                {
                    int to = -1;
                    foreach (var cid in e.Causes)
                        if (x.Event(cid) is WorldEvent ce && ce.CharacterId >= 0 && ce.CharacterId != e.CharacterId) { to = ce.CharacterId; break; }
                    if (to < 0 && c != null && c.PatronId > 0) to = c.PatronId;
                    return to >= 0 ? "out of loyalty to " + Names.CharacterIn(w, to, ctx) : "out of loyalty";
                }
                default:
                    if (r.StartsWith("need of ", StringComparison.Ordinal)) return "for want of " + r.Substring("need of ".Length);
                    return "out of " + r;
            }
        }

        /// <summary>The arc an Ambition event belongs to (its character's arc with that start, or one built from it).</summary>
        internal static Arc ArcFor(StoryIndex x, WorldEvent amb)
        {
            var c = Names.Find(x.World, amb.CharacterId);
            if (c != null)
                foreach (var a in Of(x, c)) if (a.Start == amb || a.End == amb) return a;
            return FromEvent(x, amb);
        }

        // ---- verdicts ----

        /// <summary>What a character was before their ambition: "rebel", "merchant", "general", "priest", "prophet",
        /// "heir" (from the first rise event), else the role now.</summary>
        internal static string Origin(StoryIndex x, Character c)
        {
            foreach (var e in x.OfCharacter(c.Id))
                switch (e.Type)
                {
                    case WorldEventType.Promotion: return "rebel";
                    case WorldEventType.Merchant: return "merchant";
                    case WorldEventType.General: return "general";
                    case WorldEventType.HighPriest: return "priest";
                    case WorldEventType.Prophet: return "prophet";
                    case WorldEventType.Governor: return "governor";
                    case WorldEventType.Landowner: return "landowner";
                    case WorldEventType.Scholar: return "scholar";
                    case WorldEventType.Succession: return "heir";
                }
            return RoleWord(c.Role);
        }

        internal static string RoleWord(CharacterRole r)
        {
            switch (r)
            {
                case CharacterRole.Priest: return "priest";
                case CharacterRole.Prophet: return "prophet";
                case CharacterRole.Ruler: return "ruler";
                case CharacterRole.General: return "general";
                case CharacterRole.Merchant: return "merchant";
                case CharacterRole.Governor: return "governor";
                case CharacterRole.Landowner: return "landowner";
                case CharacterRole.Scholar: return "scholar";
                default: return "rebel";
            }
        }

        private static bool Violent(StoryIndex x, Character c)
        {
            if (c.Status != CharacterStatus.Dead) return false;
            foreach (var e in x.OfCharacter(c.Id))
                if (e.Type == WorldEventType.Death && e.Detail != null)
                    return e.Detail.StartsWith("executed", StringComparison.Ordinal) || e.Detail.StartsWith("killed", StringComparison.Ordinal)
                        || e.Detail.StartsWith("assassinated", StringComparison.Ordinal) || e.Detail.StartsWith("deposed", StringComparison.Ordinal)
                        || e.Detail.Contains("battle");
            return false;
        }

        /// <summary>The one-line verdict on a life with an ambition, rules-based from the ambition, its outcome, the
        /// character's role and notable deeds: "Remembered as the merchant prince who bought Velmor's council.",
        /// "Died with their revenge unfinished."</summary>
        public static string Verdict(StoryIndex x, Character c, Arc a)
        {
            var w = x.World;
            int home = c.CohortOrigin.Settlement;
            string role = RoleWord(c.Role), origin = Origin(x, c);
            bool dead = c.Status == CharacterStatus.Dead, gone = !c.Alive, violent = Violent(x, c);
            var acts = new int[Actions.Count];
            int coups = 0, battles = 0;
            var killed = new List<int>();
            var invented = new List<string>(); // a scholar's
            foreach (var e in x.OfCharacter(c.Id))
            {
                if (e.Type == WorldEventType.Decision && TryAction(e, out var k)) acts[(int)k]++;
                else if (e.Type == WorldEventType.TechInvented) invented.Add(e.Detail);
                else if (e.Type == WorldEventType.Coup) coups++;
                else if (e.Type == WorldEventType.Battle) battles++;
                else if (e.Type == WorldEventType.Assassination && e.Detail == "killed" && e.OtherCharacter >= 0) killed.Add(e.OtherCharacter);
            }
            string pol = a.Polity > 0 ? Names.Polity(w, a.Polity) : null;
            string goal = Goal(x, c, a);
            string left = dead ? "Died" : "Went back to ordinary life"; // someone gone need not be dead
            string s;
            switch (a.Kind)
            {
                case AmbitionKind.Power:
                {
                    string where = pol ?? (a.Town > 0 ? Names.Settlement(w, a.Town) : Names.Settlement(w, c.Settlement));
                    var p = a.Polity > 0 && a.Polity <= w.Polities.Count ? w.Polities[a.Polity - 1] : null;
                    if (a.Outcome == 1)
                    {
                        if (origin == "merchant" && p != null && p.Government == Government.Council) s = "Remembered as the merchant prince who bought " + Names.Settlement(w, p.Origin) + "'s council";
                        else if (coups > 0 || acts[(int)ActionKind.PlotCoup] > 0) s = "Remembered as the " + origin + " who seized " + where;
                        else s = "Remembered as the " + origin + " who rose to rule " + where;
                    }
                    else if (a.Outcome == -1) s = violent ? "Died reaching for power in " + where : "Remembered as a " + role + " who never came to rule " + where;
                    else if (a.Outcome == -2) s = "Remembered as a " + role + " who gave up the hope of ruling " + where;
                    else s = gone ? left + " still hoping to rule " + where : "Still reaching for power in " + where;
                    break;
                }
                case AmbitionKind.Wealth:
                {
                    string town = Names.Settlement(w, home);
                    var p = HomePolity(w, c);
                    if (a.Outcome == 1)
                    {
                        if (acts[(int)ActionKind.Hoard] >= 2 && acts[(int)ActionKind.GiveAlms] == 0) s = "Remembered as the miser of " + town;
                        else if (origin == "merchant" && p != null && p.Government == Government.Council) s = "Remembered as the merchant prince who bought " + Names.Settlement(w, p.Origin) + "'s council";
                        else if (origin == "merchant" || c.Role == CharacterRole.Merchant) s = "Remembered as the merchant prince of " + town;
                        else s = "Remembered as the " + role + " who grew rich in " + town;
                        if (acts[(int)ActionKind.GiveAlms] >= 2) s += ", generous to its poor";
                    }
                    else if (a.Outcome == -1) s = "Remembered as a " + role + " whose fortune never came";
                    else if (a.Outcome == -2) s = "Remembered as a " + role + " who gave up chasing a fortune";
                    else s = gone ? left + " still chasing a fortune" : "Still chasing a fortune in " + town;
                    break;
                }
                case AmbitionKind.Faith:
                {
                    var idea = a.Idea > 0 ? x.Idea(a.Idea) : null;
                    string faith = idea != null ? idea.Name : FaithOf(x, c) ?? "their faith";
                    if (a.Outcome == 1)
                    {
                        string reach = idea != null && idea.PeakSettlements >= 2 ? " to " + Text.Plural(idea.PeakSettlements, "settlement") : "";
                        s = acts[(int)ActionKind.Persecute] >= 2 ? "Remembered as the scourge of unbelievers who spread " + faith + reach : "Remembered as the " + role + " who spread " + faith + reach;
                    }
                    else if (a.Outcome == -1) s = "Remembered as a preacher of " + faith + " who went unheeded";
                    else if (a.Outcome == -2) s = "Remembered as one who lost heart for " + faith;
                    else s = gone ? left + " still preaching " + faith : "Still preaching " + faith;
                    break;
                }
                case AmbitionKind.Revenge:
                {
                    string avenge = goal.StartsWith("to avenge ", StringComparison.Ordinal) ? goal.Substring("to avenge ".Length) : null;
                    if (a.Outcome == 1)
                    {
                        if (killed.Count > 0) s = "Remembered as the avenger who had " + Names.CharacterIn(w, killed[killed.Count - 1], home) + " killed";
                        else s = avenge != null ? "Remembered as the one who avenged " + avenge : "Remembered as one who took their revenge";
                    }
                    else if (a.Outcome == -1) s = violent || dead ? "Died with their revenge unfinished" : avenge != null ? "Remembered as one who never avenged " + avenge : "Remembered as one who never had their revenge";
                    else if (a.Outcome == -2) s = "Remembered as one who let go of their revenge";
                    else s = gone ? left + " with their revenge unfinished" : avenge != null ? "Still bent on avenging " + avenge : "Still bent on revenge";
                    break;
                }
                case AmbitionKind.Glory:
                    if (a.Outcome == 1) s = c.Role == CharacterRole.General || origin == "general"
                        ? "Remembered as the general who won glory" + (battles > 0 ? " in " + Text.Plural(battles, "battle") : "")
                        : "Remembered as the " + role + " who won glory" + (SimParams.LocalRole(c.Role) ? " in " + Names.Settlement(w, c.Settlement) : " in war");
                    else if (a.Outcome == -1) s = violent ? "Died seeking glory" : "Remembered as a " + role + " who sought glory and never found it";
                    else if (a.Outcome == -2) s = "Remembered as a " + role + " who gave up dreams of glory";
                    else s = gone ? left + " still seeking glory" : "Still seeking glory";
                    break;
                case AmbitionKind.Protect:
                {
                    string town = Names.Settlement(w, a.Town > 0 ? a.Town : c.Settlement);
                    if (a.Outcome == 1) s = "Remembered as the protector of " + town;
                    else if (a.Outcome == -1) s = "Remembered as one who could not save " + town;
                    else if (a.Outcome == -2) s = "Remembered as one who gave up the defence of " + town;
                    else s = gone ? left + " still standing guard over " + town : "Still standing guard over " + town;
                    break;
                }
                default: s = "Remembered as a " + role + " of " + Names.Settlement(w, home); break;
            }
            // Notable deeds outside the ambition.
            var deeds = new List<string>();
            if (killed.Count > 0 && a.Kind != AmbitionKind.Revenge) deeds.Add("had " + Names.CharacterIn(w, killed[killed.Count - 1], home) + " killed");
            if (acts[(int)ActionKind.Defect] > 0) deeds.Add("changed sides");
            if (c.FoundedIdea >= 0 && a.Kind != AmbitionKind.Faith && x.Idea(c.FoundedIdea) is Idea fi) deeds.Add("founded " + fi.Name);
            if (invented.Count > 0) deeds.Add("invented " + Text.Join(invented));
            if (deeds.Count > 0) s += "; " + Text.Join(deeds);
            return s + ".";
        }

        private static Polity HomePolity(World w, Character c)
        {
            foreach (var p in w.Polities) if (!p.Ended && p.Members.Contains(c.Settlement)) return p;
            return null;
        }
    }
}
