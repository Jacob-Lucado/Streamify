using Streamify.Models.Spotify;
using Streamify.Util.Configuration;
using Streamify.Util.Core;
using Streamify.Util.General;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Streamify.Views.WPFUI
{
    /// <summary>Music that gets out of the way when the streamer talks, pop-ups for songs and requests, fades and the stop timer.</summary>
    public partial class MusicToolsWindow
    {
        private sealed record MicItem(string Id, string Name);
        private static MusicToolsWindow _open;
        private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(50) };
        private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(400) };
        private bool _filling = true;

        public static void Open()
        {
            if (_open != null) { _open.Activate(); return; }
            _open = new MusicToolsWindow { Owner = Application.Current.MainWindow };
            _open.Show(); Session.WindowOpened("tools", true);
        }

        public MusicToolsWindow()
        {
            InitializeComponent();
            ThemeHandler.ApplyTheme();
            MusicToolsSettings s = MusicTools.Current;
            TglDuck.IsChecked = s.Duck; SlThreshold.Value = s.Threshold; SlDuck.Value = s.DuckTo; SlHold.Value = s.HoldMs;
            TglSongs.IsChecked = s.PopSongs; TglRequests.IsChecked = s.PopRequests;
            Pick(CbCorner, s.PopCorner); Pick(CbSeconds, s.PopSeconds.ToString());
            var mics = MusicTools.Mic.Devices().Select(d => new MicItem(d.Id, d.Name)).ToList();
            CbMic.ItemsSource = mics; CbMic.SelectedItem = mics.FirstOrDefault(m => m.Id == s.Mic) ?? mics[0];
            _filling = false;
            Labels();
            MaxHeight = SystemParameters.WorkArea.Height - 16;
            PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
            SizeChanged += (_, _) => { if (Top < SystemParameters.WorkArea.Top && Owner?.WindowState == WindowState.Maximized) Top = SystemParameters.WorkArea.Top + 8; };
            _tick.Tick += (_, _) => Paint();
            _save.Tick += (_, _) => { _save.Stop(); MusicTools.Save(); };
            Loaded += (_, _) => { MusicTools.Mic.Preview(true); Paint(); _tick.Start(); };
            Closed += (_, _) => { _open = null; Session.WindowOpened("tools", false); _tick.Stop(); if (_save.IsEnabled) { _save.Stop(); MusicTools.Save(); } MusicTools.Mic.Preview(false); };
        }

        private static void Pick(ComboBox box, string tag) => box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == tag) ?? box.Items[1];
        private static string Tag(ComboBox box) => (string)((box.SelectedItem as ComboBoxItem)?.Tag ?? "");

        private void Labels()
        {
            TxtDuck.Text = $"{(int)SlDuck.Value}%"; TxtHold.Text = $"{SlHold.Value / 1000:0.0} s";
        }

        private void Paint()
        {
            double w = Meter.ActualWidth; int level = MusicTools.Mic.Level;
            MeterFill.Width = w * level / 100; MeterMark.Margin = new Thickness(Math.Max(0, w * SlThreshold.Value / 100 - 1), -3, 0, -3);
            bool loud = level >= SlThreshold.Value;
            MeterFill.SetResourceReference(Border.BackgroundProperty, loud ? "AccentFillColorDefaultBrush" : "TextFillColorTertiaryBrush");
            TxtTalking.Text = MusicTools.Mic.Talking ? "Talking" : "";
            string note = MusicTools.Mic.Error;
            if (note.Length == 0 && Settings.Player == Enums.PlayerType.WindowsPlayback) note = "Your music comes from an app Windows is playing. If that's a browser, everything in that browser gets quieter.";
            if (TxtMicNote.Text != note) { TxtMicNote.Text = note; TxtMicNote.Visibility = note.Length == 0 ? Visibility.Collapsed : Visibility.Visible; }
            string stop = MusicTools.StopStatus;
            BtnCancel.Visibility = stop.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            stop = stop.Length > 0 ? stop : "Fade the music out for a break, or have it stop by itself later. It always fades instead of cutting off.";
            if (TxtStop.Text != stop) TxtStop.Text = stop;
            string fade = PlayerControls.LooksPlaying ? "Fade out" : "Fade in";
            if (!Equals(BtnFade.Content, fade)) BtnFade.Content = fade;
        }

        private void Store()
        {
            if (_filling) return;
            MusicToolsSettings s = MusicTools.Current;
            s.Duck = TglDuck.IsChecked == true; s.Threshold = (int)SlThreshold.Value; s.DuckTo = (int)SlDuck.Value; s.HoldMs = (int)SlHold.Value;
            Mics.Pick((CbMic.SelectedItem as MicItem)?.Id, (CbMic.SelectedItem as MicItem)?.Name);
            s.PopSongs = TglSongs.IsChecked == true; s.PopRequests = TglRequests.IsChecked == true; s.PopCorner = Tag(CbCorner);
            if (int.TryParse(Tag(CbSeconds), out int sec)) s.PopSeconds = sec;
            Labels();
            _save.Stop(); _save.Start();
        }

        private void Change(object sender, RoutedEventArgs e) => Store();
        private void Slide(object sender, RoutedPropertyChangedEventArgs<double> e) => Store();
        private void Mic_Changed(object sender, SelectionChangedEventArgs e) => Store();
        private void Pop_Changed(object sender, SelectionChangedEventArgs e) => Store();

        private void TryPop_Click(object sender, RoutedEventArgs e)
        {
            TrackInfo s = GlobalObjects.CurrentSong;
            bool on = !string.IsNullOrWhiteSpace(s?.Title);
            PopUpWindow.Show("Now playing", on ? s.Title : "Your song's name", on ? s.Artists ?? "" : "and who made it", on ? s.Albums?.FirstOrDefault()?.Url : null);
        }

        private void Fade_Click(object sender, RoutedEventArgs e) => _ = MusicTools.FadeAsync();
        private void AfterSong_Click(object sender, RoutedEventArgs e) => MusicTools.StopAfterSong();
        private void StopIn_Click(object sender, RoutedEventArgs e) { if (sender is FrameworkElement { Tag: string m }) MusicTools.StopIn(int.Parse(m)); }
        private void Cancel_Click(object sender, RoutedEventArgs e) => MusicTools.CancelStop();
    }
}
