using Streamify.Util.Configuration;
using Streamify.Util.Core;
using Streamify.Util.Core.Actions;
using Streamify.Util.General;
using Streamify.Views.WPFUI.Pages;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wpf.Ui.Controls;
using Theme = Streamify.Util.General.AppTheme;

namespace Streamify.Views.WPFUI
{
    /// <summary>Ctrl+K: type a few letters to open a page or setting, control the music or run one of your Actions.</summary>
    public partial class QuickSearchWindow
    {
        public sealed record Entry(string Name, string Kind, SymbolRegular Icon, string Words, Action Run);

        private static QuickSearchWindow _open;
        private readonly List<Entry> _all;
        private bool _closing;

        private QuickSearchWindow(ShellWindow shell)
        {
            InitializeComponent();
            Owner = shell; _all = Build(shell);
            Loaded += (_, _) =>
            {
                Point at = shell.PointToScreen(new Point(0, 0)); System.Windows.Media.CompositionTarget t = PresentationSource.FromVisual(shell)?.CompositionTarget;
                if (t != null) at = t.TransformFromDevice.Transform(at);
                Left = at.X + (shell.ActualWidth - ActualWidth) / 2; Top = at.Y + 80;
                Filter(); Activate(); Box.Focus();
            };
            Closing += (_, _) => _closing = true; // losing focus on the way out must not close it a second time
            Closed += (_, _) => _open = null;
        }

        public static void Open(ShellWindow shell)
        {
            if (_open != null) { _open.Finish(null); return; }
            _open = new QuickSearchWindow(shell); _open.Show();
        }

