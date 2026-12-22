using Streamify.Util.Core;
using Streamify.Util.General;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;

namespace Streamify.Views.WPFUI
{
    /// <summary>Set the keys for play, skip, volume, the mini player and song requests.</summary>
    public partial class ShortcutsWindow
    {
        private readonly Dictionary<string, TextBox> _boxes = [];

        public ShortcutsWindow()
        {
            InitializeComponent();
            ThemeHandler.ApplyTheme();
            foreach (Shortcuts.Shortcut s in Shortcuts.All)
            {
                Grid row = new() { Margin = new Thickness(0, 0, 0, 8) };
                row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
                TextBlock name = new() { Text = s.Name, VerticalAlignment = VerticalAlignment.Center }; name.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
                TextBox box = new() { IsReadOnly = true, IsReadOnlyCaretVisible = false, TextAlignment = TextAlignment.Center, Cursor = Cursors.Hand };
                System.Windows.Automation.AutomationProperties.SetName(box, s.Name);
                box.PreviewKeyDown += (_, e) => Capture(s, e);
                box.GotKeyboardFocus += (_, _) => TxtNote.Text = $"Press the keys for \"{s.Name}\".";
                Grid.SetColumn(box, 1); row.Children.Add(name); row.Children.Add(box); Rows.Children.Add(row); _boxes[s.Id] = box;
            }
            Paint();
        }

        public static void Open()
        {
            ShortcutsWindow w = new() { Owner = Application.Current.MainWindow };
            w.ShowDialog();
        }

        private void Paint() { foreach ((string id, TextBox box) in _boxes) box.Text = Shortcuts.Keys.TryGetValue(id, out string c) && c.Length > 0 ? Nice(c) : "Not set"; }

        private static string Nice(string combo) => string.Join(" + ", combo.Split('+').Select(p => p.Length > 1 && p == p.ToUpperInvariant() && !p.StartsWith('F') ? p[..1] + p[1..].ToLowerInvariant() : p));

        private void Capture(Shortcuts.Shortcut s, KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.Tab or Key.Escape && Keyboard.Modifiers == ModifierKeys.None) return;
            e.Handled = true;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
            ModifierKeys m = Keyboard.Modifiers;
            if (m == ModifierKeys.None && key is Key.Back or Key.Delete) { Shortcuts.Set(s.Id, ""); TxtNote.Text = $"\"{s.Name}\" has no shortcut now."; Paint(); return; }
            bool alone = key is >= Key.F1 and <= Key.F24 or Key.Pause or Key.Scroll;
            if (!alone && (m & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0) { TxtNote.Text = "Add Ctrl or Alt, so it doesn't fire while you type. F1 to F24 work on their own."; return; }
            string name = key is >= Key.D0 and <= Key.D9 ? ((int)(key - Key.D0)).ToString() : key.ToString();
            string combo = string.Join("+", new[] { (ModifierKeys.Control, "Ctrl"), (ModifierKeys.Alt, "Alt"), (ModifierKeys.Shift, "Shift"), (ModifierKeys.Windows, "Win") }.Where(x => m.HasFlag(x.Item1)).Select(x => x.Item2).Append(name));
            combo = Util.Core.Actions.Hotkeys.Normalize(combo);
            foreach (Shortcuts.Shortcut other in Shortcuts.All.Where(o => o.Id != s.Id && Shortcuts.Keys.TryGetValue(o.Id, out string c) && c == combo)) Shortcuts.Set(other.Id, ""); // one job per combo
            Shortcuts.Set(s.Id, combo);
            TxtNote.Text = Util.Core.Actions.Hotkeys.IsActive(combo) ? $"\"{s.Name}\" is on {Nice(combo)}." : $"Another program is already using {Nice(combo)}. Pick a different one.";
            Paint();
        }

        private void Suggested_Click(object sender, RoutedEventArgs e)
        {
            foreach (Shortcuts.Shortcut s in Shortcuts.All) Shortcuts.Set(s.Id, s.Suggested);
            List<string> taken = Shortcuts.Combos.Where(c => !Util.Core.Actions.Hotkeys.IsActive(c)).Select(Nice).ToList();
            TxtNote.Text = taken.Count == 0 ? "All set. Try one." : $"Another program is already using {string.Join(", ", taken)}.";
            Paint();
        }

        private void Clear_Click(object sender, RoutedEventArgs e) { foreach (Shortcuts.Shortcut s in Shortcuts.All) Shortcuts.Set(s.Id, ""); TxtNote.Text = "All cleared."; Paint(); }
        private void Done_Click(object sender, RoutedEventArgs e) => Close();
    }
}
