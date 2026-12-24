using System;
using static CivSim.Viewer.SoundSynth;

namespace CivSim.Viewer
{
    /// <summary>The sounds of the vase: a kithara plucked slowly in sevens (three, two and two) in the Greek Dorian mode on E,
    /// which leans down on its second note, with a reed pipe now and then; in trouble a frame drum, a pair of pipes a
    /// little apart and low strings; and cues of strings, clay, bronze and reed in the same mode.</summary>
    public sealed class GreekVaseSounds : SkinSounds
    {
        const int Bars = 28, Beats = 7;
        const double Beat = 0.5, Seconds = Bars * Beats * Beat; // 98 s

        // Set level with the night sky's by measured loudness (ITU-R BS.1770), the music a little under: plucks stand out more.
        public override float MusicLevel { get { return 0.38f; } }
        public override float TensionLevel { get { return 0.29f; } }

        // The ground each bar stands on: its low string, and two above it.
        static readonly int[][] E = { new[] { 40, 47, 52 } }, A = { new[] { 45, 52, 57 } }, G = { new[] { 43, 50, 55 } }, F = { new[] { 41, 48, 53 } }, D = { new[] { 38, 45, 50 } }, C = { new[] { 48, 55, 60 } };
        static readonly int[][][] Ground =
        {
            E, E, A, G, F, F, E,
            E, A, A, D, C, F, E,
            A, A, G, G, F, E, E,
            C, D, A, G, F, F, E,
        };

        // The tune, a bar a row, a note (MIDI) or a rest (0) a beat: four verses of seven bars. In the second the pipe sings
        // and the strings only ripple; the third lies low, with one bar of the chromatic genus (the G sharp).
        static readonly int[][] Tune =
        {
            new[] { 71, 0, 0, 69, 0, 67, 0 }, new[] { 69, 0, 67, 65, 0, 64, 0 }, new[] { 69, 0, 0, 72, 0, 71, 0 }, new[] { 67, 0, 0, 69, 71, 67, 0 },
            new[] { 65, 0, 0, 67, 0, 69, 0 }, new[] { 65, 0, 0, 64, 0, 62, 0 }, new[] { 64, 0, 0, 0, 0, 0, 0 },
            new[] { 0, 59, 64, 0, 59, 0, 64 }, new[] { 0, 60, 64, 0, 60, 0, 64 }, new[] { 0, 57, 64, 0, 60, 0, 0 }, new[] { 0, 57, 62, 0, 57, 0, 62 },
            new[] { 0, 60, 67, 0, 64, 0, 0 }, new[] { 0, 57, 60, 0, 65, 0, 60 }, new[] { 0, 59, 64, 0, 0, 0, 0 },
            new[] { 57, 0, 0, 60, 0, 59, 0 }, new[] { 57, 0, 59, 60, 0, 64, 0 }, new[] { 62, 0, 0, 59, 0, 62, 0 }, new[] { 59, 0, 0, 57, 0, 55, 0 },
            new[] { 57, 0, 0, 53, 0, 57, 0 }, new[] { 59, 0, 0, 56, 0, 59, 0 }, new[] { 52, 0, 0, 0, 59, 0, 0 },
            new[] { 72, 0, 0, 71, 0, 67, 0 }, new[] { 74, 0, 0, 72, 0, 69, 0 }, new[] { 76, 0, 0, 74, 72, 71, 0 }, new[] { 71, 0, 0, 67, 0, 69, 0 },
            new[] { 69, 0, 0, 65, 0, 67, 0 }, new[] { 65, 0, 64, 62, 0, 65, 0 }, new[] { 64, 0, 0, 0, 0, 0, 0 },
        };
        /// <summary>The pipe's notes: bar, beat, beats held, note.</summary>
        static readonly int[][] Pipe =
        {
            new[] { 7, 0, 5, 64 }, new[] { 7, 5, 2, 65 }, new[] { 8, 0, 7, 69 }, new[] { 9, 0, 3, 72 }, new[] { 9, 3, 4, 71 }, new[] { 10, 0, 4, 69 }, new[] { 10, 4, 3, 65 },
            new[] { 11, 0, 5, 67 }, new[] { 11, 5, 2, 64 }, new[] { 12, 0, 4, 65 }, new[] { 12, 4, 3, 67 }, new[] { 13, 0, 7, 64 },
            new[] { 23, 0, 7, 57 }, new[] { 24, 0, 7, 59 }, new[] { 25, 0, 7, 57 }, new[] { 26, 0, 5, 53 }, new[] { 26, 5, 2, 55 }, new[] { 27, 0, 6, 52 },
        };

