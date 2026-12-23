using Microsoft.Win32;
using Newtonsoft.Json;
using Streamify.Util.Core.Actions;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxResult = System.Windows.MessageBoxResult;
using MenuItem = System.Windows.Controls.MenuItem;
using ListView = System.Windows.Controls.ListView;
using PasswordBox = System.Windows.Controls.PasswordBox;

namespace Streamify.Views.WPFUI.Pages;

/// <summary>The Actions editor: build automations, watch the event feed, keep variables and connect OBS.</summary>
public partial class ActionsPage : Page
{
    private string _tab = "actions";
    private StreamAction _sel;
    private readonly DispatcherTimer _saveSoon = new() { Interval = TimeSpan.FromMilliseconds(600) };

    public ActionsPage()
    {
        InitializeComponent();
        _saveSoon.Tick += (_, _) => { _saveSoon.Stop(); ActionEngine.Save(); Hotkeys.Register(); };
        foreach (var (id, label) in new[] { ("actions", "Actions"), ("feed", "Event feed"), ("vars", "Variables"), ("obs", "OBS"), ("api", "Stream Deck & API") })
        {
            var b = new Button { Content = label, Margin = new Thickness(0, 0, 6, 0), Tag = id, Padding = new Thickness(14, 6, 14, 6) };
            b.Click += (_, _) => { _tab = id; Draw(); };
            Tabs.Children.Add(b);
        }
        Loaded += (_, _) => { _sel ??= ActionEngine.Data.Actions.FirstOrDefault(); Draw(); };
        Unloaded += (_, _) => { if (_saveSoon.IsEnabled) { _saveSoon.Stop(); ActionEngine.Save(); Hotkeys.Register(); } };
    }

    private void Changed() { _saveSoon.Stop(); _saveSoon.Start(); }

    private void Draw()
    {
        foreach (Button b in Tabs.Children) b.Appearance = (string)b.Tag == _tab ? ControlAppearance.Primary : ControlAppearance.Transparent;
        Body.Children.Clear(); Body.ColumnDefinitions.Clear();
        switch (_tab)
        {
            case "feed": Body.Children.Add(FeedView()); break;
            case "vars": Body.Children.Add(Scroll(VarsView())); break;
            case "obs": Body.Children.Add(Scroll(ObsView())); break;
            case "api": Body.Children.Add(Scroll(ApiView())); break;
            default: ActionsView(); break;
        }
    }

