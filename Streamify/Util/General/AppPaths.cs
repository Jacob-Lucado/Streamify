using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace Streamify.Util.General;

/// <summary>
/// Path helpers that work for normal builds and PublishSingleFile
/// (where <see cref="Assembly.Location"/> is empty).
/// </summary>
internal static class AppPaths
{
    /// <summary>Directory that contains the running Streamify executable.</summary>
    public static string GetAppDirectory()
    {
        string fromProcess = Path.GetDirectoryName(Environment.ProcessPath);
        if (!string.IsNullOrWhiteSpace(fromProcess))
            return fromProcess;

        string baseDir = AppContext.BaseDirectory;
        if (!string.IsNullOrWhiteSpace(baseDir))
            return baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        string fromAssembly = Path.GetDirectoryName(Assembly.GetEntryAssembly()?.Location);
        if (!string.IsNullOrWhiteSpace(fromAssembly))
            return fromAssembly;

        return Environment.CurrentDirectory;
    }

    private static string _dataDirectory;

    /// <summary>Names of everything Streamify keeps between runs, so it can be moved out of the exe's folder.</summary>
    private static readonly string[] DataFiles =
    [
        "AppConfig.yaml", "BotConfig.yaml", "SpotifyCredentials.yaml", "TwitchCredentials.yaml", "TwitchCommands.yaml", "BlockedSpotifyArtists.yaml",
        "AppConfig.bak", "BotConfig.bak", "SpotifyCredentials.bak", "TwitchCredentials.bak", "TwitchCommands.bak", "BlockedSpotifyArtists.bak",
        "history.yaml", "history.shr", "config.xml", "streamify-online.json", "soundcloud.json",
        "Streamify.txt", "cover.png", "canvas.mp4", "requester.png", "url.txt"
    ];
    private static readonly string[] DataFolders = ["Backup", "soundcloud-player", "Streamify.SoundCloud.WebView2"];

