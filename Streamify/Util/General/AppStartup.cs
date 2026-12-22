using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Streamify.Util.Configuration;
using Streamify.Util.Core;
using Streamify.Util.Core.APIs;
using Streamify.Util.Core.Twitch;
using Streamify.Util.Spotify;
using Streamify.Views;
using Swan;
using Swan.Formatters;

namespace Streamify.Util.General;

/// <summary>
/// Runs application startup logic (config checks, dialogs, Spotify/Twitch init, fetch timer).
/// Call from ShellWindow so song fetcher and services start with the Fluent shell.
/// </summary>
public static class AppStartup
{
    /// <summary>
    /// Run the full startup sequence. Use <paramref name="useShellWindow"/> true when the main window is ShellWindow.
    /// </summary>
    public static async Task RunAsync(Window owner, bool useShellWindow)
    {
        Stopwatch startup = Stopwatch.StartNew();
        Stopwatch phase = Stopwatch.StartNew();

        // Logs how long the previous phase took so slow startups can be pinned down from a user's log.
        void EndPhase(string name)
        {
            Logger.Info(LogSource.Core, $"Startup: {name} took {phase.ElapsedMilliseconds} ms (total {startup.ElapsedMilliseconds} ms).");
            phase.Restart();
        }

        EnsureAppVersionSet();
        if (!await CheckAndNotifyConfigurationIssuesAsync())
            return;
        EndPhase("config check");

        if (!await WaitForInternetConnectionAsync())
        {
            if (!await RunInternetCheckDialogAsync(owner))
                return;
        }
        EndPhase("internet check");

        await StreamifyConfigService.LoadAsync();
        await MaintenanceStatusService.RefreshAsync();
        MaintenanceStatusService.Start();
        EndPhase("maintenance status");

        Task authTask = AuthenticateStreamifyApiAsync();

        bool startTour = false;
        if (GuidedSetup.ShouldShowWizard())
            startTour = await GuidedSetup.ShowWizardAsync(owner);
        else
            await RunUseOwnAppDialogAsync();
        EndPhase("setup wizard / dialogs (waits for user)");

        await RunSpotifyInitAsync();
        Util.Spotify.SpotifyApiHandler.RefreshShellSpotifyIndicator();
        EndPhase("Spotify init");

        Logger.Info(LogSource.Twitch, "Starting Twitch init");
        await RunTwitchInitAsync(useShellWindow, owner);
        Logger.Info(LogSource.Twitch, "Twitch init done");
        EndPhase("Twitch init");

        Logger.Info(LogSource.Core, "Starting Final Setup");
        await RunFinalSetupAsync(owner);
        Logger.Info(LogSource.Core, "Final Setup done");
        EndPhase("final setup");

        ArtistBlocklistSyncService.Start();

        try
        {
            await authTask;
        }
        catch (Exception ex)
        {
            Logger.Error(LogSource.Api, "Streamify API authentication did not finish before the Premium reminder.", ex);
        }

        if (owner is Views.WPFUI.ShellWindow shell)
        {
            Views.WPFUI.Pages.OverviewPage.RefreshChecklist();
            if (startTour)
                await shell.StartSetupTourAsync();
            await shell.TryShowPremiumReminderAsync();
        }

        // AutoUpdater.NET is WinForms. Give the WPF shell time to finish first-paint
        // before it loads System.Windows.Forms (same ~10s crash window as before).
        ScheduleDelayedUpdateCheck(owner);
    }

    /// <returns><c>false</c> if startup should abort (app shutting down).</returns>
    private static async Task<bool> CheckAndNotifyConfigurationIssuesAsync()
    {
        Logger.Info(LogSource.Core, $"LOCATION: {AppPaths.GetAppDirectory()}");

        string assemblyLocation = AppPaths.GetAppDirectory();
        if (!string.IsNullOrEmpty(assemblyLocation) && assemblyLocation.Contains(".zip"))
        {
            await AppDialog.ShowAsync(
                "Warning",
                "Please extract Streamify to a directory. The app can't save the config when run directly from the zip file.\nWe suggest a folder on the Desktop or in Documents.");
            Application.Current.Shutdown();
            return false;
        }

        // Settings are saved in the data folder (Documents\Streamify), so the exe itself can live anywhere. Just make sure we can write there.
        string dataDir = AppPaths.GetDataDirectory();
        Logger.Info(LogSource.Core, $"DATA: {dataDir}");
        try
        {
            string probe = Path.Combine(dataDir, ".write-test");
            File.WriteAllText(probe, "test");
            File.Delete(probe);
            return true;
        }
        catch (Exception)
        {
            await AppDialog.ShowAsync(
                "Warning",
                $"Streamify can't save its settings in {dataDir}.\nCheck that the folder isn't read-only or blocked by your antivirus, then start Streamify again.");
            Application.Current.Shutdown();
            return false;
        }
    }

