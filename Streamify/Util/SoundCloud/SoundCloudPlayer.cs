using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Streamify.Models;
using Streamify.Util.Configuration;
using Streamify.Util.Core;
using Streamify.Util.Core.APIs;
using Streamify.Util.General;
using Streamify.Views;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;

namespace Streamify.Util.SoundCloud
{
    /// <summary>One sound the SoundCloud player is on, as its widget reports it.</summary>
    internal sealed class SoundCloudSound
    {
        public long Id { get; init; }
        public string Title { get; init; } = "";
        public string Artist { get; init; } = "";
        public string ArtworkUrl { get; init; }
        public string Url { get; init; }
        public int DurationMs { get; init; }
    }

    /// <summary>What a SoundCloud link turned out to be, from SoundCloud's public oEmbed.</summary>
    internal sealed class SoundCloudLookup
    {
        public string Title { get; init; } = "";
        public string Artist { get; init; } = "";
        public string ArtworkUrl { get; init; }
        /// <summary>The track's stable address (https://api.soundcloud.com/tracks/ID), used as the request's track id.</summary>
        public string TrackUrl { get; init; }
        public bool IsTrack { get; init; }
    }

    /// <summary>
    /// SoundCloud doesn't let apps ask what you're listening to, so Streamify plays SoundCloud itself: its player window runs
    /// SoundCloud's official embedded player, and the widget API tells Streamify the exact song, artist, cover, link and position.
    /// The streamer pastes a playlist, their likes or any track. Viewers request SoundCloud links; a request plays as soon as the
    /// current song ends, and once the requests run out the streamer's own music picks up at the next song.
    /// Call everything here on the UI thread (the window and the request list both live there).
    /// </summary>
    internal static class SoundCloudPlayer
    {
        private sealed class SavedState
        {
            public string BaseUrl { get; set; } = "";
            public int Volume { get; set; } = 80;
        }

        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
        private static Window_SoundCloudPlayer _window;
        private static SavedState _saved;
        private static RequestObject _playingRequest; // the request on air, or null for the streamer's own music
        private static int _resumeIndex = -1;          // where to pick the streamer's playlist back up after requests
        private static int _baseIndex;
        private static int _baseCount;                 // songs in the streamer's link (1 for a single track)
        private static int _seq;                       // bumps on every load, so messages about an older song are ignored
        private static string _lastFinish = "";        // the finish we already acted on (load + sound), so it's never handled twice
        private static bool _advancing;
        private static bool _autoPlayPending;          // a load asked to autoplay and hasn't started yet

        /// <summary>Raised whenever the song on air or the waiting requests change, for the player window's Up next list.</summary>
        public static event Action QueueChanged;
        private static void Notify() { try { QueueChanged?.Invoke(); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"SoundCloud queue view: {ex.Message}"); } }

        public static SoundCloudSound Current { get; private set; }
        public static int PositionMs { get; private set; }
        public static bool IsPlaying { get; private set; }
        public static bool IsReady { get; private set; }
        public static RequestObject PlayingRequest => _playingRequest;

        private static string StatePath => Path.Combine(AppPaths.GetDataDirectory(), "soundcloud.json");

        private static SavedState Saved
        {
            get
            {
                if (_saved != null) return _saved;
                try { _saved = File.Exists(StatePath) ? JsonConvert.DeserializeObject<SavedState>(File.ReadAllText(StatePath)) : null; }
                catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read soundcloud.json: {ex.Message}"); }
                return _saved ??= new SavedState();
            }
        }

        private static void Save()
        {
            try { File.WriteAllText(StatePath, JsonConvert.SerializeObject(Saved, Formatting.Indented)); }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save soundcloud.json: {ex.Message}"); }
        }

        public static string BaseUrl => Saved.BaseUrl;
        public static int Volume => Saved.Volume;

        /// <summary>Opens the player window (or brings it back). Safe to call often.</summary>
        public static void Show()
        {
            if (_window == null)
            {
                _window = new Window_SoundCloudPlayer();
                _window.Closed += (_, _) => OnWindowClosed();
            }
            if (!_window.IsVisible) _window.Show();
            if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
            _window.Activate();
        }

        /// <summary>Starts the player window minimized if it isn't open, so music and requests work without it in the way.</summary>
        public static void EnsureStarted()
        {
            if (_window != null) return;
            _window = new Window_SoundCloudPlayer { WindowState = WindowState.Minimized, ShowActivated = false };
            _window.Closed += (_, _) => OnWindowClosed();
            _window.Show();
        }

