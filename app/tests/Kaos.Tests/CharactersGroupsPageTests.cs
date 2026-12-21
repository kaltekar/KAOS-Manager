using CommunityToolkit.Mvvm.ComponentModel;
using Kaos.Core.Hotkeys;
using Kaos.Core.Protocol;
using Kaos.Core.Settings;
using Kaos.Settings;
using Kaos.Settings.Pages.Characters;
using Kaos.Settings.Pages.Groups;
using Kaos.Settings.Services;
using Kaos.Settings.Shell;

namespace Kaos.Tests;

/// <summary>View models of the Characters and Groups pages, on a real session over a temporary settings folder.</summary>
public sealed class CharactersGroupsPageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "KaosTests-" + Guid.NewGuid().ToString("N"));
    private readonly SettingsStore _store;
    private readonly Engine _engine = new();
    private readonly Prompts _prompts = new();
    private readonly List<string> _navigated = [];
    private readonly Kaos.Settings.Editing.EditingSession _session;
    private readonly PageContext _context;

    public CharactersGroupsPageTests()
    {
        _store = new SettingsStore(_root);
        _store.SaveProfile("Mining", new Profile
        {
            Characters =
            {
                // Added on the Characters page, with positions saved since
                ["Alt One"] = new CharacterSettings { Listed = true, Thumbnail = new PixelPoint(10, 20), ThumbnailSize = new PixelSize(200, 100), Window = new WindowPlacement(1, 2, 1280, 720, Maximized: true) },
                // From a file written before "listed": listed for its own setting
                ["Pilot Zed"] = new CharacterSettings { NeverMinimize = true },
                // Only a position the engine saved: not listed
                ["Layout Only"] = new CharacterSettings { Thumbnail = new PixelPoint(400, 20) },
            },
            Groups =
            [
                new CharacterGroup { Name = "Miners", Characters = ["alt one", "Alt Two"] },
                new CharacterGroup { Name = "Scouts", Characters = ["Scout Three"] },
            ],
            Bindings =
            [
                new Binding { Hotkey = Hotkey.Parse("F21"), Action = new CycleGroupAction { Group = "Miners" } },
                new Binding { Hotkey = Hotkey.Parse("F22"), Action = new CycleGroupAction { Group = "miners", Direction = CycleDirection.Back } },
                new Binding { Hotkey = Hotkey.Parse("F23"), Action = new CycleGroupAction { Group = "Scouts" } },
            ],
        });
        _store.SaveProfile("Pvp", new Profile());
        _store.SaveApp(new AppSettings { LastProfile = "Mining" });
        _session = new Kaos.Settings.Editing.EditingSession(_store, _engine, _prompts, "Mining");
        _context = new PageContext(_session, _engine, _prompts, _store, new AppOptions(_root, null), _navigated.Add);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private CharactersPageViewModel NewCharacters() => new(_context);

    private GroupsPageViewModel NewGroups() => new(_context);

    private static CharacterRow Row(CharactersPageViewModel vm, string name) => vm.Characters.Single(r => r.Name == name);

    private static string[] Names(CharactersPageViewModel vm) => vm.Characters.Select(r => r.Name).ToArray();

    /// <summary>Changes the saved profile file and opens it again, as if it had been written that way.</summary>
    private void ChangeOnDisk(Action<Profile> change)
    {
        var profile = _store.LoadProfile("Mining");
        change(profile);
        _store.SaveProfile("Mining", profile);
        _session.Load("Mining");
    }

    // ## Characters: the list

    [Fact]
    public void The_list_holds_the_profiles_characters_and_marks_the_online_ones()
    {
        _engine.SetOnline("ALT TWO", "Fresh Face", "Pilot Zed");
        var vm = NewCharacters();

        // Only characters added to the list (or, in older files, with settings of their own). Group members,
        // positions the engine saved and online characters aren't listed until they're added.
        Assert.Equal(["Alt One", "Pilot Zed"], Names(vm));
        Assert.True(Row(vm, "Pilot Zed").IsOnline);
        Assert.False(Row(vm, "Alt One").IsOnline);
    }

    [Fact]
    public void Characters_logging_in_and_out_change_the_online_marker_only()
    {
        var vm = NewCharacters();

        _engine.SetOnline("Newcomer", "Alt One");
        Assert.DoesNotContain("Newcomer", Names(vm));
        Assert.True(Row(vm, "Alt One").IsOnline);

        _engine.SetOnline();
        Assert.False(Row(vm, "Alt One").IsOnline);
        Assert.Contains("Alt One", Names(vm));
    }

    // ## Characters: editing

    [Fact]
    public void Selecting_a_character_changes_nothing()
    {
        var vm = NewCharacters();

        vm.SelectedCharacter = Row(vm, "Pilot Zed");
        vm.SelectedCharacter = Row(vm, "Alt One");

        Assert.False(_session.IsDirty);
        Assert.False(_session.Profile.Characters["Pilot Zed"].Listed);
    }

    [Fact]
    public void Changing_a_setting_of_a_character_with_only_a_hotkey_makes_an_entry()
    {
        ChangeOnDisk(p => p.Bindings.Add(new Binding { Hotkey = Hotkey.Parse("Alt + 9"), Action = new ActivateCharacterAction { Character = "Hotkey Only" } }));
        var vm = NewCharacters();
        vm.SelectedCharacter = Row(vm, "Hotkey Only");

        vm.NeverMinimize = true;
        Assert.True(_session.Profile.Characters["Hotkey Only"].NeverMinimize);
        Assert.True(_session.IsDirty);

        // The entry stays when the setting goes back
        vm.NeverMinimize = false;
        Assert.True(_session.Profile.Characters.ContainsKey("Hotkey Only"));
        vm.OnNavigatedTo();
        Assert.Contains("Hotkey Only", Names(vm));
    }

    [Fact]
    public void Clearing_the_last_own_setting_of_an_older_entry_with_positions_keeps_it_listed()
    {
        ChangeOnDisk(p => p.Characters["Pilot Zed"].Thumbnail = new PixelPoint(5, 6));
        var vm = NewCharacters();
        vm.SelectedCharacter = Row(vm, "Pilot Zed");

        vm.NeverMinimize = false;

        // Positions alone wouldn't list it, so the entry is marked listed
        Assert.True(_session.Profile.Characters["Pilot Zed"].Listed);
        vm.OnNavigatedTo();
        Assert.Contains("Pilot Zed", Names(vm));
        Assert.Equal("Pilot Zed", vm.SelectedName);
    }

    [Fact]
    public void Clearing_the_last_own_setting_of_an_older_entry_without_positions_needs_no_mark()
    {
        var vm = NewCharacters();
        vm.SelectedCharacter = Row(vm, "Pilot Zed");

        vm.NeverMinimize = false;

        // An empty entry ({}) is listed, as only adding made one
        Assert.False(_session.Profile.Characters["Pilot Zed"].Listed);
        vm.OnNavigatedTo();
        Assert.Contains("Pilot Zed", Names(vm));
    }

    [Fact]
    public void Colors_are_kept_apart_and_an_all_default_set_is_dropped()
    {
        var vm = NewCharacters();
        vm.SelectedCharacter = Row(vm, "Pilot Zed");

        vm.ActiveBorderColor = RgbColor.Parse("#00FFFF");
        vm.InactiveBorderColor = RgbColor.Parse("#808080");
        Assert.Null(vm.LabelColor);
        Assert.Equal(RgbColor.Parse("#00FFFF"), vm.ActiveBorderColor);

        vm.ActiveBorderColor = null;
        Assert.Equal(RgbColor.Parse("#808080"), _session.Profile.Characters["Pilot Zed"].Colors!.InactiveBorder);
        vm.InactiveBorderColor = null;
        Assert.Null(_session.Profile.Characters["Pilot Zed"].Colors);
        Assert.False(_session.IsDirty);
    }

    [Fact]
    public void Editing_an_existing_entry_leaves_the_others_alone_and_tracks_dirty()
    {
        var vm = NewCharacters();
        vm.SelectedCharacter = Row(vm, "Pilot Zed");
        Assert.True(vm.NeverMinimize);

        vm.NeverMinimize = false;
        Assert.False(_session.Profile.Characters["Pilot Zed"].NeverMinimize);
        Assert.True(_session.IsDirty);
        Assert.True(_session.Profile.Characters.ContainsKey("Alt One"));

        vm.NeverMinimize = true;
        Assert.False(_session.IsDirty);
    }

    [Fact]
    public void Disable_thumbnail_sets_hidden()
    {
        var vm = NewCharacters();
        vm.SelectedCharacter = Row(vm, "Pilot Zed");

        vm.Hidden = true;

        Assert.True(_session.Profile.Characters["Pilot Zed"].Hidden);
    }

    [Fact]
    public void Default_colors_follow_the_thumbnail_settings()
    {
        var vm = NewCharacters();
        Assert.Equal(_session.Profile.Thumbnails.Label.Color, vm.DefaultLabelColor);
        Assert.Equal(_session.Profile.Thumbnails.ActiveBorder.Color, vm.DefaultActiveBorderColor);
        Assert.Equal(_session.Profile.Thumbnails.InactiveBorder.Color, vm.DefaultInactiveBorderColor);
    }

    // ## Characters: positions

    [Fact]
    public void Saved_positions_are_shown_and_can_be_forgotten()
    {
        var vm = NewCharacters();
        vm.SelectedCharacter = Row(vm, "Alt One");
        Assert.Equal((10, 20, 200, 100), (vm.ThumbnailX, vm.ThumbnailY, vm.ThumbnailWidth, vm.ThumbnailHeight));
        Assert.Equal((1, 2, 1280, 720, true), (vm.WindowX, vm.WindowY, vm.WindowWidth, vm.WindowHeight, vm.WindowMaximized));
        Assert.True(vm.HasThumbnailPosition);
        Assert.True(vm.ForgetThumbnailCommand.CanExecute(null));

        vm.ForgetThumbnailCommand.Execute(null);
        Assert.False(vm.HasThumbnailPosition);
        Assert.False(vm.ForgetThumbnailCommand.CanExecute(null));
        Assert.Null(_session.Profile.Characters["Alt One"].Thumbnail);
        // Forget clears the own size too
        Assert.Null(_session.Profile.Characters["Alt One"].ThumbnailSize);
        Assert.False(vm.OwnThumbnailSize);
        Assert.NotNull(_session.Profile.Characters["Alt One"].Window);
        Assert.True(_session.IsDirty);
        // Without a saved one, the new-thumbnail place and the shared size are shown
        var home = _session.Profile.Thumbnails.NewThumbnail;
        var size = _session.Profile.Thumbnails.Size;
        Assert.Equal((home.X, home.Y, size.W, size.H), (vm.ThumbnailX, vm.ThumbnailY, vm.ThumbnailWidth, vm.ThumbnailHeight));

        vm.ForgetWindowCommand.Execute(null);
        Assert.Null(_session.Profile.Characters["Alt One"].Window);
        Assert.Equal(CharactersPageViewModel.DefaultWindow.W, vm.WindowWidth);
        Assert.Contains("Alt One", Names(vm));
    }

    [Fact]
    public void Positions_can_be_typed_and_a_new_one_starts_from_what_is_shown()
    {
        var vm = NewCharacters();
        vm.SelectedCharacter = Row(vm, "Pilot Zed");
        Assert.False(vm.HasThumbnailPosition);

        vm.ThumbnailX = 300;
        var home = _session.Profile.Thumbnails.NewThumbnail;
        Assert.Equal(home with { X = 300 }, _session.Profile.Characters["Pilot Zed"].Thumbnail);
        Assert.True(vm.HasThumbnailPosition);

        // The size shown is the shared one; typing one gives the character its own
        var shared = _session.Profile.Thumbnails.Size;
        Assert.Null(_session.Profile.Characters["Pilot Zed"].ThumbnailSize);
        Assert.Equal(shared.W, vm.ThumbnailWidth);
        Assert.False(vm.OwnThumbnailSize);

        vm.ThumbnailWidth = 320;
        Assert.True(vm.OwnThumbnailSize);
        Assert.Equal(new PixelSize(320, shared.H), _session.Profile.Characters["Pilot Zed"].ThumbnailSize);
        vm.ThumbnailHeight = 0; // never below 1
        Assert.Equal(new PixelSize(320, 1), _session.Profile.Characters["Pilot Zed"].ThumbnailSize);
        Assert.Equal(home with { X = 300 }, _session.Profile.Characters["Pilot Zed"].Thumbnail);
        Assert.Empty(_session.Profile.Validate());

        // Typing the shared size back: it follows the shared size again
        vm.ThumbnailWidth = shared.W;
        vm.ThumbnailHeight = shared.H;
        Assert.False(vm.OwnThumbnailSize);
        Assert.Null(_session.Profile.Characters["Pilot Zed"].ThumbnailSize);
        Assert.Equal(_session.Profile.Thumbnails.Size.H, vm.ThumbnailHeight);

        vm.WindowY = -8;
        vm.WindowMaximized = true;
        Assert.Equal(CharactersPageViewModel.DefaultWindow with { Y = -8, Maximized = true }, _session.Profile.Characters["Pilot Zed"].Window);

        vm.SelectedCharacter = Row(vm, "Alt One");
        vm.WindowWidth = 1920;
        Assert.Equal(new WindowPlacement(1, 2, 1920, 720, true), _session.Profile.Characters["Alt One"].Window);
        Assert.Empty(_session.Profile.Validate());
    }

    [Fact]
    public void Positions_the_engine_saves_show_up_without_losing_unsaved_changes()
    {
        var vm = NewCharacters();
        vm.SelectedCharacter = Row(vm, "Pilot Zed");
        vm.Hidden = true;
        Assert.False(vm.HasThumbnailPosition);

        // The engine saves a layout: Pilot Zed gets a thumbnail position and a new character appears
        var onDisk = _store.LoadProfile("Mining");
        onDisk.Characters["Pilot Zed"].Thumbnail = new PixelPoint(5, 6);
        onDisk.Characters["Pilot Zed"].ThumbnailSize = new PixelSize(160, 90);
        onDisk.Characters["Brand New"] = new CharacterSettings { Thumbnail = new PixelPoint(1, 1) };
        _store.SaveProfile("Mining", onDisk);
        _engine.RaiseSettingsChanged("Mining");

        Assert.Equal((5, 6, 160, 90), (vm.ThumbnailX, vm.ThumbnailY, vm.ThumbnailWidth, vm.ThumbnailHeight));
        Assert.True(vm.OwnThumbnailSize);
        Assert.True(vm.Hidden);
        // A position the engine saves doesn't list a character
        Assert.DoesNotContain("Brand New", Names(vm));
        Assert.True(_session.Profile.Characters.ContainsKey("Brand New"));
        Assert.Equal("Pilot Zed", vm.SelectedName);
    }

    [Fact]
    public async Task Opening_another_profile_rebuilds_the_list()
    {
        var vm = NewCharacters();
        _prompts.Texts.Enqueue("Only Mentioned Here");
        await vm.AddCommand.ExecuteAsync(null);
        Assert.Contains("Only Mentioned Here", Names(vm));

        _session.Load("Pvp");

        Assert.Empty(vm.Characters);
        Assert.False(vm.HasSelection);
    }

    // ## Characters: add and remove

    [Fact]
    public async Task Adding_a_character_asks_its_name_and_puts_it_in_the_profile()
    {
        var vm = NewCharacters();

        _prompts.Texts.Enqueue("  Brand New  ");
        await vm.AddCommand.ExecuteAsync(null);

        Assert.Equal("Brand New", vm.SelectedName);
        Assert.Contains("Brand New", Names(vm));
        Assert.True(_session.Profile.Characters.ContainsKey("Brand New"));
        Assert.True(_session.IsDirty);

        // Saved, it's still there next time, marked listed and without settings of its own
        Assert.True(await _session.SaveAsync());
        Assert.Contains("\"listed\": true", File.ReadAllText(_store.ProfileFile("Mining")));
        var saved = _store.LoadProfile("Mining").Characters["Brand New"];
        Assert.True(saved.Listed);
        Assert.False(saved.HasOwnSettings);
        Assert.Contains("Brand New", Names(NewCharacters()));

        // The engine saving a position later doesn't take it off the list
        ChangeOnDisk(p => p.Characters["Brand New"].Thumbnail = new PixelPoint(1, 1));
        Assert.Contains("Brand New", Names(NewCharacters()));
    }

    [Fact]
    public async Task Adding_needs_a_name_and_cancelling_adds_nothing()
    {
        var vm = NewCharacters();

        _prompts.Texts.Enqueue("   ");
        await vm.AddCommand.ExecuteAsync(null);
        Assert.NotNull(_prompts.LastProblem);
        await vm.AddCommand.ExecuteAsync(null); // empty queue: cancelled

        Assert.False(_session.IsDirty);
        Assert.Equal(2, vm.Characters.Count);
    }

    [Fact]
    public async Task Adding_a_name_that_is_already_listed_selects_it_ignoring_case()
    {
        var vm = NewCharacters();
        var count = vm.Characters.Count;

        _prompts.Texts.Enqueue("PILOT zed");
        await vm.AddCommand.ExecuteAsync(null);

        Assert.Equal(count, vm.Characters.Count);
        Assert.Equal("Pilot Zed", vm.SelectedName);
        Assert.False(_session.IsDirty);
    }

    [Fact]
    public async Task Adding_a_character_with_saved_positions_or_groups_keeps_them()
    {
        var vm = NewCharacters();

        _prompts.Texts.Enqueue("layout ONLY");
        await vm.AddCommand.ExecuteAsync(null);
        _prompts.Texts.Enqueue("Alt Two");
        await vm.AddCommand.ExecuteAsync(null);

        // Spelled as the entry has it, its position kept
        Assert.Equal(["Alt One", "Alt Two", "Layout Only", "Pilot Zed"], Names(vm));
        var entry = _session.Profile.Characters["Layout Only"];
        Assert.True(entry.Listed);
        Assert.Equal(new PixelPoint(400, 20), entry.Thumbnail);
        Assert.True(_session.Profile.Characters["Alt Two"].Listed);
        Assert.Equal(["alt one", "Alt Two"], _session.Profile.Group("Miners")!.Characters);
    }

    [Fact]
    public void Adding_all_characters_adds_the_online_ones_not_listed()
    {
        var vm = NewCharacters();
        Assert.False(vm.AddOnlineCommand.CanExecute(null));

        _engine.SetOnline("Fresh Face", "alt one", "Second Face", "LAYOUT ONLY");
        Assert.True(vm.AddOnlineCommand.CanExecute(null));
        vm.AddOnlineCommand.Execute(null);

        Assert.Equal(["Alt One", "Fresh Face", "Layout Only", "Pilot Zed", "Second Face"], Names(vm));
        Assert.True(_session.Profile.Characters["Fresh Face"].Listed);
        Assert.True(_session.Profile.Characters["Second Face"].Listed);
        Assert.True(_session.Profile.Characters["Layout Only"].Listed);
        Assert.NotNull(_session.Profile.Characters["Layout Only"].Thumbnail);
        Assert.True(Row(vm, "Fresh Face").IsOnline);
        // The first character was selected on opening, and stays selected
        Assert.Equal("Alt One", vm.SelectedName);
        Assert.False(vm.AddOnlineCommand.CanExecute(null));
    }

    [Fact]
    public async Task Removing_a_character_asks_first_and_clears_its_own_settings_but_keeps_positions_and_groups()
    {
        ChangeOnDisk(p =>
        {
            p.Characters["Alt One"].Colors = new CharacterColors { Label = RgbColor.Parse("#00FFFF") };
            p.Characters["Alt One"].NeverMinimize = true;
            p.Characters["Alt One"].Hidden = true;
            p.Bindings.Add(new Binding { Hotkey = Hotkey.Parse("Alt + 1"), Action = new ActivateCharacterAction { Character = "Alt One" } });
        });
        var vm = NewCharacters();
        vm.SelectedCharacter = Row(vm, "Alt One");
        Assert.True(vm.CanRemove);

        _prompts.ConfirmAnswer = false;
        await vm.RemoveCommand.ExecuteAsync(null);
        Assert.True(_session.Profile.Characters["Alt One"].Listed);
        Assert.False(_session.IsDirty);
        Assert.Contains("Alt One", _prompts.LastMessage);

        _prompts.ConfirmAnswer = true;
        await vm.RemoveCommand.ExecuteAsync(null);
        var entry = _session.Profile.Characters["Alt One"];
        Assert.False(entry.Listed);
        Assert.False(entry.HasOwnSettings);
        Assert.Equal(new PixelPoint(10, 20), entry.Thumbnail);
        Assert.Equal(new PixelSize(200, 100), entry.ThumbnailSize);
        Assert.Equal(new WindowPlacement(1, 2, 1280, 720, true), entry.Window);
        Assert.DoesNotContain(_session.Profile.Bindings, b => b.Action is ActivateCharacterAction);
        Assert.Equal(["alt one", "Alt Two"], _session.Profile.Group("Miners")!.Characters);
        Assert.True(_session.IsDirty);
        Assert.DoesNotContain("Alt One", Names(vm), StringComparer.OrdinalIgnoreCase);
        // The next one is selected
        Assert.Equal("Pilot Zed", vm.SelectedName);
    }

    [Fact]
    public async Task Removing_an_online_character_takes_it_off_the_list_and_saving_keeps_it_off()
    {
        _engine.SetOnline("Pilot Zed");
        var vm = NewCharacters();
        vm.SelectedCharacter = Row(vm, "Pilot Zed");

        await vm.RemoveCommand.ExecuteAsync(null);

        Assert.DoesNotContain("Pilot Zed", Names(vm));
        Assert.DoesNotContain("still", _prompts.LastMessage);
        Assert.True(await _session.SaveAsync());
        Assert.False(_store.LoadProfile("Mining").Characters.ContainsKey("Pilot Zed"));
        Assert.DoesNotContain("Pilot Zed", Names(NewCharacters()));
        // Online, it can be added back
        Assert.True(vm.AddOnlineCommand.CanExecute(null));
    }

    [Fact]
    public async Task The_last_character_removed_leaves_nothing_selected()
    {
        _session.Load("Pvp");
        var vm = NewCharacters();
        Assert.False(vm.CanRemove);
        _prompts.Texts.Enqueue("Solo");
        await vm.AddCommand.ExecuteAsync(null);

        await vm.RemoveCommand.ExecuteAsync(null);

        Assert.Empty(vm.Characters);
        Assert.False(vm.HasSelection);
        Assert.False(vm.CanRemove);
    }

    // ## Groups: the list

    [Fact]
    public void The_group_list_follows_the_profile_order()
    {
        var vm = NewGroups();

        Assert.Equal(["Miners", "Scouts"], vm.Groups.Select(g => g.Name));
        Assert.Equal(2, vm.Groups[0].MemberCount);
        Assert.Equal("1 member", vm.Groups[1].MemberCountText);
        // The first group is selected, so the details pane is never empty
        Assert.Equal("Miners", vm.SelectedGroup?.Name);
        Assert.True(vm.EditGroupCommand.CanExecute(null));
        Assert.True(vm.RemoveGroupCommand.CanExecute(null));
        Assert.True(vm.AddGroupCommand.CanExecute(null));
    }

    [Fact]
    public async Task Adding_a_group_asks_its_name_selects_it_and_marks_the_profile_changed()
    {
        var vm = NewGroups();
        _prompts.Texts.Enqueue(" Haulers ");

        await vm.AddGroupCommand.ExecuteAsync(null);

        Assert.Equal(["Miners", "Scouts", "Haulers"], _session.Profile.Groups.Select(g => g.Name));
        Assert.Equal("Haulers", vm.SelectedGroup!.Name);
        Assert.Equal("Haulers", vm.SelectedName);
        Assert.True(_session.IsDirty);
    }

    [Fact]
    public async Task A_new_group_name_must_be_unique_ignoring_case_and_not_empty()
    {
        var vm = NewGroups();

        foreach (var name in new[] { "", "   ", "MINERS" })
        {
            _prompts.Texts.Enqueue(name);
            await vm.AddGroupCommand.ExecuteAsync(null);
            Assert.NotNull(_prompts.LastProblem);
        }
        Assert.Equal(2, _session.Profile.Groups.Count);
        Assert.False(_session.IsDirty);

        // Cancelled: nothing happens
        await vm.AddGroupCommand.ExecuteAsync(null);
        Assert.Equal(2, _session.Profile.Groups.Count);
    }

    [Fact]
    public async Task Renaming_a_group_updates_the_hotkeys_that_cycle_it()
    {
        var vm = NewGroups();
        vm.SelectedGroup = vm.Groups[0];
        _prompts.Texts.Enqueue("Ice miners");

        await vm.EditGroupCommand.ExecuteAsync(null);

        Assert.Equal("Miners", _prompts.LastInitialText);
        Assert.Equal("Ice miners", _session.Profile.Groups[0].Name);
        Assert.Equal("Ice miners", vm.Groups[0].Name);
        Assert.Equal("Ice miners", vm.SelectedName);
        var groups = _session.Profile.Bindings.Select(b => ((CycleGroupAction)b.Action).Group).ToArray();
        // Both spellings of the old name (ignoring case) follow; the other group's hotkey doesn't
        Assert.Equal(["Ice miners", "Ice miners", "Scouts"], groups);
        // The hotkeys stay with the group
        Assert.Equal("F21", vm.NextHotkey.Hotkey?.ToString());
        Assert.Equal("F22", vm.PreviousHotkey.Hotkey?.ToString());
        Assert.True(_session.IsDirty);
        Assert.Empty(_session.Profile.Validate());
    }

    [Fact]
    public async Task A_group_cannot_be_renamed_to_an_empty_or_taken_name_but_can_change_case()
    {
        var vm = NewGroups();
        vm.SelectedGroup = vm.Groups[0];

        _prompts.Texts.Enqueue("scouts");
        await vm.EditGroupCommand.ExecuteAsync(null);
        Assert.NotNull(_prompts.LastProblem);
        _prompts.Texts.Enqueue(" ");
        await vm.EditGroupCommand.ExecuteAsync(null);
        Assert.NotNull(_prompts.LastProblem);
        Assert.Equal("Miners", _session.Profile.Groups[0].Name);
        Assert.False(_session.IsDirty);

        _prompts.Texts.Enqueue("MINERS");
        await vm.EditGroupCommand.ExecuteAsync(null);
        Assert.Null(_prompts.LastProblem);
        Assert.Equal("MINERS", _session.Profile.Groups[0].Name);
        Assert.Equal("MINERS", ((CycleGroupAction)_session.Profile.Bindings[0].Action).Group);
    }

    [Fact]
    public async Task Deleting_a_group_asks_first_and_takes_its_hotkeys_with_it()
    {
        var vm = NewGroups();
        vm.SelectedGroup = vm.Groups[0];

        _prompts.ConfirmAnswer = false;
        await vm.RemoveGroupCommand.ExecuteAsync(null);
        Assert.Equal(2, _session.Profile.Groups.Count);
        Assert.Contains("Miners", _prompts.LastMessage);
        Assert.False(_session.IsDirty);

        _prompts.ConfirmAnswer = true;
        await vm.RemoveGroupCommand.ExecuteAsync(null);
        Assert.Equal(["Scouts"], _session.Profile.Groups.Select(g => g.Name));
        Assert.Equal("Scouts", vm.SelectedGroup!.Name);
        Assert.Equal(["F23"], _session.Profile.Bindings.Select(b => b.Hotkey.ToString()));
        Assert.True(_session.IsDirty);
        Assert.Empty(_session.Profile.Validate());
    }

    [Fact]
    public void Groups_move_up_and_down_and_the_edges_stop()
    {
        var vm = NewGroups();
        vm.SelectedGroup = vm.Groups[0];
        Assert.False(vm.MoveGroupUpCommand.CanExecute(null));
        Assert.True(vm.MoveGroupDownCommand.CanExecute(null));

        vm.MoveGroupDownCommand.Execute(null);

        Assert.Equal(["Scouts", "Miners"], _session.Profile.Groups.Select(g => g.Name));
        Assert.Equal(["Scouts", "Miners"], vm.Groups.Select(g => g.Name));
        Assert.Equal("Miners", vm.SelectedGroup!.Name);
        Assert.True(_session.IsDirty);
        Assert.False(vm.MoveGroupDownCommand.CanExecute(null));

        vm.MoveGroupUpCommand.Execute(null);
        Assert.Equal(["Miners", "Scouts"], _session.Profile.Groups.Select(g => g.Name));
        Assert.False(_session.IsDirty);
    }

    // ## Groups: hotkeys

    [Fact]
    public void Next_and_previous_show_and_set_the_selected_groups_hotkeys()
    {
        var vm = NewGroups();
        Assert.Equal("Miners", vm.SelectedGroup?.Name);

        vm.SelectedGroup = vm.Groups[1];
        Assert.Equal("F23", vm.NextHotkey.Hotkey?.ToString());
        Assert.Null(vm.PreviousHotkey.Hotkey);

        vm.PreviousHotkey.Hotkey = Hotkey.Parse("Shift + F23");

        var added = _session.Profile.Bindings[^1];
        Assert.Equal("Shift + F23", added.Hotkey.ToString());
        Assert.Equal(("Scouts", CycleDirection.Back), (((CycleGroupAction)added.Action).Group, ((CycleGroupAction)added.Action).Direction));
        Assert.True(_session.IsDirty);

        // Another group shows its own
        vm.SelectedGroup = vm.Groups[0];
        Assert.Equal("F21", vm.NextHotkey.Hotkey?.ToString());
        Assert.Equal("F22", vm.PreviousHotkey.Hotkey?.ToString());

        // Clearing removes the binding
        vm.NextHotkey.Hotkey = null;
        Assert.DoesNotContain(_session.Profile.Bindings, b => b.Hotkey.ToString() == "F21");
    }

    [Fact]
    public void A_hotkey_used_by_another_group_is_marked_with_where()
    {
        var vm = NewGroups();
        vm.SelectedGroup = vm.Groups[0];

        vm.NextHotkey.Hotkey = Hotkey.Parse("F23");

        Assert.True(vm.NextHotkey.HasProblem);
        Assert.Equal("Also used by group Scouts: Next", vm.NextHotkey.Problem);
        vm.SelectedGroup = vm.Groups[1];
        Assert.Equal("Also used by group Miners: Next", vm.NextHotkey.Problem);

        vm.NextHotkey.Hotkey = Hotkey.Parse("F24");
        Assert.Null(vm.NextHotkey.Problem);
        vm.SelectedGroup = vm.Groups[0];
        Assert.Null(vm.NextHotkey.Problem);
    }

    // ## Groups: members

    [Fact]
    public void Selecting_a_group_lists_its_members_in_order_with_the_online_marker()
    {
        _engine.SetOnline("Alt Two");
        var vm = NewGroups();

        vm.SelectedGroup = vm.Groups[0];

        Assert.Equal(["alt one", "Alt Two"], vm.Members.Select(m => m.Name));
        Assert.Equal([false, true], vm.Members.Select(m => m.IsOnline));

        _engine.SetOnline("alt one");
        Assert.Equal([true, false], vm.Members.Select(m => m.IsOnline));
    }

    [Fact]
    public async Task Adding_a_member_asks_its_name_uses_the_known_spelling_and_selects_it()
    {
        var vm = NewGroups();
        vm.SelectedGroup = vm.Groups[0];
        _prompts.Texts.Enqueue("scout THREE");

        await vm.AddMemberCommand.ExecuteAsync(null);

        Assert.Equal(["alt one", "Alt Two", "Scout Three"], _session.Profile.Groups[0].Characters);
        Assert.Equal("Scout Three", vm.SelectedMember!.Name);
        Assert.Equal("3 members", vm.Groups[0].MemberCountText);
        Assert.True(_session.IsDirty);
        // Adding to a group doesn't give the character an entry
        Assert.False(_session.Profile.Characters.ContainsKey("Scout Three"));
    }

    [Fact]
    public async Task Adding_a_member_suggests_the_logged_in_characters_not_in_the_group()
    {
        var vm = NewGroups();
        vm.SelectedGroup = vm.Groups[0]; // alt one, Alt Two
        _engine.SetOnline("ALT TWO", "Fresh Face", "Pilot Zed");
        _prompts.Texts.Enqueue("Fresh Face");

        await vm.AddMemberCommand.ExecuteAsync(null);

        Assert.Equal(["Fresh Face", "Pilot Zed"], _prompts.LastSuggestions);
        Assert.Equal("Fresh Face", _session.Profile.Groups[0].Characters[^1]);
    }

    [Fact]
    public async Task Adding_a_typed_name_that_nothing_knows_works_and_a_duplicate_is_refused()
    {
        var vm = NewGroups();
        vm.SelectedGroup = vm.Groups[0];

        _prompts.Texts.Enqueue("Somebody New");
        await vm.AddMemberCommand.ExecuteAsync(null);
        Assert.Equal("Somebody New", _session.Profile.Groups[0].Characters[^1]);

        _prompts.Texts.Enqueue("ALT TWO");
        await vm.AddMemberCommand.ExecuteAsync(null);
        Assert.NotNull(_prompts.LastProblem);
        Assert.Equal(3, _session.Profile.Groups[0].Characters.Count);

        _prompts.Texts.Enqueue("  ");
        await vm.AddMemberCommand.ExecuteAsync(null);
        Assert.NotNull(_prompts.LastProblem);
        Assert.Equal(3, _session.Profile.Groups[0].Characters.Count);
    }

    [Fact]
    public void Adding_active_clients_adds_the_online_characters_not_in_the_group_in_the_engines_order()
    {
        var vm = NewGroups();
        vm.SelectedGroup = vm.Groups[0];
        Assert.False(vm.AddActiveClientsCommand.CanExecute(null));

        _engine.SetOnline("Zed Last", "ALT TWO", "Fresh Face");
        Assert.True(vm.AddActiveClientsCommand.CanExecute(null));
        vm.AddActiveClientsCommand.Execute(null);

        Assert.Equal(["alt one", "Alt Two", "Zed Last", "Fresh Face"], _session.Profile.Groups[0].Characters);
        Assert.Equal("Fresh Face", vm.SelectedMember!.Name);
        Assert.True(vm.Members[2].IsOnline);
        Assert.False(vm.AddActiveClientsCommand.CanExecute(null));
        Assert.True(_session.IsDirty);
    }

    [Fact]
    public async Task Members_move_and_leave_the_group_in_order()
    {
        var vm = NewGroups();
        vm.SelectedGroup = vm.Groups[0];
        _prompts.Texts.Enqueue("Third");
        await vm.AddMemberCommand.ExecuteAsync(null);
        _session.Discard();
        vm.SelectedGroup = vm.Groups[0];
        Assert.Equal(["alt one", "Alt Two"], _session.Profile.Groups[0].Characters);

        vm.SelectedMember = vm.Members[1];
        Assert.False(vm.MoveMemberDownCommand.CanExecute(null));
        vm.MoveMemberUpCommand.Execute(null);
        Assert.Equal(["Alt Two", "alt one"], _session.Profile.Groups[0].Characters);
        Assert.Equal(["Alt Two", "alt one"], vm.Members.Select(m => m.Name));
        Assert.Equal("Alt Two", vm.SelectedMember!.Name);
        Assert.True(_session.IsDirty);

        vm.MoveMemberDownCommand.Execute(null);
        Assert.Equal(["alt one", "Alt Two"], _session.Profile.Groups[0].Characters);
        Assert.False(_session.IsDirty);
    }

    [Fact]
    public async Task Dragging_a_member_moves_it_in_the_group()
    {
        var vm = NewGroups();
        vm.SelectedGroup = vm.Groups[0];
        _prompts.Texts.Enqueue("Third");
        await vm.AddMemberCommand.ExecuteAsync(null);
        Assert.Equal(["alt one", "Alt Two", "Third"], _session.Profile.Groups[0].Characters);

        vm.MoveMemberTo(vm.Members[2], 0);
        Assert.Equal(["Third", "alt one", "Alt Two"], _session.Profile.Groups[0].Characters);
        Assert.Equal(["Third", "alt one", "Alt Two"], vm.Members.Select(m => m.Name));

        // Out of range or onto itself changes nothing
        vm.MoveMemberTo(vm.Members[0], 3);
        vm.MoveMemberTo(vm.Members[1], 1);
        Assert.Equal(["Third", "alt one", "Alt Two"], _session.Profile.Groups[0].Characters);
    }

    [Fact]
    public void Dragging_by_the_handle_follows_the_lists_move()
    {
        var vm = NewGroups();

        // The list moves the row as it's dragged; the page then moves the group or member to match
        vm.Groups.Move(1, 0);
        vm.GroupReorder.Reordered(vm.Groups[0], 1, 0);
        Assert.Equal(["Scouts", "Miners"], _session.Profile.Groups.Select(g => g.Name));
        Assert.True(_session.IsDirty);

        vm.SelectedGroup = vm.Groups[1];
        vm.Members.Move(1, 0);
        vm.MemberReorder.Reordered(vm.Members[0], 1, 0);
        Assert.Equal(["Alt Two", "alt one"], _session.Profile.Groups[1].Characters);
    }

    [Fact]
    public void Removing_a_member_keeps_the_rest_in_order_and_picks_the_next()
    {
        var vm = NewGroups();
        vm.SelectedGroup = vm.Groups[0];
        vm.SelectedMember = vm.Members[0];

        vm.RemoveMemberCommand.Execute(null);

        Assert.Equal(["Alt Two"], _session.Profile.Groups[0].Characters);
        Assert.Equal("Alt Two", vm.SelectedMember!.Name);
        Assert.Equal("1 member", vm.Groups[0].MemberCountText);
        Assert.True(_session.IsDirty);

        vm.RemoveMemberCommand.Execute(null);
        Assert.Empty(_session.Profile.Groups[0].Characters);
        Assert.Null(vm.SelectedMember);
        Assert.False(vm.RemoveMemberCommand.CanExecute(null));
    }

    // ## Both pages

    [Fact]
    public async Task A_group_member_is_not_listed_on_the_characters_page()
    {
        var characters = NewCharacters();
        var groups = NewGroups();
        groups.SelectedGroup = groups.Groups[1];
        _prompts.Texts.Enqueue("Group Only Person");
        await groups.AddMemberCommand.ExecuteAsync(null);

        characters.OnNavigatedTo();

        Assert.DoesNotContain("Group Only Person", Names(characters));
    }

    [Fact]
    public async Task Discarding_rebuilds_the_groups_page_and_keeps_the_selected_group()
    {
        var vm = NewGroups();
        vm.SelectedGroup = vm.Groups[1];
        _prompts.Texts.Enqueue("Eyes");
        await vm.EditGroupCommand.ExecuteAsync(null);
        Assert.True(_session.IsDirty);

        _session.Discard();

        Assert.Equal(["Miners", "Scouts"], vm.Groups.Select(g => g.Name));
        Assert.Equal("Scouts", vm.SelectedGroup!.Name);
        Assert.Equal("Scouts", vm.SelectedName);
        Assert.Equal("F23", vm.NextHotkey.Hotkey?.ToString());
        Assert.False(_session.IsDirty);
    }

    // ## Characters: hotkey

    [Fact]
    public async Task A_character_has_its_own_hotkey_and_removing_the_character_clears_it()
    {
        var vm = NewCharacters();
        vm.SelectedCharacter = Row(vm, "Pilot Zed");
        Assert.Null(vm.Hotkey.Hotkey);

        vm.Hotkey.Hotkey = Hotkey.Parse("Alt + 1");

        var binding = _session.Profile.Bindings[^1];
        Assert.Equal("Pilot Zed", ((ActivateCharacterAction)binding.Action).Character);
        Assert.True(_session.IsDirty);
        vm.SelectedCharacter = Row(vm, "Alt One");
        Assert.Null(vm.Hotkey.Hotkey);
        vm.SelectedCharacter = Row(vm, "Pilot Zed");
        Assert.Equal("Alt + 1", vm.Hotkey.Hotkey?.ToString());

        await vm.RemoveCommand.ExecuteAsync(null);
        Assert.DoesNotContain(_session.Profile.Bindings, b => b.Action is ActivateCharacterAction);
    }

    [Fact]
    public void A_character_with_only_a_hotkey_is_listed()
    {
        _session.Profile.Bindings.Add(new Binding { Hotkey = Hotkey.Parse("Alt + 9"), Action = new ActivateCharacterAction { Character = "Hotkey Only" } });
        _session.MarkChanged();

        var vm = NewCharacters();

        Assert.Contains("Hotkey Only", Names(vm));
        vm.SelectedCharacter = Row(vm, "Hotkey Only");
        Assert.Equal("Alt + 9", vm.Hotkey.Hotkey?.ToString());
        Assert.True(vm.CanRemove);
    }

    // ## Characters: files from before "listed"

    [Fact]
    public void An_older_file_lists_characters_with_their_own_settings_or_a_hotkey_or_an_empty_entry()
    {
        const string json = """
            {
              "schema": 2,
              "characters": {
                "Colored": { "colors": { "label": "#00FFFF" } },
                "Stays Open": { "neverMinimize": true },
                "No Thumbnail": { "hidden": true, "thumbnail": { "x": 1, "y": 2, "w": 30, "h": 40 } },
                "Added Before": {},
                "Positions Only": { "thumbnail": { "x": 1, "y": 2, "w": 30, "h": 40 }, "window": { "x": 0, "y": 0, "w": 800, "h": 600, "maximized": false } },
                "Marked": { "listed": true, "thumbnail": { "x": 1, "y": 2, "w": 30, "h": 40 } }
              },
              "groups": [ { "name": "Fleet", "characters": [ "Group Only", "Positions Only" ] } ],
              "bindings": [ { "hotkey": "Alt + 5", "action": { "type": "activateCharacter", "character": "Hotkey Only" } } ]
            }
            """;
        var profile = SettingsJson.DeserializeProfile(json);

        Assert.Equal(["Added Before", "Colored", "Hotkey Only", "Marked", "No Thumbnail", "Stays Open"], KnownCharacters.Listed(profile));
        // Nothing is changed by reading: the mark is only written when the page needs it
        Assert.Equal(["Marked"], profile.Characters.Where(c => c.Value.Listed).Select(c => c.Key));
    }

    [Fact]
    public void Listed_is_written_only_when_set()
    {
        var profile = new Profile
        {
            Characters =
            {
                ["On"] = new CharacterSettings { Listed = true },
                ["Off"] = new CharacterSettings { Thumbnail = new PixelPoint(1, 2) },
            },
        };

        var json = SettingsJson.Serialize(profile);

        Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "\"listed\""));
        var read = SettingsJson.DeserializeProfile(json);
        Assert.True(read.Characters["On"].Listed);
        Assert.False(read.Characters["Off"].Listed);
    }

    // ## Characters: keep proportions

    [Fact]
    public void The_thumbnail_chain_keeps_the_shape_while_typing_and_leaves_the_window_alone()
    {
        var vm = NewCharacters();
        vm.SelectedCharacter = Row(vm, "Alt One"); // 200 x 100
        Assert.False(vm.KeepProportions);

        vm.KeepProportions = true;
        Assert.True(_session.Profile.Thumbnails.KeepProportions);

        // Typed digit by digit, the shape the pair had when the chain went on is kept
        vm.ThumbnailWidth = 3;
        Assert.Equal(2, vm.ThumbnailHeight); // 1.5 rounds up
        vm.ThumbnailWidth = 30;
        vm.ThumbnailWidth = 300;
        Assert.Equal(new PixelSize(300, 150), _session.Profile.Characters["Alt One"].ThumbnailSize);

        vm.ThumbnailHeight = 51;
        Assert.Equal(102, vm.ThumbnailWidth);
        vm.ThumbnailHeight = 0; // at least 1 on both sides
        Assert.Equal((2, 1), (vm.ThumbnailWidth, vm.ThumbnailHeight));

        // The client window isn't chained
        vm.WindowWidth = 1920;
        Assert.Equal(720, vm.WindowHeight);

        // Off: free again
        vm.KeepProportions = false;
        vm.ThumbnailWidth = 400;
        Assert.Equal(1, vm.ThumbnailHeight);
    }

    [Fact]
    public void The_chain_takes_the_shape_of_each_character_selected()
    {
        _session.Profile.Thumbnails.KeepProportions = true;
        _session.Profile.Thumbnails.Size = new PixelSize(160, 90);
        var vm = NewCharacters();
        vm.SelectedCharacter = Row(vm, "Alt One"); // 200 x 100
        vm.ThumbnailWidth = 100;
        Assert.Equal(50, vm.ThumbnailHeight);

        // Pilot Zed has no size of its own: typing one starts from the shared size, and its shape is kept
        vm.SelectedCharacter = Row(vm, "Pilot Zed");
        vm.ThumbnailWidth = 320;
        Assert.Equal(new PixelSize(320, 180), _session.Profile.Characters["Pilot Zed"].ThumbnailSize);
        Assert.Null(_session.Profile.Characters["Pilot Zed"].Thumbnail);
    }

    // ## Test doubles

    private sealed class Engine : ObservableObject, IEngineConnection
    {
        private IReadOnlyList<string> _online = [];

        public bool IsConnected => true;
        public string EngineVersion => "1.0";
        public string? CurrentProfile => "Mining";
        public IReadOnlyList<string> Profiles => [];
        public IReadOnlyList<string> OnlineCharacters { get => _online; private set => SetProperty(ref _online, value); }
        public bool Suspended => false;
        public bool PreviewsPaused => false;
        public string StatusText => "";

        public event EventHandler<string?>? SettingsChanged;
        public event EventHandler<LayoutTarget>? LayoutChanged { add { } remove { } }
        public event EventHandler? Exiting { add { } remove { } }

        public void SetOnline(params string[] names) => OnlineCharacters = names;

        public void RaiseSettingsChanged(string? profile) => SettingsChanged?.Invoke(this, profile);

        public Task RefreshAsync() => Task.CompletedTask;
        public Task<string?> SwitchProfileAsync(string profile, bool restoreClients = true) => Task.FromResult<string?>(null);
        public Task<string?> ReloadAsync() => Task.FromResult<string?>(null);
        public Task<LayoutResult> LayoutAsync(LayoutTarget target, LayoutOperation operation) => Task.FromResult(new LayoutResult(null, false));
        public Task<RecordResult> RecordHotkeyAsync(TimeSpan timeout, PixelRect? stopArea = null) => Task.FromResult(new RecordResult(null, null));
        public Task CancelRecordAsync() => Task.CompletedTask;
        public Task<string?> RunActionAsync(BindingAction action) => Task.FromResult<string?>(null);
    }

    private sealed class Prompts : IPromptService
    {
        public bool ConfirmAnswer { get; set; } = true;
        public int Asked { get; set; }
        public string LastMessage { get; private set; } = "";

        /// <summary>Answers for AskTextAsync in order; an empty queue cancels. A text the validator refuses cancels too (OK is disabled), and is kept in <see cref="LastProblem"/>.</summary>
        public Queue<string> Texts { get; } = new();
        public string? LastProblem { get; private set; }
        public string? LastInitialText { get; private set; }
        public IReadOnlyList<string>? LastSuggestions { get; private set; }

        public Task<UnsavedChangesChoice> AskUnsavedChangesAsync(string message) => Task.FromResult(UnsavedChangesChoice.Cancel);

        public Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK", bool destructive = false, string cancelText = "Cancel")
        {
            Asked++;
            LastMessage = message;
            return Task.FromResult(ConfirmAnswer);
        }

        public Task ShowMessageAsync(string title, string message, bool error = false) => Task.CompletedTask;

        public Task<string?> AskTextAsync(string title, string message, string initialText = "", Func<string, string?>? validate = null, string confirmText = "OK", IReadOnlyList<string>? suggestions = null)
        {
            LastInitialText = initialText;
            LastSuggestions = suggestions;
            LastProblem = null;
            if (!Texts.TryDequeue(out var text))
                return Task.FromResult<string?>(null);
            LastProblem = validate?.Invoke(text);
            return Task.FromResult(LastProblem is null ? text : null);
        }
    }
}
