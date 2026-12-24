using System;
using static CivSim.Viewer.SoundSynth;

namespace CivSim.Viewer
{
    /// <summary>The atlas's sounds: a study with old maps. A lute picks through a slow round in G, three beats to the bar, and a
    /// recorder joins it now and then; in trouble a clock ticks, low strings throb and a viol trembles over it. The cues are
    /// plucked strings, a recorder, and what is on the desk: pen, page, stamp and knuckles on wood.</summary>
    public sealed class AtlasSounds : SkinSounds
    {
        const int Bars = 32, MusicSeconds = 88;
        const double Bar = (double)MusicSeconds / Bars, Beat = Bar / 3;

        // A bass note and three over it for each bar, in four lines of eight; the last leads back to the first.
        static readonly int[][] Chords =
        {
            new[] { 43, 59, 62, 67 }, new[] { 42, 57, 62, 66 }, new[] { 40, 55, 59, 64 }, new[] { 48, 55, 60, 64 }, new[] { 47, 55, 62, 67 }, new[] { 45, 57, 60, 64 }, new[] { 38, 57, 62, 66 }, new[] { 43, 55, 59, 62 },
            new[] { 40, 55, 59, 64 }, new[] { 47, 54, 59, 62 }, new[] { 48, 55, 60, 64 }, new[] { 47, 55, 59, 62 }, new[] { 45, 57, 60, 64 }, new[] { 43, 55, 59, 64 }, new[] { 42, 57, 60, 62 }, new[] { 43, 55, 59, 62 },
            new[] { 48, 55, 60, 64 }, new[] { 38, 54, 57, 62 }, new[] { 47, 54, 59, 66 }, new[] { 40, 55, 59, 64 }, new[] { 45, 57, 60, 64 }, new[] { 38, 57, 60, 66 }, new[] { 43, 59, 62, 67 }, new[] { 41, 55, 59, 62 },
            new[] { 40, 55, 59, 64 }, new[] { 48, 55, 60, 64 }, new[] { 45, 55, 60, 64 }, new[] { 38, 54, 57, 62 }, new[] { 47, 55, 62, 67 }, new[] { 48, 57, 60, 64 }, new[] { 38, 55, 57, 62 }, new[] { 38, 54, 57, 62 },
        };
        /// <summary>Which of the four a bar's six quavers pick, by turns; -1 rests.</summary>
        static readonly int[][] Picks = { new[] { 0, 1, 2, 3, 2, 1 }, new[] { 0, 2, 1, 3, -1, 2 }, new[] { 0, 1, 3, 2, 1, -1 }, new[] { 0, -1, 2, 1, 3, 2 } };
        // The recorder: bar, beat, note, beats. It is silent for more than half of the round.
        static readonly double[][] Tune =
        {
            new[] { 2, 0, 71, 2.0 }, new[] { 2, 2, 72, 1.0 }, new[] { 3, 0, 74, 1.5 }, new[] { 3, 1.5, 72, 0.5 }, new[] { 3, 2, 71, 1.0 }, new[] { 4, 0, 69, 1.0 }, new[] { 4, 1, 67, 2.0 }, new[] { 5, 1, 69, 1.0 }, new[] { 5, 2, 71, 1.0 }, new[] { 6, 0, 69, 2.6 },
            new[] { 16, 0, 76, 2.0 }, new[] { 16, 2, 74, 1.0 }, new[] { 17, 0, 74, 1.0 }, new[] { 17, 1, 72, 1.0 }, new[] { 17, 2, 69, 1.0 }, new[] { 18, 0, 71, 2.6 }, new[] { 19, 1, 67, 1.0 }, new[] { 19, 2, 71, 1.0 }, new[] { 20, 0, 72, 1.5 }, new[] { 20, 1.5, 71, 0.5 }, new[] { 20, 2, 69, 1.0 }, new[] { 21, 0, 66, 1.0 }, new[] { 21, 1, 69, 1.0 }, new[] { 22, 0, 67, 2.8 },
            new[] { 28, 1, 74, 1.0 }, new[] { 28, 2, 71, 1.0 }, new[] { 29, 0, 72, 1.5 }, new[] { 29, 1.5, 71, 0.5 }, new[] { 29, 2, 69, 1.0 }, new[] { 30, 0, 67, 1.0 }, new[] { 30, 1, 69, 1.9 },
        };

