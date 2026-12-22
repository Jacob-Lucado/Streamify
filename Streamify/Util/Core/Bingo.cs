using Newtonsoft.Json;
using Streamify.Util.Core.Actions;
using Streamify.Util.Core.Twitch;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;

namespace Streamify.Util.Core
{
    /// <summary>When is empty for one the streamer ticks, or what ticks it by itself: "raid", "sub", "cheer", "follow", "request", "hype", "boss" or "counter:Deaths".</summary>
    internal sealed class Square { public string Text { get; set; } = ""; public string When { get; set; } = ""; [JsonIgnore] public bool Own => string.IsNullOrEmpty(When); }
    internal sealed class Cell { public string Text { get; set; } = ""; public string When { get; set; } = ""; public bool On { get; set; } }
    internal sealed class Board
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N"); public int Size { get; set; } = 4; public DateTime Started { get; set; } = DateTime.Now; public List<Cell> Cells { get; set; } = [];
        /// <summary>The square each viewer is waiting on.</summary>
        public Dictionary<string, int> Calls { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Who called each ticked square before it happened.</summary>
        public Dictionary<int, List<string>> Right { get; set; } = [];
        public List<int> Line { get; set; } = []; public List<string> Winners { get; set; } = [];
    }
    internal sealed class BingoFile { public int Size { get; set; } = 4; public bool Again { get; set; } public int Played { get; set; } public List<Square> Squares { get; set; } public Board Now { get; set; } }

    /// <summary>
    /// Stream bingo: a board on stream with things that could happen. Chat calls squares with "!bingo 7", and everyone who called one
    /// in the finished line wins. Kept in bingo.json, so a board survives a restart. On the UI thread.
    /// </summary>
    internal static class Bingo
    {
        public static readonly (string Id, string Text)[] Whens = [("", "I tick it myself"), ("raid", "Somebody raids"), ("sub", "Somebody subs"), ("cheer", "Somebody cheers"), ("follow", "A new follower"), ("request", "A song request"), ("hype", "Chat goes wild"), ("boss", "Chat beats a boss")];
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "bingo.json");
        private static BingoFile _d; private static DateTime _sent, _clear, _told;