    // ---------- helpers ----------
    private static ScrollViewer Scroll(UIElement e) => new() { Content = e, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private static TextBlock H(string t, double size = 16) => new() { Text = t, FontSize = size, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 6) };
    private static TextBlock Note(string t) { var x = new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) }; x.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush"); return x; }
    private static Card Card(UIElement c) => new() { Content = c, Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(14) };
    private static StackPanel Row(params UIElement[] kids) { var s = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) }; foreach (var k in kids) if (k != null) s.Children.Add(k); return s; }
    private static Button Btn(string text, Action click, bool primary = false) { var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 0), Appearance = primary ? ControlAppearance.Primary : ControlAppearance.Secondary }; b.Click += (_, _) => click(); return b; }

    private TextBox Field(string value, string hint, Action<string> set, double width = 0)
    {
        var t = new TextBox { Text = value ?? "", PlaceholderText = hint ?? "", Margin = new Thickness(0, 0, 6, 0) };
        if (width > 0) t.Width = width; else t.MinWidth = 160;
        t.TextChanged += (_, _) => { set(t.Text); Changed(); };
        return t;
    }

    private ComboBox Pick(IEnumerable<(string id, string label)> items, string value, Action<string> set, double width = 220)
    {
        var c = new ComboBox { Width = width, Margin = new Thickness(0, 0, 6, 0) };
        foreach (var (id, label) in items) c.Items.Add(new ComboBoxItem { Content = label, Tag = id });
        c.SelectedItem = c.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == value) ?? (c.Items.Count > 0 ? c.Items[0] : null);
        c.SelectionChanged += (_, _) => { if (c.SelectedItem is ComboBoxItem i) { set((string)i.Tag); Changed(); } };
        return c;
    }

    private static IEnumerable<(string, string)> Grouped(Catalog.Kind[] kinds) => kinds.Select(k => (k.Id, $"{k.Group}: {k.Name}"));

    // ---------- the actions list and editor ----------
    private void AddTemplate(string id) { var a = ActionEngine.Template(id); ActionEngine.Data.Actions.Add(a); _sel = a; Changed(); Draw(); }

    /// <summary>First visit: a gallery of ready-made actions instead of an empty list.</summary>
    private UIElement Gallery(bool firstTime)
    {
        var s = new StackPanel();
        if (firstTime)
        {
            s.Children.Add(new TextBlock { Text = "Start with one of these", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            s.Children.Add(Note("Each one is a working action you can change. Or start from scratch."));
        }
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Margin = new Thickness(0, 8, 0, 8) };
        grid.SizeChanged += (_, e) => { int n = e.NewSize.Width < 860 ? 2 : 4; if (grid.Columns != n) grid.Columns = n; };
        foreach (var (id, name, blurb, icon) in ActionEngine.Templates)
        {
            var c = new CardAction { Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(14), VerticalAlignment = VerticalAlignment.Stretch, IsChevronVisible = false };
            if (Enum.TryParse<SymbolRegular>(icon, out var sym)) c.Icon = new SymbolIcon { Symbol = sym, FontSize = 26 };
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, FontSize = 14 });
            body.Children.Add(Note(blurb));
            c.Content = body;
            c.Click += (_, _) => AddTemplate(id);
            grid.Children.Add(c);
        }
        s.Children.Add(grid);
        if (firstTime) s.Children.Add(Row(Btn("+ Start from scratch", () => { var a = new StreamAction(); a.Triggers.Add(new ActionTrigger()); a.Steps.Add(new ActionStep()); ActionEngine.Data.Actions.Add(a); _sel = a; Changed(); Draw(); }, true), Btn("Import a file", Import)));
        return s;
    }

    private void ActionsView()
    {
        if (ActionEngine.Data.Actions.Count == 0) { Body.Children.Add(Scroll(Gallery(true))); return; }
        Body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(290) });
        Body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = new DockPanel { Margin = new Thickness(0, 0, 14, 0) };
        var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        tools.Children.Add(Btn("+ New", () => { var a = new StreamAction(); a.Triggers.Add(new ActionTrigger()); a.Steps.Add(new ActionStep()); ActionEngine.Data.Actions.Add(a); _sel = a; Changed(); Draw(); }, true));
        var tpl = new Button { Content = "Templates", Margin = new Thickness(0, 0, 6, 0) };
        tpl.Click += (_, _) =>
        {
            var m = new ContextMenu();
            foreach (var (id, name, _, _) in ActionEngine.Templates) { var mi = new MenuItem { Header = name }; mi.Click += (_, _) => AddTemplate(id); m.Items.Add(mi); }
            m.PlacementTarget = tpl; m.IsOpen = true;
        };
        tools.Children.Add(tpl);
        tools.Children.Add(Btn("Import", Import)); tools.Children.Add(Btn("Export", Export));
        DockPanel.SetDock(tools, Dock.Top); left.Children.Add(tools);
        var list = new StackPanel();
        foreach (var a in ActionEngine.Data.Actions.OrderBy(x => x.Group).ThenBy(x => x.Name))
        {
            var item = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(12, 9, 12, 9), Appearance = a == _sel ? ControlAppearance.Primary : ControlAppearance.Secondary };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = (a.Enabled ? "" : "⏸ ") + a.Name, FontWeight = FontWeights.SemiBold });
            sp.Children.Add(new TextBlock { Text = string.Join(" · ", a.Triggers.Select(t => Catalog.Name(Catalog.Triggers, t.Kind) + (string.IsNullOrWhiteSpace(t.Value) ? "" : " " + t.Value)).Take(2)), FontSize = 11, Opacity = 0.75, TextTrimming = TextTrimming.CharacterEllipsis });
            item.Content = sp;
            item.Click += (_, _) => { _sel = a; Draw(); };
            list.Children.Add(item);
        }
        left.Children.Add(Scroll(list));
        Grid.SetColumn(left, 0); Body.Children.Add(left);
        var right = Scroll(_sel == null ? Note("Pick an action on the left, or make a new one.") : Editor(_sel));
        Grid.SetColumn(right, 1); Body.Children.Add(right);
    }

    private UIElement Editor(StreamAction a)
    {
        var s = new StackPanel();
        var head = new DockPanel();
        var acts = Row(Btn("▶ Test", async () => await ActionEngine.Test(a), true), Btn("Duplicate", () => { var c = JsonConvert.DeserializeObject<StreamAction>(JsonConvert.SerializeObject(a)); c.Id = Guid.NewGuid().ToString("N"); c.Name += " (copy)"; ActionEngine.Data.Actions.Add(c); _sel = c; Changed(); Draw(); }),
            Btn("Delete", () => { if (System.Windows.MessageBox.Show($"Delete \"{a.Name}\"?", "Streamify", MessageBoxButton.YesNo) == MessageBoxResult.Yes) { ActionEngine.Data.Actions.Remove(a); _sel = ActionEngine.Data.Actions.FirstOrDefault(); Changed(); Draw(); } }));
        DockPanel.SetDock(acts, Dock.Right); head.Children.Add(acts);
        var name = Field(a.Name, "Name", v => a.Name = v); name.FontSize = 18; head.Children.Add(name);
        s.Children.Add(head);
        var on = new ToggleSwitch { Content = "On", IsChecked = a.Enabled, Margin = new Thickness(0, 8, 16, 0) }; on.Click += (_, _) => { a.Enabled = on.IsChecked == true; Changed(); };
        var one = new ToggleSwitch { Content = "One at a time (wait for the last run to finish)", IsChecked = a.OneAtATime, Margin = new Thickness(0, 8, 0, 0) }; one.Click += (_, _) => { a.OneAtATime = one.IsChecked == true; Changed(); };
        s.Children.Add(Row(on, one));
        s.Children.Add(Row(new TextBlock { Text = "Cooldown (seconds)", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }, Field(a.CooldownSeconds.ToString(), "0", v => a.CooldownSeconds = int.TryParse(v, out int n) ? Math.Max(0, n) : 0, 80),
            new TextBlock { Text = "per viewer", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) }, Field(a.UserCooldownSeconds.ToString(), "0", v => a.UserCooldownSeconds = int.TryParse(v, out int n) ? Math.Max(0, n) : 0, 80),
            new TextBlock { Text = "Group", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) }, Field(a.Group, "optional", v => a.Group = v, 140)));
        s.Children.Add(new TextBlock { Text = $"Ran {a.Runs} time{(a.Runs == 1 ? "" : "s")}{(a.Runs > 0 ? $", last at {a.LastRun:MMM d h:mm tt}" : "")}", Opacity = 0.6, FontSize = 12, Margin = new Thickness(0, 2, 0, 6) });

        // triggers
        s.Children.Add(H("When any of these happen"));
        var trig = new StackPanel();
        foreach (var t in a.Triggers.ToList())
        {
            var k = Catalog.Find(Catalog.Triggers, t.Kind);
            var row = Row(Pick(Grouped(Catalog.Triggers), t.Kind, v => { t.Kind = v; Draw(); }, 270));
            if (!string.IsNullOrEmpty(k?.ValueHint) && !k.ValueHint.StartsWith("(")) row.Children.Add(Field(t.Value, k.ValueHint, v => t.Value = v, 260));
            else if (!string.IsNullOrEmpty(k?.ValueHint)) row.Children.Add(Note(k.ValueHint.Trim('(', ')')));
            if (t.Kind is "command" or "keyword" or "anychat" or "firstchat")
                row.Children.Add(Pick(new[] { ("everyone", "Everyone"), ("subs", "Subs and up"), ("vips", "VIPs and up"), ("mods", "Mods and you"), ("broadcaster", "Only you") }, t.Who, v => t.Who = v, 150));
            row.Children.Add(Btn("✕", () => { a.Triggers.Remove(t); Changed(); Draw(); }));
            trig.Children.Add(row);
        }
        s.Children.Add(Card(trig));
        s.Children.Add(Row(Btn("+ Add a trigger", () => { a.Triggers.Add(new ActionTrigger()); Changed(); Draw(); })));

        // steps
        s.Children.Add(H("Do these, in order"));
        var steps = new StackPanel();
        for (int i = 0; i < a.Steps.Count; i++)
        {
            var st = a.Steps[i]; int idx = i;
            var k = Catalog.Find(Catalog.Steps, st.Kind);
            var top = Row(new TextBlock { Text = $"{i + 1}.", Width = 22, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.6 }, Pick(Grouped(Catalog.Steps), st.Kind, v => { st.Kind = v; Draw(); }, 300));
            var en = new CheckBox { IsChecked = st.Enabled, Content = "On", Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center }; en.Click += (_, _) => { st.Enabled = en.IsChecked == true; Changed(); };
            top.Children.Add(en);
            top.Children.Add(Btn("↑", () => { if (idx > 0) { (a.Steps[idx - 1], a.Steps[idx]) = (a.Steps[idx], a.Steps[idx - 1]); Changed(); Draw(); } }));
            top.Children.Add(Btn("↓", () => { if (idx < a.Steps.Count - 1) { (a.Steps[idx + 1], a.Steps[idx]) = (a.Steps[idx], a.Steps[idx + 1]); Changed(); Draw(); } }));
            top.Children.Add(Btn("✕", () => { a.Steps.Remove(st); Changed(); Draw(); }));
            var box = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            box.Children.Add(top);
            var fields = new WrapPanel { Margin = new Thickness(22, 2, 0, 0) };
            if (!string.IsNullOrEmpty(k?.ValueHint)) fields.Children.Add(Field(st.A, k.ValueHint, v => st.A = v, st.Kind is "chat" or "reply" or "chatrandom" or "announce" or "tts" or "webhook" ? 520 : 260));
            if (!string.IsNullOrEmpty(k?.BHint)) fields.Children.Add(Field(st.B, k.BHint, v => st.B = v, st.Kind == "webhook" ? 520 : 200));
            if (!string.IsNullOrEmpty(k?.CHint)) fields.Children.Add(Field(st.C, k.CHint, v => st.C = v, 200));
            if (st.Kind == "sound") fields.Children.Add(Btn("Browse…", () => { var d = new OpenFileDialog { Filter = "Sounds|*.mp3;*.wav;*.ogg;*.m4a" }; if (d.ShowDialog() == true) { st.A = d.FileName; Changed(); Draw(); } }));
            if (st.Kind == "program") fields.Children.Add(Btn("Browse…", () => { var d = new OpenFileDialog(); if (d.ShowDialog() == true) { st.A = d.FileName; Changed(); Draw(); } }));
            if (st.Kind == "obsscene" && Obs.Connected) fields.Children.Add(Btn("Pick a scene…", async () => { try { var list = await Obs.Scenes(); var m = new ContextMenu(); foreach (string sc in list) { var mi = new MenuItem { Header = sc }; mi.Click += (_, _) => { st.A = sc; Changed(); Draw(); }; m.Items.Add(mi); } m.IsOpen = true; } catch (Exception e) { System.Windows.MessageBox.Show(e.Message); } }));
            box.Children.Add(fields);
            steps.Children.Add(box);
        }
        s.Children.Add(Card(steps));
        s.Children.Add(Row(Btn("+ Add a step", () => { a.Steps.Add(new ActionStep()); Changed(); Draw(); })));
        s.Children.Add(H("Words you can use in messages", 13));
        s.Children.Add(Note(string.Join("   ", ActionEngine.Variables) + "\n%input% is what the viewer typed after the command. %random:1-6% rolls a number. %global:deaths% reads a variable."));
        return s;
    }

    private void Import()
    {
        var d = new OpenFileDialog { Filter = "Streamify actions|*.json" };
        if (d.ShowDialog() != true) return;
        try
        {
            var f = JsonConvert.DeserializeObject<ActionsFile>(File.ReadAllText(d.FileName));
            int n = 0;
            foreach (var a in f?.Actions ?? new List<StreamAction>()) { a.Id = Guid.NewGuid().ToString("N"); a.Runs = 0; ActionEngine.Data.Actions.Add(a); n++; }
            Changed(); Draw();
            System.Windows.MessageBox.Show($"Imported {n} action{(n == 1 ? "" : "s")}.", "Streamify");
        }
        catch (Exception e) { System.Windows.MessageBox.Show("That file isn't a Streamify actions file: " + e.Message, "Streamify"); }
    }

    private void Export()
    {
        var d = new SaveFileDialog { Filter = "Streamify actions|*.json", FileName = "streamify-actions.json" };
        if (d.ShowDialog() != true) return;
        File.WriteAllText(d.FileName, JsonConvert.SerializeObject(new ActionsFile { Actions = ActionEngine.Data.Actions }, Formatting.Indented));
    }

    // ---------- feed ----------
    private UIElement FeedView()
    {
        var d = new DockPanel();
        d.Children.Add(Row(Btn("Clear", () => ActionEngine.Feed.Clear()), Note("   Follows, subs, cheers, raids, redemptions, songs and every action that ran, newest first.")));
        DockPanel.SetDock(d.Children[0], Dock.Top);
        var list = new ListView { ItemsSource = ActionEngine.Feed };
        var tpl = new DataTemplate();
        var sp = new FrameworkElementFactory(typeof(StackPanel)); sp.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal); sp.SetValue(MarginProperty, new Thickness(0, 3, 0, 3));
        FrameworkElementFactory T(string path, double w, double op, bool bold = false) { var f = new FrameworkElementFactory(typeof(TextBlock)); f.SetBinding(TextBlock.TextProperty, new Binding(path)); if (w > 0) f.SetValue(WidthProperty, w); f.SetValue(OpacityProperty, op); if (bold) f.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold); f.SetValue(MarginProperty, new Thickness(0, 0, 10, 0)); return f; }
        sp.AppendChild(T("Time", 90, 0.6)); sp.AppendChild(T("Icon", 24, 1)); sp.AppendChild(T("Text", 0, 1, true)); sp.AppendChild(T("Detail", 0, 0.65));
        tpl.VisualTree = sp; list.ItemTemplate = tpl;
        d.Children.Add(list);
        return d;
    }

    // ---------- variables ----------
    private UIElement VarsView()
    {
        var s = new StackPanel();
        s.Children.Add(Note("Variables remember things between actions and restarts: a death counter, a quote of the day, a running total. Use them in messages as %global:name%."));
        foreach (var kv in ActionEngine.Data.Globals.ToList())
        {
            string key = kv.Key;
            s.Children.Add(Row(new TextBlock { Text = key, Width = 180, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold }, Field(kv.Value, "value", v => ActionEngine.Data.Globals[key] = v, 300),
                Btn("Remove", () => { ActionEngine.Data.Globals.Remove(key); Changed(); Draw(); })));
        }
        var nk = new TextBox { PlaceholderText = "new variable name", Width = 180, Margin = new Thickness(0, 0, 6, 0) };
        s.Children.Add(Row(nk, Btn("Add", () => { string k = nk.Text.Trim().Replace(" ", "_"); if (k.Length > 0 && !ActionEngine.Data.Globals.ContainsKey(k)) { ActionEngine.Data.Globals[k] = "0"; Changed(); Draw(); } })));
        return Card(s);
    }

    // ---------- OBS ----------
    private UIElement ObsView()
    {
        var d = ActionEngine.Data;
        var s = new StackPanel();
        var status = new TextBlock { Text = Obs.Status, FontWeight = FontWeights.SemiBold, Foreground = Obs.Connected ? Brushes.MediumSeaGreen : Brushes.Gray, Margin = new Thickness(0, 0, 0, 8) };
        Action<string> onStatus = m => Dispatcher.BeginInvoke(() => { status.Text = m; status.Foreground = Obs.Connected ? Brushes.MediumSeaGreen : Brushes.Gray; });
        Obs.StatusChanged += onStatus; status.Unloaded += (_, _) => Obs.StatusChanged -= onStatus;
        s.Children.Add(status);
        s.Children.Add(Note("In OBS: Tools, WebSocket Server Settings, tick “Enable WebSocket server”, then “Show Connect Info” for the port and password."));
        var pass = new PasswordBox { Password = d.ObsPassword, Width = 240, Margin = new Thickness(0, 0, 6, 0) };
        pass.PasswordChanged += (_, _) => { d.ObsPassword = pass.Password; Changed(); };
        s.Children.Add(Row(Field(d.ObsHost, "Host", v => d.ObsHost = v, 160), Field(d.ObsPort.ToString(), "Port", v => d.ObsPort = int.TryParse(v, out int p) ? p : 4455, 90), pass));
        var auto = new ToggleSwitch { Content = "Connect when Streamify starts", IsChecked = d.ObsAutoConnect, Margin = new Thickness(0, 8, 0, 8) }; auto.Click += (_, _) => { d.ObsAutoConnect = auto.IsChecked == true; Changed(); };
        s.Children.Add(auto);
        s.Children.Add(Row(Btn("Connect", async () => { ActionEngine.Save(); string err = await Obs.ConnectAsync(d.ObsHost, d.ObsPort, d.ObsPassword); if (err != null) System.Windows.MessageBox.Show(err, "Streamify"); }, true), Btn("Disconnect", Obs.Disconnect)));
        s.Children.Add(Note("Works with OBS Studio 28 and newer (WebSocket 5). Once connected, steps can switch scenes, show and hide sources, change text, mute audio, toggle filters, record and save replays, and the “OBS switched scene” trigger fires."));
        return Card(s);
    }

    // ---------- API ----------
    private UIElement ApiView()
    {
        var s = new StackPanel();
        s.Children.Add(H("Run actions from a Stream Deck, Touch Portal or a script", 15));
        s.Children.Add(Note("Streamify's local WebSocket (the same one the Stream Deck plugin and the local overlay use) takes a run_action command. Give an action the trigger “Called from a Stream Deck or the local API”, or run any action by its name:"));
        var code = new System.Windows.Controls.TextBox { Text = "{\"action\":\"run_action\",\"data\":{\"name\":\"BRB scene\"}}\n{\"action\":\"list_actions\"}", IsReadOnly = true, FontFamily = new FontFamily("Cascadia Mono, Consolas"), Padding = new Thickness(10), TextWrapping = TextWrapping.Wrap };
        s.Children.Add(code);
        s.Children.Add(Note("Send it to ws://127.0.0.1:<port>/ (the port is under Settings, Web server). If you set a web server password, include \"password\" in the message."));
        s.Children.Add(H("Hardware and voice", 15));
        s.Children.Add(Note("Stream Deck: use a “Website” or WebSocket plugin button pointing at the command above, or give the action a keyboard shortcut trigger and press it with the Hotkey button. Touch Portal, Loupedeck, Macro Deck and VoiceAttack can all send keyboard shortcuts too."));
        return Card(s);
    }
}
