using FuzzySharp;
using Newtonsoft.Json;
using Streamify.Models;
using Streamify.Models.Spotify;
using Streamify.Util.Core.Actions;
using Streamify.Util.Core.Twitch;
using Streamify.Util.General;
using Streamify.Views.WPFUI;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;

namespace Streamify.Util.Core
{
    internal sealed class WalkUp { public string User { get; set; } = ""; public string Pad { get; set; } = ""; public string Hello { get; set; } = ""; }
    internal sealed class LovedSong { public string Title { get; set; } = ""; public string Artist { get; set; } = ""; public string Url { get; set; } = ""; public string Cover { get; set; } = ""; public int Plays { get; set; } public double Score { get; set; } = 50; public DateTime Last { get; set; } }

    internal sealed class CrowdFile
    {
        public bool WalkUps { get; set; } = true;
        public int WalkSeconds { get; set; } = 8;
        /// <summary>Who can pick their own with !walkup: "off", "vips", "subs" or "everyone".</summary>
        public string WalkPick { get; set; } = "off";
        public List<WalkUp> People { get; set; } = [];

        public int Rounds { get; set; } = 10;
        public int GuessSeconds { get; set; } = 90;
        /// <summary>Goes to the next song by itself after an answer.</summary>
        public bool TuneSkips { get; set; } = true;
        public Dictionary<string, int> Points { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>"easy", "normal" or "hard".</summary>
        public string BossLevel { get; set; } = "normal";
        public int BossSeconds { get; set; } = 180;
        public int BossWins { get; set; }
        /// <summary>Brings a boss out by itself after chat was calm for this many minutes. 0 is never.</summary>
        public int BossQuiet { get; set; }

        /// <summary>The most songs in a row one viewer keeps the aux for.</summary>
        public int AuxSongs { get; set; } = 3;
        /// <summary>Chat can end an aux song early.</summary>
        public bool AuxBoo { get; set; } = true;

        public int CupSize { get; set; } = 8;
        public int CupSeconds { get; set; } = 30;
        /// <summary>A favorites list, "" for all favorites, "*loved" for what chat loves or "*own" for all the streamer's music.</summary>
        public string CupFrom { get; set; } = "";
        public Dictionary<string, int> CupWins { get; set; } = [];
        public bool HitMiss { get; set; }
        /// <summary>The best karaoke score for each song.</summary>
        public Dictionary<string, int> Sang { get; set; } = [];

        public Dictionary<string, LovedSong> Songs { get; set; } = [];
    }

