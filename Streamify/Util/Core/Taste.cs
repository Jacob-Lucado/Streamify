using Streamify.Models;
using Streamify.Util.Core.Twitch;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Streamify.Util.Core
{
    /// <summary>
    /// "!taste": how close a viewer's requests are to the streamer's own music, by artist and by genre. "!twin": the viewer whose taste is
    /// closest to theirs. Their last requests are kept with the regulars, only on this PC.
    /// </summary>
    internal static class Taste
    {
        private static readonly Dictionary<string, DateTime> Asked = new(StringComparer.OrdinalIgnoreCase); private static HashSet<string> _artists = []; private static Dictionary<string, double> _genres = []; private static DateTime _read;

        /// <summary>A viewer's request got in.</summary>
        public static void Remember(RequestObject r)
        {
            string a = QueueRules.ArtistOf(r.Artist, r.Title); if (a.Length == 0 || r.PlayerType == nameof(Enums.RequestPlayerType.Video)) return;
            Fans.Did(r.Requester, f => { f.Asked.Add(a); if (f.Asked.Count > 40) f.Asked.RemoveAt(0); }); _ = Learn(r.Requester, r.Artist, r.Title);
        }
        private static async Task Learn(string who, string artist, string title) { if (await SongFacts.FindAsync(artist, title) is { Found: true, Genre.Length: > 0 } f) System.Windows.Application.Current?.Dispatcher.Invoke(() => Fans.Did(who, x => { x.Genres.Add(f.Genre); if (x.Genres.Count > 40) x.Genres.RemoveAt(0); })); }

        private static async Task ReadOwn()
        {
            if (DateTime.UtcNow - _read < TimeSpan.FromMinutes(10)) return; _read = DateTime.UtcNow; List<(string Artist, string Title)> own = (await SongLibrary.EverythingAsync()).Select(s => (s.Artist, s.Title)).ToList();
            await Task.Run(() => { _artists = own.Select(s => QueueRules.Letters(QueueRules.ArtistOf(s.Artist, s.Title))).Where(x => x.Length > 1).ToHashSet(); List<string> g = own.Select(s => SongFacts.GenreOf(s.Artist, s.Title)).Where(x => x.Length > 0).ToList(); _genres = g.GroupBy(x => x).ToDictionary(x => x.Key, x => (double)x.Count() / g.Count); });
        }

        /// <summary>0 to 100. An artist in common counts the most. A genre the streamer plays a lot counts too.</summary>
        internal static int Match(List<string> asked, List<string> genres, HashSet<string> artists, Dictionary<string, double> own)
        {
            double a = asked.Count == 0 ? 0 : (double)asked.Count(x => artists.Contains(QueueRules.Letters(x))) / asked.Count, most = own.Count > 0 ? own.Values.Max() : 0;
            double g = genres.Count == 0 || most == 0 ? a : genres.Average(x => own.GetValueOrDefault(x) / most); return (int)Math.Round(Math.Clamp(12 + a * 50 + g * 38, 0, 100));
        }

        public static void OnChat(string user, string message)
        {
            string c = message.Trim().ToLowerInvariant(); if (c is not ("!taste" or "!twin") || user.Length == 0 || Asked.TryGetValue(user + c, out DateTime at) && DateTime.UtcNow - at < TimeSpan.FromSeconds(20)) return; Asked[user + c] = DateTime.UtcNow; _ = Answer(user, c);
        }
        private static async Task Answer(string user, string c)
        {
            try
            {
                if (!Fans.Data.People.TryGetValue(user, out Fan f) || f.Asked.Count < 3) { await TwitchHandler.SayInChatAsync($"@{user} request at least 3 songs first, then ask me again."); return; }
                if (c == "!twin")
                {
                    HashSet<string> mine = f.Asked.Select(QueueRules.Letters).ToHashSet(); var best = Fans.Data.People.Values.Where(x => x != f && x.Asked.Count >= 3).Select(x => (Fan: x, Same: x.Asked.Where(y => mine.Contains(QueueRules.Letters(y))).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), Genres: x.Genres.Distinct().Count(g => f.Genres.Contains(g)))).OrderByDescending(x => x.Same.Count * 3 + x.Genres).FirstOrDefault();
                    await TwitchHandler.SayInChatAsync(best.Fan == null || best.Same.Count + best.Genres == 0 ? $"@{user} nobody here has a taste like yours. One of a kind." : $"@{user} your music twin is {best.Fan.Name}{(best.Same.Count > 0 ? $". You both like {string.Join(" and ", best.Same.Take(2))}" : ", going by the genres you pick")}."); return;
                }
                await ReadOwn(); string me = Configuration.Settings.TwitchUser?.DisplayName ?? "the streamer"; int m = Match(f.Asked, f.Genres, _artists, _genres); string both = f.Asked.Where(x => _artists.Contains(QueueRules.Letters(x))).GroupBy(x => x, StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.Count()).FirstOrDefault()?.Key;
                await TwitchHandler.SayInChatAsync($"@{user} your taste is {m}% like {me}'s. {(m >= 80 ? "Basically the same person." : m >= 55 ? "You'd get along on a road trip." : m >= 35 ? "Some overlap, some surprises." : "Opposites attract.")}{(both != null ? $" You both love {both}." : "")}");
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Taste: {ex.Message}"); }
        }
    }

    /// <summary>What happened on stream the last time a song played.</summary>
    internal static class Memories
    {
        private static Dictionary<string, List<(DateTime When, string What)>> _all; private static string _last = ""; private static DateTime _told, _read; private static bool _reading;
        private static readonly string[] Plain = ["Marked by", "Chat went wild", "Sang "];

        private static async Task Read()
        {
            if (_reading || DateTime.UtcNow - _read < TimeSpan.FromMinutes(30)) return; _reading = true; DateTime? on = Moments.Now?.Started;
            try
            {
                _all = await Task.Run(() =>
                {
                    Dictionary<string, List<(DateTime, string)>> d = [];
                    foreach ((_, StreamLog log) in Moments.Past(200).Where(p => p.Log.Started != on))
                    {
                        List<Moment> l = log.Items.OrderBy(m => m.At).ToList();
                        for (int i = 0; i < l.Count; i++)
                        {
                            if (l[i].Kind != "song") continue; int dash = l[i].Text.IndexOf(" - ", StringComparison.Ordinal); string k = dash > 0 ? QueueRules.Key(l[i].Text[..dash], l[i].Text[(dash + 3)..]) : ""; if (k.Length == 0) continue;
                            string what = l.Skip(i + 1).TakeWhile(m => m.Kind != "song").Select(m => m.Text).FirstOrDefault(t => !Plain.Any(p => t.StartsWith(p, StringComparison.OrdinalIgnoreCase))) ?? ""; if (!d.TryGetValue(k, out var x)) d[k] = x = []; x.Add((log.Started.AddSeconds(l[i].At), what));
                        }
                    }
                    return d;
                }); _read = DateTime.UtcNow;
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Memories: {ex.Message}"); _read = DateTime.UtcNow; }
            finally { _reading = false; }
        }

        internal static string Ago(TimeSpan t) => t.TotalDays < 1 ? "earlier today" : t.TotalDays < 2 ? "yesterday" : t.TotalDays < 14 ? $"{(int)t.TotalDays} days ago" : t.TotalDays < 60 ? $"{(int)(t.TotalDays / 7)} weeks ago" : t.TotalDays < 700 ? $"{(int)(t.TotalDays / 30.4)} months ago" : $"{(int)(t.TotalDays / 365)} years ago";
        /// <summary>"Last time this played, 3 weeks ago: Chat beat Static Stan". Null when there's nothing to tell.</summary>
        public static string Of(string artist, string title, bool plain = false)
        {
            if (_all == null || !_all.TryGetValue(QueueRules.Key(artist, title), out List<(DateTime When, string What)> l)) return null; (DateTime When, string What) best = l.OrderByDescending(x => x.What.Length > 0).ThenByDescending(x => x.When).First();
            return best.What.Length > 0 ? $"The last time {title} played, {Ago(DateTime.Now - best.When)}: {best.What}" : plain ? $"{title} played here {l.Count} time{(l.Count == 1 ? "" : "s")} before, last {Ago(DateTime.Now - l.Max(x => x.When))}" : null;
        }

        public static void Tick()
        {
            _ = Read(); if (GlobalObjects.CurrentSong is not { IsPlaying: true, Title.Length: > 0 } s || _all == null || NameTune.On) return; string k = $"{s.Artists}|{s.Title}"; if (k == _last) return; bool first = _last.Length == 0; _last = k; if (first || Of(s.Artists, s.Title) is not { } t) return;
            ActionEngine.AddFeed("🕰️", t); if (CoHost.Current.Memories && DateTime.UtcNow - _told > TimeSpan.FromMinutes(5)) { _told = DateTime.UtcNow; _ = TwitchHandler.SayInChatAsync($"🕰️ {t}."); }
        }
        public static void OnChat(string message)
        {
            if (!message.Trim().Equals("!memory", StringComparison.OrdinalIgnoreCase) || DateTime.UtcNow - _told < TimeSpan.FromSeconds(10) || NameTune.Hiding || GlobalObjects.CurrentSong is not { Title.Length: > 0 } s) return; _told = DateTime.UtcNow;
            _ = TwitchHandler.SayInChatAsync($"🕰️ {Of(s.Artists, s.Title, plain: true) ?? $"This is the first time {s.Title} is playing here"}.");
        }
        private static class ActionEngine { public static void AddFeed(string i, string t) => Actions.ActionEngine.AddFeed(i, t); }
    }
}
