using Streamify.Util.Core;
using Streamify.Util.General;
using Streamify.Views.WPFUI.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Wpf.Ui.Controls;
using Wpf.Ui.Extensions;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using static Streamify.Views.WPFUI.Looks.LookKit;
using Theme = Streamify.Util.General.AppTheme;

namespace Streamify.Views.WPFUI.Looks
{
    /// <summary>
    /// One way to lay out Home. A layout is drawn for a space of about 880 by 520 and grows or shrinks with the window, so
    /// it fits every screen. Demo is a picture of itself for the Themes page: made-up songs, and nothing moves.
    /// </summary>
    public abstract class HomeLook : Grid
    {
        public const double W = 880, H = 520;
        protected readonly Paint P; protected readonly bool Demo; protected readonly string Stage;
        protected readonly Grid Root = new();
        private readonly System.Windows.Shapes.Path _icon; private readonly Button _play, _skip, _keep, _door; private readonly SpotifyAttribution _mark = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        private readonly List<Button> _plays = [];
        /// <summary>Moves something on every frame: seconds since the last one, and how loud the low notes are from 0 to 1.</summary>
        protected readonly List<Action<double, double>> Moves = [];
        public event Action WantsAll, WantsThemes, WantsQueue, WantsSounds;
        protected void AskQueue() => WantsQueue?.Invoke(); protected void AskSounds() => WantsSounds?.Invoke();

        protected HomeLook(Theme t, Paint p, bool demo)
        {
            P = p; Demo = demo; Stage = t.Stage; Background = B(p.Bg); ClipToBounds = true; UseLayoutRounding = true; Children.Add(Root); TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            _icon = Icon(Play, p.OnAccent, 22); _play = Transport(_icon, 60, 30); _skip = Line("Skip", () => _ = PlayerControls.SkipAsync()); _keep = Line("Keep it", Favorites.ToggleCurrent); _door = Press("Requests are open", p.Accent, p.OnAccent, () => _ = PlayerControls.ToggleRequestsAsync(), 46, 23, 18, 16, font: p.Font);
            if (demo) { Width = W; Height = H; IsHitTestVisible = false; Focusable = false; return; }
            SizeChanged += (_, _) => Fit(); IsVisibleChanged += (_, _) => Run(IsVisible && IsLoaded); Loaded += (_, _) => Run(IsVisible); Unloaded += (_, _) => Run(false);
        }

        private void Fit()
        {
            if (ActualWidth < 10 || ActualHeight < 10) return; double s = Math.Clamp(Math.Min(ActualWidth / W, ActualHeight / H), 0.72, 2.4);
            if (Root.LayoutTransform is not ScaleTransform x || Math.Abs(x.ScaleX - s) > 0.004) Root.LayoutTransform = new ScaleTransform(s, s);
        }

        // ----- the buttons every layout has -----
        protected Button PlayButton => _play; protected Button SkipButton => _skip; protected Button KeepButton => _keep; protected Button DoorButton => _door;
        private Button Transport(object icon, double size, double radius) => Press(icon, P.Accent, P.OnAccent, () => { _ = PlayerControls.PlayPauseAsync(); }, size, radius, 0, say: "Play or pause");
        private Button Line(string text, Action click) => Press(text, P.Bg, P.Text, click, 46, 23, 18, 16, empty: true, font: P.Font);
        protected static T Gap<T>(T e, double left) where T : FrameworkElement { e.Margin = new Thickness(left, 0, 0, 0); return e; }

        /// <summary>The small buttons that lead back to every control and to the themes.</summary>
        protected StackPanel Extras(Color ink)
        {
            Button Small(SymbolRegular s, string say, Action a) { TextBlock i = new() { Text = s.GetString(), FontSize = 19, Foreground = B(ink) }; i.SetResourceReference(TextBlock.FontFamilyProperty, "FluentSystemIcons"); Button b = Press(i, P.Bg, ink, a, 36, 18, 0, empty: true, say: say); b.BorderThickness = new Thickness(0); return b; }
            return new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }.Put(_mark, Small(SymbolRegular.PictureInPicture24, "Mini player", MiniPlayerWindow.Toggle), Small(SymbolRegular.Options24, "All controls", () => WantsAll?.Invoke()), Small(SymbolRegular.Color24, "Themes", () => WantsThemes?.Invoke()));
        }

