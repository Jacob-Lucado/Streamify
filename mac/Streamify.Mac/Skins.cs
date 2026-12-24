using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace Streamify.Mac
{
    /// <summary>The themes: a set of colors for the whole app. The pick is kept in theme.txt in the app's own folder.</summary>
    internal static class Skins
    {
        public sealed record Skin(string Id, string Name, string Bg, string Panel, string Text, string Muted, string Accent, bool Supporter = false);

        public static readonly Skin[] All =
        {
            new("classic", "Classic", "#0B0F17", "#111826", "#E6EDF6", "#93A1B6", "#66C0F4"),
            new("house", "Full house", "#FF9AD6", "#FFE6F5", "#1B0B3A", "#6A2F6C", "#7A1E8C"),
            new("setlist", "Set list", "#23282E", "#2F363D", "#F4F6F8", "#BCC4CC", "#D8FF3E"),
            new("desk", "Mixing desk", "#B7C1BC", "#DCE2DF", "#1C2321", "#43504B", "#B83A10"),
            new("woods", "Front row", "#2A1A12", "#3D281C", "#FFF3DF", "#DDBE97", "#FFC93C"),
            new("snow", "Snow day", "#D3E6F3", "#F3F9FD", "#12304A", "#3F5F7A", "#C2253A"),
            new("mint", "Mint soda", "#BFEBD8", "#EDFBF5", "#0C3328", "#2C5C4E", "#C4215F"),
            new("neon", "Neon arcade", "#150A30", "#241350", "#F5EEFF", "#BFA9F5", "#FF45B5", true),
            new("vinyl", "Record shop", "#3A1219", "#4F1D26", "#FFEBDD", "#E0B3A2", "#F4B740", true),
            new("crystal", "Crystal cave", "#0B1C38", "#15305A", "#EAF7FF", "#A6CBE8", "#63E3E6", true),
            new("midnight", "Midnight", "#000000", "#0F1014", "#ECEDF2", "#A4A7B5", "#8EA2FF", true),
            new("contrast", "High contrast", "#000000", "#101010", "#FFFFFF", "#E6E6E6", "#FFE600")
        };

        private static string FilePath => Path.Combine(Config.Folder, "theme.txt");
        private static string _pick;
        /// <summary>Whether the account has a supporter pass.</summary>
        public static Func<bool> Pass = () => false;
        private static string Pick { get { if (_pick == null) try { _pick = File.Exists(FilePath) ? File.ReadAllText(FilePath).Trim() : ""; } catch { _pick = ""; } return _pick; } }
        public static bool Locked(Skin s) => s.Supporter && !Pass();
        public static Skin Current => All.FirstOrDefault(s => s.Id == Pick && !Locked(s)) ?? All[0];

        public static void Use(Skin s) { if (Locked(s)) return; _pick = s.Id; try { Directory.CreateDirectory(Config.Folder); File.WriteAllText(FilePath, s.Id); } catch (Exception e) { Log.Write("Couldn't keep the theme: " + e.Message); } Apply(); }

        /// <summary>The brushes stay the same objects, so everything on screen changes color at once.</summary>
        public static void Apply()
        {
            Skin s = Current; Color bg = Color.Parse(s.Bg), panel = Color.Parse(s.Panel), text = Color.Parse(s.Text), accent = Color.Parse(s.Accent); bool dark = Light(bg) < 0.2;
            static void Set(IBrush b, Color c) { if (b is SolidColorBrush x) x.Color = c; }
            Set(Ui.Bg, bg); Set(Ui.Panel, panel); Set(Ui.Text, text); Set(Ui.Muted, Color.Parse(s.Muted)); Set(Ui.Accent, accent); Set(Ui.Line, Mix(panel, text, 0.16)); Set(Ui.Track, Mix(panel, text, 0.09)); Set(Ui.Ink, Light(accent) > 0.19 ? Color.Parse("#0C0A14") : Colors.White);
            Set(Ui.Good, Color.Parse(dark ? "#4CD7A0" : "#12724B")); Set(Ui.Warn, Color.Parse(dark ? "#F6C454" : "#875407")); Set(Ui.Bad, Color.Parse(dark ? "#FF6B72" : "#B3242F")); Set(Ui.Purple, Color.Parse(dark ? "#8F82FF" : "#5B3FC4"));
            if (Application.Current != null) Application.Current.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        }
        private static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        private static double Light(Color c) { static double L(byte v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); } return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B); }

        /// <summary>The card on the Settings page: a small picture of every theme.</summary>
        public static Control Shelf()
        {
            var row = new WrapPanel(); var say = Ui.P("", Ui.Muted, 12.5);
            void Draw()
            {
                row.Children.Clear();
                foreach (var s in All)
                {
                    IBrush B(string hex) => new SolidColorBrush(Color.Parse(hex)); bool on = s == Current;
                    var card = new Border { Background = B(s.Panel), CornerRadius = new CornerRadius(7), Margin = new Thickness(10, 9, 10, 0), Padding = new Thickness(9, 8), Child = Ui.Stack(6, new Border { Height = 7, Width = 64, CornerRadius = new CornerRadius(4), Background = B(s.Text), HorizontalAlignment = HorizontalAlignment.Left }, new Border { Height = 5, Width = 92, CornerRadius = new CornerRadius(3), Background = B(s.Muted), HorizontalAlignment = HorizontalAlignment.Left }, new Border { Height = 14, Width = 44, CornerRadius = new CornerRadius(7), Background = B(s.Accent), HorizontalAlignment = HorizontalAlignment.Left }) };
                    var pic = new Border { Width = 148, Height = 76, Background = B(s.Bg), CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = card };
                    var b = new Button { Padding = new Thickness(5), Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(14), Background = Brushes.Transparent, BorderThickness = new Thickness(3), BorderBrush = on ? Ui.Accent : Brushes.Transparent, Content = Ui.Stack(5, pic, new TextBlock { Text = s.Name, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = Ui.Text }, new TextBlock { Text = on ? "On now" : s.Supporter ? "Supporter" : " ", FontSize = 11, Foreground = Ui.Muted }) };
                    b.Click += (_, _) => { if (Locked(s)) { say.Text = $"{s.Name} comes with a supporter pass from steamvaluechecker.com. The same pass opens the extra themes on the site and in the other apps."; return; } Use(s); say.Text = ""; Draw(); }; row.Children.Add(b);
                }
            }
            Draw(); return Ui.Stack(10, Ui.H2("Themes"), row, say);
        }
    }
}
