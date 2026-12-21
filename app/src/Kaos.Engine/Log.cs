using System.Text;
using Kaos.Core.Settings;

namespace Kaos.Engine;

/// <summary>
/// Plain-text log, engine.log, in %LOCALAPPDATA%\KAOS Manager\logs or the folder app.json names
/// (<c>logFolder</c>; followed again whenever the settings are reloaded). When it passes 1 MB it's moved to
/// engine.old.log and a new one is started, so at most about 2 MB are kept.
/// </summary>
internal static class Log
{
    private const long MaxBytes = 1 << 20;
    private static readonly Lock Gate = new();
    private static string _path = "";

    public static string Directory { get; private set; } = "";

    /// <summary>Starts logging to a folder (the default one when null). A folder that can't be made falls back to the default.</summary>
    /// <returns>Why the folder asked for couldn't be used, or null.</returns>
    public static string? Init(string? directory = null)
    {
        var fallback = SettingsLocation.DefaultLogFolder;
        string? problem = null;
        foreach (var folder in (string[])[directory ?? fallback, fallback])
        {
            try
            {
                System.IO.Directory.CreateDirectory(folder);
                lock (Gate)
                {
                    Directory = folder;
                    _path = Path.Combine(folder, "engine.log");
                }
                return problem;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                problem = $"The log folder {folder} can't be used ({e.Message}).";
            }
        }
        return problem;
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
                    File.Move(_path, Path.Combine(Directory, "engine.old.log"), overwrite: true);
                File.AppendAllText(_path, line, Encoding.UTF8);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
