using Kaos.Core.Hotkeys;
using Kaos.Core.Settings;

namespace Kaos.Tests;

public sealed class BindingValidationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "KaosTests-" + Guid.NewGuid().ToString("N"));
    private readonly SettingsStore _store;

    public BindingValidationTests() => _store = new SettingsStore(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private static Binding Suspend(string hotkey) => new() { Hotkey = Hotkey.Parse(hotkey), Action = new ToggleSuspendAction() };

    private static Binding Activate(string hotkey, string character) =>
        new() { Hotkey = Hotkey.Parse(hotkey), Action = new ActivateCharacterAction { Character = character } };

    private void WriteApp(string json)
    {
        Directory.CreateDirectory(_store.Root);
        File.WriteAllText(_store.AppFile, json);
    }

    // ## Duplicates

    [Fact]
    public void AppSettingsReportsTheSameHotkeyOnce()
    {
        var app = new AppSettings { Bindings = [Suspend("F21"), Suspend("F21"), Suspend("F21")] };
        var problems = app.Validate();
        Assert.Single(problems);
        Assert.Contains("F21", problems[0]);
        Assert.Contains("twice", problems[0]);
    }

    [Fact]
    public void AppSettingsReportsHeldKeysInAnotherOrderAsTheSame()
    {
        var app = new AppSettings { Bindings = [Suspend("Shift + Ctrl + A"), Suspend("Ctrl + Shift + A")] };
        Assert.Single(app.Validate());
    }

    [Fact]
    public void AppSettingsReportsEachDuplicatedHotkeyOnce()
    {
        var app = new AppSettings { Bindings = [Suspend("F21"), Suspend("F22"), Suspend("F21"), Suspend("F22"), Suspend("F23")] };
        Assert.Equal(2, app.Validate().Count);
    }

    [Fact]
    public void AppSettingsWithDifferentHotkeysIsFine()
    {
        var app = new AppSettings { Bindings = [Suspend("F21"), Suspend("F22")] };
        Assert.Empty(app.Validate());
    }

    [Fact]
    public void AppSettingsDoesNotTreatSidedAndEitherSideAsDuplicates()
    {
        var app = new AppSettings { Bindings = [Activate("LeftCtrl + A", "Alt One"), Activate("Ctrl + A", "Alt Two")] };
        Assert.Empty(app.Validate());
    }

    [Fact]
    public void AppSettingsDefaultsAreValid()
    {
        Assert.Empty(new AppSettings().Validate());
    }

    [Fact]
    public void AppSettingsReportsAWrongSchema()
    {
        var app = new AppSettings { Schema = 1 };
        Assert.Single(app.Validate());
    }

    [Fact]
    public void ProfileReportsTheSameHotkeyOnce()
    {
        var profile = new Profile { Bindings = [Activate("F1", "Alt One"), Activate("F1", "Alt Two"), Activate("F1", "Alt One")] };
        var problems = profile.Validate();
        Assert.Single(problems);
        Assert.Contains("twice", problems[0]);
    }

    [Fact]
    public void ProfileReportsHeldKeysInAnotherOrderAsTheSame()
    {
        var profile = new Profile { Bindings = [Activate("Shift + Ctrl + A", "Alt One"), Activate("Ctrl + Shift + A", "Alt Two")] };
        Assert.Single(profile.Validate());
    }

    [Fact]
    public void ProfileDoesNotTreatSidedAndEitherSideAsDuplicates()
    {
        var profile = new Profile { Bindings = [Activate("LeftCtrl + A", "Alt One"), Activate("Ctrl + A", "Alt Two")] };
        Assert.Empty(profile.Validate());
    }

    [Fact]
    public void DefaultProfileIsValid()
    {
        Assert.Empty(new Profile().Validate());
    }

    // ## Actions missing their name

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyCharacterNameIsReported(string name)
    {
        var app = new AppSettings { Bindings = [Activate("F1", name)] };
        var problems = app.Validate();
        Assert.Single(problems);
        Assert.Contains("character", problems[0]);
    }

    [Fact]
    public void EmptyGroupNameIsReported()
    {
        var app = new AppSettings
        {
            Bindings = [new Binding { Hotkey = Hotkey.Parse("F2"), Action = new CycleGroupAction { Group = "" } }],
        };
        var problems = app.Validate();
        Assert.Single(problems);
        Assert.Contains("group", problems[0]);
    }

    [Fact]
    public void EmptyProfileNameIsReported()
    {
        var app = new AppSettings
        {
            Bindings = [new Binding { Hotkey = Hotkey.Parse("F3"), Action = new SwitchProfileAction { Profile = " " } }],
        };
        var problems = app.Validate();
        Assert.Single(problems);
        Assert.Contains("profile", problems[0]);
    }

    [Fact]
    public void ProfileReportsEmptyCharacterName()
    {
        var profile = new Profile { Bindings = [Activate("F1", "")] };
        var problems = profile.Validate();
        Assert.Single(problems);
        Assert.Contains("character", problems[0]);
    }

    [Fact]
    public void ProfileReportsEmptyGroupName()
    {
        var profile = new Profile
        {
            Bindings = [new Binding { Hotkey = Hotkey.Parse("F2"), Action = new CycleGroupAction { Group = "" } }],
        };
        Assert.Contains(profile.Validate(), p => p.Contains("needs a group"));
    }

    [Fact]
    public void ProfileReportsEmptySwitchProfileName()
    {
        var profile = new Profile
        {
            Bindings = [new Binding { Hotkey = Hotkey.Parse("F3"), Action = new SwitchProfileAction { Profile = "" } }],
        };
        Assert.Single(profile.Validate());
    }

    // ## Hand-edited nulls

    [Fact]
    public void A_null_hotkey_or_action_in_a_file_is_a_problem_not_a_crash()
    {
        // "required" only demands the properties; JSON null still gets through the reader
        WriteApp("""
            { "schema": 2, "bindings": [
              { "hotkey": null, "action": { "type": "toggleSuspend" } },
              { "hotkey": null, "action": { "type": "minimizeAll" } },
              { "hotkey": "F21", "action": null }
            ] }
            """);
        var app = _store.LoadApp(validate: false);

        var problems = app.Validate();

        Assert.Equal(["A binding has no hotkey.", "A binding has no hotkey.", "F21 has no action."], problems);
        var e = Assert.Throws<SettingsException>(() => _store.LoadApp());
        Assert.Contains("A binding has no hotkey.", e.Message);
    }

    [Fact]
    public void A_profile_binding_without_a_hotkey_or_action_is_reported()
    {
        var profile = new Profile
        {
            Bindings =
            [
                new Binding { Hotkey = null!, Action = new CycleGroupAction { Group = "Nowhere" } },
                new Binding { Hotkey = Hotkey.Parse("F5"), Action = null! },
            ],
        };

        var problems = profile.Validate();

        Assert.Contains("A binding has no hotkey.", problems);
        Assert.Contains("F5 has no action.", problems);
        Assert.Equal(2, problems.Count);
    }

    // ## Removed options and actions in older files

    [Fact]
    public void An_old_pass_through_option_loads_and_is_not_written_back()
    {
        WriteApp("""{"schema":2,"bindings":[{"hotkey":"F21","action":{"type":"toggleSuspend"},"passThrough":true}]}""");

        var app = _store.LoadApp();

        Assert.Equal("F21", Assert.Single(app.Bindings).Hotkey.ToString());
        Assert.Empty(app.DroppedOnLoad);
        _store.SaveApp(app);
        Assert.DoesNotContain("passThrough", File.ReadAllText(_store.AppFile));
    }

    [Fact]
    public void Bindings_for_removed_actions_are_dropped_on_load_with_a_note()
    {
        WriteApp("""
            { "schema": 2, "bindings": [
              { "hotkey": "F21", "action": { "type": "saveThumbnailLayout" } },
              { "hotkey": "F22", "action": { "type": "toggleSuspend" } },
              { "hotkey": "F23", "action": { "type": "openSettings" } }
            ] }
            """);
        Directory.CreateDirectory(_store.ProfilesDir);
        File.WriteAllText(_store.ProfileFile("Mining"), """
            { "schema": 2, "bindings": [ { "hotkey": "F5", "action": { "type": "openSettings" } } ] }
            """);

        var app = _store.LoadApp();
        var profile = _store.LoadProfile("Mining");

        Assert.Equal(["F22"], app.Bindings.Select(b => b.Hotkey.ToString()));
        Assert.Equal(2, app.DroppedOnLoad.Count);
        Assert.Contains(app.DroppedOnLoad, n => n.Contains("F21") && n.Contains("saveThumbnailLayout"));
        Assert.Contains(app.DroppedOnLoad, n => n.Contains("F23") && n.Contains("openSettings"));
        Assert.Empty(profile.Bindings);
        Assert.Single(profile.DroppedOnLoad);
        // Saving writes the file without them
        _store.SaveApp(app);
        Assert.DoesNotContain("openSettings", File.ReadAllText(_store.AppFile));
        Assert.Empty(_store.LoadApp().DroppedOnLoad);
    }

    [Fact]
    public void A_removed_action_with_the_same_hotkey_as_another_binding_is_not_a_duplicate()
    {
        WriteApp("""
            { "schema": 2, "bindings": [
              { "hotkey": "F21", "action": { "type": "toggleSuspend" } },
              { "hotkey": "F21", "action": { "type": "openSettings" } }
            ] }
            """);

        Assert.Single(_store.LoadApp().Bindings);
    }

    // ## Loading app.json

    [Fact]
    public void LoadAppThrowsForADuplicateHotkey()
    {
        WriteApp("""
            { "schema": 2, "bindings": [
              { "hotkey": "F21", "action": { "type": "toggleSuspend" } },
              { "hotkey": "F21", "action": { "type": "minimizeAll" } }
            ] }
            """);
        var e = Assert.Throws<SettingsException>(() => _store.LoadApp());
        Assert.Equal(_store.AppFile, e.FilePath);
        Assert.Contains("F21", e.Message);
    }

    [Fact]
    public void LoadAppThrowsForDuplicateHeldKeysInAnotherOrder()
    {
        WriteApp("""
            { "schema": 2, "bindings": [
              { "hotkey": "Shift + Ctrl + A", "action": { "type": "toggleSuspend" } },
              { "hotkey": "Ctrl + Shift + A", "action": { "type": "minimizeAll" } }
            ] }
            """);
        Assert.Throws<SettingsException>(() => _store.LoadApp());
    }

    [Fact]
    public void LoadAppThrowsForAWrongSchema()
    {
        WriteApp("""{ "schema": 1 }""");
        Assert.Throws<SettingsException>(() => _store.LoadApp());
    }

    [Fact]
    public void LoadAppListsEveryProblem()
    {
        WriteApp("""
            { "schema": 2, "bindings": [
              { "hotkey": "F21", "action": { "type": "toggleSuspend" } },
              { "hotkey": "F21", "action": { "type": "toggleSuspend" } },
              { "hotkey": "F22", "action": { "type": "switchProfile", "profile": "" } }
            ] }
            """);
        var e = Assert.Throws<SettingsException>(() => _store.LoadApp());
        Assert.Contains("F21", e.Message);
        Assert.Contains("F22", e.Message);
    }

    [Fact]
    public void LoadAppLoadsAValidFileWithBindings()
    {
        WriteApp("""{"schema":2,"bindings":[{"hotkey":"F21","action":{"type":"toggleSuspend"},"blockHeldKeys":false}]}""");
        var app = _store.LoadApp();
        var binding = Assert.Single(app.Bindings);
        Assert.Equal("F21", binding.Hotkey.ToString());
        Assert.IsType<ToggleSuspendAction>(binding.Action);
        Assert.False(binding.BlockHeldKeys);
    }

    [Fact]
    public void LoadAppWithoutAFileGivesDefaults()
    {
        var app = _store.LoadApp();
        Assert.Empty(app.Bindings);
        Assert.Equal("", app.LastProfile);
    }

    // ## BlockHeldKeys

    [Fact]
    public void BlockHeldKeysIsReadFromJson()
    {
        WriteApp("""{"schema":2,"bindings":[{"hotkey":"CapsLock + 3","action":{"type":"minimizeAll"},"blockHeldKeys":true}]}""");
        Assert.True(_store.LoadApp().Bindings[0].BlockHeldKeys);
    }

    [Fact]
    public void BlockHeldKeysDefaultsToFalse()
    {
        WriteApp("""{"schema":2,"bindings":[{"hotkey":"F21","action":{"type":"minimizeAll"}}]}""");
        Assert.False(_store.LoadApp().Bindings[0].BlockHeldKeys);
    }

    [Fact]
    public void BlockHeldKeysRoundTripsThroughAppJson()
    {
        var app = new AppSettings
        {
            Bindings =
            [
                new Binding { Hotkey = Hotkey.Parse("CapsLock + 3"), Action = new MinimizeAllAction(), BlockHeldKeys = true },
                new Binding { Hotkey = Hotkey.Parse("F21"), Action = new ToggleSuspendAction() },
            ],
        };
        _store.SaveApp(app);
        Assert.Contains("blockHeldKeys", File.ReadAllText(_store.AppFile));
        var loaded = _store.LoadApp();
        Assert.True(loaded.Bindings[0].BlockHeldKeys);
        Assert.False(loaded.Bindings[1].BlockHeldKeys);
    }

    [Fact]
    public void BlockHeldKeysRoundTripsThroughAProfile()
    {
        var profile = new Profile
        {
            Bindings = [new Binding { Hotkey = Hotkey.Parse("Space + F1"), Action = new MinimizeAllAction(), BlockHeldKeys = true }],
        };
        _store.SaveProfile("Test", profile);
        Assert.True(_store.LoadProfile("Test").Bindings[0].BlockHeldKeys);
    }
}