        /// <summary>The calm loop: the lute's round and the recorder over it.</summary>
        public override float[] Music()
        {
            int n = MusicSeconds * MusicRate;
            float[] l = new float[n], r = new float[n];
            var rng = new Random(11); // a hand is never quite even
            for (int bar = 0; bar < Bars; bar++)
            {
                var pick = Picks[(bar + bar / 8) % 4];
                for (int q = 0; q < 6; q++)
                {
                    if (pick[q] < 0) continue;
                    bool bass = pick[q] == 0;
                    double at = bar * Bar + q * Beat / 2 + 0.012 * rng.NextDouble(), amp = (bass ? 0.34 : q % 2 == 0 ? 0.21 : 0.17) * (0.85 + 0.3 * rng.NextDouble());
                    Lute(l, r, MusicRate, at, Hz(Chords[bar][pick[q]]), bass ? 2.6 : 1.7, amp, 0.45, bass ? 0.5 : 0.32 + 0.12 * pick[q], true);
                }
                if (bar % 8 == 7) Lute(l, r, MusicRate, bar * Bar + 2 * Beat, Hz(Chords[bar][0] + 12), 2, 0.16, 0.4, 0.55, true); // the end of a line
            }
            foreach (var t in Tune) { double at = (t[0] * 3 + t[1]) * Beat; Recorder(l, MusicRate, at, Hz(t[2]), t[3] * Beat * 0.97, 0.085, true); Recorder(r, MusicRate, at, Hz(t[2]), t[3] * Beat * 0.97, 0.115, true); }
            Echo(l, MusicRate, 0.16, true, 0); Echo(r, MusicRate, 0.16, true, 17);
            return Interleave(l, r, 0.6);
        }

        /// <summary>The troubled layer: a clock, low strings that keep coming back to D whatever the lute plays, and a viol
        /// that trembles on it and leans on the E flat over it at the end of each half line.</summary>
        public override float[] Tension()
        {
            int n = MusicSeconds * MusicRate;
            float[] l = new float[n], r = new float[n];
            for (int bar = 0; bar < Bars; bar++)
            {
                double at = bar * Bar; bool lean = bar % 4 == 3;
                for (int beat = 0; beat < 3; beat++) Knock(beat % 2 == bar % 2 ? l : r, beat % 2 == bar % 2 ? r : l, MusicRate, at + beat * Beat, bar % 2 == 0 && beat == 0 ? 1050 : 820, 0.05, 0.15, true);
                foreach (var (q, note, amp) in new[] { (0.0, 38, 0.5), (0.5, 38, 0.24), (1.0, 38, 0.3), (2.0, lean ? 39 : 41, 0.36), (2.5, lean ? 39 : 36, 0.24) })
                    Lute(l, r, MusicRate, at + q * Beat, Hz(note), 1.3, amp, 0.7, 0.42, true);
                Viol(l, r, MusicRate, at, Hz(lean ? 51 : 50), Bar * 1.08, 0.13, true);
                if (bar % 2 == 1) Viol(r, l, MusicRate, at, Hz(57), Bar * 1.08, 0.075, true);
            }
            Echo(l, MusicRate, 0.18, true, 0); Echo(r, MusicRate, 0.18, true, 17);
            return Interleave(l, r, 0.6);
        }

