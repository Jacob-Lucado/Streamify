using Microsoft.Web.WebView2.Core;
using Streamify.Util.General;
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Streamify.Views.WPFUI.Pages;

/// <summary>
/// Steam Value Checker's streamer tools inside the app: overlays, song requests, giveaways, alerts and the rest.
/// It's the real site in a built-in browser that remembers your sign-in, with the site's own header and menu
/// tucked away (the site switches to its in-app look when it sees Streamify), so it feels like part of the app
/// and every new feature on the site shows up here straight away.
/// </summary>
public partial class StudioPage : Page
{
    private const string Site = "https://steamvaluechecker.com";
    private static readonly (string label, string path)[] Pages =
    {
        ("🎵  Streamify", "/streamify"),
        ("🧩  Overlays", "/overlays"),
        ("🎙  Song requests", "/requests"),
        ("📺  Streamer hub", "/streamer"),
        ("🔔  Alerts", "/alerts"),
        ("🎁  Giveaways", "/giveaways"),
        ("🎉  Live giveaways", "/live-giveaways"),
        ("💬  Commands", "/commands"),
        ("🎧  Music bot", "/music"),
        ("📡  Streams", "/streams"),
        ("🏠  Home", "/home"),
        ("🔗  Connections", "/connect"),
        ("⚙  Account", "/profile"),
    };
    private static string _lastPath = "/streamify";
    private bool _ready;

    public StudioPage()
    {
        InitializeComponent();
        foreach (var (label, path) in Pages) Sections.Items.Add(new ListBoxItem { Content = label, Tag = path, Padding = new Thickness(10, 8, 10, 8) });
        Sections.SelectionChanged += (_, _) => { if (Sections.SelectedItem is ListBoxItem i && i.Tag is string p) Go(p); };
        BtnBack.Click += (_, _) => { if (_ready && Web.CanGoBack) Web.GoBack(); };
        BtnForward.Click += (_, _) => { if (_ready && Web.CanGoForward) Web.GoForward(); };
        BtnReload.Click += (_, _) => { if (_ready) Web.Reload(); };
        BtnOpenBrowser.Click += (_, _) => ShellHelper.OpenUrl(_ready && Web.Source != null ? Web.Source.ToString() : Site + _lastPath);
        Loaded += async (_, _) => await Init();
    }

    private async System.Threading.Tasks.Task Init()
    {
        if (_ready) return;
        try
        {
            // its own profile folder, so the sign-in sticks between launches and stays separate from the SoundCloud player
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(AppPaths.GetDataDirectory(), "Streamify.Studio.WebView2"));
            await Web.EnsureCoreWebView2Async(env);
            var core = Web.CoreWebView2;
            core.Settings.UserAgent += $" StreamifyApp/{GlobalObjects.AppVersion}"; // the site switches to its in-app look when it sees this
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.DocumentTitleChanged += (_, _) => TxtTitle.Text = (core.DocumentTitle ?? "").Replace(" | Steam Value Checker", "").Replace(" - Steam Value Checker", "");
            core.NavigationStarting += (_, e) =>
            {
                // the site and the sign-in pages it uses (Discord, Twitch, Steam) stay in here; anything else opens in your browser
                if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http")) return;
                string h = u.Host.ToLowerInvariant();
                bool keep = h.EndsWith("steamvaluechecker.com") || h.EndsWith("discord.com") || h.EndsWith("twitch.tv") || h.EndsWith("steamcommunity.com") || h.EndsWith("svcl.ink");
                if (!keep) { e.Cancel = true; ShellHelper.OpenUrl(e.Uri); }
            };
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && u.Host.EndsWith("steamvaluechecker.com", StringComparison.OrdinalIgnoreCase) && !u.AbsolutePath.StartsWith("/overlay") && !u.AbsolutePath.StartsWith("/visualizer") && !u.AbsolutePath.StartsWith("/pet"))
                    core.Navigate(e.Uri);
                else ShellHelper.OpenUrl(e.Uri);
            };
            core.NavigationCompleted += (_, e) =>
            {
                Loading.Visibility = Visibility.Collapsed;
                if (!e.IsSuccess) { Loading.Visibility = Visibility.Visible; LoadingText.Text = "Couldn't reach steamvaluechecker.com. Check your connection and press reload."; }
                if (Web.Source != null && Web.Source.Host.EndsWith("steamvaluechecker.com")) _lastPath = Web.Source.PathAndQuery;
            };
            _ready = true;
            int idx = Array.FindIndex(Pages, p => _lastPath.StartsWith(p.path));
            Sections.SelectedIndex = idx >= 0 ? idx : 0;
            if (idx < 0) Go(_lastPath);
        }
        catch (Exception ex)
        {
            LoadingText.Text = "The built-in browser couldn't start. Use “Open in browser” below.";
            Logger.Error(LogSource.Core, "Studio page: WebView2 failed to start", ex);
        }
    }

    private void Go(string path)
    {
        if (!_ready) { _lastPath = path; return; }
        Loading.Visibility = Visibility.Visible; LoadingText.Text = "Loading…";
        Web.CoreWebView2.Navigate(Site + path);
    }
}
