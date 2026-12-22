using System;

namespace CivSim.Core.Stats
{
    /// <summary>
    /// Sufficient statistics (n, sum, sum of squares). Add and Remove are exact inverses, which is what
    /// makes promotion and demotion round-trip cleanly. Uses doubles; values are O(1) so cancellation in
    /// the variance formula is not a concern at the scales this game uses.
    /// </summary>
    public sealed class RunningStats
    {
        public long N;
        public double Sum;
        public double SumSq;

        public static RunningStats FromMoments(long n, double mean, double std)
        {
            return new RunningStats { N = n, Sum = n * mean, SumSq = n * (std * std + mean * mean) };
        }

        /// <summary>FromMoments(n, mean, std) written into this object (M16 performance: reused slices).</summary>
        public void SetMoments(long n, double mean, double std)
        {
            N = n; Sum = n * mean; SumSq = n * (std * std + mean * mean);
        }

        public double Mean { get { return N > 0 ? Sum / N : 0.0; } }

        public double Variance
        {
            get
            {
                if (N <= 0) return 0.0;
                double m = Sum / N;
                return Math.Max(0.0, SumSq / N - m * m);
            }
        }

        public double StdDev { get { return Math.Sqrt(Variance); } }

        public void Add(double x) { N++; Sum += x; SumSq += x * x; }

        public void Remove(double x)
        {
            if (N <= 0) throw new InvalidOperationException("Cannot remove from empty stats.");
            N--;
            if (N == 0) { Sum = 0; SumSq = 0; return; }
            Sum -= x; SumSq -= x * x;
        }

        public void Merge(RunningStats o) { N += o.N; Sum += o.Sum; SumSq += o.SumSq; }

        /// <summary>Exact inverse of Merge: remove a sub-group's statistics (the caller guarantees it is a sub-group).</summary>
        public void Subtract(RunningStats o)
        {
            if (o.N > N) throw new InvalidOperationException("Cannot subtract more members than the group has.");
            N -= o.N; Sum -= o.Sum; SumSq -= o.SumSq;
            if (N == 0) { Sum = 0; SumSq = 0; }
        }

        public RunningStats Clone() { return new RunningStats { N = N, Sum = Sum, SumSq = SumSq }; }

        /// <summary>
        /// Split off k "average" members: the returned stats have k members with this group's mean and variance,
        /// and this group keeps the rest (same mean and variance). How cohort-level flows (deaths, aging, migration)
        /// move people without tracking individuals.
        /// </summary>
        public RunningStats TakeAverage(long k)
        {
            if (k <= 0) return new RunningStats();
            if (k >= N) { var all = Clone(); N = 0; Sum = 0; SumSq = 0; return all; }
            double f = (double)k / N;
            var part = new RunningStats { N = k, Sum = Sum * f, SumSq = SumSq * f };
            N -= k; Sum -= part.Sum; SumSq -= part.SumSq;
            return part;
        }

        /// <summary>Shift every member by delta and add independent noise of variance addVar (e.g. learning with
        /// individual differences). Mean += delta, variance += addVar.</summary>
        public void Shift(double delta, double addVar)
        {
            if (N <= 0) return;
            SumSq += 2 * delta * Sum + N * (delta * delta + addVar);
            Sum += N * delta;
        }
    }
}