        public override float[] Music()
        {
            int n = (int)(Seconds * MusicRate);
            float[] l = new float[n], r = new float[n];
            var rng = new Random(17);
            void String(double at, int note, double amp, double pan, double length, double soft)
            {
                at = (at + 0.012 * rng.NextDouble()) % Seconds;
                int seed = rng.Next();
                Pluck(l, MusicRate, at, Hz(note), length, amp * (1 - 0.6 * Math.Max(0, pan)), soft, seed, true);
                Pluck(r, MusicRate, at, Hz(note), length, amp * (1 + 0.6 * Math.Min(0, pan)), soft, seed, true);
            }
            for (int bar = 0; bar < Bars; bar++)
            {
                double t = bar * Beats * Beat;
                var low = Ground[bar][0];
                String(t, low[0], 0.62, -0.1, 3.4, 0.75);
                String(t + 3 * Beat, low[1], 0.3, -0.35, 2.6, 0.7);
                String(t + 5 * Beat, low[2], 0.26, -0.45, 2.4, 0.65);
                bool ripple = bar / 7 == 1;
                for (int b = 0; b < Beats; b++)
                {
                    int note = Tune[bar][b];
                    if (note == 0) continue;
                    double amp = (ripple ? 0.2 : b == 0 ? 0.46 : 0.36) * (0.86 + 0.28 * rng.NextDouble());
                    String(t + b * Beat, note, amp, 0.35, 2.8, 0.5);
                    if (!ripple && b == 0 && bar % 7 == 2) String(t + b * Beat - 0.07 + (bar == 0 ? Seconds : 0), note - 12, amp * 0.5, 0.2, 2.2, 0.6); // a rolled octave
                }
                if (bar % 7 == 6) { Pluck(l, MusicRate, t + 3.4 * Beat, Hz(64), 2.6, 0.13, 0.7, 5, true); Pluck(r, MusicRate, t + 3.4 * Beat, Hz(71), 2.6, 0.13, 0.7, 6, true); }
                if (bar / 7 == 1 || bar / 7 == 3)
                {
                    Pot(l, MusicRate, t + 3 * Beat, 262, 0.05, true); Pot(r, MusicRate, t + 3 * Beat, 262, 0.07, true);
                    Pot(l, MusicRate, t + 5 * Beat, 349, 0.05, true); Pot(r, MusicRate, t + 5 * Beat, 349, 0.035, true);
                }
                if (bar % 7 == 0) { Bronze(l, MusicRate, t, 1980, 2.6, 0.018, true); Bronze(r, MusicRate, t, 1986, 2.6, 0.026, true); }
            }
            foreach (var p in Pipe)
            {
                double at = (p[0] * Beats + p[1]) * Beat + 0.03, held = p[2] * Beat - 0.06;
                double a = p[0] < 14 ? 0.088 : 0.062;
                Aulos(l, MusicRate, at, Hz(p[3]), held, a * 1.1, true); Aulos(r, MusicRate, at, Hz(p[3]) * 1.0012, held, a * 0.8, true);
            }
            Echo(l, MusicRate, 0.2, true, 3); Echo(r, MusicRate, 0.2, true, 17);
            return Level(l, r, 0.6);
        }

