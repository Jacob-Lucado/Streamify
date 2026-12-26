using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Streamify.Models;
using Streamify.Models.Responses;
using Streamify.Models.Spotify;
using Streamify.UserControls;
using Streamify.Util.Configuration;
using Streamify.Util.General;
using Streamify.Util.Core;
using Streamify.Util.Core.Twitch;
using Streamify.Util.Spotify;
using Streamify.Util.Youtube.Pear;
using Streamify.Util.Youtube.YTMYHCH.YtmDesktopApi;
using Streamify.Views;
using TwitchLib.Api.Helix.Models.EventSub;
using Wpf.Ui.Controls;
using Wpf.Ui.Tray.Controls;
using static Streamify.Util.General.Enums;
using Button = System.Windows.Controls.Button;
using TextBlock = Wpf.Ui.Controls.TextBlock;
using SymbolIcon = Wpf.Ui.Controls.SymbolIcon;
using Theme = Streamify.Util.General.AppTheme;

namespace Streamify.Views.WPFUI;

public partial class ShellWindow : IAppShell, INotifyPropertyChanged
{
    private bool _forceClose;
    private bool _small; // in a window, not full size

    private void KeepSpot()
    {
        string spot = WindowFit.Spot(this, UiScaleHandler.Clamp(Settings.UiScale)); if (spot.Length == 0) return;
        Util.Core.Session.Set("shell.at", spot + (_small ? "|small" : "|full"));
        string[] p = spot.Split('|'); Settings.PosX = int.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture); Settings.PosY = int.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture);
    }
    private bool _applyingNavigationChrome;
    private int _navChromeGeneration;
    private DispatcherTimer _spotifyIssueEtaTimer;
    private bool _syncingTestMode;
    private DispatcherTimer _nowPlayingTimer;
    private bool _twitchCommandsPausedDismissed;

    /// <summary>
    /// Evaluated while XAML is parsed (after config load) so the first NavigationView template
    /// is already Top/Bottom/Expanded. Hardcoding Left in XAML made every reboot start expanded
    /// and the later template swap often never ran.
    /// </summary>
    public static NavigationViewPaneDisplayMode InitialPaneDisplayMode =>
        ParsePaneDisplayMode(Settings.NavigationPaneDisplayMode);

    /// <summary>True unless the saved style is Expanded and the user collapsed the pane.</summary>
    public static bool InitialPaneOpen =>
        InitialPaneDisplayMode is not NavigationViewPaneDisplayMode.Left || Settings.NavigationPaneOpen;

    public ShellWindow()
    {
        InitializeComponent();
        DataContext = this;
        ThemeHandler.ApplyTheme();
        _watch.Tick += (_, _) => { try { Looks.LookData.Watch(); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Themes: {ex.Message}"); } }; _watch.Start();
        UiScaleHandler.ApplyToWindow(this, Settings.UiScale);
        ApplyMinSizeOverride();
        ApplyPaneOpenAndToggle(InitialPaneDisplayMode, InitialPaneOpen);
        // Back to the size and the spot it had last time. Once the window is loading it's too late to change this
        string spot = Util.Core.Session.Get("shell.at"); _small = spot.EndsWith("|small");
        if (WindowFit.Put(this, spot, UiScaleHandler.Clamp(Settings.UiScale))) { if (_small) WindowState = WindowState.Normal; }
        else if (Settings.PosX > -10000 && Settings.PosY > -10000 && (Settings.PosX != 0 || Settings.PosY != 0))
        {
            Left = Settings.PosX;
            Top = Settings.PosY;
        }
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.K && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control) { e.Handled = true; QuickSearchWindow.Open(this); } };
    }

    /// <summary>Opens a page from quick search.</summary>
    public void Go(Type page) => RootNavigationView.Navigate(page);

    // the theme can follow the cover, whichever page is open
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>Brings the main window back from the tray or behind other windows.</summary>
    public void BringBack() { RestoreFromTray(); Activate(); }

    private void MenuQuickSearch_OnClick(object sender, RoutedEventArgs e) => QuickSearchWindow.Open(this);
    private void MenuMiniPlayer_OnClick(object sender, RoutedEventArgs e) => MiniPlayerWindow.Toggle();
    private void MenuMusicTools_OnClick(object sender, RoutedEventArgs e) => MusicToolsWindow.Open();
    private void MenuShortcuts_OnClick(object sender, RoutedEventArgs e) => ShortcutsWindow.Open();

    /// <summary>Designed minimum size when "overrule min size" is off.</summary>
    public const double DefaultMinWidth = 900;
    public const double DefaultMinHeight = 500;

    /// <summary>Applies or clears the shell min-width/height constraints from settings.</summary>
    public void ApplyMinSizeOverride()
    {
        bool overrule = Settings.OverruleShellMinWidth;
        UiScaleHandler.SetUnscaledMinSize(
            this,
            overrule ? 0 : DefaultMinWidth,
            overrule ? 0 : DefaultMinHeight);
    }

    /// <summary>Applies saved side-menu style and expanded/collapsed state.</summary>
    public void ApplyNavigationChrome()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(ApplyNavigationChrome);
            return;
        }

        if (RootNavigationView == null)
            return;

        // Template swap animates pane Width. Before the first layout pass that origin is NaN.
        if (!IsLoaded)
        {
            Dispatcher.BeginInvoke(ApplyNavigationChrome, DispatcherPriority.Loaded);
            return;
        }

        NavigationViewPaneDisplayMode mode = ParsePaneDisplayMode(Settings.NavigationPaneDisplayMode);
        bool wantOpen = Settings.NavigationPaneOpen;

        if (RootNavigationView.PaneDisplayMode == mode)
        {
            ApplyPaneOpenAndToggleSuppressed(mode, wantOpen);
            return;
        }

        _ = ApplyPaneDisplayModeAsync(mode, wantOpen);
    }

    private void ApplyPaneOpenAndToggleSuppressed(NavigationViewPaneDisplayMode mode, bool wantOpen)
    {
        _applyingNavigationChrome = true;
        try
        {
            ApplyPaneOpenAndToggle(mode, wantOpen);
        }
        finally
        {
            _applyingNavigationChrome = false;
        }
    }

    /// <summary>
    /// WPF-UI sets <see cref="NavigationView.IsPaneToggleVisible"/> false for LeftFluent and never
    /// turns it back on. Expanded needs the hamburger; Top/Bottom do not.
    /// </summary>
    private void ApplyPaneOpenAndToggle(NavigationViewPaneDisplayMode mode, bool wantOpen)
    {
        bool canToggle = mode is NavigationViewPaneDisplayMode.Left;
        RootNavigationView.IsPaneToggleVisible = canToggle;

        bool open = canToggle ? wantOpen : true;
        RootNavigationView.IsPaneOpen = open;

        if (canToggle)
        {
            VisualStateManager.GoToState(
                RootNavigationView,
                open ? "PaneOpen" : "PaneCompact",
                true);
        }
    }

    private async Task ApplyPaneDisplayModeAsync(NavigationViewPaneDisplayMode mode, bool wantOpen)
    {
        int generation = ++_navChromeGeneration;
        _applyingNavigationChrome = true;
        int previousTransition = RootNavigationView.TransitionDuration;
        try
        {
            RootNavigationView.TransitionDuration = 0;
            EnsurePaneLengths();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
            if (generation != _navChromeGeneration || RootNavigationView == null)
                return;

            // Capture immediately before the template swap — startup may have navigated while we waited.
            Type pageType = GetCurrentNavigationPageType();
            UIElement currentPage = FindDisplayedNavigationPage()
                ?? (pageType == typeof(Pages.SettingsPage) ? Pages.SettingsPage.Instance : null);
            string settingsTab = pageType == typeof(Pages.SettingsPage)
                ? Pages.SettingsPage.Instance?.GetSelectedTabTag() ?? "Appearance"
                : null;

            // Do not collapse the left pane before switching to Top/Bottom. That compact visual
            // state pins PaneGrid.Width to ~40px; if the template swap fails (typical on reboot)
            // you get a thin leftover sidebar with stacked hamburgers.
            if (!await TrySetPaneDisplayModeAsync(mode, generation))
                Logger.Warning(LogSource.Core,
                    "Could not switch the side-menu style; WPF-UI pane animation used an unmeasured width.");

            if (generation != _navChromeGeneration || RootNavigationView == null)
                return;

            RootNavigationView.UpdateLayout();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
            if (generation != _navChromeGeneration || RootNavigationView == null)
                return;

            ClearPaneGridWidthOverride();
            ApplyPaneOpenAndToggle(mode, wantOpen);
            await RestoreNavigationAfterPaneChangeAsync(currentPage, pageType, settingsTab);
        }
        finally
        {
            if (RootNavigationView != null)
                RootNavigationView.TransitionDuration = previousTransition;
            if (generation == _navChromeGeneration)
                _applyingNavigationChrome = false;
        }
    }

    private async Task<bool> TrySetPaneDisplayModeAsync(NavigationViewPaneDisplayMode mode, int generation)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (SetPaneDisplayModeSafe(mode))
                return true;
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            if (generation != _navChromeGeneration || RootNavigationView == null)
                return false;
            EnsurePaneLengths();
        }

        return RootNavigationView.PaneDisplayMode == mode;
    }

    /// <summary>
    /// Left-mode compact storyboards set PaneGrid.Width. After a Top/Bottom template swap that
    /// leftover local/animated width keeps the bar as a ~40px left strip.
    /// </summary>
    private void ClearPaneGridWidthOverride()
    {
        FrameworkElement pane = FindNamedDescendant(RootNavigationView, "PaneGrid");
        if (pane == null)
            return;
        pane.BeginAnimation(FrameworkElement.WidthProperty, null);
        pane.ClearValue(FrameworkElement.WidthProperty);
    }

    private static FrameworkElement FindNamedDescendant(DependencyObject root, string name)
    {
        if (root is FrameworkElement { Name: { } elementName } match &&
            string.Equals(elementName, name, StringComparison.Ordinal))
            return match;

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            FrameworkElement found = FindNamedDescendant(VisualTreeHelper.GetChild(root, i), name);
            if (found != null)
                return found;
        }

        return null;
    }

    private Type GetCurrentNavigationPageType()
    {
        if (RootNavigationView.SelectedItem is NavigationViewItem { TargetPageType: Type fromItem })
            return fromItem;
        return FindDisplayedNavigationPage()?.GetType();
    }

    private UIElement FindDisplayedNavigationPage()
    {
        return FindFrameContent(RootNavigationView);
    }

    private static UIElement FindFrameContent(DependencyObject root)
    {
        if (root is Frame { Content: UIElement page })
            return page;

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            UIElement found = FindFrameContent(VisualTreeHelper.GetChild(root, i));
            if (found != null)
                return found;
        }

        return null;
    }

    private async Task RestoreNavigationAfterPaneChangeAsync(UIElement currentPage, Type pageType, string settingsTab)
    {
        // Template swap recreates the content presenter. Navigate() is a no-op when the same
        // item is already on WPF-UI's stack, so put the captured page back into the new frame.
        bool restored = false;
        if (currentPage != null)
        {
            try
            {
                restored = RootNavigationView.ReplaceContent(currentPage);
            }
            catch (Exception)
            {
                restored = false;
            }
        }

        if (!restored && !RootNavigationView.Navigate(pageType ?? typeof(Pages.OverviewPage)))
        {
            Type bounce = pageType == typeof(Pages.OverviewPage)
                ? typeof(Pages.QueuePage)
                : typeof(Pages.OverviewPage);
            RootNavigationView.Navigate(bounce);
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            RootNavigationView.Navigate(pageType ?? typeof(Pages.OverviewPage));
        }

        if (pageType != typeof(Pages.SettingsPage) && currentPage is not Pages.SettingsPage)
            return;

        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        await Task.Delay(80);
        Pages.SettingsPage page = Pages.SettingsPage.Instance;
        if (page == null)
        {
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            page = Pages.SettingsPage.Instance;
        }

        page?.SelectTab(settingsTab ?? "Appearance");
    }

    private void EnsurePaneLengths()
    {
        if (double.IsNaN(RootNavigationView.CompactPaneLength) || RootNavigationView.CompactPaneLength <= 0)
            RootNavigationView.CompactPaneLength = 48;
        if (double.IsNaN(RootNavigationView.OpenPaneLength) || RootNavigationView.OpenPaneLength <= 0)
            RootNavigationView.OpenPaneLength = 150;
    }

    private bool SetPaneDisplayModeSafe(NavigationViewPaneDisplayMode mode)
    {
        if (RootNavigationView.PaneDisplayMode == mode)
            return true;

        try
        {
            RootNavigationView.PaneDisplayMode = mode;
            return true;
        }
        catch (InvalidOperationException)
        {
            // WPF-UI animates pane Width on template swap; origin can still be NaN.
            return false;
        }
    }

    internal static NavigationViewPaneDisplayMode ParsePaneDisplayMode(string value)
    {
        if (Enum.TryParse(value, ignoreCase: true, out NavigationViewPaneDisplayMode mode) &&
            mode is NavigationViewPaneDisplayMode.Left
                or NavigationViewPaneDisplayMode.Top
                or NavigationViewPaneDisplayMode.Bottom)
            return mode;
        return NavigationViewPaneDisplayMode.Left;
    }

    private void PersistPaneOpenState()
    {
        if (_applyingNavigationChrome || RootNavigationView == null)
            return;
        if (Settings.NavigationPaneOpen == RootNavigationView.IsPaneOpen)
            return;
        Settings.NavigationPaneOpen = RootNavigationView.IsPaneOpen;
    }

    private void RootNavigationView_OnPaneOpened(object sender, RoutedEventArgs args) =>
        PersistPaneOpenState();

    private void RootNavigationView_OnPaneClosed(object sender, RoutedEventArgs args) =>
        PersistPaneOpenState();

    /// <summary>For status bar binding.</summary>
    public ApiMetricsVm ApiMetrics => GlobalObjects.ApiMetrics;

    /// <summary>Version text for status bar.</summary>
    public string StatusBarVersion =>
        App.IsBeta ? $"Streamify v{GlobalObjects.AppVersion} BETA © Jacob Lucado" : $"Streamify v{Util.General.GlobalObjects.AppVersion} © Jacob Lucado";

    private ConnectionIndicatorState _twitchApiState = ConnectionIndicatorState.Unknown;
    private ConnectionIndicatorState _twitchBotState = ConnectionIndicatorState.Unknown;
    private bool _webServerRunning;
    private SpotifyIndicatorState _spotifyState = SpotifyIndicatorState.Disconnected;
    private Brush _pearBrush = Brushes.Gray;
    private string _pearStatusText = "";
    private int _tourStep;
    private DispatcherTimer _premiumReminderTimer;
    private int _premiumReminderSecondsLeft;

    private string Loc(string key, string fallback)
        => TryFindResource(key) as string ?? fallback;

    private string LocFormat(string key, string fallback, params object[] args)
    {
        try { return string.Format(Loc(key, fallback), args); }
        catch (FormatException) { return fallback; }
    }

    public Brush TwitchApiBrush => _twitchApiState == ConnectionIndicatorState.Connected ? Brushes.GreenYellow : Brushes.IndianRed;
    public Brush TwitchBotBrush => _twitchBotState == ConnectionIndicatorState.Connected ? Brushes.GreenYellow : Brushes.IndianRed;
    public Brush WebServerBrush => _webServerRunning ? Brushes.GreenYellow : Brushes.DarkGray;

    /// <summary>Spotify stays visible even when Pear is selected (same as main); gray = not the active player.</summary>
    public Brush SpotifyBrush
    {
        get
        {
            if (Settings.Player != PlayerType.Spotify)
                return Brushes.Gray;

            return _spotifyState is SpotifyIndicatorState.Premium or SpotifyIndicatorState.Connected ? Brushes.GreenYellow
                : _spotifyState == SpotifyIndicatorState.Free ? Brushes.DarkOrange
                : Brushes.IndianRed;
        }
    }

    public Brush PearBrush => _pearBrush;
    public string PearStatusText => _pearStatusText;

    /// <summary>Allow Exit / AppActions to bypass minimize-to-tray.</summary>
    public void RequestForceClose() => _forceClose = true;

    private async void ShellWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyMinSizeOverride();
        _ = Dispatcher.BeginInvoke(ApplyNavigationChrome, DispatcherPriority.Render);
        AppShellBridge.Register(this);
        Title = "Streamify";

        string iconPack = App.IsBeta
            ? "pack://application:,,,/Resources/streamifyBeta.ico"
            : "pack://application:,,,/Resources/streamify.ico";
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.UriSource = new Uri(iconPack);
        bitmap.DecodePixelWidth = 32;
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.EndInit();
        bitmap.Freeze();
        Icon = bitmap;
        if (TitleBarLogo != null)
            TitleBarLogo.Source = bitmap;
        if (TrayIcon != null)
            TrayIcon.Icon = bitmap;

        StateChanged += ShellWindow_OnStateChanged;
        if (Settings.Player != PlayerType.Spotify)
            SpotifyApiHandler.ReleaseInactivePlayerSession();
        SetupSpotifyPersistentIssueBanner();
        StartTitleBarNowPlayingTimer();
        AppFetchService.IdleBackoffChanged -= OnSpotifyIdleBackoffChanged;
        AppFetchService.IdleBackoffChanged += OnSpotifyIdleBackoffChanged;
        AppFetchService.PlayerSourceChanged -= OnPlayerSourceChanged;
        AppFetchService.PlayerSourceChanged += OnPlayerSourceChanged;
        SpotifyLiveGate.Changed -= OnSpotifyLiveGateChanged;
        SpotifyLiveGate.Changed += OnSpotifyLiveGateChanged;
        PearWebSocketClient.ConnectionStateChanged -= OnPearConnectionStateChanged;
        PearWebSocketClient.ConnectionStateChanged += OnPearConnectionStateChanged;
        StreamifyPremiumService.StatusChanged -= OnStreamifyPremiumStatusChanged;
        StreamifyPremiumService.StatusChanged += OnStreamifyPremiumStatusChanged;
        ApplyStreamifyPremiumStatus();
        UpdateSpotifyIdleBackoffIndicator();
        UpdatePearStatusIndicator();
        RefreshTestModeControls();
        OnPropertyChanged(nameof(SpotifyBrush));

        PsaManager.Changed -= OnPsaChanged;
        PsaManager.Changed += OnPsaChanged;
        PsaManager.ListUpdated -= OnPsaListUpdated;
        PsaManager.ListUpdated += OnPsaListUpdated;
        PsaManager.Start();
        WebRequestPoller.Start(); NowOut.Start();
        VrBridge.Start();
        AudioLevels.Start();
        DiscordPresence.Start();
        AppFetchService.PlayerSourceChanged += SyncSoundCloudNav;
        SyncSoundCloudNav();
        Util.Core.Actions.ActionEngine.Start();
        MiniPlayerWindow.Restore();
        Util.Core.MusicTools.Start();
        Util.Core.Approvals.Restore();
        Util.Core.HelpDesk.Start();
        Util.Core.Counters.Start();
        Util.Core.CoHost.Start();
        Util.Core.Guests.Start(); Util.Core.Lights.Start();
        RebuildPsaPanel();
        UpdatePsaBadge();
        UpdatePsaMarkAllReadVisibility();
