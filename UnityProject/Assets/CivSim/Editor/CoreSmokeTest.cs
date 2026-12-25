using System;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;
using CivSim.Core.Promotion;
using CivSim.Core.Save;
using CivSim.Core.Simulation;
using UnityEditor;
using UnityEngine;
using static CivSim.Core.Definitions.DefaultDefs;

namespace CivSim.Editor
{
    /// <summary>
    /// M1.5 smoke test: proves the CivSim.Core package compiles and runs inside the Unity editor.
    /// Menu: CivSim > Run Core Smoke Test.
    /// Batch: Unity -batchmode -nographics -projectPath UnityProject -executeMethod CivSim.Editor.CoreSmokeTest.RunBatch -logFile -
    /// RunHistory mirrors Core.Tests/Program.cs so the printed hash can be compared with the .NET test runner's output.
    /// </summary>
    public static class CoreSmokeTest
    {
        [MenuItem("CivSim/Run Core Smoke Test")]
        public static void RunMenu()
        {
            bool ok = Run();
            EditorUtility.DisplayDialog("CivSim Core smoke test", ok ? "Passed. See the Console for details." : "FAILED. See the Console.", "OK");
        }

        public static void RunBatch()
        {
            bool ok;
            try { ok = Run(); }
            catch (Exception e) { Debug.LogException(e); ok = false; }
            EditorApplication.Exit(ok ? 0 : 1);
        }

        public static bool Run()
        {
            bool ok = true;

            ulong a = RunHistory(2024), b = RunHistory(2024), c = RunHistory(2025);
            Debug.Log("[CivSim] world hash seed 2024: " + a.ToString("x16") + " / " + b.ToString("x16") + ", seed 2025: " + c.ToString("x16"));
            if (a != b) { Debug.LogError("[CivSim] same seed produced different history"); ok = false; }
            if (a == c) { Debug.LogError("[CivSim] different seeds produced identical history"); ok = false; }
            // Reference values from the .NET test runner (DESIGN 6.5 / 6.6). A mismatch means Mono and .NET disagree.
            if (a != 0x9e69c4b8e9590735UL) { Debug.LogError("[CivSim] seed 2024 hash differs from the .NET reference"); ok = false; }

            ulong h = RunHistory(2024, true);
            Debug.Log("[CivSim] world hash with formative history, seed 2024: " + h.ToString("x16"));
            if (h != 0x2fcb2f09edfd4088UL) { Debug.LogError("[CivSim] formative-history hash differs from the .NET reference"); ok = false; }

            // Seasonal loop (M2b): 100 years of a small world must match the .NET reference exactly.
            var p = new SimParams { Settlements = 8, PopulationPerSettlement = 10_000 };
            var world = World.Create(Create(), p, 7, 3);
            Simulator.Run(world, 400);
            ulong wh = world.StateHash();
            Debug.Log("[CivSim] seasonal loop, seed 7, 100 years: population " + world.Population + ", " + world.Chronicle.Count
                + " chronicle events, " + world.Characters.Count + " characters, state hash " + wh.ToString("x16"));
            if (wh != 0x37c64e3c06998bc0UL) { Debug.LogError("[CivSim] seasonal-loop hash differs from the .NET reference"); ok = false; }

            // Cohort groups (M4): movements and statistical splits (forced on by a low threshold) must match .NET too.
            var gp = new SimParams { Settlements = 10, PopulationPerSettlement = 10_000, LandPerPerson = 0.6, PreventiveLow = 0.6, PreventiveHigh = 0.8,
                                     FactionStanding = 0.5, SplitStdRatio = 0.95, SplitCheckYears = 5 };
            var gw = World.Create(Create(), gp, 11, 3);
            Simulator.Run(gw, 400);
            ulong gh = gw.StateHash();
            Debug.Log("[CivSim] groups reference world: " + gw.Groups.Count + " groups, state hash " + gh.ToString("x16"));
            if (gh != 0x42809229dbe85832UL) { Debug.LogError("[CivSim] groups hash differs from the .NET reference"); ok = false; }

            // M16 snapshots under Mono: a world restored from its snapshot steps to the same hash, and snapshots again to the
            // same bytes (the codec reads the runtime's Dictionary/HashSet layout, so this is the Mono side of it).
            var sp = new SimParams { Settlements = 12, PopulationPerSettlement = 10_000 };
            var sw = World.Create(Create(), sp, 2031);
            Simulator.Run(sw, 160);
            var snap = Snapshot.Take(sw);
            var rw = snap.Restore(sw.Defs);
            Simulator.Run(sw, 200); Simulator.Run(rw, 200);
            bool sameBytes = System.Linq.Enumerable.SequenceEqual(Snapshot.Take(sw).Data, Snapshot.Take(rw).Data);
            Debug.Log("[CivSim] snapshot round trip under Mono: " + snap.Data.Length + " bytes; after 50 more years " + sw.StateHash().ToString("x16") + " / " + rw.StateHash().ToString("x16") + (sameBytes ? ", same bytes" : ", bytes differ"));
            if (sw.StateHash() != rw.StateHash() || !sameBytes) { Debug.LogError("[CivSim] a restored snapshot diverges under Mono"); ok = false; }

            // A save written by .NET (CIVSIM_DOTNET_SAVE, from `civsim run --save`) restores its snapshot here.
            string dotnetSave = Environment.GetEnvironmentVariable("CIVSIM_DOTNET_SAVE");
            if (!string.IsNullOrEmpty(dotnetSave))
            {
                var g = SaveGame.Parse(System.IO.File.ReadAllText(dotnetSave));
                var lw = Replay.Start(g, g.Season, true, out string refused, out Snapshot used);
                Debug.Log("[CivSim] .NET save under Mono: " + (used != null ? "restored its snapshot" : "replayed (" + refused + ")") + ", hash " + lw.StateHash().ToString("x16") + " vs saved " + g.Hash.ToString("x16"));
                if (used == null || lw.StateHash() != g.Hash) { Debug.LogError("[CivSim] a .NET snapshot does not restore under Mono"); ok = false; }
            }

            // Round trip: promote then demote restores the cohort's sufficient statistics.
            var d = Create();
            var cohort = MakeCohort(d, 50_000, 1);
            double before = cohort.Axes[Ambition].Sum;
            long countBefore = cohort.Axes[Ambition].N;
            var promoter = new Promoter(d, 7);
            var ch = promoter.Promote(cohort, Req(cohort, 1, 99, 0.5, RebelProfile(d), 10));
            if (cohort.Axes[Ambition].N != countBefore - 1) { Debug.LogError("[CivSim] promotion did not remove one person"); ok = false; }
            promoter.Demote(cohort, ch);
            if (cohort.Axes[Ambition].N != countBefore || Math.Abs(cohort.Axes[Ambition].Sum - before) > 1e-6)
            { Debug.LogError("[CivSim] promote/demote round trip did not restore the cohort"); ok = false; }

            Debug.Log("[CivSim] Core smoke test " + (ok ? "PASSED" : "FAILED"));
            return ok;
        }

