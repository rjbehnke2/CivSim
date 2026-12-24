using System;

namespace CivSim.Viewer
{
    /// <summary>
    /// Every sound Kleio makes, computed from sines and noise when the app starts, so there are no sound files and
    /// nothing to license. Pure functions of their arguments (the noise is seeded): they run on a worker thread.
    /// Music is interleaved stereo and loops without a seam, as notes and echoes that run past the end wrap round to the
    /// start; cues are mono.
    /// </summary>
    public static class SoundSynth
    {
        public const int MusicRate = 22050, CueRate = 44100;
        public const int MusicSeconds = 96;
        const int Bar = 8; // seconds a chord lasts

        // Twelve chords (MIDI notes, low to high): a slow walk around D that never quite settles.
        static readonly int[][] Chords =
        {
            new[] { 38, 57, 62, 65, 69 }, new[] { 46, 58, 62, 65, 69 }, new[] { 41, 57, 60, 65, 67 }, new[] { 48, 55, 60, 64, 67 },
            new[] { 38, 57, 62, 64, 69 }, new[] { 43, 58, 62, 67, 69 }, new[] { 46, 58, 62, 65, 72 }, new[] { 45, 57, 60, 64, 67 },
            new[] { 41, 57, 60, 65, 69 }, new[] { 48, 55, 60, 64, 71 }, new[] { 43, 55, 58, 62, 69 }, new[] { 45, 57, 62, 64, 69 },
        };
        static readonly int[] Stars = { 74, 76, 77, 81, 84, 86, 88 };

        static double Hz(double midi) { return 440 * Math.Pow(2, (midi - 69) / 12); }

        /// <summary>The calm loop: soft held chords, and now and then a small bell, like a star coming out.</summary>
        public static float[] Music()
        {
            int n = MusicSeconds * MusicRate;
            float[] l = new float[n], r = new float[n];
            for (int c = 0; c < Chords.Length; c++)
                for (int k = 0; k < Chords[c].Length; k++)
                {
                    double f = Hz(Chords[c][k]), amp = k == 0 ? 0.30 : 0.13;
                    double pan = k == 0 ? 0 : (k - 2.5) * 0.35, start = c * Bar + k * 0.35;
                    Pad(l, r, MusicRate, start, f * 1.0011, 3.2, Bar - 3.2, 5.0, amp * (1 - Math.Max(0, pan)), 0);
                    Pad(r, l, MusicRate, start, f * 0.9989, 3.2, Bar - 3.2, 5.0, amp * (1 + Math.Min(0, pan)), 0);
                }
            var rng = new Random(5);
            for (double t = 3; t < MusicSeconds - 1; t += 2.5 + 4.5 * rng.NextDouble())
            {
                double f = Hz(Stars[rng.Next(Stars.Length)]), a = 0.05 + 0.05 * rng.NextDouble(), pan = rng.NextDouble();
                Bell(l, MusicRate, t, f, 3.5, a * (1 - 0.7 * pan), true);
                Bell(r, MusicRate, t, f, 3.5, a * (0.3 + 0.7 * pan), true);
            }
            Echo(l, MusicRate, 0.35, true, 0); Echo(r, MusicRate, 0.35, true, 11);
            return Interleave(l, r, 0.6);
        }

        /// <summary>The troubled layer, laid over the calm one in war and hunger: a low drone and a far drum. As long as
        /// the music and in its key, so the two stay together.</summary>
        public static float[] Tension()
        {
            int n = MusicSeconds * MusicRate;
            float[] l = new float[n], r = new float[n];
            for (int t = 0; t < MusicSeconds; t += Bar)
            {
                Pad(l, r, MusicRate, t, Hz(26 + (t / Bar % 4 == 3 ? 1 : 0)) * 2, 2.5, Bar - 2.5, 3, 0.35, 0.5);
                Pad(r, l, MusicRate, t, Hz(38) * 1.004, 2.5, Bar - 2.5, 3, 0.22, 0.5);
                Pad(l, r, MusicRate, t + 1, Hz(50) * 0.998, 3, Bar - 3, 3, 0.16, 0);
                Pad(r, l, MusicRate, t + 1, Hz(t / Bar % 4 == 3 ? 58 : 57), 3, Bar - 3, 3, 0.11, 0); // what a small speaker can play of it
                foreach (double at in new[] { 0.0, 0.55, 4.0 })
                {
                    Drum(l, MusicRate, t + at, 78, 0.9, at == 0.55 ? 0.3 : 0.55, true);
                    Drum(r, MusicRate, t + at, 78, 0.9, at == 0.55 ? 0.3 : 0.55, true);
                }
            }
            Echo(l, MusicRate, 0.3, true, 0); Echo(r, MusicRate, 0.3, true, 11);
            return Interleave(l, r, 0.6);
        }

