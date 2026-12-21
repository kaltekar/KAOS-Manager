using CommunityToolkit.Mvvm.ComponentModel;
using Kaos.Core.Hotkeys;
using Kaos.Core.Import;
using Kaos.Core.Protocol;
using Kaos.Core.Settings;
using Kaos.Settings;
using Kaos.Settings.Editing;
using Kaos.Settings.Pages.About;
using Kaos.Settings.Pages.Profiles;
using Kaos.Settings.Services;
using Kaos.Settings.Shell;

namespace Kaos.Tests;

/// <summary>The Profiles page's operations and the import from the AHK version, on test files. Characters are made up.</summary>
public sealed class ProfilesPageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "KaosTests-" + Guid.NewGuid().ToString("N"));
    private readonly SettingsStore _store;
    private readonly Engine _engine = new();
    private readonly Prompts _prompts = new();
    private readonly Bin _bin = new();
    private readonly Dialogs _dialogs = new();
    private EditingSession? _session;

    public ProfilesPageTests()
    {
        _store = new SettingsStore(Path.Combine(_root, "settings"));
        _store.SaveProfile("Mining", new Profile
        {
            Groups = [new CharacterGroup { Name = "Miners", Characters = ["Vela Anstar", "Korin Dask"] }],
        });
        _store.SaveProfile("Pvp", new Profile { Thumbnails = { Opacity = 40 } });
        _store.SaveProfile("Trade", new Profile
        {
            Bindings = [new Binding { Hotkey = Hotkey.Parse("F9"), Action = new SwitchProfileAction { Profile = "Pvp" } }],
        });
        _store.SaveApp(new AppSettings { LastProfile = "Mining" });
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private EditingSession Session => _session ?? throw new InvalidOperationException("Call Page() first.");

    private ProfilesPageViewModel Page(string? edit = null)
    {
        _session = new EditingSession(_store, _engine, _prompts, edit);
        var context = new PageContext(_session, _engine, _prompts, _store, new AppOptions(_store.Root, null), _ => { });
        return new ProfilesPageViewModel(context, _bin, _dialogs);
    }

    private static ProfileRow Row(ProfilesPageViewModel page, string name) => page.Profiles.Single(r => r.Name == name);

    // ## The list and the active profile

    [Fact]
    public void Lists_the_profiles_with_the_active_one_selected()
    {
        _engine.Connect("pvp");
        var page = Page();

        Assert.Equal(["Mining", "Pvp", "Trade"], page.Profiles.Select(r => r.Name));
        Assert.Equal(["Pvp"], page.Profiles.Where(r => r.IsActive).Select(r => r.Name));
        Assert.Equal("Pvp", page.SelectedProfile?.Name);
        Assert.Equal("Pvp", page.ActiveProfileName);

        // The engine switching (a hotkey, say) moves the selection with it
        _engine.SetCurrent("Trade");
        Assert.Equal("Trade", Session.ProfileName);
        Assert.Equal("Trade", page.SelectedProfile?.Name);
        Assert.Equal(["Trade"], page.Profiles.Where(r => r.IsActive).Select(r => r.Name));
    }

    [Fact]
    public void Without_the_engine_the_start_up_profile_is_selected()
    {
        var page = Page();

        Assert.True(Row(page, "Mining").IsActive);
        Assert.Equal("Mining", page.SelectedProfile?.Name);
    }

    [Fact]
    public async Task Selecting_a_profile_loads_it_and_switches_the_engine()
    {
        _engine.Connect("Mining");
        var page = Page();

        await page.SelectCommand.ExecuteAsync(Row(page, "Pvp"));

        Assert.Equal(["Pvp"], _engine.Switches);
        Assert.Equal("Pvp", Session.ProfileName);
        Assert.Equal(40, Session.Profile.Thumbnails.Opacity);
        Assert.Equal("Pvp", page.SelectedProfile?.Name);
        Assert.True(Row(page, "Pvp").IsActive);
        Assert.False(Row(page, "Mining").IsActive);
    }

    [Fact]
    public async Task Selecting_without_the_engine_makes_it_the_start_up_profile()
    {
        var page = Page();

        await page.SelectCommand.ExecuteAsync(Row(page, "Trade"));

        Assert.Empty(_engine.Switches);
        Assert.Equal("Trade", Session.ProfileName);
        Assert.Equal("Trade", _store.LoadApp().LastProfile);
        Assert.Equal("Trade", page.SelectedProfile?.Name);
        Assert.False(Session.IsDirty);
    }

    [Fact]
    public async Task Selecting_asks_about_unsaved_changes_and_goes_back_when_cancelled()
    {
        _engine.Connect("Mining");
        var page = Page();
        Session.Profile.Thumbnails.Opacity = 12;
        Session.MarkChanged();
        _prompts.UnsavedAnswer = UnsavedChangesChoice.Cancel;
        var raised = new List<string?>();
        page.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await page.SelectCommand.ExecuteAsync(Row(page, "Pvp"));

        Assert.Empty(_engine.Switches);
        Assert.Equal("Mining", Session.ProfileName);
        Assert.Equal(12, Session.Profile.Thumbnails.Opacity);
        Assert.Equal("Mining", page.SelectedProfile?.Name);
        // So the list puts its selection back
        Assert.Contains(nameof(ProfilesPageViewModel.SelectedProfile), raised);
    }

    [Fact]
    public async Task A_profile_the_engine_refuses_goes_back_to_the_active_one()
    {
        _engine.Connect("Mining");
        _engine.SwitchError = "No such profile.";
        var page = Page();
        _prompts.ExpectMessages = true;

        await page.SelectCommand.ExecuteAsync(Row(page, "Pvp"));

        Assert.Equal("Mining", Session.ProfileName);
        Assert.Equal("Mining", page.SelectedProfile?.Name);
        Assert.Contains("No such profile.", Assert.Single(_prompts.Messages));
    }

    // ## The active profile's settings

    [Fact]
    public async Task The_details_edit_the_active_profile()
    {
        var page = Page("Mining");
        Assert.Equal([HotkeyCondition.EveActive, HotkeyCondition.EveRunning, HotkeyCondition.Always], HotkeyScopeViewModel.Options.Select(o => o.Value));

        page.HotkeyScope.HotkeysWhen = HotkeyCondition.Always;
        page.Clients.MinimizeInactive = true;

        Assert.Equal(HotkeyCondition.Always, Session.Profile.HotkeysWhen);
        Assert.True(Session.Profile.Clients.MinimizeInactive);
        Assert.True(Session.IsProfileDirty);
        Assert.False(Session.IsAppDirty);

        // Another profile: the details show its settings
        _store.SaveProfile("Pvp", new Profile { HotkeysWhen = HotkeyCondition.EveRunning, Thumbnails = { Opacity = 40 } });
        _prompts.UnsavedAnswer = UnsavedChangesChoice.DontSave;
        await page.SelectCommand.ExecuteAsync(Row(page, "Pvp"));
        Assert.Equal(HotkeyCondition.EveRunning, page.HotkeyScope.HotkeysWhen);
        Assert.False(page.Clients.MinimizeInactive);
    }

    [Fact]
    public void The_profile_hotkeys_are_the_profiles_and_the_load_hotkey_is_app_wide()
    {
        var page = Page("Mining");

        page.PausePreviewsHotkey.Hotkey = Hotkey.Parse("F5");
        page.Clients.ToggleMinimizeHotkey.Hotkey = Hotkey.Parse("F6");
        page.Clients.MinimizeAllHotkey.Hotkey = Hotkey.Parse("F7");

        Assert.Equal(["F5", "F6", "F7"], Session.Profile.Bindings.Select(b => b.Hotkey.ToString()));
        Assert.IsType<TogglePausePreviewsAction>(Session.Profile.Bindings[0].Action);
        Assert.IsType<ToggleMinimizeInactiveAction>(Session.Profile.Bindings[1].Action);
        Assert.IsType<MinimizeAllAction>(Session.Profile.Bindings[2].Action);
        Assert.False(Session.IsAppDirty);

        page.LoadHotkey.Hotkey = Hotkey.Parse("Ctrl + F1");

        var load = Assert.Single(Session.App.Bindings);
        Assert.Equal("Mining", Assert.IsType<SwitchProfileAction>(load.Action).Profile);
        Assert.True(Session.IsAppDirty);
        Assert.Equal(3, Session.Profile.Bindings.Count);

        // Cleared: the binding goes
        page.Clients.MinimizeAllHotkey.Hotkey = null;
        Assert.Equal(2, Session.Profile.Bindings.Count);
    }

    [Fact]
    public async Task The_load_hotkey_follows_the_active_profile_and_its_rename()
    {
        _store.SaveApp(new AppSettings
        {
            LastProfile = "Mining",
            Bindings =
            [
                new Binding { Hotkey = Hotkey.Parse("Ctrl + F1"), Action = new SwitchProfileAction { Profile = "Mining" } },
                new Binding { Hotkey = Hotkey.Parse("Ctrl + F2"), Action = new SwitchProfileAction { Profile = "Pvp" } },
            ],
        });
        var page = Page("Mining");
        Assert.Equal("Ctrl + F1", page.LoadHotkey.Hotkey?.ToString());

        await page.SelectCommand.ExecuteAsync(Row(page, "Pvp"));
        Assert.Equal("Ctrl + F2", page.LoadHotkey.Hotkey?.ToString());

        _prompts.Texts.Enqueue("Roaming");
        await page.RenameCommand.ExecuteAsync(null);

        Assert.Equal("Roaming", page.ActiveProfileName);
        Assert.Equal("Ctrl + F2", page.LoadHotkey.Hotkey?.ToString());
        Assert.Equal("Roaming", ((SwitchProfileAction)_store.LoadApp().Bindings[1].Action).Profile);
    }

    // ## The order

    [Fact]
    public void The_order_lists_the_named_profiles_first_and_the_rest_alphabetically()
    {
        Assert.Equal(
            ["Pvp", "Trade", "Alpha", "Mining"],
            ProfilesPageViewModel.Ordered(["Trade", "Mining", "Pvp", "Alpha"], ["pvp", "Gone", "Trade"]));
        Assert.Equal(["Alpha", "beta", "Gamma"], ProfilesPageViewModel.Ordered(["Gamma", "beta", "Alpha"], null));
    }

    [Fact]
    public async Task Moving_a_profile_writes_the_order_to_app_json_at_once()
    {
        var page = Page("Pvp");
        Assert.True(page.MoveUpCommand.CanExecute(null));
        Assert.True(page.MoveDownCommand.CanExecute(null));

        await page.MoveUpCommand.ExecuteAsync(null);

        Assert.Equal(["Pvp", "Mining", "Trade"], page.Profiles.Select(r => r.Name));
        Assert.Equal(["Pvp", "Mining", "Trade"], _store.LoadApp().ProfileOrder);
        Assert.Equal("Pvp", page.SelectedProfile?.Name);
        Assert.False(page.MoveUpCommand.CanExecute(null));
        Assert.False(Session.IsDirty);

        await page.MoveDownCommand.ExecuteAsync(null);
        await page.MoveDownCommand.ExecuteAsync(null);
        Assert.Equal(["Mining", "Trade", "Pvp"], _store.LoadApp().ProfileOrder);
        Assert.False(page.MoveDownCommand.CanExecute(null));
    }

    [Fact]
    public void The_saved_order_is_shown_and_profiles_not_in_it_come_last()
    {
        _store.SaveProfile("Alpha", new Profile());
        _store.SaveApp(new AppSettings { LastProfile = "Mining", ProfileOrder = ["Trade", "Gone", "Mining"] });

        var page = Page();

        Assert.Equal(["Trade", "Mining", "Alpha", "Pvp"], page.Profiles.Select(r => r.Name));
    }

    [Fact]
    public void Without_an_order_app_json_doesnt_get_one()
    {
        Assert.DoesNotContain("profileOrder", SettingsJson.Serialize(new AppSettings { LastProfile = "Mining" }));

        var app = new AppSettings { ProfileOrder = ["Pvp", "Mining"] };
        _store.SaveApp(app);
        Assert.Equal(["Pvp", "Mining"], _store.LoadApp().ProfileOrder);
    }

    // ## Add, duplicate and remove

    [Fact]
    public async Task Add_creates_a_profile_after_the_selected_one_and_makes_it_active()
    {
        var page = Page("Mining");
        _prompts.Texts.Enqueue("Hauling");

        await page.AddCommand.ExecuteAsync(null);

        Assert.Equal(SettingsJson.Serialize(new Profile()), SettingsJson.Serialize(_store.LoadProfile("Hauling")));
        Assert.Equal(["Mining", "Hauling", "Pvp", "Trade"], page.Profiles.Select(r => r.Name));
        Assert.Equal(["Mining", "Hauling", "Pvp", "Trade"], _store.LoadApp().ProfileOrder);
        Assert.Equal("Hauling", Session.ProfileName);
        Assert.Equal("Hauling", page.SelectedProfile?.Name);
        Assert.Equal("Hauling", _store.LoadApp().LastProfile);
    }

    [Fact]
    public async Task New_profile_names_are_trimmed_not_refused()
    {
        var page = Page("Mining");
        Assert.Null(page.ProblemWithNewName("  Hauling "));
        Assert.NotNull(page.ProblemWithNewName(" mining "));
        _prompts.Texts.Enqueue("  Hauling ");

        await page.AddCommand.ExecuteAsync(null);

        Assert.True(_store.ProfileExists("Hauling"));
        Assert.Equal("Hauling", Session.ProfileName);
    }

    [Fact]
    public async Task Dragging_a_profile_writes_the_new_order()
    {
        var page = Page("Mining");
        page.Profiles.Move(2, 0);
        page.Reorder.Reordered(page.Profiles[0], 2, 0);
        await Task.Delay(50);

        Assert.Equal(["Trade", "Mining", "Pvp"], _store.LoadApp().ProfileOrder);
        Assert.Equal(["Trade", "Mining", "Pvp"], page.Profiles.Select(r => r.Name));
    }

    [Fact]
    public async Task Add_switches_the_engine_to_the_new_profile()
    {
        _engine.Connect("Pvp");
        var page = Page();
        _prompts.Texts.Enqueue("Hauling");

        await page.AddCommand.ExecuteAsync(null);

        Assert.Equal(["Hauling"], _engine.Switches);
        Assert.Equal("Hauling", Session.ProfileName);
    }

    [Theory]
    [InlineData("mining", "already a profile called \"Mining\"")]
    [InlineData("Bad:Name", "can't contain")]
    [InlineData("", "empty")]
    public void Names_that_cant_be_used_are_refused(string name, string problem)
    {
        var page = Page("Mining");

        Assert.Contains(problem, page.ProblemWithNewName(name));
    }

    [Fact]
    public void Renaming_may_change_only_the_case()
    {
        var page = Page("Mining");

        Assert.Null(page.ProblemWithNewName("MINING", renaming: "Mining"));
        Assert.NotNull(page.ProblemWithNewName("Pvp", renaming: "Mining"));
    }

    [Fact]
    public async Task Duplicate_copies_the_saved_settings_after_it_and_stays_on_the_active_profile()
    {
        var page = Page("Pvp");
        Session.Profile.Thumbnails.Opacity = 99;
        Session.MarkChanged();
        _prompts.Texts.Enqueue(null); // accept the suggested name

        await page.DuplicateCommand.ExecuteAsync(null);

        Assert.Equal("Pvp (copy)", _prompts.LastInitialText);
        Assert.Equal(40, _store.LoadProfile("Pvp (copy)").Thumbnails.Opacity);
        Assert.Equal(["Mining", "Pvp", "Pvp (copy)", "Trade"], page.Profiles.Select(r => r.Name));
        Assert.Equal("Pvp", Session.ProfileName);
        Assert.True(Session.IsDirty);
    }

    [Fact]
    public async Task Remove_loads_the_next_profile_then_recycles_the_file()
    {
        var page = Page("Pvp");
        Session.Profile.Thumbnails.Opacity = 99;
        Session.MarkChanged();

        await page.RemoveCommand.ExecuteAsync(null);

        Assert.Equal("Move \"Pvp\" to the Recycle Bin?", _prompts.LastConfirm);
        Assert.Equal([_store.ProfileFile("Pvp")], _bin.Recycled);
        Assert.False(_store.ProfileExists("Pvp"));
        Assert.Equal(["Mining", "Trade"], page.Profiles.Select(r => r.Name));
        // Its unsaved changes went with it, without asking
        Assert.Equal("Trade", Session.ProfileName);
        Assert.Equal("Trade", page.SelectedProfile?.Name);
        Assert.Equal("Trade", _store.LoadApp().LastProfile);
        Assert.False(Session.IsDirty);
    }

    [Fact]
    public async Task Removing_the_last_in_the_list_loads_the_one_before_and_drops_it_from_the_order()
    {
        _engine.Connect("Trade");
        _store.SaveApp(new AppSettings { LastProfile = "Trade", ProfileOrder = ["Pvp", "Mining", "Trade"] });
        var page = Page();

        await page.RemoveCommand.ExecuteAsync(null);

        Assert.Equal(["Mining"], _engine.Switches);
        Assert.Equal("Mining", Session.ProfileName);
        Assert.Equal(["Pvp", "Mining"], _store.LoadApp().ProfileOrder);
        Assert.False(_store.ProfileExists("Trade"));
    }

    [Fact]
    public async Task Nothing_is_removed_when_the_question_is_declined_or_the_engine_refuses()
    {
        _engine.Connect("Mining");
        var page = Page();
        _prompts.ConfirmAnswer = false;

        await page.RemoveCommand.ExecuteAsync(null);
        Assert.True(_store.ProfileExists("Mining"));

        _prompts.ConfirmAnswer = true;
        _engine.SwitchError = "Busy.";
        _prompts.ExpectMessages = true;
        await page.RemoveCommand.ExecuteAsync(null);

        Assert.True(_store.ProfileExists("Mining"));
        Assert.Empty(_bin.Recycled);
        Assert.Equal("Mining", Session.ProfileName);
        Assert.Single(_prompts.Messages);
    }

    [Fact]
    public async Task Removing_the_only_profile_makes_a_generic_one_in_its_place()
    {
        _store.DeleteProfile("Mining");
        _store.DeleteProfile("Trade");
        var page = Page("Pvp");
        Assert.True(page.CanRemove);
        Assert.False(page.MoveUpCommand.CanExecute(null));
        Assert.False(page.MoveDownCommand.CanExecute(null));

        await page.RemoveCommand.ExecuteAsync(null);

        Assert.False(_store.ProfileExists("Pvp"));
        Assert.Equal(["Profile 1"], _store.ListProfiles());
        Assert.Equal("Profile 1", Session.ProfileName);
        Assert.Equal(["Profile 1"], page.Profiles.Select(r => r.Name));

        // Deleting that one too: another generic one takes its place
        await page.RemoveCommand.ExecuteAsync(null);
        Assert.Single(_store.ListProfiles());
        Assert.Equal(Session.ProfileName, _store.ListProfiles()[0]);
    }

    // ## Rename

    [Fact]
    public async Task Renaming_keeps_the_profile_active_with_its_unsaved_changes_and_its_place()
    {
        _store.SaveApp(new AppSettings { LastProfile = "Mining", ProfileOrder = ["Trade", "Pvp", "Mining"] });
        var page = Page("Pvp");
        Session.Profile.Thumbnails.Opacity = 77;
        Session.MarkChanged();
        _prompts.Texts.Enqueue("Small gang");

        await page.RenameCommand.ExecuteAsync(null);

        Assert.False(_store.ProfileExists("Pvp"));
        Assert.Equal(40, _store.LoadProfile("Small gang").Thumbnails.Opacity);
        Assert.Equal("Small gang", Session.ProfileName);
        Assert.Equal(77, Session.Profile.Thumbnails.Opacity);
        Assert.True(Session.IsDirty);
        Assert.Equal(["Trade", "Small gang", "Mining"], page.Profiles.Select(r => r.Name));
        Assert.Equal(["Trade", "Small gang", "Mining"], _store.LoadApp().ProfileOrder);
        Assert.Equal("Small gang", page.SelectedProfile?.Name);
    }

    [Fact]
    public async Task Renaming_the_engines_profile_switches_the_engine_to_the_new_name()
    {
        _engine.Connect("Mining");
        var page = Page();
        _prompts.Texts.Enqueue("Belt mining");

        await page.RenameCommand.ExecuteAsync(null);

        Assert.Equal(["Belt mining"], _engine.Switches);
        // Same profile, new name: the game windows aren't moved
        Assert.Equal([false], _engine.SwitchRestores);
        Assert.True(_store.ProfileExists("Belt mining"));
        Assert.Equal("Belt mining", Session.ProfileName);
        Assert.True(Row(page, "Belt mining").IsActive);
    }

    [Fact]
    public async Task Renaming_the_start_up_profile_without_the_engine_updates_app_json()
    {
        var page = Page();
        _prompts.Texts.Enqueue("Belt mining");

        await page.RenameCommand.ExecuteAsync(null);

        Assert.Equal("Belt mining", _store.LoadApp().LastProfile);
        Assert.Null(_store.LoadApp().ProfileOrder);
        Assert.False(Session.IsDirty);
        Assert.Empty(_engine.Switches);
    }

    [Fact]
    public async Task Renaming_points_switch_profile_hotkeys_at_the_new_name()
    {
        _store.SaveApp(new AppSettings
        {
            LastProfile = "Mining",
            Bindings = [new Binding { Hotkey = Hotkey.Parse("Ctrl + F9"), Action = new SwitchProfileAction { Profile = "pvp" } }],
        });
        var page = Page("Pvp");
        _prompts.Texts.Enqueue("Roam");

        await page.RenameCommand.ExecuteAsync(null);

        Assert.Equal("Roam", ((SwitchProfileAction)_store.LoadProfile("Trade").Bindings[0].Action).Profile);
        Assert.Equal("Roam", ((SwitchProfileAction)_store.LoadApp().Bindings[0].Action).Profile);
        Assert.False(Session.IsDirty);
    }

    [Fact]
    public async Task With_unsaved_changes_renaming_writes_only_the_new_name_and_keeps_them()
    {
        var page = Page();
        Session.Profile.Thumbnails.Opacity = 12;
        Session.App.Bindings.Add(new Binding { Hotkey = Hotkey.Parse("F12"), Action = new MinimizeAllAction() });
        Session.MarkChanged();
        _prompts.Texts.Enqueue("Belt mining");

        await page.RenameCommand.ExecuteAsync(null);

        var app = _store.LoadApp();
        Assert.Equal("Belt mining", app.LastProfile);
        Assert.Empty(app.Bindings);
        Assert.NotEqual(12, _store.LoadProfile("Belt mining").Thumbnails.Opacity);
        Assert.Equal("Belt mining", Session.App.LastProfile);
        Assert.Single(Session.App.Bindings);
        Assert.Equal(12, Session.Profile.Thumbnails.Opacity);
        Assert.True(Session.IsAppDirty);
        Assert.True(Session.IsProfileDirty);
    }

    [Fact]
    public async Task Renaming_updates_the_profiles_own_hotkeys_in_its_file_and_keeps_its_unsaved_changes()
    {
        _store.SaveProfile("Pvp", new Profile
        {
            Thumbnails = { Opacity = 40 },
            Bindings = [new Binding { Hotkey = Hotkey.Parse("F8"), Action = new SwitchProfileAction { Profile = "Pvp" } }],
        });
        var page = Page("Pvp");
        Session.Profile.Thumbnails.Opacity = 25;
        Session.MarkChanged();
        _prompts.Texts.Enqueue("Roam");

        await page.RenameCommand.ExecuteAsync(null);

        var file = _store.LoadProfile("Roam");
        Assert.Equal("Roam", ((SwitchProfileAction)file.Bindings[0].Action).Profile);
        Assert.Equal(40, file.Thumbnails.Opacity);
        Assert.Equal("Roam", ((SwitchProfileAction)Session.Profile.Bindings[0].Action).Profile);
        Assert.Equal(25, Session.Profile.Thumbnails.Opacity);
        Assert.True(Session.IsProfileDirty);
        Assert.False(Session.IsAppDirty);

        // Saving the unsaved changes later doesn't put the old name back
        Assert.True(await Session.SaveAsync());
        Assert.Equal("Roam", ((SwitchProfileAction)_store.LoadProfile("Roam").Bindings[0].Action).Profile);
    }

    // ## Import

    private string WriteAhkFolder()
    {
        var folder = Path.Combine(_root, "ahk");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Mining.json"), """
            {
                "Thumbnail Settings": { "ThumbnailOpacity": 55 },
                "Hotkeys": [ { "Vela Anstar": "^1" } ],
                "Hotkey Groups": { "Miners": { "Characters": ["Vela Anstar", "Jessa Quill"], "ForwardsHotkey": "F21", "BackwardsHotkey": "Joy2" } }
            }
            """);
        File.WriteAllText(Path.Combine(folder, "Exploration.json"), """{ "Thumbnail Settings": { "ThumbnailOpacity": 70 } }""");
        File.WriteAllText(Path.Combine(folder, "Broken.json"), "{");
        File.WriteAllText(Path.Combine(folder, AhkImporter.AppFileName), """
            { "global_Settings": { "Suspend_Hotkeys_Hotkey": "^!s", "LastUsedProfile": "Mining" } }
            """);
        return folder;
    }

    /// <summary>The three old profile files, as picked in the dialog (the app-wide file is found beside them).</summary>
    private string[] PickAhkFiles()
    {
        var folder = WriteAhkFolder();
        return new[] { "Mining.json", "Exploration.json", "Broken.json" }.Select(f => Path.Combine(folder, f)).ToArray();
    }

    private static ImportRow ImportRowFor(ProfilesPageViewModel page, string name) => page.Import.Rows.Single(r => r.Name == name);

    [Fact]
    public async Task Import_shows_the_picked_profiles_as_new_or_existing_in_a_dialog()
    {
        var page = Page("Pvp");
        _dialogs.ImportFiles = PickAhkFiles();
        Assert.False(page.Import.IsOpen);
        _dialogs.WhileImportShown = import =>
        {
            Assert.Same(page.Import, import);
            Assert.True(import.IsOpen);
            Assert.Equal(["Broken", "Exploration", "Mining"], import.Rows.Select(r => r.Name));
            Assert.Equal("Older format", ImportRowFor(page, "Mining").FormatText);
            Assert.Null(ImportRowFor(page, "Broken").FormatText);
            Assert.False(ImportRowFor(page, "Broken").CanImport);
            Assert.False(ImportRowFor(page, "Broken").IsSelected);
            Assert.StartsWith("Can't be read", ImportRowFor(page, "Broken").Status);
            Assert.Equal("New", ImportRowFor(page, "Exploration").Status);
            Assert.Equal("Already exists", ImportRowFor(page, "Mining").Status);
            Assert.True(import.HasExisting);
            Assert.Equal("Ctrl + Alt + S (suspend hotkeys)", import.AppHotkeysText);
        };

        await page.Import.OpenCommand.ExecuteAsync(null);

        Assert.Equal(1, _dialogs.ImportsShown);
        Assert.Equal(ImportViewModel.StartFolder, _dialogs.LastStartFolder);
        // Closing the dialog ends the import
        Assert.False(page.Import.IsOpen);
        Assert.Empty(page.Import.Rows);
    }

    [Fact]
    public async Task Import_skips_existing_profiles_by_default_and_adds_the_app_wide_hotkeys()
    {
        _store.SaveApp(new AppSettings
        {
            LastProfile = "Mining",
            Bindings = [new Binding { Hotkey = Hotkey.Parse("F12"), Action = new MinimizeAllAction() }],
        });
        var page = Page("Pvp");
        Assert.True(page.Import.Read(PickAhkFiles()));

        await page.Import.ImportAsync();

        Assert.Equal(70, _store.LoadProfile("Exploration").Thumbnails.Opacity);
        Assert.Null(_store.LoadProfile("Mining").Character("Vela Anstar"));
        Assert.True(page.Import.IsDone);
        Assert.Contains(page.Import.Results, r => r.Title.StartsWith("Mining: skipped"));
        var bindings = _store.LoadApp().Bindings;
        Assert.Equal(["F12", "Ctrl + Alt + S"], bindings.Select(b => b.Hotkey.ToString()));
        Assert.False(Session.IsDirty);
        Assert.Contains("Exploration", Session.ProfileNames);
        // New profiles go at the end of the list
        Assert.Equal(["Mining", "Pvp", "Trade", "Exploration"], page.Profiles.Select(r => r.Name));
        Assert.Equal(["Mining", "Pvp", "Trade", "Exploration"], _store.LoadApp().ProfileOrder);
    }

    [Fact]
    public async Task Import_can_replace_an_existing_profile_after_recycling_it()
    {
        _engine.Connect("Mining");
        var page = Page("Mining");
        Assert.True(page.Import.Read(PickAhkFiles()));
        page.Import.ExistingChoice = ExistingProfileChoice.Replace;
        page.Import.IncludeAppHotkeys = false;
        ImportRowFor(page, "Exploration").IsSelected = false;

        await page.Import.ImportAsync();

        Assert.Equal([_store.ProfileFile("Mining")], _bin.Recycled);
        var mining = _store.LoadProfile("Mining");
        Assert.Equal(55, mining.Thumbnails.Opacity);
        Assert.Equal(["Ctrl + 1", "F21"], mining.Bindings.Select(b => b.Hotkey.ToString()).Order());
        Assert.False(_store.ProfileExists("Exploration"));
        // The edited profile is read again, and the engine, which uses it, reloads
        Assert.Equal(55, Session.Profile.Thumbnails.Opacity);
        Assert.True(_engine.Reloads > 0);
        Assert.Empty(_store.LoadApp().Bindings);
        var result = Assert.Single(page.Import.Results);
        Assert.Contains(result.Notes, n => n.Contains("\"Joy2\""));
    }

    [Fact]
    public async Task Import_can_bring_an_existing_profile_in_under_a_new_name()
    {
        var page = Page("Pvp");
        Assert.True(page.Import.Read(PickAhkFiles()));
        page.Import.ExistingChoice = ExistingProfileChoice.ImportAsNew;

        await page.Import.ImportAsync();

        Assert.Equal(55, _store.LoadProfile("Mining (imported)").Thumbnails.Opacity);
        Assert.Empty(_store.LoadProfile("Mining").Characters);
        Assert.Empty(_bin.Recycled);
    }

    [Fact]
    public async Task Old_app_wide_hotkeys_already_bound_are_left_out_and_unsaved_changes_are_kept()
    {
        _store.SaveApp(new AppSettings
        {
            LastProfile = "Mining",
            Bindings = [new Binding { Hotkey = Hotkey.Parse("Alt + Ctrl + S"), Action = new MinimizeAllAction() }],
        });
        var page = Page("Pvp");
        Assert.True(page.Import.Read(PickAhkFiles()));
        foreach (var row in page.Import.Rows)
            row.IsSelected = false;

        await page.Import.ImportAsync();

        var app = Assert.Single(page.Import.Results);
        Assert.Contains(app.Notes, n => n.Contains("already an app-wide hotkey"));
        Assert.Single(_store.LoadApp().Bindings);

        // With unsaved changes, the hotkeys are still written at once, and the unsaved changes stay unsaved
        _store.SaveApp(new AppSettings { LastProfile = "Mining" });
        var second = Page("Pvp");
        Session.Profile.Thumbnails.Opacity = 3;
        Session.App.Bindings.Add(new Binding { Hotkey = Hotkey.Parse("F12"), Action = new MinimizeAllAction() });
        Session.MarkChanged();
        Assert.True(second.Import.Read(PickAhkFiles()));
        foreach (var row in second.Import.Rows)
            row.IsSelected = false;
        await second.Import.ImportAsync();

        Assert.Equal(["Ctrl + Alt + S"], _store.LoadApp().Bindings.Select(b => b.Hotkey.ToString()));
        Assert.Equal(["F12", "Ctrl + Alt + S"], Session.App.Bindings.Select(b => b.Hotkey.ToString()));
        Assert.Equal(40, _store.LoadProfile("Pvp").Thumbnails.Opacity);
        Assert.Equal(3, Session.Profile.Thumbnails.Opacity);
        Assert.True(Session.IsProfileDirty);
        Assert.True(Session.IsAppDirty);
        Assert.DoesNotContain("Save to keep them", second.Import.Results[0].Title);
    }

    [Fact]
    public async Task Import_takes_current_format_files_too_and_closes_when_done()
    {
        var exported = Path.Combine(_root, "exported");
        var other = new SettingsStore(exported);
        other.SaveProfile("Hauling", new Profile { Thumbnails = { Opacity = 33 } });
        var page = Page("Mining");

        Assert.True(page.Import.Read([other.ProfileFile("Hauling")]));
        var row = ImportRowFor(page, "Hauling");
        Assert.Equal("Current", row.FormatText);
        Assert.Equal("New", row.Status);
        Assert.Null(page.Import.AppHotkeysText);
        await page.Import.ImportAsync();

        Assert.Equal(33, _store.LoadProfile("Hauling").Thumbnails.Opacity);
        Assert.Contains("Hauling", Session.ProfileNames);
        Assert.True(page.Import.IsDone);
        page.Import.CloseCommand.Execute(null);
        Assert.False(page.Import.IsOpen);
        Assert.Empty(page.Import.Rows);
    }

    [Fact]
    public async Task Import_says_so_when_the_files_have_no_profiles_and_stays_closed()
    {
        var page = Page("Mining");
        var empty = Path.Combine(_root, AhkImporter.AppFileName);
        File.WriteAllText(empty, """{ "global_Settings": {} }""");
        _dialogs.ImportFiles = [empty];
        _prompts.ExpectMessages = true;

        await page.Import.OpenCommand.ExecuteAsync(null);

        Assert.False(page.Import.IsOpen);
        Assert.Equal(0, _dialogs.ImportsShown);
        Assert.Single(_prompts.Messages);
    }

    [Fact]
    public async Task Cancelling_the_file_dialog_does_nothing()
    {
        var page = Page("Mining");

        await page.Import.OpenCommand.ExecuteAsync(null);

        Assert.False(page.Import.IsOpen);
        Assert.Equal(0, _dialogs.ImportsShown);
    }

    // ## Export

    [Fact]
    public async Task Export_copies_the_saved_profile_file()
    {
        var page = Page("Pvp");
        Session.Profile.Thumbnails.Opacity = 99;
        Session.MarkChanged();
        var target = Path.Combine(_root, "out", "Pvp backup.json");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        _dialogs.ExportFile = target;

        await page.ExportCommand.ExecuteAsync(null);

        Assert.Equal("Pvp.json", _dialogs.LastExportName);
        Assert.Equal(File.ReadAllText(_store.ProfileFile("Pvp")), File.ReadAllText(target));
        // The saved version: unsaved changes aren't in it, and stay unsaved
        Assert.Equal(40, SettingsJson.DeserializeProfile(File.ReadAllText(target)).Thumbnails.Opacity);
        Assert.True(Session.IsDirty);
    }

    [Fact]
    public async Task Export_of_the_active_profile_without_a_file_writes_its_settings()
    {
        var page = Page("Fresh");
        Assert.Equal("Fresh", Session.ProfileName);
        var target = Path.Combine(_root, "Fresh.json");
        _dialogs.ExportFile = target;

        await page.ExportCommand.ExecuteAsync(null);

        Assert.Equal(SettingsJson.Serialize(Session.Profile), SettingsJson.Serialize(SettingsJson.DeserializeProfile(File.ReadAllText(target))));
    }

    [Fact]
    public async Task An_export_that_cant_be_written_shows_the_error()
    {
        var page = Page("Trade");
        _dialogs.ExportFile = Path.Combine(_root, "no such folder", "Trade.json");
        _prompts.ExpectMessages = true;

        await page.ExportCommand.ExecuteAsync(null);

        Assert.Contains("couldn't be exported", Assert.Single(_prompts.Messages));
    }

    [Fact]
    public async Task Cancelling_the_export_dialog_writes_nothing()
    {
        var page = Page("Trade");

        await page.ExportCommand.ExecuteAsync(null);

        Assert.Equal("Trade.json", _dialogs.LastExportName);
        Assert.False(Directory.EnumerateFiles(_root, "*.json", SearchOption.TopDirectoryOnly).Any());
    }

    // ## About

    [Fact]
    public void About_shows_the_engine_and_opens_links()
    {
        var page = Page("Mining");
        var opened = new List<string>();
        var context = new PageContext(Session, _engine, _prompts, _store, new AppOptions(_store.Root, null), _ => { });
        var about = new AboutPageViewModel(context, opened.Add);

        Assert.StartsWith("Not running", about.EngineStatus);
        _engine.Connect("Pvp");
        Assert.Contains("1.2.3", about.EngineStatus);
        Assert.Contains("Pvp", about.EngineStatus);

        about.OpenLinkCommand.Execute(AboutPageViewModel.ProjectUrl);
        Assert.Equal([AboutPageViewModel.ProjectUrl], opened);
        Assert.Contains("Kaltekar", AboutPageViewModel.Copyright);
        Assert.False(string.IsNullOrEmpty(AboutPageViewModel.Version));
        Assert.NotNull(page);
    }

    // ## Fakes

    private sealed class Bin : IRecycleBin
    {
        public List<string> Recycled { get; } = [];

        public void Recycle(string path)
        {
            Recycled.Add(path);
            File.Delete(path);
        }
    }

    private sealed class Dialogs : IProfileDialogs
    {
        /// <summary>Runs while the import dialog is "shown".</summary>
        public Action<ImportViewModel>? WhileImportShown { get; set; }
        public int ImportsShown { get; private set; }

        /// <summary>What the import dialog returns; null is Cancel.</summary>
        public IReadOnlyList<string>? ImportFiles { get; set; }
        public string? LastStartFolder { get; private set; }
        /// <summary>What the export dialog returns; null is Cancel.</summary>
        public string? ExportFile { get; set; }
        public string? LastExportName { get; private set; }

        public IReadOnlyList<string>? PickFilesToImport(string initialFolder)
        {
            LastStartFolder = initialFolder;
            return ImportFiles;
        }

        public string? PickExportFile(string fileName)
        {
            LastExportName = fileName;
            return ExportFile;
        }

        public void ShowImport(ImportViewModel import)
        {
            ImportsShown++;
            WhileImportShown?.Invoke(import);
        }
    }

    private sealed class Engine : ObservableObject, IEngineConnection
    {
        private bool _isConnected;
        private string? _currentProfile;

        public bool IsConnected { get => _isConnected; private set => SetProperty(ref _isConnected, value); }
        public string EngineVersion => IsConnected ? "1.2.3" : "";
        public string? CurrentProfile { get => _currentProfile; private set => SetProperty(ref _currentProfile, value); }
        public IReadOnlyList<string> Profiles => [];
        public IReadOnlyList<string> OnlineCharacters => [];
        public bool Suspended => false;
        public bool PreviewsPaused => false;
        public string StatusText => "";

        public List<string> Switches { get; } = [];
        public List<bool> SwitchRestores { get; } = [];
        public string? SwitchError { get; set; }
        public int Reloads { get; private set; }

        public event EventHandler<string?>? SettingsChanged;
        public event EventHandler<LayoutTarget>? LayoutChanged;
        public event EventHandler? Exiting { add { } remove { } }

        public void Connect(string profile)
        {
            IsConnected = true;
            CurrentProfile = profile;
            OnPropertyChanged(nameof(EngineVersion));
        }

        public void Disconnect()
        {
            IsConnected = false;
            CurrentProfile = null;
        }

        public void SetCurrent(string profile) => CurrentProfile = profile;

        public Task RefreshAsync() => Task.CompletedTask;

        public Task<string?> SwitchProfileAsync(string profile, bool restoreClients = true)
        {
            if (SwitchError is not null)
                return Task.FromResult<string?>(SwitchError);
            Switches.Add(profile);
            SwitchRestores.Add(restoreClients);
            CurrentProfile = profile;
            return Task.FromResult<string?>(null);
        }

        public Task<string?> ReloadAsync()
        {
            Reloads++;
            return Task.FromResult<string?>(null);
        }

        public Task<LayoutResult> LayoutAsync(LayoutTarget target, LayoutOperation operation) => Task.FromResult(new LayoutResult(null, false));

        public Task<RecordResult> RecordHotkeyAsync(TimeSpan timeout, PixelRect? stopArea = null) => Task.FromResult(new RecordResult(null, null));

        public Task CancelRecordAsync() => Task.CompletedTask;

        public Task<string?> RunActionAsync(BindingAction action) => Task.FromResult<string?>(null);

        // Silences "never used" for the events the page doesn't raise in these tests
        public void Raise()
        {
            SettingsChanged?.Invoke(this, null);
            LayoutChanged?.Invoke(this, LayoutTarget.Thumbnails);
        }
    }

    private sealed class Prompts : IPromptService
    {
        /// <summary>Answers for AskTextAsync in order; null accepts the suggested text. Empty queue cancels.</summary>
        public Queue<string?> Texts { get; } = new();
        public string? LastInitialText { get; private set; }
        public bool ConfirmAnswer { get; set; } = true;
        public string? LastConfirm { get; private set; }
        public UnsavedChangesChoice UnsavedAnswer { get; set; } = UnsavedChangesChoice.DontSave;
        /// <summary>Messages are expected and kept in <see cref="Messages"/>; otherwise one fails the test.</summary>
        public bool ExpectMessages { get; set; }
        public List<string> Messages { get; } = [];

        public Task<UnsavedChangesChoice> AskUnsavedChangesAsync(string message) => Task.FromResult(UnsavedAnswer);

        public Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK", bool destructive = false, string cancelText = "Cancel")
        {
            LastConfirm = message;
            return Task.FromResult(ConfirmAnswer);
        }

        public Task ShowMessageAsync(string title, string message, bool error = false)
        {
            if (!ExpectMessages)
                throw new InvalidOperationException($"Unexpected message: {title}: {message}");
            Messages.Add(message);
            return Task.CompletedTask;
        }

        public Task<string?> AskTextAsync(string title, string message, string initialText = "", Func<string, string?>? validate = null, string confirmText = "OK", IReadOnlyList<string>? suggestions = null)
        {
            LastInitialText = initialText;
            if (Texts.Count == 0)
                return Task.FromResult<string?>(null);
            var text = Texts.Dequeue() ?? initialText;
            // The dialog keeps OK disabled while there's a problem
            Assert.Null(validate?.Invoke(text));
            return Task.FromResult<string?>(text);
        }
    }
}
