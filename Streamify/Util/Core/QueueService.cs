using Newtonsoft.Json.Linq;
using Streamify.Models;
using Streamify.Util.General;
using Streamify.Util.Core.APIs;
using Swan.Formatters;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using Streamify.Models.Queue;
using Streamify.Models.Twitch;
using Streamify.Util.Configuration;

namespace Streamify.Util.Core
{
    internal static class QueueService
    {
        public static async Task AddRequestAsync(string payload)
        {
            string result = await StreamifyApi.PostQueueAsync(payload).ConfigureAwait(false);

            if (string.IsNullOrEmpty(result))
            {
                // ReqList is an ObservableCollection. The online path already marshals;
                // this fallback is the one that runs while the API is down.
                System.Windows.Threading.Dispatcher dispatcher = Application.Current?.Dispatcher;
                if (dispatcher == null || dispatcher.CheckAccess())
                    AddRequestLocally(payload);
                else
                    await dispatcher.InvokeAsync(() => AddRequestLocally(payload));

                await GlobalObjects.QueueUpdateQueueWindow();
                return;
            }

            try
            {
                // Newtonsoft reads the [JsonProperty] names (Swan's reader ignored them and left the request blank).
                RequestObject response = Newtonsoft.Json.JsonConvert.DeserializeObject<RequestObject>(result) ?? new RequestObject();
                FillFromPayload(response, payload);
                response.FullRequester ??= ExtractFullRequester(payload);
                response.PlayerType = ResolvePlayerType(response.PlayerType, payload);

                await Application.Current.Dispatcher.InvokeAsync(() => { GlobalObjects.ReqList.Add(response); });

                await GlobalObjects.QueueUpdateQueueWindow();
            }
            catch (Exception e)
            {
                Logger.Error(LogSource.Api, "Error while uploading queue", e);
            }
        }

        /// <summary>
        /// Anything the server's copy is missing (an older server, or one that only sent back the id) comes from what we sent,
        /// so a request never shows up as a blank row.
        /// </summary>
        private static void FillFromPayload(RequestObject r, string payload)
        {
            try
            {
                JToken q = JObject.Parse(payload)["queueItem"];
                if (q == null) return;
                string Pick(params string[] names) { foreach (string n in names) { string v = (string)q[n]; if (!string.IsNullOrWhiteSpace(v)) return v; } return null; }
                if (string.IsNullOrWhiteSpace(r.Trackid)) r.Trackid = Pick("trackid", "Trackid");
                if (string.IsNullOrWhiteSpace(r.Title)) r.Title = Pick("title", "Title");
                if (string.IsNullOrWhiteSpace(r.Artist)) r.Artist = Pick("artist", "Artist");
                if (string.IsNullOrWhiteSpace(r.Length)) r.Length = Pick("length", "Length");
                if (string.IsNullOrWhiteSpace(r.Requester)) r.Requester = Pick("requester", "Requester");
                if (string.IsNullOrWhiteSpace(r.Albumcover)) r.Albumcover = Pick("albumcover", "Albumcover");
                if (string.IsNullOrWhiteSpace(r.StreamId)) r.StreamId = Pick("streamId", "StreamId");
                if (string.IsNullOrWhiteSpace(r.Uuid)) r.Uuid = Settings.Uuid;
                if (r.Queueid <= 0) r.Queueid = GlobalObjects.ReqList.Count + 1;
            }
            catch (Exception) { /* a payload we can't read: keep what the server sent */ }
        }

