using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Promotion;
using CivSim.Core.Rng;
using CivSim.Core.Simulation;
using CivSim.Core.Stats;

namespace CivSim.Core.Player
{
    /// <summary>What a prophecy foretells or a contingency waits on, at plan.Settlement (InterventionPlan.Condition):
    /// a famine there, a plague there, a war of its realm (declared by it or on it), the fall of its realm's ruler (the
    /// ruler's death, a coup, or the realm's end), its growth (its people reach 1 + ConditionGrowth of what they were),
    /// a riot there, a raid on it.</summary>
    public enum FateCondition { None = 0, Famine = 1, Plague = 2, War = 3, RulerFall = 4, Growth = 5, Riot = 6, Raid = 7 }

    /// <summary>
    /// Fate (M14, DESIGN 6.25): levers that act later, or on a condition. Each watches the chronicle from the season it
    /// was set (Intervention.Cursor: every event after its own), once a season (Step) and once more at its end, so an
    /// event of its last season still counts.
    /// - Prophecy (plan.Settlement, plan.Condition, plan.Years): a seer of the town foretells it. The seer rises as a
    ///   prophet (role Prophet, from the town's largest adult cohort, under NotableBudget.Allow with player = true; if
    ///   even that refuses, the seer stays nameless) with standing SeerStanding x (0.5 + strength), kept at least
    ///   SeerHold while the prophecy waits. Their faith is their own belief (a nameless seer's: the town's).
    ///   Fulfilled within the span: a Prophet event citing the event that fulfilled it (first) and the prophecy; the
    ///   seer gains standing; FulfilConvert x (0.5 + strength) of the town's unbelievers take up the faith, its
    ///   neighbours out to FulfilRadius links less (x LeverRingFalloff a ring), and the town preaches it. Unfulfilled:
    ///   the seer's standing falls (x (1 - SeerLoss)) and FailLapse x strength of the town's believers fall away.
    ///   Combine it with other levers: foretell a famine, then send a drought.
    /// - Curse (plan.House, the founder's character id; plan.Years): every season the members' standing fades a little;
    ///   each spring each living member may die (CurseDeathBase + CurseDeathPerStrength x strength; the Death cites the
    ///   curse) or see a venture fail (wealth, standing, mood). When one dies of it, their living kin of the house take
    ///   a grudge against the dead one's rival (citing the death). RNG: per member, SeedMix.Of(SeedMix.Of(seed,
    ///   iv.Id, season, CurseStreamTag), member id), two draws.
    /// - Contingency (plan.Settlement, plan.Condition, plan.Years, plan.Then): a standing order. When the condition comes
    ///   about, plan.Then is applied (PlayerSystem.Apply(then, storyteller as set, record = false, cause = the
    ///   contingency's event)); the Then's event also cites the event that met the condition, and the order ends.
    ///   Payment: the holding fee is the lever's own cost; Then's cost is PREPAID when it is set (reserved from the pool
    ///   that set it, Intervention.Reserved) and, since costs depend only on the plan and the parameters, refunded
    ///   just before Then is applied (which pays it again) so the order always fires; refunded if it lapses or if Then
    ///   no longer applies when it fires. Then must be a plan that could be valid (a lever, ranges and targets that
    ///   exist), not itself a contingency. The storyteller never sets one (Valid checks the player's pool).
    /// RNG for the seer: SeedMix.Of(seed, iv.Id, season, FateStreamTag), two draws.
    /// </summary>
    public static class FateLevers
    {
        public const ulong FateStreamTag = 0xFA7E, CurseStreamTag = 0xC055;

        // ---------- checks ----------

        public static bool Valid(World w, InterventionPlan plan, out string why)
        {
            why = null;
            switch (plan.Kind)
            {
                case LeverKind.Prophecy:
                case LeverKind.Contingency:
                {
                    var s = Live(w, plan.Settlement);
                    if (s == null) { why = "no such settlement"; return false; }
                    if (s.Population <= 0 || w.Season < 0) { why = "no one lives there"; return false; }
                    if (!ConditionValid(w, s, plan.Condition, out why)) return false;
                    if (plan.Kind == LeverKind.Prophecy)
                    {
                        foreach (var iv in w.Player.Interventions)
                            if (!iv.Ended && iv.Plan.Kind == LeverKind.Prophecy && iv.Plan.Settlement == s.Id && iv.Plan.Condition == plan.Condition)
                            { why = "a seer in " + Nm(w, s) + " has already foretold " + What(w, s.Id, plan.Condition); return false; }
                        return true;
                    }
                    if (!ThenValid(w, plan.Then, out why)) return false;
                    double total = PlayerSystem.Cost(w, plan) + PlayerSystem.Cost(w, plan.Then);
                    if (total > w.Player.Influence + 1e-9) { why = "not enough influence to hold the order and pay for what it does (" + total.ToString("0") + ")"; return false; }
                    return true;
                }
                case LeverKind.Curse:
                {
                    if (plan.House <= 0 || plan.House > w.Characters.Count) { why = "no such house"; return false; }
                    if (Members(w, plan.House).Count == 0) { why = Story.Names.House(w, plan.House) + " has no living members"; return false; }
                    foreach (var iv in w.Player.Interventions)
                        if (!iv.Ended && iv.Plan.Kind == LeverKind.Curse && iv.Plan.House == plan.House) { why = Story.Names.House(w, plan.House) + " is already cursed"; return false; }
                    return true;
                }
            }
            why = "not a lever of fate"; return false;
        }

