using Streamify.Util.Core;
using Streamify.Util.General;
using Streamify.Views.WPFUI.Pages;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace Streamify.Views.WPFUI;

/// <summary>One search over the streamer's own music, YouTube Music and Spotify. Their own songs show while they type.</summary>
internal sealed class FindSongWindow : FluentWindow
{
    private static FindSongWindow _open;
    private readonly TextBox _box = new() { PlaceholderText = "Type a song or an artist", Icon = new SymbolIcon(SymbolRegular.Search24) };
    private readonly StackPanel _list = new(); private readonly TextBlock _note = CountersPage.Text("", 12, dim: true);
    private readonly DispatcherTimer _wait = new() { Interval = TimeSpan.FromMilliseconds(250) }; private int _turn, _still; private string _asked = "";

    public static void Open(string text = "")
    {
        if (_open == null) { _open = new FindSongWindow { Owner = Application.Current.MainWindow }; _open.Show(); } else _open.Activate();
        if (text.Length > 0) { _open._box.Text = text; _open._box.CaretIndex = text.Length; }
        _open._box.Focus();
    }

    private FindSongWindow()
    {
        Title = "Find a song"; Width = 600; Height = 620; MinWidth = 440; MinHeight = 360; ShowInTaskbar = false; ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.None; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        AutomationProperties.SetName(_box, "Find a song box"); _note.Margin = new Thickness(2, 8, 0, 8);
        TitleBar bar = new() { Title = Title, ShowMaximize = false, ShowMinimize = false }; StackPanel top = new() { Margin = new Thickness(24, 10, 24, 0), Children = { _box, _note } };
        DockPanel.SetDock(bar, Dock.Top); DockPanel.SetDock(top, Dock.Top);
        ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(24, 0, 24, 18), Content = _list };
        Content = new DockPanel { Children = { bar, top, scroll } }; ThemeHandler.ApplyTheme();
        _box.TextChanged += (_, _) => { _still = 0; _wait.Stop(); _wait.Start(); };
        _box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { _wait.Stop(); _ = LookAsync(online: true); } };
        _wait.Tick += (_, _) => { if (_still++ == 0) _ = LookAsync(online: false); else if (_still > 3) { _wait.Stop(); if (_box.Text.Trim().Length >= 3) _ = LookAsync(online: true); } }; // the web only once they've stopped typing
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => { Session.Set("find.seen", "1"); Idle(); }; Closed += (_, _) => { _wait.Stop(); _open = null; };
    }

    private void Idle()
    {
        (int named, int waiting) = SongLibrary.Count; bool web = Links.CanLookUp;
        _note.Text = (named > 0 ? $"Looks through {named:N0} songs from your SoundCloud, your favorites and your history" : "Looks through your favorites and your history") + (web ? ", and online." : ". Link Spotify or open Pear to search online too.")
            + (waiting > 0 ? $" Still reading the names of {waiting:N0} more." : "");
    }

    private async Task LookAsync(bool online)
    {
        string text = _box.Text.Trim(); int mine = ++_turn;
        if (text.Length == 0) { _asked = ""; _list.Children.Clear(); Idle(); return; }
        if (online && text == _asked) return; if (online) _asked = text;
        List<FoundSong> own = await SongLibrary.SearchAsync(text, 12, typing: true); if (mine != _turn) return;
        if (!online) { Show(own, []); _note.Text = Links.CanLookUp ? "Your own music. Stop typing to search online too." : own.Count == 0 ? "Not in your music. Try fewer words, or paste a link on the Queue page." : "From your own music."; return; }
        if (Links.CanLookUp) { Show(own, []); _note.Text = "Looking online…"; }
        List<FoundSong> web = await SongLibrary.OnlineAsync(text); if (mine != _turn) return;
        Show(own, web); _note.Text = own.Count + web.Count == 0 ? "Nothing found. Try fewer or different words." : "Press Add to put a song in the queue.";
    }

    private void Show(List<FoundSong> own, List<FoundSong> web)
    {
        _list.Children.Clear();
        if (own.Count > 0) Part("Your music", own);
        if (web.Count > 0) Part("Online", web);
        void Part(string name, List<FoundSong> songs)
        {
            TextBlock h = CountersPage.Text(name, 14); h.FontWeight = FontWeights.SemiBold; h.Margin = new Thickness(0, 6, 0, 8); _list.Children.Add(h);
            foreach (FoundSong s in songs) _list.Children.Add(Row(s));
        }
    }

    private Border Row(FoundSong s)
    {
        Border cover = new() { Width = 42, Height = 42, CornerRadius = new CornerRadius(6), VerticalAlignment = VerticalAlignment.Center }; cover.SetResourceReference(Border.BackgroundProperty, "ControlFillColorSecondaryBrush");
        if (Uri.TryCreate(s.Cover, UriKind.Absolute, out Uri u) && u.Scheme == Uri.UriSchemeHttps) { BitmapImage i = new(); i.BeginInit(); i.UriSource = u; i.DecodePixelWidth = 84; i.EndInit(); cover.Background = new ImageBrush(i) { Stretch = Stretch.UniformToFill }; }
        TextBlock title = CountersPage.Text(s.Title, 14); title.FontWeight = FontWeights.SemiBold; title.TextWrapping = TextWrapping.NoWrap; title.TextTrimming = TextTrimming.CharacterEllipsis;
        string from = Guests.Name(s.Source); TextBlock about = CountersPage.Text(string.Join("  ", new[] { s.Artist, s.Length, s.Where == from ? from : $"{s.Where}, {from}" }.Where(x => x.Length > 0)), 12, dim: true); about.TextWrapping = TextWrapping.NoWrap; about.TextTrimming = TextTrimming.CharacterEllipsis;
        if (s.Where == "Your SoundCloud") about.Text = string.Join("  ", new[] { s.Artist, "SoundCloud" }.Where(x => x.Length > 0));
        StackPanel words = new() { Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Children = { title, about } };
        Button add = new() { Content = "Add", VerticalAlignment = VerticalAlignment.Center, MinWidth = 72 }; AutomationProperties.SetName(add, "Add " + s.Title);
        add.Click += async (_, _) =>
        {
            add.IsEnabled = false; add.Content = "Adding…"; int before = GlobalObjects.ReqList.Count;
            string answer = await QueueAdd.AddAsync(s.Url); bool ok = GlobalObjects.ReqList.Count > before;
            add.Content = ok ? "Added" : "Add"; add.IsEnabled = !ok; _note.Text = answer;
        };
        Grid g = new(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(words, 1); Grid.SetColumn(add, 2); g.Children.Add(cover); g.Children.Add(words); g.Children.Add(add);
        Border b = new() { Child = g, Padding = new Thickness(8), Margin = new Thickness(0, 0, 0, 6), CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1) };
        b.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush"); b.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush"); return b;
    }
}
