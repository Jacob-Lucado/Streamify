using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Streamify.Mac
{
    public sealed class Request
    {
        public string TrackId = "", Title = "", Artist = "", Cover = "", Length = "", Requester = "", Login = "";
        public int LengthMs, QueueId;
        public bool Skip; // the requester said !wrongsong: skip it when it comes on
    }

    /// <summary>The heart of the app: watches the song, keeps the site in sync, and handles requests and chat commands.</summary>
    public sealed class Engine
    {
        public Config Cfg { get; } = Config.Load();
        public Svc Svc { get; }
        public Spotify Spotify { get; }
        public TwitchChat Chat { get; }

        public Track Current { get; private set; }
        public string Status { get; private set; } = "";
        public event Action Changed;      // the song, sign-in or a connection changed
        public event Action QueueChanged;

        private readonly List<Request> _queue = new();
        private readonly object _qLock = new();
        public List<Request> Queue { get { lock (_qLock) return _queue.ToList(); } }

        private string _sentKey = "";
        private bool _sentPlaying;
        private int _sentPos;
        private DateTime _sentAt = DateTime.MinValue;
        private bool _uploadFailed;
        private readonly CancellationTokenSource _stop = new();

        public Engine()
        {
            Svc = new Svc(Cfg);
            Spotify = new Spotify(Cfg);
            Chat = new TwitchChat(Cfg);
            Svc.SignedOut += () => Changed?.Invoke();
            Spotify.Changed += () => Changed?.Invoke();
            Chat.Changed += () => Changed?.Invoke();
            Chat.Message += m => _ = OnChatAsync(m);
        }

        public void Start()
        {
            _ = Task.Run(async () =>
            {
                await Svc.EnsureAuthAsync();
                await Spotify.ResumeAsync();
                await Chat.StartAsync();
                Changed?.Invoke();
            });
            _ = Task.Run(() => SongLoopAsync(_stop.Token));
            _ = Task.Run(() => WebRequestLoopAsync(_stop.Token));
        }

        public void Shutdown() { _stop.Cancel(); Chat.Stop(); }

        // ----- the song -----
        private async Task SongLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try { await TickAsync(); }
                catch (Exception e) { Log.Write("Song check failed: " + e.Message); }
                try { await Task.Delay(1000, ct); } catch { return; }
            }
        }

        private async Task TickAsync()
        {
            await RadioTurnsAsync();
            var t = await NowPlaying.ReadAsync(Cfg.Source);
            var before = Current;
            Current = t;
            bool songChanged = (t?.Key ?? "") != (before?.Key ?? "");
            if (songChanged && t != null) await OnSongStartedAsync(t);

            if (!Svc.SignedIn) Status = "Sign in so your overlays get the song.";
            else if (t == null) Status = "Nothing playing right now.";
            else Status = _uploadFailed ? "Couldn't reach steamvaluechecker.com. Trying again…" : "Live on your overlays.";

            if (t == null && NowPlaying.Blocked.Length > 0) Status = "macOS is blocking Streamify from seeing your music. Turn it on in System Settings, Privacy & Security, Automation.";

            if (Svc.SignedIn && t != null) { _gone = 0; await SyncAsync(t); }
            // The player closed or stopped: tell the overlays, or they'd show the last song forever. Two misses in a row, since a check can come back empty.
            else if (Svc.SignedIn && _sentPlaying && _last != null && ++_gone >= 2) { _last.Playing = false; await SyncAsync(_last); }
            Changed?.Invoke();
        }

        private Track _last;          // the song last sent to the site
        private Request _playing;     // the request that's on right now, so its requester shows on the overlays
        private int _gone, _fails;
        private DateTime _retryAt = DateTime.MinValue;

        /// <summary>Sends the song when it changes, pauses, jumps, or every minute so the overlays never drift.</summary>
        private async Task SyncAsync(Track t)
        {
            int expected = _sentPos + (_sentPlaying ? (int)(DateTime.UtcNow - _sentAt).TotalMilliseconds : 0);
            bool jumped = t.DurationMs > 0 && Math.Abs(expected - t.PositionMs) > 2500;
            bool due = t.Key != _sentKey || t.Playing != _sentPlaying || jumped || _uploadFailed || DateTime.UtcNow - _sentAt > TimeSpan.FromSeconds(60);
            if (!due || DateTime.UtcNow < _retryAt) return;

            Request req, next;
            lock (_qLock) { req = _playing?.TrackId == t.Id ? _playing : _queue.FirstOrDefault(r => r.TrackId == t.Id); next = _queue.FirstOrDefault(r => r != req); }
            var payload = new Dictionary<string, object>
            {
                ["uuid"] = Svc.Uuid,
                ["song"] = t.Artist.Length > 0 ? $"{t.Artist} - {t.Title}" : t.Title,
                ["cover"] = t.Cover,
                ["song_id"] = t.Id,
                ["playertype"] = t.Player,
                ["Artists"] = t.Artist,
                ["Title"] = t.Title,
                ["Requester"] = req?.Requester ?? "",
                ["duration_ms"] = t.DurationMs,
                ["progress_ms"] = t.PositionMs,
                ["playing"] = t.Playing ? 1 : 0,
                ["next"] = next == null ? null : new { queueid = next.QueueId, trackid = next.TrackId, artist = next.Artist, title = next.Title, length = next.Length, requester = next.Requester, albumcover = next.Cover }
            };
            bool ok = await Svc.PostSongAsync(payload);
            _uploadFailed = !ok;
            // the site is down or busy: try again after 2, 4, 8… up to 30 seconds instead of every second
            _fails = ok ? 0 : Math.Min(_fails + 1, 5);
            _retryAt = ok ? DateTime.MinValue : DateTime.UtcNow.AddSeconds(Math.Min(30, 1 << _fails));
            if (ok) { _last = t; _sentKey = t.Key; _sentPlaying = t.Playing; _sentPos = t.PositionMs; _sentAt = DateTime.UtcNow; }
        }

        private Request _guest; private DateTime _guestAt;
        /// <summary>A request on the radio: the station fades out, Spotify plays the song, and the station fades back in.</summary>
        private async Task RadioTurnsAsync()
        {
            if (!MacRadio.On) { if (_guest != null) { _guest = null; MacRadio.Hush(false); } return; }
            if (_guest is { } g)
            {
                double at = (DateTime.UtcNow - _guestAt).TotalMilliseconds; var t = await NowPlaying.SpotifyAsync();
                bool over = at > g.LengthMs + 15_000 || at > 4000 && t != null && (t.Id != g.TrackId || !t.Playing && t.PositionMs < 500 || t.DurationMs > 0 && t.DurationMs - t.PositionMs < 1300) || t == null && at > g.LengthMs;
                if (!over) return;
                await Spotify.PauseAsync(); _guest = null;
            }
            Request next; lock (_qLock) next = _queue.FirstOrDefault(r => !_skipLater.Contains(r.TrackId));
            if (next == null) { if (MacRadio.Hushed) await MacRadio.FadeAsync(true); return; }
            if (!MacRadio.Hushed) await MacRadio.FadeAsync(false);
            if (await Spotify.PlayAsync(next.TrackId)) { _guest = next; _guestAt = DateTime.UtcNow; return; }
            lock (_qLock) _queue.Remove(next); QueueChanged?.Invoke(); await Svc.MarkPlayedAsync(next.QueueId);
            if (Chat.Connected) await Chat.SayAsync($"@{next.Requester} Spotify isn't open on any device, so \"{next.Title}\" can't play."); await MacRadio.FadeAsync(true);
        }

        private async Task OnSongStartedAsync(Track t)
        {
            Request req;
            lock (_qLock) req = _queue.FirstOrDefault(r => r.TrackId == t.Id && t.Player == "Spotify");
            _playing = req;
            if (req == null) return;
            lock (_qLock) _queue.Remove(req);
            QueueChanged?.Invoke();
            await Svc.MarkPlayedAsync(req.QueueId);
        }

        // ----- requests -----
        /// <summary>Finds and queues a song. Returns what to tell the requester.</summary>
        public async Task<string> RequestAsync(string query, string requester, string login, bool isBoss)
        {
            if (!Spotify.Connected) return "Song requests need Spotify connected in Streamify.";
            if (string.IsNullOrWhiteSpace(query)) return $"Add a song name or a Spotify link after {Cfg.RequestCmd}.";
            if (!isBoss)
            {
                int mine; lock (_qLock) mine = _queue.Count(r => r.Login == login);
                if (mine >= Math.Max(1, Cfg.MaxPerUser)) return $"You already have {mine} in the queue. Wait for one to play.";
            }
            SpotifyAPI.Web.FullTrack found;
            try { found = await Spotify.FindAsync(query); }
            catch (Exception e) { Log.Write("Spotify search failed: " + e.Message); return "Spotify didn't answer. Try again in a moment."; }
            if (found == null) return $"Couldn't find \"{query.Trim()}\" on Spotify.";
            if (!isBoss && found.DurationMs > Cfg.MaxMinutes * 60_000) return $"That one's longer than {Cfg.MaxMinutes} minutes.";
            lock (_qLock) if (_queue.Any(r => r.TrackId == found.Id)) return "That song's already in the queue.";

            // on the radio it waits here, and plays between the station's songs
            if (!MacRadio.On) try { await Spotify.AddToQueueAsync(found.Id); }
            catch (Exception e)
            {
                Log.Write("Couldn't add to the Spotify queue: " + e.Message);
                return e.Message.Contains("NO_ACTIVE_DEVICE", StringComparison.OrdinalIgnoreCase) || e.Message.Contains("active device", StringComparison.OrdinalIgnoreCase)
                    ? "Spotify isn't playing on any device right now, so the song can't be queued."
                    : "Spotify wouldn't add that song. Try another.";
            }
            var r = new Request
            {
                TrackId = found.Id, Title = found.Name, Artist = Spotify.Artists(found), Cover = Spotify.Cover(found),
                LengthMs = found.DurationMs, Length = Spotify.Length(found.DurationMs), Requester = requester, Login = login
            };
            lock (_qLock) _queue.Add(r);
            QueueChanged?.Invoke();
            r.QueueId = await Svc.PostQueueAsync(r);
            _sentAt = DateTime.MinValue; // send "up next" right away
            int pos; lock (_qLock) pos = _queue.IndexOf(r) + 1;
            return $"Added {r.Artist} - {r.Title} ({r.Length}). It's #{pos} in the queue.";
        }

        public async Task RemoveAsync(Request r)
        {
            lock (_qLock) if (!_queue.Remove(r)) return;
            r.Skip = true;
            QueueChanged?.Invoke();
            await Svc.MarkPlayedAsync(r.QueueId);
            // Spotify can't take a song back out of its queue, so remember to skip it if it comes on
            lock (_qLock) _skipLater.Add(r.TrackId);
        }
        private readonly HashSet<string> _skipLater = new();

        private async Task WebRequestLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    if (Svc.SignedIn && Cfg.WebRequests && Spotify.Connected)
                        foreach (var (id, track, by) in await Svc.TakeWebRequestsAsync())
                        {
                            string answer = await RequestAsync(track, by, "web:" + by.ToLowerInvariant(), false);
                            bool ok = answer.StartsWith("Added", StringComparison.Ordinal);
                            await Svc.ReportWebRequestAsync(id, ok, answer);
                            if (ok && Chat.Connected) await Chat.SayAsync($"{by} requested {answer[6..].Split(" (")[0]} from the request page.");
                        }
                    // a removed song that came on anyway gets skipped
                    var cur = Current;
                    bool skip; lock (_qLock) skip = cur != null && cur.Player == "Spotify" && _skipLater.Remove(cur.Id);
                    if (skip) await Spotify.SkipAsync();
                }
                catch (Exception e) { Log.Write("Web requests check failed: " + e.Message); }
                try { await Task.Delay(4000, ct); } catch { return; }
            }
        }

        // ----- chat commands -----
        private async Task OnChatAsync(ChatMessage m)
        {
            string text = m.Text, lower = text.ToLowerInvariant();
            bool boss = m.Broadcaster || m.Mod;
            string cmd = lower.Split(' ')[0], arg = text.Length > cmd.Length ? text[cmd.Length..].Trim() : "";

            if (Cfg.ChatRequests && cmd == Cfg.RequestCmd.ToLowerInvariant())
                await Chat.SayAsync($"@{m.Name} " + await RequestAsync(arg, m.Name, m.Login, boss), m.Id);
            else if (cmd == "!song")
            {
                var t = Current;
                await Chat.SayAsync(t == null ? $"@{m.Name} Nothing's playing right now." : $"@{m.Name} Now playing: {(t.Artist.Length > 0 ? t.Artist + " - " : "")}{t.Title}", m.Id);
            }
            else if (cmd == "!lyrics") await Chat.SayAsync($"@{m.Name} " + await LyricLineAsync(), m.Id);
            else if (cmd == "!queue")
            {
                var q = Queue;
                await Chat.SayAsync(q.Count == 0 ? $"@{m.Name} The queue's empty. Request with {Cfg.RequestCmd}!" :
                    $"@{m.Name} Up next: " + string.Join(" | ", q.Take(3).Select((r, i) => $"{i + 1}. {r.Title} ({r.Requester})")) + (q.Count > 3 ? $" and {q.Count - 3} more" : ""), m.Id);
            }
            else if (cmd == "!wrongsong" || cmd == "!remove")
            {
                Request mine; lock (_qLock) mine = _queue.LastOrDefault(r => r.Login == m.Login);
                if (mine == null) { await Chat.SayAsync($"@{m.Name} You don't have a song in the queue.", m.Id); return; }
                await RemoveAsync(mine);
                await Chat.SayAsync($"@{m.Name} Took out {mine.Title}.", m.Id);
            }
            else if (cmd == "!skip" && boss && MacRadio.On && !MacRadio.Hushed)
                await Chat.SayAsync(await MacRadio.StepAsync(1) ? $"Now on {MacRadio.Station?.Name}." : "There's no other station to go to.", m.Id);
            else if (cmd == "!skip" && boss && _guest != null) { _guestAt = DateTime.MinValue; await Chat.SayAsync("Skipped.", m.Id); }
            else if (cmd == "!skip" && boss)
                await Chat.SayAsync(await Spotify.SkipAsync() ? "Skipped." : "Couldn't skip (Spotify needs to be connected).", m.Id);
        }

        private async Task<string> LyricLineAsync()
        {
            var t = Current;
            if (t == null) return "Nothing's playing right now.";
            var lines = await Svc.LyricsAsync();
            if (lines.Count == 0) return "No lyrics for this one.";
            int pos = t.PositionMs, i = lines.FindLastIndex(l => l.ms <= pos);
            string line = i >= 0 ? lines[i].text : lines[0].text;
            return string.IsNullOrWhiteSpace(line) ? "♪ (instrumental) ♪" : $"♪ {line} ♪";
        }
    }
}
