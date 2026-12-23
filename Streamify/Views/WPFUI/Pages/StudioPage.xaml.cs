using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Newtonsoft.Json.Linq;
using Streamify.Util.Core.Actions;
using System.Collections.Generic;
using Streamify.Util.General;
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Streamify.Views.WPFUI.Pages;

/// <summary>
/// Streamify's tools on Steam Value Checker inside the app: overlays, song requests, viewers, stats and setlists.
/// It's the real site in a built-in browser that remembers your sign-in, with the site's own header and menu
/// tucked away (the site switches to its in-app look when it sees Streamify), so it feels like part of the app
/// and every new feature on the site shows up here straight away.
/// </summary>
public partial class StudioPage : Page
{
    private const string Site = "https://steamvaluechecker.com";
    // Only things that belong to Streamify. The site's page takes the tab by name, see TABS in its streamifyui.js.
    private static readonly (string label, string path, Wpf.Ui.Controls.SymbolRegular icon)[] Pages =
    {
        ("Now playing", "/streamify", Wpf.Ui.Controls.SymbolRegular.MusicNote224),
        ("Song requests", "/streamify?tab=requests", Wpf.Ui.Controls.SymbolRegular.List24),
        ("Overlays", "/overlays", Wpf.Ui.Controls.SymbolRegular.Layer24),
        ("Chat commands", "/streamify?tab=chat", Wpf.Ui.Controls.SymbolRegular.Chat24),
        ("Viewers", "/streamify?tab=viewers", Wpf.Ui.Controls.SymbolRegular.People24),
        ("Stats", "/streamify?tab=stats", Wpf.Ui.Controls.SymbolRegular.DataBarVertical24),
        ("Setlists", "/streamify?tab=setlists", Wpf.Ui.Controls.SymbolRegular.Notepad24),
        ("App link", "/streamify?tab=account", Wpf.Ui.Controls.SymbolRegular.Link24),
    };
    private static string TabFor(string path) => Pages.Select(p => p.path).Where(p => path == p || path.StartsWith(p + "/") || path.StartsWith(p + "&") || (!p.Contains('?') && path.StartsWith(p + "?"))).OrderByDescending(p => p.Length).FirstOrDefault();
    private static string _lastPath = Util.Core.Session.Get("studio.path") is { Length: > 0 } p && TabFor(p) != null ? p : "/streamify";
    private bool _ready;

    /// <summary>Opens Studio on one of its pages.</summary>
    internal static void OpenAt(ShellWindow shell, string path) { _lastPath = path; shell.Go(typeof(StudioPage)); if (_now is { _ready: true } p) p.Go(path); }
    private static StudioPage _now;

