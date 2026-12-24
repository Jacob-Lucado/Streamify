using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Theme = Streamify.Util.General.AppTheme;

namespace Streamify.Views.WPFUI.Looks
{
    /// <summary>A line or two of text that gets smaller until it fits its space, instead of being cut off.</summary>
    public sealed class FitText : FrameworkElement
    {
        private string _text = ""; private Brush _ink = Brushes.White; private bool _strike;
        public double Most = 72, Least = 22, Leading = 1; public int Lines = 2; public FontFamily Family = new("Segoe UI"); public FontWeight Weight = FontWeights.Bold; public TextAlignment Align = TextAlignment.Left;
        public string Text { get => _text; set { value ??= ""; if (_text == value) return; _text = value; InvalidateMeasure(); InvalidateVisual(); } }
        public Brush Ink { get => _ink; set { _ink = value; InvalidateVisual(); } }
        public bool Strike { get => _strike; set { _strike = value; InvalidateVisual(); } }

        private FormattedText Make(double size, double w, bool trim)
        {
            FormattedText t = new(_text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(Family, FontStyles.Normal, Weight, FontStretches.Normal), size, _ink, VisualTreeHelper.GetDpi(this).PixelsPerDip) { MaxTextWidth = Math.Max(1, w), TextAlignment = Align, LineHeight = size * Leading * Math.Max(1, Family.LineSpacing * 0.86) };
            if (trim) { t.MaxLineCount = Lines; t.Trimming = TextTrimming.CharacterEllipsis; } if (_strike) t.SetTextDecorations(TextDecorations.Strikethrough); return t;
        }

        private FormattedText Best(Size room)
        {
            double w = double.IsInfinity(room.Width) ? 4000 : room.Width, h = double.IsInfinity(room.Height) ? 100000 : room.Height;
            for (double s = Most; s > Least; s = Math.Max(Least, s * 0.94)) { FormattedText t = Make(s, w, false); if (t.MinWidth <= w && t.Height <= t.LineHeight * Lines + 1 && t.Height <= h) return t; }
            FormattedText last = Make(Least, w, true); if (last.Height > h) last.MaxTextHeight = Math.Max(1, h); return last;
        }

        protected override Size MeasureOverride(Size room) { if (_text.Length == 0) return new Size(0, 0); FormattedText t = Best(room); double w = Align == TextAlignment.Left ? t.WidthIncludingTrailingWhitespace : double.IsInfinity(room.Width) ? t.Width : room.Width; return new Size(Math.Min(w, room.Width), Math.Min(t.Height, room.Height)); }
        protected override void OnRender(DrawingContext dc) { if (_text.Length > 0 && RenderSize.Width > 2) dc.DrawText(Best(new Size(Math.Max(RenderSize.Width, 2) + 0.5, RenderSize.Height + 1)), new Point(0, 0)); }
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        private sealed class Peer(FitText t) : FrameworkElementAutomationPeer(t) { protected override string GetNameCore() => ((FitText)Owner).Text; protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text; }
    }

    /// <summary>Lines of text under each other, centered in their space. When there isn't room for all of them, the least important ones stay away.</summary>
    internal sealed class Words : Panel
    {
        private readonly double _gap; private readonly int[] _first; private readonly HashSet<UIElement> _in = [];
        /// <summary>First is which line matters most, then the next one.</summary>
        public Words(double gap, int[] first, params UIElement[] lines) { _gap = gap; _first = first; foreach (UIElement e in lines) Children.Add(e); }
        protected override Size MeasureOverride(Size room)
        {
            double h = 0, w = 0; _in.Clear();
            foreach (int i in _first)
            {
                UIElement e = Children[i]; e.Measure(new Size(room.Width, double.PositiveInfinity)); double left = room.Height - h - (_in.Count > 0 ? _gap : 0), need = e.DesiredSize.Height; if (need < 1) continue;
                if (need > left + 0.5) { if (i != _first[0]) continue; e.Measure(new Size(room.Width, Math.Max(0, left))); need = e.DesiredSize.Height; if (need > left + 0.5 || need < 14) break; }
                h += need + (_in.Count > 0 ? _gap : 0); w = Math.Max(w, e.DesiredSize.Width); _in.Add(e);
            }
            return new Size(double.IsInfinity(room.Width) ? w : Math.Min(w, room.Width), h);
        }
        protected override Size ArrangeOverride(Size size)
        {
            double y = Math.Max(0, (size.Height - DesiredSize.Height) / 2);
            foreach (UIElement e in Children) { bool on = _in.Contains(e); e.Opacity = on ? 1 : 0; e.Arrange(on ? new Rect(0, y, size.Width, e.DesiredSize.Height) : new Rect(0, 0, 0, 0)); if (on) y += e.DesiredSize.Height + _gap; }
            return size;
        }
    }