        /// <summary>Trouble: the drum in sevens, two pipes that never quite agree, low strings that lean on the second.</summary>
        public override float[] Tension()
        {
            int n = (int)(Seconds * MusicRate);
            float[] l = new float[n], r = new float[n];
            for (int bar = 0; bar < Bars; bar++)
            {
                double t = bar * Beats * Beat;
                bool lean = bar % 4 == 3;
                foreach (var (beat, amp, open) in new[] { (0.0, 0.5, true), (1.5, 0.12, false), (3.0, 0.32, true), (5.0, 0.18, false), (6.0, 0.2, false), (6.5, 0.11, false) })
                {
                    if (!open && bar % 7 == 6 && beat > 5) continue; // a breath at the end of a verse
                    Skin(l, MusicRate, t + beat * Beat, open ? 86 : 172, open ? 0.75 : 0.22, amp * (open ? 1 : 0.8), open, true);
                    Skin(r, MusicRate, t + beat * Beat, open ? 86 : 172, open ? 0.75 : 0.22, amp * (open ? 0.95 : 1.1), open, true);
                }
                int low = lean ? 41 : 40;
                for (int k = 0; k < 3; k++) { double at = t + new[] { 0, 3, 5 }[k] * Beat; Pluck(l, MusicRate, at, Hz(low + (k == 2 ? 12 : 0)), 2, 0.3, 0.6, bar * 3 + k, true); Pluck(r, MusicRate, at, Hz(low + (k == 2 ? 12 : 0)), 2, 0.24, 0.6, bar * 3 + k, true); }
                if (bar % 4 == 0)
                {
                    double held = 3 * Beats * Beat - 0.1;
                    Aulos(l, MusicRate, t, Hz(52), held, 0.1, true); Aulos(r, MusicRate, t, Hz(52.18), held, 0.1, true);
                    Aulos(r, MusicRate, t + 3.5, Hz(59), held - 3.5, 0.045, true);
                }
                if (lean) { Aulos(l, MusicRate, t, Hz(53), Beats * Beat - 0.1, 0.1, true); Aulos(r, MusicRate, t, Hz(53.2), Beats * Beat - 0.1, 0.1, true); Aulos(r, MusicRate, t, Hz(60), Beats * Beat - 0.1, 0.045, true); }
                if (bar % 7 == 3) { Bronze(l, MusicRate, t, 311, 4.5, 0.05, true); Bronze(r, MusicRate, t, 313, 4.5, 0.05, true); }
            }
            Echo(l, MusicRate, 0.18, true, 3); Echo(r, MusicRate, 0.18, true, 17);
            return Level(l, r, 0.6);
        }