        public static BingoFile Data
        {
            get
            {
                if (_d != null) return _d;
                try { if (File.Exists(FilePath)) _d = JsonConvert.DeserializeObject<BingoFile>(File.ReadAllText(FilePath)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read bingo.json: {ex.Message}"); try { File.Copy(FilePath, FilePath + ".broken", true); } catch { } }
                _d ??= new BingoFile(); _d.Squares ??= Starter();
                // yesterday's board is over, and so is one that had its bingo
                if (_d.Now != null && (DateTime.Now - _d.Now.Started > TimeSpan.FromHours(12) || _d.Now.Line.Count > 0 || _d.Now.Cells.Count != _d.Now.Size * _d.Now.Size)) _d.Now = null;
                if (_d.Now != null) _d.Now.Calls = new Dictionary<string, int>(_d.Now.Calls, StringComparer.OrdinalIgnoreCase);
                return _d;
            }
        }
        public static void Save()
        {
            try { File.WriteAllText(FilePath + ".tmp", JsonConvert.SerializeObject(Data, Formatting.Indented)); File.Move(FilePath + ".tmp", FilePath, true); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save bingo.json: {ex.Message}"); }
        }
        public static List<Square> Starter() =>
        [
            .. new[] { "Says \"one more try\"", "Blames the lag", "Gets lost", "Forgets they're muted", "Wins on the first try", "Jumps at a noise", "Falls off something", "Says \"this is easy\"", "Reads chat instead of playing", "Sings along", "Loses their train of thought", "Talks to an enemy", "Takes a wrong turn", "Drinks something", "Laughs until it hurts" }.Select(t => new Square { Text = t }),
            new() { Text = "A raid", When = "raid" }, new() { Text = "A new sub", When = "sub" }, new() { Text = "Someone cheers", When = "cheer" }, new() { Text = "A new follower", When = "follow" }, new() { Text = "Chat goes wild", When = "hype" }, new() { Text = "Chat beats a boss", When = "boss" }
        ];

        public static bool On => Data.Now is { Line.Count: 0 };
        public static string Said { get; private set; } = "";
        private static void Tell() { Save(); Stage.Soon(); _sent = DateTime.UtcNow; Crowd.Tell(); }

        public static bool Start()
        {
            if (On) return false;
            int size = Data.Size == 3 ? 3 : 4; List<Square> can = Data.Squares.Where(s => s.Text.Trim().Length > 0).DistinctBy(s => s.Text.Trim(), StringComparer.OrdinalIgnoreCase).OrderBy(_ => Random.Shared.Next()).ToList();
            if (can.Count < size * size) { Said = $"This board needs {size * size} squares, and you have {can.Count}. Press Edit squares to add some."; Crowd.Tell(); return false; }
            _clear = default; Data.Now = new Board { Size = size, Cells = can.Take(size * size).Select(s => new Cell { Text = s.Text.Trim(), When = s.When ?? "" }).ToList() }; Said = "";
            _ = TwitchHandler.SayInChatAsync($"🎯 Stream bingo! Type !bingo and a number from 1 to {size * size} to call what happens next. If your square is in the first full line, you win."); ActionEngine.AddFeed("🎯", "Bingo started", $"{size} by {size}");
            Tell(); return true;
        }
        public static void Stop() { if (Data.Now == null) return; Data.Now = null; _clear = default; Said = ""; Tell(); }

        /// <summary>Ticks a square, or takes the tick back. Numbers start at 0.</summary>
        public static void Tick(int i, bool? to = null)
        {
            if (!On || i < 0 || i >= Data.Now.Cells.Count) return;
            Board b = Data.Now; Cell c = b.Cells[i]; bool on = to ?? !c.On; if (c.On == on) return;
            c.On = on;
            if (!on) { if (b.Right.Remove(i, out List<string> back)) foreach (string u in back) b.Calls.TryAdd(u, i); Tell(); return; }
            List<string> right = b.Calls.Where(x => x.Value == i).Select(x => x.Key).ToList(); foreach (string u in right) b.Calls.Remove(u);
            b.Right[i] = right; ActionEngine.AddFeed("🎯", c.Text, right.Count > 0 ? $"called by {Names(right)}" : "nobody called it");
            List<int> line = Lines(b.Size).FirstOrDefault(l => l.All(n => b.Cells[n].On));
            if (line == null) { if (right.Count > 0) _ = TwitchHandler.SayInChatAsync($"🎯 \"{c.Text}\" happened! Called by {Names(right)}. Call your next one with !bingo and a number."); Tell(); return; }
            b.Line = line; b.Winners = line.SelectMany(n => b.Right.GetValueOrDefault(n) ?? []).GroupBy(x => x, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();
            foreach (string w in b.Winners) Fans.Did(w, f => f.Bingos++);
            Data.Played++; Said = b.Winners.Count > 0 ? $"Bingo! {Names(b.Winners)} won." : "Bingo! Nobody called a square in that line.";
            _ = TwitchHandler.SayInChatAsync(b.Winners.Count > 0 ? $"🎉 BINGO! {Names(b.Winners)} called it!" : "🎉 BINGO! Nobody saw it coming."); Moments.Note("Bingo"); _clear = DateTime.UtcNow.AddSeconds(15);
            Tell(); ActionEngine.Fire("bingo", new Dictionary<string, string> { ["user"] = b.Winners.FirstOrDefault() ?? "", ["winners"] = Names(b.Winners), ["count"] = b.Winners.Count.ToString() });
        }
        private static string Names(List<string> n) => n.Count <= 5 ? string.Join(", ", n) : string.Join(", ", n.Take(5)) + $" and {n.Count - 5} more";
        internal static IEnumerable<List<int>> Lines(int s)
        {
            IEnumerable<int> r = Enumerable.Range(0, s);
            foreach (int i in Enumerable.Range(0, s)) { yield return r.Select(x => i * s + x).ToList(); yield return r.Select(x => x * s + i).ToList(); }
            yield return r.Select(x => x * s + x).ToList(); yield return r.Select(x => x * s + s - 1 - x).ToList();
        }

        public static void OnChat(string user, string message, bool staff)
        {
            if (!On || !message.StartsWith("!bingo", StringComparison.OrdinalIgnoreCase) || message.Length > 6 && message[6] != ' ') return;
            string[] w = message[6..].Split(' ', StringSplitOptions.RemoveEmptyEntries); Board b = Data.Now;
            // "!bingo mark 7" from a mod ticks it
            if (staff && w.Length == 2 && w[0].Equals("mark", StringComparison.OrdinalIgnoreCase) && int.TryParse(w[1], out int m)) { Tick(m - 1, true); return; }
            if (w.Length > 0 && int.TryParse(w[0], out int n) && n >= 1 && n <= b.Cells.Count)
            {
                if (!b.Cells[n - 1].On) { b.Calls[user] = n - 1; Tell(); return; }
                Say($"@{user} number {n} already happened. Pick another one.");
            }
            else Say($"🎯 Type !bingo and a number from 1 to {b.Cells.Count}. You can change it until it happens.");
        }
        private static void Say(string t) { if (DateTime.UtcNow - _told < TimeSpan.FromSeconds(8)) return; _told = DateTime.UtcNow; _ = TwitchHandler.SayInChatAsync(t); }

        /// <summary>Something an Action could react to. From any thread.</summary>
        public static void OnEvent(string kind, Dictionary<string, string> a)
        {
            string when = kind switch { "raid" or "cheer" or "follow" or "request" => kind, "sub" or "resub" or "giftsub" => "sub", "bosswon" => "boss", "mood" when a.GetValueOrDefault("mood") == "hype" => "hype", _ => null };
            if (when != null) Application.Current?.Dispatcher.BeginInvoke(() => Happened(when));
        }
        public static void Happened(string when) { if (On) Tick(Data.Now.Cells.FindIndex(c => !c.On && c.When.Equals(when, StringComparison.OrdinalIgnoreCase)), true); }

        public static void EverySecond()
        {
            if (_clear != default && DateTime.UtcNow >= _clear) { _clear = default; Data.Now = null; Tell(); if (Data.Again) Start(); }
            // the site lets go of what's on stream after ten minutes without a word
            if (On && DateTime.UtcNow - _sent > TimeSpan.FromMinutes(4)) { _sent = DateTime.UtcNow; Stage.Soon(); }
        }

        public static object State()
        {
            if (Data.Now is not { } b) return null;
            int[] n = new int[b.Cells.Count]; foreach (int c in b.Calls.Values) if (c >= 0 && c < n.Length) n[c]++;
            return new { id = b.Id, size = b.Size, cells = b.Cells.Select((c, i) => new { t = c.Text, on = c.On, n = n[i] }), line = b.Line, won = b.Winners.Take(4) };
        }
    }
}
