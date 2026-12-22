using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Streamify.Mac
{
    /// <summary>Synced lyrics for Overview and the mini player, the same ones the overlays show. Use it on the UI thread.</summary>
    public sealed class Lyrics(Engine engine)
    {
        private string _key = "";
        private int _tries;
        private bool _loading, _instrumental;
        private DateTime _retryAt;
        private List<(int ms, string text)> _lines = new();

        // the player is asked about once a second, so count on from its last answer in between
        private Track _track;
        private DateTime _trackAt;

        public int PositionMs()
        {
            var t = engine.Current;
            if (t == null) return 0;
            if (!ReferenceEquals(t, _track)) { _track = t; _trackAt = DateTime.UtcNow; }
            return t.PositionMs + (t.Playing ? (int)(DateTime.UtcNow - _trackAt).TotalMilliseconds : 0);
        }

        /// <summary>The line being sung and the ones around it. Note says why when there's nothing to show.</summary>
        public (string before, string now, string next, string note) Current()
        {
            var t = engine.Current;
            if (t == null || t.Title.Length == 0) return ("", "", "", "Play something and the lyrics show up here.");
            if (!engine.Svc.SignedIn) return ("", "", "", "Sign in to see synced lyrics.");
            if (t.Key != _key) { _key = t.Key; _lines = new(); _tries = 0; _instrumental = false; _retryAt = DateTime.UtcNow.AddSeconds(1.5); }
            if (_lines.Count == 0 && !_instrumental && !_loading && _tries < 3 && DateTime.UtcNow >= _retryAt) _ = LoadAsync(t.Key, t.Title);
            if (_instrumental) return ("", "", "", "Instrumental. Just vibe.");
            if (_lines.Count == 0) return ("", "", "", _tries >= 3 ? "No synced lyrics for this one." : "Looking for the lyrics…");
            int at = PositionMs(), i = -1;
            while (i + 1 < _lines.Count && _lines[i + 1].ms <= at) i++;
            string line(int n) => n < 0 || n >= _lines.Count ? "" : string.IsNullOrWhiteSpace(_lines[n].text) ? "♪" : _lines[n].text;
            return (line(i - 1), i < 0 ? "♪" : line(i), line(i + 1), null);
        }

        private async Task LoadAsync(string key, string title)
        {
            _loading = true;
            var (lines, current, instrumental) = await engine.Svc.LyricsForAsync(title);
            _loading = false;
            if (key != _key) return;
            if (current) { _lines = lines; _instrumental = instrumental; }
            _tries++; _retryAt = DateTime.UtcNow.AddSeconds(3);
        }
    }
}
