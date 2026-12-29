using Streamify.Util.Core.Actions;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace Streamify.Util.Core
{
    /// <summary>
    /// Hometown, the 3D island on Steam Value Checker: what the streamer is doing there, for words like %town% and for Actions.
    /// The site sends it along when the app asks for web requests, so it needs the app signed in and Upload song info on.
    /// </summary>
    internal static class TownLink
    {
        private static DateTime _at = DateTime.MinValue; private static bool _known, _on, _in; private static int _level = 1, _wins, _runs, _best, _left, _of, _kills;
        private static string _rank = "", _place = "", _race = "", _event = "";
        private static bool Fresh => _known && DateTime.UtcNow - _at < TimeSpan.FromSeconds(60);

        /// <summary>On the UI thread, every few seconds.</summary>
        public static void Heard(JsonElement root)
        {
            if (!root.TryGetProperty("town", out JsonElement t) || t.ValueKind != JsonValueKind.Object) { _known = false; _in = false; return; }
            string S(JsonElement e, string k) => e.TryGetProperty(k, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            int N(JsonElement e, string k) => e.TryGetProperty(k, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) ? (int)d : 0;
            bool B(JsonElement e, string k) => e.TryGetProperty(k, out JsonElement v) && v.ValueKind == JsonValueKind.True;
            _known = true; _at = DateTime.UtcNow; _on = B(t, "on"); _level = N(t, "level"); _rank = S(t, "rank"); _wins = N(t, "wins"); _runs = N(t, "runs"); _best = N(t, "best"); _place = S(t, "place"); _race = S(t, "race"); _event = S(t, "event");
            bool was = _in, won = false; _in = t.TryGetProperty("run", out JsonElement r) && r.ValueKind == JsonValueKind.Object && !B(r, "over");
            if (_in) { _left = N(r, "left"); _of = N(r, "of"); _kills = N(r, "kills"); }
            if (t.TryGetProperty("feats", out JsonElement feats) && feats.ValueKind == JsonValueKind.Array)
                foreach (JsonElement f in feats.EnumerateArray())
                {
                    string what = S(f, "what");
                    if (what == "run") { won = true; Tell("townwin", "⚡", $"Won storm run number {N(f, "n")}"); }
                    else if (what == "level") Tell("townlevel", "🏝️", $"Reached level {N(f, "n")} in Hometown");
                    else if (what == "race") Tell("towngold", "🥇", $"Won gold on {S(f, "race")} in {S(f, "time")}");
                    else if (what == "giant") Tell("townboss", "💥", $"Brought down {S(f, "name")} in Hometown");
                    else if (what == "boss") Tell("townboss", "👑", $"Beat {S(f, "name")} in Hometown");
                    else if (what == "planet") Tell("townplanet", "🪐", $"Finished {S(f, "name")} in Hometown, {N(f, "n")} of 12 planets");
                }
            if (_in && !was) Tell("townstart", "⚡", "In a storm run in Hometown");
            else if (!_in && was && !won) Tell("townend", "⚡", "The storm run is over");
        }

        private static void Tell(string kind, string icon, string text)
        {
            ActionEngine.AddFeed(icon, text); ActionEngine.Fire(kind, new Dictionary<string, string> { ["news"] = text });
        }

        /// <summary>A word for messages, or null when it isn't one of these.</summary>
        public static string Word(string key) => key switch { "town" => Line(), "townlevel" => Fresh ? _level.ToString() : "", "townwins" => Fresh ? _wins.ToString() : "", "townplace" => Fresh && _on ? _place : "", _ => null };

        // a whole sentence, so it reads right wherever the streamer is
        private static string Line()
        {
            if (!Fresh) return "No Hometown yet. It's a 3D island for Discord servers: steamvaluechecker.com/town";
            string who = $"Level {_level} {_rank}".Trim(), wins = _wins > 0 ? $", {_wins} storm run{(_wins == 1 ? "" : "s")} won" : _runs > 0 && _best > 0 ? $", best finish #{_best}" : "";
            if (!_on) return $"{who}{wins}. Not on the island right now";
            if (_in) return _of > 0 ? $"{who}, in a storm run right now with {_left} left and {_kills} knocked out" : $"{who}, about to drop into a storm run";
            if (_race.Length > 0) return $"{who}, racing {_race} right now";
            return $"{who}{wins}. {(_event.Length > 0 ? $"{_event} is on" : $"Hanging around {(_place.Length > 0 ? _place : "the island")}")}";
        }
    }

    /// <summary>The song that's on, in a small file on this PC. Lucado Booster reads it for its overlay and for each session's songs. It never leaves the PC.</summary>
    internal static class NowOut
    {
        private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Streamify"), FilePath = Path.Combine(Folder, "now.json");
        private static Timer _timer; private static int _busy;
        public static void Start() => _timer ??= new Timer(_ => Write(), null, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(4));

        private static void Write()
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                var s = GlobalObjects.CurrentSong; bool on = s?.IsPlaying == true && !string.IsNullOrWhiteSpace(s.Title) && !NameTune.Hiding;
                Directory.CreateDirectory(Folder); string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(new { at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), playing = on, title = on ? s.Title : "", artist = on ? s.Artists ?? "" : "" }));
                File.Move(tmp, FilePath, true);
            }
            catch { } // the next one is four seconds away
            finally { _busy = 0; }
        }
    }
}
