using Streamify.Models;
using Streamify.Util.Core.Actions;
using Streamify.Util.Core.Twitch;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Streamify.Util.Core
{
    /// <summary>
    /// Pass the aux: one viewer at a time picks the music. Everyone else says keep or pass while their song plays. If chat likes it
    /// they get another song, up to a few, and if chat boos it's skipped and the aux goes to someone else. On the UI thread.
    /// </summary>
    internal static class Aux
    {
        private enum Step { Off, Hat, Pick, Queued, Play, Said }
        private static Step _step; private static readonly List<string> Hat = []; private static readonly HashSet<string> Had = new(StringComparer.OrdinalIgnoreCase); private static readonly Dictionary<string, bool> Votes = new(StringComparer.OrdinalIgnoreCase);
        private static string _who = "", _key = "", _id = "", _title = "", _cover = "", _word = ""; private static int _streak, _all; private static DateTime _until, _began, _nudged; private static bool _skipping;
        public static bool On => _step != Step.Off;
        public static string Holder => _who;
        public static string Said { get; private set; } = "";
        private static int Most => Math.Clamp(Crowd.Data.AuxSongs, 1, 10);
        private static void Tell() { Stage.Soon(); Crowd.Tell(); }
        private static void Say(string t) => _ = TwitchHandler.SayInChatAsync(t);
        private static void Wait(int seconds) { _all = seconds * 1000; _until = DateTime.UtcNow.AddSeconds(seconds); }

        public static bool Start()
        {
            if (On) return false;
            if (!QueueAdd.Supported) { Said = "This player can't take songs. Pick Spotify, YouTube Music or SoundCloud on Home."; Crowd.Tell(); return false; }
            Hat.Clear(); Had.Clear(); _who = ""; _step = Step.Hat; Wait(30); _nudged = DateTime.UtcNow; Said = "Waiting for names in the hat.";
            Say("🔌 Who wants the aux? Type !aux to put your name in the hat. Whoever gets it picks the music until chat passes it on."); ActionEngine.AddFeed("🔌", "Pass the aux started"); Tell(); return true;
        }
        public static void Stop() { if (!On) return; _step = Step.Off; _who = ""; Said = ""; Say("🔌 The aux is back with the streamer. Thanks for the music!"); Tell(); }

        /// <summary>Gives the aux to someone. Without a name, one comes out of the hat.</summary>
        public static void Give(string user = null)
        {
            if (!On) return;
            if (user == null)
            {
                // someone who hasn't had it goes first
                List<string> can = Hat.Where(h => !Had.Contains(h)).ToList(); if (can.Count == 0) can = Hat.ToList(); if (can.Count == 0) { _who = ""; _step = Step.Hat; Wait(30); Said = "Waiting for names in the hat."; Tell(); return; }
                user = can[Random.Shared.Next(can.Count)];
            }
            Hat.RemoveAll(h => h.Equals(user, StringComparison.OrdinalIgnoreCase)); Had.Add(user); _who = user; _streak = 0; Ask(first: true);
        }
        private static void Ask(bool first)
        {
            _step = Step.Pick; _key = _id = _title = _cover = ""; Votes.Clear(); _skipping = false; Wait(first ? 90 : 75); Said = $"{_who} has the aux.";
            Say(first ? $"🔌 @{_who} has the aux! Send a song with !ssr in the next {_all / 1000} seconds." : $"🔌 Chat wants more! @{_who}, send your next song with !ssr."); Tell();
        }

        public static void OnChat(string user, string message, bool staff, bool bot)
        {
            if (bot || user.Length == 0) return; string m = message.Trim();
            if (m.StartsWith("!aux", StringComparison.OrdinalIgnoreCase) && (m.Length == 4 || m[4] == ' '))
            {
                string a = m[4..].Trim();
                if (staff && a.Equals("start", StringComparison.OrdinalIgnoreCase)) { Start(); return; }
                if (!On) return;
                if (staff && a.Equals("stop", StringComparison.OrdinalIgnoreCase)) { Stop(); return; }
                if (staff && a.Equals("next", StringComparison.OrdinalIgnoreCase)) { Give(); return; }
                if (staff && a.StartsWith("give ", StringComparison.OrdinalIgnoreCase) && a[5..].Trim().TrimStart('@') is { Length: > 0 and <= 25 } to) { Give(to); return; }
                if (!Hat.Contains(user, StringComparer.OrdinalIgnoreCase) && !user.Equals(_who, StringComparison.OrdinalIgnoreCase) && Hat.Count < 500) { Hat.Add(user); Tell(); }
                return;
            }
            if (_step != Step.Play || user.Equals(_who, StringComparison.OrdinalIgnoreCase)) return;
            string w = m.TrimStart('!').ToLowerInvariant();
            if (w is "keep" or "pass") { Votes[user] = w == "keep"; Tell(); }
        }

        /// <summary>A request got into the queue. The aux holder's goes to the front.</summary>
        public static void Placed(RequestObject r)
        {
            if (_step != Step.Pick || !string.Equals(r.Requester, _who, StringComparison.OrdinalIgnoreCase)) return;
            _step = Step.Queued; _id = r.Trackid ?? ""; _key = QueueRules.Key(r.Artist, r.Title); _title = r.Title ?? ""; _cover = r.Albumcover ?? ""; _until = DateTime.UtcNow.AddMinutes(20); _all = 0; Said = $"{_who} picked {_title}.";
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(async () => { try { await System.Threading.Tasks.Task.Delay(300); await QueueRules.FrontAsync(_who); } catch (Exception ex) { Logger.Debug(LogSource.Core, $"Aux: {ex.Message}"); } }); Tell();
        }

        private static bool Playing => GlobalObjects.CurrentSong is { Title.Length: > 0 } s && (_id.Length > 0 && s.SongId == _id || _key.Length > 0 && QueueRules.Key(s.Artists, s.Title) == _key);
        private static (int Keep, int Pass) Count => (Votes.Values.Count(v => v), Votes.Values.Count(v => !v));

        public static void Tick()
        {
            if (!On) return; DateTime now = DateTime.UtcNow;
            switch (_step)
            {
                case Step.Hat:
                    if (now < _until) return;
                    if (Hat.Count > 0) { Give(); return; }
                    Wait(30); if (now - _nudged > TimeSpan.FromMinutes(3)) { _nudged = now; Say("🔌 The aux is still free. Type !aux to get in."); } Tell(); return;
                case Step.Pick:
                    if (now < _until) return; Say($"🔌 @{_who} went quiet, so the aux moves on."); Give(); return;
                case Step.Queued:
                    if (Playing) { _step = Step.Play; _began = now; Votes.Clear(); Said = $"{_who}'s song is on. Chat decides."; Say($"🎶 {_who} picked {_title}. Type keep if you like it, or pass if someone else should have the aux."); Tell(); return; }
                    // it got skipped or removed before it played
                    if (now > _until || GlobalObjects.ReqList.All(r => r.Trackid != _id) && now > _until.AddMinutes(-19.5)) Ask(first: false); return;
                case Step.Play:
                    (int keep, int pass) = Count;
                    if (!_skipping && Playing && Crowd.Data.AuxBoo && now - _began > TimeSpan.FromSeconds(30) && pass >= 4 && pass >= keep * 2) { _skipping = true; Say($"👎 Chat has spoken. Next!"); _ = PlayerControls.SkipAsync(); return; }
                    if (Playing) return; Judge(keep, pass); return;
                case Step.Said: if (now >= _until) { if (_who.Length > 0) Ask(first: false); else Give(); } return;
            }
        }

        private static void Judge(int keep, int pass)
        {
            _streak++; string was = _who; bool stays = pass <= keep && _streak < Most && !_skipping; Fans.Did(was, f => f.Aux++);
            _word = stays ? $"{was} keeps the aux!" : _streak >= Most && pass <= keep ? $"{was} played {_streak} in a row!" : $"{was} passes the aux";
            if (!stays) { Say(_streak >= Most && pass <= keep ? $"👑 {was} got {_streak} songs in a row past chat. Legend! The aux moves on." : $"🔌 Chat passed the aux ({pass} to {keep}). Thanks {was}!"); ActionEngine.AddFeed("🔌", _word, $"{keep} keep, {pass} pass"); _who = ""; }
            Said = _word.EndsWith('!') ? _word : _word + "."; _step = Step.Said; _until = DateTime.UtcNow.AddSeconds(5); Tell();
        }

        public static object State()
        {
            if (!On) return null; (int keep, int pass) = Count;
            return new { step = _step.ToString().ToLowerInvariant(), who = _who, title = _title, cover = _cover, keep, pass, streak = _streak, most = Most, hat = Hat.Count, word = _step == Step.Said ? _word : "", all = _step is Step.Pick or Step.Hat ? _all : 0, left = _step is Step.Pick or Step.Hat ? (int)Math.Max(0, (_until - DateTime.UtcNow).TotalMilliseconds) : 0 };
        }
    }
}
