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
    /// knows the sentences on the list, so it can't write down anything else. Commands taught in the trainer are matched by VoicePrint instead. Nothing leaves the PC.
    /// </summary>
    internal static class Voice
    {
        /// <summary>As is what an own command stands for, so the pop-up can say what happened.</summary>
        public sealed record Phrase(string Say, string Does, Action Run, string As = null);
        public const string Chat = "#chat", Pop = "#popup";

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
        public static bool On => _mic != null;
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
            // the streamer's own words go before the ones that come with it
            foreach (OwnCommand o in CoHost.Current.Own)
            {
                string[] says = (o.Say ?? "").Split(',').Select(Plain).Where(x => x.Length > 1).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(); if (says.Length == 0) continue;
                string text = o.Text ?? ""; Action run = o.Does == Chat ? () => _ = Twitch.TwitchHandler.SayInChatAsync(text.Length > 450 ? text[..450] : text) : o.Does == Pop ? () => { } : l.FirstOrDefault(p => p.Does == o.Does)?.Run; if (run == null) continue;
                l.RemoveAll(p => says.Contains(p.Say, StringComparer.OrdinalIgnoreCase)); foreach (string s in says) l.Add(new Phrase(s, NameOf(o), run, o.Does is Chat or Pop ? o.Does + text : o.Does));
            }
            return l;
        }

        internal static string NameOf(OwnCommand o) => $"Your command \"{Plain((o.Say ?? "").Split(',')[0])}\"";
        private static async Task Louder(int by) { int now = await PlayerControls.GetVolumeAsync() ?? 50; await PlayerControls.SetVolumeAsync(Math.Clamp(now + by, 0, 100)); }

        // the recognizer reads words, so a name keeps only its letters and digits: "BRB scene!" becomes "BRB scene"
        internal static string Plain(string s) => Regex.Replace(Regex.Replace(s ?? "", @"[^\p{L}\p{Nd}' ]", " "), @"\s+", " ").Trim();

        /// <summary>How close to your own takes it has to be, for each setting on the page.</summary>
        private static double Loose => CoHost.Current.Sure >= 80 ? 1.15 : CoHost.Current.Sure >= 65 ? 1.25 : 1.4;
        internal static string Wake { get { string w = Plain(CoHost.Current.Wake); return w.Length < 2 ? "Streamify" : w; } }

        // ----- hold to talk -----
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        /// <summary>Holding a key takes the place of the wake word.</summary>
        public static bool Holds => CoHost.Current.Hold > 0;
        /// <summary>The words as they're said: with the wake word in front, or without it when a key does that job.</summary>
        public static string Said(string say) => Holds ? say : $"{Wake}, {say}";
        /// <summary>What was in front of the commands when they were taught.</summary>
        internal static string Lead => Holds ? "(hold)" : Wake;
        private static long _heldAt; private static bool _down;
        /// <summary>Whether the microphone counts right now. The end of a word gets a moment after the key is let go.</summary>
        private static bool Open_() { int k = CoHost.Current.Hold; if (k <= 0 || _teach != null) return true; bool down = (GetAsyncKeyState(k) & 0x8000) != 0; if (down) _heldAt = Environment.TickCount64; if (down != _down) { _down = down; Tell(); } return down || Environment.TickCount64 - _heldAt < 350; }
        public static bool Held => _down;
        public static string KeyName(int k) => k switch { 0 => "", 1 => "Left mouse button", 2 => "Right mouse button", 4 => "Middle mouse button", 5 => "Mouse button 4", 6 => "Mouse button 5", _ => System.Windows.Input.KeyInterop.KeyFromVirtualKey(k) is var x and not System.Windows.Input.Key.None ? x.ToString() : $"Key {k}" };

        private static Action<float[]> _teach; private static Boost _boost; private static VoicePrint.Cutter _cutter; private static string _openId = ""; private static long _lastData, _lastSound, _lastRun; private static bool _english;
        private static Dictionary<string, Phrase> _does = [];
        /// <summary>How loud the microphone is, 0 to 100, and whether someone is talking.</summary>
        public static int Level => _boost?.Level ?? 0;
        public static bool Talking => _cutter?.Talking == true;
        /// <summary>The microphone it's listening to right now.</summary>
        public static string MicNow { get; private set; } = "";
        public static bool CanUndo { get; private set; }

        /// <summary>While the trainer is open every sentence goes there and nothing runs. Null gives it back. On the UI thread.</summary>
        public static void Teach(Action<float[]> said) { _teach = said; Apply(); }

        /// <summary>Starts, stops or restarts to match the settings. Cheap when nothing changed. On the UI thread.</summary>
        public static void Apply()
        {
            CoHostSettings s = CoHost.Current; bool teach = _teach != null;
            List<Phrase> all = s.Voice || teach ? Phrases() : [];
            string wake = Wake, want = s.Voice || teach ? $"{wake}|{s.Hold}|{MusicTools.Current.Mic}|{teach}|{string.Join("|", all.Select(p => p.Say))}" : "";
            Task.Run(() => { lock (Gate) { if (want == _loaded) return; _loaded = want; Close(); if (want.Length > 0) Open(wake, all, teach); } Tell(); });
        }

        public static void Stop() { lock (Gate) { _loaded = ""; Close(); } }

        private static void Close()
        {
            _again?.Dispose(); _again = null;
            SpeechRecognitionEngine e = _engine; _engine = null; Status = MicNow = ""; _boost = null; _cutter = null;
            _stream?.End(); // lets the engine out of its read before it's told to stop
            try { if (_mic != null) { WasapiCapture m = _mic; _mic = null; m.StopRecording(); m.Dispose(); } } catch { }
            _mic = null; _stream = null;
            try { if (e != null) { e.RecognizeAsyncCancel(); e.Dispose(); } } catch (Exception ex) { Logger.Debug(LogSource.Core, $"Voice: {ex.Message}"); }
        }

        private static void Open(string wake, List<Phrase> phrases, bool teach)
        {
            try
            {
                using MMDeviceEnumerator devices = new(); MMDevice device = Mics.Picked(devices);
                if (device == null) { string name = MusicTools.Current.MicName; Status = $"{(name.Length > 0 ? name : "The microphone you picked")} isn't plugged in. It starts by itself when it's back, or pick another one."; Again(4000); return; }
                _known = phrases.ToDictionary(p => p.Say, StringComparer.OrdinalIgnoreCase); _does = phrases.GroupBy(p => p.Does).ToDictionary(g => g.Key, g => g.First());
                _openId = device.ID; MicNow = device.FriendlyName; _mic = new WasapiCapture(device, true, 60);
                MicStream stream = _stream = new MicStream(); MicFront front = new(_mic.WaveFormat); Boost boost = _boost = new Boost(); VoicePrint.Cutter cut = _cutter = new VoicePrint.Cutter(x => Task.Run(() => OnSaid(x)));
                _lastData = _lastSound = Environment.TickCount64;
                _mic.DataAvailable += (_, d) =>
                {
                    if (d.BytesRecorded == 0) return; _lastData = Environment.TickCount64; List<short> up = new(1000); bool sound = false, open = Open_();
                    front.Add(d.Buffer, d.BytesRecorded, v => { if (v > 2e-5f || v < -2e-5f) sound = true; float b = boost.Up(v); cut.Add(open ? v : 0); up.Add(open ? (short)(b * 32767) : (short)0); });
                    if (sound) _lastSound = _lastData; stream.Add(up);
                };
                _mic.RecordingStopped += (x, _) => { if (ReferenceEquals(x, _mic)) Again(2000); }; // unplugged, or another program took it over
                _mic.StartRecording();
                if (!teach) Windows(wake, phrases, stream);
                Status = teach ? "" : _english || Taught.Ready.Count > 0 ? Holds ? $"Ready on {MicNow}. Hold {KeyName(CoHost.Current.Hold)} and say what you want." : $"Listening on {MicNow}. Say \"{wake}\" first, then what you want." : "Windows is missing its English speech pack, so it only knows the commands you teach it. Press Teach it my voice, or add the pack in Windows Settings, Time and language, Speech.";
                Logger.Info(LogSource.Core, $"Voice control is on with {phrases.Count} phrases, {Taught.Ready.Count} of them taught.");
                _again = new Timer(_ => Watch(), null, 4000, 4000);
            }
            catch (Exception ex)
            {
                Logger.Warning(LogSource.Core, $"Voice control: {ex.Message}"); Close();
                Status = "Streamify can't hear a microphone. Check that one is plugged in, and that Windows lets desktop apps use it (Settings, Privacy, Microphone).";
                Again(10_000);
            }
        }

        // Windows' own recognizer, for everything that isn't taught
        private static void Windows(string wake, List<Phrase> phrases, MicStream stream)
        {
            _english = false; SpeechRecognitionEngine e = null;
            try
            {
                RecognizerInfo r = SpeechRecognitionEngine.InstalledRecognizers().Where(x => x.Culture.TwoLetterISOLanguageName == "en").OrderByDescending(x => x.Culture.Name == "en-US").FirstOrDefault();
                if (r == null) return;
                // it can only read English letters, so anything else needs the trainer
                static bool Reads(string s) => s.All(c => c < 128); string[] says = phrases.Select(p => p.Say).Where(Reads).ToArray(); if (!Holds && !Reads(wake) || says.Length == 0) return;
                GrammarBuilder b = new() { Culture = r.Culture }; if (!Holds) b.Append(wake); b.Append(new Choices(says));
                e = new(r) { EndSilenceTimeout = TimeSpan.FromMilliseconds(300), EndSilenceTimeoutAmbiguous = TimeSpan.FromMilliseconds(650), MaxAlternates = 4 };
                e.LoadGrammar(new Grammar(b) { Name = "commands" });
                e.SpeechRecognized += (_, a) => OnHeard(a.Result, true); e.SpeechRecognitionRejected += (_, a) => OnHeard(a.Result, false);
                e.SetInputToAudioStream(stream, new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
                e.RecognizeAsync(RecognizeMode.Multiple); _engine = e; _english = true;
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Voice, Windows speech: {ex.Message}"); try { e?.Dispose(); } catch { } }
        }

        private static void Again(int ms) { _again?.Dispose(); _again = new Timer(_ => Restart(), null, ms, Timeout.Infinite); }
        private static void Restart() { lock (Gate) _loaded = ""; Application.Current?.Dispatcher.BeginInvoke(Apply); }
        // the picked mic came back on another port, Windows moved to another default, or the sound just stopped coming
        private static void Watch()
        {
            string id = null; try { using MMDeviceEnumerator all = new(); using MMDevice d = Mics.Picked(all); id = d?.ID; } catch { }
            if (id != _openId || Environment.TickCount64 - _lastData > 8000) Restart();
        }
        /// <summary>What's wrong with the sound right now, or nothing.</summary>
        public static string Trouble => _boost == null || _mic == null ? "" : Environment.TickCount64 - _lastSound > 4000 ? "This microphone sends complete silence. Is it muted, or is it the wrong one?" : _boost.Gain > 22 ? "Your microphone is very quiet. Streamify turns it up, but turning it up in Windows works better." : "";

        // ----- putting the two listeners together -----
        private sealed record Win(Phrase P, float Sure, Phrase Or, long At);
        private static Win _win; private static VoicePrint.Match _mine; private static long _mineAt; private static VoicePrint.Take _lastTake; private static readonly object Merge = new();

        private static void OnHeard(RecognitionResult r, bool whole)
        {
            if (_teach != null || r == null) return;
            Phrase Of(string text) { string wake = Wake, say = text ?? ""; if (say.StartsWith(wake, StringComparison.OrdinalIgnoreCase)) say = say[wake.Length..].Trim(); return _known.GetValueOrDefault(say); }
            RecognizedPhrase top = whole ? r : r.Alternates.FirstOrDefault(); if (top == null || Of(top.Text) is not { } p) return;
            // every word has to be likely, or a sentence that only starts right would count
            float sure = Math.Min(top.Confidence, top.Words.Count > 0 ? top.Words.Average(w => w.Confidence) : 1); if (!whole) sure = Math.Min(sure, 0.5f);
            Phrase or = r.Alternates.Skip(1).Where(a => a.Confidence >= top.Confidence - 0.05f).Select(a => Of(a.Text)).FirstOrDefault(x => x != null && x.Does != p.Does);
            Win w = new(p, sure, or, Environment.TickCount64);
            if (Taught.Ready.Count == 0) { lock (Merge) Decide(null, w); return; }
            lock (Merge) _win = w;
            Task.Delay(900).ContinueWith(_ => { lock (Merge) { if (!ReferenceEquals(_win, w)) return; _win = null; Decide(Environment.TickCount64 - _mineAt < 2500 ? _mine : null, w); } });
        }

        private static void OnSaid(float[] x)
        {
            if (_teach is { } teach) { teach(x); return; }
            VoicePrint.Take t = VoicePrint.From(x); if (Taught.Ready.Count == 0) return;
            VoicePrint.Match m = VoicePrint.Find(t, Taught.Ready.Where(k => _does.ContainsKey(k.Does)).ToList(), Taught.Others, Loose); if (m == null) return;
            lock (Merge) { _lastTake = t; _mine = m; _mineAt = Environment.TickCount64; Win w = _win != null && _mineAt - _win.At < 2500 ? _win : null; if (!m.Yes && w == null) return; _win = null; Decide(m, w); }
        }

        private static void Decide(VoicePrint.Match m, Win w)
        {
            if (Environment.TickCount64 - _lastRun < 1500) return; // the other listener had it already
            if (m?.Yes == true && _does.TryGetValue(m.Does, out Phrase mine)) { Go(mine, mine.Say, "in your voice", true); return; }
            if (w == null) return;
            bool taught = Taught.Ready.Any(k => k.Does == w.P.Does); int sure = (int)Math.Round(w.Sure * 100);
            if (w.Sure < CoHost.Current.Sure / 100f) { if (sure >= 45) Unsure($"Sounded like \"{w.P.Say}\"", $"Only {sure}% sure, so nothing happened"); return; }
            if (w.Or != null) { Unsure($"\"{w.P.Say}\" or \"{w.Or.Say}\"?", "It could be either, so nothing happened"); return; }
            if (taught && m != null && w.P.Say == _known.Values.Where(x => x.Does == w.P.Does).MaxBy(x => x.Say.Length)?.Say && (m.Does != w.P.Does ? m.Score < Loose * 1.3 : m.Score > Loose * 1.5)) { Unsure($"Sounded like \"{w.P.Say}\"", "But not the way you taught it, so nothing happened"); return; }
            Go(w.P, w.P.Say, $"{sure}% sure", false);
        }

        private static void Unsure(string what, string why)
        {
            Logger.Info(LogSource.Core, $"Voice: {what} {why}.");
            Application.Current?.Dispatcher.BeginInvoke(() => { CanUndo = false; LastHeard = $"{what}. {why}."; Changed?.Invoke(); if (CoHost.Current.VoicePop) PopUpWindow.Show("Say that again?", what, why, null); });
        }

        private static void Go(Phrase p, string said, string how, bool mine)
        {
            _lastRun = Environment.TickCount64; Logger.Info(LogSource.Core, $"Voice: \"{said}\" ({how})");
            Application.Current?.Dispatcher.BeginInvoke(async () =>
            {
                LastHeard = $"{DateTime.Now:h:mm:ss tt}: \"{said}\", {how}. {(p.As == null ? p.Does : p.As.StartsWith(Chat) ? "Posted in chat" : p.As.StartsWith(Pop) ? "Shown on screen" : p.As)}."; CanUndo = mine && _lastTake != null; Changed?.Invoke(); ActionEngine.AddFeed("🎙", p.Does, "by voice");
                string song = PlayerControls.SongText(), ask = Approvals.Waiting.FirstOrDefault()?.Title;
                try { p.Run(); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"By voice, {p.Does}: {ex.Message}"); if (CoHost.Current.VoicePop) PopUpWindow.Show($"You said \"{said}\"", "That didn't work", p.Does, null); return; }
                if (!CoHost.Current.VoicePop) return;
                try { (string title, string more, string cover) = await Result(p, song, ask); PopUpWindow.Show($"You said \"{said}\", {how}", title, more, cover); } catch (Exception ex) { Logger.Debug(LogSource.Core, $"Voice pop-up: {ex.Message}"); }
            });
        }

        /// <summary>What it did, in words: the song it went to, the new volume, the number on the counter.</summary>
        private static async Task<(string Title, string More, string Cover)> Result(Phrase p, string before, string ask)
        {
            static (string, string) Song() { var s = GlobalObjects.CurrentSong; return (s?.Title ?? "", s?.Artists ?? ""); } static string Cover() => GlobalObjects.CurrentSong?.Albums?.FirstOrDefault()?.Url;
            string d = p.As ?? p.Does; if (d.StartsWith(Chat)) return (d[Chat.Length..], "Posted in chat", null); if (d.StartsWith(Pop)) return (d[Pop.Length..], "", null);
            if (d is "Skip the song" or "Go back a song")
            {
                for (int i = 0; i < 16 && PlayerControls.SongText() == before; i++) await Task.Delay(250); (string t, string a) = Song();
                return PlayerControls.SongText() == before || t.Length == 0 ? (d == "Skip the song" ? "Skipping" : "Going back a song", "Waiting for your player", null) : (t, $"{(d == "Skip the song" ? "Skipped to it" : "Went back to it")}{(a.Length > 0 ? ", by " + a : "")}", Cover());
            }
            if (d is "Pause" or "Play") { (string t, string a) = Song(); return (d == "Pause" ? "Music paused" : "Music playing", t.Length == 0 ? "No song showing yet. Is your player open?" : a.Length > 0 ? $"{t}, by {a}" : t, Cover()); }
            if (d is "Louder" or "Quieter" || d.StartsWith("Volume ")) { await Task.Delay(700); int? v = await PlayerControls.GetVolumeAsync(); return (v is { } n ? $"Volume {n}%" : d, d == "Louder" ? "Turned up by 10" : d == "Quieter" ? "Turned down by 10" : "Set by voice", null); }
            if (d == "Keep this song in favorites") { (string t, string a) = Song(); return ("Kept in favorites", a.Length > 0 ? $"{t}, by {a}" : t, Cover()); }
            if (d == "Post the song in chat") return ("Posted in chat", before, Cover());
            if (d is "Open song requests" or "Close song requests") { await Task.Delay(300); return (PlayerControls.RequestsOpen ? "Song requests are open" : "Song requests are closed", PlayerControls.RequestsOpen ? "Chat can request now" : "Chat can't request for now", null); }
            if (d is "Approve the oldest request" or "Decline the oldest request") return (ask == null ? "No requests are waiting" : ask, ask == null ? "Nothing to answer" : d.StartsWith("Approve") ? "Approved, it's going in the queue" : "Declined", null);
            if (Counters.Data.Counters.FirstOrDefault(c => d == $"{c.Name} up" || d == $"{c.Name} down") is { } k) return ($"{k.Name}: {k.Value}", $"{(d.EndsWith(" up") ? "Up" : "Down")} by {k.Step}", null);
            return (d, "Done", null);
        }

        /// <summary>It did the wrong thing: whatever was said last doesn't count as a command from now on. On the UI thread.</summary>
        public static void Wrong() { if (_lastTake == null) return; Taught.NotThis(_lastTake); _lastTake = null; CanUndo = false; LastHeard = "Got it. It won't fall for that one again."; Changed?.Invoke(); }

        /// <summary>The boosted sound for Windows' recognizer. Reading waits until there's enough.</summary>
        internal sealed class MicStream : Stream
        {
            private readonly Queue<byte> _q = new(); private bool _end;
            public void Add(List<short> samples)
            {
                lock (_q)
                {
                    foreach (short s in samples) { _q.Enqueue((byte)s); _q.Enqueue((byte)(s >> 8)); }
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
