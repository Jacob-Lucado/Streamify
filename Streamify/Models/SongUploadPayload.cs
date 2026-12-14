namespace Streamify.Models
{
    /// <summary>
    /// JSON body for Streamify API song upload. Property names match Swan.Json output from the previous anonymous payload (mixed casing).
    /// </summary>
    public sealed class SongUploadPayload
    {
        public string uuid { get; set; }
        public string song { get; set; }
        public string cover { get; set; }
        public string song_id { get; set; }
        public string playertype { get; set; }
        public string Artists { get; set; }
        public string Title { get; set; }
        public string Requester { get; set; }
        public SongUploadNextPayload next { get; set; }
        /// <summary>Length and position at upload time, so overlays can draw a progress bar. 0 when the source doesn't say.</summary>
        public int duration_ms { get; set; }
        public int progress_ms { get; set; }
        public bool playing { get; set; } = true;
    }

    public sealed class SongUploadNextPayload
    {
        public int queueid { get; set; }
        public string trackid { get; set; }
        public string artist { get; set; }
        public string title { get; set; }
        public string length { get; set; }
        public string requester { get; set; }
        public string albumcover { get; set; }
    }
}
