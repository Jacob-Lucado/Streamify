using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Streamify.Util.General;
using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

namespace Streamify.Util.Core
{
    /// <summary>
    /// The window guests play in. YouTube wants its player to be seen, so it's a small window in the corner while a video plays.
    /// The rest of the time it waits off the edge of the screen, because Edge slows down pages that are hidden.
    /// </summary>
    internal sealed class GuestWindow : Window
    {
        private const string Host = "guest-player.streamify";
        private readonly WebView2 _web = new(); private bool _ready, _gone, _shown, _moving;
        private readonly System.Collections.Generic.Queue<string> _wait = new();

        public GuestWindow()
        {
            Title = "Streamify guest player"; Width = 400; Height = 262; WindowStartupLocation = WindowStartupLocation.Manual; Left = Top = -20000; WindowStyle = WindowStyle.ToolWindow; ShowInTaskbar = false; ShowActivated = false; Content = _web;
            Background = System.Windows.Media.Brushes.Black; Loaded += async (_, _) => await Open();
            LocationChanged += (_, _) => { if (_shown && !_moving && WindowState == WindowState.Normal) Session.Set("guest.at", string.Create(CultureInfo.InvariantCulture, $"{Left:0}|{Top:0}")); };
        }

        private async Task Open()
        {
            try
            {
                string root = Path.Combine(AppPaths.GetDataDirectory(), "guest-player"); Directory.CreateDirectory(root); File.WriteAllText(Path.Combine(root, "index.html"), GuestPage.Html);
                // without the last one Windows would list this as another music app, next to the streamer's own player
                CoreWebView2EnvironmentOptions o = new("--autoplay-policy=no-user-gesture-required --disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows --disable-features=HardwareMediaKeyHandling");
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(root, "browser"), o);
                await _web.EnsureCoreWebView2Async(env); CoreWebView2 w = _web.CoreWebView2;
                w.SetVirtualHostNameToFolderMapping(Host, root, CoreWebView2HostResourceAccessKind.DenyCors);
                w.Settings.AreDevToolsEnabled = false; w.Settings.IsStatusBarEnabled = false;
                w.NewWindowRequested += (_, a) => { a.Handled = true; ShellHelper.OpenUrl(a.Uri); };
                w.NavigationStarting += (_, a) => { if (!a.Uri.StartsWith($"https://{Host}/", StringComparison.OrdinalIgnoreCase)) a.Cancel = true; };
                w.ProcessFailed += (_, _) => Dispatcher.BeginInvoke(() => Guests.OnBroken());
                w.WebMessageReceived += (_, a) => { if (a.WebMessageAsJson.Contains("\"type\":\"page\"")) { _ready = true; while (_wait.TryDequeue(out string s)) Run(s); } else Guests.OnMessage(a.WebMessageAsJson); };
                w.Navigate($"https://{Host}/index.html");
            }
            catch (WebView2RuntimeNotFoundException) { Guests.OnBroken("Guest songs need Microsoft's WebView2. Get it from microsoft.com/edge/webview2, then restart Streamify."); }
            catch (Exception ex) { Logger.Error(LogSource.Core, "The guest player couldn't start.", ex); Guests.OnBroken(); }
        }

        public async void Run(string script)
        {
            if (_gone) return; if (!_ready) { _wait.Enqueue(script); return; }
            try { await _web.CoreWebView2.ExecuteScriptAsync(script); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Guest player: {ex.Message}"); }
        }

        /// <summary>In the corner where the streamer left it, or out of sight.</summary>
        public void Place(bool seen, string title = "")
        {
            _moving = true; _shown = seen; Title = seen ? title : "Streamify guest player";
            if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
            if (!seen) { Left = Top = -20000; _moving = false; return; }
            Rect all = new(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight), desk = SystemParameters.WorkArea;
            string[] at = Session.Get("guest.at").Split('|');
            bool ok = at.Length == 2 & double.TryParse(at[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x) & double.TryParse(at.Length > 1 ? at[1] : "", NumberStyles.Float, CultureInfo.InvariantCulture, out double y) && all.Contains(new Point(x + 60, y + 20));
            Left = ok ? x : desk.Right - Width - 16; Top = ok ? y : desk.Bottom - Height - 16; _moving = false;
        }

        // the X skips the song, and the player stays around for the next one
        protected override void OnClosing(CancelEventArgs e) { if (!_gone) { e.Cancel = true; _ = Guests.SkipAsync(); } base.OnClosing(e); }
        public void Shut() { _gone = true; try { _web.Dispose(); } catch { } Close(); }
    }
}
