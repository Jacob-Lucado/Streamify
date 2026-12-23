using NAudio.CoreAudioApi;
using NAudio.Wave;
using Newtonsoft.Json;
using Streamify.Models;
using Streamify.Models.Spotify;
using Streamify.Util.Configuration;
using Streamify.Util.General;
using Streamify.Util.SoundCloud;
using Streamify.Views.WPFUI;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Streamify.Util.Core
{
    /// <summary>What the Music tools window sets. Kept in musictools.json.</summary>
    internal sealed class MusicToolsSettings
    {
        /// <summary>Turn the music down while the streamer talks.</summary>
        public bool Duck { get; set; }
        /// <summary>The microphone's Windows id. Empty is whatever Windows uses.</summary>
        public string Mic { get; set; } = "";
        /// <summary>Its name, to find it again after it moved to another USB port.</summary>
        public string MicName { get; set; } = "";
        /// <summary>How loud the mic has to be to count as talking, on the 0 to 100 meter.</summary>
        public int Threshold { get; set; } = 45;
        /// <summary>How loud the music stays while talking, in percent of its own volume.</summary>
        public int DuckTo { get; set; } = 35;
        /// <summary>How long after the last word the music comes back, in milliseconds.</summary>
        public int HoldMs { get; set; } = 900;

        /// <summary>Song requests wait until the streamer lets them in.</summary>
        public bool ApproveFirst { get; set; }
        /// <summary>…except the ones from mods and VIPs.</summary>
        public bool ApproveTrustMods { get; set; } = true;

        public bool PopSongs { get; set; }
        public bool PopRequests { get; set; }
        /// <summary>"tl", "tr", "bl" or "br".</summary>
        public string PopCorner { get; set; } = "tr";
        public int PopSeconds { get; set; } = 5;
    }

    /// <summary>
    /// The extras around the music: turning it down while the streamer talks, fading it out and in, stopping it after a while,
    /// and pop-ups for new songs and requests. The microphone is only measured for loudness. Nothing is recorded or sent.
    /// </summary>
    internal static class MusicTools
    {
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "musictools.json");
        private static MusicToolsSettings _settings;
        private static DispatcherTimer _tick;

        public static MusicToolsSettings Current
        {
            get
            {
                if (_settings != null) return _settings;
                lock (LoadGate) return _settings ??= Load(); // the mic and the volume ask from their own threads at startup
            }
        }

        private static readonly object LoadGate = new();
        private static MusicToolsSettings Load()
        {
            try { if (File.Exists(FilePath)) return JsonConvert.DeserializeObject<MusicToolsSettings>(File.ReadAllText(FilePath)) ?? new MusicToolsSettings(); }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read musictools.json: {ex.Message}"); }
            return new MusicToolsSettings();
        }

        public static void Save()
        {
            try { File.WriteAllText(FilePath, JsonConvert.SerializeObject(Current, Formatting.Indented)); }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save musictools.json: {ex.Message}"); }
            Mic.Apply(); if (CoHost.Current.Voice) Voice.Apply(); // it uses the same microphone
        }

        public static void Start()
        {
            if (_tick != null) return;
            MusicGain.Start();
            Mic.Apply();
            GlobalObjects.ReqList.CollectionChanged += OnRequests;
            _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _tick.Tick += (_, _) => Tick();
            _tick.Start();
        }

        public static void Stop()
        {
            _tick?.Stop();
            Mic.Stop();
            Soundboard.Stop();
            MusicGain.Stop();
        }

        // ----- new songs and requests -----
        private static string _songKey;

        private static void Tick()
        {
            TrackInfo s = GlobalObjects.CurrentSong;
            string key = string.IsNullOrWhiteSpace(s?.Title) ? null : $"{s.Artists}|{s.Title}";
            if (key != null && key != _songKey)
            {
                bool first = _songKey == null; // what was already on when Streamify started isn't news
                _songKey = key;
                Session.Note($"Song: {s.Artists} - {s.Title}");
                Moments.OnSong(s);
                if (!first && Current.PopSongs && !NameTune.Hiding)
                {
                    RequestObject r = GlobalObjects.ReqList.FirstOrDefault(x => x.Trackid == s.SongId);
                    PopUpWindow.Show(string.IsNullOrWhiteSpace(r?.Requester) ? "Now playing" : $"Now playing, for {r.Requester}", s.Title, s.Artists ?? "", s.Albums?.FirstOrDefault()?.Url);
                }
            }
            TickStop(s, key);
        }

        private static void OnRequests(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems != null)
                foreach (RequestObject r in e.NewItems.OfType<RequestObject>()) { Session.Note($"Request added: {r.Artist} - {r.Title}"); if (!string.IsNullOrWhiteSpace(r.Requester) && !string.Equals(r.Requester, Settings.TwitchUser?.DisplayName, StringComparison.OrdinalIgnoreCase)) { Fans.Did(r.Requester, f => f.Requests++); Taste.Remember(r); } }
            if (!Current.PopRequests || e.Action != NotifyCollectionChangedAction.Add || e.NewItems == null) return;
            foreach (RequestObject r in e.NewItems.OfType<RequestObject>().Take(3))
                if (!string.IsNullOrWhiteSpace(r.Title)) PopUpWindow.Show(string.IsNullOrWhiteSpace(r.Requester) ? "Added to the queue" : $"{r.Requester} requested", r.Title, r.Artist ?? "", r.Albumcover);
        }

        // ----- stopping the music later -----
        private const double FadeSeconds = 4;
        private static DateTime? _stopAt;
        private static string _stopAfterSong;
        private static bool _fading;

        /// <summary>What the stop timer is doing, for the window. Empty when it's off.</summary>
        public static string StopStatus =>
            _stopAfterSong != null ? "The music stops when this song ends."
            : _stopAt is DateTime at ? $"The music stops in {Math.Max(1, (int)Math.Ceiling((at - DateTime.UtcNow).TotalMinutes))} min." : "";

        public static void StopIn(int minutes) { _stopAfterSong = null; _stopAt = DateTime.UtcNow.AddMinutes(minutes); }
        public static void StopAfterSong() { if (string.IsNullOrWhiteSpace(GlobalObjects.CurrentSong?.Title)) return; _stopAt = null; _stopAfterSong = _songKey; }
        public static void CancelStop() { _stopAt = null; _stopAfterSong = null; }

        private static void TickStop(TrackInfo s, string key)
        {
            if (_fading || s == null) return;
            bool now = _stopAt is DateTime at && DateTime.UtcNow >= at;
            if (_stopAfterSong != null)
            {
                int left = s.DurationTotal > 0 ? s.DurationTotal - LyricsService.PositionMs() : int.MaxValue;
                now = key != _stopAfterSong || left <= (FadeSeconds + 1) * 1000;
            }
            if (!now) return;
            CancelStop();
            if (PlayerControls.LooksPlaying) _ = FadeAsync();
        }

        /// <summary>Fades the music out and pauses it, or starts it again and fades it in.</summary>
        public static async Task FadeAsync()
        {
            if (_fading) return;
            _fading = true;
            try
            {
                if (PlayerControls.LooksPlaying)
                {
                    MusicGain.FadeTo(0, FadeSeconds);
                    await Task.Delay(TimeSpan.FromSeconds(FadeSeconds + 0.2));
                    await PlayerControls.PlayPauseAsync();
                    await Task.Delay(1200); // let the player really stop before the volume goes back
                    MusicGain.FadeTo(1, 0);
                }
                else
                {
                    MusicGain.FadeTo(0, 0);
                    await Task.Delay(150);
                    await PlayerControls.PlayPauseAsync();
                    await Task.Delay(500);
                    MusicGain.FadeTo(1, FadeSeconds * 0.75);
                }
            }
            finally { MusicGain.EnsureFadeEnds(); _fading = false; }
        }

        /// <summary>The loudness of the microphone, and whether that counts as talking.</summary>
        internal static class Mic
        {
            private static readonly object Gate = new();
            private static WasapiCapture _capture;
            private static string _openId;
            private static bool _preview;
            private static long _loudUntil, _loudSince;
            private static Timer _retry;

            /// <summary>0 to 100, for the meter.</summary>
            public static volatile int Level;
            public static string Error { get; private set; } = "";
            public static bool Talking => Current.Duck && !_sing && Environment.TickCount64 < Interlocked.Read(ref _loudUntil);

            /// <summary>Keeps the mic open while the window with the meter is, even when turning down is off.</summary>
            public static void Preview(bool on) { _preview = on; Apply(); }
            private static bool _sing;
            /// <summary>Keeps it open for karaoke.</summary>
            public static void Sing(bool on) { _sing = on; Apply(); }

            public static List<(string Id, string Name)> Devices()
            {
                List<(string, string)> list = [("", "The one Windows uses")];
                try
                {
                    using MMDeviceEnumerator all = new();
                    foreach (MMDevice d in all.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active)) using (d) list.Add((d.ID, d.FriendlyName));
                }
                catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't list microphones: {ex.Message}"); }
                return list;
            }

            /// <summary>Opens, closes or swaps the microphone to match the settings.</summary>
            public static void Apply() => Task.Run(() =>
            {
                lock (Gate)
                {
                    bool want = Current.Duck || _preview || _sing;
                    string id = Current.Mic ?? "";
                    if (_capture != null && want && _openId == id) return;
                    Close();
                    if (want) Open(id);
                }
            });

            public static void Stop() { lock (Gate) Close(); }

            private static void Close()
            {
                _retry?.Dispose(); _retry = null;
                WasapiCapture c = _capture; _capture = null; Level = 0; Interlocked.Exchange(ref _loudUntil, 0);
                if (c == null) return;
                try { c.DataAvailable -= OnData; c.RecordingStopped -= OnStopped; c.StopRecording(); c.Dispose(); } catch { }
            }

            private static void Open(string id)
            {
                try
                {
                    using MMDeviceEnumerator all = new();
                    MMDevice device = Mics.PickedOrAny(all);
                    WasapiCapture c = new(device, true, 40);
                    c.DataAvailable += OnData; c.RecordingStopped += OnStopped;
                    c.StartRecording();
                    _capture = c; _openId = id; Error = "";
                }
                catch (Exception ex)
                {
                    Error = "Streamify can't hear a microphone. Check that one is plugged in, and that Windows lets desktop apps use it (Settings, Privacy, Microphone).";
                    Logger.Warning(LogSource.Core, $"Microphone: {ex.Message}");
                    _retry = new Timer(_ => Apply(), null, 10_000, Timeout.Infinite);
                }
            }

            private static void OnStopped(object sender, StoppedEventArgs e)
            {
                // unplugged or taken over by another program: look again in a moment
                Task.Run(() => { lock (Gate) { if (!ReferenceEquals(sender, _capture)) return; Close(); _retry = new Timer(_ => Apply(), null, 3000, Timeout.Infinite); } });
            }

            private static void OnData(object sender, WaveInEventArgs e)
            {
                if (sender is not WasapiCapture c || e.BytesRecorded == 0) return;
                WaveFormat f = c.WaveFormat;
                bool isFloat = f.Encoding == WaveFormatEncoding.IeeeFloat || (f.BitsPerSample == 32 && f.Encoding == WaveFormatEncoding.Extensible);
                int bytes = f.BitsPerSample / 8, n = 0; double sum = 0;
                for (int i = 0; i + bytes <= e.BytesRecorded; i += bytes, n++)
                {
                    double v = isFloat ? BitConverter.ToSingle(e.Buffer, i) : bytes == 2 ? BitConverter.ToInt16(e.Buffer, i) / 32768.0 : bytes == 3 ? ((e.Buffer[i] << 8 | e.Buffer[i + 1] << 16 | e.Buffer[i + 2] << 24) >> 8) / 8388608.0 : 0;
                    sum += v * v;
                }
                if (n == 0) return;
                double db = 20 * Math.Log10(Math.Sqrt(sum / n) + 1e-7);
                int level = (int)Math.Clamp((db + 65) / 60 * 100, 0, 100); // -65 dB is a quiet room, -5 dB is shouting
                Level = level > Level ? level : (Level * 3 + level) / 4;
                long now = Environment.TickCount64;
                if (level < Current.Threshold) { if (now - _loudSince > 250) _loudSince = 0; return; }
                if (_loudSince == 0) { _loudSince = now; return; }       // one click of a mouse isn't talking
                if (now - _loudSince < 60) return;
                _loudSince = now - 60;
                Interlocked.Exchange(ref _loudUntil, now + Current.HoldMs);
            }
        }
    }

    /// <summary>
    /// Scales the music's volume without touching the volume the streamer picked: down while they talk, and for fades.
    /// SoundCloud is scaled in its own player. Everything else is scaled in the Windows volume mixer, on the app that plays it.
    /// </summary>
    internal static class MusicGain
    {
        private static double _now = 1, _fade = 1, _fadeStep;
        private static double _fadeTarget = 1;
        private static CancellationTokenSource _cts;
        private static Task _loop;
        private static readonly object Gate = new();

        // the mixer sliders being held down, with where they belong
        private static List<(string Name, SimpleAudioVolume Slider, float Normal)> _held;
        private static MMDevice _device;
        private static bool _soundCloud; // or the radio: it plays inside Streamify, so its volume is ours

        // Windows remembers a program's slider. If Streamify is killed while it's down, this file puts it back next time.
        private static string RescuePath => Path.Combine(AppPaths.GetDataDirectory(), "volume-restore.json");

        public static void Start()
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource(); CancellationToken ct = _cts.Token;
            _loop = Task.Run(async () =>
            {
                Rescue();
                while (!ct.IsCancellationRequested)
                {
                    try { Step(); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Music volume: {ex.Message}"); Release(); await Task.Delay(2000).ConfigureAwait(false); }
                    await Task.Delay(40).ConfigureAwait(false);
                }
                Release();
            });
        }

        public static void Stop() { _cts?.Cancel(); _cts = null; try { _loop?.Wait(700); } catch { } }

        public static void FadeTo(double target, double seconds)
        {
            lock (Gate) { _fadeTarget = target; if (seconds <= 0) { _fade = target; _fadeStep = 1; } else _fadeStep = 0.04 / seconds; }
        }

        /// <summary>Makes sure a fade that was interrupted can't leave the music silent.</summary>
        public static void EnsureFadeEnds() { lock (Gate) if (_fadeTarget < 1) { _fadeTarget = 1; _fadeStep = 0.05; } }

        private static void Step()
        {
            double fade;
            lock (Gate) { _fade += Math.Clamp(_fadeTarget - _fade, -_fadeStep, _fadeStep); fade = _fade; }
            double duck = MusicTools.Mic.Talking || Soundboard.WantsQuiet ? Math.Clamp(MusicTools.Current.DuckTo, 0, 100) / 100.0 : 1;
            double want = Math.Min(duck, 1) * fade;
            bool fading = Math.Abs(fade - _fadeTarget) > 0.001;
            // down fast so the first word is heard, up slowly so it isn't noticed
            double next = fading || fade < 1 ? want : want < _now ? Math.Max(want, _now - 0.12) : Math.Min(want, _now + 0.035);
            if (Math.Abs(next - _now) < 0.0005) return;
            if (_now >= 0.999) Hold();
            _now = next;
            if (_now >= 0.999) { _now = 1; Release(); return; }
            Put(_now);
        }

        private static void Hold()
        {
            _soundCloud = Settings.Player is Enums.PlayerType.SoundCloud or Enums.PlayerType.Radio && Guests.OtherApp == null;
            if (_soundCloud) return;
            _held = [];
            string aumid = WindowsMediaControl.PlayerNameAsync().GetAwaiter().GetResult();
            if (aumid.Length == 0) return;
            using MMDeviceEnumerator devices = new();
            _device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            SessionCollection sessions = _device.AudioSessionManager.Sessions;
            for (int i = 0; i < sessions.Count; i++)
            {
                AudioSessionControl s = sessions[i];
                if (WindowsMediaControl.Matches(s, aumid, out string name)) _held.Add((name, s.SimpleAudioVolume, s.SimpleAudioVolume.Volume));
            }
            if (_held.Count > 0) try { File.WriteAllText(RescuePath, JsonConvert.SerializeObject(_held.GroupBy(h => h.Name).ToDictionary(g => g.Key, g => g.First().Normal))); } catch { }
        }

        /// <summary>The volume the app goes back to, while it's turned down. Null when nothing is held.</summary>
        public static int? HeldVolume => _held is { Count: > 0 } h ? (int)Math.Round(h[0].Normal * 100) : null;

        /// <summary>The streamer moved the volume while the music was down: remember it for when it comes back.</summary>
        public static bool SetHeldVolume(int percent)
        {
            if (_held is not { Count: > 0 } h) return false;
            _held = h.Select(x => (x.Name, x.Slider, Math.Clamp(percent, 0, 100) / 100f)).ToList();
            return true;
        }

        private static void Put(double gain)
        {
            Guests.SetGain(gain);
            if (_soundCloud) { SoundCloudPlayer.SetGainFromAnyThread(gain); RadioPlayer.SetGain(gain); return; }
            if (_held is not { } held) return;
            foreach ((_, SimpleAudioVolume slider, float normal) in held) try { slider.Volume = (float)Math.Clamp(normal * gain, 0, 1); } catch { } // that program closed
        }

        private static void Release()
        {
            Put(1);
            _now = 1; _held = null; _soundCloud = false;
            _device?.Dispose(); _device = null;
            try { File.Delete(RescuePath); } catch { }
        }

        private static void Rescue()
        {
            try
            {
                if (!File.Exists(RescuePath)) return;
                Dictionary<string, float> was = JsonConvert.DeserializeObject<Dictionary<string, float>>(File.ReadAllText(RescuePath)) ?? [];
                using MMDeviceEnumerator devices = new();
                using MMDevice device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                SessionCollection sessions = device.AudioSessionManager.Sessions;
                bool found = false;
                for (int i = 0; i < sessions.Count; i++)
                {
                    string name; try { using Process p = Process.GetProcessById((int)sessions[i].GetProcessID); name = p.ProcessName; } catch { continue; }
                    if (was.TryGetValue(name, out float v)) { sessions[i].SimpleAudioVolume.Volume = Math.Clamp(v, 0, 1); found = true; }
                }
                if (found) File.Delete(RescuePath);
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't put the volume back: {ex.Message}"); }
        }
    }
}
