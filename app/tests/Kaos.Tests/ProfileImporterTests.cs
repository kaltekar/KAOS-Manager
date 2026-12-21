using Kaos.Core.Hotkeys;
using Kaos.Core.Import;
using Kaos.Core.Settings;

namespace Kaos.Tests;

/// <summary>Reading picked profile files of either version for the import. Names are made up; files are in a temp folder.</summary>
public sealed class ProfileImporterTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "KaosTests-" + Guid.NewGuid().ToString("N"));

    public ProfileImporterTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string Write(string folder, string fileName, string text)
    {
        var dir = Path.Combine(_root, folder);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, fileName);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>A profile file as this version writes it.</summary>
    private string WriteCurrent(string folder, string name, Profile profile)
    {
        var store = new SettingsStore(Path.Combine(_root, "store-" + Guid.NewGuid().ToString("N")));
        store.SaveProfile(name, profile);
        return Write(folder, name + ".json", File.ReadAllText(store.ProfileFile(name)));
    }

    [Fact]
    public void A_current_format_file_is_read_as_it_is()
    {
        var path = WriteCurrent("exported", "Roaming", new Profile
        {
            Thumbnails = { Opacity = 42 },
            Bindings = [new Binding { Hotkey = Hotkey.Parse("F5"), Action = new MinimizeAllAction() }],
        });

        var found = ProfileImporter.ReadFiles([path]);

        var profile = Assert.Single(found.Profiles);
        Assert.Equal(ProfileFormat.Current, profile.Format);
        Assert.Equal("Roaming", profile.Name);
        Assert.Null(profile.Error);
        Assert.Equal(42, profile.Profile!.Thumbnails.Opacity);
        Assert.Equal("F5", Assert.Single(profile.Profile.Bindings).Hotkey.ToString());
        Assert.Empty(profile.Notes);
        Assert.Null(found.App);
    }

    [Fact]
    public void A_current_format_file_with_a_removed_action_is_imported_without_it_and_says_so()
    {
        var path = Write("exported", "Old.json", """
            { "schema": 2, "bindings": [
              { "hotkey": "F5", "action": { "type": "saveThumbnailLayout" }, "passThrough": true },
              { "hotkey": "F6", "action": { "type": "minimizeAll" }, "passThrough": true }
            ] }
            """);

        var profile = Assert.Single(ProfileImporter.ReadFiles([path]).Profiles);

        Assert.Null(profile.Error);
        Assert.Equal("F6", Assert.Single(profile.Profile!.Bindings).Hotkey.ToString());
        Assert.Contains(profile.Notes, n => n.Contains("saveThumbnailLayout"));
    }

    [Fact]
    public void A_current_format_file_with_problems_or_unknown_settings_cant_be_read()
    {
        var bad = Write("exported", "Bad.json", """{ "schema": 2, "thumbnails": { "opacity": 300 } }""");
        var typo = Write("exported", "Typo.json", """{ "schema": 2, "thumbnailz": {} }""");
        var future = Write("exported", "Future.json", """{ "schema": 3 }""");

        var found = ProfileImporter.ReadFiles([bad, typo, future]);

        Assert.Equal(["Bad", "Future", "Typo"], found.Profiles.Select(p => p.Name));
        Assert.All(found.Profiles, p =>
        {
            Assert.Equal(ProfileFormat.Current, p.Format);
            Assert.Null(p.Profile);
            Assert.NotNull(p.Error);
        });
        Assert.Contains("opacity", found.Profiles[0].Error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("schema", found.Profiles[1].Error);
    }

    [Fact]
    public void A_1x_file_alone_is_converted_without_app_wide_settings()
    {
        var path = Write("old", "Fleet%3A Main.json", """{ "Thumbnail Settings": { "ThumbnailOpacity": 70 } }""");

        var found = ProfileImporter.ReadFiles([path]);

        var profile = Assert.Single(found.Profiles);
        Assert.Equal(ProfileFormat.Ahk, profile.Format);
        Assert.Equal("Fleet: Main", profile.OldName);
        Assert.Equal("Fleet- Main", profile.Name);
        Assert.Equal(70, profile.Profile!.Thumbnails.Opacity);
        // Before 1.4.0 the snap distance was app-wide; without the app-wide file it's the default
        Assert.Equal(new ThumbnailSettings().SnapDistance, profile.Profile.Thumbnails.SnapDistance);
        Assert.Null(found.App);
    }

    [Fact]
    public void A_1x_file_uses_the_app_wide_file_beside_it()
    {
        var path = Write("old", "Mining.json", """{ "Thumbnail Settings": { "ThumbnailOpacity": 55 } }""");
        Write("old", AhkImporter.AppFileName, """
            { "global_Settings": { "Suspend_Hotkeys_Hotkey": "^!s", "ThumbnailSnap_Distance": 44 } }
            """);

        var found = ProfileImporter.ReadFiles([path]);

        var profile = Assert.Single(found.Profiles);
        Assert.Equal(44, profile.Profile!.Thumbnails.SnapDistance);
        Assert.Equal("Ctrl + Alt + S", Assert.Single(found.App!.Bindings).Hotkey.ToString());
        Assert.Equal(Path.Combine(_root, "old"), found.Folder);
    }

    [Fact]
    public void Picking_the_1x_app_wide_file_brings_in_the_profiles_inside_it()
    {
        var app = Write("old", AhkImporter.AppFileName, """
            {
                "global_Settings": { "Suspend_Hotkeys_Hotkey": "Pause" },
                "_Profiles": {
                    "Old One": { "Thumbnail Settings": { "ThumbnailOpacity": 30 } },
                    "Mining": { "Thumbnail Settings": { "ThumbnailOpacity": 10 } }
                }
            }
            """);
        // A picked file wins over a profile of the same name inside the app-wide file
        var mining = Write("old", "Mining.json", """{ "Thumbnail Settings": { "ThumbnailOpacity": 55 } }""");

        var found = ProfileImporter.ReadFiles([app, mining, mining]);

        Assert.Equal(["Mining", "Old One"], found.Profiles.Select(p => p.Name));
        Assert.Equal(55, found.Profiles[0].Profile!.Thumbnails.Opacity);
        Assert.Equal(30, found.Profiles[1].Profile!.Thumbnails.Opacity);
        Assert.Equal("Pause", Assert.Single(found.App!.Bindings).Hotkey.ToString());
    }

    [Fact]
    public void Files_of_both_versions_can_be_picked_together()
    {
        var current = WriteCurrent("exported", "Trade", new Profile { Thumbnails = { Opacity = 25 } });
        var old = Write("old", "Exploration.json", """{ "Thumbnail Settings": { "ThumbnailOpacity": 70 } }""");

        var found = ProfileImporter.ReadFiles([current, old]);

        Assert.Equal([ProfileFormat.Ahk, ProfileFormat.Current], found.Profiles.Select(p => p.Format));
        Assert.Equal([70, 25], found.Profiles.Select(p => p.Profile!.Thumbnails.Opacity));
    }

    [Fact]
    public void Files_that_arent_profiles_are_listed_as_unreadable()
    {
        var broken = Write("other", "Broken.json", "{");
        var notProfile = Write("other", "Notes.json", """{ "shopping": ["ore"] }""");

        var found = ProfileImporter.ReadFiles([broken, notProfile]);

        Assert.Equal(["Broken", "Notes"], found.Profiles.Select(p => p.Name));
        Assert.Null(found.Profiles[0].Format);
        Assert.Contains("JSON", found.Profiles[0].Error);
        Assert.Equal(ProfileFormat.Ahk, found.Profiles[1].Format);
        Assert.NotNull(found.Profiles[1].Error);
        Assert.All(found.Profiles, p => Assert.Null(p.Profile));
    }

    [Fact]
    public void A_file_that_has_gone_is_listed_as_unreadable()
    {
        var found = ProfileImporter.ReadFiles([Path.Combine(_root, "Gone.json")]);

        var profile = Assert.Single(found.Profiles);
        Assert.Null(profile.Format);
        Assert.Contains("can't be opened", profile.Error);
    }
}
