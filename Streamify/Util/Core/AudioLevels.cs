using NAudio.CoreAudioApi;
using NAudio.Wave;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Streamify.Util.Configuration;
using Streamify.Util.Core.APIs;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Streamify.Util.Core
{
    /// <summary>
    /// Makes the overlay visualizers move to the music you actually hear. Listens to what Windows is playing (the same
    /// loopback OBS uses for desktop audio), squeezes each slice into 24 loudness bands and sends those numbers to your
    /// overlays. Only numbers leave the PC, never sound. It only runs while an overlay with a visualizer is open somewhere,
    /// which the site says in its answer to each batch, so it costs nothing the rest of the time.
    /// </summary>
    internal static class AudioLevels
    {
        // The overlay's clock: a frame every 1024 samples at 48 kHz (about 21 ms), whatever rate the sound card really uses.
        private const int Bands = 24, Fft = 2048;
        public const string LocalChannel = "/ws/levels";
        /// <summary>Every frame as it's measured, on the sound thread, for visualizers inside the app. Listening keeps the measuring on.</summary>
        public static event Action<byte[]> Frame;
        private const double FrameMs = 1024.0 / 48000.0 * 1000.0;
        private static readonly object Gate = new();
        private static readonly List<byte> Pending = new();
        private static readonly float[] Ring = new float[Fft];
        private static readonly double[] Window = new double[Fft];
        private static readonly double[] Peak = new double[Bands];
        private static WasapiLoopbackCapture _capture;
        private static int _ringPos, _sinceFrame, _hop;
        private static long _frame, _sentFrom;
        private static bool _watching;
        private static CancellationTokenSource _cts;

        public static void Start()
        {
            if (_cts != null) return;
            for (int i = 0; i < Fft; i++) Window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Fft - 1));
            for (int b = 0; b < Bands; b++) Peak[b] = 0.02;
            _cts = new CancellationTokenSource();
            _ = Task.Run(() => Loop(_cts.Token));
        }

        public static void Stop()
        {
            _cts?.Cancel(); _cts = null;
            StopCapture();
        }

        private static async Task Loop(CancellationToken ct)
        {
            await Task.Delay(TimeSpan.FromSeconds(8), ct).ConfigureAwait(false);
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    // an overlay in OBS on this PC listens on the local server and gets every frame the moment it's measured
                    bool local = Settings.SoundLevels && (Frame != null || GlobalObjects.WebServer.ClientCount(LocalChannel) > 0);
                    if (!Settings.SoundLevels || string.IsNullOrEmpty(Settings.StreamifyApiKey))
                    {
                        if (local && !_watching) StartCapture();
                        if (!local && _watching) StopCapture();
                        _watching = local;
                        await Task.Delay(local ? 1000 : 3000, ct).ConfigureAwait(false);
                        continue;
                    }
                    string d; long f;
                    lock (Gate) { d = Convert.ToBase64String(Pending.ToArray()); f = _sentFrom; Pending.Clear(); _sentFrom = _frame; }
                    // m is where the overlay's clock stands now, so it can space these frames out evenly instead of in one burst
                    string body = JsonConvert.SerializeObject(new { d, f, m = (long)(_frame * FrameMs) });
                    string answer = await StreamifyApi.PostLevelsAsync(body).ConfigureAwait(false);
                    bool watch = false;
                    try { watch = !string.IsNullOrEmpty(answer) && JObject.Parse(answer).Value<bool>("watch"); } catch { }
                    bool want = watch || local;
                    if (want && !_watching) StartCapture();
                    if (!want && _watching) StopCapture();
                    _watching = want;
                    // no answer (not signed in yet, offline, site busy) waits longer, so this can never add load when things are struggling.
                    // With a local listener the loop wakes every second so it notices quickly when OBS closes.
                    await Task.Delay(watch ? 150 : local ? 1000 : string.IsNullOrEmpty(answer) ? 30_000 : 5000, ct).ConfigureAwait(false);
                }
                catch (TaskCanceledException) { return; }
                catch (Exception e) { Logger.Warning(LogSource.Core, $"Sound levels: {e.Message}"); await Task.Delay(10_000, ct).ConfigureAwait(false); }
            }
        }

        private static void StartCapture()
        {
            try
            {
                StopCapture();
                var c = new WasapiLoopbackCapture();
                _hop = Math.Max(256, (int)Math.Round(c.WaveFormat.SampleRate * FrameMs / 1000.0));
                c.DataAvailable += OnData;
                c.RecordingStopped += (_, _) => { };
                c.StartRecording();
                _capture = c;
            }
            catch (Exception e) { Logger.Warning(LogSource.Core, $"Sound levels couldn't listen to the speakers: {e.Message}"); }
        }

        private static void StopCapture()
        {
            var c = _capture; _capture = null;
            if (c == null) return;
            try { c.DataAvailable -= OnData; c.StopRecording(); c.Dispose(); } catch { }
            lock (Gate) Pending.Clear();
        }

        private static void OnData(object sender, WaveInEventArgs e)
        {
            var c = _capture;
            if (c == null) return;
            var fmt = c.WaveFormat;
            int ch = Math.Max(1, fmt.Channels);
            bool isFloat = fmt.Encoding == WaveFormatEncoding.IeeeFloat || fmt.BitsPerSample == 32 && fmt.Encoding == WaveFormatEncoding.Extensible;
            int bytes = fmt.BitsPerSample / 8, step = bytes * ch;
            for (int i = 0; i + step <= e.BytesRecorded; i += step)
            {
                double sum = 0;
                for (int k = 0; k < ch; k++)
                {
                    int o = i + k * bytes;
                    sum += isFloat ? BitConverter.ToSingle(e.Buffer, o) : bytes == 2 ? BitConverter.ToInt16(e.Buffer, o) / 32768.0 : bytes == 3 ? ((e.Buffer[o] << 8 | e.Buffer[o + 1] << 16 | e.Buffer[o + 2] << 24) >> 8) / 8388608.0 : 0;
                }
                Ring[_ringPos] = (float)(sum / ch);
                _ringPos = (_ringPos + 1) % Fft;
                if (++_sinceFrame >= _hop) { _sinceFrame = 0; Analyse(fmt.SampleRate); }
            }
        }

        private static readonly double[] Re = new double[Fft], Im = new double[Fft];

        /// <summary>One frame: a windowed FFT of the last 2048 samples, folded into 24 bands spaced like hearing (40 Hz to 16 kHz).</summary>
        private static void Analyse(int rate)
        {
            for (int i = 0; i < Fft; i++) { Re[i] = Ring[(_ringPos + i) % Fft] * Window[i]; Im[i] = 0; }
            FftInPlace(Re, Im);
            var frame = new byte[Bands];
            double lo = Math.Log(40), hi = Math.Log(Math.Min(16000, rate / 2.0 - 1));
            for (int b = 0; b < Bands; b++)
            {
                double f0 = Math.Exp(lo + (hi - lo) * b / Bands), f1 = Math.Exp(lo + (hi - lo) * (b + 1) / Bands);
                int k0 = Math.Max(1, (int)(f0 * Fft / rate)), k1 = Math.Max(k0 + 1, (int)(f1 * Fft / rate));
                double mag = 0;
                for (int k = k0; k < k1 && k < Fft / 2; k++) mag = Math.Max(mag, Math.Sqrt(Re[k] * Re[k] + Im[k] * Im[k]));
                // each band keeps its own slowly falling ceiling, so quiet songs still fill the visualizer and loud ones don't clip
                Peak[b] = Math.Max(mag, Peak[b] * 0.9985);
                double v = mag / Math.Max(Peak[b], 0.02);
                frame[b] = (byte)Math.Clamp((int)(Math.Pow(v, 0.8) * 255), 0, 255);
            }
            Frame?.Invoke(frame);
            GlobalObjects.WebServer.BroadcastBytesNoWait(LocalChannel, frame); // straight to overlays on this PC, no waiting
            lock (Gate)
            {
                if (Pending.Count < Bands * 40) Pending.AddRange(frame);
                else { Pending.Clear(); _sentFrom = _frame; Pending.AddRange(frame); }
                _frame++;
            }
        }

        private static void FftInPlace(double[] re, double[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2 * Math.PI / len, wr = Math.Cos(ang), wi = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int a = i + k, b = a + len / 2;
                        double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - tr; im[b] = im[a] - ti; re[a] += tr; im[a] += ti;
                        double ncr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = ncr;
                    }
                }
            }
        }
    }
}
