using Streamify.Util.Configuration;
using Streamify.Util.Core;
using Streamify.Util.General;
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
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace Streamify.Views.WPFUI.Pages;

/// <summary>Live radio stations as the streamer's music.</summary>
public sealed class RadioPage : Page
{
    private static readonly (string Name, string Tag)[] Kinds = [("Lofi", "lofi"), ("Synthwave", "synthwave"), ("Hip hop", "hiphop"), ("Rock", "rock"), ("Metal", "metal"), ("Pop", "pop"), ("Dance", "dance"), ("House", "house"), ("Drum and bass", "drum and bass"), ("Chill", "chillout"), ("80s", "80s"), ("90s", "90s"), ("R&B", "rnb"), ("Country", "country"), ("Jazz", "jazz"), ("Classical", "classical"), ("Anime", "anime"), ("Game music", "video game music")];
    private readonly StackPanel _mine = new() { Margin = new Thickness(0, 8, 0, 0) }, _found = new() { Margin = new Thickness(0, 8, 0, 0) }, _rules = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _name = One("", 20, bold: true), _song = One("", 14), _state = CountersPage.Text("", 12, dim: true), _said = CountersPage.Text("", 13, dim: true), _asks = CountersPage.Text("", 12, dim: true);
    private readonly Button _play = new() { Appearance = ControlAppearance.Primary, MinWidth = 96, Margin = new Thickness(0, 0, 6, 0) }, _back = Icon(SymbolRegular.Previous24, "Previous station"), _next = Icon(SymbolRegular.Next24, "Next station");
    private readonly Slider _volume = new() { Minimum = 0, Maximum = 100, Width = 150, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center }; private readonly Border _art = new() { Width = 72, Height = 72, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 16, 0) };
    private readonly TextBox _box = new() { PlaceholderText = "Station name, or paste its stream link", MinWidth = 300 }; private string _drawn = "-", _pic = "-"; private bool _setting; private int _asked;

    public RadioPage()
    {
        Title = "Radio"; ScrollViewer.SetCanContentScroll(this, false); StackPanel all = new() { Margin = new Thickness(24, 16, 24, 16), MaxWidth = 980 };
        DockPanel top = new(); HyperlinkButton guide = CountersPage.Guide("radio"); DockPanel.SetDock(guide, Dock.Right); top.Children.Add(guide); top.Children.Add(CountersPage.Text("Radio", 28, bold: true)); all.Children.Add(top);
        all.Children.Add(Gap(CountersPage.Text("Put on a station and let it run. Your overlays show its songs and move to the music, like with any other player.", dim: true), 2, 14));

        _art.SetResourceReference(Border.BackgroundProperty, "ControlFillColorSecondaryBrush"); AutomationProperties.SetName(_volume, "Radio volume");
        _play.Click += async (_, _) => { if (RadioPlayer.Wanted) RadioPlayer.Pause(); else await Use(RadioPlayer.Station ?? RadioPlayer.Data.Mine.FirstOrDefault()); }; _back.Click += (_, _) => Step(-1); _next.Click += (_, _) => Step(1);
        _volume.ValueChanged += (_, e) => { if (!_setting) RadioPlayer.SetVolume((int)e.NewValue); };
        DockPanel now = new(); DockPanel.SetDock(_art, Dock.Left); now.Children.Add(_art); now.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _name, _song, _state } });
        SymbolIcon loud = new(SymbolRegular.Speaker224) { Margin = new Thickness(14, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center }; loud.SetResourceReference(ForegroundProperty, "TextFillColorSecondaryBrush");
        all.Children.Add(Card(now, Gap(new WrapPanel { Children = { _back, _play, _next, new StackPanel { Orientation = Orientation.Horizontal, Children = { loud, _volume } } } }, 14)));

        Button sources = new() { Content = "Other sources", Icon = new SymbolIcon(SymbolRegular.PlugConnected24) }; sources.Click += (_, _) => { new SourcesWindow { Owner = Window.GetWindow(this) }.ShowDialog(); Draw(); };
        all.Children.Add(Card(CountersPage.Text("Song requests", 16, bold: true), Gap(CountersPage.Text("When a viewer's song comes up, the radio fades out, the song plays, and the radio fades back in.", 13), 4), Gap(_asks, 6),
            Gap(Switch("Play requests right away, not after the station's song", RadioPlayer.Data.RequestsNow, v => RadioPlayer.Data.RequestsNow = v), 12), Gap(Switch("Turn the radio on when Streamify opens", RadioPlayer.Data.AutoPlay, v => RadioPlayer.Data.AutoPlay = v), 8), Gap(new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Children = { sources } }, 12)));

        all.Children.Add(Card(CountersPage.Text("Your stations", 16, bold: true), _mine));

        Button rule = new() { Content = "Add one", Icon = new SymbolIcon(SymbolRegular.Add24) }; rule.Click += (_, _) => { if (RadioPlayer.Data.Mine.Count == 0) return; if (new RuleWindow(new MusicRule(), true, true) { Owner = Window.GetWindow(this) }.ShowDialog() == true) Rules(); };
        all.Children.Add(Card(CountersPage.Text("A station for each game", 16, bold: true), Gap(CountersPage.Text("Synthwave for the racing game, lofi for the farm. The station changes when the game opens or the OBS scene comes on, and changes back after.", 13), 4), _rules, Gap(new WrapPanel { Children = { rule } }, 8)));

        AutomationProperties.SetName(_box, "Find a station"); Button find = new() { Content = "Find", Appearance = ControlAppearance.Primary, Icon = new SymbolIcon(SymbolRegular.Search24), Margin = new Thickness(8, 0, 0, 0) };
        find.Click += (_, _) => _ = Find(); _box.KeyDown += (_, e) => { if (e.Key == Key.Enter) _ = Find(); }; WrapPanel kinds = new() { Margin = new Thickness(0, 10, 0, 0) };
        foreach ((string name, string tag) in Kinds) { Button b = new() { Content = name, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 5, 10, 5) }; b.Click += (_, _) => _ = Find(tag, name); kinds.Children.Add(b); }
        all.Children.Add(Card(CountersPage.Text("Find a station", 16, bold: true), Gap(new WrapPanel { Children = { _box, find } }, 10), kinds, Gap(_said, 4), _found));
        all.Children.Add(Gap(CountersPage.Text("Most stations play regular, copyrighted music. Twitch can mute your VODs for it, the same as with any other music. Station search uses Radio Browser, a free directory.", 12, dim: true), 0, 8));
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = all };
        Loaded += (_, _) => { RadioPlayer.Changed += Later; Guests.Changed += Later; AppFetchService.PlayerSourceChanged += Later; Session.Set("radio.seen", "1"); _drawn = "-"; Draw(); Rules(); }; Unloaded += (_, _) => { RadioPlayer.Changed -= Later; Guests.Changed -= Later; AppFetchService.PlayerSourceChanged -= Later; };
    }
    private void Later() => Dispatcher.BeginInvoke(Draw);
    private static bool Chosen => Settings.Player == Enums.PlayerType.Radio;

    private async Task Use(RadioStation s)
    {
        if (s == null) { _said.Text = "Find a station below first."; return; }
        RadioPlayer.Play(s); if (Chosen) return; Enums.PlayerType was = Settings.Player; Settings.Player = Enums.PlayerType.Radio; await AppFetchService.ApplyPlayerSourceAsync(was, Enums.PlayerType.Radio); Draw();
    }
    private void Step(int by) { if (!Chosen) { _ = Use(RadioPlayer.Station ?? RadioPlayer.Data.Mine.FirstOrDefault()); return; } RadioPlayer.Step(by); }

    private async Task Find(string tag = null, string kind = null)
    {
        string text = _box.Text.Trim(); int mine = ++_asked; _found.Children.Clear();
        if (tag == null && text.Length < 2) { _said.Text = "Type at least two letters."; return; }
        if (tag == null && Uri.TryCreate(text, UriKind.Absolute, out Uri u) && u.Scheme is "http" or "https") { RadioStation s = new() { Name = u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host, Url = text, About = "Added from a link" }; _said.Text = "Try it first. If it plays, keep it."; Row(_found, s, false); return; }
        _said.Text = "Looking…"; List<RadioStation> l = await RadioDirectory.FindAsync(text, tag); if (mine != _asked) return;
        _said.Text = l == null ? "The station directory didn't answer. Try again in a minute, or paste a stream link." : l.Count == 0 ? "No stations by that name." : tag != null ? $"{kind}, most played first." : "Most played first."; int n = 0; foreach (RadioStation s in l ?? []) { if (mine != _asked) return; Row(_found, s, false); if (++n % 4 == 0) await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background); } // a few at a time, so the window keeps answering
    }

    private void Draw()
    {
        RadioStation s = RadioPlayer.Station ?? RadioPlayer.Data.Mine.FirstOrDefault(x => x.Url == RadioPlayer.Data.Last) ?? RadioPlayer.Data.Mine.FirstOrDefault(); RadioSong song = Chosen ? RadioPlayer.Song : null;
        _name.Text = s?.Name ?? "No station yet"; _song.Text = song != null ? $"{song.Artist} - {song.Title}" : s?.About ?? ""; _play.Content = RadioPlayer.Wanted ? "Stop" : "Play"; _play.Icon = new SymbolIcon(RadioPlayer.Wanted ? SymbolRegular.Stop24 : SymbolRegular.Play24);
        _state.Text = RadioPlayer.Problem.Length > 0 ? RadioPlayer.Problem : !Chosen ? "Pressing Play makes the radio your music source." : Guests.Playing is { } g ? $"Quiet while \"{g.Title}\" plays for {g.Requester}." : RadioPlayer.Loading ? "Tuning in…" : RadioPlayer.IsPlaying ? song != null ? "On air" : "On air. The station hasn't said what's playing." : "Off";
        _setting = true; _volume.Value = RadioPlayer.Volume; _setting = false; _back.IsEnabled = _next.IsEnabled = RadioPlayer.Data.Mine.Count > 1;
        List<string> from = Chosen ? Guests.All.Select(Guests.Name).ToList() : null; _asks.Text = from == null ? "" : from.Count > 0 ? $"Ready now: {string.Join(", ", from)}." : "Nothing is set up to play requests yet. Open Other sources and turn one on."; _asks.Visibility = _asks.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        string pic = song?.Cover is { Length: > 0 } c ? c : s?.Logo ?? ""; if (pic != _pic) { _pic = pic; _art.Child = null; _art.Background = null; if (pic.Length > 0) Picture(_art, pic, 144); else { _art.SetResourceReference(Border.BackgroundProperty, "ControlFillColorSecondaryBrush"); _art.Child = Wave(30); } }
        string key = string.Join("|", RadioPlayer.Data.Mine.Select(x => x.Url)) + "\n" + (Chosen && RadioPlayer.Wanted ? RadioPlayer.Station?.Url : ""); if (key == _drawn) return; _drawn = key; _mine.Children.Clear();
        if (RadioPlayer.Data.Mine.Count == 0) _mine.Children.Add(CountersPage.Text("None yet. Find some below and press Keep.", 13, dim: true)); foreach (RadioStation x in RadioPlayer.Data.Mine.ToList()) Row(_mine, x, true);
    }

    private void Rules()
    {
        _rules.Children.Clear();
        foreach (MusicRule r in RadioPlayer.Data.Rules.ToList())
        {
            DockPanel d = new() { Margin = new Thickness(0, 5, 0, 5) }; Button gone = Icon(SymbolRegular.Dismiss16, $"Remove {r.Name}"), edit = Icon(SymbolRegular.Edit16, $"Change {r.Name}"); gone.Appearance = edit.Appearance = ControlAppearance.Transparent;
            gone.Click += (_, _) => { RadioPlayer.Data.Rules.Remove(r); RadioPlayer.Save(); Follow.Again(); Rules(); }; edit.Click += (_, _) => { if (new RuleWindow(r, false, true) { Owner = Window.GetWindow(this) }.ShowDialog() == true) Rules(); };
            DockPanel.SetDock(gone, Dock.Right); DockPanel.SetDock(edit, Dock.Right); d.Children.Add(gone); d.Children.Add(edit);
            d.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { One(r.Name, 14, bold: true), One((r.Kind == "scene" ? "OBS scene, plays " : "Plays ") + (RadioPlayer.Data.Mine.FirstOrDefault(x => x.Url == r.List)?.Name ?? "a station you removed"), 12, dim: true) } }); _rules.Children.Add(d);
        }
    }

    private void Row(StackPanel to, RadioStation s, bool mine)
    {
        DockPanel r = new() { Margin = new Thickness(0, 5, 0, 5) }; bool on = mine && Chosen && RadioPlayer.Wanted && RadioPlayer.Station?.Url == s.Url;
        Button play = new() { Content = on ? "On air" : "Play", Appearance = on ? ControlAppearance.Primary : ControlAppearance.Secondary, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(play, $"Play {s.Name}"); play.Click += async (_, _) => await Use(s);
        if (mine) { Button gone = Icon(SymbolRegular.Dismiss16, $"Remove {s.Name}"); gone.Appearance = ControlAppearance.Transparent; gone.Click += (_, _) => { RadioPlayer.Data.Mine.RemoveAll(x => x.Url == s.Url); RadioPlayer.Save(); Draw(); }; DockPanel.SetDock(gone, Dock.Right); r.Children.Add(gone); }
        else
        {
            Button keep = new() { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; void Mark() { bool has = RadioPlayer.Data.Mine.Any(x => x.Url == s.Url); keep.Content = has ? "Kept" : "Keep"; keep.IsEnabled = !has; }
            Mark(); keep.Click += (_, _) => { RadioPlayer.Data.Mine.Add(s); RadioPlayer.Save(); Mark(); Draw(); }; DockPanel.SetDock(keep, Dock.Right); r.Children.Add(keep);
        }
        DockPanel.SetDock(play, Dock.Right); r.Children.Add(play); Border pic = new() { Width = 36, Height = 36, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 12, 0) }; if (s.Logo is { Length: > 0 }) Picture(pic, s.Logo, 72);
        else { pic.SetResourceReference(Border.BackgroundProperty, "ControlFillColorSecondaryBrush"); pic.Child = Wave(18); }
        DockPanel.SetDock(pic, Dock.Left); r.Children.Add(pic); TextBlock about = One(s.About, 12, dim: true); about.Visibility = s.About.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        r.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { One(s.Name, 14, bold: true), about } }); to.Children.Add(r);
    }

    private static readonly System.Net.Http.HttpClient Logos = new() { Timeout = TimeSpan.FromSeconds(8) };
    /// <summary>A station's logo, read and shrunk away from the window so a long list doesn't hold it up.</summary>
    private static Task<BitmapImage> LogoAsync(string url, int size) => Task.Run(async () =>
    {
        try { using System.IO.MemoryStream m = new(await Logos.GetByteArrayAsync(url).ConfigureAwait(false)); BitmapImage i = new(); i.BeginInit(); i.StreamSource = m; i.DecodePixelWidth = size; i.CacheOption = BitmapCacheOption.OnLoad; i.EndInit(); i.Freeze(); return i; } catch { return null; } // a logo that isn't a picture
    });

    private static async void Picture(Border b, string url, int size)
    {
        b.Tag = url; b.SetResourceReference(Border.BackgroundProperty, "ControlFillColorSecondaryBrush"); if (await LogoAsync(url, size) is { } i && (string)b.Tag == url) b.Background = new ImageBrush(i) { Stretch = Stretch.UniformToFill };
    }
    private static SymbolIcon Wave(double size) { SymbolIcon i = new(SymbolRegular.Live24) { FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; i.SetResourceReference(ForegroundProperty, "TextFillColorSecondaryBrush"); return i; }
    private static TextBlock One(string s, double size, bool dim = false, bool bold = false) { TextBlock t = CountersPage.Text(s, size, dim, bold); t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; return t; }
    private static Button Icon(SymbolRegular i, string name) { Button b = new() { Icon = new SymbolIcon(i), Padding = new Thickness(8), Margin = new Thickness(0, 0, 6, 0), ToolTip = name, VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(b, name); return b; }
    private static T Gap<T>(T e, double top, double bottom = 0) where T : FrameworkElement { e.Margin = new Thickness(0, top, 0, bottom); return e; }
    private static ToggleSwitch Switch(string text, bool on, Action<bool> set) { ToggleSwitch t = new() { Content = text, IsChecked = on }; t.Click += (_, _) => { set(t.IsChecked == true); RadioPlayer.Save(); }; return t; }
    private static Border Card(params UIElement[] rest)
    {
        StackPanel s = new(); foreach (UIElement e in rest) s.Children.Add(e); Border b = new() { Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(18, 14, 18, 16), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = s };
        b.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush"); b.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush"); return b;
    }
}
