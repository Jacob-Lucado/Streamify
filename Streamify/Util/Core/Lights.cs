using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Streamify.Util.Core
{
    /// <summary>One light, or a room of them. Kind is "wled", "hue" or "govee". Key and Group are only for Hue.</summary>
    internal sealed class Light { public string Kind { get; set; } = ""; public string Name { get; set; } = ""; public string Host { get; set; } = ""; public string Key { get; set; } = ""; public string Group { get; set; } = ""; public bool On { get; set; } = true; [JsonIgnore] public string Id => $"{Kind}|{Host}|{Group}"; }
    internal sealed class LightsFile
    {
        public bool On { get; set; } public bool Cover { get; set; } = true; public bool Beat { get; set; } public bool Events { get; set; } = true;
        public int Bright { get; set; } = 70; public List<Light> All { get; set; } = [];
    }

    /// <summary>
    /// Room lights that go with the music: the colors of the album cover, a soft pulse on the beat, and a glow for raids, subs and cheers.
    /// Everything is sent straight to the lights on the home network. Kept in lights.json.
    /// </summary>
    internal static class Lights
    {
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "lights.json");
        private static readonly HttpClient Home = new(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(2), AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(4) }, Web = new() { Timeout = TimeSpan.FromSeconds(8) };
        private static LightsFile _d; private static Timer _tick; private static string _song = ""; private static (byte R, byte G, byte B) _a = (90, 120, 255), _b = (160, 80, 255); private static bool _lit, _listening, _asking;
        private static double _level, _fast, _rise; private static int _sent = -1; private static long _beatAt, _sentAt, _glowUntil; private static readonly object Gate = new(); private static readonly Dictionary<string, DateTime> Rest = [];
        public static event Action Changed;
        public static string Said { get; private set; } = "";

        public static LightsFile Data
        {
            get
            {
                lock (Gate)
                {
                    if (_d != null) return _d;
                    try { if (File.Exists(FilePath)) _d = JsonConvert.DeserializeObject<LightsFile>(File.ReadAllText(FilePath)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't read lights.json: {ex.Message}"); }
                    _d ??= new LightsFile(); _d.All ??= []; return _d;
                }
            }
        }
        public static void Save()
        {
            LightsFile d = Data; lock (Gate) try { File.WriteAllText(FilePath, JsonConvert.SerializeObject(d, Formatting.Indented)); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Couldn't save lights.json: {ex.Message}"); }
            _song = ""; _sent = -1; Changed?.Invoke();
        }
        public static (byte R, byte G, byte B) ColorA => _a; public static (byte R, byte G, byte B) ColorB => _b;

        public static void Start() => _tick ??= new Timer(_ => _ = TickAsync(), null, 5000, 1000);
        public static void Stop() { _tick?.Dispose(); _tick = null; Listen(false); if (_lit) try { AllAsync((255, 190, 120), (255, 190, 120), Data.Bright, 800).Wait(1500); } catch { } }

        private static async Task TickAsync()
        {
            LightsFile d = Data; bool want = d.On && d.All.Any(l => l.On); Listen(want && d.Beat && d.All.Any(l => l.On && l.Kind != "hue"));
            // back to a plain warm white when it's switched off
            if (!want) { if (_lit) { _lit = false; _song = ""; await AllAsync((255, 190, 120), (255, 190, 120), d.Bright, 800); } return; }
            if (!d.Cover || _asking || GlobalObjects.CurrentSong is not { IsPlaying: true, Title.Length: > 0 } s || NameTune.Hiding || Environment.TickCount64 < _glowUntil) return;
            string key = $"{s.SongId}|{s.Title}"; if (key == _song) return; _song = key; _asking = true;
            try
            {
                string url = s.Albums?.FirstOrDefault()?.Url; byte[] pic = url?.StartsWith("https://") == true ? await Web.GetByteArrayAsync(url) : null;
                (_a, _b) = pic != null ? Colors(pic) : FromName(s.Title); await AllAsync(_a, _b, d.Bright, 1500); _lit = true; Changed?.Invoke();
            }
            catch (Exception ex) { Logger.Debug(LogSource.Core, $"Lights, cover: {ex.Message}"); (_a, _b) = FromName(s.Title); await AllAsync(_a, _b, d.Bright, 1500); _lit = true; }
            finally { _asking = false; }
        }

        // ----- colors -----

        /// <summary>The two strongest colors of a picture that look different, made bright enough for a light.</summary>
        internal static ((byte, byte, byte), (byte, byte, byte)) Colors(byte[] picture)
        {
            using MemoryStream m = new(picture); BitmapImage i = new(); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.DecodePixelWidth = 48; i.StreamSource = m; i.EndInit(); i.Freeze();
            FormatConvertedBitmap f = new(i, System.Windows.Media.PixelFormats.Bgra32, null, 0); int w = f.PixelWidth, h = f.PixelHeight; byte[] p = new byte[w * h * 4]; f.CopyPixels(p, w * 4, 0);
            double[] weight = new double[24], hue = new double[24], sat = new double[24];
            for (int k = 0; k < p.Length; k += 4) { (double hh, double ss, double v) = Hsv(p[k + 2], p[k + 1], p[k]); if (v < 0.15 || ss < 0.18) continue; int b = (int)(hh / 15) % 24; double x = ss * ss * v; weight[b] += x; hue[b] += hh * x; sat[b] += ss * x; }
            if (weight.Sum() < w * h * 0.004) return ((255, 214, 170), (200, 215, 255)); // a black and white cover
            int a = Array.IndexOf(weight, weight.Max()); double[] far = weight.Select((x, k) => Math.Min(Math.Abs(k - a), 24 - Math.Abs(k - a)) >= 3 ? x : 0).ToArray(); int c = Array.IndexOf(far, far.Max());
            var one = Rgb(hue[a] / weight[a], Math.Max(0.65, Math.Min(1, sat[a] / weight[a] * 1.25)), 1);
            return (one, far[c] > weight[a] * 0.06 ? Rgb(hue[c] / weight[c], Math.Max(0.65, Math.Min(1, sat[c] / weight[c] * 1.25)), 1) : Rgb((hue[a] / weight[a] + 35) % 360, 0.8, 1));
        }
        private static ((byte, byte, byte), (byte, byte, byte)) FromName(string s) { int n = 0; foreach (char c in s ?? "") n = (n * 31 + c) & 0xffff; return (Rgb(n % 360, 0.85, 1), Rgb((n + 60) % 360, 0.85, 1)); }
        private static (double, double, double) Hsv(double r, double g, double b) { r /= 255; g /= 255; b /= 255; double x = Math.Max(r, Math.Max(g, b)), n = Math.Min(r, Math.Min(g, b)), d = x - n, h = d == 0 ? 0 : x == r ? 60 * (((g - b) / d + 6) % 6) : x == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4); return (h, x == 0 ? 0 : d / x, x); }
        private static (byte, byte, byte) Rgb(double h, double s, double v) { double F(double n) { double k = (n + h / 60) % 6; return v - v * s * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1)); } return ((byte)(F(5) * 255), (byte)(F(3) * 255), (byte)(F(1) * 255)); }

        // ----- the beat and big moments -----

        private static void Listen(bool on) { if (on == _listening) return; _listening = on; if (on) AudioLevels.Frame += OnFrame; else { AudioLevels.Frame -= OnFrame; _level = _fast = _rise = 0; _sent = -1; } }

        /// <summary>A soft pulse with the bass, at most twice a second, so it never turns into a strobe.</summary>
        private static void OnFrame(byte[] f)
        {
            // music is loud all the time, so a beat is the bass going up, not the bass being loud
            double bass = (f[0] + f[1] + f[2] + f[3]) / 4.0, rise = Math.Max(0, bass - _fast); _fast += (bass - _fast) * 0.35; long now = Environment.TickCount64;
            bool beat = rise > 14 && rise > _rise * 1.8 && now - _beatAt >= 480; _rise = _rise * 0.97 + rise * 0.03; if (now < _glowUntil) return;
            if (beat) { _beatAt = now; _level = 1; } else _level = Math.Max(0, _level - 0.045);
            int bright = (int)(Data.Bright * (0.6 + 0.4 * _level)); if (now - _sentAt < 90 || bright == _sent) return; _sentAt = now; _sent = bright;
            foreach (Light l in Data.All) if (l.On && l.Kind != "hue") _ = BrightAsync(l, bright);
        }

        /// <summary>Something an Action could react to. From any thread.</summary>
        public static void OnEvent(string kind)
        {
            if (!Data.On || !Data.Events) return;
            (byte, byte, byte)? c = kind switch { "raid" => (255, 60, 60), "sub" or "resub" or "giftsub" => (170, 80, 255), "cheer" => (255, 200, 40), "bosswon" or "bingo" or "cupwon" => (60, 255, 140), _ => null }; if (c != null) _ = GlowAsync(c.Value, 4);
        }
        /// <summary>One color for a few seconds, and then back to the song's.</summary>
        public static async Task GlowAsync((byte, byte, byte) c, int seconds)
        {
            if (!Data.All.Any(l => l.On)) return; _glowUntil = Environment.TickCount64 + seconds * 1000; await AllAsync(c, c, 100, 300); await Task.Delay(seconds * 1000);
            if (Environment.TickCount64 >= _glowUntil - 50) { await AllAsync(_a, _b, Data.Bright, 1200); _lit = true; }
        }
        public static (byte, byte, byte)? Parse(string hex) { hex = (hex ?? "").Trim().TrimStart('#'); return hex.Length == 6 && int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out int n) ? ((byte)(n >> 16), (byte)(n >> 8), (byte)n) : null; }

        // ----- talking to the lights -----

        private static Task AllAsync((byte, byte, byte) a, (byte, byte, byte) b, int bright, int ms) => Task.WhenAll(Data.All.Where(l => l.On).ToList().Select((l, i) => SetAsync(l, i % 2 == 0 ? a : b, i % 2 == 0 ? b : a, bright, ms)));

        /// <summary>Colors one light. False when it didn't answer.</summary>
        public static async Task<bool> SetAsync(Light l, (byte R, byte G, byte B) a, (byte R, byte G, byte B) b, int bright, int ms)
        {
            if (Resting(l)) return false; int bri = Math.Clamp(bright, 1, 100);
            try
            {
                switch (l.Kind)
                {
                    case "wled":
                        return Heard(l, (await Send(HttpMethod.Post, $"http://{l.Host}/json/state", new { on = true, bri = bri * 255 / 100, transition = ms / 100, seg = new[] { new { id = 0, on = true, fx = 0, col = new[] { new[] { a.R, a.G, a.B }, new[] { b.R, b.G, b.B }, new byte[] { 0, 0, 0 } }.Select(c => c.Select(x => (int)x).ToArray()).ToArray() } } })) != null);
                    case "hue":
                        (double x, double y) = Xy(a); string r = await Send(HttpMethod.Put, $"http://{l.Host}/api/{l.Key}/groups/{l.Group}/action", new { on = true, bri = Math.Max(1, bri * 254 / 100), xy = new[] { Math.Round(x, 4), Math.Round(y, 4) }, transitiontime = ms / 100 }); return Heard(l, r != null && !r.Contains("\"error\""));
                    case "govee":
                        Udp(l.Host, new { msg = new { cmd = "turn", data = new { value = 1 } } }); Udp(l.Host, new { msg = new { cmd = "colorwc", data = new { color = new { r = a.R, g = a.G, b = a.B }, colorTemInKelvin = 0 } } }); Udp(l.Host, new { msg = new { cmd = "brightness", data = new { value = bri } } }); return true;
                }
            }
            catch (Exception ex) { Logger.Debug(LogSource.Core, $"Light {l.Name}: {ex.Message}"); Heard(l, false); }
            return false;
        }
        private static async Task BrightAsync(Light l, int bright)
        {
            if (Resting(l)) return;
            try { if (l.Kind == "wled") Heard(l, await Send(HttpMethod.Post, $"http://{l.Host}/json/state", new { bri = Math.Clamp(bright, 1, 100) * 255 / 100, transition = 0 }) != null); else if (l.Kind == "govee") Udp(l.Host, new { msg = new { cmd = "brightness", data = new { value = Math.Clamp(bright, 1, 100) } } }); } catch { Heard(l, false); }
        }
        // a light that's unplugged gets left alone for a while
        private static bool Resting(Light l) { lock (Rest) return Rest.TryGetValue(l.Id, out DateTime t) && DateTime.UtcNow < t; }
        private static bool Heard(Light l, bool ok) { lock (Rest) if (ok) Rest.Remove(l.Id); else Rest[l.Id] = DateTime.UtcNow.AddSeconds(20); return ok; }

        private static async Task<string> Send(HttpMethod how, string url, object body)
        {
            if (!AtHome(new Uri(url).Host)) return null;
            using HttpRequestMessage q = new(how, url); if (body != null) q.Content = new StringContent(JsonConvert.SerializeObject(body), Encoding.UTF8, "application/json"); using HttpResponseMessage r = await Home.SendAsync(q).ConfigureAwait(false); return r.IsSuccessStatusCode ? await r.Content.ReadAsStringAsync().ConfigureAwait(false) : null;
        }
        private static readonly UdpClient Out = new();
        private static void Udp(string host, object m) { if (!AtHome(host)) return; byte[] b = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(m)); lock (Out) Out.Send(b, b.Length, host, 4003); }
        /// <summary>Only addresses on the home network. Lights never get reached over the internet.</summary>
        internal static bool AtHome(string host) { if (!IPAddress.TryParse(host.Split(':')[0], out IPAddress ip) || ip.AddressFamily != AddressFamily.InterNetwork) return false; byte[] b = ip.GetAddressBytes(); return b[0] == 10 || b[0] == 127 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and < 32 || b[0] == 169 && b[1] == 254; }
        private static (double, double) Xy((byte R, byte G, byte B) c)
        {
            static double L(double v) { v /= 255; return v > 0.04045 ? Math.Pow((v + 0.055) / 1.055, 2.4) : v / 12.92; }
            double r = L(c.R), g = L(c.G), b = L(c.B), x = r * 0.4124 + g * 0.3576 + b * 0.1805, y = r * 0.2126 + g * 0.7152 + b * 0.0722, z = r * 0.0193 + g * 0.1192 + b * 0.9505, s = x + y + z; return s <= 0 ? (0.3127, 0.329) : (x / s, y / s);
        }

        // ----- finding them -----

        private static void Tell(string t) { Said = t; Changed?.Invoke(); }
        private static bool Add(Light l) { lock (Gate) { if (Data.All.Any(x => x.Id == l.Id)) return false; Data.All.Add(l); return true; } }

        /// <summary>Looks around the home network for WLED and Govee, and asks for a Hue bridge.</summary>
        public static async Task<List<string>> FindAsync()
        {
            Tell("Looking around your network…"); int before = Data.All.Count; List<string> bridges = [];
            await Task.WhenAll(FindWled(), FindGovee(), FindHue()); Save();
            int n = Data.All.Count - before; Tell(n > 0 ? $"Found {n} light{(n == 1 ? "" : "s")}." : bridges.Count > 0 ? "" : "No new lights answered. Make sure they're on the same Wi-Fi as this PC, or type an address."); return bridges;

            async Task FindWled()
            {
                using SemaphoreSlim at = new(64);
                await Task.WhenAll(Neighbors().Select(async ip => { await at.WaitAsync(); try { if (await WledAt(ip, 900) is { } l) Add(l); } finally { at.Release(); } }));
            }
            async Task FindHue()
            {
                try { foreach (JToken t in JArray.Parse(await Web.GetStringAsync("https://discovery.meethue.com/"))) if ((string)t["internalipaddress"] is { } ip && AtHome(ip) && Data.All.All(l => l.Host != ip)) bridges.Add(ip); } catch (Exception ex) { Logger.Debug(LogSource.Core, $"Hue: {ex.Message}"); }
            }
            async Task FindGovee()
            {
                try
                {
                    using UdpClient u = new(new IPEndPoint(IPAddress.Any, 4002)); byte[] scan = Encoding.UTF8.GetBytes("{\"msg\":{\"cmd\":\"scan\",\"data\":{\"account_topic\":\"reserve\"}}}"); await u.SendAsync(scan, scan.Length, "239.255.255.250", 4001); using CancellationTokenSource cts = new(3000);
                    while (true) { UdpReceiveResult r = await u.ReceiveAsync(cts.Token); JToken x = JObject.Parse(Encoding.UTF8.GetString(r.Buffer))["msg"]?["data"]; string ip = (string)x?["ip"] ?? r.RemoteEndPoint.Address.ToString(); if (AtHome(ip)) Add(new Light { Kind = "govee", Name = $"Govee {(string)x?["sku"]}".Trim(), Host = ip }); }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { Logger.Debug(LogSource.Core, $"Govee: {ex.Message}"); }
            }
        }

        private static IEnumerable<string> Neighbors() => NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211)
            .Where(n => n.GetIPProperties().GatewayAddresses.Count > 0).SelectMany(n => n.GetIPProperties().UnicastAddresses).Where(a => AtHome(a.Address.ToString())).Select(a => a.Address.ToString()).Take(2).SelectMany(me => Enumerable.Range(1, 254).Select(i => me[..(me.LastIndexOf('.') + 1)] + i)).Distinct();

        private static async Task<Light> WledAt(string host, int ms)
        {
            if (!AtHome(host)) return null;
            try { using CancellationTokenSource cts = new(ms); JObject o = JObject.Parse(await Home.GetStringAsync($"http://{host}/json/info", cts.Token)); return o["leds"] != null ? new Light { Kind = "wled", Name = (string)o["name"] ?? "WLED", Host = host } : null; } catch { return null; }
        }

        /// <summary>Adds a WLED light, or a Govee one, by its address.</summary>
        public static async Task<string> AddAtAsync(string host)
        {
            host = (host ?? "").Trim().Replace("http://", "").TrimEnd('/'); if (!AtHome(host)) return "Type the light's address, like 192.168.1.40. It's in the light's own app.";
            if (await WledAt(host, 3000) is not { } l) return "No WLED light answered there."; bool fresh = Add(l); Save(); Tell(fresh ? $"{l.Name} is in." : $"{l.Name} is already here."); return null;
        }

        /// <summary>Links a Hue bridge. Its button has to be pressed first. Null when it worked.</summary>
        public static async Task<string> LinkHueAsync(string host)
        {
            if (!AtHome(host)) return "That isn't an address on your network.";
            try
            {
                for (int i = 0; i < 15; i++)
                {
                    JToken a = JArray.Parse(await Send(HttpMethod.Post, $"http://{host}/api", new { devicetype = "streamify#pc" }) ?? "[]").FirstOrDefault(); string key = (string)a?["success"]?["username"];
                    if (key != null)
                    {
                        JObject rooms = JObject.Parse(await Send(HttpMethod.Get, $"http://{host}/api/{key}/groups", null) ?? "{}"); int n = 0;
                        foreach (JProperty g in rooms.Properties()) if ((string)g.Value["type"] is "Room" or "Zone" && Add(new Light { Kind = "hue", Name = $"Hue {(string)g.Value["name"]}", Host = host, Key = key, Group = g.Name })) n++;
                        if (n == 0 && Add(new Light { Kind = "hue", Name = "All Hue lights", Host = host, Key = key, Group = "0" })) n++; Save(); Tell($"Linked. {n} room{(n == 1 ? "" : "s")} added."); return null;
                    }
                    if ((int?)a?["error"]?["type"] != 101) return "The bridge didn't answer. Make sure it's plugged in."; await Task.Delay(2000);
                }
                return "Nobody pressed the button in time. Try again.";
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"Hue: {ex.Message}"); return "The bridge didn't answer. Make sure it's plugged in."; }
        }
    }
}
