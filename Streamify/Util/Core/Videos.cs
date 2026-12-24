using Newtonsoft.Json;
using Streamify.Models;
using Streamify.Util.Configuration;
using Streamify.Util.Core.Actions;
using Streamify.Util.Core.APIs;
using Streamify.Util.Core.Twitch;
using Streamify.Util.General;
using Streamify.Views.WPFUI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace Streamify.Util.Core
{
    internal sealed class VideoRequest { public string Id { get; set; } = ""; public string Title { get; set; } = ""; public string By { get; set; } = ""; public string For { get; set; } = ""; public string Length { get; set; } = ""; public bool Ok { get; set; } [JsonIgnore] public string Cover => $"https://i.ytimg.com/vi/{Id}/hqdefault.jpg"; }
    internal sealed class VideosFile
    {
        public bool On { get; set; } public string Command { get; set; } = "!video"; /// <summary>"everyone", "subs" (and VIPs) or "mods".</summary>
        public string Who { get; set; } = "everyone";
        public int Minutes { get; set; } = 6; public int PerViewer { get; set; } = 1;
        /// <summary>Nothing goes on screen before the streamer said yes.</summary>
        public bool Ask { get; set; } = true;
        /// <summary>Right away instead of after the song.</summary>
        public bool Now { get; set; }
        /// <summary>Shows the music video of every song on the overlay while it plays, without its sound.</summary>
        /// <summary>How many viewers have to ask to skip a video before it goes. 0 is only mods.</summary>
        public int Votes { get; set; } = 5;
        public bool Songs { get; set; } = true;
        /// <summary>The real music video even when it's cut differently from the song. Otherwise one that lines up goes first.</summary>
        public bool Best { get; set; }
        /// <summary>How far each video was moved by hand, in milliseconds.</summary>
        public Dictionary<string, int> Moved { get; set; } = [];
        public List<VideoRequest> Waiting { get; set; } = [];
    }

    /// <summary>Videos viewers want to see, apart from the music queue. They play in the guest player, and the Video screen overlay puts them on stream. Kept in videos.json. On the UI thread.</summary>
    internal static class Videos
    {
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "videos.json");
        private static VideosFile _d; private static readonly Dictionary<string, DateTime> Told = new(StringComparer.OrdinalIgnoreCase);
        private static DateTime _sent; private static string _was = "";
        public static event Action Changed;
        public static VideosFile Data
        {
            get
            {
                if (_d != null) return _d;
                try { if (File.Exists(FilePath)) _d = JsonConvert.DeserializeObject<VideosFile>(File.ReadAllText(FilePath)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read videos.json: {ex.Message}"); }
                _d ??= new VideosFile(); _d.Waiting ??= []; _d.Moved ??= []; return _d;
            }
        }
        public static void Save()
        {
            try { File.WriteAllText(FilePath + ".tmp", JsonConvert.SerializeObject(Data, Formatting.Indented)); File.Move(FilePath + ".tmp", FilePath, true); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save videos.json: {ex.Message}"); }
            Changed?.Invoke();
        }

        /// <summary>The next one that may play, dressed up as a request for the guest player.</summary>
        public static RequestObject Next(RequestObject not = null) => Data.Waiting.FirstOrDefault(v => v.Ok && v.Id != not?.Trackid) is { } v ? new RequestObject { Trackid = v.Id, Title = v.Title, Artist = v.By, Requester = v.For, Length = v.Length, Albumcover = v.Cover, PlayerType = nameof(Enums.RequestPlayerType.Video) } : null;
        public static void Done(string id) { if (Data.Waiting.RemoveAll(v => v.Id == id) > 0) Save(); }
        public static void Allow(VideoRequest v) { v.Ok = true; Save(); }
        public static void First(VideoRequest v) { v.Ok = true; Data.Waiting.Remove(v); Data.Waiting.Insert(0, v); Save(); Guests.VideoNow(); }

        /// <summary>Adds one, and says how that went. The streamer's own don't have to wait for a yes.</summary>
        public static async Task<(bool Added, string Said)> AddAsync(string user, string text, bool own)
        {
            string id = TwitchHandler.ExtractYouTubeVideoIdFromText(text ?? ""); if (string.IsNullOrEmpty(id)) return (false, "send a YouTube link.");
            if (Data.Waiting.Any(v => v.Id == id) || Guests.Playing?.Trackid == id) return (false, "that video is already waiting.");
            if (!own && Data.Waiting.Count(v => v.For.Equals(user, StringComparison.OrdinalIgnoreCase)) >= Data.PerViewer) return (false, "your last video hasn't played yet.");
            if (Data.Waiting.Count >= 50) return (false, "too many videos are waiting right now.");
            if (Settings.SongBlacklist?.Any(s => s.Id == id) == true) return (false, "that video is blocked on this channel.");
            (bool plays, string title, string by) = await Guests.VideoAsync(id); if (!plays) return (false, "that video can't be shown outside YouTube, or it's private.");
            string length = "";
            try { if (await StreamifyApi.GetYoutubeData(id) is { } d) { length = d.Duration ?? ""; if (title.Length == 0) title = d.Title ?? ""; if (by.Length == 0) by = d.Artists?.FirstOrDefault() ?? ""; } } catch (Exception ex) { Logger.Debug(LogSource.Core, $"Video length: {ex.Message}"); }
            // without a length here, the player checks it when it opens
            if (!own && DurationHelper.ParseDuration(length) is { } t && t.TotalMinutes > Data.Minutes) return (false, $"that one's too long. Videos can be up to {Data.Minutes} minutes.");
            VideoRequest n = new() { Id = id, Title = title.Length > 0 ? title : "YouTube video", By = by, For = user, Length = length, Ok = own || !Data.Ask };
            Data.Waiting.Add(n); Save(); ActionEngine.AddFeed("📺", $"{user} wants to show {n.Title}", n.Ok ? "" : "waiting for your yes");
            if (!n.Ok && MusicTools.Current.PopRequests) PopUpWindow.Show($"{user} wants to show a video", n.Title, n.By, n.Cover);
            return (true, n.Ok ? $"\"{n.Title}\" is coming up." : $"got it! \"{n.Title}\" plays once it's approved.");
        }

        private static async System.Threading.Tasks.Task SkipAsync() { try { await Guests.SkipAsync(); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Skipping the video: {ex.Message}"); } }

        public static async void OnChat(string user, string message, bool sub, bool vip, bool staff)
        {
            string c = Data.Command.Trim(); if (!Data.On || c.Length < 2 || !message.StartsWith(c, StringComparison.OrdinalIgnoreCase) || message.Length > c.Length && message[c.Length] != ' ') return;
            string rest = message[c.Length..].Trim();
            // viewers vote a video away with the same words a mod uses
            if (!staff && rest.Equals("skip", StringComparison.OrdinalIgnoreCase))
            {
                if (Data.Votes <= 0 || Guests.Playing is not { PlayerType: nameof(Enums.RequestPlayerType.Video) } on) return; if (_voteFor != on.Trackid) { _voteFor = on.Trackid; Away.Clear(); }
                if (!Away.Add(user)) return; _sent = DateTime.UtcNow; Stage.Soon(); if (Away.Count < Data.Votes) return;
                Away.Clear(); _ = TwitchHandler.SayInChatAsync("Chat has spoken. Next!"); await SkipAsync(); return;
            }
            if (staff && rest.Equals("skip", StringComparison.OrdinalIgnoreCase)) { if (Guests.Playing?.PlayerType == nameof(Enums.RequestPlayerType.Video)) await SkipAsync(); return; }
            if (!(staff || Data.Who == "everyone" || Data.Who == "subs" && (sub || vip)) || Settings.UserBlacklist?.Any(b => string.Equals(b.Username, user, StringComparison.OrdinalIgnoreCase)) == true) return;
            if (!staff && Told.TryGetValue(user, out DateTime at) && DateTime.UtcNow - at < TimeSpan.FromSeconds(6)) return; Told[user] = DateTime.UtcNow;
            try { (_, string said) = rest.Length == 0 ? (false, $"type {c} and a YouTube link.") : await AddAsync(user, rest, user.Equals(Settings.TwitchUser?.DisplayName, StringComparison.OrdinalIgnoreCase)); _ = TwitchHandler.SayInChatAsync($"@{user} {said}"); }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Video request: {ex.Message}"); }
        }

        // ----- the overlay -----

        /// <summary>What the Video screen shows: a video that was asked for, or the video of the song that's on.</summary>
        private static readonly SongClock Clock = new(); private static long Unix => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        /// <summary>The song video that's on the screen, or empty.</summary>
        public static string SongOn { get; private set; } = "";
        /// <summary>Moves the song video that's on a bit, and remembers it for the next time.</summary>
        public static void Move(int ms) { if (SongOn.Length == 0) return; int n = Math.Clamp(Data.Moved.GetValueOrDefault(SongOn) + ms, -600_000, 600_000); if (n == 0) Data.Moved.Remove(SongOn); else Data.Moved[SongOn] = n; Save(); _sent = DateTime.UtcNow; Stage.Soon(); }
        private static void Follow()
        {
            if (GlobalObjects.CurrentSong is not { } s) return; Clock.Read(s.SongId ?? s.Title, s.Progress, s.ProgressAt, s.IsPlaying);
            // the next one's video is ready before its song starts
            if (Data.Songs && GlobalObjects.QueueTracks.FirstOrDefault(q => q.Played == 0 && q.Trackid != s.SongId && !string.IsNullOrEmpty(q.Title)) is { } n) SongVideos.Ready(n);
        }
        private static readonly HashSet<string> Away = new(StringComparer.OrdinalIgnoreCase); private static string _voteFor = "";
        public static object State()
        {
            if (Guests.Playing is { } r && r.PlayerType == nameof(Enums.RequestPlayerType.Video)) return Guests.Out ? new { id = r.Trackid, at = Guests.Position, t = Unix, playing = Guests.IsPlaying, title = r.Title, who = r.Requester, song = false, votes = _voteFor == r.Trackid ? Away.Count : 0, need = Data.On && _voteFor == r.Trackid && Away.Count > 0 ? Data.Votes : 0 } : null;
            // the song that's on, with the name of whoever asked for it
            if (Data.Songs && !NameTune.On && GlobalObjects.CurrentSong is { Title.Length: > 0 } s && SongVideos.For(s, Guests.NowFrom == Enums.RequestPlayerType.YouTube) is { Length: 11 } v)
                return new { id = v, at = (int)Math.Max(0, Clock.Now(DateTime.UtcNow) + Data.Moved.GetValueOrDefault(v)), t = Unix, playing = s.IsPlaying, title = string.IsNullOrWhiteSpace(s.Artists) || s.Title.Contains(s.Artists, StringComparison.OrdinalIgnoreCase) ? s.Title : $"{s.Artists} - {s.Title}", who = Guests.Playing?.Requester ?? GlobalObjects.ReqList.FirstOrDefault(x => x.Trackid == s.SongId)?.Requester ?? "", song = true };
            return null;
        }
        /// <summary>Tells the overlay when something changed, and where the video is every few seconds so they stay together.</summary>
        public static void Tick() { if (_fast != null) return; _fast = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) }; _fast.Tick += (_, _) => Look(); _fast.Start(); }
        private static System.Windows.Threading.DispatcherTimer _fast;
        private static void Look()
        {
            Follow(); dynamic o = State(); SongOn = o != null && o.song ? o.id : ""; string now = o == null ? "" : $"{o.id}|{o.playing}"; bool jump = Clock.Seen() && SongOn.Length > 0;
            if (now == _was && !jump && (now.Length == 0 || DateTime.UtcNow - _sent < TimeSpan.FromSeconds(10))) return;
            _was = now; _sent = DateTime.UtcNow; Stage.Soon();
        }
    }
}
