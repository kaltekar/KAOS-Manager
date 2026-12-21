using Kaos.Core.Import;
using Kaos.Core.Settings;

namespace Kaos.Tests;

/// <summary>The first start of version 2 bringing the 1.x profiles over. All names are made up.</summary>
public sealed class FirstRunImportTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "KaosFirstRun-" + Guid.NewGuid().ToString("N"));
    private string Old => Path.Combine(_root, "old");
    private SettingsStore Store => new(Path.Combine(_root, "v2"));

    public FirstRunImportTests()
    {
        Directory.CreateDirectory(Old);
        File.WriteAllText(Path.Combine(Old, "Mining.json"), """{ "Thumbnail Settings": { "ThumbnailOpacity": 70 } }""");
        File.WriteAllText(Path.Combine(Old, "Fleet%3A Main.json"), """{ "Thumbnail Settings": { "ThumbnailOpacity": 90 } }""");
        File.WriteAllText(Path.Combine(Old, "Broken.json"), "{ \"Thumbnail Settings\": ");
        File.WriteAllText(Path.Combine(Old, AhkImporter.AppFileName), """{ "global_Settings": { "Suspend_Hotkeys_Hotkey": "Pause", "LastUsedProfile": "Fleet: Main" } }""");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void A_new_settings_folder_gets_the_old_profiles_suspend_hotkey_and_last_profile()
    {
        var store = Store;
        var log = FirstRunImport.Run(store, Old);

        Assert.NotNull(log);
        Assert.Contains("imported 2 profile(s)", log[0]);
        Assert.Contains(log, l => l.Contains("\"Broken\" not imported"));
        Assert.Equal(["Fleet- Main", "Mining"], store.ListProfiles().Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(70, store.LoadProfile("Mining").Thumbnails.Opacity);
        var app = store.LoadApp();
        Assert.Equal("Fleet- Main", app.LastProfile);
        Assert.Equal("Pause", Assert.Single(app.Bindings).Hotkey!.ToString());
    }

    [Fact]
    public void The_old_folder_is_left_as_it_was()
    {
        var before = Directory.GetFiles(Old).ToDictionary(f => f, File.ReadAllText);
        FirstRunImport.Run(Store, Old);
        Assert.Equal(before, Directory.GetFiles(Old).ToDictionary(f => f, File.ReadAllText));
    }

    [Fact]
    public void It_runs_only_once_even_after_every_profile_is_deleted()
    {
        var store = Store;
        FirstRunImport.Run(store, Old);
        foreach (var name in store.ListProfiles())
            store.DeleteProfile(name);

        Assert.Null(FirstRunImport.Run(store, Old));
        Assert.Empty(store.ListProfiles());
    }

    [Fact]
    public void A_settings_folder_with_profiles_is_left_alone()
    {
        var store = Store;
        store.SaveProfile("Mine", new Profile());

        Assert.Null(FirstRunImport.Run(store, Old));
        Assert.Equal(["Mine"], store.ListProfiles());
    }

    [Fact]
    public void Without_old_profiles_nothing_happens()
    {
        var store = Store;
        Assert.Null(FirstRunImport.Run(store, Path.Combine(_root, "missing")));
        Assert.False(File.Exists(store.AppFile));
    }
    [Fact]
    public void Two_old_names_that_become_the_same_new_name_are_both_kept()
    {
        // ":" and "*" are both replaced with "-"
        File.WriteAllText(Path.Combine(Old, "Fleet%2A Main.json"), """{ "Thumbnail Settings": { "ThumbnailOpacity": 50 } }""");
        var store = Store;
        FirstRunImport.Run(store, Old);

        var names = store.ListProfiles();
        Assert.Contains("Fleet- Main", names);
        Assert.Contains("Fleet- Main (2)", names);
        Assert.Equal(3, names.Count);
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("CON.x")]
    [InlineData("nul.txt")]
    [InlineData("...")]
    [InlineData(" . ")]
    [InlineData("a:b")]
    [InlineData("Lpt1")]
    public void Every_old_name_becomes_a_usable_one(string oldName)
    {
        var name = AhkImporter.UsableName(oldName, []);
        Assert.Null(SettingsStore.ProblemWithName(name));
    }

    [Fact]
    public void Long_old_names_become_usable_ones()
    {
        foreach (var oldName in new[] { new string('a', 99) + ".", new string('b', 100) + ".", new string('c', 150), "CON." + new string('d', 120) })
            Assert.Null(SettingsStore.ProblemWithName(AhkImporter.UsableName(oldName, [])));
    }

    [Fact]
    public void Numbered_names_stay_within_100_characters()
    {
        var name = new string('e', 100);
        var free = FirstRunImport.FreeName(name, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name });
        Assert.EndsWith(" (2)", free);
        Assert.Null(SettingsStore.ProblemWithName(free));
    }
}
