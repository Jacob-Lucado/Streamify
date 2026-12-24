using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Streamify.Mac
{
    public sealed class MainWindow : Window
    {
        private readonly Engine _e;
        private readonly Lyrics _lyrics;
        private readonly ContentControl _page = new();
        private readonly List<(Button btn, Func<Control> make)> _nav = new();
        private Action _refresh = () => { }, _lines = () => { };
        private readonly Border _updateBar = new() { IsVisible = false, Background = Ui.Track, Padding = new Thickness(14, 8), CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 0, 14) };

        public MainWindow(Engine engine, Lyrics lyrics)
        {
            _e = engine; _lyrics = lyrics;
            Title = "Streamify";
            Width = 1000; Height = 680; MinWidth = 820; MinHeight = 560;
            Background = Ui.Bg;
            try { Icon = new WindowIcon(typeof(MainWindow).Assembly.GetManifestResourceStream("icon.png")); } catch { }

            var side = new StackPanel { Spacing = 4, Margin = new Thickness(14, 18) };
            var brand = Ui.Row(new Image { Width = 34, Height = 34, Source = LoadIcon() }, new TextBlock { Text = "Streamify", FontSize = 20, FontWeight = FontWeight.Bold, Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center });
            brand.Margin = new Thickness(4, 0, 0, 18);
            side.Children.Add(brand);
            AddNav(side, "♫  Overview", Overview);
            AddNav(side, "✚  Song requests", Requests);
            AddNav(side, "◉  Radio", Radio);
            AddNav(side, "▣  Overlays", Overlays);
            AddNav(side, "⚙  Settings", Settings);

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("210,*") };
            grid.Children.Add(new Border { Background = Ui.Panel, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = side });
            var main = new DockPanel { Margin = new Thickness(28, 22) };
            DockPanel.SetDock(_updateBar, Dock.Top);
            main.Children.Add(_updateBar);
            main.Children.Add(new ScrollViewer { Content = _page, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            Grid.SetColumn(main, 1);
            grid.Children.Add(main);
            Content = grid;

            Show(0);
            DispatcherTimer.Run(() => { if (IsVisible) _lines(); return true; }, TimeSpan.FromMilliseconds(250));
            _e.Changed += () => Dispatcher.UIThread.Post(() => _refresh());
            _e.QueueChanged += () => Dispatcher.UIThread.Post(() => _refresh());
            _ = CheckUpdatesAsync();
            DispatcherTimer.Run(() => { _ = CheckUpdatesAsync(); return true; }, TimeSpan.FromHours(6));
        }

        private static Bitmap LoadIcon()
        {
            try { return new Bitmap(typeof(MainWindow).Assembly.GetManifestResourceStream("icon.png")!); } catch { return null; }
        }

        // the icons are different widths, so each sits in a fixed column to keep the names lined up
        private static Control NavLabel(string label)
        {
            var parts = label.Split("  ", 2);
            var icon = new TextBlock { Text = parts[0], Width = 22, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var name = new TextBlock { Text = parts[^1], Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            return new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, name } };
        }

        private void AddNav(StackPanel side, string label, Func<Control> make)
        {
            int i = _nav.Count;
            var b = new Button { Content = NavLabel(label), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 9), CornerRadius = new CornerRadius(9), Background = Brushes.Transparent, Foreground = Ui.Muted, BorderThickness = new Thickness(0), FontSize = 14 };
            b.Click += (_, _) => Show(i);
            _nav.Add((b, make));
            side.Children.Add(b);
        }

        /// <summary>Opens a page by its place in the menu.</summary>
        public void Open(int i) => Show(i);

        private void Show(int i)
        {
            for (int k = 0; k < _nav.Count; k++)
            {
                _nav[k].btn.Background = k == i ? Ui.Track : Brushes.Transparent;
                _nav[k].btn.Foreground = k == i ? Ui.Text : Ui.Muted;
            }
            _refresh = () => { }; _lines = () => { };
            _page.Content = _nav[i].make();
            _refresh();
        }

        // ================= Overview =================
        private Control Overview()
        {
            // account
            var who = Ui.H2("");
            var whoSub = Ui.P("");
            var signIn = Ui.Btn("Sign in", true);
            var signOut = Ui.Btn("Sign out");
            var code = new TextBlock { FontSize = 34, FontWeight = FontWeight.Black, FontFamily = new FontFamily("Menlo, monospace"), Foreground = Ui.Accent, IsVisible = false, Margin = new Thickness(0, 8) };
            var again = Ui.Btn("Open the page again"); again.IsVisible = false;
            var cancel = Ui.Btn("Cancel"); cancel.IsVisible = false;
            string loginUrl = null; bool cancelled = false, busy = false;
            again.Click += (_, _) => { if (loginUrl != null) App.Open(loginUrl); };
            cancel.Click += (_, _) => cancelled = true;
            signOut.Click += (_, _) => { _e.Svc.SignOut(); _refresh(); };
            signIn.Click += async (_, _) =>
            {
                if (busy) return; busy = true; cancelled = false;
                signIn.IsEnabled = false; whoSub.Text = "Getting a sign-in code…";
                try
                {
                    var (c, url, device, every) = await _e.Svc.StartLoginAsync();
                    if (c == null) { whoSub.Text = "Couldn't reach steamvaluechecker.com. Check your connection and try again."; return; }
                    loginUrl = url; code.Text = c; code.IsVisible = again.IsVisible = cancel.IsVisible = true;
                    who.Text = "Approve this in your browser";
                    whoSub.Text = "We opened steamvaluechecker.com. Sign in with Discord if it asks, check the code matches, and click the Link button. This updates by itself.";
                    App.Open(url);
                    var until = DateTime.UtcNow.AddMinutes(10);
                    while (!cancelled && DateTime.UtcNow < until)
                    {
                        await Task.Delay(every * 1000);
                        if (cancelled) break;
                        string r = await _e.Svc.PollLoginAsync(device);
                        if (r == "") break;
                        if (r != null) { cancelled = true; break; }
                    }
                    if (!_e.Svc.SignedIn && !cancelled) whoSub.Text = "The code ran out before it was approved. Click Sign in to get a new one.";
                }
                finally
                {
                    busy = false; signIn.IsEnabled = true;
                    code.IsVisible = again.IsVisible = cancel.IsVisible = false;
                    _refresh();
                }
            };

            // now playing
            var cover = new Image { Width = 132, Height = 132, Stretch = Stretch.UniformToFill };
            var coverBox = new Border { Width = 132, Height = 132, CornerRadius = new CornerRadius(12), ClipToBounds = true, Background = Ui.Track, Child = cover };
            var title = new TextBlock { FontSize = 22, FontWeight = FontWeight.Bold, Foreground = Ui.Text, TextTrimming = TextTrimming.CharacterEllipsis };
            var artist = new TextBlock { FontSize = 15, Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis };
            var srcPill = new TextBlock { FontSize = 12, Foreground = Ui.Accent, FontWeight = FontWeight.SemiBold };
            var bar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 6, MinWidth = 0, Foreground = Ui.Accent, Background = Ui.Track, CornerRadius = new CornerRadius(3) };
            var times = Ui.P("", Ui.Muted, 12);
            var status = Ui.P("", Ui.Muted, 13);
            Button ctl(string glyph, string tip, string what)
            {
                var b = Ui.Btn(glyph); b.Padding = new Thickness(12, 5); ToolTip.SetTip(b, tip); Avalonia.Automation.AutomationProperties.SetName(b, tip);
                b.Click += (_, _) => _ = NowPlaying.ControlAsync(_e.Current?.Source, what);
                return b;
            }
            var prev = ctl("⏮", "Previous song", "previous"); var pp = ctl("⏯", "Play or pause", "playpause"); var nxt = ctl("⏭", "Next song", "next");
            var controls = Ui.Row(prev, pp, nxt);
            var mini = Ui.Btn("Mini player"); mini.Padding = new Thickness(12, 5); ToolTip.SetTip(mini, "A small player that stays on top of other windows");
            mini.Click += (_, _) => MiniPlayer.Toggle(_e, _lyrics);

            // lyrics
            TextBlock line(double size, IBrush color) => new() { FontSize = size, Foreground = color, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var before = line(13, Ui.Muted); before.Opacity = .6;
            var sung = line(20, Ui.Text); sung.FontWeight = FontWeight.SemiBold;
            var after = line(13, Ui.Muted);
            _lines = () =>
            {
                var (b, n, a, note) = _lyrics.Current();
                before.Text = b; sung.Text = note ?? n; after.Text = a; sung.FontSize = note == null ? 20 : 14;
                before.IsVisible = after.IsVisible = note == null;
            };
            var info = Ui.Stack(6, srcPill, title, artist, bar, times, Ui.Row(controls, mini));
            info.VerticalAlignment = VerticalAlignment.Center;
            var np = new Grid { ColumnDefinitions = new ColumnDefinitions("132,*"), ColumnSpacing = 20 };
            np.Children.Add(coverBox);
            Grid.SetColumn(info, 1); np.Children.Add(info);

            var source = new ComboBox { Width = 260, ItemsSource = new[] { "Find it by itself", "Spotify app", "Apple Music", "A browser tab (YouTube, SoundCloud…)" } };
            string[] keys = { "auto", "spotify", "music", "browser" };
            source.SelectedIndex = Math.Max(0, Array.IndexOf(keys, _e.Cfg.Source));
            source.SelectionChanged += (_, _) => { _e.Cfg.Source = keys[Math.Max(0, source.SelectedIndex)]; _e.Cfg.Save(); };

            string shownCover = null;
            _refresh = () =>
            {
                bool signed = _e.Svc.SignedIn;
                if (!busy)
                {
                    who.Text = signed ? $"Signed in{(_e.Svc.Name.Length > 0 ? " as " + _e.Svc.Name : "")}{(_e.Svc.Supporter ? "  ✦ Supporter" : "")}" : "Not signed in";
                    whoSub.Text = signed ? "Your overlays on steamvaluechecker.com follow what you play." : "Sign in with your Steam Value Checker account so your overlays show what's playing.";
                }
                signIn.IsVisible = !signed; signOut.IsVisible = signed;
                var t = _e.Current;
                title.Text = t?.Title ?? "Nothing playing";
                artist.Text = t == null ? "Play something in Spotify, Apple Music or a browser tab." : t.Artist;
                srcPill.Text = t == null ? "" : (t.Playing ? "▶  " : "❚❚  ") + t.Source;
                bar.Value = t != null && t.DurationMs > 0 ? Math.Clamp((double)t.PositionMs / t.DurationMs, 0, 1) : 0;
                times.Text = t != null && t.DurationMs > 0 ? $"{Ui.Time(t.PositionMs)} / {Ui.Time(t.DurationMs)}" : "";
                controls.IsVisible = NowPlaying.CanControl(t?.Source);
                status.Text = _e.Status;
                status.Foreground = _e.Status.StartsWith("Live", StringComparison.Ordinal) ? Ui.Good : _e.Status.StartsWith("Couldn't", StringComparison.Ordinal) || _e.Status.StartsWith("macOS", StringComparison.Ordinal) ? Ui.Warn : Ui.Muted;
                string want = t?.Cover ?? "";
                if (want != shownCover) { shownCover = want; _ = LoadCoverAsync(cover, want); }
            };

            return Ui.Stack(0,
                Ui.H1("Overview"),
                Ui.P("Streamify shows what you're playing on your stream, takes song requests and keeps every overlay in sync.").With(m: new Thickness(0, 0, 0, 18)),
                Ui.Card(Ui.Stack(6, np, status.With(m: new Thickness(0, 12, 0, 0)))),
                Ui.Card(Ui.Stack(4, Ui.H2("Lyrics"), before, sung, after)),
                Ui.Card(Ui.Stack(8, who, whoSub, code, Ui.Row(signIn, signOut, again, cancel))),
                Ui.Card(Ui.Stack(8, Ui.H2("Where the song comes from"), Ui.P("Streamify only looks at apps that are already open. The first time, macOS asks to let Streamify see Spotify, Music or your browser. Click OK so it can read the song."), source)));
        }

        private static readonly HttpClient Img = new() { Timeout = TimeSpan.FromSeconds(10) };
        internal static async Task LoadCoverAsync(Image target, string url)
        {
            Bitmap bmp = null;
            if (!string.IsNullOrEmpty(url) && url.StartsWith("https://", StringComparison.Ordinal))
                try { using var s = new MemoryStream(await Img.GetByteArrayAsync(url)); bmp = new Bitmap(s); } catch { }
            await Dispatcher.UIThread.InvokeAsync(() => target.Source = bmp);
        }

        // ================= Radio =================
        private Control Radio()
        {
            MacRadio.Load();
            var name = Ui.H2(""); name.FontSize = 20; var song = Ui.P("", Ui.Text, 14); var state = Ui.P("");
            var play = Ui.Btn("Play", true); var back = Ui.Btn("‹"); var next = Ui.Btn("›");
            var vol = new Slider { Minimum = 0, Maximum = 100, Value = MacRadio.Volume, Width = 170, VerticalAlignment = VerticalAlignment.Center };
            play.Click += (_, _) => MacRadio.Toggle(); back.Click += (_, _) => MacRadio.Step(-1); next.Click += (_, _) => MacRadio.Step(1);
            vol.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) MacRadio.SetVolume((int)vol.Value); };
            var mine = Ui.Stack(6); var found = Ui.Stack(6); var said = Ui.P(""); string drawn = "";
            var box = new TextBox { Watermark = "Station name, or paste its stream link", Width = 330 }; var find = Ui.Btn("Find", true);

            Control row(Util.Core.RadioStation s, bool own)
            {
                bool on = own && MacRadio.On && MacRadio.Station?.Url == s.Url;
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8 };
                var n = new TextBlock { Text = s.Name, Foreground = Ui.Text, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
                var a = new TextBlock { Text = s.About, Foreground = Ui.Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = s.About.Length > 0 };
                g.Children.Add(Ui.Stack(1, n, a)); var p = Ui.Btn(on ? "On air" : "Play", on); p.Click += (_, _) => MacRadio.Play(s); Grid.SetColumn(p, 1); g.Children.Add(p);
                bool has = MacRadio.Mine.Exists(x => x.Url == s.Url); var k = Ui.Btn(own ? "Remove" : has ? "Kept" : "Keep"); k.IsEnabled = own || !has;
                k.Click += (_, _) => { if (own) MacRadio.Mine.RemoveAll(x => x.Url == s.Url); else { MacRadio.Mine.Add(s); k.Content = "Kept"; k.IsEnabled = false; } MacRadio.Save(); drawn = ""; draw(); }; Grid.SetColumn(k, 2); g.Children.Add(k);
                return g;
            }
            void draw()
            {
                var s = MacRadio.Station; name.Text = s?.Name ?? "No station yet"; song.Text = MacRadio.SongText.Length > 0 ? MacRadio.SongText : s?.About ?? ""; play.Content = MacRadio.On ? "Stop" : "Play";
                state.Text = MacRadio.Problem.Length > 0 ? MacRadio.Problem : !MacRadio.On ? "Off" : MacRadio.Hushed ? "Quiet while a request plays" : MacRadio.Sounding ? "On air" : "Tuning in…";
                string key = string.Join("|", MacRadio.Mine.ConvertAll(x => x.Url)) + (MacRadio.On ? s?.Url : ""); if (key == drawn) return; drawn = key; mine.Children.Clear();
                foreach (var x in MacRadio.Mine) mine.Children.Add(row(x, true)); if (MacRadio.Mine.Count == 0) mine.Children.Add(Ui.P("None yet. Find some below and press Keep."));
            }
            async Task look()
            {
                string t = (box.Text ?? "").Trim(); found.Children.Clear(); if (t.Length < 2) { said.Text = "Type at least two letters."; return; }
                if (Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme is "http" or "https") { said.Text = "Try it first. If it plays, keep it."; found.Children.Add(row(new Util.Core.RadioStation { Name = u.Host, Url = t, About = "Added from a link" }, false)); return; }
                said.Text = "Looking…"; var l = await Util.Core.RadioDirectory.FindAsync(t); said.Text = l == null ? "The station directory didn't answer. Try again in a minute, or paste a stream link." : l.Count == 0 ? "No stations by that name." : "Most played first."; if (l != null) foreach (var s in l) found.Children.Add(row(s, false));
            }
            find.Click += async (_, _) => await look(); box.KeyDown += async (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) await look(); };
            _refresh = draw; Action changed = () => Dispatcher.UIThread.Post(draw); MacRadio.Changed += changed; name.DetachedFromVisualTree += (_, _) => MacRadio.Changed -= changed;
            return Ui.Stack(0,
                Ui.H1("Radio"),
                Ui.P("Put on a station and let it run. Your overlays show its songs, like with any other player.").With(m: new Thickness(0, 0, 0, 18)),
                Ui.Card(Ui.Stack(6, name, song, state, Ui.Row(back, play, next, vol).With(m: new Thickness(0, 8, 0, 0)))),
                Ui.Card(Ui.Stack(6, Ui.H2("Song requests"), Ui.P("When a viewer asks for a song, the radio fades out, Spotify plays it, and the radio fades back in. Spotify has to be connected on the Song requests page and open on this Mac."))),
                Ui.Card(Ui.Stack(8, Ui.H2("Your stations"), mine)),
                Ui.Card(Ui.Stack(8, Ui.H2("Find a station"), Ui.Row(box, find), said, found)),
                Ui.P("Most stations play regular, copyrighted music. Twitch can mute your VODs for it, the same as with any other music. Station search uses Radio Browser, a free directory.", null, 12));
        }

        // ================= Requests =================
        private Control Requests()
        {
            // Spotify
            var spStatus = Ui.P("");
            var clientId = new TextBox { Watermark = "Spotify client id (32 characters)", Width = 320, Text = _e.Cfg.SpotifyClientId };
            var spConnect = Ui.Btn("Connect Spotify", true);
            var spOff = Ui.Btn("Disconnect");
            spConnect.Click += async (_, _) =>
            {
                spConnect.IsEnabled = false; spStatus.Text = "Finish signing in to Spotify in your browser…"; spStatus.Foreground = Ui.Muted;
                string err = await _e.Spotify.ConnectAsync(clientId.Text);
                spConnect.IsEnabled = true;
                if (err != null) { spStatus.Text = err; spStatus.Foreground = Ui.Warn; } else _refresh();
            };
            spOff.Click += (_, _) => { _e.Spotify.Disconnect(); _refresh(); };
            var spHelp = Ui.P("Requests go into your Spotify queue. Use your own Spotify app (the same one as on Windows): make one at developer.spotify.com, add the redirect http://127.0.0.1:4002/auth, and paste its client id here.", Ui.Muted, 12);
            var devLink = Ui.Btn("Open the Spotify dashboard"); devLink.Click += (_, _) => App.Open("https://developer.spotify.com/dashboard");

            // Twitch
            var twStatus = Ui.P("");
            var twConnect = Ui.Btn("Connect Twitch", true);
            var twOff = Ui.Btn("Disconnect");
            twConnect.Click += async (_, _) =>
            {
                twConnect.IsEnabled = false; twStatus.Text = "Finish signing in to Twitch in your browser…"; twStatus.Foreground = Ui.Muted;
                string err = await _e.Chat.SignInAsync();
                twConnect.IsEnabled = true;
                if (err != null) { twStatus.Text = err; twStatus.Foreground = Ui.Warn; } else _refresh();
            };
            twOff.Click += (_, _) => { _e.Chat.SignOut(); _refresh(); };

            // options
            var chatReq = new CheckBox { Content = "Take requests from Twitch chat", IsChecked = _e.Cfg.ChatRequests, Foreground = Ui.Text };
            var webReq = new CheckBox { Content = "Take requests from your web request page", IsChecked = _e.Cfg.WebRequests, Foreground = Ui.Text };
            var cmd = new TextBox { Text = _e.Cfg.RequestCmd, Width = 90 };
            var per = new NumericUpDown { Minimum = 1, Maximum = 20, Value = _e.Cfg.MaxPerUser, Width = 130, FormatString = "0" };
            var mins = new NumericUpDown { Minimum = 1, Maximum = 60, Value = _e.Cfg.MaxMinutes, Width = 130, FormatString = "0" };
            void save()
            {
                _e.Cfg.ChatRequests = chatReq.IsChecked == true; _e.Cfg.WebRequests = webReq.IsChecked == true;
                string c = (cmd.Text ?? "").Trim(); _e.Cfg.RequestCmd = c.Length > 1 && !c.Contains(' ') ? (c.StartsWith('!') ? c : "!" + c) : "!sr";
                _e.Cfg.MaxPerUser = (int)(per.Value ?? 2); _e.Cfg.MaxMinutes = (int)(mins.Value ?? 10); _e.Cfg.Save();
            }
            chatReq.IsCheckedChanged += (_, _) => save(); webReq.IsCheckedChanged += (_, _) => save();
            cmd.LostFocus += (_, _) => { save(); cmd.Text = _e.Cfg.RequestCmd; }; per.ValueChanged += (_, _) => save(); mins.ValueChanged += (_, _) => save();
            var reqPage = Ui.Btn("Set up the request page"); reqPage.Click += (_, _) => App.Open(Svc.Site + "/requests");

            // queue
            var queue = new StackPanel { Spacing = 6 };

            string shownSp = null, shownTw = null, shownQ = null;
            _refresh = () =>
            {
                string spKey = _e.Spotify.Connected + _e.Spotify.UserName, twKey = _e.Chat.Connected + _e.Cfg.TwitchToken.Length.ToString();
                if (spKey != shownSp) { shownSp = spKey;
                spStatus.Text = _e.Spotify.Connected ? $"Connected{(_e.Spotify.UserName.Length > 0 ? " as " + _e.Spotify.UserName : "")}." : "Not connected.";
                spStatus.Foreground = _e.Spotify.Connected ? Ui.Good : Ui.Muted;
                spConnect.IsVisible = clientId.IsVisible = !_e.Spotify.Connected; spOff.IsVisible = _e.Spotify.Connected; }
                if (twKey != shownTw) { shownTw = twKey;
                twStatus.Text = _e.Chat.Connected ? $"Connected to #{_e.Cfg.TwitchLogin}." : _e.Cfg.TwitchToken.Length > 0 ? "Connecting to chat…" : "Not connected.";
                twStatus.Foreground = _e.Chat.Connected ? Ui.Good : Ui.Muted;
                twConnect.IsVisible = _e.Cfg.TwitchToken.Length == 0; twOff.IsVisible = !twConnect.IsVisible; }

                var q = _e.Queue;
                string qKey = string.Join("|", q.ConvertAll(r => r.TrackId + r.Requester));
                if (qKey == shownQ) return; // only redraw the queue when it changes, so the buttons stay clickable
                shownQ = qKey;
                queue.Children.Clear();
                if (q.Count == 0) queue.Children.Add(Ui.P("Nothing requested yet."));
                for (int i = 0; i < q.Count; i++)
                {
                    var r = q[i];
                    var rm = Ui.Btn("Remove"); rm.Padding = new Thickness(10, 4);
                    rm.Click += async (_, _) => await _e.RemoveAsync(r);
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("28,*,Auto") };
                    row.Children.Add(new TextBlock { Text = (i + 1).ToString(), Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center });
                    var txt = Ui.Stack(1, new TextBlock { Text = $"{r.Artist} - {r.Title}", Foreground = Ui.Text, TextTrimming = TextTrimming.CharacterEllipsis }, Ui.P($"{r.Length} · requested by {r.Requester}", Ui.Muted, 12));
                    Grid.SetColumn(txt, 1); row.Children.Add(txt);
                    Grid.SetColumn(rm, 2); row.Children.Add(rm);
                    queue.Children.Add(new Border { Background = Ui.Track, CornerRadius = new CornerRadius(9), Padding = new Thickness(12, 8), Child = row });
                }
            };

            return Ui.Stack(0,
                Ui.H1("Song requests"),
                Ui.P("Viewers request songs in Twitch chat or on your request page, and they go straight into your Spotify queue.").With(m: new Thickness(0, 0, 0, 18)),
                Ui.Card(Ui.Stack(8, Ui.H2("Spotify"), spStatus, spHelp, Ui.Row(clientId, spConnect, spOff), devLink)),
                Ui.Card(Ui.Stack(8, Ui.H2("Twitch chat"), twStatus, Ui.P("Streamify reads your chat and answers as you."), Ui.Row(twConnect, twOff))),
                Ui.Card(Ui.Stack(10, Ui.H2("Options"), chatReq, webReq,
                    Ui.Row(Ui.P("Request command", Ui.Text), cmd), Ui.Row(Ui.P("Songs per viewer in the queue", Ui.Text), per), Ui.Row(Ui.P("Longest song (minutes)", Ui.Text), mins),
                    Ui.P("Chat commands: !sr (or yours), !song, !lyrics, !queue, !wrongsong, and !skip for you and your mods.", Ui.Muted, 12), reqPage)),
                Ui.Card(Ui.Stack(8, Ui.H2("Queue"), queue)));
        }

        // ================= Overlays =================
        private Control Overlays()
        {
            var list = new StackPanel { Spacing = 8 };
            var note = Ui.P("");
            var studio = Ui.Btn("Open the overlay studio", true); studio.Click += (_, _) => App.Open(Svc.Site + "/overlays");
            (string name, string desc, string path)[] items =
            [
                ("Now playing", "The song card, with dozens of looks to pick from in the studio.", "/overlay"),
                ("Synced lyrics", "Lyrics that follow along with the song.", "/lyrics"),
                ("Up next", "What's coming after this song.", "/upnext"),
                ("Request alerts", "Pops up when someone requests a song.", "/requestalerts"),
                ("Album art wall", "A wall of the covers you've played.", "/wall"),
                ("Top requesters", "Who's requested the most this stream.", "/board"),
                ("End credits", "Every song from the stream, rolled like movie credits.", "/credits"),
                ("Camera frame", "A frame for your camera that moves with the music.", "/camframe"),
            ];
            string shownSid = null;
            _refresh = () =>
            {
                string sid = _e.Svc.Uuid;
                if (sid == shownSid) return;
                shownSid = sid;
                list.Children.Clear();
                note.Text = sid.Length > 0 ? "Copy a link into an OBS browser source (1920×1080 works for all of them). The studio has every style and setting." : "Sign in on Overview to get your overlay links.";
                foreach (var (name, desc, path) in items)
                {
                    string url = $"{Svc.Site}{path}?streamify={Uri.EscapeDataString(sid)}";
                    var copy = Ui.Btn("Copy link"); var open = Ui.Btn("Preview");
                    copy.IsEnabled = open.IsEnabled = sid.Length > 0;
                    copy.Click += async (_, _) => { var cb = GetTopLevel(this)?.Clipboard; if (cb != null) { await cb.SetTextAsync(url); copy.Content = "Copied ✓"; await Task.Delay(1500); copy.Content = "Copy link"; } };
                    open.Click += (_, _) => App.Open(url);
                    var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                    g.Children.Add(Ui.Stack(2, new TextBlock { Text = name, Foreground = Ui.Text, FontWeight = FontWeight.SemiBold, FontSize = 14 }, Ui.P(desc, Ui.Muted, 12)));
                    var btns = Ui.Row(copy, open); Grid.SetColumn(btns, 1); g.Children.Add(btns);
                    list.Children.Add(new Border { Background = Ui.Track, CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10), Child = g });
                }
            };
            return Ui.Stack(0, Ui.H1("Overlays"), note.With(m: new Thickness(0, 0, 0, 14)), Ui.Card(Ui.Stack(10, list, studio)));
        }

        // ================= Settings =================
        private Control Settings()
        {
            var ver = Ui.P($"Streamify {App.Version} for Mac", Ui.Text, 14);
            var check = Ui.Btn("Check for updates");
            var checkMsg = Ui.P("");
            check.Click += async (_, _) => { check.IsEnabled = false; checkMsg.Text = "Checking…"; checkMsg.Text = await CheckUpdatesAsync(true); check.IsEnabled = true; };
            var folder = Ui.Btn("Open the Streamify folder"); folder.Click += (_, _) => { Directory.CreateDirectory(Config.Folder); App.Open(Config.Folder); };
            var help = Ui.Btn("Help and guides"); help.Click += (_, _) => App.Open(Svc.Site + "/streamify/help/");
            var dash = Ui.Btn("Your Streamify page"); dash.Click += (_, _) => App.Open(Svc.Site + "/streamify");
            var x = Ui.Btn("Follow Jacob Lucado on X"); x.Click += (_, _) => App.Open("https://x.com/intent/follow?screen_name=twit_user69");
            var login = new CheckBox { Content = "Open Streamify when I log in", IsChecked = App.Login.On, Foreground = Ui.Text };
            login.IsCheckedChanged += (_, _) => App.Login.Set(login.IsChecked == true);
            return Ui.Stack(0, Ui.H1("Settings"), Ui.Card(Skins.Shelf()),
                Ui.Card(Ui.Stack(8, Ui.H2("Running"), login, Ui.P("Closing the window keeps Streamify going in the menu bar, so your overlays never stop mid-stream. Quit it from the menu bar icon.", Ui.Muted, 12))),
                Ui.Card(Ui.Stack(10, ver, Ui.Row(check), checkMsg)),
                Ui.Card(Ui.Stack(10, Ui.H2("More"), Ui.Row(dash, help, folder))),
                Ui.Card(Ui.Stack(8, Ui.H2("Credits"), Ui.P("Made by Jacob Lucado.", Ui.Text), Ui.Row(x))));
        }

        // ================= updates =================
        private async Task<string> CheckUpdatesAsync(bool manual = false)
        {
            var (v, url) = await Svc.LatestMacAsync();
            if (string.IsNullOrEmpty(v) || string.IsNullOrEmpty(url)) return manual ? "Couldn't check right now. Try again in a bit." : "";
            if (!Version.TryParse(v, out var latest) || !Version.TryParse(App.Version, out var mine) || latest <= mine) return "You're on the newest version.";
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                var get = Ui.Btn("Download", true); get.Click += (_, _) => App.Open(url);
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                g.Children.Add(new TextBlock { Text = $"Streamify {v} is out. Download it, then drag it into Applications to replace this one.", Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
                Grid.SetColumn(get, 1); g.Children.Add(get);
                _updateBar.Child = g; _updateBar.IsVisible = true;
            });
            return $"Streamify {v} is out. Use the Download button at the top.";
        }
    }

    internal static class ControlExt
    {
        public static T With<T>(this T c, Thickness? m = null) where T : Control { if (m.HasValue) c.Margin = m.Value; return c; }
    }
}
