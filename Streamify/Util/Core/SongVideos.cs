using Streamify.Models;
using Streamify.Models.Pear;
using Streamify.Models.Spotify;
using Streamify.Util.Core.Pear;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Streamify.Util.Core
{
    /// <summary>
    /// Finds the music video of the song that's on, for the Video screen. YouTube Music mostly plays the version with only a cover, and its
    /// search says which results are the official video. Works for every player as long as Pear is open.
    /// </summary>
    internal static class SongVideos
    {
        private static readonly Dictionary<string, string> Found = []; private static readonly Dictionary<string, string> Said = []; private static string _looking = "";
        /// <summary>What it's doing, for the Videos page.</summary>
        public static string Status { get; private set; } = "";

        /// <summary>The video to show for this song. Null while it's looking, empty when there isn't one. On the UI thread.</summary>
        public static string For(TrackInfo s, bool fromYouTube)
        {
            string key = Key(s.SongId, s.Artists, s.Title); if (Found.TryGetValue(key, out string id)) { if (Said.Remove(key, out string was)) Status = was; return id; }
            if (_looking == key) return null; _looking = key; _ = Look(key, s, fromYouTube, quiet: false); return null;
        }
        private static string Key(string id, string artists, string title) => (string.IsNullOrEmpty(id) ? $"{artists}|{title}" : id) + (Videos.Data.Best ? "|b" : ""); private static bool _early;
        /// <summary>Looks for the video of a song that's coming up.</summary>
        public static void Ready(RequestObject r)
        {
            string key = Key(r.Trackid, r.Artist, r.Title); if (_early || Found.ContainsKey(key) || _looking == key || r.PlayerType == "Video" || DateTime.UtcNow < _rest) return; _early = true;
            TrackInfo s = new() { SongId = r.Trackid, Artists = r.Artist, Title = r.Title, DurationTotal = (int)(DurationHelper.ParseDuration(r.Length ?? "")?.TotalMilliseconds ?? 0) };
            _ = Early(); async Task Early() { try { await Look(key, s, r.Trackid is { Length: 11 }, quiet: true); } finally { _early = false; _rest = DateTime.UtcNow.AddSeconds(5); } }
        }
        private static DateTime _rest;

        private static async Task Look(string key, TrackInfo s, bool fromYouTube, bool quiet)
        {
            string id = "", own = fromYouTube && s.SongId is { Length: 11 } ? s.SongId : ""; bool answered = true;
            try
            {
                if (!quiet) Status = "Looking for the video…"; PearResponse now = own.Length > 0 ? await PearApi.GetNowPlayingAsync() : null;
                if (now?.VideoId == own && own.Length > 0 && (now.MediaType ?? "").Contains("VIDEO", StringComparison.OrdinalIgnoreCase)) id = own; // it already is one
                string words = QueueRules.Search(s.Artists, s.Title); int sec = s.DurationTotal > 0 ? s.DurationTotal / 1000 : 0;
                foreach (string q in new[] { words + " official video", words })
                {
                    if (id.Length > 0) break;
                    foreach (PearSearch v in VideoMatch.Pick(await PearApi.SearchAllAsync(q), s.Artists ?? "", s.Title ?? "", sec, Videos.Data.Best).Take(3)) if ((await Guests.VideoAsync(v.VideoId)).Ok) { id = v.VideoId; break; }
                }
            }
            catch (Exception ex) { Logger.Debug(LogSource.Core, $"Song video: {ex.Message}"); answered = false; }
            string said = id.Length > 0 ? "Its video is on the Video screen." : !answered && own.Length == 0 ? "Open Pear and Streamify can find the videos for these songs too." : "This song has no video that may be shown outside YouTube.";
            if (quiet) Said[key] = said; else Status = said;
            if (id.Length == 0) id = own; // its cover, which is still something to look at
            if (!answered && quiet) return;
            if (!answered) { await Task.Delay(15_000); if (_looking == key) _looking = ""; if (id.Length == 0) return; }
            if (Found.Count > 300) Found.Clear(); Found[key] = id; Logger.Info(LogSource.Core, $"Song video for {s.Artists} - {s.Title}: {(id.Length > 0 ? id : "none")}");
        }
    }
}
