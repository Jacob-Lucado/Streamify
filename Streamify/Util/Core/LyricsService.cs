using Newtonsoft.Json.Linq;
using Streamify.Models.Spotify;
using Streamify.Util.Configuration;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;

namespace Streamify.Util.Core
{
    /// <summary>
    /// Synced lyrics for the song that's on, for the Home page and the mini player. The same lyrics the stream overlays show,
    /// so Streamify has to be signed in. Everything here runs on the UI thread.
    /// </summary>
    internal static class LyricsService
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
        private static string _key = "";
        private static bool _loading;
        private static int _tries;
        private static DateTime _retryAt = DateTime.MinValue;
        private static List<(int At, string Text)> _lines = [];
        private static bool _instrumental;

        // the position between two reports from the player, so lines change on time
        private static string _posKey = "";
        private static int _posMs, _lastMs = int.MinValue;
        private static bool _posPlaying;
        private static DateTime _posAt;

        public static int PositionMs()
        {
            TrackInfo s = GlobalObjects.CurrentSong;
            if (s == null) return 0;
            string key = s.SongId ?? s.Title ?? "";
            if (key != _posKey || s.Progress != _lastMs || s.IsPlaying != _posPlaying) { _posKey = key; _posMs = _lastMs = s.Progress; _posPlaying = s.IsPlaying; _posAt = DateTime.UtcNow; }
            return _posMs + (_posPlaying ? (int)(DateTime.UtcNow - _posAt).TotalMilliseconds : 0);
        }

        /// <summary>The line being sung with the ones around it. Note is set instead when there's nothing to show, and says why.</summary>
        public static (string Before, string Now, string Next, string Note) Current()
        {
            TrackInfo s = GlobalObjects.CurrentSong;
            if (string.IsNullOrEmpty(s?.Title)) return ("", "", "", "Play something and the lyrics show up here.");
            if (string.IsNullOrEmpty(StreamifyLogin.OverlayId)) return ("", "", "", "Sign in to Streamify to see synced lyrics.");
            if (Settings.Player == Enums.PlayerType.Radio && !Guests.On)
            {
                if (RadioPlayer.Song == null) return ("", "", "", "This station isn't saying what's on right now.");
                if (RadioPlayer.MidSong) return ("", "", "", "You tuned in partway through this song. Lyrics start with the next one.");
            }
            string key = $"{s.SongId}|{s.Title}";
            if (key != _key) { _key = key; _lines = []; _instrumental = false; _tries = 0; _retryAt = DateTime.UtcNow.AddSeconds(1.5); } // the site has to hear about the new song first
            if (_lines.Count == 0 && !_instrumental && !_loading && _tries < 3 && DateTime.UtcNow >= _retryAt) _ = LoadAsync(key);
            if (_instrumental) return ("", "", "", "Instrumental. Just vibe.");
            if (_lines.Count == 0) return ("", "", "", _tries >= 3 ? "No synced lyrics for this one." : "Looking for the lyrics…");
            int at = PositionMs(), i = -1;
            while (i + 1 < _lines.Count && _lines[i + 1].At <= at) i++;
            string L(int n) => n >= 0 && n < _lines.Count ? (string.IsNullOrWhiteSpace(_lines[n].Text) ? "♪" : _lines[n].Text) : "";
            return (L(i - 1), i < 0 ? "♪" : L(i), L(i + 1), null);
        }

        /// <summary>Every line with its time, once Current has found them.</summary>
        public static List<(int At, string Text)> Timed() => _key == $"{GlobalObjects.CurrentSong?.SongId}|{GlobalObjects.CurrentSong?.Title}" ? _lines : [];

        private static async Task LoadAsync(string key)
        {
            _loading = true;
            try
            {
                string json = await Http.GetStringAsync($"https://steamvaluechecker.com/streamify/lyrics?sid={Uri.EscapeDataString(StreamifyLogin.OverlayId)}");
                if (key != _key) return;
                JObject d = JObject.Parse(json);
                // the answer is for whatever song the site has; if it hasn't caught up with this one yet, ask again
                string id = (string)d["id"] ?? "", title = GlobalObjects.CurrentSong?.Title ?? "";
                if (id.Length > 0 && title.Length > 0 && !id.StartsWith(title, StringComparison.OrdinalIgnoreCase)) return;
                _instrumental = (bool?)d["instrumental"] ?? false;
                List<(int, string)> lines = [];
                if (d["lines"] is JArray rows) foreach (JToken row in rows) if (row is JArray { Count: > 1 } r) lines.Add((r[0].Value<int>(), r[1].Value<string>() ?? ""));
                _lines = lines;
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Lyrics: {ex.Message}"); }
            finally { _loading = false; if (key == _key) { _tries++; _retryAt = DateTime.UtcNow.AddSeconds(3); } }
        }
    }
}
