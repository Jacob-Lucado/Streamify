using Newtonsoft.Json;
using Streamify.Util.Core.Actions;
using Streamify.Util.Core.Twitch;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Streamify.Util.Core
{
    internal sealed class Part
    {
        public string Name { get; set; } = ""; /// <summary>A favorites list. Empty leaves the music alone.</summary>
        public string List { get; set; } = ""; public string Scene { get; set; } = ""; public int Minutes { get; set; }
        /// <summary>Goes to the next part by itself when the time is up.</summary>
        public bool Auto { get; set; }
        /// <summary>"", "open" or "close".</summary>
        public string Requests { get; set; } = ""; public string Say { get; set; } = "";
    }
    internal sealed class PlanFile { public List<Part> Parts { get; set; } public bool OnLive { get; set; } public int At { get; set; } = -1; public DateTime Since { get; set; } }

    /// <summary>
    /// The stream plan: the parts of a stream in order. Going to the next one changes the music list, the OBS scene, the timer and the
    /// requests together. Kept in plan.json. On the UI thread.
    /// </summary>
    internal static class Plan
    {
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "plan.json"); private static PlanFile _d;
        public const string ClockName = "Stream plan";
        public static event Action Changed;
        public static string Problem { get; private set; } = "";
        public static PlanFile Data
        {
            get
            {
                if (_d != null) return _d; try { if (File.Exists(FilePath)) _d = JsonConvert.DeserializeObject<PlanFile>(File.ReadAllText(FilePath)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read plan.json: {ex.Message}"); }
                _d ??= new PlanFile(); _d.Parts ??= Starter(); if (_d.At >= _d.Parts.Count || DateTime.Now - _d.Since > TimeSpan.FromHours(12)) _d.At = -1; return _d; // yesterday's stream is over
            }
        }
        public static List<Part> Starter() => [new() { Name = "Starting soon", Minutes = 5, Auto = true }, new() { Name = "Main show", Requests = "open" }, new() { Name = "Be right back", Minutes = 5 }, new() { Name = "Wrapping up", Minutes = 10, Requests = "close" }];
        public static void Save() { try { File.WriteAllText(FilePath, JsonConvert.SerializeObject(Data, Formatting.Indented)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save plan.json: {ex.Message}"); } Changed?.Invoke(); }

        public static Part Now => Data.At >= 0 && Data.At < Data.Parts.Count ? Data.Parts[Data.At] : null;
        public static bool HasMusic => Now is { List.Length: > 0 };
        public static TimeSpan? Left => Now is { Minutes: > 0 } p ? Data.Since.AddMinutes(p.Minutes) - DateTime.Now : null;

        public static Task Next() => Go(Data.At + 1);
        public static async Task Go(int i)
        {
            if (i < 0 || i >= Data.Parts.Count) { Stop(); return; }
            Part p = Data.Parts[i]; Data.At = i; Data.Since = DateTime.Now; Problem = ""; Save(); ActionEngine.AddFeed("🎬", p.Name, "stream plan"); Moments.Note(p.Name);
            Clock c = Counters.FindClock(ClockName); if (p.Minutes > 0) { if (c == null) Counters.Data.Clocks.Add(c = new Clock { Name = ClockName }); c.Text = $"{p.Name} {{t}}"; c.EndText = p.Name; Counters.Do(c, p.Minutes.ToString()); } else if (c != null) { Counters.Reset(c); }
            if (p.Say.Trim().Length > 0) _ = TwitchHandler.SayInChatAsync(p.Say.Trim());
            if (p.Requests.Length > 0 && PlayerControls.RequestsOpen != (p.Requests == "open")) await PlayerControls.ToggleRequestsAsync();
            if (p.Scene.Length > 0) { if (!Obs.Connected) Problem = "OBS isn't connected, so the scene didn't change. Connect it on the Actions page."; else try { await Obs.Scene(p.Scene); } catch (Exception ex) { Problem = $"OBS couldn't switch to \"{p.Scene}\": {ex.Message}"; } }
            if (p.List.Length > 0) await Dj.SwitchTo(new MusicRule { Kind = "plan", Name = p.Name, List = p.List }, plan: true);
            ActionEngine.Fire("planpart", new Dictionary<string, string> { ["part"] = p.Name }); Changed?.Invoke();
        }
        public static void Stop() { if (Data.At < 0) return; Data.At = -1; Problem = ""; Save(); if (Counters.FindClock(ClockName) is { } c) Counters.Reset(c); }
        /// <summary>"next", "stop", or the name of a part.</summary>
        public static Task Do(string what) { what = (what ?? "").Trim(); if (what.Equals("stop", StringComparison.OrdinalIgnoreCase)) { Stop(); return Task.CompletedTask; } int i = Data.Parts.FindIndex(p => p.Name.Equals(what, StringComparison.OrdinalIgnoreCase)); return i >= 0 ? Go(i) : Next(); }

        private static bool _wasLive;
        public static void Tick() { bool live = Configuration.Settings.IsLive; if (live && !_wasLive && Data.OnLive && Now == null) _ = Go(0); _wasLive = live; if (Now is { Auto: true, Minutes: > 0 } && Left <= TimeSpan.Zero) _ = Next(); }
    }
}
