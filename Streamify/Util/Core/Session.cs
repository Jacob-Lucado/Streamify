using Newtonsoft.Json;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Controls;

namespace Streamify.Util.Core
{
    /// <summary>What session.json holds.</summary>
    internal sealed class SessionFile
    {
        public bool Remember { get; set; } = true;
        /// <summary>Pages, tabs, searches and text that wasn't sent yet, by name.</summary>
        public Dictionary<string, string> Kept { get; set; } = [];
        public List<string> Windows { get; set; } = [];
        /// <summary>What happened in the app lately. It only leaves this PC when someone sends a report with it.</summary>
        public List<string> Trail { get; set; } = [];
        /// <summary>Why Streamify went down last time, when it crashed.</summary>
        public string Crash { get; set; } = "";
    }

    /// <summary>
    /// Remembers what someone was doing, so Streamify opens the way they left it: the page, the tabs, searches, half-typed text,
    /// open windows and the spot in the song. It also keeps a short trail of what happened, for problem reports.
    /// </summary>
    internal static class Session
    {
        private const int TrailMax = 150;
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "session.json");
        private static readonly object Gate = new();
        private static readonly DateTime Started = DateTime.Now;
        private static SessionFile _data;
        private static Timer _save;
        private static bool _closing;

        private static SessionFile Data
        {
            get
            {
                if (_data != null) return _data;
                try { if (File.Exists(FilePath)) _data = JsonConvert.DeserializeObject<SessionFile>(File.ReadAllText(FilePath)); } catch { } // a broken file just means a fresh start
                _data ??= new SessionFile(); _data.Kept ??= []; _data.Windows ??= []; _data.Trail ??= []; _data.Crash ??= "";
                return _data;
            }
        }

        /// <summary>The page on screen, in words.</summary>
        public static string Page { get; set; } = "Home";

        public static bool Remember
        {
            get { lock (Gate) return Data.Remember; }
            set { lock (Gate) { Data.Remember = value; if (!value) { Data.Kept.Clear(); Data.Windows.Clear(); } } Soon(); }
        }

        public static string Get(string name) { lock (Gate) return Data.Remember && Data.Kept.TryGetValue(name, out string v) ? v : ""; }
        public static void Set(string name, string value)
        {
            lock (Gate)
            {
                if (!Data.Remember) return;
                value ??= "";
                if ((Data.Kept.TryGetValue(name, out string was) ? was : "") == value) return;
                if (value.Length == 0) Data.Kept.Remove(name); else Data.Kept[name] = value.Length > 4000 ? value[..4000] : value;
            }
            Soon();
        }

        /// <summary>Keeps what's typed in a box, also when the page is left or the app closes.</summary>
        public static void Keep(TextBox box, string name)
        {
            string was = Get(name);
            if (was.Length > 0) box.Text = was;
            box.TextChanged += (_, _) => Set(name, box.Text);
        }

        public static void WindowOpened(string name, bool open)
        {
            if (_closing) return; // the app closes them all, that's not the person closing them
            lock (Gate) { if (!Data.Remember) return; Data.Windows.Remove(name); if (open) Data.Windows.Add(name); }
            Soon();
        }
        public static List<string> OpenWindows { get { lock (Gate) return Data.Remember ? Data.Windows.ToList() : []; } }

        /// <summary>Forgets the pages, searches and drafts. The trail stays until it's pushed out.</summary>
        public static void Forget() { lock (Gate) { Data.Kept.TryGetValue("tips.gone", out string gone); Data.Kept.Clear(); if (gone != null) Data.Kept["tips.gone"] = gone; Data.Windows.Clear(); Data.Trail.Clear(); } Soon(); }

        // ----- the trail -----

        /// <summary>Adds a line to the trail. It must never log, because the logger calls it.</summary>
        public static void Note(string what)
        {
            if (string.IsNullOrWhiteSpace(what)) return;
            lock (Gate)
            {
                List<string> t = Data.Trail;
                what = Clean(what); if (what.Length > 180) what = what[..180] + "…";
                if (t.Count > 0 && t[^1].EndsWith("  " + what, StringComparison.Ordinal)) return; // the same thing over and over says nothing new
                t.Add($"{DateTime.Now:MMM d HH:mm:ss}  {what}");
                if (t.Count > TrailMax) t.RemoveRange(0, t.Count - TrailMax);
            }
            Soon();
        }
        public static List<string> Trail(int last) { lock (Gate) return Data.Trail.TakeLast(last).ToList(); }
        public static string Uptime { get { TimeSpan t = DateTime.Now - Started; return t.TotalMinutes < 1 ? "Under a minute" : t.TotalHours < 1 ? $"{(int)t.TotalMinutes} min" : $"{(int)t.TotalHours} h {t.Minutes} min"; } }

        /// <summary>Takes out anything private: tokens, email and network addresses, and the Windows user name in folders.</summary>
        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = Regex.Replace(s, @"(?i)(bearer\s+|oauth:|(?:access_token|refresh_token|client_secret|client_id|token|secret|password|uuid|code|key)[""']?\s*[=:]\s*[""']?)[^\s""'&,}]+", "$1[hidden]");
            s = Regex.Replace(s, @"(?i)([a-z]:\\users\\)[^\\\s]+", "$1[you]");
            s = Regex.Replace(s, @"[\w.+-]+@[\w-]+\.[\w.]+", "[email]");
            s = Regex.Replace(s, @"\b(?!127\.0\.0\.1)\d{1,3}(?:\.\d{1,3}){3}\b", "[address]");
            return Regex.Replace(s, @"\b(?=[\w-]*\d)(?=[\w-]*[A-Za-z])[\w-]{28,}\b", "[hidden]");
        }

        // ----- crashes -----

        public static void Crashed(Exception ex)
        {
            try { lock (Gate) Data.Crash = Clean(ex == null ? "Unknown problem" : $"{ex.GetType().Name}: {ex.Message}"); Note("Streamify crashed"); Save(); } catch { }
        }
        /// <summary>What went wrong last time, once. Empty when it closed normally.</summary>
        public static string TakeCrash() { string c; lock (Gate) { c = Data.Crash; Data.Crash = ""; } if (c.Length > 0) Soon(); return c; }

        // ----- saving -----

        private static void Soon()
        {
            if (_closing) return;
            lock (Gate) { _save ??= new Timer(_ => Save()); _save.Change(700, Timeout.Infinite); }
        }

        private static void Save()
        {
            try
            {
                lock (Gate)
                {
                    string tmp = FilePath + ".new";
                    File.WriteAllText(tmp, JsonConvert.SerializeObject(Data, Formatting.Indented));
                    File.Move(tmp, FilePath, true); // a power cut halfway never leaves half a file
                }
            }
            catch { } // losing this is no reason to bother anyone
        }

        public static void Close() { Note("Closed Streamify"); _closing = true; Save(); }
    }
}
