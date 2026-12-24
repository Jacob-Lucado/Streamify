using Streamify.UserControls;
using Streamify.Util.General;
using Streamify.Views.WPFUI.Looks;
using Streamify.Views.WPFUI.Pages;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBox = Wpf.Ui.Controls.TextBox;
using TextBlock = System.Windows.Controls.TextBlock;
using Theme = Streamify.Util.General.AppTheme;

namespace Streamify.Views.WPFUI
{
    /// <summary>Makes a theme: three colors, the letters, a Home layout and a stage, with a picture of it that follows along.</summary>
    public sealed class ThemeMakerWindow : FluentWindow
    {
        private readonly Theme _t; private readonly TextBox _name = new() { MaxLength = 30, PlaceholderText = "Name" }, _hex = new() { MaxLength = 7, Width = 110 }; private readonly AccentColorWheel _wheel = new(); private readonly Border _look = new() { CornerRadius = new CornerRadius(10) }; private readonly TextBlock _note = CountersPage.Text("", 12, dim: true);
        private readonly List<(string Id, Button B, Border Dot)> _picks = []; private string _pick = "bg"; private bool _setting; private readonly System.Windows.Threading.DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(120) };

        public ThemeMakerWindow() : this(null) { }
        public ThemeMakerWindow(Theme old)
        {
            _t = old?.Copy() ?? AppThemes.New(); if (_t.Panel.Length == 0) _t.Panel = ThemeHandler.ToHex(AppThemes.PanelFor(Hue.Parse(_t.Bg, Colors.Black)));
            Title = old == null ? "Make a theme" : "Change this theme"; Width = Math.Min(980, SystemParameters.WorkArea.Width - 40); Height = Math.Min(660, SystemParameters.WorkArea.Height - 40); MinWidth = 400; MinHeight = 380; ShowInTaskbar = false; ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.None; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            _name.Text = _t.Name; AutomationProperties.SetName(_name, "Theme name"); AutomationProperties.SetName(_hex, "Color code"); static T Top<T>(T e, double t) where T : FrameworkElement { e.Margin = new Thickness(0, t, 0, 0); return e; }

            WrapPanel picks = new(); foreach ((string id, string name) in new[] { ("bg", "Background"), ("panel", "Cards"), ("accent", "Accent") })
            {
                Border dot = new() { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray, Margin = new Thickness(0, 0, 8, 0) }; Button b = new() { Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center } } }, Margin = new Thickness(0, 0, 6, 6) };
                AutomationProperties.SetName(b, $"Pick the color for {name}"); b.Click += (_, _) => { _pick = id; Fill(); }; _picks.Add((id, b, dot)); picks.Children.Add(b);
            }
            _wheel.HorizontalAlignment = HorizontalAlignment.Left; _wheel.ColorChanged += (_, c) => { if (!_setting) Put(ThemeHandler.ToHex(c), false); }; _hex.LostFocus += (_, _) => Typed(); _hex.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; Typed(); } };

            ComboBox Choose(string say, IEnumerable<(string Id, string Name)> from, Func<string> get, Action<string> set)
            {
                ComboBox c = new() { HorizontalAlignment = HorizontalAlignment.Stretch }; AutomationProperties.SetName(c, say); foreach ((string id, string name) in from) c.Items.Add(new ComboBoxItem { Content = name, Tag = id });
                c.SelectedItem = c.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == get()) ?? c.Items[^1]; c.SelectionChanged += (_, _) => { if ((c.SelectedItem as ComboBoxItem)?.Tag is string v) { set(v); Again(); } }; return c;
            }
            ComboBox home = Choose("Home layout", AppThemes.Layouts.Select(l => (l.Id, l.Name)), () => _t.Layout, v => _t.Layout = v), font = Choose("Letters", AppThemes.Fonts, () => _t.Font, v => _t.Font = v), big = Choose("Title letters", AppThemes.BigFonts, () => _t.Big, v => _t.Big = v), stage = Choose("Stage", AppThemes.Stages.Append(("own", "My own picture")), () => _t.Stage, v => { if (v == "own") Picture(); else _t.Stage = v; });
            CheckBox cover = new() { Content = "Take the colors from each song's cover", IsChecked = _t.Cover }; cover.Click += (_, _) => _t.Cover = cover.IsChecked == true;

            StackPanel left = new() { Width = 300, Margin = new Thickness(0, 0, 24, 12), Children = { Label("Name", 0), _name, Label("Colors"), picks, Top(_wheel, 4), Top(_hex, 8), Top(CountersPage.Text("Text picks itself, so it can always be read.", 12, dim: true), 6) } };
            StackPanel right = new() { Width = 300, Margin = new Thickness(0, 0, 24, 12), Children = { Label("Home layout", 0), home, Label("Letters"), font, Label("Title letters"), big, Label("Stage, for Front row and Lyrics wall"), stage, _note, Top(cover, 14) } };
            Border look = new() { Child = _look, Width = 560, Height = 331, HorizontalAlignment = HorizontalAlignment.Left, Clip = new RectangleGeometry(new Rect(0, 0, 560, 331), 10, 10) }; Viewbox shrink = new() { Child = look, VerticalAlignment = VerticalAlignment.Top };
            Button save = new() { Content = "Save and use it", Appearance = ControlAppearance.Primary, IsDefault = false }, cancel = new() { Content = "Cancel", IsCancel = true, Margin = new Thickness(8, 0, 0, 0) }; save.Click += (_, _) => { _t.Name = _name.Text; AppThemes.Keep(_t); DialogResult = true; };
            StackPanel foot = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(24, 10, 24, 18), Children = { save, cancel } }; TitleBar bar = new() { Title = Title, ShowMaximize = false, ShowMinimize = false }; DockPanel all = new(); DockPanel.SetDock(bar, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom); all.Children.Add(bar); all.Children.Add(foot);
            StackPanel form = new() { Width = 324, Margin = new Thickness(24, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Children = { left, right } }; ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = form }; all.Children.Add(shrink); all.Children.Add(scroll);
            // the picture stays in view: beside the choices, or above them in a narrow window
            void Place() { bool wide = ActualWidth >= 760; DockPanel.SetDock(shrink, wide ? Dock.Right : Dock.Top); shrink.Width = wide ? Math.Min(880, ActualWidth - 410) : double.NaN; shrink.Height = wide ? double.NaN : Math.Clamp(ActualHeight * 0.3, 90, 220); shrink.HorizontalAlignment = wide ? HorizontalAlignment.Right : HorizontalAlignment.Left; shrink.Margin = wide ? new Thickness(12, 8, 24, 0) : new Thickness(24, 4, 24, 8); }
            SizeChanged += (_, _) => Place();
            Content = all; ThemeHandler.ApplyTheme(); _soon.Tick += (_, _) => { _soon.Stop(); Draw(); }; Closed += (_, _) => _soon.Stop(); Fill(); Draw();
        }

        private static TextBlock Label(string s, double top = 14) { TextBlock t = CountersPage.Text(s, 13, bold: true); t.Margin = new Thickness(0, top, 0, 6); return t; }
        private string Now => _pick == "bg" ? _t.Bg : _pick == "panel" ? _t.Panel : _t.Accent;
        private void Again() { _soon.Stop(); _soon.Start(); }
        private void Typed() { string v = _hex.Text.Trim(); if (v.Length > 0 && v[0] != '#') v = "#" + v; if (v.Length == 7 && ThemeHandler.TryParseHex(v, out _)) Put(v.ToUpperInvariant(), true); else _hex.Text = Now; }
        private void Put(string hex, bool wheel)
        {
            if (_pick == "bg") { bool own = _t.Panel != ThemeHandler.ToHex(AppThemes.PanelFor(Hue.Parse(_t.Bg, Colors.Black))); _t.Bg = hex; if (!own) _t.Panel = ThemeHandler.ToHex(AppThemes.PanelFor(Hue.Parse(hex, Colors.Black))); } else if (_pick == "panel") _t.Panel = hex; else _t.Accent = hex;
            _t.Text = _t.Soft = ""; if (wheel) Fill(); else { _hex.Text = hex; Dots(); } Again();
        }
        private void Fill() { _setting = true; _hex.Text = Now; _wheel.SetColor(Hue.Parse(Now, Colors.Gray)); _setting = false; Dots(); }
        private void Dots() { foreach (var p in _picks) { p.Dot.Background = LookKit.B(Hue.Parse(p.Id == "bg" ? _t.Bg : p.Id == "panel" ? _t.Panel : _t.Accent, Colors.Gray)); p.B.Appearance = p.Id == _pick ? ControlAppearance.Info : ControlAppearance.Secondary; } }
        private void Draw() { HomeLook l = HomeLook.Make(_t.Layout, _t, Paint.Of(_t, null), true); l.Show(LookData.Demo()); _look.Child = new Viewbox { Stretch = Stretch.Fill, Child = l }; _note.Text = _t.Stage.Length > 0 && AppThemes.Stages.All(s => s.Id != _t.Stage) ? Path.GetFileName(_t.Stage) : ""; }

        // copied next to the app's other files, so the theme keeps working when the original moves
        private void Picture()
        {
            Microsoft.Win32.OpenFileDialog f = new() { Title = "Pick a picture", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.webp;*.bmp" }; if (f.ShowDialog(this) != true) return;
            try { string dir = Path.Combine(AppPaths.GetDataDirectory(), "themes"); Directory.CreateDirectory(dir); string to = Path.Combine(dir, _t.Id + "-" + Guid.NewGuid().ToString("N")[..6] + Path.GetExtension(f.FileName)); File.Copy(f.FileName, to, true); if (LookKit.Pic(to, 64) == null) { File.Delete(to); _note.Text = "Streamify can't open that picture."; return; } _t.Stage = to; }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't copy the stage picture: {ex.Message}"); _note.Text = "Streamify couldn't copy that picture."; }
        }
    }
}