        public override float[] Cue(Cue cue)
        {
            const int R = CueRate;
            float[] b;
            double peak = 0.75;
            switch (cue)
            {
                case Viewer.Cue.Hunger: // an empty jar knocked twice, and a string that sinks
                    b = New(3); Pot(b, R, 0, 196, 0.8, false); Pot(b, R, 0.34, 175, 0.7, false); Pluck(b, R, 0.7, Hz(53), 1.8, 0.45, 0.6, 1, false); Pluck(b, R, 1.05, Hz(52), 2, 0.5, 0.6, 2, false); break;
                case Viewer.Cue.Plague: // two pipes a hair apart, low, over cracked clay
                    b = New(3.8); Aulos(b, R, 0.05, Hz(47), 2.6, 0.32, false); Aulos(b, R, 0.35, Hz(48.1), 2.2, 0.24, false); Pot(b, R, 0, 131, 0.8, false); Pot(b, R, 1.5, 123, 0.5, false); peak = 0.62; break;
                case Viewer.Cue.War: // the salpinx over the drum
                    b = New(3.2); Skin(b, R, 0, 82, 0.9, 0.9, true, false); Skin(b, R, 0.25, 164, 0.25, 0.4, false, false); Skin(b, R, 0.5, 82, 1.1, 0.9, true, false); Skin(b, R, 0.75, 164, 0.25, 0.4, false, false); Skin(b, R, 1.0, 82, 1.2, 1, true, false);
                    Salpinx(b, R, 0.5, Hz(59), 0.45, 0.2); Salpinx(b, R, 1.0, Hz(64), 1.5, 0.24); break;
                case Viewer.Cue.Faith: // small bronze, and three strings climbing
                    b = New(3.4); Bronze(b, R, 0, 2093, 2.4, 0.16, false); Pluck(b, R, 0.12, Hz(64), 2, 0.4, 0.45, 3, false); Pluck(b, R, 0.36, Hz(71), 2, 0.36, 0.45, 4, false); Pluck(b, R, 0.6, Hz(76), 2.4, 0.36, 0.4, 5, false); Bronze(b, R, 0.6, 2637, 2, 0.08, false); break;
                case Viewer.Cue.Unrest: // wooden clappers, hurried, and the drum
                    b = New(1.7); foreach (double at in new[] { 0, 0.11, 0.19, 0.34, 0.45, 0.52, 0.6 }) { Clapper(b, R, at, 0.55); } Skin(b, R, 0, 150, 0.4, 0.6, true, false); Skin(b, R, 0.62, 128, 0.6, 0.9, true, false); break;
                case Viewer.Cue.Growth: // a chord unrolled upward
                    b = New(2.8); { int[] m = { 52, 59, 64, 67, 71 }; for (int i = 0; i < m.Length; i++) Pluck(b, R, i * 0.09, Hz(m[i]), 2.2, 0.4, 0.5, 10 + i, false); } break;
                case Viewer.Cue.Peace: // pipe and strings on an open fifth
                    b = New(3.6); Aulos(b, R, 0.1, Hz(64), 2.2, 0.13, false); Aulos(b, R, 0.1, Hz(59), 2.2, 0.1, false); Pluck(b, R, 0, Hz(52), 2.6, 0.45, 0.6, 20, false); Pluck(b, R, 0.06, Hz(59), 2.6, 0.35, 0.6, 21, false); Pluck(b, R, 0.9, Hz(71), 2.2, 0.3, 0.5, 22, false); break;
                case Viewer.Cue.Hand: // a finger drawn over all the strings
                    b = New(2.3); { int[] m = { 64, 65, 67, 69, 71, 72, 74, 76, 79, 83 }; for (int i = 0; i < m.Length; i++) Pluck(b, R, i * 0.038, Hz(m[i]), 1.4, 0.22 + 0.012 * i, 0.4, 30 + i, false); } Bronze(b, R, 0.4, 2349, 1.6, 0.07, false); break;
                case Viewer.Cue.Won: // strings, then the salpinx, then all the bronze
                    b = New(5); { int[] m = { 52, 59, 64, 68, 71, 76 }; for (int i = 0; i < m.Length; i++) { Pluck(b, R, i * 0.13, Hz(m[i]), 2.8, 0.42, 0.45, 40 + i, false); Pluck(b, R, 1.7 + i * 0.05, Hz(m[i]), 3, 0.4, 0.45, 50 + i, false); } }
                    Salpinx(b, R, 0.75, Hz(64), 0.3, 0.14); Salpinx(b, R, 1.08, Hz(68), 0.3, 0.14); Salpinx(b, R, 1.4, Hz(71), 1.9, 0.17); Bronze(b, R, 1.7, 1760, 3, 0.13, false); Skin(b, R, 1.7, 86, 1, 0.6, true, false); break;
                case Viewer.Cue.Lost: // a lament that ends on the lowest string
                    b = New(5); Aulos(b, R, 0, Hz(65), 0.75, 0.34, false); Aulos(b, R, 0.75, Hz(64), 0.75, 0.33, false); Aulos(b, R, 1.5, Hz(60), 0.75, 0.32, false); Aulos(b, R, 2.25, Hz(59), 1.7, 0.32, false);
                    Pluck(b, R, 0, Hz(53), 2, 0.4, 0.65, 60, false); Pluck(b, R, 1.5, Hz(45), 2, 0.45, 0.65, 61, false); Pluck(b, R, 2.7, Hz(40), 2.2, 0.6, 0.7, 62, false); Skin(b, R, 2.7, 74, 1.2, 0.4, true, false); break;
                default: // a fingertip on a pot
                    b = New(0.11); Pot(b, R, 0, 620, 0.6, false); Finish(b, R); Scale(b, 0.26); return b;
            }
            Echo(b, R, 0.16, false, 5);
            Finish(b, R);
            Scale(b, peak);
            return b;
        }

