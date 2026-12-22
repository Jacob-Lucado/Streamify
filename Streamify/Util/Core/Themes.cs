using Streamify.Models;
using Streamify.Util.Core.Actions;
using Streamify.Util.Core.Twitch;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Streamify.Util.Core
{
    /// <summary>What requests have to fit. Empty or 0 means anything goes.</summary>
    internal sealed class Theme { public string Name { get; set; } = ""; public int From { get; set; } public int To { get; set; } public string Genre { get; set; } = ""; public string Words { get; set; } = ""; public DateTime? Until { get; set; } }

    /// <summary>Theme hours: for a while, only songs from a decade, a genre or an artist can be requested. Works for every source.</summary>
    internal static class Themes
    {
        public static readonly (string Id, string Name, string[] Has)[] Genres =
        [
            ("rock", "Rock", ["rock", "alternative", "punk", "grunge", "indie"]), ("metal", "Metal", ["metal", "hardcore"]), ("hiphop", "Hip-hop", ["hip-hop", "hip hop", "rap", "trap"]),
            ("electronic", "Electronic", ["electronic", "dance", "house", "techno", "dubstep", "trance", "drum", "bass", "garage", "ambient"]), ("pop", "Pop", ["pop"]), ("rnb", "R&B and soul", ["r&b", "soul", "funk", "disco"]),
            ("country", "Country and folk", ["country", "folk", "americana", "bluegrass"]), ("latin", "Latin", ["latin", "reggaeton", "salsa", "urbano", "música", "bossa"]), ("jazz", "Jazz and blues", ["jazz", "blues"]),
            ("classical", "Classical", ["classical", "opera", "orchestral"]), ("score", "Games, movies and anime", ["soundtrack", "video game", "anime", "score", "original"]), ("reggae", "Reggae", ["reggae", "ska", "dub", "dancehall"]), ("holiday", "Holiday", ["holiday", "christmas"])
        ];
        private static DateTime _sent, _told;
        public static Theme Now { get { Theme t = QueueRules.Data.Theme; return t != null && (t.Until == null || t.Until > DateTime.Now) ? t : null; } }

        /// <summary>"80s metal", for chat and the overlay.</summary>
        public static string Describe(Theme t)
        {
            if (t.Name.Trim().Length > 0) return t.Name.Trim();
            string when = t.From > 0 && t.To == t.From + 9 && t.From % 10 == 0 ? t.From < 2000 ? $"{t.From % 100}s" : $"{t.From}s" : t.From > 0 && t.To > 0 ? $"{t.From} to {t.To}" : t.From > 0 ? $"{t.From} and newer" : t.To > 0 ? $"{t.To} and older" : "";
            string g = Genres.FirstOrDefault(x => x.Id == t.Genre).Name ?? ""; if (when.Length > 0 && g.Length > 0) g = char.ToLower(g[0]) + g[1..];
            return string.Join(" ", new[] { when, g, t.Words.Trim() }.Where(x => x.Length > 0));
        }

        public static bool Start(Theme t, int minutes)
        {
            if (Describe(t).Length == 0 || t.From == 0 && t.To == 0 && t.Genre.Length == 0 && t.Words.Trim().Length == 0) return false;
            t.Until = minutes > 0 ? DateTime.Now.AddMinutes(minutes) : null; QueueRules.Data.Theme = t; QueueRules.Save(); _sent = DateTime.UtcNow; Stage.Soon(); Crowd.Tell();
            _ = TwitchHandler.SayInChatAsync($"🎶 Theme time: {Describe(t)}!{(minutes > 0 ? $" For the next {(minutes % 60 == 0 ? minutes == 60 ? "hour" : $"{minutes / 60} hours" : $"{minutes} minutes")}, only" : " Only")} songs that fit can be requested."); ActionEngine.AddFeed("🎶", "Theme", Describe(t)); return true;
        }
        public static void Stop(bool say = true)
        {
            if (QueueRules.Data.Theme is not { } t) return; QueueRules.Data.Theme = null; QueueRules.Save(); Stage.Soon(); Crowd.Tell();
            if (say) _ = TwitchHandler.SayInChatAsync($"🎶 That's it for {Describe(t)}. Request anything you like.");
        }

        public static void Tick()
        {
            if (QueueRules.Data.Theme is not { } t) return;
            if (t.Until != null && t.Until <= DateTime.Now) { Stop(); return; }
            if (DateTime.UtcNow - _sent > TimeSpan.FromMinutes(4)) { _sent = DateTime.UtcNow; Stage.Soon(); } // the site forgets after ten quiet minutes
        }

        public static void OnChat(string message)
        {
            if (!message.Equals("!theme", StringComparison.OrdinalIgnoreCase) || Now is not { } t || DateTime.UtcNow - _told < TimeSpan.FromSeconds(8)) return;
            _told = DateTime.UtcNow; _ = TwitchHandler.SayInChatAsync($"🎶 The theme is {Describe(t)}{(t.Until != null ? $", until {t.Until:h:mm tt}" : "")}.");
        }

        /// <summary>Why a song doesn't fit, or null when it does.</summary>
        internal static string Misfit(Theme t, Facts f, string artist, string title, bool unknownIsFine)
        {
            string what = Describe(t);
            if (t.Words.Trim().Length > 0) { string all = QueueRules.Letters($"{artist} {title}"); if (!t.Words.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(w => QueueRules.Letters(w) is { Length: > 0 } l && all.Contains(l))) return $"it's {what} time right now, and {title} doesn't fit."; }
            if (t.From == 0 && t.To == 0 && t.Genre.Length == 0) return null;
            if (f is not { Found: true }) return unknownIsFine ? null : $"it's {what} time right now, and nothing is known about {title}. Try another one.";
            if (f.Year > 0 && (t.From > 0 && f.Year < t.From || t.To > 0 && f.Year > t.To)) return $"it's {what} time right now, and {title} is from {f.Year}.";
            if (t.Genre.Length > 0 && Genres.FirstOrDefault(g => g.Id == t.Genre).Has is { } has && !has.Any(h => f.Genre.Contains(h, StringComparison.OrdinalIgnoreCase))) return $"it's {what} time right now, and {title} is {f.Genre}.";
            return null;
        }
        public static object State() => Now is { } t ? new { name = Describe(t) } : null;
    }

    /// <summary>A short message that shows on stream when the viewer's song starts: "!ssr song | for my mom, happy birthday".</summary>
    internal static class Dedications
    {
        private sealed record Note(string User, string Text, DateTime At) { public string Key { get; init; } = ""; public string Id { get; init; } = ""; public string Title { get; init; } = ""; public string Cover { get; init; } = ""; }
        private static readonly Dictionary<string, Note> Coming = new(StringComparer.OrdinalIgnoreCase); private static readonly List<Note> Waiting = []; private static string _last = ""; private static object _state; private static DateTime _clear;
        private static readonly object Gate = new();

        /// <summary>Takes the message off a request and keeps it for when the song is in the queue. What's left is the song.</summary>
        public static string Take(string user, string input)
        {
            if (!QueueRules.Data.Notes || string.IsNullOrEmpty(user) || input == null) return input;
            int at = input.IndexOf('|'); lock (Gate) Coming.Remove(user); if (at <= 0) return input;
            string text = Regex.Replace(input[(at + 1)..], @"\s+", " ").Trim(); if (text.Length > 120) text = text[..119] + "…";
            // no links on stream
            if (text.Length > 0 && !Regex.IsMatch(text, @"https?:|www\.|\w\.(com|net|org|gg|tv|io|me|xyz|co|ru|link|shop)\b", RegexOptions.IgnoreCase)) lock (Gate) Coming[user] = new Note(user, text, DateTime.UtcNow);
            return input[..at].Trim();
        }

        public static void Placed(RequestObject r)
        {
            lock (Gate)
            {
                if (r.Requester == null || !Coming.Remove(r.Requester, out Note n) || DateTime.UtcNow - n.At > TimeSpan.FromHours(2)) return;
                Waiting.Add(n with { Key = QueueRules.Key(r.Artist, r.Title), Id = r.Trackid ?? "", Title = r.Title ?? "", Cover = r.Albumcover ?? "" }); if (Waiting.Count > 100) Waiting.RemoveAt(0);
            }
        }

        public static void Tick()
        {
            if (_clear != default && DateTime.UtcNow > _clear) { _clear = default; _state = null; Stage.Soon(); }
            if (GlobalObjects.CurrentSong is not { IsPlaying: true, Title.Length: > 0 } s) return;
            string now = (s.SongId ?? "") + s.Title; if (now == _last) return; _last = now; string key = QueueRules.Key(s.Artists, s.Title); Note n;
            lock (Gate) { n = Waiting.FirstOrDefault(x => x.Id.Length > 0 && x.Id == s.SongId || key.Length > 0 && x.Key == key); if (n != null) Waiting.Remove(n); }
            if (n == null) return;
            _state = new { id = Guid.NewGuid().ToString("N"), who = n.User, text = n.Text, title = s.Title, cover = n.Cover }; _clear = DateTime.UtcNow.AddSeconds(12); Stage.Soon();
            _ = TwitchHandler.SayInChatAsync($"💌 {n.User} sends this one with: \"{n.Text}\""); ActionEngine.AddFeed("💌", $"{n.User}: {n.Text}", s.Title);
        }
        public static object State() => _state;
    }
}
