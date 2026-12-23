using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Streamify.Models;
using Streamify.Models.Pear;
using Streamify.Models.Spotify;
using Streamify.Util.Core.Pear;
using Streamify.Util.Configuration;
using Streamify.Util.Core.Twitch;
using Streamify.Util.General;
using Streamify.Util.SoundCloud;
using Streamify.Util.Spotify;
using SpotifyAPI.Web;
using Streamify.Util.Core.APIs;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using static Streamify.Util.General.Enums;
using RequestPlayerType = Streamify.Util.General.Enums.RequestPlayerType;
using Image = SpotifyAPI.Web.Image;

namespace Streamify.Util.Core
{
    internal sealed class GuestSettings
    {
        public bool On { get; set; } = true; public bool YouTube { get; set; } = true; public bool SoundCloud { get; set; } = true; public bool Spotify { get; set; } = true;
        public int Volume { get; set; } = 60;
    }

    /// <summary>
    /// Requests from places the streamer's own player can't play. The player pauses at the end of its song, the guest plays, and then
    /// the player carries on. Requests keep the order they came in, whatever they're from. Kept in guests.json. On the UI thread.
    /// </summary>
    internal static class Guests
    {
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "guests.json");
        private static readonly object Gate = new();
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };
        private static GuestSettings _s; private static DispatcherTimer _tick; private static GuestWindow _win;
        private static RequestObject _on; private static RequestPlayerType _kind; private static string _ref = ""; private static bool _busy, _playing, _out, _held, _nearEnd, _mainPlayed;
        private static int _pos, _dur, _failed; private static DateTime _posAt, _began, _quiet, _asked; private static string _mainKey; private static double _gain = 1;
        private static readonly HashSet<RequestObject> Seen = [];
        public static event Action Changed;
        public static string Problem { get; private set; } = "";

        public static GuestSettings Current
        {
            get
            {
                if (_s != null) return _s;
                lock (Gate)
                {
                    if (_s != null) return _s; GuestSettings s = null;
                    try { if (File.Exists(FilePath)) s = JsonConvert.DeserializeObject<GuestSettings>(File.ReadAllText(FilePath)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read guests.json: {ex.Message}"); }
                    return _s = s ?? new GuestSettings();
                }
            }
        }
        public static void Save()
        {
            try { File.WriteAllText(FilePath, JsonConvert.SerializeObject(Current, Formatting.Indented)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save guests.json: {ex.Message}"); }
            _ = ConnectSpotify(); Changed?.Invoke();
        }

        // ----- who can come in -----

        /// <summary>What the streamer's own player plays, as a kind of request. Null for players that can't take any themselves.</summary>
        public static RequestPlayerType? Home => Settings.Player switch { PlayerType.Spotify => RequestPlayerType.Spotify, PlayerType.Pear => RequestPlayerType.YouTube, PlayerType.SoundCloud => RequestPlayerType.SoundCloud, _ => null };
        // the browser companion only tells what's on, so there's nothing to pause
        private static bool CanHost => Settings.Player != PlayerType.BrowserCompanion;
        public static bool SpotifyLinked => !string.IsNullOrWhiteSpace(Settings.SpotifyRefreshToken);
        /// <summary>Spotify stays signed in for guests while another player is picked.</summary>
        public static bool WantsSpotify => Current.On && Current.Spotify && CanHost && Settings.Player != PlayerType.Spotify && SpotifyLinked;

        /// <summary>Whether songs from there play as guests right now.</summary>
        public static bool Takes(RequestPlayerType t) => (Current.On || t == RequestPlayerType.Video) && CanHost && t != Home && t switch { RequestPlayerType.YouTube => Current.YouTube && PearReady, RequestPlayerType.Video => true, RequestPlayerType.SoundCloud => Current.SoundCloud, RequestPlayerType.Spotify => WantsSpotify && SpotifyApiHandler.Client != null, _ => false };
        public static bool Takes(string playerType) => Enum.TryParse(playerType, true, out RequestPlayerType t) && Takes(t);
        public static IEnumerable<RequestPlayerType> All => new[] { RequestPlayerType.Spotify, RequestPlayerType.YouTube, RequestPlayerType.SoundCloud }.Where(Takes);
        public static bool Any => All.Any();

        public static string Name(RequestPlayerType t) => t switch { RequestPlayerType.YouTube => "YouTube Music", RequestPlayerType.Video => "YouTube", _ => t.ToString() };

        /// <summary>Which player a request goes to: the one it's from when that can play, otherwise the streamer's own. Names go to Spotify when their own player can't look them up.</summary>
        public static PlayerType Route(string input)
        {
            RequestPlayerType? t = SoundCloudPlayer.FindUrl(input) != null ? RequestPlayerType.SoundCloud : TwitchHandler.LinkKind(input);
            if (t == null && Home is null or RequestPlayerType.SoundCloud) t = Takes(RequestPlayerType.Spotify) ? RequestPlayerType.Spotify : Takes(RequestPlayerType.YouTube) ? RequestPlayerType.YouTube : null;
            if (t is not { } k || !Takes(k)) return Settings.Player;
            return k switch { RequestPlayerType.Spotify => PlayerType.Spotify, RequestPlayerType.YouTube => PlayerType.Pear, _ => PlayerType.SoundCloud };
        }

        /// <summary>Some uploaders don't let a video play outside YouTube. YouTube says so before it's in the queue.</summary>
        public static async Task<(bool Ok, string Title, string Artist)> VideoAsync(string id)
        {
            try
            {
                using HttpResponseMessage r = await Http.GetAsync("https://www.youtube.com/oembed?format=json&url=" + Uri.EscapeDataString("https://www.youtube.com/watch?v=" + id));
                if ((int)r.StatusCode is 400 or 401 or 403 or 404) return (false, "", "");
                if (!r.IsSuccessStatusCode) return (true, "", "");
                JObject o = JObject.Parse(await r.Content.ReadAsStringAsync()); string by = (string)o["author_name"] ?? "";
                return (true, (string)o["title"] ?? "", by.EndsWith(" - Topic", StringComparison.Ordinal) ? by[..^8] : by.EndsWith("VEVO", StringComparison.Ordinal) ? by[..^4] : by);
            }
            catch { return (true, "", ""); } // YouTube didn't answer, so the player finds out
        }

        /// <summary>Where the song that's on comes from, for the overlays: "Spotify", "YouTube", "SoundCloud" or "Other".</summary>
        public static RequestPlayerType NowFrom => _on != null ? _kind : Home ?? RequestPlayerType.Other;

        // ----- playing -----

        public static RequestObject Playing => _on;
        public static bool On => _on != null;
        public static bool IsPlaying => _on != null && _playing;
        /// <summary>While this is true the streamer's own player isn't asked what's on.</summary>
        public static bool Holds => _on != null || _busy || DateTime.UtcNow < _quiet;
        private static bool InWindow => _kind is RequestPlayerType.SoundCloud or RequestPlayerType.Video;
        /// <summary>The app a guest plays in when it isn't Streamify itself, by the name Windows' volume mixer has for it.</summary>
        public static string OtherApp => _on == null || InWindow ? null : _kind == RequestPlayerType.Spotify ? "Spotify.exe" : "YouTube Music.exe";
        public static bool Out => _on != null && _out;
        public static int Position => At;

        public static void Start()
        {
            if (_tick != null) return;
            _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) }; _tick.Tick += (_, _) => { try { Tick(); } catch (Exception ex) { Logger.Error(LogSource.Core, "Guests", ex); } }; _tick.Start();
            AppFetchService.PlayerSourceChanged += () => Application.Current?.Dispatcher.BeginInvoke(() => { _mainKey = null; if (_on == null && GlobalObjects.CurrentSong is { } s) s.IsPlaying = false; // that was the other player's song
                if (_on != null && _kind == Home) _ = EndAsync(back: false, done: false); Changed?.Invoke(); });
            _ = ConnectSpotify(); _ = LookForPear();
        }
        public static void Stop() { _tick?.Stop(); _win?.Shut(); _win = null; }

        private static async Task ConnectSpotify() { try { if (WantsSpotify && SpotifyApiHandler.Client == null) { await SpotifyApiHandler.Auth(); Changed?.Invoke(); } } catch (Exception ex) { Logger.Warning(LogSource.Spotify, $"Spotify for guests: {ex.Message}"); } }

        // ----- YouTube Music, in the Pear app -----

        private static bool _pearUp, _pearLooking; private static DateTime _pearAt;
        public static bool PearLinked => !string.IsNullOrWhiteSpace(Settings.PearAccessToken);
        /// <summary>Pear is open and lets Streamify in, so it can play guests.</summary>
        public static bool PearReady => _pearUp && PearLinked;
        public static bool PearUp => _pearUp;
        public static async Task LookForPear()
        {
            if (_pearLooking) return; _pearLooking = true; _pearAt = DateTime.UtcNow; bool was = _pearUp;
            try { using System.Net.Sockets.TcpClient c = new(); await c.ConnectAsync("127.0.0.1", 26538).WaitAsync(TimeSpan.FromMilliseconds(900)); _pearUp = true; } catch { _pearUp = false; }
            _pearLooking = false; if (was != _pearUp) Changed?.Invoke();
        }
        /// <summary>Pear asks the streamer whether Streamify may control it. Null when it's fine.</summary>
        public static async Task<string> LinkPearAsync()
        {
            await LookForPear(); if (!_pearUp) return "Open Pear Desktop and turn on its API Server plugin first.";
            if (PearLinked) return null; (bool ok, string said) = await PearApi.RequestAuthorizationAsync(); Changed?.Invoke(); return ok ? null : said;
        }

        private static async Task<bool> PlayInPearAsync(string id)
        {
            PearResponse now = await PearApi.GetNowPlayingAsync(); int at = PearApi.FindPendingQueueIndex(await PearApi.GetQueueAsync(), id, now?.VideoId);
            if (at < 0 && now?.VideoId != id)
            {
                if (!await PearApi.EnqueueAsync(id, InsertPosition.InsertAfterCurrentVideo)) return false;
                for (int i = 0; i < 12 && at < 0; i++) { await Task.Delay(250); at = PearApi.FindPendingQueueIndex(await PearApi.GetQueueAsync(), id, now?.VideoId); }
            }
            if (at >= 0) await PearApi.SetQueueIndexAsync(at); else if (now?.VideoId == id) await PearApi.SeekTo(0); else await PearApi.Next();
            for (int i = 0; i < 24; i++)
            {
                await Task.Delay(300); now = await PearApi.GetNowPlayingAsync(); if (now?.VideoId != id) continue;
                if (now.IsPaused) await PearApi.Play(); _dur = now.SongDuration * 1000; return true;
            }
            return false;
        }

        private static async Task AskPear(string mine)
        {
            PearResponse p = await PearApi.GetNowPlayingAsync(); if (mine != _ref || _on == null || _busy) return;
            if (p == null) { if (++_failedAsks > 5) { _failedAsks = 0; await LookForPear(); if (!_pearUp) await Settle(() => BadAsync("pear")); } return; } _failedAsks = 0;
            if (p.VideoId != _on.Trackid) { if (DateTime.UtcNow - _began > TimeSpan.FromSeconds(4)) await Settle(async () => { await PearApi.Pause(); await EndAsync(back: true); }); return; }
            int at = p.ElapsedSeconds * 1000; if (p.SongDuration > 0) _dur = p.SongDuration * 1000;
            // Pear counts in whole seconds, so the clock here only moves when the two really disagree
            if (Math.Abs(at - At) > 1500 || _playing == p.IsPaused) { _pos = at; _posAt = DateTime.UtcNow; } _playing = !p.IsPaused;
        }
        private static int _failedAsks;
        private static Task HushAsync() => _kind == RequestPlayerType.Spotify ? SpotifyApiHandler.PlayPause(PlaybackAction.Pause) : _kind == RequestPlayerType.YouTube ? PearApi.Pause() : Task.CompletedTask;

        // ----- turns -----

        private static bool _lastVideo;
        /// <summary>Videos and songs take turns when both are waiting.</summary>
        private static RequestObject Pick(RequestObject song, RequestObject not = null) => Videos.Next(not) is { } v && (!_lastVideo || song == null) ? v : song;
        /// <summary>The streamer pressed Play now on a video.</summary>
        public static void VideoNow() { if (_busy) return; if (_on != null) { _lastVideo = false; _ = SkipAsync(); } else if (CanHost && Videos.Next() is { } v) _ = BeginAsync(v, nearEnd: false, mainPlayed: GlobalObjects.CurrentSong?.IsPlaying == true); }

        // one whose app was closed waits without holding up the others
        private static bool Can(RequestObject r) => string.IsNullOrEmpty(r.PlayerType) || Home?.ToString().Equals(r.PlayerType, StringComparison.OrdinalIgnoreCase) == true || Takes(r.PlayerType);
        private static RequestObject Next() => GlobalObjects.ReqList.FirstOrDefault(r => r.Played == 0 && Can(r) && r != _on && !(_on == null && r.Trackid == GlobalObjects.CurrentSong?.SongId) && r != SoundCloudPlayer.PlayingRequest);

        private static void Tick()
        {
            if (_busy) return;
            if (_on != null) { Watch(); return; }
            if (DateTime.UtcNow < _quiet) return;
            TrackInfo cur = GlobalObjects.CurrentSong; string key = cur?.SongId ?? cur?.Title; bool changed = _mainKey != null && key != _mainKey, radio = Settings.Player == PlayerType.Radio, plays = radio ? RadioPlayer.Wanted : cur?.IsPlaying == true && !Closed(); string was = _mainKey; _mainKey = key;
            if (changed) _lastVideo = false; if (DateTime.UtcNow - _pearAt > TimeSpan.FromSeconds(15) && Current.On && Current.YouTube && Home != RequestPlayerType.YouTube) _ = LookForPear();
            RequestObject next = Pick(Next()); if (next == null) { Seen.Clear(); return; }
            if (!Takes(next.PlayerType)) return;
            // when the music is off, only a request that comes in then starts by itself. One that was waiting stays until the streamer plays again
            if (!plays) { if (cur == null || !Seen.Contains(next)) _ = BeginAsync(next, nearEnd: false, mainPlayed: false); return; }
            if (radio && (RadioPlayer.Data.RequestsNow || RadioPlayer.Song == null)) { _ = BeginAsync(next, nearEnd: false, mainPlayed: true); return; }
            if (Videos.Data.Now && next.PlayerType == nameof(RequestPlayerType.Video)) { _ = BeginAsync(next, nearEnd: false, mainPlayed: true); return; }
            Seen.Add(next);
            int left = cur.DurationTotal - LyricsService.PositionMs(), lead = Settings.Player == PlayerType.SoundCloud ? Math.Max(1500, SoundCloudPlayer.CrossfadeSeconds * 1000 + 900) : Settings.Player == PlayerType.Spotify ? 1800 : 1500;
            if (cur.DurationTotal > 0 && left <= lead + FadeOut) _ = BeginAsync(next, nearEnd: true, mainPlayed: true);
            // the end went by unseen: step in at the start of the next song, unless that one is somebody's request
            else if (changed && was != null && LyricsService.PositionMs() < 9000 && GlobalObjects.ReqList.All(r => r.Trackid != cur.SongId)) _ = BeginAsync(next, nearEnd: false, mainPlayed: true);
        }

        // these only show what's on in their window title, so nothing says when they close
        private static DateTime _looked; private static bool _closed;
        private static bool Closed()
        {
            string p = Settings.Player switch { PlayerType.Vlc => "vlc", PlayerType.FooBar2000 => "foobar2000", PlayerType.Qobuz => "Qobuz", _ => null }; if (p == null) return false;
            if (DateTime.UtcNow - _looked < TimeSpan.FromSeconds(4)) return _closed; _looked = DateTime.UtcNow;
            System.Diagnostics.Process[] all = System.Diagnostics.Process.GetProcessesByName(p); _closed = all.Length == 0; foreach (System.Diagnostics.Process x in all) x.Dispose(); return _closed;
        }

        private static async Task BeginAsync(RequestObject r, bool nearEnd, bool mainPlayed)
        {
            _busy = true;
            try
            {
                if (mainPlayed)
                {
                    MusicGain.FadeTo(0, FadeOut / 1000.0); await Task.Delay(FadeOut + 60);
                    await WebServer.HomePlayerAsync("pause"); await Task.Delay(300); MusicGain.FadeTo(1, 0);
                }
                _nearEnd = nearEnd; _mainPlayed = mainPlayed; await LoadAsync(r);
            }
            catch (Exception ex) { Logger.Error(LogSource.Songrequest, $"Couldn't start {r.Title}", ex); _on = null; if (mainPlayed) await WebServer.HomePlayerAsync("play"); }
            finally { MusicGain.EnsureFadeEnds(); _busy = false; }
        }
        private const int FadeOut = 900; // the song goes quiet before a guest starts, so it isn't cut off

        private static async Task LoadAsync(RequestObject r)
        {
            Enum.TryParse(r.PlayerType, true, out RequestPlayerType t); _lastVideo = t == RequestPlayerType.Video; _on = r; _kind = t; _ref = Guid.NewGuid().ToString("N")[..10]; _playing = _out = _held = false; _pos = _dur = 0; _began = _posAt = _asked = DateTime.UtcNow; Problem = "";
            Logger.Info(LogSource.Songrequest, $"Guest from {t}: {r.Artist} - {r.Title}, for {r.Requester}.");
            if (t == RequestPlayerType.Spotify) { _win?.Run("window.gStop()"); _win?.Place(false); if (!await SpotifyApiHandler.PlayTrack(r.Trackid)) { await BadAsync("spotify"); return; } _playing = true; _dur = Length(r.Length); }
            else if (t == RequestPlayerType.YouTube) { _win?.Run("window.gStop()"); _win?.Place(false); if (!await PlayInPearAsync(r.Trackid)) { await BadAsync("pear"); return; } _playing = true; _pos = 0; _posAt = _began = DateTime.UtcNow; }
            else
            {
                if (_win == null) { _win = new GuestWindow(); _win.Show(); }
                _win.Place(t == RequestPlayerType.Video, $"{r.Title}, for {r.Requester}");
                _win.Run($"window.gVolume({Loud}); window.gLoad({Js(t == RequestPlayerType.Video ? "YouTube" : "SoundCloud")}, {Js(r.Trackid)}, {Js(_ref)})");
            }
            await GlobalObjects.QueueUpdateQueueWindow(); Changed?.Invoke();
        }
        private static int Length(string s) => DurationHelper.ParseDuration(s) is { } t ? (int)t.TotalMilliseconds : 0;
        private static string Js(string s) => JsonConvert.ToString(s ?? "");
        private static int Loud => (int)Math.Round(Current.Volume * _gain);
        private static int At => _pos + (_playing ? (int)(DateTime.UtcNow - _posAt).TotalMilliseconds : 0);

        private static DateTime _told;
        private static void Watch()
        {
            if (InWindow && _dur == 0 && DateTime.UtcNow - _began > TimeSpan.FromSeconds(25)) { _ = Settle(() => BadAsync("error")); return; }
            if (!InWindow)
            {
                bool soon = _dur > 0 && _dur - At < 3500;
                if (_dur > 0 && _playing && _dur - At <= (_kind == RequestPlayerType.YouTube ? 1300 : 900)) { _ = Settle(async () => { await HushAsync(); await EndAsync(back: true); }); return; }
                if (DateTime.UtcNow - _asked > TimeSpan.FromSeconds(soon || _kind == RequestPlayerType.YouTube ? 1 : 5)) { _asked = DateTime.UtcNow; _ = _kind == RequestPlayerType.YouTube ? AskPear(_ref) : AskSpotify(_ref); }
            }
            // the overlays hear about it once it really plays
            if (!_out && !_playing) return; _out = true;
            if (DateTime.UtcNow - _told > TimeSpan.FromSeconds(1)) { _told = DateTime.UtcNow; _ = PublishAsync(); }
        }
        private static async Task Settle(Func<Task> work) { if (_busy) return; _busy = true; try { await work(); } catch (Exception ex) { Logger.Error(LogSource.Songrequest, "Guests", ex); } finally { _busy = false; } }

        private static async Task AskSpotify(string mine)
        {
            CurrentlyPlayingContext p = await SpotifyApiHandler.GetPlayback(); if (mine != _ref || _on == null || _busy || p == null) return;
            // it takes a moment to change over, and after that another song means this one is over
            if (p.Item is FullTrack t && t.Id != _on.Trackid && t.LinkedFrom?.Id != _on.Trackid) { if (DateTime.UtcNow - _began > TimeSpan.FromSeconds(6)) await Settle(async () => { await SpotifyApiHandler.PlayPause(PlaybackAction.Pause); await EndAsync(back: true); }); return; }
            if (p.Item is FullTrack f) _dur = f.DurationMs;
            if (!p.IsPlaying && !_held && p.ProgressMs == 0 && _pos > 5000) { await Settle(() => EndAsync(back: true)); return; } // it ran out by itself
            _pos = p.ProgressMs; _playing = p.IsPlaying; _posAt = DateTime.UtcNow;
        }

        /// <summary>From the player's page.</summary>
        public static void OnMessage(string json)
        {
            try
            {
                JObject m = JObject.Parse(json); if (_on == null || (string)m["ref"] != _ref) return;
                switch ((string)m["type"])
                {
                    case "state":
                        _pos = (int)(m["position"] ?? 0); _playing = (bool)(m["playing"] ?? false); _posAt = DateTime.UtcNow; int d = (int)(m["duration"] ?? 0); if (_playing) _failed = 0;
                        int most = _kind == RequestPlayerType.Video ? Videos.Data.Minutes : Settings.MaxSongLength; if (d > 0 && _dur == 0 && most > 0 && d >= most * 60_000 + 5000 && !string.Equals(_on.Requester, Settings.TwitchUser?.DisplayName, StringComparison.OrdinalIgnoreCase)) { _dur = d; _ = Settle(() => BadAsync("long")); return; }
                        _dur = d; break;
                    case "end": _ = Settle(() => EndAsync(back: true)); break;
                    case "bad": _ = Settle(() => BadAsync((string)m["reason"] ?? "error")); break;
                }
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Guest player: {ex.Message}"); }
        }

        /// <summary>The browser inside gave up. A new one starts with the next guest.</summary>
        public static void OnBroken(string why = "")
        {
            if (why.Length > 0) { Problem = why; Current.SoundCloud = false; Save(); }
            GuestWindow w = _win; _win = null; w?.Shut(); if (_on != null && InWindow) _ = Settle(() => BadAsync("error")); Changed?.Invoke();
        }

        private static async Task BadAsync(string reason)
        {
            RequestObject r = _on; if (r == null) return; _failed++;
            string why = reason switch
            {
                "preview" => "is only a 30-second preview on SoundCloud, so it was skipped", "blocked" => "is blocked in this region, so it was skipped", "missing" => "isn't there anymore, so it was skipped",
                "noembed" => "can't be played outside YouTube, so it was skipped. Another upload might work", "long" => $"is longer than {(_kind == RequestPlayerType.Video ? Videos.Data.Minutes : Settings.MaxSongLength)} minutes, so it was skipped", "spotify" => "couldn't be played, because Spotify isn't open", "pear" => "couldn't be played in YouTube Music, so it was skipped", _ => "couldn't be played, so it was skipped"
            };
            Logger.Warning(LogSource.Songrequest, $"Guest {r.Artist} - {r.Title} didn't play ({reason})."); Problem = $"\"{r.Title}\" {why}.";
            if (Settings.TwitchUser != null && !string.IsNullOrWhiteSpace(r.Requester)) _ = TwitchHandler.SayInChatAsync($"@{r.Requester} \"{r.Title}\" {why}.");
            await EndAsync(back: true);
        }

        /// <summary>The guest is over: the next one if it's their turn, or back to the streamer's player.</summary>
        private static async Task EndAsync(bool back, bool done = true)
        {
            RequestObject r = _on; if (r == null) return;
            _ref = ""; _playing = false; if (InWindow) _win?.Run("window.gStop()");
            if (done) await ForgetAsync(r);
            RequestObject next = back ? Pick(GlobalObjects.ReqList.FirstOrDefault(x => x.Played == 0 && Can(x) && x != r), r) : null;
            if (next != null && Takes(next.PlayerType) && _failed < 4) { await LoadAsync(next); return; }
            _on = null; _failed = 0; _win?.Place(false); _mainKey = null; _quiet = DateTime.UtcNow.AddSeconds(back && _mainPlayed ? 2.5 : 0.5); Changed?.Invoke();
            if (back && (_mainPlayed || next != null)) {
                if (_nearEnd) await WebServer.HomePlayerAsync("next");
                else { MusicGain.FadeTo(0, 0); await Task.Delay(150); await WebServer.HomePlayerAsync("play"); await Task.Delay(300); MusicGain.FadeTo(1, 0.9); }
            }
            else if (GlobalObjects.CurrentSong is { } s) s.IsPlaying = false;
            await GlobalObjects.QueueUpdateQueueWindow();
        }

        private static async Task ForgetAsync(RequestObject r)
        {
            if (r.PlayerType == nameof(RequestPlayerType.Video)) { Videos.Done(r.Trackid); return; }
            r.Played = 1; GlobalObjects.ReqList.Remove(r);
            try { if (r.Queueid > 0) await StreamifyApi.PatchQueueItemAsync(r.Queueid); } catch (Exception ex) { Logger.Warning(LogSource.Songrequest, $"Couldn't clear a finished request: {ex.Message}"); }
        }

        // ----- controls, from any thread -----

        private static Task OnUi(Func<Task> work) { Dispatcher d = Application.Current?.Dispatcher; return d == null || d.CheckAccess() ? work() : d.InvokeAsync(work).Task.Unwrap(); }
        public static async Task<bool> SkipAsync() { if (_on == null) return false; await OnUi(() => Settle(async () => { await HushAsync(); await EndAsync(back: true); })); return true; }
        public static Task PlayAsync(bool play) => OnUi(async () =>
        {
            if (_on == null) return; _held = !play;
            if (InWindow) _win?.Run(play ? "window.g_play()" : "window.g_pause()"); else { _pos = At; _posAt = DateTime.UtcNow; _playing = play; if (_kind == RequestPlayerType.Spotify) await SpotifyApiHandler.PlayPause(play ? PlaybackAction.Play : PlaybackAction.Pause); else if (play) await PearApi.Play(); else await PearApi.Pause(); }
        });
        public static Task RestartAsync() => OnUi(async () => { if (_on == null) return; if (InWindow) _win?.Run("window.g_seek(0)"); else { if (_kind == RequestPlayerType.Spotify) await SpotifyApiHandler.PlayTrack(_on.Trackid); else await PearApi.SeekTo(0); _pos = 0; _posAt = DateTime.UtcNow; } });
        public static Task SetVolumeAsync(int v) => OnUi(async () => { if (_on != null && !InWindow) { if (_kind == RequestPlayerType.Spotify) await SpotifyApiHandler.SetVolume(Math.Clamp(v, 0, 100)); else await PearApi.SetVolumeAsync(Math.Clamp(v, 0, 100)); return; } Current.Volume = Math.Clamp(v, 0, 100); Save(); _win?.Run($"window.gVolume({Loud})"); });
        public static async Task<int> GetVolumeAsync() => _on != null && _kind == RequestPlayerType.YouTube ? Math.Max(0, await PearApi.GetVolumeAsync()) : _on != null && !InWindow ? (await SpotifyApiHandler.GetPlayback())?.Device?.VolumePercent ?? Current.Volume : Current.Volume;
        /// <summary>Turned down for a moment, because somebody talks or it fades.</summary>
        public static void SetGain(double g) => Application.Current?.Dispatcher.BeginInvoke(() => { int was = Loud; _gain = Math.Clamp(g, 0, 1); if (Loud != was) _win?.Run($"window.gVolume({Loud})"); });
        /// <summary>Takes a guest out of the queue. The one that's on gets skipped. False when it isn't a guest.</summary>
        public static async Task<bool> RemoveAsync(RequestObject r)
        {
            if (r == null) return false;
            if (_on != null && (r == _on || r.Trackid == _on.Trackid)) return await SkipAsync();
            if (!Takes(r.PlayerType)) return false;
            await OnUi(async () => { RequestObject own = GlobalObjects.ReqList.FirstOrDefault(x => x == r || x.Trackid == r.Trackid); if (own != null) await ForgetAsync(own); await GlobalObjects.QueueUpdateQueueWindow(); }); return true;
        }

        private static Task PublishAsync()
        {
            if (_on is not { } r) return Task.CompletedTask; int at = Math.Clamp(At, 0, _dur > 0 ? _dur : int.MaxValue);
            return AppFetchService.PublishGuestAsync(new TrackInfo
            {
                Artists = r.Artist ?? "", Title = r.Title ?? "", SongId = r.Trackid, Url = Link(r), Albums = string.IsNullOrEmpty(r.Albumcover) ? [] : [new Image { Url = r.Albumcover, Width = 500, Height = 500 }],
                DurationMs = at, Progress = at, DurationTotal = _dur, DurationPercentage = _dur > 0 ? (int)Math.Clamp(at * 100L / _dur, 0, 100) : 0, IsPlaying = _playing || !_held && DateTime.UtcNow - _began < TimeSpan.FromSeconds(4), FullArtists = [new SimpleArtist { Name = r.Artist ?? "" }]
            }, _kind);
        }
        public static string Link(RequestObject r) => r.Trackid is not { Length: > 0 } id || id.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? r.Trackid ?? "" : string.Equals(r.PlayerType, "Spotify", StringComparison.OrdinalIgnoreCase) ? "https://open.spotify.com/track/" + id : "https://www.youtube.com/watch?v=" + id;

        /// <summary>Puts the guests between the songs the streamer's player shows, in the order they were asked for.</summary>
        public static void Merge()
        {
            List<RequestObject> all = GlobalObjects.ReqList.ToList(); var q = GlobalObjects.QueueTracks;
            int after = q.Count > 0 && (q[0].Played == -1 || _on == null && q[0].Trackid == GlobalObjects.CurrentSong?.SongId) ? 0 : -1;
            if (_on != null)
            {
                foreach (RequestObject x in q.Where(x => x.Trackid == _on.Trackid || x.Played == -1).ToList()) q.Remove(x);
                q.Insert(0, new RequestObject { Queueid = _on.Queueid, Uuid = _on.Uuid, Trackid = _on.Trackid, Artist = _on.Artist, Title = _on.Title, Length = _on.Length, Requester = _on.Requester, FullRequester = _on.FullRequester, Albumcover = _on.Albumcover, PlayerType = _on.PlayerType, Played = -1 }); after = 0;
            }
            foreach (RequestObject r in all)
            {
                if (r == _on || r.Played != 0) continue;
                if (Takes(r.PlayerType)) { if (q.Contains(r)) q.Remove(r); q.Insert(Math.Min(++after, q.Count), r); }
                else { int i = q.IndexOf(q.FirstOrDefault(x => x == r || x.Played == 0 && x.Trackid == r.Trackid)); if (i > after) after = i; }
            }
        }
    }
}
