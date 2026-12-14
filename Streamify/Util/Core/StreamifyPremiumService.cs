using Newtonsoft.Json;
using Streamify.Util.Configuration;
using Streamify.Util.General;
using Streamify.Util.Core.APIs;
using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace Streamify.Util.Core;

internal enum StreamifyPremiumState
{
    Unknown,
    NoToken,
    Inactive,
    Active,
    InvalidToken
}

/// <summary>
/// Resolves Streamify Premium from the website token, with cloud-sync status as a fallback.
/// Polls every 5 minutes after <see cref="Start"/> so a new Premium subscription shows up without a restart.
/// </summary>
internal static class StreamifyPremiumService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(5);

    private static Timer _timer;

    public static StreamifyPremiumState Current { get; private set; } = StreamifyPremiumState.Unknown;

    public static bool IsRefreshing { get; private set; }

    public static event Action StatusChanged;

    public static bool IsActive => Current == StreamifyPremiumState.Active;

    public static void Start()
    {
        if (_timer != null)
            return;

        Timer created = new(_ => _ = RefreshAsync(), null, PollInterval, PollInterval);
        Timer existing = Interlocked.CompareExchange(ref _timer, created, null);
        if (existing != null)
            created.Dispose();
    }

    public static void Stop()
    {
        Timer timer = Interlocked.Exchange(ref _timer, null);
        timer?.Dispose();
    }

    public static void ApplyFromCloudStatus(HttpStatusCode statusCode)
    {
        switch (statusCode)
        {
            case HttpStatusCode.OK:
                Set(StreamifyPremiumState.Active);
                return;
            case HttpStatusCode.Forbidden:
                Set(StreamifyPremiumState.Inactive);
                return;
            case HttpStatusCode.Unauthorized:
                Set(StreamifyPremiumState.InvalidToken);
                return;
        }
    }

    public static async Task RefreshAsync()
    {
        if (!await Gate.WaitAsync(0).ConfigureAwait(false))
        {
            await Gate.WaitAsync().ConfigureAwait(false);
            Gate.Release();
            return;
        }

        SetRefreshing(true);
        try
        {
            if (!AccountLinking.HasStreamifyApiToken())
            {
                Set(StreamifyPremiumState.NoToken);
                return;
            }

            StreamifyPremiumState fromSite = await TryWebsitePremiumStatusAsync().ConfigureAwait(false);
            if (fromSite != StreamifyPremiumState.Unknown)
            {
                Set(fromSite);
                return;
            }

            StreamifyPremiumState fromCloud = await TryCloudPremiumStatusAsync().ConfigureAwait(false);
            if (fromCloud != StreamifyPremiumState.Unknown)
                Set(fromCloud);
        }
        catch (Exception ex)
        {
            Logger.Error(LogSource.Api, "Error refreshing Streamify Premium status.", ex);
        }
        finally
        {
            SetRefreshing(false);
            Gate.Release();
        }
    }

    private static async Task<StreamifyPremiumState> TryWebsitePremiumStatusAsync()
    {
        try
        {
            string url = $"{GlobalObjects.BaseUrl.TrimEnd('/')}/api/premium-status";
            using HttpRequestMessage request = new(HttpMethod.Get, url);
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", Settings.StreamifyApiKey);

            using HttpResponseMessage response = await StreamifyAuthService.BackgroundHttpClient
                .SendAsync(request)
                .ConfigureAwait(false);

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return StreamifyPremiumState.InvalidToken;

            if (response.StatusCode != HttpStatusCode.OK)
                return StreamifyPremiumState.Unknown;

            string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            PremiumStatusResponse parsed = JsonConvert.DeserializeObject<PremiumStatusResponse>(json);
            return parsed?.IsPremium == true
                ? StreamifyPremiumState.Active
                : StreamifyPremiumState.Inactive;
        }
        catch (Exception ex)
        {
            Logger.Warning(LogSource.Api, $"Premium status (website) failed: {ex.Message}");
            return StreamifyPremiumState.Unknown;
        }
    }

    private static async Task<StreamifyPremiumState> TryCloudPremiumStatusAsync()
    {
        try
        {
            string userId = Settings.TwitchUser?.Id;
            if (string.IsNullOrWhiteSpace(userId))
                return StreamifyPremiumState.Unknown;

            using HttpResponseMessage response = await StreamifyApi.GetUserSettingsAsync()
                .ConfigureAwait(false);

            return response.StatusCode switch
            {
                HttpStatusCode.OK => StreamifyPremiumState.Active,
                HttpStatusCode.Forbidden => StreamifyPremiumState.Inactive,
                HttpStatusCode.Unauthorized => StreamifyPremiumState.InvalidToken,
                _ => StreamifyPremiumState.Unknown
            };
        }
        catch (Exception ex)
        {
            Logger.Warning(LogSource.Api, $"Premium status (cloud) failed: {ex.Message}");
            return StreamifyPremiumState.Unknown;
        }
    }

    private static void SetRefreshing(bool value)
    {
        if (IsRefreshing == value)
            return;
        IsRefreshing = value;
        StatusChanged?.Invoke();
    }

    private static void Set(StreamifyPremiumState state)
    {
        if (Current == state)
            return;
        Current = state;
        StatusChanged?.Invoke();
    }

    private sealed class PremiumStatusResponse
    {
        [JsonProperty("isPremium")]
        public bool IsPremium { get; set; }
    }
}
