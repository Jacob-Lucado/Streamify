using FuzzySharp;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Streamify.Util.Configuration;
using Streamify.Util.General;
using Streamify.Util.SoundCloud;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using static Streamify.Util.General.Enums;

namespace Streamify.Util.Core
{
    /// <summary>A song that was found, with the link that queues it.</summary>
    internal sealed class FoundSong
    {
        public string Title { get; init; } = ""; public string Artist { get; init; } = ""; public string Url { get; init; } = ""; public string Cover { get; init; } = ""; public string Length { get; init; } = "";
        public RequestPlayerType Source { get; init; } public string Where { get; init; } = "";
    }

    /// <summary>
    /// The streamer's own music, so a song can be asked for by name even when their player can't look names up. It's their SoundCloud
    /// likes or playlist, favorites and history. SoundCloud's player only names the first few songs of a list, so the rest are looked up
    /// one at a time in the background, once. Kept in songlibrary.json.
    /// </summary>
    internal static class SongLibrary
    {
        private sealed class Entry { public string T { get; set; } = ""; public string A { get; set; } = ""; public string C { get; set; } /// <summary>Its length in seconds, when the player said.</summary>
            public int L { get; set; } }
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "songlibrary.json");
        private const int Most = 3000;
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
        private static readonly object Gate = new();
        private static Dictionary<long, Entry> _known; private static readonly Queue<long> Todo = []; private static readonly HashSet<long> Queued = [];
        private static bool _working; private static int _unsaved;