    internal static class HomeColors
    {
        /// <summary>The classic look's colors for a layout: light or dark, with the streamer's own accent.</summary>
        public static Paint OfClassic()
        {
            bool dark = !(Util.Configuration.Settings.Theme ?? "").Contains("Light", StringComparison.OrdinalIgnoreCase); string accent = Util.Configuration.Settings.AccentColor;
            return Paint.Of(new Theme { Bg = dark ? "#0F1724" : "#E4EAF3", Panel = dark ? "#1B2A40" : "#FFFFFF", Text = dark ? "#E6EDF6" : "#142136", Accent = string.IsNullOrWhiteSpace(accent) ? dark ? SiteTheme.DefaultAccentDark : SiteTheme.DefaultAccentLight : accent }, null);
        }
    }

    /// <summary>The pieces the Home layouts are made of. They're painted with the layout's own colors, so several themes can be on screen at once.</summary>
    internal static class LookKit
    {
        public const string Art = "pack://application:,,,/Streamify;component/Resources/Themes/";
        public static readonly string[] Faces = ["nib", "moss", "bolt", "quill", "shroom", "slime", "cube", "snowman"];

        public static SolidColorBrush B(Color c, double a = 1) { SolidColorBrush b = new(Color.FromArgb((byte)Math.Round(255 * a), c.R, c.G, c.B)); b.Freeze(); return b; }
        public static T At<T>(T e, int row = 0, int col = 0, int rows = 1, int cols = 1) where T : UIElement { Grid.SetRow(e, row); Grid.SetColumn(e, col); if (rows > 1) Grid.SetRowSpan(e, rows); if (cols > 1) Grid.SetColumnSpan(e, cols); return e; }
        public static T M<T>(T e, double l, double t = 0, double r = 0, double b = 0) where T : FrameworkElement { e.Margin = new Thickness(l, t, r, b); return e; }
        public static Grid Rows(params object[] sizes) { Grid g = new(); foreach (object s in sizes) g.RowDefinitions.Add(new RowDefinition { Height = Len(s) }); return g; }
        public static Grid Cols(params object[] sizes) { Grid g = new(); foreach (object s in sizes) g.ColumnDefinitions.Add(new ColumnDefinition { Width = Len(s) }); return g; }
        private static GridLength Len(object s) => s is string t ? t == "auto" ? GridLength.Auto : new GridLength(t == "*" ? 1 : double.Parse(t.TrimEnd('*'), CultureInfo.InvariantCulture), GridUnitType.Star) : new GridLength(Convert.ToDouble(s, CultureInfo.InvariantCulture));
        public static T Put<T>(this T p, params UIElement[] kids) where T : Panel { foreach (UIElement k in kids) p.Children.Add(k); return p; }

