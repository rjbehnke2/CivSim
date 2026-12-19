using System;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;
using CivSim.Core.Rng;
using CivSim.Core.Stats;

namespace CivSim.Core.Promotion
{
    /// <summary>
    /// Cohort -> Character promotion. Draw K complete candidates from the cohort's own distributions,
    /// score them against the trigger's profile, and pick one by softmax(score / temperature)
    /// (an exponential tilt of the base distribution). Deterministic for a given world seed and request.
    /// </summary>
    public sealed class Promoter
    {
        private readonly WorldDefs _defs;
        private readonly ulong _worldSeed;

        public Promoter(WorldDefs defs, ulong worldSeed) { _defs = defs; _worldSeed = worldSeed; }

        public Character Promote(Cohort cohort, PromotionRequest req)
        {
            if (cohort.Count < 1) throw new InvalidOperationException("Cannot promote from an empty cohort.");
            if (req.Candidates < 1) throw new ArgumentOutOfRangeException("Candidates");
            double temp = Math.Max(req.Temperature, 1e-6);

            var rng = new Pcg32(SeedMix.Of(_worldSeed, req.CohortKey.StableHash(), (ulong)(uint)req.Season, req.CauseEventId));

            var drafts = new Character[req.Candidates];
            var scores = new double[req.Candidates];
            double best = double.NegativeInfinity;
            for (int k = 0; k < drafts.Length; k++)
            {
                drafts[k] = Draft(cohort, req, rng);
                scores[k] = Score(cohort, drafts[k], req.Profile);
                if (scores[k] > best) best = scores[k];
            }

            // Softmax with max-subtraction for numerical stability.
            double total = 0;
            var w = new double[drafts.Length];
            for (int k = 0; k < w.Length; k++) { w[k] = Math.Exp((scores[k] - best) / temp); total += w[k]; }
            double r = rng.NextDouble() * total;
            int pick = w.Length - 1;
            double acc = 0;
            for (int k = 0; k < w.Length; k++) { acc += w[k]; if (r < acc) { pick = k; break; } }

            var chosen = drafts[pick];
            chosen.Biography.Add("Season " + req.Season + ": rose from " + cohort.Key + " (cause event " + req.CauseEventId + ").");
            cohort.Remove(chosen);
            return chosen;
        }

        /// <summary>Demotion: return a character to the statistical population.</summary>
        public void Demote(Cohort cohort, Character ch) { cohort.Add(ch); }

        /// <summary>Draw one complete, internally coherent person from the cohort. Public so tests and the
        /// future split-detection code can reuse the exact same sampler.</summary>
        public Character Draft(Cohort cohort, PromotionRequest req, Pcg32 rng)
        {
            var d = _defs;
            int nA = d.Axes.Length;

            // Correlated standard normals: x = L z. Cohort-relative z-scores of the base axes.
            var z = new double[nA];
            for (int i = 0; i < nA; i++) z[i] = rng.NextGaussian();
            var x = new double[nA];
            for (int i = 0; i < nA; i++)
            {
                double s = 0;
                for (int j = 0; j <= i; j++) s += d.CorrelationChol[i, j] * z[j];
                x[i] = s;
            }

            var pin = req.Profile != null ? req.Profile.Pin : null;
            if (pin.HasValue)
            {
                int a = pin.Value.Axis;
                double target = pin.Value.Sign * NormalMath.SampleUpperTail(rng, pin.Value.MinAbsZ);
                double delta = target - x[a];
                // Exact Gaussian conditioning on x[a] = target (unit variance): x += R[:,a] * delta.
                for (int i = 0; i < nA; i++) x[i] += d.Correlation[i, a] * delta;
            }

            var ch = new Character
            {
                Id = req.CharacterId,
                CohortOrigin = cohort.Key,
                BaseAxes = new double[nA],
            };
            for (int i = 0; i < nA; i++) ch.BaseAxes[i] = cohort.AxisMean(i) + cohort.AxisStd(i) * x[i];

            int span = AgeBands.Width;
            ch.AgeYears = AgeBands.Min(cohort.Key.AgeBand) + rng.NextInt(span);
            ch.BirthSeason = req.Season - ch.AgeYears * 4 - rng.NextInt(4);

            ch.Traits = DrawTraits(cohort, x, req.Profile, Math.Max(req.Temperature, 1e-6), rng);

            int nS = d.Skills.Length;
            ch.SkillLevels = new double[nS];
            ch.Passions = new byte[nS];
            for (int s = 0; s < nS; s++)
            {
                double level = cohort.SkillMean(s) + cohort.SkillStd(s) * rng.NextGaussian();
                level = Math.Min(d.SkillMax, Math.Max(0.0, level));
                ch.SkillLevels[s] = level;
                // Passion odds rise with level. Always two draws so the stream stays aligned.
                double u1 = rng.NextDouble(), u2 = rng.NextDouble();
                double pAny = Math.Min(0.6, level / 30.0);
                ch.Passions[s] = (byte)(u1 < pAny ? (u2 < 0.25 ? 2 : 1) : 0);
            }
            return ch;
        }

