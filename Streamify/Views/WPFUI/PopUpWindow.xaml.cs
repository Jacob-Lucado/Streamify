using Streamify.Util.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Streamify.Views.WPFUI
{
    /// <summary>A small card in the corner for a new song or request. It never takes the keyboard or the mouse away from a game.</summary>
    public partial class PopUpWindow
    {
        private static readonly List<PopUpWindow> Open = [];

        public static void Show(string kind, string title, string artist, string cover)
        {
            if (Application.Current?.MainWindow == null) return;
            while (Open.Count >= 3) Open[0].Gone();
            PopUpWindow w = new();
            w.TxtKind.Text = kind; w.TxtTitle.Text = title; w.TxtArtist.Text = artist;
            try { if (!string.IsNullOrEmpty(cover)) w.Cover.ImageSource = new BitmapImage(new Uri(cover)); } catch { }
            Open.Add(w); w.Show();
        }

        public static void CloseAll() { foreach (PopUpWindow w in Open.ToList()) w.Gone(); }

        private PopUpWindow()
        {
            InitializeComponent();
            SourceInitialized += (_, _) =>
            {
                // clicks go through it, and it stays out of Alt+Tab
                IntPtr h = new WindowInteropHelper(this).Handle;
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x20 | 0x80 | 0x08000000);
            };
            Loaded += (_, _) => { PlaceAll(); Enter(); };
        }

        private void Enter()
        {
            CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
            double from = MusicTools.Current.PopCorner.EndsWith('l') ? -30 : 30;
            Card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            Slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
            DispatcherTimer stay = new() { Interval = TimeSpan.FromSeconds(Math.Clamp(MusicTools.Current.PopSeconds, 2, 20)) };
            stay.Tick += (_, _) =>
            {
                stay.Stop();
                DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(350)); fade.Completed += (_, _) => Gone();
                Card.BeginAnimation(OpacityProperty, fade);
            };
            stay.Start();
        }

        private void Gone() { if (!Open.Remove(this)) return; Close(); PlaceAll(); }

        // newest nearest the corner
        private static void PlaceAll()
        {
            Rect area = SystemParameters.WorkArea; string corner = MusicTools.Current.PopCorner; double used = 0;
            foreach (PopUpWindow w in Enumerable.Reverse(Open))
            {
                if (!w.IsLoaded) continue;
                w.Left = corner.EndsWith('l') ? area.Left : area.Right - w.ActualWidth;
                w.Top = corner.StartsWith('t') ? area.Top + used : area.Bottom - w.ActualHeight - used;
                used += w.ActualHeight - 14;
            }
        }

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
    }
}