        private static void OnWindowClosed()
        {
            _window = null; IsReady = false; IsPlaying = false; Current = null; _autoPlayPending = false;
            Notify();
        }

        public static void Close() => _window?.Close();

        /// <summary>Loads something into the player. Every load gets a new number so late messages about the last song are ignored.</summary>
        private static void LoadInto(string url, bool autoPlay, int skipTo)
        {
            _seq++;
            _autoPlayPending = autoPlay;
            _window?.Load(url, autoPlay, skipTo, _seq);
        }

        /// <summary>The player page finished loading: put the streamer's music back in, paused.</summary>
        public static void OnPageReady()
        {
            if (!string.IsNullOrEmpty(Saved.BaseUrl)) LoadInto(Saved.BaseUrl, autoPlay: false, skipTo: 0);
        }

        // ----- what the streamer plays -----

        /// <summary>The streamer pastes a playlist, likes page or track and presses Play. It becomes their music between requests.</summary>
        public static void PlayBase(string url)
        {
            url = (url ?? "").Trim();
            if (!IsSoundCloudUrl(url)) return;
            Saved.BaseUrl = url; Save();
            _playingRequest = null; _resumeIndex = -1;
            LoadInto(url, autoPlay: true, skipTo: 0);
            Notify();
        }

        public static void SetVolume(int volume)
        {
            Saved.Volume = Math.Max(0, Math.Min(100, volume)); Save();
            _window?.Run($"window.scVolume({Saved.Volume})");
        }

        public static void Play()
        {
            // Nothing loaded yet but requests are waiting: start them
            if (_playingRequest == null && Current == null && NextRequest() != null) { _ = AdvanceAsync(); return; }
            _window?.Run("window.scPlay()");
        }

        public static void Pause() => _window?.Run("window.scPause()");

        /// <summary>Skips the current song: a request moves on to the next request (or back to the streamer's music).</summary>
        public static async Task<bool> SkipAsync()
        {
            if (_window == null || !IsReady) return false;
            if (_playingRequest != null || NextRequest() != null)
            {
                await AdvanceAsync();
                return true;
            }
            _window.Run("window.scNext()");
            return true;
        }

        // ----- for callers off the UI thread (Twitch chat, rewards, the WebSocket API) -----
        private static Task<T> OnUi<T>(Func<Task<T>> work)
        {
            System.Windows.Threading.Dispatcher d = Application.Current?.Dispatcher;
            return d == null || d.CheckAccess() ? work() : d.InvokeAsync(work).Task.Unwrap();
        }

        private static Task OnUi(Action work)
        {
            System.Windows.Threading.Dispatcher d = Application.Current?.Dispatcher;
            if (d == null || d.CheckAccess()) { work(); return Task.CompletedTask; }
            return d.InvokeAsync(work).Task;
        }

        public static Task<bool> SkipFromAnyThreadAsync() => OnUi(SkipAsync);
        public static Task PlayFromAnyThreadAsync() => OnUi(Play);
        public static Task PauseFromAnyThreadAsync() => OnUi(Pause);
        public static Task SetVolumeFromAnyThreadAsync(int volume) => OnUi(() => SetVolume(volume));
        public static Task RequestAddedFromAnyThreadAsync() => OnUi(OnRequestAdded);

        // ----- requests -----

        public static bool IsSoundCloudUrl(string text)
            => Uri.TryCreate((text ?? "").Trim(), UriKind.Absolute, out Uri u)
               && u.Scheme == Uri.UriSchemeHttps
               && (u.Host.Equals("soundcloud.com", StringComparison.OrdinalIgnoreCase)
                   || u.Host.EndsWith(".soundcloud.com", StringComparison.OrdinalIgnoreCase));

