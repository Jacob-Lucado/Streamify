using Streamify.Util.Configuration;
using Streamify.Util.Core;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Image = System.Windows.Controls.Image;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Streamify.Views.WPFUI;

/// <summary>A month, a year or everything, as one picture to post: top songs, top artists and who asked for the most.</summary>
internal static class RecapWindow
{
    private const int W = 1080, H = 1350;
    public sealed class Numbers { public string Title = ""; public string When = ""; public int Songs, Different, Artists, Days; public List<(string Artist, string Title, int N)> Top = []; public List<(string Name, int N)> TopArtists = []; public string Fan = ""; public int FanN; public string BigDay = ""; public int BigDayN; }

    /// <summary>What's in the history since a day. Null when there isn't enough to show.</summary>
    public static Numbers Count(DateTime? since, string title, string when)
    {
        var all = HistoryStore.GetAll(since).Select(x => { int at = x.Song.Song.IndexOf(" - ", StringComparison.Ordinal); string a = at > 0 ? x.Song.Song[..at] : "", t = at > 0 ? x.Song.Song[(at + 3)..] : x.Song.Song; string k = QueueRules.Key(a, t); return (x.DateKey, Artist: a, Title: t, Key: k.Length > 0 ? k : x.Song.Song.ToLowerInvariant()); }).ToList();
        if (all.Count < 5) return null;
        Numbers n = new() { Title = title, When = when, Songs = all.Count, Different = all.Select(x => x.Key).Distinct().Count(), Days = all.Select(x => x.DateKey).Distinct().Count() };
        n.Top = all.GroupBy(x => x.Key).OrderByDescending(g => g.Count()).Take(5).Select(g => (g.First().Artist, g.First().Title, g.Count())).ToList();
        var artists = all.Where(x => x.Artist.Length > 0).GroupBy(x => x.Artist.Split(',')[0].Trim(), StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ToList(); n.Artists = artists.Count; n.TopArtists = artists.Take(5).Select(g => (g.First().Artist.Split(',')[0].Trim(), g.Count())).ToList();
        var day = all.GroupBy(x => x.DateKey).OrderByDescending(g => g.Count()).First(); if (DateTime.TryParse(day.Key, out DateTime d)) { n.BigDay = d.ToString("MMMM d"); n.BigDayN = day.Count(); }
        // requests aren't dated, so the biggest requester is only named when it's about all of it
        if (since == null && Fans.Data.People.Values.OrderByDescending(f => f.Requests).FirstOrDefault() is { Requests: > 1 } fan) { n.Fan = fan.Name; n.FanN = fan.Requests; }
        return n;
    }

    public static async Task OpenAsync(Window owner)
    {
        DateTime now = DateTime.Now; Numbers year = Count(new DateTime(now.Year, 1, 1), $"My {now.Year} in music", $"January 1 to {now:MMMM d}");
        if (year == null && Count(null, "", "") == null) { await AppDialog.ShowMessageBoxAsync("Not enough songs yet", "The recap needs at least five songs in your history. Keep history saving on, play some music, and come back."); return; }
        PosterWindow w = new("Your recap", $"recap {now:yyyy}", owner);
        ComboBox pick = new() { Width = 190, HorizontalAlignment = HorizontalAlignment.Left }; AutomationProperties.SetName(pick, "How far back");
        foreach ((string text, DateTime? since, string title, string when) in new (string, DateTime?, string, string)[] { ($"{now.Year}", new DateTime(now.Year, 1, 1), $"My {now.Year} in music", $"January 1 to {now:MMMM d}"), ($"{now:MMMM}", new DateTime(now.Year, now.Month, 1), $"My {now:MMMM}", $"{now:MMMM yyyy}"), ("Everything", null, "All my music", "Since the first song") }) pick.Items.Add(new ComboBoxItem { Content = text, Tag = (since, title, when) });
        async Task Draw()
        {
            if (pick.SelectedItem is not ComboBoxItem { Tag: ValueTuple<DateTime?, string, string> t }) return; pick.IsEnabled = false; w.Note("Drawing it…");
            try { if (Count(t.Item1, t.Item2, t.Item3) is { } n) { w.Post = null; w.Show(await Make(n)); List<object> top = []; foreach (var s in n.Top) top.Add(new { t = s.Title, a = s.Artist, n = s.N, c = await CoverOf(s.Artist, s.Title) }); w.Post = new { title = n.Title, when = n.When, nums = new[] { new[] { n.Songs.ToString("N0"), "songs played" }, new[] { n.Different.ToString("N0"), "different ones" }, new[] { n.Artists.ToString("N0"), n.Artists == 1 ? "artist" : "artists" }, new[] { n.Days.ToString("N0"), n.Days == 1 ? "day of music" : "days of music" } }, top }; w.Note(""); } else w.Note("Fewer than five songs there. Pick something longer."); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Recap: {ex.Message}"); w.Note("Couldn't draw it. Try again."); } finally { pick.IsEnabled = true; }
        }
        pick.SelectionChanged += async (_, _) => await Draw(); w.Top(pick); w.Loaded += (_, _) => pick.SelectedIndex = year != null ? 0 : 2; Session.Set("recap.seen", "1"); w.ShowDialog();
    }

    private static async Task<string> CoverOf(string artist, string title)
    {
        string k = QueueRules.Key(artist, title); string c = Favorites.All.FirstOrDefault(s => s.Cover.Length > 0 && QueueRules.Key(s.Artist, s.Title) == k)?.Cover ?? Crowd.Data.Songs.Values.FirstOrDefault(s => !string.IsNullOrEmpty(s.Cover) && QueueRules.Key(s.Artist, s.Title) == k)?.Cover ?? "";
        if (c.Length == 0) c = SongLibrary.CoverOf(k); return c.Length > 0 ? c : (await SongFacts.FindAsync(artist, title))?.Cover ?? "";
    }

    private static SolidColorBrush C(string hex, double o = 1) { SolidColorBrush b = new((Color)ColorConverter.ConvertFromString(hex)) { Opacity = o }; b.Freeze(); return b; }
    private static TextBlock T(string s, double size, FontWeight w, Brush b, double top = 0) => new() { Text = s, FontSize = size, FontWeight = w, Foreground = b, FontFamily = new FontFamily("Segoe UI"), Margin = new Thickness(0, top, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };

    public static async Task<BitmapSource> Make(Numbers n)
    {
        List<BitmapSource> covers = []; foreach (var t in n.Top) covers.Add(await PosterWindow.Load(await CoverOf(t.Artist, t.Title)));
        Brush white = Brushes.White, soft = C("#FFFFFF", 0.74), accent = C("#FFD36B"); Grid root = new() { Width = W, Height = H, ClipToBounds = true };
        root.Children.Add(new Border { Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#0E3B4F"), (Color)ColorConverter.ConvertFromString("#5A1846"), 60) });
        if (covers.FirstOrDefault(c => c != null) is { } back) root.Children.Add(new Image { Source = back, Stretch = Stretch.UniformToFill, Opacity = 0.5, Margin = new Thickness(-90), Effect = new BlurEffect { Radius = 90, RenderingBias = RenderingBias.Quality } });
        root.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromArgb(110, 6, 10, 20), Color.FromArgb(232, 6, 10, 20), 90) });
        StackPanel s = new() { Margin = new Thickness(72, 60, 72, 0) }; string who = Settings.TwitchUser?.DisplayName ?? "";
        s.Children.Add(T(n.Title, 76, FontWeights.Black, white)); s.Children.Add(T(who.Length > 0 ? $"{who}, {char.ToLower(n.When[0])}{n.When[1..]}".Replace("january", "January") : n.When, 28, FontWeights.SemiBold, soft, 2));
        Grid nums = new() { Margin = new Thickness(0, 34, 0, 0) }; (string, string)[] l = [(n.Songs.ToString("N0"), "songs played"), (n.Different.ToString("N0"), "different ones"), (n.Artists.ToString("N0"), n.Artists == 1 ? "artist" : "artists"), (n.Days.ToString("N0"), n.Days == 1 ? "day of music" : "days of music")];
        for (int i = 0; i < l.Length; i++) { nums.ColumnDefinitions.Add(new ColumnDefinition()); StackPanel p = new() { Children = { T(l[i].Item1, 56, FontWeights.Black, accent), T(l[i].Item2, 23, FontWeights.SemiBold, soft, -4) } }; Grid.SetColumn(p, i); nums.Children.Add(p); }
        s.Children.Add(nums);

        // the top song gets the big picture, the next four sit beside it
        s.Children.Add(T("Top songs", 32, FontWeights.Bold, white, 40)); Grid songs = new() { Margin = new Thickness(0, 16, 0, 0) }; songs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(388) }); songs.ColumnDefinitions.Add(new ColumnDefinition());
        Border Art(BitmapSource c, double z, double r) => new() { Width = z, Height = z, CornerRadius = new CornerRadius(r), HorizontalAlignment = HorizontalAlignment.Left, Background = c != null ? new ImageBrush(c) { Stretch = Stretch.UniformToFill } : C("#FFFFFF", 0.14), Child = c != null ? null : new TextBlock { Text = "♪", FontSize = z * 0.42, Foreground = soft, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        static string Times(int x) => x == 1 ? "played once" : $"played {x:N0} times";
        songs.Children.Add(new StackPanel { Children = { Art(covers[0], 348, 26), T(n.Top[0].Title, 34, FontWeights.Black, white, 14), T(n.Top[0].Artist, 25, FontWeights.SemiBold, soft), T(Times(n.Top[0].N), 23, FontWeights.Bold, accent, 2) }, Margin = new Thickness(0, 0, 40, 0) });
        StackPanel rest = new(); for (int i = 1; i < n.Top.Count; i++) { DockPanel r = new() { Height = 104, Margin = new Thickness(0, 0, 0, 14) }; Border a = Art(covers[i], 104, 15); a.Margin = new Thickness(0, 0, 22, 0); r.Children.Add(a); r.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { T(n.Top[i].Title, 28, FontWeights.Bold, white), T(n.Top[i].Artist, 22, FontWeights.SemiBold, soft), T(Times(n.Top[i].N), 20, FontWeights.Bold, accent) } }); rest.Children.Add(r); }
        Grid.SetColumn(rest, 1); songs.Children.Add(rest); s.Children.Add(songs);

        if (n.TopArtists.Count > 0)
        {
            s.Children.Add(T("Top artists", 32, FontWeights.Bold, white, 26)); double most = n.TopArtists[0].N;
            foreach ((string name, int c) in n.TopArtists.Take(4)) { Grid g = new() { Height = 48, Margin = new Thickness(0, 8, 0, 0) }; g.Children.Add(new Border { CornerRadius = new CornerRadius(12), Background = C("#FFFFFF", 0.1) }); g.Children.Add(new Border { CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(60, 936 * c / most), Background = C("#FFD36B", 0.36) }); TextBlock a = T(name, 25, FontWeights.Bold, white); a.Margin = new Thickness(18, 0, 130, 0); a.VerticalAlignment = VerticalAlignment.Center; TextBlock b = T(c.ToString("N0"), 24, FontWeights.Bold, white); b.HorizontalAlignment = HorizontalAlignment.Right; b.VerticalAlignment = VerticalAlignment.Center; b.Margin = new Thickness(0, 0, 18, 0); g.Children.Add(a); g.Children.Add(b); s.Children.Add(g); }
        }
        string line = n.Fan.Length > 0 ? $"Most requests: {n.Fan}, with {n.FanN:N0}" : n.BigDay.Length > 0 ? $"Biggest day: {n.BigDay}, with {n.BigDayN:N0} songs" : ""; if (line.Length > 0) s.Children.Add(T(line, 26, FontWeights.SemiBold, soft, 22));
        root.Children.Add(s); TextBlock foot = T("Made with Streamify", 22, FontWeights.SemiBold, soft); foot.VerticalAlignment = VerticalAlignment.Bottom; foot.Margin = new Thickness(72, 0, 0, 30); root.Children.Add(foot);
        root.Measure(new Size(W, H)); root.Arrange(new Rect(0, 0, W, H)); root.UpdateLayout(); RenderTargetBitmap bmp = new(W, H, 96, 96, PixelFormats.Pbgra32); bmp.Render(root); bmp.Freeze(); return bmp;
    }
}
