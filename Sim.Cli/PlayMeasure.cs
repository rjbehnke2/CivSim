using System;
using System.Collections.Generic;
using CivSim.Core.Player;
using CivSim.Core.Simulation;

/// <summary>
/// The scenario's raw measure over its whole span, read each spring by the playtester itself (whatever the outcome,
/// so a baseline game can be run past an early loss): the number a threshold is set against. For calibrating the
/// thresholds in SimParams.Scenarios; never shown to players.
///   flame:   towns where the faith is the majority at the span's end (Fail: it died out);
///   unite:   the realm's highest share of the living settlements (Fail: it fell first);
///   darkage: (M17, the region) the largest share of its towns that have each lost a technique they knew; Forgot: the
///            most techniques the region's towns between them forgot;
///   city:    the town's peak people over its people at the start (Fail: abandoned);
///   peace:   wars begun during the span by a realm holding one of the region's towns (M17);
///   dynasty: years the house kept a throne (Fail: lost all before the span ended);
///   feed:    famines per settlement-century in the region's towns over the span (M17).
/// Also, for the storyteller strategies, how often each kind of plan was among its candidates in a spring it was due.
/// </summary>
public sealed class PlayMeasure
{
    public double Value, Forgot;
    public bool Fail;
    private bool[] _regionKnew;
    private List<bool[]> _townKnew;
    private int _wars, _famines, _cursor;
    private double _settlementYears;
    private bool _started;
    public int DueSprings;
    public readonly Dictionary<LeverKind, int> Offered = new Dictionary<LeverKind, int>();

    public void Spring(World w, ScenarioState st)
    {
        if (w.Season > st.EndSeason) return;
        if (!_started) { _started = true; _cursor = w.Chronicle.Count; }
        switch (st.Id)
        {
            case Scenarios.Flame:
            {
                var idea = w.IdeaById(st.Target);
                int towns = 0;
                foreach (var s in w.Settlements) if (s.Alive && s.Population > 0 && s.MajorityBelief == st.Target) towns++;
                if (!idea.IsBelief || idea.Extinct || idea.Holders <= 0) Fail = true;
                Value = Fail ? 0 : towns;
                break;
            }
            case Scenarios.Unite:
            {
                var pol = w.Polities[st.Target - 1];
                if (pol.Ended) { Fail = true; break; }
                if (Fail) break;
                int alive = 0, mine = 0;
                foreach (var s in w.Settlements) if (s.Alive && s.Population > 0) { alive++; if (s.PolityId == pol.Id) mine++; }
                Value = Math.Max(Value, alive == 0 ? 0 : (double)mine / alive);
                break;
            }
            case Scenarios.DarkAge:
            {
                int nT = Techs.Count;
                if (_regionKnew == null) { _regionKnew = new bool[nT]; _townKnew = new List<bool[]>(); foreach (int _ in st.Region) _townKnew.Add(new bool[nT]); }
                var now = new bool[nT];
                int lostTowns = 0;
                for (int i = 0; i < st.Region.Count; i++)
                {
                    var s = w.Settlements[st.Region[i] - 1];
                    bool alive = s.Alive && s.Population > 0, lost = !alive;
                    for (int k = 0; k < nT; k++)
                    {
                        bool has = alive && TechSystem.Knows(s, k);
                        if (has) { _townKnew[i][k] = true; _regionKnew[k] = true; now[k] = true; }
                        else if (_townKnew[i][k]) lost = true;
                    }
                    if (lost) lostTowns++;
                }
                int forgot = 0;
                for (int k = 0; k < nT; k++) if (_regionKnew[k] && !now[k]) forgot++;
                Value = Math.Max(Value, st.Region.Count == 0 ? 0 : (double)lostTowns / st.Region.Count);
                Forgot = Math.Max(Forgot, forgot);
                break;
            }
            case Scenarios.City:
            {
                var s = w.Settlements[st.Target - 1];
                if (!s.Alive || s.Population <= 0) { Fail = true; break; }
                Value = Math.Max(Value, s.Population / Math.Max(1.0, st.StartValue));
                break;
            }
            case Scenarios.Peace:
            {
                for (; _wars < w.Wars.Count; _wars++)
                {
                    var war = w.Wars[_wars];
                    if (war.StartSeason < st.Since) continue;
                    foreach (int id in st.Region)
                    {
                        int pol = w.Settlements[id - 1].PolityId;
                        if (pol > 0 && (pol == war.Attacker || pol == war.Defender)) { Value++; break; }
                    }
                }
                break;
            }
            case Scenarios.Dynasty:
            {
                if (Fail || st.Waiting) break;
                if (st.Target <= 0) { Fail = true; break; } // waited, and no house took a throne (M17)
                int thrones = 0;
                foreach (var pol in w.Polities) if (PlayCtx.Ruled(pol) && pol.Dynasty == st.Target) thrones++;
                if (thrones == 0) Fail = true; else Value = (w.Season - st.SpanStart) / 4.0;
                break;
            }
            case Scenarios.Feed:
            {
                for (; _cursor < w.Chronicle.Count; _cursor++)
                    if (w.Chronicle[_cursor].Type == WorldEventType.Famine && w.Chronicle[_cursor].Season >= st.Since && st.Region.Contains(w.Chronicle[_cursor].Settlement)) _famines++;
                int alive = 0;
                foreach (int id in st.Region) { var s = w.Settlements[id - 1]; if (s.Alive && s.Population > 0) alive++; }
                if (w.Season > st.Since) _settlementYears += alive;
                Value = _famines * 100.0 / Math.Max(1, _settlementYears);
                break;
            }
        }
        if (w.Player.Storyteller != StorytellerMode.Off && Storyteller.Due(w))
        {
            DueSprings++;
            var seen = new HashSet<LeverKind>();
            foreach (var (plan, _) in Storyteller.Candidates(w, Storyteller.Refilled(w))) seen.Add(plan.Kind);
            foreach (var k in seen) Offered[k] = (Offered.TryGetValue(k, out var n) ? n : 0) + 1;
        }
    }
}
