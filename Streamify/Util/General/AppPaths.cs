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

    /// <summary>
    /// Older builds saved everything next to the exe (often the Downloads folder). Moves those files into the data folder once,
    /// without overwriting anything that's already there. Run before any config is read.
    /// </summary>
    public static void MoveOldDataIfNeeded()
    {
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
