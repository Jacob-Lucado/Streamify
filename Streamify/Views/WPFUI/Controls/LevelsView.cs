using Streamify.Util.Core;
using Streamify.Util.General;
using System;
using System.Windows;
using System.Windows.Media;

namespace Streamify.Views.WPFUI.Controls
{
    /// <summary>The music as moving bars, from the same sound levels the stream overlays use. It only listens while it's on screen.</summary>
    public sealed class LevelsView : FrameworkElement
    {
        private const int Bands = 24;
        private readonly double[] _aim = new double[Bands], _now = new double[Bands];
        private DateTime _heard = DateTime.MinValue;
        private bool _on, _still;

        public LevelsView()
        {
            IsHitTestVisible = false;
            IsVisibleChanged += (_, _) => Listen(IsVisible && _window != null);
            Loaded += (_, _) => { _window = Window.GetWindow(this); if (_window != null) _window.StateChanged += OnWindowState; Listen(IsVisible); };
            Unloaded += (_, _) => { if (_window != null) _window.StateChanged -= OnWindowState; _window = null; Listen(false); };
        }

        private Window _window;

        // a minimized window still counts as visible, and there's no point measuring sound for nobody
        private void OnWindowState(object sender, EventArgs e) => Listen(IsVisible);

        private void Listen(bool on)
        {
            on = on && _window?.WindowState != WindowState.Minimized;
            if (on == _on) return;
            _on = on;
            if (on) { AudioLevels.Frame += OnFrame; CompositionTarget.Rendering += OnRendering; }
            else { AudioLevels.Frame -= OnFrame; CompositionTarget.Rendering -= OnRendering; }
        }

        private void OnFrame(byte[] v) // from the sound thread
        {
            lock (_aim) { for (int i = 0; i < Bands && i < v.Length; i++) _aim[i] = v[i] / 255.0; _heard = DateTime.UtcNow; }
        }

        private void OnRendering(object sender, EventArgs e)
        {
            bool live = GlobalObjects.CurrentSong?.IsPlaying == true && DateTime.UtcNow - _heard < TimeSpan.FromMilliseconds(500);
            double top = 0;
            lock (_aim) for (int i = 0; i < Bands; i++) { double to = live ? _aim[i] : 0; _now[i] += (to - _now[i]) * (to > _now[i] ? 0.5 : 0.14); top = Math.Max(top, _now[i]); }
            if (top < 0.004) { if (_still) return; _still = true; } else _still = false;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 10 || h < 4 || _still) return;
            Brush brush = TryFindResource("AccentFillColorDefaultBrush") as Brush ?? Brushes.DodgerBlue;
            int bars = Bands * 2; double step = w / bars, bar = Math.Max(2, step * 0.62);
            for (int i = 0; i < bars; i++)
            {
                int b = i < Bands ? Bands - 1 - i : i - Bands; // bass in the middle, highs at both ends
                double t = Math.Max(2, _now[b] * h);
                dc.DrawRoundedRectangle(brush, null, new Rect(i * step + (step - bar) / 2, h - t, bar, t + 3), 2, 2);
            }
        }
    }
}
