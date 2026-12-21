using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Streamify.Util.Configuration;
using Streamify.Util.General;
using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Streamify.Util.Core
{
    /// <summary>
    /// Signs the app in to Steam Value Checker without copying a token: the site hands out a short code, opens a page in
    /// the browser where you sign in and approve it, and the app picks up its own token once you do (like signing in a TV).
    /// </summary>
    internal static class StreamifyLogin
    {
        /// <summary>Raised on the UI thread once the app is signed in.</summary>
        public static event Action SignedIn;

        /// <summary>Who the app is signed in as, from the site. Empty until the first sign-in check.</summary>
        public static string AccountName { get; set; } = "";

        /// <summary>Whether the account has an active supporter pass on the site (unlocks the supporter overlay looks).</summary>
        public static bool Supporter { get; set; }

        /// <summary>The account's overlay id on the site (from signing in), used to look up the current song's lyrics.</summary>
        public static string OverlayId { get; set; } = "";

        private static LoginWindow _open;
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

        public static async Task SignInAsync()
        {
            if (_open != null) { _open.Activate(); return; }
            var win = _open = new LoginWindow();
            win.Closed += (_, _) => { if (_open == win) _open = null; };
            win.Show();
            try
            {
                string device = Environment.MachineName;
                var (start, _) = await Post("login/start", new { device_name = string.IsNullOrWhiteSpace(device) ? "Streamify" : device });
                if (start == null) { win.Fail("Couldn't reach steamvaluechecker.com. Check your connection and try again."); return; }
                string code = (string)start["code"], url = (string)start["url"], id = (string)start["device"];
                int every = Math.Max(1, (int?)start["interval"] ?? 2);
                win.Waiting(code, url);
                ShellHelper.OpenUrl(url);

                DateTime until = DateTime.UtcNow.AddMinutes(10);
                while (!win.Cancelled && DateTime.UtcNow < until)
                {
                    await Task.Delay(every * 1000);
                    if (win.Cancelled) return;
                    var (r, status) = await Post("login/poll", new { device = id });
                    if (status == HttpStatusCode.Gone) break;
                    if (r == null || r["pending"]?.Value<bool>() == true) continue;
                    string token = (string)r["token"];
                    if (string.IsNullOrEmpty(token)) continue;

                    Settings.StreamifyApiKey = token;
                    AccountName = (string)r["name"] ?? "";
                    StreamifyAuthService.Invalidate();
                    await StreamifyAuthService.EnsureAuthenticatedAsync();
                    _ = StreamifyPremiumService.RefreshAsync();
                    Logger.Info(LogSource.Api, "Signed in to Steam Value Checker" + (AccountName.Length > 0 ? $" as {AccountName}." : "."));
                    win.Done(AccountName);
                    try { SignedIn?.Invoke(); } catch (Exception e) { Logger.LogExc(e); }
                    return;
                }
                if (!win.Cancelled) win.Fail("The code ran out before it was approved. Click Sign in to get a new one.");
            }
            catch (Exception e)
            {
                Logger.Error(LogSource.Api, "Streamify sign-in failed", e);
                win.Fail("Something went wrong signing in. Try again in a moment.");
            }
        }

        private static async Task<(JObject, HttpStatusCode)> Post(string path, object body)
        {
            try
            {
                using var content = new StringContent(JsonConvert.SerializeObject(body), Encoding.UTF8, "application/json");
                using HttpResponseMessage res = await Http.PostAsync($"{GlobalObjects.ApiUrl}/{path}", content);
                string text = await res.Content.ReadAsStringAsync();
                return (res.IsSuccessStatusCode ? JObject.Parse(text) : null, res.StatusCode);
            }
            catch { return (null, 0); }
        }

        /// <summary>The little window that shows the code while you approve it on the site.</summary>
        private sealed class LoginWindow : Window
        {
            public bool Cancelled { get; private set; }
            private readonly TextBlock _title = new() { FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
            private readonly TextBlock _code = new() { FontSize = 34, FontWeight = FontWeights.Black, FontFamily = new FontFamily("Consolas"), Foreground = new SolidColorBrush(Color.FromRgb(102, 192, 244)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 14) };
            private readonly TextBlock _text = new() { FontSize = 14, Foreground = new SolidColorBrush(Color.FromRgb(190, 204, 226)), TextWrapping = TextWrapping.Wrap };
            private readonly Button _again = new() { Content = "Open the page again", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0), Visibility = Visibility.Collapsed };
            private readonly Button _close = new() { Content = "Cancel", Padding = new Thickness(14, 6, 14, 6) };
            private string _url;

            public LoginWindow()
            {
                Title = "Sign in to Streamify";
                Width = 440; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
                WindowStartupLocation = Application.Current?.MainWindow?.IsVisible == true ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
                if (Application.Current?.MainWindow?.IsVisible == true) Owner = Application.Current.MainWindow;
                Background = new SolidColorBrush(Color.FromRgb(16, 22, 34));
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
                buttons.Children.Add(_again); buttons.Children.Add(_close);
                var body = new StackPanel { Margin = new Thickness(24) };
                body.Children.Add(_title); body.Children.Add(_code); body.Children.Add(_text); body.Children.Add(buttons);
                Content = body;
                _title.Text = "Getting a sign-in code…";
                _code.Visibility = Visibility.Collapsed;
                _again.Click += (_, _) => { if (_url != null) ShellHelper.OpenUrl(_url); };
                _close.Click += (_, _) => { Cancelled = true; Close(); };
                Closing += (_, _) => Cancelled = true;
            }

            public void Waiting(string code, string url)
            {
                _url = url;
                _title.Text = "Approve this in your browser";
                _code.Text = code; _code.Visibility = Visibility.Visible;
                _text.Text = "We opened steamvaluechecker.com. Sign in with Discord if it asks, check the code matches this one, and click Link this PC. This window updates by itself.";
                _again.Visibility = Visibility.Visible;
            }

            public void Done(string name)
            {
                _title.Text = "You're signed in";
                _code.Text = "✓"; _code.Foreground = new SolidColorBrush(Color.FromRgb(74, 222, 128));
                _text.Text = name.Length > 0 ? $"Streamify is linked to {name}. Your songs and overlays are good to go." : "Streamify is linked to your account. Your songs and overlays are good to go.";
                _again.Visibility = Visibility.Collapsed; _close.Content = "Done";
            }

            public void Fail(string why)
            {
                _title.Text = "Couldn't sign in";
                _code.Visibility = Visibility.Collapsed;
                _text.Text = why;
                _again.Visibility = Visibility.Collapsed; _close.Content = "Close";
            }
        }
    }
}
