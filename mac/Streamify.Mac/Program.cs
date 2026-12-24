using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Streamify.Mac
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Crash: " + e.ExceptionObject);
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write("Background error: " + e.Exception.GetBaseException().Message); e.SetObserved(); };
            // For support: "Streamify --probe" prints what it can see playing right now, without opening the window.
            if (args.Contains("--probe"))
            {
                var t = NowPlaying.ReadAsync("auto").GetAwaiter().GetResult();
                Console.WriteLine(t == null ? $"nothing playing{(NowPlaying.Blocked.Length > 0 ? " (macOS blocked " + NowPlaying.Blocked + ")" : "")}" : $"{t.Source} | {t.Artist} | {t.Title} | {(t.Playing ? "playing" : "paused")} | {t.PositionMs}/{t.DurationMs} | {t.Cover}");
                return;
            }
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
    }

    public sealed class App : Application
    {
        public static string Version { get; } = (Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "1.0.0").Split('+')[0];

        public override void Initialize()
        {
            Name = "Streamify";
            RequestedThemeVariant = ThemeVariant.Dark;
            Styles.Add(new FluentTheme());
            Skins.Apply();
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d)
            {
                var engine = new Engine(); Skins.Pass = () => engine.Svc.Supporter || engine.Cfg.Supporter; Skins.Apply();
                var lyrics = new Lyrics(engine);
                var window = new MainWindow(engine, lyrics);
                bool quitting = false;
                d.ShutdownMode = Avalonia.Controls.ShutdownMode.OnExplicitShutdown;
                d.ShutdownRequested += (_, _) => { quitting = true; engine.Shutdown(); };
                // Closing the window keeps Streamify running in the menu bar, so your overlays don't stop mid-stream.
                window.Closing += (_, e) => { if (!quitting && e.CloseReason == Avalonia.Controls.WindowCloseReason.WindowClosing) { e.Cancel = true; window.Hide(); } };
                void show() { window.Show(); window.WindowState = Avalonia.Controls.WindowState.Normal; window.Activate(); }
                if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime act)
                    act.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen) show(); }; // a click on the Dock icon
                Tray(engine, lyrics, show, () => { quitting = true; d.Shutdown(); });
                if (!(d.Args ?? []).Contains("--hidden")) d.MainWindow = window;
                engine.Start();
                if ((d.Args ?? []).Contains("--radio-page")) window.Open(2);
                int test = Array.IndexOf(d.Args ?? [], "--radio"); if (test >= 0) _ = MacRadio.TestAsync(d.Args[test + 1]); // plays a station and writes down what happens
                if (engine.Cfg.MiniOpen) MiniPlayer.Toggle(engine, lyrics);
            }
            base.OnFrameworkInitializationCompleted();
        }

        /// <summary>The menu bar icon: what's playing, playback, open and quit.</summary>
        private void Tray(Engine engine, Lyrics lyrics, Action show, Action quit)
        {
            var now = new Avalonia.Controls.NativeMenuItem("Nothing playing") { IsEnabled = false };
            Avalonia.Controls.NativeMenuItem item(string text, Action go) { var m = new Avalonia.Controls.NativeMenuItem(text); m.Click += (_, _) => go(); return m; }
            var play = item("Play or pause", () => _ = NowPlaying.ControlAsync(engine.Current?.Source, "playpause"));
            var next = item("Next song", () => _ = NowPlaying.ControlAsync(engine.Current?.Source, "next"));
            var menu = new Avalonia.Controls.NativeMenu { now, new Avalonia.Controls.NativeMenuItemSeparator(), play, next, new Avalonia.Controls.NativeMenuItemSeparator(), item("Mini player", () => MiniPlayer.Toggle(engine, lyrics)), item("Open Streamify", show), item("Quit Streamify", quit) };
            var icon = new Avalonia.Controls.TrayIcon { ToolTipText = "Streamify", Menu = menu };
            try { icon.Icon = new Avalonia.Controls.WindowIcon(typeof(App).Assembly.GetManifestResourceStream("icon.png")!); } catch { }
            Avalonia.Controls.TrayIcon.SetIcons(this, [icon]);
            engine.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                var t = engine.Current;
                string text = t == null ? "Nothing playing" : (t.Playing ? "▶ " : "❚❚ ") + (t.Artist.Length > 0 ? t.Artist + " - " : "") + t.Title;
                if (text.Length > 60) text = text[..59] + "…";
                if (now.Header != text) now.Header = text;
                play.IsEnabled = next.IsEnabled = NowPlaying.CanControl(t?.Source);
            });
        }

        /// <summary>Opens Streamify when you log in, through a small file macOS reads at login.</summary>
        public static class Login
        {
            private static string File => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", "com.lucado.streamify.plist");
            public static bool On => System.IO.File.Exists(File);
            public static void Set(bool on)
            {
                try
                {
                    if (!on) { System.IO.File.Delete(File); return; }
                    System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(File)!);
                    string exe = System.Security.SecurityElement.Escape(Environment.ProcessPath ?? "");
                    System.IO.File.WriteAllText(File, "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n" +
                        $"<plist version=\"1.0\"><dict><key>Label</key><string>com.lucado.streamify</string><key>ProgramArguments</key><array><string>{exe}</string><string>--hidden</string></array><key>RunAtLoad</key><true/></dict></plist>\n");
                }
                catch (Exception e) { Log.Write("Couldn't change open at login: " + e.Message); }
            }
        }

        /// <summary>Opens a link in the default browser.</summary>
        public static void Open(string url)
        {
            try { Process.Start(new ProcessStartInfo("/usr/bin/open") { ArgumentList = { url }, UseShellExecute = false }); }
            catch (Exception e) { Log.Write("Couldn't open " + url + ": " + e.Message); }
        }
    }
}
