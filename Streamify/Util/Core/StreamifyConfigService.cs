using Newtonsoft.Json;
using Streamify.Util.Core.TwitchOAuth;
using Streamify.Util.General;
using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;

namespace Streamify.Util.Core
{
    /// <summary>
    /// Settings that come from Steam Value Checker instead of being baked into the app, so they can change without a new build.
    /// Right now that's the Twitch app ID used for logging in. The last good answer is kept next to the app, so Streamify
    /// still starts (and can still log in to Twitch) when the website can't be reached.
    /// </summary>
    internal static class StreamifyConfigService
    {
        private const string CacheFileName = "streamify-online.json";

        private sealed class OnlineConfig
        {
            [JsonProperty("twitchClientId")]
            public string TwitchClientId { get; set; }

            [JsonProperty("dashboardUrl")]
            public string DashboardUrl { get; set; }
        }

        private static string CachePath => Path.Combine(AppPaths.GetDataDirectory(), CacheFileName);

        public static async Task LoadAsync()
        {
            OnlineConfig config = null;
            try
            {
                using HttpResponseMessage response = await StreamifyAuthService.BackgroundHttpClient
                    .GetAsync($"{GlobalObjects.ApiUrl}/config")
                    .ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    config = JsonConvert.DeserializeObject<OnlineConfig>(json);
                    if (!string.IsNullOrWhiteSpace(config?.TwitchClientId))
                        TrySaveCache(json);
                }
                else
                {
                    Logger.Warning(LogSource.Api, $"Couldn't load Streamify's online settings (HTTP {(int)response.StatusCode}). Using the saved copy.");
                }
            }
            catch (Exception ex)
            {
                Logger.Warning(LogSource.Api, $"Couldn't reach Steam Value Checker for Streamify's online settings: {ex.Message}. Using the saved copy.");
            }

            config ??= TryReadCache();
            if (!string.IsNullOrWhiteSpace(config?.TwitchClientId))
                ApplicationDetails.TwitchClientId = config.TwitchClientId.Trim();
            else
                Logger.Warning(LogSource.Twitch, "No Twitch app ID yet, so Twitch login won't work until Steam Value Checker can be reached.");
        }

        private static void TrySaveCache(string json)
        {
            try { File.WriteAllText(CachePath, json); }
            catch (Exception ex) { Logger.Warning(LogSource.Api, $"Couldn't save Streamify's online settings: {ex.Message}"); }
        }

        private static OnlineConfig TryReadCache()
        {
            try
            {
                return File.Exists(CachePath) ? JsonConvert.DeserializeObject<OnlineConfig>(File.ReadAllText(CachePath)) : null;
            }
            catch (Exception ex)
            {
                Logger.Warning(LogSource.Api, $"Couldn't read the saved online settings: {ex.Message}");
                return null;
            }
        }
    }
}
