using Streamify.Util.Configuration;
using Streamify.Util.Core.APIs;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Streamify.Util.Core
{
    /// <summary>
    /// Picks up song requests that viewers send from the streamer's request page on Steam Value Checker
    /// and adds them like any other request, then reports back whether each one made it.
    /// Only runs while the app is linked and uploading, and the page only takes requests while the streamer has it turned on.
    /// </summary>
    internal static class WebRequestPoller
    {
        private static DispatcherTimer _timer;
        private static bool _busy;

        public static void Start()
        {
            if (_timer != null) return;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            _timer.Tick += async (_, _) => await PollAsync();
            _timer.Start();
        }

        private static async Task PollAsync()
        {
            if (_busy || !Settings.Upload || string.IsNullOrWhiteSpace(Settings.Uuid)) return;
            _busy = true;
            try
            {
                string raw = await StreamifyApi.TakeWebRequestsAsync();
                if (string.IsNullOrWhiteSpace(raw)) return;
                using JsonDocument doc = JsonDocument.Parse(raw);
                TownLink.Heard(doc.RootElement);
                bool Is(string name) => doc.RootElement.TryGetProperty(name, out JsonElement e) && e.ValueKind == JsonValueKind.True;
                // someone has the page open: look more often, so a tap counts right away
                TimeSpan every = TimeSpan.FromSeconds(Is("soon") ? 2 : 8); if (_timer.Interval != every) _timer.Interval = every;
                if (doc.RootElement.TryGetProperty("taps", out JsonElement taps) && taps.ValueKind == JsonValueKind.Array) MusicPage.Taps(taps);
                MusicPage.Heard(Is("page"), doc.RootElement.TryGetProperty("path", out JsonElement path) ? path.GetString() : null);
                if (Is("page")) _ = MusicPage.ShareAsync();
                if (!doc.RootElement.TryGetProperty("requests", out JsonElement list) || list.ValueKind != JsonValueKind.Array) return;
                foreach (JsonElement r in list.EnumerateArray())
                {
                    long id = r.TryGetProperty("id", out JsonElement idEl) && idEl.TryGetInt64(out long v) ? v : 0;
                    string track = r.TryGetProperty("track", out JsonElement t) ? t.GetString() ?? "" : "";
                    string who = r.TryGetProperty("requester", out JsonElement w) ? w.GetString() ?? "" : "";
                    if (id == 0 || string.IsNullOrWhiteSpace(track)) continue;
                    string message;
                    try { message = await WebServer.AddFromWebRequestAsync(track, who); }
                    catch (Exception e) { message = "Streamify couldn't add that song."; Logger.Error(LogSource.Api, "Web song request failed", e); }
                    message ??= "";
                    bool ok = message.IndexOf("added", StringComparison.OrdinalIgnoreCase) >= 0 || message.IndexOf("queued", StringComparison.OrdinalIgnoreCase) >= 0;
                    await StreamifyApi.ReportWebRequestAsync(JsonSerializer.Serialize(new Dictionary<string, object> { ["id"] = id, ["ok"] = ok, ["message"] = message.Length > 200 ? message[..200] : message }));
                }
            }
            catch (Exception e)
            {
                Logger.Error(LogSource.Api, "Checking for web song requests failed", e);
            }
            finally
            {
                _busy = false;
            }
        }
    }
}
