using Microsoft.Web.WebView2.Core;
using Newtonsoft.Json;
using Streamify.Util.General;
using Streamify.Util.SoundCloud;
using System;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Wpf.Ui.Controls;

namespace Streamify.Views
{
    /// <summary>
    /// Hosts SoundCloud's official embedded player (w.soundcloud.com) in WebView2. The page is served from a local virtual
    /// address (https://soundcloud-player.streamify/) because the widget API needs a real origin to talk to its parent.
    /// It gets its own WebView2 profile so autoplay can be allowed here without touching other WebView2 windows.
    /// </summary>
    public partial class Window_SoundCloudPlayer : FluentWindow
    {
        private const string Host = "soundcloud-player.streamify";
        private bool _ready;
        private bool _settingVolume;

        public Window_SoundCloudPlayer()
        {
            InitializeComponent();
            WindowBackdropType = ThemeHandler.ParseBackdrop(Util.Configuration.Settings.WindowBackdrop);
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            TbUrl.Text = SoundCloudPlayer.BaseUrl;
            _settingVolume = true;
            SlVolume.Value = SoundCloudPlayer.Volume;
            _settingVolume = false;

            try
            {
                string root = Path.Combine(AppPaths.GetDataDirectory(), "soundcloud-player");
                Directory.CreateDirectory(root);
                File.WriteAllText(Path.Combine(root, "index.html"), SoundCloudPage.Html);

                CoreWebView2EnvironmentOptions options = new("--autoplay-policy=no-user-gesture-required");
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(
                    null, Path.Combine(AppPaths.GetDataDirectory(), "Streamify.SoundCloud.WebView2"), options);
                await Web.EnsureCoreWebView2Async(env);
                Web.CoreWebView2.SetVirtualHostNameToFolderMapping(Host, root, CoreWebView2HostResourceAccessKind.DenyCors);
                Web.CoreWebView2.Settings.AreDevToolsEnabled = false;
                Web.CoreWebView2.Settings.IsStatusBarEnabled = false;
                Web.CoreWebView2.WebMessageReceived += (_, args) => SoundCloudPlayer.OnMessage(args.WebMessageAsJson);
                // Links inside the player (artist pages, "listen on SoundCloud") open in the browser, not in this window
                Web.CoreWebView2.NewWindowRequested += (_, args) => { args.Handled = true; ShellHelper.OpenUrl(args.Uri); };
                Web.CoreWebView2.NavigationCompleted += (_, _) =>
                {
                    _ready = true;
                    if (!string.IsNullOrEmpty(SoundCloudPlayer.BaseUrl))
                        Load(SoundCloudPlayer.BaseUrl, autoPlay: false, skipTo: 0);
                };
                Web.CoreWebView2.Navigate($"https://{Host}/index.html");
            }
            catch (WebView2RuntimeNotFoundException)
            {
                ShowError("SoundCloud needs the Microsoft Edge WebView2 Runtime. Install it from microsoft.com/edge/webview2, then open this window again.");
            }
            catch (Exception ex)
            {
                Logger.Error(LogSource.Core, "SoundCloud player failed to start.", ex);
                ShowError("The SoundCloud player couldn't start. Check the log for details.");
            }
        }

        private void ShowError(string text)
        {
            TbError.Text = text;
            TbError.Visibility = Visibility.Visible;
            Web.Visibility = Visibility.Collapsed;
        }

        /// <summary>Loads a SoundCloud address into the player. skipTo picks a song within a playlist.</summary>
        public void Load(string url, bool autoPlay, int skipTo)
        {
            if (!_ready) return;
            Run($"window.scLoad({JsonConvert.ToString(url)}, {(autoPlay ? "true" : "false")}, {Math.Max(0, skipTo)})");
        }

        public async void Run(string script)
        {
            if (!_ready || Web.CoreWebView2 == null) return;
            try { await Web.CoreWebView2.ExecuteScriptAsync(script); }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"SoundCloud player script failed: {ex.Message}"); }
        }

        private void BtnPlay_Click(object sender, RoutedEventArgs e) => PlayTypedUrl();

        private void TbUrl_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) PlayTypedUrl();
        }

        private void PlayTypedUrl()
        {
            string url = TbUrl.Text?.Trim() ?? "";
            if (!SoundCloudPlayer.IsSoundCloudUrl(url))
            {
                TbHint.Text = "That isn't a SoundCloud link. Copy the address of a playlist, your likes (soundcloud.com/you/likes) or a track.";
                return;
            }
            SoundCloudPlayer.PlayBase(url);
        }

        private void SlVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_settingVolume) return;
            SoundCloudPlayer.SetVolume((int)Math.Round(e.NewValue));
        }
    }
}
