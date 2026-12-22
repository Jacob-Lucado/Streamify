using Streamify.Util.Core;
using Streamify.Util.General;
using Streamify.Views.WPFUI.Pages;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace Streamify.Views.WPFUI;

/// <summary>How viewers share the request queue, and what they can ask for.</summary>
internal sealed class QueueRulesWindow : FluentWindow
{
    private readonly TextBlock _on = CountersPage.Text("", 13, bold: true); private readonly Button _go = new() { Appearance = ControlAppearance.Primary, Margin = new Thickness(0, 14, 0, 0) };

    public QueueRulesWindow()
    {
        Title = "Queue rules"; Width = 580; Height = Math.Min(760, SystemParameters.WorkArea.Height - 40); MinWidth = 480; MinHeight = 380; ShowInTaskbar = false; ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.None; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        QueueRuleData d = QueueRules.Data; StackPanel body = new() { Margin = new Thickness(24, 6, 24, 22) };

        // the theme
        ComboBox when = Pick("When it came out", [("0-0", "Any year"), ("1960-1969", "The 60s"), ("1970-1979", "The 70s"), ("1980-1989", "The 80s"), ("1990-1999", "The 90s"), ("2000-2009", "The 2000s"), ("2010-2019", "The 2010s"), ("2020-0", "2020 and newer"), ($"{DateTime.Now.Year - 1}-0", "Only new songs")]), genre = Pick("Genre", [("", "Any genre"), .. Themes.Genres.Select(g => (g.Id, g.Name))]), how = Pick("How long", [("0", "Until I stop it"), ("30", "30 minutes"), ("60", "1 hour"), ("120", "2 hours")]);
        TextBox words = new() { PlaceholderText = "Any artist", Width = 200, MaxLength = 80 }; AutomationProperties.SetName(words, "Artist or word"); TextBox name = new() { PlaceholderText = "Like: Throwback Thursday", Width = 200, MaxLength = 40 }; AutomationProperties.SetName(name, "Theme name");
        if (d.Theme is { } t) { Choose(when, $"{t.From}-{t.To}"); Choose(genre, t.Genre); words.Text = t.Words; name.Text = t.Name; }
        _go.Click += (_, _) =>
        {
            if (Themes.Now != null) { Themes.Stop(); Draw(); return; }
            string[] y = Id(when).Split('-'); bool ok = Themes.Start(new Theme { From = int.Parse(y[0]), To = int.Parse(y[1]), Genre = Id(genre), Words = words.Text.Trim(), Name = name.Text.Trim() }, int.Parse(Id(how))); Draw(); if (!ok) { _on.Text = "Pick a year, a genre or an artist first."; _on.Visibility = Visibility.Visible; }
        };
        _on.Margin = new Thickness(0, 10, 0, 0);
        body.Children.Add(Card("Theme hour", "Only songs that fit can be requested, from any source. Songs you add yourself always get in. Viewers can type !theme to see what's on.", new WrapPanel { Children = { Named("From", when), Named("Genre", genre), Named("Artist or word in the title", words), Named("Call it (you don't have to)", name), Named("For", how) } }, _on, _go, Row("Let songs in when nothing is known about them", d.UnknownFits, v => d.UnknownFits = v, "Small artists and remixes often can't be checked.")));

        // sharing the queue
        ComboBox again = Pick("When a song can be requested again", [("0", "Any time"), ("1", "After 1 hour"), ("3", "After 3 hours"), ("12", "After 12 hours, a whole stream")]); again.Width = 260; Choose(again, d.RepeatHours.ToString()); again.SelectionChanged += (_, _) => { d.RepeatHours = int.Parse(Id(again)); QueueRules.Save(); };
        ComboBox bits = Pick("Skip the line with bits", [("0", "Off"), ("50", "50 bits or more"), ("100", "100 bits or more"), ("200", "200 bits or more"), ("500", "500 bits or more")]); bits.Width = 260; Choose(bits, d.FrontBits.ToString()); bits.SelectionChanged += (_, _) => { d.FrontBits = int.Parse(Id(bits)); QueueRules.Save(); };
        bool fixedQueue = Guests.Home == Enums.RequestPlayerType.Spotify;
        body.Children.Add(Card("Sharing the queue", fixedQueue ? "Spotify's own queue can't be rearranged, so taking turns and skipping the line only move songs from other sources." : "",
            Row("Take turns", d.Turns, v => d.Turns = v, "Someone's second song waits until everyone else's first has played. The song that's up next never changes."), Named("A song that played can be requested again", again), Named("A cheer moves that viewer's song to the front", bits),
            Dim("For channel points, make an Action with the step \"Move a viewer's song to the front\".")));

        // what they can send
        body.Children.Add(Card("What viewers can send", "",
            Row("Any music link works", d.AnyLink, v => d.AnyLink = v, "Apple Music, Deezer and other links play as the same song on Spotify or YouTube Music, or from your own music."),
            Row("Dedications", d.Notes, v => d.Notes = v, "Viewers type !ssr song | for my mom, and the message shows on stream when it plays. Links are left out."),
            Row("No explicit songs", d.Clean, v => d.Clean = v, "Checks songs from every source. One that nothing is known about still gets in."),
            Row("Viewers can type !fact", d.FactCommand, v => d.FactCommand = v, "When the song came out, its genre and album, and how often it played here."),
            Dim("A song that's playing or waiting can't be added twice, even from another source.")));
        HyperlinkButton guide = CountersPage.Guide("queue-rules"); guide.HorizontalAlignment = HorizontalAlignment.Left; guide.Margin = new Thickness(-8, 0, 0, 0); body.Children.Add(guide);
        TitleBar bar = new() { Title = Title, ShowMaximize = false, ShowMinimize = false }; DockPanel.SetDock(bar, Dock.Top); Content = new DockPanel { Children = { bar, new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body } } }; ThemeHandler.ApplyTheme();
        Session.Set("rules.seen", "1"); Draw();
    }

    private void Draw() { Theme t = Themes.Now; _go.Content = t != null ? "End the theme" : "Start the theme"; _on.Text = t != null ? $"On now: {Themes.Describe(t)}{(t.Until != null ? $", until {t.Until:h:mm tt}" : "")}." : ""; _on.Visibility = t != null ? Visibility.Visible : Visibility.Collapsed; }
    private static string Id(ComboBox c) => (c.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
    private static void Choose(ComboBox c, string id) { foreach (ComboBoxItem i in c.Items) if ((string)i.Tag == id) c.SelectedItem = i; }
    private static ComboBox Pick(string name, (string Id, string Text)[] opts) { ComboBox c = new() { Width = 200 }; AutomationProperties.SetName(c, name); foreach ((string id, string text) in opts) c.Items.Add(new ComboBoxItem { Content = text, Tag = id }); c.SelectedIndex = 0; return c; }
    private static StackPanel Named(string label, FrameworkElement e) { e.HorizontalAlignment = HorizontalAlignment.Left; e.Margin = new Thickness(0, 4, 0, 0); return new StackPanel { Margin = new Thickness(0, 10, 12, 0), Children = { CountersPage.Text(label, 12, dim: true), e } }; }
    private static TextBlock Dim(string s) { TextBlock t = CountersPage.Text(s, 12, dim: true); t.Margin = new Thickness(0, 12, 0, 0); return t; }
    private static StackPanel Row(string name, bool on, Action<bool> set, string about) { ToggleSwitch w = new() { Content = name, IsChecked = on }; w.Click += (_, _) => { set(w.IsChecked == true); QueueRules.Save(); }; TextBlock t = CountersPage.Text(about, 12, dim: true); t.Margin = new Thickness(0, 2, 0, 0); return new StackPanel { Margin = new Thickness(0, 12, 0, 0), Children = { w, t } }; }
    private static Border Card(string title, string text, params UIElement[] rest)
    {
        StackPanel s = new() { Children = { CountersPage.Text(title, 16, bold: true) } }; if (text.Length > 0) { TextBlock t = CountersPage.Text(text, 12, dim: true); t.Margin = new Thickness(0, 3, 0, 0); s.Children.Add(t); } foreach (UIElement e in rest) s.Children.Add(e);
        Border b = new() { Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(18, 14, 18, 16), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = s }; b.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush"); b.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush"); return b;
    }
}