        // ----- shared pieces -----
        protected TextBlock T(Color ink, double size, bool bold = false, bool wrap = false) => Text(P.Font, ink, size, bold, wrap);
        protected FitText Title(double most, int lines = 2, Color? ink = null) => new() { Family = P.Big, Weight = FontWeights.Normal, Most = most, Least = 24, Lines = lines, Leading = 0.94, Ink = B(ink ?? P.Text), HorizontalAlignment = HorizontalAlignment.Left };
        private readonly List<(Border Bar, Border Fill, TextBlock Now, TextBlock End, bool Left)> _bars = [];
        protected FrameworkElement Progress(Color ink, Color track, double thick = 8, double radius = 4, bool clocks = true, bool left = false)
        {
            Border fill = new() { Background = B(ink), CornerRadius = new CornerRadius(radius), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 }, bar = new() { Background = B(track), CornerRadius = new CornerRadius(radius), Height = thick, VerticalAlignment = VerticalAlignment.Center, Child = fill };
            TextBlock a = T(P.Text, 14, true), b = T(P.Text, 14, true); _bars.Add((bar, fill, a, b, left)); bar.SizeChanged += (_, _) => { if (_d != null) Bars(_d); }; if (!clocks) return bar;
            return Cols("auto", "*", "auto").Put(LookKit.At(M(a, 0, 0, 12), 0, 0), LookKit.At(bar, 0, 1), LookKit.At(M(b, 12), 0, 2));
        }

        /// <summary>The first request waiting for a yes, with its two buttons.</summary>
        protected sealed class AskCard : Border
        {
            private readonly TextBlock _who, _song; private LookSong _s;
            public AskCard(Paint p, Color back, Color ink, double radius = 12, string yes = "Play it", string no = "Pass", bool stacked = false)
            {
                CornerRadius = new CornerRadius(radius); Background = B(back); Padding = new Thickness(14, 9, 10, 10); Visibility = Visibility.Collapsed; _who = Text(p.Font, ink, 13); _song = Text(p.Font, ink, 18, true); StackPanel say = new StackPanel { VerticalAlignment = VerticalAlignment.Center }.Put(_who, _song);
                Button y = Press(yes, ink, back, () => _ = LookData.Yes(_s), 40, Math.Min(radius, 20), stacked ? 4 : 14, stacked ? 14 : 15, font: p.Font), n = Press(no, back, ink, () => _ = LookData.No(_s), 40, Math.Min(radius, 20), stacked ? 4 : 14, stacked ? 14 : 15, empty: true, font: p.Font);
                if (stacked) { Grid row = Cols("*", 8, "*").Put(LookKit.At(y, 0, 0), LookKit.At(n, 0, 2)); row.Margin = new Thickness(0, 8, 4, 0); Child = new StackPanel().Put(say, row); }
                else Child = Cols("*", "auto", "auto").Put(LookKit.At(say, 0, 0), LookKit.At(M(y, 10), 0, 1), LookKit.At(M(n, 8), 0, 2));
            }
            public void Set(LookData d) { _s = d.Asks.FirstOrDefault(); Visibility = _s == null ? Visibility.Collapsed : Visibility.Visible; if (_s == null) return; Say(_who, d.WaitingCount > 1 ? $"{_s.Who} asks for this, {d.WaitingCount - 1} more waiting" : $"{_s.Who} asks for"); Say(_song, _s.Title); }
        }

        /// <summary>The next songs in line, in a row or in a list.</summary>
        protected sealed class NextList : Grid
        {
            private readonly Paint _p; private readonly Color _ink, _soft; private readonly int _most; private readonly bool _across; private readonly double _art; private string _key = "-";
            public NextList(Paint p, Color ink, Color soft, int most, bool across, double art = 46) { _p = p; _ink = ink; _soft = soft; _most = most; _across = across; _art = art; }
            public void Set(LookData d)
            {
                List<LookSong> l = d.Next.Take(_most).ToList(); string key = string.Join("/", l.Select(s => s.Key + s.Cover)); if (key == _key) return; _key = key; Children.Clear(); ColumnDefinitions.Clear(); RowDefinitions.Clear();
                if (l.Count == 0) { Children.Add(Text(_p.Font, _soft, 15, wrap: true)); Say((TextBlock)Children[0], d.Open ? "Nothing lined up. Songs from chat land here." : "Nothing lined up."); return; }
                for (int i = 0; i < l.Count; i++)
                {
                    LookSong s = l[i]; Pane pic = new(Hue.Mix(_p.Bg, _ink, 0.18), 8, 96) { Width = _art, Height = _art }; pic.Set(s.Cover); TextBlock a = Text(_p.Font, _ink, 15, true), b = Text(_p.Font, _soft, 13); a.Text = s.Title; b.Text = (i == 0 ? "Next" : "") + (s.Who.Length > 0 ? i == 0 ? $", for {s.Who}" : $"For {s.Who}" : i == 0 ? "" : s.Artist);
                    Grid g = Cols("auto", "*").Put(LookKit.At(pic, 0, 0), LookKit.At(M(new StackPanel { VerticalAlignment = VerticalAlignment.Center }.Put(a, b), 10), 0, 1));
                    if (_across) { ColumnDefinitions.Add(new ColumnDefinition()); g.Margin = new Thickness(i == 0 ? 0 : 14, 0, 0, 0); SetColumn(g, i); } else { RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.Margin = new Thickness(0, i == 0 ? 0 : 9, 0, 0); SetRow(g, i); }
                    Children.Add(g);
                }
                if (_across) while (ColumnDefinitions.Count < _most) ColumnDefinitions.Add(new ColumnDefinition());
            }
        }