        private static Dictionary<long, Entry> Known
        {
            get
            {
                if (_known != null) return _known;
                try { if (File.Exists(FilePath)) _known = JsonConvert.DeserializeObject<Dictionary<long, Entry>>(File.ReadAllText(FilePath)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read songlibrary.json: {ex.Message}"); }
                return _known ??= [];
            }
        }

        private static void Save()
        {
            string text; lock (Gate) { _unsaved = 0; text = JsonConvert.SerializeObject(Known); }
            try { File.WriteAllText(FilePath + ".tmp", text); File.Move(FilePath + ".tmp", FilePath, true); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save songlibrary.json: {ex.Message}"); }
        }

        /// <summary>How many SoundCloud songs have a name, and how many still need one.</summary>
        public static (int Named, int Waiting) Count { get { lock (Gate) return (Known.Values.Count(e => e.T.Length > 0), Todo.Count); } }

        /// <summary>Songs the SoundCloud player told us about. The ones without a title get looked up.</summary>
        public static void Learn(JArray sounds)
        {
            if (sounds == null) return;
            bool more = false;
            lock (Gate)
                foreach (JToken s in sounds)
                {
                    long id = (long?)s["id"] ?? 0; string title = (string)s["title"] ?? "", policy = (string)s["policy"] ?? "";
                    if (id <= 0 || Known.Count >= Most && !Known.ContainsKey(id)) continue;
                    // a preview or a blocked song can't be played as a request
                    if (title.Length > 0) { Known[id] = policy is "SNIP" or "BLOCK" ? new Entry() : new Entry { T = title, A = (string)s["user"] ?? "", C = (string)s["artwork"], L = (int)(((long?)s["duration"] ?? 0) / 1000) }; more = true; }
                    else if (!Known.ContainsKey(id) && Known.Count + Todo.Count < Most && Queued.Add(id)) { Todo.Enqueue(id); more = true; }
                }
            if (!more) return;
            lock (Gate) { if (_working) return; _working = true; }
            _ = Task.Run(NameThemAsync);
        }

        private static async Task NameThemAsync()
        {
            try
            {
                Save();
                while (true)
                {
                    long id; lock (Gate) { if (Todo.Count == 0) return; id = Todo.Peek(); if (Known.ContainsKey(id)) { Todo.Dequeue(); continue; } }
                    await Task.Delay(2500).ConfigureAwait(false); // no rush, and no strain on SoundCloud
                    int wait = 0;
                    try
                    {
                        using HttpResponseMessage r = await Http.GetAsync("https://soundcloud.com/oembed?format=json&url=" + Uri.EscapeDataString(Address(id))).ConfigureAwait(false);
                        if (r.IsSuccessStatusCode)
                        {
                            JObject o = JObject.Parse(await r.Content.ReadAsStringAsync().ConfigureAwait(false)); string by = (string)o["author_name"] ?? "", title = (string)o["title"] ?? "";
                            if (by.Length > 0 && title.EndsWith(" by " + by, StringComparison.Ordinal)) title = title[..^(by.Length + 4)];
                            lock (Gate) { Known[id] = new Entry { T = title, A = by, C = (string)o["thumbnail_url"] }; Todo.Dequeue(); _unsaved++; }
                        }
                        else if (r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized) lock (Gate) { Known[id] = new Entry(); Todo.Dequeue(); _unsaved++; } // private or gone
                        else wait = 5;
                    }
                    catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException) { wait = 2; }
                    if (_unsaved >= 20) Save();
                    if (wait > 0) await Task.Delay(TimeSpan.FromMinutes(wait)).ConfigureAwait(false);
                }
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Song library: {ex.Message}"); }
            finally { if (_unsaved > 0) Save(); lock (Gate) _working = false; }
        }

        /// <summary>The cover of one of the SoundCloud songs, by its key. Empty when it isn't there.</summary>
        public static string CoverOf(string key) { lock (Gate) return key.Length == 0 ? "" : Known.Values.FirstOrDefault(e => e.T.Length > 0 && !string.IsNullOrEmpty(e.C) && QueueRules.Key(e.A, e.T) == key)?.C ?? ""; }

        /// <summary>"3:42" for one of the SoundCloud songs, or empty.</summary>
        public static string LengthOf(string url)
        {
            Match m = Regex.Match(url ?? "", @"tracks/(?:soundcloud(?:%3A|:)tracks(?:%3A|:))?(\d+)"); if (!m.Success || !long.TryParse(m.Groups[1].Value, out long id)) return "";
            lock (Gate) return Known.TryGetValue(id, out Entry e) && e.L is > 0 and < 36_000 ? $"{e.L / 60}:{e.L % 60:00}" : "";
        }

        /// <summary>The streamer's songs that viewers can pick from, favorites first.</summary>
        public static async Task<List<FoundSong>> ShareableAsync(int most) => (await OwnAsync().ConfigureAwait(true)).Where(s => Plays(s.Source) && s.Title.Length > 0).DistinctBy(s => QueueRules.Key(s.Artist, s.Title) is { Length: > 0 } k ? k : s.Url).Take(most).ToList();

        private static string Address(long id) => "https://api.soundcloud.com/tracks/" + id;

        // ----- looking for a song -----

        private static readonly HashSet<string> Small = ["the", "a", "an", "of", "and", "by", "to", "in", "on"];
        private static List<string> Words(string s) => Regex.Matches((s ?? "").ToLowerInvariant().Replace("'", "").Replace("\u2019", ""), @"[\p{L}\p{N}]+").Select(m => m.Value).ToList();
        private static bool Like(string a, string b) => a == b || a.Length >= 5 && b.Length >= 5 && Fuzz.Ratio(a, b) >= 85;

        /// <summary>0 when it isn't this song. Sure is true when nearly the whole title was asked for, so "love" doesn't bring up "Love Story".</summary>
        private static (double Score, bool Sure) Match(List<string> asked, string artist, string title, bool typing)
        {
            string search = QueueRules.Search(artist, title); List<string> have = Words(search + " " + artist), name = Words(QueueRules.TitleOf(artist, title));
            if (asked.Count == 0 || have.Count == 0) return (0, false);
            for (int i = 0; i < asked.Count; i++)
                if (!have.Any(h => Like(h, asked[i]) || typing && i == asked.Count - 1 && h.StartsWith(asked[i], StringComparison.Ordinal)) && !(Small.Contains(asked[i]) && asked.Count > 1)) return (0, false);
            List<string> big = name.Where(w => !Small.Contains(w)).ToList(); if (big.Count == 0) big = name;
            double told = big.Count == 0 ? 0 : (double)big.Count(w => asked.Any(a => Like(a, w))) / big.Count;
            return (0.2 + told + 0.3 * asked.Count / Math.Max(asked.Count, have.Count), told >= 0.66);
        }

        private static async Task<List<FoundSong>> OwnAsync()
        {
            List<FoundSong> all = [];
            Task<List<SavedSong>> favorites = Application.Current?.Dispatcher is { } d && !d.CheckAccess() ? d.InvokeAsync(() => Favorites.All.ToList()).Task : Task.FromResult(Favorites.All.ToList());
            foreach (SavedSong s in await favorites.ConfigureAwait(false)) if (Kind(s.Url) is { } k) all.Add(new FoundSong { Title = s.Title, Artist = s.Artist, Url = s.Url, Cover = s.Cover, Source = k, Where = "Favorites" });
            lock (Gate) foreach ((long id, Entry e) in Known) if (e.T.Length > 0) all.Add(new FoundSong { Title = e.T, Artist = e.A, Url = Address(id), Cover = e.C ?? "", Source = RequestPlayerType.SoundCloud, Where = "Your SoundCloud" });
            try
            {
                foreach ((_, HistorySongRecord h) in HistoryStore.GetAll().Where(x => x.Song.Url != null).DistinctBy(x => x.Song.Url).Take(3000))
                    if (Kind(h.Url) is { } k) { int at = h.Song.IndexOf(" - ", StringComparison.Ordinal); all.Add(new FoundSong { Title = at > 0 ? h.Song[(at + 3)..] : h.Song, Artist = at > 0 ? h.Song[..at] : "", Url = h.Url, Source = k, Where = "History" }); }
            }
            catch (Exception ex) { Logger.Debug(LogSource.Core, $"Song library, history: {ex.Message}"); }
            return all;
        }

        private static RequestPlayerType? Kind(string url) => string.IsNullOrEmpty(url) ? null : url.Contains("soundcloud.com", StringComparison.OrdinalIgnoreCase) ? RequestPlayerType.SoundCloud : url.Contains("open.spotify.com/track", StringComparison.OrdinalIgnoreCase) ? RequestPlayerType.Spotify : url.Contains("youtu", StringComparison.OrdinalIgnoreCase) ? RequestPlayerType.YouTube : null;
        private static bool Plays(RequestPlayerType t) => Guests.Home == t || Guests.Takes(t);

        /// <summary>Songs of the streamer's own that go with these words, best first. Only ones that can play now.</summary>
        public static async Task<List<FoundSong>> SearchAsync(string text, int most, bool typing = false)
        {
            List<string> asked = Words(text); if (asked.Count == 0) return [];
            List<FoundSong> own = (await OwnAsync().ConfigureAwait(false)).Where(s => Plays(s.Source)).ToList();
            return await Task.Run(() => own.Select(s => (Song: s, Match(asked, s.Artist, s.Title, typing).Score)).Where(x => x.Score > 0).OrderByDescending(x => x.Score)
                .DistinctBy(x => QueueRules.Key(x.Song.Artist, x.Song.Title) is { Length: > 0 } k ? k : x.Song.Url).Take(most).Select(x => x.Song).ToList()).ConfigureAwait(false);
        }

        public static Task<List<FoundSong>> EverythingAsync() => OwnAsync();
        /// <summary>Some of the streamer's own songs that can play now, at random.</summary>
        public static async Task<List<FoundSong>> AnyAsync(int most) => (await OwnAsync().ConfigureAwait(true)).Where(s => Plays(s.Source)).DistinctBy(x => x.Url).OrderBy(_ => Random.Shared.Next()).Take(most).ToList();

        /// <summary>The one song a viewer means, or null. Sure asks for a close match, for when there's somewhere better to look it up.</summary>
        public static async Task<FoundSong> BestAsync(string text, bool sure)
        {
            FoundSong best = (await SearchAsync(text, 1).ConfigureAwait(false)).FirstOrDefault();
            return best != null && (!sure || Match(Words(text), best.Artist, best.Title, false).Sure) ? best : null;
        }

        /// <summary>The same words on the services that are on: YouTube Music and Spotify.</summary>
        public static async Task<List<FoundSong>> OnlineAsync(string text)
        {
            async Task<List<FoundSong>> Try(Func<Task<List<FoundSong>>> f) { try { return await f().ConfigureAwait(false); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Finding songs: {ex.Message}"); return []; } }
            Task<List<FoundSong>> yt = !Plays(RequestPlayerType.YouTube) ? Task.FromResult(new List<FoundSong>()) : Try(async () => (await Pear.PearApi.SearchAllAsync(text).ConfigureAwait(false)).Where(s => !string.IsNullOrWhiteSpace(s.Title)).DistinctBy(s => s.VideoId).Take(8)
                .Select(s => new FoundSong { Title = s.Title, Artist = s.Artists.FirstOrDefault() ?? "", Url = "https://music.youtube.com/watch?v=" + s.VideoId, Cover = s.ThumbnailUrl ?? "", Length = s.Duration ?? "", Source = RequestPlayerType.YouTube, Where = "YouTube Music" }).ToList());
            Task<List<FoundSong>> sp = !Plays(RequestPlayerType.Spotify) ? Task.FromResult(new List<FoundSong>()) : Try(async () => (await Spotify.SpotifyApiHandler.FindTracks(text).ConfigureAwait(false)).Take(8)
                .Select(t => new FoundSong { Title = t.Name, Artist = string.Join(", ", t.Artists.Select(a => a.Name)), Url = "https://open.spotify.com/track/" + t.Id, Cover = t.Album?.Images?.LastOrDefault()?.Url ?? "", Length = TimeSpan.FromMilliseconds(t.DurationMs).ToString(@"m\:ss"), Source = RequestPlayerType.Spotify, Where = "Spotify" }).ToList());
            // one of each in turn, so neither pushes the other off the list
            List<FoundSong> a = await sp.ConfigureAwait(false), b = await yt.ConfigureAwait(false), both = [];
            for (int i = 0; i < Math.Max(a.Count, b.Count); i++) { if (i < a.Count) both.Add(a[i]); if (i < b.Count) both.Add(b[i]); }
            return both;
        }
    }
}