#if DEBUG
        SetupDebugPsaMenu();
#endif
        ApplyOpaqueFlyPsaBackground();

        // Navigate to Overview once the window and NavigationView are fully loaded
        if (RootNavigationView != null)
            RootNavigationView.Navigate(typeof(Pages.OverviewPage));
        string lastPage = Util.Core.Session.Get("page"), lastTab = Util.Core.Session.Get("settings.tab");
        // "Streamify.exe --open studio" starts on that page, handy for a shortcut or a Stream Deck button
        string[] start = Environment.GetCommandLineArgs();
        int open = Array.IndexOf(start, "--open");
        if (open >= 0 && open + 1 < start.Length)
        {
            Type page = start[open + 1].ToLowerInvariant() switch
            {
                "queue" => typeof(Pages.QueuePage), "favorites" => typeof(Pages.FavoritesPage), "soundboard" => typeof(Pages.SoundboardPage), "counters" => typeof(Pages.CountersPage), "cohost" => typeof(Pages.CoHostPage), "crowd" => typeof(Pages.CrowdPage), "videos" => typeof(Pages.VideosPage), "radio" => typeof(Pages.RadioPage), "lights" => typeof(Pages.LightsPage), "history" => typeof(Pages.HistoryPage), "actions" => typeof(Pages.ActionsPage),
                "studio" => typeof(Pages.StudioPage), "soundcloud" => typeof(Pages.SoundCloudPage), "settings" => typeof(Pages.SettingsPage), _ => null
            };
            if (page != null) _ = Dispatcher.BeginInvoke(() => RootNavigationView.Navigate(page), DispatcherPriority.ContextIdle);
            lastPage = "";
        }
        int radio = Array.IndexOf(start, "--radio"); // for testing: a station, a request that cuts in, then quit
        if (radio >= 0 && radio + 2 < start.Length) { _ = Dispatcher.BeginInvoke(() => Util.General.RadioTour.Run(start[radio + 1], start[radio + 2], () => Environment.Exit(0)), DispatcherPriority.ContextIdle); return; }
        int tour = Array.IndexOf(start, "--sizes"); // for testing: every page at several window sizes, then quit
        if (tour >= 0 && tour + 1 < start.Length) { _ = Dispatcher.BeginInvoke(() => SizesAsync(start[tour + 1]), DispatcherPriority.ContextIdle); return; }
        _ = Dispatcher.BeginInvoke(() => PickUp(lastPage, lastTab), DispatcherPriority.ContextIdle);

        // Migrate legacy history.shr → history.yaml before the fetcher starts writing.
        try
        {
            await HistoryStore.MigrateLegacyIfNeededAsync(this);
        }
        catch (Exception ex)
        {
            Util.General.Logger.LogExc(ex);
        }

        // Run app startup logic (config checks, Spotify/Twitch init, song fetcher timer)
        try
        {
            await Util.General.AppStartup.RunAsync(this, useShellWindow: true);
        }
        catch (Exception ex)
        {
            Util.General.Logger.LogExc(ex);
        }
    }

    private async void SizesAsync(string dir)
    {
        _pickedUp = true; await Task.Delay(3000);
        Application.Current.DispatcherUnhandledException += (_, e) => { e.Handled = true; System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "windows.txt"), $"PROBLEM {e.Exception.Message}\n"); };
        if (Environment.GetCommandLineArgs().Contains("--windows"))
        {
            WindowState = WindowState.Minimized;
            await SizeTour.Windows(this, dir, "normal"); Settings.UiScale = 1.5; UiScaleHandler.Apply(1.5); await SizeTour.Windows(this, dir, "zoom"); Settings.UiScale = 1; Environment.Exit(0);
        }
        var pages = new System.Collections.Generic.List<(string, Func<Task>)>();
        foreach (Type t in new[] { typeof(Pages.OverviewPage), typeof(Pages.QueuePage), typeof(Pages.FavoritesPage), typeof(Pages.BlacklistPage), typeof(Pages.HistoryPage), typeof(Pages.UserListPage), typeof(Pages.SoundboardPage), typeof(Pages.CoHostPage), typeof(Pages.CrowdPage), typeof(Pages.VideosPage), typeof(Pages.RadioPage), typeof(Pages.ThemesPage), typeof(Pages.LightsPage), typeof(Pages.CountersPage), typeof(Pages.ActionsPage), typeof(Pages.HelpPage), typeof(Pages.AboutPage), typeof(Pages.SettingsPage), typeof(Pages.StudioPage), typeof(Pages.SoundCloudPage) })
            pages.Add((t.Name.Replace("Page", ""), () => { RootNavigationView.Navigate(t); return Task.CompletedTask; }));
        foreach (Theme theme in AppThemes.Built.Skip(1)) pages.Add(("Theme-" + theme.Id, () => { Looks.LookData.Pretend = AppThemes.Showing = true; AppThemes.Use(theme.Id); RootNavigationView.Navigate(typeof(Pages.QueuePage)); RootNavigationView.Navigate(typeof(Pages.OverviewPage)); return Task.CompletedTask; }));
        foreach (string id in new[] { "house", "mint" }) pages.Add(("In-" + id, () => { AppThemes.Use(id); RootNavigationView.Navigate(typeof(Pages.SoundboardPage)); return Task.CompletedTask; }));
        pages.Add(("Theme-back", () => { Looks.LookData.Pretend = false; AppThemes.Use("classic"); return Task.CompletedTask; }));
        foreach (string tag in new[] { "Spotify", "Twitch", "TwitchSongRequest" }) pages.Add(("Settings-" + tag, () => OpenSettingsTabAsync(tag)));
        string[] args = Environment.GetCommandLineArgs(); int only = Array.IndexOf(args, "--only"); if (only >= 0 && only + 1 < args.Length) pages.RemoveAll(p => !p.Item1.StartsWith(args[only + 1], StringComparison.Ordinal));
        if (args.Contains("--use"))
        {
            pages.RemoveAll(p => p.Item1.StartsWith("Theme-", StringComparison.Ordinal) || p.Item1.StartsWith("In-", StringComparison.Ordinal) || p.Item1 is "Studio" or "SoundCloud" or "Settings");
            foreach (var x in new[] { "System", "Appearance", "Output", "Twitch", "TwitchRewards", "TwitchPolls", "TwitchSongRequest", "TwitchCommands", "TwitchResponses", "Spotify", "Youtube", "WebServer", "Proxy", "Config" }) if (!pages.Exists(p => p.Item1 == "Settings-" + x)) pages.Add(("Settings-" + x, () => OpenSettingsTabAsync(x)));
            await UseTour.Run(this, dir, pages, "quit|update now|install|download|restart|reboot|exit|log ?out|sign out|uninstall|reset everything|factory", () => (_shown, _shown?.GetType().Name ?? ""), () => Environment.Exit(0)); return;
        }
        await SizeTour.Run(this, dir, pages, new[] { (720, 440), (900, 500), (1366, 728), (2560, 1400) }, () => Environment.Exit(0));
    }

    private bool _pickedUp;
    private FrameworkElement _shown;

    /// <summary>Puts the theme's letters on the page that's open.</summary>
    internal void DressPage() { if (_shown != null) ThemeHandler.Dress(_shown); }

    // Opens the page and the windows from last time. A crash gets its report form instead.
    private void PickUp(string page, string tab)
    {
        Util.Core.Session.Note($"Opened Streamify {GlobalObjects.AppVersion}");
        try
        {
            Type t = page.Length == 0 || page == nameof(Pages.OverviewPage) ? null : typeof(ShellWindow).Assembly.GetType($"Streamify.Views.WPFUI.Pages.{page}");
            if (t == typeof(Pages.SoundCloudPage) && Settings.Player != PlayerType.SoundCloud) t = null;
            if (t == typeof(Pages.SettingsPage) && tab.Length > 0) _ = OpenSettingsTabAsync(tab);
            else if (t != null) RootNavigationView.Navigate(t);
            if (IsVisible)
                foreach (string w in Util.Core.Session.OpenWindows)
                    if (w == "tools") MusicToolsWindow.Open(); else if (w == "sounds") FindSoundsWindow.Open(); else if (w == "queue") QueueWindow.ShowOrActivate();
        }
        catch (Exception ex) { Logger.Warning(LogSource.Core, $"Picking up where you left off: {ex.Message}"); }
        _pickedUp = true;
        string crash = Util.Core.Session.TakeCrash();
        if (crash.Length > 0) HelpWindow.Open(crash);
    }

    private void RootNavigationView_OnNavigated(NavigationView sender, NavigatedEventArgs args)
    {
        _shown = args.Page as FrameworkElement; DressPage();
        if (!_pickedUp && args.Page is Pages.OverviewPage) return; // that's the app starting
        string name = args.Page?.GetType().Name ?? "";
        if (name.Length == 0) return;
        Util.Core.Session.Page = name.Replace("Page", "").Replace("Overview", "Home"); Util.Core.Session.Set("page", name);
        Util.Core.Session.Note($"Page: {name.Replace("Page", "").Replace("Overview", "Home")}");
    }

    private void ShellWindow_OnStateChanged(object sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
        {
            if (Settings.Systray) MinimizeToTray();
            return;
        }
        if (!IsVisible) return; // going to the tray
        _small = WindowState == WindowState.Normal;
        if (_small) _ = Dispatcher.BeginInvoke(() => WindowFit.Keep(this), DispatcherPriority.Loaded);
    }

    private void ShellWindow_Closing(object sender, CancelEventArgs e)
    {
        if (!_forceClose && Settings.Systray)
        {
            e.Cancel = true;
            MinimizeToTray();
            return;
        }

        KeepSpot();
        Util.Core.Session.Close();
        HidePremiumReminder();
        _nowPlayingTimer?.Stop();
        TeardownSpotifyPersistentIssueBanner();
        AppFetchService.IdleBackoffChanged -= OnSpotifyIdleBackoffChanged;
        AppFetchService.PlayerSourceChanged -= OnPlayerSourceChanged;
        SpotifyLiveGate.Changed -= OnSpotifyLiveGateChanged;
        PearWebSocketClient.ConnectionStateChanged -= OnPearConnectionStateChanged;
        StreamifyPremiumService.StatusChanged -= OnStreamifyPremiumStatusChanged;
        PsaManager.Changed -= OnPsaChanged;
        PsaManager.ListUpdated -= OnPsaListUpdated;
        PsaManager.Stop();
        StreamifyPremiumService.Stop();
        AppShellBridge.Unregister(this);
        PersistPaneOpenState();
        QueueWindow.CloseIfOpen();
        MiniPlayerWindow.CloseWithApp();
        Util.Core.CoHost.Stop();
        Util.Core.Guests.Stop(); Util.Core.RadioPlayer.Close();
        Util.Core.MusicTools.Stop(); Util.Core.Lights.Stop();
        PopUpWindow.CloseAll();
        Util.Core.AppFetchService.Stop();
        try
        {
            TrayIcon?.Unregister();
            TrayIcon?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.LogExc(ex);
        }
    }

    private void MinimizeToTray()
    {
        KeepSpot();
        Hide();
        WindowState = WindowState.Normal;
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = _small ? WindowState.Normal : WindowState.Maximized;
        Activate();
    }

    #region Spotify idle fetch backoff

    private void OnSpotifyIdleBackoffChanged()
    {
        UpdateSpotifyIdleBackoffIndicator();
    }

    private void OnPlayerSourceChanged()
    {
        void Apply()
        {
            UpdatePearStatusIndicator();
            OnPropertyChanged(nameof(SpotifyBrush));
            UpdateSpotifyIdleBackoffIndicator();
            RefreshTestModeControls();
        }

        if (!Dispatcher.CheckAccess())
            _ = Dispatcher.BeginInvoke(Apply);
        else
            Apply();
    }

    private void OnSpotifyLiveGateChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(RefreshTestModeControls);
            return;
        }

        RefreshTestModeControls();
    }

    private void RefreshTestModeControls()
    {
        bool show = SpotifyLiveGate.ShouldShowTestMode;
        if (TglShellTestMode != null)
        {
            TglShellTestMode.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            _syncingTestMode = true;
            TglShellTestMode.IsChecked = show && GlobalObjects.TestMode;
            _syncingTestMode = false;
        }
    }

    private void TglShellTestMode_OnToggled(object sender, RoutedEventArgs e)
    {
        if (_syncingTestMode || !IsLoaded)
            return;

        SpotifyLiveGate.SetTestMode(TglShellTestMode.IsChecked == true);
    }

    private void OnPearConnectionStateChanged()
    {
        if (!Dispatcher.CheckAccess())
            _ = Dispatcher.BeginInvoke(UpdatePearStatusIndicator);
        else
            UpdatePearStatusIndicator();
    }

    private void UpdatePearStatusIndicator()
    {
        ServiceIndicatorState state = new(
            isSelected: Settings.Player == PlayerType.Pear,
            isConnecting: PearWebSocketClient.IsConnecting,
            isConnected: PearWebSocketClient.IsConnected,
            connectedStatusText: Loc("common_connected", "Connected"),
            disconnectedStatusText: Loc("common_disconnected", "Disconnected"),
            showInactiveStatusWhenUnselected: false,
            inactiveStatusText: Loc("common_inactive", "Inactive"));

        _pearBrush = state.Foreground;
        _pearStatusText = Settings.Player == PlayerType.Pear
            ? state.StatusText
            : Loc("window_main_status_pear_inactive_unselected", "Inactive (not selected)");
        OnPropertyChanged(nameof(PearBrush));
        OnPropertyChanged(nameof(PearStatusText));
    }

    private void UpdateSpotifyIdleBackoffIndicator()
    {
        void Apply()
        {
            if (BtnSpotifyIdleBackoff == null || TbSpotifyIdleBackoff == null)
                return;

            bool show = Settings.Player == PlayerType.Spotify && AppFetchService.IsSpotifyIdleBackoffActive;
            BtnSpotifyIdleBackoff.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show)
                return;

            int seconds = AppFetchService.GetEffectiveSpotifyFetchIntervalSeconds();
            TbSpotifyIdleBackoff.Text = seconds >= 60
                ? (TryFindResource("window_main_spotify_idle_polling_minute") as string
                   ?? Properties.Resources.window_main_spotify_idle_polling_minute)
                : string.Format(
                    TryFindResource("window_main_spotify_idle_polling") as string
                    ?? Properties.Resources.window_main_spotify_idle_polling,
                    seconds);

            BtnSpotifyIdleBackoff.ToolTip =
                TryFindResource("window_main_spotify_idle_polling_tooltip") as string
                ?? Properties.Resources.window_main_spotify_idle_polling_tooltip;
        }

        if (!Dispatcher.CheckAccess())
            _ = Dispatcher.BeginInvoke(Apply);
        else
            Apply();
    }

    private void BtnSpotifyIdleBackoff_Click(object sender, RoutedEventArgs e)
    {
        AppFetchService.NotifySpotifyRelatedActivity("user restored from status bar");
    }

    #endregion Spotify idle fetch backoff

    #region Spotify persistent issue banner

    private void SetupSpotifyPersistentIssueBanner()
    {
        try
        {
            SpotifyUserNotifier.PersistentIssuesChanged -= OnSpotifyPersistentIssuesChanged;
            SpotifyUserNotifier.PersistentIssuesChanged += OnSpotifyPersistentIssuesChanged;

            UpdateSpotifyPersistentIssuesUi(Settings.SpotifyPersistentIssues);

            _spotifyIssueEtaTimer ??= new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _spotifyIssueEtaTimer.Tick -= SpotifyIssueEtaTimerOnTick;
            _spotifyIssueEtaTimer.Tick += SpotifyIssueEtaTimerOnTick;
            _spotifyIssueEtaTimer.Start();
        }
        catch (Exception ex)
        {
            Logger.Log(LogLevel.Debug, LogSource.Spotify, "SetupSpotifyPersistentIssueBanner failed: " + ex.Message);
        }
    }

    private void TeardownSpotifyPersistentIssueBanner()
    {
        try
        {
            SpotifyUserNotifier.PersistentIssuesChanged -= OnSpotifyPersistentIssuesChanged;
            if (_spotifyIssueEtaTimer != null)
            {
                _spotifyIssueEtaTimer.Stop();
                _spotifyIssueEtaTimer.Tick -= SpotifyIssueEtaTimerOnTick;
            }
        }
        catch
        {
            // ignored
        }
    }

    private void SpotifyIssueEtaTimerOnTick(object sender, EventArgs e)
    {
        try
        {
            if (BrdSpotifyPersistentIssue.Visibility != Visibility.Visible)
                return;

            UpdateSpotifyPersistentIssuesUi(Settings.SpotifyPersistentIssues, refreshOnly: true);
        }
        catch
        {
            // ignored
        }
    }

    private void OnSpotifyPersistentIssuesChanged(IReadOnlyList<SpotifyPersistentIssue> issues)
    {
        try
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Normal,
                    new Action(() => UpdateSpotifyPersistentIssuesUi(issues)));
                return;
            }

            UpdateSpotifyPersistentIssuesUi(issues);
        }
        catch (Exception ex)
        {
            Logger.Log(LogLevel.Debug, LogSource.Spotify, "OnSpotifyPersistentIssuesChanged failed: " + ex.Message);
        }
    }

    private void UpdateSpotifyPersistentIssuesUi(IReadOnlyList<SpotifyPersistentIssue> issues, bool refreshOnly = false)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => UpdateSpotifyPersistentIssuesUi(issues, refreshOnly));
            return;
        }

        if (Settings.Player != PlayerType.Spotify)
        {
            if (BrdSpotifyPersistentIssue != null)
                BrdSpotifyPersistentIssue.Visibility = Visibility.Collapsed;
            return;
        }

        DateTime nowUtc = DateTime.UtcNow;

        List<SpotifyPersistentIssue> list = (issues ?? Settings.SpotifyPersistentIssues ?? new List<SpotifyPersistentIssue>())
            .Where(x => x != null && !x.IsStale(nowUtc))
            .ToList();

        SpotifyPersistentIssue issue = list.FirstOrDefault();

        if (issue == null)
        {
            if (!refreshOnly)
            {
                BrdSpotifyPersistentIssue.Visibility = Visibility.Collapsed;
                TbSpotifyPersistentIssueTitle.Text = "";
                TbSpotifyPersistentIssueBody.Text = "";
                TbSpotifyPersistentIssueEta.Text = "";
                ExpSpotifyPersistentIssues.Header = Loc("menu_more", "More…");
                ExpSpotifyPersistentIssues.IsExpanded = false;
                PnlSpotifyPersistentIssues.Children.Clear();
            }
            return;
        }

        BrdSpotifyPersistentIssue.Visibility = Visibility.Visible;

        if (!refreshOnly)
        {
            TbSpotifyPersistentIssueTitle.Text = issue.Title
                ?? Loc("window_main_spotify_issue_fallback", "Spotify issue");
            TbSpotifyPersistentIssueBody.Text = issue.Body ?? "";
        }

        if (issue.RetryUntilUtc is { } retryUtc)
        {
            TimeSpan remaining = retryUtc - nowUtc;
            if (remaining < TimeSpan.Zero)
                remaining = TimeSpan.Zero;

            string localTime = DateTime.SpecifyKind(retryUtc, DateTimeKind.Utc).ToLocalTime().ToString("g");
            if (remaining > TimeSpan.Zero)
            {
                string human = remaining.TotalHours >= 1
                    ? LocFormat("common_duration_hours", "{0} hour(s)", (int)Math.Ceiling(remaining.TotalHours))
                    : remaining.TotalMinutes >= 1
                        ? LocFormat("common_duration_minutes", "{0} minute(s)", (int)Math.Ceiling(remaining.TotalMinutes))
                        : LocFormat("common_duration_seconds", "{0} second(s)", Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds)));

                TbSpotifyPersistentIssueEta.Text = LocFormat(
                    "window_main_spotify_issue_eta",
                    "Estimated: works again in about {0} (around {1}).",
                    human, localTime);
            }
            else
            {
                TbSpotifyPersistentIssueEta.Text = LocFormat(
                    "window_main_spotify_issue_eta_ready",
                    "Estimated cooldown ended (around {0}). If it still fails, it may take a bit longer.",
                    localTime);
            }
        }
        else
        {
            string whenLocal = DateTime.SpecifyKind(issue.CreatedAtUtc, DateTimeKind.Utc).ToLocalTime().ToString("g");
            TbSpotifyPersistentIssueEta.Text = LocFormat("window_main_spotify_issue_seen_at", "Seen at {0}.", whenLocal);
        }

        if (!refreshOnly)
        {
            int moreCount = Math.Max(0, list.Count - 1);
            ExpSpotifyPersistentIssues.Header = moreCount > 0
                ? LocFormat("window_main_more_count", "More… ({0})", moreCount)
                : Loc("menu_more", "More…");
            PnlSpotifyPersistentIssues.Children.Clear();

            foreach (SpotifyPersistentIssue it in list.Skip(1))
            {
                var row = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 4, 0, 0) };

                Brush secondary = TryFindResource("TextFillColorSecondaryBrush") as Brush ?? Brushes.Gray;

                var dismiss = new Button
                {
                    Content = "×",
                    Width = 22,
                    Height = 22,
                    Padding = new Thickness(0),
                    Margin = new Thickness(6, 0, 0, 0),
                    Background = Brushes.Transparent,
                    BorderBrush = null,
                    Foreground = secondary,
                    ToolTip = Loc("common_dismiss", "Dismiss"),
                    Tag = it.Id
                };
                dismiss.Click += BtnSpotifyPersistentIssueItemDismiss_Click;
                DockPanel.SetDock(dismiss, Dock.Right);
                row.Children.Add(dismiss);

                string whenLocal = DateTime.SpecifyKind(it.CreatedAtUtc, DateTimeKind.Utc).ToLocalTime().ToString("g");
                string text = $"{it.Title ?? Loc("window_main_spotify_issue_fallback", "Spotify issue")} — {whenLocal}";
                var tb = new TextBlock
                {
                    Text = text,
                    Foreground = secondary,
                    TextWrapping = TextWrapping.Wrap
                };
                row.Children.Add(tb);

                PnlSpotifyPersistentIssues.Children.Add(row);
            }

            ExpSpotifyPersistentIssues.Visibility = list.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void BtnSpotifyPersistentIssueDismiss_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            DateTime nowUtc = DateTime.UtcNow;
            SpotifyPersistentIssue current = Settings.SpotifyPersistentIssues?
                .FirstOrDefault(x => x != null && !x.IsStale(nowUtc));
            if (current != null)
                SpotifyUserNotifier.DismissPersistentIssue(current.Id);

            BrdSpotifyPersistentIssue.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            Logger.Log(LogLevel.Debug, LogSource.Spotify, "Dismiss Spotify issue failed: " + ex.Message);
        }
    }

    private void BtnSpotifyPersistentIssueItemDismiss_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not Button b)
                return;

            string id = b.Tag as string;
            if (string.IsNullOrWhiteSpace(id))
                return;

            SpotifyUserNotifier.DismissPersistentIssue(id);
            UpdateSpotifyPersistentIssuesUi(Settings.SpotifyPersistentIssues);
        }
        catch (Exception ex)
        {
            Logger.Log(LogLevel.Debug, LogSource.Spotify, "Dismiss Spotify issue item failed: " + ex.Message);
        }
    }

    #endregion Spotify persistent issue banner

    #region TitleBar menu

    private void MenuWidget_OnClick(object sender, RoutedEventArgs e) => AppActions.OpenWidgetGallery();

    private void MenuWidgetGallery_OnClick(object sender, RoutedEventArgs e) => AppActions.OpenWidgetGallery();

    private void MenuWidgetGenerator_OnClick(object sender, RoutedEventArgs e) => AppActions.OpenWidgetGenerator();

    private void MenuQueueWindow_OnClick(object sender, RoutedEventArgs e) => QueueWindow.ShowOrActivate();

    private void MenuConsoleWindow_OnClick(object sender, RoutedEventArgs e) => ConsoleWindow.ShowOrActivate();

    private void MenuWebServerUrl_OnClick(object sender, RoutedEventArgs e) => AppActions.OpenWebServerUrl();

    private void MenuQueueBrowser_OnClick(object sender, RoutedEventArgs e) => AppActions.OpenQueueInBrowser();

    private void MenuTwitchLogin_OnClick(object sender, RoutedEventArgs e) => AppActions.TwitchLoginMain();

    private async void MenuTwitchConnect_OnClick(object sender, RoutedEventArgs e) =>
        await AppActions.TwitchConnectAsync();

    private async void MenuTwitchOnline_OnClick(object sender, RoutedEventArgs e)
    {
        bool isLive = await AppActions.CheckTwitchOnlineStatusAsync();
        string header =
            $"{Properties.Resources.menu_twitch_check_online_status} ({(isLive ? "Live" : "Offline")})";
        if (MiTwitchCheckOnlineStatus != null)
            MiTwitchCheckOnlineStatus.Header = header;
        SetTwitchLiveMenuHeader(BtnStatusTwitchApi?.ContextMenu, header);
        SetTwitchLiveMenuHeader(BtnStatusTwitchBot?.ContextMenu, header);
    }

    private static void SetTwitchLiveMenuHeader(System.Windows.Controls.ContextMenu menu, string header)
    {
        if (menu == null)
            return;

        foreach (object item in menu.Items)
        {
            if (item is System.Windows.Controls.MenuItem { Tag: "TwitchLiveCheck" } mi)
                mi.Header = header;
        }
    }

    private void OpenTwitchStatusMenu(FrameworkElement host)
    {
        if (host?.ContextMenu is not { } menu)
            return;

        menu.PlacementTarget = host;
        menu.Placement = PlacementMode.Top;
        // Open after the click finishes so the mouse-up does not immediately close the menu.
        Dispatcher.BeginInvoke(() => menu.IsOpen = true, DispatcherPriority.Input);
    }

    private void MenuPatchNotes_OnClick(object sender, RoutedEventArgs e) => AppActions.OpenPatchNotes();

    private async void MenuSetupWizard_OnClick(object sender, RoutedEventArgs e)
    {
        bool startTour = await GuidedSetup.ShowWizardAsync(this);
        Pages.OverviewPage.RefreshChecklist();
        if (startTour)
            await StartSetupTourAsync();
    }

    private void MenuFaq_OnClick(object sender, RoutedEventArgs e) => AppActions.OpenFaq();

    private void MenuGitHub_OnClick(object sender, RoutedEventArgs e) => AppActions.ReportProblem();

    private void MenuDiscord_OnClick(object sender, RoutedEventArgs e) => AppActions.OpenDiscord();

    private void MenuLogFolder_OnClick(object sender, RoutedEventArgs e) => AppActions.OpenLogFolder();

    private void MenuAppFolder_OnClick(object sender, RoutedEventArgs e) => AppActions.OpenAppFolder();

    private void MenuCheckUpdates_OnClick(object sender, RoutedEventArgs e) => AppActions.CheckForUpdates(notifyIfCurrent: true);

    private void TitleBarNowPlaying_OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        => NavigateToQueue();

    private void StartTitleBarNowPlayingTimer()
    {
        _nowPlayingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _nowPlayingTimer.Tick += (_, _) => UpdateTitleBarNowPlaying();
        _nowPlayingTimer.Start();
        UpdateTitleBarNowPlaying();
    }

    private void UpdateTitleBarNowPlaying()
    {
        if (TxtTitleBarNowPlaying == null)
            return;

        TrackInfo current = GlobalObjects.CurrentSong;
        bool hasSong = current != null &&
                       (!string.IsNullOrWhiteSpace(current.Title) || !string.IsNullOrWhiteSpace(current.Artists));

        if (!hasSong)
        {
            TxtTitleBarNowPlaying.Text = "";
            if (TxtTitleBarUpNext != null)
                TxtTitleBarUpNext.Text = "";
            return;
        }

        string artist = current.Artists ?? "";
        string title = current.Title ?? "";
        TxtTitleBarNowPlaying.Text = string.IsNullOrWhiteSpace(artist)
            ? title
            : $"{artist} — {title}";

        if (TxtTitleBarUpNext == null)
            return;

        string currentId = current.SongId;
        RequestObject next = GlobalObjects.QueueTracks?
            .FirstOrDefault(t => t != null
                                 && t.Played != -1
                                 && (string.IsNullOrEmpty(currentId) ||
                                     !string.Equals(t.Trackid, currentId, StringComparison.Ordinal)));

        if (next == null)
        {
            TxtTitleBarUpNext.Text = "";
            return;
        }

        string nextLine = string.IsNullOrWhiteSpace(next.Artist)
            ? next.Title
            : $"{next.Artist} — {next.Title}";
        string fmt = TryFindResource("window_titlebar_up_next") as string ?? "Up next: {0}";
        TxtTitleBarUpNext.Text = string.Format(fmt, nextLine);
    }

    #endregion TitleBar menu

    #region Tray

    private void TrayIcon_OnLeftDoubleClick(NotifyIcon sender, RoutedEventArgs e) => RestoreFromTray();

    private void TrayShow_OnClick(object sender, RoutedEventArgs e) => RestoreFromTray();

    private void TrayConnect_OnClick(object sender, RoutedEventArgs e) => _ = AppActions.TwitchConnectAsync();

    private async void TrayDisconnect_OnClick(object sender, RoutedEventArgs e) => await AppActions.TwitchDisconnectAsync();

    private void TrayExit_OnClick(object sender, RoutedEventArgs e) => AppActions.ExitApplication();

    #endregion Tray

    #region IAppShell (no-op or fallback when Shell is main window)

    public Task<AppDialogResult> ShowMessageAsync(
        string title,
        string message,
        AppDialogStyle style = AppDialogStyle.Primary,
        AppDialogSettings settings = null)
        => AppDialog.ShowMessageBoxAsync(title, message, style, settings);

    public void SetStatusText(string text)
    {
        // Shell has no free-text status field yet.
    }

    public void NotifyTwitchCommandsPausedOffline()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(NotifyTwitchCommandsPausedOffline);
            return;
        }

        if (BrdTwitchCommandsPaused == null)
            return;

        if (TbTwitchCommandsPausedBody != null)
        {
            TbTwitchCommandsPausedBody.Text = _twitchCommandsPausedDismissed
                ? Loc("window_twitch_commands_paused_body_again",
                    "A command or song request was just ignored because the stream is offline and live-only Twitch activity is on.")
                : Loc("window_twitch_commands_paused_body",
                    "Commands and song requests are ignored while the stream is offline because live-only Twitch activity is on.");
        }

        _twitchCommandsPausedDismissed = false;
        BrdTwitchCommandsPaused.Visibility = Visibility.Visible;
    }

    public void ClearTwitchCommandsPausedOffline()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(ClearTwitchCommandsPausedOffline);
            return;
        }

        _twitchCommandsPausedDismissed = false;
        if (TbTwitchCommandsPausedBody != null)
        {
            TbTwitchCommandsPausedBody.Text = Loc("window_twitch_commands_paused_body",
                "Commands and song requests are ignored while the stream is offline because live-only Twitch activity is on.");
        }
        if (BrdTwitchCommandsPaused != null)
            BrdTwitchCommandsPaused.Visibility = Visibility.Collapsed;
    }

    private void BtnTwitchCommandsPausedDismiss_Click(object sender, RoutedEventArgs e)
    {
        _twitchCommandsPausedDismissed = true;
        if (BrdTwitchCommandsPaused != null)
            BrdTwitchCommandsPaused.Visibility = Visibility.Collapsed;
    }

    public void SetTwitchApiState(ConnectionIndicatorState state)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => SetTwitchApiState(state));
            return;
        }

        if (_twitchApiState == state)
            return;

        _twitchApiState = state;
        OnPropertyChanged(nameof(TwitchApiBrush));
    }

    public void SetTwitchBotState(ConnectionIndicatorState state)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => SetTwitchBotState(state));
            return;
        }

        if (_twitchBotState == state)
            return;

        _twitchBotState = state;
        OnPropertyChanged(nameof(TwitchBotBrush));
    }

    public void SetWebServerRunning(bool running)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => SetWebServerRunning(running));
            return;
        }

        if (_webServerRunning == running)
            return;

        _webServerRunning = running;
        OnPropertyChanged(nameof(WebServerBrush));
    }

    public void SetSpotifyState(SpotifyIndicatorState state)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => SetSpotifyState(state));
            return;
        }

        if (_spotifyState == state)
            return;

        _spotifyState = state;
        OnPropertyChanged(nameof(SpotifyBrush));
    }

    private void OnStreamifyPremiumStatusChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(ApplyStreamifyPremiumStatus);
            return;
        }

        ApplyStreamifyPremiumStatus();
    }

    private void ApplyStreamifyPremiumStatus()
    {
        UpdateWindowTitle();
        if (StreamifyPremiumService.IsActive)
            HidePremiumReminder();
    }

    private void UpdateWindowTitle()
    {
        string title = StreamifyPremiumService.IsActive
            ? Loc("window_main_title_premium", "Streamify Premium")
            : "Streamify";
        Title = title;
        if (TxtTitleBarAppName != null)
            TxtTitleBarAppName.Text = title;
    }

    private async void ServiceToolTipOpening(object sender, ToolTipEventArgs e)
    {
        try
        {
            await ShowServiceToolTip(sender);
        }
        catch (Exception ex)
        {
            Logger.LogExc(ex);
        }
    }

    private async Task ShowServiceToolTip(object sender)
    {
        if (sender is not FrameworkElement { Tag: string tag } host)
            return;

        Style style = TryFindResource("StatusToolTip") as Style;
        // Assign the ToolTip instance before any await. Replacing it after WPF has
        // parented the popup throws "ToolTip cannot have a logical or visual parent".
        ToolTip tooltip = ServiceToolTip.EnsureHostToolTip(host, style);
        int applyToken = (tooltip.Tag as int? ?? 0) + 1;
        tooltip.Tag = applyToken;
        if (tooltip.Content == null)
            tooltip.Content = "…";

        SymbolIcon icon = new() { Width = 14, Height = 14 };
        string header;
        List<(string Label, string Value)> rows;

        switch (tag)
        {
            case "TwitchBot":
            {
                header = "Twitch Chat Bot";
                icon.Symbol = SymbolRegular.Live24;
                List<EventSubSubscription> subs = await GetEventSubsSafeAsync();
                bool connected = _twitchBotState == ConnectionIndicatorState.Connected ||
                                 subs.Any(sub => sub.Type == "channel.chat.message" && sub.Status == "enabled");
                rows =
                [
                    ("Status", connected ? "Connected" : "Disconnected"),
                    ("Channel", Settings.TwitchUser?.DisplayName ?? "—"),
                    ("Action", Loc("window_main_status_twitch_click_hint", "Click for Login, Connect, and live status")),
                ];
                break;
            }

            case "TwitchAPI":
            {
                header = "Twitch API";
                icon.Symbol = SymbolRegular.Live24;
                List<EventSubSubscription> subs = await GetEventSubsSafeAsync();
                string eventSubs = string.Join("\n",
                    subs.Where(s => s.Status == "enabled").Select(s => s.Type));
                rows =
                [
                    ("Status", _twitchApiState == ConnectionIndicatorState.Connected ? "Connected" : "Disconnected"),
                    ("Channel", Settings.TwitchUser?.DisplayName ?? "—"),
                    ("EventSubs", string.IsNullOrWhiteSpace(eventSubs) ? "—" : eventSubs),
                    ("Action", Loc("window_main_status_twitch_click_hint", "Click for Login, Connect, and live status")),
                ];
                break;
            }

            case "Spotify":
                header = "Spotify";
                icon.Symbol = SymbolRegular.MusicNote224;
                rows = await BuildSpotifyStatusRowsAsync();
                break;

            case "PearDesktop":
                header = "Pear Desktop";
                icon.Symbol = SymbolRegular.PlayCircle24;
                rows = BuildPearStatusRows();
                break;

            default:
                header = "WebServer";
                icon.Symbol = SymbolRegular.Server24;
                rows =
                [
                    ("Status", _webServerRunning ? "Running" : "Not running"),
                    ("Port", Settings.WebServerPort.ToString()),
                    ("Action", "Click to start/stop")
                ];
                break;
        }

        if (!ReferenceEquals(host.ToolTip, tooltip) || !Equals(tooltip.Tag, applyToken))
            return;

        ServiceToolTip.Apply(tooltip, header, rows, style, icon);
    }

    private static async Task<List<EventSubSubscription>> GetEventSubsSafeAsync()
    {
        try
        {
            if (TwitchHandler.TwitchApi == null || string.IsNullOrWhiteSpace(Settings.TwitchAccessToken))
                return [];

            return await TwitchApiHelper.GetEventSubscriptions() ?? [];
        }
        catch (Exception ex)
        {
            Logger.LogExc(ex);
            return [];
        }
    }

    private ServiceIndicatorState GetSpotifyIndicatorState()
    {
        return new ServiceIndicatorState(
            isSelected: Settings.Player == PlayerType.Spotify,
            isConnecting: false,
            isConnected: SpotifyApiHandler.Client != null,
            connectedStatusText: SpotifyApiHandler.GetAccountState() switch
            {
                SpotifyIndicatorState.Premium => "Connected (Premium)",
                SpotifyIndicatorState.Free => "Connected (Free)",
                _ => "Connected"
            });
    }

    private async Task<List<(string Label, string Value)>> BuildSpotifyStatusRowsAsync()
    {
        ServiceIndicatorState indicatorState = GetSpotifyIndicatorState();
        bool hasTokens = !string.IsNullOrWhiteSpace(Settings.SpotifyAccessToken) ||
                         !string.IsNullOrWhiteSpace(Settings.SpotifyRefreshToken);

        string action = !indicatorState.IsSelected
            ? "Click indicator to switch to Spotify and connect"
            : !indicatorState.IsConnected
                ? "Click indicator to connect"
                : "Click indicator to refresh Spotify status";

        string deviceName = null;
        if (indicatorState.IsSelected)
        {
            try
            {
                deviceName = await SpotifyApiHandler.GetDeviceNameForId(Settings.SpotifyDeviceId);
            }
            catch
            {
                deviceName = "Unknown";
            }
        }

        return indicatorState.BuildRows(
            ("Linked", hasTokens ? "Yes" : "No"),
            ("User", Settings.SpotifyProfile?.DisplayName ?? "Unknown"),
            ("Device", string.IsNullOrWhiteSpace(deviceName) ? "Unknown" : deviceName),
            ("Fetch rate", AppFetchService.IsSpotifyIdleBackoffActive
                ? $"{AppFetchService.GetEffectiveSpotifyFetchIntervalSeconds()}s (idle — click status chip to restore)"
                : $"{MathUtils.Clamp(Settings.SpotifyFetchRate, 1, 30)}s"),
            ("Action", action));
    }

    private List<(string Label, string Value)> BuildPearStatusRows()
    {
        ServiceIndicatorState indicatorState = new(
            isSelected: Settings.Player == PlayerType.Pear,
            isConnecting: PearWebSocketClient.IsConnecting,
            isConnected: PearWebSocketClient.IsConnected,
            connectedStatusText: Loc("common_connected", "Connected"),
            disconnectedStatusText: Loc("common_disconnected", "Disconnected"),
            showInactiveStatusWhenUnselected: false,
            inactiveStatusText: Loc("common_inactive", "Inactive"));

        TimeSpan? backoffRemaining = AppFetchService.GetPearConnectBackoffRemaining();

        string action = indicatorState.IsConnecting
            ? "Connecting"
            : indicatorState.IsConnected
                ? "Click indicator to disconnect"
                : Settings.Player == PlayerType.Pear && backoffRemaining is { } remaining
                    ? $"Auto-retry in {Math.Ceiling(remaining.TotalSeconds)}s (backoff active). Click to force check"
                    : Settings.Player == PlayerType.Pear
                        ? "Click indicator to reconnect"
                        : "Click indicator to switch to Pear and connect";

        return indicatorState.BuildRows(
            ("WebSocket", PearWebSocketClient.Endpoint),
            ("HTTP API", YtmDesktopApi.Endpoint),
            ("API token", string.IsNullOrWhiteSpace(Settings.PearAccessToken) ? "Not set" : "Set"),
            ("Action", action));
    }

    private async void ServiceIcon_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag })
            return;

        try
        {
            switch (tag)
            {
                case "TwitchBot":
                case "TwitchAPI":
                    OpenTwitchStatusMenu(sender as FrameworkElement);
                    break;

                case "Spotify":
                    if (Settings.Player != PlayerType.Spotify)
                    {
                        PlayerType previous = Settings.Player;
                        Settings.Player = PlayerType.Spotify;
                        await AppFetchService.ApplyPlayerSourceAsync(previous, PlayerType.Spotify);
                        OnPropertyChanged(nameof(SpotifyBrush));
                        UpdatePearStatusIndicator();
                        break;
                    }

                    if (SpotifyApiHandler.Client == null)
                        await SpotifyApiHandler.Auth();
                    else
                        await AppFetchService.ForceFetchSpotifyAsync();

                    SpotifyApiHandler.RefreshShellSpotifyIndicator();
                    OnPropertyChanged(nameof(SpotifyBrush));
                    break;

                case "PearDesktop":
                    if (Settings.Player != PlayerType.Pear)
                    {
                        PlayerType previous = Settings.Player;
                        Settings.Player = PlayerType.Pear;
                        await AppFetchService.ApplyPlayerSourceAsync(previous, PlayerType.Pear);
                        OnPropertyChanged(nameof(SpotifyBrush));
                        UpdatePearStatusIndicator();
                        break;
                    }

                    if (PearWebSocketClient.IsConnecting || PearWebSocketClient.IsConnected)
                        await AppFetchService.NotifyPearPlayerInactiveAsync();
                    else
                        await AppFetchService.ForceFetchPearAsync();

                    UpdatePearStatusIndicator();
                    break;

                case "WebServer":
                    if (GlobalObjects.WebServer.Run)
                        GlobalObjects.WebServer.StopWebServer();
                    else
                        GlobalObjects.WebServer.StartWebServer(Settings.WebServerPort);
                    break;
            }
        }
        catch (Exception ex)
        {
            Logger.LogExc(ex);
        }
    }

    public void SetCoverImage(string coverPath)
    {
        // OverviewPage reads from GlobalObjects.CurrentSong
    }

    public void SetTextPreview(string text)
    {
        // OverviewPage shows current song; live output not shown in shell
    }

    public void SetCanvas(string path)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => SetCanvas(path));
            return;
        }

        Pages.OverviewPage.NotifyCanvas(path);
    }

    public void StopCanvas()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(StopCanvas);
            return;
        }

        Pages.OverviewPage.NotifyCanvasStopped();
    }

    public string GetCurrentSongDisplayString()
    {
        var s = Util.General.GlobalObjects.CurrentSong;
        return s != null ? $"{s.Artists} - {s.Title}" : "";
    }

    #endregion IAppShell (no-op or fallback when Shell is main window)

    /// <summary>The SoundCloud page only shows in the menu while SoundCloud is the music source.</summary>
    private void SyncSoundCloudNav() => Dispatcher.BeginInvoke(() =>
        NavSoundCloud.Visibility = Settings.Player == PlayerType.SoundCloud ? Visibility.Visible : Visibility.Collapsed);

    public void NavigateToSoundCloud()
    {
        NavSoundCloud.Visibility = Visibility.Visible;
        RootNavigationView.Navigate(typeof(Pages.SoundCloudPage));
    }

    public void NavigateToQueue()
    {
        RootNavigationView.Navigate(typeof(Pages.QueuePage));
    }

    public void OpenSettings()
    {
        RootNavigationView.Navigate(typeof(Pages.SettingsPage));
    }

    public async Task OpenSettingsTabAsync(string tabTag, string elementName = null)
    {
        RootNavigationView.Navigate(typeof(Pages.SettingsPage));
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        await Task.Delay(80);
        Pages.SettingsPage page = Pages.SettingsPage.Instance;
        if (page == null)
        {
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            page = Pages.SettingsPage.Instance;
        }

        page?.SelectTab(tabTag, elementName);
    }

    /// <summary>
    /// Shows the startup Premium reminder unless the user hid it or Premium is already active.
    /// </summary>
    public Task TryShowPremiumReminderAsync()
    {
        if (!Dispatcher.CheckAccess())
            return Dispatcher.InvokeAsync(TryShowPremiumReminderCore).Task;

        TryShowPremiumReminderCore();
        return Task.CompletedTask;
    }

    private void TryShowPremiumReminderCore()
    {
        if (!IsLoaded || Settings.DonationReminder || StreamifyPremiumService.IsActive)
            return;

        if (TourOverlay is { Visibility: Visibility.Visible })
            return;

        ShowPremiumReminder();
    }

    private void ShowPremiumReminder()
    {
        if (GrdPremiumReminder == null || StreamifyPremiumService.IsActive)
            return;

        _premiumReminderSecondsLeft = 5;
        UpdatePremiumReminderCountdown();
        GrdPremiumReminder.Visibility = Visibility.Visible;
        BtnPremiumReminderClose.Visibility = Visibility.Visible;

        _premiumReminderTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _premiumReminderTimer.Tick -= PremiumReminderTimerOnTick;
        _premiumReminderTimer.Tick += PremiumReminderTimerOnTick;
        _premiumReminderTimer.Start();
    }

    private void PremiumReminderTimerOnTick(object sender, EventArgs e)
    {
        _premiumReminderSecondsLeft--;
        UpdatePremiumReminderCountdown();
        if (_premiumReminderSecondsLeft > 0)
            return;

        HidePremiumReminder();
    }

    private void UpdatePremiumReminderCountdown()
    {
        if (TbPremiumReminderDismiss == null)
            return;

        if (_premiumReminderSecondsLeft <= 0)
        {
            TbPremiumReminderDismiss.Text = Loc("window_main_premium_reminder_dismiss_now",
                "This message will disappear now :)");
            return;
        }

        TbPremiumReminderDismiss.Text = _premiumReminderSecondsLeft == 1
            ? LocFormat("window_main_premium_reminder_dismiss_one",
                "This message will disappear in {0} second", _premiumReminderSecondsLeft)
            : LocFormat("window_main_premium_reminder_dismiss",
                "This message will disappear in {0} seconds", _premiumReminderSecondsLeft);
    }

    private void HidePremiumReminder()
    {
        if (_premiumReminderTimer != null)
        {
            _premiumReminderTimer.Stop();
            _premiumReminderTimer.Tick -= PremiumReminderTimerOnTick;
        }

        if (TbPremiumReminderDismiss != null)
            TbPremiumReminderDismiss.Text = "";

        if (GrdPremiumReminder != null)
            GrdPremiumReminder.Visibility = Visibility.Collapsed;
    }

    private void BtnPremiumReminderClose_OnClick(object sender, RoutedEventArgs e) => HidePremiumReminder();

    private void BtnPremiumReminderCta_OnClick(object sender, RoutedEventArgs e)
    {
        HidePremiumReminder();
        AccountLinking.OpenPremium();
    }

    public async Task StartSetupTourAsync()
    {
        _tourStep = 0;
        if (TourOverlay != null)
            TourOverlay.Visibility = Visibility.Visible;
        await ShowTourStepAsync();
    }

    public async void ConnectTwitch()
    {
        try
        {
            await Util.Core.Twitch.TwitchHandler.StartOrRestartAsync();
        }
        catch (Exception ex)
        {
            Util.General.Logger.LogExc(ex);
        }
    }

    public void OpenConsole()
    {
        if (ConsoleWindow.IsOpen)
        {
            ConsoleWindow.ShowOrActivate();
            return;
        }

        RootNavigationView.Navigate(typeof(Pages.HelpPage));
    }

    private void TitleBar_OnCloseClicked(TitleBar sender, RoutedEventArgs args)
    {
        // Closing event handles Systray cancel / force close
    }

    #region PSAs / notifications

    private async void BtnPsa_OnClick(object sender, RoutedEventArgs e)
    {
#if DEBUG
        // Title bar steals right-click for the system menu; Ctrl+Click simulates PSAs instead.
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            PsaManager.SimulateDebugNotifications();
            FlyPsa.Visibility = Visibility.Visible;
            ApplyOpaqueFlyPsaBackground();
            return;
        }
