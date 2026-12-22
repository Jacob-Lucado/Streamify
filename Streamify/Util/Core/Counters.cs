using Newtonsoft.Json;
using Streamify.Util.Core.Actions;
using Streamify.Util.General;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Streamify.Util.Core
{
    /// <summary>A number that goes up and down: deaths, wins, coffees.</summary>
    internal sealed class Counter
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "Deaths";
        public int Value { get; set; }
        public int Step { get; set; } = 1;
        /// <summary>What shows on stream. {n} is the number.</summary>
        public string Text { get; set; } = "";
        /// <summary>The OBS text source that shows it. Empty is none.</summary>
        public string Obs { get; set; } = "";
        public string Command { get; set; } = "";
        public string UpKey { get; set; } = "";
        public string DownKey { get; set; } = "";
        public bool ResetOnLive { get; set; }

        [JsonIgnore] public string Shown => (string.IsNullOrWhiteSpace(Text) ? "{n}" : Text).Replace("{n}", Value.ToString("N0"));
    }

    /// <summary>A countdown or a stopwatch.</summary>
    internal sealed class Clock
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "Starting soon";
        /// <summary>Counts up from zero instead of down.</summary>
        public bool Up { get; set; }
        public int Seconds { get; set; } = 300;
        /// <summary>What shows on stream. {t} is the time.</summary>
        public string Text { get; set; } = "";
        /// <summary>What shows when a countdown is over.</summary>
        public string EndText { get; set; } = "";
        public string Obs { get; set; } = "";
        public string Key { get; set; } = "";
        /// <summary>The Action to run when a countdown is over.</summary>
        public string Action { get; set; } = "";

        /// <summary>When it was started, or null while it's paused. With Banked it survives a restart.</summary>
        public DateTime? Since { get; set; }
        public double Banked { get; set; }
        public bool Done { get; set; }

        [JsonIgnore] public bool Running => Since != null;
        [JsonIgnore] public double Passed => Banked + (Since is DateTime s ? Math.Max(0, (DateTime.UtcNow - s).TotalSeconds) : 0);
        [JsonIgnore] public double Left => Math.Max(0, Seconds - Passed);
        [JsonIgnore] public string Time { get { TimeSpan t = TimeSpan.FromSeconds(Up ? Math.Floor(Passed) : Math.Ceiling(Left)); return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{t.Minutes}:{t:ss}"; } }
        [JsonIgnore] public string Shown => Done && !string.IsNullOrWhiteSpace(EndText) ? EndText : (string.IsNullOrWhiteSpace(Text) ? "{t}" : Text).Replace("{t}", Time);
    }

    internal sealed class CountersFile { public List<Counter> Counters { get; set; } = []; public List<Clock> Clocks { get; set; } = []; }

    /// <summary>
    /// Counters and timers for the stream. Each one can show in an OBS text source, always sits in its own text file in the
    /// counters folder, and can be run from the page, a shortcut, chat or an Action. Kept in counters.json. Use it on the UI thread.
    /// </summary>
    internal static class Counters
    {
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "counters.json");
        public static string Folder => Path.Combine(AppPaths.GetDataDirectory(), "counters");
        private static CountersFile _data;
        private static DispatcherTimer _tick;
        private static readonly Dictionary<string, string> Written = []; // what each one's file and OBS source say now
        private static readonly ConcurrentDictionary<string, DateTime> Said = new();
        public static event Action Changed;
        /// <summary>A timer moved on or a counter changed. Only the numbers need drawing again.</summary>
        public static event Action Ticked;
        /// <summary>Why a text didn't reach OBS, or empty.</summary>
        public static string ObsProblem { get; private set; } = "";

        public static CountersFile Data
        {
            get
            {
                if (_data != null) return _data;
                try { if (File.Exists(FilePath)) _data = JsonConvert.DeserializeObject<CountersFile>(File.ReadAllText(FilePath)); }
                catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read counters.json: {ex.Message}"); try { File.Copy(FilePath, FilePath + ".broken", true); } catch { } }
                _data ??= new CountersFile(); _data.Counters ??= []; _data.Clocks ??= [];
                return _data;
            }
        }

        public static void Save(bool keys = false, bool onlyNumber = false)
        {
            try { File.WriteAllText(FilePath + ".tmp", JsonConvert.SerializeObject(Data, Formatting.Indented)); File.Move(FilePath + ".tmp", FilePath, true); }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save counters.json: {ex.Message}"); }
            if (keys) Hotkeys.Register();
            Write(); Watch(); (onlyNumber ? Ticked : Changed)?.Invoke();
        }

        public static void Start()
        {
            // a countdown that ran out while Streamify was closed is simply over, without setting anything off now
            foreach (Clock c in Data.Clocks.Where(c => c.Running && !c.Up && c.Left <= 0)) { c.Banked = c.Seconds; c.Since = null; c.Done = true; }
            Write(); Watch();
            Obs.StatusChanged += _ => Application.Current?.Dispatcher.BeginInvoke(() => { bool on = Obs.Connected; if (on && !_obsOn) Again(); if (on != _obsOn) { _obsOn = on; Changed?.Invoke(); } });
            _obsOn = Obs.Connected;
        }
        private static bool _obsOn;

        private static void Watch()
        {
            if (!Data.Clocks.Any(c => c.Running)) { _tick?.Stop(); return; }
            if (_tick == null) { _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) }; _tick.Tick += (_, _) => Tick(); }
            _tick.Start();
        }

        private static void Tick()
        {
            foreach (Clock c in Data.Clocks.Where(c => c.Running && !c.Up && c.Left <= 0).ToList())
            {
                c.Banked = c.Seconds; c.Since = null; c.Done = true; Save();
                ActionEngine.AddFeed("⏱", $"{c.Name} is over");
                ActionEngine.Fire("timerdone", new Dictionary<string, string> { ["timer"] = c.Name });
                if (!string.IsNullOrWhiteSpace(c.Action)) ActionEngine.RunByName(c.Action, null, $"{c.Name} ended");
            }
            Write(); Ticked?.Invoke();
        }

        // ----- where the text goes -----

        private static void Write()
        {
            foreach (Counter c in Data.Counters) Put(c.Id, c.Name, c.Obs, c.Shown);
            foreach (Clock c in Data.Clocks) Put(c.Id, c.Name, c.Obs, c.Shown);
        }

        private static void Put(string id, string name, string obs, string text)
        {
            bool live = Obs.Connected && !string.IsNullOrWhiteSpace(obs);
            string now = $"{name}\n{(live ? obs : "")}\n{text}";
            if (Written.TryGetValue(id, out string was) && was == now) return;
            Written[id] = now;
            try { Directory.CreateDirectory(Folder); File.WriteAllText(PathOf(name), text); }
            catch (Exception ex) { Logger.Debug(LogSource.Core, $"Counter file: {ex.Message}"); } // OBS reads it at the same moment now and then; the next change writes it again
            if (live) _ = ToObs(obs.Trim(), text);
        }

        private static async Task ToObs(string source, string text)
        {
            string said = "";
            try { await Obs.Text(source, text); } catch (Exception ex) { said = $"OBS didn't take the text for \"{source}\". {ex.Message}"; }
            if (said == ObsProblem) return;
            ObsProblem = said; Application.Current?.Dispatcher.BeginInvoke(() => Changed?.Invoke());
        }

        public static string PathOf(string name) => Path.Combine(Folder, string.Concat(name.Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.') + ".txt");
        /// <summary>Sends everything to OBS again, for right after it connects.</summary>
        public static void Again() { Written.Clear(); Write(); }

        // ----- using them -----

        public static Counter Find(string name) => Data.Counters.FirstOrDefault(c => c.Name.Equals(name?.Trim(), StringComparison.OrdinalIgnoreCase));
        public static Clock FindClock(string name) => Data.Clocks.FirstOrDefault(c => c.Name.Equals(name?.Trim(), StringComparison.OrdinalIgnoreCase));

        public static void Add(Counter c, int by) { c.Value = (int)Math.Clamp((long)c.Value + by, -999_999_999, 999_999_999); Save(onlyNumber: true); if (by > 0) Bingo.Happened("counter:" + c.Name); }
        public static void Set(Counter c, int to) { c.Value = Math.Clamp(to, -999_999_999, 999_999_999); Save(onlyNumber: true); }

        /// <summary>"+", "-3", "=10", "10" or "reset". False when it makes no sense.</summary>
        public static bool Do(Counter c, string what)
        {
            what = (what ?? "").Replace(" ", "").ToLowerInvariant();
            if (what is "" or "+" or "add") Add(c, c.Step);
            else if (what is "-" or "remove") Add(c, -c.Step);
            else if (what is "reset" or "clear") Set(c, 0);
            else if (what[0] is '+' or '-' && int.TryParse(what, out int by)) Add(c, by);
            else if (int.TryParse(what.TrimStart('=').Replace("set", ""), out int to)) Set(c, to);
            else return false;
            return true;
        }

        public static void Toggle(Clock c)
        {
            if (c.Running) { c.Banked = c.Passed; c.Since = null; }
            else { if (c.Done) c.Banked = 0; c.Done = false; c.Since = DateTime.UtcNow; }
            Save();
        }
        public static void Reset(Clock c) { c.Banked = 0; c.Since = null; c.Done = false; Save(); }
        /// <summary>More or less time on a countdown, also while it runs.</summary>
        public static void More(Clock c, int seconds) { if (c.Done) { c.Done = false; c.Seconds = Math.Max(1, seconds); c.Banked = 0; } else c.Banked -= seconds; Save(); }

        /// <summary>"start", "pause", "toggle", "reset", or a number of minutes to start a countdown with.</summary>
        public static void Do(Clock c, string what)
        {
            what = (what ?? "").Trim().ToLowerInvariant();
            if (double.TryParse(what, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double min) && min > 0) { c.Seconds = (int)Math.Clamp(min * 60, 1, 360_000); c.Banked = 0; c.Since = null; c.Done = false; Toggle(c); }
            else if (what == "reset") Reset(c);
            else if (what is "pause" or "stop") { if (c.Running) Toggle(c); }
            else if (what is "" or "start") { if (!c.Running) Toggle(c); }
            else Toggle(c);
        }

        // ----- shortcuts, chat and going live -----

        public static IEnumerable<string> Combos => Data.Counters.SelectMany(c => new[] { c.UpKey, c.DownKey }).Concat(Data.Clocks.Select(c => c.Key)).Where(k => !string.IsNullOrEmpty(k));

        public static void Press(string combo)
        {
            foreach (Counter c in Data.Counters.ToList()) { if (c.UpKey == combo) Add(c, c.Step); if (c.DownKey == combo) Add(c, -c.Step); }
            foreach (Clock c in Data.Clocks.ToList()) if (c.Key == combo) Toggle(c);
        }

        /// <summary>"!deaths" says the number. Mods can add + or -, a number, or reset.</summary>
        public static void OnChat(string user, string message, bool mod, bool broadcaster)
        {
            if (message?.StartsWith('!') != true) return;
            string[] w = message.Trim().Split(' ', 2);
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                string word = w[0], rest = w.Length > 1 ? w[1].Trim() : "";
                // "!deaths+" works like "!deaths +"
                if (word.EndsWith('+') || word.EndsWith('-')) { rest = word[^1] + rest; word = word[..^1]; }
                Counter c = Data.Counters.FirstOrDefault(x => x.Command.Length > 1 && x.Command.Equals(word, StringComparison.OrdinalIgnoreCase));
                if (c == null) return;
                bool changed = rest.Length > 0 && (mod || broadcaster) && Do(c, rest);
                if (changed) ActionEngine.AddFeed("🔢", $"{user} set {c.Name} to {c.Value:N0}");
                else if (Said.TryGetValue(c.Id, out DateTime at) && DateTime.UtcNow - at < TimeSpan.FromSeconds(5)) return;
                Said[c.Id] = DateTime.UtcNow;
                _ = Twitch.TwitchHandler.SayInChatAsync($"{c.Name}: {c.Value:N0}");
            });
        }

        public static void OnLive() => Application.Current?.Dispatcher.BeginInvoke(() => { foreach (Counter c in Data.Counters.Where(c => c.ResetOnLive && c.Value != 0).ToList()) Set(c, 0); });
    }
}
