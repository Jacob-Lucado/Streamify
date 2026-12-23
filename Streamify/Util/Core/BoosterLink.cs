using Newtonsoft.Json.Linq;
using System;
using System.IO;

namespace Streamify.Util.Core
{
    /// <summary>The game Lucado Booster sees on this PC, how it runs and what's in the PC. Booster writes it to a small file every five seconds.</summary>
    internal static class BoosterLink
    {
        private static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LucadoBooster", "now.json");
        private static readonly object Gate = new(); private static JObject _d; private static DateTime _read;

        private static JObject Data
        {
            get
            {
                lock (Gate)
                {
                    if (DateTime.UtcNow - _read < TimeSpan.FromSeconds(2)) return _d;
                    _read = DateTime.UtcNow; JObject o = null;
                    try { if (File.Exists(FilePath)) o = JObject.Parse(File.ReadAllText(FilePath)); } catch { return _d; } // being written this very moment
                    _d = o != null && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - (long?)o["at"] is >= -60_000 and < 30_000 ? o : null; return _d;
                }
            }
        }
        /// <summary>Booster is open on this PC.</summary>
        public static bool On => Data != null;
        private static string Str(string k) => (string)Data?[k] ?? ""; private static int Num(string k) => (int?)Data?[k] ?? 0;
        public static string Game => Str("game");
        public static string Program => Str("program");

        /// <summary>A word for messages, or null when it isn't one of ours. Empty when Booster is closed or doesn't know.</summary>
        public static string Word(string key) => key switch
        {
            "fps" => N("fps"), "low" => N("low"), "temp" => N("temp"), "gpu" => Str("gpu"), "cpu" => Str("cpu"), "ram" => N("ram"), "playtime" => Played(), _ => null
        };
        private static string N(string k) => Num(k) is > 0 and int n ? n.ToString() : "";
        private static string Played()
        {
            long since = (long?)Data?["since"] ?? 0; if (since <= 0) return ""; int m = (int)((DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - since) / 60_000); return m < 60 ? $"{Math.Max(1, m)} min" : $"{m / 60} h {m % 60} min";
        }
    }
}