    /// <summary>
    /// Where Streamify keeps its settings, history and output files: Documents\Streamify.
    /// Put an empty file named portable.txt next to Streamify.exe to keep everything beside the exe instead.
    /// </summary>
    public static string GetDataDirectory()
    {
        if (_dataDirectory != null)
            return _dataDirectory;

        string appDir = GetAppDirectory();
        try
        {
            if (File.Exists(Path.Combine(appDir, "portable.txt")))
                return _dataDirectory = appDir;

            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrWhiteSpace(docs))
                docs = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string dir = Path.Combine(docs, "Streamify");
            Directory.CreateDirectory(dir);
            return _dataDirectory = dir;
        }
        catch
        {
            return _dataDirectory = appDir; // couldn't make the folder: fall back to beside the exe, like before
        }
    }

    /// <summary>What a backup holds besides the config files: everything the streamer made or collected in the app.</summary>
    private static readonly string[] Extras = ["actions.json", "favorites.json", "queuerules.json", "songlibrary.json", "songfacts.json", "lights.json", "plan.json", "shortcuts.json", "soundcloud.json", "miniplayer.json", "musictools.json", "soundboard.json", "counters.json", "cohost.json", "crowd.json", "bingo.json", "guests.json", "videos.json", "fans.json", "history.yaml"];
    private static string PendingImport => Path.Combine(GetDataDirectory(), "import-pending");

    public static void ExportExtras(string folder)
    {
        foreach (string name in Extras)
        {
            string src = Path.Combine(GetDataDirectory(), name), dst = Path.Combine(folder, name);
            if (File.Exists(src) && !string.Equals(Path.GetFullPath(src), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase)) File.Copy(src, dst, true);
        }
        CopySounds(GetDataDirectory(), folder);
    }

    private static void CopySounds(string from, string to)
    {
        string src = Path.Combine(from, "sounds"), dst = Path.Combine(to, "sounds");
        if (!Directory.Exists(src) || string.Equals(Path.GetFullPath(src), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase)) return;
        Directory.CreateDirectory(dst);
        foreach (string f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
    }

    public static bool HasExtras(string folder)
        => !string.Equals(Path.GetFullPath(folder).TrimEnd('\\'), Path.GetFullPath(GetDataDirectory()).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
           && Array.Exists(Extras, name => File.Exists(Path.Combine(folder, name)));

    /// <summary>Sets the files aside. They're put in place at the next start, before anything has them open.</summary>
    public static void QueueExtrasImport(string folder)
    {
        if (Directory.Exists(PendingImport)) Directory.Delete(PendingImport, true);
        Directory.CreateDirectory(PendingImport);
        foreach (string name in Extras)
            if (File.Exists(Path.Combine(folder, name))) File.Copy(Path.Combine(folder, name), Path.Combine(PendingImport, name));
        CopySounds(folder, PendingImport);
    }

    private static void FinishExtrasImport()
    {
        try
        {
            if (!Directory.Exists(PendingImport)) return;
            foreach (string name in Extras)
            {
                string src = Path.Combine(PendingImport, name), dst = Path.Combine(GetDataDirectory(), name);
                if (!File.Exists(src)) continue;
                if (File.Exists(dst)) File.Copy(dst, dst + ".before-import", true); // so nothing is lost for good
                File.Copy(src, dst, true);
            }
            CopySounds(PendingImport, GetDataDirectory());
            Directory.Delete(PendingImport, true);
        }
        catch { /* tried again next time */ }
    }

    /// <summary>
    /// Older builds saved everything next to the exe (often the Downloads folder). Moves those files into the data folder once,
    /// without overwriting anything that's already there. Run before any config is read.
    /// </summary>
    public static void MoveOldDataIfNeeded()
    {
        FinishExtrasImport();
        string from = GetAppDirectory(), to = GetDataDirectory();
        if (string.Equals(Path.GetFullPath(from).TrimEnd('\\'), Path.GetFullPath(to).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            return;

        foreach (string name in DataFiles)
        {
            string src = Path.Combine(from, name), dst = Path.Combine(to, name);
            try
            {
                if (!File.Exists(src) || File.Exists(dst)) continue;
                File.Move(src, dst);
            }
            catch
            {
                try { File.Copy(src, dst, false); } catch { /* leave it where it is */ }
            }
        }

        foreach (string name in DataFolders)
        {
            string src = Path.Combine(from, name), dst = Path.Combine(to, name);
            try
            {
                if (!Directory.Exists(src) || Directory.Exists(dst)) continue;
                if (string.Equals(Path.GetPathRoot(src), Path.GetPathRoot(dst), StringComparison.OrdinalIgnoreCase))
                    Directory.Move(src, dst);
                else
                    CopyFolder(src, dst);
            }
            catch
            {
                /* leave it where it is */
            }
        }
    }

    private static void CopyFolder(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (string file in Directory.GetFiles(src))
            File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), false);
        foreach (string sub in Directory.GetDirectories(src))
            CopyFolder(sub, Path.Combine(dst, Path.GetFileName(sub)));
    }

    /// <summary>Full path to the running Streamify executable.</summary>
    public static string GetExecutablePath()
    {
        if (!string.IsNullOrWhiteSpace(Environment.ProcessPath))
            return Environment.ProcessPath;

        string location = Assembly.GetEntryAssembly()?.Location;
        if (!string.IsNullOrWhiteSpace(location))
            return location;

        return Path.Combine(GetAppDirectory(), "Streamify.exe");
    }

    /// <summary>File version of the running executable (single-file safe).</summary>
    public static string GetFileVersionThreePart()
    {
        try
        {
            FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(GetExecutablePath());
            if (string.IsNullOrWhiteSpace(fvi.FileVersion))
                return null;

            Version v = new(fvi.FileVersion);
            return $"{v.Major}.{v.Minor}.{v.Build}";
        }
        catch
        {
            try
            {
                Version v = Assembly.GetExecutingAssembly().GetName().Version;
                return v == null ? null : $"{v.Major}.{v.Minor}.{v.Build}";
            }
            catch
            {
                return null;
            }
        }
    }
}
