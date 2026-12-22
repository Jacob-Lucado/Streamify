using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Streamify.Models.Spotify;
using Streamify.Util.Configuration;
using Streamify.Util.General;
using Streamify.Util.SoundCloud;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Streamify.Util.Core
{
    /// <summary>A song to keep: enough to show it and to queue it again later.</summary>
    public sealed class SavedSong
    {
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public string Url { get; set; } = "";
        public string Cover { get; set; } = "";
        public DateTime Added { get; set; } = DateTime.Now;
        /// <summary>The lists it's on, like "Chill" or "Starting soon".</summary>
        public List<string> Lists { get; set; } = [];

        [JsonIgnore]
        public string Source => Url.Contains("soundcloud.com", StringComparison.OrdinalIgnoreCase) ? "SoundCloud"
            : Url.Contains("spotify.com", StringComparison.OrdinalIgnoreCase) ? "Spotify"
            : Url.Contains("youtu", StringComparison.OrdinalIgnoreCase) ? "YouTube" : "";

        [JsonIgnore] public string CoverOrNull => Cover.Length == 0 ? null : Cover;
        [JsonIgnore] public string Text => Artist.Length == 0 ? Title : $"{Artist} - {Title}";
    }

    /// <summary>
    /// The streamer's favorite songs, from any source, kept on this PC in favorites.json. Use it on the UI thread.
    /// </summary>
    internal static class Favorites
    {
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "favorites.json");
        private static List<SavedSong> _list;
        public static event Action Changed;

        public static List<SavedSong> All
        {
            get
            {
                if (_list != null) return _list;
                try { _list = File.Exists(FilePath) ? JsonConvert.DeserializeObject<List<SavedSong>>(File.ReadAllText(FilePath)) : null; }
                catch (Exception ex)
                {
                    Logger.Warning(LogSource.Core, $"Couldn't read favorites.json: {ex.Message}");
                    try { File.Copy(FilePath, FilePath + ".broken", true); } catch { } // the next save would write over it
                }
                _list ??= [];
                _list.RemoveAll(s => s == null || string.IsNullOrWhiteSpace(s.Title));
                foreach (SavedSong s in _list) { s.Artist ??= ""; s.Url ??= ""; s.Cover ??= ""; s.Lists ??= []; }
                return _list;
            }
        }

        private static bool Same(SavedSong s, string title, string artist) =>
            string.Equals(s.Title, title, StringComparison.OrdinalIgnoreCase) && string.Equals(s.Artist, artist ?? "", StringComparison.OrdinalIgnoreCase);

        public static bool Has(string title, string artist) => !string.IsNullOrWhiteSpace(title) && All.Any(s => Same(s, title, artist));
        public static bool HasCurrent => GlobalObjects.CurrentSong is { } s && Has(s.Title, s.Artists);

        public static void Add(SavedSong song)
        {
            if (string.IsNullOrWhiteSpace(song?.Title) || Has(song.Title, song.Artist)) return;
            song.Artist ??= ""; song.Url ??= ""; song.Cover ??= "";
            All.Insert(0, song); Save();
        }

        public static void Remove(string title, string artist) { if (All.RemoveAll(s => Same(s, title, artist)) > 0) Save(); }

        public static List<string> Lists => All.SelectMany(s => s.Lists).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(l => l, StringComparer.CurrentCultureIgnoreCase).ToList();
        /// <summary>The songs on a list, or all of them when there's no name.</summary>
        public static List<SavedSong> In(string list) => string.IsNullOrWhiteSpace(list) ? All.ToList() : All.Where(s => s.Lists.Contains(list.Trim(), StringComparer.OrdinalIgnoreCase)).ToList();
        public static void Put(SavedSong song, string list, bool on)
        {
            song.Lists.RemoveAll(l => l.Equals(list, StringComparison.OrdinalIgnoreCase));
            if (on) song.Lists.Add(list);
            Save();
        }
        /// <summary>Gives a list another name. Without one the list goes, and its songs stay in favorites.</summary>
        public static void RenameList(string list, string name)
        {
            foreach (SavedSong s in In(list)) { s.Lists.RemoveAll(l => l.Equals(list, StringComparison.OrdinalIgnoreCase) || l.Equals(name, StringComparison.OrdinalIgnoreCase)); if (!string.IsNullOrWhiteSpace(name)) s.Lists.Add(name); }
            Save();
        }

        /// <summary>The heart button: keeps the song that's on, or lets it go again.</summary>
        public static void ToggleCurrent()
        {
            TrackInfo s = GlobalObjects.CurrentSong;
            if (string.IsNullOrWhiteSpace(s?.Title)) return;
            if (Has(s.Title, s.Artists)) Remove(s.Title, s.Artists);
            else Add(new SavedSong { Title = s.Title, Artist = s.Artists ?? "", Url = s.Url ?? "", Cover = s.Albums?.FirstOrDefault()?.Url ?? "" });
        }

        private static void Save()
        {
            try
            {
                File.WriteAllText(FilePath + ".tmp", JsonConvert.SerializeObject(All, Formatting.Indented));
                File.Move(FilePath + ".tmp", FilePath, true);
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save favorites.json: {ex.Message}"); }
            Changed?.Invoke();
        }
    }

    /// <summary>Puts a song in the queue from inside the app, whichever source is picked. Always answers with something to show.</summary>
    internal static class QueueAdd
    {
        public static bool Supported => Guests.Home != null || Guests.Any;

        public static string Hint => Guests.Any ? (Guests.Home is null or Enums.RequestPlayerType.SoundCloud && !Guests.Takes(Enums.RequestPlayerType.Spotify) && !Guests.Takes(Enums.RequestPlayerType.YouTube) ? "Paste a link" : "Type a song, or paste a link") + $" from {Names(Guests.All.Append(Guests.Home ?? Enums.RequestPlayerType.Other))}" : Settings.Player switch
        {
            Enums.PlayerType.SoundCloud => "Paste a SoundCloud link, or type a song from your own music",
            Enums.PlayerType.Pear => "Type a song, or paste a YouTube link",
            Enums.PlayerType.Spotify => "Type a song, or paste a Spotify link",
            _ => "Adding songs needs Spotify, YouTube Music or SoundCloud"
        };

        private static string Names(IEnumerable<Enums.RequestPlayerType> t) { List<string> l = t.Where(x => x != Enums.RequestPlayerType.Other).OrderBy(x => x).Select(x => x == Enums.RequestPlayerType.YouTube ? "YouTube Music" : x.ToString()).ToList(); return l.Count < 2 ? string.Concat(l) : string.Join(", ", l.Take(l.Count - 1)) + " or " + l[^1]; }

        public static async Task<string> AddAsync(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return "";
            if (!Supported) return "This source can't take songs. Pick Spotify, YouTube Music or SoundCloud on Home.";
            try
            {
                (text, string why) = await Links.PlayableAsync(text);
                if (why != null) return char.ToUpperInvariant(why[0]) + why[1..];
                if (Settings.Player == Enums.PlayerType.SoundCloud && Guests.Route(text) == Enums.PlayerType.SoundCloud) return await SoundCloudPlayer.AddToQueueAsync(text) ?? "Added to the queue.";
                string answer = await WebServer.RunCommandAsync("queue_add", new JObject { ["track"] = text, ["requester"] = Settings.TwitchUser?.DisplayName ?? "" });
                await GlobalObjects.QueueUpdateQueueWindow();
                return string.IsNullOrWhiteSpace(answer) ? "Added to the queue." : answer.Trim();
            }
            catch (Exception ex)
            {
                Logger.Warning(LogSource.Core, $"Couldn't add a song: {ex.Message}");
                return "That didn't go through. Make sure your player is open.";
            }
        }

        /// <summary>SoundCloud can only be given its own links. The others can look a song up by name.</summary>
        public static bool CanAdd(SavedSong song) => Supported && (Fits(song) || Guests.Home is Enums.RequestPlayerType.Spotify or Enums.RequestPlayerType.YouTube || Guests.Takes(Enums.RequestPlayerType.Spotify) || Guests.Takes(Enums.RequestPlayerType.YouTube));
        private static bool Fits(SavedSong song) => song.Source.Length > 0 && (Guests.Home?.ToString() == song.Source || Guests.Takes(song.Source));

        /// <summary>A song from favorites or history. Its link is used when it fits the player, otherwise the name is looked up.</summary>
        public static Task<string> AddAsync(SavedSong song)
        {
            if (Fits(song)) return AddAsync(song.Url);
            if (!CanAdd(song) && Supported) return Task.FromResult("Nothing that's on can play this one. Turn on requests from every source on the Queue page.");
            return AddAsync($"{song.Artist} {song.Title}");
        }
    }
}
