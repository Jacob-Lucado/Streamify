using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Streamify.Models.Responses;
using Streamify.Util.Configuration;
using Streamify.Util.General;
using Streamify.Views.WPFUI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Streamify.Util.Core
{
    internal sealed class HelpMessage { public long Id; public bool Staff; public string Body = ""; public long At; }
    internal sealed class HelpTicket
    {
        public long Id; public string Subject = "", Status = "", Kind = ""; public long UpdatedAt; public List<HelpMessage> Messages = [];
        public bool Live => Status is not "closed";
        public string State => Status switch { "open" => "Sent, waiting for an answer", "waiting" => "Answered", "resolved" => "Solved", _ => "Closed" };
    }

    /// <summary>Problem reports, questions and ideas sent from the app, and the answers to them.</summary>
    internal static class HelpDesk
    {
        private static DispatcherTimer _tick;
        public static event Action Changed;
        public static List<HelpTicket> Tickets { get; private set; } = [];

        // Lets someone who isn't signed in read the answers to their own reports. It never goes in a backup.
        private static string KeyPath => Path.Combine(AppPaths.GetDataDirectory(), "help.key");
        private static string _key;
        private static string Key
        {
            get
            {
                if (_key != null) return _key;
                try { if (File.Exists(KeyPath)) _key = File.ReadAllText(KeyPath).Trim(); } catch { }
                if (_key?.Length != 48) { _key = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant(); try { File.WriteAllText(KeyPath, _key); } catch { } }
                return _key;
            }
        }

        private static async Task<JObject> Call(HttpMethod how, string path, object body = null)
        {
            using HttpRequestMessage req = new(how, $"{GlobalObjects.ApiUrl}/{path}");
            req.Headers.Add("X-Help-Key", Key);
            string token = null;
            try { token = await StreamifyAuthService.GetAccessTokenAsync(); } catch { } // a broken sign-in is exactly what people report
            if (!string.IsNullOrEmpty(token)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body != null) req.Content = new StringContent(JsonConvert.SerializeObject(body), Encoding.UTF8, "application/json");
            using HttpResponseMessage res = await StreamifyAuthService.BackgroundHttpClient.SendAsync(req);
            string text = await res.Content.ReadAsStringAsync();
            JObject o = null; try { o = JObject.Parse(text); } catch { }
            if (!res.IsSuccessStatusCode) throw new HelpException((string)(o?["error"] ?? o?["message"]) ?? $"The site answered {(int)res.StatusCode}. Try again in a minute.");
            return o ?? [];
        }

        public sealed class HelpException(string message) : Exception(message);
        public static string Why(Exception ex) => ex is HelpException ? ex.Message : "Couldn't reach steamvaluechecker.com. Check your connection and try again. What you wrote is still here.";

        // ----- what goes along with a report -----

        private static object Info(string page) => new { version = GlobalObjects.AppVersion, system = Environment.OSVersion.VersionString, player = Settings.Player.ToString(), page, uptime = Session.Uptime };

        /// <summary>The end of today's log, with anything private taken out.</summary>
        private static List<string> LogTail()
        {
            try
            {
                string f = Directory.GetFiles(Logger.LogDirectoryPath, "*.txt").Where(p => !Path.GetFileName(p).StartsWith("DEBUG-")).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
                if (f == null) return [];
                using FileStream s = new(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (s.Length > 40_000) s.Seek(-40_000, SeekOrigin.End);
                using StreamReader r = new(s);
                return r.ReadToEnd().Split('\n').Skip(s.Length > 40_000 ? 1 : 0).Select(l => Session.Clean(l.TrimEnd())).Where(l => l.Length > 0).Select(l => l.Length > 280 ? l[..280] + "…" : l).TakeLast(80).ToList();
            }
            catch { return []; }
        }

        /// <summary>Exactly what a report carries, for the person to read before sending.</summary>
        public sealed record Details(string Page, List<string> Trail, List<string> Log)
        {
            public string Text => $"Streamify {GlobalObjects.AppVersion}\n{Environment.OSVersion.VersionString}\nMusic from {Settings.Player}\nPage: {Page}\nRunning for: {Session.Uptime}\n\nWhat happened before this\n{string.Join("\n", Trail)}\n\nApp log\n{string.Join("\n", Log)}";
        }
        public static Details Collect() => new(Session.Page, Session.Trail(60), LogTail());

        // ----- sending and reading -----

        public static async Task SendAsync(string kind, string subject, string body, string name, Details details)
        {
            await Call(HttpMethod.Post, "help", new { app = "streamify", kind, subject, body, name, details = details != null, info = Info(details?.Page ?? ""), trail = details?.Trail, log = details?.Log });
            Session.Note("Sent a report");
            await RefreshAsync();
        }
        public static async Task ReplyAsync(long id, string body) { await Call(HttpMethod.Post, "help/reply", new { id, body }); await RefreshAsync(); }
        public static async Task CloseAsync(long id) { await Call(HttpMethod.Post, "help/close", new { id }); await RefreshAsync(); }

        public static async Task RefreshAsync()
        {
            JObject o = await Call(HttpMethod.Get, "help");
            Tickets = (o["tickets"] as JArray ?? []).Select(t => new HelpTicket
            {
                Id = (long)t["id"], Subject = (string)t["subject"] ?? "", Status = (string)t["status"] ?? "", Kind = (string)t["kind"] ?? "", UpdatedAt = (long?)t["updated_at"] ?? 0,
                Messages = (t["messages"] as JArray ?? []).Select(m => new HelpMessage { Id = (long)m["id"], Staff = (bool?)m["staff"] ?? false, Body = (string)m["body"] ?? "", At = (long?)m["at"] ?? 0 }).ToList()
            }).ToList();
            Announce();
            Changed?.Invoke();
        }

        // an answer shows up in the bell, and once as a pop-up
        private static void Announce()
        {
            List<Psa> notes = []; long newest = 0;
            foreach (HelpTicket t in Tickets)
                if (t.Messages.LastOrDefault(m => m.Staff) is { } a && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - a.At < 30L * 86400_000)
                {
                    notes.Add(new Psa { Id = 1_000_000_000 + (int)(a.Id % 1_000_000_000), Author = "Support", Severity = "Low", IsActive = true, CreatedAt = a.At / 1000, MessageText = $"Answer to \"{t.Subject}\":\n{a.Body}\n\nTo write back, open Help and pick Report a problem." });
                    newest = Math.Max(newest, a.Id);
                }
            PsaManager.SetLocal(notes);
            long seen = long.TryParse(Session.Get("help.seen"), out long n) ? n : 0;
            if (newest <= seen) return;
            Session.Set("help.seen", newest.ToString());
            HelpTicket hit = Tickets.First(t => t.Messages.Any(m => m.Id == newest));
            if (!HelpWindow.IsShowing) PopUpWindow.Show("Support answered you", hit.Subject, "Open Help to read it", null);
        }

        public static void Start()
        {
            if (_tick != null) return;
            _tick = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            int n = 0;
            _tick.Tick += async (_, _) =>
            {
                // often while an answer is on its way, hardly ever otherwise
                int every = Tickets.Any(t => t.Status is "open" or "waiting") ? 3 : 60;
                if (n++ % every != 0) return;
                try { await RefreshAsync(); } catch (Exception ex) { Logger.Debug(LogSource.Api, $"Help desk: {ex.Message}"); }
            };
            _tick.Start();
        }
    }
}