#endif
        // Closing must not refresh — a refresh replaces local/debug items with the API result.
        if (FlyPsa.Visibility == Visibility.Visible)
        {
            FlyPsa.Visibility = Visibility.Collapsed;
            return;
        }

        try
        {
            await PsaManager.RefreshAsync();
        }
        catch (Exception ex)
        {
            Logger.LogExc(ex);
        }

        FlyPsa.Visibility = Visibility.Visible;
        ApplyOpaqueFlyPsaBackground();
    }

    private void BtnPsaClose_OnClick(object sender, RoutedEventArgs e)
    {
        FlyPsa.Visibility = Visibility.Collapsed;
    }

    /// <summary>
    /// Mica / layer brushes are translucent; force a fully opaque panel fill from theme colors.
    /// </summary>
    private void ApplyOpaqueFlyPsaBackground()
    {
        if (FlyPsa == null)
            return;

        FlyPsa.Background = ThemeBrushes.CreateOpaqueSurfaceBrush();
    }

    private void BtnPsaMarkAllRead_OnClick(object sender, RoutedEventArgs e)
    {
        PsaManager.MarkAllAsRead();
    }

#if DEBUG
    private void SetupDebugPsaMenu()
    {
        if (BtnPsa != null)
            BtnPsa.ToolTip = "Notifications (Debug: Ctrl+Click to simulate PSAs)";

        if (HelpContextMenu == null)
            return;

        HelpContextMenu.Items.Add(new Separator());

        System.Windows.Controls.MenuItem debugRoot = new() { Header = "Debug" };
        System.Windows.Controls.MenuItem simulate = new() { Header = "Simulate PSAs (High / Medium / Low)" };
        simulate.Click += (_, _) =>
        {
            PsaManager.SimulateDebugNotifications();
            FlyPsa.Visibility = Visibility.Visible;
            ApplyOpaqueFlyPsaBackground();
        };
        System.Windows.Controls.MenuItem clear = new() { Header = "Clear simulated PSAs" };
        clear.Click += (_, _) => PsaManager.ClearDebugNotifications();
        debugRoot.Items.Add(simulate);
        debugRoot.Items.Add(clear);
        HelpContextMenu.Items.Add(debugRoot);
    }
