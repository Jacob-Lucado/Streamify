using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Point = System.Windows.Point;

namespace Streamify.Util.General
{
    /// <summary>For testing: opens every page at several window sizes, keeps a picture of each and lists text and buttons that get cut off.</summary>
    internal static class SizeTour
    {
        public static async Task Run(Window w, string dir, IEnumerable<(string name, Func<Task> open)> pages, (int w, int h)[] sizes, Action done)
        {
            Directory.CreateDirectory(dir); string log = Path.Combine(dir, "log.txt");
            // Windows won't make a window bigger than the screen unless the window says it may be
            HwndSource.FromHwnd(new WindowInteropHelper(w).Handle)?.AddHook((IntPtr h, int m, IntPtr a, IntPtr l, ref bool ok) => { if (m == 0x24) { System.Runtime.InteropServices.Marshal.WriteInt32(l, 32, 6000); System.Runtime.InteropServices.Marshal.WriteInt32(l, 36, 6000); } return IntPtr.Zero; });
            w.WindowState = WindowState.Normal; w.MinWidth = w.MinHeight = 0;
            foreach (var (name, open) in pages)
            {
                try { await open(); } catch (Exception e) { File.AppendAllText(log, $"{name}: PROBLEM {e.Message}\n"); continue; }
                await Task.Delay(1200);
                foreach (var (sw, sh) in sizes)
                {
                    try
                    {
                        w.Left = w.Top = 0; w.Width = sw; w.Height = sh; await Task.Delay(450); w.UpdateLayout();
                        var root = (FrameworkElement)VisualTreeHelper.GetChild(w, 0);
                        if (name is "Studio" or "SoundCloud") await Task.Delay(sw == sizes[0].w ? 9000 : 1500); // a browser needs a moment
                        var pic = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32); pic.Render(root);
                        var enc = new JpegBitmapEncoder { QualityLevel = 82 }; enc.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(pic, PixelFormats.Bgr24, null, 0)));
                        using (var f = File.Create(Path.Combine(dir, $"{name}-{sw}x{sh}.jpg"))) enc.Save(f);
                        if (name is "Studio" or "SoundCloud") Screen(Path.Combine(dir, $"{name}-{sw}x{sh}-screen.png"));
                        var found = new HashSet<string>(); Look(root, root, new Rect(0, 0, root.ActualWidth, root.ActualHeight), found);
                        File.AppendAllText(log, $"{name} {sw}x{sh} ({root.ActualWidth:0}x{root.ActualHeight:0}): {(found.Count == 0 ? "ok" : "")}\n"); foreach (string s in found) File.AppendAllText(log, "    " + s + "\n");
                    }
                    catch (Exception e) { File.AppendAllText(log, $"{name} {sw}x{sh}: PROBLEM {e.Message}\n"); }
                }
            }
            File.AppendAllText(log, "done\n"); done();
        }

        private static void Screen(string file)
        {
            var b = System.Windows.Forms.Screen.PrimaryScreen.Bounds; using var shot = new System.Drawing.Bitmap(b.Width, b.Height);
            using (var g = System.Drawing.Graphics.FromImage(shot)) g.CopyFromScreen(0, 0, 0, 0, shot.Size); shot.Save(file);
        }

        /// <summary>Opens every other window the app has, at its own size and at its smallest.</summary>
        public static async Task Windows(Window main, string dir, string tag)
        {
            string log = Path.Combine(dir, "windows.txt"); Directory.CreateDirectory(dir);
            foreach (Type t in typeof(SizeTour).Assembly.GetTypes())
            {
                if (!typeof(Window).IsAssignableFrom(t) || t.IsAbstract || t == main.GetType() || t.Name is "GuestWindow" or "LoginWindow") continue;
                Window w = null; File.WriteAllText(Path.Combine(dir, "now.txt"), tag + " " + t.Name);
                try
                {
                    var c = t.GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic); Array.Sort(c, (a, b) => a.GetParameters().Length - b.GetParameters().Length);
                    w = (Window)c[0].Invoke(Array.ConvertAll(c[0].GetParameters(), a => a.HasDefaultValue ? a.DefaultValue : a.ParameterType == typeof(string) ? "An example of the text that goes here" : a.ParameterType.IsInstanceOfType(main) ? main : a.ParameterType.IsValueType ? Activator.CreateInstance(a.ParameterType) : a.ParameterType.GetConstructor(Type.EmptyTypes) is { } made ? made.Invoke(null) : null));
                    w.Show(); await Task.Delay(1300); Rect area = WindowFit.Area(w);
                    foreach (bool small in new[] { false, true })
                    {
                        if (small) { if (w.ResizeMode is ResizeMode.NoResize || w.SizeToContent != SizeToContent.Manual || w.MinWidth < 100) break; w.Width = w.MinWidth; w.Height = Math.Max(w.MinHeight, 200); await Task.Delay(400); }
                        w.UpdateLayout(); var root = (FrameworkElement)VisualTreeHelper.GetChild(w, 0); string name = $"{tag}-{t.Name}{(small ? "-smallest" : "")}";
                        var pic = new RenderTargetBitmap(Math.Max(1, (int)root.ActualWidth), Math.Max(1, (int)root.ActualHeight), 96, 96, PixelFormats.Pbgra32); pic.Render(root);
                        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(pic)); using (var f = File.Create(Path.Combine(dir, name + ".png"))) enc.Save(f);
                        var found = new HashSet<string>(); Look(root, root, new Rect(0, 0, root.ActualWidth, root.ActualHeight), found);
                        if (w.ActualHeight > area.Height + 14 || w.ActualWidth > area.Width + 14) found.Add($"BIGGER THAN THE SCREEN: {w.ActualWidth:0}x{w.ActualHeight:0} on {area.Width:0}x{area.Height:0}");
                        else if (w.Left > -10000 && (w.Top < area.Top - 14 || w.Left < area.Left - 14 || w.Top + w.ActualHeight > area.Bottom + 14 || w.Left + w.ActualWidth > area.Right + 14)) found.Add($"OFF THE SCREEN: at {w.Left:0},{w.Top:0}");
                        File.AppendAllText(log, $"{name} {root.ActualWidth:0}x{root.ActualHeight:0}: {(found.Count == 0 ? "ok" : "")}\n"); foreach (string s in found) File.AppendAllText(log, "    " + s + "\n");
                    }
                }
                catch (Exception e) { File.AppendAllText(log, $"{tag}-{t.Name}: couldn't open, {(e.InnerException ?? e).Message.Split('\n')[0]}\n"); }
                try { w?.Close(); } catch { }
                await Task.Delay(200);
            }
        }

        // walks down the page with the part that can be seen, and notes what sticks out of it
        private static void Look(Visual v, Visual root, Rect seen, HashSet<string> found)
        {
            if (v is UIElement { IsVisible: false } || v is UIElement { Opacity: < 0.05 }) return;
            if (v is FrameworkElement e)
            {
                GeneralTransform t; try { t = e.TransformToAncestor(root); } catch { return; }
                Rect all = t.TransformBounds(new Rect(e.RenderSize)); Geometry own = LayoutInformation.GetLayoutClip(e);
                if (own != null) seen.Intersect(t.TransformBounds(own.Bounds)); else if (e.ClipToBounds) seen.Intersect(all);
                if (seen.IsEmpty) seen = new Rect(all.X, all.Y, 0, 0);
                if (e is ScrollContentPresenter s) seen = new Rect(s.CanHorizontallyScroll ? -1e5 : seen.X, s.CanVerticallyScroll ? -1e5 : seen.Y, s.CanHorizontallyScroll ? 2e5 : seen.Width, s.CanVerticallyScroll ? 2e5 : seen.Height);
                string what = e is TextBlock { TextTrimming: TextTrimming.None } b && !string.IsNullOrWhiteSpace(b.Text) ? "text \"" + b.Text + "\"" : e is ButtonBase or System.Windows.Controls.ComboBox or System.Windows.Controls.TextBox or Slider ? e.GetType().Name + " " + ((e as ContentControl)?.Content as string ?? e.Name) : null;
                if (what != null && all.Width > 1 && all.Height > 1 && e is not RepeatButton)
                {
                    double left = Math.Max(0, seen.Left - all.Left), right = Math.Max(0, all.Right - seen.Right), up = Math.Max(0, seen.Top - all.Top), down = Math.Max(0, all.Bottom - seen.Bottom);
                    if (left + right > 3 || up + down > 4) found.Add($"cut {(left + right > 3 ? $"{left + right:0} of {all.Width:0} wide" : "")} {(up + down > 4 ? $"{up + down:0} of {all.Height:0} tall" : "")}: {what.Replace('\n', ' ')[..Math.Min(110, what.Length)]}");
                }
            }
            for (int i = 0, n = VisualTreeHelper.GetChildrenCount(v); i < n; i++) if (VisualTreeHelper.GetChild(v, i) is Visual c) Look(c, root, seen, found);
        }
    }
}
