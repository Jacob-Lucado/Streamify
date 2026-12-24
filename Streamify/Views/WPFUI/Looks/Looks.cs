using Streamify.Util.Core;
using Streamify.Util.General;
using Streamify.Util.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using static Streamify.Views.WPFUI.Looks.LookKit;
using Theme = Streamify.Util.General.AppTheme;

namespace Streamify.Views.WPFUI.Looks
{
    /// <summary>The cover down one side, everything else beside it.</summary>
    internal sealed class CoverLook : HomeLook
    {
        private readonly Pane _pic; private readonly FitText _title, _now; private readonly TextBlock _by, _before, _after, _live; private readonly Ellipse _dot; private readonly AskCard _ask; private readonly NextList _next;
        public CoverLook(Theme t, Paint p, bool demo) : base(t, p, demo)
        {
            _pic = new Pane(p.Panel, 0, 900); _title = Title(76); _by = T(p.Text, 18, true); _before = T(p.Soft, 18); _now = new FitText { Family = p.Font, Weight = FontWeights.Bold, Most = 27, Least = 17, Lines = 2, Leading = 1.1, Ink = B(p.Text) }; _after = T(p.Soft, 18);
            _live = Text(p.Font, p.Dark ? p.Text : Colors.White, 14, true); _dot = new Ellipse { Width = 9, Height = 9, Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            Border chip = new() { Background = B(p.Dark ? p.Panel : p.Text), CornerRadius = new CornerRadius(18), Padding = new Thickness(14, 8, 16, 8), Margin = new Thickness(18), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Child = new StackPanel { Orientation = Orientation.Horizontal }.Put(_dot, _live) };
            _ask = new AskCard(p, p.Dark ? p.Raised : Colors.White, p.Text, 14); _next = new NextList(p, p.Text, p.Soft, 3, true);
            StackPanel words = new StackPanel { VerticalAlignment = VerticalAlignment.Center }.Put(_before, M(_now, 0, 3, 0, 3), _after);
            Grid buttons = Cols("auto", "auto", "auto", "*", "auto").Put(At(PlayButton, 0, 0), At(Gap(SkipButton, 10), 0, 1), At(Gap(KeepButton, 8), 0, 2), At(DoorButton, 0, 4)); foreach (FrameworkElement b in buttons.Children) b.VerticalAlignment = VerticalAlignment.Center;
            Grid side = Rows("auto", "auto", "auto", "*", "auto", "auto", "auto").Put(At(Extras(p.Text), 0), At(new Grid { MaxHeight = 150, Margin = new Thickness(0, 2, 0, 0) }.Put(_title), 1), At(M(_by, 0, 6), 2), At(new Grid { ClipToBounds = true, Margin = new Thickness(0, 8, 0, 8) }.Put(words), 3), At(M((FrameworkElement)Progress(p.Text, Hue.Mix(p.Bg, p.Text, 0.25)), 0, 0, 0, 12), 4), At(buttons, 5),
                At(new Border { BorderBrush = B(p.Text, 0.55), BorderThickness = new Thickness(0, 2, 0, 0), Padding = new Thickness(0, 12, 0, 0), Margin = new Thickness(0, 14, 0, 0), MinHeight = 74, Child = new Grid().Put(_next, _ask) }, 6));
            side.Margin = new Thickness(32, 12, 28, 18); Root.Put(Cols("0.62*", "*").Put(At(_pic, 0, 0), At(chip, 0, 0), At(side, 0, 1)));
        }
        protected override void Draw(LookData d)
        {
            _pic.Set(d.Cover); _title.Text = d.Title; Say(_by, d.By); Say(_before, d.Before); _now.Text = d.Note ?? d.Line; Say(_after, d.After); Say(_live, d.Playing ? "On your stream now" : "Paused"); _dot.Fill = d.Playing ? Brushes.MediumSpringGreen : Brushes.Orange;
            _ask.Set(d); _next.Set(d); _next.Visibility = d.Asks.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>The song on top in the cover's color, and the viewers with their signs below it.</summary>
    internal sealed class MixLook : HomeLook
    {
        private readonly Pane _pic; private readonly FitText _title, _now; private readonly TextBlock _by, _after, _hint; private readonly StackPanel _crowd = new() { Orientation = Orientation.Horizontal }; private readonly NextList _next; private readonly Color _card, _ink; private string _key = "-"; private readonly List<(TranslateTransform T, double Off)> _bob = []; private double _time;
        public MixLook(Theme t, Paint p, bool demo) : base(t, p, demo)
        {
            Color floor = p.Dark ? p.Panel : Hue.Mix(p.Bg, p.Text, 0.09); _card = p.Dark ? Hue.Mix(p.Raised, p.Text, 0.06) : Colors.White; _ink = p.Text;
            _pic = new Pane(p.Panel, 0, 700); _title = Title(74); _by = T(p.Text, 17, true); _now = new FitText { Family = p.Font, Weight = FontWeights.Bold, Most = 25, Least = 16, Lines = 2, Leading = 1.08, Ink = B(p.Text) }; _after = T(p.Soft, 17); _hint = T(p.Soft, 16, wrap: true); _next = new NextList(p, p.Text, p.Soft, 3, false, 40);
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal }.Put(PlayButton, Gap(SkipButton, 10), Gap(KeepButton, 8), Gap(DoorButton, 14)); foreach (FrameworkElement b in buttons.Children) b.VerticalAlignment = VerticalAlignment.Center;
            Grid left = Rows("auto", "auto", "*", "auto").Put(At(new Grid { MaxHeight = 118 }.Put(_title), 0), At(M(_by, 0, 5), 1), At(new Grid { ClipToBounds = true, Margin = new Thickness(0, 6, 0, 6) }.Put(new StackPanel { VerticalAlignment = VerticalAlignment.Center }.Put(_now, M(_after, 0, 3))), 2), At(buttons, 3)); left.Margin = new Thickness(30, 16, 24, 14);
            Grid art = new Grid().Put(_pic, new Border { Background = B(p.Bg, 0.86), CornerRadius = new CornerRadius(20), Padding = new Thickness(6, 0, 2, 0), Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Child = Extras(p.Text) });
            Grid head = Cols("*", "0.58*").Put(At(left, 0, 0), At(art, 0, 1));
            StackPanel line = new StackPanel().Put(Head("Next up"), _next); Grid people = Cols("*", 206).Put(At(new Grid { ClipToBounds = true }.Put(_crowd, M(_hint, 4, 14, 20)), 0, 0), At(M(line, 0, 18, 22), 0, 1)); people.Margin = new Thickness(22, 10, 0, 0);
            Grid low = new Grid { Background = B(floor), ClipToBounds = true }.Put(people, new Grid { VerticalAlignment = VerticalAlignment.Top }.Put(Progress(p.Text, Hue.Mix(floor, p.Dark ? p.Text : Colors.White, 0.3), 10, 0, false)));
            Root.Put(Rows("1.12*", "*").Put(At(head, 0), At(low, 1))); _crowd.SizeChanged += (_, _) => { }; people.SizeChanged += (_, e) => { if (e.WidthChanged) { _wide = Math.Max(0, e.NewSize.Width - 206); Again(); } };
            Moves.Add((dt, beat) => { _time += dt; foreach ((TranslateTransform T, double Off) b in _bob) b.T.Y = -Math.Abs(Math.Sin(_time * 2.6 + b.Off)) * (Playing ? 3 : 1.5) - beat * 13; });
        }
        private double _wide = 640;
        private TextBlock Head(string s) { TextBlock t = T(P.Text, 19, true); t.Text = s; t.Margin = new Thickness(0, 0, 0, 10); return t; }

        protected override void Draw(LookData d)
        {
            _pic.Set(d.Cover); _title.Text = d.Title; Say(_by, d.By); _now.Text = d.Note ?? d.Line; Say(_after, d.After); _next.Set(d);
            int fit = Math.Max(1, (int)(_wide / 204)); List<LookSong> show = d.Asks.Take(fit).ToList(); int line = 0; foreach (LookSong s in d.Next) { line++; if (show.Count >= fit) break; if (s.Who.Length > 0) show.Add(new LookSong { Title = s.Title, Who = $"{s.Who}, {Place(line)}" }); }
            string key = fit + string.Join("/", show.Select(s => s.Key + (s.Ask != null))) + d.Open; if (key == _key) return; _key = key; _crowd.Children.Clear(); _bob.Clear(); List<string> taken = [];
            if (show.Count == 0) for (int i = 0; i < fit; i++) _crowd.Children.Add(Fan(Faces[(i * 3 + 1) % Faces.Length], null, i)); else for (int i = 0; i < show.Count; i++) { string f = Face(show[i].Who.Split(',')[0], taken); taken.Add(f); _crowd.Children.Add(Fan(f, show[i], i)); }
            Say(_hint, show.Count > 0 ? "" : d.Open ? "Nobody's asking yet. When chat wants a song, they hold it up here." : "Requests are closed, so the crowd is just here for the music.");
        }
        private static string Place(int n) => n == 1 ? "up next" : n switch { 2 => "2nd in line", 3 => "3rd in line", _ => $"{n}{(n % 10 == 1 && n != 11 ? "st" : n % 10 == 2 && n != 12 ? "nd" : n % 10 == 3 && n != 13 ? "rd" : "th")} in line" };

        private Grid Fan(string face, LookSong s, int i)
        {
            TranslateTransform move = new(); _bob.Add((move, i * 1.3)); Image who = new() { Source = Pic($"{Art}{face}.png", 320), Height = s == null ? 170 : 148, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, RenderTransform = move, Margin = new Thickness(0, s == null ? 74 + i % 2 * 18 : 8 + i % 2 * 8, 0, 0) }; RenderOptions.SetBitmapScalingMode(who, BitmapScalingMode.HighQuality);
            Grid g = new() { Width = 192, Margin = new Thickness(0, 0, 12, 0) }; g.Children.Add(who); if (s == null) return g;
            FitText song = new() { Family = P.Font, Weight = FontWeights.Bold, Most = 20, Least = 14, Lines = 1, Ink = B(_ink), Text = s.Title }; TextBlock by = T(_ink, 13); by.Text = s.Who; StackPanel inside = new StackPanel().Put(song, by);
            if (s.Ask != null || Demo && s.Artist.Length > 0) inside.Put(M(Cols("1.2*", 7, "*").Put(At(Press("Play it", _ink, _card, () => _ = LookData.Yes(s), 36, 9, 6, 14.5, font: P.Font, say: $"Play {s.Title}"), 0, 0), At(Press("Pass", _card, _ink, () => _ = LookData.No(s), 36, 9, 6, 14.5, empty: true, font: P.Font, say: $"Pass on {s.Title}"), 0, 2)), 0, 7));
            g.Children.Add(new Border { Background = B(_card), CornerRadius = new CornerRadius(11), Padding = new Thickness(12, 8, 12, 10), Margin = new Thickness(0, 106 + i % 2 * 8, 0, 0), VerticalAlignment = VerticalAlignment.Top, Child = inside, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(i % 2 == 0 ? -1.6 : 1.8), Effect = Shade() }); return g;
        }
    }

    /// <summary>Tonight's songs on a sheet of paper.</summary>
    internal sealed class SetListLook : HomeLook
    {
        private static readonly Color Sheet = Color.FromRgb(0xF6, 0xF8, 0xF9), Pen = Color.FromRgb(0x14, 0x17, 0x1A), Blue = Color.FromRgb(0x1F, 0x4F, 0xD8), Gone = Color.FromRgb(0x6B, 0x72, 0x78);
        private readonly Pane _pic; private readonly StackPanel _list = new(); private readonly TextBlock _day, _start, _state; private readonly AskCard _ask; private readonly FontFamily _marker = AppThemes.Letters("Marker"); private readonly Grid _page; private string _key = "-"; private double _tall = 380;
        public SetListLook(Theme t, Paint p, bool demo) : base(t, p, demo)
        {
            _day = Text(P.Font, Pen, 18, true); _start = Text(_marker, Blue, 19); _state = T(p.Soft, 14, wrap: true); _pic = new Pane(p.Panel, 0, 600); _ask = new AskCard(p, p.Raised, p.Text, 0, "Write it down", "Not tonight", true);
            _page = Rows("auto", "*").Put(At(Cols("*", "auto").Put(At(_day, 0, 0), At(_start, 0, 1)), 0), At(new Grid { ClipToBounds = true, Margin = new Thickness(-16, 10, -16, 0) }.Put(_list), 1)); _page.Margin = new Thickness(34, 34, 34, 0);
            Border paper = new() { Background = B(Sheet), Margin = new Thickness(26, 24, 8, -40), Child = _page, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(-1.1), Effect = Shade(24, 6, 0.4) };
            Border Tape(double l, double r, double a) => new() { Background = B(Color.FromRgb(12, 14, 16)), Width = 108, Height = 30, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = l > 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right, Margin = new Thickness(l, 10, r, 0), RenderTransform = new RotateTransform(a) };
            Button pause = Press(null, p.Accent, p.OnAccent, () => _ = PlayerControls.PlayPauseAsync(), 50, 0, 10, say: "Play or pause"); _big = Text(p.Font, p.OnAccent, 18, true); pause.Content = _big; Button cross = Press("Cross off", p.Raised, p.Text, () => _ = PlayerControls.SkipAsync(), 50, 0, 10, 16, font: p.Font);
            KeepButton.Height = DoorButton.Height = 40; Grid keep = Cols("auto", 8, "*").Put(At(KeepButton, 0, 0), At(DoorButton, 0, 2)); keep.Margin = new Thickness(0, 8, 0, 0); KeepButton.Template = DoorButton.Template = pause.Template; DoorButton.Background = B(p.Raised); DoorButton.Foreground = B(p.Text); if (DoorButton.Content is TextBlock dt) { dt.Foreground = B(p.Text); dt.FontSize = 14; } if (KeepButton.Content is TextBlock kt) kt.FontSize = 14;
            Grid side = Rows("auto", "*", "auto", "auto", "auto", "auto", "auto").Put(At(Extras(p.Text), 0), At(new Grid { Margin = new Thickness(0, 6, 0, 10) }.Put(_pic), 1), At(Progress(p.Accent, p.Raised, 7, 0, true, true), 2), At(M(Cols("1.4*", 8, "*").Put(At(pause, 0, 0), At(cross, 0, 2)), 0, 10), 3), At(keep, 4), At(M(_ask, 0, 10), 5), At(M(_state, 0, 10), 6)); side.Margin = new Thickness(20, 12, 24, 16);
            Root.Put(Cols("1.75*", "*").Put(At(new Grid { ClipToBounds = true }.Put(paper, Tape(80, 0, -3), Tape(0, 60, 4)), 0, 0), At(side, 0, 1))); _page.SizeChanged += (_, e) => { double h = e.NewSize.Height - 40; if (Math.Abs(h - _tall) > 8) { _tall = h; Again(); } };
        }
        private readonly TextBlock _big;
        protected override void Draw(LookData d)
        {
            _pic.Set(d.Cover); Say(_big, d.Playing ? "Pause" : "Play"); _ask.Set(d); Say(_state, d.Asks.Count > 0 ? "" : d.Note == null && d.Line.Length > 0 ? d.Line : d.Open ? "Chat can add to the list." : "The list is closed to chat."); _state.MaxHeight = 40; Say(_day, LookData.Began.ToString("dddd") + (LookData.Began.Hour >= 17 ? " night" : LookData.Began.Hour >= 12 ? " afternoon" : " morning")); Say(_start, "started " + LookData.Began.ToShortTimeString());
            if (Demo) { Say(_day, "Thursday night"); Say(_start, "started 7:02"); }
            int rows = Math.Max(2, (int)((_tall - 46 - 66) / 48)), done = Math.Min(Math.Min(2, d.Done.Count), Math.Max(0, rows - 2)); string key = $"{rows}/{string.Join("/", d.Done.TakeLast(done))}//{d.Title}{d.Who}{string.Join("/", d.Next.Take(rows - done).Select(s => s.Key))}"; if (key == _key) return; _key = key; _list.Children.Clear();
            foreach (string s in d.Done.TakeLast(done)) _list.Children.Add(Row(s, "", 48, 30, Gone, null, true)); _list.Children.Add(Row(d.Title, d.Who.Length > 0 ? $"for {d.Who}" : "", 66, 44, P.OnAccent, P.Accent, false));
            foreach (LookSong s in d.Next.Take(rows - done)) _list.Children.Add(Row(s.Title, s.Who, 48, 30, Pen, null, false)); if (d.Next.Count == 0) { TextBlock e = Text(_marker, Blue, 20); e.Text = "room for more"; e.Margin = new Thickness(16, 12, 0, 0); _list.Children.Add(e); }
        }
        private Border Row(string song, string who, double h, double size, Color ink, Color? back, bool gone)
        {
            FitText s = new() { Family = P.Big, Weight = FontWeights.Normal, Most = size, Least = size * 0.62, Lines = 1, Ink = B(ink), Text = song, Strike = gone, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left }; TextBlock w = Text(_marker, back == null || Hue.Contrast(Blue, back.Value) > 3.4 ? Blue : ink, 20); w.Text = who; w.VerticalAlignment = VerticalAlignment.Center; w.MaxWidth = 170; w.Margin = new Thickness(12, 0, 0, 0); if (back != null) w.RenderTransform = new RotateTransform(-3);
            return new Border { Height = h, Background = back is { } c ? B(c) : Brushes.Transparent, Padding = new Thickness(16, 0, 16, 0), Child = Cols("*", "auto").Put(At(s, 0, 0), At(w, 0, 1)) };
        }
    }

    /// <summary>Little lamps that show how loud something is.</summary>
    internal sealed class Lamps : FrameworkElement
    {
        private readonly bool _up; private readonly int _n; private readonly Brush _off, _low, _mid, _top; private double _v; private int _lit = -1;
        public Lamps(int n, bool up, Color off, Color low, Color mid, Color top) { _n = n; _up = up; _off = B(off); _low = B(low); _mid = B(mid); _top = B(top); IsHitTestVisible = false; }
        public double Value { get => _v; set { _v = Math.Clamp(value, 0, 1); int l = (int)Math.Round(_v * _n); if (l != _lit) { _lit = l; InvalidateVisual(); } } }
        protected override void OnRender(DrawingContext dc)
        {
            double step = (_up ? ActualHeight : ActualWidth) / _n; if (step < 1.5) return; double gap = Math.Min(3, step * 0.28);
            for (int i = 0; i < _n; i++) { Brush b = i >= _lit ? _off : i >= _n * 0.86 ? _top : i >= _n * 0.62 ? _mid : _low; dc.DrawRoundedRectangle(b, null, _up ? new Rect(0, ActualHeight - (i + 1) * step + gap / 2, ActualWidth, step - gap) : new Rect(i * step, 0, step - gap, ActualHeight), 1.5, 1.5); }
        }
    }

    /// <summary>Faders, lamps and sound pads.</summary>
    internal sealed class DeskLook : HomeLook
    {
        private readonly Pane _pic; private readonly FitText _title; private readonly TextBlock _by, _left, _line, _air, _big; private readonly Border _airBox; private readonly Lamps _bar; private readonly AskCard _ask; private readonly Color _metal, _edge; private readonly List<Strip> _strips = []; private readonly UniformGrid3 _pads; private string _padKey = "-"; private DateTime _read = DateTime.MinValue; private int? _vol = 80;
        private static readonly Color Black = Color.FromRgb(16, 17, 15);

        private sealed class Strip { public Slider Fader; public Lamps Lamp; public TextBlock Note, Act; public Button Button; public Func<LookData, (double? Value, string Note, string Act, bool Lit)> Look; public DateTime Moved; public bool Setting; public TextBlock Count; }
        private sealed class UniformGrid3 : System.Windows.Controls.Primitives.UniformGrid { public UniformGrid3() { Columns = 3; Rows = 3; } }

        public DeskLook(Theme t, Paint p, bool demo) : base(t, p, demo)
        {
            _metal = p.Panel; _edge = Hue.Mix(p.Bg, Colors.Black, 0.32); _pic = new Pane(Color.FromRgb(40, 38, 32), 5, 260) { Width = 108, Height = 108 }; _title = Title(50, 1, p.Lamp); _by = T(p.Lamp, 16); _left = T(p.Lamp, 16); _line = T(Hue.Mix(p.Lamp, Black, 0.3), 15, wrap: true); _air = T(Colors.White, 16, true); _big = T(p.OnAccent, 19, true);
            _airBox = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(15, 7, 15, 8), Child = _air }; TextBlock name = T(p.Text, 21, true); name.Text = "Streamify"; name.VerticalAlignment = VerticalAlignment.Center;
            Grid head = Cols("auto", "auto", "*").Put(At(name, 0, 0), At(M(_airBox, 16), 0, 1), At(Extras(p.Text), 0, 2)); _bar = new Lamps(44, false, Hue.Mix(Black, p.Lamp, 0.2), p.Lamp, p.Lamp, p.Lamp) { Height = 17, Margin = new Thickness(0, 9, 0, 0) };
            Grid song = Rows("*", "auto", "auto").Put(At(new Grid().Put(new Grid { VerticalAlignment = VerticalAlignment.Bottom }.Put(_title)), 0), At(M(Cols("*", "auto").Put(At(_by, 0, 0), At(M(_left, 12), 0, 1)), 0, 4), 1), At(_bar, 2));
            _ask = new AskCard(p, Color.FromRgb(44, 41, 33), p.Lamp, 6, stacked: true); Border more = new() { BorderBrush = B(Hue.Mix(Black, p.Lamp, 0.25)), BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(16, 0, 0, 0), Child = new Grid { ClipToBounds = true }.Put(_line, _ask) };
            Border screen = new() { Background = B(Black), CornerRadius = new CornerRadius(10), BorderBrush = B(Color.FromRgb(51, 58, 55)), BorderThickness = new Thickness(4), Padding = new Thickness(14, 10, 14, 10), Height = 140, Child = Cols("auto", "*", 212).Put(At(_pic, 0, 0), At(M(song, 18, 0, 18), 0, 1), At(more, 0, 2)) };

            Grid strips = Cols("*", 10, "*", 10, "*", 10, "*"); void Add(int col, string title, Func<LookData, (double?, string, string, bool)> look, Action<int> set, Action act) => strips.Children.Add(At(Make(title, look, set, act), 0, col));
            Add(0, "Music", d => (Demo ? 0.8 : _vol is { } v ? v / 100.0 : null, Demo ? "80%" : _vol is { } n ? $"{n}%" : "No volume here", d.Playing ? "Pause" : "Play", !d.Playing), v => { _vol = v; _ = PlayerControls.SetVolumeAsync(v); }, () => _ = PlayerControls.PlayPauseAsync());
            Add(2, "Requests", d => (Math.Min(1, d.WaitingCount / 10.0), d.WaitingCount == 0 ? "None waiting" : $"{d.WaitingCount} waiting", d.Open ? "Open" : "Closed", d.Open), null, () => _ = PlayerControls.ToggleRequestsAsync());
            Add(4, "When I talk", d => (MusicTools.Current.DuckTo / 100.0, $"Down to {MusicTools.Current.DuckTo}%", Demo || MusicTools.Current.Duck ? "On" : "Off", Demo || MusicTools.Current.Duck), v => { MusicTools.Current.DuckTo = v; MusicTools.Save(); }, () => { MusicTools.Current.Duck = !MusicTools.Current.Duck; MusicTools.Save(); MusicTools.Mic.Apply(); });
            Add(6, "Radio", d => (Demo ? 0.55 : RadioPlayer.Volume / 100.0, Demo ? "Off" : RadioPlayer.Wanted ? RadioPlayer.Station?.Name ?? "On" : "Off", !Demo && RadioPlayer.Wanted ? "Stop" : "Start", !Demo && RadioPlayer.Wanted), v => RadioPlayer.SetVolume(v), Radio);

            Button Key(object c, Color back, Color ink, Action a, string say = null) { Button b = Press(c, back, ink, a, 52, 8, 8, 17, font: p.Font, say: say); b.Effect = Under(back); return b; }
            Button play = Key(_big, p.Accent, p.OnAccent, () => _ = PlayerControls.PlayPauseAsync(), "Play or pause"); _keepKey = Key("Keep", p.Raised, p.Text, Favorites.ToggleCurrent); _pads = new UniformGrid3 { Margin = new Thickness(-5, 5, -5, -5) };
            Grid keys = Rows("auto", "*").Put(At(Cols("1.4*", 10, "*", 10, "*").Put(At(play, 0, 0), At(Key("Skip", p.Raised, p.Text, () => _ = PlayerControls.SkipAsync()), 0, 2), At(_keepKey, 0, 4)), 0), At(_pads, 1));
            Root.Put(M(Rows("auto", 12, "auto", 14, "*").Put(At(head, 0), At(screen, 2), At(Cols("1.35*", 16, "*").Put(At(strips, 0, 0), At(keys, 0, 2)), 4)), 20, 12, 20, 18));
            Moves.Add((_, beat) => { if (_strips.Count > 0) _strips[0].Lamp.Value = Playing ? beat * 1.15 : 0; });
        }
        private readonly Button _keepKey;
        private static System.Windows.Media.Effects.DropShadowEffect Under(Color c) { System.Windows.Media.Effects.DropShadowEffect e = new() { BlurRadius = 0, ShadowDepth = 4, Direction = 270, Opacity = 1, Color = Hue.Mix(c, Colors.Black, 0.38) }; e.Freeze(); return e; }

        // the radio only sounds when it's the source, so a first press on another source goes to its page
        private static void Radio()
        {
            if (RadioPlayer.Wanted) RadioPlayer.Pause(); else if (Settings.Player == Enums.PlayerType.Radio && (RadioPlayer.Station ?? RadioPlayer.Data.Mine.FirstOrDefault()) is { } s) RadioPlayer.Play(s); else (Application.Current.MainWindow as ShellWindow)?.Go(typeof(Pages.RadioPage));
        }

        private static ControlTemplate _slide;
        private static ControlTemplate Slide => _slide ??= (ControlTemplate)XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'><Grid Background='Transparent'><Border Width='7' CornerRadius='3.5' Background='{TemplateBinding Foreground}'/><Track x:Name='PART_Track'><Track.Thumb><Thumb Cursor='SizeNS'><Thumb.Template><ControlTemplate TargetType='Thumb'><Grid Width='42' Height='30'><Border CornerRadius='5' Background='{Binding Background, RelativeSource={RelativeSource AncestorType=Slider}}' BorderBrush='#66000000' BorderThickness='0,0,0,4'/><Border Height='3' Margin='5,0,5,3' VerticalAlignment='Center' Background='{Binding Foreground, RelativeSource={RelativeSource AncestorType=Slider}}'/></Grid></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track></Grid></ControlTemplate>");

        private Border Make(string title, Func<LookData, (double?, string, string, bool)> look, Action<int> set, Action act)
        {
            Strip s = new() { Look = look, Note = T(P.Soft, 13.5), Lamp = new Lamps(12, true, Hue.Mix(_metal, P.Text, 0.2), Color.FromRgb(0x1F, 0x8F, 0x5A), Color.FromRgb(0xFF, 0xB1, 0x4A), Color.FromRgb(0xE8, 0x44, 0x1A)) { Width = 11 } }; TextBlock name = T(P.Text, 16.5, true); name.Text = title; name.HorizontalAlignment = s.Note.HorizontalAlignment = HorizontalAlignment.Center;
            FrameworkElement middle;
            if (set == null) { s.Count = Text(P.Big, P.Text, 46); s.Count.HorizontalAlignment = HorizontalAlignment.Center; middle = new Grid { VerticalAlignment = VerticalAlignment.Center }.Put(s.Count); }
            else
            {
                s.Fader = new Slider { Style = new Style(typeof(Slider)), Template = Slide, Orientation = Orientation.Vertical, Minimum = 0, Maximum = 100, SmallChange = 5, LargeChange = 10, IsMoveToPointEnabled = true, Width = 44, Background = B(title == "Music" ? P.Accent : Color.FromRgb(0xEE, 0xF2, 0xF0)), Foreground = B(Color.FromRgb(0x1C, 0x23, 0x21)) }; AutomationProperties.SetName(s.Fader, title);
                s.Fader.ValueChanged += (_, e) => { if (s.Setting || Demo) return; s.Moved = DateTime.UtcNow; Later(s, () => set((int)Math.Round(s.Fader.Value))); }; middle = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center }.Put(s.Lamp, M(s.Fader, 10));
            }
            s.Act = T(P.Text, 15, true); s.Button = Press(s.Act, P.Raised, P.Text, act, 36, 6, 6, say: $"{title}: press to change"); s.Button.HorizontalAlignment = HorizontalAlignment.Stretch; _strips.Add(s);
            return new Border { Background = B(_metal), CornerRadius = new CornerRadius(8), Effect = Under(P.Bg), Padding = new Thickness(9, 9, 9, 9), Child = Rows("auto", "auto", "*", "auto").Put(At(name, 0), At(s.Note, 1), At(M(middle, 0, 8, 0, 8), 2), At(s.Button, 3)) };
        }
        private static void Later(Strip s, Action go) { System.Windows.Threading.DispatcherTimer t = new() { Interval = TimeSpan.FromMilliseconds(130) }; DateTime mine = s.Moved; t.Tick += (_, _) => { t.Stop(); if (mine == s.Moved) go(); }; t.Start(); }