    /// <summary>What the crowd does with the music. Kept in crowd.json. Use it on the UI thread.</summary>
    internal static class Crowd
    {
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "crowd.json");
        private static CrowdFile _d;
        public static event Action Changed;
        public static CrowdFile Data
        {
            get
            {
                if (_d != null) return _d;
                try { if (File.Exists(FilePath)) _d = JsonConvert.DeserializeObject<CrowdFile>(File.ReadAllText(FilePath)); }
                catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read crowd.json: {ex.Message}"); try { File.Copy(FilePath, FilePath + ".broken", true); } catch { } }
                _d ??= new CrowdFile(); _d.People ??= []; _d.Songs ??= []; _d.Points = new Dictionary<string, int>(_d.Points ?? [], StringComparer.OrdinalIgnoreCase);
                return _d;
            }
        }
        public static void Save()
        {
            try { File.WriteAllText(FilePath + ".tmp", JsonConvert.SerializeObject(Data, Formatting.Indented)); File.Move(FilePath + ".tmp", FilePath, true); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save crowd.json: {ex.Message}"); }
            Changed?.Invoke();
        }
        public static void Tell() => Changed?.Invoke();

        /// <summary>Every chat message, from Twitch's own thread.</summary>
        public static void OnChat(string user, string message, bool first, bool sub, bool vip, bool mod, bool broadcaster) => Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (first) WalkUps.Enter(user);
            WalkUps.OnChat(user, message ?? "", sub, vip, mod || broadcaster);
            NameTune.OnChat(user, message ?? "", mod || broadcaster);
            Boss.OnChat(user ?? "", message ?? "");
            Videos.OnChat(user ?? "", message ?? "", sub, vip, mod || broadcaster);
            Bingo.OnChat(user ?? "", message ?? "", mod || broadcaster);
            NextVote.OnChat(user ?? "", message ?? ""); Cup.OnChat(user ?? "", message ?? ""); Karaoke.OnChat(user ?? "", message ?? ""); HitOrMiss.OnChat(user ?? "", message ?? "", IsBot(user)); Taste.OnChat(user ?? "", message ?? ""); Memories.OnChat(message ?? ""); Aux.OnChat(user ?? "", message ?? "", mod || broadcaster, IsBot(user)); Themes.OnChat(message ?? ""); _ = SongFacts.OnChatAsync(message ?? "");
            Fans.OnChat(user, message ?? "", broadcaster || IsBot(user));
            SongLove.OnChat(message ?? "");
        });
        private static readonly HashSet<string> Bots = new(["nightbot", "streamelements", "streamlabs", "moobot", "fossabot", "wizebot", "sery_bot", "soundalerts", "kofistreambot", "botrixoficial", "streamstickers", "tangiabot"], StringComparer.OrdinalIgnoreCase);
        private static bool IsBot(string user) => Bots.Contains(user ?? "") || string.Equals(user, Configuration.Settings.TwitchBotUser?.DisplayName, StringComparison.OrdinalIgnoreCase);
        public static void Tick() { NameTune.Tick(); Boss.Tick(); NextVote.Tick(); Bingo.EverySecond(); Videos.Tick(); SongLove.Tick(); Cup.Tick(); Aux.Tick(); Themes.Tick(); Dedications.Tick(); HitOrMiss.Tick(); }
        internal static string KeyOf(TrackInfo s) => string.IsNullOrWhiteSpace(s?.Title) ? "" : $"{s.Artists}|{s.Title}";
    }

    /// <summary>Walk-up music, like a fighter coming to the ring: a viewer's own sound the first time they chat in a stream.</summary>
    internal static class WalkUps
    {
        private static readonly Queue<WalkUp> Line = new(); private static bool _on; private static object _state;
        public static object State() => _state;

        public static void Enter(string user)
        {
            if (!Crowd.Data.WalkUps || Crowd.Data.People.FirstOrDefault(p => p.User.Equals(user, StringComparison.OrdinalIgnoreCase)) is not { } w) return;
            Play(w);
        }

        /// <summary>Only the banner on stream, without a sound.</summary>
        public static async void Banner(string name, string text)
        {
            for (int i = 0; i < 40 && _on; i++) await Task.Delay(500); // after a walk-up that's going on
            object mine = _state = new { id = Guid.NewGuid().ToString("N"), name, hello = text, seconds = 6 }; Stage.Soon();
            await Task.Delay(7000); if (ReferenceEquals(_state, mine)) { _state = null; Stage.Soon(); }
        }

        /// <summary>One at a time. Two people who show up together get their moment one after the other.</summary>
        public static void Play(WalkUp w) { if (Line.Count < 8) Line.Enqueue(w); if (!_on) _ = Go(); }

        private static async Task Go()
        {
            _on = true;
            try
            {
                while (Line.TryDequeue(out WalkUp w))
                {
                    SoundPad pad = Soundboard.Data.Pads.FirstOrDefault(p => p.Id == w.Pad);
                    PopUpWindow.Show("Walking in", w.User, pad?.Name ?? "", null); ActionEngine.AddFeed("🚪", $"{w.User} walked in", pad?.Name ?? "");
                    _state = new { id = Guid.NewGuid().ToString("N"), name = w.User, hello = (w.Hello ?? "").Replace("{user}", w.User), seconds = Math.Clamp(Crowd.Data.WalkSeconds, 4, 12) }; Stage.Soon();
                    if (!string.IsNullOrWhiteSpace(w.Hello)) _ = TwitchHandler.SayInChatAsync(w.Hello.Replace("{user}", w.User));
                    if (pad == null) { await Task.Delay(5000); continue; }
                    _ = Soundboard.Play(pad, fromChat: true);
                    DateTime end = DateTime.UtcNow.AddSeconds(Math.Clamp(Crowd.Data.WalkSeconds, 2, 30));
                    await Task.Delay(600);
                    while (DateTime.UtcNow < end && Soundboard.IsPlaying(pad.Id)) await Task.Delay(100);
                    Soundboard.Stop(pad.Id); await Task.Delay(700);
                }
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Walk-up: {ex.Message}"); }
            finally { _on = false; _state = null; Stage.Soon(); }
        }

        public static void Set(string user, string pad, string hello)
        {
            user = user.Trim().TrimStart('@'); if (user.Length == 0) return;
            WalkUp w = Crowd.Data.People.FirstOrDefault(p => p.User.Equals(user, StringComparison.OrdinalIgnoreCase));
            if (w == null) Crowd.Data.People.Add(w = new WalkUp { User = user });
            w.Pad = pad; if (hello != null) w.Hello = hello.Trim();
            Crowd.Save();
        }

        public static void OnChat(string user, string message, bool sub, bool vip, bool staff)
        {
            if (!message.StartsWith("!walkup", StringComparison.OrdinalIgnoreCase) || message.Length > 7 && message[7] != ' ') return;
            string who = Crowd.Data.WalkPick;
            if (who == "off" || !(staff || who == "everyone" || vip || who == "subs" && sub)) return;
            SoundPad pad = Soundboard.Match(Soundboard.Data.Pads.Where(p => p.Chat).ToList(), message[7..].Trim() is { Length: > 0 } n ? n : "\n");
            if (pad == null) { _ = TwitchHandler.SayInChatAsync($"@{user} type !walkup and the name of a sound. {Soundboard.Data.ChatCommand}s lists them."); return; }
            Set(user, pad.Id, null); _ = TwitchHandler.SayInChatAsync($"@{user} {pad.Name} is your walk-up now. It plays the next time you show up.");
        }
    }

    /// <summary>
    /// Name that tune, with the music that's playing. The song's name stays hidden on the overlays, in the text files and in
    /// !song until someone in chat types it. The title is worth 3 points, 5 when it's quick, and the artist 1.
    /// </summary>
    internal static class NameTune
    {
        public const string Title = "Name that tune!", Artist = "Type it in chat";
        private static volatile string _shown = ""; // the song that isn't a secret any more
        private static volatile bool _on;
        private static string _key = "", _title = "", _artist = "", _said = ""; private static DateTime _since, _skipAt, _endAt; private static int _hints, _round; private static bool _artistDone;
        private static readonly ConcurrentDictionary<string, string> Held = new(StringComparer.OrdinalIgnoreCase);
        public static readonly Dictionary<string, int> Game = new(StringComparer.OrdinalIgnoreCase);
        public static bool On => _on;
        public static string Status { get; private set; } = "";

        /// <summary>Whether the song that's on is still a secret. Asked from any thread.</summary>
        public static bool Hiding => _on && Crowd.KeyOf(GlobalObjects.CurrentSong) is { Length: > 0 } k && k != _shown;

        public static bool Secret(TrackInfo s) => _on && Crowd.KeyOf(s) is { Length: > 0 } k && k != _shown;

        public static void Start()
        {
            if (_on) return;
            Game.Clear(); _round = 0; _key = ""; _shown = Crowd.KeyOf(GlobalObjects.CurrentSong); // everyone already saw this one
            _on = true; Status = "Starts with the next song.";
            _ = TwitchHandler.SayInChatAsync("🎵 Name that tune! The next songs are a secret. Type the title for 3 points, 5 if you're quick, or the artist for 1. !tune shows the score.");
            if (Crowd.Data.TuneSkips) _skipAt = DateTime.UtcNow.AddSeconds(6);
            Crowd.Tell();
        }

        /// <summary>For the overlay: letter boxes while it's a secret, then who got it.</summary>
        public static object State()
        {
            if (!_on || _key.Length == 0) return null;
            int all = Math.Clamp(Crowd.Data.GuessSeconds, 30, 300) * 1000; bool open = _key == _shown; TrackInfo s = GlobalObjects.CurrentSong;
            if (open && Crowd.KeyOf(s) != _key) return null;
            return new
            {
                round = _round, of = Crowd.Data.Rounds, blanks = Regex.Replace(Slots(_title, _hints > 0), @"\s+", " "), hint = _hints > 1 && _artist.Length > 0 ? $"It's by {_artist}" : _artistDone && _artist.Length > 0 ? $"{_artist}! And the title?" : "",
                left = (int)Math.Max(0, all - (DateTime.UtcNow - _since).TotalMilliseconds), all, board = Game.OrderByDescending(x => x.Value).Take(5).Select(x => new object[] { x.Key, x.Value }),
                said = open ? new { who = _by, title = _title, artist = _artist, points = _pts, cover = s?.Albums?.FirstOrDefault()?.Url ?? "" } : null
            };
        }
        private static string _by = ""; private static int _pts;
        internal static string Slots(string t, bool firsts) { bool start = true; StringBuilder b = new(); foreach (char c in t) { if (char.IsLetterOrDigit(c)) { b.Append(firsts && start ? c : '_'); start = false; } else { b.Append(c == '_' ? '-' : c); start = c == ' '; } } return b.ToString(); }

        public static void Stop(bool say = true)
        {
            if (!_on) return;
            bool secret = Hiding; _shown = Crowd.KeyOf(GlobalObjects.CurrentSong); _on = false; _skipAt = _endAt = default; if (secret) Unhide();
            string top = Board(Game); Status = Game.Count > 0 ? $"Last game: {top}" : ""; if (Game.Count > 0 && Moments.Now is { } log) { log.Quiz = Game.OrderByDescending(x => x.Value).First().Key; Moments.Save(); }
            _key = ""; Stage.Soon();
            if (say) _ = TwitchHandler.SayInChatAsync(Game.Count > 0 ? $"🏆 That's the game! {top}" : "That's the game! Nobody got one this time.");
            Crowd.Save();
        }

        internal static string Board(Dictionary<string, int> p) => p.Count == 0 ? "No points yet" : string.Join(", ", p.OrderByDescending(x => x.Value).Take(5).Select((x, i) => $"{i + 1}. {x.Key} {x.Value}"));

        public static void Tick()
        {
            if (!_on) return;
            DateTime now = DateTime.UtcNow;
            if (_endAt != default && now >= _endAt) { Stop(); return; }
            if (_skipAt != default && now >= _skipAt) { _skipAt = default; _ = PlayerControls.SkipAsync(); }
            string key = Crowd.KeyOf(GlobalObjects.CurrentSong);
            if (key.Length == 0 || key == _shown) return;
            if (key != _key)
            {
                if (_key.Length > 0 && _key != _shown) _said = ""; // the song before ended without an answer
                if (_round >= Crowd.Data.Rounds) { Stop(); return; }
                TrackInfo s = GlobalObjects.CurrentSong; (_title, _artist) = Split(s.Title, s.Artists); _key = key; _since = now; _hints = 0; _artistDone = false; _round++; _skipAt = default;
                Status = $"Song {_round} of {Crowd.Data.Rounds}. Nobody has it yet."; _by = ""; _pts = 0; Crowd.Tell(); Stage.Soon();
                return;
            }
            double sec = (now - _since).TotalSeconds; int all = Math.Clamp(Crowd.Data.GuessSeconds, 30, 300);
            if (_hints == 0 && sec > all / 3.0) { _hints = 1; Stage.Soon(); _ = TwitchHandler.SayInChatAsync($"💡 Hint: {Blanks(_title)}"); }
            else if (_hints == 1 && sec > all * 2 / 3.0 && !_artistDone && _artist.Length > 0) { _hints = 2; Stage.Soon(); _ = TwitchHandler.SayInChatAsync($"💡 It's by {_artist}"); _artistDone = true; }
            else if (sec > all) Reveal($"⏰ Nobody got it. It was {_title}{(_artist.Length > 0 ? $" by {_artist}" : "")}.");
        }

        public static void OnChat(string user, string message, bool staff)
        {
            if (message.Trim().Equals("!tune", StringComparison.OrdinalIgnoreCase)) { if (_on || Crowd.Data.Points.Count > 0) _ = TwitchHandler.SayInChatAsync(_on ? $"🎵 {Board(Game)}" : $"🏆 All time: {Board(Crowd.Data.Points)}"); return; }
            if (!Hiding || Crowd.KeyOf(GlobalObjects.CurrentSong) != _key || message.StartsWith('!')) return;
            // whoever asked for this song knows what it is
            if (GlobalObjects.ReqList.Any(r => r.Trackid == GlobalObjects.CurrentSong?.SongId && string.Equals(r.Requester, user, StringComparison.OrdinalIgnoreCase))) return;
            if (Fits(message, _title))
            {
                int p = (DateTime.UtcNow - _since).TotalSeconds < 20 ? 5 : 3; Give(user, p); _by = user; _pts = p;
                Status = $"{user} got song {_round}: {_title}.";
                Reveal($"🎉 {user} got it! {_title}{(_artist.Length > 0 ? $" by {_artist}" : "")}. +{p}, that's {Game[user]} now.");
            }
            else if (!_artistDone && Fits(message, _artist)) { _artistDone = true; Give(user, 1); Stage.Soon(); _ = TwitchHandler.SayInChatAsync($"👏 {user} knows the artist. +1. What's the song called?"); Crowd.Tell(); }
        }

        private static void Give(string user, int p) { Game[user] = Game.GetValueOrDefault(user) + p; Crowd.Data.Points[user] = Crowd.Data.Points.GetValueOrDefault(user) + p; Fans.Did(user, f => f.Quiz += p); }

        private static void Reveal(string say)
        {
            _shown = _key; Unhide(); _said = say; Stage.Soon(); _ = TwitchHandler.SayInChatAsync(say); Crowd.Save();
            if (_round >= Crowd.Data.Rounds) { _endAt = DateTime.UtcNow.AddSeconds(8); return; } // time for the last answer on screen
            if (Crowd.Data.TuneSkips) _skipAt = DateTime.UtcNow.AddSeconds(12); // long enough to sing along
        }

        // ----- telling right from wrong -----

        /// <summary>The name people would type: without "(Official Video)", "feat." and what else gets tacked on. Uploads often hold the artist in the title.</summary>
        internal static (string Title, string Artist) Split(string title, string artist)
        {
            string t = Regex.Replace(title ?? "", @"[\(\[\{].*?[\)\]\}]", " "); t = Regex.Replace(t, @"(?i)\s+(feat\.?|ft\.?|prod\.?|w/).*$", "").Trim(); if (t.Length == 0) t = title ?? "";
            string a = Regex.Replace(Regex.Split(artist ?? "", @"(?i),|&| x | feat\.? | ft\.? ")[0], @"(?i)\s*(- topic|vevo|official)$", "").Trim();
            string[] p = Regex.Split(t, @"\s+[-–—|]\s+");
            if (p.Length > 1 && p[0].Length > 0 && p[1].Length > 0) { bool first = Same(p[0], a) || !Same(p[1], a); (t, a) = first ? (p[1].Trim(), p[0].Trim()) : (p[0].Trim(), p[1].Trim()); }
            return (t, a);
        }
        private static bool Same(string a, string b) => Norm(a) == Norm(b);
        internal static string Norm(string s)
        {
            StringBuilder b = new(); foreach (char c in (s ?? "").Normalize(NormalizationForm.FormD)) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : c is '\'' or '’' or '.' ? "" : ' ');
            return Regex.Replace(Regex.Replace(b.ToString().Replace(" and ", " "), @"^(the|a) ", ""), @"\s+", " ").Trim();
        }
        /// <summary>Right, or a typo or two away from it, on its own or inside a sentence.</summary>
        internal static bool Fits(string guess, string answer)
        {
            string g = Norm(guess), a = Norm(answer); if (a.Length == 0 || g.Length == 0) return false;
            if (g == a || a.Length >= 4 && $" {g} ".Contains($" {a} ")) return true;
            return a.Length >= 5 && Math.Abs(g.Length - a.Length) <= 3 && Fuzz.Ratio(g, a) >= 85;
        }
        internal static string Blanks(string t) { bool start = true; StringBuilder b = new(); foreach (char c in t) { if (char.IsLetterOrDigit(c)) { b.Append(start ? c : '_'); start = false; } else { b.Append(c == ' ' ? "  " : c); start = c == ' '; } } return b.ToString(); }

        // ----- keeping the secret -----

        /// <summary>What a text file gets while it's a secret. The real text waits here.</summary>
        public static string File(string path, string real)
        {
            string name = Path.GetFileName(path ?? "").ToLowerInvariant();
            if (name is not ("streamify.txt" or "artist.txt" or "title.txt" or "url.txt")) return real;
            if (!Hiding) { Held.TryRemove(path, out _); return real; }
            Held[path] = real ?? ""; return name switch { "artist.txt" => Artist, "url.txt" => "", _ => Title };
        }
        public static string Cover(string path, string real) { if (Path.GetFileName(path) != "cover.png") return real; if (!Hiding) { Held.TryRemove(path, out _); return real; } Held[path] = real ?? ""; return ""; }
        public static SongUploadPayload Masked(SongUploadPayload p) => p == null || string.IsNullOrEmpty(p.Title) || !_on ? p
            // the song itself is out, but "up next" would give the following one away
            : $"{p.Artists}|{p.Title}" == _shown ? new SongUploadPayload { uuid = p.uuid, song = p.song, cover = p.cover, song_id = p.song_id, playertype = p.playertype, Artists = p.Artists, Title = p.Title, Requester = p.Requester, duration_ms = p.duration_ms, progress_ms = p.progress_ms, playing = p.playing }
            : new SongUploadPayload { uuid = p.uuid, song = Title, cover = "", song_id = "guess", playertype = p.playertype, Artists = Artist, Title = Title, Requester = "", duration_ms = p.duration_ms, progress_ms = p.progress_ms, playing = p.playing };

        private static void Unhide()
        {
            foreach (string path in Held.Keys.ToList())
                if (Held.TryRemove(path, out string real))
                    try { if (Path.GetFileName(path) == "cover.png") _ = IoManager.DownloadCover(real, path); else IoManager.WriteOutput(path, real); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Name that tune: {ex.Message}"); }
            StreamifyService.RefreshPlayback();
        }
    }

    /// <summary>Learns which songs chat enjoys, from how lively it gets while each one plays and what people say about it.</summary>
    internal static class SongLove
    {
        private static readonly Regex Good = new(@"\b(banger|slaps|tune|bop|goated|jam|vibes?|love (this|it)|this is fire|w song|catjam|pepejam|ratjam|vibepls|dance)\b|🔥|❤|🎶", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Bad = new(@"\b(skip (this|it)|trash|mid|l song|residentsleeper|awful|boring|change (it|this|the song))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static TrackInfo _s; private static string _key = ""; private static double _sum, _before; private static int _n, _good, _bad, _msgs;

        public static void OnChat(string m) { if (_key.Length == 0) return; if (!m.StartsWith('!')) _msgs++; if (Good.IsMatch(m)) _good++; else if (Bad.IsMatch(m)) _bad++; }

        public static void Tick()
        {
            TrackInfo now = GlobalObjects.CurrentSong; string k = Crowd.KeyOf(now);
            if (k != _key)
            {
                if (_key.Length > 0) { double? score = Finish(); HitOrMiss.End(_key, score); }
                _key = k; _s = now; _sum = 0; _n = _good = _bad = _msgs = 0; _before = Room.History.Count > 0 ? Room.History.TakeLast(180).Average() : 0;
                HitOrMiss.Begin(k, now?.Title, now?.Albums?.FirstOrDefault()?.Url);
            }
            if (k.Length > 0 && PlayerControls.LooksPlaying) { _sum += Room.Energy; _n++; }
        }

        /// <summary>50 is a song that changes nothing. Livelier chat and kind words push it up, the opposite pulls it down.</summary>
        internal static double Score(double during, double before, int good, int bad) => Math.Clamp(50 + (during - before) * 0.6 + Math.Min(40, good * 5) - Math.Min(45, bad * 7), 0, 100);

        private static double? Finish()
        {
            if (_n < 45 || _msgs < 3) return null; // too short, or nobody was there to say
            double score = Score(_sum / _n, _before, _good, _bad); Dictionary<string, LovedSong> all = Crowd.Data.Songs;
            if (!all.TryGetValue(_key, out LovedSong l)) all[_key] = l = new LovedSong { Title = _s.Title, Artist = _s.Artists ?? "" };
            l.Url = _s.Url ?? l.Url; l.Cover = _s.Albums?.FirstOrDefault()?.Url ?? l.Cover; l.Score = (l.Score * (l.Plays + 1) + score) / (l.Plays + 2); l.Plays++; l.Last = DateTime.Now; // one play never decides it
            if (all.Count > 1500) foreach (string old in all.OrderBy(x => x.Value.Last).Take(200).Select(x => x.Key).ToList()) all.Remove(old);
            Crowd.Save(); Logger.Info(LogSource.Core, $"Chat and \"{_s.Title}\": {score:0} (now {l.Score:0})"); return score;
        }

        public static double Of(string artist, string title) => Crowd.Data.Songs.TryGetValue($"{artist}|{title}", out LovedSong l) ? l.Score : 50;
        /// <summary>Loved songs come up more often, and one that empties the room hardly ever.</summary>
        public static SavedSong Pick(List<SavedSong> from)
        {
            List<(SavedSong S, double W)> w = from.Select(s => (s, Math.Pow(Math.Max(5, Of(s.Artist, s.Title)) / 50, 2.5))).ToList(); double r = Random.Shared.NextDouble() * w.Sum(x => x.W);
            foreach ((SavedSong s, double x) in w) if ((r -= x) <= 0) return s;
            return from.LastOrDefault();
        }
    }
}
