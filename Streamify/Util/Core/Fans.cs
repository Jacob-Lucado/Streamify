using Newtonsoft.Json;
using Streamify.Util.Core.Actions;
using Streamify.Util.Core.Twitch;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Threading;

namespace Streamify.Util.Core
{
    /// <summary>What a viewer has done on this channel.</summary>
    internal sealed class Fan
    {
        public string Name { get; set; } = "";
        public int Streams { get; set; }
        /// <summary>Streams in a row they showed up for.</summary>
        public int Streak { get; set; }
        public int BestStreak { get; set; }
        public DateTime LastStream { get; set; }
        public DateTime First { get; set; } = DateTime.Now;
        public int Messages { get; set; }
        public int Quiz { get; set; }
        public int Damage { get; set; }
        public int Crowns { get; set; }
        public int Bingos { get; set; }
        public int Requests { get; set; }
        /// <summary>Songs they played while they had the aux.</summary>
        public int Aux { get; set; }
        /// <summary>Play coins for hit or miss. Purse says whether they got their first ones.</summary>
        public int Coins { get; set; } public bool Purse { get; set; }
        /// <summary>The artists and genres of their last requests.</summary>
        public List<string> Asked { get; set; } = []; public List<string> Genres { get; set; } = [];
        [JsonIgnore] public string Rank => Streams >= 100 ? "Legend" : Streams >= 60 ? "Headliner" : Streams >= 30 ? "Roadie" : Streams >= 15 ? "Front row" : Streams >= 5 ? "Regular" : "New face";
    }

