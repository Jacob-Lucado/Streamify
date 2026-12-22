using Streamify.Util.Core;
using Streamify.Util.Core.Actions;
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
using MenuItem = System.Windows.Controls.MenuItem;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Streamify.Views.WPFUI.Pages;

/// <summary>Counters and timers: big buttons for the streamer, text for OBS.</summary>
public sealed class CountersPage : Page
{
    private readonly WrapPanel _counters = new(), _clocks = new();
    private readonly TextBlock _obs = Text("", 12, dim: true);
    private readonly List<(Clock Clock, TextBlock Time)> _times = [];
    private readonly List<(Counter Counter, TextBlock Number)> _numbers = [];

    public CountersPage()
    {
        Title = "Counters";
        ScrollViewer.SetCanContentScroll(this, false);
        StackPanel all = new() { Margin = new Thickness(24, 16, 24, 16) };
        Button addCounter = Btn("Add a counter", SymbolRegular.Add24, () => Edit(new Counter { Name = Free("Deaths", Counters.Data.Counters.Select(c => c.Name)) }, true), true), addClock = Btn("Add a timer", SymbolRegular.Timer24, () => Edit(new Clock { Name = Free("Starting soon", Counters.Data.Clocks.Select(c => c.Name)) }, true));
        addClock.Margin = new Thickness(8, 0, 0, 0);
        DockPanel head = new(); StackPanel right = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { Guide("counters"), addCounter, addClock } };
        DockPanel.SetDock(right, Dock.Right); head.Children.Add(right);
        head.Children.Add(new StackPanel { Children = { Text("Counters", 28, bold: true), Text("Count deaths, wins or anything else, and run countdowns for your stream. Use the buttons, a shortcut, chat or an Action.", dim: true) } });
        all.Children.Add(head); _obs.Margin = new Thickness(0, 10, 0, 14); all.Children.Add(_obs); all.Children.Add(_counters); all.Children.Add(_clocks);
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = all };
        Loaded += (_, _) => { Counters.Changed += Draw; Counters.Ticked += Tick; Draw(); };
        Unloaded += (_, _) => { Counters.Changed -= Draw; Counters.Ticked -= Tick; };
    }

    private static string Free(string name, IEnumerable<string> taken) { List<string> t = taken.ToList(); string n = name; for (int i = 2; t.Contains(n, StringComparer.OrdinalIgnoreCase); i++) n = $"{name} {i}"; return n; }
    /// <summary>A small link to a feature's guide on the site.</summary>
    internal static HyperlinkButton Guide(string page) { HyperlinkButton b = new() { Content = "How it works", Icon = new SymbolIcon(SymbolRegular.BookOpen24), Padding = new Thickness(8, 4, 8, 4), VerticalAlignment = VerticalAlignment.Center }; b.Click += (_, _) => ShellHelper.OpenUrl(Discover.Url(page)); return b; }
    internal static TextBlock Text(string s, double size = 14, bool dim = false, bool bold = false)
    {
        TextBlock t = new() { Text = s, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        t.SetResourceReference(TextBlock.ForegroundProperty, dim ? "TextFillColorSecondaryBrush" : "TextFillColorPrimaryBrush"); return t;
    }
    private static Button Btn(string text, SymbolRegular? icon, Action go, bool main = false, string name = null)
    {
        Button b = new() { Content = text, Appearance = main ? ControlAppearance.Primary : ControlAppearance.Secondary };
        if (icon is { } i) b.Icon = new SymbolIcon(i);
        if (name != null) { AutomationProperties.SetName(b, name); b.ToolTip = name; }
        b.Click += (_, _) => go(); return b;
    }

    private void Draw()
    {
        _counters.Children.Clear(); _clocks.Children.Clear(); _times.Clear(); _numbers.Clear();
        foreach (Counter c in Counters.Data.Counters) _counters.Children.Add(Card(c));
        foreach (Clock c in Counters.Data.Clocks) _clocks.Children.Add(Card(c));
        bool any = Counters.Data.Counters.Count + Counters.Data.Clocks.Count > 0;
        _obs.Text = !any ? "Nothing here yet. Add a death counter, or a countdown for your starting screen."
            : Counters.ObsProblem.Length > 0 ? Counters.ObsProblem
            : Obs.Connected ? "OBS is connected. Texts update right away in the sources you picked."
            : "To show these on stream, connect OBS on the Actions page and type the name of a text source. Or point an OBS text source at the file: right-click a card and pick Show its file.";
    }
    private void Tick() { foreach ((Clock c, TextBlock t) in _times) t.Text = c.Time; foreach ((Counter c, TextBlock t) in _numbers) Show(c, t); }
    private static void Show(Counter c, TextBlock t) { t.Text = c.Value.ToString("N0"); t.FontSize = t.Text.Length > 7 ? 30 : 46; }

    private static Border Box(UIElement child, ContextMenu menu)
    {
        Border b = new() { Width = 264, Margin = new Thickness(0, 0, 12, 12), Padding = new Thickness(14, 12, 14, 14), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = child, ContextMenu = menu };
        b.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush"); b.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush"); return b;
    }
    private static DockPanel Top(string name, ContextMenu menu)
    {
        Button more = new() { Icon = new SymbolIcon(SymbolRegular.MoreHorizontal24), Appearance = ControlAppearance.Transparent, Padding = new Thickness(6, 3, 6, 3) };
        AutomationProperties.SetName(more, $"More for {name}"); more.Click += (_, _) => { menu.PlacementTarget = more; menu.IsOpen = true; };
        DockPanel d = new(); DockPanel.SetDock(more, Dock.Right); d.Children.Add(more);
        TextBlock t = Text(name, 14, bold: true); t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; t.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(t); return d;
    }
    private static void Item(ContextMenu m, string text, Action go) { MenuItem i = new() { Header = text }; i.Click += (_, _) => go(); m.Items.Add(i); }
    private static void ShowFile(string name) { try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{Counters.PathOf(name)}\""); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Showing a counter's file: {ex.Message}"); } }
    private static string Hint(params string[] parts) => string.Join(", ", parts.Where(p => !string.IsNullOrEmpty(p)));

    private Border Card(Counter c)
    {
        ContextMenu m = new();
        Item(m, "Edit", () => Edit(c, false)); Item(m, "Back to 0", () => Counters.Set(c, 0)); Item(m, "Show its file", () => ShowFile(c.Name)); m.Items.Add(new Separator());
        Item(m, "Remove", () => { Counters.Data.Counters.Remove(c); Counters.Save(keys: true); });
        TextBlock n = Text("", 46, bold: true); Show(c, n); _numbers.Add((c, n)); n.HorizontalAlignment = HorizontalAlignment.Center; n.Margin = new Thickness(0, 2, 0, 6);
        Button down = Btn("−", null, () => Counters.Add(c, -c.Step), name: $"{c.Name} down"), up = Btn("+", null, () => Counters.Add(c, c.Step), true, $"{c.Name} up");
        foreach (Button b in new[] { down, up }) { b.FontSize = 20; b.Height = 42; b.Padding = new Thickness(0, 0, 0, 3); b.HorizontalAlignment = HorizontalAlignment.Stretch; }
        down.Margin = new Thickness(0, 0, 4, 0); up.Margin = new Thickness(4, 0, 0, 0);
        Grid g = new() { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) } } }; Grid.SetColumn(up, 1); g.Children.Add(down); g.Children.Add(up);
        TextBlock hint = Text(Hint(c.Command, c.UpKey.Length > 0 ? KeyWindow.Nice(c.UpKey) : "", c.Obs.Length > 0 ? $"OBS: {c.Obs}" : ""), 12, dim: true); hint.Margin = new Thickness(0, 9, 0, 0); if (hint.Text.Length == 0) hint.Visibility = Visibility.Collapsed;
        return Box(new StackPanel { Children = { Top(c.Name, m), n, g, hint } }, m);
    }

    private Border Card(Clock c)
    {
        ContextMenu m = new();
        Item(m, "Edit", () => Edit(c, false)); Item(m, "Show its file", () => ShowFile(c.Name)); m.Items.Add(new Separator());
        Item(m, "Remove", () => { Counters.Data.Clocks.Remove(c); Counters.Save(keys: true); });
        TextBlock t = Text(c.Time, 40, bold: true); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 4, 0, 8); if (c.Done) t.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorSuccessBrush");
        _times.Add((c, t));
        WrapPanel row = new() { HorizontalAlignment = HorizontalAlignment.Center };
        void Put(Button b) { b.Margin = new Thickness(3, 0, 3, 0); row.Children.Add(b); }
        Put(Btn(c.Running ? "Pause" : c.Done ? "Again" : "Start", null, () => Counters.Toggle(c), !c.Running, $"{(c.Running ? "Pause" : "Start")} {c.Name}"));
        if (!c.Up) Put(Btn("+1 min", null, () => Counters.More(c, 60), name: $"One more minute for {c.Name}"));
        Put(Btn("Reset", null, () => Counters.Reset(c), name: $"Reset {c.Name}"));
        TextBlock hint = Text(Hint(c.Up ? "Stopwatch" : "Countdown", c.Key.Length > 0 ? KeyWindow.Nice(c.Key) : "", c.Obs.Length > 0 ? $"OBS: {c.Obs}" : "", c.Action.Length > 0 ? $"then {c.Action}" : ""), 12, dim: true); hint.Margin = new Thickness(0, 10, 0, 0);
        return Box(new StackPanel { Children = { Top(c.Name, m), t, row, hint } }, m);
    }

    private void Edit(object what, bool add) => new CounterWindow(what, add) { Owner = Window.GetWindow(this) }.ShowDialog();
}

