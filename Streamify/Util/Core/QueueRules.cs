using Newtonsoft.Json;
using Streamify.Models;
using Streamify.Models.Queue;
using Streamify.Util.Configuration;
using Streamify.Util.General;
using Streamify.Util.SoundCloud;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;

namespace Streamify.Util.Core
{
    internal sealed class HeardSong { public string Id { get; set; } = ""; public string Key { get; set; } = ""; public DateTime At { get; set; } }

    internal sealed class QueueRuleData
    {
        public bool AnyLink { get; set; } = true; public bool Turns { get; set; }
        /// <summary>For how many hours a song that played can't be asked for again. 0 is off.</summary>
        public int RepeatHours { get; set; }
        /// <summary>The theme that's on, or null.</summary>
        public Theme Theme { get; set; }
        /// <summary>Songs the theme can't be checked for are let in.</summary>
        public bool UnknownFits { get; set; } = true;
        public bool Clean { get; set; } public bool Notes { get; set; } public bool FactCommand { get; set; } = true;
        /// <summary>How many bits move a viewer's song to the front. 0 is off.</summary>
        public int FrontBits { get; set; }
        public List<HeardSong> Heard { get; set; } = [];
    }

    /// <summary>Rules for the request queue that count for every source. Kept in queuerules.json.</summary>
    internal static class QueueRules
    {
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "queuerules.json");
        private static readonly object Gate = new();
        private static QueueRuleData _d;