        protected override void Draw(LookData d)
        {
            _pic.Set(d.Cover); _title.Text = d.Title; Say(_by, d.By); Say(_left, d.Total > 0 ? $"{LookData.Clock(d.Total - d.At)} left" : ""); _bar.Value = d.Part; Say(_big, d.Playing ? "Pause" : "Play"); Say(_keepKey, d.Kept ? "Kept" : "Keep"); Say(_air, d.Playing ? "On air" : "Paused"); _airBox.Background = B(d.Playing ? Color.FromRgb(0xD0, 0x38, 0x12) : Color.FromRgb(0x4A, 0x50, 0x4D));
            _ask.Set(d); _line.Visibility = d.Asks.Count > 0 ? Visibility.Collapsed : Visibility.Visible; Say(_line, d.Next.Count == 0 ? "Nothing lined up" : "Lined up\n" + string.Join("\n", d.Next.Take(4).Select(s => s.Who.Length > 0 ? $"{s.Title}, {s.Who}" : s.Title))); _line.TextWrapping = TextWrapping.NoWrap;
            if (!Demo && DateTime.UtcNow - _read > TimeSpan.FromSeconds(Settings.Player == Enums.PlayerType.Spotify ? 60 : 5)) { _read = DateTime.UtcNow; _ = Read(); }
            foreach (Strip s in _strips)
            {
                (double? v, string note, string act, bool lit) = s.Look(d); Say(s.Note, note); Say(s.Act, act); s.Button.Background = B(lit ? Black : P.Raised); s.Act.Foreground = B(lit ? P.Lamp : P.Text); if (s.Count != null) { Say(s.Count, d.WaitingCount > 99 ? "99" : $"{d.WaitingCount}"); continue; }
                s.Fader.IsEnabled = v != null; s.Fader.Opacity = v == null ? 0.35 : 1; if (v != null && DateTime.UtcNow - s.Moved > TimeSpan.FromSeconds(3)) { s.Setting = true; s.Fader.Value = v.Value * 100; s.Setting = false; } if (s != _strips[0] || Demo) s.Lamp.Value = lit || Demo && s == _strips[0] ? v ?? 0 : 0;
            }
            Pads();
        }
        private async System.Threading.Tasks.Task Read() { int? v = await PlayerControls.GetVolumeAsync(); if (_strips.Count > 0 && DateTime.UtcNow - _strips[0].Moved > TimeSpan.FromSeconds(3)) _vol = v; }

