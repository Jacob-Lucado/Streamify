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

/// <summary>Walk-up music for viewers, name that tune, and the songs chat likes best.</summary>
public sealed class CrowdPage : Page
{
    private readonly StackPanel _people = new() { Margin = new Thickness(0, 10, 0, 0) }, _songs = new() { Margin = new Thickness(0, 10, 0, 0) }, _fans = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _vote = CountersPage.Text("", 13, bold: true); private readonly Button _voteGo = new() { Content = "Start a vote", Appearance = ControlAppearance.Primary, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _tune = CountersPage.Text("", 13, bold: true), _score = CountersPage.Text("", 13, dim: true), _note = CountersPage.Text("", 12, dim: true);
    private readonly TextBlock _boss = CountersPage.Text("", 13, bold: true), _stage = CountersPage.Text("", 12, dim: true); private readonly Button _fight = new() { Appearance = ControlAppearance.Primary };
    private readonly TextBlock _bingo = CountersPage.Text("", 13, bold: true); private readonly Button _bingoGo = new() { Appearance = ControlAppearance.Primary }; private readonly System.Windows.Controls.Primitives.UniformGrid _cells = new() { Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left }; private string _cellsNow = "";
    private readonly TextBlock _sing = CountersPage.Text("", 13, bold: true), _bet = CountersPage.Text("", 13, bold: true); private readonly Button _singGo = new() { Appearance = ControlAppearance.Primary, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _aux = CountersPage.Text("", 13, bold: true), _cup = CountersPage.Text("", 13, bold: true); private readonly Button _auxGo = new() { Appearance = ControlAppearance.Primary }, _cupGo = new() { Appearance = ControlAppearance.Primary, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly WrapPanel _jump = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly Button _go = new() { Appearance = ControlAppearance.Primary };

    public CrowdPage()
    {
        Title = "Crowd"; ScrollViewer.SetCanContentScroll(this, false); CrowdFile d = Crowd.Data;
        StackPanel all = new() { Margin = new Thickness(24, 16, 24, 16), MaxWidth = 980, HorizontalAlignment = HorizontalAlignment.Left };
        DockPanel top = new(); HyperlinkButton guide = CountersPage.Guide("crowd"); DockPanel.SetDock(guide, Dock.Right); top.Children.Add(guide); top.Children.Add(CountersPage.Text("Crowd", 28, bold: true)); all.Children.Add(top);
        TextBlock sub = CountersPage.Text("Ways to make your viewers part of the show.", dim: true); sub.Margin = new Thickness(0, 2, 0, 14); all.Children.Add(sub);

        // where it shows
        Button put = new() { Content = "Put it on my stream", Icon = new SymbolIcon(SymbolRegular.Layer24) }; put.Click += (_, _) => { if (Window.GetWindow(this) is ShellWindow shell) StudioPage.OpenAt(shell, "/overlays?show=crowd"); };
        _stage.Margin = new Thickness(0, 0, 0, 8); all.Children.Add(_stage); put.Margin = new Thickness(0, 0, 0, 14); all.Children.Add(put);

        all.Children.Add(_jump);

        // name that tune
        _go.Click += (_, _) => { if (NameTune.On) NameTune.Stop(); else NameTune.Start(); };
        WrapPanel opts = new() { Margin = new Thickness(0, 8, 0, 0), Children = { Named("Songs in a game", Pick("Songs in a game", [("5", "5"), ("10", "10"), ("20", "20")], d.Rounds, v => d.Rounds = v)), Named("Time to guess", Pick("Time to guess", [("60", "1 minute"), ("90", "1.5 minutes"), ("150", "2.5 minutes")], d.GuessSeconds, v => d.GuessSeconds = v)) } };
        ToggleSwitch skip = Switch("Go to the next song after each answer", d.TuneSkips, v => d.TuneSkips = v); skip.Margin = new Thickness(0, 12, 0, 12);
        _score.Margin = new Thickness(0, 4, 0, 0); _tune.Margin = new Thickness(0, 12, 0, 0);
        all.Children.Add(Card("Name that tune", "Plays with your own music. The song stays a secret on your overlays, in the text files and in !song until someone in chat types its name. The title is worth 3 points, 5 when they're quick, and the artist 1. Hints come by themselves. Covers and names still show in your music player, so keep that off the stream.", opts, skip, _go, _tune, _score));

        // boss fights
        _fight.Click += (_, _) => { if (Boss.On) Boss.Stop(); else Boss.Start(); };
        WrapPanel hard = new() { Margin = new Thickness(0, 8, 0, 12), Children = { Named("How tough", Pick("How tough", [("easy", "Easy"), ("normal", "Normal"), ("hard", "Hard")], d.BossLevel, v => d.BossLevel = v)), Named("Time to beat it", Pick("Time to beat it", [("120", "2 minutes"), ("180", "3 minutes"), ("300", "5 minutes")], d.BossSeconds, v => d.BossSeconds = v)), Named("By itself, when chat's been calm for", Pick("By itself, when chat's been calm for", [("0", "Never"), ("10", "10 minutes"), ("20", "20 minutes"), ("30", "30 minutes")], d.BossQuiet, v => d.BossQuiet = v)) } }; _boss.Margin = new Thickness(0, 12, 0, 0);
        all.Children.Add(Card("Boss fight", "A monster shows up on stream and chat beats it together. Every message is a hit, and subs, cheers and raids hit harder. Whoever did the most damage picks the next song with !pick. It gets tougher the more people are chatting.", hard, _fight, _boss));

        // bingo
        BingoFile bf = Bingo.Data; _bingoGo.Click += (_, _) => { if (Bingo.On) Bingo.Stop(); else Bingo.Start(); }; Button edit = new() { Content = "Edit squares", Icon = new SymbolIcon(SymbolRegular.Edit24), Margin = new Thickness(8, 0, 0, 0) }; edit.Click += (_, _) => new BingoWindow { Owner = Window.GetWindow(this) }.ShowDialog();
        ToggleSwitch again = new() { Content = "Start a new board by itself after a bingo", IsChecked = bf.Again, Margin = new Thickness(0, 12, 0, 12) }; again.Click += (_, _) => { bf.Again = again.IsChecked == true; Bingo.Save(); };
        _bingo.Margin = new Thickness(0, 10, 0, 0);
        all.Children.Add(Card("Stream bingo", "A board of things that could happen on your stream. Viewers type !bingo and a number to call what's next, and everyone with a square in the first full line wins. Click a square when it happens, or let raids, subs and your counters tick it.", new WrapPanel { Children = { Named("Board", Pick("Board", [("3", "3 by 3"), ("4", "4 by 4")], bf.Size, v => { bf.Size = v; Bingo.Save(); })) } }, again, new WrapPanel { Children = { _bingoGo, edit } }, _bingo, _cells));

        // the next song
        _voteGo.Click += (_, _) => NextVote.Start(); _vote.Margin = new Thickness(0, 10, 0, 0); _voteGo.Margin = new Thickness(0, 10, 0, 0);
        all.Children.Add(Card("Chat picks the next song", "Three songs from your favorites, and chat types 1, 2 or 3. The winner goes in the queue. Start one here, or let the co-host's DJ do it near the end of every song.", _voteGo, _vote));

        // the aux
        _auxGo.Click += (_, _) => { if (Aux.On) Aux.Stop(); else Aux.Start(); }; Button next = new() { Content = "Pass it on", Margin = new Thickness(8, 0, 0, 0) }; next.Click += (_, _) => Aux.Give(); _aux.Margin = new Thickness(0, 10, 0, 0); ToggleSwitch boo = Switch("Chat can end a song early", d.AuxBoo, v => d.AuxBoo = v); boo.Margin = new Thickness(0, 12, 0, 12);
        all.Children.Add(Card("Pass the aux", "One viewer at a time picks the music. Viewers type !aux to get in the hat, and whoever comes out sends a song. While it plays, chat types keep or pass. If they like it, that viewer gets another one.", new WrapPanel { Children = { Named("Most songs in a row", Pick("Most songs in a row", [("1", "1"), ("2", "2"), ("3", "3"), ("5", "5")], d.AuxSongs, v => d.AuxSongs = v)) } }, boo, new WrapPanel { Children = { _auxGo, next } }, _aux));

        // karaoke
        _singGo.Click += (_, _) => { if (Karaoke.On) Karaoke.Stop(); else Karaoke.Start(); }; _sing.Margin = new Thickness(0, 10, 0, 0); _singGo.Margin = new Thickness(0, 12, 0, 0);
        all.Children.Add(Card("Karaoke night", "The lyrics go up big on stream, and every line you sing counts. It measures when you sing, not whether you hit the notes. Chat types clap for bonus points. Use headphones, so your microphone hears you and not the song. Needs a song with synced lyrics.", _singGo, _sing));

        // hit or miss
        ToggleSwitch hm = new() { Content = "Chat bets on every song", IsChecked = d.HitMiss, Margin = new Thickness(0, 12, 0, 0) }; hm.Click += (_, _) => HitOrMiss.Set(hm.IsChecked == true); _bet.Margin = new Thickness(0, 10, 0, 0);
        all.Children.Add(Card("Hit or miss", "When a song starts, viewers type !hit or !miss and how many coins. If chat gets lively and says nice things, it's a hit. Everyone starts with 500 play coins, and a right call doubles the bet. Coins can't be bought and aren't worth anything.", hm, _bet));

        // the bracket
        _cupGo.Click += async (_, _) => { if (Cup.On) Cup.Stop(); else { _cupGo.IsEnabled = false; try { await Cup.StartAsync(); } finally { _cupGo.IsEnabled = true; } } }; _cup.Margin = new Thickness(0, 10, 0, 0); _cupGo.Margin = new Thickness(0, 12, 0, 0);
        (string, string)[] from = [("", "All favorites"), .. Favorites.Lists.Select(l => (l, l)), ("*loved", "What chat loves"), ("*own", "All my own music")];
        all.Children.Add(Card("Song bracket", "Your songs go head to head, and chat types 1 or 2 until one is left. The winner goes in the queue and stays on the wall of champions.", new WrapPanel { Children = { Named("Songs", Pick("How many songs", [("4", "4"), ("8", "8"), ("16", "16")], d.CupSize, v => d.CupSize = v)), Named("From", Pick("Where the songs come from", from, d.CupFrom ?? "", v => d.CupFrom = v)), Named("Time per match", Pick("Time per match", [("20", "20 seconds"), ("30", "30 seconds"), ("45", "45 seconds"), ("60", "1 minute")], d.CupSeconds, v => d.CupSeconds = v)) } }, _cupGo, _cup));

        // walk-ups
        TextBox who = new() { PlaceholderText = "Viewer's name", Width = 170, MaxLength = 25 }, hello = new() { PlaceholderText = "Say in chat, like: {user} is here!", Width = 250, MaxLength = 200 }; AutomationProperties.SetName(who, "Viewer's name"); AutomationProperties.SetName(hello, "Say in chat");
        ComboBox pad = new() { Width = 180, DisplayMemberPath = "Name", ItemsSource = Soundboard.Data.Pads.ToList(), SelectedIndex = Soundboard.Data.Pads.Count > 0 ? 0 : -1 }; AutomationProperties.SetName(pad, "Their sound");
        Button add = new() { Content = "Add", Appearance = ControlAppearance.Primary, VerticalAlignment = VerticalAlignment.Bottom };
        add.Click += (_, _) =>
        {
            if (who.Text.Trim().Length == 0) { _note.Text = "Type the viewer's name first."; return; }
            if (pad.SelectedItem is not SoundPad p) { _note.Text = "Add a sound on the Soundboard page first."; return; }
            WalkUps.Set(who.Text, p.Id, hello.Text); who.Text = hello.Text = _note.Text = "";
        };
        WrapPanel form = new() { Margin = new Thickness(0, 6, 0, 0), Children = { Named("Viewer", who), Named("Their sound", pad), Named("Hello (you don't have to)", hello), add } };
        WrapPanel walk = new() { Children = { Named("Who can pick their own with !walkup", Pick("Who can pick their own", [("off", "Nobody, only me"), ("vips", "VIPs"), ("subs", "Subs and VIPs"), ("everyone", "Everyone")], d.WalkPick, v => d.WalkPick = v)), Named("Longest it plays", Pick("Longest it plays", [("5", "5 seconds"), ("8", "8 seconds"), ("15", "15 seconds")], d.WalkSeconds, v => d.WalkSeconds = v)) } };
        ToggleSwitch on = Switch("Play walk-ups", d.WalkUps, v => d.WalkUps = v); on.Margin = new Thickness(0, 10, 0, 2);
        all.Children.Add(Card("Walk-up music", "Like a fighter coming to the ring. The first time someone chats in a stream, their own sound plays from your soundboard and the music steps back for it.", on, walk, form, _note, _people));

        ToggleSwitch shout = new() { Content = "Celebrate streaks in chat and on stream", IsChecked = Fans.Data.Shout, Margin = new Thickness(0, 10, 0, 0) }; shout.Click += (_, _) => { Fans.Data.Shout = shout.IsChecked == true; Fans.Save(); };
        all.Children.Add(Card("Your regulars", "Who keeps coming back, how many streams in a row, and what they did in the games. Viewers type !me for their own card and !regulars for the top five. It's only kept on this PC.", shout, _fans));

        all.Children.Add(Card("What your chat loves", "Streamify notices how lively chat gets during each song and what people say about it. The co-host's DJ plays the loved ones more often. It needs a few streams to get good.", _songs));

        // straight to a game, now that there are this many
        foreach (Border b in all.Children.OfType<Border>()) { string n = ((b.Child as StackPanel)?.Children[0] as TextBlock)?.Text ?? ""; Button j = new() { Content = n, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 5, 10, 5) }; j.Click += (_, _) => b.BringIntoView(new Rect(0, 0, 1, 500)); _jump.Children.Add(j); }
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = all };
        Loaded += (_, _) => { Crowd.Changed += Draw; Draw(); }; Unloaded += (_, _) => Crowd.Changed -= Draw;
    }

    private static ToggleSwitch Switch(string text, bool now, Action<bool> set) { ToggleSwitch t = new() { Content = text, IsChecked = now }; t.Click += (_, _) => { set(t.IsChecked == true); Crowd.Save(); }; return t; }
    private static StackPanel Named(string label, FrameworkElement e) { e.Margin = new Thickness(0, 4, 0, 0); return new StackPanel { Margin = new Thickness(0, 6, 12, 0), Children = { CountersPage.Text(label, 12, dim: true), e } }; }
    private static ComboBox Pick<T>(string name, (string Id, string Text)[] opts, T now, Action<T> set)
    {
        ComboBox c = new() { Width = 180 }; AutomationProperties.SetName(c, name);
        foreach ((string id, string text) in opts) c.Items.Add(new ComboBoxItem { Content = text, Tag = id, IsSelected = id == now.ToString() });
        if (c.SelectedIndex < 0) c.SelectedIndex = 0;
        c.SelectionChanged += (_, _) => { if (c.SelectedItem is ComboBoxItem { Tag: string id }) { set((T)Convert.ChangeType(id, typeof(T))); Crowd.Save(); } }; return c;
    }
    private static Border Card(string title, string text, params UIElement[] rest)
    {
        TextBlock t = CountersPage.Text(text, 12, dim: true); t.Margin = new Thickness(0, 3, 0, 0);
        StackPanel s = new() { Children = { CountersPage.Text(title, 16, bold: true), t } }; foreach (UIElement e in rest) s.Children.Add(e);
        Border b = new() { Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(18, 14, 18, 16), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = s };
        b.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush"); b.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush"); return b;
    }
    private static Button Small(SymbolRegular icon, string name, Action go) { Button b = new() { Icon = new SymbolIcon(icon), Appearance = ControlAppearance.Transparent, Padding = new Thickness(7, 4, 7, 4), ToolTip = name }; AutomationProperties.SetName(b, name); b.Click += (_, _) => go(); DockPanel.SetDock(b, Dock.Right); return b; }