        /// <summary>The sound of one cue.</summary>
        public override float[] Cue(Cue cue)
        {
            const int R = CueRate;
            float[] b;
            switch (cue)
            {
                case Viewer.Cue.Hunger: // a bare fourth falling, a recorder short of breath
                    b = New(3); Pluck(b, 0, 57, 1.4, 0.5, 0.35); Pluck(b, 0.5, 52, 1.8, 0.55, 0.3); Recorder(b, R, 0.12, Hz(64), 0.55, 0.16, false); Recorder(b, R, 0.72, Hz(62), 1.1, 0.14, false); break;
                case Viewer.Cue.Plague: // low strings that rub, struck twice
                    b = New(3.8); foreach (var (t, a) in new[] { (0.0, 0.6), (1.1, 0.4) }) { Pluck(b, t, 40, 2.4, a, 0.6); Pluck(b, t + 0.07, 41, 2.4, a * 0.8, 0.6); Pluck(b, t + 0.14, 46, 2, a * 0.5, 0.5); } break;
                case Viewer.Cue.War: // the strings hammer out a march, and the stamp comes down
                    b = New(3.2);
                    foreach (var (t, a) in new[] { (0.0, 1.0), (0.3, 0.55), (0.45, 0.6), (0.6, 1.0), (0.9, 0.7), (1.2, 1.1) })
                        for (int k = 0; k < 4; k++) Pluck(b, t + 0.012 * k, new[] { 38, 45, 50, 57 }[k], t > 1 ? 2 : 0.6, 0.3 * a, 0.85);
                    Stamp(b, 0, 0.5); Stamp(b, 0.6, 0.5); Stamp(b, 1.2, 0.7); break;
                case Viewer.Cue.Faith: // a chord spread upward, and the recorder a fifth above
                    b = New(3.4); for (int k = 0; k < 4; k++) Pluck(b, 0.07 * k, new[] { 55, 62, 67, 71 }[k], 2.4, 0.28, 0.4); Recorder(b, R, 0.35, Hz(74), 0.5, 0.15, false); Recorder(b, R, 0.88, Hz(79), 1.6, 0.16, false); break;
                case Viewer.Cue.Unrest: // a sheet torn across, and hard quick strokes
                    b = New(1.9); Rustle(b, 0, 0.5, 0.42, 0.75, 21, true); Pluck(b, 0.12, 51, 0.6, 0.4, 0.9); Pluck(b, 0.24, 57, 0.6, 0.4, 0.9); Pluck(b, 0.36, 50, 0.9, 0.5, 0.9); break;
                case Viewer.Cue.Growth: // three steps up, set down with a pen
                    b = New(2.6); Pluck(b, 0, 55, 1.6, 0.36, 0.45); Pluck(b, 0.2, 59, 1.6, 0.34, 0.45); Pluck(b, 0.4, 62, 1.6, 0.34, 0.45); Pluck(b, 0.6, 67, 2, 0.4, 0.45); Rustle(b, 0.62, 0.22, 0.1, 0.9, 5, false); break;
                case Viewer.Cue.Peace: // a full close, slowly, and the seal pressed
                    b = New(3.8); for (int k = 0; k < 5; k++) Pluck(b, 0.11 * k, new[] { 43, 50, 59, 62, 67 }[k], 2.8, 0.3, 0.35); Recorder(b, R, 0.6, Hz(71), 1.9, 0.11, false); Recorder(b, R, 0.6, Hz(74), 1.9, 0.08, false); Stamp(b, 0.02, 0.22); break;
                case Viewer.Cue.Hand: // a stroke of the pen, and something glints
                    b = New(2.2); Rustle(b, 0, 0.32, 0.2, 0.65, 8, false); Pluck(b, 0.3, 79, 1, 0.26, 0.5); Pluck(b, 0.38, 83, 1, 0.24, 0.5); Pluck(b, 0.46, 86, 1.3, 0.28, 0.5); break;
                case Viewer.Cue.Won: // a flourish and its close
                    b = New(5);
                    { int[] run = { 50, 55, 59, 62, 67, 71, 74 }; for (int k = 0; k < run.Length; k++) Pluck(b, 0.11 * k, run[k], 1.6, 0.34, 0.6); }
                    for (int k = 0; k < 4; k++) Pluck(b, 0.9 + 0.02 * k, new[] { 50, 57, 66, 72 }[k], 0.9, 0.34, 0.6);
                    for (int k = 0; k < 6; k++) Pluck(b, 1.45 + 0.05 * k, new[] { 43, 55, 59, 62, 67, 79 }[k], 3.2, 0.36, 0.55);
                    Recorder(b, R, 0.9, Hz(78), 0.5, 0.13, false); Recorder(b, R, 1.5, Hz(79), 2.4, 0.15, false); break;
                case Viewer.Cue.Lost: // the old lament, four steps down
                    b = New(5); { int[] down = { 55, 53, 51, 50 }; for (int k = 0; k < 4; k++) { Pluck(b, 0.62 * k, down[k] + 12, 2, 0.3, 0.5); Pluck(b, 0.62 * k + 0.03, down[k], 2.4, 0.42, 0.45); Pluck(b, 0.62 * k + 0.05, down[k] - 12, 2.4, 0.14, 0.4); } } Recorder(b, R, 0.62, Hz(70), 1.1, 0.2, false); Recorder(b, R, 1.86, Hz(69), 0.6, 0.18, false); Recorder(b, R, 2.5, Hz(67), 1.9, 0.19, false); break;
                default: // Click: a knuckle on wood
                    b = New(0.09); Knock(b, null, R, 0, 940, 0.018, 0.5, false); break;
            }
            if (cue != Viewer.Cue.Click) Echo(b, R, 0.12, false, 0);
            Finish(b, R);
            Scale(b, cue == Viewer.Cue.Click ? 0.35 : 0.75);
            return b;
        }

