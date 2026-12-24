using System;
using System.IO;
using System.Text.Json;

namespace Streamify.Mac
{
    /// <summary>Everything the app remembers, in ~/Library/Application Support/Streamify/settings.json.</summary>
    public sealed class Config
    {
        // Steam Value Checker sign-in
        public string Token { get; set; } = "";
        public string AccountName { get; set; } = "";
        public bool Supporter { get; set; }

        // where to read the song from: auto, spotify, music or browser
        public string Source { get; set; } = "auto";

        // Spotify (your own Spotify app's client id, same as on Windows) for song requests
        public string SpotifyClientId { get; set; } = "";
        public string SpotifyRefresh { get; set; } = "";

        // Twitch chat
        public string TwitchToken { get; set; } = "";
        public string TwitchLogin { get; set; } = "";

        // the mini player: where it was, whether it was open and whether it shows lyrics
        public bool MiniOpen { get; set; }
        public bool MiniLyrics { get; set; } = true;
        public int? MiniX { get; set; }
        public int? MiniY { get; set; }

        // song requests
        public bool ChatRequests { get; set; } = true;
        public bool WebRequests { get; set; } = true;
        public int MaxPerUser { get; set; } = 2;
        public int MaxMinutes { get; set; } = 10;
        public string RequestCmd { get; set; } = "!sr";

        public static string Folder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "Streamify");
        private static string FilePath => Path.Combine(Folder, "settings.json");
        private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };
        private static readonly object Gate = new();

        public static Config Load()
        {
            try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Config>(File.ReadAllText(FilePath)) ?? new Config(); }
            catch { /* a broken file starts fresh rather than crashing */ }
            return new Config();
        }

        public void Save()
        {
            lock (Gate)
            {
                try
                {
                    Directory.CreateDirectory(Folder);
                    string tmp = FilePath + ".tmp";
                    File.WriteAllText(tmp, JsonSerializer.Serialize(this, Opts));
                    if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite); // it holds sign-in tokens
                    File.Move(tmp, FilePath, true);
                }
                catch (Exception e) { Log.Write("Couldn't save settings: " + e.Message); }
            }
        }
    }

    public static class Log
    {
        private static readonly object Gate = new();
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> Said = new();
        /// <summary>For things that would repeat every second: writes each different line once.</summary>
        public static void Once(string line) { if (Said.Count < 200 && Said.TryAdd(line, 0)) Write(line); }
        public static void Write(string line)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(Config.Folder);
                    string p = Path.Combine(Config.Folder, "streamify.log");
                    if (File.Exists(p) && new FileInfo(p).Length > 1_000_000) File.Move(p, p + ".old", true);
                    File.AppendAllText(p, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}{Environment.NewLine}");
                }
            }
            catch { /* logging never breaks the app */ }
        }
    }
}