    private void Draw()
    {
        CrowdFile d = Crowd.Data;
        _stage.Text = !StreamifyAuthService.HasToken ? "Sign in to Streamify to show these on stream with the Crowd stage overlay. Everything still works in chat without it." : Stage.Watching == true ? "The Crowd stage overlay is up, so viewers see all of this." : "The Crowd stage overlay puts all of this on stream: the quiz, votes, the aux, the bracket, karaoke, bets, dedications, bingo, walk-ups and the boss.";
        _fight.Content = Boss.On ? "Call it off" : "Start a boss fight"; _boss.Text = Boss.Status.Length > 0 ? Boss.Status : d.BossWins > 0 ? $"Chat has beaten {d.BossWins} boss{(d.BossWins == 1 ? "" : "es")} so far." : ""; _boss.Visibility = _boss.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _go.Content = NameTune.On ? "End the game" : "Start a game"; _tune.Text = NameTune.Status; _tune.Visibility = _tune.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _score.Text = NameTune.On ? NameTune.Board(NameTune.Game) : d.Points.Count > 0 ? "All time: " + NameTune.Board(d.Points) : "";

        _vote.Text = NextVote.Said; _vote.Visibility = _vote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; _voteGo.IsEnabled = !NextVote.On;
        _singGo.Content = Karaoke.On ? "End karaoke" : "Start singing"; string sang = string.Join(", ", d.Sang.OrderByDescending(x => x.Value).Take(3).Select(x => $"{x.Key} ({x.Value})")); _sing.Text = Karaoke.On ? Karaoke.Said : Karaoke.Said is { Length: > 0 } no ? no : sang.Length > 0 ? $"Your best: {sang}." : ""; _sing.Visibility = _sing.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        List<Fan> rich = Fans.Data.People.Values.Where(f => f.Purse).OrderByDescending(f => f.Coins).Take(3).ToList(); _bet.Text = HitOrMiss.On && HitOrMiss.Said.Length > 0 ? HitOrMiss.Said : rich.Count > 0 ? $"Richest: {string.Join(", ", rich.Select(f => $"{f.Name} ({f.Coins:N0})"))}." : ""; _bet.Visibility = _bet.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _auxGo.Content = Aux.On ? "Take it back" : "Start"; _aux.Text = Aux.Said; _aux.Visibility = _aux.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _cupGo.Content = Cup.On ? "Call it off" : "Start a bracket"; string champs = string.Join(", ", d.CupWins.OrderByDescending(x => x.Value).Take(3).Select(x => x.Value > 1 ? $"{x.Key} ({x.Value} wins)" : x.Key)); _cup.Text = Cup.Said.Length > 0 ? Cup.Said : champs.Length > 0 ? $"Champions: {champs}." : ""; _cup.Visibility = _cup.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        DrawBingo();
        _fans.Children.Clear(); List<Fan> fans = Fans.Top(10);
        if (fans.Count == 0) _fans.Children.Add(CountersPage.Text("Nobody yet. It starts counting with your next stream.", 13));
        foreach (Fan f in fans)
        {
            TextBlock t = CountersPage.Text("", 14); t.Margin = new Thickness(0, 3, 0, 3); t.TextTrimming = TextTrimming.CharacterEllipsis; t.TextWrapping = TextWrapping.NoWrap;
            t.Inlines.Add(new System.Windows.Documents.Run(f.Name) { FontWeight = FontWeights.SemiBold }); t.Inlines.Add(new System.Windows.Documents.Run("   " + Fans.Card(f)) { FontSize = 13 }); _fans.Children.Add(t);
        }

        _people.Children.Clear();
        foreach (WalkUp w in d.People.OrderBy(p => p.User, StringComparer.OrdinalIgnoreCase))
        {
            string sound = Soundboard.Data.Pads.FirstOrDefault(p => p.Id == w.Pad)?.Name ?? "their sound is gone, pick another";
            DockPanel r = new() { Margin = new Thickness(0, 2, 0, 2) };
            r.Children.Add(Small(SymbolRegular.Dismiss24, $"Remove {w.User}", () => { d.People.Remove(w); Crowd.Save(); })); r.Children.Add(Small(SymbolRegular.Play24, $"Try {w.User}'s walk-up", () => WalkUps.Play(w)));
            TextBlock t = CountersPage.Text("", 14); t.Inlines.Add(new System.Windows.Documents.Run(w.User) { FontWeight = FontWeights.SemiBold }); t.Inlines.Add(new System.Windows.Documents.Run($"   {sound}{(w.Hello.Length > 0 ? $", \"{w.Hello}\"" : "")}")); t.VerticalAlignment = VerticalAlignment.Center; r.Children.Add(t);
            _people.Children.Add(r);
        }

        _songs.Children.Clear();
        List<LovedSong> songs = d.Songs.Values.OrderByDescending(s => s.Score).ToList();
        if (songs.Count == 0) { _songs.Children.Add(CountersPage.Text("Nothing yet. It fills up while you stream with chat around.", 13)); return; }
        foreach (LovedSong s in songs.Take(8)) _songs.Children.Add(Row(s));
        List<LovedSong> low = songs.Skip(8).Where(s => s.Score < 42).TakeLast(3).ToList();
        if (low.Count > 0) { TextBlock h = CountersPage.Text("These quiet the room", 13, bold: true); h.Margin = new Thickness(0, 12, 0, 4); _songs.Children.Add(h); foreach (LovedSong s in low) _songs.Children.Add(Row(s)); }
    }

