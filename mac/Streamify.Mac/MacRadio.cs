using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Threading;
using Streamify.Util.Core;

namespace Streamify.Util.General
{
    // what the shared radio files write to
    internal enum LogSource { Core }
    internal static class Logger { public static void Warning(LogSource _, string line) => Mac.Log.Write(line); }
}

namespace Streamify.Mac
{
    /// <summary>
    /// Live radio on the Mac. The Mac's own player (AVPlayer) plays the station. Its sound goes through the same small relay as on
    /// Windows, which takes out the song names stations mix into it. On the UI thread.
    /// </summary>
    internal static class MacRadio
    {
        private sealed class Saved { public List<RadioStation> Mine { get; set; } = []; public string Last { get; set; } = ""; public int Volume { get; set; } = 70; }
        private static string FilePath => Path.Combine(Config.Folder, "radio.json");
        private static Saved _d; private static readonly AvPlayer Player = new(); private static DispatcherTimer _tick;
        private static string _ref = "", _direct = "", _lastNote; private static bool _first = true, _sounding; private static int _tries; private static double _gain = 1;
        private static DateTime _asked, _since, _retry = DateTime.MaxValue; private static readonly Queue<(string Note, double At, DateTime By)> Notes = new();
        private static (string Artist, string Title, string Cover, int Seconds, DateTime? Since)? _song;
        public static event Action Changed;

        public static bool On { get; private set; }
        public static bool Hushed { get; private set; }
        public static bool Sounding => On && _sounding;
        public static RadioStation Station { get; private set; }
        public static string Problem { get; private set; } = "";
        public static string SongText => _song is { } s ? $"{s.Artist} - {s.Title}" : "";
        public static int Volume => Data.Volume;
        public static List<RadioStation> Mine => Data.Mine;