        // ---------- the instruments ----------

        /// <summary>A gut string plucked with a plectrum (Karplus and Strong's model): a shaped burst runs round a line one
        /// wave long and is dulled a little each time. soft: 0 bright to 1 dull.</summary>
        static void Pluck(float[] b, int rate, double start, double f, double length, double amp, double soft, int seed, bool wrap)
        {
            // A period of the line plus half a sample of the smoothing, the rest of it by interpolation.
            double period = rate / f - 0.5;
            int whole = (int)period; double part = period - whole;
            var line = new double[whole + 1];
            var rng = new Random(seed * 7919 + 13);
            double y = 0, z = 0, power = 0, mean = 0;
            // The plectrum's edge: twice smoothed noise, up to some six partials of the note (soft: three), so nothing in it clicks.
            double cut = 1 - Math.Exp(-2 * Math.PI * Math.Min(3200, f * (8 - 6 * soft)) / rate);
            var burst = new double[whole + 1];
            for (int i = 0; i <= whole; i++) burst[i] = rng.NextDouble() * 2 - 1;
            for (int pass = 0; pass < 3; pass++) for (int i = 0; i <= whole; i++) { y += cut * (burst[i] - y); z += cut * (y - z); line[i] = z; } // round and round, so that its ends meet
            int comb = Math.Max(1, whole / 5); // plucked a fifth of the way along
            var shape = (double[])line.Clone();
            for (int i = 0; i <= whole; i++) { line[i] = shape[i] - 0.8 * shape[(i + whole + 1 - comb) % (whole + 1)]; mean += line[i]; }
            mean /= whole + 1;
            for (int i = 0; i <= whole; i++) { line[i] -= mean; power += line[i] * line[i]; }
            double k = amp * 0.42 / Math.Sqrt(power / (whole + 1) + 1e-12);
            int at = (int)(start * rate), n = (int)(length * 1.25 * rate), p = 0;
            double keep = Math.Pow(0.001, 1 / (f * length)), last = line[whole], body = 0, slow = 0; // 60 dB down after its length
            for (int i = 0; i < n; i++)
            {
                if (at + i >= b.Length && !wrap) break;
                int q = p + 1 > whole ? 0 : p + 1;
                double now = line[p] * part + line[q] * (1 - part); // between a line and a sample less
                double v = keep * (0.5 * now + 0.5 * last); last = now;
                double heard = line[p];
                line[p] = v; p = q;
                body += 0.045 * (heard - body); slow += 0.002 * (heard - slow);
                double t = (double)i / rate;
                b[(at + i) % b.Length] += (float)((heard + 1.1 * (body - slow)) * k * Math.Min(1, t / 0.007) * Math.Min(1, (n - i) / (0.08 * rate)));
            }
        }

