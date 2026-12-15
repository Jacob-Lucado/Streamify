using Microsoft.Web.WebView2.Core;
using Newtonsoft.Json;
using Streamify.Util.General;
using Streamify.Util.SoundCloud;
using Streamify.Models;
using System;
using System.IO;
using System.Linq;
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
        private bool _seeking;
        private readonly System.Windows.Threading.DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(500) };
        private static readonly int[] FadeChoices = [0, 2, 4, 6, 8, 12];

        /// <summary>One row of the Up next list.</summary>
        private sealed record QueueRow(int Position, string Title, string Subtitle, RequestObject Request);

        public Window_SoundCloudPlayer()
        {
            InitializeComponent();
            WindowBackdropType = ThemeHandler.ParseBackdrop(Util.Configuration.Settings.WindowBackdrop);
            SoundCloudPlayer.QueueChanged += RefreshQueue;
            GlobalObjects.ReqList.CollectionChanged += ReqListChanged;
            _tick.Tick += (_, _) => RefreshProgress();
            Closed += (_, _) =>
            {
                _tick.Stop();
                SoundCloudPlayer.QueueChanged -= RefreshQueue;
                GlobalObjects.ReqList.CollectionChanged -= ReqListChanged;
            };
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            TbUrl.Text = SoundCloudPlayer.BaseLink;
            RefreshPlaylists();
            _settingVolume = true;
            SlVolume.Value = SoundCloudPlayer.Volume;
            CbFade.ItemsSource = FadeChoices.Select(n => n == 0 ? "Off" : $"{n} seconds").ToList();
            CbFade.SelectedIndex = Math.Max(0, Array.IndexOf(FadeChoices, SoundCloudPlayer.CrossfadeSeconds));
            _settingVolume = false;
            RefreshQueue();
            _tick.Start();

            try
            {
                string root = Path.Combine(AppPaths.GetDataDirectory(), "soundcloud-player");
                Directory.CreateDirectory(root);
                File.WriteAllText(Path.Combine(root, "index.html"), SoundCloudPage.Html);

                // This window usually sits minimized. Without these flags Edge slows down background pages, which can hold up the
                // "song finished" signal and stall the queue.
                CoreWebView2EnvironmentOptions options = new("--autoplay-policy=no-user-gesture-required --disable-background-timer-throttling " +
                                                             "--disable-renderer-backgrounding --disable-backgrounding-occluded-windows");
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
                    SoundCloudPlayer.OnPageReady();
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

        private static string Mmss(int ms) { int s = Math.Max(0, ms / 1000); return $"{s / 60}:{s % 60:00}"; }

        /// <summary>Keeps the seek bar and times in step with the song.</summary>
        private void RefreshProgress()
        {
            SoundCloudSound s = SoundCloudPlayer.Current;
            int dur = s?.DurationMs ?? 0, pos = Math.Min(SoundCloudPlayer.PositionMs, dur > 0 ? dur : int.MaxValue);
            TbDur.Text = Mmss(dur);
            if (_seeking) return;
            TbPos.Text = Mmss(pos);
            SlSeek.Maximum = Math.Max(1, dur);
            SlSeek.Value = Math.Max(0, pos);
            SlSeek.IsEnabled = dur > 0;
        }

        private void SlSeek_PreviewMouseDown(object sender, MouseButtonEventArgs e) => _seeking = true;

        private void SlSeek_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            _seeking = false;
            SoundCloudPlayer.Seek((int)SlSeek.Value);
        }

        private void BtnPrev_Click(object sender, RoutedEventArgs e) => SoundCloudPlayer.Previous();

        private void BtnShuffle_Click(object sender, RoutedEventArgs e) => SoundCloudPlayer.SetShuffle(!SoundCloudPlayer.Shuffle);

        private void CbFade_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (_settingVolume || CbFade.SelectedIndex < 0) return;
            SoundCloudPlayer.SetCrossfade(FadeChoices[CbFade.SelectedIndex]);
        }

        private void ReqListChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
            => Dispatcher.BeginInvoke(RefreshQueue);

        /// <summary>Redraws Up next and the play/pause button.</summary>
        private void RefreshQueue()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(RefreshQueue); return; }
            var waiting = SoundCloudPlayer.Waiting();
            IcQueue.ItemsSource = waiting.Select((r, i) => new QueueRow(i + 1, string.IsNullOrWhiteSpace(r.Title) ? r.Trackid : r.Title,
                string.Join(" · ", new[] { r.Artist, string.IsNullOrWhiteSpace(r.Requester) ? null : "requested by " + r.Requester }.Where(x => !string.IsNullOrWhiteSpace(x))), r)).ToList();
            TbQueueEmpty.Visibility = waiting.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            TbQueueCount.Text = waiting.Count == 0 ? "" : waiting.Count == 1 ? "1 song" : $"{waiting.Count} songs";

            RequestObject onAir = SoundCloudPlayer.PlayingRequest;
            TbNowRequest.Visibility = onAir == null ? Visibility.Collapsed : Visibility.Visible;
            TbNowRequest.Text = onAir == null ? "" : $"Playing now: {onAir.Title}" + (string.IsNullOrWhiteSpace(onAir.Requester) ? "" : $", requested by {onAir.Requester}");
            IcPlayPause.Symbol = SoundCloudPlayer.IsPlaying ? SymbolRegular.Pause24 : SymbolRegular.Play24;
            IcShuffle.Symbol = SoundCloudPlayer.Shuffle ? SymbolRegular.ArrowShuffle24 : SymbolRegular.ArrowShuffleOff24;
            BtnShuffle.Appearance = SoundCloudPlayer.Shuffle ? ControlAppearance.Primary : ControlAppearance.Secondary;
        }

        private async void BtnAdd_Click(object sender, RoutedEventArgs e)
        {
            BtnAdd.IsEnabled = false;
            try
            {
                string problem = await SoundCloudPlayer.AddToQueueAsync(TbUrl.Text);
                if (problem != null) { TbHint.Text = problem; return; }
                TbHint.Text = "Added to the queue.";
                TbUrl.Text = "";
            }
            catch (Exception ex)
            {
                Logger.Error(LogSource.Songrequest, "Couldn't add a SoundCloud track to the queue.", ex);
                TbHint.Text = "That couldn't be added. Check the log for details.";
            }
            finally { BtnAdd.IsEnabled = true; }
        }

        private async void BtnRemove_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is RequestObject r) await SoundCloudPlayer.RemoveAsync(r);
        }

        private void BtnPlayPause_Click(object sender, RoutedEventArgs e)
        {
            if (SoundCloudPlayer.IsPlaying) SoundCloudPlayer.Pause(); else SoundCloudPlayer.Play();
        }

        private async void BtnSkip_Click(object sender, RoutedEventArgs e) => await SoundCloudPlayer.SkipAsync();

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

        /// <summary>Plays what's in the box. A profile (or just a name) plays that account's likes.</summary>
        private async void PlayTypedUrl()
        {
            string problem = await SoundCloudPlayer.PlayLinkAsync(TbUrl.Text);
            TbHint.Text = problem ?? "Playing. This is your music between requests now.";
        }

        /// <summary>Saves what's in the box (a playlist, or a profile's likes) to My playlists.</summary>
        private async void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            BtnSave.IsEnabled = false;
            try
            {
                (SavedPlaylist list, string problem) = await SoundCloudPlayer.SavePlaylistAsync(TbUrl.Text);
                if (list == null) { TbHint.Text = problem; return; }
                RefreshPlaylists(list);
                TbHint.Text = $"Saved \"{list.Name}\" to My playlists.";
            }
            finally { BtnSave.IsEnabled = true; }
        }

        private void RefreshPlaylists(SavedPlaylist select = null)
        {
            var lists = SoundCloudPlayer.Playlists.ToList();
            CbPlaylists.ItemsSource = lists;
            CbPlaylists.SelectedItem = select != null ? lists.FirstOrDefault(p => p.Url == select.Url)
                : lists.FirstOrDefault(p => p.Url == SoundCloudPlayer.BaseUrl) ?? lists.FirstOrDefault();
        }

        private void BtnPlaySaved_Click(object sender, RoutedEventArgs e)
        {
            if (CbPlaylists.SelectedItem is not SavedPlaylist list) { TbHint.Text = "Save a playlist first: paste one (or a profile for its likes) and press Save."; return; }
            SoundCloudPlayer.PlayBase(list.Url, list.Link);
            TbUrl.Text = list.Link;
            TbHint.Text = $"Playing \"{list.Name}\".";
        }

        private void BtnRemoveSaved_Click(object sender, RoutedEventArgs e)
        {
            if (CbPlaylists.SelectedItem is not SavedPlaylist list) return;
            SoundCloudPlayer.RemovePlaylist(list);
            RefreshPlaylists();
        }

        private void SlVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_settingVolume) return;
            SoundCloudPlayer.SetVolume((int)Math.Round(e.NewValue));
        }
    }
}
