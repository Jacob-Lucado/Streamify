using FuzzySharp;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Streamify.Util.Configuration;
using Streamify.Util.Core.Twitch;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Streamify.Util.Core
{
    internal sealed class Facts { public int Year { get; set; } public string Genre { get; set; } = ""; public string Album { get; set; } = ""; public bool Explicit { get; set; } public string Cover { get; set; } = ""; public bool Found { get; set; } public DateTime At { get; set; } }

    /// <summary>
    /// When a song came out, its genre and album, whatever source it plays from. Asked from Apple's open song search, which needs no
    /// account and allows about 20 questions a minute. Answers are kept in songfacts.json.
    /// </summary>
    internal static class SongFacts
    {
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "songfacts.json");
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
        private static readonly SemaphoreSlim One = new(1, 1); private static readonly object Gate = new();
        private static Dictionary<string, Facts> _all; private static DateTime _asked, _rest, _told;

        private static Dictionary<string, Facts> All
        {
            get
            {
                if (_all != null) return _all;
                try { if (File.Exists(FilePath)) _all = JsonConvert.DeserializeObject<Dictionary<string, Facts>>(File.ReadAllText(FilePath)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read songfacts.json: {ex.Message}"); }
                return _all ??= [];
            }
        }

        /// <summary>What's known about a song. Null when the search didn't answer, and Found is false when it has never heard of it.</summary>
        public static async Task<Facts> FindAsync(string artist, string title)
        {
            string key = QueueRules.Key(artist, title); if (key.Length == 0) return new Facts();
            lock (Gate) if (All.TryGetValue(key, out Facts known) && (known.Found || DateTime.UtcNow - known.At < TimeSpan.FromDays(14))) return known;
            if (DateTime.UtcNow < _rest || !await One.WaitAsync(TimeSpan.FromSeconds(12)).ConfigureAwait(false)) return null;
            try
            {
                lock (Gate) if (All.TryGetValue(key, out Facts known)) return known;
                TimeSpan early = _asked.AddSeconds(3) - DateTime.UtcNow; if (early > TimeSpan.Zero) await Task.Delay(early).ConfigureAwait(false); _asked = DateTime.UtcNow;
                using HttpResponseMessage r = await Http.GetAsync("https://itunes.apple.com/search?media=music&entity=song&limit=25&term=" + Uri.EscapeDataString(QueueRules.Search(artist, title))).ConfigureAwait(false);
                if (!r.IsSuccessStatusCode) { _rest = DateTime.UtcNow.AddMinutes(2); return null; }
                Facts f = Read(JObject.Parse(await r.Content.ReadAsStringAsync().ConfigureAwait(false))["results"] as JArray, key);
                string text; lock (Gate) { if (All.Count > 4000) foreach (string old in All.OrderBy(x => x.Value.At).Take(500).Select(x => x.Key).ToList()) All.Remove(old); All[key] = f; text = JsonConvert.SerializeObject(All); }
                try { File.WriteAllText(FilePath + ".tmp", text); File.Move(FilePath + ".tmp", FilePath, true); } catch (Exception ex) { Logger.Debug(LogSource.Core, $"songfacts.json: {ex.Message}"); }
                return f;
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Song facts: {ex.Message}"); return null; }
            finally { One.Release(); }
        }

        /// <summary>The genre, when it's already known. Never asks.</summary>
        public static string GenreOf(string artist, string title) { string k = QueueRules.Key(artist, title); lock (Gate) return k.Length > 0 && All.TryGetValue(k, out Facts f) ? f.Genre ?? "" : ""; }

        internal static Facts Read(JArray hits, string key)
        {
            string[] want = key.Split('|');
            bool Same(JToken h) { string[] k = QueueRules.Key((string)h["artistName"], (string)h["trackName"]).Split('|'); return k.Length == 2 && (k[1] == want[1] || Fuzz.Ratio(k[1], want[1]) >= 90) && (k[0] == want[0] || k[0].Contains(want[0]) || want[0].Contains(k[0]) || Fuzz.Ratio(k[0], want[0]) >= 85); }
            List<JToken> same = (hits ?? []).Where(Same).ToList(); if (same.Count == 0) return new Facts { At = DateTime.UtcNow };
            // the same song is on later collections and remasters, so the earliest one says when it came out
            JToken first = same.OrderBy(h => ((DateTime?)h["releaseDate"])?.Year ?? 9999).ThenBy(h => ((string)h["collectionName"] ?? "").Length).First();
            return new Facts { Found = true, At = DateTime.UtcNow, Year = ((DateTime?)first["releaseDate"])?.Year ?? 0, Genre = (string)first["primaryGenreName"] ?? "", Album = (string)first["collectionName"] ?? "", Explicit = same.Any(h => (string)h["trackExplicitness"] == "explicit"), Cover = ((string)first["artworkUrl100"] ?? "").Replace("100x100", "400x400") };
        }

        /// <summary>"!fact" in chat: something about the song that's on.</summary>
        public static async Task OnChatAsync(string message)
        {
            if (!QueueRules.Data.FactCommand || !(message.Equals("!fact", StringComparison.OrdinalIgnoreCase) || message.Equals("!facts", StringComparison.OrdinalIgnoreCase)) || DateTime.UtcNow - _told < TimeSpan.FromSeconds(10) || NameTune.Hiding) return;
            if (GlobalObjects.CurrentSong is not { Title.Length: > 0 } s) return; _told = DateTime.UtcNow;
            Facts f = await FindAsync(s.Artists, s.Title); int here = Times(s.Artists, s.Title); List<string> say = [];
            if (f is { Found: true })
            {
                if (f.Year > 0) { int age = DateTime.Now.Year - f.Year; say.Add($"came out in {f.Year}{(age >= 2 ? $", {age} years ago" : "")}"); }
                if (f.Genre.Length > 0) say.Add($"{(f.Genre.EndsWith("Music") ? f.Genre[..^5].Trim() : f.Genre)}, from {f.Album}");
            }
            if (here > 1) say.Add($"played {here} times on this channel");
            await TwitchHandler.SayInChatAsync(say.Count == 0 ? $"🎵 {s.Title} is a mystery. Nothing is known about it." : $"🎵 {s.Title} by {s.Artists}: {string.Join(". ", say.Select(x => char.ToUpper(x[0]) + x[1..]))}.");
        }

        private static int Times(string artist, string title) { try { string k = QueueRules.Key(artist, title); return HistoryStore.GetAll().Count(x => { int at = x.Song.Song.IndexOf(" - ", StringComparison.Ordinal); return at > 0 && QueueRules.Key(x.Song.Song[..at], x.Song.Song[(at + 3)..]) == k; }); } catch { return 0; } }
    }
}
