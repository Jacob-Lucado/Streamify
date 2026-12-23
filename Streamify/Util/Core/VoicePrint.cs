using System;
using System.Collections.Generic;
using System.Linq;

namespace Streamify.Util.Core
{
    /// <summary>
    /// Recognizes a command by how this one person says it. It turns a sentence into the shape of its sound and compares that with the
    /// takes from the trainer, stretching time so a fast and a slow one still match. Works in any language and accent.
    /// </summary>
    internal static class VoicePrint
    {
        public const int Rate = 16000; private const int Win = 400, Hop = 160, Fft = 512, Mels = 24, Ceps = 12; public const int Dims = Ceps * 2;

        /// <summary>One said sentence as numbers, Dims for every 10 ms. It can't be played back.</summary>
        public sealed class Take
        {
            public float[] F = []; public int Frames => F.Length / Dims;
            public string Pack() { byte[] b = new byte[F.Length * 2]; for (int i = 0; i < F.Length; i++) { short s = (short)Math.Clamp(F[i] * 2048, short.MinValue, short.MaxValue); b[i * 2] = (byte)s; b[i * 2 + 1] = (byte)(s >> 8); } return Convert.ToBase64String(b); }
            public static Take Unpack(string s) { byte[] b = Convert.FromBase64String(s ?? ""); Take t = new() { F = new float[b.Length / 2 / Dims * Dims] }; for (int i = 0; i < t.F.Length; i++) t.F[i] = (short)(b[i * 2] | b[i * 2 + 1] << 8) / 2048f; return t; }
        }

        private static readonly double[] Window = Enumerable.Range(0, Win).Select(i => 0.54 - 0.46 * Math.Cos(2 * Math.PI * i / (Win - 1))).ToArray();
        private static readonly double[][] Bank = MakeBank();
        private static double[][] MakeBank()
        {
            static double Mel(double f) => 2595 * Math.Log10(1 + f / 700); static double Hz(double m) => 700 * (Math.Pow(10, m / 2595) - 1);
            double lo = Mel(100), hi = Mel(7000); double[] at = Enumerable.Range(0, Mels + 2).Select(i => Hz(lo + (hi - lo) * i / (Mels + 1)) * Fft / Rate).ToArray();
            return Enumerable.Range(1, Mels).Select(m => Enumerable.Range(0, Fft / 2 + 1).Select(k => k <= at[m - 1] || k >= at[m + 1] ? 0 : k <= at[m] ? (k - at[m - 1]) / (at[m] - at[m - 1]) : (at[m + 1] - k) / (at[m + 1] - at[m])).ToArray()).ToArray();
        }

        public static Take From(float[] x)
        {
            int n = x.Length < Win ? 0 : 1 + (x.Length - Win) / Hop; if (n < 8) return new Take();
            double[][] c = new double[n][]; double[] re = new double[Fft], im = new double[Fft], mel = new double[Mels];
            for (int t = 0; t < n; t++)
            {
                Array.Clear(re); Array.Clear(im);
                for (int i = 0; i < Win; i++) { int at = t * Hop + i; re[i] = (x[at] - (at > 0 ? 0.97 * x[at - 1] : 0)) * Window[i]; }
                Transform(re, im);
                for (int m = 0; m < Mels; m++) { double s = 0; for (int k = 0; k <= Fft / 2; k++) if (Bank[m][k] > 0) s += Bank[m][k] * (re[k] * re[k] + im[k] * im[k]); mel[m] = Math.Log(s + 1e-7); }
                c[t] = new double[Ceps]; for (int k = 0; k < Ceps; k++) { double s = 0; for (int m = 0; m < Mels; m++) s += mel[m] * Math.Cos(Math.PI * (k + 1) * (m + 0.5) / Mels); c[t][k] = s; }
            }
            // take out what the mic and the room add, and put every number on the same scale
            for (int k = 0; k < Ceps; k++) { double mean = c.Average(f => f[k]), dev = Math.Sqrt(c.Average(f => (f[k] - mean) * (f[k] - mean))) + 1e-3; foreach (double[] f in c) f[k] = (f[k] - mean) / dev; }
            Take r = new() { F = new float[n * Dims] };
            for (int t = 0; t < n; t++) for (int k = 0; k < Ceps; k++)
            {
                r.F[t * Dims + k] = (float)c[t][k]; double d = 0; for (int w = 1; w <= 2; w++) d += w * (c[Math.Min(n - 1, t + w)][k] - c[Math.Max(0, t - w)][k]);
                r.F[t * Dims + Ceps + k] = (float)(d / 10 * 2.5); // how it moves counts too
            }
            return r;
        }

