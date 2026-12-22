using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Streamify.Util.Core.Actions;
using Streamify.Util.Core.APIs;
using Streamify.Util.Core.Twitch;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;

namespace Streamify.Util.Core
{
    /// <summary>
    /// A boss for chat to beat together. Every message is a hit, subs and cheers hit harder, and whoever did the most damage
    /// picks the next song. How tough it is depends on how many people are chatting. On the UI thread.
    /// </summary>
    internal static class Boss
    {
        private static readonly string[] Names = ["Tape Tantrum", "Static Stan", "The Endless Load", "Gulpwoofer", "Count Crackle", "Feedback Fang"]; // the overlay draws them in this order
        private static readonly Dictionary<string, int> Damage = new(StringComparer.OrdinalIgnoreCase); private static readonly Dictionary<string, DateTime> LastHit = new(StringComparer.OrdinalIgnoreCase);
        private static readonly List<(string Who, int Hit, bool Big)> Fresh = [];
        private static string _id = "", _end = "", _hero = ""; private static int _kind = -1, _hp, _max; private static DateTime _until, _clear, _pickUntil; private static bool _half;
        public static bool On => _id.Length > 0 && _end.Length == 0;
        public static bool Shown => _id.Length > 0;
        public static string Status { get; private set; } = "";
        public static string Name => _kind < 0 ? "" : Names[_kind];

        public static void Start()
        {
            if (On) return;
            _kind = (_kind + 1 + Random.Shared.Next(Names.Length - 1)) % Names.Length; _id = Guid.NewGuid().ToString("N"); _end = _hero = ""; _half = false; Damage.Clear(); LastHit.Clear(); Fresh.Clear();
            int people = Math.Max(3, Room.People), per = Crowd.Data.BossLevel switch { "easy" => 14, "hard" => 50, _ => 28 };
            _hp = _max = people * per; _until = DateTime.UtcNow.AddSeconds(Math.Clamp(Crowd.Data.BossSeconds, 60, 600)); _clear = default;
            Status = $"{Name} is here with {_max} health.";
            _ = TwitchHandler.SayInChatAsync($"⚔️ {Name} showed up! Every message is a hit, subs and cheers hit harder. Beat it in {Moments.Clock(Crowd.Data.BossSeconds)} and the top fighter picks the next song.");
            _last = DateTime.UtcNow; ActionEngine.AddFeed("⚔️", $"{Name} showed up"); Crowd.Tell(); Stage.Soon();
        }

        public static void Stop() { if (On) End("lost", $"{Name} left. This one doesn't count."); }

        public static void OnChat(string user, string message)
        {
            if (message.StartsWith("!pick", StringComparison.OrdinalIgnoreCase)) { _ = PickAsync(user, message); return; }
            if (!On || message.StartsWith('!') || string.IsNullOrEmpty(user)) return;
            DateTime now = DateTime.UtcNow; if (LastHit.TryGetValue(user, out DateTime at) && now - at < TimeSpan.FromSeconds(1.5)) return; // spamming doesn't help
            LastHit[user] = now; bool big = Random.Shared.Next(10) == 0; Hit(user, big ? 8 : 2, big);
        }

        public static void OnEvent(string kind, Dictionary<string, string> a)
        {
            if (!On) return;
            int N(string k) => int.TryParse(a.GetValueOrDefault(k), out int n) ? n : 0;
            int d = kind switch { "sub" or "resub" => 40, "giftsub" => 40 * Math.Max(1, N("count")), "cheer" => Math.Max(5, N("bits") / 5), "raid" => Math.Max(20, N("viewers") * 3), "follow" => 10, _ => 0 };
            if (d > 0) Hit(a.GetValueOrDefault("raider", a.GetValueOrDefault("user", "Someone")), d, true);
        }

        private static void Hit(string user, int d, bool big)
        {
            d = Math.Min(d, _hp); if (d <= 0) return;
            Fans.Did(user, f => f.Damage += d); _hp -= d; Damage[user] = Damage.GetValueOrDefault(user) + d; Fresh.Add((user, d, big)); if (Fresh.Count > 12) Fresh.RemoveAt(0);
            Status = $"{Name}: {_hp} of {_max} health left.";
            if (!_half && _hp > 0 && _hp <= _max / 2) { _half = true; _ = TwitchHandler.SayInChatAsync($"💥 {Name} is at half health. Keep going!"); }
            if (_hp <= 0)
            {
                _hero = Damage.OrderByDescending(x => x.Value).First().Key; Crowd.Data.BossWins++; Fans.Did(_hero, f => f.Crowns++); if (Moments.Now is { } log) { log.Bosses++; log.Hero = _hero; Moments.Save(); } _pickUntil = DateTime.UtcNow.AddMinutes(5);
                End("won", $"🏆 {Name} is down! {_hero} hit hardest with {Damage[_hero]}. @{_hero} type !pick and {(Configuration.Settings.Player == Enums.PlayerType.SoundCloud ? "a SoundCloud link" : "a song")} to choose what plays next.");
                ActionEngine.Fire("bosswon", new Dictionary<string, string> { ["user"] = _hero, ["boss"] = Name });
            }
            Crowd.Tell(); Stage.Soon();
        }

