using System;

namespace CivSim.Core.Rng
{
    /// <summary>Stable 64-bit hashing used to derive independent seeds. Never use object.GetHashCode for this.</summary>
    public static class SeedMix
    {
        public static ulong SplitMix64(ulong x)
        {
            unchecked
            {
                x += 0x9E3779B97F4A7C15UL;
                x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
                x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
                return x ^ (x >> 31);
            }
        }

        public static ulong Combine(ulong h, ulong v)
        {
            unchecked { return SplitMix64(h ^ (SplitMix64(v) + 0x9E3779B97F4A7C15UL + (h << 6) + (h >> 2))); }
        }

        public static ulong Of(ulong a, ulong b) { return Combine(SplitMix64(a), b); }
        public static ulong Of(ulong a, ulong b, ulong c) { return Combine(Of(a, b), c); }
        public static ulong Of(ulong a, ulong b, ulong c, ulong d) { return Combine(Of(a, b, c), d); }
    }

    /// <summary>PCG-XSH-RR 32-bit generator. Same output on every platform and Unity version.</summary>
    public sealed class Pcg32
    {
        private ulong _state;
        private readonly ulong _inc;

        public Pcg32(ulong seed, ulong stream = 0xDA3E39CB94B95BDBUL)
        {
            unchecked
            {
                _state = 0UL;
                _inc = (stream << 1) | 1UL;
                NextUInt();
                _state += seed;
                NextUInt();
            }
        }

        public uint NextUInt()
        {
            unchecked
            {
                ulong old = _state;
                _state = old * 6364136223846793005UL + _inc;
                uint xorshifted = (uint)(((old >> 18) ^ old) >> 27);
                int rot = (int)(old >> 59);
                return (xorshifted >> rot) | (xorshifted << ((-rot) & 31));
            }
        }

        /// <summary>Uniform in [0,1) with 53 bits of resolution. Consumes exactly two draws.</summary>
        public double NextDouble()
        {
            double a = NextUInt() >> 5;
            double b = NextUInt() >> 6;
            return (a * 67108864.0 + b) * (1.0 / 9007199254740992.0);
        }

        /// <summary>Unbiased integer in [0, bound).</summary>
        public int NextInt(int bound)
        {
            if (bound <= 0) throw new ArgumentOutOfRangeException(nameof(bound));
            uint b = (uint)bound;
            uint threshold = unchecked(0u - b) % b;
            while (true)
            {
                uint r = NextUInt();
                if (r >= threshold) return (int)(r % b);
            }
        }

        /// <summary>Standard normal via Box-Muller. Always consumes exactly two doubles (no cached spare),
        /// so the number of draws never depends on hidden state.</summary>
        public double NextGaussian()
        {
            double u1 = 1.0 - NextDouble(); // (0,1]
            double u2 = NextDouble();
            return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
        }
    }
}
