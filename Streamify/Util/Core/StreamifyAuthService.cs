using Newtonsoft.Json;
using Streamify.Util.Configuration;
using Streamify.Util.General;
using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Streamify.Util.Core
{
    /// <summary>
    /// In-memory Streamify API v3 session. The website-issued account token stays on disk;
    /// the JWT is RAM-only and is obtained via POST /auth.
    /// </summary>
    internal static class StreamifyAuthService
    {
        private const int RefreshSkewSeconds = 60;
        private const int DefaultExpiresInSeconds = 3600;

        /// <summary>
        /// Short timeout so a silent api.steamvaluechecker.com/streamify cannot hold now-playing for the 100s default.
        /// </summary>
        internal static readonly HttpClient HttpClient = new()
        {
            Timeout = TimeSpan.FromSeconds(5)
        };

        /// <summary>
        /// Longer timeout for background requests nothing waits on (PSA/MOTD, premium status).
        /// On some networks the first connection to a host takes over 5s, which made these fail on every launch.
        /// </summary>
        internal static readonly HttpClient BackgroundHttpClient = new()
        {
            Timeout = TimeSpan.FromSeconds(20)
        };

        private static readonly SemaphoreSlim AuthGate = new(1, 1);

        private static string _accessToken;
        private static DateTime _expiresAtUtc = DateTime.MinValue;
        private static bool _loggedMissingCredentials;
        private static bool _loggedAuthUnauthorized;
        private static bool _loggedMaintenanceSkip;
        // after a failed sign-in, wait before trying again so many callers at once can't hammer /auth
        private static DateTime _noAuthUntil = DateTime.MinValue;

        /// <summary>True while a usable access token is held. Optional callers (sound levels) check this and never trigger a sign-in.</summary>
        public static bool HasToken => HasValidToken();

        public static void Invalidate()
        {
            _accessToken = null;
            _expiresAtUtc = DateTime.MinValue;
        }

        public static async Task<string> GetAccessTokenAsync()
        {
            if (HasValidToken())
                return _accessToken;

            return await EnsureAuthenticatedAsync().ConfigureAwait(false);
        }

        public static async Task<string> EnsureAuthenticatedAsync()
        {
            await AuthGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (HasValidToken())
                    return _accessToken;

                if (DateTime.UtcNow < _noAuthUntil)
                    return null;

                if (MaintenanceStatusService.IsInMaintenance)
                {
                    if (!_loggedMaintenanceSkip)
                    {
                        _loggedMaintenanceSkip = true;
                        Logger.Info(LogSource.Api, "Skipping Streamify API /auth: maintenance mode is on.");
                    }

                    return null;
                }

                _loggedMaintenanceSkip = false;

                string accountToken = Settings.StreamifyApiKey;
                string twitchId = Settings.TwitchUser?.Id;
                if (string.IsNullOrWhiteSpace(accountToken) || string.IsNullOrWhiteSpace(twitchId))
                {
                    if (!_loggedMissingCredentials)
                    {
                        _loggedMissingCredentials = true;
                        Logger.Info(LogSource.Api,
                            "Skipping Streamify API /auth: Streamify token or Twitch login is missing.");
                    }

                    Invalidate();
                    return null;
                }

                _loggedMissingCredentials = false;

                var body = new
                {
                    twitch_id = twitchId,
                    token = accountToken,
                    uuid = Settings.Uuid
                };

                string json = JsonConvert.SerializeObject(body);
                using HttpRequestMessage request = new(HttpMethod.Post, $"{GlobalObjects.ApiUrl}/auth");
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");

                using HttpResponseMessage response = await HttpClient.SendAsync(request).ConfigureAwait(false);
                string responseJson = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                if (response.StatusCode == HttpStatusCode.OK)
                {
                    StreamifyAuthResponse auth = JsonConvert.DeserializeObject<StreamifyAuthResponse>(responseJson);
                    if (string.IsNullOrWhiteSpace(auth?.AccessToken))
                    {
                        Logger.Warning(LogSource.Api, "Streamify API /auth returned an empty access token.");
                        Invalidate();
                        return null;
                    }

                    int expiresIn = auth.ExpiresIn > 0 ? auth.ExpiresIn : DefaultExpiresInSeconds;
                    _accessToken = auth.AccessToken;
                    _expiresAtUtc = DateTime.UtcNow.AddSeconds(expiresIn);
                    _loggedAuthUnauthorized = false;
                    _noAuthUntil = DateTime.MinValue;
                    ApplyCanonicalUuid(auth.Uuid);
                    if (!string.IsNullOrEmpty(auth.Name)) StreamifyLogin.AccountName = auth.Name;
                    StreamifyLogin.Supporter = auth.Supporter; AppThemes.PassIs(auth.Supporter);
                    if (!string.IsNullOrEmpty(auth.Uuid)) StreamifyLogin.OverlayId = auth.Uuid;
                    Views.WPFUI.Pages.OverviewPage.RefreshChecklist();
                    Logger.Info(LogSource.Api, "Streamify API authenticated.");
                    return _accessToken;
                }

                Invalidate();
                // rate limited or the site is busy: back off for a bit instead of trying again on every request
                _noAuthUntil = DateTime.UtcNow.AddSeconds((int)response.StatusCode == 429 ? 30 : 10);
                LogAuthFailure(response.StatusCode, responseJson);
                return null;
            }
            catch (Exception ex)
            {
                Invalidate();
                _noAuthUntil = DateTime.UtcNow.AddSeconds(10);
                Logger.Error(LogSource.Api, "Error calling Streamify API /auth.", ex);
                return null;
            }
            finally
            {
                AuthGate.Release();
            }
        }

        /// <summary>
        /// The auth response UUID is the widget id stored with the account.
        /// On a first login it matches the UUID the app sent. When a usage row
        /// already exists, it is that row's UUID and must replace the local one.
        /// </summary>
        private static void ApplyCanonicalUuid(string canonicalUuid)
        {
            if (string.IsNullOrWhiteSpace(canonicalUuid))
                return;

            if (string.Equals(Settings.Uuid, canonicalUuid, StringComparison.Ordinal))
                return;

            Logger.Info(LogSource.Api,
                $"Streamify widget UUID updated from '{Settings.Uuid}' to '{canonicalUuid}'.");
            Settings.Uuid = canonicalUuid;
        }

        private static bool HasValidToken()
        {
            return !string.IsNullOrEmpty(_accessToken) &&
                   DateTime.UtcNow < _expiresAtUtc - TimeSpan.FromSeconds(RefreshSkewSeconds);
        }

        private static void LogAuthFailure(HttpStatusCode statusCode, string responseJson)
        {
            switch (statusCode)
            {
                case HttpStatusCode.Unauthorized:
                    if (_loggedAuthUnauthorized)
                        return;
                    _loggedAuthUnauthorized = true;
                    Logger.Warning(LogSource.Api,
                        "Streamify API /auth failed: invalid account token. Regenerate it on steamvaluechecker.com/streamify.");
                    return;

                case HttpStatusCode.BadRequest:
                    Logger.Warning(LogSource.Api, "Streamify API /auth failed: bad request body.");
                    return;

                case HttpStatusCode.Conflict:
                    Logger.Warning(LogSource.Api,
                        "Streamify API /auth failed: this UUID is owned by another account.");
                    return;

                case (HttpStatusCode)429:
                    Logger.Warning(LogSource.Api, "Streamify API /auth failed: rate limited.");
                    return;

                default:
                    Logger.Warning(LogSource.Api,
                        $"Streamify API /auth failed: {(int)statusCode} {statusCode}. {TrimForLog(responseJson)}");
                    return;
            }
        }

        private static string TrimForLog(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return "";
            text = text.Trim();
            return text.Length <= 200 ? text : text[..200];
        }

        private sealed class StreamifyAuthResponse
        {
            [JsonProperty("access_token")]
            public string AccessToken { get; set; }

            [JsonProperty("token_type")]
            public string TokenType { get; set; }

            [JsonProperty("expires_in")]
            public int ExpiresIn { get; set; }

            [JsonProperty("uuid")]
            public string Uuid { get; set; }

            [JsonProperty("name")]
            public string Name { get; set; }

            [JsonProperty("supporter")]
            public bool Supporter { get; set; }
        }
    }
}