        /// <summary>The sound of one cue.</summary>
        public static float[] Cue(Cue cue)
        {
            const int R = CueRate;
            float[] b;
            switch (cue)
            {
                case Viewer.Cue.Hunger: // two falling bells
                    b = New(3.2); Bell(b, R, 0, Hz(65), 1.8, 0.5, false); Bell(b, R, 0.45, Hz(62), 2.4, 0.5, false); break;
                case Viewer.Cue.Plague: // a low bell with a sour second
                    b = New(4); Bell(b, R, 0, Hz(50), 3.2, 0.7, false); Bell(b, R, 0.06, Hz(51), 2.6, 0.35, false); Bell(b, R, 0.9, Hz(50), 2.6, 0.4, false); break;
                case Viewer.Cue.War: // drums, and a horn far away
                    b = New(3.4); Drum(b, R, 0, 84, 1.0, 1, false); Drum(b, R, 0.28, 84, 0.8, 0.6, false); Drum(b, R, 0.56, 72, 1.4, 1, false);
                    Horn(b, R, 0.5, Hz(50), 1.9, 0.34); Horn(b, R, 0.5, Hz(57), 1.9, 0.26); break;
                case Viewer.Cue.Faith: // a rising chime
                    b = New(3.4); Bell(b, R, 0, Hz(74), 2, 0.3, false); Bell(b, R, 0.16, Hz(79), 2.2, 0.3, false); Bell(b, R, 0.32, Hz(81), 2.8, 0.34, false); break;
                case Viewer.Cue.Unrest: // a rattle over a tom
                    b = New(1.8); Drum(b, R, 0, 135, 0.4, 0.7, false); Drum(b, R, 0.17, 118, 0.4, 0.6, false); Drum(b, R, 0.3, 135, 0.6, 0.8, false); Noise(b, R, 0, 0.5, 0.14, 0.25, 3); break;
                case Viewer.Cue.Growth: // a warm fifth
                    b = New(3); Horn(b, R, 0, Hz(62), 1.5, 0.22); Horn(b, R, 0.25, Hz(69), 1.7, 0.2); Bell(b, R, 0.25, Hz(81), 1.6, 0.1, false); break;
                case Viewer.Cue.Peace:
                    b = New(3.4); Horn(b, R, 0, Hz(60), 2, 0.15); Horn(b, R, 0, Hz(64), 2, 0.13); Horn(b, R, 0.1, Hz(67), 2.1, 0.13); Bell(b, R, 0.3, Hz(79), 2, 0.12, false); break;
                case Viewer.Cue.Hand: // the unseen hand: a glint that climbs
                    b = New(2.4); for (int i = 0; i < 6; i++) Bell(b, R, i * 0.06, Hz(new[] { 69, 74, 76, 81, 86, 88 }[i]), 0.9 + 0.15 * i, 0.16 + 0.02 * i, false); break;
                case Viewer.Cue.Won:
                    b = New(5); { int[] m = { 62, 66, 69, 74, 78, 81 }; for (int i = 0; i < m.Length; i++) { Bell(b, R, i * 0.17, Hz(m[i]), 3, 0.3, false); Horn(b, R, i * 0.17, Hz(m[i] - 12), 2.6, 0.1); } } break;
                case Viewer.Cue.Lost:
                    b = New(5); { int[] m = { 69, 65, 62, 57 }; for (int i = 0; i < m.Length; i++) Bell(b, R, i * 0.42, Hz(m[i]), 2.6, 0.4, false); Horn(b, R, 1.3, Hz(38), 2.8, 0.25); } break;
                default: // Click
                    b = New(0.09); Bell(b, R, 0, 1250, 0.035, 0.5, false); Noise(b, R, 0, 0.012, 0.12, 0.8, 1); break;
            }
            if (cue != Viewer.Cue.Click) Echo(b, R, 0.22, false, 0);
            Finish(b, R);
            Scale(b, cue == Viewer.Cue.Click ? 0.35 : 0.75);
            return b;
        }

        static float[] New(double seconds) { return new float[(int)(seconds * CueRate)]; }

        // ---------- voices ----------

        const int Waves = 8192;
        static readonly float[] Wave = MakeWave();
        static float[] MakeWave() { var t = new float[Waves + 1]; for (int i = 0; i <= Waves; i++) t[i] = (float)Math.Sin(2 * Math.PI * i / Waves); return t; }

        /// <summary>The sine of an angle of 0 or more, from a table: the music is tens of millions of them.</summary>
        static double Sin(double a)
        {
            double x = a * (Waves / (2 * Math.PI));
            long i = (long)x;
            int k = (int)(i & (Waves - 1));
            return Wave[k] + (Wave[k + 1] - Wave[k]) * (x - i);
        }

        /// <summary>A soft held note, three partials, faded in and out along a cosine; a little of it on the other side.</summary>
        static void Pad(float[] b, float[] other, int rate, double start, double f, double attack, double hold, double release, double amp, double dark)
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

        static void Bell(float[] b, int rate, double start, double f, double length, double amp, bool wrap)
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

        static void Horn(float[] b, int rate, double start, double f, double length, double amp)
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

        static void Drum(float[] b, int rate, double start, double f, double length, double amp, bool wrap)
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

        static void Noise(float[] b, int rate, double start, double length, double amp, double bright, int seed)
        {
            var rng = new Random(seed);
            int at = (int)(start * rate), n = (int)(length * rate);
            double y = 0;
            for (int i = 0; i < n && at + i < b.Length; i++) { y += bright * (rng.NextDouble() * 2 - 1 - y); b[at + i] += (float)(y * amp * 2 * Math.Exp(-5.0 * i / n)); }
        }

        // ---------- the room ----------

        /// <summary>Four feedback delays with a dulled tail, mixed in: a large, soft room. With wrap the buffer is a loop and
        /// is run through twice, so the tail of its end is already there at its start.</summary>
        static void Echo(float[] b, int rate, double mix, bool wrap, int spread)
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
        static void Finish(float[] b, int rate)
        {
            int n = b.Length / 10;
            for (int i = 0; i < n; i++) b[b.Length - 1 - i] *= (float)i / n;
        }

        static void Scale(float[] b, double peak)
        {
            float max = 1e-6f;
            foreach (float v in b) max = Math.Max(max, Math.Abs(v));
            float k = (float)peak / max;
            for (int i = 0; i < b.Length; i++) b[i] *= k;
        }

        static float[] Interleave(float[] l, float[] r, double peak)
        {
            var o = new float[l.Length * 2];
            for (int i = 0; i < l.Length; i++) { o[2 * i] = l[i]; o[2 * i + 1] = r[i]; }
            Scale(o, peak);
            return o;
        }
    }
}
