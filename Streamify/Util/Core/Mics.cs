using NAudio.CoreAudioApi;
using NAudio.Wave;
using System;
using System.Collections.Generic;

namespace Streamify.Util.Core
{
    /// <summary>Finds the microphone the streamer picked, also after Windows gives it a new id.</summary>
    internal static class Mics
    {
        /// <summary>The picked one, or null when it's unplugged. Nothing picked is the one Windows uses.</summary>
        public static MMDevice Picked(MMDeviceEnumerator all)
        {
            string id = MusicTools.Current.Mic ?? "", name = MusicTools.Current.MicName ?? "";
            if (id.Length == 0) return all.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            try { MMDevice d = all.GetDevice(id); if (d.State == DeviceState.Active) { if (name.Length == 0) MusicTools.Current.MicName = d.FriendlyName; return d; } d.Dispose(); } catch { }
            if (name.Length > 0) foreach (MMDevice d in all.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active)) if (d.FriendlyName == name) return d; // another USB port
            return null;
        }
        public static MMDevice PickedOrAny(MMDeviceEnumerator all) => Picked(all) ?? all.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
        public static void Pick(string id, string name) { MusicTools.Current.Mic = id ?? ""; MusicTools.Current.MicName = string.IsNullOrEmpty(id) ? "" : name ?? ""; }
    }

    /// <summary>Whatever the microphone sends, made into clean 16 kHz mono: the channel with the voice on it, without rumble or hiss above speech.</summary>
    internal sealed class MicFront
    {
        private readonly WaveFormat _f; private readonly int _bytes, _ch; private readonly bool _float; private readonly double[] _power, _taps, _past; private int _pick, _at, _frames; private double _pos, _last, _hpIn, _hpOut;
        public MicFront(WaveFormat f)
        {
            _f = f; _bytes = f.BitsPerSample / 8; _ch = Math.Max(1, f.Channels); _power = new double[_ch];
            _float = f.Encoding == WaveFormatEncoding.IeeeFloat || (f is WaveFormatExtensible x ? x.ToStandardWaveFormat().Encoding == WaveFormatEncoding.IeeeFloat : _bytes == 4);
            int n = f.SampleRate > 16000 ? 63 : 1; _taps = new double[n]; _past = new double[n]; double sum = 0, cut = 7200.0 / f.SampleRate;
            for (int i = 0; i < n; i++) { double t = i - (n - 1) / 2.0; _taps[i] = n == 1 ? 1 : (t == 0 ? 2 * cut : Math.Sin(2 * Math.PI * cut * t) / (Math.PI * t)) * (0.54 - 0.46 * Math.Cos(2 * Math.PI * i / (n - 1))); sum += _taps[i]; }
            for (int i = 0; i < n; i++) _taps[i] /= sum;
        }
        public void Add(byte[] d, int count, Action<float> into)
        {
            double step = _f.SampleRate / 16000.0; int frame = _bytes * _ch;
            for (int i = 0; i + frame <= count; i += frame)
            {
                for (int c = 0; c < _ch && _ch > 1; c++) { double s = At(d, i + c * _bytes); _power[c] += (s * s - _power[c]) * 0.0001; }
                if (_ch > 1 && ++_frames % 480 == 0) for (int c = 0; c < _ch; c++) if (_power[c] > _power[_pick] * 3) _pick = c; // an audio interface often has the mic on one side only
                _past[_at] = At(d, i + _pick * _bytes); double v = 0; int p = _at; foreach (double t in _taps) { v += t * _past[p]; if (--p < 0) p = _past.Length - 1; }
                if (++_at == _past.Length) _at = 0;
                for (; _pos < 1; _pos += step) // where the 16 kHz samples fall between the last two
                {
                    double y = _last + (v - _last) * _pos; _hpOut = 0.965 * (_hpOut + y - _hpIn); _hpIn = y; into((float)_hpOut);
                }
                _pos -= 1; _last = v;
            }
        }
        private double At(byte[] b, int o) => _float ? BitConverter.ToSingle(b, o) : _bytes switch { 2 => BitConverter.ToInt16(b, o) / 32768.0, 3 => ((b[o] << 8 | b[o + 1] << 16 | b[o + 2] << 24) >> 8) / 8388608.0, 4 => BitConverter.ToInt32(b, o) / 2147483648.0, _ => 0 };
    }

    /// <summary>Turns a quiet microphone up. It follows the voice only, so a silent room stays silent.</summary>
    internal sealed class Boost
    {
        private double _sum, _peak, _floor = -60, _top = 0.05, _gain = 4; private int _n;
        public double Gain => _gain;
        /// <summary>0 to 100, on the same scale as the meter in Music tools.</summary>
        public int Level { get; private set; }
        public float Up(float v)
        {
            _sum += v * v; _peak = Math.Max(_peak, Math.Abs(v));
            if (++_n == 160)
            {
                double db = 10 * Math.Log10(_sum / 160 + 1e-9); int l = (int)Math.Clamp((db + 65) / 60 * 100, 0, 100); Level = l > Level ? l : (Level * 3 + l) / 4;
                _floor = db < _floor ? _floor + (db - _floor) * 0.2 : _floor + Math.Min(0.03, db - _floor);
                if (db > _floor + 8) _top = Math.Max(_peak, _top * 0.996); double want = Math.Clamp(0.4 / Math.Max(_top, 1e-4), 1, 30); _gain += (want - _gain) * (want < _gain ? 0.4 : 0.03);
                _n = 0; _sum = _peak = 0;
            }
            return (float)Math.Clamp(v * _gain, -1, 1);
        }
    }
}
