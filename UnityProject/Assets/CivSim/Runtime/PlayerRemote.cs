using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using UnityEngine;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;

namespace CivSim.Viewer
{
    /// <summary>
    /// Playing a built game from outside, one move at a time (6.40; tools/play.py is the other end):
    /// <c>Kleio -kleioRemote &lt;folder&gt;</c>. It reads commands from folder/in/N.txt and answers in folder/out/N.txt.
    /// A command does only what a player's hand can: the pointer and the keys go through the panel's own events, so a control
    /// that is covered, disabled or off the screen does not answer. The world stands still between commands (SimClock.Held), as
    /// the one playing needs time to think, and runs as it would while a command lasts. Every answer tells what went wrong and how long
    /// frames took since the last. Local files only; saves and logs go to the folder, never the player's.
    /// </summary>
    public static class PlayerRemote
    {
        public const string Flag = "-kleioRemote";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Before anything reads the save folder: point it into the session's.</summary>
        public static void Prepare()
        {
            string folder = Arg(Flag);
            if (folder == null) return;
            ViewerApp.SaveFolderOverride = Path.Combine(Path.GetFullPath(folder), "saves");
            Directory.CreateDirectory(ViewerApp.SaveFolderOverride);
        }

        /// <summary>Start listening beside the ordinary start of the game (the start screen comes up as for a player).</summary>
        public static void TryStart(ViewerApp app)
        {
            string folder = Arg(Flag);
            if (folder == null) return;
            Application.runInBackground = true;
            app.StartCoroutine(new Session(app, Path.GetFullPath(folder)).Go());
        }

        sealed class Session
        {
            readonly ViewerApp app;
            readonly string inbox, outbox;
            readonly List<string> errors = new List<string>();
            readonly List<double> frames = new List<double>();
            string worst = ""; double worstMs;
            long last;
            StringBuilder say;
            bool failed, quit;

            public Session(ViewerApp app, string folder)
            {
                this.app = app;
                inbox = Path.Combine(folder, "in"); outbox = Path.Combine(folder, "out");
                Directory.CreateDirectory(inbox); Directory.CreateDirectory(outbox);
                Application.logMessageReceived += (message, stack, type) =>
                {
                    if (type == LogType.Log || type == LogType.Warning && !message.Contains("[CivSim viewer]")) return;
                    if (errors.Count < 50) errors.Add(type + ": " + message + (string.IsNullOrEmpty(stack) ? "" : "\n    " + string.Join("\n    ", stack.Trim().Split('\n').Take(10))));
                };
            }

            ViewerUI UI { get { return app.UI; } }
            World W { get { return app.World; } }
            VisualElement Root { get { return app.Document.rootVisualElement; } }
            VisualElement Tree { get { return Root.panel.visualTree; } }

            public IEnumerator Go()
            {
                for (int n = 1; !quit; n++)
                {
                    string file = Path.Combine(inbox, n + ".txt");
                    app.Clock.Held = true;
                    while (!File.Exists(file)) yield return null;
                    string line = File.ReadAllText(file).Trim();
                    app.Clock.Held = false;
                    say = new StringBuilder(); failed = false;
                    last = Stopwatch.GetTimestamp();
                    // A coroutine's fault would end the session without a word: step it by hand.
                    var stack = new Stack<IEnumerator>(); stack.Push(Run(line));
                    while (stack.Count > 0)
                    {
                        bool more;
                        try { more = stack.Peek().MoveNext(); }
                        catch (Exception e) { Fail("the command threw: " + e); break; }
                        if (!more) { stack.Pop(); continue; }
                        if (stack.Peek().Current is IEnumerator inner) { stack.Push(inner); continue; }
                        yield return null;
                        Measure(line);
                    }
                    app.Clock.Held = true;
                    var reply = new StringBuilder(failed ? "FAILED " : "ok ").Append(line).Append('\n').Append(say).Append(State());
                    string path = Path.Combine(outbox, n + ".txt");
                    File.WriteAllText(path + ".part", reply.ToString());
                    File.Move(path + ".part", path);
                }
                app.LeaveGame();
                Application.Quit(0);
            }

