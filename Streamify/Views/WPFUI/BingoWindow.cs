using Streamify.Util.Core;
using Streamify.Views.WPFUI.Pages;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace Streamify.Views.WPFUI;

/// <summary>The things that can end up on a bingo board.</summary>
internal sealed class BingoWindow : FluentWindow
{
    private readonly StackPanel _rows = new();
    private readonly List<Square> _all = Bingo.Data.Squares.Select(s => new Square { Text = s.Text, When = s.When }).ToList();

    public BingoWindow()
    {
        Title = "Bingo squares"; Width = 620; Height = 640; MinWidth = 520; MinHeight = 360; ShowInTaskbar = false; ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.None; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Button add = new() { Content = "Add a square", Icon = new SymbolIcon(SymbolRegular.Add24) }, save = new() { Content = "Save", Appearance = ControlAppearance.Primary, MinWidth = 90 }, no = new() { Content = "Cancel", MinWidth = 90, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) }, fresh = new() { Content = "Back to the starter set", Appearance = ControlAppearance.Transparent, Margin = new Thickness(8, 0, 0, 0) };
        ScrollViewer list = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _rows, Padding = new Thickness(0, 0, 12, 0) };
        add.Click += (_, _) => { Square s = new(); _all.Add(s); TextBox box = Row(s); list.ScrollToEnd(); box.Focus(); };
        fresh.Click += (_, _) => { _all.Clear(); _all.AddRange(Bingo.Starter()); Draw(); };
        save.Click += (_, _) => { Bingo.Data.Squares = _all.Where(s => s.Text.Trim().Length > 0).ToList(); Bingo.Save(); Crowd.Tell(); Close(); };
        DockPanel foot = new() { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false }; StackPanel right = new() { Orientation = Orientation.Horizontal, Children = { save, no } }; DockPanel.SetDock(right, Dock.Right); foot.Children.Add(right); foot.Children.Add(add); foot.Children.Add(fresh);
        System.Windows.Controls.TextBlock text = CountersPage.Text("Things that could happen on your stream. Each board picks some of these at random, so more squares means fewer repeats. Changes count from the next board.", 13, dim: true); text.Margin = new Thickness(0, 0, 0, 12);
        DockPanel body = new() { Margin = new Thickness(24, 6, 24, 20) }; DockPanel.SetDock(text, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom); body.Children.Add(text); body.Children.Add(foot); body.Children.Add(list);
        DockPanel all = new(); TitleBar bar = new() { Title = Title, ShowMaximize = false, ShowMinimize = false }; DockPanel.SetDock(bar, Dock.Top); all.Children.Add(bar); all.Children.Add(body); Content = all; Draw(); Util.General.ThemeHandler.ApplyTheme();
    }

    private void Draw() { _rows.Children.Clear(); foreach (Square s in _all) Row(s); }
    private TextBox Row(Square s)
    {
        DockPanel d = new() { Margin = new Thickness(0, 0, 0, 6) };
        TextBox text = new() { Text = s.Text, MaxLength = 40, PlaceholderText = "Like: opens the wrong door", ClearButtonEnabled = false }; AutomationProperties.SetName(text, "Square"); text.TextChanged += (_, _) => s.Text = text.Text;
        ComboBox when = new() { Width = 190, Margin = new Thickness(8, 0, 0, 0) }; AutomationProperties.SetName(when, "What ticks it");
        foreach ((string id, string name) in Bingo.Whens.Concat(Counters.Data.Counters.Select(c => ("counter:" + c.Name, $"{c.Name} goes up")))) when.Items.Add(new ComboBoxItem { Content = name, Tag = id, IsSelected = id.Equals(s.When ?? "", System.StringComparison.OrdinalIgnoreCase) });
        if (when.SelectedIndex < 0) when.SelectedIndex = 0; when.SelectionChanged += (_, _) => s.When = (when.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        Button gone = new() { Icon = new SymbolIcon(SymbolRegular.Dismiss16), Appearance = ControlAppearance.Transparent, Padding = new Thickness(7), Margin = new Thickness(4, 0, 0, 0), ToolTip = "Remove" }; AutomationProperties.SetName(gone, "Remove this square"); gone.Click += (_, _) => { _all.Remove(s); _rows.Children.Remove(d); };
        DockPanel.SetDock(gone, Dock.Right); DockPanel.SetDock(when, Dock.Right); d.Children.Add(gone); d.Children.Add(when); d.Children.Add(text); _rows.Children.Add(d); return text;
    }
}
