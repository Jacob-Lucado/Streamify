using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Streamify.Mac
{
    /// <summary>The app's look, in one place: the same dark palette as the Windows app and the site.</summary>
    internal static class Ui
    {
        public static readonly IBrush Bg = Brush("#0B0F17"), Panel = Brush("#111826"), Line = Brush("#233049"), Track = Brush("#1A2436"),
            Text = Brush("#E6EDF6"), Muted = Brush("#93A1B6"), Accent = Brush("#66C0F4"), Good = Brush("#57F287"), Warn = Brush("#F2B84B"),
            Bad = Brush("#FF6B6B"), Purple = Brush("#7C6CFF"), Ink = Brush("#06121E");

        public static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));

        public static TextBlock H1(string t) => new() { Text = t, FontSize = 24, FontWeight = FontWeight.Bold, Foreground = Text, Margin = new Thickness(0, 0, 0, 4) };
        public static TextBlock H2(string t) => new() { Text = t, FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = Text, Margin = new Thickness(0, 0, 0, 6) };
        public static TextBlock P(string t, IBrush color = null, double size = 13) => new() { Text = t, FontSize = size, Foreground = color ?? Muted, TextWrapping = TextWrapping.Wrap };

        public static Border Card(Control child, double pad = 18) => new()
        {
            Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
            Padding = new Thickness(pad), Margin = new Thickness(0, 0, 0, 14), Child = child
        };

        public static Button Btn(string t, bool primary = false)
        {
            var b = new Button
            {
                Content = t, Padding = new Thickness(14, 7), CornerRadius = new CornerRadius(9), FontWeight = FontWeight.SemiBold,
                Background = primary ? Accent : Track, Foreground = primary ? Ink : Text, BorderBrush = Line, BorderThickness = new Thickness(primary ? 0 : 1)
            };
            return b;
        }

        public static StackPanel Row(params Control[] kids)
        {
            var s = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            foreach (var k in kids) s.Children.Add(k);
            return s;
        }

        public static StackPanel Stack(double spacing, params Control[] kids)
        {
            var s = new StackPanel { Spacing = spacing };
            foreach (var k in kids) s.Children.Add(k);
            return s;
        }

        public static Border Pill(string t, IBrush color) => new()
        {
            Background = Track, CornerRadius = new CornerRadius(99), Padding = new Thickness(10, 3),
            Child = new TextBlock { Text = t, Foreground = color, FontSize = 12, FontWeight = FontWeight.SemiBold }
        };

        public static string Time(int ms) => ms <= 0 ? "0:00" : $"{ms / 60000}:{ms / 1000 % 60:00}";
    }
}
