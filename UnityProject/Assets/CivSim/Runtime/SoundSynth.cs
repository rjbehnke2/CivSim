using System;

namespace CivSim.Viewer
{
    /// <summary>
    /// The instruments and the room every skin's sounds are made with (SkinSounds), computed from sines and noise, so there
    /// are no sound files and nothing to license. Pure functions of their arguments (the noise is seeded): they run on
    /// worker threads. They add to a buffer of one channel; with wrap, what runs past its end goes on at its start, so
    /// that a loop has no seam. A skin with an instrument of its own keeps it in its own file.
    /// </summary>
    public static class SoundSynth
    {
        public const int MusicRate = 22050, CueRate = 44100;

        /// <summary>A note's pitch: 69 is the A of 440, 12 to the octave.</summary>
        public static double Hz(double midi) { return 440 * Math.Pow(2, (midi - 69) / 12); }

        /// <summary>An empty cue this long.</summary>
        public static float[] New(double seconds) { return new float[(int)(seconds * CueRate)]; }

        // ---------- voices ----------

        const int Waves = 8192;
        static readonly float[] Wave = MakeWave();
        static float[] MakeWave() { var t = new float[Waves + 1]; for (int i = 0; i <= Waves; i++) t[i] = (float)Math.Sin(2 * Math.PI * i / Waves); return t; }

        /// <summary>The sine of an angle of 0 or more, from a table: the music is tens of millions of them.</summary>
        public static double Sin(double a)
        {
            double x = a * (Waves / (2 * Math.PI));
            long i = (long)x;
            int k = (int)(i & (Waves - 1));
            return Wave[k] + (Wave[k + 1] - Wave[k]) * (x - i);
        }

        /// <summary>A soft held note, three partials, faded in and out along a cosine; a little of it on the other side.</summary>
        public static void Pad(float[] b, float[] other, int rate, double start, double f, double attack, double hold, double release, double amp, double dark)
        {
            int at = (int)(start * rate), n = (int)((attack + hold + release) * rate);
            double w = 2 * Math.PI * f / rate;
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / rate;
                double env = t < attack ? 0.5 - 0.5 * Math.Cos(Math.PI * t / attack) : t < attack + hold ? 1 : 0.5 + 0.5 * Math.Cos(Math.PI * (t - attack - hold) / release);
                double p = w * i, v = Sin(p) + (0.28 - 0.1 * dark) * Sin(2 * p) + 0.09 * Sin(3 * p + 0.4 * Sin(t * 0.9));
                float s = (float)(v * env * amp * (1 + 0.12 * Sin(2 * Math.PI * 0.13 * t)));
                int k = (at + i) % b.Length;
                b[k] += s; other[k] += s * 0.25f;
            }
        }

        /// <summary>A struck bell: three partials, the higher the shorter. Bells, chimes and (short) clicks.</summary>
        public static void Bell(float[] b, int rate, double start, double f, double length, double amp, bool wrap)
        {
            int at = (int)(start * rate), n = (int)(length * 1.6 * rate);
            double w = 2 * Math.PI * f / rate;
            for (int i = 0; i < n; i++)
            {
                if (at + i >= b.Length && !wrap) break;
                double t = (double)i / rate, x = t / length;
                double v = Sin(w * i) * Math.Exp(-4.5 * x) + 0.35 * Sin(2.0 * w * i) * Math.Exp(-7 * x) + (f * 2.76 < rate * 0.45 ? 0.18 * Sin(2.76 * w * i) * Math.Exp(-12 * x) : 0);
                b[(at + i) % b.Length] += (float)(v * amp * Math.Min(1, t / 0.004) * Math.Min(1, (n - i) / (0.02 * rate)));
            }
        }

