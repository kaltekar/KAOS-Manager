using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Kaos.Core.Settings;

/// <summary>A settings file that can't be read or written, with a message for the user.</summary>
public sealed class SettingsException(string message, string path, Exception? inner = null) : Exception(message, inner)
{
    public string FilePath { get; } = path;
}

/// <summary>
/// Reads and writes the settings files:
/// <code>
/// &lt;root&gt;\app.json              app-wide settings
/// &lt;root&gt;\profiles\&lt;name&gt;.json   one file per profile
/// </code>
/// The default root is %APPDATA%\KAOS Manager, apart from the 1.x (EVE-ALT Preview) files, which the first start
/// imports (<see cref="Import.FirstRunImport"/>). A pointer file there can move the settings elsewhere
/// (<see cref="SettingsLocation"/>). Files are UTF-8 without a BOM and are replaced
/// atomically, so a crash in the middle of a save leaves the previous file intact.
/// </summary>
public sealed class SettingsStore(string root)
{
    public const string FirstProfileName = "Profile 1";
    private const string Extension = ".json";

    public static string DefaultRoot { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KAOS Manager");

    public string Root { get; } = Path.GetFullPath(root);
    public string AppFile => Path.Combine(Root, "app.json");
    public string ProfilesDir => Path.Combine(Root, "profiles");

    /// <summary>The settings where the pointer file in the default folder says, else in the default folder.</summary>
    public SettingsStore() : this(SettingsLocation.Resolve(DefaultRoot, out _)) { }

    public string ProfileFile(string name) => Path.Combine(ProfilesDir, CheckName(name) + Extension);

    /// <summary>App-wide settings, or the defaults when the file doesn't exist yet.</summary>
    /// <remarks>
    /// A file with problems (the same hotkey bound twice, say) throws with all of them listed, unless
    /// <paramref name="validate"/> is false: the settings app loads such a file so the problems can be fixed.
    /// A file that isn't readable JSON always throws.
    /// </remarks>
    public AppSettings LoadApp(bool validate = true)
    {
        if (!File.Exists(AppFile))
            return new AppSettings();
        var app = Read(AppFile, SettingsJsonContext.Files.AppSettings);
        if (validate && app.Validate() is { Count: > 0 } problems)
            throw new SettingsException("app.json has problems:\n- " + string.Join("\n- ", problems), AppFile);
        return app;
    }

    public void SaveApp(AppSettings settings) => Write(AppFile, settings, SettingsJsonContext.Files.AppSettings);

    /// <summary>Profile names, sorted ignoring case.</summary>
    public List<string> ListProfiles()
    {
        if (!Directory.Exists(ProfilesDir))
            return [];
        return Directory.EnumerateFiles(ProfilesDir, "*" + Extension)
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .Where(n => ProblemWithName(n) is null)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public bool ProfileExists(string name) => File.Exists(ProfileFile(name));

    /// <summary>The profile's file, whether or not it exists.</summary>
    public string ProfilePath(string name) => ProfileFile(name);

    /// <summary>
    /// Reads a profile and checks it; a profile with problems throws with all of them listed, unless
    /// <paramref name="validate"/> is false (the settings app loads it so the problems can be fixed).
    /// </summary>
    public Profile LoadProfile(string name, bool validate = true)
    {
        var path = ProfileFile(name);
        if (!File.Exists(path))
            throw new SettingsException($"The profile \"{name}\" doesn't exist.", path);
        var profile = Read(path, SettingsJsonContext.Files.Profile);
        if (validate && profile.Validate() is { Count: > 0 } problems)
            throw new SettingsException($"The profile \"{name}\" has problems:\n- " + string.Join("\n- ", problems), path);
        return profile;
    }

    public void SaveProfile(string name, Profile profile) => Write(ProfileFile(name), profile, SettingsJsonContext.Files.Profile);

    public void DeleteProfile(string name)
    {
        var path = ProfileFile(name);
        if (File.Exists(path))
            File.Delete(path);
    }

    public void RenameProfile(string oldName, string newName)
    {
        var from = ProfileFile(oldName);
        var to = ProfileFile(newName);
        if (!File.Exists(from))
            throw new SettingsException($"The profile \"{oldName}\" doesn't exist.", from);
        // A rename that only changes case is the same file on Windows
        if (File.Exists(to) && !string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase))
            throw new SettingsException($"A profile called \"{newName}\" already exists.", to);
        File.Move(from, to, overwrite: true);
    }

    /// <summary>"Profile 1", or the first "Profile N" no profile has yet.</summary>
    public string GenericProfileName()
    {
        var taken = new HashSet<string>(ListProfiles(), StringComparer.OrdinalIgnoreCase);
        var n = 1;
        while (taken.Contains($"Profile {n}"))
            n++;
        return $"Profile {n}";
    }

    /// <summary>Creates a profile with a generic name when there are none at all, so the app always has one to load.</summary>
    public void EnsureProfile()
    {
        if (ListProfiles().Count == 0)
            SaveProfile(FirstProfileName, new Profile());
    }

    /// <summary>Why a name can't be a profile name, or null when it can.</summary>
    public static string? ProblemWithName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "The name is empty.";
        if (name != name.Trim())
            return "The name can't start or end with a space.";
        if (name.Length > 100)
            return "The name is longer than 100 characters.";
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return "The name can't contain \\ / : * ? \" < > |.";
        if (name.EndsWith('.'))
            return "The name can't end with a period.";
        var stem = name.Split('.')[0].ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsAsciiDigit(stem[3]))
            return $"\"{name}\" is reserved by Windows.";
        return null;
    }

    private static string CheckName(string name) =>
        ProblemWithName(name) is { } problem ? throw new ArgumentException(problem, nameof(name)) : name;

    private static T Read<T>(string path, JsonTypeInfo<T> type)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(path), type)
                ?? throw new SettingsException($"{Path.GetFileName(path)} is empty.", path);
        }
        catch (JsonException e)
        {
            var where = e.LineNumber is { } line ? $" (line {line + 1}, column {e.BytePositionInLine + 1})" : "";
            throw new SettingsException($"{Path.GetFileName(path)} can't be read{where}: {e.Message}", path, e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new SettingsException($"{Path.GetFileName(path)} can't be opened: {e.Message}", path, e);
        }
    }

    private static void Write<T>(string path, T value, JsonTypeInfo<T> type)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        try
        {
            var json = JsonSerializer.Serialize(value, type).ReplaceLineEndings("\n") + "\n";
            File.WriteAllText(temp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (File.Exists(path))
                File.Replace(temp, path, destinationBackupFileName: null);
            else
                File.Move(temp, path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw new SettingsException($"{Path.GetFileName(path)} can't be saved: {e.Message}", path, e);
        }
    }
}