            void Measure(string line)
            {
                long now = Stopwatch.GetTimestamp();
                double ms = (now - last) * 1000.0 / Stopwatch.Frequency;
                last = now;
                frames.Add(ms);
                if (ms > worstMs) { worstMs = ms; worst = Short(line, 40) + (app.SlowestMs > ms / 2 ? ", " + app.SlowestPart + " " + app.SlowestMs.ToString("0", Inv) + " ms" : ""); }
            }

            void Fail(string why) { failed = true; say.AppendLine(why); }

            IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
            IEnumerator Settle() { yield return Frames(20); } // panels fade and slide in

            IEnumerator Run(string line)
            {
                int cut = line.IndexOf(' ');
                string verb = (cut < 0 ? line : line.Substring(0, cut)).ToLowerInvariant(), rest = cut < 0 ? "" : line.Substring(cut + 1).Trim();
                switch (verb)
                {
                    case "state": break;
                    case "look": Look(rest); break;
                    case "lint": Lint(); break;
                    case "click": yield return Click(rest); yield return Settle(); break;
                    case "hover": if (Find(rest, out var at, out _)) { Move(at); yield return Settle(); Look("tips"); } break;
                    case "drag": yield return Drag(rest); yield return Settle(); break;
                    case "scroll": yield return Scroll(rest); yield return Settle(); break;
                    case "type": yield return Type(rest); yield return Settle(); break;
                    case "key": Key(rest); yield return Settle(); break;
                    case "town": yield return Town(rest); yield return Settle(); break;
                    case "wait": yield return Wait(Number(rest, 1)); break;
                    case "run": yield return RunYears(rest); break;
                    case "shot": yield return Shot(rest); break;
                    case "quit": quit = true; break;
                    default: Fail("no such command; there are: state, look [all|tips], lint, click <text | #name | @x,y>, hover <same>, drag x1,y1 x2,y2, scroll <#name | text | @x,y> <lines>, type <#name> <text>, key <Escape | Return | M | ?>, town <name>, wait <seconds>, run <years> [most seconds], shot <file.png>, quit"); break;
                }
            }

            // ---------- what is on the screen ----------

            /// <summary>What an eye could see of an element: its box, cut by whatever clips it. Empty when it is hidden.</summary>
            Rect Seen(VisualElement e)
            {
                var r = e.worldBound;
                if (!(r.width > 0.5f && r.height > 0.5f)) return Rect.zero;
                for (var p = e; p != null; p = p.parent)
                {
                    var s = p.resolvedStyle;
                    if (s.display == DisplayStyle.None || s.visibility == Visibility.Hidden && p == e || s.opacity < 0.05f) return Rect.zero;
                    if (p != e && (p == Tree || p is ScrollView || p.ClassListContains("unity-scroll-view__content-viewport") || p.style.overflow == Overflow.Hidden)) r = Cut(r, p.worldBound);
                    if (r.width <= 0 || r.height <= 0) return Rect.zero;
                }
                return r;
            }

            static Rect Cut(Rect a, Rect b)
            {
                float x = Mathf.Max(a.xMin, b.xMin), y = Mathf.Max(a.yMin, b.yMin);
                return new Rect(x, y, Mathf.Min(a.xMax, b.xMax) - x, Mathf.Min(a.yMax, b.yMax) - y);
            }

            /// <summary>Whether the pointer at this point would reach the element.</summary>
            bool Reaches(VisualElement e, Vector2 at)
            {
                var hit = Root.panel.Pick(at);
                for (var p = hit; p != null; p = p.parent) if (p == e) return true;
                for (var p = e; p != null; p = p.parent) if (p == hit) return hit != Tree && hit != Root; // a label that lets the pointer through to its row
                return false;
            }