        /// <summary>The aulos, a reed pipe: a full, slightly nasal tone with a breath of vibrato, held this long.</summary>
        static void Aulos(float[] b, int rate, double start, double f, double held, double amp, bool wrap)
        {
            const int Partials = 9;
            var a = new double[Partials + 1];
            for (int h = 1; h <= Partials; h++) { double g = h * f; a[h] = g > rate * 0.42 ? 0 : (h % 2 == 1 ? 1 : 0.55) / Math.Pow(h, 1.25) * (1 + 1.3 * Math.Exp(-Math.Pow((g - 950) / 420, 2))); }
            int at = (int)(start * rate), n = (int)((held + 0.35) * rate);
            double phase = 0, breath = 0; var rng = new Random((int)(f * 10));
            for (int i = 0; i < n; i++)
            {
                if (at + i >= b.Length && !wrap) break;
                double t = (double)i / rate;
                double env = t < 0.16 ? 0.5 - 0.5 * Math.Cos(Math.PI * t / 0.16) : 1;
                if (t > held) env *= 0.5 + 0.5 * Math.Cos(Math.PI * (t - held) / 0.35);
                env *= 0.86 + 0.14 * Math.Sin(Math.PI * Math.Min(1, t / Math.Max(0.4, held)));
                double sway = Math.Min(1, t / 0.9) * 0.0045 * Sin(2 * Math.PI * 4.7 * t) - 0.012 * Math.Exp(-t * 22); // it scoops into the note
                phase += 2 * Math.PI * f * (1 + sway) / rate;
                double v = 0;
                for (int h = 1; h <= Partials; h++) if (a[h] > 0) v += a[h] * Sin(h * phase);
                breath += 0.25 * (rng.NextDouble() * 2 - 1 - breath);
                b[(at + i) % b.Length] += (float)((v * 0.6 + 0.05 * breath) * env * amp);
            }
        }

        /// <summary>A frame drum's skin: struck open in the middle, or (open false) with a finger near the rim.</summary>
        static void Skin(float[] b, int rate, double start, double f, double length, double amp, bool open, bool wrap)
        {
            int at = (int)(start * rate), n = (int)(length * 1.3 * rate);
            double p = 0, y = 0; var rng = new Random((int)f + (open ? 1 : 0));
            for (int i = 0; i < n; i++)
            {
                if (at + i >= b.Length && !wrap) break;
                double t = (double)i / rate, x = t / length;
                p += 2 * Math.PI * f * (1 + 0.22 * Math.Exp(-t * 34)) / rate;
                double v = 0.8 * Sin(p) * Math.Exp(-5 * x) + 0.4 * Sin(1.594 * p) * Math.Exp(-8 * x) + 0.26 * Sin(2.136 * p) * Math.Exp(-11 * x) + 0.18 * Sin(2.65 * p) * Math.Exp(-14 * x);
                y += (open ? 0.12 : 0.4) * (rng.NextDouble() * 2 - 1 - y);
                v += y * (open ? 0.5 : 0.8) * Math.Exp(-t * (open ? 60 : 45));
                b[(at + i) % b.Length] += (float)(v * amp * Math.Min(1, t / 0.003) * Math.Min(1, (n - i) / (0.02 * rate)));
            }
        }

        /// <summary>A clay pot tapped: the air in it, the wall, and the fingertip.</summary>
        static void Pot(float[] b, int rate, double start, double f, double amp, bool wrap)
        {
            int at = (int)(start * rate), n = (int)(0.6 * rate);
            double p = 0, y = 0; var rng = new Random((int)f);
            for (int i = 0; i < n; i++)
            {
                if (at + i >= b.Length && !wrap) break;
                double t = (double)i / rate;
                p += 2 * Math.PI * f * (1 + 0.1 * Math.Exp(-t * 40)) / rate;
                y += 0.5 * (rng.NextDouble() * 2 - 1 - y);
                double v = Sin(p) * Math.Exp(-t * 15) + 0.42 * Sin(2.71 * p) * Math.Exp(-t * 34) + 0.2 * Sin(4.93 * p) * Math.Exp(-t * 60) + 0.3 * y * Math.Exp(-t * 190);
                b[(at + i) % b.Length] += (float)(v * amp * Math.Min(1, t / 0.002) * Math.Min(1, (n - i) / (0.02 * rate)));
            }
        }