        private static void End(string how, string say)
        {
            _end = how; _clear = DateTime.UtcNow.AddSeconds(9); Status = how == "won" ? $"Chat beat {Name}. {_hero} picks the next song." : $"{Name} got away."; _ = TwitchHandler.SayInChatAsync(say);
            ActionEngine.AddFeed(how == "won" ? "🏆" : "💨", Status); Crowd.Save(); Stage.Soon();
        }

        // goes the same way as a request from the request page, so "approve requests first" still counts
        private static async System.Threading.Tasks.Task PickAsync(string user, string message)
        {
            if (_hero.Length == 0 || !user.Equals(_hero, StringComparison.OrdinalIgnoreCase) || DateTime.UtcNow > _pickUntil) return;
            string song = message.Length > 5 ? message[5..].Trim() : ""; if (song.Length == 0) return;
            string hero = _hero; _hero = ""; // one pick; it comes back below when the song didn't work out
            try
            {
                string say = await WebServer.AddFromWebRequestAsync(song, user) ?? ""; bool ok = new[] { "added", "queued", "sent" }.Any(w => say.Contains(w, StringComparison.OrdinalIgnoreCase));
                if (!ok) _hero = hero;
                _ = TwitchHandler.SayInChatAsync($"@{user} {say}");
            }
            catch (Exception ex) { _hero = hero; Logger.Warning(LogSource.Core, $"Boss pick: {ex.Message}"); }
        }

        private static DateTime _quietSince = DateTime.UtcNow, _last = DateTime.MinValue;
        public static void Tick()
        {
            // chat went to sleep, so something shows up to wake it
            if (Room.Mood != "calm" || Shown) _quietSince = DateTime.UtcNow;
            int quiet = Crowd.Data.BossQuiet;
            if (quiet > 0 && !Shown && !NameTune.On && Configuration.Settings.IsLive && Room.People >= 2 && DateTime.UtcNow - _quietSince > TimeSpan.FromMinutes(quiet) && DateTime.UtcNow - _last > TimeSpan.FromMinutes(Math.Max(20, quiet * 2))) Start();
            if (On && DateTime.UtcNow >= _until) End("lost", $"💨 {Name} got away with {_hp} health left. Next time!");
            if (_clear != default && DateTime.UtcNow >= _clear) { _clear = default; _id = ""; Crowd.Tell(); Stage.Soon(); }
        }

        /// <summary>For the overlay. The hits since the last time are handed out once.</summary>
        public static object State()
        {
            if (_id.Length == 0) return null;
            object[] hits = Fresh.TakeLast(8).Select(f => (object)new object[] { f.Who, f.Hit, f.Big ? 1 : 0 }).ToArray(); Fresh.Clear();
            return new { id = _id, kind = _kind, name = Name, hp = _hp, max = _max, left = (int)Math.Max(0, (_until - DateTime.UtcNow).TotalMilliseconds), top = Damage.OrderByDescending(x => x.Value).Take(3).Select(x => new object[] { x.Key, x.Value }), hits, end = _end, hero = _hero };
        }
    }

    /// <summary>Tells the Crowd stage overlay what's going on. It only sends when something happens.</summary>
    internal static class Stage
    {
        private static DispatcherTimer _t; private static bool _dirty, _busy; private static DateTime _again = DateTime.MinValue;
        /// <summary>Whether the overlay was open somewhere the last time something happened. Null when nothing has yet.</summary>
        public static bool? Watching { get; private set; }

        public static void Soon()
        {
            _dirty = true;
            if (_t == null) { _t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) }; _t.Tick += async (_, _) => await Go(); }
            _t.Start();
        }

        private static async System.Threading.Tasks.Task Go()
        {
            if (_busy) return;
            if (!_dirty) { _t.Stop(); return; }
            if (DateTime.UtcNow < _again) return;
            _busy = true; _dirty = false;
            try
            {
                string answer = await StreamifyApi.PostCrowdAsync(JsonConvert.SerializeObject(new { quiz = NameTune.State(), walk = WalkUps.State(), boss = Boss.State(), vote = NextVote.State(), bingo = Bingo.State(), video = Videos.State(), aux = Aux.State(), cup = Cup.State(), note = Dedications.State(), theme = Themes.State(), sing = Karaoke.State(), bet = HitOrMiss.State() }));
                if (answer == null) { _again = DateTime.UtcNow.AddSeconds(5); if (StreamifyAuthService.HasToken) _dirty = true; return; } // not signed in, or the site's busy
                JObject o = JObject.Parse(answer); if ((bool?)o["taken"] == false) _dirty = true;
                bool w = (bool?)o["watch"] ?? false; if (w != Watching) { Watching = w; Crowd.Tell(); }
            }
            catch (Exception ex) { Logger.Debug(LogSource.Api, $"Crowd stage: {ex.Message}"); }
            finally { _busy = false; }
        }
    }
}
