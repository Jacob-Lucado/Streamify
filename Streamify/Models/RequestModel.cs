using Newtonsoft.Json;
using Streamify.Models.Twitch;
using Streamify.Util.General;
using TwitchLib.Api.Helix.Models.Users.GetUsers;

namespace Streamify.Models;

public class RequestObject
{
    [JsonProperty("queueid")]
    public int Queueid { get; set; }

    [JsonProperty("uuid")]
    public string Uuid { get; set; }

    [JsonProperty("trackid")]
    public string Trackid { get; set; }

    [JsonProperty("artist")]
    public string Artist { get; set; }

    [JsonProperty("title")]
    public string Title { get; set; }

    [JsonProperty("length")]
    public string Length { get; set; }

    [JsonProperty("requester")]
    public string Requester { get; set; }

    [JsonIgnore] // ignore this field during JSON deserialization
    public int Played { get; set; }

    [JsonProperty("albumcover")]
    public string Albumcover { get; set; }

    [JsonProperty("playerType")]
    public string PlayerType { get; set; }

    [JsonProperty("streamId")]
    public string StreamId { get; set; }

    /// <summary>Where the song is from, for the queue. Empty when the row says it already.</summary>
    [JsonIgnore]
    public string From => PlayerType is null or "" or "Other" || PlayerType == Requester ? "" : PlayerType == "YouTube" ? "YouTube Music" : PlayerType == "Video" ? "YouTube" : PlayerType;

    public bool IsLiked { get; set; } = false;
    public SimpleTwitchUser FullRequester { get; set; } = null;
}

public enum RequestPlayerType
{
    Spotify,
    YouTube
}