        private void Pads()
        {
            List<(string Name, Color C, SoundPad P)> l = Demo ? new[] { ("Airhorn", "#FF9D6B"), ("Drum roll", "#FF9D6B"), ("Rimshot", "#FF9D6B"), ("Boss fight", "#8FC7E8"), ("Crickets", "#8FC7E8"), ("Level up", "#8FC7E8"), ("Applause", "#EEF2F0"), ("Trombone", "#EEF2F0"), ("Ding", "#EEF2F0") }.Select(x => (x.Item1, Hue.Parse(x.Item2, Colors.White), (SoundPad)null)).ToList() : Soundboard.Data.Pads.Take(9).Select(x => (x.Name, Hue.Parse(x.Color, Colors.SteelBlue), x)).ToList();
            string key = string.Join("/", l.Select(x => x.Name + x.C + (x.P != null && Soundboard.IsPlaying(x.P.Id)))); if (key == _padKey) return; _padKey = key; _pads.Children.Clear();
            foreach ((string name, Color c, SoundPad pad) in l) { TextBlock n = T(Hue.On(c), 15, true, true); n.Text = name; n.TextAlignment = TextAlignment.Center; n.MaxHeight = 42; bool on = pad != null && Soundboard.IsPlaying(pad.Id); Button b = Press(n, c, Hue.On(c), () => { if (pad != null) Soundboard.Toggle(pad); }, 30, 8, 6, line: on ? P.Text : null, say: on ? $"Stop {name}" : $"Play {name}"); b.Height = double.NaN; b.Margin = new Thickness(5); b.Effect = Under(c); _pads.Children.Add(b); }
            for (int i = l.Count; i < 9; i++) { SymbolAdd(i == l.Count); }
        }
        private void SymbolAdd(bool words) { Button b = Press(words ? "Add a sound" : "+", P.Panel, P.Soft, AskSounds, 30, 8, 4, words ? 13.5 : 19, empty: true, font: P.Font, say: "Add a sound"); b.Height = double.NaN; b.Margin = new Thickness(5); b.BorderBrush = B(P.Soft, 0.4); _pads.Children.Add(b); }
    }

