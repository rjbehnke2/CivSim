using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Simulation;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>
    /// Character AI (M12) layers of the map, shown in the People mode:
    /// "People" (a pool, grown as needed): one small disc per shown notable in its role's colour (RoleColor), ringed
    /// by its mood (MoodColor), set around its settlement's disc (at most MarkersPerSettlement a settlement, the most
    /// standing first); the selected character's marker is larger with a white rim.
    /// "Ties" (a pool): lines between shown notables who are related: spouses gold, patron to client grey with an
    /// arrow head at the client, rivals red, friends green, kin pale blue (one line a pair, the strongest kind wins:
    /// spouse, patron, rival, friend, kin). With a character selected (HighlightCharacter) only that character's ties
    /// are drawn; with none, the strongest ties world-wide (TieStrength), at most MaxTiesShown.
    /// Discs are muted, brighter with more living notables (PeopleDiscColor); rivalry lines are hidden. Everything
    /// reads Core's public state only (Character.Relations, SpouseId, PatronId, Clients); with no ties nothing is drawn.
    /// </summary>
    public sealed partial class MapView
    {
        /// <summary>Role colours (CharacterRole order: rebel, priest, prophet, ruler, general, merchant).</summary>
        public static readonly Color[] RoleColors =
        {
            new Color(0.95f, 0.45f, 0.25f), // rebel
            new Color(1f, 0.84f, 0.3f),     // priest
            new Color(0.75f, 0.5f, 0.95f),  // prophet
            new Color(0.95f, 0.95f, 0.98f), // ruler
            new Color(0.45f, 0.65f, 0.95f), // general
            new Color(0.4f, 0.85f, 0.7f),   // merchant
        };
        public static readonly Color SpouseTieColor = new Color(1f, 0.8f, 0.25f, 0.95f);
        public static readonly Color PatronTieColor = new Color(0.72f, 0.74f, 0.78f, 0.95f);
        public static readonly Color RivalTieColor = new Color(0.95f, 0.2f, 0.18f, 0.95f);
        public static readonly Color FriendTieColor = new Color(0.35f, 0.88f, 0.4f, 0.95f);
        public static readonly Color KinTieColor = new Color(0.6f, 0.8f, 1f, 0.8f);
        static readonly Color[] MoodStops = { new Color(0.93f, 0.25f, 0.2f), new Color(0.62f, 0.63f, 0.66f), new Color(0.35f, 0.88f, 0.4f) };
        static readonly Color[] PeopleStops = { new Color(0.24f, 0.26f, 0.3f), new Color(0.36f, 0.42f, 0.55f) };

        /// <summary>Markers drawn around one settlement; ties drawn world-wide with nothing selected.</summary>
        public const int MarkersPerSettlement = 12, MaxTiesShown = 60;
        /// <summary>A settlement's disc reaches its brightest People colour at this many living notables.</summary>
        public const int PeopleFullAt = 6;
        public const float PersonSize = 0.075f, PersonRing = 0.11f, PersonSelectedScale = 1.6f, PersonGap = 0.075f, TieWidth = 0.03f, ArrowSize = 0.075f;

        /// <summary>A pair's tie as drawn, strongest kind first in TieKind's reverse order (None is not drawn).</summary>
        public enum TieKind { None, Kin, Friend, Rival, Patron, Spouse }

        /// <summary>A tie on the map: for Patron, A is the patron and B the client; otherwise A &lt; B.</summary>
        public struct PeopleTie
        {
            public int A, B;
            public TieKind Kind;
            public double Strength;
        }

        /// <summary>The character whose ties are drawn in People mode (character id), or 0 for the strongest world-wide.</summary>
        public int HighlightCharacter;

        Transform peopleRoot, tieRoot;
        readonly List<Transform> personMarks = new List<Transform>();
        readonly List<SpriteRenderer> personFills = new List<SpriteRenderer>(), personRings = new List<SpriteRenderer>();
        readonly List<Transform> tieLines = new List<Transform>();
        readonly List<SpriteRenderer> tieBodies = new List<SpriteRenderer>(), tieHeads = new List<SpriteRenderer>();
        // Shown markers: character id -> pool index; shown ties in pool order.
        readonly Dictionary<int, int> personIndex = new Dictionary<int, int>();
        readonly List<PeopleTie> tiesShown = new List<PeopleTie>();
        int personCount;

        public Transform PeopleRoot { get { return peopleRoot; } }
        public Transform TiesRoot { get { return tieRoot; } }
        /// <summary>Notables with a marker (character ids, in pool order) and the ties drawn.</summary>
        public int PersonMarkerCount { get { return personCount; } }
        public IReadOnlyList<PeopleTie> TiesShown { get { return tiesShown; } }
        public bool PersonMarkerShown(int characterId) { return personIndex.ContainsKey(characterId) && personMarks[personIndex[characterId]].gameObject.activeSelf; }
        public Color PersonMarkerColor(int characterId) { return personFills[personIndex[characterId]].color; }
        public Color PersonRingColor(int characterId) { return personRings[personIndex[characterId]].color; }
        public Vector2 PersonMarkerPosition(int characterId) { return personMarks[personIndex[characterId]].localPosition; }
        public float PersonMarkerSize(int characterId) { return personMarks[personIndex[characterId]].localScale.x; }
        /// <summary>Active tie line objects (should equal TiesShown.Count), tie i's colour and whether it has an arrow head.</summary>
        public int TieLineObjectsActive { get { int n = 0; foreach (var t in tieLines) if (t.gameObject.activeSelf) n++; return n; } }
        public Color TieLineColor(int i) { return tieBodies[i].color; }
        public bool TieArrowShown(int i) { return tieHeads[i].gameObject.activeSelf; }
        public float TieLineLength(int i) { return tieLines[i].localScale.x; }

        void DestroyPeopleLayers()
        {
            DestroyChild(peopleRoot); DestroyChild(tieRoot);
            personMarks.Clear(); personFills.Clear(); personRings.Clear();
            tieLines.Clear(); tieBodies.Clear(); tieHeads.Clear();
            personIndex.Clear(); tiesShown.Clear(); personCount = 0;
        }

        void BuildPeopleLayers(World w)
        {
            tieRoot = NewChild("Ties", transform).transform;
            peopleRoot = NewChild("People", transform).transform;
        }

        void EnsurePersonPool(int n)
        {
            while (personMarks.Count < n)
            {
                var ring = NewSprite("Person", peopleRoot, discSprite, 10);
                ring.transform.localScale = new Vector3(PersonRing, PersonRing, 1);
                var fill = NewSprite("Fill", ring.transform, discSprite, 11);
                fill.transform.localPosition = new Vector3(0, 0, -0.01f);
                fill.transform.localScale = new Vector3(PersonSize / PersonRing, PersonSize / PersonRing, 1);
                ring.gameObject.SetActive(false);
                personMarks.Add(ring.transform); personRings.Add(ring); personFills.Add(fill);
            }
        }

        void EnsureTiePool(int n)
        {
            while (tieLines.Count < n)
            {
                var line = NewChild("Tie", tieRoot).transform;
                var body = NewSprite("Line", line, squareSprite, 9);
                var head = NewSprite("Arrow", tieRoot, triangleSprite, 9);
                head.transform.localScale = new Vector3(ArrowSize, ArrowSize, 1);
                head.gameObject.SetActive(false);
                line.gameObject.SetActive(false);
                tieLines.Add(line); tieBodies.Add(body); tieHeads.Add(head);
            }
        }

        void RefreshPeople(World w)
        {
            if (peopleRoot == null || discs.Length != w.Sites.Count) return;
            bool mode = Mode == MapMode.People;
            personIndex.Clear();
            tiesShown.Clear();
            personCount = 0;
            if (mode)
            {
                foreach (var kv in PeopleShownBySettlement(w))
                {
                    var s = w.Settlements[kv.Key - 1];
                    int site = s.SiteId - 1;
                    float d = Mathf.Max(discs[site].transform.localScale.x, MinDiameter);
                    Vector2 c = discs[site].transform.localPosition;
                    var list = kv.Value;
                    EnsurePersonPool(personCount + list.Count);
                    for (int k = 0; k < list.Count; k++)
                    {
                        var ch = list[k];
                        int i = personCount++;
                        personIndex[ch.Id] = i;
                        var m = personMarks[i];
                        m.gameObject.SetActive(true);
                        m.localPosition = (Vector3)PersonOffset(c, d, k, list.Count) + new Vector3(0, 0, -0.03f);
                        float sc = ch.Id == HighlightCharacter ? PersonRing * PersonSelectedScale : PersonRing;
                        m.localScale = new Vector3(sc, sc, 1);
                        personFills[i].color = RoleColor(ch.Role);
                        personRings[i].color = ch.Id == HighlightCharacter ? SelectionColor : MoodColor(ch.Mood);
                    }
                }
                tiesShown.AddRange(TiesFor(w, HighlightCharacter, PersonShownSet(w)));
            }
            for (int i = personCount; i < personMarks.Count; i++) personMarks[i].gameObject.SetActive(false);
            EnsureTiePool(tiesShown.Count);
            for (int i = 0; i < tieLines.Count; i++)
            {
                bool on = i < tiesShown.Count;
                tieLines[i].gameObject.SetActive(on);
                if (!on) { tieHeads[i].gameObject.SetActive(false); continue; }
                var t = tiesShown[i];
                Vector2 a = personMarks[personIndex[t.A]].localPosition, b = personMarks[personIndex[t.B]].localPosition;
                var dv = b - a;
                float len = Mathf.Max(1e-4f, dv.magnitude);
                var line = tieLines[i];
                line.localPosition = new Vector3((a.x + b.x) * 0.5f, (a.y + b.y) * 0.5f, -0.02f);
                line.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(dv.y, dv.x) * Mathf.Rad2Deg);
                line.localScale = new Vector3(len, TieWidth, 1);
                tieBodies[i].color = TieColor(t.Kind);
                bool arrow = t.Kind == TieKind.Patron;
                var head = tieHeads[i];
                head.gameObject.SetActive(arrow);
                if (arrow)
                {
                    // The triangle points down (-y); turn it to point along the line, just short of the client's marker.
                    Vector2 dir = dv / len;
                    Vector2 at = b - dir * (PersonRing * 0.5f + ArrowSize * 0.5f);
                    head.transform.localPosition = new Vector3(at.x, at.y, -0.025f);
                    head.transform.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(dv.y, dv.x) * Mathf.Rad2Deg + 90f);
                    head.color = PatronTieColor;
                }
            }
        }

        // ---------- shared definitions (the UI and the check use these too) ----------

        public static Color RoleColor(CharacterRole r) { int i = (int)r; return i >= 0 && i < RoleColors.Length ? RoleColors[i] : NoFaithColor; }

        /// <summary>Mood -1 (red) through 0 (grey) to +1 (green).</summary>
        public static Color MoodColor(double mood) { return Ramp(MoodStops, Mathf.Clamp01((float)((mood + 1) * 0.5))); }

        public static Color TieColor(TieKind k)
        {
            switch (k)
            {
                case TieKind.Spouse: return SpouseTieColor;
                case TieKind.Patron: return PatronTieColor;
                case TieKind.Rival: return RivalTieColor;
                case TieKind.Friend: return FriendTieColor;
                default: return KinTieColor;
            }
        }

        /// <summary>People mode: muted, brighter with more living notables (full at PeopleFullAt).</summary>
        public static Color PeopleDiscColor(int notables) { return Ramp(PeopleStops, Mathf.Clamp01(notables / (float)PeopleFullAt)); }

        /// <summary>Living notables (Active or Imprisoned) whose home is this settlement.</summary>
        public static int LivingNotablesAt(Settlement s)
        {
            int n = 0;
            foreach (var ch in s.Notables) if (ch.Alive && ch.Settlement == s.Id) n++;
            return n;
        }

        /// <summary>The k-th of n markers around a disc (centre c, diameter d), clockwise from the top.</summary>
        public static Vector2 PersonOffset(Vector2 c, float d, int k, int n)
        {
            float r = d * 0.5f + PersonGap;
            float a = Mathf.PI * 0.5f - 2 * Mathf.PI * k / Math.Max(1, n);
            return c + new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r);
        }

        /// <summary>
        /// The notables marked in People mode, by live settlement id (ascending): living characters (Alive) whose home
        /// settlement is live, most standing first (ties: lower id), at most MarkersPerSettlement each.
        /// </summary>
        public static SortedDictionary<int, List<Character>> PeopleShownBySettlement(World w)
        {
            var by = new SortedDictionary<int, List<Character>>();
            foreach (var ch in w.Characters)
            {
                if (!ch.Alive || ch.Settlement <= 0 || ch.Settlement > w.Settlements.Count || !w.Settlements[ch.Settlement - 1].Alive) continue;
                if (!by.TryGetValue(ch.Settlement, out var l)) by[ch.Settlement] = l = new List<Character>();
                l.Add(ch);
            }
            foreach (var l in by.Values)
            {
                l.Sort((a, b) => a.Standing != b.Standing ? b.Standing.CompareTo(a.Standing) : a.Id.CompareTo(b.Id));
                if (l.Count > MarkersPerSettlement) l.RemoveRange(MarkersPerSettlement, l.Count - MarkersPerSettlement);
            }
            return by;
        }

        public static HashSet<int> PersonShownSet(World w)
        {
            var set = new HashSet<int>();
            foreach (var l in PeopleShownBySettlement(w).Values) foreach (var ch in l) set.Add(ch.Id);
            return set;
        }

        /// <summary>Everyone a character has a tie with: Relations, spouse, patron and clients (ascending ids).</summary>
        public static List<int> TieCandidates(Character ch)
        {
            var set = new SortedSet<int>();
            foreach (var r in ch.Relations) if (r.Other > 0 && r.Other != ch.Id) set.Add(r.Other);
            if (ch.SpouseId > 0 && ch.SpouseId != ch.Id) set.Add(ch.SpouseId);
            if (ch.PatronId > 0 && ch.PatronId != ch.Id) set.Add(ch.PatronId);
            foreach (int c in ch.Clients) if (c > 0 && c != ch.Id) set.Add(c);
            return new List<int>(set);
        }

        /// <summary>The bonds between two characters from both sides (a's view: Patron = b is a's patron), merged with
        /// SpouseId, PatronId and Clients.</summary>
        public static Bond BondsBetween(Character a, Character b)
        {
            var ra = RelationSystem.Get(a, b.Id);
            var rb = RelationSystem.Get(b, a.Id);
            Bond f = ra != null ? ra.Bonds : Bond.None;
            if (rb != null)
            {
                var o = rb.Bonds;
                f |= o & (Bond.Kin | Bond.Spouse | Bond.Friend | Bond.Rival);
                if ((o & Bond.Patron) != 0) f |= Bond.Client;
                if ((o & Bond.Client) != 0) f |= Bond.Patron;
            }
            if (a.SpouseId == b.Id || b.SpouseId == a.Id) f |= Bond.Spouse;
            if (a.PatronId == b.Id || b.Clients.Contains(a.Id)) f |= Bond.Patron;
            if (b.PatronId == a.Id || a.Clients.Contains(b.Id)) f |= Bond.Client;
            return f;
        }

        /// <summary>The tie drawn between a and b (the strongest kind), with A the patron for patron ties.</summary>
        public static PeopleTie PairTie(Character a, Character b)
        {
            var f = BondsBetween(a, b);
            var t = new PeopleTie { A = Math.Min(a.Id, b.Id), B = Math.Max(a.Id, b.Id) };
            if ((f & Bond.Spouse) != 0) t.Kind = TieKind.Spouse;
            else if ((f & (Bond.Patron | Bond.Client)) != 0)
            {
                t.Kind = TieKind.Patron;
                bool aPatron = (f & Bond.Client) != 0; // b is a's client
                t.A = aPatron ? a.Id : b.Id; t.B = aPatron ? b.Id : a.Id;
            }
            else if ((f & Bond.Rival) != 0) t.Kind = TieKind.Rival;
            else if ((f & Bond.Friend) != 0) t.Kind = TieKind.Friend;
            else if ((f & Bond.Kin) != 0) t.Kind = TieKind.Kin;
            t.Strength = t.Kind == TieKind.None ? 0 : TieStrength(a, b, t.Kind);
            return t;
        }

        /// <summary>How strong a tie is for the world-wide view: the kind's rank (spouse 5 .. kin 1) plus the mean
        /// absolute opinion of the two sides (strangers' side counts 0).</summary>
        public static double TieStrength(Character a, Character b, TieKind k)
        {
            return (int)k + 0.5 * (Math.Abs(RelationSystem.Opinion(a, b.Id)) + Math.Abs(RelationSystem.Opinion(b, a.Id)));
        }

        /// <summary>
        /// The ties drawn in People mode among the shown notables: with a character selected, theirs (if they are shown);
        /// with none, every related pair's; strongest first (ties: A, then B), at most MaxTiesShown.
        /// </summary>
        public static List<PeopleTie> TiesFor(World w, int selected, HashSet<int> shown)
        {
            var l = new List<PeopleTie>();
            var seen = new HashSet<long>();
            IEnumerable<int> from;
            if (selected > 0) from = shown.Contains(selected) ? new[] { selected } : new int[0];
            else { var ids = new List<int>(shown); ids.Sort(); from = ids; }
            foreach (int id in from)
            {
                var a = w.CharacterById(id);
                foreach (int o in TieCandidates(a))
                {
                    if (o > w.Characters.Count || !shown.Contains(o)) continue;
                    long key = (long)Math.Min(id, o) * 10_000_000 + Math.Max(id, o);
                    if (!seen.Add(key)) continue;
                    var t = PairTie(a, w.CharacterById(o));
                    if (t.Kind != TieKind.None) l.Add(t);
                }
            }
            l.Sort((x, y) => x.Strength != y.Strength ? y.Strength.CompareTo(x.Strength) : x.A != y.A ? x.A.CompareTo(y.A) : x.B.CompareTo(y.B));
            if (l.Count > MaxTiesShown) l.RemoveRange(MaxTiesShown, l.Count - MaxTiesShown);
            return l;
        }
    }
}
