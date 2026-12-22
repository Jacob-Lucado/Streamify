using Streamify.Util.Core.Actions;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace Streamify.Util.Core
{
    /// <summary>"While Elden Ring is open, play from Dark." Kind is "game" (a program's file name) or "scene" (an OBS scene).</summary>
    internal sealed class MusicRule
    {
        public string Kind { get; set; } = "game";
        public string Match { get; set; } = "";
        /// <summary>What to call it. A program's file name is often not the game's name.</summary>
        public string Name { get; set; } = "";
        public string List { get; set; } = "";
        /// <summary>Goes to a song from the list right when it starts, instead of after the one that's on.</summary>
        public bool Now { get; set; }
    }

    /// <summary>Knows which of the streamer's games are open and which OBS scene is live, for the DJ and for Actions. Use it on the UI thread.</summary>
    internal static class Follow
    {
        private static string _scene = ""; private static DateTime _asked, _scanned; private static bool _busy, _first = true;
        private static readonly HashSet<string> Open = new(StringComparer.OrdinalIgnoreCase), Known = new(StringComparer.OrdinalIgnoreCase), Missed = new(StringComparer.OrdinalIgnoreCase);
        public static MusicRule Active { get; private set; }
        public static event Action Changed;

        public static void Start() => Obs.SceneChanged += s => Application.Current?.Dispatcher.BeginInvoke(() => { _scene = s ?? ""; Check(); });

        /// <summary>"eldenring.exe", "C:\Games\eldenring.exe" and "eldenring" are the same program.</summary>
        public static string Program(string s) { s = (s ?? "").Trim().Trim('"'); s = s[(s.LastIndexOfAny(['\\', '/']) + 1)..]; return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s[..^4] : s; }

        public static void Tick()
        {
            if (!Obs.Connected) _scene = "";
            else if (_scene.Length == 0 && CoHost.Current.Rules.Any(r => r.Kind == "scene") && DateTime.UtcNow - _asked > TimeSpan.FromSeconds(15)) { _asked = DateTime.UtcNow; _ = Ask(); }
            if (_busy || DateTime.UtcNow - _scanned < TimeSpan.FromSeconds(4)) return;
            _scanned = DateTime.UtcNow;
            string[] want = CoHost.Current.Rules.Where(r => r.Kind == "game").Select(r => r.Match)
                .Concat(ActionEngine.Data.Actions.Where(a => a.Enabled).SelectMany(a => a.Triggers).Where(t => t.Kind is "gameopen" or "gameclose").Select(t => t.Value))
                .Select(Program).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (want.Length == 0) { Open.Clear(); Known.Clear(); Check(); return; }
            _busy = true; _ = Scan(want);
        }

        private static async Task Ask() { try { string s = (await Obs.Request("GetCurrentProgramScene"))?["currentProgramSceneName"]?.ToString(); if (_scene.Length == 0) _scene = s ?? ""; } catch (Exception ex) { Logger.Debug(LogSource.Core, $"OBS scene: {ex.Message}"); } }

        private static async Task Scan(string[] want)
        {
            try
            {
                HashSet<string> on = await Task.Run(() => want.Where(n => { Process[] p = Process.GetProcessesByName(n); foreach (Process x in p) x.Dispose(); return p.Length > 0; }).ToHashSet(StringComparer.OrdinalIgnoreCase));
                foreach (string n in want)
                {
                    bool seen = Known.Contains(n); Known.Add(n);
                    if (on.Contains(n)) { Missed.Remove(n); if (Open.Add(n) && seen) Say("gameopen", n); }
                    // a game that restarts itself is gone for a moment
                    else if (Open.Contains(n) && !Missed.Add(n)) { Open.Remove(n); Missed.Remove(n); Say("gameclose", n); }
                }
                Open.RemoveWhere(n => !want.Contains(n, StringComparer.OrdinalIgnoreCase)); Known.RemoveWhere(n => !want.Contains(n, StringComparer.OrdinalIgnoreCase));
                Check();
            }
            catch (Exception ex) { Logger.Debug(LogSource.Core, $"Games: {ex.Message}"); }
            finally { _busy = false; }
        }

        private static void Say(string kind, string program)
        {
            string name = CoHost.Current.Rules.FirstOrDefault(r => r.Kind == "game" && Program(r.Match).Equals(program, StringComparison.OrdinalIgnoreCase))?.Name is { Length: > 0 } n ? n : program;
            if (kind == "gameopen") Moments.Note($"Playing {name}");
            ActionEngine.Fire(kind, new Dictionary<string, string> { ["game"] = name, ["program"] = program });
        }

        /// <summary>Which rule counts now. The scene that's live wins over a game that's open, and the first in the list wins over the rest.</summary>
        private static void Check()
        {
            List<MusicRule> all = CoHost.Current.Rules;
            MusicRule now = all.FirstOrDefault(r => r.Kind == "scene" && _scene.Length > 0 && r.Match.Trim().Equals(_scene.Trim(), StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault(r => r.Kind == "game" && Open.Contains(Program(r.Match)));
            bool first = _first; _first = false;
            if (ReferenceEquals(now, Active)) return;
            Active = now; Changed?.Invoke();
            if (now == null || first || !now.Now || !CoHost.Current.Dj) return;
            _ = Dj.SwitchTo(now);
        }
        public static void Again() => Check();
    }
}
