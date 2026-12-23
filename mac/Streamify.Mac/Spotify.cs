using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SpotifyAPI.Web;

namespace Streamify.Mac
{
    /// <summary>
    /// Spotify for song requests: search, add to the queue, skip. Signs in with your own Spotify app's client id (the same
    /// one the Windows app uses), with the redirect http://127.0.0.1:4002/auth.
    /// </summary>
    public sealed class Spotify
    {
        private const string Redirect = "http://127.0.0.1:4002/auth";
        private readonly Config _cfg;
        private SpotifyClient _client;
        public bool Connected => _client != null;
        public string UserName { get; private set; } = "";
        public event Action Changed;

        public Spotify(Config cfg) { _cfg = cfg; }

        /// <summary>Picks the saved sign-in back up at start.</summary>
        public async Task ResumeAsync()
        {
            if (string.IsNullOrEmpty(_cfg.SpotifyClientId) || string.IsNullOrEmpty(_cfg.SpotifyRefresh)) return;
            try
            {
                var token = await new OAuthClient().RequestToken(new PKCETokenRefreshRequest(_cfg.SpotifyClientId, _cfg.SpotifyRefresh));
                await UseAsync(token);
            }
            catch (Exception e) { Log.Write("Spotify sign-in couldn't be picked back up: " + e.Message); }
        }

        /// <summary>Opens Spotify's sign-in page and waits for the answer on 127.0.0.1:4002.</summary>
        public async Task<string> ConnectAsync(string clientId)
        {
            clientId = (clientId ?? "").Trim();
            if (!Regex.IsMatch(clientId, "^[0-9a-fA-F]{32}$")) return "That doesn't look like a Spotify client id. It's the 32-character id on your app's page in the Spotify developer dashboard.";
            var (verifier, challenge) = PKCEUtil.GenerateCodes();
            var login = new LoginRequest(new Uri(Redirect), clientId, LoginRequest.ResponseType.Code)
            {
                CodeChallengeMethod = "S256",
                CodeChallenge = challenge,
                Scope = [Scopes.UserReadPlaybackState, Scopes.UserModifyPlaybackState, Scopes.UserReadCurrentlyPlaying, Scopes.UserReadPrivate]
            };
            using var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:4002/");
            try { listener.Start(); }
            catch { return "Something else on this Mac is using port 4002. Close it and try again."; }
            App.Open(login.ToUri().ToString());
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            try
            {
                while (!cts.IsCancellationRequested)
                {
                    var ctxTask = listener.GetContextAsync();
                    if (await Task.WhenAny(ctxTask, Task.Delay(Timeout.Infinite, cts.Token)) != ctxTask) break;
                    var ctx = await ctxTask;
                    if (!ctx.Request.Url!.AbsolutePath.StartsWith("/auth", StringComparison.Ordinal)) { ctx.Response.StatusCode = 404; ctx.Response.Close(); continue; }
                    string code = ctx.Request.QueryString["code"], err = ctx.Request.QueryString["error"];
                    Reply(ctx, code != null ? "Spotify is connected. You can close this tab and go back to Streamify." : "Spotify sign-in didn't finish. Go back to Streamify and try again.");
                    if (code == null) return err == "access_denied" ? "You declined the Spotify sign-in." : "Spotify didn't finish signing in. Check the redirect is http://127.0.0.1:4002/auth in your Spotify app.";
                    var token = await new OAuthClient().RequestToken(new PKCETokenRequest(clientId, code, new Uri(Redirect), verifier));
                    _cfg.SpotifyClientId = clientId;
                    await UseAsync(token);
                    return null;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Log.Write("Spotify sign-in failed: " + e.Message); return "Spotify sign-in failed: " + e.Message; }
            return "Spotify sign-in timed out. Try again.";
        }

        public void Disconnect()
        {
            _client = null; UserName = ""; _cfg.SpotifyRefresh = ""; _cfg.Save(); Changed?.Invoke();
        }

        private async Task UseAsync(PKCETokenResponse token)
        {
            var auth = new PKCEAuthenticator(_cfg.SpotifyClientId, token);
            auth.TokenRefreshed += (_, t) => { if (!string.IsNullOrEmpty(t.RefreshToken)) { _cfg.SpotifyRefresh = t.RefreshToken; _cfg.Save(); } };
            _client = new SpotifyClient(SpotifyClientConfig.CreateDefault().WithAuthenticator(auth));
            _cfg.SpotifyRefresh = token.RefreshToken; _cfg.Save();
            try { UserName = (await _client.UserProfile.Current()).DisplayName ?? ""; } catch { UserName = ""; }
            Changed?.Invoke();
        }

        private static void Reply(HttpListenerContext ctx, string text)
        {
            byte[] b = Encoding.UTF8.GetBytes($"<!doctype html><meta charset=utf-8><title>Streamify</title><body style=\"background:#0b0f17;color:#e6edf6;font:16px -apple-system,sans-serif;display:grid;place-items:center;height:90vh\"><p>{WebUtility.HtmlEncode(text)}</p>");
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.OutputStream.Write(b);
            ctx.Response.Close();
        }

        private static readonly Regex TrackLink = new(@"(?:open\.spotify\.com/(?:intl-\w+/)?track/|spotify:track:)([A-Za-z0-9]{22})", RegexOptions.Compiled);

        /// <summary>A Spotify link or a search, to a track. null when nothing matched.</summary>
        public async Task<FullTrack> FindAsync(string query)
        {
            if (_client == null || string.IsNullOrWhiteSpace(query)) return null;
            var m = TrackLink.Match(query);
            if (m.Success) return await _client.Tracks.Get(m.Groups[1].Value);
            var found = await _client.Search.Item(new SearchRequest(SearchRequest.Types.Track, query.Trim()) { Limit = 1 });
            return found.Tracks?.Items is { Count: > 0 } items ? items[0] : null;
        }

        public Task AddToQueueAsync(string trackId) => _client.Player.AddToQueue(new PlayerAddToQueueRequest("spotify:track:" + trackId));

        /// <summary>Plays one song right away. False when Spotify isn't open anywhere.</summary>
        public async Task<bool> PlayAsync(string trackId) { if (_client == null) return false; try { return await _client.Player.ResumePlayback(new PlayerResumePlaybackRequest { Uris = ["spotify:track:" + trackId] }); } catch (Exception e) { Log.Write("Spotify wouldn't play it: " + e.Message); return false; } }
        public async Task PauseAsync() { try { if (_client != null) await _client.Player.PausePlayback(); } catch { } }

        public async Task<bool> SkipAsync()
        {
            if (_client == null) return false;
            try { return await _client.Player.SkipNext(); } catch { return false; }
        }

        public static string Artists(FullTrack t) => string.Join(", ", t.Artists.ConvertAll(a => a.Name));
        public static string Cover(FullTrack t) => t.Album?.Images is { Count: > 0 } i ? i[0].Url : "";
        public static string Length(int ms) => $"{ms / 60000}:{ms / 1000 % 60:00}";
    }
}
