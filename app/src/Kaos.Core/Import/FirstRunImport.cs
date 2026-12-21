using Kaos.Core.Settings;

namespace Kaos.Core.Import;

/// <summary>
/// The first start of version 2: when its settings folder is new (no app.json and no profiles) and the
/// AutoHotkey version's profiles are there, they are converted and saved once, with its suspend hotkey and
/// the profile it had loaded last. The old folder is only read. Afterwards app.json exists, so this never
/// runs again, also when every profile is later deleted.
/// </summary>
public static class FirstRunImport
{
    /// <summary>What was imported, for the log, or null when nothing was (not a first start, or no 1.x profiles).</summary>
    public static IReadOnlyList<string>? Run(SettingsStore store, string ahkFolder)
    {
        if (File.Exists(store.AppFile) || store.ListProfiles().Count > 0 || !Directory.Exists(ahkFolder))
            return null;

        var found = AhkImporter.ReadFolder(ahkFolder);
        var lines = new List<string>();
        if (found.Error is not null)
        {
            lines.Add($"The older profiles in {ahkFolder} can't be read: {found.Error}");
            return lines;
        }

        var imported = new List<string>();
        // Old name -> the name it was saved under. Two old names can become the same new one (characters
        // Windows doesn't allow are replaced), and names differing only in case share a file: number them.
        var savedAs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in found.Profiles)
        {
            if (p.Profile is null)
            {
                lines.Add($"Older profile \"{p.OldName}\" not imported: {p.Error}");
                continue;
            }
            var name = FreeName(p.Name, taken);
            try
            {
                store.SaveProfile(name, p.Profile);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or SettingsException)
            {
                lines.Add($"Older profile \"{p.OldName}\" not imported: {e.Message}");
                continue;
            }
            taken.Add(name);
            savedAs[p.OldName] = name;
            imported.Add(name);
            lines.Add(name == p.OldName ? $"Older profile \"{name}\" imported." : $"Older profile \"{p.OldName}\" imported as \"{name}\".");
        }
        if (imported.Count == 0)
            return lines.Count > 0 ? lines : null;

        var app = new AppSettings();
        if (found.App is { } old)
        {
            app.Bindings.AddRange(old.Bindings);
            if (old.LastProfile is { } lastOld && savedAs.TryGetValue(lastOld, out var last))
                app.LastProfile = last;
        }
        store.SaveApp(app);
        lines.Insert(0, $"First start: imported {imported.Count} profile(s) from the older version in {ahkFolder} (that folder is left as it is).");
        return lines;
    }

    /// <summary><paramref name="name"/>, or "name (2)", "name (3)"… when it's taken, shortened to stay within 100 characters.</summary>
    internal static string FreeName(string name, IReadOnlySet<string> taken)
    {
        if (!taken.Contains(name))
            return name;
        for (var n = 2; ; n++)
        {
            var suffix = $" ({n})";
            var stem = name.Length + suffix.Length > 100 ? name[..(100 - suffix.Length)].TrimEnd() : name;
            if (!taken.Contains(stem + suffix))
                return stem + suffix;
        }
    }
}
