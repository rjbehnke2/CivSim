using System;
using CivSim.Core.Rng;

namespace CivSim.Core.Stats
{
    public static class NormalMath
    {
        /// <summary>Standard normal CDF (Marsaglia 2004 series; ~1e-15 absolute error). NaN gives NaN: the series ends when
        /// a term no longer changes the sum, which a sum that is not a number never does (nor equals itself).</summary>
        public static double Cdf(double x)
        {
            if (double.IsNaN(x)) return x;
            if (x < -37.0) return 0.0; // the series overflows a little past 37.6
            if (x > 37.0) return 1.0;
            double s = x, t = 0.0, b = x, q = x * x, i = 1.0;
            while (s != t)
            {
                t = s;
                i += 2.0;
                b *= q / i;
                s = t + b;
            }
            return 0.5 + s * Math.Exp(-0.5 * q - 0.91893853320467274178);
        }

        /// <summary>Inverse standard normal CDF (Acklam; ~1e-9 relative error). p must be in (0,1).</summary>
        public static double Quantile(double p)
        {
            if (!(p > 0.0 && p < 1.0)) throw new ArgumentOutOfRangeException(nameof(p));
            double[] a = { -3.969683028665376e+01, 2.209460984245205e+02, -2.759285104469687e+02, 1.383577518672690e+02, -3.066479806614716e+01, 2.506628277459239e+00 };
            double[] b = { -5.447609879822406e+01, 1.615858368580409e+02, -1.556989798598866e+02, 6.680131188771972e+01, -1.328068155288572e+01 };
            double[] c = { -7.784894002430293e-03, -3.223964580411365e-01, -2.400758277161838e+00, -2.549732539343734e+00, 4.374664141464968e+00, 2.938163982698783e+00 };
            double[] d = { 7.784695709041462e-03, 3.224671290700398e-01, 2.445134137142996e+00, 3.754408661907416e+00 };
            const double plow = 0.02425, phigh = 1 - plow;
            double q, r;
            if (p < plow)
            {
                q = Math.Sqrt(-2 * Math.Log(p));
                return (((((c[0] * q + c[1]) * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) /
                       ((((d[0] * q + d[1]) * q + d[2]) * q + d[3]) * q + 1);
            }
            if (p > phigh)
            {
                q = Math.Sqrt(-2 * Math.Log(1 - p));
                return -(((((c[0] * q + c[1]) * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) /
                        ((((d[0] * q + d[1]) * q + d[2]) * q + d[3]) * q + 1);
            }
            q = p - 0.5;
            r = q * q;
            return (((((a[0] * r + a[1]) * r + a[2]) * r + a[3]) * r + a[4]) * r + a[5]) * q /
                   (((((b[0] * r + b[1]) * r + b[2]) * r + b[3]) * r + b[4]) * r + 1);
        }

        /// <summary>Sample a standard normal conditioned on z >= minZ (inverse-CDF, so no rejection loop).
        /// Consumes exactly two doubles.</summary>
        public static double SampleUpperTail(Pcg32 rng, double minZ)
        {
            if (minZ > 8.0) minZ = 8.0;
            double u = rng.NextDouble();
            if (minZ <= 0.0)
            {
                double lo = Cdf(minZ);
                double p = lo + u * (1.0 - lo);
                if (p <= 0.0) p = double.Epsilon;
                if (p >= 1.0) p = 1.0 - 1e-16;
                return Quantile(p);
            }
            // Work in the upper tail directly to keep precision: Q(z) = q * v, v in (0,1].
            double q = Cdf(-minZ);
            double v = 1.0 - u;
            return -Quantile(q * v);
        }
    }
}
