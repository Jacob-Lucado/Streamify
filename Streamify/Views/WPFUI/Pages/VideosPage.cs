using Streamify.Models;
using Streamify.Util.Core;
using Streamify.Util.General;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace Streamify.Views.WPFUI.Pages;

/// <summary>Videos viewers ask for, apart from the music.</summary>
public sealed class VideosPage : Page
{
    private readonly StackPanel _list = new() { Margin = new Thickness(0, 10, 0, 0) }; private readonly TextBlock _now = CountersPage.Text("", 13, bold: true), _note = CountersPage.Text("", 12, dim: true);
    private readonly WrapPanel _move = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _song = CountersPage.Text("", 13);
    private readonly Button _skip = new() { Content = "Skip this video", Icon = new SymbolIcon(SymbolRegular.Next24), Visibility = Visibility.Collapsed }; private string _drawn = "-";
    private readonly System.Windows.Threading.DispatcherTimer _t = new() { Interval = TimeSpan.FromSeconds(1) };

    public VideosPage()
    {
        Title = "Videos"; ScrollViewer.SetCanContentScroll(this, false); VideosFile d = Videos.Data;
        StackPanel all = new() { Margin = new Thickness(24, 16, 24, 16), MaxWidth = 980, HorizontalAlignment = HorizontalAlignment.Left };
        DockPanel top = new(); HyperlinkButton guide = CountersPage.Guide("videos"); DockPanel.SetDock(guide, Dock.Right); top.Children.Add(guide); top.Children.Add(CountersPage.Text("Videos", 28, bold: true)); all.Children.Add(top);
        all.Children.Add(Gap(CountersPage.Text("The music video of every song, and videos your viewers send, up on your stream.", dim: true), 2, 12));
        Button put = new() { Content = "Put the screen on my stream", Icon = new SymbolIcon(SymbolRegular.Layer24), Margin = new Thickness(0, 0, 0, 14) }; put.Click += (_, _) => { if (Window.GetWindow(this) is ShellWindow shell) StudioPage.OpenAt(shell, "/overlays?show=videoscreen"); }; all.Children.Add(put);

        TextBox command = new() { Text = d.Command, Width = 130, MaxLength = 25, ClearButtonEnabled = false }; AutomationProperties.SetName(command, "Chat command"); command.LostFocus += (_, _) => { string c = command.Text.Trim().Split(' ')[0]; if (c.Length < 2) c = "!video"; if (!c.StartsWith('!')) c = "!" + c; command.Text = d.Command = c; Videos.Save(); };
        WrapPanel rules = new() { Children = { Named("Chat command", command), Named("Who can", Pick("Who can", [("everyone", "Everyone"), ("subs", "Subs, VIPs and mods"), ("mods", "Only mods")], d.Who, v => d.Who = v)), Named("Longest", Pick("Longest", [("3", "3 minutes"), ("6", "6 minutes"), ("10", "10 minutes"), ("20", "20 minutes")], d.Minutes.ToString(), v => d.Minutes = int.Parse(v))), Named("Waiting per viewer", Pick("Waiting per viewer", [("1", "1"), ("2", "2"), ("3", "3")], d.PerViewer.ToString(), v => d.PerViewer = int.Parse(v))), Named("Votes to skip one", Pick("Votes to skip one", [("0", "Only mods can"), ("3", "3 viewers"), ("5", "5 viewers"), ("10", "10 viewers"), ("20", "20 viewers")], d.Votes.ToString(), v => d.Votes = int.Parse(v))) } };
        all.Children.Add(Card(Switch("Viewers can ask for videos", d.On, v => d.On = v), rules,
            Gap(Switch("Ask me before anything goes on screen", d.Ask, v => d.Ask = v), 14), Gap(Switch("Play them right away, not after the song", d.Now, v => d.Now = v), 8)));

        TextBox link = new() { PlaceholderText = "Paste a YouTube link", MinWidth = 340 }; AutomationProperties.SetName(link, "YouTube link"); Button add = new() { Content = "Add", Appearance = ControlAppearance.Primary, Margin = new Thickness(8, 0, 0, 0) };
        async Task Add() { add.IsEnabled = false; try { (bool ok, string said) = await Videos.AddAsync(Util.Configuration.Settings.TwitchUser?.DisplayName ?? "You", link.Text, true); _note.Text = said.Length > 0 ? char.ToUpper(said[0]) + said[1..] : ""; if (ok) link.Text = ""; } finally { add.IsEnabled = true; } }
        add.Click += async (_, _) => await Add(); link.KeyDown += async (_, e) => { if (e.Key == Key.Enter) await Add(); }; _skip.Click += (_, _) => _ = Guests.SkipAsync();
        all.Children.Add(Card(CountersPage.Text("Waiting", 16, bold: true), Gap(new WrapPanel { Children = { link, add } }, 10), Gap(_note, 6), Gap(_now, 8), Gap(new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Children = { _skip } }, 6), _list));

