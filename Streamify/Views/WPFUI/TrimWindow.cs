using NAudio.Wave;
using Streamify.Util.Core;
using Streamify.Util.General;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Streamify.Views.WPFUI
{
    /// <summary>Picks the part of a sound a pad plays. The file itself isn't changed, so it can always be set back.</summary>
    internal sealed class TrimWindow : FluentWindow
    {
        private readonly SoundPad _pad;
        private readonly string _path;
        private readonly Wave _wave = new() { Height = 110 };
        private readonly Slider _from = new() { IsMoveToPointEnabled = true }, _to = new() { IsMoveToPointEnabled = true };
        private readonly TextBlock _note = new() { Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
        private double _length;

        public TrimWindow(SoundPad pad)
        {
            _pad = pad; _path = Path.Combine(Soundboard.Folder, pad.File);
            Title = "Trim"; Width = 560; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.None; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            _note.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            Button Make(string text, Action go, bool main = false) { Button b = new() { Content = text, Margin = new Thickness(8, 0, 0, 0), Appearance = main ? ControlAppearance.Primary : ControlAppearance.Secondary }; b.Click += (_, _) => go(); return b; }
            StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            buttons.Children.Add(Make("Whole sound", () => { _from.Value = 0; _to.Value = _length; }));
            buttons.Children.Add(Make("Listen", () => { if (Soundboard.IsPlaying(Soundboard.Preview)) Soundboard.Stop(Soundboard.Preview); else _ = Soundboard.PlayFile(Soundboard.Preview, pad.Name, _path, pad.Volume, _from.Value, _to.Value); }));
            buttons.Children.Add(Make("Save", Store, true));
            UIElement Line(string name, Slider s)
            {
                TextBlock t = new() { Text = name, Width = 60, VerticalAlignment = VerticalAlignment.Center }; t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
                AutomationProperties.SetName(s, name); DockPanel d = new() { Margin = new Thickness(0, 8, 0, 0) }; DockPanel.SetDock(t, Dock.Left); d.Children.Add(t); d.Children.Add(s); return d;
            }
            StackPanel body = new() { Margin = new Thickness(24, 12, 24, 24), Children = { _wave, Line("Start", _from), Line("End", _to), _note, buttons } };
            Content = new StackPanel { Children = { new TitleBar { Title = $"Trim {pad.Name}", ShowMaximize = false, ShowMinimize = false }, body } };
            ThemeHandler.ApplyTheme(); KeyWindow.Snug(this);
            _from.ValueChanged += (_, _) => { if (_from.Value > _to.Value - 0.05) _from.Value = Math.Max(0, _to.Value - 0.05); Show(); };
            _to.ValueChanged += (_, _) => { if (_to.Value < _from.Value + 0.05) _to.Value = Math.Min(_length, _from.Value + 0.05); Show(); };
            Loaded += async (_, _) => await LoadAsync();
            Closed += (_, _) => Soundboard.Stop(Soundboard.Preview);
        }

        private async Task LoadAsync()
        {
            IsEnabled = false; _note.Text = "Opening…";
            try
            {
                (float[] peaks, double length) = await Task.Run(() => Read(_path));
                _length = length; _wave.Peaks = peaks;
                _from.Maximum = _to.Maximum = length; _to.Value = _pad.End > 0 ? Math.Min(_pad.End, length) : length; _from.Value = Math.Min(_pad.Start, Math.Max(0, length - 0.05));
                Show();
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Trim: {ex.Message}"); _note.Text = "This sound couldn't be opened."; }
            IsEnabled = true;
        }

        private static (float[], double) Read(string path)
        {
            using MediaFoundationReader r = new(path);
            ISampleProvider s = r.ToSampleProvider();
            const int bars = 170; float[] peaks = new float[bars], buffer = new float[16384];
            double total = Math.Max(1, r.TotalTime.TotalSeconds * s.WaveFormat.SampleRate * s.WaveFormat.Channels); long at = 0; int n;
            while ((n = s.Read(buffer, 0, buffer.Length)) > 0)
                for (int i = 0; i < n; i++, at++) { int b = (int)Math.Min(bars - 1, at / total * bars); float v = Math.Abs(buffer[i]); if (v > peaks[b]) peaks[b] = v; }
            float top = Math.Max(0.01f, peaks.Max());
            for (int i = 0; i < bars; i++) peaks[i] /= top;
            return (peaks, r.TotalTime.TotalSeconds);
        }

        private new void Show()
        {
            if (_length <= 0) return;
            _wave.From = _from.Value / _length; _wave.To = _to.Value / _length; _wave.InvalidateVisual();
            _note.Text = $"Plays {_to.Value - _from.Value:0.0} of {_length:0.0} seconds.";
        }

        private void Store()
        {
            _pad.Start = _from.Value < 0.02 ? 0 : Math.Round(_from.Value, 2);
            _pad.End = _to.Value > _length - 0.02 ? 0 : Math.Round(_to.Value, 2);
            Soundboard.Save(); Close();
        }

        /// <summary>The sound as bars, with the part that plays in color.</summary>
        private sealed class Wave : FrameworkElement
        {
            public float[] Peaks; public double From, To = 1;
            protected override void OnRender(DrawingContext dc)
            {
                if (Peaks == null || ActualWidth < 10) return;
                Brush on = TryFindResource("AccentFillColorDefaultBrush") as Brush ?? Brushes.DodgerBlue, off = TryFindResource("TextFillColorDisabledBrush") as Brush ?? Brushes.Gray;
                double step = ActualWidth / Peaks.Length, mid = ActualHeight / 2;
                for (int i = 0; i < Peaks.Length; i++)
                {
                    double h = Math.Max(1.5, Peaks[i] * mid), x = (i + .5) / Peaks.Length;
                    dc.DrawRoundedRectangle(x >= From && x <= To ? on : off, null, new Rect(i * step, mid - h, Math.Max(1, step - 1), h * 2), 1, 1);
                }
            }
        }
    }
}
