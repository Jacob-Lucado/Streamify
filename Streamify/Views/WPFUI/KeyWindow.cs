using Streamify.Util.Core.Actions;
using Streamify.Util.General;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Streamify.Views.WPFUI
{
    /// <summary>Asks for one keyboard shortcut. Reading the keys is shared with the shortcuts window.</summary>
    internal sealed class KeyWindow : FluentWindow
    {
        public string Combo { get; private set; }

        /// <summary>The new shortcut, "" to have none, or null when it was cancelled.</summary>
        public static string Ask(string what)
        {
            KeyWindow w = new(what) { Owner = Application.Current.MainWindow };
            return w.ShowDialog() == true ? w.Combo : null;
        }

        private KeyWindow(string what)
        {
            Title = "Shortcut"; Width = 400; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.None; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            TextBlock note = new() { Text = $"Press the keys for \"{what}\". Backspace for none, Esc to leave it as it is.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24, 14, 24, 28), FontSize = 14 };
            note.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
            Content = new StackPanel { Children = { new TitleBar { Title = "Shortcut", ShowMaximize = false, ShowMinimize = false }, note } };
            ThemeHandler.ApplyTheme(); Snug(this, false);
            PreviewKeyDown += (_, e) =>
            {
                e.Handled = true;
                if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None) { DialogResult = false; return; }
                (string combo, string why) = Read(e);
                if (why != null) note.Text = why;
                if (combo == null) return;
                Combo = combo; DialogResult = true;
            };
        }

        /// <summary>Fits a small window to what's in it once it's on screen, and lets Esc close it. Measured before that, it comes out too tall.</summary>
        public static void Snug(Window w, bool escape = true)
        {
            w.ContentRendered += (_, _) => { w.SizeToContent = SizeToContent.Manual; w.SizeToContent = SizeToContent.Height; };
            if (escape) w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); };
        }

        /// <summary>What was pressed: a combo, "" for clearing it, or null with a reason (or nothing yet, while only Ctrl is down).</summary>
        public static (string Combo, string Why) Read(KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return (null, null);
            ModifierKeys m = Keyboard.Modifiers;
            if (m == ModifierKeys.None && key is Key.Back or Key.Delete) return ("", null);
            bool alone = key is >= Key.F1 and <= Key.F24 or >= Key.NumPad0 and <= Key.NumPad9 or Key.Pause or Key.Scroll;
            if (!alone && (m & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0) return (null, "Add Ctrl or Alt, so it doesn't fire while you type. F1 to F24 and the number pad work on their own.");
            string name = key is >= Key.D0 and <= Key.D9 ? ((int)(key - Key.D0)).ToString() : key.ToString();
            return (Hotkeys.Normalize(string.Join("+", new[] { (ModifierKeys.Control, "Ctrl"), (ModifierKeys.Alt, "Alt"), (ModifierKeys.Shift, "Shift"), (ModifierKeys.Windows, "Win") }.Where(x => m.HasFlag(x.Item1)).Select(x => x.Item2).Append(name))), null);
        }

        /// <summary>"Ctrl+Alt+SPACE" as "Ctrl + Alt + Space".</summary>
        public static string Nice(string combo) => string.Join(" + ", (combo ?? "").Split('+').Select(p => p.StartsWith("NUMPAD") ? "Num " + p[6..] : p.Length > 1 && p == p.ToUpperInvariant() && !p.StartsWith('F') ? p[..1] + p[1..].ToLowerInvariant() : p));
    }
}