    private static void EnsureAppVersionSet()
    {
        if (!string.IsNullOrEmpty(GlobalObjects.AppVersion)) return;
        GlobalObjects.AppVersion = AppPaths.GetFileVersionThreePart() ?? "?";
    }

    private static async Task AuthenticateStreamifyApiAsync()
    {
        try
        {
            await StreamifyAuthService.EnsureAuthenticatedAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Error(LogSource.Api, "Streamify API authentication failed.", ex);
        }

        try
        {
            await StreamifyPremiumService.RefreshAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Error(LogSource.Api, "Streamify Premium status refresh failed.", ex);
        }
        finally
        {
            StreamifyPremiumService.Start();
        }
    }

    private static async Task RunUseOwnAppDialogAsync()
    {
        // only worth saying to someone who plays from Spotify
        if (Settings.UseOwnApp || Settings.Player != Enums.PlayerType.Spotify) return;

        AppDialogResult result = await AppDialog.ShowAsync(
            "Warning",
            "Streamify now needs your own Spotify credentials (Client ID and Secret). Please follow the linked guide to set them up. This will help you avoid Spotify rate limits and ensure faster updates.",
            AppDialogStyle.PrimaryAndSecondary,
            new AppDialogSettings
            {
                PrimaryButtonText = "Open guide",
                SecondaryButtonText = "OK"
            });

        if (result == AppDialogResult.Primary)
            Process.Start(new ProcessStartInfo(AccountLinking.SpotifySetupWiki) { UseShellExecute = true });

        Settings.UseOwnApp = true;
    }

    private static async Task<bool> WaitForInternetConnectionAsync()
    {
        Stopwatch sw = Stopwatch.StartNew();
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            if (await ProbeInternetAsync())
            {
                Logger.Info(LogSource.Core, $"Internet Connection Established (attempt {attempt}, {sw.ElapsedMilliseconds} ms)");
                return true;
            }

            if (attempt < 2)
                await Task.Delay(500);
        }

