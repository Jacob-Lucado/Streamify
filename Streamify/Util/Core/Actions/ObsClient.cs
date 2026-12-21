using Newtonsoft.Json.Linq;
using Streamify.Util.General;
using System;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Streamify.Util.Core.Actions
{
    /// <summary>
    /// Talks to OBS Studio over its built-in WebSocket server (Tools, WebSocket Server Settings, protocol v5).
    /// Switches scenes, shows and hides sources, changes text, mutes audio and controls recording, and tells the
    /// action engine when the scene changes.
    /// </summary>
    public static class Obs
    {
        public static event Action<string> SceneChanged;
        public static event Action<string> StatusChanged;
        public static bool Connected => _ws?.State == WebSocketState.Open && _identified;
        public static string Status { get; private set; } = "Not connected";
        private static ClientWebSocket _ws;
        private static bool _identified;
        private static readonly ConcurrentDictionary<string, TaskCompletionSource<JObject>> Pending = new();
        private static readonly SemaphoreSlim SendLock = new(1, 1);
        private static CancellationTokenSource _cts;

        private static void Set(string s) { Status = s; StatusChanged?.Invoke(s); }

        public static async Task<string> ConnectAsync(string host, int port, string password)
        {
            Disconnect();
            _cts = new CancellationTokenSource();
            var ws = new ClientWebSocket();
            try
            {
                Set("Connecting…");
                await ws.ConnectAsync(new Uri($"ws://{host}:{port}"), new CancellationTokenSource(5000).Token);
                _ws = ws;
                var hello = await Receive(ws, _cts.Token);
                var d = hello?["d"] as JObject;
                var identify = new JObject { ["rpcVersion"] = 1, ["eventSubscriptions"] = 1 | 4 }; // general + scenes
                if (d?["authentication"] is JObject auth)
                {
                    if (string.IsNullOrEmpty(password)) { Disconnect(); Set("OBS wants a password"); return "OBS has a password set. Copy it from Tools, WebSocket Server Settings, Show Connect Info."; }
                    string secret = B64(Sha(password + auth["salt"]));
                    identify["authentication"] = B64(Sha(secret + auth["challenge"]));
                }
                await Send(new JObject { ["op"] = 1, ["d"] = identify });
                var ok = await Receive(ws, _cts.Token);
                if (ok?["op"]?.Value<int>() != 2) { Disconnect(); Set("OBS refused the password"); return "OBS didn't accept the password."; }
                _identified = true;
                Set($"Connected to OBS {d?["obsWebSocketVersion"]}");
                _ = Task.Run(() => Loop(ws, _cts.Token));
                return null;
            }
            catch (Exception e)
            {
                try { ws.Dispose(); } catch { }
                _ws = null; Set("Not connected");
                return $"Couldn't reach OBS at {host}:{port}. Is OBS open with the WebSocket server turned on? ({e.Message})";
            }
        }

        public static void Disconnect()
        {
            _identified = false;
            try { _cts?.Cancel(); } catch { }
            try { _ws?.Abort(); _ws?.Dispose(); } catch { }
            _ws = null;
            foreach (var p in Pending.Values) p.TrySetResult(null);
            Pending.Clear();
            Set("Not connected");
        }

        private static async Task Loop(ClientWebSocket ws, CancellationToken ct)
        {
            try
            {
                while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
                {
                    var m = await Receive(ws, ct);
                    if (m == null) break;
                    int op = m["op"]?.Value<int>() ?? -1;
                    if (op == 7 && m["d"]?["requestId"]?.ToString() is string id && Pending.TryRemove(id, out var tcs)) tcs.TrySetResult(m["d"] as JObject);
                    else if (op == 5 && m["d"]?["eventType"]?.ToString() == "CurrentProgramSceneChanged") SceneChanged?.Invoke(m["d"]?["eventData"]?["sceneName"]?.ToString() ?? "");
                }
            }
            catch { }
            if (!ct.IsCancellationRequested) { _identified = false; Set("OBS closed the connection"); }
        }

        private static async Task<JObject> Receive(ClientWebSocket ws, CancellationToken ct)
        {
            var buf = new byte[16384]; var sb = new StringBuilder();
            WebSocketReceiveResult r;
            do
            {
                r = await ws.ReceiveAsync(buf, ct);
                if (r.MessageType == WebSocketMessageType.Close) return null;
                sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
            } while (!r.EndOfMessage);
            return JObject.Parse(sb.ToString());
        }

        private static async Task Send(JObject o)
        {
            var ws = _ws ?? throw new InvalidOperationException("OBS isn't connected.");
            byte[] b = Encoding.UTF8.GetBytes(o.ToString(Newtonsoft.Json.Formatting.None));
            await SendLock.WaitAsync();
            try { await ws.SendAsync(b, WebSocketMessageType.Text, true, CancellationToken.None); } finally { SendLock.Release(); }
        }

        /// <summary>Sends one OBS request and waits for its answer. Throws with OBS's own message if it fails.</summary>
        public static async Task<JObject> Request(string type, JObject data = null)
        {
            if (!Connected) throw new InvalidOperationException("OBS isn't connected. Connect it on the Actions page.");
            string id = Guid.NewGuid().ToString("N");
            var tcs = new TaskCompletionSource<JObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            Pending[id] = tcs;
            await Send(new JObject { ["op"] = 6, ["d"] = new JObject { ["requestType"] = type, ["requestId"] = id, ["requestData"] = data ?? new JObject() } });
            var done = await Task.WhenAny(tcs.Task, Task.Delay(5000));
            Pending.TryRemove(id, out _);
            if (done != tcs.Task || tcs.Task.Result == null) throw new TimeoutException($"OBS didn't answer {type}.");
            var res = tcs.Task.Result;
            if (res["requestStatus"]?["result"]?.Value<bool>() != true) throw new InvalidOperationException($"OBS: {res["requestStatus"]?["comment"] ?? "request failed"}");
            return res["responseData"] as JObject ?? new JObject();
        }

        public static Task Scene(string name) => Request("SetCurrentProgramScene", new JObject { ["sceneName"] = name });

        public static async Task Source(string scene, string source, string how)
        {
            var id = (await Request("GetSceneItemId", new JObject { ["sceneName"] = scene, ["sourceName"] = source }))["sceneItemId"]?.Value<int>() ?? 0;
            bool on = how == "show" || (how == "toggle" && !((await Request("GetSceneItemEnabled", new JObject { ["sceneName"] = scene, ["sceneItemId"] = id }))["sceneItemEnabled"]?.Value<bool>() ?? false));
            await Request("SetSceneItemEnabled", new JObject { ["sceneName"] = scene, ["sceneItemId"] = id, ["sceneItemEnabled"] = on });
        }

        public static Task Text(string source, string text) => Request("SetInputSettings", new JObject { ["inputName"] = source, ["inputSettings"] = new JObject { ["text"] = text } });
        public static Task Record(string how) => Request(how == "start" ? "StartRecord" : how == "stop" ? "StopRecord" : "ToggleRecord");
        public static Task Replay() => Request("SaveReplayBuffer");
        public static Task Mute(string input, string how) => how == "toggle" ? Request("ToggleInputMute", new JObject { ["inputName"] = input }) : Request("SetInputMute", new JObject { ["inputName"] = input, ["inputMuted"] = how == "mute" });

        public static async Task Filter(string source, string filter, string how)
        {
            bool on = how == "on" || (how == "toggle" && !((await Request("GetSourceFilter", new JObject { ["sourceName"] = source, ["filterName"] = filter }))["filterEnabled"]?.Value<bool>() ?? false));
            await Request("SetSourceFilterEnabled", new JObject { ["sourceName"] = source, ["filterName"] = filter, ["filterEnabled"] = on });
        }

        public static async Task<string[]> Scenes()
        {
            var r = await Request("GetSceneList");
            var list = r["scenes"] as JArray;
            if (list == null) return Array.Empty<string>();
            var names = new string[list.Count];
            for (int i = 0; i < list.Count; i++) names[list.Count - 1 - i] = list[i]?["sceneName"]?.ToString() ?? "";
            return names;
        }

        private static byte[] Sha(string s) => SHA256.HashData(Encoding.UTF8.GetBytes(s));
        private static string B64(byte[] b) => Convert.ToBase64String(b);
    }
}
