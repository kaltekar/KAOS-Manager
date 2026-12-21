using System.IO;
using Kaos.Core.Protocol;
using Kaos.Core.Settings;

namespace Kaos.Settings;

/// <summary>
/// Command line:
/// <code>
/// KAOS-Manager-Settings.exe                          open the settings for the normal settings folder
/// KAOS-Manager-Settings.exe --settings-root &lt;dir&gt;   another settings folder (a test copy of the engine)
/// KAOS-Manager-Settings.exe --page &lt;name&gt;           start on a page: profiles, thumbnails, characters, groups, app, about
/// KAOS-Manager-Settings.exe --after &lt;process id&gt;   first wait (a few seconds at most) for that process to end:
///                                                       the window restarting itself after the settings folder moved
/// </code>
/// Without --settings-root the settings folder is the default one, or where its pointer file says
/// (<see cref="SettingsLocation"/>).
/// As with the engine, another settings folder also means the test pipe, so the window talks to the test
/// engine that started it, and its own single-instance names (one set per folder), so it can be open next
/// to the normal window and to windows on other test folders.
/// </summary>
public sealed record AppOptions(string? SettingsRoot, string? Page)
{
    // The engine adds this to its pipe and mutex names when it's a test copy
    private const string TestSuffix = "-test";

    public bool IsTestInstance => SettingsRoot is not null;

    /// <summary>A process to wait for before starting (--after), or null.</summary>
    public int? AfterProcess { get; init; }

    public string Suffix => IsTestInstance ? TestSuffix : "";

    public string PipeName => PipeProtocol.PipeName + Suffix;

    /// <summary>
    /// Added to the single-instance names: nothing for the normal settings folder (the names stay as they
    /// were), otherwise the test suffix and a short hash of the folder's full path, so each test folder has
    /// its own window.
    /// </summary>
    public string InstanceSuffix => SettingsRoot is { } root ? $"{TestSuffix}-{FolderKey(root)}" : "";

    /// <summary>A short, stable key for a folder: the same folder written another way (case, a trailing slash, relative) gives the same key.</summary>
    internal static string FolderKey(string folder)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)).ToUpperInvariant();
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(full));
        return Convert.ToHexString(hash, 0, 6);
    }

    public SettingsStore CreateStore() => CreateStore(out _);

    /// <summary>The store for --settings-root, else for where the default folder's pointer file says.</summary>
    /// <param name="note">Why a pointer file was ignored, for the log; null otherwise.</param>
    public SettingsStore CreateStore(out string? note)
    {
        note = null;
        return SettingsRoot is { } root ? new SettingsStore(root) : new SettingsStore(SettingsLocation.Resolve(SettingsStore.DefaultRoot, out note));
    }

    public static AppOptions Parse(string[] args)
    {
        string? root = null, page = null;
        int? after = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--settings-root" when i + 1 < args.Length: root = args[++i]; break;
                case "--page" when i + 1 < args.Length: page = args[++i]; break;
                case "--after" when i + 1 < args.Length && int.TryParse(args[i + 1], out var pid): after = pid; i++; break;
                default: throw new ArgumentException($"Unknown option: {args[i]}");
            }
        }
        return new AppOptions(root, page) { AfterProcess = after };
    }
}
