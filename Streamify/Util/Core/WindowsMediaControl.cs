using NAudio.CoreAudioApi;
using Streamify.Util.Configuration;
using Streamify.Util.General;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.Media.Control;

namespace Streamify.Util.Core
{
    /// <summary>
    /// Play, pause, skip and volume for music that Streamify only reads from Windows (a browser, VLC, foobar2000, Qobuz…).
    /// It uses the same media controls as the buttons on your keyboard, on the app Streamify is reading, and that app's own
    /// slider in the Windows volume mixer.
    /// </summary>
    internal static class WindowsMediaControl
    {
        private static async Task<GlobalSystemMediaTransportControlsSession> SessionAsync()
        {
            GlobalSystemMediaTransportControlsSessionManager mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            string want = Settings.Player switch
            {
                Enums.PlayerType.Vlc => "vlc",
                Enums.PlayerType.FooBar2000 => "foobar",
                Enums.PlayerType.Qobuz => "qobuz",
                Enums.PlayerType.WindowsPlayback => Settings.WindowsMediaSessionAumid ?? "",
                _ => ""
            };
            if (want.Length == 0) return mgr.GetCurrentSession();
            return mgr.GetSessions().FirstOrDefault(s => (s.SourceAppUserModelId ?? "").Contains(want, StringComparison.OrdinalIgnoreCase)) ?? mgr.GetCurrentSession();
        }

        public static async Task<bool> SkipAsync() => await SessionAsync() is { } s && await s.TrySkipNextAsync();
        public static async Task<bool> PreviousAsync() => await SessionAsync() is { } s && await s.TrySkipPreviousAsync();

        /// <summary>action is "play", "pause" or "play_pause". Null when nothing answers, otherwise whether it's playing now.</summary>
        public static async Task<bool?> ToggleAsync(string action)
        {
            if (await SessionAsync() is not { } s) return null;
            bool playing = s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            bool play = action.Equals("play", StringComparison.OrdinalIgnoreCase) || (action.Equals("play_pause", StringComparison.OrdinalIgnoreCase) && !playing);
            if (play == playing) return playing;
            return (play ? await s.TryPlayAsync() : await s.TryPauseAsync()) ? play : null;
        }

        /// <summary>The volume of the app that's playing, 0 to 100, or null when it can't be matched to a slider in the mixer.</summary>
        public static async Task<int?> GetVolumeAsync() => await WithMixer(v => (int)Math.Round(v.Volume * 100));

        public static async Task<bool> SetVolumeAsync(int percent) =>
            await WithMixer(v => { v.Volume = Math.Clamp(percent, 0, 100) / 100f; return percent; }) != null;

        private static async Task<int?> WithMixer(Func<SimpleAudioVolume, int> work)
        {
            // "chrome.exe", "Chrome", "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify": the process name is in there somewhere
            string aumid = (await SessionAsync())?.SourceAppUserModelId ?? "";
            if (aumid.Length == 0) return null;
            return await Task.Run(() =>
            {
                int? result = null;
                try
                {
                    using MMDeviceEnumerator devices = new();
                    using MMDevice device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    SessionCollection sessions = device.AudioSessionManager.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        using AudioSessionControl session = sessions[i];
                        string name;
                        try { using Process p = Process.GetProcessById((int)session.GetProcessID); name = p.ProcessName; } catch { continue; }
                        if (name.Length < 3 || name.Equals("Idle", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!aumid.Contains(name, StringComparison.OrdinalIgnoreCase) && !name.Contains(Path.GetFileNameWithoutExtension(aumid), StringComparison.OrdinalIgnoreCase)) continue;
                        result = work(session.SimpleAudioVolume); // a browser can have several, so set every one of them
                    }
                }
                catch (Exception ex) { Logger.Warning(LogSource.Core, $"Volume mixer: {ex.Message}"); }
                return result;
            });
        }
    }
}
