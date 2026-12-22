using Streamify.Models;
using Streamify.Models.Spotify;
using Streamify.Util.General;
using Streamify.Util.Core.APIs;
using Swan.Formatters;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Streamify.Util.Configuration;

namespace Streamify.Util.Core
{
    internal class StreamifyService
    {
        // One song request at a time, so a running upload can't overwrite ClearUploadedDataAsync.
        private static readonly SemaphoreSlim SongGate = new(1, 1);
        private static SongUploadPayload _last;
        private static DateTime _lastRefresh = DateTime.MinValue;
        private static DateTime _lastSent = DateTime.MinValue;
        private static volatile bool _refreshWaiting;

        /// <summary>
        /// The site hides the now-playing overlay when it hasn't heard from the app for a while. During a long song or mix
        /// nothing changes, so send the current song again every few minutes while it plays.
        /// </summary>
        public static void KeepAlive()
        {
            if (_last == null || GlobalObjects.CurrentSong?.IsPlaying != true) return;
            if (DateTime.UtcNow - _lastSent < TimeSpan.FromMinutes(4)) return;
            _lastSent = DateTime.UtcNow;
            _ = Task.Run(() => UploadSong(_last));
        }

        /// <summary>
        /// Sends the current song again with a fresh position and play state, so overlays follow a pause, play or seek
        /// instead of only learning the position when the song changes. At most once every two seconds; one that comes
        /// sooner goes out when the two seconds are up, so the overlays never get stuck on the state before it.
        /// </summary>
        public static void RefreshPlayback()
        {
            if (_last == null || _refreshWaiting) return;
            TimeSpan wait = _lastRefresh.AddSeconds(2) - DateTime.UtcNow;
            _refreshWaiting = true;
            _ = Task.Run(async () =>
            {
                if (wait > TimeSpan.Zero) await Task.Delay(wait);
                _lastRefresh = DateTime.UtcNow;
                _refreshWaiting = false;
                await UploadSong(_last);
            });
        }

        public static async Task UploadSong(SongUploadPayload payload, bool retry = false)
        {
            if (!Settings.Upload)
                return;

            // Overlays draw a progress bar from these; only when they belong to the song being uploaded
            TrackInfo now = GlobalObjects.CurrentSong;
            if (now != null && payload != null && string.Equals(now.Title, payload.Title, StringComparison.Ordinal))
            {
                payload.duration_ms = Math.Max(0, now.DurationTotal);
                payload.progress_ms = Math.Max(0, now.Progress);
                payload.playing = now.IsPlaying;
            }

            if (!string.IsNullOrEmpty(payload?.Title)) _last = payload;
            _lastSent = DateTime.UtcNow;
            await SongGate.WaitAsync();
            try
            {
                if (Settings.Upload && await StreamifyApi.PostSongAsync(Json.Serialize(NameTune.Masked(payload))) == null && !retry)
                {
                    // refused or the site hiccuped: try once more shortly, unless a newer song has gone out by then
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(5000);
                        if (ReferenceEquals(_last, payload)) await UploadSong(payload, retry: true);
                    });
                }
            }
            catch (Exception e)
            {
                Logger.Error(LogSource.Api, "Error uploading Song information", e);
            }
            finally
            {
                SongGate.Release();
            }
        }

        /// <summary>
        /// Blanks the current song and clears the open request queue on the Streamify server.
        /// Works while uploads are off, because it only removes data.
        /// </summary>
        public static async Task ClearUploadedDataAsync()
        {
            await SongGate.WaitAsync();
            try
            {
                await StreamifyApi.PostSongAsync(Json.Serialize(SongFetcher.BuildSongUploadPayload(
                    "", "", "", "", "", "", Enums.RequestPlayerType.Other, null)));
                await StreamifyApi.ClearQueueAsync(Json.Serialize(new { uuid = Settings.Uuid }));
            }
            catch (Exception e)
            {
                Logger.Error(LogSource.Api, "Error clearing uploaded song information", e);
            }
            finally
            {
                SongGate.Release();
            }
        }
    }
}