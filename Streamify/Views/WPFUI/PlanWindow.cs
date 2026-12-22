using Streamify.Util.Core;
using Streamify.Util.Core.Actions;
using Streamify.Views.WPFUI.Pages;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace Streamify.Views.WPFUI;

/// <summary>The parts of the stream, in order, and what each one changes.</summary>
internal sealed class PlanWindow : FluentWindow
{
    private readonly StackPanel _rows = new(); private readonly List<Part> _all = Plan.Data.Parts.Select(p => new Part { Name = p.Name, List = p.List, Scene = p.Scene, Minutes = p.Minutes, Auto = p.Auto, Requests = p.Requests, Say = p.Say }).ToList(); private string[] _scenes = [];

    public PlanWindow()
    {
        Title = "Stream plan"; Width = 660; Height = Math.Min(720, SystemParameters.WorkArea.Height - 40); MinWidth = 560; MinHeight = 380; ShowInTaskbar = false; ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.None; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Button add = new() { Content = "Add a part", Icon = new SymbolIcon(SymbolRegular.Add24) }, save = new() { Content = "Save", Appearance = ControlAppearance.Primary, MinWidth = 90 }, no = new() { Content = "Cancel", MinWidth = 90, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        ScrollViewer list = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _rows, Padding = new Thickness(0, 0, 12, 0) };
        add.Click += (_, _) => { _all.Add(new Part { Name = $"Part {_all.Count + 1}" }); Draw(); list.ScrollToEnd(); };
        save.Click += (_, _) => { string now = Plan.Now?.Name; Plan.Data.Parts = _all.Where(p => p.Name.Trim().Length > 0).ToList(); Plan.Data.At = now == null ? -1 : Plan.Data.Parts.FindIndex(p => p.Name == now); Plan.Save(); Close(); };
        System.Windows.Controls.TextBlock text = CountersPage.Text("What happens when a part starts. Leave anything empty that shouldn't change. The music comes from your favorites lists.", 13, dim: true); text.Margin = new Thickness(0, 0, 0, 12);
        DockPanel foot = new() { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false }; StackPanel right = new() { Orientation = Orientation.Horizontal, Children = { save, no } }; DockPanel.SetDock(right, Dock.Right); foot.Children.Add(right); foot.Children.Add(add);
        DockPanel body = new() { Margin = new Thickness(24, 6, 24, 20) }; DockPanel.SetDock(text, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom); body.Children.Add(text); body.Children.Add(foot); body.Children.Add(list);
        TitleBar bar = new() { Title = Title, ShowMaximize = false, ShowMinimize = false }; DockPanel.SetDock(bar, Dock.Top); Content = new DockPanel { Children = { bar, body } }; Draw(); Util.General.ThemeHandler.ApplyTheme();
        Loaded += async (_, _) => { if (Obs.Connected) try { _scenes = await Obs.Scenes(); Draw(); } catch { } };
    }

    private void Draw()
    {
        _rows.Children.Clear();
        for (int i = 0; i < _all.Count; i++)
        {
            Part p = _all[i]; int at = i;
            TextBox name = new() { Text = p.Name, Width = 250, MaxLength = 40, ClearButtonEnabled = false, FontWeight = FontWeights.SemiBold }; AutomationProperties.SetName(name, $"Name of part {i + 1}"); name.TextChanged += (_, _) => p.Name = name.Text;
            Button Icon(SymbolRegular s, string t, Action go, bool can) { Button b = new() { Icon = new SymbolIcon(s), Appearance = ControlAppearance.Transparent, Padding = new Thickness(7), ToolTip = t, IsEnabled = can }; AutomationProperties.SetName(b, $"{t}: {p.Name}"); b.Click += (_, _) => { go(); Draw(); }; DockPanel.SetDock(b, Dock.Right); return b; }
            DockPanel top = new() { LastChildFill = false, Children = { Icon(SymbolRegular.Dismiss16, "Remove", () => _all.RemoveAt(at), true), Icon(SymbolRegular.ArrowDown16, "Move down", () => { _all.RemoveAt(at); _all.Insert(at + 1, p); }, at < _all.Count - 1), Icon(SymbolRegular.ArrowUp16, "Move up", () => { _all.RemoveAt(at); _all.Insert(at - 1, p); }, at > 0), name } };
            FrameworkElement scene; if (_scenes.Length > 0) scene = Pick("OBS scene", [("", "Don't change"), .. _scenes.Select(s => (s, s)), .. p.Scene.Length > 0 && !_scenes.Contains(p.Scene) ? new[] { (p.Scene, p.Scene) } : []], p.Scene, v => p.Scene = v); else { TextBox t = new() { Text = p.Scene, Width = 180, PlaceholderText = "Scene name", ClearButtonEnabled = false }; AutomationProperties.SetName(t, "OBS scene"); t.TextChanged += (_, _) => p.Scene = t.Text.Trim(); scene = t; }
            TextBox say = new() { Text = p.Say, Width = 372, MaxLength = 300, PlaceholderText = "Like: Back in five, grab a drink!", ClearButtonEnabled = false }; AutomationProperties.SetName(say, "Say in chat"); say.TextChanged += (_, _) => p.Say = say.Text;
            CheckBox auto = new() { Content = "Then go on by itself", IsChecked = p.Auto, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4), IsEnabled = p.Minutes > 0 }; auto.Click += (_, _) => p.Auto = auto.IsChecked == true;
            ComboBox time = Pick("Timer", [("0", "No timer"), ("2", "2 minutes"), ("3", "3 minutes"), ("5", "5 minutes"), ("10", "10 minutes"), ("15", "15 minutes"), ("30", "30 minutes"), ("60", "1 hour"), .. new[] { 0, 2, 3, 5, 10, 15, 30, 60 }.Contains(p.Minutes) ? [] : new[] { (p.Minutes.ToString(), $"{p.Minutes} minutes") }], p.Minutes.ToString(), v => { p.Minutes = int.Parse(v); auto.IsEnabled = p.Minutes > 0; });
            WrapPanel what = new() { Children = { Named("Music", Pick("Music", [("", "Don't change"), .. Favorites.Lists.Select(l => (l, l)), .. p.List.Length > 0 && !Favorites.Lists.Contains(p.List) ? new[] { (p.List, p.List) } : []], p.List, v => p.List = v)), Named("OBS scene", scene), Named("Song requests", Pick("Song requests", [("", "Don't change"), ("open", "Open them"), ("close", "Close them")], p.Requests, v => p.Requests = v)), Named("Timer", time), auto, Named("Say in chat", say) } };
            Border b = new() { Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(16, 12, 12, 14), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = new StackPanel { Children = { top, what } } }; b.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush"); b.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush"); _rows.Children.Add(b);
        }
    }
    private static StackPanel Named(string label, FrameworkElement e) { e.Margin = new Thickness(0, 4, 0, 0); return new StackPanel { Margin = new Thickness(0, 10, 12, 0), Children = { CountersPage.Text(label, 12, dim: true), e } }; }
    private static ComboBox Pick(string name, (string Id, string Text)[] opts, string now, Action<string> set) { ComboBox c = new() { Width = 180 }; AutomationProperties.SetName(c, name); foreach ((string id, string text) in opts) c.Items.Add(new ComboBoxItem { Content = text, Tag = id, IsSelected = id == now }); if (c.SelectedIndex < 0) c.SelectedIndex = 0; c.SelectionChanged += (_, _) => set((c.SelectedItem as ComboBoxItem)?.Tag as string ?? ""); return c; }
}
