using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Viewer;
using UnityEngine;

namespace CivSim.Editor
{
    /// <summary>
    /// The viewer check's M19 pass: the How to play guide (ViewerUIGuide.cs). Every page opens, is selected in the page
    /// list and has text with no unfilled placeholders; the Levers page has one entry per lever in Core's table
    /// (PlayerSystem.Defs) in category order, each with Core's name and description, its target, its span, its cost at
    /// half strength as PlayerSystem.Cost gives it, and its hand-written hint; a lever with no hint still gets its
    /// generated entry; the influence, storyteller and scenario pages carry SimParams' numbers and every scenario;
    /// ShowLeverHelp opens the Levers page marked at that lever (and only it), as does the "?" beside the Player tab's
    /// lever title; the page list moves between pages; Esc and Close hide the guide (Esc does nothing when it is hidden;
    /// ? opens and closes it, but not while typing); the first-time tip shows on a world with no interventions, is
    /// dismissed by its button and stays dismissed, also on a freshly bound UI, and opening the guide dismisses it;
    /// none of it changes the state hash. PlayerPrefs' tip key is put back as it was.
    /// </summary>
    public static partial class ViewerCheck
    {
        static void CheckGuide(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            var p = w.Params;
            ulong hash = w.StateHash();
            bool hadKey = PlayerPrefs.HasKey(ViewerUI.GuideTipKey);
            int keyWas = PlayerPrefs.GetInt(ViewerUI.GuideTipKey, 0);
            try
            {
                Check(!ui.GuideShown, "guide: hidden until asked for");
                Check(ui.GuidePages.SequenceEqual(ViewerUI.GuidePageIds) && ui.GuidePages.Count == 8 && ui.GuideNavTexts.SequenceEqual(ViewerUI.GuidePageTitles),
                    "guide: 8 pages listed (" + string.Join(", ", ui.GuideNavTexts) + ")");

                // Every page opens with text.
                var bad = new List<string>();
                for (int i = 0; i < ui.GuidePages.Count; i++)
                {
                    string id = ui.GuidePages[i];
                    ui.ShowGuide(id);
                    string text = ui.GuidePageText;
                    int words = text.Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
                    if (!ui.GuideShown || ui.GuidePage != id || !text.StartsWith(ViewerUI.GuidePageTitles[i] + "\n", StringComparison.Ordinal) || words < 40
                        || text.Contains("{") || text.Contains("NaN") || text.Contains("LeverKind") || text.Contains("Scenario" + "Target"))
                        bad.Add(id + " (" + words + " words)");
                }
                Check(bad.Count == 0, "guide: every page opens, is the one shown and has text (" + (bad.Count == 0 ? "all " + ui.GuidePages.Count : "bad: " + string.Join(", ", bad)) + ")");

                // The page list moves between pages; ShowGuide() reopens the last page; an unknown id falls back to it.
                ui.ClickGuideNav(1);
                Check(ui.GuidePage == "map" && ui.GuidePageText.Contains("Realms: which realm") && ui.GuidePageText.IndexOf("the town you selected", StringComparison.OrdinalIgnoreCase) >= 0, "guide: the page list opens Reading the map");
                ui.HideGuide(); ui.ShowGuide();
                Check(ui.GuideShown && ui.GuidePage == "map", "guide: ShowGuide() reopens the page last shown");
                ui.ShowGuide("no such page");
                Check(ui.GuideShown && ui.GuidePage == "map", "guide: an unknown page id keeps the page last shown");

                // Numbers from SimParams.
                ui.ShowGuide("influence");
                string inf = ui.GuidePageText;
                Check(inf.Contains("start with " + p.PlayerInfluenceStart.ToString("0", CultureInfo.InvariantCulture)) && inf.Contains("gain " + p.PlayerInfluenceRate.ToString("0", CultureInfo.InvariantCulture) + " more each spring")
                    && inf.Contains("up to " + p.PlayerInfluenceMax.ToString("0", CultureInfo.InvariantCulture)) && inf.Contains((1 + p.PlayerBlatant).ToString("0.#", CultureInfo.InvariantCulture) + " times"),
                    "guide: the Influence page gives the start, refill, most and blatancy from SimParams");
                ui.ShowGuide("storyteller");
                string st = ui.GuidePageText;
                Check(Enum.GetNames(typeof(StorytellerMode)).All(m => st.Contains("\u2022  " + m + ":")), "guide: the storyteller page names all four modes");
                ui.ShowGuide("scenarios");
                string sc = ui.GuidePageText;
                var missing = Scenarios.All.Where(d => !sc.Contains(d.Name + " (" + Scenarios.Years(p, d.Id) + " years): " + ViewerUI.ScenarioWords(d))).Select(d => d.Id).ToList();
                Check(missing.Count == 0 && sc.Contains("out of " + (p.ScenarioGoalPoints + p.ScenarioThriftPoints).ToString("0", CultureInfo.InvariantCulture)),
                    "guide: the Scenarios page has one line per scenario (" + Scenarios.All.Length + ") with its span, and the score's total" + (missing.Count > 0 ? "; missing " + string.Join(", ", missing) : ""));

                // The Levers page, from Core's table.
                ui.ShowGuide("levers");
                var kinds = ui.GuideLeverKinds;
                var expected = PlayerSystem.Defs.OrderBy(d => (int)d.Category).Select(d => d.Kind).ToList(); // OrderBy is stable: Core's order within a category
                Check(kinds.SequenceEqual(expected), "guide: the Levers page has one entry per lever in Core's table (" + kinds.Count + " of " + PlayerSystem.Defs.Length + "), by category");
                var wrong = new List<string>();
                foreach (var d in PlayerSystem.Defs)
                {
                    string t = ui.GuideLeverText(d.Kind);
                    var halfPlan = new InterventionPlan { Kind = d.Kind, Strength = 0.5, Years = d.MaxYears == 0 ? 0 : 1, Radius = 0 };
                    string cost = PlayerSystem.Cost(w, halfPlan).ToString("#,0.0", CultureInfo.InvariantCulture);
                    ViewerUI.LeverHints.TryGetValue(d.Kind, out var hint);
                    bool good = t != null && t.StartsWith(char.ToUpperInvariant(d.Name[0]) + d.Name.Substring(1) + "\n", StringComparison.Ordinal)
                        && t.IndexOf(d.Description, StringComparison.OrdinalIgnoreCase) >= 0
                        && t.Contains("Aim at " + ViewerUI.LeverAim(d))
                        && t.Contains("Costs about " + cost + " (base ")
                        && t.Contains(d.MaxYears > 0 ? "Lasts up to " + d.MaxYears : "Happens at once")
                        && (d.MaxRadius == 0 || t.Contains("Reach: up to " + d.MaxRadius))
                        && hint != null && t.Contains("Good for " + hint.GoodFor) && (hint.Aim == null || t.Contains(hint.Aim));
                    if (!good) wrong.Add(d.Kind.ToString());
                }
                Check(wrong.Count == 0, "guide: every lever's entry has Core's name and description, its target, span, reach, cost at half strength (PlayerSystem.Cost) and its hint" + (wrong.Count > 0 ? "; wrong: " + string.Join(", ", wrong) : ""));
                var noHint = PlayerSystem.Defs.Where(d => !ViewerUI.LeverHints.ContainsKey(d.Kind)).Select(d => d.Kind.ToString()).ToList();
                Check(noHint.Count == 0, "guide: every built-in lever has a hand-written hint" + (noHint.Count > 0 ? "; none for " + string.Join(", ", noHint) : ""));
                var bare = ViewerUI.LeverEntryText(PlayerSystem.Def(LeverKind.Drought), p, null);
                Check(bare.IndexOf(PlayerSystem.Def(LeverKind.Drought).Description, StringComparison.OrdinalIgnoreCase) >= 0 && bare.Contains("Costs about") && !bare.Contains("Good for"),
                    "guide: a lever with no hint still gets its generated entry: " + bare.Replace("\n", " | "));

                // ShowLeverHelp: the Levers page, marked at that lever only.
                var off = new List<string>();
                foreach (var d in PlayerSystem.Defs)
                {
                    ui.HideGuide();
                    ui.ShowLeverHelp(d.Kind);
                    var marked = ui.GuideMarkedLevers.ToList();
                    if (!ui.GuideShown || ui.GuidePage != "levers" || ui.GuideFocusedLever != d.Kind || marked.Count != 1 || marked[0] != d.Kind) off.Add(d.Kind.ToString());
                }
                Check(off.Count == 0, "guide: ShowLeverHelp opens the Levers page at each of the " + PlayerSystem.Defs.Length + " levers, and marks only it" + (off.Count > 0 ? "; wrong: " + string.Join(", ", off) : ""));
                ui.ShowGuide("about");
                Check(ui.GuideFocusedLever == null && !ui.GuideMarkedLevers.Any(), "guide: another page clears the lever mark");

                // The "?" beside the Player tab's lever title.
                ui.HideGuide();
                ui.SelectTab(ViewerUI.Tab.Player);
                ui.SelectLever(LeverKind.Plague);
                Check(ui.LeverHelpButtonBesidePlanTitle && ui.PlanTitleText.Contains(PlayerSystem.Def(LeverKind.Plague).Name), "guide: a ? button sits beside the plan's lever title ('" + ui.PlanTitleText + "')");
                ui.ClickLeverHelp();
                Check(ui.GuideShown && ui.GuidePage == "levers" && ui.GuideFocusedLever == LeverKind.Plague, "guide: the ? beside the lever opens the selected lever's entry (plague)");
                ui.HideGuide();
                ui.SelectLever(LeverKind.Curse);
                ui.ClickLeverHelp();
                Check(ui.GuideFocusedLever == LeverKind.Curse, "guide: ... and follows the selected lever (a curse)");
                ui.SelectLever(LeverKind.Drought);

                // Esc, Close and ?.
                bool used = ui.GuideKey(KeyCode.Escape, '\0');
                Check(used && !ui.GuideShown && ui.GuideFocusedLever == null, "guide: Esc hides it");
                Check(!ui.GuideKey(KeyCode.Escape, '\0') && !ui.GuideShown, "guide: Esc does nothing for the guide when it is hidden (the menu may use it)");
                ui.ShowGuide("time");
                ui.ClickGuideClose();
                Check(!ui.GuideShown, "guide: Close hides it");
                Check(ui.GuideKey(KeyCode.None, '?') && ui.GuideShown && ui.GuidePage == "time", "guide: ? opens it (at the page last shown)");
                Check(ui.GuideKey(KeyCode.None, '?') && !ui.GuideShown, "guide: ? again closes it");
                Check(!ui.GuideKey(KeyCode.None, '?', typing: true) && !ui.GuideShown, "guide: ? typed into a field is left alone");
                Check(!ui.GuideKey(KeyCode.Space, ' ') && !ui.GuideShown, "guide: other keys are left alone");

                // The first-time tip.
                PlayerPrefs.DeleteKey(ViewerUI.GuideTipKey);
                ui.SelectTab(ViewerUI.Tab.Player);
                ui.RefreshGuideTip();
                Check(w.Player.Interventions.Count == 0 && ui.GuideTipShown && ui.GuideTipLabelText == ViewerUI.GuideTipText, "guide: the tip shows on a world with no interventions: '" + ui.GuideTipLabelText + "'");
                ui.DismissGuideTip();
                Check(!ui.GuideTipShown && ViewerUI.GuideTipDismissed, "guide: Dismiss hides the tip and remembers it");
                ui.RefreshGuideTip();
                Check(!ui.GuideTipShown, "guide: the tip stays dismissed");
                var ui2 = app.BindUI(app.Document.visualTreeAsset.CloneTree());
                ui2.SelectTab(ViewerUI.Tab.Player);
                ui2.RefreshGuideTip();
                Check(!ui2.GuideTipShown, "guide: the tip stays dismissed on a fresh UI (a new session)");
                PlayerPrefs.DeleteKey(ViewerUI.GuideTipKey);
                ui2.RefreshGuideTip();
                bool shownAgain = ui2.GuideTipShown;
                ui2.ShowGuide();
                Check(shownAgain && !ui2.GuideTipShown && ViewerUI.GuideTipDismissed, "guide: opening the guide also dismisses the tip");
                ui2.HideGuide();
                app.BindUI(app.Document.visualTreeAsset.CloneTree()); // leave the app with a fresh UI, as after BindUI

                Check(w.StateHash() == hash, "guide: none of it changes the state hash (" + hash.ToString("x16") + ")");
            }
            finally
            {
                if (hadKey) PlayerPrefs.SetInt(ViewerUI.GuideTipKey, keyWas); else PlayerPrefs.DeleteKey(ViewerUI.GuideTipKey);
                PlayerPrefs.Save();
            }
        }
    }
}
