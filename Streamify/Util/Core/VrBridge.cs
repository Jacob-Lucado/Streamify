using Streamify.Models;
using Streamify.Util.Configuration;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace Streamify.Util.Core
{
    /// <summary>
    /// For streamers who play in VR. Two optional pieces, both sent only to this PC:
    ///  - VRChat: the current song goes in your chatbox (VRChat's OSC input, port 9000), so people around you see it.
    ///  - XSOverlay: a small pop-up inside the headset when the song changes or someone requests a song (port 42069).
    /// Nothing happens unless the streamer turns them on in Settings, and if VRChat or XSOverlay isn't running the
    /// messages are simply dropped.
    /// </summary>
    internal static class VrBridge
    {
        private const int VrChatPort = 9000, XsOverlayPort = 42069;
        private static Timer _timer;
        private static string _lastSong = "";
        private static DateTime _lastChatbox = DateTime.MinValue;
        private static readonly UdpClient Udp = new();

        public static void Start()
        {
            if (_timer != null) return;
            _timer = new Timer(_ => Tick(), null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(2));
            GlobalObjects.ReqList.CollectionChanged += OnRequestsChanged;
        }

        private static void Tick()
        {
            try
            {
                if (!Settings.VrChatChatbox && !Settings.VrNotifications) return;
                var song = GlobalObjects.CurrentSong;
                string title = song?.Title?.Trim() ?? "", artist = song?.Artists?.Trim() ?? "";
                string key = title.Length == 0 ? "" : $"{title}\u001f{artist}";
                bool changed = key != _lastSong;
                _lastSong = key;
                if (title.Length == 0) return;

                if (changed && Settings.VrNotifications)
                    Notify("Now playing", string.IsNullOrEmpty(artist) ? title : $"{title} · {artist}");

                // VRChat clears the chatbox after a while, so the song is sent again every 20 seconds while it plays.
                if (Settings.VrChatChatbox && (changed || (song.IsPlaying && DateTime.UtcNow - _lastChatbox > TimeSpan.FromSeconds(20))))
                {
                    string line = string.IsNullOrEmpty(artist) ? $"🎵 {title}" : $"🎵 {title} — {artist}";
                    Chatbox(line.Length > 144 ? line[..141] + "..." : line);
                    _lastChatbox = DateTime.UtcNow;
                }
            }
            catch (Exception e) { Logger.Warning(LogSource.Core, $"VR: {e.Message}"); }
        }

        private static void OnRequestsChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (!Settings.VrNotifications || e.Action != NotifyCollectionChangedAction.Add || e.NewItems == null) return;
            foreach (object o in e.NewItems)
                if (o is RequestObject r && !string.IsNullOrWhiteSpace(r.Title))
                    Notify("Song request", $"{r.Title}{(string.IsNullOrWhiteSpace(r.Artist) ? "" : " · " + r.Artist)}{(string.IsNullOrWhiteSpace(r.Requester) ? "" : $" (from {r.Requester})")}");
        }

        /// <summary>A pop-up in XSOverlay (its notification API: one JSON message over UDP).</summary>
        private static void Notify(string title, string content)
        {
            var msg = new Dictionary<string, object>
            {
                ["messageType"] = 1, ["index"] = 0, ["timeout"] = 4f, ["height"] = 120f, ["opacity"] = 1f, ["volume"] = 0.4f,
                ["audioPath"] = "default", ["title"] = title, ["content"] = content, ["useBase64Icon"] = false, ["icon"] = "default", ["sourceApp"] = "Streamify"
            };
            Send(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(msg)), XsOverlayPort);
        }

        /// <summary>VRChat's chatbox: OSC address /chatbox/input with the text, "send now" and "no sound".</summary>
        private static void Chatbox(string text)
        {
            var b = new List<byte>();
            void Str(string s) { byte[] raw = Encoding.UTF8.GetBytes(s); b.AddRange(raw); int pad = 4 - raw.Length % 4; b.AddRange(new byte[pad]); }
            Str("/chatbox/input");
            Str(",sTF");
            Str(text);
            Send(b.ToArray(), VrChatPort);
        }

        private static void Send(byte[] data, int port)
        {
            try { Udp.Send(data, data.Length, "127.0.0.1", port); } catch { /* nothing listening: fine */ }
        }

        /// <summary>For the Settings buttons: a test pop-up and a test chatbox line.</summary>
        public static void Test()
        {
            Notify("Streamify", "VR pop-ups are working.");
            Chatbox("🎵 Streamify is connected");
        }
    }
}
