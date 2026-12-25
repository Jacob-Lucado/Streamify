using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;

namespace Streamify.Util.General
{
    /// <summary>For testing: uses every page like a person would. Presses each button, flips each switch, opens each list and types in each box, and writes down what breaks, freezes or never finishes loading.</summary>
    internal static class UseTour
    {
        [DllImport("user32.dll")] private static extern bool EnumWindows(Each f, IntPtr p);
        private delegate bool Each(IntPtr h, IntPtr p);
        [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, int m, IntPtr a, IntPtr b);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);

        private static string _log, _now = "start"; private static readonly HashSet<string> Said = new();
        private static void Say(string s) { if (Said.Add(s)) File.AppendAllText(_log, s + "\n"); }

        public static async Task Run(Window w, string dir, IEnumerable<(string name, Func<Task> open)> pages, string skip, Func<(Visual root, string where)> page, Action done)
        {
            Directory.CreateDirectory(dir); _log = Path.Combine(dir, "use.txt"); var no = new Regex(skip, RegexOptions.IgnoreCase);
            System.Windows.Application.Current.DispatcherUnhandledException += (_, e) => { e.Handled = true; Say($"BROKE {_now}: {e.Exception.GetType().Name} {e.Exception.Message.Split('\n')[0]} | {Where(e.Exception)}"); };
            TaskScheduler.UnobservedTaskException += (_, e) => { Say($"LOST near {_now}: {e.Exception.InnerException?.GetType().Name} {e.Exception.InnerException?.Message.Split('\n')[0]} | {Where(e.Exception.InnerException)}"); };
            // a second thread notices when the window stops answering
            var ui = w.Dispatcher; var last = Stopwatch.StartNew(); bool over = false;
            var beat = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(60) }; beat.Tick += (_, _) => { if (last.ElapsedMilliseconds > 900) Say($"FROZE {last.ElapsedMilliseconds} ms: {_now}"); last.Restart(); }; beat.Start();
            _ = Task.Run(async () => { while (!over) { await Task.Delay(700); CloseBoxes(); if (last.ElapsedMilliseconds > 45000) { Say($"STUCK for good: {_now}"); Environment.Exit(3); } } });
            w.WindowState = WindowState.Normal; w.Left = w.Top = 0; w.Width = 1100; w.Height = 720;
            string from = Environment.GetEnvironmentVariable("USE_FROM"); if (!string.IsNullOrEmpty(from)) pages = pages.SkipWhile(p => p.name != from);
            foreach (var (name, open) in pages)
            {
                _now = name; try { await open(); } catch (Exception e) { Say($"BROKE opening {name}: {e.Message}"); continue; }
                await Task.Delay(8000); string here = page().where; Stuck(w, name); Snap(w, Path.Combine(dir, name + ".jpg"));
                int pressed = 0; var tried = new HashSet<string>(); var clock = Stopwatch.StartNew();
                for (int round = 0; round < 90 && clock.Elapsed.TotalSeconds < 75; round++)
                {
                    var next = (page().root is { } r0 ? Things(r0) : new()).Select(c => (c, id: Name(c))).FirstOrDefault(x => !tried.Contains(x.id)); if (next.c == null) break;
                    tried.Add(next.id); _now = $"{name} > {next.id}"; if (no.IsMatch(next.id)) continue;
                    File.AppendAllText(Path.Combine(dir, "pressed.txt"), _now + "\n");
                    try { Use(next.c); pressed++; } catch (ElementNotEnabledException) { Say($"BLOCKED: {_now}"); } catch (Exception e) { Say($"BROKE {_now}: {e.GetType().Name} {e.Message.Split('\n')[0]} | {Where(e)}"); }
                    await Task.Delay(260); await Others(w, dir, name); Lists(w);
                    if (!w.IsVisible) { Say($"HID the window: {_now}"); w.Show(); }
                    if (page().where != here) { try { await open(); await Task.Delay(700); here = page().where; } catch { } }
                }
                await Task.Delay(400); Stuck(w, name + " after"); Snap(w, Path.Combine(dir, name + "-after.jpg")); File.AppendAllText(_log, $"{name}: used {pressed}\n");
            }
            GC.Collect(); GC.WaitForPendingFinalizers(); await Task.Delay(500); over = true; File.AppendAllText(_log, "done\n"); done();
        }

        private static string Where(Exception e) => string.Join(" < ", (e?.StackTrace ?? "").Split('\n').Where(l => !l.Contains("System.") && !l.Contains("MS.")).Select(l => l.Trim()).Take(3));

        private static void Use(UIElement c)
        {
            switch (c)
            {
                case ComboBox b: b.Focus(); b.IsDropDownOpen = true; b.UpdateLayout(); int at = b.SelectedIndex; b.IsDropDownOpen = false; if (b.Items.Count > 1) { b.SelectedIndex = (at + 1) % b.Items.Count; b.SelectedIndex = at; } break;
                case TextBox t when !t.IsReadOnly: string was = t.Text; t.Focus(); t.Text = "zz <b>&%{}\"' 😀 -1"; t.Text = ""; t.Text = was; break;
                case Slider s: double v = s.Value; s.Value = s.Minimum; s.Value = s.Maximum; s.Value = v; break;
                case ButtonBase b:
                    var p = UIElementAutomationPeer.CreatePeerForElement(b);
                    if (b is ToggleButton && p?.GetPattern(PatternInterface.Toggle) is IToggleProvider g) { b.Dispatcher.BeginInvoke(() => { try { g.Toggle(); } catch { } }); if (b is CheckBox || b.GetType().Name.Contains("Switch")) b.Dispatcher.BeginInvoke(() => { try { g.Toggle(); } catch { } }, DispatcherPriority.Background); }
                    else if (p?.GetPattern(PatternInterface.Invoke) is IInvokeProvider i) i.Invoke();
                    else if (p?.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider s) s.Select();
                    else b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, b));
                    break;
            }
        }

        private static string Text(DependencyObject o) { if (o is TextBlock t) return t.Text; var s = ""; for (int i = 0, n = VisualTreeHelper.GetChildrenCount(o); i < n && s.Length < 60; i++) s += " " + Text(VisualTreeHelper.GetChild(o, i)); return s; }
        private static string Name(UIElement e) { string s = Regex.Replace(Text(e), @"\s+", " ").Trim(); if (s.Length == 0 || e is TextBox) s = AutomationProperties.GetName(e) is { Length: > 0 } a ? a : (e as FrameworkElement)?.ToolTip as string ?? (e as FrameworkElement)?.Name ?? ""; return $"{e.GetType().Name} \"{(s.Length > 50 ? s[..50] : s)}\""; }

        private static List<UIElement> Things(Visual root)
        {
            var found = new List<UIElement>();
            void Go(DependencyObject o)
            {
                if (o is UIElement { IsVisible: false }) return;
                if (o is ButtonBase and not RepeatButton or ComboBox or TextBox or Slider) { var e = (UIElement)o; if (e.IsEnabled) found.Add(e); if (o is not ButtonBase) return; }
                for (int i = 0, n = VisualTreeHelper.GetChildrenCount(o); i < n; i++) Go(VisualTreeHelper.GetChild(o, i));
            }
            Go(root); return found;
        }

        private static void Stuck(Window w, string page)
        {
            void Go(DependencyObject o)
            {
                if (o is UIElement { IsVisible: false }) return;
                if (o is TextBlock t && t.Text is { Length: > 2 and < 160 } s)
                {
                    if (Regex.IsMatch(s, @"^(Loading|Checking|Looking|Reading|Getting|Finding|Connecting|Fetching|One moment|Working|Counting|Scanning)\b.*(…|\.\.\.)$")) Say($"STILL WAITING {page}: \"{s}\"");
                    if (Regex.IsMatch(s, @"\b(NaN|null|undefined|System\.\w+|Infinity|∞)\b|\{[0-9]\}|Exception|HttpRequest|No such host|actively refused|SSL connection|StatusCode|127\.0\.0\.1:9\b") || s.Contains("System.Windows")) Say($"RAW TEXT {page}: \"{s}\"");
                }
                for (int i = 0, n = VisualTreeHelper.GetChildrenCount(o); i < n; i++) Go(VisualTreeHelper.GetChild(o, i));
            }
            Go(w);
        }

        // Windows, menus and pop-ups a press opened: on the screen, not empty, then closed again.
        private static async Task Others(Window main, string dir, string page)
        {
            foreach (Window x in System.Windows.Application.Current.Windows.Cast<Window>().Where(x => x != main && x.IsVisible && x.ActualWidth > 60 && x.Opacity > .1 && x.Owner is null or not null).ToList())
            {
                if (x == main || !x.IsVisible || x.Left < -9000 || x.GetType().Namespace?.StartsWith("Microsoft") == true) continue;
                await Task.Delay(700); if (!x.IsVisible) continue; string kind = x.GetType().Name;
                Rect a = WindowFit.Area(x); if (x.ActualHeight > a.Height + 14 || x.ActualWidth > a.Width + 14 || x.Top < a.Top - 14 || x.Left < a.Left - 14 || x.Top + x.ActualHeight > a.Bottom + 14 || x.Left + x.ActualWidth > a.Right + 14) Say($"OFF THE SCREEN {_now}: {kind} {x.Left:0},{x.Top:0} {x.ActualWidth:0}x{x.ActualHeight:0}");
                Stuck(x, $"{_now} > {kind}"); if (Said.Add("win " + kind + x.Title)) Snap(x, Path.Combine(dir, $"{page}-win-{kind}-{Said.Count}.jpg"));
                try { x.Close(); } catch (Exception e) { Say($"BROKE closing {kind}: {e.Message}"); }
                await Task.Delay(120); if (x.IsVisible && kind is not ("OverlayWindow" or "HudWindow")) Say($"WON'T CLOSE {_now}: {kind}");
            }
        }
        private static void Lists(Window w) { foreach (var e in Things(w)) if (e is FrameworkElement { ContextMenu.IsOpen: true } f) { f.ContextMenu.IsOpen = false; } }

        // Windows' own message and file boxes hold everything up until someone answers
        private static void CloseBoxes()
        {
            int me = Environment.ProcessId;
            EnumWindows((h, _) => { GetWindowThreadProcessId(h, out int pid); if (pid != me || !IsWindowVisible(h)) return true; var c = new StringBuilder(64); GetClassName(h, c, 64); if (c.ToString() != "#32770") return true; var t = new StringBuilder(120); GetWindowText(h, t, 120); Say($"box \"{t}\": {_now}"); PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero); PostMessage(h, 0x111, new IntPtr(2), IntPtr.Zero); PostMessage(h, 0x111, new IntPtr(7), IntPtr.Zero); return true; }, IntPtr.Zero);
        }

        private static void Snap(Window w, string file)
        {
            try { w.UpdateLayout(); var root = (FrameworkElement)VisualTreeHelper.GetChild(w, 0); var pic = new RenderTargetBitmap(Math.Max(1, (int)root.ActualWidth), Math.Max(1, (int)root.ActualHeight), 96, 96, PixelFormats.Pbgra32); pic.Render(root); var enc = new JpegBitmapEncoder { QualityLevel = 80 }; enc.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(pic, PixelFormats.Bgr24, null, 0))); using var f = File.Create(file); enc.Save(f); } catch { }
        }
    }
}