        private static Saved Data
        {
            get
            {
                if (_d != null) return _d;
                try { if (File.Exists(FilePath)) _d = JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath)); } catch (Exception e) { Log.Write("Couldn't read radio.json: " + e.Message); }
                if (_d == null)
                {
                    RadioStation S(string n, string a, string u) => new() { Name = n, About = a, Url = u };
                    _d = new Saved { Mine = [S("Radio Paradise", "Eclectic rock", "https://stream.radioparadise.com/mp3-128"), S("SomaFM Groove Salad", "Chilled beats", "https://ice1.somafm.com/groovesalad-128-mp3"), S("Nightride FM", "Synthwave", "https://stream.nightride.fm/nightride.mp3"), S("Lofi Radio", "Lofi hip hop", "https://stream.zeno.fm/0r0xa792kwzuv"), S("SomaFM Indie Pop Rocks", "Indie", "https://ice1.somafm.com/indiepop-128-mp3"), S("SomaFM Underground 80s", "80s", "https://ice1.somafm.com/u80s-128-mp3")] };
                }
                Station ??= _d.Mine.FirstOrDefault(s => s.Url == _d.Last) ?? _d.Mine.FirstOrDefault(); return _d;
            }
        }
        public static void Save() { try { Directory.CreateDirectory(Config.Folder); File.WriteAllText(FilePath, JsonSerializer.Serialize(Data)); } catch (Exception e) { Log.Write("Couldn't save radio.json: " + e.Message); } }
        public static void Load() => _ = Data;

        public static void Play(RadioStation s)
        {
            if (s == null) return; Station = s; Data.Last = s.Url; Save(); On = true; _tries = 0; _direct = Problem = ""; Tune(); if (s.Id.Length > 0) _ = RadioDirectory.PlayedAsync(s.Id);
        }
        public static void Toggle() { if (On) Stop(); else { _ = Data; Play(Station); } }
        public static void Stop() { On = false; Quiet(); }
        private static void Quiet() { _ref = ""; _sounding = false; _song = null; _lastNote = null; _retry = DateTime.MaxValue; Notes.Clear(); Player.Stop(); Changed?.Invoke(); }
        private static void Tune()
        {
            _tick ??= Ticker(); _ref = Guid.NewGuid().ToString("N"); _sounding = false; _song = null; _lastNote = null; _first = true; Notes.Clear(); _asked = DateTime.UtcNow; _retry = DateTime.MaxValue;
            RadioRelay.Note = (of, note, at) => Dispatcher.UIThread.Post(() => { if (of == _ref) Notes.Enqueue((note, at, DateTime.UtcNow.AddSeconds(3))); });
            Player.Play(_direct.Length > 0 ? _direct : RadioRelay.For(_ref, Station.Url), Loud); Changed?.Invoke();
        }
        private static DispatcherTimer Ticker() { var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) }; t.Tick += (_, _) => { try { Tick(); } catch (Exception e) { Log.Once("Radio: " + e.Message); } }; t.Start(); return t; }

        public static bool Step(int by) { var l = Data.Mine; if (l.Count == 0 || l.Count == 1 && l[0].Url == Station?.Url) return false; int i = l.FindIndex(s => s.Url == Station?.Url); Play(l[i < 0 ? 0 : ((i + by) % l.Count + l.Count) % l.Count]); return true; }
        public static async Task<bool> StepAsync(int by) => await Dispatcher.UIThread.InvokeAsync(() => Step(by));
        private static float Loud => (float)(Hushed ? 0 : Data.Volume / 100.0 * _gain);
        public static void SetVolume(int v) { Data.Volume = Math.Clamp(v, 0, 100); Save(); Player.Volume(Loud); }
        public static void Hush(bool on) => Dispatcher.UIThread.Post(() => { Hushed = on; _gain = 1; Player.Volume(Loud); Changed?.Invoke(); });
        /// <summary>Down to nothing for a request, or back up after it. The station keeps running meanwhile.</summary>
        public static async Task FadeAsync(bool up)
        {
            for (int i = 1; i <= 15; i++) { double g = up ? i / 15.0 : 1 - i / 15.0; await Dispatcher.UIThread.InvokeAsync(() => { Hushed = false; _gain = g; Player.Volume(Loud); }); await Task.Delay(60); }
            await Dispatcher.UIThread.InvokeAsync(() => { Hushed = !up; _gain = 1; Player.Volume(Loud); Changed?.Invoke(); });
        }

        private static void Tick()
        {
            if (!On) return; if (DateTime.UtcNow > _retry) { Tune(); return; } if (_ref.Length == 0) return;
            bool now = Player.Playing; if (now && !_sounding) { _sounding = true; _tries = 0; Problem = ""; _since = DateTime.UtcNow; Changed?.Invoke(); } else if (!now && _sounding) { _sounding = false; _asked = DateTime.UtcNow; Changed?.Invoke(); }
            if (!now && (Player.Failed || DateTime.UtcNow - _asked > TimeSpan.FromSeconds(20)))
            {
                if (_direct.Length == 0 && RadioRelay.Hls.Length > 0) { _direct = RadioRelay.Hls; Tune(); return; }
                string why = RadioRelay.Why.Length > 0 ? RadioRelay.Why : Player.Failed ? "it stopped" : "it doesn't answer"; Log.Write($"Radio: {Station.Name}: {why}"); _ref = "";
                if (++_tries > 5) { On = false; Quiet(); Problem = $"{Station.Name} isn't playing: {why}. Try another station."; Changed?.Invoke(); return; }
                if (_tries > 1) Problem = $"{Station.Name}: {why}. Trying again…"; _retry = DateTime.UtcNow.AddSeconds(_tries switch { 1 => 1, 2 => 3, 3 => 8, _ => 20 }); Changed?.Invoke(); return;
            }
            while (Notes.Count > 0 && _sounding && (Notes.Peek().At >= 0 ? (DateTime.UtcNow - _since).TotalMilliseconds >= Notes.Peek().At : DateTime.UtcNow >= Notes.Peek().By)) _ = HeardAsync(Notes.Dequeue().Note);
        }

        private static async Task HeardAsync(string note)
        {
            if (note == _lastNote) return; _lastNote = note; bool first = _first; string of = _ref; DateTime at = DateTime.UtcNow;
            if (RadioDirectory.Read(note, Station.Name) is not { } s) { _first = false; if (_song != null) { _song = null; Changed?.Invoke(); } return; }
            var more = await RadioDirectory.CoverAsync(s.Artist, s.Title); if (of != _ref || _lastNote != note) return;
            _first = false; _song = (s.Artist, s.Title, more?.Cover ?? "", more?.Seconds ?? 0, first ? null : at); Changed?.Invoke();
        }

        /// <summary>What's on, for the overlays. The song that was already going when the station came on has no time.</summary>
        public static Track Now()
        {
            if (Station == null) return null; string player = "Radio: " + Station.Name;
            if (_song is not { } s) return !_first || _sounding && DateTime.UtcNow - _since > TimeSpan.FromSeconds(7) ? new Track { Source = "Radio", Player = player, Id = "radio:" + Station.Url, Title = Station.Name, Artist = "Live radio", Cover = Station.Logo ?? "", Playing = _sounding } : null;
            int all = s.Since != null ? s.Seconds * 1000 : 0; return new Track { Source = "Radio", Player = player, Id = "rs:" + s.Artist + "|" + s.Title, Title = s.Title, Artist = s.Artist, Cover = s.Cover.Length > 0 ? s.Cover : Station.Logo ?? "", DurationMs = all, PositionMs = s.Since is { } from ? (int)Math.Clamp((DateTime.UtcNow - from).TotalMilliseconds, 0, all > 0 ? all : 7_200_000) : 0, Playing = _sounding };
        }

        public static async Task TestAsync(string file)
        {
            void Say(string l) { File.AppendAllText(file, l + "\n"); } Load(); await Task.Delay(2000);
            try
            {
                Play(Station);
                for (int i = 1; i <= 60; i++)
                {
                    await Task.Delay(1000); var n = Now(); Say($"{i,2} {(Sounding ? "plays" : "quiet")} | {n?.Player} | {n?.Artist} - {n?.Title} {n?.PositionMs / 1000}/{n?.DurationMs / 1000}s | {Problem}");
                    if (i == 20) { await FadeAsync(false); Say("faded out"); } if (i == 24) { await FadeAsync(true); Say("faded in"); } if (i == 30) Step(1);
                    if (i == 45) Play(new RadioStation { Name = "Small files", Url = "https://hls.somafm.com/hls/groovesalad/128k/program.m3u8" });
                }
            }
            catch (Exception e) { Say("PROBLEM " + e); }
            Environment.Exit(0);
        }

        /// <summary>The few things needed from AVFoundation, called straight through the Objective-C runtime.</summary>
        private sealed class AvPlayer
        {
            private const string Lib = "/usr/lib/libobjc.A.dylib";
            [DllImport(Lib)] private static extern IntPtr objc_getClass(string name);
            [DllImport(Lib)] private static extern IntPtr sel_registerName(string name);
            [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr o, IntPtr sel);
            [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr o, IntPtr sel, IntPtr a);
            [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern IntPtr SendText(IntPtr o, IntPtr sel, [MarshalAs(UnmanagedType.LPUTF8Str)] string a);
            [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern void SendFloat(IntPtr o, IntPtr sel, float a);
            private static IntPtr S(string n) => sel_registerName(n);
            private static bool _loaded; private IntPtr _p;

            public void Play(string url, float volume)
            {
                Stop(); if (!_loaded) { NativeLibrary.Load("/System/Library/Frameworks/AVFoundation.framework/AVFoundation"); _loaded = true; }
                IntPtr text = SendText(objc_getClass("NSString"), S("stringWithUTF8String:"), url), u = Send(objc_getClass("NSURL"), S("URLWithString:"), text); if (u == IntPtr.Zero) return;
                _p = Send(Send(objc_getClass("AVPlayer"), S("alloc")), S("initWithURL:"), u); Volume(volume); Send(_p, S("play"));
            }
            public void Volume(float v) { if (_p != IntPtr.Zero) SendFloat(_p, S("setVolume:"), Math.Clamp(v, 0, 1)); }
            public bool Playing => _p != IntPtr.Zero && Send(_p, S("timeControlStatus")) == 2;
            public bool Failed => _p != IntPtr.Zero && Send(_p, S("currentItem")) is var i && i != IntPtr.Zero && Send(i, S("status")) == 2;
            public void Stop() { if (_p == IntPtr.Zero) return; Send(_p, S("pause")); Send(_p, S("replaceCurrentItemWithPlayerItem:"), IntPtr.Zero); Send(_p, S("release")); _p = IntPtr.Zero; }
        }
    }
}
