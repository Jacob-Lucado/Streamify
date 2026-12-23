using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Streamify.Util.Configuration;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Streamify.Util.Core
{
    internal sealed class RadioFile
    {
        public List<RadioStation> Mine { get; set; } = [];
        public string Last { get; set; } = ""; public int Volume { get; set; } = 70;
        /// <summary>Starts playing when Streamify opens with the radio picked.</summary>
        public bool AutoPlay { get; set; }
        /// <summary>A request cuts in right away. Otherwise it waits for the song that's on to end.</summary>
        public bool RequestsNow { get; set; } = true;
        public bool Started { get; set; }
        /// <summary>Stations that come on with a game or an OBS scene. List holds the station's address.</summary>
        public List<MusicRule> Rules { get; set; } = [];
    }

    internal sealed class RadioSong
    {
        public string Title { get; init; } = ""; public string Artist { get; init; } = ""; public string Cover { get; set; } = ""; public int Seconds { get; set; }
        /// <summary>When it began. Null for the song that was already going when the station came on.</summary>
        public DateTime? Since { get; init; }
    }

    /// <summary>
    /// Live radio as the streamer's music. The station plays in a browser out of sight. Its sound goes through a small relay on this
    /// PC first, which takes out the song names stations mix into it. A request from another source fades the station out, plays,
    /// and fades it back in. On the UI thread, apart from the relay. Kept in radio.json.
    /// </summary>
    internal static class RadioPlayer
    {
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "radio.json");
        private static RadioFile _d; private static RadioWindow _win; private static DispatcherTimer _tick;
        private static string _ref = ""; private static bool _wanted, _sounding, _hushed; private static double _at, _gain = 1; private static int _tries, _loud = -1; private static string _direct = ""; private static DateTime _retryAt, _asked, _soundedAt;
        private static readonly Queue<(string Note, double At, DateTime By)> Notes = new(); private static string _lastNote; private static bool _first = true;
        public static event Action Changed;

        public static RadioStation Station { get; private set; }
        public static RadioSong Song { get; private set; }
        public static string Problem { get; private set; } = "";
        /// <summary>The station is on and can be heard. Not while a request plays.</summary>
        public static bool IsPlaying => _wanted && _sounding && !Hushed;
        private static bool Hushed => _hushed || Guests.On;
        public static bool Wanted => _wanted;
        /// <summary>It has been on long enough to know whether the station says what it plays.</summary>
        public static bool Settled => !_wanted || _first == false || _sounding && DateTime.UtcNow - _soundedAt > TimeSpan.FromSeconds(7);
        public static bool Loading => _wanted && !_sounding && Problem.Length == 0;
        /// <summary>The station was already partway into this song, so nobody knows how far it is.</summary>
        public static bool MidSong => Song is { Since: null };
        public static int Volume => Data.Volume;

        public static RadioFile Data
        {
            get
            {
                if (_d != null) return _d;
                try { if (File.Exists(FilePath)) _d = JsonConvert.DeserializeObject<RadioFile>(File.ReadAllText(FilePath)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read radio.json: {ex.Message}"); }
                _d ??= new RadioFile(); _d.Mine ??= []; _d.Rules ??= [];
                if (!_d.Started) { _d.Started = true; if (_d.Mine.Count == 0) _d.Mine.AddRange(Starter()); }
                return _d;
            }
        }
        public static void Save() { try { File.WriteAllText(FilePath, JsonConvert.SerializeObject(Data, Formatting.Indented)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save radio.json: {ex.Message}"); } }
        private static void Tell() { try { Changed?.Invoke(); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Radio: {ex.Message}"); } }

        // stations that say what they're playing
        private static IEnumerable<RadioStation> Starter()
        {
            RadioStation S(string n, string a, string u) => new() { Name = n, About = a, Url = u };
            yield return S("Radio Paradise", "Eclectic rock", "https://stream.radioparadise.com/mp3-128"); yield return S("SomaFM Groove Salad", "Chilled beats", "https://ice1.somafm.com/groovesalad-128-mp3");
            yield return S("Nightride FM", "Synthwave", "https://stream.nightride.fm/nightride.mp3"); yield return S("Lofi Radio", "Lofi hip hop", "https://stream.zeno.fm/0r0xa792kwzuv");
            yield return S("SomaFM Indie Pop Rocks", "Indie", "https://ice1.somafm.com/indiepop-128-mp3"); yield return S("SomaFM Underground 80s", "80s", "https://ice1.somafm.com/u80s-128-mp3"); yield return S("SomaFM Beat Blender", "Deep house", "https://ice1.somafm.com/beatblender-128-mp3");
        }

        // ----- playing -----

        /// <summary>The radio is the music source now: get the last station ready, and play it if that's what they want.</summary>
        public static void EnsureStarted()
        {
            if (_tick != null) return;
            _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) }; _tick.Tick += (_, _) => { try { Tick(); } catch (Exception ex) { Logger.Error(LogSource.Core, "Radio", ex); } }; _tick.Start();
            Station ??= Data.Mine.FirstOrDefault(s => s.Url == Data.Last) ?? Data.Mine.FirstOrDefault(); if (Data.AutoPlay && Station != null && !_wanted) Play(Station); else Tell();
        }

        public static void Play(RadioStation s)
        {
            if (s == null || !Uri.TryCreate(s.Url, UriKind.Absolute, out Uri u) || u.Scheme is not ("http" or "https")) { Problem = "That isn't a station address."; Tell(); return; }
            Station = s; Data.Last = s.Url; Save(); _wanted = true; _tries = 0; _direct = ""; Problem = ""; Tune(); if (s.Id.Length > 0) _ = RadioDirectory.PlayedAsync(s.Id);
            Logger.Info(LogSource.Core, $"Radio: {s.Name}");
        }
        public static void Play() { if (Station == null) { Problem = "Pick a station first."; Tell(); return; } if (_wanted && _sounding) return; Play(Station); }
        public static void Pause() { _wanted = false; Quiet(); }

        private static void Quiet() { _ref = ""; _sounding = false; _at = 0; Notes.Clear(); _lastNote = null; Song = null; _win?.Run("window.rStop()"); Tell(); }
        private static void Tune()
        {
            EnsureStarted(); _ref = Guid.NewGuid().ToString("N"); _sounding = false; _at = 0; Notes.Clear(); _lastNote = null; _first = true; Song = null; _asked = DateTime.UtcNow; _retryAt = default;
            RadioRelay.Note = OnNote; if (_win == null) { _win = new RadioWindow(); _win.Show(); }
            try { _loud = Loud; _win.Run($"window.rVolume({_loud}); window.rPlay({JsonConvert.ToString(_direct.Length > 0 ? _direct : RadioRelay.For(_ref, Station.Url))}, {JsonConvert.ToString(_ref)})"); } catch (Exception ex) { Failed(ex.Message); }
            Tell();
        }
        /// <summary>Stops for good, when the streamer picks another source or closes Streamify.</summary>
        public static void Close() { _wanted = _hushed = false; _tick?.Stop(); _tick = null; Quiet(); RadioRelay.Stop(); _win?.Shut(); _win = null; }

        /// <summary>The next of the streamer's own stations, or the one before. False when there's nothing to go to.</summary>
        public static bool Step(int by)
        {
            List<RadioStation> l = Data.Mine; if (l.Count == 0 || l.Count == 1 && l[0].Url == Station?.Url) return false;
            int i = l.FindIndex(s => s.Url == Station?.Url); Play(l[i < 0 ? 0 : ((i + by) % l.Count + l.Count) % l.Count]); return true;
        }

        /// <summary>A request is on. The station carries on without a sound, so it's back the moment the request is over.</summary>
        public static void Hush(bool on) { _hushed = on; PutVolume(); if (!on && !_wanted && Station != null) Play(Station); Tell(); }

        private static int Loud => Hushed ? 0 : (int)Math.Round(Data.Volume * _gain);
        private static void PutVolume() { if (Loud == _loud) return; _loud = Loud; _win?.Run($"window.rVolume({_loud})"); }
        public static void SetVolume(int v) { Data.Volume = Math.Clamp(v, 0, 100); Save(); PutVolume(); Tell(); }
        /// <summary>Turned down for a moment, because somebody talks or it fades.</summary>
        public static void SetGain(double g) => Application.Current?.Dispatcher.BeginInvoke(() => { _gain = Math.Clamp(g, 0, 1); PutVolume(); });

        private static RadioStation _before; private static string _ruled = "";
        /// <summary>A game or scene with its own station came on, or went away (null): change over, and back again. Only while the radio is on.</summary>
        public static void Follow(MusicRule r)
        {
            if (Settings.Player != Enums.PlayerType.Radio || !_wanted) { _before = null; return; }
            if (r == null) { RadioStation b = _before; _before = null; if (b != null && Station?.Url == _ruled && b.Url != _ruled) Play(b); return; } // they picked another one themselves: leave it
            RadioStation s = Data.Mine.FirstOrDefault(x => x.Url == r.List); if (s == null) return;
            if (_before == null || Station?.Url != _ruled) _before = Station; _ruled = s.Url; if (Station?.Url != s.Url) Play(s);
        }

        // for chat, rewards and the WebSocket API
        public static Task<T> OnUi<T>(Func<T> f) { Dispatcher d = Application.Current?.Dispatcher; return d == null || d.CheckAccess() ? Task.FromResult(f()) : d.InvokeAsync(f).Task; }
        public static Task OnUi(Action f) => OnUi(() => { f(); return true; });

        /// <summary>Makes the radio the music source and plays a station, by its name or part of it. Nothing means the last one.</summary>
        public static async Task<string> UseAsync(string name = "")
        {
            name = (name ?? "").Trim(); RadioStation s = name.Length == 0 ? Station ?? Data.Mine.FirstOrDefault(x => x.Url == Data.Last) ?? Data.Mine.FirstOrDefault()
                : Data.Mine.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? Data.Mine.FirstOrDefault(x => x.Name.Contains(name, StringComparison.OrdinalIgnoreCase)) ?? (Uri.IsWellFormedUriString(name, UriKind.Absolute) ? new RadioStation { Name = new Uri(name).Host, Url = name } : null);
            if (s == null) return name.Length == 0 ? "Add a station on the Radio page first." : $"There's no station called \"{name}\" in your list."; Play(s);
            Enums.PlayerType was = Settings.Player; if (was != Enums.PlayerType.Radio) { Settings.Player = Enums.PlayerType.Radio; await AppFetchService.ApplyPlayerSourceAsync(was, Enums.PlayerType.Radio); } return $"Playing {s.Name}.";
        }

        private static void Tick()
        {
            if (_hushed && !Guests.Holds) _hushed = false; // the request ended some other way
            PutVolume();
            if (_wanted && _retryAt != default && DateTime.UtcNow > _retryAt) { Tune(); return; }
            if (_wanted && !_sounding && _retryAt == default && DateTime.UtcNow - _asked > TimeSpan.FromSeconds(20)) { Failed("it doesn't answer"); return; }
            // a name comes in ahead of the sound around it, so it waits until that's heard
            while (Notes.Count > 0 && _sounding && (Notes.Peek().At >= 0 ? _at * 1000 >= Notes.Peek().At : DateTime.UtcNow >= Notes.Peek().By)) { string n = Notes.Dequeue().Note; _ = HeardAsync(n); }
        }

        public static void OnMessage(string json)
        {
            try
            {
                JObject m = JObject.Parse(json); if (_ref.Length == 0 || (string)m["ref"] != _ref) return;
                switch ((string)m["type"])
                {
                    case "state": _at = (double)(m["at"] ?? 0); bool on = (bool)(m["playing"] ?? false); if (on) { _tries = 0; _asked = DateTime.UtcNow; } if (on != _sounding) { _sounding = on; if (on) { Problem = ""; _soundedAt = DateTime.UtcNow; } else _asked = DateTime.UtcNow; Tell(); } break;
                    case "bad" when _direct.Length == 0 && RadioRelay.Hls.Length > 0: _direct = RadioRelay.Hls; Tune(); break;
                    case "bad": Failed(RadioRelay.Why.Length > 0 ? RadioRelay.Why : "it stopped"); break;
                }
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Radio: {ex.Message}"); }
        }

        private static void Failed(string why)
        {
            if (!_wanted) return; _ref = ""; _sounding = false; _tries++; Logger.Warning(LogSource.Core, $"Radio: {Station?.Name}: {why} (try {_tries})");
            if (_tries > 5) { _wanted = false; Problem = $"{Station?.Name} isn't playing: {why}. Try another station."; Quiet(); return; }
            if (_tries > 1) Problem = $"{Station?.Name}: {why}. Trying again…"; _retryAt = DateTime.UtcNow.AddSeconds(_tries switch { 1 => 1, 2 => 3, 3 => 8, _ => 20 }); Tell();
        }
        public static void OnBroken(string why = "") { RadioWindow w = _win; _win = null; w?.Shut(); if (why.Length > 0) { _wanted = false; Problem = why; Quiet(); } else Failed("the player closed"); }

        // ----- what's on -----

        /// <summary>From the relay, on its own thread. ahead is where in the sound the note was, in milliseconds, or -1 when that can't be told.</summary>
        internal static void OnNote(string of, string note, double ahead) => Application.Current?.Dispatcher.BeginInvoke(() => { if (of == _ref) Notes.Enqueue((note, ahead, DateTime.UtcNow.AddSeconds(3))); });

        private static async Task HeardAsync(string note)
        {
            if (note == _lastNote) return; _lastNote = note; bool first = _first; string of = _ref; DateTime now = DateTime.UtcNow;
            (string Artist, string Title)? s = RadioDirectory.Read(note, Station?.Name ?? "");
            if (s is not { } x) { _first = false; if (Song != null) { Song = null; Tell(); } return; }
            RadioSong song = new() { Artist = x.Artist, Title = x.Title, Since = first ? null : now };
            if (await RadioDirectory.CoverAsync(x.Artist, x.Title) is { } more) { song.Cover = more.Cover; song.Seconds = more.Seconds; }
            if (of != _ref || _lastNote != note) return; _first = false; Song = song; Tell(); Logger.Info(LogSource.Core, $"Radio song: {x.Artist} - {x.Title}");
        }
    }
}