    private void DrawBingo()
    {
        Board b = Bingo.Data.Now; _bingoGo.Content = Bingo.On ? "End this board" : "Start a board"; int calls = b?.Calls.Count ?? 0;
        _bingo.Text = Bingo.Said.Length > 0 ? Bingo.Said : Bingo.On ? $"{b.Cells.Count(c => c.On)} of {b.Cells.Count} happened, {calls} viewer{(calls == 1 ? " is" : "s are")} waiting on a square." : ""; _bingo.Visibility = _bingo.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        string now = b == null ? "" : b.Id + string.Concat(b.Cells.Select((c, i) => $"{c.On}{b.Calls.Count(x => x.Value == i)}")) + b.Line.Count; if (now == _cellsNow) return; _cellsNow = now;
        _cells.Children.Clear(); _cells.Visibility = b == null ? Visibility.Collapsed : Visibility.Visible; if (b == null) return; _cells.Columns = b.Size;
        for (int i = 0; i < b.Cells.Count; i++)
        {
            int n = i, waiting = b.Calls.Count(x => x.Value == n); Cell c = b.Cells[i];
            StackPanel s = new() { VerticalAlignment = VerticalAlignment.Center }; s.Children.Add(new TextBlock { Text = c.Text, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = 12, FontWeight = FontWeights.SemiBold }); s.Children.Add(new TextBlock { Text = waiting > 0 ? $"{n + 1}, {waiting} waiting" : $"{n + 1}", TextAlignment = TextAlignment.Center, FontSize = 11, Opacity = 0.75 });
            Button e = new() { Content = s, Width = 146, Height = 76, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(6), Appearance = c.On ? ControlAppearance.Primary : ControlAppearance.Secondary, IsEnabled = b.Line.Count == 0 || b.Line.Contains(n) }; AutomationProperties.SetName(e, $"Square {n + 1}, {c.Text}{(c.On ? ", happened" : "")}"); e.Click += (_, _) => Bingo.Tick(n); _cells.Children.Add(e);
        }
    }

