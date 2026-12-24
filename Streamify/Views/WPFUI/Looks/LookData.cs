using Streamify.Models;
using Streamify.Models.Spotify;
using Streamify.Util.Core;
using Streamify.Util.General;
using Streamify.Util.Spotify;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Streamify.Views.WPFUI.Looks
{
    /// <summary>One song in line, or one a viewer is asking for.</summary>
    public sealed class LookSong
    {
        public string Title = "", Artist = "", Who = "", Cover = ""; public bool Asking;
        internal WaitingRequest Ask;
        public string Key => $"{Title}|{Artist}|{Who}";
    }

    /// <summary>What a Home layout draws, looked up a few times a second.</summary>
    public sealed class LookData
    {
        private const string Art = "pack://application:,,,/Streamify;component/Resources/Themes/";
        public string Title = "", Artist = "", Who = "", Cover = "", Url = "", Before = "", Line = "", After = "", Note;
        public int At, Total, WaitingCount; public bool On, Playing, Open, Kept;
        public List<LookSong> Asks = [], Next = []; public List<string> Done = [];
        public string By => Artist.Length > 0 && Who.Length > 0 ? $"{Artist}, for {Who}" : Artist.Length > 0 ? Artist : Who.Length > 0 ? $"For {Who}" : "";
        public double Part => Total > 0 ? Math.Clamp((double)At / Total, 0, 1) : 0;
        public static string Clock(int ms) { int s = Math.Max(0, ms) / 1000; return s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}"; }

        // the songs that already played while Streamify was open, for the set list
        private static readonly List<string> Played = []; private static string _last = "", _lastName = "";
        public static DateTime Began { get; } = DateTime.Now;

        private static string Viewer(string who) => string.IsNullOrWhiteSpace(who) || who is "Spotify" or "YouTube" or "SoundCloud" or "Radio" or "Skipping..." ? "" : who;

        /// <summary>Shows the made-up songs on the real Home, for the pictures of every window size.</summary>
        internal static bool Pretend;

        /// <summary>Remembers what played, and tells the theme which cover is on.</summary>
        public static void Watch()
        {
            TrackInfo s = GlobalObjects.CurrentSong; if (string.IsNullOrWhiteSpace(s?.Title)) return; AppThemes.SongCover(s.Albums?.FirstOrDefault()?.Url);
            string key = $"{s.SongId}|{s.Title}"; if (key == _last) return; if (_lastName.Length > 0) { Played.Add(_lastName); if (Played.Count > 40) Played.RemoveAt(0); } _last = key; _lastName = s.Title;
        }

        public static LookData Live()
        {
            if (Pretend) return Demo();
            TrackInfo s = GlobalObjects.CurrentSong; LookData d = new() { On = !string.IsNullOrWhiteSpace(s?.Title), Playing = PlayerControls.LooksPlaying, Open = PlayerControls.RequestsOpen, Kept = Favorites.HasCurrent };
            if (d.On)
            {
                d.Title = s.Title; d.Artist = s.Artists ?? ""; d.Cover = s.Albums?.FirstOrDefault()?.Url ?? ""; d.Url = s.Url ?? ""; d.Total = s.DurationTotal; d.At = Math.Clamp(LyricsService.PositionMs(), 0, Math.Max(0, d.Total));
                d.Who = Viewer(GlobalObjects.ReqList.FirstOrDefault(r => r.Trackid == s.SongId)?.Requester);
            }
            d.Done = Played.TakeLast(6).ToList();
            (d.Before, d.Line, d.After, d.Note) = LyricsService.Current();
            d.WaitingCount = Approvals.Waiting.Count; d.Asks = Approvals.Waiting.Take(8).Select(w => new LookSong { Title = w.Title, Artist = w.Artist, Who = w.Requester, Cover = w.Cover ?? "", Ask = w, Asking = true }).ToList();
            d.Next = GlobalObjects.QueueTracks?.Where(t => t != null && t.Played != -1 && (string.IsNullOrEmpty(s?.SongId) || t.Trackid != s.SongId)).Take(12).Select(t => new LookSong { Title = string.IsNullOrWhiteSpace(t.Title) ? "?" : t.Title, Artist = t.Artist ?? "", Who = Viewer(t.Requester), Cover = t.Albumcover ?? "" }).ToList() ?? [];
            return d;
        }

        /// <summary>Made-up songs, for the pictures on the Themes page.</summary>
        public static LookData Demo()
        {
            LookSong S(string t, string a, string w, string c, bool ask = false) => new() { Title = t, Artist = a, Who = w, Cover = $"{Art}demo-{c}.jpg", Asking = ask };
            return new()
            {
                On = true, Playing = true, Open = true, Title = "Midnight Run", Artist = "Neon Harbor", Who = "MochiBear", Cover = Art + "demo.jpg", At = 84000, Total = 206000, WaitingCount = 3,
                Before = "Every light on the freeway blinks", Line = "and I'm still in the outside lane", After = "Turn it up till the mirrors shake", Done = ["Coin Drop", "Carpet Lights"],
                Asks = [S("Loaded Dice", "Tumble", "BigDonk", "dicebox", true), S("First Snow", "Pine Choir", "Riley", "snowchoir", true), S("Price Drop", "Clearance", "Zephyr", "tags", true)],
                Next = [S("Soft Keys", "Keycap City", "Nova", "keycity"), S("Quiet Arcade", "Last Token", "ToastyJay", "tags"), S("Snow Globe", "Pine Choir", "Riley", "snowchoir"), S("Double Six", "Tumble", "BigDonk", "dicebox")]
            };
        }

        public static Task Yes(LookSong s) => s?.Ask == null ? Task.CompletedTask : Approvals.ApproveAsync(s.Ask);
        public static Task No(LookSong s) => s?.Ask == null ? Task.CompletedTask : Approvals.DeclineAsync(s.Ask);
    }
}
