using System;
using System.Threading.Tasks;
using Streamify.Util.Configuration;
using Streamify.Util.Core;
using Streamify.Util.Core.Twitch;
using Streamify.Util.Spotify;

namespace Streamify.Util.General;

internal enum SpotifyLinkResult
{
    Started,
    MissingClientId,
    Failed
}

/// <summary>
/// Shared Spotify / Twitch account-link entry points for Settings and the setup wizard.
/// </summary>
internal static class AccountLinking
{
    public const string SpotifySetupWiki =
        "https://steamvaluechecker.com/streamify/help/spotify-setup";

    /// <summary>Where users revoke an app's access on Spotify's side. There is no API for it.</summary>
    public const string SpotifyAppAccessUrl = "https://www.spotify.com/account/apps/";

    public const string StreamifyTokenFaqUrl =
        "https://steamvaluechecker.com/streamify/help/steam-value-checker-link";

    public const string StreamifyAccountUrl = "https://steamvaluechecker.com/streamify";

    public const string StreamifyRecapUrl = "https://steamvaluechecker.com/streamify";

    public const string StreamifyStatsUrl = "https://steamvaluechecker.com/streamify";

    public const string StreamifyPricingUrl = "https://steamvaluechecker.com/streamify";

    /// <summary>
    /// Website route that should log in with Twitch, mint a token, and redirect to
    /// <c>streamify://import-token?token=...</c>. Point <see cref="OpenStreamifyTokenPage"/> at this
    /// when that page exists.
    /// </summary>
    public const string StreamifyDesktopImportTokenUrl = "https://steamvaluechecker.com/streamify";

    public static void OpenSpotifySetupGuide() => ShellHelper.OpenUrl(SpotifySetupWiki);

    public static bool HasStreamifyApiToken() =>
        !string.IsNullOrWhiteSpace(Settings.StreamifyApiKey);

    /// <summary>Opens the account page to generate a token. Switch to <see cref="StreamifyDesktopImportTokenUrl"/> for one-click import.</summary>
    /// <summary>Signs the app in through the site (a code you approve in the browser). Every "Sign in" button lands here.</summary>
    public static void OpenStreamifyTokenPage() => _ = StreamifyLogin.SignInAsync();

    static AccountLinking()
    {
        // once signed in, every screen that shows the account or the setup checklist catches up
        StreamifyLogin.SignedIn += () =>
        {
            _ = SettingsUi.RefreshAsync();
            Views.WPFUI.Pages.OverviewPage.RefreshChecklist();
        };
    }

    public static void OpenStreamifyTokenFaq() => ShellHelper.OpenUrl(StreamifyTokenFaqUrl);

    public static void OpenAccount() => ShellHelper.OpenUrl(StreamifyAccountUrl);

    public static void OpenRecap() => ShellHelper.OpenUrl(StreamifyRecapUrl);

    public static void OpenStats() => ShellHelper.OpenUrl(StreamifyStatsUrl);

    public static void OpenPremium()
    {
        if (StreamifyPremiumService.IsActive)
            OpenRecap();
        else
            OpenAccount();
    }

    public static async Task<SpotifyLinkResult> LinkSpotifyAsync()
    {
        if (string.IsNullOrWhiteSpace(Settings.ClientId))
            return SpotifyLinkResult.MissingClientId;

        Settings.UseOwnApp = true;
        Settings.SpotifyRedirectUri = "127.0.0.1";
        SpotifyApiHandler.ResetSpotifyAuthState();

        try
        {
            await SpotifyApiHandler.LinkAccountAsync();
            return SpotifyLinkResult.Started;
        }
        catch (Exception ex)
        {
            Logger.Error(LogSource.Spotify, "Error linking Spotify.", ex);
            return SpotifyLinkResult.Failed;
        }
    }

    public static void LoginTwitchMain() => TwitchHandler.ApiConnect(Enums.TwitchAccount.Main);

    public static bool IsSpotifyLinked() =>
        !string.IsNullOrWhiteSpace(Settings.ClientId) &&
        (!string.IsNullOrWhiteSpace(Settings.SpotifyAccessToken) ||
         !string.IsNullOrWhiteSpace(Settings.SpotifyRefreshToken));

    /// <summary>True while any Spotify account data is saved, even if the Client ID was removed.</summary>
    public static bool HasSpotifyAccountData() =>
        !string.IsNullOrWhiteSpace(Settings.SpotifyAccessToken) ||
        !string.IsNullOrWhiteSpace(Settings.SpotifyRefreshToken) ||
        !string.IsNullOrWhiteSpace(Settings.SpotifyProfile?.Id);

    public static bool IsTwitchMainLinked() =>
        !string.IsNullOrWhiteSpace(Settings.TwitchAccessToken);
}