    public StudioPage()
    {
        InitializeComponent();
        foreach (var (label, path, icon) in Pages)
        {
            var b = new Wpf.Ui.Controls.Button { Content = label, ToolTip = label, Tag = path, Margin = new Thickness(0, 2, 6, 2), Icon = new Wpf.Ui.Controls.SymbolIcon(icon), Appearance = Wpf.Ui.Controls.ControlAppearance.Transparent };
            b.Click += (_, _) => Go(path);
            System.Windows.Automation.AutomationProperties.SetName(b, label); Sections.Children.Add(b);
        }
        System.Windows.Automation.AutomationProperties.SetName(BtnOpenBrowser, "Open in browser"); Bar.SizeChanged += (_, _) => FitTabs();
        BtnBack.Click += (_, _) => { if (_ready && Web.CanGoBack) Web.GoBack(); };
        BtnForward.Click += (_, _) => { if (_ready && Web.CanGoForward) Web.GoForward(); };
        BtnReload.Click += (_, _) => { if (_ready) Web.Reload(); };
        BtnOpenBrowser.Click += (_, _) => ShellHelper.OpenUrl(_ready && Web.Source != null ? Web.Source.ToString() : Site + _lastPath);
        Loaded += async (_, _) => { _now = this; await Init(); };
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
            // the site follows this unless you've picked a theme on it yourself, so Studio matches the app
            core.Profile.PreferredColorScheme = (Streamify.Util.Configuration.Settings.Theme ?? "").Contains("Light", StringComparison.OrdinalIgnoreCase) ? CoreWebView2PreferredColorScheme.Light : CoreWebView2PreferredColorScheme.Dark;
            core.WebMessageReceived += OnWebMessage; // "Add to OBS" buttons on the overlay pages
            core.Settings.AreDefaultContextMenusEnabled = true;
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
                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && u.Host.EndsWith("steamvaluechecker.com", StringComparison.OrdinalIgnoreCase) && !u.AbsolutePath.StartsWith("/overlay") && !u.AbsolutePath.StartsWith("/visualizer") && !u.AbsolutePath.StartsWith("/pet") && !new[] { "/lyrics", "/hype", "/vote", "/crowdstage", "/alerts", "/requestalerts", "/scene", "/credits", "/camframe", "/upnext", "/wall", "/board" }.Any(x => u.AbsolutePath.StartsWith(x)))
                    core.Navigate(e.Uri);
                else ShellHelper.OpenUrl(e.Uri);
            };
            core.NavigationCompleted += (_, e) =>
            {
                Loading.Visibility = Visibility.Collapsed;
                if (!e.IsSuccess) { Loading.Visibility = Visibility.Visible; LoadingText.Text = "Couldn't reach steamvaluechecker.com. Check your connection and press reload."; }
                if (Web.Source != null && Web.Source.Host.EndsWith("steamvaluechecker.com")) _lastPath = Web.Source.PathAndQuery;
                Highlight();
            };
            _ready = true;
            Go(TabFor(_lastPath) != null ? _lastPath : Pages[0].path);
        }
        catch (Exception ex)
        {
            LoadingText.Text = "The built-in browser couldn't start. Use “Open in browser” below.";
            Logger.Error(LogSource.Core, "Studio page: WebView2 failed to start", ex);
        }
    }

    /// <summary>
    /// The site's "Add to OBS" button: drops the overlay into the scene that's live in OBS as a browser source the size
    /// of the canvas (each overlay places itself), with a name that doesn't clash with anything already there.
    /// Only for overlay links on steamvaluechecker.com, asked for by a page on steamvaluechecker.com.
    /// </summary>
    private async void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JObject m;
        try { m = JObject.Parse(e.WebMessageAsJson); } catch { return; }
        if (!Uri.TryCreate(e.Source, UriKind.Absolute, out var from) || !from.Host.EndsWith("steamvaluechecker.com", StringComparison.OrdinalIgnoreCase)) return;
        string kind = (string)m["type"];
        if (kind != "obs-add" && kind != "obs-refresh") return;
        string id = (string)m["id"] ?? "";
        void Reply(bool ok, string message)
        {
            try { Web.CoreWebView2?.PostWebMessageAsJson(new JObject { ["id"] = id, ["ok"] = ok, ["message"] = message }.ToString(Newtonsoft.Json.Formatting.None)); } catch { /* page went away */ }
        }
        try
        {
            Uri link = null;
            if (kind == "obs-add" && (link = OverlayLink((string)m["url"])) == null) { Reply(false, "That isn't an overlay link."); return; }
            string name = new string(((string)m["name"] ?? "").Where(c => !char.IsControl(c)).Take(60).ToArray()).Trim();
            if (name.Length == 0) name = "Streamify overlay";
            if (!Obs.Connected)
            {
                var d = ActionEngine.Data;
                string err = await Obs.ConnectAsync(d.ObsHost, d.ObsPort, d.ObsPassword);
                if (err != null) { Reply(false, err + " Set up the OBS connection on the Actions page."); return; }
            }
            if (kind == "obs-refresh") { Reply(true, await RefreshLinks(m["urls"] as JArray)); return; }
            var video = await Obs.Request("GetVideoSettings");
            int w = video["baseWidth"]?.Value<int>() ?? 1920, h = video["baseHeight"]?.Value<int>() ?? 1080;
            var cur = await Obs.Request("GetCurrentProgramScene");
            string scene = (string)cur["currentProgramSceneName"] ?? (string)cur["sceneName"];
            if (string.IsNullOrEmpty(scene)) { Reply(false, "OBS didn't say which scene is live."); return; }
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if ((await Obs.Request("GetInputList"))["inputs"] is JArray inputs) foreach (var i in inputs) taken.Add((string)i["inputName"] ?? "");
            // A link that follows the studio looks the same wherever it is, so the one that's already in OBS is used again
            // instead of putting a second copy on top of it.
            if (Follows(link))
            {
                var old = (await OverlaysInObs()).Where(o => o.link.AbsolutePath == link.AbsolutePath).ToList();
                if (old.Count == 1)
                {
                    if (old[0].link != link) await SetLink(old[0].name, link);
                    bool here; try { await Obs.Request("GetSceneItemId", new JObject { ["sceneName"] = scene, ["sourceName"] = old[0].name }); here = true; } catch (InvalidOperationException) { here = false; }
                    if (!here) await Obs.Request("CreateSceneItem", new JObject { ["sceneName"] = scene, ["sourceName"] = old[0].name, ["sceneItemEnabled"] = true });
                    Reply(true, here ? $"“{old[0].name}” was already in {scene}. It follows the studio now." : $"Added “{old[0].name}” to {scene} in OBS.");
                    return;
                }
            }
            string final = name; for (int n = 2; taken.Contains(final); n++) final = $"{name} {n}";
            await Obs.Request("CreateInput", new JObject
            {
                ["sceneName"] = scene, ["inputName"] = final, ["inputKind"] = "browser_source", ["sceneItemEnabled"] = true,
                ["inputSettings"] = new JObject { ["url"] = link.ToString(), ["width"] = w, ["height"] = h, ["reroute_audio"] = false, ["shutdown"] = false, ["restart_when_active"] = false }
            });
            Reply(true, $"Added “{final}” to {scene} in OBS.");
        }
        catch (Exception ex) { Reply(false, ex.Message); }
    }

    /// <summary>The address, when it's one of our overlays. Null for anything else.</summary>
    private static Uri OverlayLink(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https" && u.Host.EndsWith("steamvaluechecker.com", StringComparison.OrdinalIgnoreCase) ? u : null;

    private static bool Follows(Uri link) => link.Query.Contains("studio=1");

    private static Task SetLink(string source, Uri link) => Obs.Request("SetInputSettings", new JObject { ["inputName"] = source, ["inputSettings"] = new JObject { ["url"] = link.ToString() } });

    /// <summary>Every browser source in OBS that shows one of the Streamify overlays, in any scene.</summary>
    private static async Task<List<(string name, Uri link)>> OverlaysInObs()
    {
        var found = new List<(string, Uri)>();
        if ((await Obs.Request("GetInputList", new JObject { ["inputKind"] = "browser_source" }))["inputs"] is not JArray inputs) return found;
        foreach (var i in inputs)
        {
            string name = (string)i["inputName"];
            if (string.IsNullOrEmpty(name)) continue;
            var link = OverlayLink((string)(await Obs.Request("GetInputSettings", new JObject { ["inputName"] = name }))["inputSettings"]?["url"]);
            if (link != null && link.Query.Contains("streamify=")) found.Add((name, link));
        }
        return found;
    }

    /// <summary>
    /// Swaps the links of the overlays already in OBS for ones that follow the studio. Their place and size stay as they are.
    /// Two sources showing the same overlay with different looks are left alone, since they'd both end up with one look.
    /// </summary>
    private static async Task<string> RefreshLinks(JArray urls)
    {
        var fresh = (urls ?? new JArray()).Take(30).Select(u => OverlayLink((string)u)).Where(u => u != null && Follows(u)).GroupBy(u => u.AbsolutePath).ToDictionary(g => g.Key, g => g.First());
        int changed = 0, already = 0; var skipped = new List<string>();
        foreach (var page in (await OverlaysInObs()).Where(o => fresh.ContainsKey(o.link.AbsolutePath)).GroupBy(o => o.link.AbsolutePath))
        {
            var old = page.Where(o => o.link != fresh[page.Key]).ToList(); already += page.Count() - old.Count;
            if (old.Select(o => o.link.ToString()).Distinct().Count() > 1) { skipped.AddRange(old.Select(o => o.name)); continue; }
            foreach (var o in old) { await SetLink(o.name, fresh[page.Key]); changed++; }
        }
        string left = skipped.Count > 0 ? $" Left alone because they have different looks: {string.Join(", ", skipped)}." : "";
        if (changed > 0) return $"Updated {changed} {(changed == 1 ? "overlay" : "overlays")} in OBS. {(changed == 1 ? "It follows" : "They follow")} the studio now." + left;
        return (already > 0 ? "Your overlays in OBS already follow the studio." : skipped.Count > 0 ? "Nothing changed." : "There are no Streamify overlays in OBS yet.") + left;
    }

    /// <summary>The tab for the page that's showing gets the accent color.</summary>
    private void Highlight()
    {
        string on = TabFor(_lastPath);
        if (on != null) Util.Core.Session.Set("studio.path", on); // the tab only, the rest of the address can hold private ids
        foreach (Wpf.Ui.Controls.Button b in Sections.Children)
            b.Appearance = (string)b.Tag == on ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Transparent;
        FitTabs();
    }

    private double _tabsWide; // how much room the tabs take with all their names

    // On a narrow window only the open tab keeps its name, the rest are icons. Otherwise they stack up and push the page away.
    private void FitTabs()
    {
        if (Bar.ActualWidth <= 0) return;
        if (_tabsWide == 0) foreach (Wpf.Ui.Controls.Button b in Sections.Children) { b.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); _tabsWide += b.DesiredSize.Width; }
        bool tight = Bar.ActualWidth < _tabsWide + 310; string on = TabFor(_lastPath);
        foreach (Wpf.Ui.Controls.Button b in Sections.Children) { object name = !tight || (string)b.Tag == on ? b.ToolTip : null; if (b.Content != name) b.Content = name; }
        BtnOpenBrowser.Content = tight ? null : "Open in browser";
    }

    private void Go(string path)
    {
        _lastPath = path; Highlight();
        if (!_ready) return;
        Loading.Visibility = Visibility.Visible; LoadingText.Text = "Loading…";
        Web.CoreWebView2.Navigate(Site + path);
    }
}