    /// <summary>A stage with a crowd in front of it, holding up the songs they want.</summary>
    internal sealed class FrontLook : HomeLook
    {
        private readonly Pane _pic; private readonly FitText _title; private readonly TextBlock _by, _line, _next; private readonly StackPanel _signs = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom }; private string _key = "-"; private double _wide = 840, _time; private readonly List<(RotateTransform T, double To, double Off)> _sway = [];
        public FrontLook(Theme t, Paint p, bool demo) : base(t, p, demo)
        {
            Image back = new() { Source = LookKit.Stage(Stage, demo ? 700 : 1600), Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; RenderOptions.SetBitmapScalingMode(back, BitmapScalingMode.HighQuality);
            _pic = new Pane(p.Raised, 12, 260) { Width = 84, Height = 84 }; _title = Title(34, 2); _title.Least = 18; _by = T(p.Soft, 15, true); _line = T(p.Text, 16, true, true); _next = T(p.Soft, 15, wrap: true);
            Border Card(UIElement c, double pad = 12) => new() { Background = B(p.Bg), CornerRadius = new CornerRadius(20), Padding = new Thickness(pad), Child = c, VerticalAlignment = VerticalAlignment.Top };
            StackPanel song = new StackPanel { Width = 290, VerticalAlignment = VerticalAlignment.Center }.Put(new Grid { MaxHeight = 66 }.Put(_title), M(_by, 0, 2), M(Progress(p.Accent, p.Raised, 8, 4, false), 0, 9)); Border now = Card(new StackPanel { Orientation = Orientation.Horizontal }.Put(_pic, M(song, 16, 0, 8))); now.HorizontalAlignment = HorizontalAlignment.Left;
            Grid head = Cols("auto", "*").Put(At(now, 0, 0), At(new StackPanel { HorizontalAlignment = HorizontalAlignment.Right }.Put(new Border { Background = B(p.Bg), CornerRadius = new CornerRadius(20), Padding = new Thickness(8, 2, 4, 2), HorizontalAlignment = HorizontalAlignment.Right, Child = Extras(p.Text) }), 0, 1)); head.Margin = new Thickness(20, 18, 20, 0); head.VerticalAlignment = VerticalAlignment.Top;
            Grid scene = new Grid { ClipToBounds = true }.Put(back, new Grid { VerticalAlignment = VerticalAlignment.Bottom, Height = 34, Background = Fade(p.Bg) }, new Grid { Margin = new Thickness(18, 0, 18, 0) }.Put(_signs), head);
            Color key = p.Raised; Button Flat(Button b) { b.Background = B(key); b.BorderThickness = new Thickness(0); b.Height = 48; return b; }
            Grid low = Cols("auto", "auto", "auto", "auto", "*").Put(At(PlayButton, 0, 0), At(Gap(Flat(SkipButton), 12), 0, 1), At(Gap(Flat(KeepButton), 8), 0, 2), At(Gap(DoorButton, 8), 0, 3), At(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(22, 0, 0, 0) }.Put(_line, _next), 0, 4)); foreach (FrameworkElement b in low.Children) b.VerticalAlignment = VerticalAlignment.Center; low.Margin = new Thickness(20, 0, 24, 0);
            Root.Put(Rows("*", 88).Put(At(scene, 0), At(low, 1))); scene.SizeChanged += (_, e) => { if (e.WidthChanged) { _wide = e.NewSize.Width - 36; Again(); } }; _line.MaxHeight = 42; _next.MaxHeight = 22;
            Moves.Add((dt, beat) => { _time += dt; foreach ((RotateTransform T, double To, double Off) s in _sway) s.T.Angle = s.To + Math.Sin(_time * 1.7 + s.Off) * (Playing ? 1.1 + beat * 3.4 : 0.5); });
        }
        private static LinearGradientBrush Fade(Color c) { LinearGradientBrush b = new(Color.FromArgb(0, c.R, c.G, c.B), c, 90); b.Freeze(); return b; }

