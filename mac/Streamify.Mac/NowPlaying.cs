using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Streamify.Mac
{
    public sealed class Track
    {
        public string Source = "";      // "Spotify", "Apple Music", "YouTube", ...
        public string Player = "Other"; // what the site calls it: Spotify, YouTube, SoundCloud or Other
        public string Id = "";
        public string Title = "";
        public string Artist = "";
        public string Cover = "";
        public int DurationMs;
        public int PositionMs;
        public bool Playing;
        public string Key => Id.Length > 0 ? Id : Artist + "\n" + Title;
    }

    /// <summary>
    /// Finds what's playing on the Mac. Spotify and Apple Music answer through AppleScript (macOS asks once to allow it);
    /// browsers are read from their tab titles, so YouTube, YouTube Music and SoundCloud work in Chrome, Brave, Edge, Arc
    /// and Safari. An app is only asked when it's already open, so nothing gets launched by accident.
    /// </summary>
    public static class NowPlaying
    {
        private const char F = '\u001f';
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
        private static readonly ConcurrentDictionary<string, string> CoverCache = new();

        private static readonly (string proc, string name, string id, bool safari)[] Browsers =
        [
            ("Google Chrome.app/Contents/MacOS/Google Chrome", "Chrome", "com.google.Chrome", false),
            ("Brave Browser.app/Contents/MacOS/Brave Browser", "Brave", "com.brave.Browser", false),
            ("Microsoft Edge.app/Contents/MacOS/Microsoft Edge", "Edge", "com.microsoft.edgemac", false),
            ("Arc.app/Contents/MacOS/Arc", "Arc", "company.thebrowser.Browser", false),
            ("Vivaldi.app/Contents/MacOS/Vivaldi", "Vivaldi", "com.vivaldi.Vivaldi", false),
            ("Safari.app/Contents/MacOS/Safari", "Safari", "com.apple.Safari", true),
        ];

        /// <summary>The best guess at what's on right now, or null.</summary>
        public static async Task<Track> ReadAsync(string source)
        {
            if (MacRadio.On) return MacRadio.Hushed ? await SpotifyAsync() : MacRadio.Now();
            string ps = await RunAsync("/bin/ps", "-axo comm");
            bool spotifyOpen = ps.Contains("Spotify.app/Contents/MacOS/Spotify"), musicOpen = ps.Contains("Music.app/Contents/MacOS/Music");

            Track spotify = null, music = null, web = null;
            if (spotifyOpen && source is "auto" or "spotify") spotify = await SpotifyAsync();
            if (musicOpen && source is "auto" or "music") music = await MusicAsync();
            if (source is "auto" or "browser" && (spotify?.Playing != true) && (music?.Playing != true))
                foreach (var b in Browsers)
                    if (ps.Contains(b.proc) && (web = await BrowserAsync(b.name, b.id, b.safari)) != null) break;

            // something actually playing wins; a paused Spotify or Music still shows (paused) over nothing
            return new[] { spotify, music, web }.FirstOrDefault(t => t?.Playing == true) ?? web ?? spotify ?? music;
        }

        internal static async Task<Track> SpotifyAsync()
        {
            const string script = """
                tell application id "com.spotify.client"
                  if player state is stopped then return ""
                  set t to current track
                  set d to (ASCII character 31)
                  return (player state as string) & d & (name of t) & d & (artist of t) & d & (duration of t) & d & (player position) & d & (artwork url of t) & d & (id of t)
                end tell
                """;
            string[] p = (await OsaAsync(script)).Split(F);
            if (p.Length < 7 || p[1].Length == 0) return null;
            bool ad = p[6].StartsWith("spotify:ad", StringComparison.Ordinal);
            if (ad) return null;
            return new Track
            {
                Source = "Spotify", Player = "Spotify", Playing = p[0] == "playing", Title = p[1], Artist = p[2],
                DurationMs = (int)Num(p[3]), PositionMs = (int)(Num(p[4]) * 1000), Cover = p[5], Id = p[6].Replace("spotify:track:", "")
            };
        }

        private static async Task<Track> MusicAsync()
        {
            const string script = """
                tell application id "com.apple.Music"
                  if player state is stopped then return ""
                  set t to current track
                  set d to (ASCII character 31)
                  return (player state as string) & d & (name of t) & d & (artist of t) & d & (duration of t) & d & (player position) & d & (album of t)
                end tell
                """;
            string[] p = (await OsaAsync(script)).Split(F);
            if (p.Length < 6 || p[1].Length == 0) return null;
            var t = new Track
            {
                Source = "Apple Music", Playing = p[0] == "playing", Title = p[1], Artist = p[2],
                DurationMs = (int)(Num(p[3]) * 1000), PositionMs = (int)(Num(p[4]) * 1000), Id = "am:" + p[2] + "|" + p[1]
            };
            t.Cover = await AppleCoverAsync(t.Artist, t.Title, p[5]);
            return t;
        }

        private static async Task<Track> BrowserAsync(string name, string bundleId, bool safari)
        {
            // Every tab's title and address. The tab in front of each window comes first and is marked, so it wins ties.
            // (Names like "at" and "out" are AppleScript's own words, so the variables here stay clear of them.)
            string front = safari ? "current tab" : "active tab", label = safari ? "name" : "title";
            string script = $$"""
                tell application id "{{bundleId}}"
                  set acc to ""
                  set sepA to (ASCII character 31)
                  set sepB to (ASCII character 30)
                  repeat with w in windows
                    try
                      set frontTab to {{front}} of w
                      set acc to acc & "1" & sepA & ({{label}} of frontTab) & sepA & (URL of frontTab) & sepB
                    end try
                    try
                      repeat with oneTab in tabs of w
                        set acc to acc & "0" & sepA & ({{label}} of oneTab) & sepA & (URL of oneTab) & sepB
                      end repeat
                    end try
                  end repeat
                  return acc
                end tell
                """;
            string raw = await OsaAsync(script);
            Track best = null;
            foreach (string row in raw.Split('\u001e', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] p = row.Split(F);
                if (p.Length < 3) continue;
                var t = FromTab(p[1].Trim(), p[2].Trim(), name);
                if (t == null) continue;
                // A plain YouTube video in a background tab is usually just parked there, so only the one in front counts.
                if (p[0] != "1" && t.Source.StartsWith("YouTube ·", StringComparison.Ordinal)) continue;
                if (t.Playing) return t;
                best ??= t;
            }
            return best;
        }

        private static readonly Regex YtId = new(@"[?&]v=([\w-]{11})", RegexOptions.Compiled);
        private static readonly Regex Counter = new(@"^\(\d+\)\s*", RegexOptions.Compiled);

        /// <summary>Turns a browser tab into a song, if it's one of the music sites.</summary>
        internal static Track FromTab(string title, string url, string browser)
        {
            if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(url)) return null;
            title = Counter.Replace(title, "");
            if (url.Contains("music.youtube.com/watch"))
            {
                string t = Regex.Replace(title, @"\s*-\s*YouTube Music$", "");
                if (t.Length == 0 || t == "YouTube Music") return null;
                string id = YtId.Match(url) is { Success: true } m ? m.Groups[1].Value : "";
                var (artist, song) = Split(t);
                return new Track { Source = "YouTube Music · " + browser, Player = "YouTube", Id = id, Title = song, Artist = artist, Playing = true, Cover = id.Length > 0 ? $"https://i.ytimg.com/vi/{id}/hqdefault.jpg" : "" };
            }
            if (url.Contains("youtube.com/watch") || url.Contains("youtu.be/"))
            {
                string t = Regex.Replace(title, @"\s*-\s*YouTube$", "");
                if (t.Length == 0 || t == "YouTube") return null;
                string id = YtId.Match(url) is { Success: true } m ? m.Groups[1].Value : Regex.Match(url, @"youtu\.be/([\w-]{11})").Groups[1].Value;
                var (artist, song) = Split(Clean(t));
                return new Track { Source = "YouTube · " + browser, Player = "YouTube", Id = id, Title = song, Artist = artist, Playing = true, Cover = id.Length > 0 ? $"https://i.ytimg.com/vi/{id}/hqdefault.jpg" : "" };
            }
            if (url.Contains("soundcloud.com/"))
            {
                // SoundCloud puts ▶ in front of the title while it plays
                bool playing = title.StartsWith("▶", StringComparison.Ordinal);
                string t = title.TrimStart('▶', ' ');
                if (!playing && !t.StartsWith("Stream ", StringComparison.Ordinal)) return null;
                t = Regex.Replace(t, @"\s*\|\s*Listen online.*$", "");
                if (t.StartsWith("Stream ", StringComparison.Ordinal)) t = t[7..];
                string song = t, artist = "";
                int by = t.LastIndexOf(" by ", StringComparison.Ordinal);
                if (by > 0) { song = t[..by]; artist = t[(by + 4)..]; }
                if (song.Length == 0) return null;
                return new Track { Source = "SoundCloud · " + browser, Player = "SoundCloud", Id = "sc:" + url.Split('?')[0], Title = song, Artist = artist, Playing = playing };
            }
            return null;
        }

        private static string Clean(string t) => Regex.Replace(t, @"\s*[\(\[](official|lyric|lyrics|audio|video|music video|hd|4k|visualizer|official audio|official video|official music video)[^\)\]]*[\)\]]", "", RegexOptions.IgnoreCase).Trim();

        private static (string artist, string title) Split(string t)
        {
            foreach (string sep in new[] { " - ", " – ", " — ", " • " })
            {
                int i = t.IndexOf(sep, StringComparison.Ordinal);
                if (i > 0) return (t[..i].Trim(), t[(i + sep.Length)..].Trim());
            }
            return ("", t.Trim());
        }

        /// <summary>Apple Music doesn't share artwork links, so look the song up in Apple's public search for its cover.</summary>
        private static async Task<string> AppleCoverAsync(string artist, string title, string album)
        {
            string key = artist + "|" + title;
            if (CoverCache.TryGetValue(key, out string hit)) return hit;
            string url = "";
            try
            {
                string q = Uri.EscapeDataString($"{artist} {title}");
                var j = JsonNode.Parse(await Http.GetStringAsync($"https://itunes.apple.com/search?term={q}&entity=song&limit=1"));
                url = ((string)j?["results"]?[0]?["artworkUrl100"] ?? "").Replace("100x100bb", "600x600bb");
            }
            catch { /* no cover is fine */ }
            if (CoverCache.Count > 300) CoverCache.Clear();
            CoverCache[key] = url;
            return url;
        }

        private static double Num(string s) => double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;

        /// <summary>Set when macOS said no to reading an app, so the window can say how to allow it.</summary>
        public static string Blocked { get; private set; } = "";
        private static bool _answered; // the very first question can sit behind macOS's "allow?" box, so it gets longer

        private static async Task<string> OsaAsync(string script)
        {
            string err = "";
            string r = await RunAsync("/usr/bin/osascript", null, script, _answered ? 5000 : 60000, e => err = e);
            if (r.Length > 0) { _answered = true; Blocked = ""; }
            else if (err.Contains("-1743")) { _answered = true; Blocked = Regex.Match(script, "id \"([^\"]+)\"").Groups[1].Value; }
            else if (err.Length > 0) Log.Once("AppleScript: " + err);
            return r;
        }

        /// <summary>Whether the buttons work for what's on.</summary>
        public static bool CanControl(string source) => source is "Spotify" or "Apple Music" || source?.StartsWith("Radio", StringComparison.Ordinal) == true;

        /// <summary>Play or pause, next, previous: for the Spotify and Music apps, and the radio.</summary>
        public static Task ControlAsync(string source, string what)
        {
            if (source?.StartsWith("Radio", StringComparison.Ordinal) == true) return Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { if (what == "next") MacRadio.Step(1); else if (what == "previous") MacRadio.Step(-1); else MacRadio.Toggle(); }).GetTask();
            string id = source == "Spotify" ? "com.spotify.client" : source == "Apple Music" ? "com.apple.Music" : null;
            string cmd = what switch { "next" => "next track", "previous" => "previous track", _ => "playpause" };
            return id == null ? Task.CompletedTask : RunAsync("/usr/bin/osascript", null, $"tell application id \"{id}\" to {cmd}");
        }

        internal static async Task<string> RunAsync(string file, string args, string stdin = null, int timeoutMs = 5000, Action<string> onError = null)
        {
            try
            {
                var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = stdin != null, UseShellExecute = false, CreateNoWindow = true };
                if (args != null) foreach (string a in args.Split(' ', StringSplitOptions.RemoveEmptyEntries)) psi.ArgumentList.Add(a);
                if (stdin != null) psi.ArgumentList.Add("-");
                using var p = Process.Start(psi);
                if (p == null) return "";
                if (stdin != null) { await p.StandardInput.WriteAsync(stdin); p.StandardInput.Close(); }
                var read = p.StandardOutput.ReadToEndAsync();
                var errs = p.StandardError.ReadToEndAsync();
                if (await Task.WhenAny(read, Task.Delay(timeoutMs)) != read) { try { p.Kill(); } catch { } return ""; }
                string text = (await read).TrimEnd('\n', '\r');
                if (onError != null) onError((await errs).Trim());
                return text;
            }
            catch { return ""; }
        }
    }
}
