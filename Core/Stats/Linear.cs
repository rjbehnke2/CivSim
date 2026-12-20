using System;

namespace CivSim.Core.Stats
{
    public static class Linear
    {
        /// <summary>Lower-triangular Cholesky factor L with L*L^T = a. Throws if a is not positive definite.</summary>
        public static double[,] Cholesky(double[,] a)
        {
            var l = TryCholesky(a);
            if (l == null) throw new ArgumentException("Matrix is not positive definite.");
            return l;
        }

        /// <summary>Like Cholesky, but returns null instead of throwing when a is not positive definite.</summary>
        public static double[,] TryCholesky(double[,] a)
        {
            int n = a.GetLength(0);
            if (a.GetLength(1) != n) throw new ArgumentException("Matrix must be square.");
            var l = new double[n, n];
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j <= i; j++)
                {
                    double sum = a[i, j];
                    for (int k = 0; k < j; k++) sum -= l[i, k] * l[j, k];
                    if (i == j)
                    {
                        if (sum <= 1e-12) return null;
                        l[i, i] = Math.Sqrt(sum);
                    }
                    else l[i, j] = sum / l[j, j];
                }
            }
            return l;
        }
    }
}