    internal sealed class FansFile
    {
        /// <summary>The last two streams, to know whether someone missed one.</summary>
        public DateTime Stream { get; set; }
        public DateTime Before { get; set; }
        public bool Shout { get; set; } = true;
        public Dictionary<string, Fan> People { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Remembers the regulars: how many streams they came to, their streak, and what they did in the games. It's only kept on
    /// this PC, in fans.json, and only what happens in public chat. On the UI thread.
    /// </summary>
    internal static class Fans
    {
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "fans.json");
        private static FansFile _d; private static DispatcherTimer _save; private static readonly Dictionary<string, DateTime> Asked = new(StringComparer.OrdinalIgnoreCase); private static DateTime _listed;
        public static FansFile Data
        {
            get
            {
                if (_d != null) return _d;
                try { if (File.Exists(FilePath)) _d = JsonConvert.DeserializeObject<FansFile>(File.ReadAllText(FilePath)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read fans.json: {ex.Message}"); try { File.Copy(FilePath, FilePath + ".broken", true); } catch { } }
                _d ??= new FansFile(); _d.People = new Dictionary<string, Fan>(_d.People ?? [], StringComparer.OrdinalIgnoreCase); return _d;
            }
        }

        private static void Soon()
        {
            _save ??= new DispatcherTimer(TimeSpan.FromSeconds(20), DispatcherPriority.Background, (_, _) => Save(), System.Windows.Application.Current.Dispatcher); _save.Start();
        }
        public static void Save()
        {
            _save?.Stop(); if (_d == null) return;
            // people who came by once a long time ago make room for others
            if (_d.People.Count > 6000) foreach (string k in _d.People.Where(p => p.Value.Streams < 3).OrderBy(p => p.Value.LastStream).Take(1000).Select(p => p.Key).ToList()) _d.People.Remove(k);
            try { File.WriteAllText(FilePath + ".tmp", JsonConvert.SerializeObject(_d)); File.Move(FilePath + ".tmp", FilePath, true); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save fans.json: {ex.Message}"); }
        }

        public static Fan Of(string name) { if (!Data.People.TryGetValue(name, out Fan f)) Data.People[name] = f = new Fan { Name = name }; return f; }
        public static void Did(string name, Action<Fan> what) { if (string.IsNullOrWhiteSpace(name)) return; what(Of(name)); Soon(); }

        /// <summary>A stream began. The one before it is where a streak has to come from.</summary>
        public static void NewStream(DateTime started) { if (Data.Stream == started) return; Data.Before = Data.Stream; Data.Stream = started; Soon(); }

        public static void OnChat(string user, string message, bool bot)
        {
            if (string.IsNullOrWhiteSpace(user) || bot) return;
            Fan f = Of(user); f.Name = user; f.Messages++;
            if (Moments.Now is { } log)
            {
                log.Messages++;
                if (f.LastStream != Data.Stream)
                {
                    bool first = f.Streams == 0; f.Streak = !first && f.LastStream == Data.Before && Data.Before != default ? f.Streak + 1 : 1; f.LastStream = Data.Stream; f.Streams++; f.BestStreak = Math.Max(f.BestStreak, f.Streak);
                    log.People++; if (first) log.NewPeople++;
                    if (Data.Shout && f.Streak is 5 or 10 or 25 or 50 or 100 or 200) { _ = TwitchHandler.SayInChatAsync($"🔥 {user} has been here {f.Streak} streams in a row!"); WalkUps.Banner(user, $"{f.Streak} streams in a row"); ActionEngine.Fire("streak", new Dictionary<string, string> { ["user"] = user, ["count"] = f.Streak.ToString() }); }
                }
            }
            Soon();
            string c = message.Trim().ToLowerInvariant();
            if (c == "!me")
            {
                if (Asked.TryGetValue(user, out DateTime at) && DateTime.UtcNow - at < TimeSpan.FromSeconds(15)) return; Asked[user] = DateTime.UtcNow;
                _ = TwitchHandler.SayInChatAsync($"@{user} {Card(f)}");
            }
            else if (c == "!regulars" && DateTime.UtcNow - _listed > TimeSpan.FromSeconds(20))
            {
                _listed = DateTime.UtcNow; List<Fan> top = Top(5); if (top.Count == 0) return;
                _ = TwitchHandler.SayInChatAsync("💜 The regulars: " + string.Join(", ", top.Select((x, i) => $"{i + 1}. {x.Name} ({x.Streams})")));
            }
        }

        internal static string Card(Fan f)
        {
            List<string> l = [$"{f.Rank}"]; if (f.Streams > 0) l.Add($"{f.Streams} stream{(f.Streams == 1 ? "" : "s")}"); if (f.Streak > 1) l.Add($"{f.Streak} in a row"); if (f.Requests > 0) l.Add($"{f.Requests} song{(f.Requests == 1 ? "" : "s")} requested"); if (f.Quiz > 0) l.Add($"{f.Quiz} quiz points"); if (f.Damage > 0) l.Add($"{f.Damage:N0} boss damage"); if (f.Crowns > 0) l.Add($"{f.Crowns} boss crown{(f.Crowns == 1 ? "" : "s")}"); if (f.Aux > 0) l.Add($"{f.Aux} aux song{(f.Aux == 1 ? "" : "s")}"); if (f.Bingos > 0) l.Add($"{f.Bingos} bingo{(f.Bingos == 1 ? "" : "s")}");
            return string.Join(", ", l) + ".";
        }
        public static List<Fan> Top(int n) => Data.People.Values.Where(f => f.Streams > 0).OrderByDescending(f => f.Streams).ThenByDescending(f => f.Streak).ThenByDescending(f => f.Messages).Take(n).ToList();
    }

    /// <summary>Chat picks the next song out of three. The options come from the DJ's list for the mood, or all favorites.</summary>
    internal static class NextVote
    {
        private static List<SavedSong> _opts = []; private static readonly Dictionary<string, int> Votes = new(StringComparer.OrdinalIgnoreCase); private static DateTime _until, _clear; private static int _won = -1, _all;
        public static bool On => _opts.Count > 0 && _won < 0;
        public static string Said { get; private set; } = "";

        public static bool Start(int seconds = 30)
        {
            if (_opts.Count > 0 || NameTune.On || !QueueAdd.Supported) { if (!QueueAdd.Supported) Said = "This music source can't take songs. Pick Spotify, YouTube Music or SoundCloud on Home."; return false; }
            string list = Dj.ListFor(Room.Mood); List<SavedSong> can = Dj.Choices(list); if (can.Count < 2) can = Dj.Choices("");
            List<SavedSong> pick = []; while (pick.Count < 3 && can.Count > 0) { SavedSong s = SongLove.Pick(can); can.Remove(s); pick.Add(s); }
            if (pick.Count < 2) { Said = "Keep at least two songs in Favorites that this source can play."; Crowd.Tell(); return false; }
            _opts = pick; Votes.Clear(); _won = -1; _all = Math.Clamp(seconds, 12, 90) * 1000; _until = DateTime.UtcNow.AddMilliseconds(_all); _clear = default; Said = "Chat is voting.";
            _ = TwitchHandler.SayInChatAsync($"🗳️ What plays next? {string.Join("  ", _opts.Select((s, i) => $"{i + 1}. {Short(s.Text)}"))}  Type {string.Join(" or ", Enumerable.Range(1, _opts.Count))}.");
            Crowd.Tell(); Stage.Soon(); return true;
        }
        private static string Short(string s) => s.Length > 70 ? s[..69] + "…" : s;

        public static void OnChat(string user, string message)
        {
            if (!On || !int.TryParse(message.Trim(), out int n) || n < 1 || n > _opts.Count) return;
            Votes[user] = n - 1; Stage.Soon(); // the last one counts
        }

        public static void Tick()
        {
            if (_clear != default && DateTime.UtcNow >= _clear) { _clear = default; _opts = []; _won = -1; Stage.Soon(); }
            if (!On || DateTime.UtcNow < _until) return;
            int[] n = Count(); int best = n.Max(); _won = Enumerable.Range(0, _opts.Count).Where(i => n[i] == best).OrderBy(_ => Random.Shared.Next()).First(); SavedSong s = _opts[_won]; _clear = DateTime.UtcNow.AddSeconds(7);
            Said = best == 0 ? $"Nobody voted, so it's {s.Text}." : $"Chat picked {s.Text} with {best} vote{(best == 1 ? "" : "s")}.";
            _ = TwitchHandler.SayInChatAsync($"🎶 {(best == 0 ? "No votes, so I picked one:" : "Chat picked")} {Short(s.Text)}"); ActionEngine.AddFeed("🗳️", Said); Dj.Remember(s);
            _ = Add(s); Crowd.Tell(); Stage.Soon();
            async System.Threading.Tasks.Task Add(SavedSong x) { string a = await QueueAdd.AddAsync(x); Logger.Info(LogSource.Core, $"Vote: {x.Text}: {a}"); }
        }
        private static int[] Count() { int[] n = new int[_opts.Count]; foreach (int v in Votes.Values) if (v < n.Length) n[v]++; return n; }

        public static object State()
        {
            if (_opts.Count == 0) return null; int[] n = Count();
            return new { left = (int)Math.Max(0, (_until - DateTime.UtcNow).TotalMilliseconds), all = _all, won = _won, opts = _opts.Select((s, i) => new { title = s.Title, artist = s.Artist, cover = s.Cover, n = n[i] }) };
        }
    }
}
