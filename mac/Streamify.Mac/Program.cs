using System;
using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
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
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d)
            {
                var engine = new Engine();
                d.MainWindow = new MainWindow(engine);
                d.ShutdownRequested += (_, _) => engine.Shutdown();
                engine.Start();
            }
            base.OnFrameworkInitializationCompleted();
        }

        /// <summary>Opens a link in the default browser.</summary>
        public static void Open(string url)
        {
            try { Process.Start(new ProcessStartInfo("/usr/bin/open") { ArgumentList = { url }, UseShellExecute = false }); }
            catch (Exception e) { Log.Write("Couldn't open " + url + ": " + e.Message); }
        }
    }
}
