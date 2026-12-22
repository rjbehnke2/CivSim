using System;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;
using CivSim.Core.Rng;
using CivSim.Core.Stats;

namespace CivSim.Core.Promotion
{
    /// <summary>
    /// Cohort splitting (DESIGN 4.6, M4). Both kinds of split draft virtual people with the same code as promotion
    /// (Promoter.Draft), estimate the sub-group's moments from them, and carve that sub-group out of the cohort:
    ///   - TakeTilted: an event-driven split (a movement's followers): drafts weighted by exp(score / temperature)
    ///     against a profile, the same exponential tilt promotion uses, scaled up to k people.
    ///   - SplitTwoMeans: the statistical safety net: 2-means on the drafts' standardized axes.
    /// The estimated slice is carved out exactly (Cohort.Carve), so the cohort keeps precisely the rest and totals are
    /// conserved. Estimated moments are noisy (they come from a few hundred drafts), so before carving they are pulled
    /// toward the cohort's own moments, as little as needed, until the rest keeps at least MinRestVariance of the
    /// cohort's variance; separately for each axis and skill (alpha = 1, 1/2, 1/4, ...; alpha = 0 is an average slice),
    /// so one noisy dimension doesn't flatten the others.
    /// </summary>
    public sealed class Splitter
    {
        public const double MinRestVariance = 0.25;
        private readonly WorldDefs _defs;
        private readonly Promoter _promoter;

        public Splitter(WorldDefs defs, Promoter promoter) { _defs = defs; _promoter = promoter; }

        /// <summary>Draw n virtual members of the cohort (as of the given season, for formative history).</summary>
        public Character[] Drafts(Cohort c, int n, int season, PromotionProfile profile, Pcg32 rng)
        {
            var req = new PromotionRequest { CohortKey = c.Key, Season = season, CharacterId = 0, Profile = profile ?? PromotionProfile.Neutral() };
            var d = new Character[n];
            for (int i = 0; i < n; i++) d[i] = _promoter.Draft(c, req, rng);
            return d;
        }

        /// <summary>Carve out k members tilted toward a profile and return them. The slice's grievance is the cohort's
        /// (the caller may change it before absorbing; Carve has already balanced the rest only for the value set here).</summary>
        public PopulationSlice TakeTilted(Cohort c, long k, PromotionProfile profile, double temperature, int season, int draws, Pcg32 rng, double sliceGrievance)
        {
            k = Math.Min(k, c.Count - 1);
            if (k <= 0) return null;
            var drafts = Drafts(c, draws, season, profile, rng);
            var w = new double[draws];
            double best = double.NegativeInfinity;
            for (int i = 0; i < draws; i++) { w[i] = _promoter.Score(c, drafts[i], profile); if (w[i] > best) best = w[i]; }
            double t = Math.Max(temperature, 1e-6);
            for (int i = 0; i < draws; i++) w[i] = Math.Exp((w[i] - best) / t);
            var slice = Estimate(c, drafts, w, k);
            slice.Ideas = c.Ideas.Portion(k, c.Count, rng);
            slice.Grievance = sliceGrievance;
            c.Carve(slice);
            return slice;
        }

        /// <summary>
        /// Carve out k members selected by an exponential tilt, without drafts (M5: jobs, migrants, founders). For an
        /// independent normal marginal, tilting by exp(lambda x) shifts the mean by lambda sigma^2 and keeps the spread,
        /// so the slice's mean on dimension j moves by shiftZ[j] of the cohort's std. Each dimension's shift is halved
        /// until the rest keeps MinRestVariance of the variance (as in Estimate). Traits are taken in proportion
        /// (stochastic rounding, one draw per trait). Null shifts mean no tilt. Grievance: the cohort's.
        /// </summary>
        public static PopulationSlice TakeShifted(Cohort c, long k, double[] axisShiftZ, double[] skillShiftZ, Pcg32 rng)
        {
            int nA = c.Axes.Length, nS = c.Skills.Length, nT = c.TraitCounts.Length;
            long n = c.Count;
            if (k <= 0 || n <= 0) return PopulationSlice.Empty(nA, nS, nT);
            if (k >= n)
            {
                for (int t = 0; t < nT; t++) rng.NextDouble();
                return c.TakeAll();
            }
            var slice = new PopulationSlice { Axes = new RunningStats[nA], Skills = new RunningStats[nS], TraitCounts = new long[nT] };
            for (int j = 0; j < nA; j++) slice.Axes[j] = new RunningStats();
            for (int j = 0; j < nS; j++) slice.Skills[j] = new RunningStats();
            slice.Ideas = new IdeaSet();
            FillShifted(c, k, axisShiftZ, skillShiftZ, rng, slice);
            c.Carve(slice);
            return slice;
        }