        /// <summary>Finds the first SoundCloud link in a chat message, or null.</summary>
        public static string FindUrl(string text)
            => (text ?? "").Split([' ', '\t', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(IsSoundCloudUrl);

        /// <summary>Asks SoundCloud what a link is (title, artist, cover). Null when SoundCloud doesn't know it or it's private.</summary>
        public static async Task<SoundCloudLookup> LookupAsync(string url)
        {
            try
            {
                string json = await Http.GetStringAsync("https://soundcloud.com/oembed?format=json&url=" + Uri.EscapeDataString(url)).ConfigureAwait(false);
                JObject o = JObject.Parse(json);
                string html = (string)o["html"] ?? "";
                // The embed's src carries the canonical api.soundcloud.com address, which also resolves short links
                string src = System.Text.RegularExpressions.Regex.Match(html, "url=([^&\"]+)").Groups[1].Value;
                string canonical = Uri.UnescapeDataString(src);
                bool isTrack = canonical.Contains("/tracks/", StringComparison.OrdinalIgnoreCase) || canonical.Contains(":tracks:", StringComparison.OrdinalIgnoreCase);
                string artist = (string)o["author_name"] ?? "";
                string title = (string)o["title"] ?? "";
                string suffix = " by " + artist;
                if (artist.Length > 0 && title.EndsWith(suffix, StringComparison.Ordinal)) title = title[..^suffix.Length];
                return new SoundCloudLookup { Title = title, Artist = artist, ArtworkUrl = (string)o["thumbnail_url"], TrackUrl = string.IsNullOrEmpty(canonical) ? url : canonical, IsTrack = isTrack };
            }
            catch (Exception ex)
            {
                Logger.Warning(LogSource.Songrequest, $"SoundCloud couldn't look up {url}: {ex.Message}");
                return null;
            }
        }

        private static bool IsSoundCloudRequest(RequestObject r)
            => r != null && string.Equals(r.PlayerType, nameof(Enums.RequestPlayerType.SoundCloud), StringComparison.OrdinalIgnoreCase);

        private static RequestObject NextRequest()
            => GlobalObjects.ReqList.FirstOrDefault(r => IsSoundCloudRequest(r) && r != _playingRequest && r.Played == 0);

        /// <summary>The requests waiting their turn, oldest first (not the one on air).</summary>
        public static List<RequestObject> Waiting()
            => GlobalObjects.ReqList.Where(r => IsSoundCloudRequest(r) && r != _playingRequest && r.Played == 0).ToList();

        /// <summary>Call after a SoundCloud request joins the queue: if nothing is playing, it starts right away.</summary>
        public static void OnRequestAdded()
        {
            EnsureStarted();
            if (IsReady && !IsPlaying && !_autoPlayPending && _playingRequest == null) _ = AdvanceAsync();
            Notify();
        }

        /// <summary>
        /// The streamer adds a track to the queue from the player window. It goes in the same queue as viewer requests
        /// (so it shows on the web queue and overlays too). Returns a message for the streamer when it can't be added.
        /// </summary>
        public static async Task<string> AddToQueueAsync(string url)
        {
            url = (url ?? "").Trim();
            if (!IsSoundCloudUrl(url)) return "That isn't a SoundCloud link. Copy the address of a track from SoundCloud.";
            SoundCloudLookup sc = await LookupAsync(url);
            if (sc == null) return "SoundCloud couldn't find that link. It may be private or removed.";
            if (!sc.IsTrack) return "Only single tracks go in the queue. To play a playlist or your likes, use Play.";

            RequestObject req = new()
            {
                Trackid = sc.TrackUrl,
                PlayerType = nameof(Enums.RequestPlayerType.SoundCloud),
                Artist = sc.Artist,
                Title = sc.Title,
                Length = "",
                Requester = Settings.TwitchUser?.DisplayName ?? "You",
                Played = 0,
                Albumcover = sc.ArtworkUrl,
                StreamId = Settings.StreamId
            };
            await QueueService.AddRequestAsync(JsonConvert.SerializeObject(new { uuid = Settings.Uuid, streamId = Settings.StreamId, queueItem = req }));
            OnRequestAdded();
            return null;
        }

        /// <summary>Takes a request out of the queue. Removing the one on air skips it.</summary>
        public static async Task RemoveAsync(RequestObject req)
        {
            if (req == null) return;
            if (req == _playingRequest) { await AdvanceAsync(); return; }
            await FinishRequestAsync(req);
            Notify();
        }

        /// <summary>Moves on: finishes the request on air (if any), then plays the next request or goes back to the streamer's music.</summary>
        private static async Task AdvanceAsync()
        {
            if (_advancing) return;
            _advancing = true;
            try
            {
                RequestObject done = _playingRequest;
                _playingRequest = null;
                if (done != null) await FinishRequestAsync(done);

                RequestObject next = NextRequest();
                if (next != null)
                {
                    if (done == null && _resumeIndex < 0) _resumeIndex = _baseIndex + 1; // leaving the streamer's playlist: remember the spot
                    _playingRequest = next;
                    Logger.Info(LogSource.Songrequest, $"SoundCloud: playing request {next.Artist} - {next.Title} from {next.Requester}.");
                    LoadInto(next.Trackid, autoPlay: true, skipTo: 0);
                    return;
                }

                if (!string.IsNullOrEmpty(Saved.BaseUrl))
                {
                    int count = _baseCount, at = Math.Max(0, _resumeIndex);
                    _resumeIndex = -1;
                    if (count > 1)
                        LoadInto(Saved.BaseUrl, autoPlay: true, skipTo: at % count); // back to the playlist, wrapping around at the end
                    else
                        LoadInto(Saved.BaseUrl, autoPlay: false, skipTo: 0); // a single track already played: wait instead of repeating it
                }
                else
                {
                    Current = null; IsPlaying = false;
                }
            }
            finally
            {
                _advancing = false;
                Notify();
            }
        }

        private static async Task FinishRequestAsync(RequestObject req)
        {
            try
            {
                req.Played = 1;
                GlobalObjects.ReqList.Remove(req);
                if (req.Queueid > 0) await StreamifyApi.PatchQueueItemAsync(req.Queueid);
                await GlobalObjects.QueueUpdateQueueWindow();
            }
            catch (Exception ex) { Logger.Warning(LogSource.Songrequest, $"Couldn't clear a finished SoundCloud request: {ex.Message}"); }
        }

        // ----- messages from the player page -----

        public static void OnMessage(string json)
        {
            JObject m;
            try { m = JObject.Parse(json); } catch { return; }
            string type = (string)m["type"];
            int seq = (int?)m["seq"] ?? -1;
            if (type is "state" or "finish" or "error" or "ready" && seq != _seq) return; // about something we've already moved past

            switch (type)
            {
                case "ready":
                    IsReady = true;
                    _window?.Run($"window.scVolume({Saved.Volume})");
                    // Idle with requests waiting (the app just started, or the streamer's music was paused): start them
                    if (!_autoPlayPending && !IsPlaying && _playingRequest == null && NextRequest() != null) _ = AdvanceAsync();
                    break;

                case "state":
                {
                    bool wasPlaying = IsPlaying;
                    IsPlaying = (bool?)m["playing"] ?? false;
                    if (IsPlaying) _autoPlayPending = false;
                    PositionMs = (int?)m["position"] ?? 0;
                    if (_playingRequest == null)
                    {
                        _baseIndex = (int?)m["index"] ?? _baseIndex;
                        _baseCount = (int?)m["count"] ?? _baseCount;
                    }
                    JToken s = m["sound"];
                    long oldId = Current?.Id ?? 0;
                    Current = s is JObject so ? new SoundCloudSound
                    {
                        Id = (long?)so["id"] ?? 0,
                        Title = (string)so["title"] ?? "",
                        Artist = (string)so["user"] ?? "",
                        ArtworkUrl = BigArtwork((string)so["artwork"]),
                        Url = (string)so["url"],
                        DurationMs = (int?)so["duration"] ?? 0
                    } : null;
                    if (wasPlaying != IsPlaying || oldId != (Current?.Id ?? 0)) Notify();
                    break;
                }

                case "finish":
                {
                    // The page sends this when SoundCloud says the song ended, and again from its own end-of-song check. Act once.
                    string key = $"{seq}:{(string)m["id"]}";
                    if (key == _lastFinish) break;
                    _lastFinish = key;
                    IsPlaying = false;
                    _autoPlayPending = false;
                    // Between songs is when requests get their turn (or a finished request hands back to the streamer's music)
                    if (_playingRequest != null || NextRequest() != null) _ = AdvanceAsync();
                    else Notify();
                    break;
                }

                case "error":
                    Logger.Warning(LogSource.Core, $"SoundCloud player: {(string)m["message"]}");
                    _autoPlayPending = false;
                    if (_playingRequest != null) _ = AdvanceAsync(); // a request that won't play (removed, private) shouldn't block the queue
                    break;
            }
        }

        /// <summary>SoundCloud's artwork links come in a small size; the 500×500 one is at the same address.</summary>
        private static string BigArtwork(string url)
            => string.IsNullOrEmpty(url) ? null : url.Replace("-large.", "-t500x500.").Replace("-badge.", "-t500x500.");
    }
}
