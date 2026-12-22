using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Streamify.Models;
using Streamify.Util.Configuration;
using Streamify.Util.Core;
using Streamify.Util.Core.APIs;
using Streamify.Util.Core.Twitch;
using Streamify.Util.General;
using Streamify.Views;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Streamify.Views.WPFUI;
using Streamify.Views.WPFUI.Controls;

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

    /// <summary>A playlist the streamer saved: a SoundCloud playlist, someone's likes, or a profile's tracks.</summary>
    internal sealed class SavedPlaylist
    {
        public string Name { get; set; } = "";
        /// <summary>What the player loads (for likes, SoundCloud's favorites address for that account).</summary>
        public string Url { get; set; } = "";
        /// <summary>The link the streamer gave us, shown in the address box.</summary>
        public string Link { get; set; } = "";
        public override string ToString() => Name;
    }

    /// <summary>
    /// SoundCloud doesn't let apps ask what you're listening to, so Streamify plays SoundCloud itself, in its player window,
    /// with SoundCloud's official embedded player. The page runs three players:
    ///   "base"       the streamer's own music (a playlist, their likes or a track). Loaded once and never reloaded, so it
    ///                always picks up on the right song after requests, however long the playlist.
    ///   "r0", "r1"   take turns holding song requests. The next request is loaded (paused) while the current song plays,
    ///                so it starts the moment that song ends, with an optional crossfade. Loading early also shows whether
    ///                SoundCloud will really play it: preview-only (Go+) and blocked tracks are skipped before their turn.
    /// This class decides what plays next; the page does it. Call everything here on the UI thread.
    /// </summary>
    internal static class SoundCloudPlayer
    {
        private sealed class SavedState
        {
            public string BaseUrl { get; set; } = "";
            public int Volume { get; set; } = 80;
            public int BaseIndex { get; set; }
            public int CrossfadeSeconds { get; set; }
            public bool Shuffle { get; set; }
            public string BaseLink { get; set; } = "";
            public List<SavedPlaylist> Playlists { get; set; } = [];
        }

        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
        private static readonly string[] RequestSlots = ["r0", "r1"];
        private static SoundCloudView _view;
        private static SavedState _saved;

        // Which request each request player holds, and whether it's loaded and fine to play
        private static readonly Dictionary<string, RequestObject> SlotRequest = new();
        private static readonly Dictionary<string, string> SlotRef = new();
        private static readonly Dictionary<string, bool> SlotReady = new();
        private static readonly Dictionary<string, string> EndHandled = new(); // slot -> sound id we already moved on from
        private static RequestObject _playingRequest; // the request on air, or null for the streamer's own music
        private static string _active;                // the player that has the speakers: "base", "r0", "r1" or null
        private static bool _baseLoaded;
        private static bool _baseDone;                // the streamer's music is a single track that has finished
        private static int _baseCount;
        private static bool _advancing;
        private static bool _spotRead; private static (long Id, int Ms) _spot; private static DateTime _spotSavedAt; // where the song was when Streamify closed
        private static bool _startupLoad;             // the music loaded paused at startup (not a Play press)
        private static DateTime _indexSavedAt = DateTime.MinValue;

        /// <summary>Raised whenever the song on air or the waiting requests change, for the player window.</summary>
        public static event Action QueueChanged;
        private static void Notify() { try { QueueChanged?.Invoke(); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"SoundCloud queue view: {ex.Message}"); } }

        public static SoundCloudSound Current { get; private set; }
        public static int PositionMs { get; private set; }
        public static bool IsPlaying { get; private set; }
        public static bool IsReady { get; private set; }
        public static RequestObject PlayingRequest => _playingRequest;
        public static bool OnBaseMusic => _active == "base";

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
        public static string BaseLink => string.IsNullOrEmpty(Saved.BaseLink) ? Saved.BaseUrl : Saved.BaseLink;
        public static IReadOnlyList<SavedPlaylist> Playlists => Saved.Playlists ??= [];
        public static int Volume => Saved.Volume;
        public static int CrossfadeSeconds => Saved.CrossfadeSeconds;
        public static bool Shuffle => Saved.Shuffle;

        private static void Run(string script) => _view?.Run(script);
        private static string Js(string s) => JsonConvert.ToString(s ?? "");

        // The player is one control that never stops while SoundCloud is the source. It sits in the SoundCloud page while that's
        // open, in its own window if it's popped out, and otherwise in a tiny window off the edge of the screen. It can't just be
        // hidden: Edge treats a hidden page as a background tab and may hold back the next song.
        private static Window _shelf;
        private static Window_SoundCloudPlayer _popped;
        public static event Action PlaceChanged;
        public static bool IsPoppedOut => _popped != null;

        /// <summary>Starts the player out of sight if it isn't running, so music and requests work without opening its page.</summary>
        public static void EnsureStarted()
        {
            if (_view != null) return;
            _shelf = new Window { Title = "Streamify SoundCloud player", Width = 420, Height = 320, Left = -20000, Top = -20000, WindowStartupLocation = WindowStartupLocation.Manual, WindowStyle = WindowStyle.ToolWindow, ShowInTaskbar = false, ShowActivated = false, Focusable = false, Content = new Border() };
            _shelf.Show();
            _view = new SoundCloudView();
            Put((Border)_shelf.Content);
        }

        private static void Put(Border slot)
        {
            if (_view == null || slot == null || ReferenceEquals(slot.Child, _view)) return;
            if (_view.Parent is Border old) old.Child = null;
            slot.Child = _view;
        }

        /// <summary>The SoundCloud page asking for the player while it's on screen.</summary>
        public static void Borrow(Border slot)
        {
            EnsureStarted();
            if (_popped == null) Put(slot);
        }

        /// <summary>The page is going away: the player goes back out of sight and keeps playing.</summary>
        public static void Release(Border slot)
        {
            if (_view != null && ReferenceEquals(slot?.Child, _view)) Put(_shelf?.Content as Border);
        }

        public static void PopOut()
        {
            EnsureStarted();
            if (_popped != null) { _popped.Activate(); return; }
            _popped = new Window_SoundCloudPlayer();
            _popped.Closing += (_, _) => { Put(_shelf?.Content as Border); _popped = null; PlaceChanged?.Invoke(); };
            _popped.Show();
            Put(_popped.Slot);
            PlaceChanged?.Invoke();
        }

        public static void PopIn() => _popped?.Close();

        /// <summary>Opens the SoundCloud page in Streamify.</summary>
        public static void Show()
        {
            EnsureStarted();
            if (_popped != null) { _popped.Activate(); return; }
            (Application.Current?.MainWindow as ShellWindow)?.NavigateToSoundCloud();
        }

        /// <summary>Stops SoundCloud for good, when the streamer switches to another source.</summary>
        public static void Close()
        {
            if (_view == null) return;
            SoundCloudView view = _view;
            Window_SoundCloudPlayer popped = _popped; popped?.Close();
            _view = null; IsReady = false; IsPlaying = false; Current = null; _active = null; _baseLoaded = false;
            SlotRequest.Clear(); SlotRef.Clear(); SlotReady.Clear(); EndHandled.Clear();
            _playingRequest = null; // it stays in the queue and plays again next time
            if (view.Parent is Border slot) slot.Child = null;
            view.Shutdown();
            _shelf?.Close(); _shelf = null;
            Notify();
            PlaceChanged?.Invoke();
        }

        /// <summary>The player page finished loading: settings in, then the streamer's music, paused on the song they were on.</summary>
        public static void OnPageReady()
        {
            SlotRequest.Clear(); SlotRef.Clear(); SlotReady.Clear(); EndHandled.Clear(); _active = null; _baseLoaded = false;
            Run($"window.scVolume({Loudness}); window.scFade({Saved.CrossfadeSeconds * 1000}); window.scShuffle({(Saved.Shuffle ? "true" : "false")})");
            _startupLoad = true;
            if (!_spotRead) { _spotRead = true; string[] at = Session.Get("soundcloud.spot").Split('|'); if (at.Length == 2 && long.TryParse(at[0], out long id) && int.TryParse(at[1], out int ms)) _spot = (id, ms); }
            if (!string.IsNullOrEmpty(Saved.BaseUrl)) Run($"window.scBase({Js(Saved.BaseUrl)}, false, {Math.Max(0, Saved.BaseIndex)})");
            else IsReady = true;
            EnsurePreload();
        }

        // ----- what the streamer plays -----

        /// <summary>
        /// Works out what to play for what the streamer typed: a profile (soundcloud.com/name, or just the name) or a likes page
        /// becomes that account's likes; a playlist, album or track is used as it is. Returns null with a message when it can't.
        /// </summary>
        public static async Task<(SavedPlaylist List, string Error)> ResolveAsync(string input)
        {
            string text = (input ?? "").Trim();
            if (System.Text.RegularExpressions.Regex.IsMatch(text, "^@?[A-Za-z0-9_-]{2,40}$")) text = "https://soundcloud.com/" + text.TrimStart('@');
            if (!text.StartsWith("http", StringComparison.OrdinalIgnoreCase) && text.Contains("soundcloud.com", StringComparison.OrdinalIgnoreCase)) text = "https://" + text;
            if (!IsSoundCloudUrl(text)) return (null, "That isn't a SoundCloud link or profile. Paste a playlist, a profile (soundcloud.com/name) or a track.");
            Uri u = new(text);
            string[] parts = u.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            bool shortLink = u.Host.StartsWith("on.", StringComparison.OrdinalIgnoreCase);
            bool likes = !shortLink && parts.Length >= 1 && (parts.Length == 1 || parts[1].Equals("likes", StringComparison.OrdinalIgnoreCase));
            if (likes)
            {
                string user = parts[0];
                string profile = "https://soundcloud.com/" + user;
                try
                {
                    string json = await Http.GetStringAsync("https://soundcloud.com/oembed?format=json&url=" + Uri.EscapeDataString(profile));
                    JObject o = JObject.Parse(json);
                    string src = Uri.UnescapeDataString(System.Text.RegularExpressions.Regex.Match((string)o["html"] ?? "", "url=([^&\"]+)").Groups[1].Value);
                    string id = System.Text.RegularExpressions.Regex.Match(src, "users(?:/|%2F|:)(\\d+)").Groups[1].Value;
                    string name = (string)o["author_name"] ?? (string)o["title"] ?? user;
                    return (new SavedPlaylist { Name = $"{name}'s likes", Url = id.Length > 0 ? $"https://api.soundcloud.com/users/{id}/favorites" : profile + "/likes", Link = profile + "/likes" }, null);
                }
                catch (Exception ex)
                {
                    Logger.Warning(LogSource.Core, $"SoundCloud couldn't find the profile {user}: {ex.Message}");
                    return (null, "SoundCloud couldn't find that profile. Check the name, or paste the address from SoundCloud.");
                }
            }
            SoundCloudLookup sc = await LookupAsync(text);
            if (sc == null) return (null, "SoundCloud couldn't find that link. It may be private or removed.");
            string title = string.IsNullOrWhiteSpace(sc.Title) ? "SoundCloud" : sc.Title;
            return (new SavedPlaylist { Name = sc.IsTrack ? $"{title} (track)" : (string.IsNullOrWhiteSpace(sc.Artist) ? title : $"{title} · {sc.Artist}"), Url = text, Link = text }, null);
        }

        /// <summary>Saves a playlist (or someone's likes) to the streamer's list. Returns a message when it can't, or null.</summary>
        public static async Task<(SavedPlaylist List, string Error)> SavePlaylistAsync(string input)
        {
            (SavedPlaylist list, string error) = await ResolveAsync(input);
            if (list == null) return (null, error);
            Saved.Playlists ??= [];
            SavedPlaylist same = Saved.Playlists.FirstOrDefault(p => string.Equals(p.Url, list.Url, StringComparison.OrdinalIgnoreCase));
            if (same != null) return (same, null);
            if (Saved.Playlists.Count >= 50) return (null, "That's 50 saved playlists. Remove one first.");
            Saved.Playlists.Add(list); Save();
            Notify();
            return (list, null);
        }

        public static void RemovePlaylist(SavedPlaylist list)
        {
            if (list == null || Saved.Playlists == null) return;
            Saved.Playlists.RemoveAll(p => string.Equals(p.Url, list.Url, StringComparison.OrdinalIgnoreCase));
            Save(); Notify();
        }

        /// <summary>Plays what the streamer typed (a profile plays its likes) as their music between requests.</summary>
        public static async Task<string> PlayLinkAsync(string input)
        {
            (SavedPlaylist list, string error) = await ResolveAsync(input);
            if (list == null) return error;
            PlayBase(list.Url, list.Link);
            return null;
        }

        /// <summary>The streamer pastes a playlist, likes page or track and presses Play. It becomes their music between requests.</summary>
        public static void PlayBase(string url, string link = null)
        {
            url = (url ?? "").Trim();
            if (!IsSoundCloudUrl(url)) return;
            Saved.BaseUrl = url; Saved.BaseLink = link ?? url; Saved.BaseIndex = 0; Save();
            _playingRequest = null; _baseDone = false; _active = "base"; _startupLoad = false;
            Run($"window.scBase({Js(url)}, true, 0)");
            EnsurePreload();
            Notify();
        }

        // turned down for a moment (talking, a fade), without changing the volume the streamer picked
        private static double _gain = 1;
        private static int Loudness => (int)Math.Round(Saved.Volume * _gain);
        public static void SetGainFromAnyThread(double gain) => Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            int before = Loudness; _gain = Math.Clamp(gain, 0, 1);
            if (Loudness != before) Run($"window.scVolume({Loudness})");
        });

        public static void SetVolume(int volume)
        {
            Saved.Volume = Math.Max(0, Math.Min(100, volume)); Save();
            Run($"window.scVolume({Loudness})");
        }

        public static void SetCrossfade(int seconds)
        {
            Saved.CrossfadeSeconds = Math.Max(0, Math.Min(12, seconds)); Save();
            Run($"window.scFade({Saved.CrossfadeSeconds * 1000})");
        }

        public static void SetShuffle(bool on)
        {
            Saved.Shuffle = on; Save();
            Run($"window.scShuffle({(on ? "true" : "false")})");
            Notify();
        }

        public static void Play()
        {
            // Nothing on yet but requests are waiting: start them
            if (_playingRequest == null && (_active == null || _baseDone) && NextRequest() != null) { _ = AdvanceAsync(advanceBase: false); return; }
            if (_baseDone && _playingRequest == null) { _baseDone = false; Run("window.scBaseNext()"); return; }
            Run("window.scPlay()");
        }

        public static void Pause() => Run("window.scPause()");

        /// <summary>Back a song in the streamer's music (or to the start of the song when it's a few seconds in).</summary>
        public static void Previous()
        {
            if (_playingRequest != null) { Run("window.scSeek(0)"); return; }
            _baseDone = false;
            Run("window.scBasePrev()");
        }

        public static void Seek(int ms) => Run($"window.scSeek({Math.Max(0, ms)})");

        /// <summary>Skips the current song: a request moves on to the next request (or back to the streamer's music).</summary>
        public static async Task<bool> SkipAsync()
        {
            if (_view == null || !IsReady) return false;
            if (_playingRequest != null || NextRequest() != null)
            {
                await AdvanceAsync(advanceBase: true);
                return true;
            }
            _baseDone = false;
            Run("window.scBaseNext()");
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
        public static Task PreviousFromAnyThreadAsync() => OnUi(Previous);
        public static Task SetVolumeFromAnyThreadAsync(int volume) => OnUi(() => SetVolume(volume));
        public static Task RemoveFromAnyThreadAsync(RequestObject r) => OnUi(async () => { await RemoveAsync(r); return true; });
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

        private static string SlotOf(RequestObject r) => r == null ? null : SlotRequest.FirstOrDefault(kv => kv.Value == r).Key;

        /// <summary>A request player that isn't the one on air.</summary>
        private static string FreeSlot()
        {
            string playing = SlotOf(_playingRequest);
            return RequestSlots.FirstOrDefault(s => s != playing && s != _active) ?? RequestSlots.First(s => s != playing);
        }

        private static string Bind(string slot, RequestObject r)
        {
            string id = Guid.NewGuid().ToString("N")[..12];
            SlotRequest[slot] = r; SlotRef[slot] = id; SlotReady[slot] = false; EndHandled.Remove(slot);
            return id;
        }

        /// <summary>Gets the next waiting request loaded (paused) in a free request player, so it can start without a gap.</summary>
        private static void EnsurePreload()
        {
            if (_view == null) return;
            RequestObject next = NextRequest();
            if (next == null || SlotOf(next) != null) return;
            string slot = FreeSlot();
            string id = Bind(slot, next);
            Run($"window.scPreload({Js(slot)}, {Js(next.Trackid)}, {Js(id)})");
        }

        /// <summary>Call after a SoundCloud request joins the queue: it gets loaded early, and starts right away if nothing is playing.</summary>
        public static void OnRequestAdded()
        {
            EnsureStarted();
            EnsurePreload();
            if (IsReady && !Guests.Holds && _playingRequest == null && (!IsPlaying || _baseDone)) _ = AdvanceAsync(advanceBase: false);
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

        /// <summary>The queue changed order. A request that was loaded early and isn't next any more gives its player back.</summary>
        public static void Reordered()
        {
            if (_view == null) return; RequestObject next = NextRequest();
            foreach (string slot in SlotRequest.Where(kv => kv.Value != next && kv.Value != _playingRequest).Select(kv => kv.Key).ToList()) { SlotRequest.Remove(slot); SlotRef.Remove(slot); SlotReady.Remove(slot); }
            EnsurePreload(); Notify();
        }

        /// <summary>Moves a waiting request to the front, so it plays after the song that's on.</summary>
        public static async Task PlayNextAsync(RequestObject req)
        {
            int from = GlobalObjects.ReqList.IndexOf(req);
            RequestObject first = NextRequest();
            if (from < 0 || first == null || first == req || req == _playingRequest) return;
            GlobalObjects.ReqList.Move(from, GlobalObjects.ReqList.IndexOf(first));
            // the one that was loaded early gives its player to this one
            string slot = SlotOf(first);
            if (slot != null) { SlotRequest.Remove(slot); SlotRef.Remove(slot); SlotReady.Remove(slot); }
            EnsurePreload();
            await GlobalObjects.QueueUpdateQueueWindow();
            Notify();
        }

        /// <summary>Takes a request out of the queue. Removing the one on air skips it.</summary>
        public static async Task RemoveAsync(RequestObject req)
        {
            if (req == null) return;
            if (req == _playingRequest) { await AdvanceAsync(advanceBase: false); return; }
            string slot = SlotOf(req);
            if (slot != null) { SlotRequest.Remove(slot); SlotRef.Remove(slot); SlotReady.Remove(slot); }
            await FinishRequestAsync(req);
            EnsurePreload();
            Notify();
        }

        /// <summary>
        /// Moves on: finishes the request on air (if any), then plays the next request, or goes back to the streamer's music.
        /// advanceBase: when leaving the streamer's music for a request, skip past the song it was on (it had ended, or was skipped).
        /// </summary>
        private static async Task AdvanceAsync(bool advanceBase)
        {
            if (_advancing) return;
            _advancing = true;
            try
            {
                RequestObject done = _playingRequest;
                _playingRequest = null;
                if (done != null)
                {
                    string old = SlotOf(done);
                    if (old != null) { SlotRequest.Remove(old); SlotRef.Remove(old); SlotReady.Remove(old); }
                    await FinishRequestAsync(done);
                }

                RequestObject next = NextRequest();
                if (next != null)
                {
                    _playingRequest = next;
                    string slot = SlotOf(next);
                    Logger.Info(LogSource.Songrequest, $"SoundCloud: playing request {next.Artist} - {next.Title} from {next.Requester}.");
                    if (slot != null && SlotReady.TryGetValue(slot, out bool ready) && ready)
                        Run($"window.scSwitch({Js(slot)}, {(advanceBase ? "true" : "false")})");
                    else
                    {
                        slot ??= FreeSlot();
                        string id = slot == SlotOf(next) ? SlotRef[slot] : Bind(slot, next);
                        Run($"window.scLoadAndPlay({Js(slot)}, {Js(next.Trackid)}, {Js(id)})");
                    }
                    _active = slot;
                    EnsurePreload(); // the one after it, into the other request player
                    return;
                }

                // No more requests: back to the streamer's music (it moves on to its next song if it was cut at a song end)
                if (_baseLoaded && !_baseDone) { Run("window.scSwitch(\"base\", false)"); _active = "base"; }
                else if (done != null) { Run("window.scPause()"); Current = null; IsPlaying = false; }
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

        /// <summary>A request SoundCloud won't play properly: take it out and tell chat why.</summary>
        private static async Task DropBadRequestAsync(string slot, RequestObject req, string reason)
        {
            SlotRequest.Remove(slot); SlotRef.Remove(slot); SlotReady.Remove(slot);
            string why = reason switch
            {
                "preview" => "is only a 30-second preview on SoundCloud (a Go+ track), so it was skipped",
                "blocked" => "is blocked on SoundCloud in this region, so it was skipped",
                "missing" => "couldn't be found on SoundCloud anymore, so it was skipped",
                _ => "couldn't be played on SoundCloud, so it was skipped"
            };
            Logger.Info(LogSource.Songrequest, $"SoundCloud: dropping request {req.Artist} - {req.Title} ({reason}).");
            bool wasOnAir = req == _playingRequest;
            if (!wasOnAir) await FinishRequestAsync(req);
            try { if (!string.IsNullOrWhiteSpace(req.Requester) && Settings.TwitchUser != null) await TwitchHandler.SayInChatAsync($"@{req.Requester} \"{req.Title}\" {why}."); }
            catch (Exception ex) { Logger.Warning(LogSource.Songrequest, $"Couldn't tell chat about a skipped request: {ex.Message}"); }
            if (wasOnAir) await AdvanceAsync(advanceBase: false);
            else EnsurePreload();
            Notify();
        }

        private static RequestObject RequestFor(string slot, string reff)
            => slot != null && SlotRef.TryGetValue(slot, out string id) && id == reff && SlotRequest.TryGetValue(slot, out RequestObject r) ? r : null;

        // ----- messages from the player page -----

        public static void OnMessage(string json)
        {
            JObject m;
            try { m = JObject.Parse(json); } catch { return; }
            string type = (string)m["type"], slot = (string)m["slot"], reff = (string)m["ref"] ?? "";
            bool isBase = slot == "base";
            RequestObject req = isBase ? null : RequestFor(slot, reff);
            if (!isBase && slot != null && req == null && type != "state") return; // about a request we've already moved past

            switch (type)
            {
                case "library": SongLibrary.Learn(m["sounds"] as JArray); break;

                case "loaded":
                {
                    bool ok = (bool?)m["ok"] ?? false;
                    if (isBase)
                    {
                        _baseLoaded = true; IsReady = true; _baseDone = false;
                        _active ??= "base";
                        // Idle with requests waiting (the app just started): start them
                        if (_startupLoad && _playingRequest == null && !IsPlaying && NextRequest() != null) _ = AdvanceAsync(advanceBase: false);
                        _startupLoad = false;
                        break;
                    }
                    if (!ok) { _ = DropBadRequestAsync(slot, req, (string)m["reason"] ?? ""); break; }
                    SlotReady[slot] = true;
                    break;
                }

                case "state":
                {
                    if (slot != _active && !(isBase && _active == null)) break;
                    bool wasPlaying = IsPlaying;
                    IsPlaying = (bool?)m["playing"] ?? false;
                    PositionMs = (int?)m["position"] ?? 0;
                    if (isBase)
                    {
                        _baseCount = (int?)m["count"] ?? _baseCount;
                        int index = (int?)m["index"] ?? 0;
                        if (index != Saved.BaseIndex && (DateTime.UtcNow - _indexSavedAt).TotalSeconds > 5) { Saved.BaseIndex = index; _indexSavedAt = DateTime.UtcNow; Save(); }
                        if (IsPlaying) _baseDone = false;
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
                    if (isBase && IsPlaying && Current != null)
                    {
                        if (_spot.Id != 0)
                        {
                            // the first Play after opening carries on where the song was
                            (long Id, int Ms) spot = _spot; _spot = default;
                            if (spot.Id == Current.Id && spot.Ms > 8000 && PositionMs < 8000 && spot.Ms < Current.DurationMs - 10_000) { Seek(spot.Ms); PositionMs = spot.Ms; }
                        }
                        else if ((DateTime.UtcNow - _spotSavedAt).TotalSeconds > 5) { _spotSavedAt = DateTime.UtcNow; Session.Set("soundcloud.spot", $"{Current.Id}|{PositionMs}"); }
                    }
                    if (wasPlaying != IsPlaying || oldId != (Current?.Id ?? 0)) Notify();
                    break;
                }

                case "ending":
                {
                    // A song is about to end (early by the crossfade length). This is when requests get their turn.
                    string id = (string)m["id"] ?? "";
                    if (EndHandled.TryGetValue(slot, out string seen) && seen == id) break;
                    EndHandled[slot] = id;
                    if (!isBase) { if (req == _playingRequest) _ = AdvanceAsync(advanceBase: false); break; }
                    if (_playingRequest == null && NextRequest() != null) _ = AdvanceAsync(advanceBase: true);
                    else if (Saved.Shuffle && _baseCount > 1) Run("window.scBaseNext()");
                    // otherwise the playlist simply carries on to its next song
                    break;
                }

                case "finish":
                {
                    string id = (string)m["id"] ?? "";
                    int index = (int?)m["index"] ?? 0, count = (int?)m["count"] ?? 0;
                    bool handled = EndHandled.TryGetValue(slot, out string seen) && seen == id;
                    EndHandled[slot] = id;
                    if (!isBase) { if (req == _playingRequest && !handled) _ = AdvanceAsync(advanceBase: false); break; }
                    if (_active != "base") break;
                    if (_playingRequest == null && NextRequest() != null) { if (!handled) _ = AdvanceAsync(advanceBase: false); break; } // the playlist already moved on by itself
                    if (count > 1 && index >= count - 1) Run("window.scBaseLoop()"); // end of the playlist: start it over
                    else if (count <= 1) { _baseDone = true; IsPlaying = false; Notify(); } // a single track: wait instead of repeating it
                    break;
                }

                case "error":
                    Logger.Warning(LogSource.Core, $"SoundCloud player ({slot}): {(string)m["message"]}");
                    if (req != null) _ = DropBadRequestAsync(slot, req, "error");
                    break;
            }
        }

        /// <summary>SoundCloud's artwork links come in a small size; the 500×500 one is at the same address.</summary>
        private static string BigArtwork(string url)
            => string.IsNullOrEmpty(url) ? null : url.Replace("-large.", "-t500x500.").Replace("-badge.", "-t500x500.");
    }
}
