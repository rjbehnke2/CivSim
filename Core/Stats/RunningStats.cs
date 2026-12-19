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

        public RunningStats Clone() { return new RunningStats { N = N, Sum = Sum, SumSq = SumSq }; }
    }
}