        protected override void Draw(LookData d)
        {
            _pic.Set(d.Cover); _title.Text = d.Title; Say(_by, d.By); Say(_line, d.Note ?? d.Line); LookSong n = d.Next.FirstOrDefault(); Say(_next, n == null ? "" : n.Who.Length > 0 ? $"Next up: {n.Title}, for {n.Who}" : $"Next up: {n.Title}");
            int fit = Math.Max(1, Math.Min(6, (int)(_wide / 212))); List<LookSong> show = d.Asks.Take(fit).ToList(); foreach (LookSong s in d.Next.Skip(1)) { if (show.Count >= fit) break; if (s.Who.Length > 0) show.Add(new LookSong { Title = s.Title, Who = s.Who }); }
            string key = fit + string.Join("/", show.Select(s => s.Key + (s.Ask != null))); if (key == _key) return; _key = key; _signs.Children.Clear(); _sway.Clear(); Color[] boards = [Color.FromRgb(0xFF, 0xE0, 0x8A), Colors.White, Color.FromRgb(0xBF, 0xF0, 0xB0), Colors.White]; Color ink = Color.FromRgb(0x2A, 0x1A, 0x12);
            for (int i = 0; i < show.Count; i++)
            {
                LookSong s = show[i]; Color c = boards[i % 4]; double tilt = new[] { -4.0, 3, -2, 4, -3, 2 }[i % 6]; RotateTransform turn = new(tilt); _sway.Add((turn, tilt, i * 1.7)); FitText song = new() { Family = P.Big, Weight = FontWeights.Normal, Most = 22, Least = 14, Lines = 2, Leading = 0.96, Ink = B(ink), Text = s.Title }; TextBlock by = T(ink, 13.5, true); by.Text = s.Who; StackPanel inside = new StackPanel().Put(new Grid { MaxHeight = 46 }.Put(song), M(by, 0, 2));
                if (s.Ask != null || Demo && i < d.Asks.Count) inside.Put(M(Cols("1.2*", 7, "*").Put(At(Press("Play it", ink, Colors.White, () => _ = LookData.Yes(s), 38, 8, 6, 14.5, font: P.Font, say: $"Play {s.Title}"), 0, 0), At(Press("Pass", c, ink, () => _ = LookData.No(s), 38, 8, 6, 14.5, empty: true, font: P.Font, say: $"Pass on {s.Title}"), 0, 2)), 0, 8));
                Grid sign = new Grid { Width = 188, Margin = new Thickness(12, 0, 12, i % 2 * 34 - 10), VerticalAlignment = VerticalAlignment.Bottom, RenderTransformOrigin = new Point(0.5, 1), RenderTransform = turn }.Put(new Border { Width = 12, Height = 82, CornerRadius = new CornerRadius(0, 0, 5, 5), Background = B(Color.FromRgb(0xA8, 0x75, 0x45)), VerticalAlignment = VerticalAlignment.Bottom }, new Border { Background = B(c), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 11), Margin = new Thickness(0, 0, 0, 60), Child = inside, Effect = Shade(20, 7, 0.42) }); _signs.Children.Add(sign);
            }
        }
    }

    /// <summary>The cover as the label of a record that turns while the music plays.</summary>
    internal sealed class RecordLook : HomeLook
    {
        private readonly Pane _pic; private readonly FitText _title, _now; private readonly TextBlock _by, _after; private readonly AskCard _ask; private readonly NextList _next; private readonly RotateTransform _turn = new(), _arm = new(8); private double _speed;
        public RecordLook(Theme t, Paint p, bool demo) : base(t, p, demo)
        {
            const double R = 420; Color wax = Color.FromRgb(18, 17, 20); Grid disc = new() { Width = R, Height = R, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _turn }; disc.Children.Add(new Ellipse { Fill = B(wax) });
            for (double r = R - 16; r > 178; r -= 9) disc.Children.Add(new Ellipse { Width = r, Height = r, Stroke = B(Colors.White, (int)(r / 9) % 5 == 0 ? 0.13 : 0.05), StrokeThickness = 1 });
            // the shine makes the turning visible
            foreach (double a in new[] { 28.0, 208 }) disc.Children.Add(new Path { Fill = B(Colors.White, 0.07), Data = Geometry.Parse($"M{R / 2},{R / 2} L{R / 2 - 38},6 A{R / 2},{R / 2} 0 0 1 {R / 2 + 38},6 Z"), RenderTransform = new RotateTransform(a, R / 2, R / 2) });
            _pic = new Pane(p.Accent, 86, 420) { Width = 172, Height = 172, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; disc.Children.Add(new Ellipse { Width = 184, Height = 184, Fill = B(p.Accent) }); disc.Children.Add(_pic); disc.Children.Add(new Ellipse { Width = 14, Height = 14, Fill = B(p.Bg) }); if (!demo) disc.CacheMode = new BitmapCache(1.5);
            Path arm = new() { Stroke = B(p.Dark ? Color.FromRgb(0xD9, 0xD3, 0xD0) : Color.FromRgb(0x55, 0x5C, 0x60)), StrokeThickness = 9, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Data = Geometry.Parse("M410,34 L410,214 L356,292"), RenderTransform = new RotateTransform(0, 410, 34) }; _arm = (RotateTransform)arm.RenderTransform;
            Grid table = new Grid { Width = 450, Height = 440 }.Put(new Ellipse { Width = R + 10, Height = R + 10, Fill = B(Colors.Black, 0.28), Margin = new Thickness(-14, 16, 0, 0) }, disc, new Canvas().Put(arm, Dot(410, 34, 42, p.Raised), Dot(410, 34, 18, p.Accent))); disc.HorizontalAlignment = HorizontalAlignment.Left; disc.VerticalAlignment = VerticalAlignment.Center; disc.Margin = new Thickness(4, 0, 0, 0);
            _title = Title(60); _by = T(p.Text, 17, true); _now = new FitText { Family = p.Font, Weight = FontWeights.Bold, Most = 24, Least = 16, Lines = 2, Leading = 1.1, Ink = B(p.Accent) }; _after = T(p.Soft, 16); _ask = new AskCard(p, p.Raised, p.Text, 12); _next = new NextList(p, p.Text, p.Soft, 2, true);
            StackPanel keys = new StackPanel { Orientation = Orientation.Horizontal }.Put(PlayButton, Gap(SkipButton, 10), Gap(KeepButton, 8)); foreach (FrameworkElement b in keys.Children) b.VerticalAlignment = VerticalAlignment.Center; if (DoorButton.Content is TextBlock dt) dt.FontSize = 14; DoorButton.Height = 38; DoorButton.HorizontalAlignment = HorizontalAlignment.Left;
            Grid side = Rows("auto", "auto", "auto", "*", "auto", "auto", "auto").Put(At(Cols("*", "auto").Put(At(DoorButton, 0, 0), At(Extras(p.Text), 0, 1)), 0), At(new Grid { MaxHeight = 128, Margin = new Thickness(0, 14, 0, 0) }.Put(_title), 1), At(M(_by, 0, 6), 2), At(new Grid { ClipToBounds = true, Margin = new Thickness(0, 8, 0, 8) }.Put(new StackPanel { VerticalAlignment = VerticalAlignment.Center }.Put(_now, M(_after, 0, 3))), 3), At(M(Progress(p.Accent, p.Raised), 0, 0, 0, 12), 4), At(keys, 5), At(new Grid { MinHeight = 58, Margin = new Thickness(0, 16, 0, 0) }.Put(_next, _ask), 6)); side.Margin = new Thickness(10, 14, 28, 20);
            Root.Put(Cols("*", "*").Put(At(new Viewbox { Child = table, Margin = new Thickness(22, 18, 14, 18), Stretch = Stretch.Uniform }, 0, 0), At(side, 0, 1))); if (demo) { _turn.Angle = 18; _arm.Angle = 6; }
            Moves.Add((dt, beat) => { _speed += ((Playing ? 165 : 0) - _speed) * Math.Min(1, dt * 2.4); if (_speed > 0.4) _turn.Angle = (_turn.Angle + _speed * dt) % 360; });
        }
        private static Ellipse Dot(double x, double y, double d, Color c) { Ellipse e = new() { Width = d, Height = d, Fill = B(c) }; Canvas.SetLeft(e, x - d / 2); Canvas.SetTop(e, y - d / 2); return e; }
        protected override void Draw(LookData d)
        {
            _pic.Set(d.Cover); _title.Text = d.Title; Say(_by, d.By); _now.Text = d.Note ?? d.Line; Say(_after, d.After); _ask.Set(d); _next.Set(d); _next.Visibility = d.Asks.Count > 0 ? Visibility.Collapsed : Visibility.Visible; if (!Demo) _arm.Angle = d.On && d.Playing ? 2 + d.Part * 17 : -14;
        }
    }

    /// <summary>The words of the song, as big as they'll go.</summary>
    internal sealed class LyricsLook : HomeLook
    {
        private readonly Pane _pic; private readonly FitText _before, _now, _after; private readonly TextBlock _title, _by, _next; private readonly AskCard _ask;
        public LyricsLook(Theme t, Paint p, bool demo) : base(t, p, demo)
        {
            FitText Words(double most, int lines, Color c) => new() { Family = p.Big, Weight = FontWeights.Normal, Most = most, Least = 18, Lines = lines, Leading = 1.02, Ink = B(c) }; Color far = Hue.Mix(p.Bg, p.Text, 0.5); _before = Words(30, 1, far); _now = Words(74, 3, p.Text); _after = Words(34, 2, far);
            _pic = new Pane(p.Raised, 10, 200) { Width = 66, Height = 66 }; _title = T(p.Text, 19, true); _by = T(p.Soft, 14.5); _next = T(p.Soft, 14.5); _next.HorizontalAlignment = HorizontalAlignment.Right; _next.VerticalAlignment = VerticalAlignment.Center; _ask = new AskCard(p, p.Raised, p.Text, 14) { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 420, MaxWidth = 560 };
            Grid keys = Cols("auto", "*", "auto").Put(At(_pic, 0, 0), At(M(new StackPanel { VerticalAlignment = VerticalAlignment.Center }.Put(_title, _by), 14, 0, 16), 0, 1), At(new StackPanel { Orientation = Orientation.Horizontal }.Put(PlayButton, Gap(SkipButton, 10), Gap(KeepButton, 8), Gap(DoorButton, 8)), 0, 2)); foreach (FrameworkElement b in ((StackPanel)keys.Children[2]).Children) b.VerticalAlignment = VerticalAlignment.Center;
            Grid words = Rows("auto", "auto", "auto").Put(At(_before, 0), At(new Grid { MaxHeight = 220, Margin = new Thickness(0, 12, 0, 14) }.Put(_now), 1), At(new Grid { MaxHeight = 74 }.Put(_after), 2)); words.VerticalAlignment = VerticalAlignment.Center;
            Grid all = Rows("auto", "*", "auto", "auto").Put(At(Cols("*", "auto").Put(At(new Grid { MinHeight = 58 }.Put(_ask), 0, 0), At(new StackPanel().Put(Extras(p.Text)), 0, 1)), 0), At(new Grid { ClipToBounds = true, Margin = new Thickness(6, 4, 40, 4) }.Put(words), 1), At(M(Progress(p.Accent, p.Raised, 8), 0, 8, 0, 14), 2), At(keys, 3)); all.Margin = new Thickness(30, 14, 28, 20);
            if (Stage.Length > 0) { Image back = new() { Source = LookKit.Stage(Stage, demo ? 500 : 1400), Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; Root.Put(back, new Border { Background = B(p.Bg, 0.8) }); }
            Root.Put(new Border { HorizontalAlignment = HorizontalAlignment.Right, Child = null }, all, M(_next, 0, 52, 30)); _next.VerticalAlignment = VerticalAlignment.Top; _next.MaxWidth = 300;
        }
        protected override void Draw(LookData d) { _pic.Set(d.Cover); Say(_title, d.Title); Say(_by, d.By); _before.Text = d.Note == null ? d.Before : ""; _now.Text = d.Note ?? d.Line; _after.Text = d.Note == null ? d.After : ""; _ask.Set(d); LookSong n = d.Next.FirstOrDefault(); Say(_next, n == null ? "" : $"Next: {n.Title}"); }
    }

    /// <summary>A small picture of the classic Home, for the Themes page.</summary>
    internal sealed class PlainLook : HomeLook
    {
        private readonly Pane _pic; private readonly FitText _title; private readonly TextBlock _by, _now; private readonly NextList _next;
        public PlainLook(Theme t, Paint p) : base(t, p, true)
        {
            _pic = new Pane(p.Raised, 10, 300) { Width = 132, Height = 132 }; _title = new FitText { Family = p.Font, Weight = FontWeights.SemiBold, Most = 42, Least = 24, Lines = 1, Ink = B(p.Text) }; _by = T(p.Soft, 20); _now = T(p.Text, 24, true); _now.HorizontalAlignment = HorizontalAlignment.Center; _next = new NextList(p, p.Text, p.Soft, 3, false, 44);
            Border Card(UIElement c) => new() { Background = B(p.Panel), CornerRadius = new CornerRadius(8), Padding = new Thickness(20), Child = c }; StackPanel menu = new() { Margin = new Thickness(18, 30, 0, 0) }; for (int i = 0; i < 8; i++) menu.Children.Add(new Border { Width = i % 3 == 0 ? 84 : i % 3 == 1 ? 64 : 98, Height = 10, CornerRadius = new CornerRadius(5), Background = B(i == 0 ? p.Accent : p.Soft, i == 0 ? 1 : 0.45), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 24) });
            Grid song = Cols("auto", "*").Put(At(_pic, 0, 0), At(M(new StackPanel { VerticalAlignment = VerticalAlignment.Center }.Put(_title, _by, M(Progress(p.Accent, p.Raised), 0, 14)), 20), 0, 1)); StackPanel keys = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) }.Put(PlayButton, Gap(SkipButton, 10), Gap(KeepButton, 8), Gap(DoorButton, 8));
            Root.Put(Cols(150, "*").Put(At(menu, 0, 0), At(M(new StackPanel().Put(Card(new StackPanel().Put(song, keys, M(_now, 0, 18))), M(Card(_next), 0, 14)), 0, 26, 34), 0, 1)));
        }
        protected override void Draw(LookData d) { _pic.Set(d.Cover); _title.Text = d.Title; Say(_by, d.By); Say(_now, d.Line); _next.Set(d); }
    }
}
