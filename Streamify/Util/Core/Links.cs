using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Streamify.Util.Core.Twitch;
using Streamify.Util.General;
using Streamify.Util.SoundCloud;
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using static Streamify.Util.General.Enums;

namespace Streamify.Util.Core
{
    /// <summary>
    /// Links from places nothing here can play, like Apple Music, or Spotify when it isn't linked. The song's name and artist are read
    /// from the link, and that's looked up on what the streamer does have. No account is needed for any of them.
    /// </summary>
    internal static class Links
    {
        private static readonly HttpClient Http = Make();
        private static HttpClient Make()
        {
            HttpClient c = new() { Timeout = TimeSpan.FromSeconds(7), MaxResponseContentBufferSize = 4_000_000 };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0 Safari/537.36");
            c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
            return c;
        }

        /// <summary>Whether a song's name can be looked up on something that plays here.</summary>
        public static bool CanLookUp => Guests.Home is RequestPlayerType.Spotify or RequestPlayerType.YouTube || Guests.Takes(RequestPlayerType.Spotify) || Guests.Takes(RequestPlayerType.YouTube);

        /// <summary>SoundCloud and VLC can't look a name up, so the streamer's own music is tried first.</summary>
        private static bool OwnFirst => Guests.Home is null or RequestPlayerType.SoundCloud;

        /// <summary>
        /// What to ask the player for: a link that can't be played here becomes a name, and a name becomes a link when it's in the
        /// streamer's own music. Anything else comes back as it was. Why is set when it can't be done, as something to tell the viewer.
        /// </summary>
        public static async Task<(string Input, string Why)> PlayableAsync(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return (input, null);
            (string text, string why) = await NameAsync(input);
            if (why != null) return (input, why);
            if (!OwnFirst || SoundCloudPlayer.FindUrl(text) != null || TwitchHandler.LinkKind(text) != null || Address(text) != null) return (text, null);
            try
            {
                if (await SongLibrary.BestAsync(text, sure: CanLookUp || text != input) is { } own) { Logger.Info(LogSource.Songrequest, $"\"{text}\" is in your own music: {own.Artist} - {own.Title}."); return (own.Url, null); }
            }
            catch (Exception ex) { Logger.Warning(LogSource.Songrequest, $"Looking in your own music: {ex.Message}"); }
            return CanLookUp ? (text, null) : (input, "that song isn't in the streamer's music here. Send a SoundCloud link to it, like soundcloud.com/artist/song.");
        }

        private static async Task<(string Input, string Why)> NameAsync(string input)
        {
            if (!QueueRules.Data.AnyLink) return (input, null);
            try
            {
                if (SoundCloudPlayer.FindUrl(input) is { } sc)
                {
                    if (Plays(RequestPlayerType.SoundCloud) || !Useful) return (input, null);
                    SoundCloudLookup l = await SoundCloudPlayer.LookupAsync(sc);
                    return l is { IsTrack: true, Title.Length: > 0 } ? Found("SoundCloud", l.Title, l.Artist) : (input, null);
                }
                RequestPlayerType? kind = TwitchHandler.LinkKind(input);
                if (kind is { } k && (Plays(k) || !Useful)) return (input, null);
                if (kind == RequestPlayerType.YouTube)
                {
                    (bool ok, string title, string by) = await Guests.VideoAsync(TwitchHandler.ExtractYouTubeVideoIdFromText(input));
                    return ok && title.Length > 0 ? Found("YouTube", title, by) : (input, null);
                }
                if (Address(input) is not { } u || Shop(u) is not { } shop) return (input, null);
                if (!Useful) return (input, $"{shop} links need Spotify or YouTube Music to be on here.");
                (string name, string artist, string no) = await ReadAsync(u, shop, 0);
                return no != null ? (input, no) : string.IsNullOrWhiteSpace(name) ? (input, $"that {shop} link couldn't be read. Type the song's name and artist.") : Found(shop, name, artist);
            }
            catch (Exception ex)
            {
                Logger.Warning(LogSource.Songrequest, $"Couldn't read a link: {ex.Message}");
                return (input, Address(input) is { } u && Shop(u) is { } shop ? $"that {shop} link couldn't be read right now. Type the song's name and artist." : null);
            }
        }

        private static bool Useful => CanLookUp || Plays(RequestPlayerType.SoundCloud);
        private static bool Plays(RequestPlayerType t) => Guests.Home == t || Guests.Takes(t);

        private static (string, string) Found(string from, string title, string artist)
        {
            string text = QueueRules.Search(artist, title);
            Logger.Info(LogSource.Songrequest, $"{from} link read as \"{text}\".");
            return (text, null);
        }

        private static Uri Address(string input)
        {
            if (Regex.Match(input ?? "", @"spotify:track:(\w{22})") is { Success: true } id) return new Uri("https://open.spotify.com/track/" + id.Groups[1].Value);
            Match m = Regex.Match(input ?? "", @"(?:https?://)?(?<a>(?:[\w-]+\.)+[a-z]{2,}/\S+)", RegexOptions.IgnoreCase);
            return m.Success && Uri.TryCreate("https://" + m.Groups["a"].Value, UriKind.Absolute, out Uri u) ? u : null;
        }

