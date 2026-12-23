using Newtonsoft.Json;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Streamify.Util.Core
{
    /// <summary>How the streamer says each command, from the trainer. Kept in voice-taught.json on this PC, as numbers and never as sound.</summary>
    internal static class Taught
    {
        public sealed class Item { public string Does { get; set; } = ""; public List<string> Takes { get; set; } = []; }
        public sealed class File_ { public string Wake { get; set; } = ""; public List<Item> Items { get; set; } = []; public List<string> Others { get; set; } = []; }

        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "voice-taught.json");
        private static readonly object Gate = new(); private static File_ _d; private static List<VoicePrint.Known> _ready; private static List<VoicePrint.Take> _others; private static string _for;

        private static File_ Data { get { if (_d != null) return _d; try { if (File.Exists(FilePath)) _d = JsonConvert.DeserializeObject<File_>(File.ReadAllText(FilePath)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read voice-taught.json: {ex.Message}"); } return _d ??= new File_(); } }

        /// <summary>The commands it knows by voice. They were said with the wake word in front, so they only count while that's still the word.</summary>
        public static List<VoicePrint.Known> Ready
        {
            get
            {
                lock (Gate)
                {
                    string wake = Voice.Lead; if (_ready != null && _for == wake) return _ready; _for = wake;
                    return _ready = string.Equals(Data.Wake, wake, StringComparison.OrdinalIgnoreCase) ? Data.Items.Select(i => new VoicePrint.Known(i.Does, i.Takes.Select(VoicePrint.Take.Unpack).ToList())).ToList() : [];
                }
            }
        }
        /// <summary>Taught with another wake word, so they're resting.</summary>
        public static string OldWake { get { lock (Gate) return Data.Items.Count > 0 && !string.Equals(Data.Wake, Voice.Lead, StringComparison.OrdinalIgnoreCase) ? Data.Wake == "(hold)" ? "a key held down" : Data.Wake : ""; } }
        public static List<VoicePrint.Take> Others { get { lock (Gate) return _others ??= Data.Others.Select(VoicePrint.Take.Unpack).ToList(); } }

        public static void Set(string does, List<VoicePrint.Take> takes) => Change(() =>
        {
            if (!string.Equals(Data.Wake, Voice.Lead, StringComparison.OrdinalIgnoreCase)) { Data.Items.Clear(); Data.Wake = Voice.Lead; }
            Data.Items.RemoveAll(i => i.Does == does); Data.Items.Add(new Item { Does = does, Takes = takes.Select(t => t.Pack()).ToList() });
        });
        public static void Forget(string does) => Change(() => Data.Items.RemoveAll(i => i.Does == does));
        public static void ForgetAll() => Change(() => { Data.Items.Clear(); Data.Others.Clear(); });
        /// <summary>Something that isn't a command: normal talk, or a sentence it got wrong.</summary>
        public static void NotThis(VoicePrint.Take t) => Change(() => { Data.Others.Add(t.Pack()); if (Data.Others.Count > 80) Data.Others.RemoveAt(0); });

        private static void Change(Action how)
        {
            lock (Gate) { how(); _ready = null; _others = null; try { File.WriteAllText(FilePath, JsonConvert.SerializeObject(Data)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save voice-taught.json: {ex.Message}"); } }
        }
    }
}
