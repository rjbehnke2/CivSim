using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// Character AI (M12, DESIGN 6.23). Each spring, for every active notable:
    /// memory (grudges from the past year's chronicle: conquest of their town, suppression, raids, kin killed; and from
    /// their formative backstory when they first rise; grudges fade), personal wealth (income from standing, town
    /// goods and role; decay), needs (safety, wealth, status, belonging, 0..1) and mood (smoothed toward how well the
    /// needs are met), and ambitions (taken up from personality, role and memory; advanced, achieved, failed or given
    /// up, each a chronicle event). Relationships are stepped next (RelationSystem). Then a world-wide budget of
    /// decisions goes to the most restless notables: each scores every action by ActionSystem.Evaluate (is it
    /// possible here, how good a chance) times Fit (personality, traits, ambition, unmet needs, mood) plus noise, and
    /// takes the best one above the bar. Decisions press on the other systems; nothing is overridden.
    /// </summary>
    public static class MindSystem
    {
        public const ulong MindStreamTag = 0x313D;
        private const int MaxGrudges = 4;

        public static void Step(World w)
        {
            var p = w.Params;
            if (!p.MindEnabled) { w.MindCursor = w.Chronicle.Count; return; }
            ActionSystem.Decay(w);
            var active = new List<Character>();
            foreach (var s in w.Settlements)
                foreach (var ch in s.Notables)
                    if (ch.Status == CharacterStatus.Active) active.Add(ch);
            active.Sort((a, b) => a.Id.CompareTo(b.Id));
            int from = w.MindCursor;
            ReadChronicle(w);
            foreach (var s in w.Settlements) s.TownFaith = s.Alive && s.Population > 0 ? ComputeTownBelief(w, s) : 0;
            foreach (var ch in active)
            {
                var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)ch.Id, (ulong)(uint)w.Season, MindStreamTag + 1));
                double uTake = rng.NextDouble(), uPick = rng.NextDouble(), uGiveUp = rng.NextDouble(); // fixed draws
                if (ch.AmbitionSince == 0) FirstSeen(w, ch);
                FadeGrudges(w, ch);
                Earn(w, ch);
                UpdateNeeds(w, ch);
                Pursue(w, ch, uGiveUp, from);
                if (ch.Ambition == AmbitionKind.None) TakeUp(w, ch, uTake, uPick);
            }
            RelationSystem.Step(w);
            Decide(w, active);
        }

        // ---------- memory ----------

        /// <summary>First spring as a notable: ties to the house, grudges from the formative backstory.</summary>
        private static void FirstSeen(World w, Character ch)
        {
            var p = w.Params;
            ch.AmbitionSince = -1; // seen; no ambition yet
            foreach (var f in ch.Backstory)
            {
                if (f.OtherParty <= 0) continue;
                double str = p.BackstoryGrudge * Math.Min(1, 0.5 + f.Severity);
                if (f.EventType == DefaultDefs.Conquest || f.EventType == DefaultDefs.HarshTax)
                {
                    if (f.OtherParty <= w.Polities.Count) AddGrudge(w, ch, GrudgeTarget.Polity, f.OtherParty, str, f.EventId);
                }
                else if (f.EventType == DefaultDefs.Raid) AddGrudge(w, ch, GrudgeTarget.Raiders, f.OtherParty, str * 0.6, f.EventId);
            }
            RelationSystem.OnRise(w, ch);
        }

        /// <summary>Grudges from the chronicle since last spring: a town conquered (against the conqueror; a town lost:
        /// its polity's rulers and generals, weaker), a notable suppressed (against the polity and its ruler), a raid
        /// (against the band), kin killed by a person (assassination or coup: against the killer).</summary>
        private static void ReadChronicle(World w)
        {
            var p = w.Params;
            int n = w.Chronicle.Count;
            for (int i = w.MindCursor; i < n; i++)
            {
                var e = w.Chronicle[i];
                switch (e.Type)
                {
                    case WorldEventType.Conquest:
                        if (e.Settlement > 0)
                            foreach (var ch in w.Settlements[e.Settlement - 1].Notables)
                                if (ch.Alive) AddGrudge(w, ch, GrudgeTarget.Polity, e.Polity, p.ConquestGrudge, e.Id);
                        if (e.OtherParty > 0)
                            foreach (var s in w.Settlements)
                                if (s.Alive && s.PolityId == e.OtherParty && s.Id != e.Settlement)
                                    foreach (var ch in s.Notables)
                                        if (ch.Alive && (ch.Role == CharacterRole.Ruler || ch.Role == CharacterRole.General)) AddGrudge(w, ch, GrudgeTarget.Polity, e.Polity, 0.5 * p.ConquestGrudge, e.Id);
                        break;
                    case WorldEventType.Suppression:
                        if (e.CharacterId > 0 && e.Settlement > 0)
                        {
                            var ch = w.CharacterById(e.CharacterId);
                            var pol = PolitySystem.Of(w, w.Settlements[e.Settlement - 1]);
                            if (ch.Alive && pol != null)
                            {
                                AddGrudge(w, ch, GrudgeTarget.Polity, pol.Id, p.SuppressionGrudge, e.Id);
                                if (pol.Ruler > 0) AddGrudge(w, ch, GrudgeTarget.Character, pol.Ruler, p.SuppressionGrudge, e.Id);
                            }
                        }
                        break;
                    case WorldEventType.Raid:
                        if (e.Settlement > 0 && e.OtherParty > 0 && e.Severity >= p.RaidGrudgeSeverity)
                            foreach (var ch in w.Settlements[e.Settlement - 1].Notables)
                                if (ch.Alive) AddGrudge(w, ch, GrudgeTarget.Raiders, e.OtherParty, p.RaidGrudge * e.Severity, e.Id);
                        break;
                    case WorldEventType.Death:
                        if (e.CharacterId > 0 && e.Causes.Count > 0)
                        {
                            var cause = EventById(w, e.Causes[0]);
                            if (cause == null || cause.CharacterId <= 0 || (cause.Type != WorldEventType.Assassination && cause.Type != WorldEventType.Coup)) break;
                            var dead = w.CharacterById(e.CharacterId);
                            int killer = cause.CharacterId;
                            if (dead.HouseId < 0 || killer == dead.Id) break;
                            foreach (var s in w.Settlements)
                                foreach (var ch in s.Notables)
                                    if (ch.Alive && ch.HouseId == dead.HouseId && ch.Id != killer) AddGrudge(w, ch, GrudgeTarget.Character, killer, p.KinGrudge, e.Id);
                        }
                        break;
                }
            }
            w.MindCursor = n;
        }

        /// <summary>Chronicle ids are 1-based and dense in order.</summary>
        public static WorldEvent EventById(World w, ulong id)
        {
            if (id == 0 || id > (ulong)w.Chronicle.Count) return null;
            var e = w.Chronicle[(int)id - 1];
            return e.Id == id ? e : null;
        }

        /// <summary>A new wrong, or an old one renewed (strengthened toward 1). At most MaxGrudges, weakest dropped.
        /// A grudge against oneself, or a ruler's against their own polity, is ignored. A new grudge darkens the mood.</summary>
        public static void AddGrudge(World w, Character ch, GrudgeTarget kind, int target, double strength, ulong cause)
        {
            if (target <= 0 || strength <= 0) return;
            if (kind == GrudgeTarget.Character && target == ch.Id) return;
            if (kind == GrudgeTarget.Polity && w.Settlements[ch.Settlement - 1].PolityId == target && ch.Role == CharacterRole.Ruler) return;
            foreach (var g in ch.Grudges)
                if (g.Kind == kind && g.Target == target)
                {
                    g.Strength = Math.Min(1, g.Strength + strength * (1 - g.Strength)); g.Cause = cause; g.Since = w.Season;
                    ch.Mood = Math.Max(-1, ch.Mood - 0.5 * w.Params.GrudgeMood * strength);
                    return;
                }
            ch.Grudges.Add(new Grudge { Kind = kind, Target = target, Strength = Math.Min(1, strength), Cause = cause, Since = w.Season });
            ch.Mood = Math.Max(-1, ch.Mood - w.Params.GrudgeMood * strength);
            if (ch.Grudges.Count > MaxGrudges)
            {
                int weakest = 0;
                for (int i = 1; i < ch.Grudges.Count; i++) if (ch.Grudges[i].Strength < ch.Grudges[weakest].Strength) weakest = i;
                ch.Grudges.RemoveAt(weakest);
            }
        }

        /// <summary>The strongest grudge, or null.</summary>
        public static Grudge Strongest(Character ch)
        {
            Grudge best = null;
            foreach (var g in ch.Grudges) if (best == null || g.Strength > best.Strength) best = g;
            return best;
        }

        /// <summary>Grudges fade each year (patient characters forget faster, aggressive ones slower); a grudge whose
        /// target is gone (a dead character, an ended polity) is dropped unless a Revenge ambition still names it.</summary>
        private static void FadeGrudges(World w, Character ch)
        {
            var p = w.Params;
            if (ch.Grudges.Count == 0) return;
            var c = Home(w, ch);
            double z = Z(c, DefaultDefs.Aggression, ch.EffectiveAxis(w.Defs, DefaultDefs.Aggression)) - Z(c, DefaultDefs.Patience, ch.EffectiveAxis(w.Defs, DefaultDefs.Patience));
            double keep = 1 - p.GrudgeDecay * Math.Exp(-0.3 * z);
            for (int i = ch.Grudges.Count - 1; i >= 0; i--)
            {
                var g = ch.Grudges[i];
                g.Strength *= keep;
                bool gone = g.Kind == GrudgeTarget.Character ? !w.CharacterById(g.Target).Alive : g.Kind == GrudgeTarget.Polity && w.Polities[g.Target - 1].Ended;
                bool pursued = ch.Ambition == AmbitionKind.Revenge && ch.AmbitionTarget == g.Target && ch.AmbitionTargetKind == g.Kind;
                if (g.Strength < 0.05 || (gone && !pursued)) ch.Grudges.RemoveAt(i);
            }
        }

        // ---------- wealth, needs and mood ----------

        /// <summary>Role multiplier on personal income.</summary>
        private static double RoleIncome(CharacterRole r)
        {
            switch (r)
            {
                case CharacterRole.Ruler: return 4;
                case CharacterRole.Merchant: return 3;
                case CharacterRole.Priest: return 1.5;
                case CharacterRole.General: return 1.5;
                case CharacterRole.Governor: return 2;
                case CharacterRole.Landowner: return 3;
                case CharacterRole.Scholar: return 1;
                default: return 0.6;
            }
        }

        /// <summary>A year's income: WealthIncome x (0.2 + standing) x town goods per head (capped at WealthGoodsCap) x
        /// role (ruler 4, merchant 3, priest and general 1.5, governor 2,
        /// landowner 3, scholar 1, others 0.6); WealthDecay a year is spent or lost.</summary>
        private static void Earn(World w, Character ch)
        {
            var p = w.Params;
            var s = w.Settlements[ch.Settlement - 1];
            double gpc = Math.Min(p.WealthGoodsCap, Economy.GoodsPerCapita(s));
            ch.Wealth = ch.Wealth * (1 - p.WealthDecay) + p.WealthIncome * (0.2 + ch.Standing) * gpc * RoleIncome(ch.Role);
        }

        /// <summary>How much of something a character wants (1 = ordinary): more if high on the axis, with the trait, or
        /// pursuing the matching ambition.</summary>
        private static double Want(World w, Character ch, int axis, int trait, AmbitionKind amb)
        {
            double f = 1 + 0.3 * Z(Home(w, ch), axis, ch.EffectiveAxis(w.Defs, axis));
            if (trait >= 0 && Array.IndexOf(ch.Traits, trait) >= 0) f += 0.5;
            if (ch.Ambition == amb) f += 0.5;
            return Math.Max(0.4, f);
        }

        /// <summary>
        /// Needs and mood. Safety: 1 - (hardship memories, war (double at the front), a rival's hatred). Wealth: wealth /
        /// (wealth + WealthRef x want). Status: standing / (StatusRef x want), rulers 1. Belonging: base, sharing the
        /// town's faith (an unbeliever under a zealous temple loses it), a house, a spouse, friends and patrons. Mood is
        /// smoothed toward 2 x (needs met - 0.5), the least met need counting double, minus the strongest grudge, plus
        /// temperament (kind +, defiant -).
        /// </summary>
        public static void UpdateNeeds(World w, Character ch)
        {
            var p = w.Params;
            var s = w.Settlements[ch.Settlement - 1];
            var pol = PolitySystem.Of(w, s);
            var war = WarSystem.Of(w, pol);
            double danger = p.SafetyRaid * s.RaidMemory + p.SafetyFamine * s.FamineMemory + p.SafetyPlague * s.PlagueMemory;
            if (war != null) danger += p.SafetyWar * (war.Front == s.Id ? 2 : 1);
            var rival = RelationSystem.Rival(w, ch);
            if (rival != null) danger += p.SafetyRival * Math.Max(0, -RelationSystem.Opinion(rival, ch.Id));
            double safety = Clamp01(1 - danger);
            double wealth = ch.Wealth / (ch.Wealth + p.WealthRef * Want(w, ch, DefaultDefs.Ambition, DefaultDefs.Hoarder, AmbitionKind.Wealth));
            double status = ch.Role == CharacterRole.Ruler ? 1 : Clamp01(ch.Standing / (p.StatusRef * Want(w, ch, DefaultDefs.Ambition, DefaultDefs.Defiant, AmbitionKind.Power)));
            double belong = p.BelongBase;
            int town = TownBelief(w, s);
            bool shares = town == 0 || ch.Ideas.Contains(town);
            if (shares) belong += p.BelongFaith; else if (s.Zeal > 0.05) belong -= p.BelongFaith;
            if (ch.HouseId >= 0) belong += p.BelongHouse;
            if (ch.SpouseId > 0) belong += p.BelongSpouse;
            int friends = 0;
            foreach (var r in ch.Relations) if ((r.Bonds & (Bond.Friend | Bond.Patron | Bond.Client)) != 0 && w.CharacterById(r.Other).Alive) friends++;
            belong += p.BelongFriends * Math.Min(1, friends / 2.0);
            ch.Needs[(int)Need.Safety] = safety;
            ch.Needs[(int)Need.Wealth] = Clamp01(wealth);
            ch.Needs[(int)Need.Status] = status;
            ch.Needs[(int)Need.Belonging] = Clamp01(belong);
            double sum = 0, least = 1;
            for (int k = 0; k < 4; k++) { sum += ch.Needs[k]; least = Math.Min(least, ch.Needs[k]); }
            double met = (sum + least) / 5;
            var g = Strongest(ch);
            double target = 2 * (met - 0.5) - (g != null ? p.GrudgeMood * g.Strength : 0);
            if (Array.IndexOf(ch.Traits, DefaultDefs.Kind) >= 0) target += p.MoodTemper;
            if (Array.IndexOf(ch.Traits, DefaultDefs.Defiant) >= 0) target -= p.MoodTemper;
            ch.Mood = Math.Max(-1, Math.Min(1, ch.Mood + p.MoodSmoothing * (Math.Max(-1, Math.Min(1, target)) - ch.Mood)));
        }

        /// <summary>The town's faith, as computed at the start of this spring's step: its temple's, else the belief held by the most people (0 if none by more than a tenth).</summary>
        public static int TownBelief(World w, Settlement s) { return s.TownFaith; }

        private static int ComputeTownBelief(World w, Settlement s)
        {
            var t = ReligionSystem.TempleOf(w, s);
            if (t != null) return t.Faith;
            // M16 performance: one pass over the cohorts for every idea's holders (integer sums, so the same counts as
            // IdeaSystem.Share), then the beliefs held here in id order, as the loop over all ideas visited them; an idea
            // nobody holds here has share 0 and never beats the threshold.
            long pop = s.Population;
            if (pop <= 0) return 0;
            var held = _townHeld; held.Clear();
            var ids = _townIds; ids.Clear();
            foreach (var c in s.AllCohorts)
                for (int i = 0; i < c.Ideas.Count; i++)
                {
                    int id = c.Ideas.IdAt(i);
                    if (held.TryGetValue(id, out long v)) held[id] = v + c.Ideas.CountAt(i);
                    else { held[id] = c.Ideas.CountAt(i); ids.Add(id); }
                }
            ids.Sort();
            int best = 0; double top = 0.1;
            foreach (int id in ids)
            {
                var idea = w.IdeaById(id);
                if (!idea.IsBelief || idea.ExtinctSeason > 0) continue;
                double sh = (double)held[id] / pop;
                if (sh > top) { top = sh; best = idea.Id; }
            }
            return best;
        }

        [ThreadStatic] private static Dictionary<int, long> _townHeldStatic;
        [ThreadStatic] private static List<int> _townIdsStatic;
        private static Dictionary<int, long> _townHeld { get { return _townHeldStatic ?? (_townHeldStatic = new Dictionary<int, long>()); } }
        private static List<int> _townIds { get { return _townIdsStatic ?? (_townIdsStatic = new List<int>()); } }

        // ---------- ambitions ----------

        /// <summary>
        /// Taking up a life goal: a yearly chance (AmbitionRate, more for the ambitious) for a notable without one, not
        /// too old, and rested after the last; the goal is drawn by weights from personality, traits, role, needs and
        /// memory: power (ambitious rebels, generals, the defiant; not rulers), wealth (hoarders, merchants, the poor),
        /// faith (zealots, priests, the orthodox; needs a belief), revenge (a strong grudge against a polity or person),
        /// glory (the aggressive and brave, generals), protect (the kind, rulers, the unsafe).
        /// </summary>
        private static void TakeUp(World w, Character ch, double uTake, double uPick)
        {
            var p = w.Params;
            if (ch.AmbitionSince > 0 && w.Season - ch.AmbitionSince < 4 * p.AmbitionRestYears) return;
            if (ch.AgeYears > p.AmbitionMaxAge) return;
            var c = Home(w, ch);
            double amb = Z(c, DefaultDefs.Ambition, ch.EffectiveAxis(w.Defs, DefaultDefs.Ambition));
            if (uTake >= p.AmbitionRate * (1 + 0.3 * Math.Max(0, amb))) return;
            var eff = ch.EffectiveAxes(w.Defs);
            double emp = Z(c, DefaultDefs.Empathy, eff), orth = Z(c, DefaultDefs.Orthodoxy, eff), agg = Z(c, DefaultDefs.Aggression, eff);
            var s = w.Settlements[ch.Settlement - 1];
            var pol = PolitySystem.Of(w, s);
            bool Has(int t) => Array.IndexOf(ch.Traits, t) >= 0;
            var r = ch.Role;
            bool ruler = r == CharacterRole.Ruler;
            var weights = new double[7];
            int faith = FaithOf(w, ch);
            var grudge = Strongest(ch);
            bool canRevenge = grudge != null && grudge.Strength >= p.RevengeGrudge && grudge.Kind != GrudgeTarget.Raiders;
            weights[(int)AmbitionKind.Power] = ruler ? 0 : Math.Max(0, 0.4 + 0.5 * amb + (r == CharacterRole.Rebel || r == CharacterRole.General ? 0.5 : r == CharacterRole.Merchant ? 0.3 : r == CharacterRole.Priest || r == CharacterRole.Scholar ? -0.3 : r == CharacterRole.Governor ? 0.2 : 0) + (Has(DefaultDefs.Defiant) ? 0.5 : 0));
            weights[(int)AmbitionKind.Wealth] = Math.Max(0, 0.3 + 0.3 * amb + (Has(DefaultDefs.Hoarder) ? 1 : 0) + (r == CharacterRole.Merchant || r == CharacterRole.Landowner ? 1 : 0) + 0.5 * (1 - ch.Needs[(int)Need.Wealth]) - (Has(DefaultDefs.Kind) ? 0.3 : 0));
            weights[(int)AmbitionKind.Faith] = faith == 0 ? 0 : Math.Max(0, -0.2 + 0.4 * orth + (Has(DefaultDefs.Zealot) ? 0.8 : 0) + (r == CharacterRole.Priest || r == CharacterRole.Prophet ? 0.8 : 0));
            weights[(int)AmbitionKind.Revenge] = canRevenge ? Math.Max(0, 1.5 * grudge.Strength + 0.3 * agg - 0.3 * emp + (Has(DefaultDefs.Cruel) ? 0.4 : 0)) : 0;
            weights[(int)AmbitionKind.Glory] = Math.Max(0, 0.1 + 0.5 * agg + (Has(DefaultDefs.Brave) ? 0.8 : 0) + (r == CharacterRole.General ? 1 : ruler || r == CharacterRole.Scholar ? 0.3 : 0) - (Has(DefaultDefs.Craven) ? 0.5 : 0));
            weights[(int)AmbitionKind.Protect] = Math.Max(0, 0.2 + 0.5 * emp + (Has(DefaultDefs.Kind) ? 0.8 : 0) + (ruler || r == CharacterRole.Governor ? 0.5 : 0) + 0.5 * (1 - ch.Needs[(int)Need.Safety]));
            double tot = 0;
            for (int k = 1; k < 7; k++) tot += weights[k];
            if (tot <= 0) return;
            double x = uPick * tot; int pick = 6;
            for (int k = 1; k < 7; k++) { if (x < weights[k]) { pick = k; break; } x -= weights[k]; }
            StartAmbition(w, ch, (AmbitionKind)pick, grudge, 0);
        }

        /// <summary>A character takes up an ambition now (a pursued one is given up first, citing the cause), with its
        /// target set by kind (Revenge needs the grudge to aim at; Faith their belief), an Ambition event "took up"
        /// citing the grudge's cause (Revenge, Protect) or the given cause (e.g. a player's vision), and a biography line.
        /// Returns the event. Used by TakeUp and by the player's Vision lever.</summary>
        public static WorldEvent StartAmbition(World w, Character ch, AmbitionKind kind, Grudge grudge, ulong cause)
        {
            var p = w.Params;
            var s = w.Settlements[ch.Settlement - 1];
            var pol = PolitySystem.Of(w, s);
            if (ch.Ambition != AmbitionKind.None && ch.AmbitionOutcome == 0) End(w, ch, -1, "gave up", cause);
            ch.Ambition = kind; ch.AmbitionSince = w.Season; ch.AmbitionOutcome = 0; ch.AmbitionProgress = 0;
            ch.AmbitionTarget = 0; ch.AmbitionTargetKind = GrudgeTarget.Polity;
            var ev = w.NewEvent(WorldEventType.Ambition, s, 0);
            ev.CharacterId = ch.Id; ev.Reason = Name(kind); ev.Detail = "took up";
            if (cause != 0) ev.Causes.Add(cause);
            switch (kind)
            {
                case AmbitionKind.Power: ch.AmbitionTarget = pol != null ? pol.Id : 0; if (pol != null) ev.Polity = pol.Id; break;
                case AmbitionKind.Faith: { int faith = FaithOf(w, ch); ch.AmbitionTarget = faith; ch.AmbitionBase = FaithTowns(w, faith); break; }
                case AmbitionKind.Wealth: ch.AmbitionBase = Math.Max(p.WealthGoal, p.WealthGoalGrowth * ch.Wealth); break;
                case AmbitionKind.Revenge:
                    ch.AmbitionTarget = grudge.Target; ch.AmbitionTargetKind = grudge.Kind;
                    if (grudge.Kind == GrudgeTarget.Polity) ev.Polity = grudge.Target; else ev.OtherCharacter = grudge.Target;
                    if (grudge.Cause != 0 && !ev.Causes.Contains(grudge.Cause)) ev.Causes.Add(grudge.Cause);
                    break;
                case AmbitionKind.Protect:
                    ch.AmbitionTarget = s.Id; ev.OtherParty = s.Id;
                    if (grudge != null && grudge.Cause != 0 && !ev.Causes.Contains(grudge.Cause)) ev.Causes.Add(grudge.Cause);
                    break;
            }
            ch.AmbitionEvent = ev.Id;
            ch.Biography.Add("Season " + w.Season + ": set out " + Goal(w, ch) + " (event " + ev.Id + ").");
            return ev;
        }

        /// <summary>The belief a character would spread: the one they founded, else the town's faith if they hold it, else their first belief.</summary>
        public static int FaithOf(World w, Character ch)
        {
            if (ch.FoundedIdea > 0 && w.IdeaById(ch.FoundedIdea).IsBelief && w.IdeaById(ch.FoundedIdea).ExtinctSeason <= 0) return ch.FoundedIdea;
            int town = TownBelief(w, w.Settlements[ch.Settlement - 1]);
            if (town != 0 && ch.Ideas.Contains(town)) return town;
            foreach (var id in ch.Ideas) { var idea = w.IdeaById(id); if (idea.IsBelief && idea.ExtinctSeason <= 0) return id; }
            return 0;
        }

        /// <summary>Towns whose faith (TownBelief) is this idea.</summary>
        public static int FaithTowns(World w, int idea)
        {
            int n = 0;
            foreach (var s in w.Settlements) if (TownBelief(w, s) == idea && s.Alive && s.Population > 0) n++; // M16: the cheap test first
            return n;
        }

        public static string Name(AmbitionKind k) { return k.ToString().ToLowerInvariant(); }

        /// <summary>Plain goal phrase for the character's own biography lines.</summary>
        private static string Goal(World w, Character ch)
        {
            switch (ch.Ambition)
            {
                case AmbitionKind.Power: return "to rule";
                case AmbitionKind.Wealth: return "to grow rich";
                case AmbitionKind.Faith: return "to spread " + w.IdeaById(ch.AmbitionTarget).Name;
                case AmbitionKind.Revenge: return "for revenge";
                case AmbitionKind.Glory: return "to win glory";
                case AmbitionKind.Protect: return "to protect their town";
                default: return "";
            }
        }

        /// <summary>
        /// Progress and outcome, yearly. Power: achieved on becoming a ruler; fails if the polity ends. Wealth: achieved at
        /// max(WealthGoal, WealthGoalGrowth x the fortune when taken up). Faith: achieved when the faith leads FaithSpread
        /// more towns than when taken up; fails when it dies out. Revenge: on a person, achieved when they are gone; on a polity, when it ends or
        /// loses a war to the character's own. Glory: achieved at peak standing GloryStanding. Protect: achieved after
        /// ProtectYears with the town standing; fails if it is conquered, abandoned or left. Any goal may be given up after
        /// AmbitionPatienceYears (chance GiveUpRate x (1 - progress) a year).
        /// </summary>
        private static void Pursue(World w, Character ch, double uGiveUp, int from)
        {
            var p = w.Params;
            if (ch.Ambition == AmbitionKind.None || ch.AmbitionOutcome != 0) return;
            var s = w.Settlements[ch.Settlement - 1];
            int outcome = 0; ulong why = 0; string detail = null;
            switch (ch.Ambition)
            {
                case AmbitionKind.Power:
                    ch.AmbitionProgress = ch.Role == CharacterRole.Ruler ? 1 : Clamp01(ch.Standing / p.PowerStanding);
                    if (ch.Role == CharacterRole.Ruler) { outcome = 1; why = LastEventAbout(w, ch, WorldEventType.Succession, WorldEventType.Coup, WorldEventType.PolityFounded); }
                    else if (ch.AmbitionTarget > 0 && w.Polities[ch.AmbitionTarget - 1].Ended) { outcome = -1; detail = "failed"; }
                    break;
                case AmbitionKind.Wealth:
                    ch.AmbitionProgress = Clamp01(ch.Wealth / ch.AmbitionBase);
                    if (ch.Wealth >= ch.AmbitionBase) outcome = 1;
                    break;
                case AmbitionKind.Faith:
                {
                    int id = ch.AmbitionTarget;
                    int towns = FaithTowns(w, id);
                    ch.AmbitionProgress = Clamp01((towns - ch.AmbitionBase) / p.FaithSpread);
                    if (w.IdeaById(id).ExtinctSeason > 0) { outcome = -1; detail = "failed"; }
                    else if (towns >= ch.AmbitionBase + p.FaithSpread) outcome = 1;
                    break;
                }
                case AmbitionKind.Revenge:
                    if (ch.AmbitionTargetKind == GrudgeTarget.Character)
                    {
                        var t = w.CharacterById(ch.AmbitionTarget);
                        if (!t.Alive) { outcome = 1; why = LastEventAbout(w, t, WorldEventType.Death, WorldEventType.Return, WorldEventType.Assassination); }
                    }
                    else
                    {
                        var t = w.Polities[ch.AmbitionTarget - 1];
                        var mine = PolitySystem.Of(w, s);
                        if (t.Ended) outcome = 1;
                        else if (mine != null && mine.Id != t.Id)
                            foreach (var war in w.Wars)
                                if (war.Ended && war.EndSeason > ch.AmbitionSince && war.Winner == mine.Id && (war.Attacker == t.Id || war.Defender == t.Id)) { outcome = 1; why = war.LastEvent; break; }
                    }
                    if (outcome == 1) ch.AmbitionProgress = 1;
                    break;
                case AmbitionKind.Glory:
                    ch.AmbitionProgress = Clamp01(ch.PeakStanding / p.GloryStanding);
                    if (ch.PeakStanding >= p.GloryStanding) outcome = 1;
                    break;
                case AmbitionKind.Protect:
                {
                    var home = w.Settlements[ch.AmbitionTarget - 1];
                    int years = (w.Season - ch.AmbitionSince) / 4;
                    ch.AmbitionProgress = Clamp01(years / (double)p.ProtectYears);
                    if (!home.Alive || ch.Settlement != home.Id) { outcome = -1; detail = "failed"; }
                    else
                    {
                        for (int i = from; i < w.Chronicle.Count; i++)
                        {
                            var e = w.Chronicle[i];
                            if (e.Type == WorldEventType.Conquest && e.Settlement == home.Id) { outcome = -1; why = e.Id; detail = "failed"; break; }
                        }
                        if (outcome == 0 && years >= p.ProtectYears) outcome = 1;
                    }
                    break;
                }
            }
            if (outcome == 0)
            {
                int years = (w.Season - ch.AmbitionSince) / 4;
                if (years >= p.AmbitionPatienceYears && uGiveUp < p.GiveUpRate * (1 - ch.AmbitionProgress)) { outcome = -1; detail = "gave up"; }
                else return;
            }
            End(w, ch, outcome, detail ?? "achieved", why);
        }

        /// <summary>An ambition's outcome: an Ambition event (citing the decisive event and the taking-up), mood, a
        /// biography line; then the character is free to take up another after AmbitionRestYears.</summary>
        private static void End(World w, Character ch, int outcome, string detail, ulong why)
        {
            var s = w.Settlements[ch.Settlement - 1];
            ch.AmbitionOutcome = outcome;
            var ev = w.NewEvent(WorldEventType.Ambition, s, 0);
            ev.CharacterId = ch.Id; ev.Reason = Name(ch.Ambition); ev.Detail = detail;
            if (ch.Ambition == AmbitionKind.Revenge) { if (ch.AmbitionTargetKind == GrudgeTarget.Polity) ev.Polity = ch.AmbitionTarget; else ev.OtherCharacter = ch.AmbitionTarget; }
            else if (ch.Ambition == AmbitionKind.Power && ch.AmbitionTarget > 0) ev.Polity = ch.AmbitionTarget;
            else if (ch.Ambition == AmbitionKind.Protect) ev.OtherParty = ch.AmbitionTarget;
            if (why != 0) ev.Causes.Add(why);
            if (ch.AmbitionEvent != 0) ev.Causes.Add(ch.AmbitionEvent);
            ch.Mood = Math.Max(-1, Math.Min(1, ch.Mood + (outcome > 0 ? w.Params.AchievedMood : -w.Params.AchievedMood)));
            ch.Biography.Add("Season " + w.Season + ": " + (outcome > 0 ? "achieved their ambition " : detail == "gave up" ? "gave up their ambition " : "failed in their ambition ") + Goal(w, ch) + " (event " + ev.Id + ").");
            if (ch.Ambition == AmbitionKind.Revenge && outcome > 0)
            {
                int t = ch.AmbitionTarget; var k = ch.AmbitionTargetKind;
                ch.Grudges.RemoveAll(g => g.Target == t && g.Kind == k);
            }
            ch.Ambition = AmbitionKind.None; ch.AmbitionSince = w.Season; ch.AmbitionTarget = 0; ch.AmbitionProgress = 0;
        }

        /// <summary>The latest event of one of three types naming this character in the last two years (0 if none).</summary>
        private static ulong LastEventAbout(World w, Character ch, WorldEventType a, WorldEventType b, WorldEventType c)
        {
            for (int i = w.Chronicle.Count - 1; i >= 0; i--)
            {
                var e = w.Chronicle[i];
                if (w.Season - e.Season > 8) break;
                if ((e.Type == a || e.Type == b || e.Type == c) && (e.CharacterId == ch.Id || (e.Type == WorldEventType.Assassination && e.OtherCharacter == ch.Id))) return e.Id;
            }
            return 0;
        }

        // ---------- decisions ----------

        /// <summary>Restlessness: low mood, an ambition being pursued, ambition of temperament, and years since the last
        /// decision. The budget goes to the most restless first.</summary>
        public static double Restless(World w, Character ch)
        {
            double r = (1 - ch.Mood) / 2;
            if (ch.Ambition != AmbitionKind.None) r += 0.3;
            r += 0.1 * Math.Max(-2, Math.Min(2, Z(Home(w, ch), DefaultDefs.Ambition, ch.EffectiveAxis(w.Defs, DefaultDefs.Ambition))));
            r += 0.05 * Math.Min(10, (w.Season - ch.LastDecisionSeason) / 4);
            return r;
        }

        private static void Decide(World w, List<Character> active)
        {
            var p = w.Params;
            var order = new List<(double r, Character ch)>(active.Count);
            foreach (var ch in active) if (w.Season - ch.LastDecisionSeason >= 4 * p.DecisionYears) order.Add((Restless(w, ch), ch));
            order.Sort((a, b) => { int c = b.r.CompareTo(a.r); return c != 0 ? c : a.ch.Id.CompareTo(b.ch.Id); });
            int budget = p.DecisionBudget;
            foreach (var (_, ch) in order)
            {
                if (budget <= 0) break;
                if (ch.Status != CharacterStatus.Active) continue; // an earlier decision this spring may have removed them
                var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)ch.Id, (ulong)(uint)w.Season, MindStreamTag));
                ActionKind best = ActionKind.PlotCoup; int bestTarget = 0; double bestScore = double.NegativeInfinity;
                for (int k = 0; k < Actions.Count; k++)
                {
                    double noise = p.DecisionNoise * rng.NextGaussian(); // one draw per action, always
                    double v = ActionSystem.Evaluate(w, ch, (ActionKind)k, out int target);
                    if (v <= 0) continue;
                    double score = v * Fit(w, ch, Actions.All[k]) + noise;
                    if (score > bestScore) { bestScore = score; best = (ActionKind)k; bestTarget = target; }
                }
                if (bestScore < p.DecisionBar) continue;
                ch.LastDecisionSeason = w.Season; ch.Decisions++;
                budget--;
                string reason = Reason(w, ch, Actions.Of(best), bestTarget, out ulong cause);
                ActionSystem.Apply(w, ch, best, bestTarget, reason, cause, rng);
            }
        }

        /// <summary>
        /// How well an action suits a character: 1 + personality (axis weights x the character's z-scores against their
        /// home cohort, x MotiveAxis) + traits (x MotiveTrait) + ambition fit (x MotiveAmbition) + unmet needs (need fit x
        /// shortfall, x MotiveNeed) + mood (bias x -mood, x MotiveMood) - risk x caution (x MotiveRisk; patience and the Craven
        /// trait raise caution, Brave lowers it). Never below 0.
        /// </summary>
        public static double Fit(World w, Character ch, ActionDef d)
        {
            var p = w.Params;
            var c = Home(w, ch);
            double f = 1;
            for (int i = 0; i < d.AxisWeights.Length && i < ch.BaseAxes.Length; i++) // only the weighted axes: this runs for every action a notable weighs
                if (d.AxisWeights[i] != 0) f += p.MotiveAxis * d.AxisWeights[i] * Z(c, i, ch.EffectiveAxis(w.Defs, i));
            foreach (var t in ch.Traits) if (t < d.TraitBonus.Length) f += p.MotiveTrait * d.TraitBonus[t];
            f += p.MotiveAmbition * d.AmbitionFit[(int)ch.Ambition];
            for (int n = 0; n < d.NeedFit.Length; n++) f += p.MotiveNeed * d.NeedFit[n] * (1 - ch.Needs[n]);
            f += p.MotiveMood * d.MoodBias * -ch.Mood;
            double caution = 1 + 0.3 * Z(c, DefaultDefs.Patience, ch.EffectiveAxis(w.Defs, DefaultDefs.Patience)) + (Array.IndexOf(ch.Traits, DefaultDefs.Craven) >= 0 ? 0.5 : 0) - (Array.IndexOf(ch.Traits, DefaultDefs.Brave) >= 0 ? 0.5 : 0);
            f -= p.MotiveRisk * d.Risk * Math.Max(0, caution);
            return Math.Max(0, f);
        }

        /// <summary>
        /// Why a character chose an action, and the event to cite: revenge (a Revenge ambition the action serves, or a
        /// strong grudge against the target), ambition (the ambition fits the action), loyalty (backing a ruler who is
        /// their patron, friend or kin), fear (safety badly unmet and the action serves it), want of a need (the most
        /// unmet need the action serves), else temperament.
        /// </summary>
        public static string Reason(World w, Character ch, ActionDef d, int target, out ulong cause)
        {
            cause = 0;
            int R = (int)AmbitionKind.Revenge;
            if (ch.Ambition == AmbitionKind.Revenge && d.AmbitionFit[R] >= 0.5)
            {
                foreach (var g in ch.Grudges) if (g.Target == ch.AmbitionTarget && g.Kind == ch.AmbitionTargetKind) { cause = g.Cause; break; }
                if (cause == 0) cause = ch.AmbitionEvent;
                return "revenge";
            }
            if (d.AmbitionFit[R] >= 0.5 && target > 0)
                foreach (var g in ch.Grudges)
                    if (g.Target == target && g.Strength >= 0.3 && g.Kind != GrudgeTarget.Raiders) { cause = g.Cause; return "revenge"; }
            if (ch.Ambition != AmbitionKind.None && d.AmbitionFit[(int)ch.Ambition] >= 0.5) { cause = ch.AmbitionEvent; return "ambition"; }
            if (d.Kind == ActionKind.BackRuler)
            {
                var pol = PolitySystem.Of(w, w.Settlements[ch.Settlement - 1]);
                if (pol != null && pol.Ruler > 0 && RelationSystem.HasBond(ch, pol.Ruler, Bond.Patron | Bond.Friend | Bond.Kin)) return "loyalty";
            }
            if (ch.Needs[(int)Need.Safety] < 0.3 && d.NeedFit[(int)Need.Safety] >= 0.5) return "fear";
            int worst = -1; double gap = 0.3;
            for (int n = 0; n < d.NeedFit.Length; n++) if (d.NeedFit[n] >= 0.3 && 1 - ch.Needs[n] > gap) { gap = 1 - ch.Needs[n]; worst = n; }
            if (worst >= 0) return "need of " + ((Need)worst).ToString().ToLowerInvariant();
            return "temperament";
        }

        // ---------- helpers ----------

        /// <summary>The character's home cohort (their age band's main cohort in their settlement): the reference for z-scores.</summary>
        public static Cohort Home(World w, Character ch)
        {
            var s = w.Settlements[ch.Settlement - 1];
            return s.Main(Math.Max(0, Math.Min(s.BandCount - 1, ch.AgeYears / AgeBands.Width)));
        }

        /// <summary>A character's z-score on an axis against a cohort, clamped to +-3.</summary>
        public static double Z(Cohort c, int axis, double[] eff)
        {
            return Math.Max(-3, Math.Min(3, c.AxisZ(axis, eff[axis])));
        }

        /// <summary>Z for one effective axis value (Character.EffectiveAxis).</summary>
        public static double Z(Cohort c, int axis, double eff)
        {
            return Math.Max(-3, Math.Min(3, c.AxisZ(axis, eff)));
        }

        private static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }
    }
}