        Logger.Warning(LogSource.Core, $"Internet connection check failed after {sw.ElapsedMilliseconds} ms.");
        return false;
    }

    private static async Task<bool> ProbeInternetAsync()
    {
        string[] urlsToCheck =
        [
            "https://www.google.com",
            "https://www.cloudflare.com",
            "https://steamvaluechecker.com"
        ];

        using HttpClient httpClient = new() { Timeout = TimeSpan.FromSeconds(5) };
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(5));

        List<Task<bool>> probes = urlsToCheck
            .Select(url => ProbeInternetUrlAsync(httpClient, url, cts.Token))
            .ToList();

        while (probes.Count > 0)
        {
            Task<bool> completed = await Task.WhenAny(probes);
            probes.Remove(completed);

            bool reached;
            try
            {
                reached = await completed;
            }
            catch
            {
                reached = false;
            }

            if (!reached)
                continue;

            await cts.CancelAsync();
            return true;
        }

        return false;
    }

    private static async Task<bool> ProbeInternetUrlAsync(
        HttpClient httpClient, string url, CancellationToken cancellationToken)
    {
        try
        {
            Stopwatch sw = Stopwatch.StartNew();
            using HttpResponseMessage response = await httpClient.GetAsync(
                url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            // Any HTTP response means the network is up (403/redirects still count).
            Logger.Debug(LogSource.Core, $"Internet probe reached {url} in {sw.ElapsedMilliseconds} ms.");
            return true;
        }
        catch (Exception ex)
        {
            Logger.Debug(LogSource.Core, $"Internet probe failed for {url}: {ex.Message}");
            return false;
        }
    }

    /// <returns><c>true</c> if internet was confirmed and startup should continue.</returns>
    private static async Task<bool> RunInternetCheckDialogAsync(Window owner)
    {
        Window win = owner ?? Application.Current.MainWindow;
        while (true)
        {
            AppDialogResult result = await AppDialog.ShowAsync(
                "No Internet Connection",
                "It seems that no internet connection could be established.\n\nDo you want to retry or close Streamify?",
                AppDialogStyle.PrimaryAndSecondary,
                new AppDialogSettings
                {
                    PrimaryButtonText = "Retry",
                    SecondaryButtonText = "Close"
                });

            if (result != AppDialogResult.Primary)
            {
                win?.Close();
                return false;
            }

            if (await WaitForInternetConnectionAsync())
                return true;
        }
    }

    private static async Task RunSpotifyInitAsync()
    {
        try
        {
            if (Settings.Player != Enums.PlayerType.Spotify && Streamify.Util.Core.Guests.WantsSpotify)
            {
                await SpotifyApiHandler.Auth(); // for requests from Spotify
                return;
            }
            if (Settings.Player != Enums.PlayerType.Spotify)
            {
                Logger.Info(LogSource.Spotify,
                    $"Skipping Spotify API connect because the selected player is {Settings.Player}.");
                SpotifyApiHandler.ReleaseInactivePlayerSession();
                return;
            }

            Logger.Info(LogSource.Spotify, "Starting Spotify init");
            if (!string.IsNullOrEmpty(Settings.SpotifyAccessToken) || !string.IsNullOrEmpty(Settings.SpotifyRefreshToken))
                await SpotifyApiHandler.Auth();
            Logger.Info(LogSource.Spotify, "Spotify init done");
        }
        catch (Exception e)
        {
            Logger.LogExc(e);
        }
    }

    private static async Task RunTwitchInitAsync(bool useShellWindow, Window owner)
    {
        if (Settings.AutoStartWebServer)
            GlobalObjects.WebServer.StartWebServer(Settings.WebServerPort);

        if (useShellWindow && Settings.OpenQueueOnStartup && owner is Views.WPFUI.ShellWindow shell)
        {
            if (Settings.OpenQueuePopOutOnStartup)
                Views.WPFUI.QueueWindow.ShowOrActivate();
            else
                shell.NavigateToQueue();
        }

        if (Settings.TwAutoConnect)
            TwitchHandler.ConnectTwitchChatClient();

        if (Settings.AutoClearQueue)
        {
            GlobalObjects.ReqList.Clear();
            var payload = new { uuid = Settings.Uuid };
            await StreamifyApi.ClearQueueAsync(Json.Serialize(payload));
        }

        Stopwatch sw = Stopwatch.StartNew();
        if (!string.IsNullOrWhiteSpace(Settings.TwitchAccessToken))
        {
            await TwitchHandler.InitializeApi(Enums.TwitchAccount.Main);
            Logger.Info(LogSource.Twitch, $"Startup: Twitch API init (Main) took {sw.ElapsedMilliseconds} ms.");
        }

        sw.Restart();
        if (!string.IsNullOrWhiteSpace(Settings.TwitchBotToken))
        {
            await TwitchHandler.InitializeApi(Enums.TwitchAccount.Bot);
            Logger.Info(LogSource.Twitch, $"Startup: Twitch API init (Bot) took {sw.ElapsedMilliseconds} ms.");
        }
    }

    private static async Task RunFinalSetupAsync(Window owner)
    {
        try
        {
            await SendTelemetryAsync();
            await AppActions.CheckTwitchOnlineStatusAsync();
            Logger.Info(LogSource.Core, "SetFetchTimer");
            AppFetchService.Start();
            Logger.Info(LogSource.Core, "SetFetchTimer done");
        }
        catch (Exception e)
        {
            Logger.LogExc(e);
        }

        await OfferPatchNotesAfterUpdateAsync(owner);
    }

    private static void ScheduleDelayedUpdateCheck(Window owner)
    {
        Dispatcher dispatcher = owner?.Dispatcher ?? Application.Current?.Dispatcher;
        if (dispatcher == null)
        {
            AppActions.CheckForUpdates();
            return;
        }

        DispatcherTimer timer = new(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromSeconds(10)
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                Logger.Info(LogSource.Core, "Starting delayed update check.");
                AppActions.CheckForUpdates();
            }
            catch (Exception ex)
            {
                Logger.LogExc(ex);
            }
        };
        timer.Start();
    }

    private static async Task OfferPatchNotesAfterUpdateAsync(Window owner)
    {
        if (!Settings.UpdateRequired)
            return;

        try
        {
            AppDialogResult result = await AppDialog.ShowAsync(
                "Streamify just updated",
                "Would you like to read the changelog? (recommended)\n\nYou can always find the changelog from the navigation.",
                AppDialogStyle.PrimaryAndSecondary,
                new AppDialogSettings
                {
                    PrimaryButtonText = "Yes",
                    SecondaryButtonText = "No"
                });

            Settings.UpdateRequired = false;
            if (result == AppDialogResult.Primary)
                OpenPatchNotes(owner);
        }
        catch (Exception e)
        {
            Logger.LogExc(e);
        }
    }

    private static async Task SendTelemetryAsync()
    {
        try
        {
            dynamic telemetryPayload = new
            {
                uuid = Settings.Uuid,
                tst = DateTime.UtcNow.ToUnixEpochDate(),
                twitch_id = Settings.TwitchUser == null ? "" : Settings.TwitchUser.Id,
                twitch_name = Settings.TwitchUser == null ? "" : Settings.TwitchUser.DisplayName,
                vs = GlobalObjects.AppVersion,
                playertype = GlobalObjects.GetReadablePlayer(),
            };
            await StreamifyApi.PostTelemetryAsync(Json.Serialize(telemetryPayload));
        }
        catch (Exception ex)
        {
            Logger.LogExc(ex);
        }
    }

    private static void OpenPatchNotes(Window owner)
    {
        if (Application.Current.Windows.OfType<WindowPatchnotes>().FirstOrDefault() is { } existing)
        {
            existing.Focus();
            existing.Activate();
            return;
        }

        WindowPatchnotes wPn = new() { Owner = owner ?? Application.Current.MainWindow };
        wPn.Show();
        wPn.Activate();
    }
}