    private static DockPanel Row(LovedSong s)
    {
        DockPanel r = new() { Margin = new Thickness(0, 4, 0, 4) }; SavedSong keep = new() { Title = s.Title, Artist = s.Artist, Url = s.Url, Cover = s.Cover };
        if (!Favorites.Has(s.Title, s.Artist)) r.Children.Add(Small(SymbolRegular.Heart24, $"Keep {s.Title}", () => { Favorites.Add(keep); Crowd.Tell(); }));
        if (QueueAdd.CanAdd(keep)) r.Children.Add(Small(SymbolRegular.Add24, $"Queue {s.Title}", () => _ = QueueAdd.AddAsync(keep)));
        TextBlock n = CountersPage.Text($"{s.Score:0}", 15, bold: true); n.Width = 40; n.VerticalAlignment = VerticalAlignment.Center; r.Children.Add(n);
        Border fill = new() { Height = 6, Width = Math.Max(4, s.Score), CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left }; fill.SetResourceReference(Border.BackgroundProperty, s.Score >= 50 ? "SystemAccentColorPrimaryBrush" : "TextFillColorTertiaryBrush");
        Border bar = new() { Width = 100, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center, Child = fill }; bar.SetResourceReference(Border.BackgroundProperty, "ControlFillColorSecondaryBrush"); r.Children.Add(bar);
        TextBlock t = CountersPage.Text($"{s.Title}   ", 14); t.Inlines.Add(new System.Windows.Documents.Run($"{s.Artist}, {s.Plays} play{(s.Plays == 1 ? "" : "s")}") { FontSize = 12 }); t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; t.VerticalAlignment = VerticalAlignment.Center; r.Children.Add(t);
        return r;
    }
}