        private static List<Entry> Build(ShellWindow shell)
        {
            List<Entry> l =
            [
                new(PlayerControls.LooksPlaying ? "Pause the music" : "Play the music", "Music", PlayerControls.LooksPlaying ? SymbolRegular.Pause24 : SymbolRegular.Play24, "play pause resume stop", () => _ = PlayerControls.PlayPauseAsync()),
                new("Skip this song", "Music", SymbolRegular.Next24, "next", () => _ = PlayerControls.SkipAsync()),
                new("Back to the last song", "Music", SymbolRegular.Previous24, "previous", () => _ = PlayerControls.PreviousAsync()),
                new(Favorites.HasCurrent ? "Take this song out of your favorites" : "Add this song to your favorites", "Music", SymbolRegular.Heart24, "like heart keep love", Favorites.ToggleCurrent),
                new("Mini player", "Window", SymbolRegular.PictureInPicture24, "small overlay always on top", MiniPlayerWindow.Toggle),
                new(PlayerControls.RequestsOpen ? "Close song requests" : "Open song requests", "Requests", SymbolRegular.MusicNote224, "sr enable disable stop start", () => _ = PlayerControls.ToggleRequestsAsync()),
                new("Post the song in chat", "Chat", SymbolRegular.Chat24, "send twitch now playing", () => _ = PlayerControls.PostSongAsync()),
                new(PlayerControls.LooksPlaying ? "Fade the music out" : "Fade the music in", "Music", SymbolRegular.Speaker124, "brb quiet slowly", () => _ = MusicTools.FadeAsync()),
                new("Stop the music after this song", "Music", SymbolRegular.Timer24, "end sleep timer", MusicTools.StopAfterSong),
                new("Find a song", "Music", SymbolRegular.Search24, "search add queue request spotify youtube soundcloud likes", () => FindSongWindow.Open()),
                new("Music tools", "Window", SymbolRegular.Options24, "duck microphone talk quieter popups notifications timer fade", MusicToolsWindow.Open),
                new("Keyboard shortcuts", "Window", SymbolRegular.Keyboard24, "hotkeys keys", ShortcutsWindow.Open)
            ];
            void Page(string name, SymbolRegular icon, Type type, string words = "") => l.Add(new(name, "Page", icon, words, () => shell.Go(type)));
            Page("Home", SymbolRegular.Home24, typeof(OverviewPage), "overview now playing lyrics"); Page("Queue", SymbolRegular.List24, typeof(QueuePage), "requests up next");
            Page("Favorites", SymbolRegular.Heart24, typeof(FavoritesPage), "liked songs heart kept");
            Page("Soundboard", SymbolRegular.GridDots24, typeof(SoundboardPage), "sounds pads effects");
            Page("Co-host", SymbolRegular.Headset24, typeof(CoHostPage), "voice control speech dj mood chapters moments highlights youtube vod");
            l.Add(new("Mark this moment", "Co-host", SymbolRegular.Pin24, "highlight clip chapter", () => Moments.Mark("Marked by hand")));
            Page("Crowd", SymbolRegular.PeopleAudience24, typeof(CrowdPage), "walk up entrance music name that tune quiz guess game loved songs");
            Page("Themes", SymbolRegular.Color24, typeof(ThemesPage), "look colors dark light font layout skin style");
            foreach (Theme t in AppThemes.Mine.Concat(AppThemes.Built)) l.Add(new(t.Name, "Theme", SymbolRegular.Color24, "theme look " + t.Blurb, () => AppThemes.Use(t.Id)));
            Page("Lights", SymbolRegular.Lightbulb24, typeof(LightsPage), "wled hue govee room color led beat");
            l.Add(new(Aux.On ? "Take the aux back" : "Pass the aux", "Crowd", SymbolRegular.PlugConnected24, "viewer dj", () => { if (Aux.On) Aux.Stop(); else Aux.Start(); })); l.Add(new("Start a song bracket", "Crowd", SymbolRegular.Trophy24, "tournament versus battle", () => _ = Cup.StartAsync()));
            l.Add(new("Queue rules and themes", "Window", SymbolRegular.ArrowSort20, "turns repeat theme hour dedication skip line bits explicit clean", () => new QueueRulesWindow { Owner = shell }.ShowDialog())); l.Add(new("Your year in music", "Window", SymbolRegular.CalendarStar24, "recap wrapped top songs poster", () => _ = RecapWindow.OpenAsync(shell)));
            l.Add(new(Karaoke.On ? "End karaoke" : "Start karaoke", "Crowd", SymbolRegular.Mic24, "sing lyrics score", () => { if (Karaoke.On) Karaoke.Stop(); else Karaoke.Start(); })); l.Add(new(HitOrMiss.On ? "Turn off hit or miss" : "Turn on hit or miss", "Crowd", SymbolRegular.Money24, "bets coins", () => HitOrMiss.Set(!HitOrMiss.On)));
            for (int i = 0; i < Plan.Data.Parts.Count; i++) { int n = i; l.Add(new(Plan.Data.Parts[i].Name, "Stream plan", SymbolRegular.NextFrame24, "part segment", () => _ = Plan.Go(n))); }
            Page("Radio", SymbolRegular.Live24, typeof(RadioPage), "live station fm lofi stream music"); foreach (RadioStation st in RadioPlayer.Data.Mine) l.Add(new(st.Name, "Radio station", SymbolRegular.Live24, "play radio", () => _ = RadioPlayer.UseAsync(st.Name)));
            Page("Videos", SymbolRegular.Video24, typeof(VideosPage), "youtube video requests screen watch");
            Page("Counters", SymbolRegular.NumberSymbol24, typeof(CountersPage), "deaths wins timer countdown stopwatch starting soon");
            foreach (Counter c in Counters.Data.Counters) l.Add(new($"{c.Name} up", "Counter", SymbolRegular.NumberSymbol24, "add plus", () => Counters.Add(c, c.Step)));
            foreach (Clock c in Counters.Data.Clocks) l.Add(new($"{(c.Running ? "Pause" : "Start")} {c.Name}", "Timer", SymbolRegular.Timer24, "countdown", () => Counters.Toggle(c)));
            foreach (SoundPad pad in Soundboard.Data.Pads) l.Add(new(pad.Name, "Play sound", SymbolRegular.Speaker224, "soundboard", () => Soundboard.Toggle(pad)));
            Page("Blocklist", SymbolRegular.ShieldDismiss24, typeof(BlacklistPage), "ban blacklist"); Page("History", SymbolRegular.History24, typeof(HistoryPage), "played songs");
            Page("Viewer list", SymbolRegular.People24, typeof(UserListPage), "users"); Page("Actions", SymbolRegular.Flash24, typeof(ActionsPage), "automation obs commands triggers");
            if (Settings.Player == Enums.PlayerType.SoundCloud) Page("SoundCloud", SymbolRegular.MusicNote224, typeof(SoundCloudPage), "player likes playlist");
            Page("Studio", SymbolRegular.Grid24, typeof(StudioPage), "overlays visualizer pet stats setlist song requests"); Page("Help", SymbolRegular.QuestionCircle24, typeof(HelpPage), "faq support"); Page("About", SymbolRegular.Info24, typeof(AboutPage), "version update credits");
            foreach ((string name, string tag, string words) in new[] { ("System", "System", "startup tray autostart"), ("Appearance", "Appearance", "theme color dark light language size"), ("Output files", "Output", "text format cover obs"), ("Account and backup", "Config", "token sign in export import"), ("Spotify", "Spotify", ""), ("YouTube", "Youtube", "pear"), ("Twitch", "Twitch", "login bot account"), ("Song request rules", "TwitchSongRequest", "limits cooldown length"), ("Channel point rewards", "TwitchRewards", "redeem"), ("Chat commands", "TwitchCommands", "sr song skip"), ("Chat responses", "TwitchResponses", "messages wording"), ("Polls", "TwitchPolls", "vote skip"), ("Web server", "WebServer", "port stream deck websocket") })
                l.Add(new(name, "Setting", SymbolRegular.Settings24, words + " settings", () => _ = shell.OpenSettingsTabAsync(tag)));
            foreach (StreamAction a in ActionEngine.Data.Actions.Where(a => !string.IsNullOrWhiteSpace(a.Name))) l.Add(new(a.Name, "Run action", SymbolRegular.Flash24, "", () => ActionEngine.RunByName(a.Name, null, "Quick search")));
            l.Add(new("Open the queue in its own window", "Window", SymbolRegular.Open24, "pop out", () => QueueWindow.ShowOrActivate()));
            l.Add(new("Report a problem or ask for help", "Help", SymbolRegular.Bug24, "support bug feedback idea contact", () => HelpWindow.Open()));
            l.Add(new("Answers from support", "Help", SymbolRegular.MailInbox24, "replies help tickets", () => HelpWindow.Open(answers: true)));
            l.Add(new("Check for updates", "Streamify", SymbolRegular.ArrowSync24, "version new", () => AppActions.CheckForUpdates(notifyIfCurrent: true)));
            return l;
        }