        private static bool ConditionValid(World w, Settlement s, int code, out string why)
        {
            why = null;
            var c = (FateCondition)code;
            if (code < 1 || code > (int)FateCondition.Raid) { why = "choose what is to come (famine, plague, war, a ruler's fall, growth, a riot or a raid)"; return false; }
            if ((c == FateCondition.War || c == FateCondition.RulerFall) && s.PolityId <= 0) { why = Nm(w, s) + " belongs to no realm"; return false; }
            if (c == FateCondition.RulerFall && RealmLevers.RulerOf(w, w.Polities[s.PolityId - 1]) == null) { why = Nm(w, s) + "'s realm has no ruler to fall"; return false; }
            return true;
        }

        /// <summary>Whether a contingency's Then could be valid: a lever other than a contingency, strength, years and
        /// reach in range, and a target that exists now (lever-specific conditions are checked when it fires).</summary>
        public static bool ThenValid(World w, InterventionPlan then, out string why)
        {
            why = null;
            if (then == null) { why = "choose what is to happen"; return false; }
            if (then.Kind == LeverKind.Contingency || then.Then != null) { why = "an order cannot hold another order"; return false; }
            if ((int)then.Kind < 0 || (int)then.Kind >= PlayerSystem.Defs.Length) { why = "no such lever"; return false; }
            var d = PlayerSystem.Def(then.Kind);
            if (!(then.Strength >= 0 && then.Strength <= 1)) { why = "its strength must be within 0..1"; return false; }
            if (then.Radius < 0 || then.Radius > d.MaxRadius) { why = "its reach must be within 0.." + d.MaxRadius; return false; }
            if (d.MaxYears == 0 ? then.Years > 1 : then.Years < 1 || then.Years > d.MaxYears) { why = d.MaxYears == 0 ? "what is to happen happens at once" : "what is to happen can last 1.." + d.MaxYears + " years"; return false; }
            switch (d.Target)
            {
                case LeverTarget.Settlement: if (Live(w, then.Settlement) == null) { why = "no such settlement for what is to happen"; return false; } break;
                case LeverTarget.Link: if (Live(w, then.Settlement) == null || Live(w, then.Other) == null || then.Settlement == then.Other) { why = "no such way for what is to happen"; return false; } break;
                case LeverTarget.Character: if (then.Character <= 0 || then.Character > w.Characters.Count || !w.CharacterById(then.Character).Alive) { why = "no such person for what is to happen"; return false; } break;
                case LeverTarget.Polity:
                    if (then.Polity <= 0 || then.Polity > w.Polities.Count || w.Polities[then.Polity - 1].Ended) { why = "no such realm for what is to happen"; return false; }
                    if (then.Kind == LeverKind.Provoke && (then.OtherPolity <= 0 || then.OtherPolity > w.Polities.Count || then.OtherPolity == then.Polity)) { why = "no second realm for the quarrel"; return false; }
                    break;
                case LeverTarget.House: if (then.House <= 0 || then.House > w.Characters.Count) { why = "no such house for what is to happen"; return false; } break;
            }
            return true;
        }

        // ---------- the intervention's life ----------

