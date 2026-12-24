using Newtonsoft.Json;
using Streamify.Util.Core;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using Image = System.Windows.Controls.Image;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Streamify.Views.WPFUI
{
    /// <summary>A poster of the stream, ready to share: the songs, the hype through the night and who stood out.</summary>
    internal sealed class PosterWindow : FluentWindow
    {
        private const int W = 1080, H = 1350;
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

        public static async Task Open(StreamLog log, Window owner)
        {
            BitmapSource pic = await Make(log);
            PosterWindow w = new("Stream poster", $"stream {log.Started:yyyy-MM-dd}", owner) { Post = PostOf(log) }; w.Show(pic); w.ShowDialog();
        }

        private BitmapSource pic; private readonly Image _img = new() { Stretch = Stretch.Uniform }; private readonly TextBlock note = Pages.CountersPage.Text("", 12, dim: true); private readonly StackPanel _top = new() { Margin = new Thickness(24, 6, 24, 0) };
        public void Show(BitmapSource p) { pic = p; _img.Source = p; }
        public void Note(string t) => note.Text = t;
        /// <summary>What "Post to Game Junkies" sends. The button only shows when there is something.</summary>
        public object Post { get => _post; set { _post = value; _junkies.Visibility = value == null ? Visibility.Collapsed : Visibility.Visible; _junkies.IsEnabled = true; } }
        private object _post; private Button _junkies;
        public static object PostOf(StreamLog log)
        {
            List<Moment> songs = log.Items.Where(m => m.Kind == "song").ToList(); if (songs.Count == 0) return null; DateTime end = log.Ended ?? DateTime.Now; List<string[]> n = [[songs.Count.ToString("N0"), songs.Count == 1 ? "song" : "songs"]];
            if (log.Messages > 0) n.Add([log.Messages.ToString("N0"), log.Messages == 1 ? "message" : "messages"]); if (log.People > 0) n.Add([log.People.ToString("N0"), "in chat"]); if (log.NewPeople > 0) n.Add([log.NewPeople.ToString("N0"), log.NewPeople == 1 ? "new face" : "new faces"]);
            return new { title = "Tonight's stream", when = $"{log.Started:dddd, MMMM d}, {Long(end - log.Started)}", nums = n, top = songs.GroupBy(m => m.Text, StringComparer.OrdinalIgnoreCase).Select(g => (M: g.OrderByDescending(m => m.Cover.Length).First(), S: Score(g.First().Text) + g.Count() * 4, N: g.Count())).OrderByDescending(x => x.S).Take(5).Select(x => { string[] p = x.M.Text.Split(" - ", 2); return new { t = p.Length > 1 ? p[1] : p[0], a = p.Length > 1 ? p[0] : "", n = x.N > 1 ? x.N : 0, c = x.M.Cover }; }).ToList() };
        }
        public void Top(UIElement e) => _top.Children.Add(e);

        public PosterWindow(string title, string file, Window owner)
        {
            Title = title; Owner = owner; Height = Math.Min(860, SystemParameters.WorkArea.Height - 30); Width = 700; ShowInTaskbar = false; ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.None; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            note.Margin = new Thickness(0, 8, 0, 0);
            Button B(string t, bool main, Action go) { Button b = new() { Content = t, Appearance = main ? ControlAppearance.Primary : ControlAppearance.Secondary, Margin = new Thickness(0, 0, 8, 0) }; b.Click += (_, _) => { if (pic != null) go(); }; return b; }
            StackPanel buttons = new() { Orientation = Orientation.Horizontal, Children = {
                B("Copy the picture", true, () => { try { Clipboard.SetImage(pic); note.Text = "Copied. Paste it into a post."; } catch { note.Text = "Windows was busy. Try once more."; } }),
                B("Save it", false, () => { Microsoft.Win32.SaveFileDialog d = new() { Filter = "Picture|*.png", FileName = file + ".png" }; if (d.ShowDialog() == true) { File.WriteAllBytes(d.FileName, Png(pic)); note.Text = "Saved."; } }),
                B("Post to Discord", false, async () =>
                {
                    string hook = CoHost.Current.PosterHook ?? "";
                    if (hook.Length == 0) { hook = (await AppDialog.PromptAsync("Post to Discord", "Paste a webhook link. In Discord: your channel's settings, Integrations, Webhooks."))?.Trim() ?? ""; if (hook.Length == 0) return; }
                    if (!Uri.TryCreate(hook, UriKind.Absolute, out Uri u) || u.Scheme != "https" || !(u.Host is "discord.com" or "discordapp.com" or "ptb.discord.com" or "canary.discord.com") || !u.AbsolutePath.StartsWith("/api/webhooks/")) { note.Text = "That isn't a Discord webhook link."; CoHost.Current.PosterHook = ""; CoHost.Save(); return; }
                    note.Text = "Posting…";
                    try
                    {
                        using MultipartFormDataContent f = new() { { new StringContent(JsonConvert.SerializeObject(new { content = "" })), "payload_json" }, { new ByteArrayContent(Png(pic)), "files[0]", "stream.png" } };
                        using HttpResponseMessage r = await Http.PostAsync(u, f); note.Text = r.IsSuccessStatusCode ? "Posted." : $"Discord said no ({(int)r.StatusCode}). The webhook may be gone, so paste a new one next time."; CoHost.Current.PosterHook = r.IsSuccessStatusCode ? hook : ""; CoHost.Save();
                    }
                    catch (Exception ex) { note.Text = "Couldn't reach Discord. Try again in a minute."; Logger.Warning(LogSource.Core, $"Poster to Discord: {ex.Message}"); }
                }) } };
            _junkies = B("Post to Game Junkies", false, async () =>
            {
                _junkies.IsEnabled = false; note.Text = "Posting…"; string a = await Util.Core.APIs.StreamifyApi.PostJunkiesAsync(JsonConvert.SerializeObject(_post)); string url = null; try { url = a == null ? null : Newtonsoft.Json.Linq.JObject.Parse(a)["url"]?.ToString(); } catch { }
                if (url is { Length: > 1 } && url[0] == '/') { note.Text = "Posted."; try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://steamvaluechecker.com" + url) { UseShellExecute = true }); } catch { } }
                else { _junkies.IsEnabled = true; note.Text = "That didn't post. Sign in to Streamify and pick your name on Game Junkies first, then try again in a minute."; }
            }); _junkies.Visibility = Visibility.Collapsed; buttons.Children.Add(_junkies);
            RenderOptions.SetBitmapScalingMode(_img, BitmapScalingMode.HighQuality);
            DockPanel d2 = new(); TitleBar bar = new() { Title = title, ShowMaximize = false, ShowMinimize = false }; DockPanel.SetDock(bar, Dock.Top); d2.Children.Add(bar);
            StackPanel foot = new() { Margin = new Thickness(24, 12, 24, 18), Children = { buttons, note } }; DockPanel.SetDock(foot, Dock.Bottom); d2.Children.Add(foot); DockPanel.SetDock(_top, Dock.Top); d2.Children.Add(_top); d2.Children.Add(new Border { Margin = new Thickness(24, 6, 24, 0), Child = _img });
            Content = d2; ThemeHandler.ApplyTheme(); PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
        }

        public static byte[] Png(BitmapSource s) { PngBitmapEncoder e = new(); e.Frames.Add(BitmapFrame.Create(s)); using MemoryStream m = new(); e.Save(m); return m.ToArray(); }

        internal static async Task<BitmapSource> Load(string url)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("https://")) return null;
                byte[] b = await Http.GetByteArrayAsync(url); BitmapImage i = new(); using MemoryStream m = new(b); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.StreamSource = m; i.DecodePixelWidth = 400; i.EndInit(); i.Freeze(); return i;
            }
            catch { return null; }
        }

        // ----- drawing it -----
        private static SolidColorBrush C(string hex, double o = 1) { SolidColorBrush b = new((Color)ColorConverter.ConvertFromString(hex)) { Opacity = o }; b.Freeze(); return b; }
        private static TextBlock T(string s, double size, FontWeight w, Brush b, double top = 0) => new() { Text = s, FontSize = size, FontWeight = w, Foreground = b, FontFamily = new FontFamily("Segoe UI"), Margin = new Thickness(0, top, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };

        public static async Task<BitmapSource> Make(StreamLog log)
        {
            List<Moment> songs = log.Items.Where(m => m.Kind == "song").ToList();
            // the songs chat liked best that night, each once
            List<(Moment M, double Score)> top = songs.GroupBy(m => m.Text, StringComparer.OrdinalIgnoreCase).Select(g => (g.OrderByDescending(m => m.Cover.Length).First(), Score(g.First().Text) + g.Count() * 4)).OrderByDescending(x => x.Item2).Take(3).ToList();
            BitmapSource[] covers = await Task.WhenAll(top.Select(t => Load(t.M.Cover)));
            Brush white = Brushes.White, soft = C("#FFFFFF", 0.72), accent = C("#8FD3FF");
            Grid root = new() { Width = W, Height = H, ClipToBounds = true };
            root.Children.Add(new Border { Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#1B2A6B"), (Color)ColorConverter.ConvertFromString("#5B1E7A"), 55) });
            if (covers.FirstOrDefault(c => c != null) is { } back) root.Children.Add(new Image { Source = back, Stretch = Stretch.UniformToFill, Opacity = 0.55, Margin = new Thickness(-90), Effect = new BlurEffect { Radius = 90, RenderingBias = RenderingBias.Quality } });
            root.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromArgb(120, 8, 10, 24), Color.FromArgb(235, 8, 10, 24), 90) });
            StackPanel s = new() { Margin = new Thickness(72, 64, 72, 0) };
            DateTime end = log.Ended ?? DateTime.Now; string who = Util.Configuration.Settings.TwitchUser?.DisplayName ?? "";
            s.Children.Add(T(who.Length > 0 ? $"{who}'s stream" : "Tonight's stream", 68, FontWeights.Black, white));
            s.Children.Add(T($"{log.Started:dddd, MMMM d}, {Long(end - log.Started)}", 30, FontWeights.SemiBold, soft, 2));

            // the numbers
            Grid nums = new() { Margin = new Thickness(0, 40, 0, 0) }; List<(string N, string L)> n = [(songs.Count.ToString("N0"), songs.Count == 1 ? "song" : "songs")];
            if (log.Messages > 0) n.Add((log.Messages.ToString("N0"), log.Messages == 1 ? "message" : "messages")); if (log.People > 0) n.Add((log.People.ToString("N0"), log.People == 1 ? "person in chat" : "people in chat")); if (log.NewPeople > 0) n.Add((log.NewPeople.ToString("N0"), log.NewPeople == 1 ? "new face" : "new faces"));
            for (int i = 0; i < n.Count; i++) { nums.ColumnDefinitions.Add(new ColumnDefinition()); StackPanel p = new() { Children = { T(n[i].N, 58, FontWeights.Black, accent), T(n[i].L, 25, FontWeights.SemiBold, soft, -4) } }; Grid.SetColumn(p, i); nums.Children.Add(p); }
            s.Children.Add(nums);

            if (top.Count > 0)
            {
                s.Children.Add(T(top.Count == 1 ? "Top song" : "Top songs", 32, FontWeights.Bold, white, 44));
                for (int i = 0; i < top.Count; i++)
                {
                    DockPanel r = new() { Margin = new Thickness(0, 16, 0, 0), Height = 118 };
                    Border art = new() { Width = 118, Height = 118, CornerRadius = new CornerRadius(16), Margin = new Thickness(0, 0, 26, 0), Background = covers[i] != null ? new ImageBrush(covers[i]) { Stretch = Stretch.UniformToFill } : C("#FFFFFF", 0.14) }; if (covers[i] == null) art.Child = new TextBlock { Text = "♪", FontSize = 52, Foreground = soft, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    r.Children.Add(art); string[] p = top[i].M.Text.Split(" - ", 2);
                    r.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { T(p.Length > 1 ? p[1] : p[0], 38, FontWeights.Bold, white), T(p.Length > 1 ? p[0] : "", 27, FontWeights.SemiBold, soft) } }); s.Children.Add(r);
                }
            }

            // how the room felt, start to end
            if (log.Room.Count > 5)
            {
                Moment peak = log.Items.Where(m => m.Kind != "song").OrderByDescending(m => log.Room[Math.Clamp((int)(m.At / 30), 0, log.Room.Count - 1)]).FirstOrDefault(); int hi = log.Room.IndexOf(log.Room.Max());
                s.Children.Add(T("The hype", 32, FontWeights.Bold, white, 44)); s.Children.Add(new Line30 { Data = log.Room, Height = 128, Margin = new Thickness(0, 12, 0, 0) });
                s.Children.Add(T($"Loudest at {Moments.Clock(hi * 30)}{(peak != null && peak.Text is not ("Marked by hand" or "Marked by voice" or "Chat went wild") ? $", best moment: {peak.Text}" : "")}", 25, FontWeights.SemiBold, soft, 8));
            }
            List<string> stars = []; if (log.Quiz.Length > 0) stars.Add($"🏆 Quiz champion: {log.Quiz}"); if (log.Bosses > 0) stars.Add($"⚔️ {log.Bosses} boss{(log.Bosses == 1 ? "" : "es")} beaten{(log.Hero.Length > 0 ? $", crown to {log.Hero}" : "")}");
            foreach (string x in stars) s.Children.Add(T(x, 28, FontWeights.Bold, white, x == stars[0] ? 30 : 8));
            root.Children.Add(s);
            TextBlock foot = T("Made with Streamify", 22, FontWeights.SemiBold, soft); foot.VerticalAlignment = VerticalAlignment.Bottom; foot.Margin = new Thickness(72, 0, 0, 34); root.Children.Add(foot);

            root.Measure(new Size(W, H)); root.Arrange(new Rect(0, 0, W, H)); root.UpdateLayout();
            RenderTargetBitmap bmp = new(W, H, 96, 96, PixelFormats.Pbgra32); bmp.Render(root); bmp.Freeze(); return bmp;
        }
        private static double Score(string text) { string[] p = text.Split(" - ", 2); return p.Length > 1 ? SongLove.Of(p[0], p[1]) : 50; }
        private static string Long(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{Math.Max(1, (int)t.TotalMinutes)} min";

        private sealed class Line30 : FrameworkElement
        {
            public List<int> Data = [];
            protected override void OnRender(DrawingContext dc)
            {
                double w = ActualWidth, h = ActualHeight; int bars = 72; double step = w / bars;
                LinearGradientBrush b = new((Color)ColorConverter.ConvertFromString("#FF7AC6"), (Color)ColorConverter.ConvertFromString("#6FB7FF"), 90);
                for (int i = 0; i < bars; i++)
                {
                    int a = i * Data.Count / bars, z = Math.Max(a + 1, (i + 1) * Data.Count / bars); double v = Data.Skip(a).Take(z - a).DefaultIfEmpty(0).Average(), bh = Math.Max(7, h * v / Math.Max(40, Data.Max()));
                    dc.DrawRoundedRectangle(b, null, new Rect(i * step, h - bh, step - 4, bh), 4, 4);
                }
            }
        }
    }
}
