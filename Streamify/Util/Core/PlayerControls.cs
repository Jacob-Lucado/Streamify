using Newtonsoft.Json.Linq;
using Streamify.Models.Spotify;
using Streamify.Util.Configuration;
using Streamify.Util.General;
using Streamify.Util.SoundCloud;
using Streamify.Util.Spotify;
using Streamify.Util.Youtube.YTMYHCH.YtmDesktopApi;
using System;
using System.Threading.Tasks;

namespace Streamify.Util.Core
{
    /// <summary>
    /// The playback buttons in the app (Home, the mini player, shortcuts and quick search). They go the same way as Actions and
    /// the Stream Deck, so they work with whatever source is picked.
    /// </summary>
    internal static class PlayerControls
    {
        private static DateTime _askedAt = DateTime.MinValue;
        private static bool _asked;

        /// <summary>Whether to show the pause button. Right after a press it shows what was asked for, because the player takes a moment to report back.</summary>
        public static bool LooksPlaying => DateTime.UtcNow - _askedAt < TimeSpan.FromSeconds(2.5) ? _asked : GlobalObjects.CurrentSong?.IsPlaying == true;

        public static Task PlayPauseAsync()
        {
            _asked = !LooksPlaying; _askedAt = DateTime.UtcNow;
            return RunAsync(_asked ? "play" : "pause");
        }

        /// <summary>One or the other, whatever it's doing now.</summary>
        public static Task PlayAsync(bool play) { _asked = play; _askedAt = DateTime.UtcNow; return RunAsync(play ? "play" : "pause"); }

        public static Task SkipAsync() => RunAsync("skip");
        public static Task PreviousAsync() => RunAsync("previous");
        public static Task VolumeUpAsync() => RunAsync("vol_up");
        public static Task VolumeDownAsync() => RunAsync("vol_down");
        public static Task SetVolumeAsync(int value) => RunAsync("vol_set", new JObject { ["value"] = value });

        /// <summary>The volume right now, or null when this source doesn't have one Streamify can read.</summary>
        public static async Task<int?> GetVolumeAsync()
        {
            try
            {
                if (Guests.On) return await Guests.GetVolumeAsync();
                return Settings.Player switch
                {
                    Enums.PlayerType.SoundCloud => SoundCloudPlayer.Volume,
                    Enums.PlayerType.Radio => RadioPlayer.Volume,
                    Enums.PlayerType.Spotify => SpotifyLiveGate.IsFetchPaused ? null : (await SpotifyApiHandler.GetPlayback())?.Device?.VolumePercent,
                    Enums.PlayerType.Pear => (await YtmDesktopApi.GetVolume())?.State,
                    _ => await WindowsMediaControl.GetVolumeAsync()
                };
            }
            catch { return null; } // the player isn't open
        }

        public static bool RequestsOpen => Settings.TwSrCommand || Settings.TwSrReward;
        public static Task ToggleRequestsAsync() => RunAsync(RequestsOpen ? "sr_disable" : "sr_enable");
        public static Task PostSongAsync() => RunAsync("send_to_chat");

        public static string SongText()
        {
            TrackInfo s = GlobalObjects.CurrentSong;
            if (string.IsNullOrWhiteSpace(s?.Title)) return "";
            string text = string.IsNullOrWhiteSpace(s.Artists) ? s.Title : $"{s.Artists} - {s.Title}";
            return string.IsNullOrWhiteSpace(s.Url) ? text : $"{text} {s.Url}";
        }

        private static async Task RunAsync(string command, JObject data = null)
        {
            try
            {
                string answer = await WebServer.RunCommandAsync(command, data);
                if (!string.IsNullOrWhiteSpace(answer)) Logger.Info(LogSource.Core, $"{command}: {answer}");
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"{command} didn't go through: {ex.Message}"); _askedAt = DateTime.MinValue; }
        }
    }
}
