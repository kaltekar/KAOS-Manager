using Kaos.Core.Hotkeys;
using Kaos.Core.Settings;

namespace Kaos.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "KaosTests-" + Guid.NewGuid().ToString("N"));
    private readonly SettingsStore _store;

    public SettingsTests() => _store = new SettingsStore(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    // A hand-written profile using every kind of setting, with a comment and a trailing comma as hand edits may have
    private const string Sample = """
        {
          // Main mining profile
          "schema": 2,
          "clients": { "minimizeInactive": true, "minimizeDelayMs": 150, "alwaysMaximize": false, "restorePositions": true },
          "thumbnails": {
            "opacity": 90,
            "alwaysOnTop": true,
            "hideWhenEveUnfocused": false,
            "pauseLivePreviews": true,
            "background": "#57504e",
            "size": { "w": 64, "h": 36 },
            "newThumbnail": { "x": 64, "y": -13 },
            "minimumSize": { "w": 64, "h": 36 },
            "snap": true,
            "snapDistance": 20,
            "label": { "show": true, "font": "Gill Sans MT", "size": 12, "color": "#FAC57A", "position": "bottomRight", "margin": { "x": 15, "y": 5 } },
            "activeBorder": { "show": true, "color": "#FFFFFF", "thickness": 3 },
            "inactiveBorder": { "show": false, "color": "#8A8A8A", "thickness": 2 },
            "perCharacterColors": true,
          },
          "hotkeysWhen": "eveActive",
          "characters": {
            "Alt One": {
              "thumbnail": { "x": 192, "y": -13 },
              "thumbnailSize": { "w": 96, "h": 54 },
              "window": { "x": 0, "y": 0, "w": 1920, "h": 1080, "maximized": true },
              "colors": { "activeBorder": "#00FFFF" },
              "neverMinimize": true,
              "hidden": false
            },
            "Alt Two": { "hidden": true }
          },
          "groups": [ { "name": "Miners", "characters": [ "Alt One", "Alt Two" ] } ],
          "bindings": [
            { "hotkey": "F21", "action": { "type": "cycleGroup", "group": "Miners", "direction": "forward" } },
            { "hotkey": "F22", "action": { "type": "cycleGroup", "group": "Miners", "direction": "back" }, "when": "always" },
            { "hotkey": "Ctrl + XButton1", "action": { "type": "activateCharacter", "character": "Alt One" }, "passThrough": true },
            { "hotkey": "CapsLock + 1", "action": { "direction": "forward", "type": "cycleGroup", "group": "Miners" }, "allowExtraModifiers": true }
          ]
        }
        """;

    private void WriteProfileFile(string name, string json)
    {
        Directory.CreateDirectory(_store.ProfilesDir);
        File.WriteAllText(_store.ProfileFile(name), json);
    }

    [Fact]
    public void HandWrittenProfileLoads()
    {
        WriteProfileFile("Mining", Sample);
        var p = _store.LoadProfile("Mining");

        Assert.True(p.Clients.MinimizeInactive);
        Assert.Equal(150, p.Clients.MinimizeDelayMs);
        Assert.Equal(new RgbColor(0x57, 0x50, 0x4E), p.Thumbnails.Background);
        Assert.Equal(new PixelPoint(64, -13), p.Thumbnails.NewThumbnail);
        Assert.Equal(new PixelSize(64, 36), p.Thumbnails.Size);
        Assert.Equal(LabelPosition.BottomRight, p.Thumbnails.Label.Position);
        Assert.Equal(HotkeyCondition.EveActive, p.HotkeysWhen);

        // Character names are matched ignoring case
        var alt = p.Character("ALT ONE");
        Assert.NotNull(alt);
        Assert.True(alt.NeverMinimize);
        Assert.Equal(new WindowPlacement(0, 0, 1920, 1080, true), alt.Window);
        Assert.Equal(new PixelPoint(192, -13), alt.Thumbnail);
        Assert.Equal(new PixelSize(96, 54), alt.ThumbnailSize);
        Assert.Null(p.Character("Alt Two")?.ThumbnailSize);
        Assert.Equal(RgbColor.Parse("#00FFFF"), alt.Colors?.ActiveBorder);
        Assert.Null(alt.Colors?.Label);
        Assert.True(p.Character("Alt Two")?.Hidden);

        Assert.Equal(["Alt One", "Alt Two"], p.Group("miners")?.Characters);

        Assert.Equal(4, p.Bindings.Count);
        var cycle = Assert.IsType<CycleGroupAction>(p.Bindings[1].Action);
        Assert.Equal(CycleDirection.Back, cycle.Direction);
        Assert.Equal(HotkeyCondition.Always, p.Bindings[1].When);
        Assert.Null(p.Bindings[0].When);
        Assert.Equal(Hotkey.Parse("Ctrl + XButton1"), p.Bindings[2].Hotkey);
        // "passThrough" from older files is read and dropped: keys never reach the game
        Assert.DoesNotContain("passThrough", SettingsJson.Serialize(p));
        // So is "perCharacterColors": a character's own colors always apply now
        Assert.DoesNotContain("perCharacterColors", SettingsJson.Serialize(p));
        Assert.False(p.Thumbnails.HideActive);
        // "type" doesn't have to come first
        Assert.IsType<CycleGroupAction>(p.Bindings[3].Action);
        Assert.True(p.Bindings[3].AllowExtraModifiers);
    }

    // ## Files from before the shared thumbnail size

    // Each saved thumbnail had its own size, and so did the new-thumbnail place
    private const string BeforeSharedSize = """
        {
          "schema": 2,
          "thumbnails": { "newThumbnail": { "x": 20, "y": 30, "w": 320, "h": 180 } },
          "characters": {
            "Alt One": { "thumbnail": { "x": 0, "y": 0, "w": 200, "h": 100 } },
            "Alt Two": { "thumbnail": { "x": 200, "y": 0, "w": 400, "h": 225 } },
            "Alt Three": { "thumbnail": { "x": 600, "y": 0, "w": 200, "h": 100 } },
            "No Thumbnail": { "neverMinimize": true }
          }
        }
        """;

    [Fact]
    public void An_older_file_shares_the_most_common_saved_size_and_keeps_the_others_as_own_sizes()
    {
        WriteProfileFile("Old", BeforeSharedSize);
        var p = _store.LoadProfile("Old");

        Assert.Equal(new PixelSize(200, 100), p.Thumbnails.Size);
        Assert.Equal(new PixelPoint(20, 30), p.Thumbnails.NewThumbnail);
        Assert.Equal(new PixelPoint(200, 0), p.Character("Alt Two")!.Thumbnail);
        Assert.Equal(new PixelSize(400, 225), p.Character("Alt Two")!.ThumbnailSize);
        Assert.Null(p.Character("Alt One")!.ThumbnailSize);
        Assert.Null(p.Character("Alt Three")!.ThumbnailSize);
        Assert.Null(p.Character("No Thumbnail")!.Thumbnail);
        Assert.Empty(p.Validate());
    }

    [Fact]
    public void An_older_file_without_saved_thumbnails_shares_the_new_thumbnail_size()
    {
        WriteProfileFile("Old", """{ "schema": 2, "thumbnails": { "newThumbnail": { "x": 5, "y": 6, "w": 160, "h": 90 } } }""");

        var p = _store.LoadProfile("Old");

        Assert.Equal(new PixelSize(160, 90), p.Thumbnails.Size);
        Assert.Equal(new PixelPoint(5, 6), p.Thumbnails.NewThumbnail);
    }

    [Fact]
    public void On_a_tie_the_first_saved_size_is_shared()
    {
        Assert.Equal(new PixelSize(1, 2), ThumbnailSizes.SharedFrom(new PixelSize(9, 9), [new(1, 2), new(3, 4), new(3, 4), new(1, 2)]));
        Assert.Equal(new PixelSize(9, 9), ThumbnailSizes.SharedFrom(new PixelSize(9, 9), []));
    }

    [Fact]
    public void An_older_saved_size_that_differs_from_a_size_in_the_file_becomes_an_own_size()
    {
        // A hand edit mixing the shapes: the file's shared size stays, the different saved size is the character's own
        WriteProfileFile("Mixed", """
            {
              "thumbnails": { "size": { "w": 250, "h": 140 } },
              "characters": {
                "Same": { "thumbnail": { "x": 1, "y": 2, "w": 250, "h": 140 } },
                "Other": { "thumbnail": { "x": 3, "y": 4, "w": 100, "h": 50 } },
                "Own Kept": { "thumbnail": { "x": 5, "y": 6, "w": 100, "h": 50 }, "thumbnailSize": { "w": 70, "h": 40 } }
              }
            }
            """);

        var p = _store.LoadProfile("Mixed");

        Assert.Equal(new PixelSize(250, 140), p.Thumbnails.Size);
        Assert.Null(p.Character("Same")!.ThumbnailSize);
        Assert.Equal(new PixelSize(100, 50), p.Character("Other")!.ThumbnailSize);
        Assert.Equal(new PixelSize(70, 40), p.Character("Own Kept")!.ThumbnailSize);
    }

    [Fact]
    public void An_older_file_is_saved_in_the_new_shape()
    {
        WriteProfileFile("Old", BeforeSharedSize);
        _store.SaveProfile("Old", _store.LoadProfile("Old"));
        var saved = File.ReadAllText(_store.ProfileFile("Old"));

        Assert.Contains("\"size\": {", saved);
        Assert.DoesNotContain("\"h\": 180", saved);
        Assert.Contains("\"thumbnailSize\": {", saved);
        // Positions are written without a size
        var p = SettingsJson.DeserializeProfile(saved);
        Assert.Equal(new PixelSize(200, 100), p.Thumbnails.Size);
        Assert.Equal(new PixelSize(400, 225), p.Character("Alt Two")!.ThumbnailSize);
        Assert.Null(p.Character("Alt One")!.ThumbnailSize);
        Assert.Equal(SettingsJson.Serialize(p), SettingsJson.Serialize(SettingsJson.Clone(p)));
        Assert.Matches("\"thumbnail\": \\{\\s*\"x\": 0,\\s*\"y\": 0\\s*\\}", saved);
    }

    [Fact]
    public void SavedProfileReadsBackTheSame()
    {
        WriteProfileFile("Mining", Sample);
        var p = _store.LoadProfile("Mining");
        _store.SaveProfile("Copy", p);
        var first = File.ReadAllText(_store.ProfileFile("Copy"));

        _store.SaveProfile("Copy", _store.LoadProfile("Copy"));
        Assert.Equal(first, File.ReadAllText(_store.ProfileFile("Copy")));

        // LF line endings, no BOM, no leftover temporary file
        Assert.DoesNotContain("\r\n", first);
        Assert.NotEqual(0xEF, File.ReadAllBytes(_store.ProfileFile("Copy"))[0]);
        Assert.Empty(Directory.GetFiles(_store.ProfilesDir, "*.tmp"));
    }

    [Fact]
    public void SavedFilesShowHotkeysAndNamesAsWritten()
    {
        WriteProfileFile("Mining", Sample.Replace("\"Alt Two\": { \"hidden\": true }", "\"Zoë Ölund\": { \"hidden\": true }"));
        _store.SaveProfile("Copy", _store.LoadProfile("Mining"));
        var saved = File.ReadAllText(_store.ProfileFile("Copy"));

        Assert.Contains("\"Ctrl + XButton1\"", saved);
        Assert.Contains("\"CapsLock + 1\"", saved);
        Assert.Contains("\"Zoë Ölund\"", saved);
        Assert.DoesNotContain("\\u", saved);
    }

    [Fact]
    public void DefaultsSaveAndLoad()
    {
        _store.SaveProfile("Fresh", new Profile());
        var p = _store.LoadProfile("Fresh");
        Assert.Equal(80, p.Thumbnails.Opacity);
        Assert.Equal(HotkeyCondition.EveRunning, p.HotkeysWhen);
        Assert.Empty(p.Characters);

        var app = _store.LoadApp();
        Assert.Equal("", app.LastProfile);
        app.LastProfile = "Fresh";
        app.Bindings.Add(new Binding { Hotkey = Hotkey.Parse("Ctrl + Alt + S"), Action = new ToggleSuspendAction() });
        _store.SaveApp(app);
        var again = _store.LoadApp();
        Assert.Equal("Fresh", again.LastProfile);
        Assert.IsType<ToggleSuspendAction>(Assert.Single(again.Bindings).Action);
    }

    [Theory]
    [InlineData("\"opacity\": 90", "\"opacty\": 90", "opacty")]
    [InlineData("\"#57504e\"", "\"brown\"", "is not a color")]
    [InlineData("\"hotkey\": \"F21\"", "\"hotkey\": \"Ctrl + Banana\"", "\"Banana\" is not a key name")]
    [InlineData("\"type\": \"activateCharacter\"", "\"type\": \"teleport\"", "teleport")]
    [InlineData("\"position\": \"bottomRight\"", "\"position\": \"middle\"", "line")]
    public void HandEditMistakesAreReported(string find, string replace, string expected)
    {
        WriteProfileFile("Broken", Sample.Replace(find, replace));
        var e = Assert.Throws<SettingsException>(() => _store.LoadProfile("Broken"));
        Assert.Contains(expected, e.Message);
        Assert.Equal(_store.ProfileFile("Broken"), e.FilePath);
    }

    [Fact]
    public void InvalidValuesAreListedTogether()
    {
        WriteProfileFile("Broken", Sample.Replace("\"opacity\": 90", "\"opacity\": 150").Replace("\"group\": \"Miners\", \"direction\": \"back\"", "\"group\": \"Haulers\", \"direction\": \"back\""));
        var e = Assert.Throws<SettingsException>(() => _store.LoadProfile("Broken"));
        Assert.Contains("opacity", e.Message);
        Assert.Contains("Haulers", e.Message);
    }

    [Fact]
    public void DuplicateBindingsAreReported()
    {
        var p = new Profile();
        p.Bindings.Add(new Binding { Hotkey = Hotkey.Parse("Ctrl + Shift + A"), Action = new MinimizeAllAction() });
        p.Bindings.Add(new Binding { Hotkey = Hotkey.Parse("Shift + Ctrl + A"), Action = new MinimizeAllAction() });
        Assert.Contains(p.Validate(), m => m.Contains("bound twice"));
    }

    [Fact]
    public void ProfilesCanBeListedRenamedAndDeleted()
    {
        Assert.Empty(_store.ListProfiles());
        _store.EnsureProfile();
        Assert.Equal([SettingsStore.FirstProfileName], _store.ListProfiles());
        _store.EnsureProfile(); // only when there are none
        Assert.Equal([SettingsStore.FirstProfileName], _store.ListProfiles());

        _store.SaveProfile("min - b", new Profile());
        _store.SaveProfile("Alpha", new Profile());
        Assert.Equal(["Alpha", "min - b", "Profile 1"], _store.ListProfiles());

        _store.RenameProfile("min - b", "Min - B");
        Assert.Contains("Min - B", _store.ListProfiles());
        Assert.Throws<SettingsException>(() => _store.RenameProfile("Alpha", "Profile 1"));

        _store.DeleteProfile("Alpha");
        Assert.Equal(["Min - B", "Profile 1"], _store.ListProfiles());
    }

    [Theory]
    [InlineData("")]
    [InlineData(" Padded")]
    [InlineData("a/b")]
    [InlineData("What?")]
    [InlineData("Ends.")]
    [InlineData("CON")]
    [InlineData("com1")]
    public void BadProfileNamesAreRejected(string name)
    {
        Assert.NotNull(SettingsStore.ProblemWithName(name));
        Assert.Throws<ArgumentException>(() => _store.SaveProfile(name, new Profile()));
    }

    [Theory]
    [InlineData("Mining 5")]
    [InlineData("~Fleet Called")]
    [InlineData("Min - All - 15 - No K")]
    [InlineData("Console")]
    public void OrdinaryProfileNamesAreAccepted(string name) => Assert.Null(SettingsStore.ProblemWithName(name));

    [Theory]
    [InlineData("#FAC57A", 0xFA, 0xC5, 0x7A)]
    [InlineData("fac57a", 0xFA, 0xC5, 0x7A)]
    [InlineData(" #000000 ", 0, 0, 0)]
    public void ColorsParse(string text, int r, int g, int b) =>
        Assert.Equal(new RgbColor((byte)r, (byte)g, (byte)b), RgbColor.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("#FFF")]
    [InlineData("#GGGGGG")]
    [InlineData("rgb(1,2,3)")]
    public void BadColorsAreRejected(string text) => Assert.False(RgbColor.TryParse(text, out _));

    [Fact]
    public void ColorRefIsBlueGreenRed() => Assert.Equal(0x7AC5FAu, RgbColor.Parse("#FAC57A").ColorRef);

    [Fact]
    public void A_profiles_stream_deck_icon_is_saved_and_read_back()
    {
        _store.SaveProfile("PVP", new Profile { Icon = new ProfileIcon { Kind = ProfileIconKind.Portrait, Character = "Alt One", Color = "red" } });

        var text = File.ReadAllText(_store.ProfilePath("PVP"));
        Assert.Contains("\"kind\": \"portrait\"", text);
        var icon = _store.LoadProfile("PVP").Icon!;
        Assert.Equal(ProfileIconKind.Portrait, icon.Kind);
        Assert.Equal("Alt One", icon.Character);
        Assert.Equal("red", icon.Color);

        // A profile without one writes nothing for it
        _store.SaveProfile("Plain", new Profile());
        Assert.DoesNotContain("icon", File.ReadAllText(_store.ProfilePath("Plain")));
        Assert.Null(_store.LoadProfile("Plain").Icon);
    }
}
