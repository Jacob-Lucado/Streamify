using Streamify.Util.Core;
using Streamify.Util.General;
using Streamify.Views.WPFUI.Pages;
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Streamify.Views.WPFUI;

/// <summary>Which places viewers can request from, next to the player that's picked on Home.</summary>
internal sealed class SourcesWindow : FluentWindow
{
    private readonly StackPanel _rows = new(); private readonly TextBlock _note = CountersPage.Text("", 12, dim: true);

    public SourcesWindow()
    {
        Title = "Requests from every source"; Width = 520; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.None; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        TextBlock text = CountersPage.Text("Viewers can send a Spotify, YouTube Music or SoundCloud link, whichever player you use. A song from somewhere else is a guest: your music pauses at the end of its song, the guest plays, and then your music carries on. Requests keep the order they came in.", 13, dim: true); text.Margin = new Thickness(0, 0, 0, 14);
        GuestSettings s = Guests.Current;
        Slider vol = new() { Minimum = 0, Maximum = 100, Value = s.Volume, Width = 220, IsMoveToPointEnabled = true }; AutomationProperties.SetName(vol, "Guest volume"); vol.ValueChanged += (_, e) => { if (Guests.On && Guests.OtherApp != null) { s.Volume = (int)e.NewValue; Guests.Save(); } else _ = Guests.SetVolumeAsync((int)e.NewValue); };
        TextBlock loud = CountersPage.Text("How loud guests from SoundCloud and videos are", 13); loud.Margin = new Thickness(0, 16, 0, 6);
        _note.Margin = new Thickness(0, 14, 0, 0);
        StackPanel body = new() { Margin = new Thickness(24, 6, 24, 22), Children = { text, _rows, loud, new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Children = { vol } }, _note } };
        HyperlinkButton guide = CountersPage.Guide("every-source"); guide.HorizontalAlignment = HorizontalAlignment.Left; guide.Margin = new Thickness(-8, 10, 0, 0); body.Children.Add(guide);
        Content = new StackPanel { Children = { new TitleBar { Title = Title, ShowMaximize = false, ShowMinimize = false }, body } }; ThemeHandler.ApplyTheme();
        Session.Set("sources.seen", "1");
        Loaded += (_, _) => { Guests.Changed += Later; Draw(); }; Closed += (_, _) => Guests.Changed -= Later;
    }
    private void Later() => Dispatcher.BeginInvoke(Draw);

    private void Draw()
    {
        GuestSettings s = Guests.Current; _rows.Children.Clear();
        void Row(string name, Enums.RequestPlayerType t, bool on, Action<bool> set, string about)
        {
            bool home = Guests.Home == t, linked = t != Enums.RequestPlayerType.Spotify || Guests.SpotifyLinked;
            ToggleSwitch w = new() { Content = name, IsChecked = home || on && linked, IsEnabled = !home && linked }; w.Click += (_, _) => { set(w.IsChecked == true); if (w.IsChecked == true) s.On = true; Guests.Save(); };
            TextBlock d = CountersPage.Text(home ? "This is your own player, so these go straight to it." : !linked ? "Link Spotify in Settings first. Playing requests needs Spotify Premium." : about, 12, dim: true); d.Margin = new Thickness(0, 2, 0, 12);
            _rows.Children.Add(w); _rows.Children.Add(d);
        }
        Row("YouTube Music", Enums.RequestPlayerType.YouTube, s.On && s.YouTube, v => { s.YouTube = v; if (v) _ = Link(); }, Guests.PearReady ? "Plays in Pear Desktop, which is open and linked. YouTube links play as songs there." : Guests.PearLinked ? "Plays in Pear Desktop. Open it, and guests can come in." : "Plays in Pear Desktop. Open it with the API Server plugin on, then switch this off and on to link it.");
        Row("SoundCloud", Enums.RequestPlayerType.SoundCloud, s.On && s.SoundCloud, v => s.SoundCloud = v, "Plays out of sight inside Streamify.");
        Row("Spotify", Enums.RequestPlayerType.Spotify, s.On && s.Spotify, v => s.Spotify = v, "Plays in your Spotify app, so keep it open. Needs Premium.");
        _note.Text = NoPause ? "The browser companion can't be paused, so guests can't play with it. Pick another player on Home." : Guests.Problem; _note.Visibility = _note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private async System.Threading.Tasks.Task Link() { string no = await Guests.LinkPearAsync(); Draw(); if (no != null) { _note.Text = no; _note.Visibility = Visibility.Visible; } }
    private static bool NoPause => Util.Configuration.Settings.Player == Enums.PlayerType.BrowserCompanion;
}
