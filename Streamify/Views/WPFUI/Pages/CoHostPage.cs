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

/// <summary>The co-host: how the room feels, the DJ, voice control and the moments of the stream.</summary>
public sealed class CoHostPage : Page
{
    private readonly RoomLine _line = new() { Height = 74, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _mood = CountersPage.Text("", 24, bold: true), _rate = CountersPage.Text("", 12, dim: true), _dj = CountersPage.Text("", 12, dim: true), _voice = CountersPage.Text("", 12, dim: true), _heard = CountersPage.Text("", 13);
    private readonly StackPanel _moments = new(), _lists = new();
    private readonly WrapPanel _parts = new() { Margin = new Thickness(0, 12, 0, 0) }; private readonly TextBlock _planNow = CountersPage.Text("", 13, bold: true); private readonly Button _planNext = new() { Appearance = ControlAppearance.Primary }, _planEnd = new() { Content = "End the plan", Margin = new Thickness(8, 0, 0, 0) }; private readonly System.Windows.Threading.DispatcherTimer _planTick = new() { Interval = TimeSpan.FromSeconds(1) };
    private StreamLog _shown; // an older stream, or null for the one that's on
    private string _listsNow;

    public CoHostPage()
    {
        Title = "Co-host"; ScrollViewer.SetCanContentScroll(this, false);
        CoHostSettings s = CoHost.Current;
        StackPanel all = new() { Margin = new Thickness(24, 16, 24, 16), MaxWidth = 980, HorizontalAlignment = HorizontalAlignment.Left };
        DockPanel top = new(); HyperlinkButton guide = CountersPage.Guide("co-host"); DockPanel.SetDock(guide, Dock.Right); top.Children.Add(guide); top.Children.Add(CountersPage.Text("Co-host", 28, bold: true)); all.Children.Add(top);
        all.Children.Add(Gap(CountersPage.Text("An extra pair of hands while you're live. It reads the room, picks the music, does what you say and keeps the good parts. It all happens on this PC.", dim: true), 2, 14));

        // the room and the DJ
        StackPanel room = new() { Children = { Head("The room right now"), _mood, _rate, _line } };
        StackPanel dj = new() { Children = { Switch("Let the co-host pick songs by mood", s.Dj, v => { s.Dj = v; CoHost.Save(); }), Gap(CountersPage.Text("Near the end of a song it adds one from your favorites that fits how chat feels. Song requests always go first.", 12, dim: true), 4, 4), _lists, _rules, Gap(Switch("Let chat vote between three", s.Vote, v => { s.Vote = v; CoHost.Save(); }, "Chat types 1, 2 or 3. The Crowd stage overlay shows it on stream"), 12), Gap(_dj, 10) } };
        all.Children.Add(Two(Card(room), Card(dj)));

        // the plan
        Button edit = new() { Content = "Edit the plan", Icon = new SymbolIcon(SymbolRegular.Edit24), Margin = new Thickness(8, 0, 0, 0) }; edit.Click += (_, _) => { new PlanWindow { Owner = Window.GetWindow(this) }.ShowDialog(); Session.Set("plan.seen", "1"); }; _planEnd.Click += (_, _) => Plan.Stop(); _planNext.Click += async (_, _) => { _planNext.IsEnabled = false; try { await Plan.Next(); } finally { _planNext.IsEnabled = true; } };
        all.Children.Add(Card(new StackPanel { Children = { Head("Stream plan"), CountersPage.Text("The parts of your stream, in order. One press changes the music, the OBS scene, the timer and song requests together.", 12, dim: true), _parts, Gap(_planNow, 10), Gap(new WrapPanel { Children = { _planNext, _planEnd, edit } }, 12), Gap(Switch("Start it when I go live", Plan.Data.OnLive, v => { Plan.Data.OnLive = v; Plan.Save(); }), 12) } }));

        // voice
        Wpf.Ui.Controls.TextBox wake = new() { Text = s.Wake, Width = 180, MaxLength = 30, PlaceholderText = "Streamify" }; AutomationProperties.SetName(wake, "The word it listens for");
        wake.LostFocus += (_, _) => { string w = Voice.Plain(wake.Text); wake.Text = w.Length > 1 ? w : "Streamify"; if (s.Wake != wake.Text) { s.Wake = wake.Text; CoHost.Save(); } };
        ComboBox sure = Pick("How sure it has to be", [("60", "Relaxed"), ("70", "Normal"), ("82", "Strict")], s.Sure.ToString(), v => { s.Sure = int.Parse(v); CoHost.Save(); });
        Button what = new() { Content = "What can I say?", VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 6, 8, 0) }; what.Click += (_, _) => new SayWindow { Owner = Window.GetWindow(this) }.ShowDialog();
        Button teach = new() { Content = "Teach it my voice", Icon = new SymbolIcon(SymbolRegular.Mic24), Appearance = ControlAppearance.Primary, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 6, 8, 0) }; teach.Click += (_, _) => { new TeachWindow { Owner = Window.GetWindow(this) }.ShowDialog(); OnVoice(); };
        Button own = new() { Content = "My own commands", Icon = new SymbolIcon(SymbolRegular.Add24), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 6, 0, 0) }; own.Click += (_, _) => { new OwnWindow { Owner = Window.GetWindow(this) }.ShowDialog(); OnVoice(); };
        // hold to talk: the next key or mouse button that's pressed becomes the one
        Button hold = new(), clear = new() { Content = "Always listen", Margin = new Thickness(8, 0, 0, 0) }; bool waiting = false; void Label() { hold.Content = waiting ? "Press a key or mouse button…" : s.Hold > 0 ? $"Hold {Voice.KeyName(s.Hold)} to talk" : "Hold a key to talk instead"; clear.Visibility = s.Hold > 0 && !waiting ? Visibility.Visible : Visibility.Collapsed; _wakeBox.Visibility = s.Hold > 0 ? Visibility.Collapsed : Visibility.Visible; }
        void Take(int k) { waiting = false; if (k > 0) { s.Hold = k; CoHost.Save(); } Label(); OnVoice(); }
        hold.Click += (_, _) => { waiting = true; Label(); hold.Focus(); }; clear.Click += (_, _) => { s.Hold = 0; CoHost.Save(); Label(); OnVoice(); }; hold.LostKeyboardFocus += (_, _) => { if (waiting) Take(0); };
        hold.PreviewKeyDown += (_, e) => { if (!waiting) return; e.Handled = true; System.Windows.Input.Key k = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key; Take(k == System.Windows.Input.Key.Escape ? 0 : System.Windows.Input.KeyInterop.VirtualKeyFromKey(k)); };
        hold.PreviewMouseDown += (_, e) => { if (!waiting) return; int b = e.ChangedButton switch { System.Windows.Input.MouseButton.Middle => 4, System.Windows.Input.MouseButton.XButton1 => 5, System.Windows.Input.MouseButton.XButton2 => 6, _ => 0 }; if (b > 0) { e.Handled = true; Take(b); } };
        _wrong.Click += (_, _) => Voice.Wrong();
        _wakeBox = Named("It listens for", wake); WrapPanel row = new() { Margin = new Thickness(0, 6, 0, 0), Children = { _wakeBox, Named("How sure it has to be", sure), what, teach, own } };
        StackPanel voice = new() { Children = { Switch("Do what I say", s.Voice, v => { s.Voice = v; CoHost.Save(); }), Gap(CountersPage.Text("\"Streamify, skip this song.\" \"Streamify, add a death.\" Hands stay on the game. It listens on this PC without the internet, only knows the commands on its list, and never records or sends anything. Teach it your voice and it hears you much better, in any language.", 12, dim: true), 4), row,
            Gap(Switch("Show a pop-up when it hears me", s.VoicePop, v => { s.VoicePop = v; CoHost.Save(); }), 10), Gap(new WrapPanel { Children = { hold, clear } }, 12), Gap(CountersPage.Text("With a key, it only hears you while you hold it, and you don't need the word in front. Good for a loud room or while your game is on speakers.", 12, dim: true), 4), Gap(new MicPicker(), 14), Gap(_voice, 12), _heard, Gap(_wrong, 8) } };
        Label(); all.Children.Add(Card(voice));

        // moments
        Button mark = new() { Content = "Mark this moment", Icon = new SymbolIcon(SymbolRegular.Pin24), Appearance = ControlAppearance.Primary }; ToggleSwitch poster = Switch("Tell me when a stream's poster is ready", s.Poster, v => { s.Poster = v; CoHost.Save(); }); mark.Click += (_, _) => { _shown = null; Moments.Mark("Marked by hand"); };
        StackPanel keep = new() { Children = { Head("Moments"), CountersPage.Text("Every song and every highlight of the stream, with the time it happened. Afterward, paste it under your video as YouTube chapters.", 12, dim: true),
            Gap(Switch("Mark it by itself when chat goes wild", s.AutoMark, v => { s.AutoMark = v; CoHost.Save(); }), 10), Gap(Switch("Bring back memories in chat", s.Memories, v => { s.Memories = v; CoHost.Save(); }, "When a song comes on, chat hears what happened the last time it played"), 8), Gap(Switch("Mods can type !moment", s.ModsMark, v => { s.ModsMark = v; CoHost.Save(); }), 8),
            Gap(Switch("Save the OBS replay for each one", s.Replay, v => { s.Replay = v; CoHost.Save(); }, "Needs OBS connected on the Actions page, with the replay buffer running"), 8), Gap(poster, 8), Gap(new WrapPanel { Children = { mark } }, 12), _moments } };
        all.Children.Add(Card(keep));

        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = all };
        Loaded += (_, _) => { Room.Changed += OnRoom; Voice.Changed += OnVoice; Moments.Changed += DrawMoments; Favorites.Changed += DrawLists; Follow.Changed += DrawRules; Plan.Changed += DrawPlan; _planTick.Tick += PlanTime; _planTick.Start(); DrawPlan(); _listsNow = null; DrawLists(); DrawRules(); OnRoom(); OnVoice(); DrawMoments(); };
        Unloaded += (_, _) => { Room.Changed -= OnRoom; Voice.Changed -= OnVoice; Moments.Changed -= DrawMoments; Favorites.Changed -= DrawLists; Follow.Changed -= DrawRules; Plan.Changed -= DrawPlan; _planTick.Tick -= PlanTime; _planTick.Stop(); };
    }

    private void DrawPlan()
    {
        _parts.Children.Clear(); for (int i = 0; i < Plan.Data.Parts.Count; i++) { int n = i; Button b = new() { Content = Plan.Data.Parts[i].Name, Margin = new Thickness(0, 0, 6, 6), Appearance = i == Plan.Data.At ? ControlAppearance.Primary : ControlAppearance.Secondary }; AutomationProperties.SetName(b, $"Go to {Plan.Data.Parts[i].Name}{(i == Plan.Data.At ? ", on now" : "")}"); b.Click += (_, _) => _ = Plan.Go(n); _parts.Children.Add(b); }
        Part next = Plan.Data.Parts.ElementAtOrDefault(Plan.Data.At + 1); _planNext.Content = Plan.Now == null ? "Start the stream" : next != null ? $"Next: {next.Name}" : "Finish"; _planNext.IsEnabled = Plan.Data.Parts.Count > 0; _planEnd.Visibility = Plan.Now != null ? Visibility.Visible : Visibility.Collapsed; PlanTime(null, null);
    }
    private void PlanTime(object sender, EventArgs e) { _planNow.Text = Plan.Now is not { } p ? "" : Plan.Problem.Length > 0 ? Plan.Problem : Plan.Left is { } l ? l > TimeSpan.Zero ? $"{p.Name}, {(int)l.TotalMinutes}:{l:ss} left." : $"{p.Name}, time's up." : $"{p.Name} is on."; _planNow.Visibility = _planNow.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }

    // ----- small pieces -----
    private static TextBlock Head(string t) => CountersPage.Text(t, 15, bold: true);
    private static T Gap<T>(T e, double top, double bottom = 0) where T : FrameworkElement { e.Margin = new Thickness(0, top, 0, bottom); return e; }
    private static ToggleSwitch Switch(string text, bool on, Action<bool> set, string tip = null) { ToggleSwitch t = new() { Content = text, IsChecked = on, ToolTip = tip }; t.Click += (_, _) => set(t.IsChecked == true); return t; }
    private static Border Card(UIElement child)
    {
        Border b = new() { Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(18, 14, 18, 16), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = child };
        b.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush"); b.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush"); return b;
    }
    private static Grid Two(Border a, Border b) { Grid g = new() { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() } }; a.Margin = new Thickness(0, 0, 6, 12); b.Margin = new Thickness(6, 0, 0, 12); Grid.SetColumn(b, 1); g.Children.Add(a); g.Children.Add(b); return g; }
    private static StackPanel Named(string label, FrameworkElement e) => new() { Margin = new Thickness(0, 6, 14, 0), Children = { CountersPage.Text(label, 12, dim: true), Gap(e, 4) } };
    private static ComboBox Pick(string name, (string Id, string Text)[] opts, string now, Action<string> set)
    {
        ComboBox c = new() { Width = 180 }; AutomationProperties.SetName(c, name);
        foreach ((string id, string text) in opts) c.Items.Add(new ComboBoxItem { Content = text, Tag = id, IsSelected = id == now });
        if (c.SelectedIndex < 0) c.SelectedIndex = 0;
        c.SelectionChanged += (_, _) => { if (c.SelectedItem is ComboBoxItem { Tag: string id }) set(id); }; return c;
    }

    // ----- what changes -----
    private void OnRoom()
    {
        _mood.Text = Room.Mood switch { "hype" => "Hype", "steady" => "Steady", _ => "Calm" };
        _mood.SetResourceReference(TextBlock.ForegroundProperty, Room.Mood == "hype" ? "SystemFillColorCautionBrush" : Room.Mood == "steady" ? "SystemFillColorSuccessBrush" : "TextFillColorPrimaryBrush");
        _rate.Text = Room.PerMinute == 0 ? "Chat is quiet. Messages, subs, cheers and raids move it." : $"{Room.PerMinute} message{(Room.PerMinute == 1 ? "" : "s")} in the last minute";
        _dj.Text = Dj.Said.Length > 0 ? "Last pick: " + Dj.Said : ""; _line.InvalidateVisual();
    }
    private StackPanel _wakeBox;
    private void OnVoice() { _voice.Text = CoHost.Current.Voice ? Voice.Status : ""; _heard.Text = CoHost.Current.Voice ? Voice.LastHeard : ""; _wrong.Visibility = CoHost.Current.Voice && Voice.CanUndo ? Visibility.Visible : Visibility.Collapsed; if (_voice.Text.Length > 0) _voice.Text += Taught.OldWake is { Length: > 0 } old ? $" You taught it with {(old.StartsWith("a key") ? old : $"\"{old}\"")}, so teach it again or change that back." : Taught.Ready.Count > 0 ? $" It knows {Taught.Ready.Count} command{(Taught.Ready.Count == 1 ? "" : "s")} in your voice." : !Voice.Holds && Voice.Wake.Length <= 4 ? $" \"{Voice.Wake}\" is short and easy to miss. Something like \"hey {Voice.Wake}\" works better." : ""; }
    private readonly Button _wrong = new() { Content = "That was wrong", ToolTip = "It learns not to fall for that one again", Visibility = Visibility.Collapsed };

    private readonly StackPanel _rules = new();
    private void DrawRules()
    {
        _rules.Children.Clear(); List<string> names = Favorites.Lists; List<MusicRule> all = CoHost.Current.Rules; if (names.Count == 0 && all.Count == 0) return;
        _rules.Children.Add(Gap(CountersPage.Text("For a game or an OBS scene", 13, bold: true), 14));
        if (all.Count == 0) _rules.Children.Add(CountersPage.Text("Boss music for one game, quiet songs on your starting screen. These go before the mood.", 12, dim: true));
        foreach (MusicRule r in all.ToList())
        {
            DockPanel d = new() { Margin = new Thickness(0, 6, 0, 0) };
            Button gone = new() { Icon = new SymbolIcon(SymbolRegular.Dismiss16), Appearance = ControlAppearance.Transparent, Padding = new Thickness(6), ToolTip = "Remove" }, edit = new() { Icon = new SymbolIcon(SymbolRegular.Edit16), Appearance = ControlAppearance.Transparent, Padding = new Thickness(6), ToolTip = "Change" };
            AutomationProperties.SetName(gone, $"Remove {r.Name}"); AutomationProperties.SetName(edit, $"Change {r.Name}");
            gone.Click += (_, _) => { all.Remove(r); CoHost.Save(); Follow.Again(); DrawRules(); }; edit.Click += (_, _) => { new RuleWindow(r, false) { Owner = Window.GetWindow(this) }.ShowDialog(); DrawRules(); };
            DockPanel.SetDock(gone, Dock.Right); DockPanel.SetDock(edit, Dock.Right); d.Children.Add(gone); d.Children.Add(edit);
            bool on = ReferenceEquals(Follow.Active, r), missing = !names.Contains(r.List, StringComparer.OrdinalIgnoreCase);
            TextBlock t = CountersPage.Text($"{r.Name}: {(missing ? "its list is gone, pick another" : r.List)}{(on ? ", on now" : "")}", 13, bold: on); t.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(t); _rules.Children.Add(d);
        }
        if (names.Count == 0) return;
        Button add = new() { Content = "Add a game or scene", Icon = new SymbolIcon(SymbolRegular.Add16) }; add.Click += (_, _) => { new RuleWindow(new MusicRule(), true) { Owner = Window.GetWindow(this) }.ShowDialog(); DrawRules(); }; _rules.Children.Add(Gap(add, 8));
    }

    private void DrawLists()
    {
        List<string> names = Favorites.Lists; string key = string.Join("|", names); if (key == _listsNow) return;
        _listsNow = key; DrawRules(); _lists.Children.Clear(); CoHostSettings s = CoHost.Current;
        if (names.Count == 0) { _lists.Children.Add(Gap(CountersPage.Text("Make a list or two on the Favorites page first, like \"Chill\" and \"Hype\".", 13), 8)); return; }
        void Line(string label, string now, Action<string> set)
        {
            (string, string)[] opts = names.Select(n => (n, n)).Prepend(("", "Leave the music alone")).ToArray();
            DockPanel d = new() { Margin = new Thickness(0, 8, 0, 0) }; ComboBox c = Pick(label, opts, now, v => { set(v); CoHost.Save(); }); DockPanel.SetDock(c, Dock.Right); d.Children.Add(c);
            TextBlock t = CountersPage.Text(label, 13); t.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(t); _lists.Children.Add(d);
        }
        Line("Calm", s.Calm, v => s.Calm = v); Line("Steady", s.Steady, v => s.Steady = v); Line("Hype", s.Hype, v => s.Hype = v);
    }

    private void DrawMoments()
    {
        _moments.Children.Clear();
        List<StreamLog> past = Moments.Past().Select(p => p.Log).Where(l => Moments.Now == null || l.Started != Moments.Now.Started).ToList();
        StreamLog log = _shown ?? Moments.Now ?? past.FirstOrDefault();
        WrapPanel bar = new() { Margin = new Thickness(0, 14, 0, 0) };
        void Do(string text, Action go) { Button b = new() { Content = text, Margin = new Thickness(0, 0, 8, 6) }; b.Click += (_, _) => go(); bar.Children.Add(b); }
        if (Moments.Now == null) Do("Start a log by hand", () => { _shown = null; Moments.Begin(); }); else Do("End the log", () => { _shown = null; Moments.End(); });
        if (past.Count > 0)
            Do("Older streams", () =>
            {
                ContextMenu m = new() { PlacementTarget = bar, IsOpen = true };
                if (Moments.Now != null) { MenuItem now = new() { Header = "The one that's on" }; now.Click += (_, _) => { _shown = null; DrawMoments(); }; m.Items.Add(now); }
                foreach (StreamLog l in past.Take(15)) { MenuItem i = new() { Header = $"{l.Started:dddd, MMMM d, h:mm tt}" }; i.Click += (_, _) => { _shown = l; DrawMoments(); }; m.Items.Add(i); }
            });
        if (log is { Items.Count: > 0 })
        {
            Do("Make a poster", async () => { try { await PosterWindow.Open(log, Window.GetWindow(this)); } catch (Exception ex) { Logger.Error(LogSource.Core, "Making a poster", ex); } }); Do("Copy as chapters", () => Copy(Moments.Chapters(log, true))); Do("Copy highlights only", () => Copy(Moments.Chapters(log, false))); Do("Copy the songs", () => Copy(Moments.Songs(log)));
        }
        _moments.Children.Add(bar);
        if (log == null) { _moments.Children.Add(CountersPage.Text("It starts by itself when you go live.", 13, dim: true)); return; }
        _moments.Children.Add(Gap(CountersPage.Text(log == Moments.Now ? $"Logging since {log.Started:h:mm tt}" : $"{log.Started:dddd, MMMM d, h:mm tt}", 13, bold: true), 8, 4));
        if (log.Items.Count == 0) _moments.Children.Add(CountersPage.Text("Nothing yet.", 13, dim: true));
        foreach (Moment m in log.Items.OrderByDescending(m => m.At).Take(60))
        {
            DockPanel d = new() { Margin = new Thickness(0, 3, 0, 3), Background = Brushes.Transparent };
            TextBlock t = CountersPage.Text(m.Time, 13, dim: true); t.Width = 68; t.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(t);
            SymbolIcon i = new(m.Kind == "song" ? SymbolRegular.MusicNote220 : m.Kind == "auto" ? SymbolRegular.Fire20 : SymbolRegular.Pin20) { Margin = new Thickness(0, 0, 10, 0) }; d.Children.Add(i);
            if (m.Kind != "song")
            {
                Button more = new() { Icon = new SymbolIcon(SymbolRegular.Edit20), Appearance = ControlAppearance.Transparent, Padding = new Thickness(6, 3, 6, 3), ToolTip = "Rename" }, gone = new() { Icon = new SymbolIcon(SymbolRegular.Dismiss20), Appearance = ControlAppearance.Transparent, Padding = new Thickness(6, 3, 6, 3), ToolTip = "Remove" };
                AutomationProperties.SetName(more, $"Rename {m.Text}"); AutomationProperties.SetName(gone, $"Remove {m.Text}");
                more.Click += async (_, _) => { string n = (await AppDialog.PromptAsync("Rename", "What happened here?"))?.Trim(); if (!string.IsNullOrEmpty(n)) Moments.Rename(log, m, n.Length > 80 ? n[..80] : n); };
                gone.Click += (_, _) => Moments.Remove(log, m);
                DockPanel.SetDock(gone, Dock.Right); DockPanel.SetDock(more, Dock.Right); d.Children.Add(gone); d.Children.Add(more);
            }
            TextBlock x = CountersPage.Text(m.Text, 14, bold: m.Kind != "song"); x.VerticalAlignment = VerticalAlignment.Center; x.TextWrapping = TextWrapping.NoWrap; x.TextTrimming = TextTrimming.CharacterEllipsis; d.Children.Add(x);
            _moments.Children.Add(d);
        }
    }
    private static void Copy(string text) { try { Clipboard.SetText(text); PopUpWindow.Show("Copied", "Paste it into your video's description", "", null); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Copying chapters: {ex.Message}"); } }

    /// <summary>The last ten minutes of the room, as a line.</summary>
    private sealed class RoomLine : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight; if (w < 10) return;
            Brush line = (Brush)TryFindResource("SystemAccentColorPrimaryBrush") ?? Brushes.DeepSkyBlue, faint = (Brush)TryFindResource("ControlFillColorSecondaryBrush") ?? Brushes.Gray;
            dc.DrawRoundedRectangle(faint, null, new Rect(0, 0, w, h), 8, 8);
            List<double> v = Room.History; if (v.Count < 2) return;
            StreamGeometry g = new();
            using (StreamGeometryContext c = g.Open())
            {
                double x0 = w - (v.Count - 1) * w / 599; c.BeginFigure(new Point(x0, h - 4 - v[0] / 100 * (h - 8)), false, false);
                for (int i = 1; i < v.Count; i++) c.LineTo(new Point(x0 + i * w / 599, h - 4 - v[i] / 100 * (h - 8)), true, true);
            }
            g.Freeze(); dc.DrawGeometry(null, new Pen(line, 2) { LineJoin = PenLineJoin.Round }, g);
        }
    }
}

