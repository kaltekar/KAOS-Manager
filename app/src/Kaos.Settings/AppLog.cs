using System.IO;
using System.Text;

namespace Kaos.Settings;

/// <summary>
/// Plain-text log, settings.log, next to the engine's: in %LOCALAPPDATA%\KAOS Manager\logs or the folder
/// app.json names (<c>logFolder</c>; followed as soon as app.json is saved, see <see cref="Follow"/>).
/// Past 1 MB it's moved to settings.old.log and a new one is started.
/// </summary>
internal static class AppLog
{
    private const long MaxBytes = 1 << 20;
    private static readonly Lock Gate = new();
    private static string _path = "";

    /// <summary>The folder logged to.</summary>
    public static string Directory { get; private set; } = Core.Settings.SettingsLocation.DefaultLogFolder;

    /// <summary>Starts logging to a folder (the default one when null); one that can't be made falls back to the default.</summary>
    /// <returns>Why the folder asked for couldn't be used, or null.</returns>
    public static string? Init(string? directory = null)
    {
        var fallback = Core.Settings.SettingsLocation.DefaultLogFolder;
        string? problem = null;
        foreach (var folder in (string[])[directory ?? fallback, fallback])
        {
            try
            {
                System.IO.Directory.CreateDirectory(folder);
                lock (Gate)
                {
                    Directory = folder;
                    _path = Path.Combine(folder, "settings.log");
                }
                return problem;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                problem = $"The log folder {folder} can't be used ({e.Message}).";
            }
        }
        _path = ""; // no log, but the window still works
        return problem;
    }

    /// <summary>Moves the log to <paramref name="folder"/> now, when it's another folder (the log folder was changed and saved).</summary>
    public static void Follow(string folder)
    {
        // Not before Init (tests), and not when it's the folder already in use
        if (_path.Length == 0 || Core.Settings.SettingsLocation.SameFolder(folder, Directory))
            return;
        var old = Directory;
        Info($"The log continues in {folder}.");
        if (Init(folder) is { } problem)
            Warn(problem);
        Info($"Log continued from {old}.");
    }

    /// <summary>Stops logging (tests that started it).</summary>
    internal static void Stop()
    {
        lock (Gate)
            _path = "";
    }

    public static void Info(string message) => Write("INFO ", message);

    public static void Warn(string message) => Write("WARN ", message);

    public static void Error(string message, Exception? e = null) => Write("ERROR", e is null ? message : $"{message}\n{e}");

    private static void Write(string level, string message)
    {
        if (_path.Length == 0)
            return;
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}\n";
        lock (Gate)
        {
            try
            {
                var info = new FileInfo(_path);
                if (info.Exists && info.Length > MaxBytes)
                    File.Move(_path, Path.Combine(Directory, "settings.old.log"), overwrite: true);
                File.AppendAllText(_path, line, Encoding.UTF8);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