        /// <summary>TakeShifted's slice for 0 &lt; k &lt; n, written into <paramref name="slice"/> (of the cohort's shape,
        /// overwritten): the same arithmetic and draws (M16 performance: MoveShifted reuses one slice).</summary>
        private static void FillShifted(Cohort c, long k, double[] axisShiftZ, double[] skillShiftZ, Pcg32 rng, PopulationSlice slice)
        {
            int nA = c.Axes.Length, nS = c.Skills.Length, nT = c.TraitCounts.Length;
            long n = c.Count;
            slice.Grievance = c.Grievance;
            for (int j = 0; j < nA + nS; j++)
            {
                var parent = j < nA ? c.Axes[j] : c.Skills[j - nA];
                double z = j < nA ? (axisShiftZ != null ? axisShiftZ[j] : 0) : (skillShiftZ != null ? skillShiftZ[j - nA] : 0);
                double pm = parent.Mean, pv = parent.Variance;
                RunningStats st = j < nA ? slice.Axes[j] : slice.Skills[j - nA];
                for (int tries = 0; ; tries++)
                {
                    st.SetMoments(k, pm + z * Math.Sqrt(pv), Math.Sqrt(pv));
                    if (z == 0) break;
                    double rn = n - k, rs = parent.Sum - st.Sum, rss = parent.SumSq - st.SumSq;
                    double rv = rss / rn - (rs / rn) * (rs / rn);
                    if (rv >= MinRestVariance * pv) break;
                    z = tries >= 6 ? 0 : z * 0.5;
                }
            }
            double f = (double)k / n;
            c.Ideas.PortionInto(k, n, rng, slice.Ideas);
            for (int t = 0; t < nT; t++)
            {
                double x = Math.Max(0, c.TraitCounts[t]) * f, fl = Math.Floor(x);
                long m = (long)fl + (rng.NextDouble() < x - fl ? 1 : 0);
                slice.TraitCounts[t] = Math.Max(0, Math.Min(m, c.TraitCounts[t]));
            }
        }

        [ThreadStatic] private static PopulationSlice _moveScratch;

        /// <summary>to.Absorb(TakeShifted(from, k, ...)) with the same draws and arithmetic, without allocating.</summary>
        public static void MoveShifted(Cohort from, Cohort to, long k, double[] axisShiftZ, double[] skillShiftZ, Pcg32 rng)
        {
            long n = from.Count;
            if (k <= 0 || n <= 0) return; // TakeShifted returns an empty slice, which Absorb ignores
            if (k >= n)
            {
                for (int t = 0; t < from.TraitCounts.Length; t++) rng.NextDouble();
                to.AbsorbAll(from);
                return;
            }
            int nA = from.Axes.Length, nS = from.Skills.Length, nT = from.TraitCounts.Length;
            var slice = _moveScratch;
            if (slice == null || slice.Axes.Length != nA || slice.Skills.Length != nS || slice.TraitCounts.Length != nT)
            {
                _moveScratch = slice = PopulationSlice.Empty(nA, nS, nT);
                slice.Ideas = new IdeaSet();
            }
            FillShifted(from, k, axisShiftZ, skillShiftZ, rng, slice);
            from.Carve(slice);
            to.Absorb(slice);
        }

