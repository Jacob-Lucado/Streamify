using Streamify.Util.Core;
using Streamify.Util.General;
using Streamify.Views.WPFUI.Pages;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace Streamify.Views.WPFUI
{
    /// <summary>Voice commands in the streamer's own words: what to say, and what it does.</summary>
    internal sealed class OwnWindow : FluentWindow
    {
        private readonly StackPanel _list = new(), _textRow = new(); private readonly TextBlock _head = CountersPage.Text("", 15, bold: true), _bad = CountersPage.Text("", 12), _textName = CountersPage.Text("", 12, dim: true);
        private readonly TextBox _say = new() { PlaceholderText = "let's go, hype time", MaxLength = 120 }, _text = new() { MaxLength = 450, TextWrapping = TextWrapping.Wrap }; private readonly ComboBox _does = new() { HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 340 };
        private readonly Button _save = new() { Appearance = ControlAppearance.Primary }, _cancel = new() { Content = "Cancel", Margin = new Thickness(8, 0, 0, 0) }; private OwnCommand _edit;

        public OwnWindow()
        {
            Title = "My own commands"; Width = 540; Height = Math.Min(680, SystemParameters.WorkArea.Height - 40); MinWidth = 400; MinHeight = 400; ShowInTaskbar = false; ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.None; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            AutomationProperties.SetName(_say, "What you say"); AutomationProperties.SetName(_does, "What it does"); AutomationProperties.SetName(_text, "The text"); _bad.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush"); _bad.Margin = new Thickness(0, 10, 0, 0);
            void Item(string id, string name) => _does.Items.Add(new ComboBoxItem { Content = name, Tag = id });
            Item("", "Pick what it does"); Item(Voice.Chat, "Say something in chat"); Item(Voice.Pop, "Show me a note on my screen"); foreach (string d in Voice.Phrases().Where(p => p.As == null).Select(p => p.Does).Distinct()) Item(d, d);
            _does.SelectionChanged += (_, _) => Kind(); _save.Click += (_, _) => Save(); _cancel.Click += (_, _) => Fill(null);
            _textRow.Children.Add(_textName); _text.Margin = new Thickness(0, 4, 0, 0); _textRow.Children.Add(_text); _textRow.Margin = new Thickness(0, 12, 0, 0);
            static T Top<T>(T e, double t) where T : FrameworkElement { e.Margin = new Thickness(0, t, 0, 0); return e; }
            Border card = new() { Padding = new Thickness(18, 14, 18, 18), Margin = new Thickness(0, 12, 0, 0), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = new StackPanel { Children = { _head, Top(CountersPage.Text(Voice.Holds ? "When I hold the key and say" : $"When I say \"{Voice.Wake}\" and then", 12, dim: true), 10), Top(_say, 4), Top(CountersPage.Text("Put a comma between different ways to say it.", 12, dim: true), 4), Top(CountersPage.Text("Do this", 12, dim: true), 12), Top(_does, 4), _textRow, _bad, new WrapPanel { Margin = new Thickness(0, 14, 0, 0), Children = { _save, _cancel } } } } };
            card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush"); card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
            StackPanel s = new() { Margin = new Thickness(24, 6, 24, 24), Children = { CountersPage.Text("Your words, for anything Streamify can do. For several things at once, make an Action on the Actions page and pick it here.", 13, dim: true), card, _list } };
            DockPanel p = new(); TitleBar bar = new() { Title = Title, ShowMaximize = false, ShowMinimize = false }; DockPanel.SetDock(bar, Dock.Top); p.Children.Add(bar); p.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = s });
            Content = p; ThemeHandler.ApplyTheme(); PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape && !_does.IsDropDownOpen) Close(); }; Fill(null); Draw();
        }

        private string Does => (_does.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        private void Kind() { bool t = Does is Voice.Chat or Voice.Pop; _textRow.Visibility = t ? Visibility.Visible : Visibility.Collapsed; _textName.Text = Does == Voice.Chat ? "What it says in chat" : "What the note says"; }
        private void Fill(OwnCommand o)
        {
            _edit = o; _head.Text = o == null ? "New command" : "Change this command"; _save.Content = o == null ? "Add it" : "Save"; _cancel.Visibility = o == null ? Visibility.Collapsed : Visibility.Visible; _say.Text = o?.Say ?? ""; _text.Text = o?.Text ?? ""; _bad.Text = "";
            _does.SelectedItem = _does.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == (o?.Does ?? "")) ?? _does.Items[0]; Kind();
        }
        private void Save()
        {
            List<string> says = _say.Text.Split(',').Select(Voice.Plain).Where(x => x.Length > 1).ToList(); string first = says.FirstOrDefault() ?? "";
            string clash = CoHost.Current.Own.Where(o => o != _edit).SelectMany(o => o.Say.Split(',').Select(Voice.Plain)).FirstOrDefault(x => says.Contains(x, StringComparer.OrdinalIgnoreCase));
            _bad.Text = first.Length == 0 ? "Type what you want to say." : clash != null ? $"You already have a command for \"{clash}\"." : Does.Length == 0 ? "Pick what it does." : _textRow.Visibility == Visibility.Visible && string.IsNullOrWhiteSpace(_text.Text) ? "Type the text." : ""; if (_bad.Text.Length > 0) return;
            string old = _edit == null ? null : Voice.NameOf(_edit); OwnCommand c = _edit ?? new OwnCommand(); c.Say = string.Join(", ", says); c.Does = Does; c.Text = _text.Text.Trim(); if (_edit == null) CoHost.Current.Own.Add(c);
            if (old != null && old != Voice.NameOf(c)) Taught.Forget(old); // other words, so what it learned doesn't fit anymore
            CoHost.Save(); Fill(null); Draw();
        }
        private void Draw()
        {
            _list.Children.Clear(); if (CoHost.Current.Own.Count == 0) return; TextBlock h = CountersPage.Text("Yours", 15, bold: true); h.Margin = new Thickness(0, 18, 0, 4); _list.Children.Add(h); HashSet<string> can = Voice.Phrases().Select(p => p.Does).ToHashSet(), known = Taught.Ready.Select(k => k.Does).ToHashSet();
            foreach (OwnCommand o in CoHost.Current.Own.ToList())
            {
                string name = Voice.NameOf(o), what = o.Does == Voice.Chat ? $"Says \"{o.Text}\" in chat" : o.Does == Voice.Pop ? $"Shows \"{o.Text}\"" : can.Contains(name) ? o.Does : $"{o.Does} is gone, pick something else";
                DockPanel row = new() { Margin = new Thickness(0, 8, 0, 0) }; void Side(Button b, string label, Action go) { AutomationProperties.SetName(b, $"{label} {name}"); b.Click += (_, _) => go(); DockPanel.SetDock(b, Dock.Right); row.Children.Add(b); }
                Side(new Button { Icon = new SymbolIcon(SymbolRegular.Dismiss16), Appearance = ControlAppearance.Transparent, Padding = new Thickness(6), ToolTip = "Remove" }, "Remove", () => { CoHost.Current.Own.Remove(o); Taught.Forget(name); CoHost.Save(); if (_edit == o) Fill(null); Draw(); });
                Side(new Button { Icon = new SymbolIcon(SymbolRegular.Edit16), Appearance = ControlAppearance.Transparent, Padding = new Thickness(6), ToolTip = "Change" }, "Change", () => { Fill(o); (Content as DockPanel)?.Children.OfType<ScrollViewer>().First().ScrollToTop(); _say.Focus(); });
                Side(new Button { Content = known.Contains(name) ? "Teach again" : "Teach my voice", IsEnabled = can.Contains(name) }, "Teach", () => { new TeachWindow(name) { Owner = this }.ShowDialog(); Draw(); });
                TextBlock a = CountersPage.Text($"\"{Voice.Said(o.Say)}\"", 13, bold: true); row.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Children = { a, CountersPage.Text(what + (known.Contains(name) ? ". Knows your voice" : ""), 12, dim: true) } }); _list.Children.Add(row);
            }
        }
    }
}