        public static TextBlock Text(FontFamily f, Color ink, double size, bool bold = false, bool wrap = false) => new() { FontFamily = f, Foreground = B(ink), FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
        public static void Say(TextBlock t, string s) { s ??= ""; if (t.Text != s) t.Text = s; }

        // a plain button template: the colors come from the button, so nothing of the app's own button look gets in
        private static readonly Dictionary<double, ControlTemplate> Shapes = [];
        private static ControlTemplate Shape(double radius)
        {
            if (Shapes.TryGetValue(radius, out ControlTemplate t)) return t;
            FrameworkElementFactory box = new(typeof(Border), "box"), inside = new(typeof(ContentPresenter)); box.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius)); box.SetValue(Border.SnapsToDevicePixelsProperty, true);
            box.SetBinding(Border.BackgroundProperty, Own(nameof(Control.Background))); box.SetBinding(Border.BorderBrushProperty, Own(nameof(Control.BorderBrush))); box.SetBinding(Border.BorderThicknessProperty, Own(nameof(Control.BorderThickness))); box.SetBinding(Border.PaddingProperty, Own(nameof(Control.Padding)));
            inside.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center); inside.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center); box.AppendChild(inside);
            t = new ControlTemplate(typeof(Button)) { VisualTree = box };
            void On(DependencyProperty p, double o) { Trigger g = new() { Property = p, Value = true }; g.Setters.Add(new Setter(UIElement.OpacityProperty, o, "box")); t.Triggers.Add(g); }
            On(UIElement.IsMouseOverProperty, 0.86); On(System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, 0.68); t.Seal(); return Shapes[radius] = t;
        }
        private static System.Windows.Data.Binding Own(string p) => new(p) { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) };

        private static Style Ring(Color c, double radius)
        {
            FrameworkElementFactory r = new(typeof(System.Windows.Shapes.Rectangle)); r.SetValue(System.Windows.Shapes.Shape.StrokeProperty, B(c)); r.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 3.0); r.SetValue(FrameworkElement.MarginProperty, new Thickness(-5)); r.SetValue(System.Windows.Shapes.Rectangle.RadiusXProperty, radius + 5); r.SetValue(System.Windows.Shapes.Rectangle.RadiusYProperty, radius + 5);
            Style s = new(); s.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate { VisualTree = r })); return s;
        }

        public static Button Press(object content, Color back, Color ink, Action click, double height = 44, double radius = 22, double pad = 18, double size = 16, Color? line = null, bool empty = false, FontFamily font = null, string say = null)
        {
            Button b = new() { Style = new Style(typeof(Button)), Template = Shape(radius), Height = height, MinWidth = height, Padding = new Thickness(pad, 0, pad, 1), Cursor = System.Windows.Input.Cursors.Hand, Background = empty ? Brushes.Transparent : B(back), BorderBrush = B(line ?? ink), BorderThickness = new Thickness(empty || line != null ? 2 : 0), Foreground = B(ink), FocusVisualStyle = Ring(ink, radius) };
            b.Content = content is string s ? new TextBlock { Text = s, FontFamily = font ?? new FontFamily("Segoe UI"), FontSize = size, FontWeight = FontWeights.Bold, Foreground = B(ink), TextTrimming = TextTrimming.CharacterEllipsis } : content;
            AutomationProperties.SetName(b, say ?? content as string ?? ""); if (say != null) b.ToolTip = say; if (click != null) b.Click += (_, _) => click(); return b;
        }
        public static void Say(Button b, string s) { if (b.Content is TextBlock t && t.Text != s) { t.Text = s; AutomationProperties.SetName(b, s); } }

        /// <summary>Makes a row smaller when it's wider than its space.</summary>
        public static Viewbox Snug(UIElement e) => new() { Child = e, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left };

        public static System.Windows.Shapes.Path Icon(string data, Color c, double size) => new() { Data = Geometry.Parse(data), Fill = B(c), Stretch = Stretch.Uniform, Width = size, Height = size };
        public const string Pause = "M5,4 H10 V20 H5 Z M14,4 H19 V20 H14 Z", Play = "M6,3.4 L20,12 L6,20.6 Z", Skip = "M4,4 L14,12 L4,20 Z M15.5,4 H19 V20 H15.5 Z";

        private static readonly Dictionary<string, ImageSource> Pics = [];
        /// <summary>A picture by address, or null when there isn't one. The ones that come with the app are kept.</summary>
        public static ImageSource Pic(string url, int width)
        {
            if (string.IsNullOrWhiteSpace(url)) return null; bool ours = url.StartsWith("pack:", StringComparison.Ordinal); string key = width + url; if (ours && Pics.TryGetValue(key, out ImageSource had)) return had;
            try { BitmapImage p = new(); p.BeginInit(); p.UriSource = new Uri(url); p.DecodePixelWidth = width; p.CacheOption = BitmapCacheOption.OnLoad; p.EndInit(); if (ours) { p.Freeze(); Pics[key] = p; } return p; } catch { return null; }
        }
        public static ImageSource Stage(string id, int width) => AppThemes.Stages.Any(s => s.Id == id) ? Pic($"{Art}stage-{id}.jpg", width) : (id?.Length > 0 ? Pic(id, width) : null) ?? Pic(Art + "stage-woods.jpg", width);

        /// <summary>The same viewer always gets the same character.</summary>
        public static string Face(string who, IEnumerable<string> taken = null) { uint h = 2166136261; foreach (char c in who ?? "") h = (h ^ char.ToLowerInvariant(c)) * 16777619; int at = (int)(h % (uint)Faces.Length); if (taken != null) for (int i = 0; i < Faces.Length && taken.Contains(Faces[at]); i++) at = (at + 1) % Faces.Length; return Faces[at]; }

        /// <summary>A picture in a box with round corners. Set shows another one.</summary>
        public sealed class Pane : Border
        {
            private readonly ImageBrush _b = new() { Stretch = Stretch.UniformToFill }; private string _url = "-"; private readonly int _w;
            public Pane(Color back, double radius, int width) { _w = width; CornerRadius = new CornerRadius(radius); Background = B(back); RenderOptions.SetBitmapScalingMode(_b, BitmapScalingMode.HighQuality); Child = new Border { CornerRadius = new CornerRadius(radius), Background = _b }; }
            public void Set(string url) { if (_url == url) return; _url = url; _b.ImageSource = Pic(url, _w); }
        }
    }
}
