using Newtonsoft.Json;
using Streamify.Models;
using Streamify.Models.Spotify;
using Streamify.Util.Core;
using Streamify.Util.General;
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using MenuItem = System.Windows.Controls.MenuItem;

namespace Streamify.Views.WPFUI
{
    /// <summary>
    /// A small always-on-top player: cover, song, progress, the buttons and (if wanted) the line being sung. Drag it anywhere;
    /// it remembers where it was. Kept in miniplayer.json.
    /// </summary>
    public partial class MiniPlayerWindow
    {
        private sealed class Look
        {
            public double? X { get; set; }
            public double? Y { get; set; }
            public double Size { get; set; } = 1;
            public double Opacity { get; set; } = 1;
            public bool Lyrics { get; set; }
            public bool OnTop { get; set; } = true;
            /// <summary>It was open when Streamify closed, so it opens again next time.</summary>
            public bool Open { get; set; }
        }

        private static MiniPlayerWindow _current;
        private static Look _look;
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "miniplayer.json");
        private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(200) };
        private string _cover, _asker;

        private static Look Saved
        {
            get
            {
                if (_look != null) return _look;
                try { _look = File.Exists(FilePath) ? JsonConvert.DeserializeObject<Look>(File.ReadAllText(FilePath)) : null; }
                catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read miniplayer.json: {ex.Message}"); }
                return _look ??= new Look();
            }
        }

        private static void Save()
        {
            try { File.WriteAllText(FilePath, JsonConvert.SerializeObject(Saved, Formatting.Indented)); }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save miniplayer.json: {ex.Message}"); }
        }

        public static void Toggle()
        {
            if (_current != null) { Saved.Open = false; Save(); _current.Close(); return; }
            _current = new MiniPlayerWindow(); Saved.Open = true; Save();
            _current.Show();
        }

        /// <summary>Opens it at startup if it was open last time.</summary>
        public static void Restore() { if (Saved.Open && _current == null) Toggle(); }

        /// <summary>Streamify is closing: it goes too, and comes back next time.</summary>
        public static void CloseWithApp() => _current?.Close();

        public MiniPlayerWindow()
        {
            InitializeComponent(); ThemeHandler.Dress(this);
            ApplyLook();
            _tick.Tick += (_, _) => Refresh();
            Loaded += (_, _) => { Place(); Refresh(); _tick.Start(); };
            SizeChanged += (_, _) => Settle();
            Closed += (_, _) => { _tick.Stop(); if (ReferenceEquals(_current, this)) _current = null; };
        }

        private void ApplyLook()
        {
            Look l = Saved;
            Zoom.ScaleX = Zoom.ScaleY = Math.Clamp(l.Size, 0.7, 1.8); Opacity = Math.Clamp(l.Opacity, 0.3, 1); Topmost = l.OnTop;
            LyricBar.Visibility = l.Lyrics ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Place()
        {
            if (Saved.X is double x && Saved.Y is double y) { Left = x; Top = y; }
            else { Left = SystemParameters.WorkArea.Right - ActualWidth - 8; Top = SystemParameters.WorkArea.Bottom - ActualHeight - 8; }
            KeepOnScreen();
        }

        // It gets taller for lyrics and requests. Near the bottom of the screen it grows upward, and goes back to its spot after.
        private void Settle()
        {
            if (!IsLoaded) return;
            Rect area = SystemParameters.WorkArea;
            double y = Saved.Y ?? area.Bottom - ActualHeight - 8, middle = Left + ActualWidth / 2;
            if (middle >= area.Left && middle <= area.Right && y < area.Bottom) y = Math.Min(y, Math.Max(area.Top, area.Bottom - ActualHeight));
            Top = y;
            KeepOnScreen();
        }

        // a monitor that's been unplugged shouldn't take the player with it
        private void KeepOnScreen()
        {
            if (!IsLoaded || ActualWidth < 1) return;
            double l = SystemParameters.VirtualScreenLeft, t = SystemParameters.VirtualScreenTop;
            Left = Math.Clamp(Left, l, Math.Max(l, l + SystemParameters.VirtualScreenWidth - ActualWidth));
            Top = Math.Clamp(Top, t, Math.Max(t, t + SystemParameters.VirtualScreenHeight - ActualHeight));
        }

        private void Refresh()
        {
            TrackInfo s = GlobalObjects.CurrentSong;
            bool on = !string.IsNullOrWhiteSpace(s?.Title);
            TxtTitle.Text = on ? s.Title : "Nothing playing";
            RequestObject req = on ? GlobalObjects.ReqList.FirstOrDefault(r => r.Trackid == s.SongId) : null;
            TxtArtist.Text = !on ? "" : string.IsNullOrWhiteSpace(req?.Requester) ? s.Artists ?? "" : $"{s.Artists} · for {req.Requester}";
            IcPlay.Symbol = PlayerControls.LooksPlaying ? SymbolRegular.Pause24 : SymbolRegular.Play24;
            Pages.OverviewPage.PaintHeart(IcHeart);
            int total = on ? s.DurationTotal : 0;
            Fill.Width = total > 0 ? Math.Clamp((double)LyricsService.PositionMs() / total, 0, 1) * ((FrameworkElement)Fill.Parent).ActualWidth : 0;
            RequestObject next = GlobalObjects.QueueTracks?.FirstOrDefault(t => t != null && t.Played != -1 && t.Trackid != s?.SongId);
            TxtNext.Text = next == null || string.IsNullOrWhiteSpace(next.Title) ? "" : $"Next: {next.Title}";
            string cover = on ? s.Albums?.FirstOrDefault()?.Url : null;
            if (cover != _cover)
            {
                _cover = cover;
                try { Cover.ImageSource = string.IsNullOrEmpty(cover) ? null : new BitmapImage(new Uri(cover)); } catch { Cover.ImageSource = null; }
            }
            WaitingRequest ask = Approvals.Waiting.FirstOrDefault();
            AskBar.Visibility = ask == null ? Visibility.Collapsed : Visibility.Visible;
            if (ask != null) { TxtAsk.Text = ask.Title; TxtAskBy.Text = Approvals.Waiting.Count > 1 ? $"{ask.By}, {Approvals.Waiting.Count - 1} more waiting" : ask.By; }
            bool crowd = ask != null && AppThemes.Layout is "mix" or "front"; ImgAsker.Visibility = crowd ? Visibility.Visible : Visibility.Collapsed; PnlAsk.Margin = new Thickness(crowd ? 56 : 0, 0, 0, 0);
            if (crowd && _asker != ask?.Requester) { _asker = ask?.Requester; ImgAsker.Source = Looks.LookKit.Pic($"{Looks.LookKit.Art}{Looks.LookKit.Face(_asker)}.png", 160); }
            if (Saved.Lyrics) { (_, string now, _, string note) = LyricsService.Current(); TxtLyric.Text = note ?? now; }
        }

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2) { if (Application.Current.MainWindow is ShellWindow shell) shell.BringBack(); return; }
            try { DragMove(); } catch (InvalidOperationException) { return; } // the button was already up
            KeepOnScreen(); Saved.X = Left; Saved.Y = Top; Save();
        }

        private void PlayPause_Click(object sender, RoutedEventArgs e) => _ = PlayerControls.PlayPauseAsync();
        private void Skip_Click(object sender, RoutedEventArgs e) => _ = PlayerControls.SkipAsync();
        private void Previous_Click(object sender, RoutedEventArgs e) => _ = PlayerControls.PreviousAsync();
        private void Favorite_Click(object sender, RoutedEventArgs e) { Favorites.ToggleCurrent(); Pages.OverviewPage.PaintHeart(IcHeart); }
        private void Yes_Click(object sender, RoutedEventArgs e) => _ = Approvals.ApproveAsync(Approvals.Waiting.FirstOrDefault());
        private void No_Click(object sender, RoutedEventArgs e) => _ = Approvals.DeclineAsync(Approvals.Waiting.FirstOrDefault());
        private void Close_Click(object sender, RoutedEventArgs e) => Toggle();

        private void Menu_Click(object sender, RoutedEventArgs e)
        {
            ContextMenu menu = new() { PlacementTarget = (UIElement)sender };
            void Add(ItemsControl to, string text, bool check, Action change)
            {
                MenuItem i = new() { Header = text, IsCheckable = true, IsChecked = check };
                i.Click += (_, _) => { change(); Save(); ApplyLook(); };
                to.Items.Add(i);
            }
            Add(menu, "Show lyrics", Saved.Lyrics, () => Saved.Lyrics = !Saved.Lyrics);
            Add(menu, "Always on top", Saved.OnTop, () => Saved.OnTop = !Saved.OnTop);
            MenuItem size = new() { Header = "Size" }, see = new() { Header = "See-through" };
            foreach ((string n, double v) in new[] { ("Small", 0.8), ("Normal", 1.0), ("Big", 1.25), ("Huge", 1.6) }) Add(size, n, Math.Abs(Saved.Size - v) < 0.01, () => Saved.Size = v);
            foreach ((string n, double v) in new[] { ("Solid", 1.0), ("A little", 0.85), ("Half", 0.6), ("A lot", 0.4) }) Add(see, n, Math.Abs(Saved.Opacity - v) < 0.01, () => Saved.Opacity = v);
            menu.Items.Add(size); menu.Items.Add(see);
            menu.Items.Add(new Separator());
            MenuItem open = new() { Header = "Open Streamify" }; open.Click += (_, _) => (Application.Current.MainWindow as ShellWindow)?.BringBack(); menu.Items.Add(open);
            menu.IsOpen = true;
        }
    }
}
