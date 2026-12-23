using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Point = System.Windows.Point;

namespace Streamify.Util.General
{
    /// <summary>Keeps windows on a screen that's there: no bigger than it, not past its edge, and never on a monitor that was unplugged.</summary>
    internal static class WindowFit
    {
        /// <summary>The usable part of the screen a window is on (or nearest to), in the window's own units.</summary>
        public static Rect Area(Window w)
        {
            IntPtr h = new WindowInteropHelper(w).Handle; if (h == IntPtr.Zero) return SystemParameters.WorkArea;
            var px = System.Windows.Forms.Screen.FromHandle(h).WorkingArea; DpiScale dpi = VisualTreeHelper.GetDpi(w);
            return new Rect(px.Left / dpi.DpiScaleX, px.Top / dpi.DpiScaleY, px.Width / dpi.DpiScaleX, px.Height / dpi.DpiScaleY);
        }

        public static void Keep(Window w)
        {
            if (w.WindowState != WindowState.Normal || w.Left < -10000) return; // parked out of sight on purpose
            Rect a = Area(w);
            if (w.MinWidth > a.Width) w.MinWidth = a.Width;
            if (w.MinHeight > a.Height) w.MinHeight = a.Height;
            // a window that grows with what's in it scrolls once the screen is full, so its buttons can still be reached
            if (w.SizeToContent != SizeToContent.Manual && w.ActualHeight > a.Height && w.Content is StackPanel { Children.Count: 2 } p && p.Children[1] is FrameworkElement body and not ScrollViewer)
            {
                double zoom = (p.LayoutTransform as ScaleTransform)?.ScaleY ?? 1; p.Children.Remove(body);
                p.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = Math.Max(120, a.Height / zoom - p.Children[0].RenderSize.Height - 12) }); w.UpdateLayout();
            }
            if (w.SizeToContent is SizeToContent.Manual or SizeToContent.Height && w.ActualWidth > a.Width) w.Width = a.Width;
            if (w.SizeToContent is SizeToContent.Manual or SizeToContent.Width && w.ActualHeight > a.Height) w.Height = a.Height;
            double wide = Math.Min(w.ActualWidth, a.Width), high = Math.Min(w.ActualHeight, a.Height);
            double x = Math.Clamp(w.Left, a.Left, Math.Max(a.Left, a.Right - wide)), y = Math.Clamp(w.Top, a.Top, Math.Max(a.Top, a.Bottom - high));
            // the invisible border around a window may hang over the edge a little, so only real trouble moves it
            if (double.IsNaN(w.Left) || Math.Abs(x - w.Left) > 12) w.Left = x;
            if (double.IsNaN(w.Top) || Math.Abs(y - w.Top) > 12) w.Top = y;
        }

        /// <summary>Where a window is and how big, as text. Empty when it can't be told.</summary>
        public static string Spot(Window w, double scale = 1)
        {
            Rect r = w.WindowState == WindowState.Normal ? new Rect(w.Left, w.Top, Math.Max(1, w.ActualWidth), Math.Max(1, w.ActualHeight)) : w.RestoreBounds;
            if (r.IsEmpty || !double.IsFinite(r.X + r.Y + r.Width + r.Height) || r.X < -10000 || r.Width < 100 || r.Height < 100) return "";
            return string.Join("|", Array.ConvertAll(new[] { r.X, r.Y, r.Width / scale, r.Height / scale }, v => Math.Round(v).ToString(CultureInfo.InvariantCulture)));
        }

        /// <summary>Puts a window back where <see cref="Spot"/> found it. Before it's shown.</summary>
        public static bool Put(Window w, string spot, double scale = 1)
        {
            string[] p = (spot ?? "").Split('|'); if (p.Length < 4) return false;
            double[] v = new double[4]; for (int i = 0; i < 4; i++) if (!double.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || !double.IsFinite(v[i])) return false;
            if (v[2] < 100 || v[3] < 100 || v[0] < -10000) return false;
            w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = v[0]; w.Top = v[1]; w.Width = Math.Max(w.MinWidth, v[2] * scale); w.Height = Math.Max(w.MinHeight, v[3] * scale);
            return true;
        }
    }
}
