using System.Text;
using System.Text.Json;

namespace Kaos.Core.Settings;

/// <summary>
/// Where the settings are, and where the logs go. The settings normally live in
/// <see cref="SettingsStore.DefaultRoot"/>. To move them, the settings app writes a pointer file there,
/// <c>location.json</c> (<c>{ "settingsFolder": "D:\\EVE\\Settings" }</c>), which the engine and the
/// settings app both follow at start-up; a <c>--settings-root</c> on the command line wins over it. Changing
/// the folder writes only the pointer: no settings file is copied, moved or deleted, so going back finds the
/// old ones again, and a folder without settings starts with the defaults.
/// </summary>
public static class SettingsLocation
{
    public const string PointerFileName = "location.json";
    private const string PointerProperty = "settingsFolder";

    /// <summary>The logs' default folder: %LOCALAPPDATA%\KAOS Manager\logs.</summary>
    public static string DefaultLogFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KAOS Manager", "logs");

    /// <summary>The pointer file in a default settings folder.</summary>
    public static string PointerFile(string defaultRoot) => Path.Combine(defaultRoot, PointerFileName);

    /// <summary>
    /// The settings folder to use: the one the pointer file in <paramref name="defaultRoot"/> names, or
    /// <paramref name="defaultRoot"/> itself when there's no pointer, it can't be read, or the folder it
    /// names doesn't exist (a drive that isn't connected, say: the default settings are used until it's back).
    /// </summary>
    /// <param name="note">Why the pointer was ignored, for the log; null when it was followed or there was none.</param>
    public static string Resolve(string defaultRoot, out string? note)
    {
        note = null;
        var pointer = ReadPointer(defaultRoot, out var problem);
        if (problem is not null)
        {
            note = problem;
            return defaultRoot;
        }
        if (pointer is null)
            return defaultRoot;
        if (!Directory.Exists(pointer))
        {
            note = $"The settings folder {pointer} named in {PointerFile(defaultRoot)} doesn't exist; using {defaultRoot}.";
            return defaultRoot;
        }
        return pointer;
    }

    /// <summary>The folder the pointer file names (a full path), or null when there's no pointer file.</summary>
    /// <param name="problem">Why the pointer file couldn't be used, or null.</param>
    public static string? ReadPointer(string defaultRoot, out string? problem)
    {
        problem = null;
        var file = PointerFile(defaultRoot);
        try
        {
            if (!File.Exists(file))
                return null;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(file), new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(PointerProperty, out var value)
                && value.ValueKind == JsonValueKind.String
                && value.GetString() is { Length: > 0 } folder
                && Path.IsPathFullyQualified(folder))
                return Path.GetFullPath(folder);
            problem = $"{file} doesn't name a settings folder; using {defaultRoot}.";
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            problem = $"{file} can't be read ({e.Message}); using {defaultRoot}.";
            return null;
        }
    }

    /// <summary>
    /// Points the settings at <paramref name="folder"/>, or back at <paramref name="defaultRoot"/> (deleting
    /// the pointer file) when it's null or the default folder itself. Only the pointer file is written.
    /// </summary>
    public static void WritePointer(string defaultRoot, string? folder)
    {
        var file = PointerFile(defaultRoot);
        if (folder is null || SameFolder(folder, defaultRoot))
        {
            if (File.Exists(file))
                File.Delete(file);
            return;
        }
        Directory.CreateDirectory(defaultRoot);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString(PointerProperty, Path.GetFullPath(folder));
            writer.WriteEndObject();
        }
        var temp = file + ".tmp";
        File.WriteAllText(temp, Encoding.UTF8.GetString(stream.ToArray()).ReplaceLineEndings("\n") + "\n", new UTF8Encoding(false));
        File.Move(temp, file, overwrite: true);
    }

    /// <summary>Whether a folder already holds settings: an app.json or a profile.</summary>
    public static bool ContainsSettings(string folder)
    {
        var store = new SettingsStore(folder);
        return File.Exists(store.AppFile) || store.ListProfiles().Count > 0;
    }

    /// <summary>Whether two paths name the same folder (case, separators and a trailing slash don't matter).</summary>
    public static bool SameFolder(string a, string b) =>
        string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    /// <summary>
    /// The log folder app.json in <paramref name="settingsRoot"/> asks for, or <see cref="DefaultLogFolder"/>
    /// when it names none or can't be read. Read at start-up by the engine and the settings app.
    /// </summary>
    public static string LogFolder(string settingsRoot)
    {
        try
        {
            return LogFolder(new SettingsStore(settingsRoot).LoadApp(validate: false));
        }
        catch (SettingsException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return DefaultLogFolder;
    }

    /// <summary>The log folder <paramref name="app"/> asks for, or <see cref="DefaultLogFolder"/>. Both programs switch to it as soon as app.json is saved.</summary>
    public static string LogFolder(AppSettings app) =>
        app.LogFolder is { Length: > 0 } folder && Path.IsPathFullyQualified(folder) ? folder : DefaultLogFolder;
}
