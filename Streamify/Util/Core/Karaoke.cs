using Streamify.Models;
using Streamify.Models.Spotify;
using Streamify.Util.Core.Actions;
using Streamify.Util.Core.Twitch;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;

namespace Streamify.Util.Core
{
    /// <summary>
    /// Karaoke night: the lyrics go up big, and every line the streamer sings counts. It measures when they sing, not the notes. Only how
    /// loud the microphone is gets looked at, and nothing is recorded. On the UI thread.
    /// </summary>
    internal static class Karaoke
    {
        private static DispatcherTimer _t; private static string _key = "", _title = "", _artist = "", _said = "", _word = "", _id = ""; private static List<(int At, string Text)> _lines = [];
        private static int _i = -1, _n, _loud, _hits, _sung, _streak, _best, _stars; private static double _points; private static DateTime _until; private static readonly HashSet<string> Claps = new(StringComparer.OrdinalIgnoreCase); private static int _posted = -2; private static bool _whole;
        private const int Ahead = 350; // the overlay is a moment behind
        public static bool On => _t != null;
        public static string Said => _said;
        private static void Tell() { Stage.Soon(); Crowd.Tell(); }

        public static bool Start()
        {
            if (On) return false; if (NameTune.On) { _said = "Name that tune is on. End it first."; Crowd.Tell(); return false; }
            MusicTools.Mic.Sing(true); _key = ""; _id = Guid.NewGuid().ToString("N")[..12]; _t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) }; _t.Tick += (_, _) => Tick(); _t.Start();
            _ = TwitchHandler.SayInChatAsync("🎤 Karaoke time! Type clap when it's good."); ActionEngine.AddFeed("🎤", "Karaoke started"); Tell(); return true;
        }
        public static void Stop() { if (!On) return; _t.Stop(); _t = null; MusicTools.Mic.Sing(false); _said = ""; _stars = 0; _lines = []; Tell(); }

        public static void OnChat(string user, string message) { if (!On || _stars > 0 || _sung == 0) return; string m = message.Trim(); if ((m.Equals("clap", StringComparison.OrdinalIgnoreCase) || m.StartsWith("👏", StringComparison.Ordinal)) && Claps.Add(user)) Tell(); }

        private static void Tick()
        {
            TrackInfo s = GlobalObjects.CurrentSong; string key = s?.Title is { Length: > 0 } ? $"{s.SongId}|{s.Title}" : "";
            if (_stars > 0 && DateTime.UtcNow > _until) { _stars = 0; Tell(); }
            if (key != _key) { if (_key.Length > 0) Finish(); _key = key; _title = s?.Title ?? ""; _artist = s?.Artists ?? ""; _lines = []; _i = -1; _posted = -2; _n = _loud = _hits = _sung = _streak = _best = 0; _points = 0; _word = ""; Claps.Clear(); _whole = LyricsService.PositionMs() < 15_000; }
            if (key.Length == 0) { _said = "Play a song to sing to."; return; }
            if (_lines.Count == 0)
            {
                (_, _, _, string note) = LyricsService.Current(); _lines = LyricsService.Timed().Where(l => !string.IsNullOrWhiteSpace(l.Text) && l.Text.Trim() != "♪").ToList();
                if (_lines.Count == 0) { string was = _said; _said = note ?? "Looking for the lyrics…"; if (was != _said) Tell(); return; }
                _said = $"Singing {_title}."; Tell();
            }
            int at = LyricsService.PositionMs(); if (!PlayerControls.LooksPlaying) return;
            int now = _i; while (now + 1 < _lines.Count && _lines[now + 1].At <= at) now++; if (now >= 0 && _lines[now].At > at) now = _lines.FindLastIndex(l => l.At <= at);
            if (now != _i) { Judge(); _i = now; _n = _loud = 0; }
            // a line is over after eight seconds, even when the next one is far off
            if (_i >= 0 && at - _lines[_i].At is > 150 and < 8000) { _n++; if (MusicTools.Mic.Level >= Math.Max(20, MusicTools.Current.Threshold - 10)) _loud++; }
            int show = _lines.FindLastIndex(l => l.At <= at + Ahead); if (show != _posted) { _posted = show; Stage.Soon(); }
        }

        private static void Judge()
        {
            if (_i < 0 || _n < 4) return; double f = (double)_loud / _n; double p = Math.Min(1, f / 0.55); _sung++; _points += p; if (p >= 0.6) { _hits++; _streak++; _best = Math.Max(_best, _streak); } else _streak = 0;
            _word = p >= 0.95 ? "Perfect!" : p >= 0.6 ? "Great" : p >= 0.25 ? "Good" : "Missed"; Crowd.Tell();
        }
        internal static int Score(double points, int lines, int best, int claps) => lines == 0 ? 0 : (int)Math.Round(Math.Min(100, points / lines * 90 + Math.Min(5, best * 0.5) + Math.Min(5, claps)));
        private static int Now => Score(_points, _sung, _best, Claps.Count);

        private static void Finish()
        {
            Judge(); if (_sung < 6) return; int score = Now; _stars = score >= 90 ? 5 : score >= 75 ? 4 : score >= 55 ? 3 : score >= 30 ? 2 : 1; _until = DateTime.UtcNow.AddSeconds(11);
            string k = _artist.Length > 0 ? $"{_artist} - {_title}" : _title; int before = Crowd.Data.Sang.GetValueOrDefault(k); bool record = _whole && score > before; if (record) { Crowd.Data.Sang[k] = score; Crowd.Save(); }
            _said = $"{_title}: {score} points, {_hits} of {_sung} lines."; _ = TwitchHandler.SayInChatAsync($"🎤 {_title}: {score} points, {string.Concat(Enumerable.Repeat("⭐", _stars))}{(record && before > 0 ? $" New record! It was {before}." : "")}");
            Moments.Note($"Sang {_title}"); ActionEngine.AddFeed("🎤", _title, $"{score} points"); ActionEngine.Fire("sang", new Dictionary<string, string> { ["song"] = _title, ["score"] = score.ToString() }); _doneWord = record && before > 0 ? "New record!" : ""; _doneTitle = _title; _doneScore = score; Tell();
        }
        private static int _doneScore; private static string _doneTitle = "", _doneWord = "";

        public static object State()
        {
            if (!On) return null; if (_stars > 0) return new { id = _id, stars = _stars, score = _doneScore, title = _doneTitle, word = _doneWord };
            if (_lines.Count == 0) return new { id = _id, title = _title, wait = true };
            int at = LyricsService.PositionMs() + Ahead, i = _lines.FindLastIndex(l => l.At <= at); int next = i + 1 < _lines.Count ? _lines[i + 1].At : i >= 0 ? _lines[i].At + 6000 : 0; int end = i >= 0 ? Math.Min(next, _lines[i].At + 8000) : next;
            return new { id = _id, title = _title, artist = _artist, line = i >= 0 ? _lines[i].Text : "", next = i + 1 < _lines.Count ? _lines[i + 1].Text : "", n = i, from = i >= 0 ? Math.Max(0, at - _lines[i].At) : 0, length = i >= 0 ? Math.Max(400, end - _lines[i].At) : 0, until = i < 0 ? Math.Max(0, next - at) : 0, score = Now, streak = _streak, word = _word, claps = Claps.Count };
        }
    }
}