        static void Pluck(float[] b, double at, int note, double length, double amp, double bright) { Lute(b, null, CueRate, at, Hz(note), length, amp, bright, 0, false); }

        // ---------- the instruments ----------

        /// <summary>A sound that starts at a point and may run round the end of a loop; other gets the rest of it by pan (0: all
        /// in b, 1: all in other).</summary>
        static void Add(float[] b, float[] other, long at, float v, float near, float far, bool wrap)
        {
            if (at >= b.Length) { if (!wrap) return; at %= b.Length; }
            b[at] += v * near;
            if (other != null) other[at] += v * far;
        }

        /// <summary>A plucked string: partials by where the quill meets it, each dying sooner the higher it is, and a second
        /// string beside it a hair out of tune. bright: 0 a lute's thumb, 1 a harpsichord's quill.</summary>
        static void Lute(float[] l, float[] r, int rate, double start, double f, double length, double amp, double bright, double pan, bool wrap)
        {
            long at = (long)(start * rate); int n = (int)(length * 1.5 * rate);
            float near = (float)Math.Cos(pan * Math.PI / 2), far = (float)Math.Sin(pan * Math.PI / 2);
            int most = (int)Math.Min(14, rate * 0.42 / f);
            for (int s = 0; s < 2; s++)
                for (int h = 1; h <= most; h++)
                {
                    double fh = f * h * Math.Sqrt(1 + 0.00012 * h * h) * (s == 0 ? 1 : 1.0009);
                    double a = amp * (s == 0 ? 0.6 : 0.4) * Math.Abs(Math.Sin(Math.PI * h * 0.17)) / Math.Pow(h, 1.75 - 0.75 * bright) * 1.6;
                    if (a < amp * 0.004) continue;
                    double tau = length * 0.3 / (1 + (0.42 - 0.2 * bright) * (h - 1)), w = 2 * Math.PI * fh / rate, d = Math.Exp(-1 / (tau * rate));
                    // A decaying sine by recurrence: two multiplications a sample.
                    double k1 = 2 * d * Math.Cos(w), k2 = -d * d, y1 = 0, y2 = -a * Math.Sin(w) / d;
                    int m = (int)Math.Min(n, tau * 7.5 * rate), fade = Math.Max(1, m / 8);
                    for (int i = 0; i < m; i++)
                    {
                        double y = i == 0 ? 0 : k1 * y1 + k2 * y2;
                        if (i > 0) { y2 = y1; y1 = y; }
                        double soft = i < rate * 0.0015 ? i / (rate * 0.0015) : i > m - fade ? (double)(m - i) / fade : 1;
                        Add(l, r, at + i, (float)(y * soft), near, far, wrap);
                    }
                }
        }

        /// <summary>A recorder: nearly a sine, a breath at its start, a slow waver once the note is held.</summary>
        static void Recorder(float[] b, int rate, double start, double f, double length, double amp, bool wrap)
        {
            long at = (long)(start * rate); int n = (int)((length + 0.12) * rate);
            var rng = new Random((int)(f * 10)); double phase = 0, air = 0, w = 2 * Math.PI * f / rate;
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / rate, up = Math.Min(1, t / 0.085), down = Math.Min(1, (n - i) / (0.14 * rate)), env = up * up * (3 - 2 * up) * down * down * (3 - 2 * down);
                double wave = Math.Min(1, Math.Max(0, t - 0.35) / 0.5);
                phase += w * (1 + 0.0032 * wave * Sin(2 * Math.PI * 4.6 * t) - 0.012 * Math.Exp(-t / 0.03));
                air += 0.3 * (rng.NextDouble() * 2 - 1 - air);
                double v = Sin(phase) + 0.07 * Sin(2 * phase) + 0.1 * Sin(3 * phase) + 0.02 * Sin(5 * phase) + air * (0.05 + 0.3 * Math.Exp(-t / 0.04));
                Add(b, null, at + i, (float)(v * env * amp * (1 + 0.06 * wave * Sin(2 * Math.PI * 4.6 * t + 0.6))), 1, 0, wrap);
            }
        }

