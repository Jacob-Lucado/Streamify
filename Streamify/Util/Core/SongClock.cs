using System;

namespace Streamify.Util.Core
{
    /// <summary>
    /// Where the song really is, to a fraction of a second. Pear only tells whole seconds, and some of those arrive late, so the least
    /// delayed ones set the clock and it runs by itself in between.
    /// </summary>
    internal sealed class SongClock
    {
        private string _key; private bool _playing; private double _pos; private DateTime _at; private double _read = -1; private double _least = double.MaxValue; private int _n;
        /// <summary>True once after the song jumped: another song, a seek, or it started or stopped.</summary>
        public bool Jumped { get; private set; }
        public bool Seen() { bool j = Jumped; Jumped = false; return j; }

        public double Now(DateTime now) => _pos + (_playing ? (now - _at).TotalMilliseconds : 0);

        /// <summary>A new reading. at is when it came in.</summary>
        public void Read(string key, double ms, DateTime at, bool playing)
        {
            bool same = key == _key && playing == _playing; if (same && ms == _read) return;
            double est = Now(at); bool whole = ms % 1000 == 0; _read = ms;
            if (!same || ms > est + 1200 || ms + (whole ? 1000 : 0) + 400 < est) { Jumped = true; Set(ms, at); _key = key; _playing = playing; return; }
            if (!whole || ms > est) { Set(ms, at); return; }
            // behind by the same bit every time means the clock runs ahead, like after the player stopped to load
            _least = Math.Min(_least, est - ms); if (++_n < 5) return; double off = _least; _least = double.MaxValue; _n = 0; if (off > 250) Set(est - off, at);
        }
        private void Set(double pos, DateTime at) { _pos = pos; _at = at; _least = double.MaxValue; _n = 0; }
    }
}
