using Newtonsoft.Json;
using Streamify.Util.Configuration;
using Streamify.Util.General;
using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Streamify.Util.Core
{
    /// <summary>
    /// Shows the song in your Discord status ("Listening to …"), with the cover and a progress bar Discord moves on its own.
    /// Talks to the Discord app on this PC over its local pipe, the same way games do. Nothing goes through the internet,
    /// and if Discord isn't open it quietly waits for it.
    /// </summary>
    internal static class DiscordPresence
    {
        // Steam Value Checker's Discord application; anyone can swap in their own in Settings to change the name Discord shows.
        public const string DefaultAppId = "1564149488426164324";
        private static NamedPipeClientStream _pipe;
        private static string _connectedId = "", _last = "";
        private static DateTime _lastSent = DateTime.MinValue;
        private static CancellationTokenSource _cts;

        public static void Start()
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource();
            _ = Task.Run(() => Loop(_cts.Token));
        }

        private static async Task Loop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try { Tick(); }
                catch (Exception e) { Logger.Warning(LogSource.Core, $"Discord status: {e.Message}"); Drop(); }
                try { await Task.Delay(TimeSpan.FromSeconds(3), ct).ConfigureAwait(false); } catch { return; }
            }
        }

        private static void Tick()
        {
            if (!Settings.DiscordPresence) { if (_pipe != null) { Clear(); Drop(); } return; }
            string appId = string.IsNullOrWhiteSpace(Settings.DiscordAppId) ? DefaultAppId : Settings.DiscordAppId.Trim();
            if (_pipe == null || !_pipe.IsConnected || _connectedId != appId) { Drop(); if (!Connect(appId)) return; }

            var song = GlobalObjects.CurrentSong;
            string title = song?.Title?.Trim() ?? "", artist = song?.Artists?.Trim() ?? "";
            if (title.Length == 0 || song?.IsPlaying != true) { if (_last != "") { Clear(); _last = ""; } return; }

            long dur = song.DurationMs > 0 ? song.DurationMs : 0, pos = Math.Clamp((long)song.Progress, 0, Math.Max(dur, 0));
            string key = $"{title}\u001f{artist}\u001f{pos / 5000}";
            bool sameSong = _last.Split('\u001f').Take(2).SequenceEqual(key.Split('\u001f').Take(2));
            if (sameSong && DateTime.UtcNow - _lastSent < TimeSpan.FromSeconds(15)) return;
            _last = key; _lastSent = DateTime.UtcNow;

            long start = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - pos;
            string cover = song.Albums?.FirstOrDefault()?.Url ?? "";
            var activity = new
            {
                type = 2, // Listening
                status_display_type = 2, // the member list says "Listening to <song>" instead of the app's name
                details = Clip(title, 128), state = Clip(string.IsNullOrEmpty(artist) ? "Streamify" : artist, 128),
                timestamps = dur > 0 ? (object)new { start, end = start + dur } : new { start },
                assets = cover.StartsWith("https://") ? new { large_image = cover, large_text = Clip(title, 128), small_text = "Streamify" } : null,
                buttons = new[] { new { label = "Get Streamify", url = "https://svcl.ink/GetStreamify" } }
            };
            Send(1, new { cmd = "SET_ACTIVITY", args = new { pid = Environment.ProcessId, activity }, nonce = Guid.NewGuid().ToString() });
        }

        private static string Clip(string s, int n) => s.Length <= n ? (s.Length < 2 ? s + "  " : s) : s[..(n - 1)] + "…";

        private static bool Connect(string appId)
        {
            for (int i = 0; i < 10; i++)
            {
                var p = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
                try { p.Connect(150); }
                catch { p.Dispose(); continue; }
                _pipe = p; _connectedId = appId;
                Send(0, new { v = 1, client_id = appId });
                Read(); // Discord answers the handshake with READY
                Logger.Info(LogSource.Core, "Connected to Discord for the Listening status.");
                return true;
            }
            return false;
        }

        private static void Clear()
        {
            try { Send(1, new { cmd = "SET_ACTIVITY", args = new { pid = Environment.ProcessId }, nonce = Guid.NewGuid().ToString() }); } catch { }
        }

        private static void Drop()
        {
            try { _pipe?.Dispose(); } catch { }
            _pipe = null; _connectedId = ""; _last = "";
        }

        // Discord's framing: 4 bytes opcode, 4 bytes length, then JSON.
        private static void Send(int op, object payload)
        {
            byte[] json = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(payload, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore }));
            byte[] frame = new byte[8 + json.Length];
            BitConverter.GetBytes(op).CopyTo(frame, 0);
            BitConverter.GetBytes(json.Length).CopyTo(frame, 4);
            json.CopyTo(frame, 8);
            _pipe.Write(frame, 0, frame.Length);
            _pipe.Flush();
            if (op == 1) Read();
        }

        private static void Read()
        {
            var head = new byte[8];
            var t = _pipe.ReadAsync(head, 0, 8);
            if (!t.Wait(2000) || t.Result < 8) return;
            int len = BitConverter.ToInt32(head, 4);
            if (len <= 0 || len > 1 << 20) return;
            var body = new byte[len];
            int got = 0;
            while (got < len) { var r = _pipe.ReadAsync(body, got, len - got); if (!r.Wait(2000) || r.Result <= 0) break; got += r.Result; }
            if (BitConverter.ToInt32(head, 0) == 2) throw new IOException("Discord closed the connection");
        }
    }
}
