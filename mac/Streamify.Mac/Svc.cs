using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Streamify.Mac
{
    /// <summary>Talks to steamvaluechecker.com: signing in, the current song, the request queue and lyrics.</summary>
    public sealed class Svc
    {
        public const string Site = "https://steamvaluechecker.com";
        private const string Api = Site + "/api/streamify/v1";
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

        private readonly Config _cfg;
        private string _access = "";
        private DateTime _accessUntil = DateTime.MinValue;
        private readonly SemaphoreSlim _authGate = new(1, 1);

        public string Uuid { get; private set; } = "";
        public string Name { get; private set; } = "";
        public bool Supporter { get; private set; }
        public bool SignedIn => !string.IsNullOrEmpty(_cfg.Token);
        /// <summary>Set when the site said the saved sign-in is no longer valid.</summary>
        public event Action SignedOut;

        // a pass opens a few themes, so they come and go with it
        private void Pass(bool on) { if (_cfg.Supporter == on) return; _cfg.Supporter = on; _cfg.Save(); Avalonia.Threading.Dispatcher.UIThread.Post(Skins.Apply); }

        public Svc(Config cfg) { _cfg = cfg; Name = cfg.AccountName; }

        static Svc() { Http.DefaultRequestHeaders.UserAgent.ParseAdd("Streamify-Mac/" + App.Version); }

        // ----- signing in with a code (like signing in a TV) -----
        public async Task<(string code, string url, string device, int every)> StartLoginAsync()
        {
            var (j, _) = await SendAsync(HttpMethod.Post, "/login/start", new { device_name = Environment.MachineName is { Length: > 0 } n ? n : "Mac" }, auth: false);
            if (j == null) return default;
            return ((string)j["code"], (string)j["url"], (string)j["device"], Math.Max(1, (int?)j["interval"] ?? 2));
        }

        /// <summary>null while waiting, "" when the code ran out, otherwise done (the token is saved).</summary>
        public async Task<string> PollLoginAsync(string device)
        {
            var (j, status) = await SendAsync(HttpMethod.Post, "/login/poll", new { device }, auth: false);
            if (status == HttpStatusCode.Gone) return "";
            if (j == null || (bool?)j["pending"] == true) return null;
            string token = (string)j["token"];
            if (string.IsNullOrEmpty(token)) return null;
            _cfg.Token = token; _cfg.AccountName = Name = (string)j["name"] ?? ""; _cfg.Save();
            _accessUntil = DateTime.MinValue;
            await EnsureAuthAsync();
            return Name;
        }

        public void SignOut()
        {
            _cfg.Token = ""; _cfg.AccountName = ""; _cfg.Save();
            _access = ""; _accessUntil = DateTime.MinValue; Uuid = ""; Name = ""; Supporter = false; Pass(false);
        }

        /// <summary>Trades the saved sign-in for a short-lived access token (and learns the overlay id).</summary>
        public async Task<bool> EnsureAuthAsync()
        {
            if (!SignedIn) return false;
            if (_access.Length > 0 && DateTime.UtcNow < _accessUntil) return true;
            await _authGate.WaitAsync();
            try
            {
                if (_access.Length > 0 && DateTime.UtcNow < _accessUntil) return true;
                var (j, status) = await SendAsync(HttpMethod.Post, "/auth", new { token = _cfg.Token }, auth: false);
                if (status == HttpStatusCode.Unauthorized)
                {
                    Log.Write("The saved sign-in isn't valid any more.");
                    SignOut(); SignedOut?.Invoke(); return false;
                }
                if (j == null) return false;
                _access = (string)j["access_token"] ?? "";
                _accessUntil = DateTime.UtcNow.AddSeconds(Math.Max(60, ((int?)j["expires_in"] ?? 3600) - 60));
                Uuid = (string)j["uuid"] ?? "";
                Name = (string)j["name"] is { Length: > 0 } n ? n : Name;
                Supporter = (bool?)j["supporter"] == true; Pass(Supporter);
                if (Name != _cfg.AccountName) { _cfg.AccountName = Name; _cfg.Save(); }
                return _access.Length > 0;
            }
            finally { _authGate.Release(); }
        }

        // ----- the app's calls -----
        public async Task<bool> PostSongAsync(object payload) => (await SendAsync(HttpMethod.Post, "/song", payload)).Item1 != null;

        public async Task<List<(int id, string track, string by)>> TakeWebRequestsAsync()
        {
            var list = new List<(int, string, string)>();
            var (j, _) = await SendAsync(HttpMethod.Post, "/webrequests/take", new { });
            if (j?["requests"] is JsonArray a)
                foreach (var r in a) if (r != null) list.Add(((int?)r["id"] ?? 0, (string)r["track"] ?? "", (string)r["requester"] ?? "someone"));
            return list;
        }

        public Task ReportWebRequestAsync(int id, bool ok, string message) => SendAsync(HttpMethod.Post, "/webrequests/result", new { id, ok, message });

        /// <summary>Adds a request to the site's queue (the request overlays read it). Returns the queue id, or 0.</summary>
        public async Task<int> PostQueueAsync(Request r)
        {
            var (j, _) = await SendAsync(HttpMethod.Post, "/queue", new
            {
                uuid = Uuid,
                queueItem = new { Trackid = r.TrackId, Artist = r.Artist, Title = r.Title, Length = r.Length, Requester = r.Requester, Albumcover = r.Cover, PlayerType = "Spotify" }
            });
            return (int?)j?["Queueid"] ?? (int?)j?["queueid"] ?? (int?)j?["id"] ?? 0;
        }

        public Task MarkPlayedAsync(int queueId) => queueId > 0 ? SendAsync(new HttpMethod("PATCH"), "/queue", new { uuid = Uuid, queueid = queueId }) : Task.CompletedTask;

        /// <summary>Synced lyrics for the song the site thinks is on: (ms, line) pairs, empty when there are none.</summary>
        public async Task<List<(int ms, string text)>> LyricsAsync() => (await LyricsForAsync(null)).lines;

        /// <summary>The same, but says whether the site already has this song (it can be a moment behind) and whether it has no words at all.</summary>
        public async Task<(List<(int ms, string text)> lines, bool current, bool instrumental)> LyricsForAsync(string title)
        {
            var lines = new List<(int, string)>();
            bool current = false, instrumental = false;
            if (Uuid.Length == 0) return (lines, false, false);
            try
            {
                string s = await Http.GetStringAsync($"{Site}/streamify/lyrics?sid={Uri.EscapeDataString(Uuid)}");
                var j = JsonNode.Parse(s);
                current = title == null || ((string)j?["id"] ?? "").StartsWith(title, StringComparison.OrdinalIgnoreCase);
                instrumental = (bool?)j?["instrumental"] == true;
                if (current && j?["lines"] is JsonArray a)
                    foreach (var l in a) if (l is JsonArray p && p.Count >= 2) lines.Add(((int?)p[0] ?? 0, (string)p[1] ?? ""));
            }
            catch { /* no lyrics */ }
            return (lines, current, instrumental);
        }

        /// <summary>The newest Mac release, for the update check: (version, download link for this Mac).</summary>
        public static async Task<(string version, string url)> LatestMacAsync()
        {
            try
            {
                var j = JsonNode.Parse(await Http.GetStringAsync(Site + "/streamify/latest.json"));
                bool arm = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64;
                string url = (string)j?[arm ? "mac_arm64" : "mac_intel"];
                return (((string)j?["tag"] ?? "").TrimStart('v'), url);
            }
            catch { return default; }
        }

        private async Task<(JsonNode, HttpStatusCode)> SendAsync(HttpMethod method, string path, object body, bool auth = true, bool retried = false)
        {
            try
            {
                if (auth && !await EnsureAuthAsync()) return (null, HttpStatusCode.Unauthorized);
                using var req = new HttpRequestMessage(method, Api + path);
                if (body != null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
                if (auth) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _access);
                using var res = await Http.SendAsync(req);
                string text = await res.Content.ReadAsStringAsync();
                if (auth && res.StatusCode == HttpStatusCode.Unauthorized && !retried)
                {
                    _accessUntil = DateTime.MinValue; // the access token ran out early: get a new one and try once more
                    return await SendAsync(method, path, body, auth, true);
                }
                if (res.StatusCode == (HttpStatusCode)429 && !retried)
                {
                    await Task.Delay(5000);
                    return await SendAsync(method, path, body, auth, true);
                }
                if (!res.IsSuccessStatusCode) { Log.Write($"{method} {path}: the site answered {(int)res.StatusCode}"); return (null, res.StatusCode); }
                return (string.IsNullOrWhiteSpace(text) ? new JsonObject() : JsonNode.Parse(text), res.StatusCode);
            }
            catch (Exception e)
            {
                Log.Write($"{method} {path} failed: {e.Message}");
                return (null, 0);
            }
        }
    }
}
