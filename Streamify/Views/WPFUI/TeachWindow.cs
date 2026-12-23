using Streamify.Util.Core;
using Streamify.Util.General;
using Streamify.Views.WPFUI.Pages;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Streamify.Views.WPFUI
{
    /// <summary>The voice trainer: say a command three times and Streamify knows how you say it. Between lessons it shows what it hears, without doing it.</summary>
    internal sealed class TeachWindow : FluentWindow
    {
        private static readonly string[] Basics = ["Skip the song", "Pause", "Play", "Louder", "Quieter", "Mark this moment"];
        private readonly TextBlock _big = CountersPage.Text("", 22, bold: true), _sub = CountersPage.Text("", 13, dim: true), _step = CountersPage.Text("", 12, dim: true), _bad = CountersPage.Text("", 12);
        private readonly Button _go = new() { Appearance = ControlAppearance.Primary }, _skip = new() { Content = "Skip this one", Margin = new Thickness(8, 0, 0, 0) }, _stop = new() { Content = "Stop", Margin = new Thickness(8, 0, 0, 0) }, _talk = new() { Content = "Teach it normal talk", Margin = new Thickness(8, 0, 0, 0) };
        private readonly StackPanel _list = new(); private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(120) };
        private readonly List<Voice.Phrase> _all = Voice.Phrases(); private readonly Queue<Voice.Phrase> _next = new();
        private Voice.Phrase _now; private readonly List<VoicePrint.Take> _takes = []; private DateTime? _talkUntil; private int _talked, _misses;

        /// <summary>With a name it starts teaching that one right away.</summary>
        public TeachWindow(string does = null)
        {
            Title = "Teach it my voice"; Width = 600; Height = Math.Min(720, SystemParameters.WorkArea.Height - 40); MinWidth = 420; MinHeight = 420; ShowInTaskbar = false; ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.None; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            _go.Click += (_, _) => Lesson(BasicsLeft()); _skip.Click += (_, _) => Next(); _stop.Click += (_, _) => { _next.Clear(); _now = null; _talkUntil = null; Idle(); }; _talk.Click += (_, _) => Talk();
            _bad.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush"); _step.Margin = new Thickness(0, 0, 0, 4); _sub.Margin = new Thickness(0, 6, 0, 0); _bad.Margin = new Thickness(0, 8, 0, 0); AutomationProperties.SetLiveSetting(_big, AutomationLiveSetting.Polite); AutomationProperties.SetLiveSetting(_sub, AutomationLiveSetting.Polite);
            Border card = new() { Padding = new Thickness(18, 16, 18, 18), Margin = new Thickness(0, 12, 0, 0), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), MinHeight = 190, Child = new StackPanel { Children = { _step, _big, _sub, _bad, new WrapPanel { Margin = new Thickness(0, 14, 0, 0), Children = { _go, _talk, _skip, _stop } } } } };
            card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush"); card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
            StackPanel s = new() { Margin = new Thickness(24, 6, 24, 24), Children = { CountersPage.Text("Say each command three times, the way you'd say it while playing. It works with any accent or language, and what it learns stays on this PC as numbers, not as a recording.", 13, dim: true), new MicPicker(true) { Margin = new Thickness(0, 12, 0, 0) }, card, _list } };
            DockPanel d = new(); TitleBar bar = new() { Title = Title, ShowMaximize = false, ShowMinimize = false }; DockPanel.SetDock(bar, Dock.Top); d.Children.Add(bar); d.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = s });
            Content = d; ThemeHandler.ApplyTheme(); PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
            _clock.Tick += (_, _) => Tick(); Loaded += (_, _) => { Voice.Teach(x => Dispatcher.BeginInvoke(() => Said(x))); _clock.Start(); Idle(); if (does != null && _all.FirstOrDefault(p => p.Does == does) is { } one) Lesson([Longer(one)]); }; Closed += (_, _) => { _clock.Stop(); Voice.Teach(null); };
        }

        private List<Voice.Phrase> BasicsLeft()
        {
            HashSet<string> have = Taught.Ready.Select(k => k.Does).ToHashSet(); IEnumerable<string> want = Basics.Concat(Counters.Data.Counters.Take(2).Select(c => $"{c.Name} up"));
            return want.Where(w => !have.Contains(w)).Select(w => _all.FirstOrDefault(p => p.Does == w)).Where(p => p != null).Select(Longer).ToList();
        }
        // "skip this song" is easier to tell apart than "skip", so the trainer asks for the longer one
        private Voice.Phrase Longer(Voice.Phrase p) => _all.Where(x => x.Does == p.Does).OrderByDescending(x => x.Say.Length).First();

        private void Lesson(List<Voice.Phrase> what) { _next.Clear(); foreach (Voice.Phrase p in what) _next.Enqueue(p); Next(); }
        private void Next()
        {
            _takes.Clear(); _misses = 0; _bad.Text = ""; _talkUntil = null; bool taughtSome = _now != null; _now = _next.Count > 0 ? _next.Dequeue() : null;
            if (_now == null) { if (taughtSome && Taught.Others.Count < 4) Talk(); else Idle(); return; }
            Ask();
        }
        private void Ask()
        {
            _step.Text = $"{_now.Does}{(_next.Count > 0 ? $", {_next.Count} more after this" : "")}"; _big.Text = $"Say \"{Voice.Said(_now.Say)}\"";
            _sub.Text = _takes.Count == 0 ? "Then stay quiet for a second. Three times." : _takes.Count == 1 ? "Got it. Two more." : "Nice. One more."; Show(lesson: true);
        }
        private void Talk() { _now = null; _next.Clear(); _talked = 0; _talkUntil = DateTime.UtcNow.AddSeconds(25); _bad.Text = ""; _step.Text = "Normal talk"; _big.Text = "Now just talk, like on stream"; Show(lesson: true); _skip.Visibility = Visibility.Collapsed; }

        private void Idle()
        {
            int n = Taught.Ready.Count, left = BasicsLeft().Count; _step.Text = n > 0 ? $"It knows {n} command{(n == 1 ? "" : "s")} in your voice" : ""; _bad.Text = Taught.OldWake is { Length: > 0 } old ? $"You taught it with {(old.StartsWith("a key") ? old : $"\"{old}\" in front")}. That changed, so teach the commands again or change it back." : !Voice.Holds && Voice.Wake.Length <= 4 ? $"\"{Voice.Wake}\" is short, and short words are easy to miss. A longer one like \"hey {Voice.Wake}\" works better. Change it before you start." : "";
            _big.Text = n > 0 ? "Try one" : "Let's start with the basics"; _sub.Text = n > 0 ? "Say a command. It shows what it hears here and doesn't do it." : "Takes about a minute. You can teach the rest below any time.";
            _go.Content = n == 0 ? "Start" : "Teach the other basics"; Show(lesson: false); _go.Visibility = left > 0 ? Visibility.Visible : Visibility.Collapsed; _talk.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed; Draw();
        }
        private void Show(bool lesson) { _go.Visibility = _talk.Visibility = lesson ? Visibility.Collapsed : Visibility.Visible; _skip.Visibility = _stop.Visibility = lesson ? Visibility.Visible : Visibility.Collapsed; }

        private void Tick()
        {
            if (_talkUntil is not { } end) return; int s = (int)Math.Ceiling((end - DateTime.UtcNow).TotalSeconds);
            if (s <= 0) { _talkUntil = null; Idle(); if (_talked == 0) _bad.Text = "It didn't hear you talk. Check the microphone above, then try again."; return; }
            _sub.Text = $"Talk about anything but the commands, with small pauses. This is how it learns what to ignore. {s} seconds left, {_talked} sentence{(_talked == 1 ? "" : "s")} heard.";
        }

        private void Said(float[] x)
        {
            VoicePrint.Take t = VoicePrint.From(x); if (t.Frames < 8) return;
            if (_talkUntil != null) { Taught.NotThis(t); _talked++; return; }
            if (_now == null) { Try(t); return; }
            if (t.Frames < 45) { _bad.Text = "That was very short. Say the whole sentence."; return; }
            if (_takes.Count > 0 && _takes.Min(o => VoicePrint.Distance(o, t)) > 4)
            {
                // the first one may have been the odd one, so after two misses start over from this take
                if (++_misses >= 2) { _takes.Clear(); _takes.Add(t); _misses = 0; _bad.Text = "Those sounded different from each other, so let's count from that last one."; Ask(); return; }
                _bad.Text = "That one sounded different. Say it the same way again."; return;
            }
            _bad.Text = ""; _takes.Add(t); if (_takes.Count < 3) { Ask(); return; }
            string near = Taught.Ready.Where(k => k.Does != _now.Does && _takes.Average(k.To) < k.Spread * 1.2).Select(k => k.Does).FirstOrDefault();
            Taught.Set(_now.Does, [.. _takes]); Next(); Draw();
            if (near != null) _bad.Text = $"The last one sounds a lot like \"{near}\". If it mixes them up, teach it again with other words from the list.";
        }

        private void Try(VoicePrint.Take t)
        {
            VoicePrint.Match m = VoicePrint.Find(t, Taught.Ready, Taught.Others, 1.25); if (m == null) return;
            _big.Text = m.Yes ? m.Does : "Not a command"; _sub.Text = m.Yes ? (m.Score < 1 ? "That's a clear match." : "That's a match.") + " Say another one, or close this window to use it for real." : m.Lead < 1.08 ? "It sounded like more than one thing. If you meant a command, teach that one again." : $"Closest was \"{m.Does}\", but not close enough. If you meant it, teach it again.";
        }

        private void Draw()
        {
            _list.Children.Clear(); TextBlock head = CountersPage.Text("Every command", 15, bold: true); head.Margin = new Thickness(0, 18, 0, 4); _list.Children.Add(head); HashSet<string> have = Taught.Ready.Select(k => k.Does).ToHashSet();
            foreach (Voice.Phrase p in _all.GroupBy(p => p.Does).Select(g => Longer(g.First())).OrderByDescending(p => have.Contains(p.Does)))
            {
                bool on = have.Contains(p.Does); DockPanel row = new() { Margin = new Thickness(0, 5, 0, 0) };
                Button teach = new() { Content = on ? "Again" : "Teach", Appearance = ControlAppearance.Secondary }; AutomationProperties.SetName(teach, $"Teach {p.Does}"); teach.Click += (_, _) => { Lesson([p]); (Content as DockPanel)?.Children.OfType<ScrollViewer>().First().ScrollToTop(); }; DockPanel.SetDock(teach, Dock.Right); row.Children.Add(teach);
                if (on) { Button gone = new() { Icon = new SymbolIcon(SymbolRegular.Dismiss16), Appearance = ControlAppearance.Transparent, Padding = new Thickness(6), ToolTip = "Forget it" }; AutomationProperties.SetName(gone, $"Forget {p.Does}"); gone.Click += (_, _) => { Taught.Forget(p.Does); if (_now == null && _talkUntil == null) Idle(); else Draw(); }; DockPanel.SetDock(gone, Dock.Right); row.Children.Add(gone); }
                row.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Children = { CountersPage.Text(on ? $"{p.Does}, knows your voice" : p.Does, 13, bold: on), CountersPage.Text($"\"{Voice.Said(p.Say)}\"", 12, dim: true) } }); _list.Children.Add(row);
            }
            if (have.Count == 0 && Taught.Others.Count == 0) return;
            Button all = new() { Content = "Forget everything it learned", Margin = new Thickness(0, 18, 0, 0) }; all.Click += (_, _) => { if (all.Tag == null) { all.Tag = 1; all.Content = "Press again to forget it all"; return; } Taught.ForgetAll(); Idle(); }; _list.Children.Add(all);
        }
    }

    /// <summary>Picks the microphone, with a meter that shows it working. The whole app uses the same one.</summary>
    internal sealed class MicPicker : StackPanel
    {
        private readonly ComboBox _box = new() { MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Stretch }; private readonly Border _fill = new() { Height = 6, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left }; private readonly Border _back = new() { Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 8, 0, 0) };
        private readonly TextBlock _note = CountersPage.Text("", 12, dim: true); private readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromMilliseconds(80) }; private bool _filling;

        public MicPicker(bool always = false)
        {
            AutomationProperties.SetName(_box, "Microphone"); Children.Add(CountersPage.Text("Microphone", 12, dim: true)); _box.Margin = new Thickness(0, 4, 0, 0); Children.Add(_box); _back.Child = _fill; _back.SetResourceReference(Border.BackgroundProperty, "ControlFillColorDefaultBrush"); Children.Add(_back); _note.Margin = new Thickness(0, 5, 0, 0); Children.Add(_note);
            _box.DropDownOpened += (_, _) => Fill(); _box.SelectionChanged += (_, _) => { if (_filling || _box.SelectedItem is not ComboBoxItem { Tag: string id } i) return; Mics.Pick(id, (string)i.Content); MusicTools.Save(); Voice.Apply(); };
            _t.Tick += (_, _) => Paint(always); Loaded += (_, _) => { Fill(); _t.Start(); }; Unloaded += (_, _) => _t.Stop();
        }
        private void Fill()
        {
            _filling = true; string now = MusicTools.Current.Mic ?? "", name = MusicTools.Current.MicName ?? ""; List<(string Id, string Name)> all = MusicTools.Mic.Devices(); _box.Items.Clear();
            if (now.Length > 0 && all.All(d => d.Id != now)) { int same = name.Length > 0 ? all.FindIndex(d => d.Name == name) : -1; if (same >= 0) now = all[same].Id; else all.Insert(0, (now, name.Length > 0 ? $"{name} (unplugged)" : "The one you picked (unplugged)")); }
            foreach ((string id, string n) in all) _box.Items.Add(new ComboBoxItem { Content = n, Tag = id, IsSelected = id == now }); if (_box.SelectedIndex < 0) _box.SelectedIndex = 0; _filling = false;
        }
        private void Paint(bool always)
        {
            bool on = Voice.On; _back.Visibility = on || always ? Visibility.Visible : Visibility.Collapsed; int l = on ? Voice.Level : 0; _fill.Width = Math.Max(0, _back.ActualWidth * l / 100); _fill.SetResourceReference(Border.BackgroundProperty, Voice.Talking ? "SystemFillColorSuccessBrush" : "TextFillColorTertiaryBrush");
            string n = !on ? always ? Voice.Status : "" : Voice.Trouble is { Length: > 0 } t ? t : Voice.Talking ? "Hears you" : "Quiet. Say something, the bar should turn green."; if (_note.Text != n) _note.Text = n;
        }
    }
}
