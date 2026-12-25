using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Streamify.Util.Core
{
    public sealed class RadioStation
    {
        public string Name { get; set; } = ""; public string Url { get; set; } = ""; public string About { get; set; } = ""; public string Logo { get; set; } = "";
        /// <summary>Its id in the Radio Browser directory, which likes to hear which stations get played.</summary>
        public string Id { get; set; } = "";
    }

    /// <summary>Finds stations in Radio Browser, a free directory anyone can add to, and covers for the songs they play.</summary>
    internal static class RadioDirectory
    {
        private static readonly HttpClient Http = Make(); private static readonly string[] Servers = ["https://all.api.radio-browser.info", "https://de1.api.radio-browser.info", "https://de2.api.radio-browser.info"];
        private static HttpClient Make() { HttpClient h = new() { Timeout = TimeSpan.FromSeconds(5) }; h.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Streamify/1.0 (steamvaluechecker.com/streamify)"); return h; }

        /// <summary>A station's logo, read and shrunk away from the window so a long list doesn't hold it up.</summary>
        public static Task<System.Windows.Media.Imaging.BitmapImage> LogoAsync(string url, int size) => Task.Run(async () =>
        {
            try { using System.IO.MemoryStream m = new(await Http.GetByteArrayAsync(url).ConfigureAwait(false)); System.Windows.Media.Imaging.BitmapImage i = new(); i.BeginInit(); i.StreamSource = m; i.DecodePixelWidth = size; i.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; i.EndInit(); i.Freeze(); return i; } catch { return null; }
        });

        private static async Task<string> GetAsync(string path)
        {
            Exception last = null; foreach (string s in Servers) try { return await Http.GetStringAsync(s + path).ConfigureAwait(false); } catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { last = ex; }
            throw last ?? new HttpRequestException("no answer");
        }
        /// <summary>By name, or by a kind of music. The most played ones first. Null when the directory doesn't answer.</summary>
        public static async Task<List<RadioStation>> FindAsync(string name, string tag = null)
        {
            try
            {
                string by = string.IsNullOrWhiteSpace(tag) ? "name=" + Uri.EscapeDataString(name.Trim()) : "tag=" + Uri.EscapeDataString(tag);
                JArray a = JArray.Parse(await GetAsync($"/json/stations/search?{by}&hidebroken=true&order=clickcount&reverse=true&limit=80").ConfigureAwait(false)); List<RadioStation> all = []; HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
                foreach (JToken t in a)
                {
                    string url = (string)t["url_resolved"] ?? (string)t["url"] ?? "", n = Regex.Replace(((string)t["name"] ?? "").Trim(), @"\s+", " "); if (url.Length == 0 || n.Length == 0 || !seen.Add(n) || all.Count >= 50) continue;
                    string logo = (string)t["favicon"] ?? "", tags = string.Join(", ", ((string)t["tags"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(3)); int br = (int?)t["bitrate"] ?? 0;
                    all.Add(new RadioStation { Name = n.Length > 70 ? n[..70] : n, Url = url, Id = (string)t["stationuuid"] ?? "", Logo = logo.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? logo : "", About = string.Join(" · ", new[] { tags, (string)t["countrycode"] ?? "", br > 0 ? $"{br} kbps" : "" }.Where(x => x.Length > 0)) });
                }
                return all;
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"The station directory didn't answer: {ex.Message}"); return null; }
        }
        /// <summary>The directory counts plays to know which stations people like.</summary>
        public static async Task PlayedAsync(string id) { try { if (Regex.IsMatch(id, "^[0-9a-fA-F-]{36}$")) await GetAsync("/json/url/" + id).ConfigureAwait(false); } catch { } }

        private static readonly Dictionary<string, (string, int)?> Known = []; private static readonly Queue<DateTime> Asked = new();
        private static string Words(string s)
        {
            StringBuilder b = new(); foreach (char c in Regex.Replace(s ?? "", @"[\[(].*?[\])]", " ").Normalize(NormalizationForm.FormD)) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
            return Regex.Replace(Regex.Replace(b.ToString(), @"\b(feat|ft|featuring|with|and|the)\b", " "), @"\s+", " ").Trim();
        }
        /// <summary>A song's cover and length, or null when nobody knows it. On the UI thread.</summary>
        public static async Task<(string Cover, int Seconds)?> CoverAsync(string artist, string title)
        {
            string a = Words(artist), t = Words(title), key = a + "|" + t; if (Known.TryGetValue(key, out (string, int)? had)) return had;
            while (Asked.Count > 0 && DateTime.UtcNow - Asked.Peek() > TimeSpan.FromMinutes(1)) Asked.Dequeue(); if (Asked.Count >= 15) return null; Asked.Enqueue(DateTime.UtcNow);
            try
            {
                using CancellationTokenSource slow = new(TimeSpan.FromSeconds(4)); JArray l = (JArray)JObject.Parse(await Http.GetStringAsync("https://itunes.apple.com/search?media=music&entity=song&limit=8&term=" + Uri.EscapeDataString($"{a} {t}"), slow.Token))["results"] ?? [];
                bool Near(string x, string y) => x.Length > 0 && y.Length > 0 && (x == y || $" {x} ".Contains($" {y} ") || $" {y} ".Contains($" {x} "));
                JToken hit = l.FirstOrDefault(x => Near(Words((string)x["trackName"]), t) && Near(Words((string)x["artistName"]), a)); (string, int)? got = null;
                if (hit != null) { string art = Regex.Replace((string)hit["artworkUrl100"] ?? "", @"/\d+x\d+bb\.", "/600x600bb."); got = (art.StartsWith("https://", StringComparison.Ordinal) ? art : "", (int)(((long?)hit["trackTimeMillis"] ?? 0) / 1000)); }
                if (Known.Count > 500) Known.Clear(); Known[key] = got; return got;
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"No cover for {artist} - {title}: {ex.Message}"); return null; }
        }

        // ----- the names stations send -----

        private static readonly Regex NotSong = new(@"\b(advert(isement|ising)?|ad ?break|commercials?|spot ?block|station id|jingle|sweeper|promo|news|weather|traffic|podcast|www\.|https?:|\.com\b|follow us|call us|studio line|now playing|unknown|untitled)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        /// <summary>"StreamTitle='Artist - Song';" as artist and title, or null when it's an ad, a jingle or only the station's name.</summary>
        public static (string Artist, string Title)? Read(string note, string station)
        {
            Match m = Regex.Match(note, @"StreamTitle='([\s\S]*?)';(?:\s*[A-Za-z]\w*='|\s*$)"); if (!m.Success) m = Regex.Match(note, @"StreamTitle='([\s\S]*?)'?;?\s*$"); if (!m.Success) return null;
            string all = m.Groups[1].Value, raw = Tidy(all); if (raw.Length == 0) return null;
            // some US stations put the parts in fields of their own: title="..." artist="..." song_spot="M"
            string Part(string k) => Tidy(Regex.Match(all, k + "=\\\\?\"([^\"\\\\]*)", RegexOptions.IgnoreCase).Groups[1].Value);
            string spot = Part("song_spot"); if (spot.Length > 0 && !spot.StartsWith("m", StringComparison.OrdinalIgnoreCase)) return null;
            string artist = Part("artist"), title = Part("title");
            if (artist.Length == 0 || title.Length == 0)
            {
                raw = Tidy(Regex.Replace(raw, @"\s*-?\s*(text|song_spot|MediaBaseId|itunesTrackId|amgTrackId|spotInstanceId|length|cartcutId|unsID)=.*$", "", RegexOptions.IgnoreCase));
                Match cut = Regex.Match(raw, @"\s+[-–—]\s+"); if (!cut.Success || cut.Index < 1) return null; artist = Regex.Replace(raw[..cut.Index], @"^\d{1,3}\.\s+", "").Trim(); title = raw[(cut.Index + cut.Length)..].Trim();
            }
            title = Regex.Replace(Regex.Replace(title, @"\s*[\[(](official|radio edit|clean|explicit|main|album version|remaster)[^\])]*[\])]", "", RegexOptions.IgnoreCase), @"\s+-\s+\d+:\d\d$", "").Trim();
            if (artist.Length is 0 or > 90 || title.Length is 0 or > 120 || NotSong.IsMatch($"{artist} {title}")) return null;
            string Flat(string t) => new(t.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray()); string s = Flat(station);
            if (Flat(title).Length == 0 || Flat(artist).Length == 0 || s.Length > 0 && (Flat(artist) == s || Flat(title) == s)) return null;
            return (Nice(artist), Nice(title));
        }
        private static string Tidy(string s) => Regex.Replace(Regex.Replace(WebUtility.HtmlDecode(s ?? ""), @"[\u0000-\u001f]", " "), @"\s+", " ").Trim();
        // all capitals and all small letters read badly on a stream
        private static string Nice(string s) => s.Length > 3 && s == s.ToUpperInvariant() || s == s.ToLowerInvariant() ? Regex.Replace(s.ToLowerInvariant(), @"(^|[\s(/&.-])(\p{L})", m => m.Groups[1].Value + m.Groups[2].Value.ToUpperInvariant()) : s;
    }
}
