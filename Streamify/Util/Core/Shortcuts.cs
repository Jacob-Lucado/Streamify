using Newtonsoft.Json;
using Streamify.Util.General;
using Streamify.Views.WPFUI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Streamify.Util.Core
{
    /// <summary>
    /// Ready-made keyboard shortcuts for the music (play, skip, volume, the mini player…). They work while a game has focus.
    /// None is set until the streamer picks one, so they can't clash with a game. Kept in shortcuts.json.
    /// </summary>
    internal static class Shortcuts
    {
        public sealed record Shortcut(string Id, string Name, string Suggested, Action Run);

        public static readonly IReadOnlyList<Shortcut> All =
        [
            new("playpause", "Play or pause", "Ctrl+Alt+Space", () => _ = PlayerControls.PlayPauseAsync()),
            new("skip", "Skip the song", "Ctrl+Alt+Right", () => _ = PlayerControls.SkipAsync()),
            new("previous", "Back to the last song", "Ctrl+Alt+Left", () => _ = PlayerControls.PreviousAsync()),
            new("volup", "Volume up", "Ctrl+Alt+Up", () => _ = PlayerControls.VolumeUpAsync()),
            new("voldown", "Volume down", "Ctrl+Alt+Down", () => _ = PlayerControls.VolumeDownAsync()),
            new("favorite", "Keep the song in your favorites", "Ctrl+Alt+L", Favorites.ToggleCurrent),
            new("mini", "Show or hide the mini player", "Ctrl+Alt+M", MiniPlayerWindow.Toggle),
            new("fade", "Fade the music out or back in", "Ctrl+Alt+F", () => _ = MusicTools.FadeAsync()),
            new("requests", "Open or close song requests", "Ctrl+Alt+R", () => _ = PlayerControls.ToggleRequestsAsync()),
            new("approve", "Approve the oldest waiting request", "Ctrl+Alt+Y", () => _ = Approvals.ApproveAsync(Approvals.Waiting.FirstOrDefault())),
            new("decline", "Decline the oldest waiting request", "Ctrl+Alt+N", () => _ = Approvals.DeclineAsync(Approvals.Waiting.FirstOrDefault())),
            new("moment", "Mark this moment of the stream", "Ctrl+Alt+J", () => Moments.Mark("Marked by hand")),
            new("stopsounds", "Stop every soundboard sound", "Ctrl+Alt+S", () => Soundboard.Stop()),
            new("postsong", "Post the song in chat", "Ctrl+Alt+P", () => _ = PlayerControls.PostSongAsync())
        ];

        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "shortcuts.json");
        private static Dictionary<string, string> _keys;

        public static Dictionary<string, string> Keys
        {
            get
            {
                if (_keys != null) return _keys;
                try { _keys = File.Exists(FilePath) ? JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(FilePath)) : null; }
                catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read shortcuts.json: {ex.Message}"); }
                return _keys ??= [];
            }
        }

        public static void Set(string id, string combo)
        {
            if (string.IsNullOrWhiteSpace(combo)) Keys.Remove(id); else Keys[id] = Actions.Hotkeys.Normalize(combo);
            try { File.WriteAllText(FilePath, JsonConvert.SerializeObject(Keys, Formatting.Indented)); }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save shortcuts.json: {ex.Message}"); }
            Actions.Hotkeys.Register();
        }

        /// <summary>The combos in use, for the hotkey registration.</summary>
        public static IEnumerable<string> Combos => Keys.Values.Select(Actions.Hotkeys.Normalize).Where(c => c.Length > 0);

        /// <summary>Runs whatever is on this combo.</summary>
        public static void Press(string combo)
        {
            foreach (Shortcut s in All)
                if (Keys.TryGetValue(s.Id, out string c) && string.Equals(Actions.Hotkeys.Normalize(c), combo, StringComparison.OrdinalIgnoreCase)) s.Run();
        }
    }
}
