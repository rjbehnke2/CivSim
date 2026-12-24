using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Data;
using CivSim.Core.Definitions;
using CivSim.Core.Player;
using CivSim.Core.Save;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using CivSim.Viewer;

namespace CivSim.Editor
{
    /// <summary>
    /// The viewer check's eleventh pass (M15): the plan editor's controls for the M14 levers and data packs, against
    /// Core. On a world of its own with a twin built from the same seed: the condition dropdown (Core's seven
    /// FateCondition codes, shown for a prophecy and a standing order only), the omen's good/ill toggle, a standing
    /// order's follow-up (its choices, its target following the order's, editing it, every non-fate follow-up's cost,
    /// check and forecast, the prepaid cost beside the holding fee), Forecast.Chance in the forecast line for
    /// prophecies, orders, incidents and curses; none of the editing changes the state hash. Then prophecies, an ill
    /// omen, standing orders and a curse acted through the viewer while the twin gets the same plans through
    /// PlayerSystem.Apply; the hashes agree after each and after stepping on; the interventions list shows each fate
    /// lever's state (seer and outcome, misfortunes and deaths, waiting/fired/lapsed) as Intervention.Fate.cs holds it.
    /// Data packs: the picker lists the data folder; using a pack starts the world World.Create(DataPack.Apply(pack),
    /// DataPack.Params(pack, p), seed) gives; the palette follows the pack; a save carries it and loads it back after a
    /// Reset; a bad pack changes nothing; a world built on the worker thread is built under the world's pack, and
    /// nothing pack-related can start while one is being built; the built-in pack gives the built-in hash; Reset
    /// returns to the built-ins.
    /// </summary>
    public static partial class ViewerCheck
    {
        /// <summary>The fate part of an intervention row, built here from Core's fields (not from the viewer's text).</summary>
        static string ExpectFate(World w, Intervention iv)
        {
            switch (iv.Plan.Kind)
            {
                case LeverKind.Prophecy:
                    return "; " + (iv.Seer > 0 && iv.Seer <= w.Characters.Count ? "seer " + Names.Character(w, iv.Seer) : "a nameless seer") + "; "
                        + (iv.Outcome == 0 ? "waiting" : iv.Outcome > 0 ? "came true" : "did not come true");
                case LeverKind.Curse:
                    return "; " + iv.Misfortunes + (iv.Misfortunes == 1 ? " misfortune, " : " misfortunes, ") + iv.CurseDeaths + (iv.CurseDeaths == 1 ? " death" : " deaths");
                case LeverKind.Contingency:
                    return iv.Outcome == 0 ? "; waiting, " + F1(iv.Reserved) + " held for what follows"
                        : iv.Outcome > 0 ? (iv.OutcomeEvent != 0 ? "; fired" : "; fired, but what follows could not be done (refunded)") : "; lapsed, refunded";
            }
            return "";
        }

        /// <summary>Every listed intervention's row holds its fate state as Core has it; returns a mismatch or null.</summary>
        static string FateRowsMismatch(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            ui.RefreshPlayerNow();
            var rows = ui.InterventionRowTexts.ToList();
            var ids = ui.InterventionIds;
            for (int i = 0; i < ids.Count; i++)
            {
                var iv = w.Player.Interventions[ids[i] - 1];
                string want = ExpectFate(w, iv);
                if (rows[i] != ViewerUI.InterventionLine(w, iv)) return "row " + i + " is not InterventionLine";
                if (want.Length > 0 && !rows[i].Contains(want + "; by ")) return "row '" + rows[i] + "' lacks '" + want + "'";
            }
            return null;
        }

