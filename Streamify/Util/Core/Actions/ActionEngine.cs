using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Streamify.Util.Configuration;
using Streamify.Util.Core.Twitch;
using Streamify.Util.General;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Streamify.Util.Core.Actions
{
    /// <summary>
    /// Streamify's automation engine, in the spirit of Streamer.bot: actions made of triggers (a chat command, a follow,
    /// a raid, a song change, a timer, a hotkey…) and steps (say something in chat, play a sound, switch an OBS scene,
    /// skip the song, post to Discord…). Everything is saved in actions.json next to the other settings.
    /// </summary>
    public static class ActionEngine
    {
        public static ActionsFile Data { get; private set; } = new();
        public static readonly ObservableCollection<FeedItem> Feed = new();
        public static event Action Changed;
        private static string FilePath => Path.Combine(AppPaths.GetDataDirectory(), "actions.json");
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
        private static readonly ConcurrentDictionary<string, DateTime> Cooldowns = new();
        private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new();
        private static readonly HashSet<string> ChattedThisStream = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Random Rng = new();
        private static Timer _timer;
        private static readonly Dictionary<string, DateTime> TimerLast = new();
        private static bool _live;
        private static bool _started;

        // ---------- saving ----------
        public static void Load()
        {
            try { if (File.Exists(FilePath)) Data = JsonConvert.DeserializeObject<ActionsFile>(File.ReadAllText(FilePath)) ?? new ActionsFile(); }
            catch (Exception e) { Logger.Error(LogSource.Core, "Actions: couldn't read actions.json, starting empty", e); Data = new ActionsFile(); }
        }

        public static void Save()
        {
            try
            {
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonConvert.SerializeObject(Data, Formatting.Indented));
                File.Move(tmp, FilePath, true);
            }
            catch (Exception e) { Logger.Error(LogSource.Core, "Actions: couldn't save", e); }
            Changed?.Invoke();
        }

        public static void Start()
        {
            if (_started) return;
            _started = true;
            Load();
            Obs.SceneChanged += scene => Fire("obsscene", new Dictionary<string, string> { ["scene"] = scene });
            _timer = new Timer(_ => Tick(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(15));
            Application.Current?.Dispatcher.BeginInvoke(Hotkeys.Register);
            if (Data.ObsAutoConnect) _ = Obs.ConnectAsync(Data.ObsHost, Data.ObsPort, Data.ObsPassword);
            GlobalObjects.ReqList.CollectionChanged += (_, e) =>
            {
                if (e.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Add || e.NewItems == null) return;
                foreach (object o in e.NewItems)
                    if (o is Models.RequestObject r)
                        Fire("request", new Dictionary<string, string> { ["user"] = r.Requester ?? "", ["requestTitle"] = r.Title ?? "", ["requestArtist"] = r.Artist ?? "" });
            };
            Fire("start", new Dictionary<string, string>());
        }

        public static void AddFeed(string icon, string text, string detail = "")
        {
            void Add() { Feed.Insert(0, new FeedItem { Icon = icon, Text = text, Detail = detail }); while (Feed.Count > 300) Feed.RemoveAt(Feed.Count - 1); }
            if (Application.Current?.Dispatcher.CheckAccess() == true) Add(); else Application.Current?.Dispatcher.BeginInvoke(Add);
        }

        // ---------- events coming in ----------
        public static void OnChat(string user, string message, bool sub, bool vip, bool mod, bool broadcaster)
        {
            var args = new Dictionary<string, string> { ["user"] = user, ["message"] = message, ["_sub"] = sub ? "1" : "", ["_vip"] = vip ? "1" : "", ["_mod"] = mod ? "1" : "", ["_bc"] = broadcaster ? "1" : "" };
            bool first;
            lock (ChattedThisStream) first = ChattedThisStream.Add(user);
            if (first) Fire("firstchat", args);
            Fire("anychat", args);
            Fire("keyword", args);
            if (message.StartsWith("!")) Fire("command", args);
            Soundboard.OnChat(user, message, sub, vip, mod, broadcaster);
            Counters.OnChat(user, message, mod, broadcaster);
            Room.OnChat(user, message);
            Crowd.OnChat(user, message, first, sub, vip, mod, broadcaster);
            Moments.OnChat(user, message, mod, broadcaster);
        }

        public static void OnStreamOnline() { _live = true; lock (ChattedThisStream) ChattedThisStream.Clear(); AddFeed("🔴", "Stream went live"); Counters.OnLive(); Application.Current?.Dispatcher.BeginInvoke(Moments.Begin); Fire("online", new()); }
        public static void OnStreamOffline() { _live = false; AddFeed("⚫", "Stream ended"); Application.Current?.Dispatcher.BeginInvoke(Moments.End); Fire("offline", new()); }
        public static void OnSongChanged() => Fire("song", new());

        // ---------- matching ----------
        private static bool Allowed(ActionTrigger t, Dictionary<string, string> a) => t.Who switch
        {
            "subs" => a.ContainsKey("_sub") && a["_sub"] == "1" || IsStaff(a),
            "vips" => a.GetValueOrDefault("_vip") == "1" || IsStaff(a),
            "mods" => IsStaff(a),
            "broadcaster" => a.GetValueOrDefault("_bc") == "1",
            _ => true
        };
        private static bool IsStaff(Dictionary<string, string> a) => a.GetValueOrDefault("_mod") == "1" || a.GetValueOrDefault("_bc") == "1";

        private static bool Matches(ActionTrigger t, string kind, Dictionary<string, string> a)
        {
            if (t.Kind != kind) return false;
            int Min() => int.TryParse(t.Value?.Trim(), out int n) ? n : 0;
            switch (kind)
            {
                case "command":
                    {
                        string msg = a.GetValueOrDefault("message", ""), word = msg.Split(' ')[0];
                        var names = (t.Value ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).Select(x => x.StartsWith("!") ? x : "!" + x);
                        if (!names.Any(n => n.Equals(word, StringComparison.OrdinalIgnoreCase))) return false;
                        a["input"] = msg.Length > word.Length ? msg[(word.Length + 1)..].Trim() : "";
                        a["command"] = word;
                        return true;
                    }
                case "keyword": return !string.IsNullOrWhiteSpace(t.Value) && a.GetValueOrDefault("message", "").Contains(t.Value.Trim(), StringComparison.OrdinalIgnoreCase);
                case "reward": return string.IsNullOrWhiteSpace(t.Value) || string.Equals(t.Value.Trim(), a.GetValueOrDefault("reward"), StringComparison.OrdinalIgnoreCase);
                case "cheer": return int.TryParse(a.GetValueOrDefault("bits"), out int b) && b >= Min();
                case "raid": return int.TryParse(a.GetValueOrDefault("viewers"), out int v) && v >= Min();
                case "giftsub": return int.TryParse(a.GetValueOrDefault("count"), out int c) && c >= Min();
                case "resub": return int.TryParse(a.GetValueOrDefault("months"), out int m) && m >= Min();
                case "voice": return (t.Value ?? "").Split(',').Any(x => string.Equals(Voice.Plain(x), a.GetValueOrDefault("said"), StringComparison.OrdinalIgnoreCase));
                case "gameopen" or "gameclose": return string.IsNullOrWhiteSpace(t.Value) || string.Equals(Follow.Program(t.Value), a.GetValueOrDefault("program"), StringComparison.OrdinalIgnoreCase) || string.Equals(t.Value.Trim(), a.GetValueOrDefault("game"), StringComparison.OrdinalIgnoreCase);
                case "mood": return string.IsNullOrWhiteSpace(t.Value) || string.Equals(t.Value.Trim(), a.GetValueOrDefault("mood"), StringComparison.OrdinalIgnoreCase);
                case "timerdone": return string.IsNullOrWhiteSpace(t.Value) || string.Equals(t.Value.Trim(), a.GetValueOrDefault("timer"), StringComparison.OrdinalIgnoreCase);
                case "obsscene": return string.IsNullOrWhiteSpace(t.Value) || string.Equals(t.Value.Trim(), a.GetValueOrDefault("scene"), StringComparison.OrdinalIgnoreCase);
                case "hotkey": return string.Equals(Hotkeys.Normalize(t.Value), a.GetValueOrDefault("hotkey"), StringComparison.OrdinalIgnoreCase);
                case "planpart": return string.IsNullOrWhiteSpace(t.Value) || string.Equals(t.Value.Trim(), a.GetValueOrDefault("part"), StringComparison.OrdinalIgnoreCase);
                case "websocket": return true;
                default: return true;
            }
        }

        /// <summary>Something happened: run every enabled action with a trigger that matches it.</summary>
        public static void Fire(string kind, Dictionary<string, string> args)
        {
            Room.OnEvent(kind, args);
            Bingo.OnEvent(kind, args);
            Lights.OnEvent(kind);
            foreach (var action in Data.Actions.Where(x => x.Enabled).ToList())
            {
                var copy = new Dictionary<string, string>(args, StringComparer.OrdinalIgnoreCase);
                var trig = action.Triggers.FirstOrDefault(t => Matches(t, kind, copy) && Allowed(t, copy));
                if (trig == null) continue;
                _ = Run(action, copy, $"{Catalog.Name(Catalog.Triggers, kind)}");
            }
        }

        /// <summary>Runs an action by name (the Test button, the local API, a Stream Deck, or another action).</summary>
        public static bool RunByName(string name, Dictionary<string, string> args = null, string why = "Run by hand")
        {
            var a = Data.Actions.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (a == null) return false;
            _ = Run(a, args ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), why, ignoreCooldown: true);
            return true;
        }

        public static Task Test(StreamAction a) => Run(a, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["user"] = Settings.TwitchUser?.DisplayName ?? "you", ["input"] = "test", ["message"] = "test" }, "Test", ignoreCooldown: true);

        private static async Task Run(StreamAction action, Dictionary<string, string> args, string why, bool ignoreCooldown = false, int depth = 0)
        {
            if (depth > 5) return;
            string user = args.GetValueOrDefault("user", "");
            if (!ignoreCooldown)
            {
                var now = DateTime.UtcNow;
                if (action.CooldownSeconds > 0 && Cooldowns.TryGetValue(action.Id, out var until) && until > now) return;
                if (action.UserCooldownSeconds > 0 && user.Length > 0 && Cooldowns.TryGetValue(action.Id + "|" + user.ToLowerInvariant(), out var uu) && uu > now) return;
                if (action.CooldownSeconds > 0) Cooldowns[action.Id] = now.AddSeconds(action.CooldownSeconds);
                if (action.UserCooldownSeconds > 0 && user.Length > 0) Cooldowns[action.Id + "|" + user.ToLowerInvariant()] = now.AddSeconds(action.UserCooldownSeconds);
            }
            var gate = action.OneAtATime ? Gates.GetOrAdd(action.Id, _ => new SemaphoreSlim(1, 1)) : null;
            if (gate != null && !await gate.WaitAsync(TimeSpan.FromMinutes(2))) return;
            try
            {
                action.Runs++; action.LastRun = DateTime.Now;
                AddFeed("⚡", $"{action.Name}", $"{why}{(user.Length > 0 ? " · " + user : "")}");
                foreach (var step in action.Steps.Where(s => s.Enabled).ToList())
                {
                    try { if (!await RunStep(step, args, depth)) break; }
                    catch (Exception e) { AddFeed("⚠", $"{action.Name}: {Catalog.Name(Catalog.Steps, step.Kind)} failed", e.Message); Logger.Warning(LogSource.Core, $"Action '{action.Name}' step {step.Kind}: {e.Message}"); }
                }
            }
            finally { gate?.Release(); }
        }

        // ---------- variables in text: %user%, %song%, %random:1-6% … ----------
        public static readonly string[] Variables = { "%user%", "%input%", "%message%", "%reward%", "%bits%", "%viewers%", "%raider%", "%months%", "%tier%", "%count%", "%song%", "%artist%", "%requester%", "%requestTitle%", "%game%", "%gamestats%", "%specs%", "%fps%", "%playtime%", "%town%", "%townlevel%", "%townwins%", "%townplace%", "%news%", "%gpu%", "%cpu%", "%ram%", "%temp%", "%time%", "%date%", "%random:1-100%", "%global:name%", "%counter:name%", "%timer:name%", "%mood%", "%channel%", "%scene%" };

        public static string Fill(string text, Dictionary<string, string> a)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var song = GlobalObjects.CurrentSong;
            return Regex.Replace(text, "%([a-zA-Z]+)(?::([^%]+))?%", m =>
            {
                string key = m.Groups[1].Value.ToLowerInvariant(), arg = m.Groups[2].Value;
                switch (key)
                {
                    case "song": return NameTune.Hiding ? NameTune.Title : song?.Title ?? "";
                    case "artist": return NameTune.Hiding ? "" : song?.Artists ?? "";
                    case "requester": return GlobalObjects.Requester ?? "";
                    case "time": return DateTime.Now.ToString("h:mm tt");
                    case "date": return DateTime.Now.ToString("MMMM d");
                    case "mood": return Room.Mood;
                    case "channel": return Settings.TwitchUser?.DisplayName ?? "";
                    case "random":
                        var r = Regex.Match(arg, @"^(-?\d+)-(-?\d+)$");
                        return r.Success ? Rng.Next(int.Parse(r.Groups[1].Value), int.Parse(r.Groups[2].Value) + 1).ToString() : Rng.Next(1, 101).ToString();
                    case "global": return Data.Globals.GetValueOrDefault(arg, "");
                    case "counter": return Counters.Find(arg)?.Value.ToString("N0") ?? "";
                    case "timer" when arg.Length > 0: return Counters.FindClock(arg)?.Time ?? "";
                    default:
                        foreach (var kv in a) if (kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) return kv.Value ?? "";
                        return key == "game" ? BoosterLink.Game : BoosterLink.Word(key) ?? TownLink.Word(key) ?? m.Value;
                }
            });
        }

        // ---------- steps ----------
        /// <summary>Runs one step. Returning false stops the rest of the action (the "only continue if" steps).</summary>
        private static async Task<bool> RunStep(ActionStep s, Dictionary<string, string> a, int depth)
        {
            string A = Fill(s.A, a), B = Fill(s.B, a), C = Fill(s.C, a);
            int N(string v, int d) => int.TryParse(v?.Trim(), out int n) ? n : d;
            switch (s.Kind)
            {
                case "chat": if (A.Length > 0) await TwitchHandler.SayInChatAsync(Clip(A)); break;
                case "reply": if (A.Length > 0) await TwitchHandler.SayInChatAsync(Clip((a.TryGetValue("user", out var u) && u.Length > 0 ? "@" + u + " " : "") + A)); break;
                case "chatrandom":
                    {
                        var lines = (s.A ?? "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                        if (lines.Count > 0) await TwitchHandler.SayInChatAsync(Clip(Fill(lines[Rng.Next(lines.Count)], a)));
                        break;
                    }
                case "announce": if (A.Length > 0) await TwitchHandler.AnnounceAsync(Clip(A)); break;
                case "shoutout": await Shoutout(A.Length > 0 ? A : a.GetValueOrDefault("raider", a.GetValueOrDefault("user", ""))); break;
                case "timeout": await Timeout(A.Length > 0 ? A : a.GetValueOrDefault("user", ""), Math.Clamp(N(B, 60), 1, 1209600), C); break;
                case "sound": await Sound(A, N(B, 80)); break;
                case "pad": Soundboard.PlayByName(A); break;
                case "video": { (_, string said) = await await OnUi(() => Videos.AddAsync(a.GetValueOrDefault("user") is { Length: > 0 } u ? u : "You", A, own: !a.ContainsKey("user"))); AddFeed("📺", said); break; }
                case "tts": await Speak(A, N(B, 80)); break;
                case "skip": await WebServer.RunCommandAsync("skip"); break;
                case "playpause": await WebServer.RunCommandAsync("play_pause"); break;
                case "volume": await WebServer.RunCommandAsync("vol_set", new JObject { ["value"] = Math.Clamp(N(A, 50), 0, 100) }); break;
                case "queue": if (A.Length > 0) await WebServer.RunCommandAsync("queue_add", new JObject { ["track"] = A, ["requester"] = a.GetValueOrDefault("user", "Actions") }); break;
                case "favorite":
                    {
                        SavedSong pick = await OnUi(() => Favorites.In(A).Where(QueueAdd.CanAdd).OrderBy(_ => Rng.Next()).FirstOrDefault());
                        if (pick != null) await await OnUi(() => QueueAdd.AddAsync(pick));
                        break;
                    }
                case "radio": { string no = await await OnUi(() => RadioPlayer.UseAsync(A)); if (!RadioPlayer.Wanted || no.StartsWith("There's", StringComparison.Ordinal)) throw new InvalidOperationException(no); break; }
                case "fade": await await OnUi(() => MusicTools.FadeAsync()); break;
                case "requests": { string how = A.Trim().ToLowerInvariant(); await WebServer.RunCommandAsync(how is "open" or "on" || (how is not ("close" or "off") && !PlayerControls.RequestsOpen) ? "sr_enable" : "sr_disable"); break; }
                case "counter": if (!await OnUi(() => Counters.Find(A) is { } c && Counters.Do(c, B))) throw new InvalidOperationException($"There's no counter called {A}, or \"{B}\" isn't something it can do."); break;
                case "clock": if (!await OnUi(() => { if (Counters.FindClock(A) is not { } c) return false; Counters.Do(c, B); return true; })) throw new InvalidOperationException($"There's no timer called {A}."); break;
                case "moment": await OnUi(() => { Moments.Mark(A.Length > 0 ? A : "Marked by an Action"); return true; }); break;
                case "bingo": await OnUi(() => { if (A.Trim().Length == 0) return Bingo.Start(); Bingo.Tick(int.TryParse(A.Trim(), out int sq) ? sq - 1 : Bingo.Data.Now?.Cells.FindIndex(c => c.Text.Equals(A.Trim(), StringComparison.OrdinalIgnoreCase)) ?? -1, true); return true; }); break;
                case "karaoke": await OnUi(() => { if (Karaoke.On || A.Equals("stop", StringComparison.OrdinalIgnoreCase)) { Karaoke.Stop(); return false; } return Karaoke.Start(); }); break;
                case "hitmiss": await OnUi(() => { HitOrMiss.Set(A.Equals("on", StringComparison.OrdinalIgnoreCase) || !A.Equals("off", StringComparison.OrdinalIgnoreCase) && !HitOrMiss.On); return true; }); break;
                case "plan": await await OnUi(() => Plan.Do(A)); break;
                case "aux": await OnUi(() => { if (!A.Equals("stop", StringComparison.OrdinalIgnoreCase)) return Aux.Start(); Aux.Stop(); return true; }); break;
                case "cup": await await OnUi(() => Cup.StartAsync()); break;
                case "front": { (_, string said) = await await OnUi(() => QueueRules.FrontAsync(A.Length > 0 ? A.TrimStart('@') : a.GetValueOrDefault("user", ""))); if (a.GetValueOrDefault("user") is { Length: > 0 } u) await TwitchHandler.SayInChatAsync($"@{u} {said}"); break; }
                case "light": if (Lights.Parse(A) is { } c) _ = Lights.GlowAsync(c, Math.Clamp(N(B, 5), 1, 120)); break;
                case "vote": await OnUi(() => NextVote.Start()); break;
                case "boss": await OnUi(() => { Boss.Start(); return true; }); break;
                case "tune": await OnUi(() => { if (NameTune.On) NameTune.Stop(); else NameTune.Start(); return true; }); break;
                case "stopsounds": await OnUi(() => { Soundboard.Stop(); return true; }); break;
                case "popup": await OnUi(() => { Views.WPFUI.PopUpWindow.Show("Streamify", A, B ?? "", null); return true; }); break;
                case "obsscene": await Obs.Scene(A); break;
                case "obssource": await Obs.Source(A, B, string.IsNullOrWhiteSpace(C) ? "toggle" : C.Trim().ToLowerInvariant()); break;
                case "obstext": await Obs.Text(A, B); break;
                case "obsrecord": await Obs.Record(string.IsNullOrWhiteSpace(A) ? "toggle" : A.Trim().ToLowerInvariant()); break;
                case "obsreplay": await Obs.Replay(); break;
                case "obsmute": await Obs.Mute(A, string.IsNullOrWhiteSpace(B) ? "toggle" : B.Trim().ToLowerInvariant()); break;
                case "obsfilter": await Obs.Filter(A, B, string.IsNullOrWhiteSpace(C) ? "toggle" : C.Trim().ToLowerInvariant()); break;
                case "wait": await Task.Delay(Math.Clamp(N(A, 1000), 0, 600_000)); break;
                case "setglobal":
                    {
                        string name = s.A?.Trim() ?? ""; if (name.Length == 0) break;
                        string v = (s.B ?? "").Trim();
                        if (Regex.IsMatch(v, @"^[+-]\d+$") && double.TryParse(Data.Globals.GetValueOrDefault(name, "0"), out double cur)) Data.Globals[name] = (cur + double.Parse(v)).ToString();
                        else Data.Globals[name] = Fill(v, a);
                        Save();
                        break;
                    }
                case "ifglobal":
                    {
                        string v = Data.Globals.GetValueOrDefault(s.A?.Trim() ?? "", "");
                        string op = (B.Length > 0 ? B : "equals").ToLowerInvariant();
                        bool num = double.TryParse(v, out double x) & double.TryParse(C, out double y);
                        return op switch { "above" => num && x > y, "below" => num && x < y, _ => string.Equals(v, C, StringComparison.OrdinalIgnoreCase) };
                    }
                case "chance": return Rng.Next(100) < Math.Clamp(N(A, 50), 0, 100);
                case "runaction":
                    {
                        var other = Data.Actions.FirstOrDefault(x => string.Equals(x.Name, A, StringComparison.OrdinalIgnoreCase));
                        if (other != null) await Run(other, a, "Run by another action", true, depth + 1);
                        break;
                    }
                case "webhook":
                    if (Uri.TryCreate(A, UriKind.Absolute, out var hook) && hook.Host.EndsWith("discord.com"))
                        await Http.PostAsync(hook, new StringContent(JsonConvert.SerializeObject(new { content = Clip(B, 1900), username = "Streamify" }), Encoding.UTF8, "application/json"));
                    break;
                case "http":
                    if (Uri.TryCreate(A, UriKind.Absolute, out var url) && url.Scheme is "https" or "http")
                    {
                        if ((B ?? "").Trim().Equals("POST", StringComparison.OrdinalIgnoreCase)) await Http.PostAsync(url, new StringContent(C ?? "", Encoding.UTF8, C?.TrimStart().StartsWith("{") == true ? "application/json" : "text/plain"));
                        else await Http.GetAsync(url);
                    }
                    break;
                case "program": if (A.Length > 0) Process.Start(new ProcessStartInfo(A, B ?? "") { UseShellExecute = true }); break;
                case "vrnotify": VrBridge.Notify(A.Length > 0 ? A : "Streamify", B); break;
                case "toast":
                    Application.Current?.Dispatcher.BeginInvoke(() => { try { new Microsoft.Toolkit.Uwp.Notifications.ToastContentBuilder().AddText(A.Length > 0 ? A : "Streamify").AddText(B).Show(); } catch { } });
                    break;
            }
            return true;
        }

        private static async Task<T> OnUi<T>(Func<T> f) => await Application.Current.Dispatcher.InvokeAsync(f);

        private static string Clip(string s, int n = 480) => s.Length <= n ? s : s[..(n - 1)] + "…";

        private static async Task<string> UserId(string login)
        {
            login = login.Trim().TrimStart('@').ToLowerInvariant();
            var r = await TwitchHandler.TwitchApi.Helix.Users.GetUsersAsync(logins: new List<string> { login }, accessToken: Settings.TwitchAccessToken);
            return r?.Users?.FirstOrDefault()?.Id ?? throw new InvalidOperationException($"Twitch doesn't know a channel called {login}.");
        }

        private static async Task Shoutout(string channel)
        {
            if (string.IsNullOrWhiteSpace(channel)) return;
            string me = Settings.TwitchUser?.Id ?? throw new InvalidOperationException("Sign in to Twitch first.");
            string login = channel.Trim().TrimStart('@');
            try { await TwitchHandler.TwitchApi.Helix.Chat.SendShoutoutAsync(me, await UserId(login), me, Settings.TwitchAccessToken); }
            catch
            {
                // Twitch's /shoutout needs a permission older sign-ins don't have, and it's limited to one every two minutes; a chat line always works
                await TwitchHandler.SayInChatAsync($"Go show {login} some love: https://twitch.tv/{login.ToLowerInvariant()} 💜");
            }
        }

        private static async Task Timeout(string login, int seconds, string reason)
        {
            if (string.IsNullOrWhiteSpace(login)) return;
            string me = Settings.TwitchUser?.Id ?? throw new InvalidOperationException("Sign in to Twitch first.");
            await TwitchHandler.TwitchApi.Helix.Moderation.BanUserAsync(me, me, new TwitchLib.Api.Helix.Models.Moderation.BanUser.BanUserRequest { UserId = await UserId(login), Duration = seconds, Reason = string.IsNullOrWhiteSpace(reason) ? "Timed out by Streamify" : reason }, Settings.TwitchAccessToken);
        }

        private static Task Sound(string path, int volume)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("Sound file not found", path);
            var done = new TaskCompletionSource<bool>();
            Application.Current.Dispatcher.BeginInvoke(() =>
            {
                var p = new MediaPlayer { Volume = Math.Clamp(volume, 0, 100) / 100.0 };
                p.MediaEnded += (_, _) => { p.Close(); done.TrySetResult(true); };
                p.MediaFailed += (_, e) => { p.Close(); done.TrySetException(e.ErrorException); };
                p.Open(new Uri(Path.GetFullPath(path))); p.Play();
            });
            return Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromMinutes(3)));
        }

        /// <summary>Reads text out with Windows' own voice (the same one Narrator uses).</summary>
        private static Task Speak(string text, int volume) => Task.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var t = Type.GetTypeFromProgID("SAPI.SpVoice");
            if (t == null) throw new InvalidOperationException("Windows' text-to-speech isn't available on this PC.");
            dynamic voice = Activator.CreateInstance(t);
            voice.Volume = Math.Clamp(volume, 0, 100);
            voice.Speak(Clip(text, 400), 0);
        });

        // ---------- timers ----------
        private static void Tick()
        {
            try
            {
                var now = DateTime.UtcNow;
                foreach (var action in Data.Actions.Where(a => a.Enabled).ToList())
                    foreach (var t in action.Triggers.Where(t => t.Kind is "timer" or "timerlive"))
                    {
                        if (t.Kind == "timerlive" && !_live) continue;
                        int minutes = Math.Max(1, int.TryParse(t.Value, out int m) ? m : 10);
                        string key = action.Id + t.GetHashCode();
                        if (!TimerLast.TryGetValue(key, out var last)) { TimerLast[key] = now; continue; } // first run waits one full interval
                        if (now - last < TimeSpan.FromMinutes(minutes)) continue;
                        TimerLast[key] = now;
                        _ = Run(action, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), $"Every {minutes} min");
                    }
            }
            catch { }
        }

        // ---------- starter actions ----------
        public static StreamAction Template(string which) => which switch
        {
            "song" => new StreamAction { Name = "!song", Triggers = { new() { Kind = "command", Value = "!song" } }, Steps = { new() { Kind = "reply", A = "Now playing: %song% by %artist%" } }, UserCooldownSeconds = 15 },
            "raid" => new StreamAction { Name = "Thank raiders", Triggers = { new() { Kind = "raid", Value = "1" } }, Steps = { new() { Kind = "chat", A = "Thank you for the raid, %raider%! Welcome in, all %viewers% of you 💜" }, new() { Kind = "wait", A = "3000" }, new() { Kind = "shoutout", A = "%raider%" } } },
            "follow" => new StreamAction { Name = "Welcome new followers", Triggers = { new() { Kind = "follow" } }, Steps = { new() { Kind = "chat", A = "Thanks for the follow, %user%! 🎉" } } },
            "sub" => new StreamAction { Name = "Thank subs", Triggers = { new() { Kind = "sub" }, new() { Kind = "resub" }, new() { Kind = "giftsub" } }, Steps = { new() { Kind = "chat", A = "Thank you %user% for the support! 💜" } } },
            "hydrate" => new StreamAction { Name = "Hydrate reminder", Triggers = { new() { Kind = "timerlive", Value = "45" } }, Steps = { new() { Kind = "chat", A = "💧 Hydration check! Everyone take a sip." } } },
            "brb" => new StreamAction { Name = "BRB scene", Triggers = { new() { Kind = "hotkey", Value = "Ctrl+Shift+B" } }, Steps = { new() { Kind = "obsscene", A = "BRB" }, new() { Kind = "playpause" } } },
            "dice" => new StreamAction { Name = "!roll", Triggers = { new() { Kind = "command", Value = "!roll, !dice" } }, Steps = { new() { Kind = "reply", A = "🎲 You rolled a %random:1-6%!" } }, UserCooldownSeconds = 10 },
            "counter" => new StreamAction { Name = "Death counter", Triggers = { new() { Kind = "command", Value = "!death", Who = "mods" } }, Steps = { new() { Kind = "setglobal", A = "deaths", B = "+1" }, new() { Kind = "chat", A = "☠ Deaths so far: %global:deaths%" } } },
            "specs" => new StreamAction { Name = "!specs", Triggers = { new() { Kind = "command", Value = "!specs, !pc" } }, Steps = { new() { Kind = "reply", A = "🖥️ %specs%" } }, UserCooldownSeconds = 15 },
            "fps" => new StreamAction { Name = "!fps", Triggers = { new() { Kind = "command", Value = "!fps, !game" } }, Steps = { new() { Kind = "reply", A = "🎮 %gamestats%" } }, UserCooldownSeconds = 15 },
            "newgame" => new StreamAction { Name = "Say what I'm playing", Triggers = { new() { Kind = "gameopen" } }, Steps = { new() { Kind = "chat", A = "🎮 Now playing %game%!" } } },
            "town" => new StreamAction { Name = "!town", Triggers = { new() { Kind = "command", Value = "!town, !hometown" } }, Steps = { new() { Kind = "reply", A = "🏝️ %town%" } }, UserCooldownSeconds = 15 },
            "townnews" => new StreamAction { Name = "Hometown news", Triggers = { new() { Kind = "townwin" }, new() { Kind = "towngold" }, new() { Kind = "townlevel" }, new() { Kind = "townboss" }, new() { Kind = "townplanet" } }, Steps = { new() { Kind = "chat", A = "🏝️ %news%!" } } },
            "townmusic" => new StreamAction { Name = "Storm run music", Triggers = { new() { Kind = "townstart" } }, Steps = { new() { Kind = "favorite" } } },
            _ => new StreamAction()
        };
        public static readonly (string id, string name, string blurb, string icon)[] Templates =
        {
            ("song", "!song command", "Viewers type !song and get the current song and artist.", "MusicNote224"),
            ("raid", "Thank raiders", "Thanks the raider in chat, then gives them a shoutout.", "Rocket24"),
            ("follow", "Welcome followers", "A thank-you in chat for every new follower.", "PersonAdd24"),
            ("sub", "Thank subs and gifts", "Thanks subs, resubs and gifted subs.", "Star24"),
            ("hydrate", "Hydrate reminder", "A friendly reminder in chat every 45 minutes while you're live.", "Drop24"),
            ("dice", "!roll dice", "Rolls a die for whoever asks.", "Games24"),
            ("counter", "Death counter", "Mods type !death and the count goes up and shows in chat.", "NumberSymbol24"),
            ("specs", "!specs command", "Tells viewers what's in your PC. Lucado Booster has to be open.", "Desktop24"),
            ("fps", "!fps command", "Your game, your FPS and how long you've been playing. Lucado Booster has to be open.", "TopSpeed24"),
            ("newgame", "Say what I'm playing", "A message in chat when you start a game. Lucado Booster has to be open.", "Games24"),
            ("town", "!town command", "How you're doing in Hometown: your level, your wins, or the storm run you're in. Needs the app signed in with Upload song info on.", "Location24"),
            ("townnews", "Hometown news", "Tells chat when you win a storm run, win gold in a race or climb ten levels.", "Megaphone24"),
            ("townmusic", "Storm run music", "Queues one of your favorites when you drop into a storm run. Pick a list to get the hype ones.", "Flash24"),
            ("brb", "BRB hotkey", "Ctrl+Shift+B switches OBS to your BRB scene and pauses the music.", "Keyboard24"),
        };
    }

    /// <summary>Global keyboard shortcuts for the "Keyboard shortcut" trigger. They work while a game has focus.</summary>
    public static class Hotkeys
    {
        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        private static HwndSource _src;
        private static readonly Dictionary<int, string> Ids = new();

        public static string Normalize(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            var parts = s.Split('+').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            var mods = new List<string>();
            foreach (var m in new[] { "Ctrl", "Alt", "Shift", "Win" }) if (parts.Any(p => p.Equals(m, StringComparison.OrdinalIgnoreCase) || (m == "Ctrl" && p.Equals("Control", StringComparison.OrdinalIgnoreCase)))) mods.Add(m);
            string key = parts.LastOrDefault(p => !new[] { "ctrl", "control", "alt", "shift", "win" }.Contains(p.ToLowerInvariant())) ?? "";
            return string.Join("+", mods.Append(key.ToUpperInvariant()));
        }

        /// <summary>Whether Windows gave us this combo. It says no when another program already has it.</summary>
        public static bool IsActive(string combo) => Ids.ContainsValue(Normalize(combo));

        public static void Register()
        {
            try
            {
                if (_src == null)
                {
                    _src = new HwndSource(new HwndSourceParameters("StreamifyHotkeys") { Width = 0, Height = 0, WindowStyle = 0 });
                    _src.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
                    {
                        if (msg == 0x0312 && Ids.TryGetValue(w.ToInt32(), out string combo)) { ActionEngine.AddFeed("⌨", $"Shortcut {combo}"); Shortcuts.Press(combo); Soundboard.Press(combo); Counters.Press(combo); ActionEngine.Fire("hotkey", new Dictionary<string, string> { ["hotkey"] = combo }); handled = true; }
                        return IntPtr.Zero;
                    });
                }
                foreach (int id in Ids.Keys) UnregisterHotKey(_src.Handle, id);
                Ids.Clear();
                int next = 0x5300;
                foreach (string combo in ActionEngine.Data.Actions.Where(a => a.Enabled).SelectMany(a => a.Triggers).Where(t => t.Kind == "hotkey").Select(t => Normalize(t.Value)).Where(c => c.Length > 0).Concat(Shortcuts.Combos).Concat(Soundboard.Combos).Concat(Counters.Combos).Distinct())
                {
                    uint mods = 0x4000; // MOD_NOREPEAT
                    if (combo.Contains("Ctrl+")) mods |= 2; if (combo.Contains("Alt+")) mods |= 1; if (combo.Contains("Shift+")) mods |= 4; if (combo.Contains("Win+")) mods |= 8;
                    string key = combo.Split('+').Last();
                    if (key.Length == 1 && char.IsDigit(key[0])) key = "D" + key; // the number row; on its own "5" would be read as key number five
                    if (!Enum.TryParse<System.Windows.Input.Key>(key, true, out var k)) continue;
                    uint vk = (uint)System.Windows.Input.KeyInterop.VirtualKeyFromKey(k);
                    if (RegisterHotKey(_src.Handle, next, mods, vk)) Ids[next++] = combo;
                    else ActionEngine.AddFeed("⚠", $"Shortcut {combo} is already taken by another program");
                }
            }
            catch (Exception e) { Logger.Warning(LogSource.Core, $"Hotkeys: {e.Message}"); }
        }
    }
}
