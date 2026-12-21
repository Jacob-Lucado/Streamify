using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Streamify.Mac
{
    public sealed class ChatMessage
    {
        public string Login = "", Name = "", Text = "", Id = "";
        public bool Mod, Broadcaster;
    }

    /// <summary>Your Twitch chat: reads messages and answers in it, as your own account.</summary>
    public sealed class TwitchChat
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
        private readonly Config _cfg;
        private ClientWebSocket _ws;
        private CancellationTokenSource _cts;
        private readonly SemaphoreSlim _sendGate = new(1, 1);
        private DateTime _lastSend = DateTime.MinValue;

        public bool Connected { get; private set; }
        public event Action<ChatMessage> Message;
        public event Action Changed;

        public TwitchChat(Config cfg) { _cfg = cfg; }

        // ----- signing in (Twitch's "implicit" sign-in, back to a page on this Mac) -----
        public async Task<string> SignInAsync()
        {
            string clientId;
            try { clientId = (string)JsonNode.Parse(await Http.GetStringAsync(Svc.Site + "/api/streamify/v1/config"))?["twitchClientId"] ?? ""; }
            catch { return "Couldn't reach steamvaluechecker.com. Check your connection."; }
            if (clientId.Length == 0) return "Twitch sign-in isn't available right now. Try again later.";

            int port = 0; HttpListener listener = null;
            foreach (int p in new[] { 4003, 49180, 54321, 57689, 64567, 65100 })
            {
                var l = new HttpListener(); l.Prefixes.Add($"http://localhost:{p}/");
                try { l.Start(); listener = l; port = p; break; } catch { l.Close(); }
            }
            if (listener == null) return "Couldn't open a local port for the Twitch sign-in. Close other streaming apps and try again.";

            using (listener)
            {
                string state = Guid.NewGuid().ToString("N");
                string url = "https://id.twitch.tv/oauth2/authorize?response_type=token&client_id=" + clientId +
                             "&redirect_uri=" + Uri.EscapeDataString($"http://localhost:{port}/") + "&scope=" + Uri.EscapeDataString("chat:read chat:edit") +
                             "&state=" + state + "&force_verify=true";
                App.Open(url);
                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
                while (!cts.IsCancellationRequested)
                {
                    var t = listener.GetContextAsync();
                    if (await Task.WhenAny(t, Task.Delay(Timeout.Infinite, cts.Token)) != t) break;
                    var ctx = await t;
                    string path = ctx.Request.Url!.AbsolutePath;
                    if (path == "/")
                    {
                        // the token comes back after a # that only the browser sees, so this little page hands it over
                        Html(ctx, "<p id=m>Finishing up…</p><script>const h=new URLSearchParams(location.hash.slice(1));const q=new URLSearchParams(location.search);" +
                                  "fetch('/token?'+new URLSearchParams({t:h.get('access_token')||'',s:h.get('state')||'',e:q.get('error')||''})).then(()=>{document.getElementById('m').textContent=h.get('access_token')?'Twitch is connected. You can close this tab.':'Twitch sign-in didn\\'t finish. Go back to Streamify and try again.'})</script>");
                        continue;
                    }
                    if (path != "/token") { ctx.Response.StatusCode = 404; ctx.Response.Close(); continue; }
                    string token = ctx.Request.QueryString["t"] ?? "", s = ctx.Request.QueryString["s"] ?? "";
                    ctx.Response.StatusCode = 204; ctx.Response.Close();
                    if (token.Length == 0 || s != state) return "Twitch sign-in didn't finish. Try again.";
                    string login = await ValidateAsync(token);
                    if (login == null) return "Twitch didn't accept that sign-in. Try again.";
                    _cfg.TwitchToken = token; _cfg.TwitchLogin = login; _cfg.Save();
                    await StartAsync();
                    return null;
                }
            }
            return "Twitch sign-in timed out. Try again.";
        }

        public void SignOut()
        {
            Stop();
            _cfg.TwitchToken = ""; _cfg.TwitchLogin = ""; _cfg.Save();
            Changed?.Invoke();
        }

        private static async Task<string> ValidateAsync(string token)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, "https://id.twitch.tv/oauth2/validate");
                req.Headers.Authorization = new AuthenticationHeaderValue("OAuth", token);
                using var res = await Http.SendAsync(req);
                if (!res.IsSuccessStatusCode) return null;
                return (string)JsonNode.Parse(await res.Content.ReadAsStringAsync())?["login"];
            }
            catch { return null; }
        }

        private static void Html(HttpListenerContext ctx, string body)
        {
            byte[] b = Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><title>Streamify</title><body style=\"background:#0b0f17;color:#e6edf6;font:16px -apple-system,sans-serif;display:grid;place-items:center;height:90vh\">" + body);
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.OutputStream.Write(b);
            ctx.Response.Close();
        }

        // ----- chat -----
        public async Task StartAsync()
        {
            Stop();
            if (string.IsNullOrEmpty(_cfg.TwitchToken)) return;
            if (await ValidateAsync(_cfg.TwitchToken) == null)
            {
                Log.Write("The Twitch sign-in ran out. Sign in again in Requests.");
                _cfg.TwitchToken = ""; _cfg.Save(); Changed?.Invoke(); return;
            }
            _cts = new CancellationTokenSource();
            _ = RunAsync(_cts.Token);
        }

        public void Stop()
        {
            try { _cts?.Cancel(); } catch { }
            _cts = null;
            try { _ws?.Abort(); } catch { }
            _ws = null;
            if (Connected) { Connected = false; Changed?.Invoke(); }
        }

        private async Task RunAsync(CancellationToken ct)
        {
            int wait = 2;
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    _ws = new ClientWebSocket();
                    await _ws.ConnectAsync(new Uri("wss://irc-ws.chat.twitch.tv:443"), ct);
                    string chan = _cfg.TwitchLogin.ToLowerInvariant();
                    await RawAsync("CAP REQ :twitch.tv/tags twitch.tv/commands");
                    await RawAsync("PASS oauth:" + _cfg.TwitchToken);
                    await RawAsync("NICK " + chan);
                    await RawAsync("JOIN #" + chan);
                    Connected = true; Changed?.Invoke(); wait = 2;
                    Log.Write("Connected to Twitch chat as " + chan);
                    var buf = new byte[16384]; var sb = new StringBuilder();
                    while (!ct.IsCancellationRequested && _ws.State == WebSocketState.Open)
                    {
                        var r = await _ws.ReceiveAsync(buf, ct);
                        if (r.MessageType == WebSocketMessageType.Close) break;
                        sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
                        if (!r.EndOfMessage) continue;
                        foreach (string line in sb.ToString().Split("\r\n", StringSplitOptions.RemoveEmptyEntries)) await HandleAsync(line);
                        sb.Clear();
                    }
                }
                catch (OperationCanceledException) { return; }
                catch (Exception e) { Log.Write("Twitch chat dropped: " + e.Message); }
                if (Connected) { Connected = false; Changed?.Invoke(); }
                if (ct.IsCancellationRequested) return;
                try { await Task.Delay(TimeSpan.FromSeconds(wait), ct); } catch { return; }
                wait = Math.Min(60, wait * 2);
            }
        }

        private async Task HandleAsync(string line)
        {
            if (line.StartsWith("PING", StringComparison.Ordinal)) { await RawAsync("PONG" + line[4..]); return; }
            if (line.Contains(" NOTICE ") && line.Contains("Login authentication failed"))
            {
                Log.Write("Twitch turned down the chat sign-in.");
                _cfg.TwitchToken = ""; _cfg.Save(); Stop(); return;
            }
            int priv = line.IndexOf(" PRIVMSG #", StringComparison.Ordinal);
            if (priv < 0) return;
            var tags = new Dictionary<string, string>();
            string rest = line;
            if (line.StartsWith('@'))
            {
                int sp = line.IndexOf(' ');
                foreach (string kv in line[1..sp].Split(';')) { int eq = kv.IndexOf('='); if (eq > 0) tags[kv[..eq]] = kv[(eq + 1)..]; }
                rest = line[(sp + 1)..];
            }
            int bang = rest.IndexOf('!');
            int colon = rest.IndexOf(" :", rest.IndexOf(" PRIVMSG #", StringComparison.Ordinal), StringComparison.Ordinal);
            if (bang < 1 || colon < 0) return;
            string badges = tags.GetValueOrDefault("badges", "");
            var msg = new ChatMessage
            {
                Login = rest[1..bang],
                Name = tags.GetValueOrDefault("display-name", "") is { Length: > 0 } dn ? dn.Replace("\\s", " ") : rest[1..bang],
                Text = rest[(colon + 2)..].Trim(),
                Id = tags.GetValueOrDefault("id", ""),
                Broadcaster = badges.Contains("broadcaster/"),
                Mod = tags.GetValueOrDefault("mod", "0") == "1"
            };
            try { Message?.Invoke(msg); } catch (Exception e) { Log.Write("A chat command failed: " + e.Message); }
        }

        /// <summary>Says something in your chat (kept a little apart so Twitch doesn't rate-limit you).</summary>
        public async Task SayAsync(string text, string replyTo = null)
        {
            if (!Connected || string.IsNullOrWhiteSpace(text)) return;
            await _sendGate.WaitAsync();
            try
            {
                var gap = TimeSpan.FromMilliseconds(1100) - (DateTime.UtcNow - _lastSend);
                if (gap > TimeSpan.Zero) await Task.Delay(gap);
                string tag = string.IsNullOrEmpty(replyTo) ? "" : $"@reply-parent-msg-id={replyTo} ";
                await RawAsync($"{tag}PRIVMSG #{_cfg.TwitchLogin.ToLowerInvariant()} :{text.Replace('\n', ' ')[..Math.Min(text.Length, 480)]}");
                _lastSend = DateTime.UtcNow;
            }
            finally { _sendGate.Release(); }
        }

        private readonly SemaphoreSlim _rawGate = new(1, 1);
        private async Task RawAsync(string line)
        {
            var ws = _ws;
            if (ws == null || ws.State != WebSocketState.Open) return;
            await _rawGate.WaitAsync(); // a websocket takes one send at a time
            try { await ws.SendAsync(Encoding.UTF8.GetBytes(line + "\r\n"), WebSocketMessageType.Text, true, CancellationToken.None); }
            catch (Exception e) { Log.Write("Couldn't send to Twitch chat: " + e.Message); }
            finally { _rawGate.Release(); }
        }
    }
}
