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
    }

    internal sealed class SoundboardFile
    {
        public List<SoundPad> Pads { get; set; } = [];
        /// <summary>Where sounds play. Empty is whatever Windows uses.</summary>
        public string Device { get; set; } = "";
        /// <summary>A second place to play them, like a virtual cable. Empty is nowhere.</summary>
        public string Also { get; set; } = "";
        public bool QuietMusic { get; set; } = true;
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
            SoundPad p = new() { File = file, Name = name.Length > 40 ? name[..40].Trim() : name, Color = color };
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

        public static string LastError { get; private set; } = "";

        public static Task Play(SoundPad pad) => PlayFile(pad.Id, pad.Name, Path.Combine(Folder, pad.File), pad.Volume, pad.Start, pad.End);

        /// <summary>The id for listening to something that isn't a pad.</summary>
        public const string Preview = "preview";

        public static Task PlayFile(string padId, string name, string path, int volume, double start = 0, double end = 0) => Task.Run(() =>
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
                    if (start > 0 || end > 0)
                    {
                        if (start > 0) reader.CurrentTime = TimeSpan.FromSeconds(Math.Min(start, reader.TotalTime.TotalSeconds));
                        if (end > start) sound = new OffsetSampleProvider(sound) { Take = TimeSpan.FromSeconds(end - start) };
                    }
                    player.Init(new VolumeSampleProvider(sound) { Volume = (float)Math.Pow(Math.Clamp(volume, 0, 100) / 100.0, 1.6) });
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
