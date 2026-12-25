using System;
using System.Collections.Generic;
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

        /// <summary>Memo of the formative trait-normalizer terms (pure functions of their inputs; see Formative.Compute).
        /// Per promoter, so per world and single-threaded.</summary>
        [NonSerialized] private NormTermCache _normTerms; // M16 snapshot: a pure memo, left out of snapshots and rebuilt on first use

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
            if (req.InheritAxes != null) Inherit(cohort, chosen, req.InheritAxes, req.Heritability);
            WriteFormativeBiography(chosen, req.Profile, temp, rng);
            chosen.Biography.Add("Season " + req.Season + ": rose from " + cohort.Key + " (cause event " + req.CauseEventId + ").");
            cohort.Remove(chosen);
            return chosen;
        }

        /// <summary>Demotion: return a character to the statistical population, with their current values (Q-D1).</summary>
        public void Demote(Cohort cohort, Character ch) { cohort.Add(ch); }

        /// <summary>Pull a drawn person's base axes toward an ancestor's, in cohort-relative z. Keeps unit variance when
        /// both z-scores are standard: Var = h^2 + (1 - h^2). The ancestor's z is clamped to +-4.</summary>
        private static void Inherit(Cohort cohort, Character ch, double[] ancestor, double h)
        {
            h = Math.Max(0, Math.Min(1, h));
            double rest = Math.Sqrt(1 - h * h);
            for (int i = 0; i < ch.BaseAxes.Length; i++)
            {
                double zf = Math.Max(-4, Math.Min(4, cohort.AxisZ(i, ancestor[i])));
                double zh = cohort.AxisZ(i, ch.BaseAxes[i]);
                ch.BaseAxes[i] = cohort.AxisMean(i) + cohort.AxisStd(i) * (h * zf + rest * zh);
            }
        }

        /// <summary>Draw one complete, internally coherent person from the cohort. Public so tests and the
        /// future split-detection code can reuse the exact same sampler.</summary>
        public Character Draft(Cohort cohort, PromotionRequest req, Pcg32 rng)
        {
            var d = _defs;
            int nA = d.Axes.Length;
            int nS = d.Skills.Length;

            // RNG draw order is fixed: z, pin target, age, [formative marks], traits, skills. With no formative
            // events in the window there are no mark draws and every value is computed exactly as in M1.
            var z = new double[nA];
            for (int i = 0; i < nA; i++) z[i] = rng.NextGaussian();

            var pin = req.Profile != null ? req.Profile.Pin : null;
            double pinTarget = 0;
            if (pin.HasValue) pinTarget = pin.Value.Sign * NormalMath.SampleUpperTail(rng, pin.Value.MinAbsZ);

            var ch = new Character
            {
                Id = req.CharacterId,
                CohortOrigin = cohort.Key,
                BaseAxes = new double[nA],
            };
            int youngest = AgeBands.Min(cohort.Key.AgeBand), span = AgeBands.Width;
            if (req.MaxAge > 0)
            {
                int lo = Math.Max(youngest, req.MinAge), hi = Math.Min(AgeBands.Max(cohort.Key.AgeBand), req.MaxAge);
                if (hi >= lo) { youngest = lo; span = hi - lo + 1; }
            }
            ch.AgeYears = youngest + rng.NextInt(span);
            ch.BirthSeason = req.Season - ch.AgeYears * 4 - rng.NextInt(4);
            if (req.Born.HasValue) { ch.BirthSeason = req.Born.Value; ch.AgeYears = (req.Season - ch.BirthSeason) / 4; }

            var f = Formative.Build(d, cohort, ch, req.Season, rng, _normTerms ?? (_normTerms = new NormTermCache())); // M16 snapshot: built lazily

            var x = new double[nA];
            if (f == null)
            {
                // Correlated standard normals: x = L z. Cohort-relative z-scores of the base axes.
                for (int i = 0; i < nA; i++)
                {
                    double s = 0;
                    for (int j = 0; j <= i; j++) s += d.CorrelationChol[i, j] * z[j];
                    x[i] = s;
                }
                if (pin.HasValue)
                {
                    int a = pin.Value.Axis;
                    double delta = pinTarget - x[a];
                    // Exact Gaussian conditioning on x[a] = target (unit variance): x += R[:,a] * delta.
                    for (int i = 0; i < nA; i++) x[i] += d.Correlation[i, a] * delta;
                }
            }
            else
            {
                // x = y + shift, y ~ N(0, R - D). The mean-zero shifts have covariance D, so Cov(x) = R exactly.
                var y = new double[nA];
                for (int i = 0; i < nA; i++)
                {
                    double s = 0;
                    for (int j = 0; j <= i; j++) s += f.Chol[i * nA + j] * z[j];
                    y[i] = s;
                }
                if (pin.HasValue)
                {
                    // Pin the final value: condition y (covariance M = R - D) on y[a] = target - shift[a].
                    int a = pin.Value.Axis;
                    double delta = pinTarget - f.AxisShift[a] - y[a];
                    for (int i = 0; i < nA; i++) y[i] += f.Cov[i * nA + a] / f.Cov[a * nA + a] * delta;
                }
                for (int i = 0; i < nA; i++) x[i] = y[i] + f.AxisShift[i];
            }
            for (int i = 0; i < nA; i++) ch.BaseAxes[i] = cohort.AxisMean(i) + cohort.AxisStd(i) * x[i];

            ch.Traits = DrawTraits(cohort, x, req.Profile, Math.Max(req.Temperature, 1e-6), rng, f);

            ch.SkillLevels = new double[nS];
            ch.Passions = new byte[nS];
            for (int s = 0; s < nS; s++)
            {
                double level = f == null
                    ? cohort.SkillMean(s) + cohort.SkillStd(s) * rng.NextGaussian()
                    : cohort.SkillMean(s) + cohort.SkillStd(s) * (f.SkillScale[s] * rng.NextGaussian() + f.SkillShift[s]);
                level = Math.Min(d.SkillMax, Math.Max(0.0, level));
                ch.SkillLevels[s] = level;
                // Passion odds rise with level. Always two draws so the stream stays aligned.
                double u1 = rng.NextDouble(), u2 = rng.NextDouble();
                double pAny = Math.Min(0.6, level / 30.0);
                ch.Passions[s] = (byte)(u1 < pAny ? (u2 < 0.25 ? 2 : 1) : 0);
            }

            if (f != null) f.RecordBackstory(d, cohort, ch);
            return ch;
        }

        private int[] DrawTraits(Cohort cohort, double[] x, PromotionProfile profile, double temperature, Pcg32 rng, Formative f)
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
                // Normalized so E[affinity * event factor] = 1 over the cohort: trait frequencies are preserved.
                double affinity = f == null ? Math.Exp(dot - d.AffinityNorm[t]) : Math.Exp(dot - f.TraitNorm[t]) * f.TraitFactor[t];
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

        /// <summary>A candidate's score against a profile: weighted cohort-relative z of effective axes and skills.</summary>
        public double Score(Cohort cohort, Character ch, PromotionProfile profile)
        {
            if (profile == null) return 0.0;
            double score = 0.0;
            if (profile.AxisWeights != null)
            {
                // M16 performance: only the weighted axes, each computed as EffectiveAxes would.
                for (int i = 0; i < ch.BaseAxes.Length; i++)
                    if (profile.AxisWeights[i] != 0.0) score += profile.AxisWeights[i] * cohort.AxisZ(i, ch.EffectiveAxis(_defs, i));
            }
            if (profile.SkillWeights != null)
            {
                for (int s = 0; s < ch.SkillLevels.Length; s++)
                    if (profile.SkillWeights[s] != 0.0) score += profile.SkillWeights[s] * cohort.SkillZ(s, ch.SkillLevels[s]);
            }
            return score;
        }

        /// <summary>
        /// How much an event's nudge raises a profile's score: sum of axis weight x axis nudge, skill weight x skill nudge,
        /// and log(trait tilt) x log(trait factor). 0 for a neutral profile. Used to pick which formative events a
        /// character's biography tells, so a riot leader's story leads with the conquest rather than the plague.
        /// </summary>
        public static double Relevance(WorldDefs d, FormativeEventDef e, PromotionProfile profile)
        {
            if (profile == null) return 0.0;
            double r = 0;
            if (profile.AxisWeights != null) for (int i = 0; i < e.AxisNudge.Length; i++) r += profile.AxisWeights[i] * e.AxisNudge[i];
            if (profile.SkillWeights != null) for (int s = 0; s < e.SkillNudge.Length; s++) r += profile.SkillWeights[s] * e.SkillNudge[s];
            if (profile.TraitTilts != null)
                for (int t = 0; t < e.TraitFactor.Length; t++)
                    if (profile.TraitTilts[t] > 0) r += Math.Log(profile.TraitTilts[t]) * Math.Log(e.TraitFactor[t]);
            return r;
        }

        /// <summary>Choose up to MaxBiographyEvents of the character's formative experiences, weighted by
        /// severity x exp(relevance / temperature), and write them into the biography in chronological order.</summary>
        private void WriteFormativeBiography(Character ch, PromotionProfile profile, double temperature, Pcg32 rng)
        {
            var b = ch.Backstory;
            if (b.Count == 0) return;
            int max = Math.Max(0, _defs.MaxBiographyEvents);
            if (b.Count <= max)
            {
                foreach (var x in b) x.InBiography = true;
            }
            else
            {
                var w = new double[b.Count];
                for (int i = 0; i < w.Length; i++)
                    w[i] = Math.Max(b[i].Severity, 1e-9) * Math.Exp(Relevance(_defs, _defs.Events[b[i].EventType], profile) / temperature);
                for (int k = 0; k < max; k++)
                {
                    double total = 0;
                    for (int i = 0; i < w.Length; i++) if (!b[i].InBiography) total += w[i];
                    double r = rng.NextDouble() * total, acc = 0;
                    int pick = -1;
                    for (int i = 0; i < w.Length; i++)
                    {
                        if (b[i].InBiography) continue;
                        pick = i; acc += w[i];
                        if (r < acc) break;
                    }
                    b[pick].InBiography = true;
                }
            }
            foreach (var x in b)
            {
                if (!x.InBiography) continue;
                var def = _defs.Events[x.EventType];
                string line = "Age " + x.AgeYears + " (season " + x.Season + "): " + def.Phrase;
                if (x.OtherParty >= 0) line += " (by party " + x.OtherParty + ")";
                ch.Biography.Add(line + ".");
            }
        }

        /// <summary>
        /// The formative events one candidate lived through, whether each marked them, and the resulting mean-zero
        /// adjustments. For an event with exposure p and nudge n: marked people shift by +c*n*(1-p), everyone else by
        /// -c*n*p (mean 0, covariance c^2*p*(1-p)*n*n^T). The Gaussian part is drawn from R - D, D the summed event
        /// covariance, so axis means AND covariance match the cohort exactly. c (normally 1) shrinks all nudges if
        /// so many events pile up that R - D would stop being positive definite.
        /// </summary>
        /// <summary>
        /// Direct-mapped memo of one formative event's trait-normalizer term,
        ///   log( (p e^{an (1-p)} ft + (1-p) e^{-an p}) / z ),
        /// keyed on its exact inputs (compared bit for bit), so a hit returns exactly what the expression computes. Drafts
        /// from one settlement see the same few events over and over, and the exp/log calls dominated drafting.
        /// </summary>
        private sealed class NormTermCache
        {
            private const int Size = 4096; // power of two
            private readonly long[] _p = new long[Size], _ft = new long[Size], _an = new long[Size], _z = new long[Size];
            private readonly double[] _value = new double[Size];
            private readonly bool[] _used = new bool[Size];

            public double Get(double p, double ft, double an, double z)
            {
                long bp = BitConverter.DoubleToInt64Bits(p), bf = BitConverter.DoubleToInt64Bits(ft);
                long ba = BitConverter.DoubleToInt64Bits(an), bz = BitConverter.DoubleToInt64Bits(z);
                ulong h = unchecked((ulong)bp * 0x9E3779B97F4A7C15UL ^ (ulong)bf * 0xC2B2AE3D27D4EB4FUL ^ (ulong)ba * 0x165667B19E3779F9UL ^ (ulong)bz);
                int i = (int)((h ^ (h >> 29)) & (Size - 1));
                if (_used[i] && _p[i] == bp && _ft[i] == bf && _an[i] == ba && _z[i] == bz) return _value[i];
                double v = Math.Log((p * Math.Exp(an * (1 - p)) * ft + (1 - p) * Math.Exp(-an * p)) / z);
                _used[i] = true; _p[i] = bp; _ft[i] = bf; _an[i] = ba; _z[i] = bz; _value[i] = v;
                return v;
            }
        }

        private sealed class Formative
        {
            public readonly List<CohortEvent> Events = new List<CohortEvent>();
            public readonly List<double> P = new List<double>();
            public readonly List<bool> Marked = new List<bool>();
            public readonly List<int> AgeAt = new List<int>();
            public double C = 1.0;
            /// <summary>Row-major nA x nA (flat: multi-dimensional arrays are slow to allocate, and this runs per candidate).</summary>
            public double[] Cov, Chol;
            public double[] AxisShift, SkillShift, SkillScale, TraitNorm, TraitFactor;

            /// <summary>Null when no event falls in the candidate's formative window (the M1 code path).</summary>
            public static Formative Build(WorldDefs d, Cohort cohort, Character ch, int season, Pcg32 rng, NormTermCache cache)
            {
                var h = cohort.History;
                if (h.Count == 0 || d.Events.Length == 0) return null;
                Formative f = null;
                for (int k = 0; k < h.Count; k++)
                {
                    var e = h[k];
                    if (e.Season > season || e.Type < 0 || e.Type >= d.Events.Length) continue;
                    int age = (int)Math.Floor((e.Season - ch.BirthSeason) / 4.0);
                    if (age < d.FormativeMinAge || age > d.FormativeMaxAge) continue;
                    if (f == null) f = new Formative();
                    double p = Math.Min(d.MaxExposure, Math.Max(0.0, e.Severity * d.Events[e.Type].Exposure));
                    f.Events.Add(e); f.P.Add(p); f.AgeAt.Add(age);
                    f.Marked.Add(rng.NextDouble() < p); // one draw per in-window event, always
                }
                if (f == null) return null;
                f.Compute(d, cache);
                return f;
            }

            private void Compute(WorldDefs d, NormTermCache cache)
            {
                int nA = d.Axes.Length, nS = d.Skills.Length, nT = d.Traits.Length;

                // Event covariance D (axes) and per-skill variance V, at c = 1.
                var D = new double[nA * nA]; // row-major nA x nA (flat: multi-dimensional arrays are slow to allocate)
                var V = new double[nS];
                for (int k = 0; k < Events.Count; k++)
                {
                    var def = d.Events[Events[k].Type];
                    double q = P[k] * (1 - P[k]);
                    for (int i = 0; i < nA; i++)
                        for (int j = 0; j < nA; j++) D[i * nA + j] += q * def.AxisNudge[i] * def.AxisNudge[j];
                    for (int s = 0; s < nS; s++) V[s] += q * def.SkillNudge[s] * def.SkillNudge[s];
                }
                double maxV = 0; foreach (var v in V) maxV = Math.Max(maxV, v);

                Cov = new double[nA * nA];
                for (int iter = 0; ; iter++)
                {
                    double c2 = C * C;
                    for (int i = 0; i < nA; i++)
                        for (int j = 0; j < nA; j++) Cov[i * nA + j] = d.Correlation[i, j] - c2 * D[i * nA + j];
                    Chol = TryCholesky(Cov, nA);
                    if (Chol != null && c2 * maxV <= 0.9) break;
                    if (iter >= 30)
                    {
                        // Give up on nudging this candidate: plain cohort draw.
                        C = 0;
                        Chol = new double[nA * nA];
                        for (int i = 0; i < nA; i++)
                            for (int j = 0; j < nA; j++) { Cov[i * nA + j] = d.Correlation[i, j]; Chol[i * nA + j] = d.CorrelationChol[i, j]; }
                        break;
                    }
                    C *= 0.7;
                }

                AxisShift = new double[nA];
                SkillShift = new double[nS];
                for (int k = 0; k < Events.Count; k++)
                {
                    var def = d.Events[Events[k].Type];
                    double m = Marked[k] ? 1 - P[k] : -P[k];
                    for (int i = 0; i < nA; i++) AxisShift[i] += C * def.AxisNudge[i] * m;
                    for (int s = 0; s < nS; s++) SkillShift[s] += C * def.SkillNudge[s] * m;
                }
                SkillScale = new double[nS];
                for (int s = 0; s < nS; s++) SkillScale[s] = Math.Sqrt(1 - C * C * V[s]);

                // Traits: affinity exp(a.x) times event factors. Normalizer is the exact log-expectation:
                //   0.5 a^T (R - D) a  +  sum_e log( [p e^{a.c n (1-p)} f + (1-p) e^{-a.c n p}] / (p f + 1 - p) )
                TraitNorm = new double[nT];
                TraitFactor = new double[nT];
                for (int t = 0; t < nT; t++)
                {
                    var a = d.Traits[t].AxisAffinity;
                    double q = 0;
                    for (int i = 0; i < nA; i++)
                        for (int j = 0; j < nA; j++) q += a[i] * Cov[i * nA + j] * a[j];
                    double norm = 0.5 * q, factor = 1.0;
                    for (int k = 0; k < Events.Count; k++)
                    {
                        var def = d.Events[Events[k].Type];
                        double p = P[k], ft = def.TraitFactor[t];
                        double an = 0;
                        for (int i = 0; i < nA; i++) an += a[i] * C * def.AxisNudge[i];
                        double z = p * ft + (1 - p);
                        norm += cache.Get(p, ft, an, z);
                        factor *= (Marked[k] ? ft : 1.0) / z;
                    }
                    TraitNorm[t] = norm;
                    TraitFactor[t] = factor;
                }
            }

            /// <summary>Linear.TryCholesky on a flat row-major n x n matrix (same arithmetic, same order).</summary>
            private static double[] TryCholesky(double[] a, int n)
            {
                var l = new double[n * n];
                for (int i = 0; i < n; i++)
                {
                    for (int j = 0; j <= i; j++)
                    {
                        double sum = a[i * n + j];
                        for (int k = 0; k < j; k++) sum -= l[i * n + k] * l[j * n + k];
                        if (i == j)
                        {
                            if (sum <= 1e-12) return null;
                            l[i * n + i] = Math.Sqrt(sum);
                        }
                        else l[i * n + j] = sum / l[j * n + j];
                    }
                }
                return l;
            }

            public void RecordBackstory(WorldDefs d, Cohort cohort, Character ch)
            {
                int nA = d.Axes.Length, nS = d.Skills.Length, nT = d.Traits.Length;
                for (int k = 0; k < Events.Count; k++)
                {
                    if (!Marked[k]) continue;
                    var e = Events[k];
                    var def = d.Events[e.Type];
                    double p = P[k];
                    var x = new FormativeExperience
                    {
                        EventId = e.Id, EventType = e.Type, Season = e.Season, AgeYears = AgeAt[k],
                        Severity = e.Severity, Exposure = p, OtherParty = e.OtherParty,
                        AxisShift = new double[nA], SkillShift = new double[nS], TraitFactor = new double[nT],
                    };
                    for (int i = 0; i < nA; i++) x.AxisShift[i] = C * def.AxisNudge[i] * (1 - p) * cohort.AxisStd(i);
                    for (int s = 0; s < nS; s++) x.SkillShift[s] = C * def.SkillNudge[s] * (1 - p) * cohort.SkillStd(s);
                    for (int t = 0; t < nT; t++) x.TraitFactor[t] = def.TraitFactor[t] / (p * def.TraitFactor[t] + 1 - p);
                    ch.Backstory.Add(x);
                }
            }
        }
    }
}
