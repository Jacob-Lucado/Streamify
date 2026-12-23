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
        /// <summary>The rule that picks the radio station right now.</summary>
        public static MusicRule Station { get; private set; }
        private static string _booster = ""; private static bool _asleep = true;
        public static event Action Changed;

        public static void Start() => Obs.SceneChanged += s => Application.Current?.Dispatcher.BeginInvoke(() => { _scene = s ?? ""; Check(); });

        /// <summary>"eldenring.exe", "C:\Games\eldenring.exe" and "eldenring" are the same program.</summary>
        public static string Program(string s) { s = (s ?? "").Trim().Trim('"'); s = s[(s.LastIndexOfAny(['\\', '/']) + 1)..]; return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s[..^4] : s; }

        public static void Tick()
        {
            if (!Obs.Connected) _scene = "";
            else if (_scene.Length == 0 && CoHost.Current.Rules.Concat(RadioPlayer.Data.Rules).Any(r => r.Kind == "scene") && DateTime.UtcNow - _asked > TimeSpan.FromSeconds(15)) { _asked = DateTime.UtcNow; _ = Ask(); }
            if (_busy || DateTime.UtcNow - _scanned < TimeSpan.FromSeconds(4)) return;
            _scanned = DateTime.UtcNow;
            // Booster knows which program is a game, so an Action can say "any game" and nobody has to look up file names
            string theirs = BoosterLink.Program; if (theirs.Length > 0 && theirs != _booster) { if (_booster.Length > 0) Known.Remove(_booster); _booster = theirs; if (!_asleep) Known.Add(theirs); }
            if (theirs.Length == 0 && _booster.Length > 0 && !Open.Contains(_booster)) _booster = "";
            _asleep = false;
            string[] want = CoHost.Current.Rules.Concat(RadioPlayer.Data.Rules).Where(r => r.Kind == "game").Select(r => r.Match)
                .Concat(ActionEngine.Data.Actions.Where(a => a.Enabled).SelectMany(a => a.Triggers).Where(t => t.Kind is "gameopen" or "gameclose").Select(t => t.Value))
                .Append(_booster).Select(Program).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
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
            string name = BoosterLink.Program.Equals(program, StringComparison.OrdinalIgnoreCase) && BoosterLink.Game.Length > 0 ? BoosterLink.Game : Named(program); if (kind == "gameopen") Names[program] = name; else if (Names.Remove(program, out string was)) name = was;
            if (kind == "gameopen") Moments.Note($"Playing {name}");
            ActionEngine.Fire(kind, new Dictionary<string, string> { ["game"] = name, ["program"] = program });
        }

        private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);
        private static string Named(string program) => CoHost.Current.Rules.Concat(RadioPlayer.Data.Rules).FirstOrDefault(r => r.Kind == "game" && Program(r.Match).Equals(program, StringComparison.OrdinalIgnoreCase))?.Name is { Length: > 0 } n ? n : program;

        /// <summary>Which rule counts now. The scene that's live wins over a game that's open, and the first in the list wins over the rest.</summary>
        private static void Check()
        {
            MusicRule For(List<MusicRule> all) => all.FirstOrDefault(r => r.Kind == "scene" && _scene.Length > 0 && r.Match.Trim().Equals(_scene.Trim(), StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault(r => r.Kind == "game" && Open.Contains(Program(r.Match)));
            MusicRule on = For(RadioPlayer.Data.Rules); if (!ReferenceEquals(on, Station)) { Station = on; RadioPlayer.Follow(on); }
            MusicRule now = For(CoHost.Current.Rules);
            bool first = _first; _first = false;
            if (ReferenceEquals(now, Active)) return;
            Active = now; Changed?.Invoke();
            if (now == null || first || !now.Now || !CoHost.Current.Dj) return;
            _ = Dj.SwitchTo(now);
        }
        public static void Again() { Station = null; Check(); if (Station == null) RadioPlayer.Follow(null); }
    }
}
