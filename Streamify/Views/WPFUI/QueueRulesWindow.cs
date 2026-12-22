using Streamify.Util.Core;
using Streamify.Util.General;
using Streamify.Views.WPFUI.Pages;
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Streamify.Views.WPFUI;

/// <summary>How viewers share the request queue.</summary>
internal sealed class QueueRulesWindow : FluentWindow
{
    public QueueRulesWindow()
    {
        Title = "Queue rules"; Width = 500; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.None; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        QueueRuleData d = QueueRules.Data; StackPanel body = new() { Margin = new Thickness(24, 10, 24, 22) };
        void Row(string name, bool on, Action<bool> set, string about)
        {
            ToggleSwitch w = new() { Content = name, IsChecked = on }; w.Click += (_, _) => { set(w.IsChecked == true); QueueRules.Save(); };
            TextBlock t = CountersPage.Text(about, 12, dim: true); t.Margin = new Thickness(0, 2, 0, 14); body.Children.Add(w); body.Children.Add(t);
        }
        Row("Take turns", d.Turns, v => d.Turns = v, "Someone's second song waits until everyone else's first has played, so one viewer can't fill the queue. The song that's up next never changes." + (Guests.Home == Enums.RequestPlayerType.Spotify ? " Spotify's own queue can't be rearranged, so this only moves songs from other sources." : ""));
        Row("Any music link works", d.AnyLink, v => d.AnyLink = v, "Links from Apple Music, Deezer and others play as the same song on Spotify or YouTube Music, whichever you use. So do Spotify, YouTube and SoundCloud links when that source is off here.");
        ComboBox again = new() { Width = 220, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) }; AutomationProperties.SetName(again, "When a song can be requested again");
        foreach ((int h, string n) in new[] { (0, "Any time"), (1, "After 1 hour"), (3, "After 3 hours"), (12, "After 12 hours, a whole stream") }) { ComboBoxItem it = new() { Content = n, Tag = h, IsSelected = d.RepeatHours == h }; again.Items.Add(it); }
        again.SelectionChanged += (_, _) => { if (again.SelectedItem is ComboBoxItem { Tag: int h }) { d.RepeatHours = h; QueueRules.Save(); } };
        body.Children.Add(CountersPage.Text("A song that played can be requested again", 14)); body.Children.Add(again);
        TextBlock same = CountersPage.Text("A song that's playing or waiting can't be added twice, even when someone sends it from another source.", 12, dim: true); same.Margin = new Thickness(0, 12, 0, 0); body.Children.Add(same);
        HyperlinkButton guide = CountersPage.Guide("queue-rules"); guide.HorizontalAlignment = HorizontalAlignment.Left; guide.Margin = new Thickness(-8, 10, 0, 0); body.Children.Add(guide);
        Content = new StackPanel { Children = { new TitleBar { Title = Title, ShowMaximize = false, ShowMinimize = false }, body } }; ThemeHandler.ApplyTheme();
        Session.Set("rules.seen", "1");
    }
}