/// <summary>The settings of one counter or timer.</summary>
internal sealed class CounterWindow : FluentWindow
{
    private readonly StackPanel _s = new() { Margin = new Thickness(24, 6, 24, 22) };

    public CounterWindow(object what, bool add)
    {
        Counter n = what as Counter; Clock c = what as Clock;
        string title = $"{(add ? "Add" : "Edit")} a {(n != null ? "counter" : "timer")}";
        Title = title; Width = 460; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
        ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.None; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MaxHeight = SystemParameters.WorkArea.Height - 20;
        DockPanel d = new(); TitleBar bar = new() { Title = title, ShowMaximize = false, ShowMinimize = false }; DockPanel.SetDock(bar, Dock.Top); d.Children.Add(bar); d.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _s });
        Content = d; ThemeHandler.ApplyTheme(); KeyWindow.Snug(this);
        TextBlock note = CountersPage.Text("", 13); note.Margin = new Thickness(0, 10, 0, 0);
        Button save = new() { Content = add ? "Add it" : "Save", Appearance = ControlAppearance.Primary, IsDefault = true, Margin = new Thickness(0, 18, 0, 0) };

        var name = Field("Name", n?.Name ?? c.Name, "");
        Func<string> text, obs, end = null, action = null, minutes = null, command = null, step = null; Func<bool> flag; string key = n?.UpKey ?? c.Key, key2 = n?.DownKey ?? "";
        if (n != null)
        {
            text = Field("What shows on stream", n.Text, "Deaths: {n}", "{n} is the number. Leave it empty for only the number.");
            command = Field("Chat command", n.Command, "!deaths", "Everyone can ask for the number. You and your mods can add + or -, a number, or reset.");
            step = Field("Goes up by", n.Step.ToString(), "1");
            Key("Shortcut to go up", $"{n.Name} up", () => key, v => key = v); Key("Shortcut to go down", $"{n.Name} down", () => key2, v => key2 = v);
            flag = Flag("Start from 0 every time I go live", n.ResetOnLive);
        }
        else
        {
            flag = Flag("Count up like a stopwatch", c.Up);
            minutes = Field("Minutes", (c.Seconds / 60.0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), "5", "For a countdown. 0.5 is half a minute.");
            text = Field("What shows on stream", c.Text, "Starting in {t}", "{t} is the time. Leave it empty for only the time.");
            end = Field("What shows when it's over", c.EndText, "Any moment now!");
            action = Choice("Then run this Action", c.Action);
            Key("Shortcut to start and pause", c.Name, () => key, v => key = v);
        }
        obs = Field("OBS text source", n?.Obs ?? c.Obs, "Its name in OBS", Obs.Connected ? "Exactly as it's called in OBS." : "Works once OBS is connected on the Actions page.");
        _s.Children.Add(note); _s.Children.Add(save);

        save.Click += (_, _) =>
        {
            string called = name().Trim(); if (called.Length > 40) called = called[..40];
            if (called.Length == 0) { note.Text = "Give it a name first."; return; }
            if (Counters.Data.Counters.Any(x => x != n && x.Name.Equals(called, StringComparison.OrdinalIgnoreCase)) || Counters.Data.Clocks.Any(x => x != c && x.Name.Equals(called, StringComparison.OrdinalIgnoreCase))) { note.Text = "You already have one with that name."; return; }
            if (n != null)
            {
                string cmd = command().Trim().Split(' ')[0]; if (cmd.Length > 0 && cmd[0] != '!') cmd = "!" + cmd; if (cmd.Length == 1) cmd = "";
                if (cmd.Length > 0 && Counters.Data.Counters.Any(x => x != n && x.Command.Equals(cmd, StringComparison.OrdinalIgnoreCase))) { note.Text = $"Another counter already uses {cmd}."; return; }
                n.Name = called; n.Text = text().Trim(); n.Command = cmd; n.Step = int.TryParse(step(), out int by) && by > 0 ? by : 1; n.UpKey = key; n.DownKey = key2; n.ResetOnLive = flag(); n.Obs = obs().Trim();
                if (add) Counters.Data.Counters.Add(n);
            }
            else
            {
                if (!double.TryParse(minutes().Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double min) || min <= 0 || min > 6000) { note.Text = "Type how many minutes, like 5."; return; }
                c.Name = called; c.Text = text().Trim(); c.EndText = end().Trim(); c.Action = action(); c.Key = key; c.Up = flag(); c.Obs = obs().Trim(); c.Seconds = Math.Max(1, (int)Math.Round(min * 60));
                if (add) Counters.Data.Clocks.Add(c);
            }
            Counters.Save(keys: true); Close();
        };
    }

    private void Label(string text) { TextBlock t = CountersPage.Text(text, 13, bold: true); t.Margin = new Thickness(0, 12, 0, 4); _s.Children.Add(t); }
    private Func<string> Field(string label, string value, string hint, string help = null)
    {
        Label(label); Wpf.Ui.Controls.TextBox b = new() { Text = value ?? "", PlaceholderText = hint, MaxLength = 120 }; AutomationProperties.SetName(b, label); _s.Children.Add(b);
        if (help != null) { TextBlock t = CountersPage.Text(help, 12, dim: true); t.Margin = new Thickness(0, 3, 0, 0); _s.Children.Add(t); }
        return () => b.Text;
    }
    private Func<bool> Flag(string label, bool on) { ToggleSwitch t = new() { Content = label, IsChecked = on, Margin = new Thickness(0, 14, 0, 0) }; _s.Children.Add(t); return () => t.IsChecked == true; }
    private Func<string> Choice(string label, string value)
    {
        List<string> names = ActionEngine.Data.Actions.Select(a => a.Name).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToList();
        if (!string.IsNullOrEmpty(value) && !names.Contains(value)) names.Add(value);
        Label(label); ComboBox b = new() { ItemsSource = names.Prepend("Nothing").ToList(), SelectedItem = string.IsNullOrEmpty(value) ? "Nothing" : value }; AutomationProperties.SetName(b, label); _s.Children.Add(b);
        return () => b.SelectedIndex <= 0 ? "" : (string)b.SelectedItem;
    }
    private void Key(string label, string what, Func<string> get, Action<string> set)
    {
        string Now() => string.IsNullOrEmpty(get()) ? "None" : KeyWindow.Nice(get());
        DockPanel d = new() { Margin = new Thickness(0, 12, 0, 0) }; Button b = new() { Content = Now(), MinWidth = 130 }; AutomationProperties.SetName(b, label); DockPanel.SetDock(b, Dock.Right);
        b.Click += (_, _) => { string k = KeyWindow.Ask(what); if (k != null) { set(k); b.Content = Now(); } };
        TextBlock t = CountersPage.Text(label, 13, bold: true); t.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(b); d.Children.Add(t); _s.Children.Add(d);
    }
}