        /// <summary>A bowed low string that trembles.</summary>
        static void Viol(float[] l, float[] r, int rate, double start, double f, double length, double amp, bool wrap)
        {
            long at = (long)(start * rate); int n = (int)(length * rate); double w = 2 * Math.PI * f / rate;
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / rate, x = (double)i / n, env = Math.Sin(Math.PI * Math.Pow(x, 0.8)), p = w * i, v = 0;
                for (int h = 1; h <= 7; h++) v += Sin(h * p + 0.3 * h * Sin(2 * Math.PI * 0.7 * t)) / Math.Pow(h, 1.1) * (h % 3 == 0 ? 0.6 : 1);
                Add(l, r, at + i, (float)(v * env * amp * (0.72 + 0.28 * Sin(2 * Math.PI * 6.5454545 * t))), 0.8f, 0.45f, wrap);
            }
        }

        /// <summary>A short dry knock: a clock's tick, a knuckle on the desk.</summary>
        static void Knock(float[] b, float[] other, int rate, double start, double f, double length, double amp, bool wrap)
        {
            long at = (long)(start * rate); int n = (int)(length * 3 * rate);
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / rate, e = Math.Exp(-t / length * 2.2) * Math.Min(1, t / 0.0008) * Math.Min(1, (n - i) / (0.2 * n));
                Add(b, other, at + i, (float)((Sin(2 * Math.PI * f * t) + 0.5 * Sin(2 * Math.PI * f * 2.31 * t) * Math.Exp(-t / length * 3) + 0.4 * Sin(2 * Math.PI * f * 0.47 * t)) * e * amp), 1, 0.35f, wrap);
            }
        }

        /// <summary>A stamp brought down on the desk: a soft thud and the give of the paper.</summary>
        static void Stamp(float[] b, double start, double amp)
        {
            int at = (int)(start * CueRate), n = (int)(0.35 * CueRate); double p = 0, low = 0; var rng = new Random(17);
            for (int i = 0; i < n && at + i < b.Length; i++)
            {
                double t = (double)i / CueRate;
                p += 2 * Math.PI * (82 + 70 * Math.Exp(-t * 45)) / CueRate;
                low += 0.12 * (rng.NextDouble() * 2 - 1 - low);
                b[at + i] += (float)((Sin(p) * Math.Exp(-t * 15) + 1.3 * low * Math.Exp(-t * 60)) * amp * Math.Min(1, t / 0.002) * Math.Min(1, (n - i) / (0.05 * CueRate)));
            }
        }

        /// <summary>Paper or a pen on it: noise without its low part, in small uneven strokes. tear: they come faster and
        /// harder toward the end.</summary>
        static void Rustle(float[] b, double start, double length, double amp, double bright, int seed, bool tear)
        {
            int at = (int)(start * CueRate), n = (int)(length * CueRate); var rng = new Random(seed); double hi = 0, lo = 0, grip = 0.5, want = 1;
            for (int i = 0; i < n && at + i < b.Length; i++)
            {
                double x = (double)i / n;
                if (i % (tear ? 420 : 900) == 0) want = 0.25 + 0.75 * rng.NextDouble();
                grip += 0.004 * (want - grip);
                double v = rng.NextDouble() * 2 - 1;
                hi += 0.55 * bright * (v - hi); lo += 0.12 * (hi - lo);
                double env = tear ? Math.Min(1, x * 6) * Math.Min(1, (1 - x) * 5) * (0.5 + x) : Math.Sin(Math.PI * Math.Pow(x, 0.7));
                b[at + i] += (float)((hi - lo) * grip * env * amp * 1.6);
            }
        }
    }
}