        public static void Begin(World w, Intervention iv, WorldEvent ev)
        {
            var p = w.Params; var plan = iv.Plan;
            iv.Cursor = w.Chronicle.Count;
            switch (plan.Kind)
            {
                case LeverKind.Prophecy:
                {
                    var s = w.Settlements[plan.Settlement - 1];
                    Watch(w, iv, s);
                    var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)iv.Id, (ulong)(uint)w.Season, FateStreamTag));
                    ulong sub = ((ulong)rng.NextUInt() << 32) | rng.NextUInt(); // two draws, always
                    var seer = RaiseSeer(w, s, ev, plan.Strength, new Pcg32(sub));
                    iv.Seer = seer != null ? seer.Id : -1;
                    iv.Faith = seer != null ? MindSystem.FaithOf(w, seer) : 0;
                    if (iv.Faith == 0) iv.Faith = MindSystem.TownBelief(w, s);
                    if (iv.Faith > 0 && !w.IdeaById(iv.Faith).IsBelief) iv.Faith = 0;
                    ev.CharacterId = iv.Seer;
                    ev.Detail = "foretold " + What(w, s.Id, plan.Condition);
                    break;
                }
                case LeverKind.Contingency:
                {
                    Watch(w, iv, w.Settlements[plan.Settlement - 1]);
                    iv.Reserved = PlayerSystem.Cost(w, plan.Then);
                    if (iv.ByStoryteller) w.Player.StorytellerInfluence -= iv.Reserved; else w.Player.Influence -= iv.Reserved;
                    ev.Detail = "if " + What(w, plan.Settlement, plan.Condition) + ", " + PlayerSystem.Def(plan.Then.Kind).Name;
                    break;
                }
                case LeverKind.Curse:
                {
                    if (ev.Settlement == 0)
                    {
                        var seat = Seat(w, plan.House);
                        if (seat != null) { ev.Settlement = seat.Id; if (!iv.Settlements.Contains(seat.Id)) iv.Settlements.Add(seat.Id); }
                    }
                    ev.Detail = "ill luck";
                    break;
                }
            }
        }

        public static void Step(World w, Intervention iv)
        {
            var p = w.Params; var plan = iv.Plan;
            switch (plan.Kind)
            {
                case LeverKind.Prophecy:
                case LeverKind.Contingency:
                {
                    if (iv.Outcome != 0) return;
                    if (plan.Kind == LeverKind.Prophecy && iv.Seer > 0)
                    {
                        var seer = w.CharacterById(iv.Seer);
                        if (seer.Status == CharacterStatus.Active && seer.Standing < p.SeerHold) seer.Standing = p.SeerHold; // the town waits on their word
                    }
                    if (Met(w, iv, out var trigger)) { Resolve(w, iv, trigger); Close(w, iv, trigger); }
                    break;
                }
                case LeverKind.Curse: Curse(w, iv); break;
            }
        }

        public static void End(World w, Intervention iv)
        {
            var plan = iv.Plan;
            if (plan.Kind != LeverKind.Prophecy && plan.Kind != LeverKind.Contingency) return;
            if (iv.Outcome != 0) return;
            if (Met(w, iv, out var trigger)) { Resolve(w, iv, trigger); return; } // an event of its last season
            iv.Outcome = -1;
            if (plan.Kind == LeverKind.Contingency) { Refund(w, iv); return; }
            Lapse(w, iv);
        }

        // ---------- conditions ----------

        private static void Watch(World w, Intervention iv, Settlement s)
        {
            iv.Subject = s.PolityId;
            iv.BasePopulation = s.Population;
        }

        /// <summary>Scans the chronicle since the cursor for the condition (and checks growth). The first event that
        /// meets it is the trigger (null for growth).</summary>
        private static bool Met(World w, Intervention iv, out WorldEvent trigger)
        {
            trigger = null;
            var p = w.Params; var plan = iv.Plan;
            var s = w.Settlements[plan.Settlement - 1];
            var c = (FateCondition)plan.Condition;
            int n = w.Chronicle.Count;
            for (int i = iv.Cursor; i < n; i++)
            {
                var e = w.Chronicle[i];
                if (e.Id == iv.Event) continue;
                if (Meets(w, iv, s, c, e)) { trigger = e; iv.Cursor = i + 1; return true; }
            }
            iv.Cursor = n;
            if (c == FateCondition.Growth && s.Alive && iv.BasePopulation > 0 && s.Population >= iv.BasePopulation * (1 + p.ConditionGrowth)) return true;
            return false;
        }

        private static bool Meets(World w, Intervention iv, Settlement s, FateCondition c, WorldEvent e)
        {
            switch (c)
            {
                case FateCondition.Famine: return e.Type == WorldEventType.Famine && e.Settlement == s.Id;
                case FateCondition.Plague: return e.Type == WorldEventType.Plague && e.Settlement == s.Id;
                case FateCondition.Riot: return e.Type == WorldEventType.Riot && e.Settlement == s.Id;
                case FateCondition.Raid: return e.Type == WorldEventType.Raid && e.Settlement == s.Id;
                case FateCondition.War:
                {
                    if (e.Type != WorldEventType.WarDeclared || e.War <= 0 || e.War > w.Wars.Count) return false;
                    var war = w.Wars[e.War - 1];
                    return Watched(iv, s, war.Attacker) || Watched(iv, s, war.Defender);
                }
                case FateCondition.RulerFall:
                {
                    if ((e.Type == WorldEventType.Coup || e.Type == WorldEventType.PolityEnded) && Watched(iv, s, e.Polity)) return true;
                    if (e.Type != WorldEventType.Death || e.CharacterId <= 0 || e.CharacterId > w.Characters.Count) return false;
                    var ch = w.CharacterById(e.CharacterId);
                    foreach (int pid in new[] { s.PolityId, iv.Subject })
                    {
                        if (pid <= 0 || pid > w.Polities.Count) continue;
                        var pol = w.Polities[pid - 1];
                        if (pol.Ruler == ch.Id || (ch.Role == CharacterRole.Ruler && pol.Members.Contains(e.Settlement))) return true;
                    }
                    return false;
                }
            }
            return false;
        }

        private static bool Watched(Intervention iv, Settlement s, int polity) { return polity > 0 && (polity == s.PolityId || polity == iv.Subject); }

        // ---------- outcomes ----------

        private static void Resolve(World w, Intervention iv, WorldEvent trigger)
        {
            iv.Outcome = 1;
            iv.Trigger = trigger != null ? trigger.Id : 0;
            if (iv.Plan.Kind == LeverKind.Prophecy) Fulfil(w, iv, trigger); else Fire(w, iv, trigger);
        }

        /// <summary>Ends a fate lever early (fulfilled or fired): its span closes at the season the condition was met.</summary>
        private static void Close(World w, Intervention iv, WorldEvent trigger)
        {
            int at = Math.Max(iv.Season, trigger != null ? trigger.Season : w.Season - 1);
            iv.EndSeason = Math.Min(iv.EndSeason, at);
            iv.Ended = true;
            var ev = MindSystem.EventById(w, iv.Event);
            if (ev != null) ev.EndSeason = Math.Min(ev.EndSeason, at);
        }

        private static void Fulfil(World w, Intervention iv, WorldEvent trigger)
        {
            var p = w.Params; var plan = iv.Plan;
            var s = w.Settlements[plan.Settlement - 1];
            double str = Clamp01(plan.Strength);
            Character seer = iv.Seer > 0 ? w.CharacterById(iv.Seer) : null;
            if (seer != null && seer.Status != CharacterStatus.Active) seer = null;
            var ev = w.NewEvent(WorldEventType.Prophet, s, 0);
            ev.CharacterId = seer != null ? seer.Id : -1;
            if (trigger != null) ev.Causes.Add(trigger.Id);
            ev.Causes.Add(iv.Event);
            ev.Detail = "a prophet, after the " + Came(plan.Condition);
            iv.OutcomeEvent = ev.Id;
            if (seer != null)
            {
                seer.Standing += p.SeerGain * (1 - seer.Standing);
                seer.PeakStanding = Math.Max(seer.PeakStanding, seer.Standing);
                seer.QuietSeasons = 0;
                seer.Biography.Add("Season " + w.Season + ": the prophecy came true (event " + ev.Id + ").");
            }
            if (iv.Faith > 0 && w.IdeaById(iv.Faith).ExtinctSeason == 0 && s.Alive)
            {
                double share = p.FulfilConvert * (0.5 + str);
                foreach (var (id, ring) in Rings(w, s, p.FulfilRadius))
                    Convert(w, w.Settlements[id - 1], iv.Faith, share * Math.Pow(p.LeverRingFalloff, ring));
                if (s.PreachIdea == 0 || s.PreachIdea == iv.Faith) { s.PreachIdea = iv.Faith; s.PreachStrength = Math.Min(2, s.PreachStrength + p.FulfilPreach * str); }
            }
        }

        private static void Lapse(World w, Intervention iv)
        {
            var p = w.Params; var plan = iv.Plan;
            var s = w.Settlements[plan.Settlement - 1];
            if (iv.Seer > 0)
            {
                var seer = w.CharacterById(iv.Seer);
                if (seer.Alive)
                {
                    seer.Standing *= 1 - p.SeerLoss;
                    seer.Biography.Add("Season " + w.Season + ": the prophecy failed (event " + iv.Event + ").");
                }
            }
            if (iv.Faith > 0 && s.Alive)
            {
                double share = p.FailLapse * Clamp01(plan.Strength);
                foreach (var c in s.AllCohorts)
                {
                    long k = (long)Math.Floor(c.Ideas.Get(iv.Faith) * share);
                    if (k > 0) c.Ideas.Add(iv.Faith, true, -k);
                }
            }
        }

        private static void Fire(World w, Intervention iv, WorldEvent trigger)
        {
            Refund(w, iv); // Then pays for itself again just below, so the order always fires when Then still applies
            var then = PlayerSystem.Apply(w, iv.Plan.Then.Clone(), iv.ByStoryteller, false, iv.Event);
            if (then == null) return; // it came to nothing (the prepaid cost is back in the pool)
            iv.OutcomeEvent = then.Event;
            if (trigger != null)
            {
                var te = MindSystem.EventById(w, then.Event);
                if (te != null && !te.Causes.Contains(trigger.Id)) te.Causes.Add(trigger.Id);
            }
        }

        private static void Refund(World w, Intervention iv)
        {
            if (iv.Reserved <= 0) return;
            if (iv.ByStoryteller) w.Player.StorytellerInfluence += iv.Reserved; else w.Player.Influence += iv.Reserved;
            iv.Reserved = 0;
        }

        /// <summary>Unbelievers (people holding no belief) of the town take up the faith: floor(share x them) a cohort.</summary>
        private static void Convert(World w, Settlement s, int faith, double share)
        {
            if (!s.Alive || s.Population <= 0) return;
            foreach (var c in s.AllCohorts)
            {
                long non = c.Count - c.Ideas.BeliefTotal();
                long k = (long)Math.Floor(non * share);
                if (k > 0) c.Ideas.Add(faith, true, k);
            }
        }

        // ---------- the curse ----------

        private static void Curse(World w, Intervention iv)
        {
            var p = w.Params; var plan = iv.Plan;
            double str = Clamp01(plan.Strength);
            var members = Members(w, plan.House);
            foreach (var ch in members) ch.Standing *= 1 - p.CurseFade * str;
            if (World.SeasonOfYear(w.Season) != 0) return;
            var curse = MindSystem.EventById(w, iv.Event);
            ulong stream = SeedMix.Of(w.Seed, (ulong)iv.Id, (ulong)(uint)w.Season, CurseStreamTag);
            double qDeath = p.CurseDeathBase + p.CurseDeathPerStrength * str, qVenture = p.CurseVentureBase + p.CurseVenturePerStrength * str;
            foreach (var ch in members)
            {
                var rng = new Pcg32(SeedMix.Of(stream, (ulong)ch.Id));
                double uDeath = rng.NextDouble(), uVenture = rng.NextDouble(); // two draws a member, always
                if (!ch.Alive) continue; // fell to an earlier misfortune this spring? (not possible now; kept safe)
                if (uDeath < qDeath)
                {
                    var rival = RelationSystem.Rival(w, ch);
                    var s = w.Settlements[ch.Settlement - 1];
                    Simulator.Kill(w, s, ch, curse, "died of a wasting sickness aged " + ch.AgeYears);
                    iv.Misfortunes++; iv.CurseDeaths++;
                    ulong death = DeathOf(w, ch.Id);
                    if (rival != null && rival.Alive)
                        foreach (var kin in Members(w, plan.House))
                            if (kin.Id != rival.Id) MindSystem.AddGrudge(w, kin, GrudgeTarget.Character, rival.Id, p.CurseKinGrudge, death);
                }
                else if (uVenture < qVenture)
                {
                    ch.Wealth *= 1 - p.CurseWealth;
                    ch.Standing = Math.Max(0, ch.Standing - p.CurseStandingHit * str);
                    ch.Mood = Math.Max(-1, ch.Mood - 0.2 * str);
                    iv.Misfortunes++;
                    ch.Biography.Add("Season " + w.Season + ": a venture failed; ill luck dogged the house (event " + iv.Event + ").");
                }
            }
        }

        /// <summary>Living members of the house founded by character `house` (the founder included), in id order.</summary>
        public static List<Character> Members(World w, int house)
        {
            var list = new List<Character>();
            if (house <= 0 || house > w.Characters.Count) return list;
            foreach (var c in w.Characters) if (c.Alive && (c.HouseId == house || c.Id == house)) list.Add(c);
            return list;
        }

        /// <summary>The house's seat for its event: PlayerSystem.HouseSeat, else the founder's town if they live, else the
        /// first living member's.</summary>
        public static Settlement Seat(World w, int house)
        {
            var hs = PlayerSystem.HouseSeat(w, house);
            if (hs != null) return hs;
            var m = Members(w, house);
            if (m.Count == 0) return null;
            var at = m.Find(c => c.Id == house) ?? m[0];
            return Live(w, at.Settlement);
        }

        private static ulong DeathOf(World w, int character)
        {
            for (int i = w.Chronicle.Count - 1; i >= 0 && i >= w.Chronicle.Count - 50; i--)
                if (w.Chronicle[i].Type == WorldEventType.Death && w.Chronicle[i].CharacterId == character) return w.Chronicle[i].Id;
            return 0;
        }

        // ---------- the seer ----------

        private static Character RaiseSeer(World w, Settlement s, WorldEvent ev, double strength, Pcg32 rng)
        {
            var p = w.Params;
            if (!NotableBudget.Allow(w, s, CharacterRole.Prophet, true)) return null;
            Cohort from = null;
            for (int b = p.AdultBandMin; b <= p.AdultBandMax && b < s.BandCount; b++)
                foreach (var c in s.Bands[b]) if (c.Count > 1 && (from == null || c.Count > from.Count)) from = c;
            if (from == null) return null;
            from = Offices.Pick(w, s, CharacterRole.Prophet, from, Offices.Everyone, out int minAge, out int maxAge);
            var req = new PromotionRequest
            {
                CohortKey = from.Key, CauseEventId = ev.Id, Season = w.Season, CharacterId = w.NextCharacterId++,
                Temperature = p.PriestTemperature, Candidates = p.RebelCandidates, Profile = Profiles.Prophet(w.Defs), MinAge = minAge, MaxAge = maxAge,
            };
            var ch = w.Promoter.Promote(from, req);
            IdeaSystem.TakeIdeas(w, from, ch, rng);
            ch.Role = CharacterRole.Prophet;
            ch.Settlement = s.Id;
            ch.RoseSeason = w.Season;
            ch.Standing = ch.PeakStanding = Math.Min(1, p.SeerStanding * (0.5 + Clamp01(strength)));
            ch.Biography.Add("Season " + w.Season + ": rose as a seer in settlement " + s.Id + " (event " + ev.Id + ").");
            w.Characters.Add(ch);
            s.Notables.Add(ch);
            w.LivingNotables++;
            NotableBudget.Admitted(w, ch);
            return ch;
        }

        // ---------- forecast ----------

        /// <summary>Plain notes and rough numbers (no state change, no RNG). The chance of a condition is its base rate
        /// at the place: such events there as a yearly rate over the record (the last FateBaseYears years, or since the
        /// place or, for wars and a ruler's fall, the realm came to be; a realm's wars, and its rulers' deaths, coups and
        /// end; for a ruler's fall at least the ruler's ordinary death rate at their age), 1 - exp(-rate x years), raised
        /// for famine by a drought, harsh winter or exhausted soil in force there; for growth, the town's growth path from
        /// its births and deaths now (GrowthChance). Unset targets: an empty forecast.</summary>
        public static Forecast Forecast(World w, InterventionPlan plan)
        {
            var f = new Forecast();
            var p = w.Params;
            double str = Clamp01(plan.Strength);
            int years = Math.Max(1, plan.Years);
            switch (plan.Kind)
            {
                case LeverKind.Prophecy:
                case LeverKind.Contingency:
                {
                    var s = Live(w, plan.Settlement);
                    if (s == null || plan.Condition < 1 || plan.Condition > (int)FateCondition.Raid) return f;
                    double chance = Chance(w, s, (FateCondition)plan.Condition, years);
                    f.Chance = chance;
                    string what = What(w, s.Id, plan.Condition);
                    if (plan.Kind == LeverKind.Prophecy)
                    {
                        f.Notes.Add("chance of the foretold " + ((FateCondition)plan.Condition == FateCondition.Growth ? "growth" : Came(plan.Condition)) + " within " + years + " years about " + Pct(chance) + " (base rate)");
                        f.Notes.Add(NotableBudget.Allow(w, s, CharacterRole.Prophet, true) ? "a seer will rise in " + Nm(w, s) : "the seer will stay nameless (the world holds as many notables as it can)");
                        int faith = MindSystem.TownBelief(w, s);
                        if (faith > 0) f.Notes.Add("if it comes true, " + w.IdeaById(faith).Name + " will gain believers in " + Nm(w, s) + " and nearby; if not, it will lose a few");
                        if ((FateCondition)plan.Condition == FateCondition.Famine) f.Notes.Add("send a drought to help it come true");
                        return f;
                    }
                    if (plan.Then == null) { f.Notes.Add("choose what is to happen"); return f; }
                    var d = PlayerSystem.Def(plan.Then.Kind);
                    f.Notes.Add("if " + what + " (about " + Pct(chance) + " within " + years + " years), " + d.Name + " will follow");
                    f.Notes.Add(PlayerSystem.Cost(w, plan.Then).ToString("0") + " held for it, returned if it never comes");
                    if (ThenValid(w, plan.Then, out _))
                    {
                        var then = PlayerSystem.Preview(w, plan.Then);
                        f.Deaths = chance * then.Deaths; f.FamineRisk = chance * then.FamineRisk; f.Grievance = chance * then.Grievance; f.UnrestRisk = chance * then.UnrestRisk;
                    }
                    return f;
                }
                case LeverKind.Curse:
                {
                    var m = Members(w, plan.House);
                    if (m.Count == 0) return f;
                    double q = p.CurseDeathBase + p.CurseDeathPerStrength * str;
                    f.Deaths = m.Count * (1 - Math.Pow(1 - q, years));
                    f.Chance = 1 - Math.Pow(1 - q, years * m.Count);
                    f.Notes.Add(Story.Names.House(w, plan.House) + " has " + m.Count + (m.Count == 1 ? " living member" : " living members"));
                    f.Notes.Add("chance that one of them dies of it about " + Pct(f.Chance) + "; failed ventures about " + Pct(p.CurseVentureBase + p.CurseVenturePerStrength * str) + " a member a year");
                    if (m.Count > 1) f.Notes.Add("a death may set the house against a rival");
                    return f;
                }
            }
            return f;
        }

        private static double Chance(World w, Settlement s, FateCondition c, int years)
        {
            var p = w.Params;
            if (c == FateCondition.Growth) return GrowthChance(w, s, years);
            int from = w.Season - 4 * p.FateBaseYears, n = 0;
            int pol = s.PolityId;
            // The record runs from the start of the window, or from when the place (or, for a realm's wars and rulers,
            // the realm) came to be, if later: a realm 15 years old has 15 years of wars to count, not 60.
            int since = from;
            if (s.FoundedSeason > since) since = s.FoundedSeason;
            if ((c == FateCondition.War || c == FateCondition.RulerFall) && pol > 0 && w.Polities[pol - 1].FoundedSeason > since) since = w.Polities[pol - 1].FoundedSeason;
            var falls = new HashSet<int>(); // seasons a ruler of the realm fell (a coup also kills: once)
            foreach (var e in w.Chronicle)
            {
                if (e.Season < since) continue;
                switch (c)
                {
                    case FateCondition.Famine: if (e.Type == WorldEventType.Famine && e.Settlement == s.Id) n++; break;
                    case FateCondition.Plague: if (e.Type == WorldEventType.Plague && e.Settlement == s.Id) n++; break;
                    case FateCondition.Riot: if (e.Type == WorldEventType.Riot && e.Settlement == s.Id) n++; break;
                    case FateCondition.Raid: if (e.Type == WorldEventType.Raid && e.Settlement == s.Id) n++; break;
                    case FateCondition.War:
                        if (e.Type == WorldEventType.WarDeclared && e.War > 0 && e.War <= w.Wars.Count && (w.Wars[e.War - 1].Attacker == pol || w.Wars[e.War - 1].Defender == pol)) n++;
                        break;
                    case FateCondition.RulerFall:
                        // What the condition watches for (Meets): a coup, the realm's end, a ruler's death. (Counting
                        // successions over-counted: a realm's founding and every council's new leader write one.)
                        if ((e.Type == WorldEventType.Coup || e.Type == WorldEventType.PolityEnded) && e.Polity == pol) falls.Add(e.Season);
                        else if (e.Type == WorldEventType.Death && e.CharacterId > 0 && e.CharacterId <= w.Characters.Count && w.CharacterById(e.CharacterId).Role == CharacterRole.Ruler
                                 && pol > 0 && w.Polities[pol - 1].Members.Contains(e.Settlement)) falls.Add(e.Season);
                        break;
                }
            }
            double yrs = Math.Max(p.FateMinRecordYears, (w.Season - since) / 4.0);
            double rate = (n + falls.Count) / yrs;
            if (c == FateCondition.RulerFall && pol > 0) // rulers die: at least the ordinary death rate at the ruler's age
            {
                var ruler = RealmLevers.RulerOf(w, w.Polities[pol - 1]);
                if (ruler != null) rate = Math.Max(rate, p.MortalityAnnual[Math.Min(p.MortalityAnnual.Length - 1, Math.Max(0, ruler.AgeYears / AgeBands.Width))]);
            }
            if (c == FateCondition.Famine)
                foreach (var iv in w.Player.Interventions)
                    if (!iv.Ended && iv.Settlements.Contains(s.Id) && (iv.Plan.Kind == LeverKind.Drought || iv.Plan.Kind == LeverKind.HarshWinter || iv.Plan.Kind == LeverKind.ExhaustSoil))
                        rate += 0.15 * (0.5 + iv.Plan.Strength);
            return Clamp01(1 - Math.Exp(-rate * years));
        }

        /// <summary>The chance the town's people reach (1 + ConditionGrowth) x what they are now within `years`: its
        /// yearly growth as the loop would give it now (births by band at this food and prosperity, as Simulator's
        /// fertility and preventive check; ordinary deaths by band), the growth needed against that path with a spread of
        /// FateGrowthSpread x sqrt(years) (hunger, plague, migrants and the drift of prosperity), plus a small floor.</summary>
        private static double GrowthChance(World w, Settlement s, int years)
        {
            var p = w.Params;
            long pop = s.Population;
            if (pop <= 0) return 0;
            double sat = s.FoodSatisfaction, prev = Math.Max(p.PreventiveMin, Math.Min(1.0, (s.Prosperity - p.PreventiveLow) / (p.PreventiveHigh - p.PreventiveLow)));
            double births = 0, deaths = 0;
            for (int b = 0; b < s.BandCount; b++)
            {
                long n = s.CountInBand(b);
                births += n * p.FertilityAnnual[b];
                deaths += n * p.MortalityAnnual[b];
            }
            births *= Math.Pow(sat, p.FertilityFoodPower) * prev;
            double r = (births - deaths) / pop; // a year, as a share
            double need = Math.Log(1 + p.ConditionGrowth), mean = Math.Log(Math.Max(1e-6, 1 + r)) * years, sd = p.FateGrowthSpread * Math.Sqrt(years);
            return Clamp01(p.FateGrowthFloor + (1 - p.FateGrowthFloor) * NormalMath.Cdf((mean - need) / Math.Max(1e-9, sd)));
        }

        // ---------- words ----------

        /// <summary>The foretold thing as a phrase: "famine", "war", "the fall of the ruler of the chiefdom of Osby",
        /// "that Osby would grow great".</summary>
        public static string What(World w, int settlement, int code)
        {
            string place = Story.Names.Settlement(w, settlement);
            switch ((FateCondition)code)
            {
                case FateCondition.Famine: return "famine";
                case FateCondition.Plague: return "plague";
                case FateCondition.War: return "war";
                case FateCondition.RulerFall:
                {
                    var s = Live(w, settlement);
                    return s != null && s.PolityId > 0 ? "the fall of the ruler of " + Story.Names.Polity(w, s.PolityId) : "the fall of the ruler of " + place;
                }
                case FateCondition.Growth: return "that " + place + " would grow great";
                case FateCondition.Riot: return "unrest";
                case FateCondition.Raid: return "raiders";
                default: return "something to come";
            }
        }

        /// <summary>The thing come about, as a noun: "famine", "fall of the ruler", "growth foretold".</summary>
        public static string Came(int code)
        {
            switch ((FateCondition)code)
            {
                case FateCondition.Famine: return "famine";
                case FateCondition.Plague: return "plague";
                case FateCondition.War: return "war";
                case FateCondition.RulerFall: return "fall of the ruler";
                case FateCondition.Growth: return "growth foretold";
                case FateCondition.Riot: return "riot";
                case FateCondition.Raid: return "raid";
                default: return "sign";
            }
        }

        // ---------- helpers ----------

        /// <summary>The settlement and its living neighbours out to `radius` links, with their ring, by id within a ring.</summary>
        private static List<(int id, int ring)> Rings(World w, Settlement s, int radius)
        {
            var list = new List<(int, int)> { (s.Id, 0) };
            var seen = new HashSet<int> { s.Id };
            var frontier = new List<int> { s.Id };
            for (int r = 1; r <= radius && frontier.Count > 0; r++)
            {
                var next = new List<int>();
                foreach (int id in frontier)
                    foreach (var (o, _) in Links.Neighbours(w, w.Settlements[id - 1]))
                        if (o.Alive && seen.Add(o.Id)) next.Add(o.Id);
                next.Sort();
                foreach (int id in next) list.Add((id, r));
                frontier = next;
            }
            return list;
        }

        private static Settlement Live(World w, int id) { return id > 0 && id <= w.Settlements.Count && w.Settlements[id - 1].Alive ? w.Settlements[id - 1] : null; }
        private static string Nm(World w, Settlement s) { return Story.Names.Settlement(w, s.Id); }
        private static string Pct(double x) { return (100 * x).ToString("F0") + "%"; }
        private static double Clamp01(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
    }
}
