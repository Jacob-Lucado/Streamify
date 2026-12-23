using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Streamify.Models.Spotify;
using Streamify.Util.Configuration;
using Streamify.Util.Core.Actions;
using Streamify.Util.General;
using Streamify.Util.SoundCloud;
using Streamify.Views.WPFUI;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Streamify.Util.Core
{
    /// <summary>A voice command the streamer made: their words, and what it does.</summary>
    internal sealed class OwnCommand
    {
        /// <summary>What to say, without the wake word. Commas split different ways to say it.</summary>
        public string Say { get; set; } = "";
        /// <summary>The name of something the voice list can do, or #chat or #popup.</summary>
        public string Does { get; set; } = "";
        public string Text { get; set; } = "";
    }

    internal sealed class CoHostSettings
    {
        public List<OwnCommand> Own { get; set; } = [];
        public bool Voice { get; set; }
        public string Wake { get; set; } = "Streamify";
        /// <summary>How sure it has to be, in percent.</summary>
        public int Sure { get; set; } = 70;
        public bool VoicePop { get; set; } = true;
        /// <summary>The key or mouse button that has to be held to talk to it, as a Windows key number. 0 is always listening.</summary>
        public int Hold { get; set; }

        public bool Dj { get; set; }
        /// <summary>The favorites list for each mood. Empty means it doesn't add anything then.</summary>
        public string Calm { get; set; } = "";
        public string Steady { get; set; } = "";
        public string Hype { get; set; } = "";
        /// <summary>Lists for a game or an OBS scene. They go before the mood.</summary>
        public List<MusicRule> Rules { get; set; } = [];
        /// <summary>Chat picks between three of them instead of the DJ picking one.</summary>
        public bool Vote { get; set; }

        /// <summary>Marks the moment by itself when chat goes wild.</summary>
        public bool AutoMark { get; set; } = true;
        /// <summary>Says in chat what happened the last time a song played.</summary>
        public bool Memories { get; set; }
        /// <summary>Also saves the OBS replay buffer for every mark.</summary>
        public bool Replay { get; set; }
        public bool ModsMark { get; set; } = true;
        /// <summary>Says when the poster of a stream is ready.</summary>
        public bool Poster { get; set; } = true;
        /// <summary>The Discord webhook posters go to.</summary>
        public string PosterHook { get; set; } = "";
    }

    /// <summary>An extra pair of hands while live: voice control, a DJ that reads the room, and the moments worth keeping. Kept in cohost.json.</summary>
    internal static class CoHost
    {
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "cohost.json");
        private static readonly object LoadGate = new();
        private static CoHostSettings _s; private static DispatcherTimer _tick, _soon;

        public static CoHostSettings Current
        {
            get
            {
                if (_s != null) return _s;
                lock (LoadGate)
                {
                    if (_s != null) return _s;
                    CoHostSettings s = null;
                    try { if (File.Exists(FilePath)) s = JsonConvert.DeserializeObject<CoHostSettings>(File.ReadAllText(FilePath)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read cohost.json: {ex.Message}"); }
                    return _s = s ?? new CoHostSettings();
                }
            }
        }
        public static void Save()
        {
            try { File.WriteAllText(FilePath, JsonConvert.SerializeObject(Current, Formatting.Indented)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save cohost.json: {ex.Message}"); }
            Voice.Apply();
        }

        public static void Start()
        {
            if (_tick != null) return;
            _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; _tick.Tick += (_, _) => { Room.Tick(); Crowd.Tick(); Follow.Tick(); Plan.Tick(); Memories.Tick(); Dj.Tick(); }; _tick.Start();
            // a new sound, counter, list or Action can be said right away
            _soon = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) }; _soon.Tick += (_, _) => { _soon.Stop(); Voice.Apply(); };
            void Soon() { if (Current.Voice) Application.Current?.Dispatcher.BeginInvoke(() => { _soon.Stop(); _soon.Start(); }); }
            Soundboard.Changed += Soon; Counters.Changed += Soon; Favorites.Changed += Soon; ActionEngine.Changed += Soon;
            Moments.Start(); Follow.Start(); Voice.Apply();
        }
        public static void Stop() { _tick?.Stop(); Voice.Stop(); Moments.Save(); Fans.Save(); }
    }

    /// <summary>How lively the stream is right now, from 0 to 100, compared to how it usually is on this channel today.</summary>
    internal static class Room
    {
        private static readonly object Gate = new();
        private static readonly Queue<(DateTime At, double Weight, string User)> Chat = new();
        private static double _boost; private static DateTime _since = DateTime.UtcNow; private static string _next = "";
        public static double Energy { get; private set; }
        /// <summary>How many people chatted in the last fifteen minutes.</summary>
        public static int People { get { lock (Gate) return Chat.Select(c => c.User).Distinct(StringComparer.OrdinalIgnoreCase).Count(); } }
        /// <summary>"calm", "steady" or "hype".</summary>
        public static string Mood { get; private set; } = "calm";
        public static int PerMinute { get; private set; }
        public static readonly List<double> History = [];
        public static event Action Changed;

        public static void OnChat(string user, string message)
        {
            message ??= ""; if (message.StartsWith('!')) return; // commands aren't excitement
            int letters = message.Count(char.IsLetter);
            double w = 1 + (letters > 3 && message.Count(char.IsUpper) > letters * 0.7 ? 0.5 : 0) + (message.Contains("!!") ? 0.3 : 0);
            lock (Gate) Chat.Enqueue((DateTime.UtcNow, w, user ?? ""));
        }

        public static void OnEvent(string kind, Dictionary<string, string> a)
        {
            double b = kind switch { "raid" => 60, "giftsub" => 35, "sub" or "resub" => 22, "cheer" => 18, "follow" => 6, _ => 0 };
            if (b > 0) lock (Gate) _boost = Math.Min(80, _boost + b);
            if (b > 0) Application.Current?.Dispatcher.BeginInvoke(() => Boss.OnEvent(kind, a));
        }

        /// <summary>The whole sum, apart from the clock, so it can be checked: messages in the last minute against the usual, plus events.</summary>
        internal static double Score(double lastMinute, int people, double usual, double boost)
        {
            usual = Math.Max(4, usual);
            double r = lastMinute / usual;
            if (people < 3) r = Math.Min(r, 1.2); // one person typing a lot isn't a crowd
            double chat = r <= 1 ? 45 * r : r <= 3 ? 45 + (r - 1) * 25 : 95 + Math.Min(5, r - 3);
            return Math.Clamp(chat + boost, 0, 100);
        }

        public static void Tick()
        {
            DateTime now = DateTime.UtcNow; double minute, usual; int people, count;
            lock (Gate)
            {
                while (Chat.Count > 0 && now - Chat.Peek().At > TimeSpan.FromMinutes(15)) Chat.Dequeue();
                List<(DateTime At, double Weight, string User)> last = Chat.Where(c => now - c.At <= TimeSpan.FromSeconds(60)).ToList();
                minute = last.Sum(c => c.Weight); people = last.Select(c => c.User).Distinct(StringComparer.OrdinalIgnoreCase).Count(); count = last.Count;
                double old = Chat.Where(c => now - c.At > TimeSpan.FromSeconds(60)).Sum(c => c.Weight), span = Chat.Count > 0 ? Math.Clamp((now - Chat.Peek().At).TotalMinutes - 1, 1, 14) : 1;
                usual = old / span; _boost *= 0.985; // half of it is gone in about 45 seconds
                if (_boost < 0.5) _boost = 0;
            }
            Energy += (Score(minute, people, usual, _boost) - Energy) * 0.25; PerMinute = count;
            History.Add(Energy); if (History.Count > 600) History.RemoveAt(0);

            // a mood has to last a little, and each one needs a clear step to leave, so it doesn't flicker
            string m = Mood switch { "calm" => Energy > 32 ? Energy > 70 ? "hype" : "steady" : "calm", "hype" => Energy < 55 ? Energy < 22 ? "calm" : "steady" : "hype", _ => Energy > 70 ? "hype" : Energy < 22 ? "calm" : "steady" };
            if (m != _next) { _next = m; _since = now; }
            if (m != Mood && now - _since >= TimeSpan.FromSeconds(m == "hype" ? 4 : 20))
            {
                Mood = m; ActionEngine.AddFeed(m == "hype" ? "🔥" : m == "calm" ? "🌙" : "🙂", $"The room is {m}", $"{count} messages in the last minute");
                ActionEngine.Fire("mood", new Dictionary<string, string> { ["mood"] = m });
                if (m == "hype" && CoHost.Current.AutoMark) Moments.Mark("Chat went wild", auto: true);
            }
            // one reading every half a minute for the poster
            if (Moments.Now is { } log) { int want = (int)((DateTime.Now - log.Started).TotalSeconds / 30); if (log.Room.Count < want && want < 6000) { while (log.Room.Count < want) log.Room.Add((int)Energy); if (log.Room.Count % 4 == 0) Moments.Save(); } }
            Changed?.Invoke();
        }
    }

    /// <summary>Adds the next song from the streamer's own lists, picked by the mood. Song requests always come first.</summary>
    internal static class Dj
    {
        private static string _doneFor = ""; private static bool _busy;
        private static readonly List<string> Lately = [];
        public static string Said { get; private set; } = "";

        public static string ListFor(string mood) => Plan.HasMusic ? Plan.Now.List : Follow.Active is { List.Length: > 0 } r ? r.List : mood switch { "hype" => CoHost.Current.Hype, "calm" => CoHost.Current.Calm, _ => CoHost.Current.Steady } ?? "";

        public static void Tick()
        {
            if (!CoHost.Current.Dj && !Plan.HasMusic || _busy || !QueueAdd.Supported) return;
            TrackInfo s = GlobalObjects.CurrentSong;
            if (string.IsNullOrWhiteSpace(s?.Title) || s.DurationTotal <= 0) return;
            string key = $"{s.Artists}|{s.Title}"; int left = s.DurationTotal - LyricsService.PositionMs();
            bool vote = CoHost.Current.Vote && !NameTune.On;
            if (key == _doneFor || left > (vote ? 55_000 : 25_000) || left < 2_000 || !PlayerControls.LooksPlaying) return;
            _doneFor = key;
            // someone's request is next already
            if (GlobalObjects.ReqList.Any(r => r.Trackid != s.SongId)) return;
            string list = ListFor(Room.Mood);
            if (vote && list.Length > 0 && left > 25_000 && NextVote.Start(Math.Min(30, left / 1000 - 14))) return;
            if (list.Length > 0) _ = QueueFrom(list, Why());
        }
        private static string Why() => Plan.HasMusic ? $"{Plan.Now.Name} is on" : Follow.Active is { List.Length: > 0 } r ? r.Kind == "scene" ? $"The {r.Name} scene is live" : $"{r.Name} is open" : $"The room is {Room.Mood}";

        /// <summary>A game opened or a scene went live that wants its music now. Someone's request never gets skipped for it.</summary>
        public static async Task SwitchTo(MusicRule r, bool plan = false)
        {
            if (Plan.HasMusic && !plan) return; // the plan decides
            if (_busy || !QueueAdd.Supported || NameTune.On || NextVote.On || !PlayerControls.LooksPlaying || GlobalObjects.ReqList.Count > 0) return;
            if (!await QueueFrom(r.List, Why())) return;
            await Task.Delay(1500); // players need a moment before the new song is next in line
            if (plan ? Plan.Now?.List == r.List : ReferenceEquals(Follow.Active, r)) await PlayerControls.SkipAsync();
        }

        /// <summary>Songs that could come next from a list, without the last few.</summary>
        public static List<SavedSong> Choices(string list)
        {
            List<SavedSong> can = Favorites.In(list).Where(QueueAdd.CanAdd).ToList(), fresh = can.Where(x => !Lately.Contains(x.Text) && Crowd.KeyOf(GlobalObjects.CurrentSong) != $"{x.Artist}|{x.Title}").ToList();
            return fresh.Count >= 2 ? fresh : can;
        }
        public static void Remember(SavedSong s) { Lately.Add(s.Text); while (Lately.Count > 15) Lately.RemoveAt(0); }

        public static async Task<bool> QueueFrom(string list, string why = "")
        {
            _busy = true;
            try
            {
                List<SavedSong> can = Favorites.In(list).Where(QueueAdd.CanAdd).ToList();
                if (can.Count == 0) { Said = $"Nothing on {list} can play on this source."; return false; }
                // not one of the last ones again, unless the list is that short
                SavedSong pick = SongLove.Pick(can.Where(x => !Lately.Contains(x.Text)).ToList()) ?? can[Random.Shared.Next(can.Count)];
                Lately.Add(pick.Text); while (Lately.Count > Math.Min(15, Math.Max(1, can.Count - 1))) Lately.RemoveAt(0);
                string answer = await QueueAdd.AddAsync(pick);
                Said = $"{pick.Text}, from {list}{(why.Length > 0 ? $". {why}." : ".")}";
                ActionEngine.AddFeed("🎧", $"DJ picked {pick.Title}", why.Length > 0 ? $"{why}, from {list}" : $"from {list}");
                Logger.Info(LogSource.Core, $"DJ: {pick.Text} from {list} ({why}): {answer}");
                return true;
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"DJ: {ex.Message}"); return false; }
            finally { _busy = false; }
        }
    }

    internal sealed class Moment
    {
        /// <summary>Seconds since the stream started.</summary>
        public double At { get; set; }
        /// <summary>"song", "mark" or "auto".</summary>
        public string Kind { get; set; } = "mark";
        public string Text { get; set; } = "";
        public string Cover { get; set; } = "";
        [JsonIgnore] public string Time => Moments.Clock(At);
    }
    internal sealed class StreamLog { public DateTime Started { get; set; } = DateTime.Now; public DateTime? Ended { get; set; } public List<Moment> Items { get; set; } = [];
        /// <summary>A real stream, not a log started by hand. Only those count for streaks.</summary>
        public bool Live { get; set; }
        public int Messages { get; set; } public int People { get; set; } public int NewPeople { get; set; }
        /// <summary>How lively it was, every half a minute.</summary>
        public List<int> Room { get; set; } = [];
        public int Bosses { get; set; } public string Hero { get; set; } = ""; public string Quiz { get; set; } = "";
    }

    /// <summary>
    /// The log of a stream: every song and every moment worth finding again, with the time it happened. Afterward it's ready to
    /// paste as YouTube chapters. One file per stream in the moments folder. Use it on the UI thread.
    /// </summary>
    internal static class Moments
    {
        public static StreamLog Now { get; private set; }
        public static event Action Changed;
        private static string _file; private static bool _synced;
        private static string Folder => Path.Combine(AppPaths.GetDataDirectory(), "moments");
        public static string Clock(double seconds) { TimeSpan t = TimeSpan.FromSeconds(Math.Max(0, seconds)); return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{t.Minutes}:{t:ss}"; }

        /// <summary>Carries on with a log from a moment ago, for when Streamify restarts in the middle of a stream.</summary>
        public static void Start()
        {
            (string file, StreamLog log) = Past().FirstOrDefault();
            if (log != null && log.Ended == null) { if (DateTime.Now - File.GetLastWriteTime(file) < TimeSpan.FromMinutes(30)) { Now = log; _file = file; } else { log.Ended = File.GetLastWriteTime(file); Write(file, log); } }
            if (Now == null && Settings.IsLive) Begin();
        }

        public static void Begin()
        {
            if (Now != null) { if (Settings.IsLive && !Now.Live) { Now.Live = true; Fans.NewStream(Now.Started); Save(); } return; }
            // the stream dropped for a moment: that's still the same one
            (string file, StreamLog last) = Past().FirstOrDefault();
            if (last is { Live: true, Ended: { } ended } && Settings.IsLive && DateTime.Now - ended < TimeSpan.FromMinutes(15)) { last.Ended = null; Now = last; _file = file; Save(); Changed?.Invoke(); return; }
            Now = new StreamLog { Live = Settings.IsLive }; if (Now.Live) Fans.NewStream(Now.Started); _synced = false; _file = Path.Combine(Folder, $"{Now.Started:yyyy-MM-dd HH.mm.ss}.json");
            if (GlobalObjects.CurrentSong is { Title.Length: > 0 } s && PlayerControls.LooksPlaying) Now.Items.Add(new Moment { At = 0, Kind = "song", Text = Name(s), Cover = Art(s) });
            Save(); Changed?.Invoke(); _ = Sync();
        }
        public static void End() { if (Now == null) return; Now.Ended = DateTime.Now; Save(); bool worth = Now.Items.Count(m => m.Kind == "song") >= 3 && Now.Ended - Now.Started > TimeSpan.FromMinutes(10); Now = null; Changed?.Invoke();
            if (worth && CoHost.Current.Poster) PopUpWindow.Show("That's a wrap", "Your stream poster is ready", "It's on the Co-host page", null);
        }
        private static string Art(TrackInfo s) => s.Albums?.FirstOrDefault()?.Url is { } u && u.StartsWith("https://") ? u : "";

        // OBS knows exactly how long it's been streaming or recording, which beats when Twitch said so
        private static async Task Sync()
        {
            if (_synced || !Obs.Connected || Now is not { } log) return;
            try
            {
                foreach (string ask in new[] { "GetStreamStatus", "GetRecordStatus" })
                {
                    JObject r = await Obs.Request(ask);
                    if ((bool?)r["outputActive"] != true || (double?)r["outputDuration"] is not { } ms || ms <= 0) continue;
                    DateTime real = DateTime.Now.AddMilliseconds(-ms); double off = (log.Started - real).TotalSeconds;
                    if (Math.Abs(off) > 1) { foreach (Moment m in log.Items.Where(m => m.At > 0)) m.At = Math.Max(0, m.At + off); log.Started = real; }
                    _synced = true; Save(); Changed?.Invoke(); return;
                }
            }
            catch (Exception ex) { Logger.Debug(LogSource.Core, $"Stream time from OBS: {ex.Message}"); }
        }

        private static string Name(TrackInfo s) => string.IsNullOrWhiteSpace(s.Artists) ? s.Title : $"{s.Artists} - {s.Title}";
        public static void OnSong(TrackInfo s)
        {
            if (Now == null || string.IsNullOrWhiteSpace(s?.Title)) return;
            Now.Items.Add(new Moment { At = (DateTime.Now - Now.Started).TotalSeconds, Kind = "song", Text = Name(s), Cover = Art(s) }); Save(); Changed?.Invoke(); _ = Sync();
        }

        /// <summary>Keeps this moment. When no stream is being logged, this starts a log, so a mark is never lost.</summary>
        /// <summary>A chapter without the pop-up and the replay, like a game that was opened. Only while a stream is being logged.</summary>
        public static void Note(string text)
        {
            if (Now == null || Now.Items.LastOrDefault(m => m.Kind == "mark")?.Text == text) return;
            Now.Items.Add(new Moment { At = Math.Max(0, (DateTime.Now - Now.Started).TotalSeconds), Kind = "mark", Text = text }); Save(); Changed?.Invoke();
        }

        public static void Mark(string text, bool auto = false)
        {
            if (Now == null) { if (auto) return; Begin(); }
            double at = (DateTime.Now - Now.Started).TotalSeconds;
            if (auto && Now.Items.Any(m => m.Kind != "song" && at - m.At < 180)) return; // still the same moment
            // whatever was worth marking already happened, so it starts a little earlier
            Now.Items.Add(new Moment { At = Math.Max(0, at - (auto ? 20 : 10)), Kind = auto ? "auto" : "mark", Text = text }); Save(); Changed?.Invoke();
            ActionEngine.AddFeed("📌", text, Clock(at)); if (!auto) PopUpWindow.Show("Moment kept", text, Clock(at), null);
            _ = After();
            async Task After()
            {
                await Sync();
                if (!CoHost.Current.Replay || !Obs.Connected) return;
                if (auto) await Task.Delay(4000); // the best part is often a second later
                try { await Obs.Replay(); ActionEngine.AddFeed("🎬", "OBS saved the replay"); } catch (Exception ex) { ActionEngine.AddFeed("⚠", "OBS didn't save the replay", ex.Message + " Start the replay buffer in OBS first."); }
            }
        }

        /// <summary>"!moment that jump" from a mod.</summary>
        public static void OnChat(string user, string message, bool mod, bool broadcaster)
        {
            if (!(broadcaster || mod && CoHost.Current.ModsMark) || message == null || !(message.Equals("!moment", StringComparison.OrdinalIgnoreCase) || message.StartsWith("!moment ", StringComparison.OrdinalIgnoreCase))) return;
            string t = message.Length > 8 ? message[8..].Trim() : ""; if (t.Length > 80) t = t[..80];
            Application.Current?.Dispatcher.BeginInvoke(() => { if (Now != null) Mark(t.Length > 0 ? t : $"Marked by {user}"); });
        }

        public static void Rename(StreamLog log, Moment m, string text) { m.Text = text; Keep(log); }
        public static void Remove(StreamLog log, Moment m) { log.Items.Remove(m); Keep(log); }
        private static void Keep(StreamLog log) { if (log == Now) Save(); else if (Past().FirstOrDefault(p => p.Log.Started == log.Started).File is { } f) Write(f, log); Changed?.Invoke(); }

        // ----- saving and sharing -----
        public static void Save() { if (Now != null) Write(_file, Now); }
        private static void Write(string file, StreamLog log) { try { Directory.CreateDirectory(Folder); File.WriteAllText(file, JsonConvert.SerializeObject(log, Formatting.Indented)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save the stream log: {ex.Message}"); } }
        public static List<(string File, StreamLog Log)> Past(int most = 30)
        {
            List<(string, StreamLog)> l = [];
            try { if (Directory.Exists(Folder)) foreach (string f in Directory.GetFiles(Folder, "*.json").OrderByDescending(f => f, StringComparer.Ordinal).Take(most)) { try { if (JsonConvert.DeserializeObject<StreamLog>(File.ReadAllText(f)) is { Items: not null } log) l.Add((f, log)); } catch { } } } catch { }
            return l;
        }

        /// <summary>YouTube wants chapters to start at 0:00, at least three of them, and ten seconds between them.</summary>
        public static string Chapters(StreamLog log, bool songs)
        {
            List<Moment> all = log.Items.Where(m => songs || m.Kind != "song").OrderBy(m => m.At).ToList(); StringBuilder b = new(); double last = -10;
            if (all.Count == 0 || all[0].At >= 10) { b.AppendLine("0:00 Start"); last = 0; }
            foreach (Moment m in all)
            {
                if (m.At - last < 10 && last >= 0) continue;
                last = b.Length == 0 ? 0 : m.At; b.AppendLine($"{Clock(last)} {m.Text}");
            }
            return b.ToString().TrimEnd();
        }
        public static string Songs(StreamLog log) => string.Join(Environment.NewLine, log.Items.Where(m => m.Kind == "song").OrderBy(m => m.At).Select(m => $"{m.Time} {m.Text}"));
    }
}