        private static void AddRequestLocally(string payload)
        {
            if (string.IsNullOrEmpty(payload)) return;

            JObject x = JObject.Parse(payload);
            string playerType = ResolvePlayerType(
                (string)x["queueItem"]?["PlayerType"] ?? (string)x["queueItem"]?["playerType"],
                payload);

            GlobalObjects.ReqList.Add(new RequestObject
            {
                Queueid = GlobalObjects.ReqList.Count + 1,
                Uuid = Settings.Uuid,
                Trackid = (string)x["queueItem"]?["Trackid"],
                Artist = (string)x["queueItem"]?["Artist"],
                Title = (string)x["queueItem"]?["Title"],
                Length = (string)x["queueItem"]?["Length"],
                Requester = (string)x["queueItem"]?["Requester"],
                Played = 0,
                Albumcover = (string)x["queueItem"]?["Albumcover"],
                PlayerType = playerType,
                StreamId = (string)x["queueItem"]?["StreamId"]
                           ?? (string)x["queueItem"]?["streamId"]
                           ?? (string)x["streamId"],
                FullRequester = x["queueItem"]?["FullRequester"]?.ToObject<SimpleTwitchUser>()
            });

            // Recalculate Queue IDs
            for (int i = 0; i < GlobalObjects.ReqList.Count; i++)
            {
                GlobalObjects.ReqList[i].Queueid = i + 1;
            }
        }

        private static SimpleTwitchUser ExtractFullRequester(string payload)
        {
            try
            {
                if (!string.IsNullOrEmpty(payload))
                {
                    JObject x = JObject.Parse(payload);
                    return x["queueItem"]?["FullRequester"]?.ToObject<SimpleTwitchUser>();
                }
            }
            catch (Exception e)
            {
                Logger.Error(LogSource.Api, "Error extracting full requester information.", e);
            }

            return null;
        }

        private static string ResolvePlayerType(string currentValue, string payload)
        {
            if (!string.IsNullOrWhiteSpace(currentValue))
            {
                return NormalizePlayerType(currentValue);
            }

            try
            {
                if (!string.IsNullOrWhiteSpace(payload))
                {
                    JObject payloadObject = JObject.Parse(payload);
                    string fromPayload = (string)payloadObject["queueItem"]?["PlayerType"]
                                        ?? (string)payloadObject["queueItem"]?["playerType"];

                    if (!string.IsNullOrWhiteSpace(fromPayload))
                    {
                        return NormalizePlayerType(fromPayload);
                    }
                }
            }
            catch (Exception e)
            {
                Logger.Error(LogSource.Api, "Error extracting player type information.", e);
            }

            return Settings.Player switch
            {
                Enums.PlayerType.Spotify => nameof(Enums.RequestPlayerType.Spotify),
                Enums.PlayerType.Pear => nameof(Enums.RequestPlayerType.YouTube),
                Enums.PlayerType.SoundCloud => nameof(Enums.RequestPlayerType.SoundCloud),
                _ => currentValue
            };
        }

        private static string NormalizePlayerType(string playerType)
        {
            if (string.IsNullOrWhiteSpace(playerType))
            {
                return playerType;
            }

            if (string.Equals(playerType, nameof(Enums.RequestPlayerType.YouTube), StringComparison.OrdinalIgnoreCase))
            {
                return nameof(Enums.RequestPlayerType.YouTube);
            }

            if (string.Equals(playerType, nameof(Enums.RequestPlayerType.Spotify), StringComparison.OrdinalIgnoreCase))
            {
                return nameof(Enums.RequestPlayerType.Spotify);
            }

            if (string.Equals(playerType, nameof(Enums.RequestPlayerType.SoundCloud), StringComparison.OrdinalIgnoreCase))
            {
                return nameof(Enums.RequestPlayerType.SoundCloud);
            }

            return playerType;
        }

        public static async Task CleanupServerQueueAsync()
        {
            if (!Settings.Upload)
                return;

            string result = await StreamifyApi.GetQueueRawAsync().ConfigureAwait(false);

            if (string.IsNullOrEmpty(result))
                return;

            try
            {
                List<QueueItem> serverQueue =
                    Json.Deserialize<List<QueueItem>>(result);

                // Find every item in SQL that isn't in ReqList
                List<QueueItem> toRemove = serverQueue
                    .Where(q => GlobalObjects.ReqList.All(o => o.Queueid != q.Queueid))
                    .ToList();

                if (!toRemove.Any())
                    return;

                IEnumerable<Task> tasks = toRemove.Select(item =>
                    StreamifyApi.PatchQueueItemAsync(item.Queueid)
                );

                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                Logger.Error(LogSource.Api, "Error cleaning up server queue.", e);
            }
        }
    }
}