            static bool Control(VisualElement e) { return e is Button || e is Toggle || e is Slider || e is SliderInt || e is DropdownField || e is TextField || e is Foldout; }
            static string Kind(VisualElement e) { return e is Button ? "button" : e is Toggle ? "toggle" : e is Slider || e is SliderInt ? "slider" : e is DropdownField ? "dropdown" : e is TextField ? "field" : e is Foldout ? "fold" : "text"; }
            static string Words(VisualElement e)
            {
                switch (e)
                {
                    case Button b:
                        if (!string.IsNullOrWhiteSpace(b.text)) return b.text;
                        var parts = new List<string>(); b.Query<TextElement>().ForEach(t => { if (t != b && !string.IsNullOrWhiteSpace(t.text)) parts.Add(t.text); });
                        return string.Join(" / ", parts);
                    case Toggle t: return (t.label + " " + t.text).Trim() + (t.value ? " [on]" : " [off]");
                    case Slider s: return s.label + " " + s.value.ToString("0.##", Inv) + " of " + s.lowValue.ToString("0.##", Inv) + "-" + s.highValue.ToString("0.##", Inv);
                    case SliderInt s: return s.label + " " + s.value + " of " + s.lowValue + "-" + s.highValue;
                    case DropdownField d: return d.label + " = " + d.value;
                    case TextField f: return f.label + " = \"" + f.value + "\"";
                    case Foldout f: return f.text + (f.value ? " [open]" : " [closed]");
                    case TextElement t: return t.text;
                }
                return "";
            }

            IEnumerable<VisualElement> Shown()
            {
                var all = new List<VisualElement>();
                Tree.Query<VisualElement>().ForEach(e => { if (Control(e) || e is TextElement t && !string.IsNullOrWhiteSpace(t.text)) all.Add(e); });
                foreach (var e in all)
                {
                    if (!Control(e)) { bool part = false; for (var p = e.parent; p != null && !part; p = p.parent) part = Control(p) && !(p is Foldout); if (part) continue; }
                    if (Seen(e).width > 0) yield return e;
                }
            }

            static string Box(Rect r) { return "@" + r.center.x.ToString("0", Inv) + "," + r.center.y.ToString("0", Inv) + " " + r.width.ToString("0", Inv) + "x" + r.height.ToString("0", Inv); }
            static string Short(string s, int n) { s = (s ?? "").Replace("\n", " / "); return s.Length <= n ? s : s.Substring(0, n) + "..."; }

