using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Newtonsoft.Json;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Streamify.Util.Core
{
    internal sealed class SoundPad
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
        public string Name { get; set; } = "";
        /// <summary>The file's name inside the sounds folder.</summary>
        public string File { get; set; } = "";
        public int Volume { get; set; } = 80;
        public string Key { get; set; } = "";
        public string Color { get; set; } = "#3B82F6";
        /// <summary>The part that plays, in seconds. An end of 0 is the end of the file.</summary>
        public double Start { get; set; }
        public double End { get; set; }
        /// <summary>Plays over and over until it's stopped.</summary>
        public bool Loop { get; set; }
        /// <summary>The tab it's on. Empty is only under All.</summary>
        public string Group { get; set; } = "";
        /// <summary>Whether chat may play it, when chat may play sounds at all.</summary>
        public bool Chat { get; set; } = true;
        /// <summary>How much louder or quieter this file has to be to match the others, in decibels. Null until it's measured.</summary>
        public double? Gain { get; set; }
    }

    internal sealed class SoundboardFile
    {
        public List<SoundPad> Pads { get; set; } = [];
        /// <summary>Where sounds play. Empty is whatever Windows uses.</summary>
        public string Device { get; set; } = "";
        /// <summary>A second place to play them, like a virtual cable. Empty is nowhere.</summary>
        public string Also { get; set; } = "";
        public bool QuietMusic { get; set; } = true;
        /// <summary>Plays quiet and loud files at about the same loudness.</summary>
        public bool Even { get; set; } = true;
        public bool Chat { get; set; }
        public string ChatCommand { get; set; } = "!sound";
        /// <summary>Seconds between sounds from chat.</summary>
        public int ChatEvery { get; set; } = 15;
        /// <summary>"everyone", "subs" or "mods".</summary>
        public string ChatWho { get; set; } = "everyone";
    }

    /// <summary>
    /// The soundboard: pads with a sound, a color and a shortcut. Sounds are copied into Streamify's own sounds folder, so
    /// moving or deleting the original doesn't break a pad. Kept in soundboard.json.
    /// </summary>
    internal static class Soundboard
    {
        public static readonly string[] Types = [".mp3", ".wav", ".m4a", ".aac", ".wma", ".flac", ".ogg", ".opus", ".mp4"];
        public static string Folder => Path.Combine(AppPaths.GetDataDirectory(), "sounds");
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "soundboard.json");
        private static SoundboardFile _data;
        private static readonly object Gate = new();
        private static readonly List<Playing> Now = [];
        /// <summary>Pads or what's playing changed. Can come from any thread.</summary>
        public static event Action Changed;

        private sealed class Playing(string pad, WasapiOut player, MediaFoundationReader reader, MMDevice device)
        {
            public readonly string Pad = pad;
            public readonly WasapiOut Player = player;
            public void Close() { try { Player.Dispose(); } catch { } try { reader.Dispose(); } catch { } try { device.Dispose(); } catch { } }
        }

        public static SoundboardFile Data
        {
            get
            {
                if (_data != null) return _data;
                lock (Gate)
                {
                    if (_data != null) return _data;
                    SoundboardFile d = null;
                    try { d = File.Exists(FilePath) ? JsonConvert.DeserializeObject<SoundboardFile>(File.ReadAllText(FilePath)) : null; }
                    catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read soundboard.json: {ex.Message}"); }
                    d ??= new SoundboardFile(); d.Pads ??= [];
                    return _data = d;
                }
            }
        }

        public static void Save(bool keys = false)
        {
            try { File.WriteAllText(FilePath, JsonConvert.SerializeObject(Data, Formatting.Indented)); }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save soundboard.json: {ex.Message}"); }
            if (keys) Actions.Hotkeys.Register();
            Changed?.Invoke();
        }

        /// <summary>How long a sound is in seconds, or null when Windows can't play it.</summary>
        public static double? LengthOf(string path)
        {
            try { using MediaFoundationReader r = new(path); return r.TotalTime.TotalSeconds; }
            catch { return null; }
        }

        /// <summary>Makes a pad from a sound file. Throws with a message for the streamer when it can't be used.</summary>
        public static SoundPad Add(string path, string name, string color)
        {
            string file = CopyIn(path, name);
            if (LengthOf(Path.Combine(Folder, file)) is null or <= 0)
            {
                try { File.Delete(Path.Combine(Folder, file)); } catch { }
                throw new InvalidOperationException($"Windows can't play {name}. Try it as an mp3 or wav.");
            }
            name = (name ?? "").Replace('_', ' ').Trim(); if (name.Length == 0) name = "Sound";
            SoundPad p = new() { File = file, Name = name.Length > 40 ? name[..40].Trim() : name, Color = color, Group = Views.WPFUI.Pages.SoundboardPage.Tab };
            Data.Pads.Add(p);
            return p;
        }

        /// <summary>Copies a sound in and returns the name it got. Throws with a message for the streamer when it can't be used.</summary>
        public static string CopyIn(string path, string called = null)
        {
            if (!Types.Contains(Path.GetExtension(path).ToLowerInvariant())) throw new InvalidOperationException($"{Path.GetFileName(path)} isn't a sound Streamify can play. Use mp3, wav, m4a, aac, wma, flac, ogg or mp4.");
            if (new FileInfo(path).Length > 60_000_000) throw new InvalidOperationException($"{Path.GetFileName(path)} is too big for a pad (over 60 MB).");
            Directory.CreateDirectory(Folder);
            string stem = string.Concat((called ?? Path.GetFileNameWithoutExtension(path)).Split(Path.GetInvalidFileNameChars())).Trim(' ', '.'), ext = Path.GetExtension(path);
            if (stem.Length == 0) stem = "sound"; if (stem.Length > 60) stem = stem[..60].Trim();
            string name = stem + ext;
            for (int i = 2; File.Exists(Path.Combine(Folder, name)); i++) name = $"{stem} {i}{ext}";
            File.Copy(path, Path.Combine(Folder, name));
            return name;
        }

        public static void Remove(SoundPad pad)
        {
            Stop(pad.Id); Data.Pads.Remove(pad);
            if (!Data.Pads.Any(p => p.File == pad.File)) try { File.Delete(Path.Combine(Folder, pad.File)); } catch { } // still closing: it only takes up space
            Save(keys: true);
        }

        public static bool IsPlaying(string id) { lock (Gate) return Now.Any(p => p.Pad == id); }
        /// <summary>True while a pad is playing and the music should be out of its way.</summary>
        public static bool WantsQuiet { get { lock (Gate) return Now.Count > 0 && Data.QuietMusic; } }

        public static IEnumerable<string> Combos => Data.Pads.Select(p => Actions.Hotkeys.Normalize(p.Key)).Where(c => c.Length > 0);
        public static void Press(string combo) { foreach (SoundPad p in Data.Pads.Where(p => string.Equals(Actions.Hotkeys.Normalize(p.Key), combo, StringComparison.OrdinalIgnoreCase)).ToList()) Toggle(p); }

        /// <summary>For Actions and the Stream Deck.</summary>
        public static string PlayByName(string name)
        {
            SoundPad p = Data.Pads.FirstOrDefault(x => string.Equals(x.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (p == null) return $"There's no pad called {name}.";
            _ = Play(p); return $"Playing {p.Name}.";
        }

        /// <summary>Plays a pad, or stops it when it's already going.</summary>
        public static void Toggle(SoundPad p) { if (IsPlaying(p.Id)) Stop(p.Id); else _ = Play(p); }

        // ----- sounds from chat -----
        private static DateTime _chatPlayed = DateTime.MinValue, _chatListed = DateTime.MinValue;

        /// <summary>"!sound airhorn" plays a pad, "!sounds" lists them.</summary>
        public static void OnChat(string user, string message, bool sub, bool vip, bool mod, bool broadcaster)
        {
            if (!Data.Chat) return;
            string text = (message ?? "").Trim(), command = Data.ChatCommand.Trim();
            if (command.Length < 2 || !text.StartsWith(command, StringComparison.OrdinalIgnoreCase)) return;
            string rest = text[command.Length..];
            List<SoundPad> pads = Data.Pads.Where(p => p.Chat).ToList();
            if (rest.Trim().Length == 0 || rest.Equals("s", StringComparison.OrdinalIgnoreCase))
            {
                if (DateTime.UtcNow - _chatListed < TimeSpan.FromSeconds(20) || pads.Count == 0) return;
                _chatListed = DateTime.UtcNow;
                string list = $"Play one with {command} and its name: ";
                foreach (SoundPad p in pads) { if (list.Length + p.Name.Length > 420) { list += "and more, "; break; } list += p.Name + ", "; }
                _ = Twitch.TwitchHandler.SayInChatAsync(list.TrimEnd(' ', ','));
                return;
            }
            if (!char.IsWhiteSpace(rest[0])) return; // another command that starts the same
            bool staff = mod || broadcaster;
            if (!staff && (Data.ChatWho == "mods" || (Data.ChatWho == "subs" && !sub && !vip))) return;
            if (!staff && DateTime.UtcNow - _chatPlayed < TimeSpan.FromSeconds(Data.ChatEvery)) return;
            SoundPad pad = Match(pads, rest.Trim());
            if (pad == null) return;
            _chatPlayed = DateTime.UtcNow;
            Actions.ActionEngine.AddFeed("🔊", $"{user} played {pad.Name}");
            _ = Play(pad, fromChat: true);
        }

        /// <summary>The pad someone means: its exact name, or the only one that starts with or has those words.</summary>
        internal static SoundPad Match(List<SoundPad> pads, string words)
        {
            SoundPad exact = pads.FirstOrDefault(p => p.Name.Equals(words, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;
            List<SoundPad> some = pads.Where(p => p.Name.StartsWith(words, StringComparison.OrdinalIgnoreCase)).ToList();
            if (some.Count == 0) some = pads.Where(p => p.Name.Contains(words, StringComparison.OrdinalIgnoreCase)).ToList();
            return some.Count == 1 ? some[0] : null;
        }

        // ----- loudness -----
        /// <summary>
        /// How many decibels to add so the loud parts of a file land at the same level as everyone else's. Never more than 12
        /// either way, and never so much that the peaks crackle.
        /// </summary>
        private static double Measure(string path)
        {
            using MediaFoundationReader r = new(path);
            ISampleProvider s = r.ToSampleProvider();
            int block = Math.Max(1, s.WaveFormat.SampleRate * s.WaveFormat.Channels / 20); // 50 ms
            float[] buffer = new float[block]; List<double> loud = []; double peak = 0; int n;
            while (loud.Count < 20 * 90 && (n = s.Read(buffer, 0, block)) > 0)
            {
                double sum = 0;
                for (int i = 0; i < n; i++) { double v = Math.Abs(buffer[i]); sum += v * v; if (v > peak) peak = v; }
                loud.Add(Math.Sqrt(sum / n));
            }
            if (loud.Count == 0 || peak < 1e-4) return 0;
            loud.Sort();
            double level = 20 * Math.Log10(loud[(int)((loud.Count - 1) * 0.9)] + 1e-9);
            return Math.Round(Math.Min(Math.Clamp(-16 - level, -12, 12), 20 * Math.Log10(0.98 / peak)), 1);
        }

        private static double GainOf(SoundPad pad)
        {
            if (!Data.Even) return 0;
            if (pad.Gain == null)
            {
                try { pad.Gain = Measure(Path.Combine(Folder, pad.File)); } catch { return 0; }
                Save();
            }
            return pad.Gain.Value;
        }

        /// <summary>Plays a part of a file over and over.</summary>
        private sealed class Again(MediaFoundationReader reader, double start, double end) : ISampleProvider
        {
            private readonly ISampleProvider _from = reader.ToSampleProvider();
            private long _left = Length(reader, start, end);
            public WaveFormat WaveFormat => _from.WaveFormat;
            private static long Length(MediaFoundationReader r, double start, double end) => (long)(((end > start ? end : r.TotalTime.TotalSeconds) - start) * r.WaveFormat.SampleRate) * r.WaveFormat.Channels;
            public int Read(float[] buffer, int offset, int count)
            {
                int done = 0, empty = 0;
                while (done < count && empty < 2)
                {
                    int n = _left <= 0 ? 0 : _from.Read(buffer, offset + done, (int)Math.Min(count - done, _left));
                    if (n > 0) { done += n; _left -= n; empty = 0; continue; }
                    empty++; reader.CurrentTime = TimeSpan.FromSeconds(start); _left = Length(reader, start, end);
                }
                return done;
            }
        }

        public static string LastError { get; private set; } = "";

        /// <summary>Chat can't start a loop, or nobody could stop it from there.</summary>
        public static Task Play(SoundPad pad, bool fromChat = false) => Task.Run(() => PlayFile(pad.Id, pad.Name, Path.Combine(Folder, pad.File), pad.Volume, pad.Start, pad.End, pad.Loop && !fromChat, GainOf(pad)));

        /// <summary>The id for listening to something that isn't a pad.</summary>
        public const string Preview = "preview";

        public static Task PlayFile(string padId, string name, string path, int volume, double start = 0, double end = 0, bool loop = false, double gain = 0) => Task.Run(() =>
        {
            LastError = "";
            Stop(padId);
            HashSet<string> places = [Data.Device ?? ""];
            if (!string.IsNullOrEmpty(Data.Also) && padId != Preview) places.Add(Data.Also);
            foreach (string id in places)
            {
                MMDevice device = null; MediaFoundationReader reader = null; WasapiOut player = null;
                try
                {
                    using MMDeviceEnumerator all = new();
                    if (id.Length > 0) try { device = all.GetDevice(id); if (device.State != DeviceState.Active) { device.Dispose(); device = null; } } catch { }
                    if (device == null && id.Length > 0 && id == Data.Also) continue; // the extra one is unplugged: play it on the main one only
                    device ??= all.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    reader = new MediaFoundationReader(path);
                    player = new WasapiOut(device, AudioClientShareMode.Shared, true, 120);
                    ISampleProvider sound = reader.ToSampleProvider();
                    if (loop)
                    {
                        if (start > 0) reader.CurrentTime = TimeSpan.FromSeconds(Math.Min(start, reader.TotalTime.TotalSeconds));
                        sound = new Again(reader, start, end);
                    }
                    else if (start > 0 || end > 0)
                    {
                        if (start > 0) reader.CurrentTime = TimeSpan.FromSeconds(Math.Min(start, reader.TotalTime.TotalSeconds));
                        if (end > start) sound = new OffsetSampleProvider(sound) { Take = TimeSpan.FromSeconds(end - start) };
                    }
                    player.Init(new VolumeSampleProvider(sound) { Volume = (float)Math.Pow(Math.Clamp(volume, 0, 100) / 100.0, 1.6) * (float)Math.Pow(10, gain / 20) });
                    Playing p = new(padId, player, reader, device);
                    player.PlaybackStopped += (_, _) => Task.Run(() => { bool mine; lock (Gate) mine = Now.Remove(p); if (mine) { p.Close(); Changed?.Invoke(); } });
                    lock (Gate) Now.Add(p);
                    player.Play();
                }
                catch (Exception ex)
                {
                    lock (Gate) Now.RemoveAll(x => ReferenceEquals(x.Player, player));
                    try { player?.Dispose(); reader?.Dispose(); device?.Dispose(); } catch { }
                    LastError = File.Exists(path) ? $"{name} couldn't be played. The file may be damaged, or there's no speaker connected." : $"The sound for {name} is missing. Pick it again.";
                    Logger.Warning(LogSource.Core, $"Soundboard, {name}: {ex.Message}");
                }
            }
            Changed?.Invoke();
        });

        /// <summary>Stops one pad, or everything.</summary>
        public static void Stop(string id = null)
        {
            List<Playing> stop;
            lock (Gate) { stop = Now.Where(p => id == null || p.Pad == id).ToList(); foreach (Playing p in stop) Now.Remove(p); }
            foreach (Playing p in stop) p.Close();
            if (stop.Count > 0) Changed?.Invoke();
        }

        public static List<(string Id, string Name)> Devices()
        {
            List<(string, string)> list = [];
            try
            {
                using MMDeviceEnumerator all = new();
                foreach (MMDevice d in all.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)) using (d) list.Add((d.ID, d.FriendlyName));
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't list speakers: {ex.Message}"); }
            return list;
        }
    }
}