        /// <summary>Statistical split: 2-means on drafted members' base axes (in baseline-std units), started from the two halves of
        /// the axis with the largest spread relative to baseline. Carves out the cluster on that axis's high side and
        /// returns it, or returns null (no change) when either side would have fewer than minSize people.</summary>
        public PopulationSlice SplitTwoMeans(Cohort c, double[] baselineStd, int season, int draws, long minSize, Pcg32 rng, out int axis)
        {
            int nA = _defs.Axes.Length;
            axis = 0; double worst = 0;
            for (int i = 0; i < nA; i++) { double r = c.AxisStd(i) / baselineStd[i]; if (r > worst) { worst = r; axis = i; } }
            var drafts = Drafts(c, draws, season, null, rng);
            var z = new double[draws][];
            for (int k = 0; k < draws; k++)
            {
                z[k] = new double[nA];
                // Standardize by the baseline spread, not the cohort's own: the excess spread is what the split should see.
                for (int i = 0; i < nA; i++) z[k][i] = (drafts[k].BaseAxes[i] - c.AxisMean(i)) / baselineStd[i];
            }
            var side = new bool[draws];
            for (int k = 0; k < draws; k++) side[k] = z[k][axis] > 0;
            for (int iter = 0; iter < 20; iter++)
            {
                var ca = new double[nA]; var cb = new double[nA]; int na = 0, nb = 0;
                for (int k = 0; k < draws; k++)
                {
                    var tgt = side[k] ? ca : cb;
                    for (int i = 0; i < nA; i++) tgt[i] += z[k][i];
                    if (side[k]) na++; else nb++;
                }
                if (na == 0 || nb == 0) return null;
                for (int i = 0; i < nA; i++) { ca[i] /= na; cb[i] /= nb; }
                bool changed = false;
                for (int k = 0; k < draws; k++)
                {
                    double da = 0, db = 0;
                    for (int i = 0; i < nA; i++) { da += (z[k][i] - ca[i]) * (z[k][i] - ca[i]); db += (z[k][i] - cb[i]) * (z[k][i] - cb[i]); }
                    bool s = da < db;
                    if (s != side[k]) { side[k] = s; changed = true; }
                }
                if (!changed) break;
            }
            int high = 0; for (int k = 0; k < draws; k++) if (side[k]) high++;
            long kHigh = (long)Math.Round(c.Count * (double)high / draws);
            if (kHigh < minSize || c.Count - kHigh < minSize) return null;
            var w = new double[draws];
            for (int k = 0; k < draws; k++) w[k] = side[k] ? 1 : 0;
            var slice = Estimate(c, drafts, w, kHigh);
            slice.Ideas = c.Ideas.Portion(kHigh, c.Count, rng);
            slice.Grievance = c.Grievance;
            c.Carve(slice);
            return slice;
        }

        /// <summary>A slice of k people with the drafts' weighted moments, pulled toward the cohort's moments just enough
        /// for the rest to stay valid (see the class summary).</summary>
        private PopulationSlice Estimate(Cohort c, Character[] drafts, double[] w, long k)
        {
            int nA = _defs.Axes.Length, nS = _defs.Skills.Length, nT = _defs.Traits.Length;
            double wSum = 0; foreach (var x in w) wSum += x;
            var mean = new double[nA + nS]; var var = new double[nA + nS]; var trait = new double[nT];
            for (int j = 0; j < nA + nS; j++)
            {
                double m = 0, m2 = 0;
                for (int i = 0; i < drafts.Length; i++)
                {
                    double v = j < nA ? drafts[i].BaseAxes[j] : drafts[i].SkillLevels[j - nA];
                    m += w[i] * v; m2 += w[i] * v * v;
                }
                m /= wSum; mean[j] = m; var[j] = Math.Max(0, m2 / wSum - m * m);
            }
            for (int i = 0; i < drafts.Length; i++) foreach (var t in drafts[i].Traits) trait[t] += w[i];

            long n = c.Count;
            var slice = PopulationSlice.Empty(nA, nS, nT);
            for (int j = 0; j < nA + nS; j++)
            {
                var parent = j < nA ? c.Axes[j] : c.Skills[j - nA];
                double pm = parent.Mean, pv = parent.Variance;
                RunningStats st = null;
                for (double alpha = 1; ; alpha *= 0.5)
                {
                    if (alpha < 1.0 / 64) alpha = 0;
                    double sm = pm + alpha * (mean[j] - pm), sv = Math.Max(0, pv + alpha * (var[j] - pv));
                    st = RunningStats.FromMoments(k, sm, Math.Sqrt(sv));
                    // Rest's variance after carving.
                    double rn = n - k, rs = parent.Sum - st.Sum, rss = parent.SumSq - st.SumSq;
                    double rv = rss / rn - (rs / rn) * (rs / rn);
                    if (alpha == 0 || rv >= MinRestVariance * pv) break;
                }
                if (j < nA) slice.Axes[j] = st; else slice.Skills[j - nA] = st;
            }
            for (int t = 0; t < nT; t++)
            {
                long cnt = (long)Math.Round(k * trait[t] / wSum);
                long lo = Math.Max(0, c.TraitCounts[t] - (n - k)), hi = Math.Min(c.TraitCounts[t], k);
                slice.TraitCounts[t] = Math.Max(lo, Math.Min(hi, cnt));
            }
            return slice;
        }
    }
}