            void Look(string what)
            {
                if (what == "tips")
                {
                    foreach (var e in Shown()) { string n = e.name ?? ""; if (n.IndexOf("hover", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("tip", StringComparison.OrdinalIgnoreCase) >= 0 || e.GetClasses().Any(c => c.Contains("tip") || c.Contains("hover"))) say.AppendLine("  tip: " + Short(Words(e), 400)); }
                    return;
                }
                var size = Tree.worldBound;
                say.AppendLine("screen " + size.width.ToString("0", Inv) + "x" + size.height.ToString("0", Inv) + " (positions; pictures are " + Screen.width + "x" + Screen.height + ")");
                int townNames = 0;
                foreach (var e in Shown())
                {
                    var r = Seen(e);
                    bool covered = !Reaches(e, r.center), control = Control(e);
                    if (!control && what != "all" && e.pickingMode == PickingMode.Ignore && e.GetClasses().Any(c => c.Contains("map-label"))) { townNames++; continue; }
                    if (!control && covered && what != "all" && Root.panel.Pick(r.center) is VisualElement over && over != Tree && over != Root && !over.Contains(e) && e.pickingMode != PickingMode.Ignore) continue; // under an open page
                    say.AppendLine("  " + Kind(e) + (string.IsNullOrEmpty(e.name) || e.name.StartsWith("unity-", StringComparison.Ordinal) ? "" : " #" + e.name) + " \"" + Short(Words(e), what == "all" ? 2000 : 220) + "\" " + Box(r)
                        + (e.enabledInHierarchy ? "" : " disabled") + (control && covered ? " COVERED" : ""));
                }
                if (townNames > 0) say.AppendLine("  (" + townNames + " names on the map; look all lists them)");
            }

            /// <summary>What a careful eye would mark on this screen: words cut off, controls covered, off the edge or too small.</summary>
            void Lint()
            {
                int found = 0; var edge = Tree.worldBound;
                foreach (var e in Shown().ToList())
                {
                    var r = Seen(e); var whole = e.worldBound; bool control = Control(e);
                    string who = Kind(e) + " #" + e.name + " \"" + Short(Words(e), 70) + "\" " + Box(r) + ": ";
                    bool scrolls = e.GetFirstAncestorOfType<ScrollView>() != null;
                    if (e is TextElement t && !(e is Foldout) && t.resolvedStyle.width > 1)
                    {
                        bool wraps = t.resolvedStyle.whiteSpace == WhiteSpace.Normal || t.resolvedStyle.whiteSpace == WhiteSpace.PreWrap;
                        var c = t.contentRect;
                        var need = t.MeasureTextSize(t.text, wraps ? c.width : 0, wraps ? VisualElement.MeasureMode.AtMost : VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
                        if (need.x > c.width + 2 || need.y > c.height + 3) { found++; say.AppendLine("  " + who + "its words need " + need.x.ToString("0", Inv) + "x" + need.y.ToString("0", Inv) + " and have " + c.width.ToString("0", Inv) + "x" + c.height.ToString("0", Inv)); }
                        if (t.resolvedStyle.fontSize < 11) { found++; say.AppendLine("  " + who + "small type, " + t.resolvedStyle.fontSize.ToString("0.#", Inv)); }
                    }
                    if (!scrolls && (whole.xMin < edge.xMin - 1 || whole.yMin < edge.yMin - 1 || whole.xMax > edge.xMax + 1 || whole.yMax > edge.yMax + 1)) { found++; say.AppendLine("  " + who + "runs off the screen"); }
                    if (control && !scrolls && e.enabledInHierarchy && !Reaches(e, r.center)) { found++; say.AppendLine("  " + who + "covered by " + Name(Root.panel.Pick(r.center))); }
                    if (control && e.enabledInHierarchy && !scrolls && (whole.height < 18 || whole.width < 18)) { found++; say.AppendLine("  " + who + "a small target"); }
                }
                say.AppendLine(found + " marks");
            }

            static string Name(VisualElement e) { return e == null ? "nothing" : string.IsNullOrEmpty(e.name) ? e.GetType().Name + "." + string.Join(".", e.GetClasses()) : "#" + e.name; }

            // ---------- the player's hand ----------

            /// <summary>Where the words, the name or the point is, or a failure with the reason.</summary>
            bool Find(string what, out Vector2 at, out VisualElement e)
            {
                at = Vector2.zero; e = null;
                if (what.StartsWith("@", StringComparison.Ordinal))
                {
                    if (Point(what.Substring(1), out at)) { e = Root.panel.Pick(at); return true; }
                    Fail("a point is @x,y"); return false;
                }
                List<VisualElement> there;
                if (what.StartsWith("#", StringComparison.Ordinal))
                {
                    there = new List<VisualElement>();
                    Tree.Query<VisualElement>(what.Substring(1)).ForEach(there.Add);
                    if (there.Count == 0) { Fail("nothing is named " + what); return false; }
                    there = there.Where(x => Seen(x).width > 0).ToList();
                    if (there.Count == 0) { Fail(what + " is not on the screen"); return false; }
                }
                else
                {
                    var shown = Shown().Select(x => (x, w: (Words(x) ?? "").Trim())).ToList();
                    there = shown.Where(s => string.Equals(s.w, what, StringComparison.OrdinalIgnoreCase)).Select(s => s.x).ToList();
                    if (there.Count == 0) there = shown.Where(s => s.w.StartsWith(what, StringComparison.OrdinalIgnoreCase)).Select(s => s.x).ToList();
                    if (there.Count == 0) there = shown.Where(s => s.w.IndexOf(what, StringComparison.OrdinalIgnoreCase) >= 0).Select(s => s.x).ToList();
                    if (there.Count == 0) { Fail("no words \"" + what + "\" on the screen"); return false; }
                    if (there.Count > 1) { there = there.OrderByDescending(x => Reaches(x, Seen(x).center)).ThenByDescending(Control).ToList(); say.AppendLine(there.Count + " places say that; took " + Box(Seen(there[0]))); }
                }
                e = there[0];
                at = Seen(e).center;
                if (e is Toggle && e.worldBound.width > 60) { var mark = e.Q(className: "unity-toggle__checkmark"); if (mark != null && Seen(mark).width > 0) at = Seen(mark).center; }
                if (!Reaches(e, at)) { Fail(Name(e) + " at " + Box(Seen(e)) + " is covered by " + Name(Root.panel.Pick(at))); return false; }
                if (!e.enabledInHierarchy) { Fail(Name(e) + " is disabled"); return false; }
                return true;
            }

            static bool Point(string s, out Vector2 at)
            {
                var p = s.Split(','); at = Vector2.zero;
                if (p.Length != 2 || !float.TryParse(p[0], NumberStyles.Float, Inv, out float x) || !float.TryParse(p[1], NumberStyles.Float, Inv, out float y)) return false;
                at = new Vector2(x, y); return true;
            }

            void Pointer(EventType type, Vector2 at)
            {
                var ev = new Event { type = type, mousePosition = at, button = 0, clickCount = type == EventType.MouseMove ? 0 : 1 };
                VisualElement to = Root.panel.GetCapturingElement(PointerId.mousePointerId) as VisualElement ?? Root.panel.Pick(at) ?? Tree;
                EventBase e = type == EventType.MouseDown ? PointerDownEvent.GetPooled(ev) : type == EventType.MouseUp ? (EventBase)PointerUpEvent.GetPooled(ev) : PointerMoveEvent.GetPooled(ev);
                using (e) { e.target = to; to.SendEvent(e); }
            }

            void Move(Vector2 at) { Pointer(EventType.MouseMove, at); }

            IEnumerator Press(Vector2 at)
            {
                Move(at); yield return Frames(2);
                Pointer(EventType.MouseDown, at); yield return Frames(3);
                Pointer(EventType.MouseUp, at);
            }

            IEnumerator Click(string what)
            {
                if (!Find(what, out var at, out var e)) yield break;
                say.AppendLine("clicked " + Name(e) + " at " + at.x.ToString("0", Inv) + "," + at.y.ToString("0", Inv));
                yield return Press(at);
            }

            IEnumerator Drag(string rest)
            {
                var p = rest.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length != 2 || !Point(p[0].TrimStart('@'), out var a) || !Point(p[1].TrimStart('@'), out var b)) { Fail("drag x1,y1 x2,y2"); yield break; }
                Move(a); yield return Frames(2);
                Pointer(EventType.MouseDown, a);
                for (int i = 1; i <= 8; i++) { yield return Frames(1); Pointer(EventType.MouseDrag, Vector2.Lerp(a, b, i / 8f)); }
                yield return Frames(2);
                Pointer(EventType.MouseUp, b);
            }

            IEnumerator Scroll(string rest)
            {
                int cut = rest.LastIndexOf(' ');
                if (cut < 0 || !float.TryParse(rest.Substring(cut + 1), NumberStyles.Float, Inv, out float lines)) { Fail("scroll <where> <lines, down is positive>"); yield break; }
                if (!Find(rest.Substring(0, cut), out var at, out _)) yield break;
                var to = Root.panel.Pick(at) ?? Tree;
                var view = to as ScrollView ?? to.GetFirstAncestorOfType<ScrollView>();
                if (view == null) { Fail("nothing scrolls there"); yield break; }
                float before = view.scrollOffset.y;
                for (int i = 0; i < Mathf.CeilToInt(Mathf.Abs(lines) / 3f); i++)
                {
                    using (var e = WheelEvent.GetPooled(new Event { type = EventType.ScrollWheel, mousePosition = at, delta = new Vector2(0, Mathf.Sign(lines) * 3) })) { e.target = to; to.SendEvent(e); }
                    yield return Frames(1);
                }
                yield return Frames(10);
                say.AppendLine("scrolled #" + view.name + " from " + before.ToString("0", Inv) + " to " + view.scrollOffset.y.ToString("0", Inv) + " of " + view.verticalScroller.highValue.ToString("0", Inv));
            }

            IEnumerator Type(string rest)
            {
                int cut = rest.IndexOf(' ');
                string where = cut < 0 ? rest : rest.Substring(0, cut), text = cut < 0 ? "" : rest.Substring(cut + 1);
                if (!Find(where, out var at, out var e)) yield break;
                var field = e as TextField ?? e.GetFirstAncestorOfType<TextField>() ?? e.Q<TextField>();
                if (field == null) { Fail(where + " is not a field"); yield break; }
                yield return Press(at);
                field.Focus(); yield return Frames(2);
                for (int i = 0; i <= text.Length; i++) { field.value = text.Substring(0, i); yield return Frames(1); } // letter by letter, as lists narrow
            }

            void Key(string name)
            {
                char c = '\0'; KeyCode k;
                if (name == "?") { k = KeyCode.Slash; c = '?'; }
                else if (!Enum.TryParse(name, true, out k)) { Fail("no key " + name); return; }
                else if (name.Length == 1) c = char.ToLowerInvariant(name[0]);
                var to = Root.focusController.focusedElement as VisualElement ?? Tree;
                using (var e = KeyDownEvent.GetPooled(c, k, EventModifiers.None)) { e.target = to; to.SendEvent(e); }
                using (var e = KeyUpEvent.GetPooled(c, k, EventModifiers.None)) { e.target = to; to.SendEvent(e); }
            }

            IEnumerator Town(string name)
            {
                var s = W == null ? null : W.Settlements.FirstOrDefault(x => x.Alive && string.Equals(Names.Settlement(W, x.Id), name, StringComparison.OrdinalIgnoreCase));
                if (s == null) { Fail("no living town " + name); yield break; }
                int site = -1; for (int i = 0; i < W.Sites.Count; i++) if (app.Map.PickSettlement(W, app.Map.DiscCentre(i)) == s.Id) { site = i; break; }
                if (site < 0) { Fail(name + " can't be picked on the map: another town lies over it"); yield break; }
                var p = app.Map.MapToScreen(app.Map.DiscCentre(site)); var size = Tree.worldBound;
                var at = new Vector2(p.x / Screen.width * size.width, (Screen.height - p.y) / Screen.height * size.height);
                if (Root.panel.Pick(at) != UI.MapArea) { Fail(name + " at " + at.x.ToString("0", Inv) + "," + at.y.ToString("0", Inv) + " is covered by " + Name(Root.panel.Pick(at))); yield break; }
                yield return Press(at);
                say.AppendLine("clicked " + name + " at " + at.x.ToString("0", Inv) + "," + at.y.ToString("0", Inv) + (app.SelectedSettlement == s.Id ? "" : ", but it is not selected"));
            }

            IEnumerator Wait(double seconds)
            {
                var w = Stopwatch.StartNew();
                while (w.Elapsed.TotalSeconds < seconds) yield return null;
            }

            /// <summary>Let time run as it is set until so many years have passed; it ends early when the game stops the clock.</summary>
            IEnumerator RunYears(string rest)
            {
                var p = rest.Split(' ');
                double years = Number(p[0], 1), most = p.Length > 1 ? Number(p[1], 45) : 45;
                if (W == null) { Fail("no world"); yield break; }
                if (!app.Clock.Playing) { Fail("time stands still: press Play first"); yield break; }
                var world = W; int from = W.Season; var w = Stopwatch.StartNew();
                while (W == world && W.Season - from < years * 4 && w.Elapsed.TotalSeconds < most && app.Clock.Playing && !UI.BannerShown) yield return null;
                say.AppendLine("ran " + ((W.Season - from) / 4.0).ToString("0.##", Inv) + " years in " + w.Elapsed.TotalSeconds.ToString("0.0", Inv) + " s" + (W != world ? "; the world changed" : UI.BannerShown ? "; stopped at the banner" : !app.Clock.Playing ? "; the game stopped the clock" : ""));
            }

            IEnumerator Shot(string path)
            {
                if (path.Length == 0 || Application.isBatchMode) { Fail(path.Length == 0 ? "shot <file.png>" : "no pictures without a window"); yield break; }
                path = Path.GetFullPath(path);
                if (File.Exists(path)) File.Delete(path);
                ScreenCapture.CaptureScreenshot(path);
                for (int i = 0; i < 300 && !File.Exists(path); i++) yield return null;
                yield return Frames(3);
                if (File.Exists(path)) say.AppendLine("picture: " + path); else Fail("no picture was written");
            }

            // ---------- the footer of every answer ----------

            string State()
            {
                var b = new StringBuilder("---\n");
                if (W != null)
                {
                    b.Append("year ").Append(W.Year).Append(", season ").Append(W.Season % 4 + 1).Append(" of 4, seed ").Append(app.Seed).Append(", ").Append(W.Population.ToString("N0", Inv)).Append(" people in ").Append(W.Settlements.Count(s => s.Alive)).Append(" towns; ")
                        .Append(app.Clock.Playing ? "running" : "paused").Append(app.Clock.FastForward ? " as fast as it can" : " at " + app.Clock.SeasonsPerSecond.ToString("0.#", Inv) + " seasons a second").Append('\n');
                    b.Append("influence ").Append(W.Player.Influence.ToString("0.0", Inv)).Append(" of ").Append(W.Player.InfluenceMax.ToString("0", Inv)).Append(", ").Append(W.Player.Interventions.Count).Append(" acts, storyteller ").Append(W.Player.Storyteller);
                    var g = W.Player.Scenario;
                    if (g != null) b.Append("; goal ").Append(g.Id).Append(": ").Append((g.Progress * 100).ToString("0", Inv)).Append("%, ends in year ").Append(World.YearOf(g.EndSeason)).Append(g.Outcome > 0 ? ", WON" : g.Outcome < 0 ? ", LOST" : "").Append(g.Waiting ? ", waiting" : "");
                    b.Append('\n');
                }
                var sel = W != null && app.SelectedSettlement > 0 && app.SelectedSettlement <= W.Settlements.Count ? Names.Settlement(W, app.SelectedSettlement) : "none";
                b.Append("showing: ").Append(UI.GuideShown ? "guide, " : "").Append(UI.SettingsShown ? "settings, " : "").Append(UI.MenuShown ? "start menu, " : "").Append(UI.PauseShown ? "pause menu, " : "").Append(UI.BannerShown ? "banner, " : "").Append(app.Generating ? "building a world, " : "")
                    .Append("tab ").Append(UI.CurrentTab).Append(", map ").Append(app.Map.Mode).Append(", town ").Append(sel).Append(", skin ").Append(Skins.Current.Id).Append('\n');
                if (frames.Count > 0)
                {
                    var f = frames.OrderBy(x => x).ToList();
                    b.Append("frames since the last answer: ").Append(f.Count).Append(", median ").Append(f[f.Count / 2].ToString("0.0", Inv)).Append(" ms, 99th percentile ").Append(f[Math.Min(f.Count - 1, (int)(f.Count * 0.99))].ToString("0", Inv)).Append(", worst ").Append(worstMs.ToString("0", Inv)).Append(" (").Append(worst).Append("); ");
                }
                b.Append(GC.GetTotalMemory(false) / 1048576).Append(" MB managed, ").Append(Watchdog.Stalls).Append(" stalls, ").Append(app.Faults).Append(" faults\n");
                foreach (var e in errors) b.Append("ERROR ").Append(e).Append('\n');
                errors.Clear(); frames.Clear(); worst = ""; worstMs = 0;
                return b.ToString();
            }

            static double Number(string s, double otherwise) { return double.TryParse(s, NumberStyles.Float, Inv, out double v) ? v : otherwise; }
        }

        static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
            return null;
        }
    }
}