        // ---------- mirrors Core.Tests/Program.cs ----------

        static readonly double[] AxisMean = { 0, 0, 0, 0, 0, 0 };
        static readonly double[] AxisStd = { 1, 1, 1, 1, 1, 1 };
        static readonly double[] TraitFreq = { 0.08, 0.03, 0.10, 0.12, 0.06, 0.10, 0.08, 0.10 };
        static readonly double[] SkillMean = { 6, 5, 4, 3, 3 };
        static readonly double[] SkillStd = { 3, 3, 3, 2, 2 };

        static Cohort MakeCohort(WorldDefs d, long count, int settlement)
        {
            var key = new CohortKey(settlement, 3, 1, 1, 1);
            return Cohort.CreateSynthetic(d, key, count, AxisMean, AxisStd, TraitFreq, SkillMean, SkillStd);
        }

        static PromotionRequest Req(Cohort c, int id, ulong cause, double temp, PromotionProfile p, int season)
        {
            return new PromotionRequest { CohortKey = c.Key, CharacterId = id, CauseEventId = cause, Season = season, Temperature = temp, Profile = p, Candidates = 32 };
        }

        static PromotionProfile RebelProfile(WorldDefs d)
        {
            var p = PromotionProfile.Zeros(d);
            p.AxisWeights[Ambition] = 1.0; p.AxisWeights[Aggression] = 1.0; p.AxisWeights[Patience] = -0.5;
            p.TraitTilts[Defiant] = 3.0; p.TraitTilts[Craven] = 0.2;
            return p;
        }

        static ulong Fnv(ulong h, ulong v) { unchecked { h ^= v; return h * 1099511628211UL; } }

        static ulong RunHistory(ulong seed, bool withHistory = false)
        {
            var d = Create();
            var promoter = new Promoter(d, seed);
            var cohorts = new[] { MakeCohort(d, 100_000, 1), MakeCohort(d, 80_000, 2), MakeCohort(d, 30_000, 3) };
            if (withHistory)
                foreach (var c in cohorts)
                {
                    c.History.Record(new CohortEvent { Id = 900, Type = Famine, Season = -110, Severity = 1.0, OtherParty = -1 });
                    c.History.Record(new CohortEvent { Id = 901, Type = Conquest, Season = -90, Severity = 0.8, OtherParty = 4 });
                    c.History.Record(new CohortEvent { Id = 902, Type = Plague, Season = -70, Severity = 0.6, OtherParty = -1 });
                }
            ulong h = 14695981039346656037UL;
            int id = 0;
            for (int season = 0; season < 40; season++)
                foreach (var c in cohorts)
                {
                    var ch = promoter.Promote(c, Req(c, id, (ulong)(season * 31 + c.Key.Settlement), 0.8, season % 2 == 0 ? RebelProfile(d) : PromotionProfile.Neutral(), season));
                    id++;
                    foreach (var v in ch.BaseAxes) h = Fnv(h, (ulong)BitConverter.DoubleToInt64Bits(v));
                    foreach (var v in ch.SkillLevels) h = Fnv(h, (ulong)BitConverter.DoubleToInt64Bits(v));
                    foreach (var t in ch.Traits) h = Fnv(h, (ulong)t);
                    h = Fnv(h, (ulong)ch.AgeYears); h = Fnv(h, (ulong)(uint)ch.BirthSeason);
                }
            foreach (var c in cohorts) foreach (var ax in c.Axes) h = Fnv(h, (ulong)BitConverter.DoubleToInt64Bits(ax.Sum));
            return h;
        }
    }
}