        static void CheckFateControls(ViewerApp app, ViewerUI ui)
        {
            const ulong seed = 2027;
            app.NewWorld(seed);
            var w = app.World;
            var twin = World.Create(DefaultDefs.Create(), new SimParams(), seed);
            Func<int, bool> stepBoth = n =>
            {
                for (int i = 0; i < n; i++) { app.Clock.Step(w); Simulator.Step(twin); }
                app.StepSeasons(0);
                return w.StateHash() == twin.StateHash();
            };
            // Realms with rulers, so omens, a ruler's fall and incidents can be aimed.
            Func<List<Polity>> ruled = () => w.Polities.Where(p => !p.Ended && RealmLevers.RulerOf(w, p) != null && p.Members.Any(m => w.Settlements[m - 1].Alive)).ToList();
            bool agree = stepBoth(40);
            while (agree && ruled().Count < 2 && w.Year < 200) agree = stepBoth(8);
            Check(agree && ruled().Count >= 2, "fate: twin worlds (seed " + seed + ") agree at year " + w.Year + ", with " + ruled().Count + " realms ruled");
            if (!agree || ruled().Count < 2) return;
            w.Player.Influence = twin.Player.Influence = 400; // public fields, set alike on both; enough for every plan below
            ui.SelectTab(ViewerUI.Tab.Player);
            var pols = ruled();
            Settlement SeatOf(Polity p) { return p.Members.Select(m => w.Settlements[m - 1]).Where(s => s.Alive).OrderByDescending(s => s.Population).ThenBy(s => s.Id).First(); }
            var big = SeatOf(pols[0]);
            var other = SeatOf(pols[1]);
            ulong hash0 = w.StateHash();

            // Which fields each lever shows.
            string fieldsBad = null;
            foreach (LeverKind k in Enum.GetValues(typeof(LeverKind)))
            {
                ui.SelectLever(k);
                bool fate = k == LeverKind.Prophecy || k == LeverKind.Contingency;
                if (ui.ConditionShown != fate || ui.OmenShown != (k == LeverKind.Omen) || ui.FollowUpShown != (k == LeverKind.Contingency)) { fieldsBad = fieldsBad ?? k.ToString(); }
            }
            int conditions = Enum.GetValues(typeof(FateCondition)).Length - 1;
            Check(fieldsBad == null && ui.ConditionChoices.SequenceEqual(ViewerUI.ConditionNames) && conditions == ViewerUI.ConditionNames.Length && (int)FateCondition.Raid == conditions,
                "fate: the condition dropdown offers Core's " + conditions + " conditions (" + string.Join(", ", ui.ConditionChoices) + ") for a prophecy and a standing order only, the ill-omen toggle shows for an omen only, the follow-up for an order only"
                + (fieldsBad != null ? "; wrong for " + fieldsBad : ""));

            // A prophecy for every condition: cost, check, forecast with its chance.
            ui.SelectLever(LeverKind.Prophecy);
            app.Select(big.Id);
            ui.SetPlanYears(5);
            string bad = null;
            var chances = new List<string>();
            for (int c = 1; c <= conditions; c++)
            {
                ui.SetPlanCondition(c);
                string m = PlanMismatch(app, ui);
                var f = PlayerSystem.Preview(w, ui.Plan);
                if (m == null && (ui.Plan.Condition != c || ui.ConditionValue != ViewerUI.ConditionNames[c - 1])) m = "condition " + ui.Plan.Condition + " shown '" + ui.ConditionValue + "'";
                if (m == null && ui.PlanAllowed && f.Chance < 0) m = "no chance given for an allowed prophecy";
                if (m == null && f.Chance >= 0 && !ui.ForecastShownText.Contains("chance it comes true " + (f.Chance * 100).ToString("0", Inv) + "%")) m = "chance not shown: '" + ui.ForecastShownText + "'";
                if (m == null && !ViewerUI.PlaceLine(w, ui.Plan).Contains(FateLevers.What(w, big.Id, c))) m = "place line '" + ViewerUI.PlaceLine(w, ui.Plan) + "'";
                chances.Add(ViewerUI.ConditionNames[c - 1] + " " + (f.Chance >= 0 ? (f.Chance * 100).ToString("0", Inv) + "%" : "-") + (ui.PlanAllowed ? "" : " (refused: " + ui.PlanWhy + ")"));
                if (m != null) { bad = ViewerUI.ConditionNames[c - 1] + ": " + m; break; }
            }
            ui.SetPlanCondition(0);
            string m0 = PlanMismatch(app, ui);
            PlayerSystem.Check(w, ui.Plan, out string why0);
            Check(bad == null && m0 == null && !ui.PlanAllowed && ui.PlanWhy == why0,
                "fate: a prophecy in " + Names.Settlement(w, big.Id) + " matches Core for each condition (cost, check, forecast, chance shown: " + string.Join("; ", chances) + "), and with none chosen is refused as Core says ('" + ui.PlanWhy + "')"
                + (bad != null ? "; first mismatch " + bad : "") + (m0 != null ? "; " + m0 : ""));

            // The omen's sign.
            ui.SelectLever(LeverKind.Omen);
            app.Select(big.Id);
            ui.SetPlanSign(-1);
            string mIll = PlanMismatch(app, ui);
            bool ill = ui.OmenIll && ui.Plan.Sign == -1 && ui.Plan.Polity == big.PolityId && ViewerUI.PlaceLine(w, ui.Plan).EndsWith("(ill)");
            var fIll = ui.PlanForecast;
            ui.SetPlanSign(1);
            string mGood = PlanMismatch(app, ui);
            bool good = !ui.OmenIll && ui.Plan.Sign == 1 && ViewerUI.PlaceLine(w, ui.Plan).EndsWith("(good)");
            Check(ill && good && mIll == null && mGood == null, "fate: the ill-omen toggle sets the omen's sign (-1, then +1) on " + Names.Polity(w, big.PolityId) + ", and the plan matches Core either way (ill: '"
                + (fIll != null ? ViewerUI.ForecastNumbers(fIll, LeverKind.Omen) : "-") + "')" + (mIll != null ? "; ill: " + mIll : "") + (mGood != null ? "; good: " + mGood : ""));

            // A border incident's chance of war.
            ui.SelectLever(LeverKind.Provoke);
            ui.SetPlanSettlement(big.Id);
            ui.SetPlanOther(other.Id);
            string mWar = PlanMismatch(app, ui);
            var fWar = PlayerSystem.Preview(w, ui.Plan);
            Check(mWar == null && ui.Plan.Polity == big.PolityId && ui.Plan.OtherPolity == other.PolityId && fWar.Chance >= 0 && ui.ForecastShownText.Contains("chance of war " + (fWar.Chance * 100).ToString("0", Inv) + "%"),
                "fate: a border incident between " + Names.Polity(w, big.PolityId) + " and " + Names.Polity(w, other.PolityId) + " shows Core's chance of war (" + (fWar.Chance * 100).ToString("0", Inv) + "%)" + (mWar != null ? "; " + mWar : ""));

            // A standing order and its follow-up.
            ui.SelectLever(LeverKind.Contingency);
            app.Select(big.Id);
            var p0 = ui.Plan;
            var thenKinds = PlayerSystem.Defs.Where(d => d.Category != LeverCategory.Fate).OrderBy(d => (int)d.Kind).Select(d => d.Kind).ToList();
            string mOrder = PlanMismatch(app, ui);
            Check(mOrder == null && p0.Then != null && p0.Then.Kind == ViewerUI.DefaultThenKind && p0.Then.Settlement == big.Id && p0.Condition == (int)FateCondition.Famine
                && ui.ThenChoiceKinds.SequenceEqual(thenKinds) && ui.ThenChoiceTexts.SequenceEqual(thenKinds.Select(k => PlayerSystem.Def(k).Name)) && ui.ThenValue == PlayerSystem.Def(p0.Then.Kind).Name
                && ui.CostText.Contains(F1(PlayerSystem.Cost(w, p0.Then)) + " prepaid") && ui.ThenText == ViewerUI.ThenLine(w, p0) && !ui.EditingThen && ui.EditOrderSelected,
                "fate: a standing order on " + Names.Settlement(w, big.Id) + " starts as 'if famine, then " + PlayerSystem.Def(ViewerUI.DefaultThenKind).Name + "' there, offers the " + thenKinds.Count
                + " levers not of fate as its follow-up, and shows the prepaid cost beside the holding fee: '" + ui.CostText + "'" + (mOrder != null ? "; " + mOrder : ""));
            app.Select(other.Id);
            bool follows = ui.Plan.Settlement == other.Id && ui.Plan.Then.Settlement == other.Id;
            ui.EditThen(true);
            ui.SetPlanStrength(0.8);
            ui.SetPlanYears(2);
            ui.SetPlanRadius(1);
            var pe = ui.Plan;
            string mEdit = PlanMismatch(app, ui);
            bool edited = ui.EditingThen && ui.EditThenSelected && ui.PlanTitleText.Contains("editing what follows: " + PlayerSystem.Def(pe.Then.Kind).Name)
                && pe.Then.Strength == 0.8 && pe.Then.Years == 2 && pe.Then.Radius == 1 && pe.Strength == p0.Strength && pe.Years == p0.Years && !ui.ConditionShown;
            ui.SetPlanSettlement(big.Id); // the follow-up's own place
            bool own = ui.Plan.Then.Settlement == big.Id && ui.Plan.Settlement == other.Id;
            ui.EditThen(false);
            ui.SetPlanSettlement(big.Id);
            ui.SetPlanSettlement(other.Id);
            bool kept = ui.Plan.Then.Settlement == big.Id;
            ui.ThenAtOrder();
            bool back = ui.Plan.Then.Settlement == other.Id;
            bool fateRefused = !ui.SetThenLever(LeverKind.Prophecy) && !ui.SetThenLever(LeverKind.Contingency) && ui.Plan.Then.Kind == ViewerUI.DefaultThenKind;
            Check(follows && edited && own && kept && back && fateRefused && mEdit == null,
                "fate: the follow-up keeps to the order's place until given its own (and 'At the order's place' puts it back); 'Edit what follows' turns strength, years and reach over to it, leaving the order's; a lever of fate can't follow"
                + (mEdit != null ? "; " + mEdit : "") + " (follows " + follows + ", edited " + edited + ", own " + own + ", kept " + kept + ", back " + back + ", refused " + fateRefused + ")");
            string thenBad = null;
            int thenOk = 0;
            foreach (var k in thenKinds)
            {
                ui.SetThenLever(k);
                ui.ThenAtOrder(); // each follow-up starts at the order's place
                var d = PlayerSystem.Def(k);
                if (d.Target == LeverTarget.Character) { var who = w.Characters.Where(c => c.Status == CharacterStatus.Active).OrderByDescending(c => c.Standing).ThenBy(c => c.Id).FirstOrDefault(); ui.EditThen(true); if (who != null) ui.SetPlanCharacter(who.Id); ui.EditThen(false); }
                if (d.Target == LeverTarget.Link) { ui.EditThen(true); ui.SetPlanOther(big.Id); ui.EditThen(false); }
                var pt = ui.Plan;
                string m = PlanMismatch(app, ui);
                if (m == null && pt.Then.Kind != k) m = "follow-up is " + pt.Then.Kind;
                if (m == null && d.Target == LeverTarget.Polity && pt.Then.Polity != other.PolityId) m = "follow-up realm " + pt.Then.Polity + ", not the order's " + other.PolityId;
                if (m == null && d.Target == LeverTarget.Settlement && pt.Then.Settlement != other.Id) m = "follow-up place " + pt.Then.Settlement;
                if (m == null && ui.ThenValue != d.Name) m = "dropdown shows '" + ui.ThenValue + "'";
                if (m == null && ui.ThenText != ViewerUI.ThenLine(w, pt)) m = "follow-up text '" + ui.ThenText + "'";
                if (m != null) { thenBad = k + ": " + m; break; }
                if (ui.PlanAllowed) thenOk++;
            }
            Check(thenBad == null, "fate: every follow-up (" + thenKinds.Count + " levers, " + thenOk + " possible now) matches Core: the order's holding fee, its prepaid cost, check and forecast"
                + (thenBad != null ? "; first mismatch " + thenBad : ""));

            // A curse's chance of a death.
            var cursed = w.Characters.Where(c => c.Status == CharacterStatus.Active && c.HouseId > 0 && FateLevers.Members(w, c.HouseId).Count > 0).OrderByDescending(c => c.Standing).ThenBy(c => c.Id).FirstOrDefault();
            if (cursed != null)
            {
                ui.SelectLever(LeverKind.Curse);
                ui.SetPlanCharacter(cursed.Id);
                ui.SetPlanYears(3);
                string mc = PlanMismatch(app, ui);
                var fc = PlayerSystem.Preview(w, ui.Plan);
                Check(mc == null && ui.Plan.House == cursed.HouseId && fc.Chance >= 0 && ui.ForecastShownText.Contains("chance of a death " + (fc.Chance * 100).ToString("0", Inv) + "%"),
                    "fate: a curse on " + Names.House(w, cursed.HouseId) + " shows Core's chance of a death (" + (fc.Chance * 100).ToString("0", Inv) + "%)" + (mc != null ? "; " + mc : ""));
            }
            else Check(true, "fate: no living house to curse on this world (the curse's chance not shown)");
            Check(w.StateHash() == hash0, "fate: editing conditions, signs, follow-ups and curses leaves the state hash unchanged (" + hash0.ToString("x16") + ")");

            // Acting: the same plans through the viewer and through PlayerSystem.Apply on the twin.
            var made = new List<Intervention>();
            string actBad = null;
            Action<string> act = what =>
            {
                var plan = ui.Plan;
                string pm = PlanMismatch(app, ui);
                var ivTwin = PlayerSystem.Apply(twin, plan.Clone());
                var iv = ui.Act();
                if (pm != null) actBad = actBad ?? what + ": " + pm;
                if ((iv == null) != (ivTwin == null)) actBad = actBad ?? what + ": viewer " + (iv != null) + " vs direct " + (ivTwin != null) + " ('" + ui.ActText + "')";
                else if (iv != null && (iv.Cost != ivTwin.Cost || iv.Reserved != ivTwin.Reserved || iv.Seer != ivTwin.Seer || iv.Plan.Condition != plan.Condition || iv.Plan.Sign != plan.Sign
                    || (plan.Then != null) != (iv.Plan.Then != null) || (plan.Then != null && iv.Plan.Then.Kind != plan.Then.Kind))) actBad = actBad ?? what + ": the interventions differ";
                if (w.StateHash() != twin.StateHash() || w.Player.Influence != twin.Player.Influence) actBad = actBad ?? what + ": hashes or influence differ after acting";
                if (iv != null) made.Add(iv);
            };
            ui.SelectLever(LeverKind.Prophecy); app.Select(big.Id); ui.SetPlanCondition((int)FateCondition.Famine); ui.SetPlanYears(3); act("a prophecy of famine");
            ui.SelectLever(LeverKind.Prophecy); app.Select(big.Id); ui.SetPlanCondition((int)FateCondition.Growth); ui.SetPlanYears(1); act("a prophecy of growth");
            ui.SelectLever(LeverKind.Omen); app.Select(big.Id); ui.SetPlanSign(-1); act("an ill omen");
            ui.SelectLever(LeverKind.Contingency); app.Select(big.Id); ui.SetPlanCondition((int)FateCondition.Famine); ui.SetPlanYears(4);
            ui.SetThenLever(LeverKind.Bounty); ui.EditThen(true); ui.SetPlanStrength(0.7); ui.SetPlanYears(2); ui.EditThen(false);
            double heldWant = PlayerSystem.Cost(w, ui.Plan.Then), poolBefore = w.Player.Influence, feeWant = PlayerSystem.Cost(w, ui.Plan);
            act("if famine, then good years");
            var order = made.LastOrDefault(iv => iv.Plan.Kind == LeverKind.Contingency);
            bool prepaid = order != null && order.Reserved == heldWant && Math.Abs(w.Player.Influence - (poolBefore - feeWant - heldWant)) < 1e-9;
            ui.SelectLever(LeverKind.Contingency); app.Select(other.Id); ui.SetPlanCondition((int)FateCondition.Raid); ui.SetPlanYears(1);
            ui.SetThenLever(LeverKind.Plague); act("if a raid, then plague");
            ui.SelectLever(LeverKind.Contingency); app.Select(other.Id); ui.SetPlanCondition((int)FateCondition.RulerFall); ui.SetPlanYears(5);
            ui.SetThenLever(LeverKind.Omen); act("if the ruler falls, then an omen");
            if (cursed != null) { ui.SelectLever(LeverKind.Curse); ui.SetPlanCharacter(cursed.Id); ui.SetPlanStrength(1); ui.SetPlanYears(3); act("a curse"); }
            string rows0 = FateRowsMismatch(app, ui);
            Check(actBad == null && prepaid && made.Count >= 5 && rows0 == null,
                "fate: " + made.Count + " prophecies, omens, orders and curses acted through the viewer match PlayerSystem.Apply on the twin (hashes agree, " + w.StateHash().ToString("x16")
                + "); the order holds its follow-up's cost (" + F1(heldWant) + ") beside its fee (" + F1(feeWant) + "); the list shows each one's state"
                + (actBad != null ? "; first mismatch " + actBad : "") + (rows0 != null ? "; " + rows0 : ""));

            // On, until the shorter ones resolve.
            bool on = stepBoth(4 * 6);
            string rows1 = FateRowsMismatch(app, ui);
            var states = made.Where(iv => iv.Plan.Kind == LeverKind.Prophecy || iv.Plan.Kind == LeverKind.Contingency || iv.Plan.Kind == LeverKind.Curse)
                .Select(iv => PlayerSystem.Def(iv.Plan.Kind).Name + ExpectFate(w, iv)).ToList();
            Check(on && rows1 == null, "fate: six years on the twins agree and the list shows Core's fate state: " + string.Join(" | ", states) + (rows1 != null ? "; " + rows1 : ""));

            // Every state the list can show, on the real interventions (set, drawn, put back).
            ulong hash1 = w.StateHash();
            string stateBad = null;
            int shown = 0;
            foreach (var iv in made.Where(iv => iv.Plan.Kind == LeverKind.Prophecy || iv.Plan.Kind == LeverKind.Contingency))
            {
                int outcome = iv.Outcome; ulong oe = iv.OutcomeEvent; double res = iv.Reserved;
                foreach (var (o, e, r) in new[] { (0, 0UL, 7.5), (1, iv.Event, 0.0), (1, 0UL, 0.0), (-1, 0UL, 0.0) })
                {
                    iv.Outcome = o; iv.OutcomeEvent = e; iv.Reserved = r;
                    string m = FateRowsMismatch(app, ui);
                    shown++;
                    if (m != null) { stateBad = stateBad ?? iv.Plan.Kind + " outcome " + o + ": " + m; }
                }
                iv.Outcome = outcome; iv.OutcomeEvent = oe; iv.Reserved = res;
            }
            ui.RefreshPlayerNow();
            Check(stateBad == null && shown > 0 && w.StateHash() == hash1, "fate: the list shows waiting, came true or fired, came to nothing, and lapsed as Core's fields say (" + shown + " states drawn), and drawing them leaves the state hash as it was"
                + (stateBad != null ? "; " + stateBad : ""));
        }

