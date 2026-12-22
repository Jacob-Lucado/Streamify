using Streamify.Util.Core;
using Streamify.Util.General;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace Streamify.Views.WPFUI
{
    /// <summary>Send a problem, a question or an idea, see exactly what goes with it, and read the answers.</summary>
    internal sealed class HelpWindow : FluentWindow
    {
        private static HelpWindow _open;
        public static bool IsShowing => _open != null;

        private readonly StackPanel _body = new() { Margin = new Thickness(24, 8, 24, 24) }, _tabs = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(24, 10, 24, 6) };
        private readonly ScrollViewer _scroll;
        private long _reading; private bool _new = true; private string _sent = "";
        private readonly HelpDesk.Details _details = HelpDesk.Collect(); // taken when it opens, before poking around here adds to the trail

        /// <param name="crash">What brought Streamify down last time, to start the report with.</param>
        public static void Open(string crash = null, bool answers = false)
        {
            if (_open == null) { _open = new HelpWindow { Owner = Application.Current.MainWindow }; _open.Show(); } else _open.Activate();
            if (crash != null) { Session.Set("help.kind", "bug"); Session.Set("help.subject", "Streamify closed by itself"); string draft = Session.Get("help.body"); Session.Set("help.body", $"It said: {crash}\n\nWhat I was doing: {(draft.Length > 0 ? "\n\n" + draft : "")}"); }
            if (answers) _open._new = false;
            _open.Draw();
        }

        private HelpWindow()
        {
            Title = "Help"; Width = 620; Height = Math.Min(720, SystemParameters.WorkArea.Height - 40); MinWidth = 460; MinHeight = 420; ShowInTaskbar = false;
            ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.None; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _body };
            Grid g = new() { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
            TitleBar bar = new() { Title = "Help", ShowMinimize = false };
            Grid.SetRow(_tabs, 1); Grid.SetRow(_scroll, 2); g.Children.Add(bar); g.Children.Add(_tabs); g.Children.Add(_scroll);
            Content = g; ThemeHandler.ApplyTheme();
            PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
            HelpDesk.Changed += OnChanged; Closed += (_, _) => { HelpDesk.Changed -= OnChanged; _open = null; };
            Loaded += async (_, _) => { try { await HelpDesk.RefreshAsync(); } catch (Exception ex) { Logger.Info(LogSource.Api, $"Help desk: {ex.Message}"); } };
        }

        private void OnChanged() => Dispatcher.BeginInvoke(() => { if (!_new) Draw(); else DrawTabs(); }); // never redraw under someone who's typing a report

        private static TextBlock Text(string s, double size = 14, bool dim = false, bool bold = false, double top = 0)
        {
            TextBlock t = new() { Text = s, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, top, 0, 0) };
            t.SetResourceReference(TextBlock.ForegroundProperty, dim ? "TextFillColorSecondaryBrush" : "TextFillColorPrimaryBrush");
            return t;
        }
        private static Button Btn(string s, bool main = false) => new() { Content = s, Appearance = main ? ControlAppearance.Primary : ControlAppearance.Secondary, Margin = new Thickness(0, 0, 8, 0) };

        private void DrawTabs()
        {
            _tabs.Children.Clear();
            void Tab(string name, bool on, Action go) { Button b = new() { Content = name, Appearance = on ? ControlAppearance.Primary : ControlAppearance.Transparent, Margin = new Thickness(0, 0, 6, 0) }; b.Click += (_, _) => { go(); Draw(); }; _tabs.Children.Add(b); }
            Tab("Write to us", _new, () => _new = true);
            int n = HelpDesk.Tickets.Count;
            Tab(n == 0 ? "What you sent" : $"What you sent ({n})", !_new, () => { _new = false; _reading = 0; _ = Again(); });
        }
        private static async Task Again() { try { await HelpDesk.RefreshAsync(); } catch { } }

        private void Draw()
        {
            DrawTabs(); _body.Children.Clear();
            if (_new) DrawForm();
            else if (HelpDesk.Tickets.FirstOrDefault(t => t.Id == _reading) is { } t) DrawThread(t);
            else DrawList();
        }

        private void DrawForm()
        {
            if (_sent.Length > 0) { _body.Children.Add(Text(_sent, 15, bold: true)); _sent = ""; _body.Children.Add(Text("Send another below if you like.", dim: true, top: 4)); }
            WrapPanel kinds = new() { Margin = new Thickness(0, 8, 0, 0) };
            string kind = Session.Get("help.kind") is { Length: > 0 } k ? k : "bug";
            TextBox subject = new() { PlaceholderText = "In a few words", MaxLength = 100, Margin = new Thickness(0, 6, 0, 0) }, body = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 130, MaxLength = 1500, VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 6, 0, 0) };
            void Kinds()
            {
                kinds.Children.Clear();
                foreach ((string id, string name) in new[] { ("bug", "Something's broken"), ("help", "I have a question"), ("idea", "I have an idea") })
                {
                    RadioButton r = new() { Content = name, IsChecked = id == kind, GroupName = "kind", Margin = new Thickness(0, 0, 18, 0) };
                    r.Checked += (_, _) => { kind = id; Session.Set("help.kind", id); Hint(); };
                    kinds.Children.Add(r);
                }
            }
            void Hint() => body.PlaceholderText = kind == "bug" ? "What did you do, what happened, and what did you expect?" : kind == "idea" ? "What would you like Streamify to do?" : "What do you need help with?";
            Kinds(); Hint();
            AutomationProperties.SetName(subject, "Subject"); AutomationProperties.SetName(body, "What happened");
            Session.Keep(subject, "help.subject"); Session.Keep(body, "help.body"); // a half-written report survives a restart
            _body.Children.Add(kinds); _body.Children.Add(Text("Subject", bold: true, top: 16)); _body.Children.Add(subject); _body.Children.Add(Text("Tell us about it", bold: true, top: 14)); _body.Children.Add(body);

            TextBox name = new() { PlaceholderText = "Your name (you don't have to)", MaxLength = 40, Margin = new Thickness(0, 14, 0, 0) };
            AutomationProperties.SetName(name, "Your name"); Session.Keep(name, "help.name");
            if (!StreamifyAuthService.HasToken) _body.Children.Add(name);

            ToggleSwitch send = new() { Content = "Send the app's details too. They make most problems much quicker to fix.", IsChecked = true, Margin = new Thickness(0, 16, 0, 0) };
            _body.Children.Add(send);
            System.Windows.Controls.TextBox what = new() { Text = _details.Text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), FontSize = 12, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Expander show = new() { Header = "See exactly what gets sent", Content = what, Margin = new Thickness(0, 8, 0, 0) };
            send.Checked += (_, _) => show.Visibility = Visibility.Visible; send.Unchecked += (_, _) => show.Visibility = Visibility.Collapsed;
            _body.Children.Add(show);
            _body.Children.Add(Text("Passwords, tokens, email addresses and your Windows name are taken out first.", 12, dim: true, top: 6));

            TextBlock note = Text("", top: 12); Button go = Btn("Send", true); go.Margin = new Thickness(0, 14, 0, 0);
            go.Click += async (_, _) =>
            {
                if (subject.Text.Trim().Length == 0) { note.Text = "Give it a short subject first."; subject.Focus(); return; }
                if (body.Text.Trim().Length == 0) { note.Text = "Write a line or two about it first."; body.Focus(); return; }
                go.IsEnabled = false; note.Text = "Sending…";
                try
                {
                    await HelpDesk.SendAsync(kind, subject.Text.Trim(), body.Text.Trim(), name.Text.Trim(), send.IsChecked == true ? _details : null);
                    subject.Text = ""; body.Text = "";
                    _sent = "Sent. The answer shows up right here, and in the bell at the top."; Draw(); _scroll.ScrollToTop();
                }
                catch (Exception ex) { note.Text = HelpDesk.Why(ex); go.IsEnabled = true; }
            };
            _body.Children.Add(go); _body.Children.Add(note);
        }

        private void DrawList()
        {
            if (HelpDesk.Tickets.Count == 0) { _body.Children.Add(Text("Nothing yet. What you send shows up here with the answers to it.", dim: true, top: 8)); return; }
            foreach (HelpTicket t in HelpDesk.Tickets)
            {
                StackPanel p = new() { Children = { Text(t.Subject, bold: true), Text($"{t.State}, {When(t.UpdatedAt)}", 12, dim: true, top: 2) } };
                Button b = new() { Content = p, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 8) };
                AutomationProperties.SetName(b, $"{t.Subject}, {t.State}");
                b.Click += (_, _) => { _reading = t.Id; Draw(); };
                _body.Children.Add(b);
            }
        }

        private void DrawThread(HelpTicket t)
        {
            Button back = Btn("Back"); back.HorizontalAlignment = HorizontalAlignment.Left; back.Click += (_, _) => { _reading = 0; Draw(); };
            _body.Children.Add(back); _body.Children.Add(Text(t.Subject, 18, bold: true, top: 12)); _body.Children.Add(Text(t.State, 12, dim: true, top: 2));
            foreach (HelpMessage m in t.Messages)
            {
                Border b = new() { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(m.Staff ? 0 : 50, 12, m.Staff ? 50 : 0, 0), Child = new StackPanel { Children = { Text($"{(m.Staff ? "Support" : "You")}, {When(m.At)}", 12, dim: true), Text(m.Body, top: 3) } } };
                b.SetResourceReference(Border.BackgroundProperty, m.Staff ? "ControlFillColorSecondaryBrush" : "ControlFillColorDefaultBrush"); _body.Children.Add(b);
            }
            if (!t.Live) { _body.Children.Add(Text("This one's closed. Write a new one if it comes back.", dim: true, top: 14)); return; }
            TextBox box = new() { PlaceholderText = "Write back", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 80, MaxLength = 1500, VerticalContentAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 16, 0, 0) };
            AutomationProperties.SetName(box, "Your reply"); Session.Keep(box, $"help.reply.{t.Id}");
            Button go = Btn("Send", true), done = Btn("It's solved"); TextBlock note = Text("", top: 10);
            async Task Do(Func<Task> what) { go.IsEnabled = done.IsEnabled = false; note.Text = ""; try { await what(); } catch (Exception ex) { note.Text = HelpDesk.Why(ex); go.IsEnabled = done.IsEnabled = true; } }
            go.Click += async (_, _) => { string s = box.Text.Trim(); if (s.Length > 0) await Do(async () => { await HelpDesk.ReplyAsync(t.Id, s); Session.Set($"help.reply.{t.Id}", ""); Draw(); }); };
            done.Click += async (_, _) => await Do(() => HelpDesk.CloseAsync(t.Id));
            _body.Children.Add(box); _body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), Children = { go, done } }); _body.Children.Add(note);
        }

        private static string When(long ms) { DateTime d = DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime; return d.Date == DateTime.Today ? $"today at {d:h:mm tt}" : d.ToString("MMM d, h:mm tt"); }
    }
}
