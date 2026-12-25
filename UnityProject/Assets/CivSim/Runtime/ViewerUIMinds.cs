using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CivSim.Core.Characters;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>
    /// Character AI (M12) in the viewer: the character panel's Mind section (needs as bars, mood, ambition with its
    /// target, progress and outcome, personal wealth, grudges, decisions taken and the latest few from the chronicle;
    /// the ambition, grudge causes and decisions open Why?) and Relationships (spouse, patron, clients, friends, rivals,
    /// kin and acquaintances with opinion as a signed bar; each opens that character), the People map mode's legend
    /// (MapViewPeople.cs draws it), the People tab (living notables, sortable; ambitions by kind and outcome; recent
    /// decisions, ambitions, bonds and assassinations world-wide, each opening Why?) and the character series in the
    /// History tab. Built against Core's public mind state; with nothing in it yet (no ambitions, ties or decisions)
    /// the sections say so. Event rows go through Story.EventText.
    /// </summary>
    public sealed partial class ViewerUI
    {
        /// <summary>Decisions listed in the character panel; ties listed there; notables and recent events in the People tab.</summary>
        public const int CharacterDecisionsShown = 5, CharacterTiesShown = 20, PeopleShown = 40, PeopleShownFiltered = 100, RecentMindEventsShown = 25;
        const string PeopleLegend = "notables around their town: colour = role, ring = mood; lines = ties";

        public enum PeopleSort { Standing, Mood, Wealth, Decisions }

        Button peopleModeButton, peopleTabButton, peopleSortStanding, peopleSortMood, peopleSortWealth, peopleSortDecisions;
        Label characterMind, peopleHeader;
        VisualElement characterMindList, characterTiesList, peopleTab;
        ScrollView peopleScroll;
        LineChart decisionsChart, moodChart, mindEventsChart;
        string peopleKey, mindKey;
        bool mindLazy;
        PeopleSort peopleSort = PeopleSort.Standing;

        /// <summary>The People tab's town filter: every town, the town selected on the map, or a settlement id.</summary>
        public const int AnyTown = 0, SelectedTown = -1;
        public const string AnyTownText = "All towns", SelectedTownText = "Town selected on the map", AnyRoleText = "All roles";
        DropdownField peopleTownFilter, peopleRoleFilter;
        TextField peopleNameFilter;
        Button peopleClearFilters;
        int peopleTown = AnyTown;
        CharacterRole? peopleRole;
        string peopleName = "";
        /// <summary>The town filter's entries, in the order shown.</summary>
        readonly List<(string text, int town)> townChoices = new List<(string, int)>();
        readonly List<string> needTexts = new List<string>();
        readonly List<float> needFills = new List<float>();
        Label ambitionRow;
        ulong ambitionEventShown;
        readonly List<Label> grudgeRows = new List<Label>();
        readonly List<ulong> grudgeCauses = new List<ulong>();
        readonly List<Label> decisionRows = new List<Label>();
        readonly List<ulong> decisionIds = new List<ulong>();
        readonly List<VisualElement> tieRows = new List<VisualElement>();
        readonly List<string> tieTexts = new List<string>();
        readonly List<int> tieIds = new List<int>();
        readonly List<double> tieOpinions = new List<double>();
        string tiesNote = "";
        readonly List<Button> peopleRows = new List<Button>();
        readonly List<int> peopleIds = new List<int>();
        readonly List<string> ambitionSummary = new List<string>();
        readonly List<Label> mindEventRows = new List<Label>();
        readonly List<ulong> mindEventIds = new List<ulong>();

        /// <summary>Character panel, Mind: the summary text; need rows (Need order) and their bar fills (0..1); the
        /// ambition row's text and linked event (0: none); grudge rows and their cause events (0: none); decision rows
        /// (newest first) and their events.</summary>
        public string CharacterMindText { get { return characterMind.text; } }
        public IReadOnlyList<string> CharacterNeedTexts { get { return needTexts; } }
        public IReadOnlyList<float> CharacterNeedFills { get { return needFills; } }
        public string CharacterAmbitionText { get { return ambitionRow != null ? ambitionRow.text : ""; } }
        public ulong CharacterAmbitionEvent { get { return ambitionEventShown; } }
        public IEnumerable<string> CharacterGrudgeTexts { get { foreach (var l in grudgeRows) yield return l.text; } }
        public IReadOnlyList<ulong> CharacterGrudgeCauses { get { return grudgeCauses; } }
        public IEnumerable<string> CharacterDecisionTexts { get { foreach (var l in decisionRows) yield return l.text; } }
        public IReadOnlyList<ulong> CharacterDecisionIds { get { return decisionIds; } }
        /// <summary>Character panel, Relationships: the other characters listed, their texts and opinions, and the note under them.</summary>
        public IReadOnlyList<int> CharacterTieIds { get { return tieIds; } }
        public IReadOnlyList<string> CharacterTieTexts { get { return tieTexts; } }
        public IReadOnlyList<double> CharacterTieOpinions { get { return tieOpinions; } }
        public string CharacterTiesNote { get { return tiesNote; } }
        /// <summary>People tab: header, notables listed (ids, texts), ambition summary lines, recent events (ids, texts).</summary>
        public string PeopleHeaderText { get { return peopleHeader.text; } }
        public IReadOnlyList<int> PeopleIds { get { return peopleIds; } }
        public IEnumerable<string> PeopleTexts { get { foreach (var b in peopleRows) yield return b.text; } }
        public IReadOnlyList<string> AmbitionSummaryTexts { get { return ambitionSummary; } }
        public IReadOnlyList<ulong> MindEventIds { get { return mindEventIds; } }
        public IEnumerable<string> MindEventTexts { get { foreach (var l in mindEventRows) yield return l.text; } }
        public PeopleSort PeopleSortOrder { get { return peopleSort; } set { peopleSort = value; RefreshSortButtons(); RefreshPeopleTab(true); } }
        /// <summary>The People tab's filters: AnyTown, SelectedTown or a settlement id; a role or null; part of a name.</summary>
        public int PeopleTownFilter { get { return peopleTown; } set { peopleTown = value; ApplyPeopleFilters(); } }
        public CharacterRole? PeopleRoleFilter { get { return peopleRole; } set { peopleRole = value; ApplyPeopleFilters(); } }
        public string PeopleNameFilter { get { return peopleName; } set { peopleName = value ?? ""; ApplyPeopleFilters(); } }
        public bool PeopleFiltered { get { return peopleTown != AnyTown || peopleRole != null || peopleName.Trim().Length > 0; } }
        public IReadOnlyList<string> PeopleTownChoices { get { return peopleTownFilter.choices; } }
        public string PeopleTownText { get { return peopleTownFilter.value; } }
        public string PeopleGroupText { get { return peopleGroup; } }
        public string PeopleEmptyText { get { return peopleEmpty; } }
        string peopleGroup = "", peopleEmpty = "";
        /// <summary>Choose in the filters as a player does.</summary>
        public void ChoosePeopleTown(string text) { PickPeopleTown(text); }
        public void ClickClearPeopleFilters() { ResetPeopleFilters(); ApplyPeopleFilters(); }
        public LineChart DecisionsChart { get { return decisionsChart; } }
        public LineChart MoodChart { get { return moodChart; } }
        public LineChart MindEventsChart { get { return mindEventsChart; } }

        void InitMinds()
        {
            peopleModeButton = Q<Button>("peopleModeButton");
            peopleTabButton = Q<Button>("peopleTabButton");
            peopleSortStanding = Q<Button>("peopleSortStanding");
            peopleSortMood = Q<Button>("peopleSortMood");
            peopleSortWealth = Q<Button>("peopleSortWealth");
            peopleSortDecisions = Q<Button>("peopleSortDecisions");
            characterMind = Q<Label>("characterMind");
            characterMindList = Q<VisualElement>("characterMindList");
            characterTiesList = Q<VisualElement>("characterTiesList");
            peopleTab = Q<VisualElement>("peopleTab");
            peopleHeader = Q<Label>("peopleHeader");
            peopleScroll = Q<ScrollView>("peopleScroll");
            peopleModeButton.clicked += () => SetMapMode(MapView.MapMode.People);
            peopleTabButton.clicked += () => SelectTab(Tab.People);
            peopleSortStanding.clicked += () => PeopleSortOrder = PeopleSort.Standing;
            peopleSortMood.clicked += () => PeopleSortOrder = PeopleSort.Mood;
            peopleSortWealth.clicked += () => PeopleSortOrder = PeopleSort.Wealth;
            peopleSortDecisions.clicked += () => PeopleSortOrder = PeopleSort.Decisions;
            RefreshSortButtons();
            peopleTownFilter = Q<DropdownField>("peopleTownFilter");
            peopleRoleFilter = Q<DropdownField>("peopleRoleFilter");
            peopleNameFilter = Q<TextField>("peopleNameFilter");
            peopleClearFilters = Q<Button>("peopleClearFilters");
            var roles = (CharacterRole[])Enum.GetValues(typeof(CharacterRole));
            peopleRoleFilter.choices = new[] { AnyRoleText }.Concat(roles.Select(RoleGroup)).ToList();
            peopleTownFilter.RegisterValueChangedCallback(e => PickPeopleTown(e.newValue));
            peopleRoleFilter.RegisterValueChangedCallback(e =>
            {
                int i = peopleRoleFilter.choices.IndexOf(e.newValue);
                PeopleRoleFilter = i > 0 ? roles[i - 1] : (CharacterRole?)null;
            });
            peopleNameFilter.RegisterValueChangedCallback(e => { e.StopPropagation(); PeopleNameFilter = e.newValue; });
            peopleClearFilters.clicked += ClickClearPeopleFilters;
            ShowPeopleFilters();
        }

        void PickPeopleTown(string text)
        {
            // The counts may have changed while the list was open: then the name before them decides.
            int i = townChoices.FindIndex(c => c.text == text);
            if (i < 0 && text != null) i = townChoices.FindIndex(c => c.town > 0 && c.text.Split('(')[0] == text.Split('(')[0]);
            if (i >= 0) PeopleTownFilter = townChoices[i].town;
        }

        /// <summary>No filters (also when another world is shown: its towns are other towns).</summary>
        void ResetPeopleFilters()
        {
            peopleTown = AnyTown;
            peopleRole = null;
            peopleName = "";
        }

        void ApplyPeopleFilters()
        {
            RefreshPeopleTab(true);
            peopleScroll.scrollOffset = Vector2.zero;
        }

        /// <summary>The filter controls follow the filters; the towns listed are those standing, by name, with how many
        /// notables live there (and the chosen one, if it has been abandoned since).</summary>
        void ShowPeopleFilters()
        {
            var w = app.World;
            townChoices.Clear();
            townChoices.Add((AnyTownText, AnyTown));
            townChoices.Add((SelectedTownText, SelectedTown));
            if (w != null)
            {
                var living = w.Characters.Where(c => c.Alive).GroupBy(c => c.Settlement).ToDictionary(g => g.Key, g => g.Count());
                townChoices.AddRange(w.Settlements.Where(s => s.Alive || s.Id == peopleTown)
                    .Select(s => (text: Names.Settlement(w, s.Id) + (s.Alive ? " (" + (living.TryGetValue(s.Id, out int n) ? n : 0) + ")" : " (abandoned)"), town: s.Id))
                    .OrderBy(c => c.text, StringComparer.Ordinal).ThenBy(c => c.town));
            }
            var texts = townChoices.Select(c => c.text).ToList();
            if (peopleTownFilter.choices == null || !peopleTownFilter.choices.SequenceEqual(texts)) peopleTownFilter.choices = texts;
            peopleTownFilter.SetValueWithoutNotify(townChoices.First(c => c.town == peopleTown).text);
            peopleRoleFilter.SetValueWithoutNotify(peopleRole == null ? AnyRoleText : RoleGroup(peopleRole.Value));
            if (peopleNameFilter.value != peopleName) peopleNameFilter.SetValueWithoutNotify(peopleName);
            peopleClearFilters.SetEnabled(PeopleFiltered);
        }

        void RefreshSortButtons()
        {
            peopleSortStanding.EnableInClassList("selected", peopleSort == PeopleSort.Standing);
            peopleSortMood.EnableInClassList("selected", peopleSort == PeopleSort.Mood);
            peopleSortWealth.EnableInClassList("selected", peopleSort == PeopleSort.Wealth);
            peopleSortDecisions.EnableInClassList("selected", peopleSort == PeopleSort.Decisions);
        }

        // ---------- shared text (the check uses these too) ----------

        public static string SignedF2(double v) { double r = Math.Round(v, 2); return (r >= 0 ? "+" : "-") + Math.Abs(r).ToString("0.00", Inv); }

        /// <summary>A word for a mood: content (0.5 up), at ease (0.15), steady, uneasy (-0.15 down), miserable (-0.5 down).</summary>
        public static string MoodWord(double m)
        {
            return m >= 0.5 ? "content" : m >= 0.15 ? "at ease" : m > -0.15 ? "steady" : m > -0.5 ? "uneasy" : "miserable";
        }

        public static string NeedName(int n) { return ((Need)n).ToString(); }
        public static string AmbitionName(AmbitionKind k) { return k.ToString().ToLowerInvariant(); }
        public static string RoleName(CharacterRole r) { return r.ToString().ToLowerInvariant(); }

        /// <summary>What an ambition aims at, named: Power a polity (0: their own town), Revenge a polity, character or
        /// raider band (AmbitionTargetKind), Faith an idea, Protect a settlement; null for Wealth, Glory or no target.</summary>
        public static string AmbitionTargetName(World w, Character ch)
        {
            int t = ch.AmbitionTarget;
            switch (ch.Ambition)
            {
                case AmbitionKind.Power:
                    if (ch.AmbitionTargetKind == GrudgeTarget.Polity && t > 0 && t <= w.Polities.Count) return Names.Polity(w, t);
                    return t == 0 && ch.Settlement > 0 ? Names.Settlement(w, ch.Settlement) : null;
                case AmbitionKind.Revenge: return GrudgeTargetName(w, ch.AmbitionTargetKind, t);
                case AmbitionKind.Faith: return t > 0 && t <= w.Ideas.Count ? w.IdeaById(t).Name : null;
                case AmbitionKind.Protect: return t > 0 && t <= w.Settlements.Count ? Names.Settlement(w, t) : null;
                default: return null;
            }
        }

        /// <summary>A grudge's (or revenge's) target, named; null when out of range.</summary>
        public static string GrudgeTargetName(World w, GrudgeTarget kind, int t)
        {
            switch (kind)
            {
                case GrudgeTarget.Polity: return t > 0 && t <= w.Polities.Count ? Names.Polity(w, t) : null;
                case GrudgeTarget.Character: return t > 0 && t <= w.Characters.Count ? Names.Character(w, t) : null;
                default: return t >= w.Params.RaiderPartyBase ? Names.Raiders(w, t) : "a raider band";
            }
        }

        public static string OutcomeWord(int outcome) { return outcome > 0 ? "achieved" : outcome < 0 ? "failed or given up" : "pursuing"; }

        /// <summary>"Ambition: power (target: the realm of Ulby), since year 40, progress 35%, pursuing" or "Ambition: none".</summary>
        public static string AmbitionText(World w, Character ch)
        {
            if (ch.Ambition == AmbitionKind.None) return "Ambition: none";
            var sb = new StringBuilder("Ambition: ").Append(AmbitionName(ch.Ambition));
            string target = AmbitionTargetName(w, ch);
            if (target != null) sb.Append(" (target: ").Append(target).Append(')');
            if (ch.AmbitionSince > 0) sb.Append(", since year ").Append(World.YearOf(ch.AmbitionSince));
            sb.Append(", progress ").Append(Pct(ch.AmbitionProgress)).Append(", ").Append(!ch.Alive && ch.AmbitionOutcome == 0 ? "unfinished" : OutcomeWord(ch.AmbitionOutcome));
            return sb.ToString();
        }

        /// <summary>For someone dead, or back among ordinary people: when, as a line of its own (what follows is how they last were). "" for the living.</summary>
        public static string GoneText(StoryIndex x, Character ch)
        {
            if (ch.Alive) return "";
            bool dead = ch.Status == CharacterStatus.Dead;
            var ev = x.OfCharacter(ch.Id).LastOrDefault(e => e.CharacterId == ch.Id && e.Type == (dead ? WorldEventType.Death : WorldEventType.Return));
            return (dead ? "Died" : "Went back to an ordinary life") + (ev != null ? " in year " + World.YearOf(ev.Season) : "") + ", aged " + ch.AgeAt(ch.EndSeason) + ". As they last were:\n";
        }

        /// <summary>The Mind summary: mood, personal wealth, decisions taken.</summary>
        public static string MindText(World w, Character ch, int decisionsInChronicle)
        {
            var sb = new StringBuilder();
            sb.Append("Mood ").Append(SignedF2(ch.Mood)).Append(" (").Append(MoodWord(ch.Mood)).Append(")\n");
            sb.Append("Personal wealth ").Append(F1(ch.Wealth)).Append(" goods\n");
            sb.Append("Decisions taken ").Append(ch.Decisions);
            if (ch.Decisions > 0 && ch.LastDecisionSeason >= 0) sb.Append(", last in year ").Append(World.YearOf(ch.LastDecisionSeason));
            sb.Append(" (").Append(decisionsInChronicle).Append(" in the chronicle)");
            return sb.ToString();
        }

        public static string NeedText(Character ch, int n) { return NeedName(n) + " " + Pct(ch.Needs[n]); }

        /// <summary>"Grudge against Ulby's realm: 60%, since year 30".</summary>
        public static string GrudgeText(World w, Grudge g)
        {
            return "Grudge against " + (GrudgeTargetName(w, g.Kind, g.Target) ?? "someone") + ": " + Pct(g.Strength) + (g.Since > 0 ? ", since year " + World.YearOf(g.Since) : "");
        }

        /// <summary>A character's latest Ambition event that ended one (achieved, failed, gave up), or null.</summary>
        public static WorldEvent LastEndedAmbition(StoryIndex x, int id)
        {
            var ev = x.OfCharacter(id);
            for (int i = ev.Count - 1; i >= 0; i--)
                if (ev[i].Type == WorldEventType.Ambition && (HistoryRecorder.AmbitionAchieved(ev[i]) || HistoryRecorder.AmbitionFailed(ev[i]))) return ev[i];
            return null;
        }

        /// <summary>A character's Decision events, newest first.</summary>
        public static List<WorldEvent> DecisionsOf(StoryIndex x, int id)
        {
            var l = new List<WorldEvent>();
            var ev = x.OfCharacter(id);
            for (int i = ev.Count - 1; i >= 0; i--) if (ev[i].Type == WorldEventType.Decision) l.Add(ev[i]);
            return l;
        }

        /// <summary>"Y120  ... [political, ambition]": a decision with its category and reason.</summary>
        public static string DecisionRowText(StoryIndex x, WorldEvent e)
        {
            var c = HistoryRecorder.DecisionCategory(e);
            string tag = (c.HasValue ? c.Value.ToString().ToLowerInvariant() : "") + (e.Reason != null ? (c.HasValue ? ", " : "") + e.Reason : "");
            return "Y" + World.YearOf(e.Season) + "  " + EventText.Sentence(x, e) + (tag.Length > 0 ? "  [" + tag + "]" : "");
        }

        /// <summary>The ties listed for a character: everyone in Relations, the spouse, patron and clients, with the merged
        /// bonds (MapView.BondsBetween) and this character's opinion; spouse, patron, clients, friends, rivals, kin, then
        /// acquaintances, each by strength of opinion (ties: lower id).</summary>
        public static List<(int other, Bond bonds, double opinion)> TiesOf(World w, Character ch)
        {
            var l = new List<(int, Bond, double)>();
            foreach (int o in MapView.TieCandidates(ch))
            {
                if (o > w.Characters.Count) continue;
                l.Add((o, MapView.BondsBetween(ch, w.CharacterById(o)), RelationSystem.Opinion(ch, o)));
            }
            l.Sort((a, b) =>
            {
                int ra = TieRank(a.Item2), rb = TieRank(b.Item2);
                if (ra != rb) return ra.CompareTo(rb);
                double oa = Math.Abs(a.Item3), ob = Math.Abs(b.Item3);
                return oa != ob ? ob.CompareTo(oa) : a.Item1.CompareTo(b.Item1);
            });
            return l;
        }

        /// <summary>0 spouse, 1 patron, 2 client, 3 friend, 4 rival, 5 kin, 6 acquaintance.</summary>
        public static int TieRank(Bond b)
        {
            if ((b & Bond.Spouse) != 0) return 0;
            if ((b & Bond.Patron) != 0) return 1;
            if ((b & Bond.Client) != 0) return 2;
            if ((b & Bond.Friend) != 0) return 3;
            if ((b & Bond.Rival) != 0) return 4;
            if ((b & Bond.Kin) != 0) return 5;
            return 6;
        }

        /// <summary>"spouse, kin" (Patron: they are this character's patron; Client: their client), or "acquaintance".</summary>
        public static string BondWords(Bond b)
        {
            var parts = new List<string>();
            if ((b & Bond.Spouse) != 0) parts.Add("spouse");
            if ((b & Bond.Patron) != 0) parts.Add("patron");
            if ((b & Bond.Client) != 0) parts.Add("client");
            if ((b & Bond.Friend) != 0) parts.Add("friend");
            if ((b & Bond.Rival) != 0) parts.Add("rival");
            if ((b & Bond.Kin) != 0) parts.Add("kin");
            return parts.Count > 0 ? string.Join(", ", parts) : "acquaintance";
        }

        /// <summary>"Aldo Venn (dead): spouse, kin; opinion +0.40, since year 30".</summary>
        public static string TieText(World w, Character ch, int other, Bond bonds, double opinion)
        {
            var o = w.CharacterById(other);
            var r = RelationSystem.Get(ch, other);
            return Names.Character(w, other) + (o.Alive ? "" : " (" + o.Status.ToString().ToLowerInvariant() + ")") + ": " + BondWords(bonds) + "; opinion " + SignedF2(opinion)
                + (r != null && r.Since > 0 ? ", since year " + World.YearOf(r.Since) : "");
        }

        // ---------- character panel ----------

        void RefreshCharacterMind(World w, Character ch)
        {
            string key = w == null || ch == null ? "" : w.GetHashCode() + ":" + ch.Id + ":" + w.Season + ":" + w.Chronicle.Count;
            if (mindLazy && key == mindKey) return;
            mindKey = key;
            characterMindList.Clear();
            characterTiesList.Clear();
            needTexts.Clear(); needFills.Clear();
            ambitionRow = null; ambitionEventShown = 0;
            grudgeRows.Clear(); grudgeCauses.Clear(); decisionRows.Clear(); decisionIds.Clear();
            tieRows.Clear(); tieTexts.Clear(); tieIds.Clear(); tieOpinions.Clear(); tiesNote = "";
            if (w == null || ch == null) { characterMind.text = ""; return; }
            var x = Story;
            var decisions = DecisionsOf(x, ch.Id);
            characterMind.text = GoneText(x, ch) + MindText(w, ch, decisions.Count);
            personLevers.EnableInClassList("hidden", !ch.Alive); // no hand reaches them now

            for (int n = 0; n < 4; n++)
            {
                string t = NeedText(ch, n);
                float fill = Mathf.Clamp01((float)ch.Needs[n]);
                characterMindList.Add(BarRow(t, fill, NeedColor(fill)));
                needTexts.Add(t); needFills.Add(fill);
            }

            var ended = ch.Ambition == AmbitionKind.None ? LastEndedAmbition(x, ch.Id) : null;
            ambitionRow = new Label(AmbitionText(w, ch) + (ended != null ? " (last: " + ended.Reason + ", " + ended.Detail + " in year " + World.YearOf(ended.Season) + ")" : ""));
            ambitionRow.AddToClassList("tech-row");
            var aev = ch.Ambition != AmbitionKind.None && ch.AmbitionEvent != 0 ? x.Event(ch.AmbitionEvent) : ended;
            if (aev != null) { ulong id = aev.Id; MakeLink(ambitionRow, () => ShowWhy(id)); ambitionEventShown = id; }
            characterMindList.Add(ambitionRow);

            if (ch.Grudges.Count == 0) AddMindNote(characterMindList, "No grudges.");
            foreach (var g in ch.Grudges)
            {
                var row = new Label(GrudgeText(w, g));
                row.AddToClassList("tech-row");
                row.AddToClassList("grudge");
                var gev = g.Cause != 0 ? x.Event(g.Cause) : null;
                ulong cause = gev != null ? gev.Id : 0;
                if (cause != 0) MakeLink(row, () => ShowWhy(cause));
                characterMindList.Add(row);
                grudgeRows.Add(row); grudgeCauses.Add(cause);
            }

            if (decisions.Count == 0) AddMindNote(characterMindList, "No decisions in the chronicle.");
            else
            {
                var head = new Label("Latest decisions" + (decisions.Count > CharacterDecisionsShown ? " (" + CharacterDecisionsShown + " of " + decisions.Count + ")" : "") + ":");
                head.AddToClassList("tech-domain");
                characterMindList.Add(head);
            }
            for (int i = 0; i < decisions.Count && i < CharacterDecisionsShown; i++)
            {
                var e = decisions[i];
                ulong id = e.Id;
                var row = new Label(DecisionRowText(x, e));
                row.AddToClassList("tech-row");
                MakeLink(row, () => ShowWhy(id));
                characterMindList.Add(row);
                decisionRows.Add(row); decisionIds.Add(id);
            }

            var ties = TiesOf(w, ch);
            for (int i = 0; i < ties.Count && i < CharacterTiesShown; i++)
            {
                var (other, bonds, opinion) = ties[i];
                string text = TieText(w, ch, other, bonds, opinion);
                var row = new VisualElement();
                row.AddToClassList("tie-row");
                row.AddToClassList("link");
                var l = new Label(text);
                l.AddToClassList("tie-text");
                row.Add(l);
                row.Add(SignedBar(opinion));
                int oid = other;
                Action open = () => ShowCharacter(oid);
                row.userData = open;
                row.AddManipulator(new Clickable(open));
                row.EnableInClassList("inactive", !w.CharacterById(other).Alive);
                characterTiesList.Add(row);
                tieRows.Add(row); tieTexts.Add(text); tieIds.Add(other); tieOpinions.Add(opinion);
            }
            tiesNote = ties.Count == 0 ? "No ties yet." : ties.Count > CharacterTiesShown ? "and " + (ties.Count - CharacterTiesShown) + " more" : "";
            if (tiesNote.Length > 0) AddMindNote(characterTiesList, tiesNote);
        }

        static void MakeLink(Label row, Action open)
        {
            row.AddToClassList("link");
            row.userData = open;
            row.AddManipulator(new Clickable(open));
        }

        static void AddMindNote(VisualElement parent, string text)
        {
            var l = new Label(text);
            l.AddToClassList("tech-row");
            l.AddToClassList("mind-note");
            parent.Add(l);
        }

        static Color NeedColor(float met) { return Color.Lerp(Skins.Palette.NeedLow, Skins.Palette.NeedHigh, met); }

        static VisualElement BarRow(string text, float fill, Color c)
        {
            var row = new VisualElement();
            row.AddToClassList("bar-row");
            var l = new Label(text);
            l.AddToClassList("bar-label");
            row.Add(l);
            var track = new VisualElement();
            track.AddToClassList("bar-track");
            var f = new VisualElement();
            f.AddToClassList("bar-fill");
            f.style.width = Length.Percent(100 * fill);
            f.style.backgroundColor = c;
            track.Add(f);
            row.Add(track);
            return row;
        }

        /// <summary>A bar centred on 0: green to the right for liking, red to the left for dislike.</summary>
        static VisualElement SignedBar(double v)
        {
            float t = Mathf.Clamp((float)v, -1, 1);
            var track = new VisualElement();
            track.AddToClassList("bar-track");
            track.AddToClassList("signed");
            var mid = new VisualElement();
            mid.AddToClassList("bar-mid");
            var f = new VisualElement();
            f.AddToClassList("bar-fill");
            f.style.position = Position.Absolute;
            f.style.top = 0; f.style.bottom = 0;
            f.style.left = Length.Percent(t >= 0 ? 50 : 50 + 50 * t);
            f.style.width = Length.Percent(50 * Mathf.Abs(t));
            f.style.backgroundColor = t >= 0 ? MapView.FriendTieColor : MapView.RivalTieColor;
            track.Add(f);
            track.Add(mid);
            return track;
        }

        /// <summary>Click the ambition (Why?), grudge i's cause (Why?), decision i (Why?) or tie i (open that character).</summary>
        public void ClickCharacterAmbition() { if (ambitionRow != null && ambitionRow.userData is Action a) a(); }
        public void ClickCharacterGrudge(int i) { if (grudgeRows[i].userData is Action a) a(); }
        public void ClickCharacterDecision(int i) { ((Action)decisionRows[i].userData)(); }
        public void ClickCharacterTie(int i) { ((Action)tieRows[i].userData)(); }

        /// <summary>The People map's ties follow the shown character.</summary>
        void SetMapCharacter(int id)
        {
            var map = app.Map;
            if (map == null || map.HighlightCharacter == id) return;
            map.HighlightCharacter = id;
            if (app.World != null && map.Mode == MapView.MapMode.People) { map.Refresh(app.World, app.SelectedSettlement); RefreshLegend(); }
        }

        // ---------- People tab ----------

        /// <summary>Living notables (Alive) in a sort order; ties: standing (most first), then id.</summary>
        public static List<Character> LivingNotables(World w, PeopleSort sort)
        {
            var l = w.Characters.Where(c => c.Alive).ToList();
            Comparison<Character> tie = (a, b) => a.Standing != b.Standing ? b.Standing.CompareTo(a.Standing) : a.Id.CompareTo(b.Id);
            switch (sort)
            {
                case PeopleSort.Mood: l.Sort((a, b) => a.Mood != b.Mood ? a.Mood.CompareTo(b.Mood) : tie(a, b)); break;
                case PeopleSort.Wealth: l.Sort((a, b) => a.Wealth != b.Wealth ? b.Wealth.CompareTo(a.Wealth) : tie(a, b)); break;
                case PeopleSort.Decisions: l.Sort((a, b) => a.Decisions != b.Decisions ? b.Decisions.CompareTo(a.Decisions) : tie(a, b)); break;
                default: l.Sort(tie); break;
            }
            return l;
        }

        /// <summary>Whether a notable passes the People tab's filters: lives in the town (0: any), has the role (null: any)
        /// and has the text in their full name ("Asha of Velmor", where they were born), ignoring case.</summary>
        public static bool PersonMatches(World w, Character ch, int town, CharacterRole? role, string name)
        {
            return (town <= 0 || ch.Settlement == town) && (role == null || ch.Role == role.Value)
                && (string.IsNullOrWhiteSpace(name) || Names.Character(w, ch.Id).IndexOf(name.Trim(), StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>Ties with a bond (spouse, patron, client, friend, rival or kin).</summary>
        public static int BondedTies(World w, Character ch) { return TiesOf(w, ch).Count(t => t.bonds != Bond.None); }

        /// <summary>"Aldo Venn, rebel, in Ulby; ambition power 35%; mood +0.20; wealth 12.0; 3 ties; 2 decisions".</summary>
        public static string PersonLine(World w, Character ch)
        {
            return Names.Character(w, ch.Id) + ", " + RoleName(ch.Role) + (ch.Status == CharacterStatus.Imprisoned ? " (imprisoned)" : "") + ", in " + Names.Settlement(w, ch.Settlement)
                + "; ambition " + (ch.Ambition == AmbitionKind.None ? "none" : AmbitionName(ch.Ambition) + " " + Pct(ch.AmbitionProgress) + (ch.AmbitionOutcome != 0 ? " (" + OutcomeWord(ch.AmbitionOutcome) + ")" : ""))
                + "; mood " + SignedF2(ch.Mood) + "; wealth " + F1(ch.Wealth) + "; " + BondedTies(w, ch) + " ties; " + ch.Decisions + (ch.Decisions == 1 ? " decision" : " decisions")
                + "  (standing " + F2(ch.Standing) + ")";
        }

        public static bool IsMindEvent(WorldEvent e)
        {
            return e.Type == WorldEventType.Decision || e.Type == WorldEventType.Ambition || e.Type == WorldEventType.Bond || e.Type == WorldEventType.Assassination;
        }

        /// <summary>Recent Decision, Ambition, Bond and Assassination events, newest first, at most max.</summary>
        public static List<WorldEvent> RecentMindEvents(World w, int max, out int total)
        {
            var l = new List<WorldEvent>();
            total = 0;
            for (int i = w.Chronicle.Count - 1; i >= 0; i--)
            {
                var e = w.Chronicle[i];
                if (!IsMindEvent(e)) continue;
                total++;
                if (l.Count < max) l.Add(e);
            }
            return l;
        }

        /// <summary>The ambitions summary: what living notables pursue now, then each kind over the chronicle's Ambition
        /// events (Reason = the kind's name): taken up, pursued now by the living, achieved, failed or given up. Core
        /// resets a character's ambition when it ends, so outcomes are counted from the events.</summary>
        public static List<string> AmbitionSummary(World w)
        {
            var l = new List<string>();
            var kinds = ((AmbitionKind[])Enum.GetValues(typeof(AmbitionKind))).Where(k => k != AmbitionKind.None).ToList();
            var now = kinds.Select(k => (k, n: w.Characters.Count(c => c.Alive && c.Ambition == k && c.AmbitionOutcome == 0))).Where(t => t.n > 0).ToList();
            l.Add("Living notables pursuing: " + (now.Count > 0 ? string.Join(", ", now.Select(t => AmbitionName(t.k) + " " + t.n)) : "none")
                + "; without an ambition: " + w.Characters.Count(c => c.Alive && c.Ambition == AmbitionKind.None));
            var events = w.Chronicle.Where(e => e.Type == WorldEventType.Ambition).ToList();
            bool any = false;
            foreach (var k in kinds)
            {
                string name = AmbitionName(k);
                int taken = events.Count(e => e.Reason == name && e.Detail == "took up");
                int pursuing = w.Characters.Count(c => c.Alive && c.Ambition == k && c.AmbitionOutcome == 0);
                int achieved = events.Count(e => e.Reason == name && HistoryRecorder.AmbitionAchieved(e));
                int failed = events.Count(e => e.Reason == name && HistoryRecorder.AmbitionFailed(e));
                if (taken + pursuing + achieved + failed == 0) continue;
                any = true;
                l.Add(Cap(name) + ": " + taken + " taken up, " + pursuing + " pursued now, " + achieved + " achieved, " + failed + " failed or given up");
            }
            if (!any) l.Add("No notable has taken up an ambition yet.");
            return l;
        }

        public static string PeopleHeader(World w)
        {
            int alive = w.Characters.Count(c => c.Alive), active = w.Characters.Count(c => c.Status == CharacterStatus.Active);
            int decisions = w.Chronicle.Count(e => e.Type == WorldEventType.Decision), bonds = w.Chronicle.Count(e => e.Type == WorldEventType.Bond);
            int killings = w.Chronicle.Count(e => e.Type == WorldEventType.Assassination && e.Deaths > 0);
            double mood = HistoryRecorder.MeanNotableMood(w);
            return alive + " living notables (" + active + " active), mean mood " + (double.IsNaN(mood) ? "-" : SignedF2(mood)) + "; " + decisions + " decisions, " + bonds + " bonds, "
                + killings + " assassinations in the chronicle. Click a row to open it.";
        }

        void RefreshPeopleTab(bool force)
        {
            var w = app.World;
            if (w == null) return;
            string key = w.GetHashCode() + ":" + w.Season + ":" + w.Chronicle.Count + ":" + peopleSort + ":" + peopleTown + ":" + (peopleTown == SelectedTown ? app.SelectedSettlement : 0) + ":" + peopleRole + ":" + peopleName;
            if (!force && key == peopleKey) return;
            peopleKey = key;
            peopleScroll.Clear();
            peopleRows.Clear(); peopleIds.Clear(); ambitionSummary.Clear(); mindEventRows.Clear(); mindEventIds.Clear();
            peopleHeader.text = PeopleHeader(w);
            ShowPeopleFilters();
            var x = Story;

            // Looking for someone: only the matches. The world's ambitions and recent events are for the unfiltered tab.
            bool filtered = PeopleFiltered;
            if (!filtered)
            {
                AddPeopleGroup("Ambitions");
                foreach (var line in AmbitionSummary(w))
                {
                    AddPeopleNote(line);
                    ambitionSummary.Add(line);
                }
            }

            int town = peopleTown == SelectedTown ? app.SelectedSettlement : peopleTown;
            bool pickTown = peopleTown == SelectedTown && town <= 0;
            string where = town > 0 ? " in " + Names.Settlement(w, town) : "";
            var people = LivingNotables(w, peopleSort);
            if (pickTown) people.Clear();
            else if (filtered) people = people.Where(c => PersonMatches(w, c, town, peopleRole, peopleName)).ToList();
            int most = filtered ? PeopleShownFiltered : PeopleShown;
            peopleGroup = (peopleRole != null ? "Living " + RoleGroup(peopleRole.Value).ToLowerInvariant() : "Living notables") + where
                + " (" + people.Count + (people.Count > most ? ", " + most + " shown" : "") + "), by "
                + (peopleSort == PeopleSort.Mood ? "mood (lowest first)" : peopleSort == PeopleSort.Wealth ? "wealth" : peopleSort == PeopleSort.Decisions ? "decisions" : "standing");
            AddPeopleGroup(peopleGroup);
            peopleEmpty = people.Count > 0 ? "" : pickTown ? "Click a town on the map to see its notables."
                : peopleRole != null || peopleName.Trim().Length > 0 ? "No one matches these filters."
                : town > 0 ? "No notables live in " + Names.Settlement(w, town) + " now." : "No living notables.";
            if (people.Count == 0) AddPeopleNote(peopleEmpty);
            for (int i = 0; i < people.Count && i < most; i++)
            {
                var ch = people[i];
                int id = ch.Id;
                Action open = () => GoToPerson(id);
                var b = new Button(open) { text = PersonLine(w, ch) };
                b.userData = open;
                b.AddToClassList("notable-button");
                b.EnableInClassList("inactive", ch.Status != CharacterStatus.Active);
                b.style.borderLeftColor = MapView.RoleColor(ch.Role);
                b.AddToClassList("person-row");
                peopleScroll.Add(b);
                peopleRows.Add(b); peopleIds.Add(id);
            }

            if (filtered) return;
            var recent = RecentMindEvents(w, RecentMindEventsShown, out int total);
            AddPeopleGroup("Recent decisions, ambitions, bonds and assassinations (" + total + (total > recent.Count ? ", newest " + recent.Count + " shown" : "") + ")");
            if (recent.Count == 0) AddPeopleNote("None yet.");
            foreach (var e in recent)
            {
                ulong id = e.Id;
                var row = new Label("Y" + World.YearOf(e.Season) + " " + SeasonNames[World.SeasonOfYear(e.Season)] + "  " + EventText.Sentence(x, e));
                row.AddToClassList("tech-row");
                MakeLink(row, () => ShowWhy(id));
                peopleScroll.Add(row);
                mindEventRows.Add(row); mindEventIds.Add(id);
            }
        }

        void AddPeopleGroup(string text)
        {
            var head = new Label(text);
            head.AddToClassList("faith-group");
            peopleScroll.Add(head);
        }

        void AddPeopleNote(string text)
        {
            var l = new Label(text);
            l.AddToClassList("tech-row");
            peopleScroll.Add(l);
        }

        /// <summary>Click People-tab rows: a notable (biography) or a recent event (Why?).</summary>
        public void ClickPeopleRow(int i) { ((Action)peopleRows[i].userData)(); }
        public void ClickMindEvent(int i) { ((Action)mindEventRows[i].userData)(); }

        // ---------- legend ----------

        void PeopleLegendItems(World w)
        {
            var shown = MapView.PersonShownSet(w);
            var roles = LegendRow("Roles:");
            foreach (CharacterRole r in Enum.GetValues(typeof(CharacterRole)))
                AddLegendItem(MapView.RoleColor(r), RoleName(r) + " (" + w.Characters.Count(c => c.Role == r && shown.Contains(c.Id)) + ")", roles);
            var moods = LegendRow("Ring, mood:");
            AddLegendItem(MapView.MoodColor(-1), "miserable", moods);
            AddLegendItem(MapView.MoodColor(0), "steady", moods);
            AddLegendItem(MapView.MoodColor(1), "content", moods);
            var ties = app.Map != null ? app.Map.TiesShown : (IReadOnlyList<MapView.PeopleTie>)new List<MapView.PeopleTie>();
            int sel = app.Map != null ? app.Map.HighlightCharacter : 0;
            var row = LegendRow(sel > 0 && sel <= w.Characters.Count ? "Ties of " + Names.Character(w, sel) + ":" : "Strongest ties (at most " + MapView.MaxTiesShown + "):");
            AddMarker(row, "tie-spouse", "spouses (" + ties.Count(t => t.Kind == MapView.TieKind.Spouse) + ")");
            AddMarker(row, "tie-patron", "patron to client (" + ties.Count(t => t.Kind == MapView.TieKind.Patron) + ")");
            AddMarker(row, "tie-rival", "rivals (" + ties.Count(t => t.Kind == MapView.TieKind.Rival) + ")");
            AddMarker(row, "tie-friend", "friends (" + ties.Count(t => t.Kind == MapView.TieKind.Friend) + ")");
            AddMarker(row, "tie-kin", "kin (" + ties.Count(t => t.Kind == MapView.TieKind.Kin) + ")");
        }

        // ---------- history ----------

        static Color[] CategoryColors { get { return Skins.Palette.Decisions; } }
        static Color MoodLineColor { get { return Skins.Palette.LineMood; } }
        static Color AssassinationColor { get { return Skins.Palette.LineAssassination; } }

        /// <summary>The mood chart's scale: 0 miserable, 50 neutral, 100 content.</summary>
        public static float MoodScale(float mood) { return float.IsNaN(mood) ? float.NaN : 50f * (mood + 1f); }

        void BuildMindCharts(VisualElement parent)
        {
            decisionsChart = AddChart("Decisions per year by kind", parent);
            moodChart = AddChart("Mean mood of active notables (0 miserable, 50 steady, 100 content)", parent);
            mindEventsChart = AddChart("Assassinations, ambitions achieved and failed per year", parent);
        }

        void RefreshMindHistory(HistoryRecorder h, int n, Func<int, int> year)
        {
            var lines = new List<LineChart.Line>();
            for (int c = 0; c < 4; c++)
            {
                var series = h.Decisions[c];
                lines.Add(L(((ActionCategory)c).ToString().ToLowerInvariant(), CategoryColors[c], i => h.PerYear(series, i)));
            }
            decisionsChart.SetLines(n, year, lines);
            moodChart.SetLines(n, year, new[] { L("mood", MoodLineColor, i => MoodScale(h.MeanMood[i])) });
            mindEventsChart.SetLines(n, year, new[]
            {
                L("assassinations", AssassinationColor, i => h.PerYear(h.Assassinations, i)),
                L("achieved", InventionColor, i => h.PerYear(h.AmbitionsAchieved, i)),
                L("failed", LossColor, i => h.PerYear(h.AmbitionsFailed, i)),
            });
        }

        public void ScrollHistoryToMinds() { Reveal(historyScroll, mindEventsChart.ReadoutLabel); }
    }
}
