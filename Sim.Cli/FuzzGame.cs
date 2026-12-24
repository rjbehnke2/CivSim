using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Threading;
using CivSim.Core.Characters;
using CivSim.Core.Data;
using CivSim.Core.Definitions;
using CivSim.Core.Player;
using CivSim.Core.Rng;
using CivSim.Core.Save;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

/// <summary>What a fuzzed game is like. Everything a game does follows from these and its seed, never from timing, so
/// the same options play the same game again.</summary>
public sealed class FuzzOptions
{
    public ulong Seed = 1;
    /// <summary>Years to play after the warm-up.</summary>
    public int Years = 200;
    public int Warmup = 60;
    /// <summary>A scenario id, "free", or null: the seed decides, and it changes now and then. One given is started again once over.</summary>
    public string Scenario;
    /// <summary>Settlements at the start (0: the seed decides, usually the game's 50).</summary>
    public int Settlements;
    /// <summary>normal (the game's own influence) or rich (influence to act many times a year); null: the seed decides.</summary>
    public string Profile;
    /// <summary>Data pack the world is made with; the caller installs it (DataPack.Apply) first.</summary>
    public JsonValue Pack;
    /// <summary>A step longer than this is a hang, in seconds.</summary>
    public double LimitSeconds = 60;
    /// <summary>Play on from this save instead of a new world.</summary>
    public SaveGame From;
    /// <summary>Whether to replay the whole game from its seed at the end and compare.</summary>
    public bool Replay = true;
}

/// <summary>
/// One fuzzed game (DESIGN 6.38): a world played by a random, often adversarial player who acts, forecasts, reads the
/// story, saves, loads, rewinds and branches, with every step timed and the world's invariants checked every year.
/// Run plays it on a thread of its own and watches it: a step past the limit is reported as a hang (the thread, which
/// nothing can stop, is left behind in the background). Used by `civsim fuzz` and by the tests (FuzzTests).
/// </summary>
public sealed class FuzzGame
{
    private const ulong Tag = 0xF022;
    private readonly FuzzOptions _o;
    private readonly Pcg32 _r;
    private World _w;

    /// <summary>What went wrong, or null. One line, then details.</summary>
    public volatile string Failure;
    public bool Hung;
    /// <summary>The player's choices as a save without snapshots: loading it plays the game again up to its last save.</summary>
    public SaveGame LastSave { get { return _last; } }
    /// <summary>The step under way, and the part of a season's step last finished.</summary>
    private volatile string _step = "starting", _part = "";
    private long _stepStart;

    /// <summary>Every choice and operation in order, newest last.</summary>
    public readonly List<string> Actions = new List<string>();
    /// <summary>Per kind of step: how many, the total and the worst time in ms, and when that was.</summary>
    public readonly SortedDictionary<string, Timing> Times = new SortedDictionary<string, Timing>(StringComparer.Ordinal);
    public sealed class Timing { public int N; public double Total, Worst; public string When; }
    public int Seasons, Acted, Refused, Forecasts, Loads, Rewinds, EndYear;
    public long HeapBytes, SaveBytes;
    public ulong Hash;
    public string Title;

    // The hash at each season on the branch being played, for loads and rewinds.
    private readonly Dictionary<int, ulong> _hashes = new Dictionary<int, ulong>();
    private SaveGame _last;

    public FuzzGame(FuzzOptions o) { _o = o; _r = new Pcg32(SeedMix.Of(o.Seed, Tag)); }

    /// <summary>Plays the game, watched. True if nothing went wrong.</summary>
    public bool Run()
    {
        Interlocked.Exchange(ref _stepStart, Stopwatch.GetTimestamp());
        var t = new Thread(Body, 16 << 20) { IsBackground = true, Name = "fuzz " + _o.Seed };
        t.Start();
        while (!t.Join(100))
        {
            double s = (Stopwatch.GetTimestamp() - Interlocked.Read(ref _stepStart)) / (double)Stopwatch.Frequency;
            if (s <= _o.LimitSeconds) continue;
            Hung = true;
            Failure = "HANG: '" + _step + "' still running after " + s.ToString("F0", CultureInfo.InvariantCulture) + " s" + (_part != "" ? " (last part finished: " + _part + ")" : "");
            break;
        }
        return Failure == null;
    }