        protected static DropShadowEffect Shade(double blur = 18, double deep = 5, double o = 0.35) { DropShadowEffect e = new() { BlurRadius = blur, ShadowDepth = deep, Opacity = o, Direction = 270 }; e.Freeze(); return e; }

        // ----- drawing -----
        private LookData _d;
        public void Show(LookData d)
        {
            _d = d; if (!d.On) { d.Title = "Nothing playing"; d.Artist = "Put some music on and it shows up here."; }
            _icon.Data = Geometry.Parse(d.Playing ? Pause : Play); Say(_keep, d.Kept ? "Kept" : "Keep it"); Say(_door, Door(d.Open)); _mark.Url = d.Url; Bars(d); Draw(d);
        }
        private void Bars(LookData d) { foreach (var b in _bars) { b.Fill.Width = Math.Max(0, b.Bar.ActualWidth) * d.Part; Say(b.Now, d.Total > 0 ? LookData.Clock(d.At) : ""); Say(b.End, d.Total <= 0 ? "" : b.Left ? $"{LookData.Clock(d.Total - d.At)} left" : LookData.Clock(d.Total)); } }
        protected virtual string Door(bool open) => open ? "Requests are open" : "Requests are closed";
        protected abstract void Draw(LookData d);
        protected void Again() { if (_d != null) Draw(_d); }

        // ----- moving with the music -----
        private bool _running; private double _aim, _beat; private long _last; private DateTime _heard = DateTime.MinValue;
        private void Run(bool on)
        {
            on = on && !AppThemes.Still && Moves.Count > 0; if (on == _running) return; _running = on;
            if (on) { _last = Environment.TickCount64; AudioLevels.Frame += Hear; CompositionTarget.Rendering += Step; } else { AudioLevels.Frame -= Hear; CompositionTarget.Rendering -= Step; }
        }
        private void Hear(byte[] v) { double sum = 0; int n = Math.Min(4, v.Length); for (int i = 0; i < n; i++) sum += v[i]; Volatile(sum / Math.Max(1, n) / 255); } // from the sound thread
        private void Volatile(double v) { System.Threading.Interlocked.Exchange(ref _aim, v); _heard = DateTime.UtcNow; }
        private void Step(object sender, EventArgs e)
        {
            if (Window.GetWindow(this)?.WindowState == WindowState.Minimized) return; long now = Environment.TickCount64; double dt = Math.Min(0.1, (now - _last) / 1000.0); _last = now; if (dt <= 0) return;
            double to = _d?.Playing == true && DateTime.UtcNow - _heard < TimeSpan.FromMilliseconds(500) ? System.Threading.Interlocked.CompareExchange(ref _aim, 0, 0) : 0; _beat += (to - _beat) * (to > _beat ? 0.5 : 0.13); foreach (var m in Moves) m(dt, _beat);
        }
        protected bool Playing => _d?.Playing == true;

        public static HomeLook Make(string layout, Theme t, Paint p, bool demo) => layout switch
        {
            "mix" => new MixLook(t, p, demo), "cover" => new CoverLook(t, p, demo), "setlist" => new SetListLook(t, p, demo), "desk" => new DeskLook(t, p, demo), "front" => new FrontLook(t, p, demo), "record" => new RecordLook(t, p, demo), "lyrics" => new LyricsLook(t, p, demo),
            _ => demo ? new PlainLook(t, p) : null
        };
    }
}