        private int[] DrawTraits(Cohort cohort, double[] x, PromotionProfile profile, double temperature, Pcg32 rng)
        {
            var d = _defs;
            int nT = d.Traits.Length;

            // Fisher-Yates over trait indices so cap and exclusion rules don't favor low indices.
            var order = new int[nT];
            for (int i = 0; i < nT; i++) order[i] = i;
            for (int i = nT - 1; i > 0; i--)
            {
                int j = rng.NextInt(i + 1);
                int tmp = order[i]; order[i] = order[j]; order[j] = tmp;
            }

            var chosen = new System.Collections.Generic.List<int>();
            var usedGroups = new System.Collections.Generic.HashSet<int>();
            for (int o = 0; o < nT; o++)
            {
                int t = order[o];
                double u = rng.NextDouble(); // always draw, so the stream does not depend on earlier outcomes
                if (chosen.Count >= d.MaxTraits) continue;
                var def = d.Traits[t];
                if (def.ExclusionGroup >= 0 && usedGroups.Contains(def.ExclusionGroup)) continue;

                double dot = 0;
                for (int i = 0; i < x.Length; i++) dot += def.AxisAffinity[i] * x[i];
                double affinity = Math.Exp(dot - d.AffinityNorm[t]);
                // Tilts obey temperature like everything else: tilt^(1/T). T -> infinity gives 1 (no bias), T = 1 applies
                // the tilt as written, T < 1 sharpens it. This keeps temperature the single "how archetypal" knob.
                double tilt = (profile != null && profile.TraitTilts != null) ? Math.Pow(profile.TraitTilts[t], 1.0 / temperature) : 1.0;
                double p = Math.Max(cohort.TraitFrequency(t), d.TraitFloor) * affinity * tilt;
                p = Math.Min(0.95, Math.Max(0.0, p));
                if (u < p)
                {
                    chosen.Add(t);
                    if (def.ExclusionGroup >= 0) usedGroups.Add(def.ExclusionGroup);
                }
            }
            chosen.Sort();
            return chosen.ToArray();
        }

        private double Score(Cohort cohort, Character ch, PromotionProfile profile)
        {
            if (profile == null) return 0.0;
            double score = 0.0;
            if (profile.AxisWeights != null)
            {
                var eff = ch.EffectiveAxes(_defs);
                for (int i = 0; i < eff.Length; i++)
                    if (profile.AxisWeights[i] != 0.0) score += profile.AxisWeights[i] * cohort.AxisZ(i, eff[i]);
            }
            if (profile.SkillWeights != null)
            {
                for (int s = 0; s < ch.SkillLevels.Length; s++)
                    if (profile.SkillWeights[s] != 0.0) score += profile.SkillWeights[s] * cohort.SkillZ(s, ch.SkillLevels[s]);
            }
            return score;
        }
    }
}