#endif

    private void OnPsaChanged()
    {
        UpdatePsaBadge();
        UpdatePsaMarkAllReadVisibility();
        foreach (UIElement child in PnlPsas.Children)
        {
            if (child is PsaControl control)
                control.ApplyReadState();
        }
    }

    private void OnPsaListUpdated()
    {
        RebuildPsaPanel();
        UpdatePsaBadge();
        UpdatePsaMarkAllReadVisibility();
    }

    private void RebuildPsaPanel()
    {
        if (PnlPsas == null)
            return;

        PnlPsas.Children.Clear();
        foreach (Psa psa in PsaManager.Current)
            PnlPsas.Children.Add(new PsaControl(psa));
    }

    private void UpdatePsaBadge()
    {
        if (PsaBadgeIcon == null || PsaBadgePill == null || PsaBadgeText == null)
            return;

        bool hasAny = PsaManager.HasAny();
        PsaBadgeIcon.Filled = hasAny;

        int unread = PsaManager.GetUnreadCount();
        if (unread > 0)
        {
            PsaBadgeText.Text = unread.ToString();
            PsaBadgePill.Background = PsaManager.GetSeverityBadgeBrush();
            PsaBadgePill.Visibility = Visibility.Visible;
        }
        else
        {
            PsaBadgeText.Text = string.Empty;
            PsaBadgePill.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdatePsaMarkAllReadVisibility()
    {
        if (BtnPsaMarkAllRead == null)
            return;

        BtnPsaMarkAllRead.Visibility = PsaManager.HasUnread()
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    #endregion

    #region Setup tour

    private async void BtnTourBack_OnClick(object sender, RoutedEventArgs e)
    {
        if (_tourStep <= 0)
            return;
        _tourStep--;
        await ShowTourStepAsync();
    }

    private async void BtnTourNext_OnClick(object sender, RoutedEventArgs e)
    {
        if (_tourStep >= LastTourStep)
        {
            EndSetupTour();
            return;
        }

        _tourStep++;
        await ShowTourStepAsync();
    }

    private void TourOverlay_OnSkip(object sender, RoutedEventArgs e) => EndSetupTour();

    private void EndSetupTour()
    {
        if (TourOverlay != null)
            TourOverlay.Visibility = Visibility.Collapsed;
        if (TourHighlight != null)
            TourHighlight.Visibility = Visibility.Collapsed;
        RootNavigationView?.Navigate(typeof(Pages.OverviewPage));
        Pages.OverviewPage.RefreshChecklist();
    }

    // the accounts and requests first, then the features from Discover, then the overlays
    private static readonly List<Discover.Tip> TourTips = Discover.All.Where(t => t.InTour).ToList();
    private static int LastTourStep => 6 + TourTips.Count;

    private async Task ShowTourStepAsync()
    {
        if (BtnTourBack != null)
            BtnTourBack.Visibility = _tourStep > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (BtnTourNext != null)
            BtnTourNext.Content = _tourStep >= LastTourStep
                ? Loc("setup_finish", "Finish")
                : Loc("setup_next", "Next");

        FrameworkElement highlight = null;
        switch (_tourStep)
        {
            case 0:
                RootNavigationView.Navigate(typeof(Pages.OverviewPage));
                TxtTourTitle.Text = Loc("setup_tour_home_title", "Home");
                TxtTourBody.Text = Loc("setup_tour_home_body",
                    "This is the overview. Use the player dropdown to choose Spotify or another source. Now playing and the next requested songs show up here.");
                await WaitForLayoutAsync();
                highlight = Pages.OverviewPage.Instance?.PlayerCombo;
                break;
            case 1:
                await OpenSettingsTabAsync("Spotify");
                TxtTourTitle.Text = Loc("setup_tour_spotify_title", "Spotify settings");
                TxtTourBody.Text = Loc("setup_tour_spotify_body",
                    "Settings → Music → Spotify is where you enter your Client ID and link your account. You can change this any time.");
                break;
            case 2:
                await OpenSettingsTabAsync("Twitch");
                TxtTourTitle.Text = Loc("setup_tour_twitch_title", "Twitch accounts");
                TxtTourBody.Text = Loc("setup_tour_twitch_body",
                    "Link your broadcaster account here for song requests, rewards, and chat commands. A bot account is optional.");
                break;
            case 3:
                await OpenSettingsTabAsync("TwitchSongRequest");
                TxtTourTitle.Text = Loc("setup_tour_requests_title", "Song request rules");
                TxtTourBody.Text = Loc("setup_tour_requests_body",
                    "Settings → Song requests is where you choose who can redeem, queue limits per user level, and cooldowns. Command permissions live on each command under Settings → Commands.");
                break;
            case 4:
                await OpenSettingsTabAsync("TwitchRewards");
                TxtTourTitle.Text = Loc("setup_tour_rewards_title", "Rewards and refunds");
                TxtTourBody.Text = Loc("setup_tour_rewards_body",
                    "Pick which rewards add a song. Refunds only work for rewards Streamify created (the Streamify icon). Refund conditions are on the Refunds segment of this page.");
                break;
            case 5:
                await OpenSettingsTabAsync("Output");
                TxtTourTitle.Text = Loc("setup_tour_output_title", "Output and widget");
                TxtTourBody.Text = Loc("setup_tour_output_body",
                    "Point OBS at Streamify.txt here, or use a Browser source with a widget URL from Tools → Widget gallery.");
                break;
            case int n when n - 6 < TourTips.Count:
                RootNavigationView.Navigate(TourTips[n - 6].Page);
                TxtTourTitle.Text = TourTips[n - 6].Title;
                TxtTourBody.Text = TourTips[n - 6].Text;
                break;
            default:
                RootNavigationView.Navigate(typeof(Pages.OverviewPage));
                TxtTourTitle.Text = Loc("setup_tour_widget_title", "Widgets");
                TxtTourBody.Text = Loc("setup_tour_widget_body",
                    "Home has a widget card, and Tools → Widget gallery opens the full overlay list (including Premium). Hover the left icons when the menu is collapsed to see where each page is.");
                await WaitForLayoutAsync();
                highlight = Pages.OverviewPage.Instance?.WidgetCard;
                break;
        }

        PlaceTourHighlight(highlight);
    }

    private async Task WaitForLayoutAsync()
    {
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        await Task.Delay(80);
    }

    private void PlaceTourHighlight(FrameworkElement target)
    {
        if (TourHighlight == null)
            return;

        if (target == null || !target.IsVisible || target.ActualWidth < 1)
        {
            TourHighlight.Visibility = Visibility.Collapsed;
            return;
        }

        try
        {
            Point topLeft = target.TransformToVisual(TourOverlay).Transform(new Point(0, 0));
            TourHighlight.Width = target.ActualWidth + 8;
            TourHighlight.Height = target.ActualHeight + 8;
            TourHighlight.Margin = new Thickness(topLeft.X - 4, topLeft.Y - 4, 0, 0);
            TourHighlight.HorizontalAlignment = HorizontalAlignment.Left;
            TourHighlight.VerticalAlignment = VerticalAlignment.Top;
            TourHighlight.Visibility = Visibility.Visible;
        }
        catch
        {
            TourHighlight.Visibility = Visibility.Collapsed;
        }
    }

    #endregion

    public event PropertyChangedEventHandler PropertyChanged;

    private void OnPropertyChanged(string propertyName)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}