/// <summary>Everything that can be said, with the streamer's own names in it.</summary>
internal sealed class SayWindow : FluentWindow
{
    public SayWindow()
    {
        Title = "What can I say?"; Width = 520; Height = 600; ShowInTaskbar = false; ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.None; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        StackPanel s = new() { Margin = new Thickness(24, 6, 24, 20) }; string wake = Voice.Wake;
        s.Children.Add(CountersPage.Text($"{(Voice.Holds ? $"Hold {Voice.KeyName(CoHost.Current.Hold)}" : $"Say \"{wake}\" first")}. Sounds, counters, timers, lists and Actions you add show up here by themselves. Want other words? Press My own commands on the Co-host page.", 13, dim: true));
        foreach (IGrouping<string, Voice.Phrase> g in Voice.Phrases().Where(p => !p.Say.StartsWith("volume ") || p.Say == "volume fifty").GroupBy(p => p.Does == "Volume 50" ? "Set the volume, by tens" : p.Does))
        {
            TextBlock t = CountersPage.Text(g.Key, 14, bold: true); t.Margin = new Thickness(0, 12, 0, 1); s.Children.Add(t);
            s.Children.Add(CountersPage.Text(string.Join(", ", g.Select(p => $"\"{p.Say}\"")), 13, dim: true));
        }
        DockPanel d = new(); TitleBar bar = new() { Title = Title, ShowMaximize = false, ShowMinimize = false }; DockPanel.SetDock(bar, Dock.Top); d.Children.Add(bar); d.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = s });
        Content = d; ThemeHandler.ApplyTheme(); PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
    }
}
