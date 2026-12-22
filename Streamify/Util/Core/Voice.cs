using NAudio.CoreAudioApi;
using NAudio.Wave;
using Streamify.Util.Core.Actions;
using Streamify.Util.General;
using Streamify.Views.WPFUI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Streamify.Util.Core
{
    /// <summary>
    /// Runs things by voice: "Streamify, skip this song". Windows' own offline speech recognition does the listening, and it only
    /// knows the sentences on the list, so it can't write down anything else. Nothing is recorded and nothing leaves the PC.
    /// </summary>
    internal static class Voice
    {
        public sealed record Phrase(string Say, string Does, Action Run);

        private static readonly object Gate = new();
        private static SpeechRecognitionEngine _engine;
        private static WasapiCapture _mic;
        private static MicStream _stream;
        private static Dictionary<string, Phrase> _known = [];
        private static string _loaded = "";
        private static Timer _again;

        /// <summary>What it's doing, for the page.</summary>
        public static string Status { get; private set; } = "";
        public static string LastHeard { get; private set; } = "";
        public static bool On => _engine != null;
        public static event Action Changed;
        private static void Tell() => Application.Current?.Dispatcher.BeginInvoke(() => Changed?.Invoke());

        /// <summary>Everything that can be said, with the sounds, counters, timers, lists and Actions of this streamer. On the UI thread.</summary>
        public static List<Phrase> Phrases()
        {
            List<Phrase> l = [];
            void Add(string does, Action run, params string[] says) { foreach (string s in says) if (Plain(s) is { Length: > 1 } p && l.All(x => x.Say != p)) l.Add(new Phrase(p, does, run)); }
            Add("Skip the song", () => _ = PlayerControls.SkipAsync(), "skip", "skip this song", "skip this", "next song");
            Add("Go back a song", () => _ = PlayerControls.PreviousAsync(), "previous song", "go back a song");
            Add("Pause", () => _ = PlayerControls.PlayAsync(false), "pause", "pause the music", "stop the music");
            Add("Play", () => _ = PlayerControls.PlayAsync(true), "play the music", "resume the music", "resume");
            Add("Louder", () => _ = Louder(10), "louder", "turn it up", "music up");
            Add("Quieter", () => _ = Louder(-10), "quieter", "turn it down", "music down");
            foreach ((int n, string w) in new[] { (10, "ten"), (20, "twenty"), (30, "thirty"), (40, "forty"), (50, "fifty"), (60, "sixty"), (70, "seventy"), (80, "eighty"), (90, "ninety"), (100, "one hundred") }) Add($"Volume {n}", () => _ = PlayerControls.SetVolumeAsync(n), $"volume {w}");
            Add("Fade the music out or in", () => _ = MusicTools.FadeAsync(), "fade the music", "fade out", "fade in");
            Add("Keep this song in favorites", () => { if (!Favorites.HasCurrent) Favorites.ToggleCurrent(); }, "keep this song", "I like this song", "save this song");
            Add("Post the song in chat", () => _ = PlayerControls.PostSongAsync(), "what song is this", "post the song");
            Add("Open song requests", () => { if (!PlayerControls.RequestsOpen) _ = PlayerControls.ToggleRequestsAsync(); }, "open requests", "open song requests");
            Add("Close song requests", () => { if (PlayerControls.RequestsOpen) _ = PlayerControls.ToggleRequestsAsync(); }, "close requests", "close song requests");
            Add("Approve the oldest request", () => _ = Approvals.ApproveAsync(Approvals.Waiting.FirstOrDefault()), "approve it", "approve the request");
            Add("Decline the oldest request", () => _ = Approvals.DeclineAsync(Approvals.Waiting.FirstOrDefault()), "decline it", "decline the request");
            Add("Mark this moment", () => Moments.Mark("Marked by voice"), "mark that", "mark this", "remember that", "clip that");
            Add("Start a boss fight", Boss.Start, "start a boss fight", "bring out the boss");
            Add("Start bingo", () => Bingo.Start(), "start bingo", "new bingo board");
            string[] nums = ["one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen"];
            for (int i = 0; i < nums.Length; i++) { int n = i; Add($"Tick bingo square {i + 1}", () => Bingo.Tick(n, true), $"bingo square {nums[i]}"); }
            Add("Start name that tune", NameTune.Start, "start name that tune", "start the music quiz");
            Add("End name that tune", () => NameTune.Stop(), "end name that tune", "end the music quiz");
            Add("Stop every sound", () => Soundboard.Stop(), "stop the sounds", "be quiet");
            foreach (Counter c in Counters.Data.Counters)
            {
                string one = Regex.Replace(c.Name, "s$", "", RegexOptions.IgnoreCase);
                Add($"{c.Name} up", () => Counters.Add(c, c.Step), $"add a {one}", $"add one to {c.Name}", $"{c.Name} up");
                Add($"{c.Name} down", () => Counters.Add(c, -c.Step), $"take away a {one}", $"{c.Name} down");
            }
            foreach (Clock c in Counters.Data.Clocks) { Add($"Start {c.Name}", () => Counters.Do(c, "start"), $"start {c.Name}"); Add($"Pause {c.Name}", () => Counters.Do(c, "pause"), $"pause {c.Name}"); }
            foreach (SoundPad p in Soundboard.Data.Pads) Add($"Play {p.Name}", () => _ = Soundboard.Play(p), $"play {p.Name}");
            foreach (string f in Favorites.Lists) Add($"Queue a song from {f}", () => _ = Dj.QueueFrom(f), $"play something from {f}", $"play something {f}");
            foreach (StreamAction a in ActionEngine.Data.Actions.Where(a => a.Enabled))
                foreach (string say in a.Triggers.Where(t => t.Kind == "voice").SelectMany(t => (t.Value ?? "").Split(','))) Add(a.Name, () => ActionEngine.Fire("voice", new Dictionary<string, string> { ["said"] = Plain(say) }), say);
            Add("Let chat vote on the next song", () => NextVote.Start(), "let chat pick", "start a song vote");
            foreach (StreamAction a in ActionEngine.Data.Actions.Where(a => a.Enabled)) Add($"Run {a.Name}", () => ActionEngine.RunByName(a.Name, null, "By voice"), $"run {a.Name}");
            return l;
        }

        private static async Task Louder(int by) { int now = await PlayerControls.GetVolumeAsync() ?? 50; await PlayerControls.SetVolumeAsync(Math.Clamp(now + by, 0, 100)); }

        // the recognizer reads words, so a name keeps only its letters and digits: "BRB scene!" becomes "BRB scene"
        internal static string Plain(string s) => Regex.Replace(Regex.Replace(s ?? "", @"[^\p{L}\p{Nd}' ]", " "), @"\s+", " ").Trim();

        /// <summary>Starts, stops or restarts to match the settings. Cheap when nothing changed. On the UI thread.</summary>
        public static void Apply()
        {
            CoHostSettings s = CoHost.Current;
            List<Phrase> all = s.Voice ? Phrases() : [];
            string wake = Plain(s.Wake); if (wake.Length < 2) wake = "Streamify";
            string want = s.Voice ? $"{wake}|{MusicTools.Current.Mic}|{string.Join("|", all.Select(p => p.Say))}" : "";
            Task.Run(() => { lock (Gate) { if (want == _loaded) return; _loaded = want; Close(); if (want.Length > 0) Open(wake, all); } Tell(); });
        }

        public static void Stop() { lock (Gate) { _loaded = ""; Close(); } }

        private static void Close()
        {
            _again?.Dispose(); _again = null;
            SpeechRecognitionEngine e = _engine; _engine = null; Status = "";
            _stream?.End(); // lets the engine out of its read before it's told to stop
            try { if (_mic != null) { _mic.StopRecording(); _mic.Dispose(); } } catch { }
            _mic = null; _stream = null;
            try { if (e != null) { e.RecognizeAsyncCancel(); e.Dispose(); } } catch (Exception ex) { Logger.Debug(LogSource.Core, $"Voice: {ex.Message}"); }
        }

        private static void Open(string wake, List<Phrase> phrases)
        {
            try
            {
                RecognizerInfo r = SpeechRecognitionEngine.InstalledRecognizers().OrderByDescending(x => x.Culture.Name == "en-US").ThenByDescending(x => x.Culture.TwoLetterISOLanguageName == "en").FirstOrDefault();
                if (r == null || r.Culture.TwoLetterISOLanguageName != "en") { Status = "Windows is missing its English speech pack. Add it in Windows Settings, Time and language, Speech, then switch this off and on."; return; }

                _known = phrases.ToDictionary(p => p.Say, StringComparer.OrdinalIgnoreCase);
                GrammarBuilder b = new() { Culture = r.Culture }; b.Append(wake); b.Append(new Choices(phrases.Select(p => p.Say).ToArray()));
                SpeechRecognitionEngine e = new(r) { EndSilenceTimeout = TimeSpan.FromMilliseconds(250), EndSilenceTimeoutAmbiguous = TimeSpan.FromMilliseconds(500) };
                e.LoadGrammar(new Grammar(b) { Name = "commands" });
                e.SpeechRecognized += OnHeard;

                using MMDeviceEnumerator devices = new(); MMDevice device = null; string id = MusicTools.Current.Mic ?? "";
                if (id.Length > 0) try { device = devices.GetDevice(id); if (device.State != DeviceState.Active) device = null; } catch { }
                device ??= devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
                _mic = new WasapiCapture(device, true, 60); MicStream stream = _stream = new MicStream(_mic.WaveFormat);
                _mic.DataAvailable += (_, d) => stream.Add(d.Buffer, d.BytesRecorded);
                _mic.RecordingStopped += (x, _) => { if (ReferenceEquals(x, _mic)) Later(3000); }; // unplugged, or another program took it over
                _mic.StartRecording();
                e.SetInputToAudioStream(stream, new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
                e.RecognizeAsync(RecognizeMode.Multiple);
                _engine = e; Status = $"Listening. Say \"{wake}\" first, then what you want.";
                Logger.Info(LogSource.Core, $"Voice control is on with {phrases.Count} phrases.");
            }
            catch (Exception ex)
            {
                Logger.Warning(LogSource.Core, $"Voice control: {ex.Message}"); Close();
                Status = "Streamify can't hear a microphone. Check that one is plugged in, and that Windows lets desktop apps use it (Settings, Privacy, Microphone).";
                Later(15_000);
            }
        }
        private static void Later(int ms) { _again?.Dispose(); _again = new Timer(_ => { _loaded = ""; Application.Current?.Dispatcher.BeginInvoke(Apply); }, null, ms, Timeout.Infinite); }

        private static void OnHeard(object sender, SpeechRecognizedEventArgs e)
        {
            CoHostSettings s = CoHost.Current; string wake = Plain(s.Wake); if (wake.Length < 2) wake = "Streamify";
            string say = e.Result.Text; if (say.StartsWith(wake, StringComparison.OrdinalIgnoreCase)) say = say[wake.Length..].Trim();
            if (!_known.TryGetValue(say, out Phrase p)) return;
            // every word has to be likely, or a sentence that only starts right would count
            float sure = Math.Min(e.Result.Confidence, e.Result.Words.Count > 0 ? e.Result.Words.Average(w => w.Confidence) : 1);
            bool yes = sure >= s.Sure / 100f;
            Logger.Info(LogSource.Core, $"Voice: {(yes ? "" : "not sure enough, ")}\"{say}\" ({sure:0.00})");
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                LastHeard = yes ? $"Heard \"{say}\" at {DateTime.Now:h:mm:ss tt}." : $"Maybe \"{say}\", but it wasn't sure enough.";
                Changed?.Invoke();
                if (!yes) return;
                if (s.VoicePop) PopUpWindow.Show("Heard you", p.Does, "", null);
                ActionEngine.AddFeed("🎙", p.Does, "by voice");
                try { p.Run(); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"By voice, {p.Does}: {ex.Message}"); }
            });
        }

        /// <summary>The microphone as 16 kHz mono, the way the recognizer wants it. Reading waits until there's enough.</summary>
        internal sealed class MicStream(WaveFormat from) : Stream
        {
            private readonly Queue<byte> _q = new(); private bool _end; private double _pos, _sum; private int _n;

            public void Add(byte[] data, int count)
            {
                int bytes = from.BitsPerSample / 8, ch = from.Channels; bool isFloat = from.Encoding == WaveFormatEncoding.IeeeFloat || bytes == 4;
                double step = 16000.0 / from.SampleRate;
                lock (_q)
                {
                    for (int i = 0; i + bytes * ch <= count; i += bytes * ch)
                    {
                        double v = 0;
                        for (int c = 0; c < ch; c++) { int o = i + c * bytes; v += isFloat ? BitConverter.ToSingle(data, o) : bytes == 2 ? BitConverter.ToInt16(data, o) / 32768.0 : ((data[o] << 8 | data[o + 1] << 16 | data[o + 2] << 24) >> 8) / 8388608.0; }
                        _sum += v / ch; _n++; _pos += step;
                        if (_pos < 1) continue; // average the samples that fall into one, which also takes the highest notes out
                        _pos -= 1; short s = (short)Math.Clamp(_sum / _n * 32767, short.MinValue, short.MaxValue); _sum = 0; _n = 0;
                        _q.Enqueue((byte)s); _q.Enqueue((byte)(s >> 8));
                    }
                    while (_q.Count > 32000 * 5) _q.Dequeue(); // never more than five seconds behind
                    Monitor.PulseAll(_q);
                }
            }
            public void End() { lock (_q) { _end = true; Monitor.PulseAll(_q); } }
            public override int Read(byte[] buffer, int offset, int count)
            {
                lock (_q)
                {
                    while (_q.Count < count && !_end) Monitor.Wait(_q, 1000);
                    if (_end) return 0;
                    for (int i = 0; i < count; i++) buffer[offset + i] = _q.Dequeue();
                    return count;
                }
            }
            public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
            public override long Length => -1; public override long Position { get => 0; set { } }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => 0;
            public override void SetLength(long value) { }
            public override void Write(byte[] buffer, int offset, int count) { }
        }
    }
}