        static void CheckDataPacks(ViewerApp app, ViewerUI ui)
        {
            try { CheckDataPacksIn(app, ui); }
            finally { if (DataPack.Current != null || app.Pack != null) { app.FinishGenerating(); app.ResetPack(2025); } }
        }

        static void CheckDataPacksIn(ViewerApp app, ViewerUI ui)
        {
            const ulong seed = 2028;
            ui.SelectTab(ViewerUI.Tab.Player);
            app.NewWorld(seed);
            ulong builtinHash = app.World.StateHash();
            string folder = ViewerApp.PackFolder;
            string mod = Path.Combine(folder, "example-mod.json"), builtin = Path.Combine(folder, "builtin.json");
            ui.RefreshPackChoices();
            Check(DataPack.Current == null && app.Pack == null && ui.PackText.EndsWith(ViewerUI.PackLine(null, "")) && ui.PackChoicePaths.Contains(mod) && ui.PackChoicePaths.Contains(builtin),
                "packs: the built-in definitions are in force ('" + ViewerUI.PackLine(null, "") + "') and the picker lists the " + ui.PackChoicePaths.Count + " packs in " + folder + " ("
                + string.Join(", ", ui.PackChoicePaths.Select(Path.GetFileName)) + ")");
            // M18: the player's own packs folder, made with a template of the built-ins, is listed too.
            ui.OpenPackFolder();
            string template = Path.Combine(ViewerApp.UserPackFolder, "builtin-template.json");
            bool templateOk = File.Exists(template) && ui.PackChoicePaths.Contains(template);
            if (templateOk)
            {
                var t = JsonValue.Parse(File.ReadAllText(template));
                templateOk = World.Create(DataPack.Check(t), DataPack.Params(t, new SimParams()), seed).StateHash() == builtinHash;
            }
            Check(templateOk && ui.PackStatus.StartsWith("Your packs folder: "),
                "packs: 'Open my packs folder' makes " + ViewerApp.UserPackFolder + " with builtin-template.json, which the picker lists and which makes the built-in world");
            if (!File.Exists(mod)) return;
            var pack = JsonValue.Parse(File.ReadAllText(mod));
            double plagueBuilt = PlayerSystem.Def(LeverKind.Plague).BaseCost;

            bool used = ui.UsePack(mod);
            var w = app.World;
            var twin = World.Create(DataPack.Check(pack), DataPack.Params(pack, new SimParams()), seed);
            string comment = pack.Get("comment").Text;
            double plagueMod = PlayerSystem.Def(LeverKind.Plague).BaseCost;
            var rowKinds = ui.LeverRowKinds.ToList();
            string plagueRow = ui.LeverRowTexts.ToList()[rowKinds.IndexOf(LeverKind.Plague)];
            Check(used && app.Seed == seed && DataPack.Current != null && app.Pack == DataPack.Current && w.StateHash() == twin.StateHash() && w.Seed == seed,
                "packs: using example-mod.json through the picker starts the world World.Create(DataPack.Apply(pack), DataPack.Params(pack, p), " + seed + ") gives (hash " + w.StateHash().ToString("x16")
                + ", the built-in world's " + builtinHash.ToString("x16") + ")");
            Check(ui.PackText.EndsWith(ViewerUI.PackLine(DataPack.Current, mod)) && ui.PackText.Contains(comment) && ui.PackText.Contains("partial") && ui.PackText.Contains("example-mod.json"),
                "packs: the pack in force is shown with its comment: '" + ui.PackText.Replace("\n", " | ").Substring(0, Math.Min(160, ui.PackText.Length)) + "...'");
            Check(plagueRow == ViewerUI.LeverLine(PlayerSystem.Def(LeverKind.Plague)) && plagueRow.Contains("cost " + plagueMod.ToString("0.#", Inv)) && ui.ThenChoiceTexts.SequenceEqual(ui.ThenChoiceKinds.Select(k => PlayerSystem.Def(k).Name)),
                "packs: the lever palette follows the pack's table (plague costs " + plagueMod.ToString("0.#", Inv) + ", built in " + plagueBuilt.ToString("0.#", Inv) + "): '" + plagueRow + "'");
            for (int i = 0; i < 20; i++) { app.Clock.Step(w); Simulator.Step(twin); }
            app.StepSeasons(0);
            bool ran = w.StateHash() == twin.StateHash();
            Check(ran, "packs: the modded world and its twin agree after 5 years (year " + w.Year + ")");

            // A save carries the pack; after a Reset, loading it installs the pack again.
            var g = app.Save();
            ulong h = w.StateHash();
            string path = Path.Combine(Path.GetTempPath(), "civsim-viewercheck-pack-save-" + System.Diagnostics.Process.GetCurrentProcess().Id + ".json");
            bool saved = app.SaveTo(path);
            Check(saved && g.Data != null && g.Data.Write(false) == pack.Write(false) && Replay.Load(SaveGame.Parse(g.Write())).StateHash() == h && DataPack.Current != null,
                "packs: the save carries the pack in force and replays in Core to the same hash");
            bool reset = ui.ResetPack();
            Check(reset && DataPack.Current == null && app.Pack == null && app.World.StateHash() == builtinHash && PlayerSystem.Def(LeverKind.Plague).BaseCost == plagueBuilt
                && ui.LeverRowTexts.ToList()[rowKinds.IndexOf(LeverKind.Plague)] == ViewerUI.LeverLine(PlayerSystem.Def(LeverKind.Plague)) && ui.PackText.EndsWith(ViewerUI.PackLine(null, "")),
                "packs: Reset returns to the built-in definitions with a new world of the seed (the built-in hash " + builtinHash.ToString("x16") + "), and the palette with them");
            bool loaded = app.LoadFrom(path);
            ui.RefreshPlayerNow();
            Check(loaded && app.World.StateHash() == h && DataPack.Current != null && app.Pack == DataPack.Current && DataPack.Current.Write(false) == pack.Write(false) && ui.PackText.Contains(comment),
                "packs: loading the save after a Reset installs its pack again and replays to the same world (" + h.ToString("x16") + ")");
            File.Delete(path);

            // A pack that does not validate, or a file that is not JSON, changes nothing.
            var keepWorld = app.World; var keepPack = DataPack.Current; ulong keepHash = keepWorld.StateHash();
            string badPath = Path.Combine(Path.GetTempPath(), "civsim-viewercheck-bad-pack-" + System.Diagnostics.Process.GetCurrentProcess().Id + ".json");
            File.WriteAllText(badPath, "{ \"format\": \"civsim-data\", \"version\": 1, \"base\": \"builtin\", \"techniques\": [ { \"id\": \"no_such_technique\" } ], \"levers\": [ { \"id\": \"drought\", \"cost\": \"dear\" } ] }");
            bool badUsed = ui.UsePack(badPath);
            string badText = ui.PackText;
            File.WriteAllText(badPath, "{ not json");
            bool junkUsed = ui.UsePack(badPath);
            File.Delete(badPath);
            Check(!badUsed && !junkUsed && app.World == keepWorld && keepWorld.StateHash() == keepHash && DataPack.Current == keepPack && app.Pack == keepPack && badText.StartsWith("Not used: ") && ui.PackText.StartsWith("Not used: "),
                "packs: a pack that does not validate and a file that is not JSON are refused and change nothing: '" + badText.Split('\n')[0] + "'");

            // A world built on the worker thread is built under the pack in force, and nothing can change the pack meanwhile.
            bool asyncStarted = app.UsePackFile(mod, seed, out _, async: true);
            bool blocked = app.Generating && !ui.UsePack(builtin) && !ui.ResetPack() && !app.Load(g) && !ui.PackButtonsEnabled && DataPack.Current != null && DataPack.Current.Write(false) == pack.Write(false);
            bool finished = app.FinishGenerating();
            var fresh = World.Create(DataPack.Check(pack), DataPack.Params(pack, new SimParams()), seed);
            Check(asyncStarted && blocked && finished && app.World.StateHash() == fresh.StateHash() && app.Pack == DataPack.Current,
                "packs: a world built in the background is built under the world's pack (hash " + app.World.StateHash().ToString("x16") + "), and while it is being built no pack can be used, reset or loaded from a save");
            app.FinishGenerating();
            bool asyncReset = app.ResetPack(seed, async: true);
            bool resetFinished = app.FinishGenerating();
            Check(asyncReset && resetFinished && DataPack.Current == null && app.World.StateHash() == builtinHash, "packs: a background Reset builds the built-in world (" + builtinHash.ToString("x16") + ")");

            // The built-in pack as a file gives the built-in world.
            bool builtinUsed = ui.UsePack(builtin);
            Check(builtinUsed && DataPack.Current != null && app.World.StateHash() == builtinHash && ui.PackText.Contains("Data pack in force") && !ui.PackText.Contains("partial"),
                "packs: builtin.json used as a pack gives the built-in hash (" + app.World.StateHash().ToString("x16") + ")");
            // M16: a pack that adds entries (techniques, a trait, commodities): the map, its layers, the plan editor and the
            // trade views take the longer tables; added commodities get their own colours and names.
            string adds = Path.Combine(folder, "example-additions.json");
            if (File.Exists(adds))
            {
                bool addUsed = ui.UsePack(adds);
                var aw = app.World;
                var aTwin = World.Create(DataPack.Check(JsonValue.Parse(File.ReadAllText(adds))), DataPack.Params(JsonValue.Parse(File.ReadAllText(adds)), new SimParams()), seed);
                string layersBad = null;
                try
                {
                    foreach (MapView.MapMode m in Enum.GetValues(typeof(MapView.MapMode))) { app.Map.Mode = m; app.Map.Refresh(aw, app.SelectedSettlement); }
                    app.Map.Mode = MapView.MapMode.Resources; app.Map.Refresh(aw, app.SelectedSettlement); app.Map.Mode = MapView.MapMode.State;
                    app.StepSeasons(40);
                    foreach (ViewerUI.Tab t in Enum.GetValues(typeof(ViewerUI.Tab))) ui.SelectTab(t);
                }
                catch (Exception e) { layersBad = e.GetType().Name + ": " + e.Message; }
                int nk = Commodities.Count;
                bool colours = Enumerable.Range(Commodities.BuiltinCount, nk - Commodities.BuiltinCount).All(k => MapView.CommodityColor(k) != MapView.StaplesColor)
                    && Enumerable.Range(0, nk).Select(MapView.CommodityColor).Distinct().Count() == nk;
                bool dots = Enumerable.Range(0, aw.Sites.Count).All(i => Enumerable.Range(0, nk).All(k => app.Map.DepositDotColor(i, k) == MapView.CommodityColor(k)));
                var deposit = ViewerUI.DepositCommodities;
                ui.SelectTab(ViewerUI.Tab.Player);
                Simulator.Run(aTwin, 40);
                Check(addUsed && layersBad == null && nk > Commodities.BuiltinCount && Techs.Count > 14 && colours && dots && deposit.Length == 4 + nk - Commodities.BuiltinCount && aw.StateHash() == aTwin.StateHash(),
                    "packs: example-additions.json (" + Techs.Count + " techniques, " + nk + " commodities: " + string.Join(", ", Enumerable.Range(Commodities.BuiltinCount, nk - Commodities.BuiltinCount).Select(Commodities.Name))
                    + ") draws every map layer and tab and steps 10 years like its twin (" + aw.StateHash().ToString("x16") + "), its commodities with their own colours and in the deposit levers"
                    + (layersBad != null ? "; " + layersBad : ""));
            }
            ui.ResetPack();
            Check(DataPack.Current == null && app.Pack == null && app.World.StateHash() == builtinHash, "packs: Reset at the end: the built-in definitions are in force again");
        }
    }
}
