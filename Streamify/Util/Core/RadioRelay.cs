using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Streamify.Util.Core
{
    /// <summary>
    /// Hands the station's sound to the player inside Streamify, without the song names in it. It only answers this PC, and only for
    /// the station that's on.
    /// </summary>
    internal static class RadioRelay
    {
        private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(10), AutomaticDecompression = DecompressionMethods.None, PlaintextStreamFilter = (c, _) => ValueTask.FromResult<Stream>(new OldStation(c.PlaintextStream)) }) { Timeout = Timeout.InfiniteTimeSpan };
        private static TcpListener _door; private static volatile string _ref = "", _url = ""; private static CancellationTokenSource _stop;
        public static string Why { get; private set; } = "";
        /// <summary>Set when the station sends its sound in small files (HLS). Those can't go through here, so the player gets them itself.</summary>
        public static string Hls { get; private set; } = "";

        /// <summary>Hears every song name: which play it was, what the station sent, and where in the sound it was in milliseconds (-1 when that can't be told).</summary>
        public static Action<string, string, double> Note;

        private static int Port() { if (_door == null) { _door = new TcpListener(IPAddress.Loopback, 0); _door.Start(4); _ = Answer(_door); } return ((IPEndPoint)_door.LocalEndpoint).Port; }
        /// <summary>The page that plays the sound comes from here too, so the browser sees one and the same place.</summary>
        public static string Page => $"http://127.0.0.1:{Port()}/player";

        public static string For(string mine, string url)
        {
            int port = Port(); _stop?.Cancel(); _stop = new CancellationTokenSource(); Why = Hls = ""; _url = url; _ref = mine; return $"http://127.0.0.1:{port}/{mine}";
        }
        public static void Stop() { _ref = ""; _stop?.Cancel(); try { _door?.Stop(); } catch { } _door = null; }

        private static async Task Answer(TcpListener door)
        {
            try { while (true) { TcpClient c = await door.AcceptTcpClientAsync().ConfigureAwait(false); _ = Task.Run(() => Serve(c)); } }
            catch (Exception ex) when (ex is ObjectDisposedException or SocketException or InvalidOperationException) { } // the radio was turned off
        }

        private static async Task Serve(TcpClient c)
        {
            using (c)
            {
                try
                {
                    c.NoDelay = true; NetworkStream net = c.GetStream(); byte[] ask = new byte[4096]; int n = 0;
                    while (n < ask.Length) { int k = await net.ReadAsync(ask.AsMemory(n)).AsTask().WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false); if (k == 0) return; n += k; if (Encoding.ASCII.GetString(ask, 0, n).Contains("\r\n\r\n")) break; }
                    string asked = Encoding.ASCII.GetString(ask, 0, n);
                    if (asked.StartsWith("GET /player ", StringComparison.Ordinal)) { byte[] page = Encoding.UTF8.GetBytes(RadioHtml.Page); await net.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {page.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n")).ConfigureAwait(false); await net.WriteAsync(page).ConfigureAwait(false); return; }
                    string mine = _ref; CancellationToken stop = _stop?.Token ?? CancellationToken.None; if (mine.Length == 0 || !asked.StartsWith($"GET /{mine} ", StringComparison.Ordinal)) { await net.WriteAsync("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), stop).ConfigureAwait(false); return; }
                    using HttpResponseMessage r = await OpenAsync(_url, stop).ConfigureAwait(false);
                    if (r == null) { await net.WriteAsync("HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), stop).ConfigureAwait(false); return; }
                    string type = r.Content.Headers.ContentType?.MediaType ?? "audio/mpeg"; if (type is "audio/aacp" or "audio/x-aac") type = "audio/aac"; if (type is "application/octet-stream" or "audio/x-mpeg" or "audio/mpeg3") type = "audio/mpeg";
                    await net.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: {type}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n"), stop).ConfigureAwait(false);
                    int every = int.TryParse(Head(r, "icy-metaint"), out int e) && e is > 0 and < 1 << 20 ? e : 0; double kbps = double.TryParse(Head(r, "icy-br").Split(',')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double b) && b is >= 8 and <= 2000 ? b : 0;
                    await Pump(await r.Content.ReadAsStreamAsync(stop).ConfigureAwait(false), net, every, kbps, mine, stop).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException or ObjectDisposedException or TimeoutException) { } // the player moved on, or the station dropped
                catch (Exception ex) { Why = "the connection dropped"; Logger.Warning(LogSource.Core, $"Radio relay: {ex.Message}"); }
            }
        }

        private static async Task Pump(Stream from, Stream to, int every, double kbps, string mine, CancellationToken stop)
        {
            byte[] buf = new byte[16384]; int left = every, need = 0; List<byte> note = []; bool size = false; long sound = 0;
            while (true)
            {
                using CancellationTokenSource slow = CancellationTokenSource.CreateLinkedTokenSource(stop); slow.CancelAfter(TimeSpan.FromSeconds(20));
                int n = await from.ReadAsync(buf, slow.Token).ConfigureAwait(false); if (n == 0) return; int i = 0;
                while (i < n)
                {
                    if (every == 0) { await to.WriteAsync(buf.AsMemory(i, n - i), stop).ConfigureAwait(false); break; }
                    if (size) { need = buf[i++] * 16; size = false; note.Clear(); if (need == 0) left = every; continue; }
                    if (need > 0) { int k = Math.Min(need, n - i); note.AddRange(buf.AsSpan(i, k)); i += k; need -= k; if (need == 0) { left = every; Note?.Invoke(mine, Words(note.ToArray()), kbps > 0 ? sound * 8 / kbps : -1); } continue; }
                    int m = Math.Min(left, n - i); await to.WriteAsync(buf.AsMemory(i, m), stop).ConfigureAwait(false); i += m; left -= m; sound += m; if (left == 0) size = true;
                }
            }
        }
        private static string Words(byte[] b) { int end = Array.IndexOf(b, (byte)0); if (end < 0) end = b.Length; string t = Encoding.UTF8.GetString(b, 0, end); return t.Contains('\uFFFD') ? Encoding.Latin1.GetString(b, 0, end) : t; } // older stations don't write UTF-8

        private static string Head(HttpResponseMessage r, string k) => r.Headers.TryGetValues(k, out IEnumerable<string> v) || r.Content.Headers.TryGetValues(k, out v) ? v.FirstOrDefault() ?? "" : "";
        /// <summary>The station's own stream, through redirects and the little playlist files many stations hand out. Null with a reason in Why.</summary>
        private static async Task<HttpResponseMessage> OpenAsync(string url, CancellationToken stop)
        {
            for (int hop = 0; hop < 7; hop++)
            {
                if (!Uri.TryCreate(url, UriKind.Absolute, out Uri u) || u.Scheme is not ("http" or "https")) { Why = "that isn't a station address"; return null; }
                using HttpRequestMessage ask = new(HttpMethod.Get, u); ask.Headers.TryAddWithoutValidation("User-Agent", "Streamify/1.0 (steamvaluechecker.com/streamify)"); ask.Headers.TryAddWithoutValidation("Icy-MetaData", "1"); ask.Headers.TryAddWithoutValidation("Accept", "*/*");
                HttpResponseMessage r;
                try { using CancellationTokenSource slow = CancellationTokenSource.CreateLinkedTokenSource(stop); slow.CancelAfter(TimeSpan.FromSeconds(12)); r = await Http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, slow.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested) { Why = "it doesn't answer"; return null; }
                catch (HttpRequestException ex) { Why = "it can't be reached"; Logger.Warning(LogSource.Core, $"Radio: {ex.Message}"); return null; }
                if ((int)r.StatusCode is >= 300 and < 400 && r.Headers.Location is { } to) { url = new Uri(u, to).ToString(); r.Dispose(); continue; }
                if (!r.IsSuccessStatusCode) { Why = (int)r.StatusCode is 401 or 403 or 451 ? "it isn't available where you are" : $"it answered with an error ({(int)r.StatusCode})"; r.Dispose(); return null; }
                string type = (r.Content.Headers.ContentType?.MediaType ?? "").ToLowerInvariant(), path = u.AbsolutePath.ToLowerInvariant();
                if (type.Contains("mpegurl") || type.Contains("scpls") || type.Contains("pls+xml") || path.EndsWith(".pls") || path.EndsWith(".m3u") || path.EndsWith(".m3u8"))
                {
                    using (r)
                    {
                        byte[] some = new byte[32768]; int n = 0; using Stream s = await r.Content.ReadAsStreamAsync(stop).ConfigureAwait(false); while (n < some.Length) { int k = await s.ReadAsync(some.AsMemory(n), stop).ConfigureAwait(false); if (k == 0) break; n += k; }
                        string list = Encoding.UTF8.GetString(some, 0, n); if (list.Contains("#EXT-X-")) { Hls = u.ToString(); Why = "Streamify can't play its kind of stream here"; return null; }
                        Match m = Regex.Match(list, @"https?://[^\s""']+", RegexOptions.IgnoreCase); if (!m.Success) { Why = "its playlist is empty"; return null; } url = m.Value; continue;
                    }
                }
                if (type.StartsWith("text/", StringComparison.Ordinal)) { Why = "that's a web page, not the station itself"; r.Dispose(); return null; }
                return r;
            }
            Why = "it keeps sending Streamify somewhere else"; return null;
        }
    }

    /// <summary>Very old stations answer "ICY 200 OK", which isn't HTTP. This turns that first word into one that is.</summary>
    internal sealed class OldStation(Stream s) : Stream
    {
        private byte[] _head; private int _at;
        public override async ValueTask<int> ReadAsync(Memory<byte> to, CancellationToken stop = default)
        {
            if (_head == null)
            {
                byte[] four = new byte[4]; int n = 0; while (n < 4) { int k = await s.ReadAsync(four.AsMemory(n), stop).ConfigureAwait(false); if (k == 0) break; n += k; }
                _head = n == 4 && four.AsSpan().SequenceEqual("ICY "u8) ? "HTTP/1.0 "u8.ToArray() : four[..n];
            }
            if (_at < _head.Length) { int k = Math.Min(to.Length, _head.Length - _at); _head.AsMemory(_at, k).CopyTo(to); _at += k; return k; }
            return await s.ReadAsync(to, stop).ConfigureAwait(false);
        }
        public override Task<int> ReadAsync(byte[] b, int o, int n, CancellationToken stop) => ReadAsync(b.AsMemory(o, n), stop).AsTask();
        public override int Read(byte[] b, int o, int n) => ReadAsync(b.AsMemory(o, n)).AsTask().GetAwaiter().GetResult();
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> b, CancellationToken stop = default) => s.WriteAsync(b, stop);
        public override Task WriteAsync(byte[] b, int o, int n, CancellationToken stop) => s.WriteAsync(b, o, n, stop);
        public override void Write(byte[] b, int o, int n) => s.Write(b, o, n);
        public override Task FlushAsync(CancellationToken stop) => s.FlushAsync(stop);
        public override void Flush() => s.Flush();
        public override bool CanRead => true; public override bool CanWrite => true; public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long o, SeekOrigin w) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException();
        protected override void Dispose(bool all) { if (all) s.Dispose(); base.Dispose(all); }
    }
}
