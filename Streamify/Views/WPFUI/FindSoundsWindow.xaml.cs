using Streamify.Util.Core;
using Streamify.Util.General;
using Streamify.Views.WPFUI.Pages;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Button = Wpf.Ui.Controls.Button;

namespace Streamify.Views.WPFUI
{
    /// <summary>Finds sounds for the soundboard: search for some, or paste a link. Listen first, then add.</summary>
    public partial class FindSoundsWindow
    {
        private static FindSoundsWindow _open;
        private CancellationTokenSource _looking;
        private FoundSound _playing;

        /// <summary>Opens it, and looks up a link straight away when there is one. A link to a single sound is added right off.</summary>
        public static void Open(string link = null)
        {
            if (_open == null) { _open = new FindSoundsWindow { Owner = Application.Current.MainWindow }; _open.Show(); Session.WindowOpened("sounds", true); } else _open.Activate();
            if (link != null) { _open.Box.Text = link; _ = _open.FindAsync(); }
        }

        public FindSoundsWindow()
        {
            InitializeComponent();
            ThemeHandler.ApplyTheme();
            Session.Keep(Box, "sounds.find"); if (int.TryParse(Session.Get("sounds.where"), out int w) && w < CbWhere.Items.Count) CbWhere.SelectedIndex = w;
            CbWhere.SelectionChanged += (_, _) => Session.Set("sounds.where", CbWhere.SelectedIndex.ToString());
            Loaded += (_, _) => Box.Focus();
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
            Closed += (_, _) => { _open = null; Session.WindowOpened("sounds", false); _looking?.Cancel(); Soundboard.Stop(Soundboard.Preview); SoundFinder.Forget(); };
        }

        private async Task FindAsync()
        {
            string text = Box.Text.Trim();
            if (text.Length == 0) return;
            _looking?.Cancel(); CancellationTokenSource mine = _looking = new();
            Soundboard.Stop(Soundboard.Preview); _playing = null;
            List.ItemsSource = null; TxtNote.Text = "Looking…"; BtnGo.IsEnabled = false;
            try
            {
                bool link = SoundFinder.IsLink(text);
                List<FoundSound> found = link ? await SoundFinder.FromLinkAsync(text, mine.Token)
                    : CbWhere.SelectedIndex == 1 ? await SoundFinder.SearchFreeAsync(text, mine.Token) : await SoundFinder.SearchMyInstantsAsync(text, mine.Token);
                if (mine.IsCancellationRequested) return;
                if (link && found.Count == 1) { await AddAsync(found[0], null); return; }
                List.ItemsSource = found;
                TxtNote.Text = found.Count == 0 ? "Nothing found. Try fewer or different words." : link ? $"{found.Count} sounds on that page. Listen and add the ones you want." : $"{found.Count} sounds.";
            }
            catch (OperationCanceledException) when (mine.IsCancellationRequested) { }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Finding sounds: {ex.Message}"); if (!mine.IsCancellationRequested) TxtNote.Text = SoundFinder.Why(ex); }
            finally { if (_looking == mine) BtnGo.IsEnabled = true; }
        }

        private async Task AddAsync(FoundSound s, Button b)
        {
            if (b != null) { b.IsEnabled = false; b.Content = "Adding…"; }
            try
            {
                string path = await SoundFinder.DownloadAsync(s);
                await Task.Yield();
                Soundboard.Add(path, s.Name, SoundboardPage.NextColor); Soundboard.Save();
                TxtNote.Text = $"{s.Name} is on your soundboard.";
                if (b != null) b.Content = "Added";
            }
            catch (Exception ex) { TxtNote.Text = SoundFinder.Why(ex); Logger.Warning(LogSource.Core, $"Adding a sound: {ex.Message}"); if (b != null) { b.Content = "Add"; b.IsEnabled = true; } }
        }

        private void Go_Click(object sender, RoutedEventArgs e) => _ = FindAsync();
        private void Box_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) _ = FindAsync(); }
        private void Add_Click(object sender, RoutedEventArgs e) { if (sender is Button { Tag: FoundSound s } b) _ = AddAsync(s, b); }

        private async void Listen_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: FoundSound s }) return;
            if (_playing == s && Soundboard.IsPlaying(Soundboard.Preview)) { Soundboard.Stop(Soundboard.Preview); return; }
            _playing = s;
            try
            {
                string path = await SoundFinder.DownloadAsync(s);
                if (_playing != s || _open != this) return; // they've moved on to another one
                await Soundboard.PlayFile(Soundboard.Preview, s.Name, path, 80);
                if (Soundboard.LastError.Length > 0) TxtNote.Text = Soundboard.LastError;
            }
            catch (Exception ex) { TxtNote.Text = SoundFinder.Why(ex); }
        }
    }
}
