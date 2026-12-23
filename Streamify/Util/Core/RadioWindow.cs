using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

namespace Streamify.Util.Core
{
    /// <summary>The browser the radio plays in. It stays off the screen: a hidden one would be put to sleep.</summary>
    internal sealed class RadioWindow : Window
    {
        private readonly WebView2 _web = new(); private bool _ready, _gone; private readonly Queue<string> _wait = new();

        public RadioWindow()
        {
            Title = "Streamify radio"; Width = 300; Height = 120; WindowStartupLocation = WindowStartupLocation.Manual; Left = Top = -20000; WindowStyle = WindowStyle.ToolWindow; ShowInTaskbar = false; ShowActivated = false; Content = _web; Loaded += async (_, _) => await Open();
        }

        private async Task Open()
        {
            try
            {
                string root = Path.Combine(AppPaths.GetDataDirectory(), "radio-player"); Directory.CreateDirectory(root);
                CoreWebView2EnvironmentOptions o = new("--autoplay-policy=no-user-gesture-required --disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows --disable-features=HardwareMediaKeyHandling");
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(root, "browser"), o); await _web.EnsureCoreWebView2Async(env); CoreWebView2 w = _web.CoreWebView2;
                string page = RadioRelay.Page; w.Settings.AreDevToolsEnabled = false; w.Settings.IsStatusBarEnabled = false;
                w.NewWindowRequested += (_, a) => a.Handled = true; w.NavigationStarting += (_, a) => { if (a.Uri != page) a.Cancel = true; };
                w.ProcessFailed += (_, _) => Dispatcher.BeginInvoke(() => { if (!_gone) RadioPlayer.OnBroken(); });
                w.WebMessageReceived += (_, a) => { if (a.WebMessageAsJson.Contains("\"type\":\"page\"")) { _ready = true; while (_wait.TryDequeue(out string s)) Run(s); } else RadioPlayer.OnMessage(a.WebMessageAsJson); };
                w.Navigate(page);
            }
            catch (WebView2RuntimeNotFoundException) { RadioPlayer.OnBroken("The radio needs Microsoft's WebView2. Get it from microsoft.com/edge/webview2, then restart Streamify."); }
            catch (Exception ex) when (!_gone) { Logger.Error(LogSource.Core, "The radio couldn't start.", ex); RadioPlayer.OnBroken("The radio couldn't start. Restart Streamify and try again."); }
            catch { } // closed while it was starting
        }

        public async void Run(string script)
        {
            if (_gone) return; if (!_ready) { _wait.Enqueue(script); return; }
            try { await _web.CoreWebView2.ExecuteScriptAsync(script); } catch (Exception ex) { Logger.Warning(LogSource.Core, $"Radio: {ex.Message}"); }
        }
        public void Shut() { _gone = true; try { _web.Dispose(); } catch { } Close(); }
    }
}