    private void Body()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Simulator.Probe = p => _part = p;
        try { Play(); }
        catch (FuzzFailure e) { Fail(e.Message); }
        catch (Exception e) { Fail("EXCEPTION in '" + _step + "': " + e); }
        finally { Simulator.Probe = null; }
    }

    private void Fail(string what) { if (Failure == null) Failure = what + (_w != null ? "\n  at season " + _w.Season + " (year " + _w.Year + ")" : ""); }

    private sealed class FuzzFailure : Exception { public FuzzFailure(string m) : base(m) { } }

    private static void Must(bool ok, string what) { if (!ok) throw new FuzzFailure("INVARIANT: " + what); }

    /// <summary>Runs one timed step.</summary>
    private T Timed<T>(string kind, Func<T> f)
    {
        _part = ""; _step = kind + (_w != null ? " at season " + _w.Season : "");
        long t0 = Stopwatch.GetTimestamp();
        Interlocked.Exchange(ref _stepStart, t0);
        var r = f();
        double ms = 1000.0 * (Stopwatch.GetTimestamp() - t0) / Stopwatch.Frequency;
        if (!Times.TryGetValue(kind, out var x)) Times[kind] = x = new Timing();
        x.N++; x.Total += ms;
        if (ms > x.Worst) { x.Worst = ms; x.When = "year " + (_w != null ? _w.Year : 0); }
        Interlocked.Exchange(ref _stepStart, Stopwatch.GetTimestamp());
        _step = "after " + _step;
        return r;
    }

    private void Timed(string kind, Action f) { Timed(kind, () => { f(); return 0; }); }

    private void Note(string s) { lock (Actions) Actions.Add((_w != null ? "s" + _w.Season + " " : "") + s); }

    private bool Chance(double p) { return _r.NextDouble() < p; }
    private T Pick<T>(IList<T> l) { return l[_r.NextInt(l.Count)]; }

    // ---------- the game ----------

    private void Play()
    {
        // Draws are taken in a fixed order, whatever the options fix.
        int[] sizes = { 50, 50, 50, 50, 30, 12, 5, 2, 1, 80 };
        int n = Pick(sizes);
        if (_o.Settlements > 0) n = _o.Settlements;
        string profile = Chance(0.5) ? "normal" : "rich";
        if (_o.Profile != null) profile = _o.Profile;
        var ids = new List<string>();
        foreach (var d in Scenarios.All) ids.Add(d.Id);
        ids.Add("free");
        string scenario = Pick(ids);
        if (_o.Scenario != null) scenario = _o.Scenario;
        int style = _r.NextInt(6);
        Title = "seed " + _o.Seed + ": " + n + " settlements, " + scenario + ", " + profile + ", player " + Styles[style];

        if (_o.From != null)
        {
            Title = "seed " + _o.Seed + ": from a save at season " + _o.From.Season + ", player " + Styles[style];
            _w = Timed("load", () => Replay.Load(_o.From));
            _last = SaveGame.Of(_w, _o.From.Data, null, true, _o.From.Snapshots);
        }
        else
        {
            var p = DataPack.Params(_o.Pack, new SimParams());
            p.Settlements = n;
            if (profile == "rich") { p.PlayerInfluenceRate = 400; p.PlayerInfluenceMax = 1000; p.PlayerInfluenceStart = 1000; }
            var defs = _o.Pack == null ? DefaultDefs.Create() : DataPack.Check(_o.Pack);
            _w = Timed("create", () => World.Create(defs, p, _o.Seed));
            Check();
            for (int s = 0; s < 4 * _o.Warmup; s++) Step();
            if (scenario != "free") StartScenario(scenario, 0);
            _last = Save();
        }
        _hashes[_w.Season] = _w.StateHash();

        int end = _w.Season + 4 * _o.Years, steps = 0;
        long spam = _r.NextUInt();
        var hot = Target(); // the town a spiteful player keeps coming back to
        while (_w.Season < end && steps++ < 6 * _o.Years) // rewinds give some years back
        {
            Player(style, ref hot, spam);
            if (_o.Scenario != null) { if (_w.Player.Scenario == null || _w.Player.Scenario.Outcome != 0 && Chance(0.05)) { if (scenario != "free") StartScenario(scenario, 0); } }
            else if (Chance(0.01)) { var id = Pick(ids); if (id == "free") { Note("stop the scenario"); Scenarios.Stop(_w); } else StartScenario(id, Chance(0.3) ? _r.NextInt(80) - 3 : 0); }
            if (Chance(0.01)) { var m = (StorytellerMode)_r.NextInt(4); Note("storyteller " + m); PlayerSystem.SetStoryteller(_w, m); }
            if (Chance(0.05)) ReadStory();
            if (Chance(0.02)) { _last = Save(); if (Chance(0.6)) Load(); }
            if (Chance(0.004)) Rewind();
            Step();
            if (World.SeasonOfYear(_w.Season) == 0) { Check(); _hashes[_w.Season] = _w.StateHash(); }
        }
        ReadStory();
        EndYear = _w.Year; Hash = _w.StateHash();
        _last = Save();
        SaveBytes = _last.Snapshots.Count > 0 ? _last.Write().Length : 0;
        HeapBytes = GC.GetTotalMemory(false);
        if (_o.Replay)
        {
            // Everything above went through saves, loads and rewinds; the seed and the log alone must give the same world.
            var g = _last;
            Note("replay from the start");
            var w = Timed("replay begin", () => Replay.Begin(g));
            Replay.To(g, g.Season, w, x => Timed("replay season", () => Simulator.Step(x)));
            if (w.StateHash() != g.Hash || !Same(w, _w)) throw new FuzzFailure("DIVERGED: replayed from the start " + w.StateHash().ToString("x16") + ", played through saves and loads " + g.Hash.ToString("x16") + FirstDifference(w, _w));
        }
    }

    private void Step()
    {
        Timed("season", () => Simulator.Step(_w));
        Seasons++;
    }

    private void StartScenario(string id, int target)
    {
        string why = null;
        bool can = Timed("scenario", () => target != 0 ? Scenarios.Valid(_w, id, target, out why) : Scenarios.Available(_w, id, out why));
        var st = Timed("scenario", () => Scenarios.Start(_w, id, target));
        Note("scenario " + id + " at " + target + (st == null ? " refused: " + why : ""));
        Must((st != null) == can || (st != null && id == Scenarios.Dynasty), "scenario " + id + " at " + target + ": available " + can + ", started " + (st != null));
        Timed("scenario text", () => { if (st != null) Scenarios.Describe(_w, st); });
    }

    // ---------- the player ----------

    private static readonly string[] Styles = { "random", "spiteful", "warmonger", "patron", "idle", "road builder" };
    private static readonly int LeverCount = Enum.GetValues(typeof(LeverKind)).Length;

    private int Target() { var l = Living(); return l.Count == 0 ? 0 : Pick(l).Id; }

    private List<Settlement> Living() { var l = new List<Settlement>(); foreach (var s in _w.Settlements) if (s.Alive && s.Population > 0) l.Add(s); return l; }

    private void Player(int style, ref int hot, long spam)
    {
        if (style == 4 && !Chance(0.02)) return;
        int tries = style == 1 || style == 2 || style == 5 ? 4 : Chance(0.4) ? 2 : 0;
        if (hot > 0 && hot <= _w.Settlements.Count && _w.Settlements[hot - 1].Abandoned) hot = Target();
        for (int i = 0; i < tries; i++)
        {
            LeverKind k = (LeverKind)_r.NextInt(LeverCount);
            if (style == 1 && Chance(0.8)) k = Pick(new[] { LeverKind.Plague, LeverKind.Flood, LeverKind.Drought, LeverKind.ExhaustSoil, LeverKind.HarshWinter, LeverKind.Curse, LeverKind.ClosePass, LeverKind.ExhaustDeposit });
            if (style == 2 && Chance(0.8)) k = Pick(new[] { LeverKind.Provoke, LeverKind.Mutiny, LeverKind.RulerDeath, LeverKind.Omen, LeverKind.Whisper });
            if (style == 3 && Chance(0.8)) k = Pick(new[] { LeverKind.Bounty, LeverKind.EnrichSoil, LeverKind.EasePlague, LeverKind.Raise, LeverKind.Inspire, LeverKind.Vision, LeverKind.RevealDeposit });
            if (style == 5 && Chance(0.8)) k = Pick(new[] { LeverKind.OpenPass, LeverKind.ClosePass, LeverKind.OpenPass, LeverKind.Contingency, LeverKind.Prophecy });
            Try(Chance(0.12) ? Wild(k) : Plan(k, style == 1 ? hot : 0, 0));
        }
    }

    /// <summary>Forecasts, checks and carries out a plan. The forecast must not move the world, and the checks and the
    /// act must agree.</summary>
    private void Try(InterventionPlan plan)
    {
        if (plan == null) return;
        string text = PlanText(plan);
        Note(text);
        bool pure = Chance(0.05);
        ulong h = pure ? _w.StateHash() : 0;
        if (Chance(0.5))
        {
            var f = Timed("forecast", () => PlayerSystem.Preview(_w, plan));
            Forecasts++;
            Must(f != null && Fin(f.Deaths) && Fin(f.FamineRisk) && Fin(f.Grievance) && Fin(f.UnrestRisk), "the forecast of " + text + " is not a number");
            Timed("forecast text", () => Consequences.DescribeForecast(_w, plan));
        }
        Timed("check", () => PlayerSystem.Reach(_w, plan));
        bool ok = Timed("check", () => PlayerSystem.Check(_w, plan, out _));
        if (pure) Must(_w.StateHash() == h, "forecasting or checking " + text + " changed the world");
        var iv = Timed("act", () => PlayerSystem.Apply(_w, plan));
        Must((iv != null) == ok, text + ": check says " + ok + ", apply " + (iv != null ? "went through" : "refused"));
        if (iv != null) Acted++; else Refused++;
        if (iv == null) { lock (Actions) Actions[Actions.Count - 1] += " (refused)"; }
        Must(Fin(_w.Player.Influence) && _w.Player.Influence > -1e-6, "influence " + _w.Player.Influence + " after " + text);
    }

    private static string PlanText(InterventionPlan p) { return ObjectJson.Write(p, new InterventionPlan()).Write(false); }

    /// <summary>A plan a player could make in the viewer: targets that exist, values within the lever's ranges.</summary>
    private InterventionPlan Plan(LeverKind k, int town, int depth)
    {
        var d = PlayerSystem.Def(k);
        double[] strengths = { 0, 0.5, 1, _r.NextDouble() };
        var plan = new InterventionPlan { Kind = k, Strength = Pick(strengths), Years = d.MaxYears == 0 ? 0 : 1 + _r.NextInt(d.MaxYears), Radius = _r.NextInt(d.MaxRadius + 1) };
        var towns = Living();
        if (towns.Count == 0) return null;
        plan.Settlement = town > 0 ? town : Pick(towns).Id;
        var people = new List<Character>();
        foreach (var s in towns) foreach (var c in s.Notables) if (c.Status == CharacterStatus.Active) people.Add(c);
        var pols = new List<int>();
        foreach (var pol in _w.Polities) if (!pol.Ended) pols.Add(pol.Id);
        switch (d.Target)
        {
            case LeverTarget.Link:
                if (k == LeverKind.OpenPass) plan.Other = Pick(towns).Id;
                else { var l = new List<int>(); foreach (var (o, _) in Links.Neighbours(_w, _w.Settlements[plan.Settlement - 1])) l.Add(o.Id); if (l.Count == 0) return null; plan.Other = Pick(l); }
                break;
            case LeverTarget.Character:
                if (people.Count == 0) return null;
                plan.Character = Pick(people).Id;
                if (k == LeverKind.Mutiny) foreach (var war in _w.Wars) if (!war.Ended && war.AttackerGeneral > 0) plan.Character = war.AttackerGeneral;
                plan.Ambition = (AmbitionKind)_r.NextInt(7);
                plan.GrudgeKind = (GrudgeTarget)_r.NextInt(3);
                plan.GrudgeTarget = plan.GrudgeKind == GrudgeTarget.Polity ? (pols.Count > 0 ? Pick(pols) : 0) : Pick(people).Id;
                plan.Idea = Chance(0.3) || _w.Ideas.Count == 0 ? 0 : 1 + _r.NextInt(_w.Ideas.Count);
                break;
            case LeverTarget.Polity:
                if (pols.Count == 0) return null;
                plan.Polity = Pick(pols); plan.OtherPolity = k == LeverKind.Provoke ? Pick(pols) : 0;
                plan.Sign = Chance(0.5) ? 1 : -1;
                break;
            case LeverTarget.House:
                if (people.Count == 0) return null;
                { var c = Pick(people); plan.House = c.HouseId > 0 ? c.HouseId : c.Id; }
                break;
        }
        if (k == LeverKind.RevealDeposit || k == LeverKind.ExhaustDeposit) plan.Commodity = _r.NextInt(Commodities.Count + 1) - 1;
        if (k == LeverKind.Prophecy || k == LeverKind.Contingency) plan.Condition = _r.NextInt(9);
        if (k == LeverKind.Contingency) { if (depth > 0) return null; plan.Then = Plan((LeverKind)_r.NextInt(LeverCount), 0, depth + 1); }
        return plan;
    }

    /// <summary>A plan with values from anywhere: it must be refused or carried out, never throw or hang.</summary>
    private InterventionPlan Wild(LeverKind k)
    {
        int I() { switch (_r.NextInt(8)) { case 0: return -1; case 1: return 0; case 2: return int.MaxValue; case 3: return int.MinValue; case 4: return 1000 + _r.NextInt(1000); default: return _r.NextInt(60); } }
        double D() { switch (_r.NextInt(7)) { case 0: return double.NaN; case 1: return double.PositiveInfinity; case 2: return -1; case 3: return 2; default: return _r.NextDouble(); } }
        return new InterventionPlan
        {
            Kind = k, Settlement = I(), Other = I(), Character = I(), Strength = D(), Years = Chance(0.7) ? _r.NextInt(6) : I(), Radius = Chance(0.7) ? _r.NextInt(3) : I(),
            Ambition = (AmbitionKind)_r.NextInt(7), GrudgeKind = (GrudgeTarget)_r.NextInt(3), GrudgeTarget = I(), Idea = I(), Commodity = I(), Polity = I(), OtherPolity = I(),
            House = I(), Condition = Chance(0.7) ? _r.NextInt(9) : I(), Sign = Chance(0.5) ? -1 : D(), Then = Chance(0.3) ? Plan((LeverKind)_r.NextInt(LeverCount), 0, 0) : null,
        };
    }

    // ---------- saves ----------

    private SaveGame Save()
    {
        Note("save");
        var kept = _last != null ? new List<Snapshot>(_last.Snapshots) : new List<Snapshot>();
        SnapshotKeeper.Thin(kept, _w.Season, 2); // as a keeper's thin out, on a shorter scale: rewinds land in thinned stretches too
        var g = Timed("save", () => SaveGame.Of(_w, _o.Pack, null, true, kept));
        return g;
    }

    private void Load()
    {
        Note("write, read and load the save");
        var text = Timed("save write", () => _last.Write());
        var g = Timed("save parse", () => SaveGame.Parse(text));
        var w = Timed("load", () => Replay.Load(g));
        Must(w.StateHash() == _w.StateHash(), "the save doesn't load to the world saved");
        // Step both once: a restored world must also go on alike, not only hash alike.
        var twin = Timed("clone", () => Snapshot.Clone(_w));
        for (int i = 0; i < 5; i++) { Timed("season", () => Simulator.Step(w)); Timed("season", () => Simulator.Step(twin)); }
        Must(w.StateHash() == twin.StateHash() && Same(w, twin), "five seasons after loading, the loaded world differs from the one played on" + FirstDifference(w, twin));
        _w = Timed("load", () => Replay.Load(g));
        _last = g; Loads++;
    }

    /// <summary>Whether two worlds are alike in every field, not only those the hash covers (memos aside).
    /// Not for a game from an old save: its snapshots hold what the old build wrote, as 0/0 prices in emptied towns.</summary>
    private static bool Same(World a, World b) { return a.OldEmptyTowns || Snapshot.Take(a).Data.AsSpan().SequenceEqual(Snapshot.Take(b).Data) || FirstField(a, b) == null; }

    private void Rewind()
    {
        if (_last == null || _hashes.Count < 2) return;
        var g = Save();
        int back = _w.Season - 4 * _r.NextInt(30), first = int.MaxValue;
        foreach (var s in g.Snapshots) first = Math.Min(first, s.Season);
        int to = Math.Max(back, first); // no further than the first snapshot: from there it is quick
        if (to >= _w.Season || World.SeasonOfYear(to) != 0) return;
        Note("rewind to season " + to);
        var cut = Timed("rewind", () => Replay.Rewind(g, to));
        _w = Timed("load", () => Replay.Load(cut));
        if (_hashes.TryGetValue(to, out var h)) Must(_w.StateHash() == h || _w.Player.Log.Count > 0 && _w.Player.Log[_w.Player.Log.Count - 1].Season == to, "rewinding to season " + to + " gives another world");
        var gone = new List<int>();
        foreach (var k in _hashes.Keys) if (k > to) gone.Add(k);
        foreach (int k in gone) _hashes.Remove(k);
        _last = cut; Rewinds++;
    }

    // ---------- reading the story, as the viewer does ----------

    private void ReadStory()
    {
        var x = Timed("story index", () => new StoryIndex(_w));
        if (_w.Chronicle.Count > 0)
            for (int i = 0; i < 6; i++)
            {
                var e = i < 3 ? _w.Chronicle[_w.Chronicle.Count - 1 - _r.NextInt(Math.Min(200, _w.Chronicle.Count))] : Pick(_w.Chronicle);
                bool pv = Chance(0.5);
                _step = "why event " + e.Id;
                Timed("why", () => Explain.Why(x, e.Id, playerView: pv));
                Timed("roots", () => Consequences.Roots(x, e.Id));
                Timed("event text", () => { EventText.Sentence(x, e, -1, pv); EventText.Short(x, e, e.Settlement, pv); });
            }
        if (_w.Characters.Count > 0) for (int i = 0; i < 4; i++) { var c = Pick(_w.Characters); Timed("biography", () => Biography.Of(x, c.Id)); }
        int town = Chance(0.5) ? 0 : 1 + _r.NextInt(_w.Settlements.Count);
        Timed("timeline", () => Timeline.Render(x, new TimelineOptions { Settlement = town, PlayerView = Chance(0.5) }));
        if (town > 0) Timed("town note", () => Timeline.SettlementNote(x, town));
        Timed("hand", () => Consequences.Hand(x));
        if (_w.Player.Interventions.Count > 0) { var iv = Pick(_w.Player.Interventions); Timed("consequences", () => Consequences.Describe(x, Consequences.Of(x, iv))); }
        if (_w.Player.Scenario != null) Timed("scenario text", () => Scenarios.Describe(_w, _w.Player.Scenario));
        Timed("storyteller", () => Storyteller.Plan(_w));
    }

    // ---------- invariants ----------

    private static bool Fin(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

    private void Check()
    {
        _step = "checking the invariants at season " + _w.Season;
        Interlocked.Exchange(ref _stepStart, Stopwatch.GetTimestamp());
        Invariants(_w);
        if (_w.Year % 20 == 0) Finite(_w);
    }

    /// <summary>What must hold of any world between two seasons. Throws with the first thing that doesn't.</summary>
    public static void Invariants(World w)
    {
        int living = 0;
        foreach (var s in w.Settlements)
        {
            string at = "settlement " + s.Id + ": ";
            Must(Fin(s.FoodStores) && s.FoodStores >= 0, at + "food stores " + s.FoodStores);
            Must(Fin(s.Goods) && s.Goods >= -1e-9, at + "goods " + s.Goods);
            Must(s.Safety >= 0 && s.Safety <= 1 + 1e-9 && s.FoodSatisfaction >= 0 && s.FoodSatisfaction <= 1, at + "safety " + s.Safety + ", food satisfaction " + s.FoodSatisfaction);
            Must(Fin(s.Land) && s.Land >= 0 && s.SoilQuality > 0 && s.SoilQuality <= 1 + 1e-9, at + "land " + s.Land + ", soil " + s.SoilQuality);
            Must(s.SiteId > 0 && s.SiteId <= w.Sites.Count, at + "site " + s.SiteId);
            Must(s.Abandoned ? s.Population == 0 : w.Sites[s.SiteId - 1].SettlementId == s.Id, at + (s.Abandoned ? "abandoned with " + s.Population + " people" : "its site says settlement " + w.Sites[s.SiteId - 1].SettlementId));
            foreach (var c in s.AllCohorts)
            {
                string of = at + "band " + c.Key.AgeBand + " group " + c.Key.Group + ": ";
                Must(c.Count >= 0, of + "count " + c.Count);
                Must(c.Grievance >= 0 && c.Grievance <= 1, of + "grievance " + c.Grievance);
                foreach (var a in c.Axes) Must(a.N == c.Count && Fin(a.Sum) && Fin(a.SumSq), of + "an axis counts " + a.N + " of " + c.Count + " (" + a.Sum + ", " + a.SumSq + ")");
                foreach (var a in c.Skills) Must(a.N == c.Count && Fin(a.Sum) && Fin(a.SumSq), of + "a skill counts " + a.N + " of " + c.Count + " (" + a.Sum + ", " + a.SumSq + ")");
                // A few may be owed either way: someone promoted with a trait nobody left behind is counted as having (TraitFloor).
                for (int t = 0; t < c.TraitCounts.Length; t++) Must(c.TraitCounts[t] >= -100 && c.TraitCounts[t] <= c.Count + 100, of + c.TraitCounts[t] + " of " + c.Count + " have trait " + t);
                long beliefs = 0;
                for (int i = 0; i < c.Ideas.Count; i++)
                {
                    int id = c.Ideas.IdAt(i); long n = c.Ideas.CountAt(i);
                    Must(id > 0 && id <= w.Ideas.Count, of + "holds idea " + id);
                    Must(n > 0 && n <= c.Count, of + n + " of " + c.Count + " hold idea " + id);
                    if (w.Ideas[id - 1].IsBelief) beliefs += n;
                }
                Must(beliefs <= c.Count, of + beliefs + " believers of " + c.Count);
                if (c.Key.Group != 0) Must(w.Groups.ContainsKey(c.Key.Group), of + "no such group");
            }
            var seen = new HashSet<int>();
            foreach (var ch in s.Notables)
            {
                living++;
                Must(ch.Alive, at + "character " + ch.Id + " is " + ch.Status + " but counted among its notables");
                Must(ch.Settlement == s.Id, at + "character " + ch.Id + " lives in " + ch.Settlement);
                Must(seen.Add(ch.Id), at + "character " + ch.Id + " twice");
                Must(!s.Abandoned || w.OldEmptyTowns, at + "abandoned, but character " + ch.Id + " lives there");
            }
            if (s.PolityId != 0)
            {
                Must(s.PolityId > 0 && s.PolityId <= w.Polities.Count, at + "polity " + s.PolityId);
                var pol = w.Polities[s.PolityId - 1];
                Must(!pol.Ended && pol.Members.Contains(s.Id), at + "in polity " + pol.Id + (pol.Ended ? ", which has ended" : ", which doesn't list it"));
            }
            if (s.TempleId != 0) Must(s.TempleId <= w.Temples.Count && !w.Temples[s.TempleId - 1].Closed && w.Temples[s.TempleId - 1].Settlement == s.Id, at + "temple " + s.TempleId);
            if (s.OpenFamine != null) Must(s.OpenFamine.IsOpen && !s.Abandoned, at + "an open famine that isn't");
            Must(s.PendingOutbreaks.Count < 1000 && s.Recent.Count < 20000 && s.Contacts.Count < 10000, at + "piling up: " + s.PendingOutbreaks.Count + " outbreaks, " + s.Recent.Count + " recent events, " + s.Contacts.Count + " contacts");
        }
        Must(living == w.LivingNotables, w.LivingNotables + " living notables counted, " + living + " found");
        for (int i = 0; i < w.Characters.Count; i++)
        {
            var c = w.Characters[i];
            string who = "character " + c.Id + ": ";
            Must(c.Id == i + 1, who + "at place " + i);
            if (!c.Alive) continue;
            Must(c.Settlement > 0 && c.Settlement <= w.Settlements.Count && w.Settlements[c.Settlement - 1].Notables.Contains(c), who + "alive, but not in settlement " + c.Settlement);
            Must(Fin(c.Standing) && c.Standing >= 0 && c.Standing <= 1 + 1e-9 && Fin(c.Mood) && Fin(c.Wealth) && c.Wealth >= -1e-6, who + "standing " + c.Standing + ", mood " + c.Mood + ", wealth " + c.Wealth);
            if (c.PatronId > 0) Must(w.CharacterById(c.PatronId).Alive, who + "their patron " + c.PatronId + " is " + w.CharacterById(c.PatronId).Status);
            foreach (int k in c.Clients) Must(w.CharacterById(k).PatronId == c.Id, who + "their client " + k + " has patron " + w.CharacterById(k).PatronId);
            foreach (var r in c.Relations) Must(r.Other > 0 && r.Other <= w.Characters.Count && r.Other != c.Id && Fin(r.Opinion), who + "a tie to " + r.Other + " of " + r.Opinion);
            foreach (int id in c.Ideas) Must(id > 0 && id <= w.Ideas.Count, who + "holds idea " + id);
        }
        foreach (var pol in w.Polities)
        {
            if (pol.Ended) continue;
            string of = "polity " + pol.Id + ": ";
            Must(pol.Members.Count > 0, of + "standing without members");
            Must(pol.Members.Contains(pol.Capital), of + "its capital " + pol.Capital + " is no member");
            Must(new HashSet<int>(pol.Members).Count == pol.Members.Count, of + "a member twice");
            foreach (int m in pol.Members) Must(m > 0 && m <= w.Settlements.Count && w.Settlements[m - 1].PolityId == pol.Id && (w.Settlements[m - 1].Alive || w.Season - w.Settlements[m - 1].AbandonedSeason <= 4), of + "member " + m + " is " + (w.Settlements[m - 1].Alive ? "in polity " + w.Settlements[m - 1].PolityId : "abandoned long ago"));
            Must(Fin(pol.Treasury) && pol.Treasury >= -1e-6 && Fin(pol.Granary) && pol.Granary >= -1e-6 && pol.Legitimacy >= 0 && pol.Legitimacy <= 1 + 1e-9, of + "treasury " + pol.Treasury + ", granary " + pol.Granary + ", legitimacy " + pol.Legitimacy);
            if (pol.AtWar > 0) { var war = w.Wars[pol.AtWar - 1]; Must(!war.Ended && (war.Attacker == pol.Id || war.Defender == pol.Id), of + "at war " + war.Id + (war.Ended ? ", which has ended" : ", which isn't theirs")); }
        }
        foreach (var war in w.Wars)
            if (!war.Ended) Must(w.Polities[war.Attacker - 1].AtWar == war.Id && w.Polities[war.Defender - 1].AtWar == war.Id && Fin(war.Score), "war " + war.Id + " goes on without one of its sides");
        foreach (var i in w.Ideas) Must(i.Holders >= 0 && Fin(i.Appeal), "idea " + i.Id + ": " + i.Holders + " holders");
        Must(w.Routes.Count == w.Edges.Count, w.Edges.Count + " links but " + w.Routes.Count + " routes");
        for (int i = Math.Max(0, w.Chronicle.Count - 500); i < w.Chronicle.Count; i++)
        {
            var e = w.Chronicle[i];
            foreach (ulong c in e.Causes) Must(c > 0 && c < w.NextEventId && c != e.Id, "event " + e.Id + " (" + e.Type + ") cites event " + c);
            Must(e.Deaths >= 0 && Fin(e.Severity), "event " + e.Id + ": " + e.Deaths + " deaths, severity " + e.Severity);
        }
        for (int i = 0; i < w.Chronicle.Count; i += 97) Must(w.Chronicle[i].Id == (ulong)i + 1, "event " + w.Chronicle[i].Id + " at place " + i);
    }

    // Every number in the world, by reflection: none may be NaN or infinite.
    private static readonly Dictionary<Type, FieldInfo[]> Fields = new Dictionary<Type, FieldInfo[]>();

    public static void Finite(World w)
    {
        var seen = new HashSet<object>(ByRef.Instance);
        var stack = new Stack<(object o, string path)>();
        stack.Push((w, "world"));
        while (stack.Count > 0)
        {
            var (o, path) = stack.Pop();
            if (o == null) continue;
            var t = o.GetType();
            if (o is double d) { Must(!double.IsNaN(d) && !double.IsInfinity(d), path + " is " + d); continue; }
            if (t.IsPrimitive || t.IsEnum || o is string || o is Delegate || o is int[] || o is long[] || o is ulong[] || o is bool[] || o is byte[]) continue;
            if (o is Settlement dead && dead.Abandoned && w.OldEmptyTowns) continue; // an old snapshot may hold its 0/0 prices, where nothing trades
            if (o is InterventionPlan) continue; // as the player gave it: fields a lever ignores may hold anything
            if (!t.IsValueType && !seen.Add(o)) continue;
            if (o is double[] a) { for (int i = 0; i < a.Length; i++) Must(!double.IsNaN(a[i]) && !double.IsInfinity(a[i]), path + "[" + i + "] is " + a[i]); continue; }
            if (o is IDictionary dict) { foreach (DictionaryEntry kv in dict) stack.Push((kv.Value, path + "{" + kv.Key + "}")); continue; }
            if (o is IEnumerable en) { int i = 0; foreach (var x in en) stack.Push((x, path + "[" + i++ + "]")); continue; }
            if (t.Assembly != typeof(World).Assembly && !(t.IsValueType && t.IsGenericType)) continue;
            FieldInfo[] fs;
            lock (Fields) if (!Fields.TryGetValue(t, out fs)) Fields[t] = fs = t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            foreach (var f in fs) if (!f.FieldType.IsPrimitive || f.FieldType == typeof(double)) stack.Push((f.GetValue(o), path + "." + f.Name));
        }
    }

    private sealed class ByRef : IEqualityComparer<object>
    {
        public static readonly ByRef Instance = new ByRef();
        bool IEqualityComparer<object>.Equals(object a, object b) { return ReferenceEquals(a, b); }
        int IEqualityComparer<object>.GetHashCode(object o) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o); }
    }

    /// <summary>Where two worlds that should be one first part, for the report.</summary>
    private static string FirstDifference(World a, World b)
    {
        if (a.Season != b.Season) return " (seasons " + a.Season + " and " + b.Season + ")";
        for (int i = 0; i < Math.Min(a.Chronicle.Count, b.Chronicle.Count); i++)
            if (a.Chronicle[i].ToString() != b.Chronicle[i].ToString()) return "\n  first different event: " + a.Chronicle[i] + "\n                    and: " + b.Chronicle[i];
        for (int i = 0; i < Math.Min(a.Settlements.Count, b.Settlements.Count); i++)
            if (a.Settlements[i].FoodStores != b.Settlements[i].FoodStores || a.Settlements[i].Population != b.Settlements[i].Population) return " (settlement " + (i + 1) + ")";
        return "\n  first different field: " + (FirstField(a, b) ?? "none (only how objects are shared)");
    }

    /// <summary>The first field in which two graphs differ, walking both alike; null if none does. Memos are passed over: they are built when first
    /// asked for, which reading the story or a forecast may be the first to do.</summary>
    private static string FirstField(object a, object b)
    {
        var seen = new HashSet<object>(ByRef.Instance);
        var todo = new Stack<(object a, object b, string path)>();
        todo.Push((a, b, "world"));
        while (todo.Count > 0)
        {
            var (x, y, path) = todo.Pop();
            if (x == null && y == null) continue;
            if (x == null || y == null || x.GetType() != y.GetType()) return path + ": " + (x ?? "null") + " and " + (y ?? "null");
            var t = x.GetType();
            if (t.IsPrimitive || t.IsEnum || x is string) { if (!x.Equals(y)) return path + ": " + x + " and " + y; continue; }
            if (x is Delegate || x is WorldDefs || !t.IsValueType && !seen.Add(x)) continue;
            if (x is IEnumerable ex)
            {
                var p = new List<object>(); var q = new List<object>();
                foreach (var v in ex) p.Add(v);
                foreach (var v in (IEnumerable)y) q.Add(v);
                if (p.Count != q.Count) return path + ": " + p.Count + " and " + q.Count + " items";
                for (int i = p.Count - 1; i >= 0; i--) todo.Push((p[i], q[i], path + "[" + i + "]"));
                continue;
            }
            for (var c = t; c != null && c != typeof(object); c = c.BaseType)
                foreach (var f in c.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)) if (!f.IsNotSerialized && f.Name != "_edgeIndex") todo.Push((f.GetValue(x), f.GetValue(y), path + "." + f.Name));
        }
        return null;
    }
}