        private static void Transform(double[] re, double[] im)
        {
            int n = re.Length; for (int i = 1, j = 0; i < n; i++) { int bit = n >> 1; for (; (j & bit) != 0; bit >>= 1) j ^= bit; j ^= bit; if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); } }
            for (int len = 2; len <= n; len <<= 1)
            {
                double a = -2 * Math.PI / len, wr = Math.Cos(a), wi = Math.Sin(a);
                for (int i = 0; i < n; i += len) { double cr = 1, ci = 0; for (int j = 0; j < len / 2; j++) { int u = i + j, v = u + len / 2; double xr = re[v] * cr - im[v] * ci, xi = re[v] * ci + im[v] * cr; re[v] = re[u] - xr; im[v] = im[u] - xi; re[u] += xr; im[u] += xi; (cr, ci) = (cr * wr - ci * wi, cr * wi + ci * wr); } }
            }
        }

        /// <summary>How different two takes sound. 0 is the same, and it goes up from there.</summary>
        public static double Distance(Take a, Take b)
        {
            int n = a.Frames, m = b.Frames; if (n < 8 || m < 8 || n > m * 1.9 || m > n * 1.9) return 99;
            int band = Math.Max(Math.Abs(n - m), Math.Max(n, m) / 5) + 4; double[] prev = new double[m + 1], cur = new double[m + 1]; Array.Fill(prev, 1e9); prev[0] = 0;
            for (int i = 1; i <= n; i++)
            {
                Array.Fill(cur, 1e9); int mid = i * m / n;
                for (int j = Math.Max(1, mid - band); j <= Math.Min(m, mid + band); j++)
                {
                    double d = 0; int p = (i - 1) * Dims, q = (j - 1) * Dims; for (int k = 0; k < Dims; k++) { double e = a.F[p + k] - b.F[q + k]; d += e * e; }
                    d = Math.Sqrt(d); cur[j] = Math.Min(prev[j - 1] + 2 * d, Math.Min(prev[j], cur[j - 1]) + d); // both ways round, a path costs the same per step
                }
                (prev, cur) = (cur, prev);
            }
            return prev[m] / (n + m);
        }

        /// <summary>The takes of one command and how far apart they are from each other.</summary>
        public sealed class Known(string does, List<Take> takes)
        {
            public string Does => does; public List<Take> Takes => takes;
            /// <summary>The usual distance between two takes of the same sentence by the same person.</summary>
            public double Spread { get; } = Math.Clamp(takes.Count < 2 ? 2.6 : takes.SelectMany((a, i) => takes.Skip(i + 1).Select(b => Distance(a, b))).Average(), 1.6, 3.4);
            public double To(Take t) { double[] d = takes.Select(x => Distance(x, t)).Order().ToArray(); return d.Length == 0 ? 99 : d.Length == 1 ? d[0] : (d[0] * 2 + d[1]) / 3; }
        }

        /// <summary>Score 1 is as close as two takes of the same command usually are. Higher is further off. Lead is how much further the next best is.</summary>
        public sealed record Match(string Does, double Score, double Lead, bool Yes);

        public static Match Find(Take t, List<Known> known, List<Take> others, double loose)
        {
            if (t.Frames < 8 || known.Count == 0) return null;
            (Known K, double D)[] by = known.Select(k => (k, k.To(t))).OrderBy(x => x.Item2 / x.k.Spread).ToArray(); (Known best, double dist) = by[0];
            double next = by.Length > 1 ? by.Skip(1).Min(x => x.D) : 99, talk = others.Count > 0 ? others.Min(o => Distance(o, t)) : 99, lead = Math.Min(next, talk) / dist, score = dist / best.Spread;
            return new Match(best.Does, score, lead, score <= loose && lead >= 1.08);
        }

        /// <summary>Cuts what the mic hears into sentences: from the first loud bit until half a second of quiet.</summary>
        public sealed class Cutter(Action<float[]> said)
        {
            private readonly List<float> _buf = []; private readonly float[] _frame = new float[Hop]; private int _n, _loud, _quiet; private double _floor = -60; private bool _on; private int _seen;
            public bool Talking => _on;
            public void Add(float v)
            {
                _frame[_n++] = v; if (_n < Hop) return; _n = 0;
                double e = 0; foreach (float f in _frame) e += f * f; double db = 10 * Math.Log10(e / Hop + 1e-9);
                _seen++; _floor = _seen == 1 ? db : db < _floor ? _floor + (db - _floor) * 0.2 : _floor + Math.Min(0.03, db - _floor); // falls fast, rises slowly
                bool loud = db > Math.Max(_floor + 9, -70); _buf.AddRange(_frame);
                if (!_on)
                {
                    _loud = loud ? _loud + 1 : Math.Max(0, _loud - 1);
                    if (_loud >= 5) { _on = true; _quiet = 0; } else if (_buf.Count > Hop * 25) _buf.RemoveRange(0, _buf.Count - Hop * 25);
                    return;
                }
                _quiet = loud ? 0 : _quiet + 1;
                if (_quiet < 45 && _buf.Count < Rate * 6) return;
                int keep = Math.Max(0, _buf.Count - Math.Max(0, _quiet - 8) * Hop); float[] x = _buf.Take(keep).ToArray(); bool tooLong = _buf.Count >= Rate * 6;
                _on = false; _loud = _quiet = 0; _buf.Clear(); if (tooLong) return; // a whole story, not a command
                x = Trim(x); if (x.Length > Rate * 3 / 10 && x.Length < Rate * 9 / 2) said(x);
            }
            /// <summary>Cuts the quiet ends off, so every take starts where the voice does.</summary>
            private static float[] Trim(float[] x)
            {
                int n = x.Length / Hop; if (n < 4) return x; double[] db = Enumerable.Range(0, n).Select(i => { double e = 0; for (int k = 0; k < Hop; k++) e += x[i * Hop + k] * x[i * Hop + k]; return 10 * Math.Log10(e / Hop + 1e-9); }).ToArray();
                double top = db.Max(), low = db.Min(), line = Math.Max(top - 32, low + 6); int a = Array.FindIndex(db, d => d > line), b = Array.FindLastIndex(db, d => d > line); if (a < 0 || b <= a) return x;
                a = Math.Max(0, a - 3); b = Math.Min(n - 1, b + 3); return x[(a * Hop)..((b + 1) * Hop)];
            }
        }
    }
}
