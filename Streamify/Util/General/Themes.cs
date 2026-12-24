using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using Streamify.Util.Core;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Theme = Streamify.Util.General.AppTheme;

namespace Streamify.Util.General
{
    /// <summary>A look for the whole app: its colors, its letters and the way Home is laid out.</summary>
    public sealed class AppTheme
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Blurb { get; set; } = "";
        public string Bg { get; set; } = "#0F1724";
        public string Panel { get; set; } = "#162134";
        /// <summary>Empty picks black or white, whichever reads better on the background.</summary>
        public string Text { get; set; } = "";
        public string Soft { get; set; } = "";
        public string Accent { get; set; } = "#4DA3FF";
        /// <summary>The lit letters on the mixing desk. Empty is the accent.</summary>
        public string Lamp { get; set; } = "";
        public string Layout { get; set; } = "home";
        /// <summary>The colors come from the cover of the song that's on.</summary>
        public bool Cover { get; set; }
        /// <summary>"" is the normal Windows font.</summary>
        public string Font { get; set; } = "";
        public string Big { get; set; } = "Big";
        /// <summary>The place behind the crowd: one that comes with the app, or a picture on this PC.</summary>
        public string Stage { get; set; } = "woods";
        [JsonIgnore] public bool Classic => Id == "classic";
        [JsonIgnore] public bool Own => Id.StartsWith("own-", StringComparison.Ordinal);
        public AppTheme Copy() => (AppTheme)MemberwiseClone();
    }

    /// <summary>A theme's colors, worked out and checked so the text can always be read.</summary>
    public sealed class Paint
    {
        public Color Bg, Panel, Raised, Text, Soft, Accent, OnAccent, Lamp;
        public bool Dark;
        public FontFamily Font, Big;
        public string Key => $"{Bg}{Panel}{Text}{Accent}{Font?.Source}";

        public static Paint Of(Theme t, Color? cover)
        {
            Paint p = new() { Font = AppThemes.Letters(t.Font), Big = AppThemes.Letters(t.Big.Length == 0 ? "Big" : t.Big) };
            Color bg = Hue.Parse(t.Bg, Color.FromRgb(15, 23, 36)), accent = Hue.Parse(t.Accent, Color.FromRgb(77, 163, 255));
            if (cover is { } c && Hue.Light(bg) > 0.2)
            {
                // a light theme takes the cover's color for the whole window
                (double h, double s, _) = Hue.Hsl(c); s = s < 0.08 ? s : Math.Clamp(s, 0.45, 0.92);
                p.Bg = Hue.Until(Hue.From(h, s, 0.76), Color.FromRgb(20, 12, 34), 8.2); p.Panel = Hue.Mix(p.Bg, Colors.White, 0.62); p.Text = Hue.From(h, Math.Min(s, 0.6), 0.1);
                p.Soft = Hue.Until(Hue.From(h, Math.Min(s, 0.45), 0.3), p.Bg, 5); p.Accent = Hue.Until(Hue.From(h, Math.Min(s, 0.7), 0.36), p.Panel, 5.2);
            }
            else
            {
                p.Bg = bg; p.Panel = Hue.Parse(t.Panel, Hue.Mix(bg, Colors.White, 0.08)); p.Accent = accent;
                if (cover is { } v) { (double h, double s, _) = Hue.Hsl(v); if (s > 0.1) p.Accent = Hue.From(h, Math.Clamp(s, 0.6, 0.95), 0.68); }
                Color far = Hue.Light(p.Bg) > 0.2 ? Color.FromRgb(16, 18, 24) : Color.FromRgb(246, 247, 250);
                p.Text = Hue.Until(Hue.Parse(t.Text, far), p.Panel, 7); p.Soft = Hue.Until(t.Soft.Length > 0 ? Hue.Parse(t.Soft, far) : Hue.Mix(p.Text, p.Bg, 0.28), p.Panel, 4.6);
                p.Accent = Hue.Until(p.Accent, p.Panel, 3);
            }
            p.Dark = Hue.Light(p.Bg) <= 0.2; p.Raised = Hue.Mix(p.Panel, p.Text, 0.09); p.OnAccent = Hue.On(p.Accent);
            p.Lamp = Hue.Until(t.Lamp.Length > 0 ? Hue.Parse(t.Lamp, p.Accent) : p.Accent, Color.FromRgb(16, 17, 15), 6);
            return p;
        }
    }

    /// <summary>Color sums.</summary>
    internal static class Hue
    {
        public static Color Parse(string hex, Color or) => ThemeHandler.TryParseHex(hex, out Color c) ? c : or;
        public static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));
        public static double Light(Color c) { static double L(byte v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); } return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B); }
        public static double Contrast(Color a, Color b) { double x = Light(a), y = Light(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }
        public static Color On(Color c) => Contrast(c, Colors.White) >= 4.5 ? Colors.White : Color.FromRgb(16, 14, 22);

        /// <summary>The color, moved toward black or white until it stands out enough from the other one.</summary>
        public static Color Until(Color c, Color from, double want)
        {
            Color to = Light(from) > 0.18 ? Colors.Black : Colors.White;
            for (int i = 0; i < 24 && Contrast(c, from) < want; i++) c = Mix(c, to, 0.09);
            return c;
        }

        public static (double H, double S, double L) Hsl(Color c)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, hi = Math.Max(r, Math.Max(g, b)), lo = Math.Min(r, Math.Min(g, b)), l = (hi + lo) / 2, d = hi - lo;
            if (d < 0.0001) return (0, 0, l);
            double h = hi == r ? (g - b) / d + (g < b ? 6 : 0) : hi == g ? (b - r) / d + 2 : (r - g) / d + 4;
            return (h * 60, d / (1 - Math.Abs(2 * l - 1)), l);
        }

        public static Color From(double h, double s, double l)
        {
            double a = s * Math.Min(l, 1 - l);
            byte F(double n) { double k = (n + h / 30) % 12; return (byte)Math.Round(255 * (l - a * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)))); }
            return Color.FromRgb(F(0), F(8), F(4));
        }

        /// <summary>The color a picture is remembered by: the hue there's most of, counting strong colors more.</summary>
        public static Color? OfPicture(BitmapSource pic)
        {
            if (pic == null || pic.PixelWidth < 1) return null;
            BitmapSource small = new FormatConvertedBitmap(new TransformedBitmap(pic, new ScaleTransform(36.0 / pic.PixelWidth, 36.0 / pic.PixelHeight)), PixelFormats.Bgr32, null, 0);
            int w = small.PixelWidth, h = small.PixelHeight; byte[] px = new byte[w * h * 4]; small.CopyPixels(px, w * 4, 0);
            double[] weight = new double[24], sat = new double[24], x = new double[24], y = new double[24]; double all = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                (double hue, double s, double l) = Hsl(Color.FromRgb(px[i + 2], px[i + 1], px[i])); double k = s * s * (1 - Math.Abs(2 * l - 1)); if (l < 0.12 || k < 0.02) continue;
                int b = (int)(hue / 15) % 24; double a = hue * Math.PI / 180; weight[b] += k; sat[b] += s * k; x[b] += Math.Cos(a) * k; y[b] += Math.Sin(a) * k; all += k;
            }
            if (all < w * h * 0.012) return Color.FromRgb(150, 150, 156); // a black and white cover
            int best = 0; double top = 0; for (int i = 0; i < 24; i++) { double v = weight[i] + (weight[(i + 1) % 24] + weight[(i + 23) % 24]) * 0.5; if (v > top) { top = v; best = i; } }
            if (weight[best] <= 0) return null;
            double deg = Math.Atan2(y[best], x[best]) * 180 / Math.PI; return From((deg + 360) % 360, Math.Clamp(sat[best] / weight[best], 0.35, 1), 0.6);
        }
    }

    /// <summary>The themes, the one that's on, and the ones the streamer made. Kept in themes.json.</summary>
    internal static class AppThemes
    {
        private sealed class Kept
        {
            public string Theme { get; set; } = "classic";
            /// <summary>A Home layout picked on its own. Empty is the theme's.</summary>
            public string Layout { get; set; } = "";
            /// <summary>Whether colors follow the cover. Null leaves it to the theme.</summary>
            public bool? Cover { get; set; }
            public bool Still { get; set; }
            /// <summary>Whether the account had a supporter pass the last time the site was asked.</summary>
            public bool Pass { get; set; }
            public List<Theme> Mine { get; set; } = [];
        }

        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "themes.json");
        private static Kept _k;
        public static event Action Changed;

        private static Kept Data
        {
            get
            {
                if (_k != null) return _k;
                try { if (File.Exists(FilePath)) _k = JsonConvert.DeserializeObject<Kept>(File.ReadAllText(FilePath)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read themes.json: {ex.Message}"); }
                _k ??= new Kept(); _k.Mine = (_k.Mine ?? []).Where(t => t != null && t.Id?.StartsWith("own-", StringComparison.Ordinal) == true).Select(Tidy).ToList(); return _k;
            }
        }
        private static void Save() { try { File.WriteAllText(FilePath, JsonConvert.SerializeObject(Data, Formatting.Indented)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save themes.json: {ex.Message}"); } }

        public static readonly IReadOnlyList<Theme> Built =
        [
            new() { Id = "classic", Name = "Classic", Blurb = "Streamify the way you know it. Light or dark, with your own accent color." },
            new() { Id = "house", Name = "Full house", Blurb = "The cover's color, a huge title, and viewers holding up their requests.", Bg = "#FF8FD4", Panel = "#FFE3F4", Text = "#1B0B3A", Soft = "#5F2060", Accent = "#7A1E8C", Layout = "mix", Cover = true, Font = "Round" },
            new() { Id = "cover", Name = "Big cover", Blurb = "Album art down the whole side, and the app takes its color.", Bg = "#FF6F61", Panel = "#FFDDD8", Text = "#2B0508", Soft = "#4D0A0D", Accent = "#96182A", Layout = "cover", Cover = true, Font = "Round" },
            new() { Id = "setlist", Name = "Set list", Blurb = "Tonight's songs on paper, taped to the stage. Played ones get crossed off.", Bg = "#23282E", Panel = "#2F363D", Text = "#F4F6F8", Soft = "#C3CAD1", Accent = "#D8FF3E", Layout = "setlist", Big = "Poster" },
            new() { Id = "desk", Name = "Mixing desk", Blurb = "Faders for the music, your sounds and the radio, with your soundboard next to them.", Bg = "#B7C1BC", Panel = "#DCE2DF", Text = "#1C2321", Soft = "#37423E", Accent = "#B83A10", Lamp = "#FFB14A", Layout = "desk", Font = "Desk", Big = "Dots" },
            new() { Id = "front", Name = "Front row", Blurb = "A stage in the woods, and a crowd that waves signs when chat asks for a song.", Bg = "#2A1A12", Panel = "#3D281C", Text = "#FFF3DF", Soft = "#F0CFA6", Accent = "#FFC93C", Layout = "front", Font = "Round" },
            new() { Id = "vinyl", Name = "Record shop", Blurb = "The cover as a record that spins while the music plays.", Bg = "#3A1219", Panel = "#4F1D26", Text = "#FFEBDD", Soft = "#E8BFAE", Accent = "#F4B740", Layout = "record", Font = "Round", Big = "Poster" },
            new() { Id = "sing", Name = "Sing along", Blurb = "The words, wall to wall, with the line you're on lit up.", Bg = "#1B1A4B", Panel = "#292768", Text = "#F5F3FF", Soft = "#BFBAF2", Accent = "#FF7A9C", Layout = "lyrics", Font = "Round", Stage = "" },
            new() { Id = "neon", Name = "Neon arcade", Blurb = "Front row at the club. Pink signs, purple floor.", Bg = "#150A30", Panel = "#241350", Text = "#F5EEFF", Soft = "#BFA9F5", Accent = "#FF45B5", Layout = "front", Font = "Round", Stage = "neon" },
            new() { Id = "lava", Name = "Cinder pit", Blurb = "Front row at the volcano, for metal nights.", Bg = "#1F0D0B", Panel = "#351814", Text = "#FFEFE6", Soft = "#EDB9A3", Accent = "#FF7433", Layout = "front", Font = "Round", Stage = "lava" },
            new() { Id = "crystal", Name = "Crystal cave", Blurb = "Blue glass and quiet water, with the lyrics up front.", Bg = "#0B1C38", Panel = "#15305A", Text = "#EAF7FF", Soft = "#A6CBE8", Accent = "#63E3E6", Layout = "lyrics", Font = "Round", Stage = "crystal" },
            new() { Id = "snow", Name = "Snow day", Blurb = "A snowman crowd and red mittens.", Bg = "#D3E6F3", Panel = "#F3F9FD", Text = "#12304A", Soft = "#355672", Accent = "#C2253A", Layout = "front", Font = "Round", Stage = "snow" },
            new() { Id = "pit", Name = "Pit garage", Blurb = "Matches Lucado Booster: plum steel and warning-light amber.", Bg = "#17131A", Panel = "#241D29", Text = "#F6EFF2", Soft = "#BFB1BD", Accent = "#FFB02E", Layout = "desk", Font = "Desk", Big = "Dots" },
            new() { Id = "junkies", Name = "Game Junkies", Blurb = "Navy and violet from Game Junkies, with the crowd along for the ride.", Bg = "#12172E", Panel = "#1F2549", Text = "#EEF0FF", Soft = "#A9B0DB", Accent = "#9A8CFF", Layout = "mix", Font = "Round" },
            new() { Id = "mint", Name = "Mint soda", Blurb = "Cold green, hot pink, plenty of room.", Bg = "#BFEBD8", Panel = "#EDFBF5", Text = "#0C3328", Soft = "#28574A", Accent = "#C4215F", Layout = "record", Font = "Round" },
            new() { Id = "midnight", Name = "Midnight", Blurb = "True black for OLED screens and dark rooms. The accent follows the cover.", Bg = "#000000", Panel = "#0F1014", Text = "#ECEDF2", Soft = "#A4A7B5", Accent = "#8EA2FF", Layout = "cover", Cover = true, Font = "Round" },
            new() { Id = "contrast", Name = "High contrast", Blurb = "Black, white and yellow. The easiest one to read.", Bg = "#000000", Panel = "#101010", Text = "#FFFFFF", Soft = "#E6E6E6", Accent = "#FFE600", Layout = "home" },
        ];

        public static readonly IReadOnlyList<(string Id, string Name, string Text)> Layouts =
        [
            ("home", "Classic", "Every control on one page"), ("mix", "Full house", "Big title on top, the crowd below"), ("cover", "Big cover", "Art on the left, everything else beside it"), ("setlist", "Set list", "The night on paper"),
            ("desk", "Mixing desk", "Faders and sound pads"), ("front", "Front row", "The stage, with signs"), ("record", "Record", "The cover spinning"), ("lyrics", "Lyrics wall", "The words, big")
        ];
        public static readonly IReadOnlyList<(string Id, string Name)> Fonts = [("", "Windows"), ("Round", "Round"), ("Desk", "Narrow")];
        public static readonly IReadOnlyList<(string Id, string Name)> BigFonts = [("Big", "Heavy"), ("Poster", "Poster"), ("Marker", "Marker"), ("Dots", "Dots")];
        public static readonly IReadOnlyList<(string Id, string Name)> Stages = [("", "None"), ("woods", "Mushroom woods"), ("snow", "Snowy night"), ("lava", "Volcano"), ("crystal", "Crystal cave"), ("neon", "Neon club")];

        public static IReadOnlyList<Theme> Mine => Data.Mine;
        /// <summary>Themes that come with a supporter pass.</summary>
        private static readonly HashSet<string> Supporter = ["vinyl", "neon", "crystal", "midnight"];
        /// <summary>For the pictures of every theme.</summary>
        internal static bool Showing;
        public static bool ForSupporters(Theme t) => Supporter.Contains(t.Id);
        public static bool HasPass => Data.Pass;
        public static bool Locked(Theme t) => Supporter.Contains(t.Id) && !Data.Pass && !Showing;
        /// <summary>The site said whether there's a pass. Supporter themes come and go with it.</summary>
        public static void PassIs(bool on)
        {
            if (Application.Current?.Dispatcher is { } d && !d.CheckAccess()) { d.BeginInvoke(() => PassIs(on)); return; }
            if (Data.Pass == on) return; Data.Pass = on; Save(); Apply();
        }
        /// <summary>The theme that's on. A supporter theme rests while there's no pass, and comes back with the next one.</summary>
        public static Theme Current => Find(Data.Theme) is { } t && !Locked(t) ? t : Built[0];
        public static Theme Find(string id) => Built.Concat(Data.Mine).FirstOrDefault(t => t.Id == id);
        public static string Layout => Layouts.Any(l => l.Id == Data.Layout) ? Data.Layout : Current.Layout;
        /// <summary>The layout picked on its own, or "" for the theme's.</summary>
        public static string OwnLayout => Data.Layout ?? "";
        public static bool FollowsCover => !Current.Classic && (Data.Cover ?? Current.Cover);
        public static bool Still => Data.Still || !SystemParameters.ClientAreaAnimation;
        public static bool AskedStill { get => Data.Still; set { Data.Still = value; Save(); Tell(); } }

        /// <summary>The color of the cover that's on, once it has loaded.</summary>
        public static Color? CoverColor { get; private set; }
        private static string _cover = "";

        public static Paint Paint => Paint.Of(Current, FollowsCover ? CoverColor : null);

        public static void Use(string id) { if (Find(id) is not { } pick || Locked(pick)) return; Data.Theme = id; Data.Cover = null; Data.Layout = ""; Save(); Session.Note($"Theme: {Current.Name}"); Apply(); }
        public static void UseLayout(string id) { Data.Layout = id ?? ""; Save(); Tell(); }
        public static void FollowCover(bool on) { Data.Cover = on == Current.Cover ? null : on; Save(); Apply(); }
        public static void Keep(Theme t) { Tidy(t); int at = Data.Mine.FindIndex(m => m.Id == t.Id); if (at >= 0) Data.Mine[at] = t; else Data.Mine.Add(t); Data.Theme = t.Id; Data.Cover = null; Data.Layout = ""; Save(); Apply(); }
        public static void Remove(Theme t) { Data.Mine.RemoveAll(m => m.Id == t.Id); if (Data.Theme == t.Id) { Data.Theme = "classic"; Data.Layout = ""; Data.Cover = null; } Save(); Apply(); }

        private static void Apply() { ThemeHandler.ApplyTheme(force: true); Tell(); }
        private static void Tell() { try { Changed?.Invoke(); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Themes: {ex.Message}"); } }

        /// <summary>Looks at the cover that's on. The app is only painted again when its color is really another one.</summary>
        public static void SongCover(string url)
        {
            url ??= ""; if (url == _cover) return; _cover = url;
            if (url.Length == 0) { return; } // between two songs: stay on the last one's color
            try
            {
                BitmapImage pic = new(); pic.BeginInit(); pic.UriSource = new Uri(url); pic.DecodePixelWidth = 64; pic.CacheOption = BitmapCacheOption.OnLoad; pic.EndInit();
                void Look() { if (_cover != url) return; try { if (Hue.OfPicture(pic) is { } c && c != CoverColor) { CoverColor = c; if (FollowsCover) Apply(); } } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't take a color from the cover: {ex.Message}"); } }
                if (pic.IsDownloading) pic.DownloadCompleted += (_, _) => Look(); else Look();
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't open the cover: {ex.Message}"); }
        }

        private static readonly Dictionary<string, FontFamily> Loaded = [];
        public static FontFamily Letters(string id)
        {
            id ??= ""; if (Loaded.TryGetValue(id, out FontFamily f)) return f;
            string name = id switch { "Round" => "Streamify Round", "Big" => "Streamify Big", "Poster" => "Streamify Poster", "Marker" => "Streamify Marker", "Dots" => "Streamify Dots", "Desk" => "Streamify Desk", _ => null };
            f = name == null ? new FontFamily("Segoe UI") : new FontFamily(new Uri("pack://application:,,,/"), $"/Streamify;component/Resources/Fonts/#{name}, Segoe UI"); Loaded[id] = f; return f;
        }

        private static readonly Regex Hex = new("^#[0-9a-fA-F]{6}$", RegexOptions.Compiled);
        private static Theme Tidy(Theme t)
        {
            static string C(string v, string or) => v != null && Hex.IsMatch(v) ? v.ToUpperInvariant() : or;
            t.Name = new string((t.Name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim(); if (t.Name.Length > 30) t.Name = t.Name[..30].Trim(); if (t.Name.Length == 0) t.Name = "My theme"; t.Blurb = "Made by you.";
            t.Bg = C(t.Bg, "#0F1724"); t.Accent = C(t.Accent, "#4DA3FF"); t.Panel = C(t.Panel, ThemeHandler.ToHex(PanelFor(Hue.Parse(t.Bg, Colors.Black)))); t.Text = C(t.Text, ""); t.Soft = C(t.Soft, ""); t.Lamp = C(t.Lamp, "");
            if (Layouts.All(l => l.Id != t.Layout)) t.Layout = "home"; if (Fonts.All(f => f.Id != t.Font)) t.Font = ""; if (BigFonts.All(f => f.Id != t.Big)) t.Big = "Big"; t.Stage ??= "woods"; return t;
        }
        public static Color PanelFor(Color bg) => Hue.Light(bg) > 0.2 ? Hue.Mix(bg, Colors.White, 0.6) : Hue.Mix(bg, Colors.White, 0.09);
        public static Theme New() => new() { Id = "own-" + Guid.NewGuid().ToString("N")[..8], Name = "My theme", Bg = "#1D2B26", Panel = "", Accent = "#FFB4A2", Layout = "mix", Font = "Round" };

        /// <summary>A theme as a line of text to send to a friend. A picture from this PC stays here.</summary>
        public static string Code(Theme t) { Theme c = t.Copy(); c.Id = c.Blurb = ""; if (Stages.All(s => s.Id != c.Stage)) c.Stage = "woods"; return "SFY1." + Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(c))); }
        public static Theme FromCode(string code)
        {
            code = (code ?? "").Trim(); if (!code.StartsWith("SFY1.", StringComparison.Ordinal) || code.Length > 4000) return null;
            try { Theme t = JsonConvert.DeserializeObject<Theme>(Encoding.UTF8.GetString(Convert.FromBase64String(code[5..]))); if (t == null) return null; t.Id = "own-" + Guid.NewGuid().ToString("N")[..8]; if (Stages.All(s => s.Id != t.Stage)) t.Stage = "woods"; return Tidy(t); }
            catch { return null; }
        }
    }
}
