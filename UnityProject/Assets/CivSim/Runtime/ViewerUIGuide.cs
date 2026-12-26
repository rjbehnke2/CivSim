using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>
    /// The "How to play" guide (M19), an overlay built in code over the viewer: a page list on the left, the page on the
    /// right, Close (Esc closes it too; ? opens and closes it). Pages: what Kleio is, reading the map, time, influence,
    /// levers, the storyteller, scenarios, saving. Numbers come from SimParams (the world's, else the defaults) and the
    /// lever and scenario pages are generated from Core's tables (PlayerSystem.Defs, Scenarios.All), so they follow a
    /// data pack; each lever's hand-written "good for" line and aiming note live in LeverHints, keyed by LeverKind, and a
    /// lever without one still gets its generated entry. ShowLeverHelp opens the Levers page at one lever; a "?" button
    /// beside Your hand's lever title does that for the selected lever. A one-line tip at the top of Your hand
    /// ("New here? ...") shows while the world has no interventions until it is dismissed (or the guide is opened);
    /// the dismissal is kept in PlayerPrefs (GuideTipKey).
    /// Hook: InitGuide() at the end of the constructor (after InitPlayer). Everything else builds lazily.
    /// </summary>
    public sealed partial class ViewerUI
    {
        public const string GuideTipKey = "kleio.guide.tipDismissed";
        public const string GuideTipText = "New here? Press ? or open How to play.";
        /// <summary>The guide's pages: ids (ShowGuide's argument) and titles, in order.</summary>
        public static readonly string[] GuidePageIds = { "about", "map", "time", "influence", "levers", "storyteller", "scenarios", "saving" };
        public static readonly string[] GuidePageTitles = { "What Kleio is", "Reading the map", "Time", "Influence", "Levers", "The storyteller", "Scenarios", "Saving" };

        /// <summary>A lever's hand-written help: what it is good for, and (optional) how to set its own choices.</summary>
        public sealed class GuideHint
        {
            public string GoodFor, Aim;
            public GuideHint(string goodFor, string aim = null) { GoodFor = goodFor; Aim = aim; }
        }

        /// <summary>Hand-written per lever, from what it does in Core (Levers, PeopleLevers, RealmLevers, FateLevers).</summary>
        public static readonly IReadOnlyDictionary<LeverKind, GuideHint> LeverHints = new Dictionary<LeverKind, GuideHint>
        {
            { LeverKind.Drought, new GuideHint("weakening a town or a whole area. Poor harvests bring hunger, famine and unrest, often a season or two later.") },
            { LeverKind.Bounty, new GuideHint("feeding a hungry land and helping a town grow. Rich harvests fill the stores.") },
            { LeverKind.HarshWinter, new GuideHint("a sharp, short blow: the old and the young die, and the harvest suffers too.") },
            { LeverKind.Flood, new GuideHint("a sudden blow to a town's food stores and goods. The silt it leaves also enriches the soil.") },
            { LeverKind.Plague, new GuideHint("thinning a strong town or realm. With reach it breaks out in the towns around it too, a season later for each link.") },
            { LeverKind.EasePlague, new GuideHint("saving a town when sickness strikes. It lasts up to a few years, so you can set it before a plague arrives.") },
            { LeverKind.RevealDeposit, new GuideHint("giving a town something to mine and trade. Metals feed trade and some techniques.", "Pick the resource in Commodity, or let the land decide.") },
            { LeverKind.ExhaustDeposit, new GuideHint("cutting off a town's trade wealth, or a realm's supply of a metal.", "Pick the resource in Commodity, or let the land decide.") },
            { LeverKind.EnrichSoil, new GuideHint("reviving worn-out fields so harvests recover. The Soil map view shows where the land is tired.") },
            { LeverKind.ExhaustSoil, new GuideHint("slowly weakening a town's harvests; quieter than a drought.") },
            { LeverKind.OpenPass, new GuideHint("joining two nearby towns that have no way between them. Trade, people and ideas can then travel it. The towns must be close.") },
            { LeverKind.ClosePass, new GuideHint("cutting a trade road for a while. No trade or caravans cross it, though people and unrest still do.") },
            { LeverKind.Vision, new GuideHint("giving a notable a life's goal, which they then act on. Power is not for rulers; faith needs a belief; revenge needs a grudge.", "Pick the dream in Ambition.") },
            { LeverKind.Whisper, new GuideHint("turning a notable against a realm or a person. A grudge can grow into plots, feuds or revolt.", "Choose a realm or a person in Against a, then whom.") },
            { LeverKind.Inspire, new GuideHint("spreading a belief: the notable takes it up and preaches it at home. Or they found a new faith.", "Pick an idea in Idea, or a new one.") },
            { LeverKind.Raise, new GuideHint("bringing a new face out of the crowd: an ordinary person rises to notice, restless and ambitious.") },
            { LeverKind.RulerDeath, new GuideHint("ending a reign. The realm loses standing, and the succession may bring a dispute.") },
            { LeverKind.Mutiny, new GuideHint("swinging a war: the soldiers kill their general, the war turns against that side, and the realm loses standing.") },
            { LeverKind.Provoke, new GuideHint("pushing two neighbouring realms toward war. War becomes likely, not certain; a strong incident can even break a truce.") },
            { LeverKind.Omen, new GuideHint("steadying a realm and calming its people with a good omen, or shaking it with an ill one, which can stir up a coup.", "Tick Ill omen for doom instead of favour.") },
            { LeverKind.Prophecy, new GuideHint("spreading a faith. If what the seer foretells comes about, people take up the faith; if not, some fall away. Make it come true with another lever: foretell a famine, then send a drought.", "Choose what is foretold in Comes about.") },
            { LeverKind.Curse, new GuideHint("breaking a house: its members lose standing, their ventures fail, and some die of it.") },
            { LeverKind.Contingency, new GuideHint("acting while you watch: a lever that fires by itself when something comes about. Its cost is held in advance and given back if it never fires.", "Choose the condition in Comes about and the lever in Then; press Edit what follows to aim it.") },
        };

        VisualElement guideOverlay, guideNav, guideTip;
        ScrollView guideScroll;
        Label guideTipLabel;
        Button guideCloseButton, leverHelpButton;
        readonly List<Button> guideNavButtons = new List<Button>();
        readonly Dictionary<LeverKind, VisualElement> guideLeverEntries = new Dictionary<LeverKind, VisualElement>();
        readonly Dictionary<LeverKind, string> guideLeverTexts = new Dictionary<LeverKind, string>();
        readonly List<LeverKind> guideLeverOrder = new List<LeverKind>();
        string guidePage;
        LeverKind? guideFocus;
        VisualElement guideKeyHost;
        int guideClosedFrame = -1;
        bool guideCapture; // a capture run: the tip's dismissal is not written to PlayerPrefs

        // ---------- what the flow and the check use ----------

        public bool GuideShown { get { return guideOverlay != null && !guideOverlay.ClassListContains("hidden"); } }
        public IReadOnlyList<string> GuidePages { get { return GuidePageIds; } }
        /// <summary>The page shown (or last shown), or null.</summary>
        public string GuidePage { get { return guidePage; } }
        /// <summary>Every label's text on the page shown, one per line.</summary>
        public string GuidePageText { get { return guideScroll == null ? "" : string.Join("\n", guideScroll.contentContainer.Query<Label>().ToList().Select(l => l.text)); } }
        public IReadOnlyList<string> GuideNavTexts { get { return guideNavButtons.Select(b => b.text).ToList(); } }
        /// <summary>The levers with an entry on the Levers page (while it is shown), in page order.</summary>
        public IReadOnlyList<LeverKind> GuideLeverKinds { get { return guideLeverOrder; } }
        public string GuideLeverText(LeverKind k) { return guideLeverTexts.TryGetValue(k, out var t) ? t : null; }
        /// <summary>The lever ShowLeverHelp opened the page at (marked and scrolled to), or null.</summary>
        public LeverKind? GuideFocusedLever { get { return guideFocus; } }
        /// <summary>The levers whose entries carry the focus mark (exactly the focused one).</summary>
        public IEnumerable<LeverKind> GuideMarkedLevers { get { foreach (var kv in guideLeverEntries) if (kv.Value.ClassListContains("guide-focus")) yield return kv.Key; } }
        /// <summary>True in the frame the guide was closed (an Esc handler polled after the guide's own can skip that Esc).</summary>
        public bool GuideClosedThisFrame { get { return guideClosedFrame == Time.frameCount; } }
        public bool GuideTipShown { get { return guideTip != null && !guideTip.ClassListContains("hidden"); } }
        public string GuideTipLabelText { get { return guideTipLabel != null ? guideTipLabel.text : ""; } }
        public static bool GuideTipDismissed { get { return PlayerPrefs.GetInt(GuideTipKey, 0) == 1; } }
        /// <summary>The "?" beside Your hand's lever title (null before InitGuide), and whether it sits beside that title.</summary>
        public bool LeverHelpButtonBesidePlanTitle { get { return leverHelpButton != null && leverHelpButton.parent != null && leverHelpButton.parent == planTitle.parent; } }

        // ---------- building ----------

        /// <summary>Called once from the constructor: the overlay, the "?" beside the lever title, the tip and the keys.</summary>
        void InitGuide()
        {
            EnsureGuide();
            // "?" beside the plan's lever title: the title moves into a row with the button.
            if (planTitle != null && leverHelpButton == null)
            {
                var parent = planTitle.parent;
                int at = parent.IndexOf(planTitle);
                var row = new VisualElement();
                row.AddToClassList("guide-plan-row");
                parent.Insert(at, row);
                row.Add(planTitle);
                leverHelpButton = new Button(ClickLeverHelp) { text = "?", tooltip = "What does this lever do?" };
                leverHelpButton.AddToClassList("guide-help-button");
                row.Add(leverHelpButton);
            }
            // The first-time tip, at the top of Your hand.
            if (playerTab != null && guideTip == null)
            {
                guideTip = new VisualElement();
                guideTip.AddToClassList("guide-tip");
                guideTipLabel = new Label(GuideTipText);
                guideTipLabel.AddToClassList("guide-tip-text");
                var open = new Button(() => ShowGuide()) { text = "How to play" };
                var dismiss = new Button(DismissGuideTip) { text = "Dismiss" };
                foreach (var b in new[] { open, dismiss }) { b.AddToClassList("small-button"); b.AddToClassList("guide-tip-button"); }
                guideTip.Add(guideTipLabel); guideTip.Add(open); guideTip.Add(dismiss);
                playerTab.Insert(0, guideTip);
                playerTabButton.clicked += RefreshGuideTip;
                actButton.clicked += RefreshGuideTip;
            }
            RefreshGuideTip();
            // Keys: on the panel's root, trickling down, so they arrive whatever has focus (or none does).
            root.RegisterCallback<AttachToPanelEvent>(_ => HookGuideKeys());
            HookGuideKeys();
            if (Application.isPlaying && !Application.isEditor && app != null)
            {
                string shot = GuideArg("-kleioGuideCapture");
                if (shot != null) { guideCapture = true; app.StartCoroutine(GuideCaptureAndQuit(shot)); }
            }
        }

        void EnsureGuide()
        {
            if (guideOverlay != null) return;
            // Over everything in the root (the viewer and any menu), carrying viewer-root so the viewer's styles apply.
            guideOverlay = new VisualElement { name = "guideOverlay" };
            guideOverlay.AddToClassList("viewer-root");
            guideOverlay.AddToClassList("guide-overlay");
            guideOverlay.AddToClassList("hidden");
            // A click on the dimmed backdrop (not the panel) closes the guide.
            guideOverlay.RegisterCallback<PointerDownEvent>(e => { if (e.target == guideOverlay) { HideGuide(); e.StopPropagation(); } });
            var panel = new VisualElement();
            panel.AddToClassList("guide-panel");
            var header = new VisualElement();
            header.AddToClassList("guide-header");
            var title = new Label("How to play Kleio");
            title.AddToClassList("guide-title");
            var hint = new Label("Esc or ? closes this");
            hint.AddToClassList("panel-hint");
            hint.AddToClassList("guide-header-hint");
            guideCloseButton = new Button(HideGuide) { text = "Close" };
            guideCloseButton.AddToClassList("bar-button");
            header.Add(title); header.Add(hint); header.Add(guideCloseButton);
            var body = new VisualElement();
            body.AddToClassList("guide-body");
            guideNav = new VisualElement();
            guideNav.AddToClassList("guide-nav");
            for (int i = 0; i < GuidePageIds.Length; i++)
            {
                string id = GuidePageIds[i];
                var b = new Button(() => ShowGuide(id)) { text = GuidePageTitles[i] };
                b.AddToClassList("guide-nav-button");
                guideNav.Add(b);
                guideNavButtons.Add(b);
            }
            guideScroll = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            guideScroll.AddToClassList("guide-scroll");
            body.Add(guideNav); body.Add(guideScroll);
            panel.Add(header); panel.Add(body);
            guideOverlay.Add(panel);
            root.Add(guideOverlay);
        }

        void HookGuideKeys()
        {
            var tree = root.panel != null ? root.panel.visualTree : null;
            if (tree == null || tree == guideKeyHost) return;
            if (guideKeyHost != null) guideKeyHost.UnregisterCallback<KeyDownEvent>(OnGuideKeyDown, TrickleDown.TrickleDown);
            guideKeyHost = tree;
            tree.RegisterCallback<KeyDownEvent>(OnGuideKeyDown, TrickleDown.TrickleDown);
        }

        void OnGuideKeyDown(KeyDownEvent e)
        {
            var ve = e.target as VisualElement;
            bool typing = ve != null && (ve is TextField || ve.GetFirstAncestorOfType<TextField>() != null);
            if (e.modifiers == EventModifiers.None && SoundKey(e.keyCode, typing)) return;
            if (GuideKey(e.keyCode, e.character, typing)) e.StopImmediatePropagation();
        }

        /// <summary>A key for the guide: Esc closes it (when shown), ? opens or closes it (not while typing in a field).
        /// True if the guide used the key.</summary>
        public bool GuideKey(KeyCode key, char character, bool typing = false)
        {
            if (key == KeyCode.Escape && GuideShown) { HideGuide(); return true; }
            if (character == '?' && !typing) { if (GuideShown) HideGuide(); else ShowGuide(); return true; }
            return false;
        }

        // ---------- showing ----------

        /// <summary>Open the guide at a page (an id of GuidePages; null or unknown: the page last shown, else the first).</summary>
        public void ShowGuide(string page = null)
        {
            EnsureGuide();
            if (page == null || Array.IndexOf(GuidePageIds, page) < 0) page = guidePage ?? GuidePageIds[0];
            guideFocus = null;
            BuildGuidePage(page);
            guideOverlay.RemoveFromClassList("hidden");
            guideOverlay.BringToFront();
            guideScroll.scrollOffset = Vector2.zero;
            if (guideTip != null && !GuideTipDismissed) DismissGuideTip(); // they found the guide
        }

        public void HideGuide()
        {
            if (guideOverlay == null) return;
            if (GuideShown) guideClosedFrame = Time.frameCount;
            guideOverlay.AddToClassList("hidden");
            guideFocus = null;
            foreach (var e in guideLeverEntries.Values) e.RemoveFromClassList("guide-focus");
        }

        /// <summary>Open the guide at one lever's entry on the Levers page, marked and scrolled to.</summary>
        public void ShowLeverHelp(LeverKind kind)
        {
            ShowGuide("levers");
            if (!guideLeverEntries.TryGetValue(kind, out var entry)) return;
            guideFocus = kind;
            entry.AddToClassList("guide-focus");
            // The page was just built: scroll once it is laid out.
            guideScroll.schedule.Execute(() => { if (guideFocus == kind) guideScroll.scrollOffset = new Vector2(0, Mathf.Max(0, entry.layout.y - 6)); }).StartingIn(30);
        }

        /// <summary>The "?" beside the lever title: help for the lever being planned.</summary>
        public void ClickLeverHelp() { ShowLeverHelp(plan.Kind); }
        public void ClickGuideClose() { HideGuide(); }
        public void ClickGuideNav(int i) { if (i >= 0 && i < GuidePageIds.Length) ShowGuide(GuidePageIds[i]); }

        /// <summary>Show the tip if it was never dismissed and the world has no interventions yet; hide it otherwise.</summary>
        public void RefreshGuideTip()
        {
            if (guideTip == null) return;
            var w = app != null ? app.World : null;
            bool show = !GuideTipDismissed && (w == null || w.Player.Interventions.Count == 0);
            guideTip.EnableInClassList("hidden", !show);
        }

        public void DismissGuideTip()
        {
            if (!guideCapture) { PlayerPrefs.SetInt(GuideTipKey, 1); PlayerPrefs.Save(); }
            if (guideTip != null) guideTip.AddToClassList("hidden");
        }

        // ---------- the pages ----------

        void BuildGuidePage(string page)
        {
            guidePage = page;
            int idx = Array.IndexOf(GuidePageIds, page);
            for (int i = 0; i < guideNavButtons.Count; i++) guideNavButtons[i].EnableInClassList("selected", i == idx);
            guideScroll.Clear();
            guideLeverEntries.Clear(); guideLeverTexts.Clear(); guideLeverOrder.Clear();
            var p = app != null && app.World != null ? app.World.Params : new SimParams();
            GuideLabel(GuidePageTitles[idx], "guide-page-title");
            if (page == "levers") { BuildLeverPage(p); return; }
            foreach (var line in GuidePageLines(page, p))
            {
                if (line.StartsWith("## ", StringComparison.Ordinal)) GuideLabel(line.Substring(3), "guide-group");
                else if (line.StartsWith("- ", StringComparison.Ordinal)) GuideLabel("\u2022  " + line.Substring(2), "guide-item");
                else GuideLabel(line, "guide-p");
            }
        }

        Label GuideLabel(string text, string cls)
        {
            var l = new Label(text);
            l.AddToClassList(cls);
            guideScroll.Add(l);
            return l;
        }

        void BuildLeverPage(SimParams p)
        {
            foreach (var line in LeverPageIntro()) GuideLabel(line, "guide-p");
            for (int c = 0; c < CategoryNames.Length; c++)
            {
                var head = GuideLabel(CategoryNames[c], "guide-group");
                head.style.color = MapView.CategoryColors[c];
                foreach (var d in PlayerSystem.Defs)
                {
                    if ((int)d.Category != c) continue;
                    LeverHints.TryGetValue(d.Kind, out var hint);
                    var entry = new VisualElement();
                    entry.AddToClassList("guide-lever");
                    entry.style.borderLeftColor = MapView.CategoryColors[c];
                    var name = new Label(LeverTitle(d));
                    name.AddToClassList("guide-lever-name");
                    var text = new Label(LeverEntryText(d, p, hint));
                    text.AddToClassList("guide-lever-text");
                    entry.Add(name); entry.Add(text);
                    guideScroll.Add(entry);
                    guideLeverEntries[d.Kind] = entry;
                    guideLeverTexts[d.Kind] = name.text + "\n" + text.text;
                    guideLeverOrder.Add(d.Kind);
                }
            }
        }

        public static string[] LeverPageIntro()
        {
            return new[]
            {
                "A lever is one way to nudge the world. To pull one: open Your hand, click a lever in the list, aim it, set its strength (and its years or reach, where it has them), read the cost and the forecast, then press Act.",
                "The ? beside the lever's name in Your hand opens its entry here. Costs below are for half strength, one year and no reach. The more natural a lever looks, the cheaper it is.",
            };
        }

        public static string LeverTitle(LeverDef d) { return Cap(d.Name); }

        /// <summary>A lever's entry from its definition: what it does, what it is aimed at and how, how long it lasts, its
        /// cost at half strength (one year, no reach), and the hand-written "good for" line when there is one.</summary>
        public static string LeverEntryText(LeverDef d, SimParams p, GuideHint hint)
        {
            var sb = new StringBuilder();
            sb.Append(Cap(d.Description)).Append('.');
            sb.Append("\nAim at ").Append(LeverAim(d));
            if (d.MaxRadius > 0) sb.Append(" Reach: up to ").Append(d.MaxRadius).Append(d.MaxRadius == 1 ? " link" : " links").Append(" around it.");
            if (hint != null && !string.IsNullOrEmpty(hint.Aim)) sb.Append(' ').Append(hint.Aim);
            sb.Append('\n').Append(d.MaxYears > 0 ? "Lasts up to " + d.MaxYears + (d.MaxYears == 1 ? " year" : " years") + "." : "Happens at once.");
            sb.Append(" Costs about ").Append(F1(LeverHalfCost(d, p))).Append(" (base ").Append(d.BaseCost.ToString("0.#", Inv)).Append(", subtlety ").Append(Pct(d.Subtlety)).Append(").");
            if (hint != null && !string.IsNullOrEmpty(hint.GoodFor)) sb.Append("\nGood for ").Append(hint.GoodFor);
            return sb.ToString();
        }

        /// <summary>PlayerSystem.Cost's formula at strength 0.5, one year (or instant) and reach 0.</summary>
        public static double LeverHalfCost(LeverDef d, SimParams p) { return d.BaseCost * (1 + p.PlayerBlatant * (1 - d.Subtlety)); }

        /// <summary>What a lever is aimed at and how to aim it in the viewer.</summary>
        public static string LeverAim(LeverDef d)
        {
            if (d.Kind == LeverKind.Mutiny) return "a general leading an army in a war: open them from the War heading on a town's card or the Wars page.";
            if (d.Kind == LeverKind.Provoke) return "two neighbouring realms: with Your hand open, click a town of one on the map, then a town of the other.";
            if (d.Kind == LeverKind.Raise) return "a town: click it on the map. Someone ordinary there rises.";
            switch (d.Target)
            {
                case LeverTarget.Settlement: return "a town: click it on the map.";
                case LeverTarget.Link: return "two towns: with Your hand open, click one on the map, then the other.";
                case LeverTarget.Character: return "a notable: open them from a town's card, the search box or the People page.";
                case LeverTarget.Polity: return "a realm: click any of its towns on the map.";
                case LeverTarget.House: return "a house: open one of its members.";
                default: return "its target.";
            }
        }

        /// <summary>The text of every page but Levers (its lines: "## " a heading, "- " a list item, else a paragraph).</summary>
        public static List<string> GuidePageLines(string page, SimParams p)
        {
            var l = new List<string>();
            switch (page)
            {
                case "about":
                    l.Add("Kleio is a world that runs itself. Towns grow and starve, faiths spread, realms rise and fall, and people scheme, trade and fight. All of it happens whether you act or not.");
                    l.Add("You are an unseen force. You cannot give orders or build anything. Instead you nudge the world: a dry year here, a whisper in someone's ear there. Each nudge costs influence, which comes back slowly.");
                    l.Add("Nobody in the world knows you exist. In the chronicle, what you do reads as weather, luck or fate. Tick Show your hand, at the top of the book, to see which events trace back to you.");
                    l.Add("Play a scenario, with a goal and a score, or play freely and watch what your nudges lead to. Press ? at any time to open this guide.");
                    break;
                case "map":
                    l.Add(Skins.Current.Say(SkinWords.GuideDots, "Each dot is a place where people can live. A bright dot is a town; a small dim dot is an empty site. The bigger the dot, the more people live there. The thin lines are the ways between places: people, trade, ideas and armies travel along them."));
                    l.Add(Skins.Current.Say(SkinWords.GuideViews, "The list on the left changes what the colours show:"));
                    l.Add(Skins.Current.Say(SkinWords.GuideWelfare, "- Welfare: green is a town doing fine, red a town in famine, yellow a town that rioted lately."));
                    l.Add(Skins.Current.Say(SkinWords.GuideFaiths, "- Faiths: each town's main belief; pale where none holds most people. Diamonds mark temples, gold stars holy sites, red lines rival temples."));
                    l.Add("- Learning: how many techniques each town knows.");
                    l.Add("- Soil: how rich the fields are. Worn land yields less.");
                    l.Add(Skins.Current.Say(SkinWords.GuideRealms, "- Realms: which realm each town belongs to; pale towns stand alone. Squares mark capitals, bright lines join a realm's towns."));
                    l.Add(Skins.Current.Say(SkinWords.GuideWars, "- Wars: realms at war stand out bright. Red rings mark attackers, blue rings defenders, red crosses the fronts."));
                    l.Add(Skins.Current.Say(SkinWords.GuideTrade, "- Trade: how much a town lives by trade. Thicker lines carry more; small dots under a town are its deposits of salt or metal."));
                    l.Add(Skins.Current.Say(SkinWords.GuideGoods, "- Goods: whether a town has the goods it wants: green is fine, red is short."));
                    l.Add("- People: the notables around their town, coloured by role, with lines for their ties.");
                    l.Add(Skins.Current.Say(SkinWords.GuideMarks, "Some marks show in every view. A white ring with four ticks is the town you selected. A small coloured square at a dot's lower left means one of your levers touches it. Yellow rings show where the plan you are making would reach (grey if it can't be done now). Teal rings mark a scenario's region. A dark red line with a bar across it is a closed pass."));
                    l.Add("Hover over a dot for a short summary. Click it to select it: its card opens on the right, with its people, its notables and a few ways to lend a hand; the headings below open to tell more. Click a notable to read about them.");
                    l.Add(Skins.Current.Say(SkinWords.GuideBook, "The book opens beside the list on the left. Its pages are Chronicle (everything that happens, newest first; click an event to ask Why?), Timeline, People, Realms, Faiths, Learning, Wars, Trade, Your hand (your influence, levers and scenario) and Charts. The timeline at the bottom marks the great events: point at a dot to read it, click it to ask why."));
                    l.Add(Skins.Current.Say(SkinWords.GuideSearch, "To find a person, town, realm or faith by name, type in the box at the top. To look through people, open the People page and pick a town, a role, or type part of a name. Choose \"Town selected on the map\" and the list follows the town you click."));
                    break;
                case "time":
                    l.Add(Skins.Current.Say(SkinWords.GuideSeasons, "The world moves in seasons: spring, summer, autumn and winter. Four seasons make a year. The date at the bottom shows the year and the season."));
                    l.Add(Skins.Current.Say(SkinWords.GuidePlay, "The round button starts and stops time. Step moves on by exactly one season, which is handy while paused."));
                    l.Add(Skins.Current.Say(SkinWords.GuideSpeed, "The slider sets how fast time runs, from 1 to 40 seasons a second. Tick As fast as it can to run as fast as your computer allows."));
                    l.Add("The harvest comes in " + SeasonNames[Math.Max(0, Math.Min(3, p.HarvestSeason))].ToLowerInvariant() + ", so a bad year shows up as hunger in the seasons after. Your influence refills each spring.");
                    l.Add("You can act at any moment, even while paused.");
                    l.Add(Skins.Current.Say(SkinWords.GuideRings, "When something happens, a ring spreads from the town: orange for hunger, pink for plague, red for war, violet for a new faith, yellow for unrest, green for a founding, pale blue for peace, gold for your own hand. The weightier ones also sound, from the side of the map they are on. The music darkens with war and famine. Settings, in the menu, sets the volumes, can still the rings and changes the skin (the look, the sounds and the music); M turns all sound off or on."));
                    break;
                case "influence":
                    l.Add("Influence is what you spend to nudge the world. You start with " + F0(p.PlayerInfluenceStart) + " and gain " + F0(p.PlayerInfluenceRate) + " more each spring, up to " + F0(p.PlayerInfluenceMax) + ". Influence you don't spend is kept, but it stops growing at " + F0(p.PlayerInfluenceMax) + ".");
                    l.Add("Each lever has a base cost. What you pay grows with:");
                    l.Add("- Strength: from half the base cost at the lowest strength to one and a half times it at full strength.");
                    l.Add("- Reach: each link of reach adds " + Pct(p.PlayerRadiusCost) + " of the cost.");
                    l.Add("- Years: a longer span costs more, but less than pulling the lever again each year.");
                    l.Add("- How plain it is: a lever that looks natural, like a dry year, is cheap. One that is plainly unnatural, like a vision, costs up to " + (1 + p.PlayerBlatant).ToString("0.#", Inv) + " times as much.");
                    l.Add("Your hand shows a plan's cost before you act, whether it can be done (and if not, why), and a forecast of what it is likely to do.");
                    l.Add("In a scenario, influence you leave unspent adds to your score: winning with a light hand scores higher.");
                    break;
                case "storyteller":
                    l.Add("The storyteller is an optional helper that pulls levers by itself, from its own pool of influence. It never spends yours. Choose its mode in Your hand, which also shows what it is thinking of doing.");
                    l.Add("- Off: only you act. This is how a world starts.");
                    l.Add("- Calm: softens crises. It eases plagues, brings good years where hunger looms and restores worn-out soil. It acts at most once every " + GuideYears(p.StorytellerYears[1]) + ".");
                    l.Add("- Drama: raises the stakes where tension is already rising: whispers between rivals, visions for the ambitious, a drought on a proud realm, border incidents between old enemies. At most once every " + GuideYears(p.StorytellerYears[2]) + ".");
                    l.Add("- Chaos: now and then pulls any lever at random, anywhere. At most once every " + GuideYears(p.StorytellerYears[3]) + ".");
                    l.Add("A scenario played with the storyteller on is marked as helped.");
                    break;
                case "scenarios":
                    l.Add("A scenario gives you a goal in this world. Pick one on the start screen or in Your hand's Scenario section. Free play has no goal: the world simply runs.");
                    l.Add("Each spring the game checks the goal. Progress, from 0 to 100%, says how well it would do if judged now. The score is out of " + F0(p.ScenarioGoalPoints + p.ScenarioThriftPoints) + ": up to " + F0(p.ScenarioGoalPoints) + " for progress, and up to " + F0(p.ScenarioThriftPoints) + " more for influence left unspent.");
                    l.Add("A goal you must keep (a faith, peace, a ruling house) is won when its time runs out with the goal still kept, and lost the moment it fails. A goal you must reach (one land, a great city) is won the moment you reach it, and lost if time runs out first.");
                    l.Add("When a scenario is won or lost, time stops and a banner says so; Play on lets time run again. The result is final. Some scenarios watch a region, a realm's towns, ringed in teal on the map.");
                    l.Add("## The scenarios");
                    foreach (var d in Scenarios.All) l.Add("- " + d.Name + " (" + Scenarios.Years(p, d.Id) + " years): " + ScenarioWords(d));
                    break;
                case "saving":
                    l.Add("Press Esc to open the menu, where you can save your game and load it again. Save adds a new entry, or replaces an earlier one; Load lists them all, newest first.");
                    l.Add("Each game also saves itself every " + ViewerApp.AutosaveYears + " years or so, and when you leave it. The autosaves of your last " + ViewerApp.AutosavesKept + " games are kept.");
                    l.Add("A save holds the world's seed and every choice you made. Loading replays them, so you get the same world back, exactly as you left it.");
                    l.Add("Your hand has a Saves section too. Load is quick; Load with history also rebuilds the charts from the very start, which takes longer. Rewind takes you back to an earlier year: what you do from there is a new branch of history.");
                    l.Add("Saves are kept in " + HomeShort(Application.persistentDataPath) + ".");
                    break;
            }
            return l;
        }

        static string F0(double v) { return v.ToString("0", Inv); }
        static string GuideYears(int n) { return n <= 1 ? "year" : n + " years"; }
        static string HomeShort(string path)
        {
            string home = Environment.GetEnvironmentVariable("HOME");
            return !string.IsNullOrEmpty(home) && path.StartsWith(home, StringComparison.Ordinal) ? "~" + path.Substring(home.Length) : path;
        }

        // ---------- screenshots (a player run with -kleioGuideCapture <file.png>) ----------

        static string GuideArg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        IEnumerator GuideCaptureAndQuit(string path)
        {
            Application.runInBackground = true;
            while (app.World == null || app.Generating) yield return null;
            for (int i = 0; i < 20; i++) yield return null;
            string Shot(string suffix) { return Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path) + suffix + ".png"); }
            SelectTab(Tab.Player);
            RefreshGuideTip();
            for (int i = 0; i < 10; i++) yield return null;
            ScreenCapture.CaptureScreenshot(Shot("-tip"));
            for (int i = 0; i < 10; i++) yield return null;
            ShowGuide("about");
            for (int i = 0; i < 10; i++) yield return null;
            ScreenCapture.CaptureScreenshot(path);
            for (int i = 0; i < 10; i++) yield return null;
            ShowGuide("map");
            for (int i = 0; i < 10; i++) yield return null;
            ScreenCapture.CaptureScreenshot(Shot("-map"));
            for (int i = 0; i < 10; i++) yield return null;
            ShowLeverHelp(LeverKind.Whisper);
            for (int i = 0; i < 30; i++) yield return null;
            ScreenCapture.CaptureScreenshot(Shot("-levers"));
            for (int i = 0; i < 10; i++) yield return null;
            ShowGuide("scenarios");
            for (int i = 0; i < 10; i++) yield return null;
            ScreenCapture.CaptureScreenshot(Shot("-scenarios"));
            for (int i = 0; i < 10; i++) yield return null;
            Debug.Log("[CivSim viewer] guide capture: " + path);
            Application.Quit();
        }
    }
}
