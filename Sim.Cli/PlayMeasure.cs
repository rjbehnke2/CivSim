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
///   darkage: the deepest fall of mean techniques per settlement below its running peak, as a share (Fail: a technique
///            known somewhere came to be known nowhere);
///   city:    the town's peak people over its people at the start (Fail: abandoned);
///   peace:   wars begun anywhere during the span;
///   dynasty: years the house kept a throne (Fail: lost all before the span ended);
///   feed:    famines per settlement-century over the span.
/// Also, for the storyteller strategies, how often each kind of plan was among its candidates in a spring it was due.
/// </summary>
public sealed class PlayMeasure
{
    public double Value;
    public bool Fail;
    private double _peak;
    private long _known;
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
                int alive = 0, sum = 0; long mask = 0;
                foreach (var s in w.Settlements)
                {
                    if (!s.Alive || s.Population <= 0) continue;
                    alive++; sum += TechSystem.KnownCount(s);
                    if (s.Techs != null) for (int k = 0; k < s.Techs.Length && k < 63; k++) if (s.Techs[k]) mask |= 1L << k;
                }
                if ((_known & ~mask) != 0) Fail = true;
                _known |= mask;
                double mean = alive == 0 ? 0 : (double)sum / alive;
                _peak = Math.Max(_peak, mean);
                if (_peak > 0) Value = Math.Max(Value, (_peak - mean) / _peak);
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
                int n = 0;
                foreach (var war in w.Wars) if (war.StartSeason >= st.Since) n++;
                _wars = n; Value = n;
                break;
            }
            case Scenarios.Dynasty:
            {
                if (Fail) break;
                int thrones = 0;
                foreach (var pol in w.Polities) if (PlayCtx.Ruled(pol) && pol.Dynasty == st.Target) thrones++;
                if (thrones == 0) Fail = true; else Value = (w.Season - st.Since) / 4.0;
                break;
            }
            case Scenarios.Feed:
            {
                for (; _cursor < w.Chronicle.Count; _cursor++)
                    if (w.Chronicle[_cursor].Type == WorldEventType.Famine && w.Chronicle[_cursor].Season >= st.Since) _famines++;
                int alive = 0;
                foreach (var s in w.Settlements) if (s.Alive && s.Population > 0) alive++;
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
