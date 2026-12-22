using Streamify.Util.Core.Actions;
using Streamify.Util.Core.Twitch;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Streamify.Util.Core
{
    /// <summary>
    /// The song bracket: 4, 8 or 16 of the streamer's songs go head to head, and chat types 1 or 2 until one is left. The winner goes in
    /// the queue. On the UI thread.
    /// </summary>
    internal static class Cup
    {
        private static List<SavedSong> _songs = []; private static readonly Dictionary<string, int> Votes = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Who's left, round by round, as places in _songs. The last one being filled is the round that's on.</summary>
        private static readonly List<List<int>> Rounds = []; private static int _match, _won = -1, _all; private static DateTime _until, _next, _sent; private static string _id = "";
        public static bool On => _songs.Count > 0;
        public static string Said { get; private set; } = "";
        private static bool Over => Rounds.Count > 1 && Rounds[^1].Count == 1 && Rounds[^2].Count == 2;
        private static string Name(int songs) => songs switch { 2 => "The final", 4 => "Semifinals", 8 => "Quarterfinals", _ => $"Round of {songs}" };
        private static void Tell() { _sent = DateTime.UtcNow; Stage.Soon(); Crowd.Tell(); }

        /// <summary>Where the songs can come from. "" is all favorites.</summary>
        public static async Task<List<SavedSong>> FromAsync(string from)
        {
            if (from == "*loved") return Crowd.Data.Songs.Values.OrderByDescending(s => s.Score).Take(40).Select(s => new SavedSong { Title = s.Title, Artist = s.Artist, Url = s.Url, Cover = s.Cover }).ToList();
            if (from == "*own") return (await SongLibrary.AnyAsync(200)).Select(s => new SavedSong { Title = s.Title, Artist = s.Artist, Url = s.Url, Cover = s.Cover }).ToList();
            return Favorites.In(from).ToList();
        }

        public static async Task<bool> StartAsync()
        {
            if (On || NextVote.On) return false; int size = Crowd.Data.CupSize is 4 or 16 ? Crowd.Data.CupSize : 8;
            List<SavedSong> can = (await FromAsync(Crowd.Data.CupFrom ?? "")).Where(s => s.Title.Length > 0).DistinctBy(s => QueueRules.Key(s.Artist, s.Title) is { Length: > 0 } k ? k : s.Text).OrderBy(_ => Random.Shared.Next()).ToList();
            if (can.Count < size) { Said = $"A bracket of {size} needs {size} songs, and there {(can.Count == 1 ? "is" : "are")} {can.Count} there. Pick another list or a smaller bracket."; Crowd.Tell(); return false; }
            if (On) return false; _songs = can.Take(size).ToList(); Rounds.Clear(); Rounds.Add(Enumerable.Range(0, size).ToList()); Rounds.Add([]); _match = 0; _id = Guid.NewGuid().ToString("N")[..12];
            _ = TwitchHandler.SayInChatAsync($"🏆 Song bracket! {size} songs go in, one comes out. Type 1 or 2 in every match."); ActionEngine.AddFeed("🏆", "Song bracket started", $"{size} songs"); Match(); return true;
        }
        public static void Stop() { if (!On) return; _songs = []; Rounds.Clear(); _next = default; Said = ""; Tell(); }

        private static (SavedSong A, SavedSong B) Pair => (_songs[Rounds[^2][_match * 2]], _songs[Rounds[^2][_match * 2 + 1]]);
        private static void Match()
        {
            Votes.Clear(); _won = -1; int s = Math.Clamp(Crowd.Data.CupSeconds, 15, 120); _all = s * 1000; _until = DateTime.UtcNow.AddSeconds(s); _next = default; int left = Rounds[^2].Count; (SavedSong a, SavedSong b) = Pair;
            Said = $"{Name(left)}{(left > 2 ? $", match {_match + 1} of {left / 2}" : "")}: {a.Text} against {b.Text}."; _ = TwitchHandler.SayInChatAsync($"🥊 {(left == 2 ? "THE FINAL" : Name(left))}: 1. {Short(a.Text)}  or  2. {Short(b.Text)}"); Tell();
        }
        private static string Short(string s) => s.Length > 80 ? s[..79] + "…" : s;

        public static void OnChat(string user, string message) { if (!On || _won >= 0 || Over || user.Length == 0) return; string m = message.Trim(); if (m is "1" or "2") { Votes[user] = m == "1" ? 0 : 1; Stage.Soon(); } }

        public static void Tick()
        {
            if (!On) return; DateTime now = DateTime.UtcNow;
            if (Over) { if (now >= _next) Stop(); return; }
            if (_won >= 0) { if (now < _next) return; _match++; if (_match * 2 >= Rounds[^2].Count) { _match = 0; Rounds.Add([]); } Match(); return; }
            if (now < _until) { if (now - _sent > TimeSpan.FromMinutes(4)) Tell(); return; }
            int a = Votes.Values.Count(v => v == 0), b = Votes.Count - a; _won = a == b ? Random.Shared.Next(2) : a > b ? 0 : 1; Rounds[^1].Add(Rounds[^2][_match * 2 + _won]); SavedSong w = _won == 0 ? Pair.A : Pair.B; _next = now.AddSeconds(5);
            if (Over)
            {
                _next = now.AddSeconds(16); Said = $"{w.Text} won the bracket!"; Crowd.Data.CupWins[w.Text] = Crowd.Data.CupWins.GetValueOrDefault(w.Text) + 1; Crowd.Save(); Moments.Note("Song bracket won");
                _ = TwitchHandler.SayInChatAsync($"🏆 {Short(w.Text)} is the champion! It's going in the queue."); ActionEngine.AddFeed("🏆", $"{w.Text} won the bracket"); ActionEngine.Fire("cupwon", new Dictionary<string, string> { ["song"] = w.Text }); _ = Add(w);
            }
            else Said = $"{w.Text} goes through{(a == b ? " on a coin toss" : $", {Math.Max(a, b)} to {Math.Min(a, b)}")}.";
            Tell();
            static async Task Add(SavedSong s) { if (!QueueAdd.CanAdd(s)) return; string x = await QueueAdd.AddAsync(s); Logger.Info(LogSource.Core, $"Bracket: {s.Text}: {x}"); }
        }

        public static object State()
        {
            if (!On) return null; int a = Votes.Values.Count(v => v == 0), b = Votes.Count - a;
            object S(SavedSong s, int n) => new { title = s.Title, artist = s.Artist, cover = s.Cover, n };
            if (Over) { SavedSong w = _songs[Rounds[^1][0]]; return new { id = _id, champ = S(w, 0), size = _songs.Count }; }
            (SavedSong x, SavedSong y) = Pair; int left = Rounds[^2].Count;
            // for the little tree: who won each match so far, 0 for the first and 1 for the second
            List<List<int>> tree = []; for (int i = 1; i < Rounds.Count; i++) tree.Add(Rounds[i].Select((s, k) => Rounds[i - 1][k * 2] == s ? 0 : 1).ToList());
            return new { id = _id, round = Name(left), match = _match + 1, of = left / 2, a = S(x, a), b = S(y, b), won = _won, left = (int)Math.Max(0, (_until - DateTime.UtcNow).TotalMilliseconds), all = _all, size = _songs.Count, tree };
        }
    }
}