        /// <summary>A soft horn that swells and fades. Never wraps.</summary>
        public static void Horn(float[] b, int rate, double start, double f, double length, double amp)
        {
            int at = (int)(start * rate), n = (int)(length * rate);
            double w = 2 * Math.PI * f / rate;
            for (int i = 0; i < n && at + i < b.Length; i++)
            {
                double x = (double)i / n, env = Math.Sin(Math.PI * Math.Pow(x, 0.6)), p = w * i, v = 0;
                for (int h = 1; h <= 6; h++) v += Sin(h * p) * Math.Pow(0.55, h - 1);
                b[at + i] += (float)(v * env * env * amp);
            }
        }

        /// <summary>A drum whose pitch drops as it is struck.</summary>
        public static void Drum(float[] b, int rate, double start, double f, double length, double amp, bool wrap)
        {
            int at = (int)(start * rate), n = (int)(length * rate);
            double p = 0;
            for (int i = 0; i < n; i++)
            {
                if (at + i >= b.Length && !wrap) break;
                double t = (double)i / rate;
                p += 2 * Math.PI * f * (1 + 1.1 * Math.Exp(-t * 28)) / rate;
                b[(at + i) % b.Length] += (float)((0.7 * Sin(p) + 0.45 * Sin(2.3 * p) * Math.Exp(-6 * t / length) + 0.25 * Sin(4.1 * p) * Math.Exp(-16 * t / length)) * Math.Exp(-5 * t / length) * amp * Math.Min(1, t / 0.003) * Math.Min(1, (n - i) / (0.02 * rate)));
            }
        }

        /// <summary>A burst of noise, dull (bright 0) to sharp (1). Never wraps.</summary>
        public static void Noise(float[] b, int rate, double start, double length, double amp, double bright, int seed)
        {
            var rng = new Random(seed);
            int at = (int)(start * rate), n = (int)(length * rate);
            double y = 0;
            for (int i = 0; i < n && at + i < b.Length; i++) { y += bright * (rng.NextDouble() * 2 - 1 - y); b[at + i] += (float)(y * amp * 2 * Math.Exp(-5.0 * i / n)); }
        }

        // ---------- the room ----------

        /// <summary>Four feedback delays with a dulled tail, mixed in: a large, soft room. With wrap the buffer is a loop and
        /// is run through twice, so the tail of its end is already there at its start.</summary>
        public static void Echo(float[] b, int rate, double mix, bool wrap, int spread)
        {
            var dry = (float[])b.Clone();
            foreach (double ms in new[] { 97.0, 131.0, 173.0, 211.0 })
            {
                int d = (int)(ms * rate / 1000) + spread;
                var line = new float[d];
                double low = 0;
                int at = 0;
                for (int pass = wrap ? 0 : 1; pass < 2; pass++)
                    for (int i = 0; i < b.Length; i++)
                    {
                        float y = line[at];
                        low += 0.35 * (y - low);
                        line[at] = (float)(dry[i] + 0.72 * low);
                        if (pass == 1) b[i] += (float)(y * mix);
                        if (++at == d) at = 0;
                    }
            }
        }

        /// <summary>Fade the last tenth out, so that a cue cut short by its length ends in silence.</summary>
        public static void Finish(float[] b, int rate)
        {
            int n = b.Length / 10;
            for (int i = 0; i < n; i++) b[b.Length - 1 - i] *= (float)i / n;
        }

        /// <summary>As loud as can be with this peak (0 to 1).</summary>
        public static void Scale(float[] b, double peak)
        {
            float max = 1e-6f;
            foreach (float v in b) max = Math.Max(max, Math.Abs(v));
            float k = (float)peak / max;
            for (int i = 0; i < b.Length; i++) b[i] *= k;
        }

        /// <summary>Two channels as one stereo buffer, at this peak.</summary>
        public static float[] Interleave(float[] l, float[] r, double peak)
        {
            var o = new float[l.Length * 2];
            for (int i = 0; i < l.Length; i++) { o[2 * i] = l[i]; o[2 * i + 1] = r[i]; }
            Scale(o, peak);
            return o;
        }
    }
}
