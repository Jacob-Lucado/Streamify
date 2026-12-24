using Newtonsoft.Json;
using Streamify.Models;
using Streamify.Models.WebSocket;
using Streamify.Util.General;
using Streamify.Util.Core;
using Streamify.Util.Core.Twitch;
using Streamify.Util.Spotify;

// for Enums
using Streamify.Views;
using SpotifyAPI.Web;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Streamify.Models.Blocklist;
using Streamify.Models.Pear;
using Streamify.Util.Configuration;
using Streamify.Util.Core.APIs;
using Streamify.Util.Core.Pear;
using Streamify.Util.Youtube.YTMYHCH.YtmDesktopApi;
using TwitchLib.Api.Helix.Models.ChannelPoints.UpdateCustomReward;
using TwitchLib.Client.Models;
using Application = System.Windows.Application;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace Streamify.Util.General
{
    public class WebServer
    {
        public bool Run;
        private HttpListener _listener = new();
        private static readonly ConcurrentDictionary<Guid, WebSocket> ConnectedClients = new();
        private static readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, WebSocket>> ChannelClients = new();

        // ---- Command routing (no giant switch) ----
        private delegate Task<string> CommandHandler(WebSocketCommand command);

        private static readonly Dictionary<string, CommandHandler> CommandMap = new(StringComparer.OrdinalIgnoreCase)
        {
            ["youtube"] = HandleYoutubeAsync,
            ["queue_add"] = HandleQueueAddAsync,
            ["vol_set"] = HandleVolSetAsync,
            ["vol_up"] = c => HandleVolumeStepAsync(+5),
            ["vol_down"] = c => HandleVolumeStepAsync(-5),
            ["send_to_chat"] = HandleSendToChatAsync,
            ["block_artist"] = c => { BlockArtist(); return Task.FromResult("Artist blocked."); },
            ["block_all_artists"] = c => { BlockAllArtists(); return Task.FromResult("All artists blocked."); },
            ["block_song"] = async c => { await BlockSong(); return "Song blocked."; },
            ["block_user"] = c =>
            {
                string user = BlockUser();
                return Task.FromResult(!string.IsNullOrWhiteSpace(user) ? $"User {user} blocked" : "No user to block.");
            },
            ["soundboard"] = c => Task.FromResult(Streamify.Util.Core.Soundboard.PlayByName((string)c.Data?["name"] ?? "")),
            ["radio"] = async c => await await Application.Current.Dispatcher.InvokeAsync(() => Streamify.Util.Core.RadioPlayer.UseAsync((string)c.Data?["name"] ?? "")),
            ["soundboard_stop"] = c => { Streamify.Util.Core.Soundboard.Stop(); return Task.FromResult("Sounds stopped."); },
            ["skip"] = HandleSkipAsync,
            ["next"] = HandleSkipAsync,
            ["previous"] = HandlePreviousAsync,
            ["prev"] = HandlePreviousAsync,
            ["play_pause"] = HandlePlayPauseAsync,
            ["pause"] = HandlePlayPauseAsync,
            ["play"] = HandlePlayPauseAsync,
            ["stop_sr_reward"] = HandleStopSrRewardAsync,
            ["play_playlist"] = PlayPlaylist,
            ["queue_clear"] = HandleQueueClearAsync,
            ["sr_enable"] = HandleSrEnableAsync,
            ["sr_disable"] = HandleSrDisableAsync,
            ["sr_open"] = HandleSrEnableAsync,
            ["sr_close"] = HandleSrDisableAsync,
            // Actions: {"action":"run_action","data":{"name":"BRB scene"}} from a Stream Deck, Touch Portal or any script
            ["run_action"] = c => Task.FromResult(Streamify.Util.Core.Actions.ActionEngine.RunByName(c.Data?["name"]?.ToString() ?? "", null, "Called from the local API") ? "Action started." : "No action with that name."),
            ["list_actions"] = c => Task.FromResult(string.Join(", ", Streamify.Util.Core.Actions.ActionEngine.Data.Actions.Select(a => a.Name)))
        };

        private static readonly Lazy<byte[]> WebSocketDocsHtmlBytes = new Lazy<byte[]>(LoadWebSocketDocsHtmlBytes);

        static WebServer()
        {
            WebSocketCommandCatalog.AssertCoversCommandMap(CommandMap.Keys);
        }

        private static byte[] LoadWebSocketDocsHtmlBytes()
        {
            const string resourceName = "Streamify.Resources.WebSocketDocs.html";
            using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
            if (stream == null)
            {
                return Encoding.UTF8.GetBytes(
                    "<!DOCTYPE html><html><body><p>Missing embedded resource " + resourceName + ".</p></body></html>");
            }

            using MemoryStream ms = new MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }

        private static bool TryParseSongRequestToggleScope(WebSocketCommand command,
            out Enums.SongRequestToggleScope scope, out string parseError)
        {
            scope = Enums.SongRequestToggleScope.Both;
            parseError = null;
            if (command.Data == null)
                return true;

            SrScopeData data;
            try
            {
                data = command.Data.ToObject<SrScopeData>();
            }
            catch (JsonException)
            {
                parseError = "Invalid data for song request command.";
                return false;
            }

            if (data == null || string.IsNullOrWhiteSpace(data.Scope))
                return true;

            switch (data.Scope.Trim().ToLowerInvariant())
            {
                case "both":
                    scope = Enums.SongRequestToggleScope.Both;
                    return true;
                case "reward":
                    scope = Enums.SongRequestToggleScope.Reward;
                    return true;
                case "command":
                    scope = Enums.SongRequestToggleScope.Command;
                    return true;
                default:
                    parseError = $"Unknown scope \"{data.Scope}\". Use both, reward, or command.";
                    return false;
            }
        }

        private static async Task<string> HandleSrEnableAsync(WebSocketCommand command)
        {
            if (!TryParseSongRequestToggleScope(command, out Enums.SongRequestToggleScope scope, out string parseError))
                return parseError;
            return await TwitchHandler.SetSongRequestStateAsync(true, scope);
        }

        private static async Task<string> HandleSrDisableAsync(WebSocketCommand command)
        {
            if (!TryParseSongRequestToggleScope(command, out Enums.SongRequestToggleScope scope, out string parseError))
                return parseError;
            return await TwitchHandler.SetSongRequestStateAsync(false, scope);
        }

        // Abstraction for player-specific ops
        private interface IPlayerOps
        {
            Task<string> QueueAddAsync(QueueAddData data);

            Task<string> SetVolumeAsync(int value);

            Task<string> VolumeStepAsync(int change);

            Task<string> SkipAsync();

            Task<string> PreviousAsync();

            Task<string> TogglePlayPauseAsync(string action); // "play", "pause", "play_pause"

            Task<string> SendToChatAsync();
        }

        private sealed class SpotifyOps : IPlayerOps
        {
            public async Task<string> QueueAddAsync(QueueAddData data)
            {
                string trackId = await TwitchHandler.GetTrackIdFromInput(data.Track);
                return await TwitchHandler.AddSongFromWebsocket(trackId, data.Requester ?? "", Enums.PlayerType.Spotify);
            }

            public async Task<string> SetVolumeAsync(int value)
            {
                int volume = MathUtils.Clamp(value, 0, 100);
                await SpotifyApiHandler.SetVolume(volume);
                return $"Volume set to {volume}%";
            }

            public async Task<string> VolumeStepAsync(int change)
            {
                CurrentlyPlayingContext playback = await SpotifyApiHandler.GetPlayback();
                int current = playback?.Device?.VolumePercent ?? 0;
                int newVolume = MathUtils.Clamp(current + change, 0, 100);
                await SpotifyApiHandler.SetVolume(newVolume);
                return $"Volume set to {newVolume}%";
            }

            public async Task<string> SkipAsync()
            {
                await SpotifyApiHandler.SkipSong();
                return "Song skipped.";
            }

            public async Task<string> PreviousAsync()
            {
                await SpotifyApiHandler.SkipPrevious();
                return "Playing previous song.";
            }

            public async Task<string> TogglePlayPauseAsync(string action)
            {
                CurrentlyPlayingContext playbackContext = await SpotifyApiHandler.GetPlayback();
                bool isPlaying = playbackContext?.IsPlaying ?? false;

                if (string.Equals(action, "pause", StringComparison.OrdinalIgnoreCase) || (string.Equals(action, "play_pause", StringComparison.OrdinalIgnoreCase) && isPlaying))
                {
                    await SpotifyApiHandler.PlayPause(Enums.PlaybackAction.Pause);
                    return "Playback paused.";
                }

                await SpotifyApiHandler.PlayPause(Enums.PlaybackAction.Play);
                return "Playback resumed.";
            }

            public Task<string> SendToChatAsync()
            {
                TwitchHandler.SendCurrSong();
                return Task.FromResult("Current song sent to chat.");
            }

            public async Task<string> PlayPlaylist(string playlistId, bool shuffle = false)
            {
                await SpotifyApiHandler.SetShuffle(true);
                await SpotifyApiHandler.PlayFromPlaylist(playlistId);
                return "Playing playlist.";
            }
        }

        private sealed class PearOps : IPlayerOps
        {
            public async Task<string> QueueAddAsync(QueueAddData data)
            {
                if (data == null || string.IsNullOrWhiteSpace(data.Track))
                    return "No track provided.";

                string input = data.Track.Trim();
                string videoId = TwitchHandler.ExtractYouTubeVideoIdFromText(input);

                if (string.IsNullOrEmpty(videoId))
                {
                    PearSearch sr = await PearApi.SearchAsync(input);
                    if (sr != null)
                        videoId = sr.VideoId;
                }

                if (string.IsNullOrEmpty(videoId))
                    return "No valid YouTube video ID found.";

                return await TwitchHandler.AddSongFromWebsocket(videoId, data.Requester ?? string.Empty, Enums.PlayerType.Pear);
            }

            public async Task<string> SetVolumeAsync(int value)
            {
                int volume = MathUtils.Clamp(value, 0, 100);
                await YtmDesktopApi.SetVolumeAsync(volume);
                return $"Volume set to {volume}%";
            }

            public async Task<string> VolumeStepAsync(int change)
            {
                VolumeState vol = await YtmDesktopApi.GetVolume();
                int current = vol.State;
                int newVolume = MathUtils.Clamp(current + change, 0, 100);
                await YtmDesktopApi.SetVolumeAsync(newVolume);
                return $"Volume set to {newVolume}%";
            }

            public async Task<string> SkipAsync()
            {
                await YtmDesktopApi.NextAsync();
                return "Song skipped.";
            }

            public async Task<string> PreviousAsync()
            {
                await YtmDesktopApi.PreviousAsync();
                return "Playing previous song.";
            }

            public async Task<string> TogglePlayPauseAsync(string action)
            {
                SongResponse playback = await YtmDesktopApi.GetCurrentSongAsync();
                bool isPlaying = !playback?.IsPaused ?? false;
                if (string.Equals(action, "pause", StringComparison.OrdinalIgnoreCase) || (string.Equals(action, "play_pause", StringComparison.OrdinalIgnoreCase) && isPlaying))
                {
                    await YtmDesktopApi.PlayPauseAsync();
                    return "Playback paused.";
                }
                await YtmDesktopApi.PlayPauseAsync();
                return "Playback resumed.";
            }

            public Task<string> SendToChatAsync()
            {
                TwitchHandler.SendCurrSong();
                return Task.FromResult("Current song sent to chat.");
            }
        }

        /// <summary>SoundCloud plays inside Streamify, so these go straight to its player.</summary>
        private sealed class RadioOps : IPlayerOps
        {
            // names and links go to a source that can play them, so this is only reached when none is set up
            public Task<string> QueueAddAsync(QueueAddData data) => Task.FromResult("The radio can't take that one. Turn on Spotify, YouTube Music or SoundCloud under Other sources on the Queue page.");
            public async Task<string> SetVolumeAsync(int value) { int v = MathUtils.Clamp(value, 0, 100); await Streamify.Util.Core.RadioPlayer.OnUi(() => Streamify.Util.Core.RadioPlayer.SetVolume(v)); return $"Volume set to {v}%"; }
            public Task<string> VolumeStepAsync(int change) => SetVolumeAsync(Streamify.Util.Core.RadioPlayer.Volume + change);
            private static async Task<string> StepAsync(int by) => await Streamify.Util.Core.RadioPlayer.OnUi(() => Streamify.Util.Core.RadioPlayer.Step(by)) ? $"Now on {Streamify.Util.Core.RadioPlayer.Station?.Name}." : "There's no other station in your list.";
            public Task<string> SkipAsync() => StepAsync(1);
            public Task<string> PreviousAsync() => StepAsync(-1);
            public async Task<string> TogglePlayPauseAsync(string action)
            {
                bool on = string.Equals(action, "play", StringComparison.OrdinalIgnoreCase) || !string.Equals(action, "pause", StringComparison.OrdinalIgnoreCase) && !Streamify.Util.Core.RadioPlayer.Wanted;
                await Streamify.Util.Core.RadioPlayer.OnUi(() => { if (on) Streamify.Util.Core.RadioPlayer.Play(); else Streamify.Util.Core.RadioPlayer.Pause(); }); return on ? "Radio on." : "Radio off.";
            }
            public Task<string> SendToChatAsync() => SoundCloudPlayerOps.SendToChatAsync();
        }

        private sealed class SoundCloudOps : IPlayerOps
        {
            public Task<string> QueueAddAsync(QueueAddData data) => TwitchHandler.AddSongFromWebsocket(data.Track ?? "", data.Requester ?? "", Enums.PlayerType.SoundCloud);

            public async Task<string> SetVolumeAsync(int value)
            {
                int volume = MathUtils.Clamp(value, 0, 100);
                await Streamify.Util.SoundCloud.SoundCloudPlayer.SetVolumeFromAnyThreadAsync(volume);
                return $"Volume set to {volume}%";
            }

            public Task<string> VolumeStepAsync(int change) => SetVolumeAsync(Streamify.Util.SoundCloud.SoundCloudPlayer.Volume + change);

            public async Task<string> SkipAsync() => await Streamify.Util.SoundCloud.SoundCloudPlayer.SkipFromAnyThreadAsync() ? "Song skipped." : "The SoundCloud player isn't ready yet.";

            public async Task<string> PreviousAsync()
            {
                await Streamify.Util.SoundCloud.SoundCloudPlayer.PreviousFromAnyThreadAsync();
                return "Playing previous song.";
            }

            public async Task<string> TogglePlayPauseAsync(string action)
            {
                bool playing = Streamify.Util.SoundCloud.SoundCloudPlayer.IsPlaying;
                if (string.Equals(action, "pause", StringComparison.OrdinalIgnoreCase) || (string.Equals(action, "play_pause", StringComparison.OrdinalIgnoreCase) && playing))
                {
                    await Streamify.Util.SoundCloud.SoundCloudPlayer.PauseFromAnyThreadAsync();
                    return "Playback paused.";
                }
                await Streamify.Util.SoundCloud.SoundCloudPlayer.PlayFromAnyThreadAsync();
                return "Playback resumed.";
            }

            public Task<string> SendToChatAsync()
            {
                TwitchHandler.SendCurrSong();
                return Task.FromResult("Current song sent to chat.");
            }
        }

        /// <summary>Everything Streamify only reads from Windows: a browser, VLC, foobar2000, Qobuz. Uses the system's media controls.</summary>
        private sealed class WindowsOps : IPlayerOps
        {
            private const string NoAnswer = "The player didn't answer. Make sure it's open and playing.";

            public Task<string> QueueAddAsync(QueueAddData data) => Spotify.QueueAddAsync(data);

            public async Task<string> SetVolumeAsync(int value)
            {
                int volume = MathUtils.Clamp(value, 0, 100);
                return await Streamify.Util.Core.WindowsMediaControl.SetVolumeAsync(volume) ? $"Volume set to {volume}%" : "Streamify couldn't find that app in the volume mixer.";
            }

            public async Task<string> VolumeStepAsync(int change)
                => await Streamify.Util.Core.WindowsMediaControl.GetVolumeAsync() is int current ? await SetVolumeAsync(current + change) : "Streamify couldn't find that app in the volume mixer.";

            public async Task<string> SkipAsync() => await Streamify.Util.Core.WindowsMediaControl.SkipAsync() ? "Song skipped." : NoAnswer;

            public async Task<string> PreviousAsync() => await Streamify.Util.Core.WindowsMediaControl.PreviousAsync() ? "Playing previous song." : NoAnswer;

            public async Task<string> TogglePlayPauseAsync(string action)
                => await Streamify.Util.Core.WindowsMediaControl.ToggleAsync(action ?? "play_pause") switch { true => "Playback resumed.", false => "Playback paused.", _ => NoAnswer };

            public Task<string> SendToChatAsync()
            {
                TwitchHandler.SendCurrSong();
                return Task.FromResult("Current song sent to chat.");
            }
        }

        private static readonly IPlayerOps Spotify = new SpotifyOps();
        private static readonly IPlayerOps Radio = new RadioOps();
        private static readonly IPlayerOps SoundCloudPlayerOps = new SoundCloudOps();
        private static readonly IPlayerOps WindowsPlayerOps = new WindowsOps();
        private static readonly IPlayerOps Ytm = new PearOps();

        /// <summary>A song request sent from the Steam Value Checker request page. Same path as any other queue add, so the same rules apply.</summary>
        public static async Task<string> AddFromWebRequestAsync(string track, string requester, bool approved = false)
        {
            (track, string why) = await Streamify.Util.Core.Links.PlayableAsync(track);
            if (why != null) return char.ToUpperInvariant(why[0]) + why[1..];
            return !approved && Streamify.Util.Core.Approvals.On ? await Streamify.Util.Core.Approvals.HoldWebAsync(track, requester) :
                await OpsFor(track).QueueAddAsync(new QueueAddData { Track = track, Requester = requester });
        }

        /// <summary>The song that's on is a guest from another source, so the buttons are for that one.</summary>
        private sealed class GuestOps : IPlayerOps
        {
            public Task<string> QueueAddAsync(QueueAddData data) => OpsFor(data.Track).QueueAddAsync(data);
            public async Task<string> SetVolumeAsync(int value) { int v = MathUtils.Clamp(value, 0, 100); await Streamify.Util.Core.Guests.SetVolumeAsync(v); return $"Volume set to {v}%"; }
            public async Task<string> VolumeStepAsync(int change) => await SetVolumeAsync(await Streamify.Util.Core.Guests.GetVolumeAsync() + change);
            public async Task<string> SkipAsync() { await Streamify.Util.Core.Guests.SkipAsync(); return "Song skipped."; }
            public async Task<string> PreviousAsync() { await Streamify.Util.Core.Guests.RestartAsync(); return "Playing from the start."; }
            public async Task<string> TogglePlayPauseAsync(string action)
            {
                bool play = string.Equals(action, "play", StringComparison.OrdinalIgnoreCase) || !string.Equals(action, "pause", StringComparison.OrdinalIgnoreCase) && !Streamify.Util.Core.Guests.IsPlaying;
                await Streamify.Util.Core.Guests.PlayAsync(play); return play ? "Playback resumed." : "Playback paused.";
            }
            public Task<string> SendToChatAsync() { TwitchHandler.SendCurrSong(); return Task.FromResult("Current song sent to chat."); }
        }
        private static readonly IPlayerOps Guest = new GuestOps();

        /// <summary>Who adds a request: the source it's from when that can play, otherwise the streamer's own player.</summary>
        private static IPlayerOps OpsFor(string track) => OpsOf(Streamify.Util.Core.Guests.Route(track ?? ""));

        /// <summary>"pause", "play" or "next" for the streamer's own player, also while a guest is on.</summary>
        internal static async Task HomePlayerAsync(string what)
        {
            // a station doesn't wait, so it only goes quiet for a request
            if (Settings.Player == Enums.PlayerType.Radio) { await Streamify.Util.Core.RadioPlayer.OnUi(() => Streamify.Util.Core.RadioPlayer.Hush(what == "pause")); return; }
            IPlayerOps o = OpsOf(Settings.Player);
            try
            {
                if (what == "pause") { await o.TogglePlayPauseAsync("pause"); return; }
                if (what == "next") { await o.SkipAsync(); await Task.Delay(1200); }
                await o.TogglePlayPauseAsync("play");
            }
            catch (Exception ex) { Logger.Warning(LogSource.Core, $"The player didn't answer to {what}: {ex.Message}"); }
        }

        private static IPlayerOps GetPlayerOps() => Streamify.Util.Core.Guests.On ? Guest : OpsOf(Settings.Player);

        private static IPlayerOps OpsOf(Enums.PlayerType player)
        {
            switch (player)
            {
                case Enums.PlayerType.Spotify:
                    return Spotify;

                case Enums.PlayerType.Pear:
                    return Ytm;

                case Enums.PlayerType.SoundCloud:
                    return SoundCloudPlayerOps;

                case Enums.PlayerType.Radio:
                    return Radio;

                default:
                    return WindowsPlayerOps;
            }
        }

        public void StartWebServer(int port)
        {
            _listener = new HttpListener();
            if (port is < 1025 or > 65535)
            {
                Logger.Error(LogSource.Core, $"Webserver: Invalid port number {port}.");
                return;
            }

            if (!PortIsFree(port))
            {
                Logger.Error(LogSource.Core, $"Webserver: The Port {port} is blocked. Can't start webserver.");
                return;
            }

            // Setup listener for localhost only
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            // Optionally, support IPv6 localhost
            _listener.Prefixes.Add($"http://[::1]:{port}/");

            if (IsRunningAsAdministrator())
            {
                string localIp = GetLocalIpAddress();
                if (!string.IsNullOrWhiteSpace(localIp))
                {
                    _listener.Prefixes.Add($"http://{localIp}:{port}/");
                }
            }

            try
            {
                _listener.Start();
            }
            catch (Exception ex)
            {
                Logger.Error(LogSource.Core, $"WebServer: Failed to start on port {port}.", ex);
                return;
            }

            Run = true;
            Task.Run(() =>
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    if (Application.Current.MainWindow == null) return;
                    AppShellBridge.Current?.SetWebServerRunning(true);
                });

                Logger.Info(LogSource.Core, $"WebServer: Started on port {port}");
                Logger.Info(LogSource.Core, $"WebSocket: Started on ws://127.0.0.1:{port}");
                if (Settings.WebServerPasswordEnabled && string.IsNullOrEmpty(Settings.WebServerPassword))
                    Logger.Warning(LogSource.Core,
                        "WebServer: Password protection is enabled but no password is set; connections are not authenticated.");
                if (IsRunningAsAdministrator())
                {
                    string localIp = GetLocalIpAddress();
                    if (!string.IsNullOrWhiteSpace(localIp))
                    {
                        Logger.Info(LogSource.Core,
                            $"WebServer: Also listening on LAN http://{localIp}:{port}/ (running as Administrator). Use a WebSocket password if this network is not fully trusted.");
                        RegisterFirewall.EnsureWebServerPortRule(port);
                    }
                }

                while (Run)
                {
                    try
                    {
                        HttpListenerContext context = _listener.GetContext();
                        // Here you could inspect the request to determine if it's a WebSocket request
                        // and call a different method to handle it.
                        if (IsWebSocketRequest(context.Request))
                        {
                            ProcessWebSocketRequest(context);
                        }
                        else
                        {
                            ProcessHttpRequest(context);
                        }
                    }
                    catch (Exception e)
                    {
                        Logger.Error(LogSource.Core, "Error processing websocket request", e);
                    }
                }
            });
        }

        private async void ProcessWebSocketRequest(HttpListenerContext context)
        {
            if (IsWebSocketAuthRequired() && !RequestPasswordMatches(context.Request))
            {
                WriteUnauthorized(context);
                return;
            }

            WebSocketContext webSocketContext = null;
            Guid clientId = Guid.NewGuid();
            string path = context.Request.Url.AbsolutePath;
            WsClientAuthState authState = new() { Authenticated = true };

            try
            {
                webSocketContext = await context.AcceptWebSocketAsync(null);
                WebSocket socket = webSocketContext.WebSocket;

                // Add client to the appropriate channel
                ConcurrentDictionary<Guid, WebSocket> clients = ChannelClients.GetOrAdd(path, _ => new ConcurrentDictionary<Guid, WebSocket>());
                clients.TryAdd(clientId, socket);
                try
                {
                    while (socket.State == WebSocketState.Open)
                    {
                        ArraySegment<byte> buffer = new(new byte[4096]);
                        WebSocketReceiveResult result;

                        try
                        {
                            result = await socket.ReceiveAsync(buffer, CancellationToken.None);
                        }
                        catch (WebSocketException ex)
                        {
                            Logger.Error(LogSource.Core, "Error processing WebSocket request", ex); // Log and break the loop
                            break;
                        }

                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None);
                            break;
                        }

                        if (buffer.Array == null) continue;
                        if (socket.State != WebSocketState.Open) break;
                        string message = Encoding.UTF8.GetString(buffer.Array, buffer.Offset, result.Count);
                        string response = await ProcessMessage(message, authState);

                        if (!string.IsNullOrEmpty(response))
                        {
                            byte[] responseBytes = Encoding.UTF8.GetBytes("Command executed: " + response);
                            await socket.SendAsync(new ArraySegment<byte>(responseBytes), WebSocketMessageType.Text, true, CancellationToken.None);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error(LogSource.Core, "Error processing websocket request", ex); // Fallback logging
                }
                finally
                {
                    if (socket.State != WebSocketState.Closed)
                    {
                        try
                        {
                            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Shutting down", CancellationToken.None);
                        }
                        catch
                        {
                            // Ignore, it might already be closed
                        }
                    }

                    socket.Dispose();
                }
            }
            catch (Exception e)
            {
                Logger.Error(LogSource.Core, "Error processing WebSocket request", e);
            }
            finally
            {
                if (ChannelClients.TryGetValue(path, out ConcurrentDictionary<Guid, WebSocket> clients))
                {
                    clients.TryRemove(clientId, out _);
                }

                webSocketContext?.WebSocket?.Dispose();
            }
        }

        private readonly ConcurrentDictionary<WebSocket, SemaphoreSlim> _sendLocks = new();

        private async Task SafeSendAsync(WebSocket socket, byte[] data, WebSocketMessageType type)
        {
            SemaphoreSlim sem = _sendLocks.GetOrAdd(socket, _ => new SemaphoreSlim(1, 1));
            await sem.WaitAsync();
            try
            {
                if (socket.State == WebSocketState.Open)
                    await socket.SendAsync(new ArraySegment<byte>(data), type, true, CancellationToken.None);
            }
            finally
            {
                sem.Release();
            }
        }

        /// <summary>How many overlays or tools are connected to a channel right now (sound levels only run while someone listens).</summary>
        public int ClientCount(string path) => ChannelClients.TryGetValue(path, out var c) ? c.Count(kv => kv.Value.State == WebSocketState.Open) : 0;

        /// <summary>Sends raw bytes to everyone on a channel, skipping anyone who's still busy with the last message (for sound levels, where only the newest frame matters).</summary>
        public void BroadcastBytesNoWait(string path, byte[] data)
        {
            if (!ChannelClients.TryGetValue(path, out var clients)) return;
            foreach (var pair in clients.ToArray())
            {
                if (pair.Value.State != WebSocketState.Open) { clients.TryRemove(pair.Key, out _); continue; }
                if (!SendingNow.TryAdd(pair.Key, 0)) continue;
                _ = pair.Value.SendAsync(data, WebSocketMessageType.Binary, true, CancellationToken.None)
                    .ContinueWith(_ => SendingNow.TryRemove(pair.Key, out byte _b));
            }
        }
        private static readonly ConcurrentDictionary<Guid, byte> SendingNow = new();

        public async Task BroadcastToChannelAsync(string path, string message)
        {
            if (!ChannelClients.TryGetValue(path, out ConcurrentDictionary<Guid, WebSocket> clients))
                return;

            byte[] messageBytes = Encoding.UTF8.GetBytes(message);

            foreach (KeyValuePair<Guid, WebSocket> pair in clients.ToArray())
            {
                Guid id = pair.Key;
                WebSocket socket = pair.Value;

                try
                {
                    if (socket.State == WebSocketState.Open)
                    {
                        await SafeSendAsync(socket, messageBytes, WebSocketMessageType.Text);
                    }
                    else
                    {
                        clients.TryRemove(id, out _);
                        socket.Dispose();
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error(LogSource.Core, "Error broadcasting websocket message.", ex);
                    clients.TryRemove(id, out _);
                    socket.Dispose();
                }
            }
        }

        // ---- New ProcessMessage using the router ----
        private sealed class WsClientAuthState
        {
            public bool Authenticated;
        }

        private static bool IsWebSocketAuthRequired() =>
            Settings.WebServerPasswordEnabled && !string.IsNullOrEmpty(Settings.WebServerPassword);

        private static bool PasswordMatches(string provided)
        {
            string expected = Settings.WebServerPassword ?? "";
            if (string.IsNullOrEmpty(expected) || provided == null)
                return false;

            byte[] a = Encoding.UTF8.GetBytes(provided);
            byte[] b = Encoding.UTF8.GetBytes(expected);
            if (a.Length != b.Length)
                return false;

            int diff = 0;
            for (int i = 0; i < a.Length; i++)
                diff |= a[i] ^ b[i];
            return diff == 0;
        }

        private static string ExtractRequestPassword(HttpListenerRequest request)
        {
            if (request == null)
                return null;

            string query = request.QueryString["password"];
            if (!string.IsNullOrEmpty(query))
                return query;

            string header = request.Headers["X-Streamify-Password"];
            if (!string.IsNullOrEmpty(header))
                return header;

            string authorization = request.Headers["Authorization"];
            if (!string.IsNullOrEmpty(authorization) &&
                authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                return authorization.Substring("Bearer ".Length).Trim();

            return null;
        }

        private static bool RequestPasswordMatches(HttpListenerRequest request) =>
            PasswordMatches(ExtractRequestPassword(request));

        private static string ExtractAuthPassword(WebSocketCommand command)
        {
            if (!string.IsNullOrEmpty(command.Password))
                return command.Password;

            if (command.Data == null)
                return null;

            try
            {
                return command.Data.Value<string>("password");
            }
            catch
            {
                return null;
            }
        }

        private static async Task<string> ProcessMessage(string message, WsClientAuthState authState)
        {
            if (string.IsNullOrWhiteSpace(message))
                return "";

            WebSocketCommand command;
            try
            {
                command = JsonConvert.DeserializeObject<WebSocketCommand>(message);
            }
            catch (JsonException)
            {
                return "Invalid JSON.";
            }

            if (command == null || string.IsNullOrWhiteSpace(command.Action))
                return "Invalid command format.";

            bool authRequired = IsWebSocketAuthRequired();

            if (string.Equals(command.Action, "auth", StringComparison.OrdinalIgnoreCase))
            {
                if (!authRequired)
                    return "Password protection is disabled; no auth needed.";

                if (string.IsNullOrEmpty(Settings.WebServerPassword))
                    return "Password protection is enabled but no password is set in Settings.";

                if (PasswordMatches(ExtractAuthPassword(command)))
                {
                    authState.Authenticated = true;
                    return "Authenticated.";
                }

                authState.Authenticated = false;
                return "Authentication failed.";
            }

            if (authRequired && !authState.Authenticated)
            {
                if (string.IsNullOrEmpty(Settings.WebServerPassword))
                    return "Unauthorized. Password protection is enabled but no password is set in Settings.";

                if (PasswordMatches(ExtractAuthPassword(command)))
                    authState.Authenticated = true;
                else
                    return "Unauthorized. Authenticate with {\"action\":\"auth\",\"data\":{\"password\":\"...\"}}, include \"password\" on the command, or connect with ?password=...";
            }

            if (CommandMap.TryGetValue(command.Action, out CommandHandler handler))
            {
                return await handler(command);
            }

            return $"Unknown action: {command.Action}";
        }

        /// <summary>Runs one of the built-in commands (skip, play_pause, vol_set, queue_add…) from inside the app, for Actions.</summary>
        public static async Task<string> RunCommandAsync(string action, Newtonsoft.Json.Linq.JObject data = null)
        {
            if (!CommandMap.TryGetValue(action, out CommandHandler handler)) return $"Unknown action: {action}";
            return await handler(new WebSocketCommand { Action = action, Data = data });
        }

        // ---- Command Handlers ----
        private static Task<string> HandleYoutubeAsync(WebSocketCommand command)
        {
            if (command.Data == null) return Task.FromResult("Missing data for youtube.");
            YoutubeData youtubeData = command.Data.ToObject<YoutubeData>();
            if (youtubeData == null) return Task.FromResult("Invalid data for youtube.");
            if (!Equals(GlobalObjects.YoutubeData, youtubeData))
                GlobalObjects.YoutubeData = youtubeData;
            return Task.FromResult(string.Empty);
        }

        private static async Task<string> HandleQueueAddAsync(WebSocketCommand command)
        {
            if (command.Data == null) return "Missing data for queue_add.";
            QueueAddData queueData = command.Data.ToObject<QueueAddData>();
            if (queueData == null) return "Invalid data for queue_add.";

            (queueData.Track, string why) = await Streamify.Util.Core.Links.PlayableAsync(queueData.Track);
            if (why != null) return char.ToUpperInvariant(why[0]) + why[1..];
            return await OpsFor(queueData.Track).QueueAddAsync(queueData);
        }

        private static async Task<string> HandleVolSetAsync(WebSocketCommand command)
        {
            if (command.Data == null) return "Missing data for vol_set.";
            VolumeData volData = command.Data.ToObject<VolumeData>();
            if (volData == null) return "Invalid data for vol_set.";

            IPlayerOps ops = GetPlayerOps();
            return await ops.SetVolumeAsync(MathUtils.Clamp(volData.Value, 0, 100));
        }

        private static async Task<string> HandleVolumeStepAsync(int change)
        {
            IPlayerOps ops = GetPlayerOps();
            return await ops.VolumeStepAsync(change);
        }

        private static async Task<string> HandleSkipAsync(WebSocketCommand command)
        {
            IPlayerOps ops = GetPlayerOps();
            return await ops.SkipAsync();
        }

        private static async Task<string> HandlePreviousAsync(WebSocketCommand command)
        {
            IPlayerOps ops = GetPlayerOps();
            return await ops.PreviousAsync();
        }

        private static async Task<string> HandleQueueClearAsync(WebSocketCommand command)
        {
            await Application.Current.Dispatcher.InvokeAsync(() => GlobalObjects.ReqList.Clear());
            await StreamifyApi.ClearQueueAsync(JsonConvert.SerializeObject(new { uuid = Settings.Uuid }));
            await GlobalObjects.QueueUpdateQueueWindow();
            await SongFetcher.RefreshWebServerPayloadAsync();
            return "Queue cleared.";
        }

        private static async Task<string> HandlePlayPauseAsync(WebSocketCommand command)
        {
            IPlayerOps ops = GetPlayerOps();
            return await ops.TogglePlayPauseAsync(command.Action);
        }

        private static async Task<string> HandleSendToChatAsync(WebSocketCommand command)
        {
            IPlayerOps ops = GetPlayerOps();
            return await ops.SendToChatAsync();
        }

        private static async Task<string> HandleStopSrRewardAsync(WebSocketCommand command)
        {
            if (TwitchHandler.TwitchApi == null)
                return "Twitch is not connected.";

            foreach (string rewardId in await TwitchManagedRewards.FilterManagedAsync(Settings.TwRewardId))
            {
                try
                {
                    await TwitchHandler.TwitchApi.Helix.ChannelPoints.UpdateCustomRewardAsync(
                        Settings.TwitchUser.Id, rewardId, new UpdateCustomRewardRequest
                        {
                            IsPaused = true
                        }, Settings.TwitchAccessToken);
                }
                catch (Exception ex)
                {
                    Logger.Error(LogSource.Twitch, $"Could not pause reward {rewardId}.", ex);
                }
            }
            return "Song request rewards stopped.";
        }

        private static async Task<string> PlayPlaylist(WebSocketCommand command)
        {
            PlayPlaylistData playlistData = command.Data.ToObject<PlayPlaylistData>();
            if (playlistData == null) return "Invalid data for play_playlist.";
            await SpotifyApiHandler.SetShuffle(playlistData.Shuffle);
            await SpotifyApiHandler.PlayFromPlaylist(playlistData.playlist);
            return "Playing playlist.";
        }

        private static string BlockUser()
        {
            if (GlobalObjects.ReqList.All(o => o.Trackid != GlobalObjects.CurrentSong.SongId)) return "";
            {
                RequestObject req =
                    GlobalObjects.ReqList.FirstOrDefault(o => o.Trackid == GlobalObjects.CurrentSong.SongId);
                if (req == null) return "";
                Settings.UserBlacklist.Add(new BlockedUser()
                {
                    Username = req.Requester
                });
                Settings.UserBlacklist = Settings.UserBlacklist;
                return req.Requester;
            }
        }

        private static async Task BlockSong()
        {
            Streamify.Models.Spotify.TrackInfo song = GlobalObjects.CurrentSong;
            if (string.IsNullOrEmpty(song?.SongId)) return;
            if (Settings.Player != Enums.PlayerType.Spotify)
            {
                // not a Spotify track, so block it with what the player told us
                Settings.SongBlacklist.Add(new BlockedSong { Id = song.SongId, Artist = song.Artists ?? "", Title = song.Title ?? "" });
                Settings.SongBlacklist = Settings.SongBlacklist;
                await GetPlayerOps().SkipAsync();
                await BlocklistUi.RefreshArtistsAsync();
                return;
            }
            FullTrack result = await SpotifyApiHandler.GetTrack(song.SongId);
            if (result != null)
                Settings.SongBlacklist.Add(new BlockedSong()
                {
                    Id = result.Id,
                    Artist = string.Join(", ", result.Artists.Select(o => o.Name).ToList()),
                    Title = result.Name
                });
            Settings.SongBlacklist = Settings.SongBlacklist;
            await SpotifyApiHandler.SkipSong();
            await BlocklistUi.RefreshArtistsAsync();
        }

        private static void BlockAllArtists()
        {
            if (GlobalObjects.CurrentSong?.FullArtists is not { Count: > 0 } artists) { BlockArtist(); return; }
            foreach (SimpleArtist currentSongFullArtist in artists)
            {
                Settings.ArtistBlacklist.Add(new BlockedArtist()
                {
                    Id = currentSongFullArtist.Id,
                    Name = currentSongFullArtist.Name
                });
            }
            Settings.ArtistBlacklist = Settings.ArtistBlacklist;
        }

        private static void BlockArtist()
        {
            // Songs from other players only come with the artist's name.
            SimpleArtist first = GlobalObjects.CurrentSong?.FullArtists?.FirstOrDefault();
            string name = first?.Name ?? GlobalObjects.CurrentSong?.Artists;
            if (string.IsNullOrWhiteSpace(name)) return;
            Settings.ArtistBlacklist.Add(new BlockedArtist() { Id = first?.Id ?? "", Name = name });
            Settings.ArtistBlacklist = Settings.ArtistBlacklist;
        }

        private static bool IsWebSocketRequest(HttpListenerRequest request)
        {
            return request.IsWebSocketRequest;
        }

        private static string GetLocalIpAddress()
        {
            IPHostEntry host = Dns.GetHostEntry(Dns.GetHostName());
            return (from ip in host.AddressList where ip.AddressFamily == AddressFamily.InterNetwork select ip.ToString()).FirstOrDefault();
        }

        public static bool IsRunningAsAdministrator()
        {
            try
            {
                WindowsIdentity identity = WindowsIdentity.GetCurrent();
                WindowsPrincipal principal = new(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch (Exception)
            {
                return false;
            }
        }

        public void StopWebServer()
        {
            Run = false;
            Logger.Info(LogSource.Core, "WebServer: Stopped");
            try
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    if (Application.Current.MainWindow == null) return;
                    AppShellBridge.Current?.SetWebServerRunning(false);
                });
            }
            catch
            {
                // Shutdown may already be tearing down the dispatcher.
            }

            try
            {
                _listener.Stop();
            }
            catch
            {
                // Listener may already be stopped.
            }

            RegisterFirewall.RemoveWebServerPortRule();
        }

        private static bool PortIsFree(int port)
        {
            IPGlobalProperties properties = IPGlobalProperties.GetIPGlobalProperties();

            // Check active TCP connections
            bool isTcpPortUsed = properties.GetActiveTcpConnections().Any(c => c.LocalEndPoint.Port == port);

            // Check TCP listeners
            bool isTcpListenerUsed = properties.GetActiveTcpListeners().Any(l => l.Port == port);

            // Check UDP listeners
            bool isUdpListenerUsed = properties.GetActiveUdpListeners().Any(l => l.Port == port);

            // If any of these checks return true, the port is in use
            return !(isTcpPortUsed || isTcpListenerUsed || isUdpListenerUsed);
        }

        private void ProcessHttpRequest(HttpListenerContext context)
        {
            string rawPath = context.Request.Url.AbsolutePath ?? "/";
            string path = rawPath.TrimEnd('/');
            if (path.Length == 0)
                path = "/";

            if (string.Equals(path, "/ws-docs", StringComparison.OrdinalIgnoreCase))
            {
                WriteHttpResponse(context, WebSocketDocsHtmlBytes.Value, "text/html; charset=utf-8", 200);
                return;
            }

            if (string.Equals(path, "/ws-commands.json", StringComparison.OrdinalIgnoreCase))
            {
                byte[] json = Encoding.UTF8.GetBytes(WebSocketCommandCatalog.ToJson());
                WriteHttpResponse(context, json, "application/json; charset=utf-8", 200);
                return;
            }

            if (IsWebSocketAuthRequired() && !RequestPasswordMatches(context.Request))
            {
                WriteUnauthorized(context);
                return;
            }

            if (string.IsNullOrWhiteSpace(GlobalObjects.ApiResponse))
            {
                byte[] err = Encoding.UTF8.GetBytes("{\"error\":\"Payload not available yet.\"}");
                WriteHttpResponse(context, err, "application/json; charset=utf-8", 503);
                return;
            }

            byte[] responseBytes = Encoding.UTF8.GetBytes(GlobalObjects.ApiResponse);
            WriteHttpResponse(context, responseBytes, "application/json; charset=utf-8", 200);
        }

        private static void WriteUnauthorized(HttpListenerContext context)
        {
            byte[] body = Encoding.UTF8.GetBytes(
                "{\"error\":\"Unauthorized. Pass ?password= on the URL or send header X-Streamify-Password.\"}");
            WriteHttpResponse(context, body, "application/json; charset=utf-8", 401);
        }

        private static void WriteHttpResponse(HttpListenerContext context, byte[] body, string contentType, int statusCode)
        {
            HttpListenerResponse response = context.Response;
            response.StatusCode = statusCode;
            response.ContentLength64 = body.Length;
            response.Headers.Add("Access-Control-Allow-Origin", "*");
            response.Headers.Add("Access-Control-Allow-Methods", "POST, GET, OPTIONS");
            response.ContentType = contentType;
            response.ContentEncoding = Encoding.UTF8;
            using Stream output = response.OutputStream;
            output.Write(body, 0, body.Length);
        }
    }
}