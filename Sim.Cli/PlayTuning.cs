using System;
using System.Collections.Generic;
using CivSim.Core.Player;
using CivSim.Core.Simulation;

/// <summary>
/// Tuning proposals for player agency (M14 playtest track), applied only inside this process by `civsim play --tuned
/// on|both`: SimParams fields set on each world's parameters, LeverDef rows (PlayerSystem.Defs) changed in memory and
/// put back afterwards. Nothing in Core changes. Each change carries its current value, the proposed one and why (the
/// evidence is in the report the playtester prints).
/// </summary>
public sealed class PlayTuning
{
    public sealed class Change
    {
        public string Parameter, Current, Proposed, Why;
        public Action<SimParams> Params;
        public Action Defs;
    }

    public readonly List<Change> Changes = new List<Change>();

    private static readonly (double cost, double subtle, int years, int radius)[] Original = Snapshot();

    private static (double, double, int, int)[] Snapshot()
    {
        var a = new (double, double, int, int)[PlayerSystem.Defs.Length];
        for (int i = 0; i < a.Length; i++) { var d = PlayerSystem.Defs[i]; a[i] = (d.BaseCost, d.Subtlety, d.MaxYears, d.MaxRadius); }
        return a;
    }

    public void ApplyParams(SimParams p) { foreach (var c in Changes) c.Params?.Invoke(p); }

    /// <summary>Sets the lever rows in memory (process-wide: run tuned games only after this, untuned ones only after
    /// Restore).</summary>
    public void ApplyDefs() { Restore(); foreach (var c in Changes) c.Defs?.Invoke(); }

    public static void Restore()
    {
        for (int i = 0; i < Original.Length; i++)
        {
            var d = PlayerSystem.Defs[i];
            (d.BaseCost, d.Subtlety, d.MaxYears, d.MaxRadius) = Original[i];
        }
    }

    private static string F(double v) { return v.ToString("0.###"); }

    private void P(string name, string current, string proposed, string why, Action<SimParams> set)
    {
        Changes.Add(new Change { Parameter = name, Current = current, Proposed = proposed, Why = why, Params = set });
    }

    private void Lever(LeverKind k, double cost, double subtle, string why)
    {
        var d = PlayerSystem.Def(k);
        var o = Original[(int)k];
        string cur = "BaseCost " + F(o.cost) + ", Subtlety " + F(o.subtle);
        string pro = "BaseCost " + F(cost) + ", Subtlety " + F(subtle);
        Changes.Add(new Change { Parameter = "LeverDef " + k, Current = cur, Proposed = pro, Why = why, Defs = () => { d.BaseCost = cost; d.Subtlety = subtle; } });
    }

    /// <summary>The proposals (see the final report for the evidence behind each).</summary>
    public static PlayTuning Proposed()
    {
        var t = new PlayTuning();
        var p0 = new SimParams();
        // Filled in from the baseline report: see Proposals().
        Proposals(t, p0);
        return t;
    }

    private static void Proposals(PlayTuning t, SimParams p0)
    {
        // The M14 round's proposals (PlayerInfluenceRate 9, PlayerRadiusCost 0.8, EnrichSoil cost 18, the scenario
        // thresholds and the storyteller's rules) were adopted as the shipped defaults (DESIGN D99). A new round adds
        // its proposals here, as t.P(name, current, proposed, why, p => ...) and t.Lever(kind, cost, subtlety, why).

    }
}
