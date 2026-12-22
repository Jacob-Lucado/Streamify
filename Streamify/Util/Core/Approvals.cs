using Newtonsoft.Json;
using SpotifyAPI.Web;
using Streamify.Util.Core.Twitch;
using Streamify.Util.General;
using Streamify.Util.SoundCloud;
using Streamify.Util.Spotify;
using Streamify.Views.WPFUI;
using Streamify.Util.Core.APIs;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace Streamify.Util.Core
{
    /// <summary>What's needed to pick a waiting request up again after Streamify was closed. Kept in waiting.json.</summary>
    public sealed class HeldRequest
    {
        public Enums.PlayerType Player { get; set; }
        public bool Web { get; set; }
        /// <summary>What the viewer sent, to run the request again.</summary>
        public string Input { get; set; } = "";
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public string Length { get; set; } = "";
        public string Cover { get; set; }
        public string TrackId { get; set; } = "";
        public string Requester { get; set; } = "";
        public TwitchRequestUser User { get; set; }
        public Enums.SongRequestSource Source { get; set; }
        public RewardInfo Reward { get; set; }
        public List<int> Levels { get; set; }
    }

    /// <summary>A song request that's waiting for the streamer to say yes.</summary>
    public sealed class WaitingRequest
    {
        public string Title { get; init; } = "";
        public string Artist { get; init; } = "";
        public string Length { get; init; } = "";
        public string Cover { get; init; }
        public string Requester { get; init; } = "";
        /// <summary>The player's own id for the song, so nobody can ask for the same one twice.</summary>
        public string TrackId { get; init; } = "";
        internal HeldRequest Held { get; init; }
        internal Func<Task> OnApprove { get; init; }
        internal Func<Task> OnDecline { get; init; }
        public string Under => string.Join(", ", new[] { Artist, Length }.Where(s => !string.IsNullOrWhiteSpace(s)));
        public string By => $"from {Requester}";
    }

    /// <summary>
    /// "Approve requests first": every request passes the usual checks (blocked songs, length, limits), then waits here until
    /// the streamer lets it in. A declined channel point request always gets its points back.
    /// </summary>
    internal static class Approvals
    {
        private const int PerViewer = 3, Most = 100;

        /// <summary>Oldest first. Only touched on the UI thread.</summary>
        public static ObservableCollection<WaitingRequest> Waiting { get; } = [];

        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "waiting.json");

        private static void Save()
        {
            try
            {
                List<HeldRequest> all = Waiting.Select(w => w.Held).Where(h => h != null).ToList();
                if (all.Count == 0) File.Delete(FilePath); else File.WriteAllText(FilePath, JsonConvert.SerializeObject(all, Formatting.Indented));
            }
            catch (Exception ex) { Logger.Warning(LogSource.Songrequest, $"Couldn't save the waiting requests: {ex.Message}"); }
        }

        /// <summary>Brings back what was waiting when Streamify was closed. Call once at startup, on the UI thread.</summary>
        public static void Restore()
        {
            try
            {
                if (File.Exists(FilePath))
                    foreach (HeldRequest h in JsonConvert.DeserializeObject<List<HeldRequest>>(File.ReadAllText(FilePath)) ?? [])
                        if (h != null) Waiting.Add(From(h));
            }
            catch (Exception ex) { Logger.Warning(LogSource.Songrequest, $"Couldn't read the waiting requests: {ex.Message}"); }
            Waiting.CollectionChanged += (_, _) => Save();
        }

        internal static WaitingRequest From(HeldRequest h) => new()
        {
            Title = h.Title ?? "", Artist = h.Artist ?? "", Length = h.Length ?? "", Cover = h.Cover, TrackId = h.TrackId ?? "", Requester = h.Requester ?? "", Held = h,
            OnApprove = h.Web ? () => WebServer.AddFromWebRequestAsync(h.Input, h.Requester, approved: true) : () => TwitchHandler.ApproveHeldAsync(h),
            OnDecline = h.Web ? null : () => TwitchHandler.DeclineHeldAsync(h)
        };

        /// <summary>Why this one can't be approved right now, or null when it can.</summary>
        private static string Blocked(WaitingRequest r)
        {
            HeldRequest h = r.Held;
            if (h == null) return null;
            if (h.Player != Configuration.Settings.Player && !Guests.Takes(h.Player switch { Enums.PlayerType.Pear => Enums.RequestPlayerType.YouTube, Enums.PlayerType.SoundCloud => Enums.RequestPlayerType.SoundCloud, _ => Enums.RequestPlayerType.Spotify })) return $"{r.Title} was requested for {Name(h.Player)}. Switch back to that on Home to add it, or decline it.";
            return !h.Web && TwitchHandler.TwitchApi == null ? "Streamify isn't connected to Twitch yet. Try again in a moment." : null;
        }

        private static string Name(Enums.PlayerType p) => p switch { Enums.PlayerType.Pear => "YouTube Music", _ => p.ToString() };

        /// <summary>Something the streamer should read, like why a request couldn't be added.</summary>
        public static event Action<string> Said;

        public static bool On => MusicTools.Current.ApproveFirst;

        /// <summary>Whether this viewer's request has to wait. The streamer's own never do.</summary>
        public static bool Needed(bool isBroadcaster, IEnumerable<int> levels)
        {
            if (!On || isBroadcaster) return false;
            if (!MusicTools.Current.ApproveTrustMods || levels == null) return true;
            return !levels.Any(l => l is (int)Enums.TwitchUserLevels.Moderator or (int)Enums.TwitchUserLevels.Vip or (int)Enums.TwitchUserLevels.Broadcaster);
        }

        /// <summary>Puts a request on hold. Returns why it can't wait, or null when it's waiting.</summary>
        public static Task<string> HoldAsync(WaitingRequest r) => OnUi(() =>
        {
            if (Waiting.Any(w => w.TrackId.Length > 0 && w.TrackId == r.TrackId)) return "that song is already waiting for approval.";
            if (Waiting.Count(w => string.Equals(w.Requester, r.Requester, StringComparison.OrdinalIgnoreCase)) >= PerViewer) return $"you already have {PerViewer} requests waiting for approval.";
            if (Waiting.Count >= Most) return "too many requests are waiting right now. Try again in a bit.";
            Waiting.Add(r);
            if (MusicTools.Current.PopRequests) PopUpWindow.Show($"{r.Requester} wants to hear", r.Title, r.Artist, r.Cover);
            return null;
        });

        public static async Task ApproveAsync(WaitingRequest r)
        {
            if (r == null) return;
            if (Blocked(r) is { } why) { Said?.Invoke(why); return; }
            if (!Waiting.Remove(r)) return;
            Said?.Invoke("");
            try { await Task.Run(r.OnApprove); }
            catch (Exception ex) { Logger.Error(LogSource.Songrequest, $"Couldn't add the approved request {r.Title}", ex); }
        }

        public static async Task DeclineAsync(WaitingRequest r)
        {
            if (r == null || !Waiting.Remove(r)) return;
            try { if (r.OnDecline != null) await Task.Run(r.OnDecline); }
            catch (Exception ex) { Logger.Error(LogSource.Songrequest, $"Couldn't finish declining {r.Title}", ex); }
        }

        public static async Task ApproveAllAsync() { foreach (WaitingRequest r in Waiting.ToList()) await ApproveAsync(r); }
        public static async Task DeclineAllAsync() { foreach (WaitingRequest r in Waiting.ToList()) await DeclineAsync(r); }

        /// <summary>A request from the web request page. The answer is shown to the viewer there.</summary>
        public static async Task<string> HoldWebAsync(string track, string requester)
        {
            string title = track, artist = "", cover = null, id = track; Enums.PlayerType from = Guests.Route(track);
            try
            {
                switch (from)
                {
                    case Enums.PlayerType.SoundCloud:
                        string url = SoundCloudPlayer.FindUrl(track);
                        SoundCloudLookup sc = url == null ? null : await SoundCloudPlayer.LookupAsync(url);
                        if (sc is not { IsTrack: true }) return "Send a link to a SoundCloud track.";
                        title = sc.Title; artist = sc.Artist; cover = sc.ArtworkUrl; id = sc.TrackUrl;
                        break;
                    case Enums.PlayerType.Spotify:
                        FullTrack t = await SpotifyApiHandler.GetTrack(await TwitchHandler.GetTrackIdFromInput(track));
                        if (t == null) return "Spotify didn't find that song.";
                        title = t.Name; artist = string.Join(", ", t.Artists.Take(4).Select(a => a.Name)); cover = t.Album?.Images?.FirstOrDefault()?.Url; id = t.Id;
                        break;
                    case Enums.PlayerType.Pear when TwitchHandler.ExtractYouTubeVideoIdFromText(track) is { Length: > 0 } v:
                        id = v; cover = $"https://i.ytimg.com/vi/{v}/hqdefault.jpg"; if (await StreamifyApi.GetYoutubeData(v) is { } yt) { title = yt.Title; artist = yt.Artists?.FirstOrDefault() ?? ""; }
                        break;
                }
            }
            catch (Exception ex) { Logger.Warning(LogSource.Songrequest, $"Looking up a web request: {ex.Message}"); }
            string no = await HoldAsync(From(new HeldRequest { Player = from, Web = true, Input = track, Title = title, Artist = artist, Cover = cover, TrackId = id, Requester = requester }));
            return no == null ? "Sent. It gets added as soon as the streamer says yes." : char.ToUpperInvariant(no[0]) + no[1..];
        }

        private static Task<T> OnUi<T>(Func<T> work)
        {
            System.Windows.Threading.Dispatcher d = Application.Current?.Dispatcher;
            return d == null || d.CheckAccess() ? Task.FromResult(work()) : d.InvokeAsync(work).Task;
        }
    }
}