        /// <summary>A small bronze cymbal rung with its pair: partials that agree with nothing, two and two beating.</summary>
        static void Bronze(float[] b, int rate, double start, double f, double length, double amp, bool wrap)
        {
            int at = (int)(start * rate), n = (int)(length * 1.4 * rate);
            double w = 2 * Math.PI * f / rate;
            for (int i = 0; i < n; i++)
            {
                if (at + i >= b.Length && !wrap) break;
                double t = (double)i / rate, x = t / length, v = 0;
                foreach (var (ratio, a, fade) in Cymbal) if (f * ratio < rate * 0.45) v += a * (Sin(ratio * w * i) + 0.7 * Sin((ratio * 1.0016 + 0.0006) * w * i)) * Math.Exp(-fade * x);
                b[(at + i) % b.Length] += (float)(v * amp * Math.Min(1, t / 0.003) * Math.Min(1, (n - i) / (0.05 * rate)));
            }
        }
        static readonly (double ratio, double a, double fade)[] Cymbal = { (1, 0.6, 4), (1.506, 0.4, 5.5), (2.127, 0.32, 7), (2.74, 0.2, 9), (3.91, 0.12, 12) };

        /// <summary>The salpinx, a long bronze trumpet: bright as it swells, and it does not linger. Never wraps.</summary>
        static void Salpinx(float[] b, int rate, double start, double f, double length, double amp)
        {
            int at = (int)(start * rate), n = (int)((length + 0.12) * rate);
            double phase = 0;
            for (int i = 0; i < n && at + i < b.Length; i++)
            {
                double t = (double)i / rate, env = Math.Min(1, t / 0.05) * (t > length ? Math.Max(0, 1 - (t - length) / 0.12) : 1) * (0.75 + 0.25 * Math.Sin(Math.PI * Math.Min(1, t / length)));
                phase += 2 * Math.PI * f * (1 - 0.02 * Math.Exp(-t * 30) + 0.002 * Sin(2 * Math.PI * 5.3 * t)) / rate;
                double v = 0, bright = 0.5 + 0.28 * env;
                double g = 1; for (int h = 1; h <= 9; h++) { v += g * Sin(h * phase); g *= bright; }
                b[at + i] += (float)(v * env * env * amp);
            }
        }

        /// <summary>One clack of the krotala, wooden clappers. Never wraps.</summary>
        static void Clapper(float[] b, int rate, double start, double amp)
        {
            int at = (int)(start * rate), n = (int)(0.09 * rate);
            double w = 2 * Math.PI / rate, y = 0; var rng = new Random((int)(start * 1000) + 3);
            for (int i = 0; i < n && at + i < b.Length; i++)
            {
                double t = (double)i / rate;
                y += 0.6 * (rng.NextDouble() * 2 - 1 - y);
                double v = Sin(1130 * w * i) * Math.Exp(-t * 85) + 0.6 * Sin(1790 * w * i) * Math.Exp(-t * 110) + 0.5 * y * Math.Exp(-t * 200);
                b[at + i] += (float)(v * amp * Math.Min(1, t / 0.0012) * Math.Min(1, (n - i) / (0.01 * rate)));
            }
        }

        /// <summary>Two channels at this peak, the rare tall strokes rounded a little first: strings have sharp fronts, and
        /// without it their music would have to be much quieter than held notes at the same peak. Any slow drift is taken out.</summary>
        static float[] Level(float[] l, float[] r, double peak)
        {
            double sum = 0; foreach (float v in l) sum += v * v; foreach (float v in r) sum += v * v;
            double knee = 3.0 * Math.Sqrt(sum / (2 * l.Length));
            foreach (var c in new[] { l, r }) for (int i = 0; i < c.Length; i++) c[i] = (float)(knee * Math.Tanh(c[i] / knee));
            return Interleave(l, r, peak);
        }
    }
}
