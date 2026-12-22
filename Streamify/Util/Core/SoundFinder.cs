using Newtonsoft.Json.Linq;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Streamify.Util.Core
{
    /// <summary>A sound found online, before it's a pad.</summary>
    public sealed class FoundSound
    {
        public string Name { get; init; } = "";
        public string Url { get; init; } = "";
        /// <summary>Where it's from, and what it may be used for when the site says so.</summary>
        public string From { get; init; } = "";
    }

    /// <summary>
    /// Sounds from the web: a link straight to a sound, a page that has sounds on it (MyInstants, Voicemod Tuna, SoundBible and
    /// most others), or a search. Only downloads what the streamer asked for.
    /// </summary>
    internal static class SoundFinder
    {
        private const long Biggest = 60_000_000;
        private static readonly HttpClient Http = MakeClient();
        private static readonly Dictionary<string, string> Cache = [];

        private static HttpClient MakeClient()
        {
            HttpClient c = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(30) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Streamify");
            c.DefaultRequestHeaders.Accept.ParseAdd("text/html,audio/*,application/json,*/*;q=0.8");
            return c;
        }

        public static bool IsLink(string text) => Uri.TryCreate((text ?? "").Trim(), UriKind.Absolute, out Uri u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);

        private static string TypeOf(string contentType) => contentType switch
        {
            "audio/mpeg" or "audio/mp3" or "audio/x-mp3" => ".mp3",
            "audio/wav" or "audio/x-wav" or "audio/wave" or "audio/vnd.wave" => ".wav",
            "audio/mp4" or "audio/x-m4a" or "audio/m4a" => ".m4a",
            "audio/aac" => ".aac", "audio/flac" or "audio/x-flac" => ".flac", "audio/x-ms-wma" => ".wma",
            "audio/ogg" or "application/ogg" => ".ogg", "audio/opus" => ".opus", "video/mp4" => ".mp4",
            _ => null
        };

        private static string TypeOf(Uri u) { string ext = Path.GetExtension(u.AbsolutePath).ToLowerInvariant(); return Soundboard.Types.Contains(ext) ? ext : null; }

        /// <summary>What's at a link: one sound, or every sound on that page.</summary>
        public static async Task<List<FoundSound>> FromLinkAsync(string link, CancellationToken ct)
        {
            Uri u = new(link.Trim());
            string host = u.Host.StartsWith("www.") ? u.Host[4..] : u.Host;
            if (host is "youtube.com" or "youtu.be" or "m.youtube.com" or "music.youtube.com" or "open.spotify.com" or "soundcloud.com" or "tiktok.com")
                throw new InvalidOperationException($"{host} doesn't allow downloading sounds from it. Use a sound site, or a file you already have.");
            using HttpResponseMessage r = await Http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead, ct);
            if (r.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
                throw new InvalidOperationException($"{host} only lets people in through a browser. Download the sound there, then drag the file onto the Soundboard page.");
            if (!r.IsSuccessStatusCode) throw new InvalidOperationException($"{host} says there's nothing at that link.");
            string type = r.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? "";
            Uri at = r.RequestMessage?.RequestUri ?? u;
            if (TypeOf(type) != null || (type is "application/octet-stream" or "binary/octet-stream" or "" && TypeOf(at) != null))
                return [new FoundSound { Name = NameOf(at), Url = at.AbsoluteUri, From = host }];
            if (!type.Contains("html")) throw new InvalidOperationException("That link isn't a sound, or a page with sounds on it.");
            string html = await ReadTextAsync(r, ct);
            List<FoundSound> found = FromPage(html, at, host);
            return found.Count > 0 ? found : throw new InvalidOperationException($"Streamify couldn't find a sound on that page. If {host} has a download button, download it there and drag the file onto the Soundboard page.");
        }

        private static async Task<string> ReadTextAsync(HttpResponseMessage r, CancellationToken ct)
        {
            await using Stream s = await r.Content.ReadAsStreamAsync(ct);
            using StreamReader reader = new(s);
            char[] buffer = new char[4_000_000]; int n = 0, got;
            while (n < buffer.Length && (got = await reader.ReadAsync(buffer.AsMemory(n), ct)) > 0) n += got;
            return new string(buffer, 0, n);
        }

        private static string Meta(string html, string property)
        {
            Match m = Regex.Match(html, $"<meta[^>]+(?:property|name)=[\"']{Regex.Escape(property)}[\"'][^>]*>", RegexOptions.IgnoreCase);
            return m.Success ? WebUtility.HtmlDecode(Regex.Match(m.Value, "content=[\"']([^\"']*)", RegexOptions.IgnoreCase).Groups[1].Value) : "";
        }

        internal static List<FoundSound> FromPage(string html, Uri page, string host)
        {
            // MyInstants lists: every button plays a file and has its name next to it
            if (host == "myinstants.com")
            {
                List<FoundSound> list = [];
                foreach (Match m in Regex.Matches(html, @"play\('(?<u>/media/sounds/[^']+)'[^>]*title=""Play (?<n>[^""]+?) sound"""))
                    list.Add(new FoundSound { Name = Clean(m.Groups["n"].Value), Url = new Uri(page, m.Groups["u"].Value).AbsoluteUri, From = "MyInstants" });
                if (page.AbsolutePath.Contains("/instant/") && list.Count > 0) return [list[0]];
                if (list.Count > 0) return list.DistinctBy(s => s.Url).ToList();
            }
            string title = Clean(Meta(html, "og:title")); if (title.Length == 0) title = Clean(Regex.Match(html, "<title[^>]*>([^<]*)", RegexOptions.IgnoreCase).Groups[1].Value);
            string main = Meta(html, "og:audio"); if (main.Length == 0) main = Meta(html, "og:audio:url");
            if (Uri.TryCreate(page, main, out Uri mainUrl) && main.Length > 0) return [new FoundSound { Name = title, Url = mainUrl.AbsoluteUri, From = host }];

            // Voicemod Tuna: files start with their sound's id, and the page's data has every sound's name
            if (host == "tuna.voicemod.net")
            {
                Dictionary<string, string> names = [], files = [];
                foreach (Match m in Regex.Matches(html.Replace("\\\"", "\""), @"""id"":""([0-9a-f-]{36})"",""type"":""sound"",[^{}]{0,60}?""name"":""([^""\\]+)""")) names[m.Groups[1].Value] = Clean(m.Groups[2].Value);
                try
                {
                    JArray d = JArray.Parse(Regex.Match(html, "id=\"__NUXT_DATA__\"[^>]*>(.*?)</script>", RegexOptions.Singleline).Groups[1].Value);
                    string At(JToken i) => i is { Type: JTokenType.Integer } && (int)i >= 0 && (int)i < d.Count && d[(int)i].Type == JTokenType.String ? (string)d[(int)i] : null;
                    foreach (JObject o in d.OfType<JObject>())
                    {
                        if (At(o["id"]) is { } id && At(o["name"]) is { } name) names[id] = Clean(name);
                        // {"url": where it is, "name": "ID-123.mp3"}. The address itself doesn't always have the id in it
                        else if (At(o["url"]) is { } url && IsLink(url) && Regex.Match(At(o["name"]) ?? "", @"^([0-9a-f-]{36})-\d+\.mp3$") is { Success: true } f) files.TryAdd(f.Groups[1].Value, url);
                    }
                }
                catch { } // no names, then
                string wanted = Regex.Match(page.AbsolutePath, "/sound/([0-9a-f-]{36})").Groups[1].Value;
                foreach (Match m in Regex.Matches(html, @"https://[a-z0-9.-]+\.voicemod\.net/([0-9a-f-]{36})-\d+\.mp3")) files.TryAdd(m.Groups[1].Value, m.Value);
                List<FoundSound> list = files.Select(f => new FoundSound { Name = f.Key == wanted && title.Length > 0 ? title : names.GetValueOrDefault(f.Key, "Sound"), Url = f.Value, From = "Voicemod Tuna" }).ToList();
                FoundSound one = files.TryGetValue(wanted, out string its) ? list.First(x => x.Url == its) : null;
                if (one != null) return [one];
                if (list.Count > 0) return list;
            }

            // otherwise anything on the page that ends like a sound file
            string plain = html.Replace("\\/", "/").Replace("\\u002F", "/").Replace("\\u0026", "&");
            List<string> urls = Regex.Matches(plain, "[\"'](?<u>[^\"'<>\\s][^\"'<>\\r\\n]{0,600}?\\.(?:mp3|wav|m4a|ogg|opus|flac|aac)(?:\\?[^\"'<>\\s]*)?)[\"']", RegexOptions.IgnoreCase)
                .Select(m => Uri.TryCreate(page, WebUtility.HtmlDecode(m.Groups["u"].Value), out Uri x) && x.Scheme.StartsWith("http") ? x.AbsoluteUri : null).Where(x => x != null)
                // the same file is often there twice, once as a bare name that doesn't lead anywhere
                .GroupBy(x => Path.GetFileName(new Uri(x).AbsolutePath)).Select(g => g.OrderByDescending(x => x.Length).First()).Take(60).ToList();
            return urls.Select((x, i) => new FoundSound { Name = urls.Count == 1 ? title : NameOf(new Uri(x)) is { Length: < 32 } n ? n : $"Sound {i + 1} on this page", Url = x, From = host }).ToList();
        }

        private static string Clean(string s)
        {
            s = Regex.Replace(WebUtility.HtmlDecode(s ?? ""), @"\s+", " ").Trim();
            s = Regex.Replace(s, @"\s+(Meme )?Sound Effect Button for Soundboard.*$", "", RegexOptions.IgnoreCase);
            return Regex.Replace(s, @"\s*[-–|]\s*(Sound Button|Sounds? Meme|Instant Sound|Sounds \||Free Sound|Sound Effect).*$", "", RegexOptions.IgnoreCase).Trim();
        }

        private static string NoType(string s) => Regex.Replace(s, @"\.(wav|mp3|ogg|flac|aiff?|m4a)$", "", RegexOptions.IgnoreCase);

        private static string NameOf(Uri u)
        {
            string s = Regex.Replace(Uri.UnescapeDataString(Path.GetFileNameWithoutExtension(u.AbsolutePath)), "[_-]+", " ");
            return Clean(Regex.Replace(s, @"\s*(SoundBible\.com)?\s*\d{6,}$", "", RegexOptions.IgnoreCase)); // the site's own number at the end
        }

        /// <summary>Searches MyInstants for words.</summary>
        public static async Task<List<FoundSound>> SearchMyInstantsAsync(string words, CancellationToken ct)
        {
            Uri u = new("https://www.myinstants.com/en/search/?name=" + Uri.EscapeDataString(words));
            using HttpResponseMessage r = await Http.GetAsync(u, ct);
            if (r.StatusCode == HttpStatusCode.NotFound) return [];
            if (!r.IsSuccessStatusCode) throw new InvalidOperationException("MyInstants isn't answering right now. Try again in a bit.");
            return FromPage(await ReadTextAsync(r, ct), u, "myinstants.com").Where(s => s.From == "MyInstants").ToList();
        }

        /// <summary>Searches Openverse, which only has sounds whose makers let everyone use them.</summary>
        public static async Task<List<FoundSound>> SearchFreeAsync(string words, CancellationToken ct)
        {
            using HttpResponseMessage r = await Http.GetAsync($"https://api.openverse.org/v1/audio/?page_size=20&length=shortest,short&q={Uri.EscapeDataString(words)}", ct);
            if (r.StatusCode == HttpStatusCode.TooManyRequests) throw new InvalidOperationException("That's all the free searches for today. MyInstants still works.");
            if (!r.IsSuccessStatusCode) throw new InvalidOperationException("Openverse isn't answering right now. Try again in a bit.");
            List<FoundSound> list = [];
            foreach (JToken x in JObject.Parse(await ReadTextAsync(r, ct))["results"] as JArray ?? [])
            {
                string url = (string)x["url"], license = (string)x["license"] ?? "", by = (string)x["creator"] ?? "";
                if (!IsLink(url)) continue;
                string rule = license is "cc0" or "pdm" ? "free to use" : license.Contains("nc") ? $"not for making money, credit {by}" : $"free to use, credit {by}";
                list.Add(new FoundSound { Name = NoType(Clean((string)x["title"])), Url = url, From = rule });
            }
            return list;
        }

        /// <summary>Downloads a sound to a temporary file, once. Throws with a message for the streamer.</summary>
        public static async Task<string> DownloadAsync(FoundSound s, CancellationToken ct = default)
        {
            lock (Cache) if (Cache.TryGetValue(s.Url, out string had) && File.Exists(had)) return had;
            using HttpResponseMessage r = await Http.GetAsync(s.Url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!r.IsSuccessStatusCode) throw new InvalidOperationException("That site wouldn't hand over the sound. Download it in your browser and drag it onto the Soundboard page.");
            string ext = TypeOf(r.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? "") ?? TypeOf(r.RequestMessage?.RequestUri ?? new Uri(s.Url)) ?? TypeOf(new Uri(s.Url));
            if (ext == null) throw new InvalidOperationException("That isn't a kind of sound Streamify can play.");
            if (r.Content.Headers.ContentLength > Biggest) throw new InvalidOperationException("That sound is too big for a pad (over 60 MB).");
            string folder = Path.Combine(Path.GetTempPath(), "Streamify sounds"); Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ext);
            await using (Stream from = await r.Content.ReadAsStreamAsync(ct))
            await using (FileStream to = File.Create(path))
            {
                byte[] buffer = new byte[81920]; int n; long total = 0;
                while ((n = await from.ReadAsync(buffer, ct)) > 0)
                {
                    if ((total += n) > Biggest) throw new InvalidOperationException("That sound is too big for a pad (over 60 MB).");
                    await to.WriteAsync(buffer.AsMemory(0, n), ct);
                }
            }
            lock (Cache) Cache[s.Url] = path;
            return path;
        }

        /// <summary>Clears the sounds that were only listened to.</summary>
        public static void Forget()
        {
            lock (Cache) Cache.Clear();
            try { Directory.Delete(Path.Combine(Path.GetTempPath(), "Streamify sounds"), true); } catch { } // one is still playing, or there are none
        }

        /// <summary>A message for whatever went wrong.</summary>
        public static string Why(Exception ex) => ex is InvalidOperationException ? ex.Message : ex is HttpRequestException or TaskCanceledException ? "Couldn't reach that site. Check the link and your connection." : "That didn't work. Try a different sound.";
    }
}
