using Streamify.Util.Core;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace Streamify.Views.WPFUI.Pages;

/// <summary>Room lights that go with the music.</summary>
public sealed class LightsPage : Page
{
    private readonly StackPanel _list = new() { Margin = new Thickness(0, 10, 0, 0) }; private readonly TextBlock _said = CountersPage.Text("", 13, dim: true); private readonly Border _one = Dot(), _two = Dot();

    public LightsPage()
    {
        Title = "Lights"; ScrollViewer.SetCanContentScroll(this, false); LightsFile d = Lights.Data;
        StackPanel all = new() { Margin = new Thickness(24, 16, 24, 16), MaxWidth = 980, HorizontalAlignment = HorizontalAlignment.Left };
        DockPanel top = new(); HyperlinkButton guide = CountersPage.Guide("lights"); DockPanel.SetDock(guide, Dock.Right); top.Children.Add(guide); top.Children.Add(CountersPage.Text("Lights", 28, bold: true)); all.Children.Add(top);
        TextBlock sub = CountersPage.Text("Your room takes on the colors of the song that's playing. Works with WLED strips, Philips Hue and Govee lights.", dim: true); sub.Margin = new Thickness(0, 2, 0, 14); all.Children.Add(sub);

        Slider bright = new() { Minimum = 5, Maximum = 100, Value = d.Bright, Width = 240, IsMoveToPointEnabled = true }; AutomationProperties.SetName(bright, "Brightness"); bright.ValueChanged += (_, e) => { d.Bright = (int)e.NewValue; }; bright.LostMouseCapture += (_, _) => Lights.Save(); bright.KeyUp += (_, _) => Lights.Save();
        TextBlock pulse = CountersPage.Text("A soft pulse with the bass, at most twice a second. For WLED and Govee, because Hue can't keep up. Leave it off if you or your viewers are sensitive to flashing light.", 12, dim: true); pulse.Margin = new Thickness(0, 2, 0, 0);
        all.Children.Add(Card(Switch("Lights follow the music", d.On, v => d.On = v), Gap(Switch("Use the colors of the album cover", d.Cover, v => d.Cover = v), 12), Gap(Switch("Pulse with the beat", d.Beat, v => d.Beat = v), 12), pulse, Gap(Switch("Glow for raids, subs, cheers and wins", d.Events, v => d.Events = v), 12), Gap(CountersPage.Text("Brightness", 13), 14), new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Children = { bright } },
            Gap(new StackPanel { Orientation = Orientation.Horizontal, Children = { CountersPage.Text("Colors now  ", 13), _one, _two } }, 14)));

        Button find = new() { Content = "Find my lights", Appearance = ControlAppearance.Primary, Icon = new SymbolIcon(SymbolRegular.Search24) }; TextBox at = new() { PlaceholderText = "Or type a WLED address, like 192.168.1.40", Width = 300, Margin = new Thickness(8, 0, 0, 0) }; AutomationProperties.SetName(at, "Light address"); Button add = new() { Content = "Add", Margin = new Thickness(8, 0, 0, 0) };
        find.Click += async (_, _) => { find.IsEnabled = false; try { foreach (string b in await Lights.FindAsync()) await Hue(b); } finally { find.IsEnabled = true; Draw(); } };
        add.Click += async (_, _) => { add.IsEnabled = false; string no = await Lights.AddAtAsync(at.Text); add.IsEnabled = true; if (no != null) _said.Text = no; else at.Text = ""; };
        TextBlock govee = CountersPage.Text("Govee lights need \"LAN Control\" switched on first, in the light's settings in the Govee Home app. Not every Govee light has it.", 12, dim: true); govee.Margin = new Thickness(0, 10, 0, 0);
        all.Children.Add(Card(CountersPage.Text("Your lights", 16, bold: true), Gap(new WrapPanel { Children = { find, at, add } }, 10), Gap(_said, 8), _list, govee));
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = all };
        Loaded += (_, _) => { Lights.Changed += Later; Session.Set("lights.seen", "1"); Draw(); }; Unloaded += (_, _) => Lights.Changed -= Later;
    }
    private void Later() => Dispatcher.BeginInvoke(Draw);

    private async System.Threading.Tasks.Task Hue(string bridge)
    {
        if (await AppDialog.ShowMessageBoxAsync("Philips Hue bridge found", "Press the round button on the bridge, then press Link here. You have 30 seconds.", AppDialogStyle.PrimaryAndSecondary, new AppDialogSettings { PrimaryButtonText = "Link" }) != AppDialogResult.Primary) return;
        _said.Text = "Waiting for the button…"; string no = await Lights.LinkHueAsync(bridge); if (no != null) _said.Text = no;
    }

    private void Draw()
    {
        if (Lights.Said.Length > 0) _said.Text = Lights.Said; Paint(_one, Lights.ColorA); Paint(_two, Lights.ColorB); _list.Children.Clear(); List<Light> l = Lights.Data.All.ToList();
        if (l.Count == 0) { _list.Children.Add(CountersPage.Text("No lights yet.", 13)); return; }
        foreach (Light x in l)
        {
            DockPanel r = new() { Margin = new Thickness(0, 4, 0, 4) }; Button gone = new() { Icon = new SymbolIcon(SymbolRegular.Dismiss16), Appearance = ControlAppearance.Transparent, Padding = new Thickness(7), ToolTip = "Remove" }, test = new() { Content = "Try it", Margin = new Thickness(0, 0, 6, 0) }; AutomationProperties.SetName(gone, $"Remove {x.Name}"); AutomationProperties.SetName(test, $"Try {x.Name}");
            gone.Click += (_, _) => { Lights.Data.All.Remove(x); Lights.Save(); };
            test.Click += async (_, _) => { test.IsEnabled = false; bool ok = await Lights.SetAsync(x, (255, 60, 160), (60, 140, 255), 100, 300); _said.Text = !ok ? $"{x.Name} didn't answer. It may be unplugged, or it got a new address." : x.Kind == "govee" ? $"Sent to {x.Name}. It should be pink now." : $"{x.Name} answered. It should be pink now."; test.IsEnabled = true; };
            DockPanel.SetDock(gone, Dock.Right); DockPanel.SetDock(test, Dock.Right); r.Children.Add(gone); r.Children.Add(test); ToggleSwitch on = new() { Content = x.Name, IsChecked = x.On, VerticalAlignment = VerticalAlignment.Center }; on.Click += (_, _) => { x.On = on.IsChecked == true; Lights.Save(); }; r.Children.Add(on); _list.Children.Add(r);
        }
    }

    private static Border Dot() => new() { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Margin = new Thickness(4, 0, 4, 0) };
    private static void Paint(Border b, (byte R, byte G, byte B) c) => b.Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
    private static T Gap<T>(T e, double top) where T : FrameworkElement { e.Margin = new Thickness(e.Margin.Left, top, e.Margin.Right, e.Margin.Bottom); return e; }
    private static ToggleSwitch Switch(string text, bool now, Action<bool> set) { ToggleSwitch t = new() { Content = text, IsChecked = now }; t.Click += (_, _) => { set(t.IsChecked == true); Lights.Save(); }; return t; }
    private static Border Card(params UIElement[] rest)
    {
        StackPanel s = new(); foreach (UIElement e in rest) s.Children.Add(e); Border b = new() { Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(18, 14, 18, 16), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = s };
        b.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush"); b.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush"); return b;
    }
}
