using Streamify.Util.Core;
using Streamify.Util.Core.Actions;
using Streamify.Views.WPFUI.Pages;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Streamify.Views.WPFUI;

/// <summary>Makes or changes one "while this is on, play from that list".</summary>
internal sealed class RuleWindow : FluentWindow
{
    private sealed record Pick(string Match, string Name) { public override string ToString() => Name; }

    /// <param name="radio">Picks one of the streamer's stations instead of a list of favorites.</param>
    public RuleWindow(MusicRule r, bool isNew, bool radio = false)
    {
        Title = radio ? "A station for a game or scene" : "Music for a game or scene"; Width = 470; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner; ExtendsContentIntoTitleBar = true;
        WindowBackdropType = WindowBackdropType.None; ShowInTaskbar = false;
        StackPanel s = new() { Margin = new Thickness(24, 8, 24, 22) };
        ComboBox kind = new() { ItemsSource = new[] { "A game or program is open", "An OBS scene is live" }, SelectedIndex = r.Kind == "scene" ? 1 : 0, HorizontalAlignment = HorizontalAlignment.Stretch }; AutomationProperties.SetName(kind, "When");
        ComboBox found = new() { HorizontalAlignment = HorizontalAlignment.Stretch }; AutomationProperties.SetName(found, "Pick one");
        Wpf.Ui.Controls.TextBox match = new() { Text = r.Match, MaxLength = 200 }, name = new() { Text = r.Name, MaxLength = 60 }; AutomationProperties.SetName(name, "What to call it");
        List<string> lists = radio ? RadioPlayer.Data.Mine.Select(x => x.Name).ToList() : Favorites.Lists; string had = radio ? RadioPlayer.Data.Mine.FirstOrDefault(x => x.Url == r.List)?.Name ?? "" : r.List; ComboBox list = new() { ItemsSource = lists, SelectedItem = lists.FirstOrDefault(x => x.Equals(had, StringComparison.OrdinalIgnoreCase)) ?? lists.FirstOrDefault(), HorizontalAlignment = HorizontalAlignment.Stretch }; AutomationProperties.SetName(list, radio ? "Play" : "Play from");
        ToggleSwitch now = new() { Content = "Change the song right away", IsChecked = r.Now, ToolTip = "Otherwise the song that's on gets to finish. Song requests are never skipped.", Margin = new Thickness(0, 16, 0, 0) };
        TextBlock pickLabel = Label(""), matchLabel = Label(""), note = CountersPage.Text("", 12, dim: true); note.Margin = new Thickness(0, 10, 0, 0); StackPanel nameBox = new() { Children = { Label("What to call it"), name } };

        if (radio) now.Visibility = Visibility.Collapsed;

        async Task Fill()
        {
            bool scene = kind.SelectedIndex == 1; pickLabel.Text = scene ? "Your scenes" : "Open right now"; matchLabel.Text = scene ? "Scene name" : "Program"; match.PlaceholderText = scene ? "Starting soon" : "eldenring.exe"; AutomationProperties.SetName(match, matchLabel.Text); nameBox.Visibility = scene ? Visibility.Collapsed : Visibility.Visible;
            List<Pick> all;
            if (scene) { string[] names = []; try { if (Obs.Connected) names = await Obs.Scenes(); } catch { } all = names.Select(n => new Pick(n, n)).ToList(); }
            else all = await Task.Run(() =>
            {
                List<Pick> l = [];
                foreach (Process p in Process.GetProcesses()) using (p) try { if (p.MainWindowHandle != IntPtr.Zero && p.MainWindowTitle.Length > 0 && p.Id != Environment.ProcessId) l.Add(new Pick(p.ProcessName, p.MainWindowTitle)); } catch { }
                return l.GroupBy(x => x.Match).Select(g => g.First()).OrderBy(x => x.Name).ToList();
            });
            if (scene != (kind.SelectedIndex == 1)) return;
            found.ItemsSource = all; found.IsEnabled = all.Count > 0;
            if (!scene && BoosterLink.Program.Length > 0 && match.Text.Length == 0) { match.Text = BoosterLink.Program; name.Text = BoosterLink.Game; } // the game they're in, says Booster
            note.Text = scene ? Obs.Connected ? "" : "Connect OBS on the Actions page so Streamify can see your scenes." : "Start the game first and it shows up in the list.";
        }
        kind.SelectionChanged += (_, _) => { match.Text = ""; name.Text = ""; _ = Fill(); };
        found.SelectionChanged += (_, _) => { if (found.SelectedItem is Pick p) { match.Text = p.Match; name.Text = p.Name.Length > 40 ? p.Match : p.Name; } };
        Loaded += (_, _) => _ = Fill();

        Button save = new() { Content = "Save", Appearance = ControlAppearance.Primary, MinWidth = 90, IsDefault = true }, no = new() { Content = "Cancel", MinWidth = 90, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        save.Click += (_, _) =>
        {
            bool scene = kind.SelectedIndex == 1; string m = scene ? match.Text.Trim() : Follow.Program(match.Text);
            if (m.Length == 0) { note.Text = scene ? "Type the scene's name first." : "Pick a game from the list, or type its program's name."; match.Focus(); return; }
            r.Kind = scene ? "scene" : "game"; r.Match = m; r.Name = !scene && name.Text.Trim().Length > 0 ? name.Text.Trim() : m; r.List = list.SelectedItem as string ?? ""; if (radio) r.List = RadioPlayer.Data.Mine.FirstOrDefault(x => x.Name == r.List)?.Url ?? ""; r.Now = now.IsChecked == true;
            if (isNew) (radio ? RadioPlayer.Data.Rules : CoHost.Current.Rules).Add(r);
            if (radio) RadioPlayer.Save(); else CoHost.Save(); Follow.Again(); DialogResult = true;
        };
        foreach (UIElement e in new UIElement[] { Label("While"), kind, pickLabel, found, matchLabel, match, nameBox, Label(radio ? "Play" : "Play from"), list, now, note, new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0), Children = { save, no } } }) s.Children.Add(e);
        Content = new StackPanel { Children = { new TitleBar { Title = Title, ShowMaximize = false, ShowMinimize = false }, s } }; Util.General.ThemeHandler.ApplyTheme();
    }
    private static TextBlock Label(string t) { TextBlock l = CountersPage.Text(t, 12, dim: true); l.Margin = new Thickness(0, 12, 0, 4); return l; }
}
