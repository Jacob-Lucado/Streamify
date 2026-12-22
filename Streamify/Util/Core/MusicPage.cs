using Newtonsoft.Json;
using Streamify.Models;
using Streamify.Util.Core.APIs;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;

namespace Streamify.Util.Core
{
    /// <summary>
    /// What viewers see on the streamer's request page: the queue as it really plays, and the streamer's own songs to pick from. It's only
    /// sent while the page is switched on. Votes and bets from the page come back here and count like a message in chat.
    /// </summary>
    internal static class MusicPage
    {
        private static string _queue = "-", _songs = "-"; private static bool? _lookup; private static DateTime _again, _songsAt; private static bool _busy;

        /// <summary>Whether the page is on. Null until the site has answered.</summary>
        public static bool? On { get; private set; }
        public static string Link { get; private set; } = "";
        public static event Action Changed;
        public static void Heard(bool on, string path)
        {
            string link = path is { Length: > 1 } && path[0] == '/' ? "https://steamvaluechecker.com" + path : ""; if (on == On && link == Link) return; On = on; Link = link; Changed?.Invoke();
        }
        public static async Task<bool> OpenAsync(bool on)
        {
            if (await StreamifyApi.OpenPageAsync(on) == null) return false; _again = default; _queue = "-"; _songs = "-"; _songsAt = default; On = on; Changed?.Invoke(); return true;
        }

        public static async Task ShareAsync()
        {
            if (_busy || DateTime.UtcNow < _again) return; _busy = true;
            try
            {
                var q = GlobalObjects.QueueTracks.Where(r => r is { Played: not -1, Title.Length: > 0 }).Take(20).Select(r => new { t = r.Title, a = r.Artist, c = r.Albumcover, r = r.Requester is "Spotify" or "spotify" or "YouTube" or "youtube" or "Skipping..." ? "" : r.Requester, l = r.Length ?? "" }).ToList();
                string queue = JsonConvert.SerializeObject(q), songs = _songs; bool lookup = Links.CanLookUp; object list = null;
                if (DateTime.UtcNow - _songsAt > TimeSpan.FromMinutes(3))
                {
                    _songsAt = DateTime.UtcNow; List<FoundSong> own = await SongLibrary.ShareableAsync(600); songs = $"{own.Count}|{string.Concat(own.Take(5).Select(s => s.Url))}|{own.LastOrDefault()?.Url}";
                    if (songs != _songs) list = own.Select(s => new { t = s.Title, a = s.Artist, c = s.Cover, u = s.Url }).ToList();
                }
                // an unchanged queue is still sent now and then, because the site lets go of an old one
                if (queue == _queue && list == null && lookup == _lookup && DateTime.UtcNow - _sent < TimeSpan.FromMinutes(5)) return;
                string answer = await StreamifyApi.PostPageAsync(JsonConvert.SerializeObject(new { queue = q, songs = list, lookup }, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore }));
                if (answer == null) { _again = DateTime.UtcNow.AddSeconds(20); if (list != null) _songsAt = default; return; }
                _queue = queue; _songs = songs; _lookup = lookup; _sent = DateTime.UtcNow;
            }
            catch (Exception ex) { Logger.Warning(LogSource.Api, $"Request page: {ex.Message}"); _again = DateTime.UtcNow.AddSeconds(30); }
            finally { _busy = false; }
        }
        private static DateTime _sent;

        /// <summary>Buttons viewers pressed on the page.</summary>
        public static void Taps(JsonElement list)
        {
            foreach (JsonElement t in list.EnumerateArray())
            {
                string who = t.TryGetProperty("who", out JsonElement w) ? w.GetString() ?? "" : "", say = t.TryGetProperty("say", out JsonElement s) ? s.GetString() ?? "" : ""; if (who.Length == 0 || say.Length == 0) continue;
                // only the games. These viewers aren't counted as regulars, because they may be in chat under another name
                if (say == "hit") { Boss.OnChat(who, "hit"); continue; }
                NextVote.OnChat(who, say); Cup.OnChat(who, say); Aux.OnChat(who, say, false, false); Karaoke.OnChat(who, say); HitOrMiss.OnChat(who, say, false); Bingo.OnChat(who, say, false);
            }
        }
    }
}
