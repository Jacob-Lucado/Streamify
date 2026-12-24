using Newtonsoft.Json;
using Streamify.Models.Pear;
using Streamify.Util.Configuration;
using Streamify.Util.General;
using SpotifyAPI.Web;
using Swan.Formatters;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using static System.Net.WebRequestMethods;

namespace Streamify.Util.Core.APIs
{
    internal static class StreamifyApi
    {
        private static readonly ApiClient ApiClient = new(GlobalObjects.ApiUrl);
        //private static readonly ApiClient ApiClient = new("unreachable.host");

        public static Task<string> GetQueueRawAsync() => ApiClient.Get("queue", Settings.Uuid);

        /// <summary>Returns an empty string when uploads are off, so callers keep the request locally.</summary>
        public static Task<string> PostQueueAsync(string body) =>
            Settings.Upload ? ApiClient.Post("queue", body) : Task.FromResult("");

        public static Task PatchQueueAsync(string body) =>
            Settings.Upload ? ApiClient.Patch("queue", body) : Task.CompletedTask;

        public static Task PatchQueueItemAsync(int queueId)
        {
            var payload = new
            {
                uuid = Settings.Uuid,
                queueid = queueId
            };

            return ApiClient.Patch("queue", Json.Serialize(payload));
        }

        public static Task ClearQueueAsync(string body) => ApiClient.Clear("queue_delete", body);

        // Streamify doesn't collect usage data. Kept as a no-op so the callers stay as they were.
        public static Task PostTelemetryAsync(string body) => Task.CompletedTask;

        public static Task<string> PostSongAsync(string body) => ApiClient.Post("song", body);

        /// <summary>A batch of sound levels for the overlay visualizers. The answer says whether any overlay wants them.</summary>
        public static Task<string> PostLevelsAsync(string body) => ApiClient.PostIfSignedIn("levels", body);

        /// <summary>What's happening on the Crowd page, for its overlay. Null when nobody's signed in.</summary>
        public static Task<string> PostCrowdAsync(string body) => ApiClient.PostIfSignedIn("crowd", body);

        /// <summary>The queue and the streamer's own songs, for the request page.</summary>
        public static Task<string> PostPageAsync(string body) => ApiClient.PostIfSignedIn("page", body);

        /// <summary>Posts a recap on the streamer's Game Junkies timeline. The answer holds the post's address; null when it didn't go through.</summary>
        public static Task<string> PostJunkiesAsync(string body) => ApiClient.PostIfSignedIn("junkies", body);

        /// <summary>Turns the viewers' music page on or off.</summary>
        public static Task<string> OpenPageAsync(bool on) => ApiClient.PostIfSignedIn("page/open", on ? "{\"on\":true}" : "{\"on\":false}");

        /// <summary>Song requests viewers sent from the web request page since the last check (they're handed out once).</summary>
        public static Task<string> TakeWebRequestsAsync() => ApiClient.Post("webrequests/take", "{}");

        /// <summary>Tells the request page whether a web request made it into the queue.</summary>
        public static Task ReportWebRequestAsync(string body) => ApiClient.Post("webrequests/result", body);

        public static Task<string> GetMotdAsync()
        {
            Dictionary<string, string> query = [];
            string version = GlobalObjects.AppVersion;
            if (!string.IsNullOrWhiteSpace(version) && version != "?")
                query["version"] = version;

            query["channel"] = Settings.ReleaseChannel.ToString().ToLowerInvariant();
            return ApiClient.Get("motd", "", query, background: true);
        }

        public static Task<string> GetCanvasRawAsync(string id) => ApiClient.GetCanvas(id);

        public static Task<HttpResponseMessage> GetUserSettingsAsync() =>
            ApiClient.GetAuthenticated("user_settings", null);

        public static Task<HttpResponseMessage> PostUserSettingsAsync(string body) =>
            ApiClient.PostAuthenticated("user_settings", body);

        public static async Task<PearSearch> GetYoutubeData(string videoId)
        {
            if (string.IsNullOrWhiteSpace(videoId))
                throw new ArgumentException("videoId is required", nameof(videoId));
            string result = await ApiClient.PostYtEndpoint(videoId);
            return JsonConvert.DeserializeObject<PearSearch>(result);
        }
    }
}