using Streamify.Util.Core.Actions;
using Streamify.Util.Core.Twitch;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Streamify.Util.Core
{
    /// <summary>
    /// Hit or miss: at the start of a song chat bets play coins on whether the room will love it. How lively chat gets decides, the same way
    /// Streamify learns what chat loves. Coins can't be bought and aren't worth anything. On the UI thread.
    /// </summary>
    internal static class HitOrMiss
    {
        private const int Open = 45, Line = 55, Gift = 500;
        private static string _key = "", _title = "", _cover = "", _said = "", _over = "", _overTitle = ""; private static bool _take; private static int _songs, _score; private static DateTime _until, _clear, _told; private static readonly Dictionary<string, (bool Hit, int Coins)> Bets = new(StringComparer.OrdinalIgnoreCase); private static readonly Dictionary<string, DateTime> Asked = new(StringComparer.OrdinalIgnoreCase);
        public static bool On => Crowd.Data.HitMiss;
        public static string Said => _said;
        private static void Tell() { Stage.Soon(); Crowd.Tell(); }
        public static void Set(bool on) { Crowd.Data.HitMiss = on; Crowd.Save(); if (on) { _songs = 0; _said = "Bets open with the next song."; _ = TwitchHandler.SayInChatAsync("🎲 Hit or miss is on! When a song starts, type !hit or !miss and how many coins. Everyone starts with 500."); } else { Refund(); _said = ""; _take = false; _over = ""; _key = ""; } Tell(); }

        /// <summary>A new song started. Called right after the last one was scored.</summary>
        public static void Begin(string key, string title, string cover)
        {
            Refund(); if (!On || key.Length == 0 || NameTune.On || Karaoke.On) { _take = false; return; }
            _key = key; _title = title ?? ""; _cover = cover ?? ""; _take = true; _until = DateTime.UtcNow.AddSeconds(Open); _said = $"Bets are open for {_title}.";
            if (_songs++ % 5 == 0 && DateTime.UtcNow - _told > TimeSpan.FromMinutes(4)) { _told = DateTime.UtcNow; _ = TwitchHandler.SayInChatAsync($"🎲 Will chat love {_title}? Bet with !hit 50 or !miss 50."); } Tell();
        }

        /// <summary>The song is over and the room gave it this score. Null when too little happened to tell.</summary>
        public static void End(string key, double? score)
        {
            if (!On || key != _key || Bets.Count == 0) return;
            if (score is not { } s) { int n = Bets.Count; Refund(); _said = $"Too quiet to call. {n} bet{(n == 1 ? "" : "s")} went back."; _ = TwitchHandler.SayInChatAsync($"🎲 Too quiet to call {_title}, so everyone gets their coins back."); Tell(); return; }
            bool hit = s >= Line; _score = (int)Math.Round(s); List<(string Who, int Won)> won = Bets.Where(b => b.Value.Hit == hit).Select(b => (b.Key, b.Value.Coins * 2)).OrderByDescending(x => x.Item2).ToList(); foreach ((string who, int c) in won) Fans.Did(who, f => f.Coins += c); int all = Bets.Count; Bets.Clear();
            _over = hit ? "hit" : "miss"; _overTitle = _title; _clear = DateTime.UtcNow.AddSeconds(9); _said = $"{_title} was a {_over} ({_score}). {won.Count} of {all} got it.";
            _ = TwitchHandler.SayInChatAsync($"🎲 {_title} was a {(hit ? "HIT 🔥" : "MISS 💤")}. {(won.Count == 0 ? "Nobody saw it coming." : $"{string.Join(", ", won.Take(4).Select(w => $"{w.Who} +{w.Won / 2}"))}{(won.Count > 4 ? $" and {won.Count - 4} more" : "")}")}"); ActionEngine.AddFeed("🎲", $"{_title}: {_over}", $"{won.Count} of {all} right"); Tell();
        }
        private static void Refund() { foreach ((string who, (bool _, int c)) in Bets) Fans.Did(who, f => f.Coins += c); Bets.Clear(); }

        private static int Purse(string user) { Fan f = Fans.Of(user); if (!f.Purse) { f.Purse = true; f.Coins = Gift; } return f.Coins; }

        public static void OnChat(string user, string message, bool bot)
        {
            if (!On || bot || user.Length == 0 || !message.StartsWith('!')) return; string[] w = message.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries); string c = w[0].ToLowerInvariant();
            if (c is "!coins" or "!rich")
            {
                if (Asked.TryGetValue(c == "!rich" ? "*rich" : user, out DateTime at) && DateTime.UtcNow - at < TimeSpan.FromSeconds(12)) return; Asked[c == "!rich" ? "*rich" : user] = DateTime.UtcNow;
                if (c == "!coins") { _ = TwitchHandler.SayInChatAsync($"@{user} you have {Purse(user):N0} coins."); return; }
                List<Fan> top = Fans.Data.People.Values.Where(f => f.Purse).OrderByDescending(f => f.Coins).Take(5).ToList(); if (top.Count > 0) _ = TwitchHandler.SayInChatAsync("💰 Richest in chat: " + string.Join(", ", top.Select((f, i) => $"{i + 1}. {f.Name} ({f.Coins:N0})"))); return;
            }
            if (c is not ("!hit" or "!miss") || !_take || DateTime.UtcNow > _until) return;
            int have = Purse(user); if (Bets.Remove(user, out (bool Hit, int Coins) old)) { Fans.Did(user, f => f.Coins += old.Coins); have += old.Coins; } // the last bet counts
            // nobody stays broke
            if (have < 50) { Fans.Did(user, f => f.Coins = 50); have = 50; }
            int bet = w.Length > 1 ? w[1].Equals("all", StringComparison.OrdinalIgnoreCase) ? have : int.TryParse(w[1], out int n) ? n : 50 : 50; bet = Math.Clamp(bet, 1, have); Fans.Did(user, f => f.Coins -= bet); Bets[user] = (c == "!hit", bet); Tell();
        }
        public static void Tick() { if (_clear != default && DateTime.UtcNow > _clear) { _clear = default; _over = ""; Tell(); } if (_take && DateTime.UtcNow > _until) { _take = false; _said = Bets.Count > 0 ? $"{Bets.Count} bet{(Bets.Count == 1 ? "" : "s")} on {_title}." : ""; Tell(); } }

        public static object State()
        {
            if (!On) return null; if (_over.Length > 0) return new { over = _over, title = _overTitle, score = _score };
            if (!_take) return null; int hit = Bets.Values.Where(b => b.Hit).Sum(b => b.Coins), miss = Bets.Values.Where(b => !b.Hit).Sum(b => b.Coins); return new { title = _title, cover = _cover, hit, miss, n = Bets.Count, left = (int)Math.Max(0, (_until - DateTime.UtcNow).TotalMilliseconds), all = Open * 1000 };
        }
    }
}