        all.Children.Add(Card(Switch("Show the music video of every song", d.Songs, v => d.Songs = v), Gap(CountersPage.Text("Streamify finds the official video of the song that's on and puts it on the Video screen, without sound. That goes for your own music and for song requests, with the viewer's name on it. Pear has to be open, because it does the searching.", 12, dim: true), 4),
            Gap(Switch("Always the real music video, even if it's longer than the song", d.Best, v => d.Best = v), 12), Gap(CountersPage.Text("Off, a video that's exactly as long as the song goes first, like a visualizer, because that one runs in step.", 12, dim: true), 4), Gap(_song, 12), _move));
        void Shift(string t, int ms) { Button b = new() { Content = t, Margin = new Thickness(0, 0, 6, 0) }; b.Click += (_, _) => { Videos.Move(ms); Draw(); }; _move.Children.Add(b); }
        Shift("5 s back", -5000); Shift("1 s back", -1000); Shift("0.2 s back", -200); Shift("0.2 s ahead", 200); Shift("1 s ahead", 1000); Shift("5 s ahead", 5000);
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = all }; _t.Tick += (_, _) => Draw();
        Loaded += (_, _) => { Videos.Changed += Later; Guests.Changed += Later; _t.Start(); _drawn = "-"; Draw(); }; Unloaded += (_, _) => { Videos.Changed -= Later; Guests.Changed -= Later; _t.Stop(); };
    }
    private void Later() => Dispatcher.BeginInvoke(Draw);

    private void Draw()
    {
        _song.Text = Videos.Data.Songs && Guests.Playing?.PlayerType != "Video" && GlobalObjects.CurrentSong?.Title is { Length: > 0 } t ? $"{t}: {SongVideos.Status}" : ""; _song.Visibility = _song.Text.Length > 0 && SongVideos.Status.Length > 0 ? Visibility.Visible : Visibility.Collapsed; _move.Visibility = Videos.SongOn.Length > 0 ? Visibility.Visible : Visibility.Collapsed; if (Videos.SongOn.Length > 0) _song.Text += Videos.Data.Moved.TryGetValue(Videos.SongOn, out int by) ? $" You moved it {Math.Abs(by) / 1000.0:0.#} s {(by > 0 ? "ahead" : "back")}, and that's remembered." : " Not in step? Move it, and it's remembered.";
        RequestObject on = Guests.Playing is { PlayerType: "Video" } p ? p : null; _now.Text = on != null ? $"On screen: {on.Title}, for {on.Requester}" : ""; _now.Visibility = _skip.Visibility = on != null ? Visibility.Visible : Visibility.Collapsed; if (Guests.Problem.Length > 0 && _note.Text.Length == 0) _note.Text = Guests.Problem;
        var l = Videos.Data.Waiting.Where(v => v.Id != on?.Trackid).ToList(); string key = string.Join("|", l.Select(v => v.Id + v.Ok)); if (key == _drawn) return; _drawn = key; _list.Children.Clear();
        if (l.Count == 0) { _list.Children.Add(CountersPage.Text("No videos waiting.", 13)); return; }
        foreach (VideoRequest v in l)
        {
            DockPanel r = new() { Margin = new Thickness(0, 4, 0, 4) };
            Button Btn(string t, Action go, bool main = false) { Button b = new() { Content = t, Appearance = main ? ControlAppearance.Primary : ControlAppearance.Secondary, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(b, $"{t}: {v.Title}"); b.Click += (_, _) => go(); DockPanel.SetDock(b, Dock.Right); return b; }
            r.Children.Add(Btn("Remove", () => Videos.Done(v.Id))); r.Children.Add(Btn("Play now", () => Videos.First(v), v.Ok)); if (!v.Ok) r.Children.Add(Btn("Approve", () => Videos.Allow(v), true));
            Button look = Btn("Watch first", () => ShellHelper.OpenUrl("https://www.youtube.com/watch?v=" + v.Id)); look.Appearance = ControlAppearance.Transparent; r.Children.Add(look);
            TextBlock name = CountersPage.Text(v.Title, 14, bold: true); name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis;
            r.Children.Add(new StackPanel { Children = { name, CountersPage.Text($"{v.By}{(v.Length.Length > 0 ? $", {v.Length}" : "")}, for {v.For}{(v.Ok ? "" : ". Waiting for your yes")}", 12, dim: true) } }); _list.Children.Add(r);
        }
    }

    private static T Gap<T>(T e, double top, double bottom = 0) where T : FrameworkElement { e.Margin = new Thickness(0, top, 0, bottom); return e; }
    private static ToggleSwitch Switch(string text, bool on, Action<bool> set) { ToggleSwitch t = new() { Content = text, IsChecked = on }; t.Click += (_, _) => { set(t.IsChecked == true); Videos.Save(); }; return t; }
    private static StackPanel Named(string label, FrameworkElement e) { e.Margin = new Thickness(0, 4, 0, 0); return new StackPanel { Margin = new Thickness(0, 10, 12, 0), Children = { CountersPage.Text(label, 12, dim: true), e } }; }
    private static ComboBox Pick(string name, (string Id, string Text)[] opts, string now, Action<string> set)
    {
        ComboBox c = new() { Width = 180 }; AutomationProperties.SetName(c, name); foreach ((string id, string text) in opts) c.Items.Add(new ComboBoxItem { Content = text, Tag = id, IsSelected = id == now }); if (c.SelectedIndex < 0) c.SelectedIndex = 0;
        c.SelectionChanged += (_, _) => { if (c.SelectedItem is ComboBoxItem { Tag: string id }) { set(id); Videos.Save(); } }; return c;
    }
    private static Border Card(params UIElement[] rest)
    {
        StackPanel s = new(); foreach (UIElement e in rest) s.Children.Add(e); Border b = new() { Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(18, 14, 18, 16), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = s };
        b.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush"); b.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush"); return b;
    }
}
