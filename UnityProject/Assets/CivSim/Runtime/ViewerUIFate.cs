using System.Collections.Generic;
using System.Linq;
using System.Text;
using CivSim.Core.Characters;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>
    /// The eleventh pass (M15): plan editor controls for the M14 levers, and their state in the interventions list.
    /// - A condition dropdown for a prophecy and a standing order (FateCondition, codes 1-7 in Core's order;
    ///   InterventionPlan.Condition), a famine to begin with.
    /// - An "Ill omen" toggle for an omen (InterventionPlan.Sign -1; off is +1, a good omen).
    /// - A standing order's follow-up (InterventionPlan.Then): a lever from the levers that are not of fate, in Core's
    ///   order, then that lever's own target and fields. "Edit what follows" turns the editor's sliders, targets and extras
    ///   over to the follow-up ("Edit the order" turns them back; picking a lever from the palette always edits the
    ///   order). The follow-up's target is the order's settlement (its realm for a realm lever) until it is given its
    ///   own; "At the order's place" puts it back. The cost line shows the holding fee and, beside it, the follow-up's
    ///   cost, prepaid.
    /// - In the interventions list: a prophecy's seer and whether it came true, a curse's misfortunes and deaths, a
    ///   standing order's state (waiting with what it holds, fired, lapsed), from Intervention.Fate.cs.
    /// Everything is read from Core and asked of Core (Cost, Check, Preview, Apply); nothing here changes the world.
    /// </summary>
    public sealed partial class ViewerUI
    {
        /// <summary>FateCondition codes 1-7, as the condition dropdown names them.</summary>
        public static readonly string[] ConditionNames = { "famine", "plague", "war", "a ruler's fall", "growth", "a riot", "a raid" };
        /// <summary>A standing order's follow-up when it is first made: relief for the famine it starts on.</summary>
        public const LeverKind DefaultThenKind = LeverKind.Bounty;

        DropdownField conditionDropdown, thenLeverDropdown;
        Toggle omenToggle;
        VisualElement thenBox;
        Button editOrderButton, editThenButton, thenAtOrderButton;
        Label thenText;
        readonly List<LeverKind> thenKinds = new List<LeverKind>();
        InterventionPlan thenDraft; // the order's follow-up (plan.Then while the lever is a standing order)
        bool editThen, thenOwnTarget;

        /// <summary>The plan the editor's sliders, targets and extras act on: the order's follow-up while EditingThen,
        /// else the plan itself.</summary>
        InterventionPlan Edited { get { return editThen && plan.Kind == LeverKind.Contingency && plan.Then != null ? plan.Then : plan; } }

        // ---------- what the check reads ----------

        public bool ConditionShown { get { return !conditionDropdown.ClassListContains("hidden"); } }
        public IReadOnlyList<string> ConditionChoices { get { return conditionDropdown.choices; } }
        public string ConditionValue { get { return conditionDropdown.value; } }
        public bool OmenShown { get { return !omenToggle.ClassListContains("hidden"); } }
        public bool OmenIll { get { return omenToggle.value; } }
        public bool FollowUpShown { get { return !thenBox.ClassListContains("hidden"); } }
        public IReadOnlyList<LeverKind> ThenChoiceKinds { get { return thenKinds; } }
        public IReadOnlyList<string> ThenChoiceTexts { get { return thenLeverDropdown.choices; } }
        public string ThenValue { get { return thenLeverDropdown.value; } }
        public string ThenText { get { return thenText.text; } }
        public bool EditingThen { get { return Edited != plan; } }
        public bool EditOrderSelected { get { return editOrderButton.ClassListContains("selected"); } }
        public bool EditThenSelected { get { return editThenButton.ClassListContains("selected"); } }

        /// <summary>Redraw the Player tab now (the check, after changing what it shows).</summary>
        public void RefreshPlayerNow() { playerKey = null; RefreshPlayerTab(true); }

        // ---------- building ----------

        void InitFateControls()
        {
            conditionDropdown = new DropdownField("Comes about", ConditionNames.ToList(), 0);
            conditionDropdown.RegisterValueChangedCallback(_ => { int i = conditionDropdown.index; if (i >= 0) SetPlanCondition(i + 1); });
            omenToggle = new Toggle("Ill omen (doom, not favour)");
            omenToggle.RegisterValueChangedCallback(e => SetPlanSign(e.newValue ? -1 : 1));
            foreach (var f in new VisualElement[] { conditionDropdown, omenToggle }) { f.AddToClassList("player-field"); planExtras.Add(f); }

            thenBox = new VisualElement();
            thenBox.AddToClassList("then-box");
            thenLeverDropdown = new DropdownField("Then", new List<string>(), -1);
            thenLeverDropdown.AddToClassList("player-field");
            thenLeverDropdown.RegisterValueChangedCallback(_ => { int i = thenLeverDropdown.index; if (i >= 0 && i < thenKinds.Count) SetThenLever(thenKinds[i]); });
            thenBox.Add(thenLeverDropdown);
            var row = new VisualElement();
            row.AddToClassList("sort-bar");
            row.AddToClassList("plan-buttons");
            editOrderButton = new Button(() => EditThen(false)) { text = "Edit the order" };
            editThenButton = new Button(() => EditThen(true)) { text = "Edit what follows" };
            thenAtOrderButton = new Button(ThenAtOrder) { text = "At the order's place" };
            foreach (var b in new[] { editOrderButton, editThenButton, thenAtOrderButton }) { b.AddToClassList("mode-button"); row.Add(b); }
            thenBox.Add(row);
            thenText = new Label("");
            thenText.AddToClassList("panel-text");
            thenBox.Add(thenText);
            planExtras.Add(thenBox);
            RefreshThenChoices();
        }

        /// <summary>The follow-up's choices: every lever not of fate, in Core's order, by Core's (perhaps a pack's) names.</summary>
        void RefreshThenChoices()
        {
            if (thenLeverDropdown == null) return;
            thenKinds.Clear();
            thenKinds.AddRange(PlayerSystem.Defs.Where(d => d.Category != LeverCategory.Fate).OrderBy(d => (int)d.Kind).Select(d => d.Kind));
            thenLeverDropdown.choices = thenKinds.Select(k => PlayerSystem.Def(k).Name).ToList();
        }

        void ShowFateFields()
        {
            if (conditionDropdown == null) return;
            bool fate = plan.Kind == LeverKind.Prophecy || plan.Kind == LeverKind.Contingency;
            conditionDropdown.EnableInClassList("hidden", !fate || EditingThen);
            omenToggle.EnableInClassList("hidden", Edited.Kind != LeverKind.Omen);
            thenBox.EnableInClassList("hidden", plan.Kind != LeverKind.Contingency);
            editOrderButton.EnableInClassList("selected", !EditingThen);
            editThenButton.EnableInClassList("selected", EditingThen);
        }

        void ShowFateValues(World w)
        {
            int c = plan.Condition;
            conditionDropdown.SetValueWithoutNotify(c >= 1 && c <= ConditionNames.Length ? ConditionNames[c - 1] : "");
            omenToggle.SetValueWithoutNotify(Edited.Sign < 0);
            int i = plan.Then != null ? thenKinds.IndexOf(plan.Then.Kind) : -1;
            thenLeverDropdown.SetValueWithoutNotify(i >= 0 ? thenLeverDropdown.choices[i] : "");
        }

        // ---------- editing (the controls and the check both call these) ----------

        /// <summary>The follow-up's lever (not one of fate; false, and nothing changes, otherwise or when the plan is not
        /// a standing order). Its years and reach are kept within the lever's range.</summary>
        public bool SetThenLever(LeverKind kind)
        {
            if (plan.Kind != LeverKind.Contingency || plan.Then == null) return false;
            var d = PlayerSystem.Def(kind);
            if (d.Category == LeverCategory.Fate) return false;
            var t = plan.Then;
            t.Kind = kind;
            DropOtherEnd(t);
            t.Years = d.MaxYears == 0 ? 0 : Mathf.Clamp(t.Years, 1, d.MaxYears);
            t.Radius = Mathf.Clamp(t.Radius, 0, d.MaxRadius);
            if (kind == LeverKind.Vision && t.Ambition == AmbitionKind.None) t.Ambition = VisionKinds[0];
            var w = app.World;
            if (d.Target == LeverTarget.Character && t.Character <= 0 && shownCharacter > 0) t.Character = shownCharacter;
            if (d.Target == LeverTarget.Polity && t.Polity <= 0 && w != null && SettlementInRange(w, t.Settlement)) t.Polity = w.Settlements[t.Settlement - 1].PolityId;
            FollowOrder(t);
            choicesKey = null; linkEnd = EndToGive(Edited);
            ShowPlanFields();
            RefreshPlan();
            return true;
        }

        /// <summary>Turn the editor's sliders, targets and extras over to the order's follow-up (true) or back to the order.</summary>
        public void EditThen(bool on)
        {
            editThen = on && plan.Kind == LeverKind.Contingency && plan.Then != null;
            choicesKey = null; linkEnd = EndToGive(Edited);
            ShowPlanFields();
            RefreshPlan();
        }

        /// <summary>The follow-up's target back to the order's place.</summary>
        public void ThenAtOrder()
        {
            thenOwnTarget = false;
            if (plan.Then != null) FollowOrder(plan.Then);
            RefreshPlan();
        }

        /// <summary>Until it is given its own, the follow-up is aimed where the order is: the order's settlement (a pass's
        /// first end), or that settlement's realm for a realm lever.</summary>
        void FollowOrder(InterventionPlan t)
        {
            if (thenOwnTarget || t == null) return;
            var w = app.World;
            var d = PlayerSystem.Def(t.Kind);
            switch (d.Target)
            {
                case LeverTarget.Settlement:
                case LeverTarget.Link: t.Settlement = plan.Settlement; break;
                case LeverTarget.Polity: t.Polity = w != null && SettlementInRange(w, plan.Settlement) ? w.Settlements[plan.Settlement - 1].PolityId : 0; break;
                case LeverTarget.Character: if (t.Character <= 0 && shownCharacter > 0) t.Character = shownCharacter; break;
            }
        }

        // ---------- shared text (the check uses these too) ----------

        /// <summary>What a prophecy foretells or an order waits on: FateLevers.What at the plan's place ("famine", "the
        /// fall of the ruler of ...", "that Osby would grow great"), or the condition's name with no place yet.</summary>
        public static string ConditionPhrase(World w, InterventionPlan p)
        {
            int c = p.Condition;
            if (c < 1 || c > ConditionNames.Length) return "nothing chosen";
            return SettlementInRange(w, p.Settlement) ? FateLevers.What(w, p.Settlement, c) : ConditionNames[c - 1];
        }

        /// <summary>A standing order's follow-up as the editor shows it: "What follows: drought on Velmor, strength 50%,
        /// 1 year; 12.0 prepaid, refunded if it never comes".</summary>
        public static string ThenLine(World w, InterventionPlan p)
        {
            var t = p.Then;
            if (t == null) return "What follows: nothing chosen yet.";
            var d = PlayerSystem.Def(t.Kind);
            var sb = new StringBuilder("What follows: ").Append(d.Name).Append(' ').Append(PlaceLine(w, t)).Append(", strength ").Append(Pct(t.Strength));
            if (d.MaxYears > 0) sb.Append(", ").Append(Plural(t.Years, "year", "years"));
            if (t.Radius > 0) sb.Append(", reach ").Append(t.Radius);
            sb.Append("; ").Append(F1(PlayerSystem.Cost(w, t))).Append(" prepaid, refunded if it never comes");
            return sb.ToString();
        }

        /// <summary>A fate lever's state in the interventions list (Intervention.Fate.cs), "" for other levers:
        /// "; seer Aldo Venn; waiting" (or "came true", "did not come true"; "a nameless seer"), "; 3 misfortunes,
        /// 1 death", "; waiting, 12.0 held for what follows" (or "fired", "fired, but what follows could not be done",
        /// "lapsed, refunded").</summary>
        public static string FateLine(World w, Intervention iv)
        {
            switch (iv.Plan.Kind)
            {
                case LeverKind.Prophecy:
                    return "; " + (CharacterInRange(w, iv.Seer) ? "seer " + Names.Character(w, iv.Seer) : "a nameless seer") + "; "
                        + (iv.Outcome == 0 ? "waiting" : iv.Outcome > 0 ? "came true" : "did not come true");
                case LeverKind.Curse:
                    return "; " + Plural(iv.Misfortunes, "misfortune", "misfortunes") + ", " + Plural(iv.CurseDeaths, "death", "deaths");
                case LeverKind.Contingency:
                    if (iv.Outcome == 0) return "; waiting, " + F1(iv.Reserved) + " held for what follows";
                    if (iv.Outcome > 0) return iv.OutcomeEvent != 0 ? "; fired" : "; fired, but what follows could not be done (refunded)";
                    return "; lapsed, refunded";
            }
            return "";
        }
    }
}
