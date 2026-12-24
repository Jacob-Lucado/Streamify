using Streamify.Util.Core;
using Streamify.Util.General;
using Streamify.Views.WPFUI.Looks;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using Theme = Streamify.Util.General.AppTheme;

namespace Streamify.Views.WPFUI.Pages;

/// <summary>Every theme as a small picture of itself. A click puts it on.</summary>
public sealed class ThemesPage : Page
{
    private readonly WrapPanel _all = new(), _mine = new(), _homes = new(); private readonly StackPanel _yours = new() { Visibility = Visibility.Collapsed }; private readonly TextBlock _said = CountersPage.Text("", 13, dim: true);
    private readonly ToggleSwitch _cover = new() { Content = "Take the colors from each song's cover" }, _still = new() { Content = "Keep everything still" }; private readonly List<(string Id, Border Card, TextBlock State)> _cards = []; private bool _setting; private string _homeKey = "-", _mineKey = "-";

    public ThemesPage()
    {
        Title = "Themes"; ScrollViewer.SetCanContentScroll(this, false); StackPanel all = new() { Margin = new Thickness(24, 16, 12, 24) };
        DockPanel top = new(); HyperlinkButton guide = CountersPage.Guide("themes"); DockPanel.SetDock(guide, Dock.Right); top.Children.Add(guide); top.Children.Add(CountersPage.Text("Themes", 28, bold: true)); all.Children.Add(top);
        all.Children.Add(Gap(CountersPage.Text("A theme changes the colors and letters everywhere, and gives Home its own layout. Nothing on your stream changes.", dim: true), 2, 12));

        Button any = new() { Content = "Surprise me", Icon = new SymbolIcon(SymbolRegular.ArrowShuffle24) }, make = new() { Content = "Make your own", Icon = new SymbolIcon(SymbolRegular.PaintBrush24), Appearance = ControlAppearance.Primary }, paste = new() { Content = "Paste a theme code", Icon = new SymbolIcon(SymbolRegular.ClipboardPaste24) };
        any.Click += (_, _) => { List<Theme> l = AppThemes.Built.Concat(AppThemes.Mine).Where(t => t.Id != AppThemes.Current.Id && !AppThemes.Locked(t)).ToList(); AppThemes.Use(l[Random.Shared.Next(l.Count)].Id); _said.Text = $"{AppThemes.Current.Name} it is."; }; make.Click += (_, _) => Edit(null); paste.Click += (_, _) => Paste();
        WrapPanel row = new(); foreach (Button b in new[] { make, any, paste }) { b.Margin = new Thickness(0, 0, 8, 8); row.Children.Add(b); } all.Children.Add(row); all.Children.Add(_said);
        _cover.Click += (_, _) => { if (!_setting) AppThemes.FollowCover(_cover.IsChecked == true); }; _still.Click += (_, _) => { if (!_setting) AppThemes.AskedStill = _still.IsChecked == true; }; _still.ToolTip = "No bobbing crowd, no spinning record. Streamify also stays still when Windows animations are off.";
        WrapPanel ask = new() { Margin = new Thickness(0, 8, 0, 16) }; foreach (ToggleSwitch s in new[] { _cover, _still }) { s.Margin = new Thickness(0, 0, 28, 6); ask.Children.Add(s); } all.Children.Add(ask);

        _yours.Children.Add(CountersPage.Text("Yours", 18, bold: true)); _yours.Children.Add(Gap(_mine, 10, 12)); all.Children.Add(_yours); foreach (Theme t in AppThemes.Built) _all.Children.Add(Card(t)); all.Children.Add(_all);
        Button see = new() { Content = "See the pass", Margin = new Thickness(0, 0, 8, 0) }, sign = new() { Content = "Sign in" }; see.Click += (_, _) => ShellHelper.OpenUrl("https://steamvaluechecker.com/tip"); sign.Click += (_, _) => _ = StreamifyLogin.SignInAsync(); if (AccountLinking.HasStreamifyApiToken()) sign.Visibility = Visibility.Collapsed;
        _pass.Child = new StackPanel { Children = { CountersPage.Text("Record shop, Neon arcade, Crystal cave and Midnight come with a supporter pass. One pass opens the extra themes here, in Lucado Booster, in the phone apps and on the site.", 13), Gap(new StackPanel { Orientation = Orientation.Horizontal, Children = { see, sign } }, 10) } }; _pass.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush"); all.Children.Add(_pass);
        all.Children.Add(Gap(CountersPage.Text("Home layout", 18, bold: true), 14)); all.Children.Add(Gap(CountersPage.Text("Like one theme's colors and another one's Home? Pick any layout here. Changing themes goes back to the theme's own.", dim: true), 2, 10)); all.Children.Add(_homes);
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = all }; Loaded += (_, _) => { AppThemes.Changed += Later; Draw(); }; Unloaded += (_, _) => AppThemes.Changed -= Later;
    }

    private static T Gap<T>(T e, double t, double b = 0) where T : FrameworkElement { e.Margin = new Thickness(0, t, 0, b); return e; }
    private readonly Border _pass = new() { Padding = new Thickness(18, 14, 18, 16), CornerRadius = new CornerRadius(12), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
    private void Locked(Theme t) => _said.Text = AccountLinking.HasStreamifyApiToken() ? $"{t.Name} comes with a supporter pass. The same pass opens the extra themes on the site and in Lucado Booster." : $"{t.Name} comes with a supporter pass. Have one? Sign in and it opens.";
    private void Later() => Dispatcher.BeginInvoke(Draw);

    // a small picture of a Home, drawn by the real layout with made-up songs
    private static FrameworkElement Picture(string layout, Theme t, Paint p, double w)
    {
        HomeLook look = HomeLook.Make(layout, t, p, true); look.Show(LookData.Demo()); double h = Math.Round(w * HomeLook.H / HomeLook.W);
        return new Border { Width = w, Height = h, CornerRadius = new CornerRadius(8), Clip = new RectangleGeometry(new Rect(0, 0, w, h), 8, 8), Child = new Viewbox { Stretch = Stretch.Fill, Child = look } };
    }

    private Border Card(Theme t)
    {
        TextBlock name = CountersPage.Text(t.Name, 15, bold: true), about = CountersPage.Text(t.Blurb, 12, dim: true), state = CountersPage.Text("", 12, bold: true); about.Height = 34; about.Margin = new Thickness(0, 2, 0, 0); state.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush"); state.VerticalAlignment = VerticalAlignment.Center;
        DockPanel head = new() { Margin = new Thickness(0, 10, 0, 0) }; DockPanel.SetDock(state, Dock.Right); head.Children.Add(state); head.Children.Add(name); StackPanel s = new() { Width = 286, Children = { Picture(t.Layout, t, t.Classic ? HomeColors.OfClassic() : Paint.Of(t, null), 286), head, about } };
        if (t.Own)
        {
            about.Height = double.NaN; about.Text = ""; WrapPanel w = new() { Margin = new Thickness(0, 6, 0, 0) }; void Do(string text, Action a) { Button b = new() { Content = text, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0), FontSize = 12 }; AutomationProperties.SetName(b, $"{text}: {t.Name}"); b.Click += (_, e) => { e.Handled = true; a(); }; w.Children.Add(b); }
            Do("Change", () => Edit(t)); Do("Copy code", () => { try { Clipboard.SetDataObject(AppThemes.Code(t), true); _said.Text = $"The code for {t.Name} is copied. Send it to a friend, and they paste it here."; } catch { _said.Text = "Another program is using the clipboard. Try again."; } }); Do("Delete", () => { AppThemes.Remove(t); _said.Text = $"{t.Name} is gone."; }); s.Children.Add(w);
        }
        Border card = Frame(s, () => { if (AppThemes.Locked(t)) Locked(t); else AppThemes.Use(t.Id); }, $"Use {t.Name}"); _cards.Add((t.Id, card, state)); return card;
    }

    private static Border Frame(UIElement inside, Action click, string say)
    {
        Border b = new() { Child = inside, Padding = new Thickness(10), Margin = new Thickness(0, 0, 14, 14), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(2), Cursor = Cursors.Hand, Focusable = true, VerticalAlignment = VerticalAlignment.Top }; AutomationProperties.SetName(b, say); KeyboardNavigation.SetIsTabStop(b, true);
        b.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush"); b.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush"); b.MouseLeftButtonUp += (_, e) => { if (!e.Handled) click(); }; b.KeyDown += (s, e) => { if (e.Key is Key.Enter or Key.Space && e.OriginalSource == s) { e.Handled = true; click(); } }; return b;
    }

    private void Draw()
    {
        string mine = string.Join("/", AppThemes.Mine.Select(t => AppThemes.Code(t) + t.Id + t.Stage)); if (mine != _mineKey) { _mineKey = mine; _cards.RemoveAll(c => c.Id.StartsWith("own-", StringComparison.Ordinal)); _mine.Children.Clear(); foreach (Theme t in AppThemes.Mine) _mine.Children.Add(Card(t)); _yours.Visibility = AppThemes.Mine.Count > 0 ? Visibility.Visible : Visibility.Collapsed; }
        foreach (var c in _cards) { bool on = c.Id == AppThemes.Current.Id; c.State.Text = on ? "On now" : AppThemes.Find(c.Id) is { } it && AppThemes.ForSupporters(it) ? "Supporter" : ""; _pass.Visibility = AppThemes.HasPass ? Visibility.Collapsed : Visibility.Visible; c.Card.SetResourceReference(Border.BorderBrushProperty, on ? "AccentFillColorDefaultBrush" : "CardStrokeColorDefaultBrush"); }
        _setting = true; _cover.IsEnabled = !AppThemes.Current.Classic; _cover.IsChecked = AppThemes.FollowsCover; _cover.ToolTip = AppThemes.Current.Classic ? "Classic uses the accent color you picked in Settings" : null; _still.IsChecked = AppThemes.AskedStill; _setting = false;
        Theme now = AppThemes.Current; Paint p = now.Classic ? HomeColors.OfClassic() : AppThemes.Paint; string key = $"{now.Id}{p.Key}{AppThemes.Layout}{now.Stage}"; if (key == _homeKey) return; _homeKey = key; _homes.Children.Clear();
        foreach ((string id, string name, string text) in AppThemes.Layouts)
        {
            TextBlock n = CountersPage.Text(id == AppThemes.Layout ? $"{name}, on now" : name, 13, bold: true), d = CountersPage.Text(text, 12, dim: true); n.Margin = new Thickness(0, 8, 0, 0); Border b = Frame(new StackPanel { Width = 208, Children = { Picture(id, now, p, 208), n, d } }, () => AppThemes.UseLayout(id == now.Layout ? "" : id), $"Use the {name} layout"); if (id == AppThemes.Layout) b.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush"); _homes.Children.Add(b);
        }
    }

    private void Edit(Theme t) { ThemeMakerWindow w = new(t) { Owner = Window.GetWindow(this) }; if (w.ShowDialog() == true) _said.Text = $"{AppThemes.Current.Name} is on."; }

    private void Paste()
    {
        string code; try { code = Clipboard.GetText(); } catch { code = ""; }
        Theme t = AppThemes.FromCode(code); if (t == null) { _said.Text = "There's no theme code on your clipboard. Copy one that starts with SFY1 and press this again."; return; }
        AppThemes.Keep(t); _said.Text = $"Added {t.Name}, and it's on.";
    }
}
