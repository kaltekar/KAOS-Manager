using System.Text.Json;
using System.Text.Json.Nodes;
using Kaos.Core.Hotkeys;
using Kaos.Core.Settings;

namespace Kaos.Core.Import;

/// <summary>
/// Reads profile files picked to import, of either version: this version's own profiles (with a "schema"
/// number at the top), read and checked as they are, and the AutoHotkey version's (1.x), converted with
/// <see cref="AhkImporter"/>. Only reads; never writes where the files are.
/// </summary>
public static class ProfileImporter
{
    /// <summary>
    /// Reads the picked files. For a 1.x profile, the 1.x app-wide settings file
    /// (<see cref="AhkImporter.AppFileName"/>) in the same folder is read too, when there is one: its
    /// app-wide settings for profiles that rely on them, and its suspend hotkey as <see cref="AhkFolderImport.App"/>.
    /// Picking that file itself brings in the profiles kept inside it by the oldest versions. A file that can't
    /// be read is listed with the reason (<see cref="AhkProfileImport.Error"/>).
    /// </summary>
    /// <returns>The profiles sorted by name, and the 1.x app-wide hotkeys (null when no 1.x app-wide file was found).</returns>
    public static AhkFolderImport ReadFiles(IEnumerable<string> paths)
    {
        var files = paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var profiles = new List<AhkProfileImport>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // The 1.x app-wide file of each folder, read once
        var appFiles = new Dictionary<string, OldAppFile?>(StringComparer.OrdinalIgnoreCase);
        var embedded = new List<(JsonObject Profiles, JsonObject? AppWide)>();

        OldAppFile? AppFileIn(string folder)
        {
            if (appFiles.TryGetValue(folder, out var known))
                return known;
            OldAppFile? found = null;
            var path = Path.Combine(folder, AhkImporter.AppFileName);
            if (File.Exists(path))
            {
                try
                {
                    var app = AhkImporter.ReadAppFile(path, out var appWide, out var inside);
                    found = new OldAppFile(app, appWide, inside);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    found = new OldAppFile(new AhkAppImport { Notes = [$"{AhkImporter.AppFileName} can't be opened, so the old app-wide hotkeys aren't imported: {e.Message}"] }, null, null);
                }
            }
            appFiles[folder] = found;
            return found;
        }

        foreach (var path in files)
        {
            var folder = Path.GetDirectoryName(path) ?? "";
            var fileName = Path.GetFileName(path);
            if (string.Equals(fileName, AhkImporter.AppFileName, StringComparison.OrdinalIgnoreCase))
            {
                // The 1.x app-wide file itself: its hotkeys, and the profiles kept inside it
                if (AppFileIn(folder) is { Embedded: { } inside } app)
                    embedded.Add((inside, app.AppWide));
                continue;
            }

            var stem = Path.GetFileNameWithoutExtension(path);
            string text;
            try
            {
                text = File.ReadAllText(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                profiles.Add(AhkImporter.Failed(stem, $"The file can't be opened: {e.Message}", format: null));
                names.Add(stem);
                continue;
            }

            JsonNode? node;
            try
            {
                node = AhkImporter.Parse(text);
            }
            catch (Exception e) when (AhkImporter.IsReadError(e))
            {
                profiles.Add(AhkImporter.Failed(stem, "The file isn't readable JSON: " + e.Message, format: null));
                names.Add(stem);
                continue;
            }

            if (node is JsonObject root && root.ContainsKey("schema"))
            {
                profiles.Add(ReadCurrent(stem, text));
                names.Add(stem);
            }
            else
            {
                var name = AhkImporter.DecodeName(stem);
                profiles.Add(AhkImporter.ConvertProfile(name, node, AppFileIn(folder)?.AppWide));
                names.Add(name);
            }
        }

        // Profiles inside a picked 1.x app-wide file, unless a picked file has the same name
        foreach (var (inside, appWide) in embedded)
        {
            foreach (var (name, node) in inside)
            {
                if (names.Add(name))
                    profiles.Add(AhkImporter.ConvertProfile(name, node, appWide));
            }
        }

        profiles.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.OldName, b.OldName));
        return new AhkFolderImport
        {
            Folder = files.Count > 0 ? Path.GetDirectoryName(files[0]) ?? "" : "",
            Profiles = profiles,
            App = MergeApps(appFiles.Values.OfType<OldAppFile>().Select(a => a.App).ToList()),
        };
    }

    /// <summary>A profile file of this version: read and checked as the engine would load it.</summary>
    private static AhkProfileImport ReadCurrent(string fileName, string text)
    {
        Profile profile;
        try
        {
            profile = SettingsJson.DeserializeProfile(text);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException)
        {
            return AhkImporter.Failed(fileName, "The file can't be read: " + e.Message, ProfileFormat.Current);
        }
        if (profile.Validate() is { Count: > 0 } problems)
            return AhkImporter.Failed(fileName, "The profile has problems: " + string.Join(" ", problems), ProfileFormat.Current);

        var notes = new List<string>(profile.DroppedOnLoad);
        var name = AhkImporter.UsableName(fileName, notes);
        return new AhkProfileImport { OldName = fileName, Name = name, Profile = profile, Notes = notes, Format = ProfileFormat.Current };
    }

    /// <summary>The app-wide hotkeys of every 1.x app-wide file read, each hotkey once; null when there were none.</summary>
    private static AhkAppImport? MergeApps(List<AhkAppImport> apps)
    {
        if (apps.Count == 0)
            return null;
        if (apps.Count == 1)
            return apps[0];
        var bindings = new List<Binding>();
        foreach (var binding in apps.SelectMany(a => a.Bindings))
        {
            if (!bindings.Exists(b => b.Hotkey?.Equals(binding.Hotkey) == true))
                bindings.Add(binding);
        }
        return new AhkAppImport
        {
            Bindings = bindings,
            LastProfile = apps.Select(a => a.LastProfile).FirstOrDefault(p => p is not null),
            Notes = apps.SelectMany(a => a.Notes).Distinct().ToList(),
        };
    }

    private sealed record OldAppFile(AhkAppImport App, JsonObject? AppWide, JsonObject? Embedded);
}
