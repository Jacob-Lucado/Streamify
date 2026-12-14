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

        public static async Task UploadSong(SongUploadPayload payload)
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

            await SongGate.WaitAsync();
            try
            {
                if (Settings.Upload)
                    await StreamifyApi.PostSongAsync(Json.Serialize(payload));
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