        private void Filter()
        {
            string[] words = Box.Text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int Score(Entry e)
            {
                int total = 0;
                foreach (string w in words)
                {
                    if (e.Name.StartsWith(w, StringComparison.OrdinalIgnoreCase)) total += 4;
                    else if (e.Name.Contains(" " + w, StringComparison.OrdinalIgnoreCase)) total += 3;
                    else if (e.Name.Contains(w, StringComparison.OrdinalIgnoreCase)) total += 2;
                    else if (e.Words.Contains(w, StringComparison.OrdinalIgnoreCase) || e.Kind.Contains(w, StringComparison.OrdinalIgnoreCase)) total += 1;
                    else return 0;
                }
                return total;
            }
            List<Entry> show = words.Length == 0 ? _all : _all.Select(e => (e, s: Score(e))).Where(x => x.s > 0).OrderByDescending(x => x.s).Select(x => x.e).ToList();
            List.ItemsSource = show; if (show.Count > 0) List.SelectedIndex = 0;
            TxtNone.Visibility = show.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Finish(Entry e)
        {
            if (_closing) return;
            _closing = true; Close();
            if (e != null) Dispatcher.BeginInvoke(e.Run);
        }

        private void Box_TextChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) Filter(); }
        private void Window_Deactivated(object sender, EventArgs e) => Finish(null);
        private void List_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) { if (List.SelectedItem is Entry x) Finish(x); }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            int n = List.Items.Count;
            if (e.Key == Key.Escape || (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)) { e.Handled = true; Finish(null); }
            else if (e.Key == Key.Enter) { e.Handled = true; if (List.SelectedItem is Entry x) Finish(x); }
            else if (n > 0 && e.Key is Key.Down or Key.Up) { e.Handled = true; if (n == 0) return; List.SelectedIndex = (List.SelectedIndex + (e.Key == Key.Down ? 1 : -1) + n) % n; List.ScrollIntoView(List.SelectedItem); }
        }
    }
}
