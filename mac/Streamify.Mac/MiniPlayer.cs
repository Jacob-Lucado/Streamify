using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Streamify.Mac
{
    /// <summary>A small player that stays on top of other windows. Drag it anywhere; it remembers where it was.</summary>
    public sealed class MiniPlayer : Window
    {
        private static MiniPlayer _open;
        private readonly Engine _e;
        private readonly Lyrics _lyrics;
        private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
        private string _cover;
        private bool _placed; // the system reports its own first position before ours

        public static void Toggle(Engine e, Lyrics l)
        {
            if (_open != null) { e.Cfg.MiniOpen = false; e.Cfg.Save(); _open.Close(); return; }
            e.Cfg.MiniOpen = true; e.Cfg.Save();
            _open = new MiniPlayer(e, l); _open.Show();
        }

        private MiniPlayer(Engine e, Lyrics l)
        {
            _e = e; _lyrics = l;
            Title = "Streamify mini player";
            Width = 360; SizeToContent = SizeToContent.Height; CanResize = false; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
            SystemDecorations = SystemDecorations.None; Background = Brushes.Transparent; TransparencyLevelHint = [WindowTransparencyLevel.Transparent];

            var cover = new Image { Stretch = Stretch.UniformToFill };
            var box = new Border { Width = 70, Height = 70, CornerRadius = new CornerRadius(9), ClipToBounds = true, Background = Ui.Track, Child = cover };
            var title = new TextBlock { FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Ui.Text, TextTrimming = TextTrimming.CharacterEllipsis };
            var artist = new TextBlock { FontSize = 12, Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis };
            var bar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 4, MinWidth = 0, Foreground = Ui.Accent, Background = Ui.Track, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 5, 0, 3) };
            Button small(string glyph, string tip, Action go)
            {
                var b = new Button { Content = glyph, Padding = new Thickness(8, 3), FontSize = 13, Background = Brushes.Transparent, Foreground = Ui.Text, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(6) };
                ToolTip.SetTip(b, tip); Avalonia.Automation.AutomationProperties.SetName(b, tip);
                b.Click += (_, _) => go();
                return b;
            }
            void ctl(string what) => _ = NowPlaying.ControlAsync(_e.Current?.Source, what);
            var play = Ui.Row(small("⏮", "Previous song", () => ctl("previous")), small("⏯", "Play or pause", () => ctl("playpause")), small("⏭", "Next song", () => ctl("next")));
            play.Spacing = 2;
            var words = new TextBlock { FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Ui.Text, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var wordsBox = new Border { Background = Ui.Track, CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 7), Margin = new Thickness(0, 8, 0, 0), Child = words, IsVisible = _e.Cfg.MiniLyrics };
            var side = Ui.Row(small("❝", "Show or hide lyrics", () => { _e.Cfg.MiniLyrics = wordsBox.IsVisible = !wordsBox.IsVisible; _e.Cfg.Save(); }), small("✕", "Close the mini player", () => Toggle(_e, _lyrics)));
            side.Spacing = 2; side.HorizontalAlignment = HorizontalAlignment.Right;
            var info = Ui.Stack(0, title, artist, bar, new Panel { Children = { play, side } });
            var top = new Grid { ColumnDefinitions = new ColumnDefinitions("70,*"), ColumnSpacing = 12 };
            top.Children.Add(box); Grid.SetColumn(info, 1); top.Children.Add(info);
            Content = new Border { Background = Ui.Panel, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(13), Padding = new Thickness(10), Child = Ui.Stack(0, top, wordsBox) };

            PointerPressed += (_, ev) => { if (ev.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(ev); };
            PositionChanged += (_, ev) => { if (_placed) { _e.Cfg.MiniX = ev.Point.X; _e.Cfg.MiniY = ev.Point.Y; } };
            // a moment later, once it has shrunk to fit what is in it
            Opened += (_, _) => DispatcherTimer.RunOnce(() => { if (_open != this) return; Place(); _placed = true; }, TimeSpan.FromMilliseconds(120));
            _tick.Tick += (_, _) =>
            {
                var t = _e.Current;
                title.Text = t?.Title ?? "Nothing playing"; artist.Text = t?.Artist ?? "";
                bar.Value = t is { DurationMs: > 0 } ? Math.Clamp((double)_lyrics.PositionMs() / t.DurationMs, 0, 1) : 0;
                play.IsVisible = t?.Source is "Spotify" or "Apple Music"; // browsers can be read, but not controlled
                if (wordsBox.IsVisible) { var (_, now, _, note) = _lyrics.Current(); words.Text = note ?? now; }
                string want = t?.Cover ?? "";
                if (want != _cover) { _cover = want; _ = MainWindow.LoadCoverAsync(cover, want); }
            };
            _tick.Start();
            Closed += (_, _) => { _tick.Stop(); _open = null; _e.Cfg.Save(); };
        }

        // where it was last time, as long as that screen is still there; otherwise the bottom right corner
        private void Place()
        {
            if (_e.Cfg.MiniX is int x && _e.Cfg.MiniY is int y && Screens.ScreenFromPoint(new PixelPoint(x + 40, y + 20)) != null) { Position = new PixelPoint(x, y); return; }
            var s = Screens.Primary ?? (Screens.All.Count > 0 ? Screens.All[0] : null);
            if (s == null) return;
            Position = new PixelPoint(s.WorkingArea.Right - (int)((Width + 20) * s.Scaling), s.WorkingArea.Bottom - (int)((Bounds.Height + 20) * s.Scaling));
        }
    }
}