        public static QueueRuleData Data
        {
            get
            {
                lock (Gate)
                {
                    if (_d != null) return _d;
                    try { if (File.Exists(FilePath)) _d = JsonConvert.DeserializeObject<QueueRuleData>(File.ReadAllText(FilePath)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read queuerules.json: {ex.Message}"); }
                    _d ??= new QueueRuleData(); _d.Heard ??= [];
                    return _d;
                }
            }
        }

        public static void Save() { QueueRuleData d = Data; lock (Gate) try { File.WriteAllText(FilePath, JsonConvert.SerializeObject(d, Formatting.Indented)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save queuerules.json: {ex.Message}"); } }

        // ----- the same song from two places -----

        private const string Extras = @"official|video|audio|lyrics?|visuali[sz]er|remaster(ed)?|\bhd\b|\bhq\b|\b4k\b|\bmv\b|explicit|\bfeat\b|\bft\b|featuring|out now|free download|\bprod\b";

        /// <summary>A title without the parts that differ between places, like "(Official Video)". "Remix" and "Live" stay: those are other recordings.</summary>
        private static string Clean(string title)
        {
            string t = title ?? "";
            t = Regex.Replace(t, @"[\(\[\{][^\)\]\}]*[\)\]\}]", m => Regex.IsMatch(m.Value, Extras, RegexOptions.IgnoreCase) && !Regex.IsMatch(m.Value, @"remix|\blive\b", RegexOptions.IgnoreCase) ? " " : m.Value);
            t = Regex.Replace(t, @"\s+-\s+(\d{4}\s+)?remaster(ed)?(\s+\d{4})?$", "", RegexOptions.IgnoreCase);
            t = Regex.Replace(t, @"\s+(feat|ft)\.?\s.*$", "", RegexOptions.IgnoreCase);
            return Regex.Replace(t, @"\s{2,}", " ").Trim();
        }

        private static (string Artist, string Title) Split(string artist, string title)
        {
            string t = Clean(title), a = Regex.Split(artist ?? "", @"\s*(?:,|&|\bfeat\b|\bft\b)\s*", RegexOptions.IgnoreCase)[0].Trim();
            int dash = t.IndexOf(" - ", StringComparison.Ordinal);
            // uploads are often named "Artist - Song", and then the account isn't always the artist
            return dash > 0 && !Regex.IsMatch(t[(dash + 3)..], @"^(live|remix|acoustic|radio edit|instrumental)", RegexOptions.IgnoreCase) ? (Clean(t[..dash]), t[(dash + 3)..].Trim()) : (a, t);
        }

        public static string Search(string artist, string title) { (string a, string t) = Split(artist, title); return $"{t} {a}".Trim(); }

        public static string ArtistOf(string artist, string title) => Split(artist, title).Artist;
        public static string TitleOf(string artist, string title) => Split(artist, title).Title;

        internal static string Letters(string s) => new((s ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        /// <summary>Two songs with the same key are the same song, wherever they're from. Empty when there's too little to go by.</summary>
        internal static string Key(string artist, string title)
        {
            (string a, string t) = Split(artist, title); a = Letters(Regex.Split(a, @"\s*(?:,|&)\s*")[0]); t = Letters(t);
            return a.Length == 0 || t.Length == 0 ? "" : a + "|" + t;
        }

        /// <summary>The song that's on now. Remembered for a day.</summary>
        public static void Heard(string id, string artist, string title)
        {
            string key = Key(artist, title); id ??= ""; if (key.Length == 0 && id.Length == 0) return;
            QueueRuleData d = Data;
            lock (Gate)
            {
                HeardSong last = d.Heard.LastOrDefault();
                if (last != null && last.Id == id && last.Key == key) { last.At = DateTime.UtcNow; return; }
                d.Heard.RemoveAll(h => DateTime.UtcNow - h.At > TimeSpan.FromHours(24)); d.Heard.Add(new HeardSong { Id = id, Key = key, At = DateTime.UtcNow });
            }
            Save();
        }

        /// <summary>Why this song can't be asked for right now, or null when it can. The theme and the clean rule may need to look the song up.</summary>
        public static async Task<string> CheckAsync(string id, string artist, string title)
        {
            if (Refuse(id, artist, title) is { } no) return no;
            Theme t = Themes.Now; if (t == null && !Data.Clean) return null;
            Facts f = t is { From: 0, To: 0, Genre.Length: 0 } && !Data.Clean ? null : await SongFacts.FindAsync(artist, title);
            if (Data.Clean && f is { Explicit: true }) return $"{title} has explicit lyrics, and those are off here.";
            return t == null ? null : Themes.Misfit(t, f, artist, title, Data.UnknownFits);
        }

        private static string Refuse(string id, string artist, string title)
        {
            string key = Key(artist, title); QueueRuleData d = Data;
            if (key.Length > 0)
            {
                if (GlobalObjects.CurrentSong is { } c && Key(c.Artists, c.Title) == key) return $"{title} is playing right now.";
                if (GlobalObjects.ReqList.ToList().Any(r => r.Played == 0 && Key(r.Artist, r.Title) == key)) return $"{title} is already in the queue.";
            }
            if (d.RepeatHours <= 0) return null;
            HeardSong h; lock (Gate) h = d.Heard.LastOrDefault(x => x.Id.Length > 0 && x.Id == id || key.Length > 0 && x.Key == key);
            if (h == null) return null;
            TimeSpan left = h.At.AddHours(d.RepeatHours) - DateTime.UtcNow;
            if (left <= TimeSpan.Zero) return null;
            int min = (int)Math.Ceiling(left.TotalMinutes);
            return $"{title} already played. It can be requested again in {(min >= 90 ? $"{Math.Round(min / 60.0)} hours" : min == 1 ? "a minute" : $"{min} minutes")}.";
        }

        /// <summary>The same for the request page and the Queue page. The streamer can always add what they like.</summary>
        public static async Task<string> RefuseFromAsync(string who, string id, string artist, string title) => string.IsNullOrEmpty(who) || string.Equals(who, Settings.TwitchUser?.DisplayName, StringComparison.OrdinalIgnoreCase) ? null : await CheckAsync(id, artist, title) is { } no ? char.ToUpperInvariant(no[0]) + no[1..] : null;

        // ----- moving songs around -----

        private static bool Waits(RequestObject x) => x is { Played: 0 } && x != Guests.Playing && x != SoundCloudPlayer.PlayingRequest && x.Trackid != GlobalObjects.CurrentSong?.SongId;
        /// <summary>Whether the streamer can move this one. Spotify's own queue is fixed, and a song the player picked itself isn't a request.</summary>
        public static bool CanMove(RequestObject r) => r != null && GlobalObjects.ReqList.Contains(r) && Waits(r) && !(Guests.Home == Enums.RequestPlayerType.Spotify && !Guests.Takes(r.PlayerType));
        public static bool IsFirst(RequestObject r) => GlobalObjects.ReqList.FirstOrDefault(Waits) == r;

        /// <summary>Puts a request where another one is. On the UI thread.</summary>
        public static async Task MoveAsync(RequestObject r, RequestObject to)
        {
            var q = GlobalObjects.ReqList; int a = q.IndexOf(r), b = q.IndexOf(to); if (r == to || a < 0 || b < 0 || !CanMove(r) || !Waits(to)) return;
            q.Move(a, b); SoundCloudPlayer.Reordered(); if (Guests.Home == Enums.RequestPlayerType.YouTube) await Twitch.TwitchHandler.EnsureOrderAsync(); await GlobalObjects.QueueUpdateQueueWindow();
        }
        public static Task MoveByAsync(RequestObject r, int by) { List<RequestObject> l = GlobalObjects.ReqList.Where(Waits).ToList(); int i = l.IndexOf(r) + by; return i >= 0 && i < l.Count ? MoveAsync(r, l[i]) : Task.CompletedTask; }
        public static Task MoveFirstAsync(RequestObject r) => GlobalObjects.ReqList.FirstOrDefault(Waits) is { } f ? MoveAsync(r, f) : Task.CompletedTask;

        // ----- skipping the line -----

        /// <summary>Moves a viewer's next song to the front. Says how it went. On the UI thread.</summary>
        public static async Task<(bool Ok, string Said)> FrontAsync(string user)
        {
            var q = GlobalObjects.ReqList;
            RequestObject r = q.FirstOrDefault(x => Waits(x) && string.Equals(x.Requester, user, StringComparison.OrdinalIgnoreCase)), first = q.FirstOrDefault(Waits);
            if (r == null) return (false, "you don't have a song waiting."); if (r == first) return (true, $"{r.Title} is already up next.");
            if (Guests.Home == Enums.RequestPlayerType.Spotify && !Guests.Takes(r.PlayerType)) return (false, "Spotify's own queue can't be rearranged.");
            await MoveAsync(r, first); return (true, $"{r.Title} is up next!");
        }

        /// <summary>Bits from a viewer, from Twitch's own thread.</summary>
        public static void OnCheer(string user, int bits)
        {
            if (Data.FrontBits <= 0 || bits < Data.FrontBits || string.IsNullOrEmpty(user)) return;
            Application.Current?.Dispatcher.BeginInvoke(async () => { try { (bool ok, string said) = await FrontAsync(user); if (ok) { _ = Twitch.TwitchHandler.SayInChatAsync($"⏫ Thanks {user}! {said}"); Actions.ActionEngine.AddFeed("⏫", $"{user} skipped the line", said); } } catch (Exception ex) { Logger.Warning(LogSource.Songrequest, $"Skip the line: {ex.Message}"); } });
        }

        // ----- taking turns -----

        /// <summary>
        /// Puts a request in the queue. With turns on, a viewer's second song waits until everyone's first has played. What's up next never changes.
        /// Spotify's own queue can't be rearranged, so its songs stay in order among themselves. On the UI thread.
        /// </summary>
        public static void Place(RequestObject r)
        {
            var q = GlobalObjects.ReqList; int at = q.Count; if (string.IsNullOrEmpty(r.Length) && r.PlayerType == nameof(Enums.RequestPlayerType.SoundCloud)) r.Length = SongLibrary.LengthOf(r.Trackid);
            if (Data.Turns)
            {
                static string Who(RequestObject x) => (x.Requester ?? "").Trim().ToLowerInvariant();
                static bool Fixed(RequestObject x) => Guests.Home == Enums.RequestPlayerType.Spotify && !Guests.Takes(x.PlayerType);
                bool Waits(RequestObject x) => x.Played == 0 && x != Guests.Playing && x != SoundCloudPlayer.PlayingRequest;
                int mine = q.Count(x => Waits(x) && Who(x) == Who(r)); Dictionary<string, int> seen = [];
                for (int i = 0; i < q.Count; i++)
                {
                    if (!Waits(q[i])) { at = q.Count; continue; }
                    int turn = seen.GetValueOrDefault(Who(q[i])); seen[Who(q[i])] = turn + 1;
                    if (Fixed(r) && Fixed(q[i])) at = q.Count;
                    else if (at == q.Count && turn > mine) at = i;
                }
            }
            q.Insert(at, r); Dedications.Placed(r); Aux.Placed(r);
        }
    }
}
