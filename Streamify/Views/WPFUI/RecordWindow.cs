using NAudio.CoreAudioApi;
using NAudio.Wave;
using Streamify.Util.Core;
using Streamify.Util.General;
using Streamify.Views.WPFUI.Pages;
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace Streamify.Views.WPFUI
{
    /// <summary>Records a sound from the microphone for the soundboard. It only records between Record and Stop, and stays on this PC.</summary>
    internal sealed class RecordWindow : FluentWindow
    {
        private readonly TextBlock _note = new() { TextWrapping = TextWrapping.Wrap, FontSize = 14 };
        private readonly Button _rec = new() { Content = "Record", Appearance = ControlAppearance.Primary }, _listen = new() { Content = "Listen", IsEnabled = false, Margin = new Thickness(8, 0, 0, 0) }, _add = new() { Content = "Add to soundboard", IsEnabled = false, Margin = new Thickness(8, 0, 0, 0) };
        private readonly TextBox _name = new() { PlaceholderText = "Name it", Margin = new Thickness(0, 12, 0, 0) };
        private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(100) };
        private readonly string _file = Path.Combine(Path.GetTempPath(), $"streamify-{Guid.NewGuid():N}.wav");
        private WasapiCapture _mic; private WaveFileWriter _writer; private DateTime _since;
        private readonly object _gate = new();

        public RecordWindow()
        {
            Title = "Record a sound"; Width = 440; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.None; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            _note.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
            _note.Text = "Press Record and make some noise. Up to a minute.";
            StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0), Children = { _rec, _listen, _add } };
            Content = new StackPanel { Children = { new TitleBar { Title = "Record a sound", ShowMaximize = false, ShowMinimize = false }, new StackPanel { Margin = new Thickness(24, 12, 24, 24), Children = { _note, _name, buttons } } } };
            ThemeHandler.ApplyTheme(); KeyWindow.Snug(this);
            _rec.Click += (_, _) => { if (_mic == null) Begin(); else Finish(); };
            _listen.Click += (_, _) => { if (Soundboard.IsPlaying(Soundboard.Preview)) Soundboard.Stop(Soundboard.Preview); else _ = Soundboard.PlayFile(Soundboard.Preview, "Your recording", _file, 100); };
            _add.Click += (_, _) => Add();
            _clock.Tick += (_, _) => { double s = (DateTime.UtcNow - _since).TotalSeconds; _note.Text = $"Recording… {s:0.0} s"; if (s >= 60) Finish(); };
            Closed += (_, _) => { Finish(); Soundboard.Stop(Soundboard.Preview); try { File.Delete(_file); } catch { } };
        }

        private void Begin()
        {
            Soundboard.Stop(Soundboard.Preview);
            try
            {
                using MMDeviceEnumerator all = new();
                MMDevice device = null; string id = MusicTools.Current.Mic ?? ""; // the same mic as Music tools
                if (id.Length > 0) try { device = all.GetDevice(id); if (device.State != DeviceState.Active) device = null; } catch { }
                device ??= all.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
                _mic = new WasapiCapture(device, true, 60);
                _writer = new WaveFileWriter(_file, _mic.WaveFormat.AsStandardWaveFormat());
                _mic.DataAvailable += (_, e) => { lock (_gate) _writer?.Write(e.Buffer, 0, e.BytesRecorded); };
                _mic.StartRecording();
            }
            catch (Exception ex)
            {
                Logger.Warning(LogSource.Core, $"Recording a sound: {ex.Message}");
                try { _writer?.Dispose(); _mic?.Dispose(); } catch { }
                _writer = null; _mic = null;
                _note.Text = "Streamify can't hear a microphone. Check that one is plugged in, and that Windows lets desktop apps use it (Settings, Privacy, Microphone).";
                return;
            }
            _since = DateTime.UtcNow; _rec.Content = "Stop"; _listen.IsEnabled = _add.IsEnabled = false; _clock.Start();
        }

        private void Finish()
        {
            if (_mic == null) return;
            _clock.Stop();
            try { _mic.StopRecording(); } catch { }
            lock (_gate) { try { _writer.Dispose(); } catch { } _writer = null; }
            try { _mic.Dispose(); } catch { }
            _mic = null; _rec.Content = "Record again"; _listen.IsEnabled = _add.IsEnabled = true;
            _note.Text = $"Got {(DateTime.UtcNow - _since).TotalSeconds:0.0} seconds. Listen, add it, or record again. You can trim it afterward.";
        }

        private void Add()
        {
            Soundboard.Stop(Soundboard.Preview);
            try { Soundboard.Add(_file, string.IsNullOrWhiteSpace(_name.Text) ? $"Recording {DateTime.Now:h.mm tt}" : _name.Text, SoundboardPage.NextColor); Soundboard.Save(); Close(); }
            catch (Exception ex) { _note.Text = SoundFinder.Why(ex); }
        }
    }
}