        private static string Shop(Uri u)
        {
            string h = u.Host.ToLowerInvariant(); bool At(string d) => h == d || h.EndsWith("." + d, StringComparison.Ordinal);
            return At("music.apple.com") || h == "itunes.apple.com" ? "Apple Music" : At("deezer.com") || h == "deezer.page.link" ? "Deezer" : At("tidal.com") || h == "tidal.link" ? "TIDAL" : At("spotify.com") || h == "spotify.link" ? "Spotify"
                : At("shazam.com") ? "Shazam" : At("bandcamp.com") ? "Bandcamp" : h.StartsWith("music.amazon.", StringComparison.Ordinal) ? "Amazon Music" : null;
        }

        private static async Task<(string Name, string Artist, string No)> ReadAsync(Uri u, string shop, int hops)
        {
            string path = u.AbsolutePath;
            Match id = Regex.Match(path, @"/(?:track|song)/(?:[^/]+/)?(\w+)", RegexOptions.IgnoreCase);
            Match list = Regex.Match(path, @"/(album|playlist|artist|station|mix|episode|show)s?(/|$)", RegexOptions.IgnoreCase);
            string whole = list.Success ? $"that link is for {(list.Groups[1].Value[0] is 'a' or 'e' or 'A' or 'E' ? "an" : "a")} {list.Groups[1].Value.ToLowerInvariant()}. Send a link to one song." : null;
            switch (shop)
            {
                case "Apple Music": case "Shazam":
                    string song = Regex.Match(u.Query, @"[?&]i=(\d+)").Groups[1].Value;
                    if (song.Length == 0) song = Regex.Match(path, @"/song/(?:[^/]+/)?(\d+)").Groups[1].Value;
                    if (song.Length == 0) return (null, null, whole);
                    string land = Regex.Match(path, @"^/([a-z]{2})/").Groups[1].Value;
                    JToken a = await AppleAsync(song, land.Length == 2 ? land : "us") ?? await AppleAsync(song, "us");
                    return ((string)a?["trackName"], (string)a?["artistName"], null);
                case "Deezer":
                    if (!id.Success) { if (whole != null) return (null, null, whole); break; }
                    JObject d = JObject.Parse(await Http.GetStringAsync("https://api.deezer.com/track/" + id.Groups[1].Value));
                    return ((string)d["title"], (string)d["artist"]?["name"], null);
                case "Spotify":
                    if (!id.Success) { if (whole != null) return (null, null, whole); break; }
                    string page = await Http.GetStringAsync("https://open.spotify.com/embed/track/" + id.Groups[1].Value);
                    return (Text(page, @"""type"":""track"",""name"":(""(?:[^""\\]|\\.)*"")"), Text(page, @"""artists"":\[\{""name"":(""(?:[^""\\]|\\.)*"")"), null);
                case "TIDAL": case "Bandcamp":
                    if (!id.Success) { if (whole != null) return (null, null, whole); break; }
                    // "Song by Artist on TIDAL" or "Song, by Artist"
                    Match og = Regex.Match(await Http.GetStringAsync(u), @"<meta[^>]*property=""og:title""[^>]*content=""([^""]*)""|<meta[^>]*content=""([^""]*)""[^>]*property=""og:title""", RegexOptions.IgnoreCase);
                    string t = Regex.Replace(WebUtility.HtmlDecode(og.Groups[1].Value + og.Groups[2].Value), @"\s+(on|-|\|)\s+TIDAL$", "", RegexOptions.IgnoreCase).Trim();
                    if (t.StartsWith("Not Found", StringComparison.OrdinalIgnoreCase)) return (null, null, null);
                    int by = t.LastIndexOf(" by ", StringComparison.Ordinal);
                    return by > 0 ? (t[..by].TrimEnd(',', ' '), t[(by + 4)..], null) : (t, "", null);
                case "Amazon Music":
                    return (null, null, "Amazon Music doesn't let anyone read its links. Type the song's name and artist.");
            }
            // a short link: see where it goes
            if (hops > 0) return (null, null, null);
            using HttpResponseMessage r = await Http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead);
            return r.RequestMessage?.RequestUri is { } to && to != u && Shop(to) == shop ? await ReadAsync(to, shop, 1) : (null, null, null);
        }

        private static async Task<JToken> AppleAsync(string id, string country)
        {
            using HttpResponseMessage r = await Http.GetAsync($"https://itunes.apple.com/lookup?id={id}&country={country}");
            return r.IsSuccessStatusCode ? (JObject.Parse(await r.Content.ReadAsStringAsync())["results"] as JArray)?.FirstOrDefault(x => (string)x["wrapperType"] == "track") : null;
        }

        private static string Text(string page, string pattern) { Match m = Regex.Match(page, pattern); return m.Success ? JsonConvert.DeserializeObject<string>(m.Groups[1].Value) : null; }
    }
}
