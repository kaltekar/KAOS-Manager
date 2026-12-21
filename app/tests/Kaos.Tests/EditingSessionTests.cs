using CommunityToolkit.Mvvm.ComponentModel;
using Kaos.Core.Hotkeys;
using Kaos.Core.Protocol;
using Kaos.Core.Settings;
using Kaos.Settings.Editing;
using Kaos.Settings.Services;

namespace Kaos.Tests;

public sealed class EditingSessionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "KaosTests-" + Guid.NewGuid().ToString("N"));
    private readonly SettingsStore _store;
    private readonly FakeEngine _engine = new();
    private readonly FakePrompts _prompts = new();

    public EditingSessionTests()
    {
        _store = new SettingsStore(_root);
        _store.SaveProfile("Mining", new Profile
        {
            Groups = [new CharacterGroup { Name = "Miners", Characters = ["Alt One", "Alt Two"] }],
            Characters = { ["Alt One"] = new CharacterSettings { Thumbnail = new PixelPoint(10, 10) } },
        });
        _store.SaveProfile("Pvp", new Profile());
        _store.SaveApp(new AppSettings { LastProfile = "Pvp" });
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private EditingSession NewSession(string? profile = null) => new(_store, _engine, _prompts, profile);

    private string FileText(string profile) => File.ReadAllText(_store.ProfileFile(profile));

    // ## Opening

    [Fact]
    public void Starts_on_the_engines_profile_without_unsaved_changes()
    {
        _engine.Connect("mining");

        var session = NewSession();

        Assert.Equal("Mining", session.ProfileName);
        Assert.Equal("Miners", Assert.Single(session.Profile.Groups).Name);
        Assert.False(session.IsDirty);
        Assert.True(session.IsEditingCurrentProfile);
        Assert.Equal(["Mining", "Pvp"], session.ProfileNames);
    }

    [Fact]
    public void Without_the_engine_starts_on_the_last_profile()
    {
        var session = NewSession();

        Assert.Equal("Pvp", session.ProfileName);
        Assert.False(session.IsEditingCurrentProfile);
    }

    // ## Dirty tracking

    [Fact]
    public void A_change_marks_the_session_dirty_and_changing_it_back_clears_it()
    {
        var session = NewSession("Mining");
        var dirtyChanges = new List<bool>();
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditingSession.IsDirty))
                dirtyChanges.Add(session.IsDirty);
        };

        session.Profile.Thumbnails.Opacity = 55;
        session.MarkChanged();
        Assert.True(session.IsDirty);
        Assert.True(session.IsProfileDirty);
        Assert.False(session.IsAppDirty);

        session.Profile.Thumbnails.Opacity = 80;
        session.MarkChanged();
        Assert.False(session.IsDirty);
        Assert.Equal([true, false], dirtyChanges);
    }

    [Fact]
    public void App_wide_changes_are_tracked_apart_from_the_profile()
    {
        var session = NewSession("Mining");

        session.App.Bindings.Add(new Binding { Hotkey = Hotkey.Parse("Pause"), Action = new ToggleSuspendAction() });
        session.MarkChanged();

        Assert.True(session.IsAppDirty);
        Assert.False(session.IsProfileDirty);
    }

    // ## Saving

    [Fact]
    public async Task Saving_with_problems_writes_nothing_and_lists_them()
    {
        _engine.Connect("Mining");
        var session = NewSession("Mining");
        var before = FileText("Mining");

        session.Profile.Thumbnails.Opacity = 150;
        session.Profile.Bindings.Add(new Binding { Hotkey = Hotkey.Parse("F1"), Action = new CycleGroupAction { Group = "Nobody" } });
        session.MarkChanged();
        var saved = await session.SaveAsync();

        Assert.False(saved);
        Assert.Equal(before, FileText("Mining"));
        Assert.True(session.IsDirty);
        Assert.Equal(2, session.Problems.Count);
        Assert.Contains(session.Problems, p => p.Contains("opacity"));
        Assert.Equal(0, _engine.Reloads);

        // Fixing them clears the list as it goes
        session.Profile.Thumbnails.Opacity = 90;
        session.MarkChanged();
        Assert.Single(session.Problems);
        session.Profile.Bindings.Clear();
        session.MarkChanged();
        Assert.False(session.HasProblems);
    }

    [Fact]
    public async Task Saving_the_engines_profile_writes_it_and_tells_the_engine_to_reload()
    {
        _engine.Connect("Mining");
        var session = NewSession("Mining");

        session.Profile.Thumbnails.Opacity = 60;
        session.MarkChanged();
        Assert.True(await session.SaveAsync());

        Assert.Equal(60, _store.LoadProfile("Mining").Thumbnails.Opacity);
        Assert.False(session.IsDirty);
        Assert.Equal(1, _engine.Reloads);
    }

    [Fact]
    public async Task Saving_another_profile_doesnt_reload_the_engine()
    {
        _engine.Connect("Mining");
        var session = NewSession("Pvp");

        session.Profile.Clients.MinimizeInactive = true;
        session.MarkChanged();
        Assert.True(await session.SaveAsync());

        Assert.True(_store.LoadProfile("Pvp").Clients.MinimizeInactive);
        Assert.Equal(0, _engine.Reloads);
    }

    [Fact]
    public async Task Saving_app_json_reloads_the_engine_whichever_profile_is_edited()
    {
        _engine.Connect("Mining");
        var session = NewSession("Pvp");

        session.App.Bindings.Add(new Binding { Hotkey = Hotkey.Parse("Pause"), Action = new ToggleSuspendAction() });
        session.MarkChanged();
        Assert.True(await session.SaveAsync());

        Assert.Single(_store.LoadApp().Bindings);
        Assert.Equal(1, _engine.Reloads);
    }

    [Fact]
    public async Task Saving_without_the_engine_only_writes_the_file()
    {
        var session = NewSession("Pvp");

        session.Profile.Thumbnails.Snap = false;
        session.MarkChanged();
        Assert.True(await session.SaveAsync());

        Assert.False(_store.LoadProfile("Pvp").Thumbnails.Snap);
        Assert.Equal(0, _engine.Reloads);
    }

    [Fact]
    public async Task A_reload_the_engine_refuses_is_shown_as_a_notice()
    {
        _engine.Connect("Mining");
        _engine.ReloadError = "Something is wrong.";
        var session = NewSession("Mining");

        session.Profile.Thumbnails.Snap = false;
        session.MarkChanged();
        Assert.True(await session.SaveAsync());

        Assert.Contains("Something is wrong.", session.Notice);
        Assert.False(session.HasProblems);
    }

    // ## Discarding

    [Fact]
    public void Discarding_reads_the_files_again()
    {
        var session = NewSession("Mining");
        WorkingCopyReplacedEventArgs? replaced = null;
        session.WorkingCopyReplaced += (_, e) => replaced = e;

        session.Profile.Groups.Clear();
        session.App.LastProfile = "Mining";
        session.MarkChanged();
        session.Discard();

        Assert.False(session.IsDirty);
        Assert.Single(session.Profile.Groups);
        Assert.Equal("Pvp", session.App.LastProfile);
        Assert.Equal(WorkingCopyChange.Discarded, replaced?.Reason);
    }

    // ## Switching profile

    [Fact]
    public async Task Switching_profile_with_unsaved_changes_can_be_cancelled()
    {
        var session = NewSession("Mining");
        session.Profile.Thumbnails.Opacity = 33;
        session.MarkChanged();
        _prompts.Answer = UnsavedChangesChoice.Cancel;

        Assert.False(await session.OpenProfileAsync("Pvp"));

        Assert.Equal(1, _prompts.Asked);
        Assert.Equal("Mining", session.ProfileName);
        Assert.Equal(33, session.Profile.Thumbnails.Opacity);
    }

    [Fact]
    public async Task Switching_profile_without_saving_drops_the_profiles_changes_but_keeps_app_wide_ones()
    {
        var session = NewSession("Mining");
        session.Profile.Thumbnails.Opacity = 33;
        session.App.LastProfile = "Mining";
        session.MarkChanged();
        _prompts.Answer = UnsavedChangesChoice.DontSave;

        Assert.True(await session.OpenProfileAsync("Pvp"));

        Assert.Equal("Pvp", session.ProfileName);
        Assert.Equal(80, _store.LoadProfile("Mining").Thumbnails.Opacity);
        Assert.False(session.IsProfileDirty);
        Assert.True(session.IsAppDirty);
    }

    [Fact]
    public async Task Switching_profile_and_saving_writes_first()
    {
        var session = NewSession("Mining");
        session.Profile.Thumbnails.Opacity = 33;
        session.MarkChanged();
        _prompts.Answer = UnsavedChangesChoice.Save;

        Assert.True(await session.OpenProfileAsync("Pvp"));

        Assert.Equal(33, _store.LoadProfile("Mining").Thumbnails.Opacity);
        Assert.Equal("Pvp", session.ProfileName);
    }

    [Fact]
    public async Task Switching_profile_without_changes_doesnt_ask()
    {
        var session = NewSession("Mining");
        WorkingCopyReplacedEventArgs? replaced = null;
        session.WorkingCopyReplaced += (_, e) => replaced = e;

        Assert.True(await session.OpenProfileAsync("Pvp"));

        Assert.Equal(0, _prompts.Asked);
        Assert.Equal(WorkingCopyChange.Loaded, replaced?.Reason);
    }

    [Fact]
    public async Task Closing_with_unsaved_changes_asks()
    {
        var session = NewSession("Mining");
        Assert.True(await session.ConfirmCloseAsync());

        session.Profile.Thumbnails.Opacity = 33;
        session.MarkChanged();
        _prompts.Answer = UnsavedChangesChoice.Cancel;
        Assert.False(await session.ConfirmCloseAsync());
        _prompts.Answer = UnsavedChangesChoice.DontSave;
        Assert.True(await session.ConfirmCloseAsync());
        Assert.Equal(2, _prompts.Asked);
    }

    // ## Following the engine

    [Fact]
    public void The_engine_switching_profile_opens_it_at_once_without_unsaved_changes()
    {
        _engine.Connect("Mining");
        var session = NewSession();
        WorkingCopyReplacedEventArgs? replaced = null;
        session.WorkingCopyReplaced += (_, e) => replaced = e;

        _engine.SetCurrent("pvp");

        Assert.Equal("Pvp", session.ProfileName);
        Assert.Equal(WorkingCopyChange.Loaded, replaced?.Reason);
        Assert.Equal(0, _prompts.Confirms);
        Assert.True(session.IsEditingCurrentProfile);
    }

    [Fact]
    public void The_engine_starting_later_on_another_profile_opens_it()
    {
        var session = NewSession();
        Assert.Equal("Pvp", session.ProfileName);

        _engine.Connect("Mining");

        Assert.Equal("Mining", session.ProfileName);
    }

    [Fact]
    public void The_engine_stopping_or_starting_on_the_same_profile_changes_nothing()
    {
        _engine.Connect("Mining");
        var session = NewSession();
        session.Profile.Thumbnails.Opacity = 33;
        session.MarkChanged();

        _engine.Disconnect();
        _engine.Connect("Mining");

        Assert.Equal("Mining", session.ProfileName);
        Assert.Equal(33, session.Profile.Thumbnails.Opacity);
        Assert.Equal(0, _prompts.Confirms);
    }

    [Fact]
    public void With_unsaved_changes_the_switch_asks_and_can_save_them_first()
    {
        _engine.Connect("Mining");
        var session = NewSession();
        session.Profile.Thumbnails.Opacity = 33;
        session.App.LastProfile = "Mining";
        session.MarkChanged();
        _prompts.ConfirmAnswer = true;

        _engine.SetCurrent("Pvp");

        Assert.Equal(1, _prompts.Confirms);
        Assert.Contains("\"Pvp\"", _prompts.LastConfirm);
        Assert.Contains("\"Mining\"", _prompts.LastConfirm);
        Assert.Equal(33, _store.LoadProfile("Mining").Thumbnails.Opacity);
        Assert.Equal("Pvp", session.ProfileName);
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void With_unsaved_changes_the_switch_can_drop_them_and_keeps_app_wide_ones()
    {
        _engine.Connect("Mining");
        var session = NewSession();
        session.Profile.Thumbnails.Opacity = 33;
        session.App.Bindings.Add(new Binding { Hotkey = Hotkey.Parse("Pause"), Action = new ToggleSuspendAction() });
        session.MarkChanged();
        _prompts.ConfirmAnswer = false;

        _engine.SetCurrent("Pvp");

        Assert.Equal("Pvp", session.ProfileName);
        Assert.Equal(80, _store.LoadProfile("Mining").Thumbnails.Opacity);
        Assert.False(session.IsProfileDirty);
        Assert.True(session.IsAppDirty);
        Assert.Single(session.App.Bindings);
    }

    [Fact]
    public void Changes_that_cant_be_saved_are_lost_but_the_switch_still_happens()
    {
        _engine.Connect("Mining");
        var session = NewSession();
        var before = FileText("Mining");
        session.Profile.Thumbnails.Opacity = 150;
        session.MarkChanged();
        _prompts.ConfirmAnswer = true;

        _engine.SetCurrent("Pvp");

        Assert.Equal("Pvp", session.ProfileName);
        Assert.Equal(before, FileText("Mining"));
        Assert.False(session.HasProblems);
        Assert.False(session.IsDirty);
    }

    [Fact]
    public async Task A_switch_while_the_question_is_open_ends_on_the_engines_latest_profile()
    {
        _store.SaveProfile("Trade", new Profile());
        _engine.Connect("Mining");
        var session = NewSession();
        session.Profile.Thumbnails.Opacity = 33;
        session.MarkChanged();
        var answer = new TaskCompletionSource<bool>();
        _prompts.PendingConfirm = answer;

        _engine.SetCurrent("Pvp");
        _engine.SetCurrent("Trade");
        Assert.Equal("Mining", session.ProfileName);
        answer.SetResult(false);
        // The answer may arrive through the test's synchronization context
        for (var i = 0; i < 200 && session.ProfileName != "Trade"; i++)
            await Task.Delay(10);

        Assert.Equal("Trade", session.ProfileName);
        Assert.Equal(1, _prompts.Confirms);
    }

    [Fact]
    public async Task Opening_a_profile_before_the_engine_switches_to_it_asks_only_once()
    {
        _engine.Connect("Mining");
        var session = NewSession();
        session.Profile.Thumbnails.Opacity = 33;
        session.MarkChanged();
        _prompts.Answer = UnsavedChangesChoice.DontSave;

        Assert.True(await session.OpenProfileAsync("Pvp"));
        _engine.SetCurrent("Pvp");

        Assert.Equal(1, _prompts.Asked);
        Assert.Equal(0, _prompts.Confirms);
        Assert.Equal("Pvp", session.ProfileName);
    }

    // ## Files the engine writes

    [Fact]
    public void A_layout_save_without_unsaved_changes_reloads_the_profile()
    {
        var session = NewSession("Mining");
        WorkingCopyReplacedEventArgs? replaced = null;
        session.WorkingCopyReplaced += (_, e) => replaced = e;

        var file = _store.LoadProfile("Mining");
        file.Characters["Alt One"].Thumbnail = new PixelPoint(300, 40);
        _store.SaveProfile("Mining", file);
        _engine.RaiseSettingsChanged("Mining");

        Assert.Equal(new PixelPoint(300, 40), session.Profile.Characters["Alt One"].Thumbnail);
        Assert.False(session.IsDirty);
        Assert.Equal(WorkingCopyChange.FileChanged, replaced?.Reason);
    }

    [Fact]
    public async Task A_layout_save_takes_the_positions_and_keeps_every_other_unsaved_change()
    {
        _engine.Connect("Mining");
        var session = NewSession("Mining");
        session.Profile.Thumbnails.Opacity = 42;
        session.Profile.Characters["Alt One"].NeverMinimize = true;
        session.Profile.Groups[0].Name = "Rocks";
        session.MarkChanged();
        WorkingCopyReplacedEventArgs? replaced = null;
        session.WorkingCopyReplaced += (_, e) => replaced = e;

        // The engine saves the thumbnail layout (the shared size, an own size, a new character too) and the
        // client positions, and pauses previews
        var file = _store.LoadProfile("Mining");
        file.Thumbnails.Size = new PixelSize(220, 120);
        file.Characters["Alt One"].Thumbnail = new PixelPoint(500, 60);
        file.Characters["Alt One"].ThumbnailSize = new PixelSize(300, 170);
        file.Characters["Alt One"].Window = new WindowPlacement(0, 0, 1920, 1080, true);
        file.Characters["Alt Two"] = new CharacterSettings { Thumbnail = new PixelPoint(720, 60) };
        file.Thumbnails.PauseLivePreviews = true;
        _store.SaveProfile("Mining", file);
        _engine.RaiseSettingsChanged("mining");

        Assert.Equal(WorkingCopyChange.Merged, replaced?.Reason);
        Assert.True(session.IsDirty);
        var working = session.Profile;
        Assert.Equal(new PixelSize(220, 120), working.Thumbnails.Size);
        Assert.Equal(new PixelPoint(500, 60), working.Characters["Alt One"].Thumbnail);
        Assert.Equal(new PixelSize(300, 170), working.Characters["Alt One"].ThumbnailSize);
        Assert.Equal(new WindowPlacement(0, 0, 1920, 1080, true), working.Characters["Alt One"].Window);
        Assert.Equal(new PixelPoint(720, 60), working.Characters["Alt Two"].Thumbnail);
        Assert.True(working.Thumbnails.PauseLivePreviews);
        Assert.Equal(42, working.Thumbnails.Opacity);
        Assert.True(working.Characters["Alt One"].NeverMinimize);
        Assert.Equal("Rocks", working.Groups[0].Name);

        Assert.True(await session.SaveAsync());
        var saved = _store.LoadProfile("Mining");
        Assert.Equal(new PixelPoint(500, 60), saved.Characters["Alt One"].Thumbnail);
        Assert.Equal(new PixelSize(220, 120), saved.Thumbnails.Size);
        Assert.Equal(42, saved.Thumbnails.Opacity);
        Assert.Equal("Rocks", saved.Groups[0].Name);
    }

    [Fact]
    public void A_toggle_changed_here_wins_over_the_engines()
    {
        var working = new Profile { Thumbnails = { PauseLivePreviews = true } };
        var saved = new Profile();
        var file = new Profile { Clients = { RestorePositions = true } };

        EditingSession.MergeEngineChanges(working, saved, file);

        Assert.True(working.Thumbnails.PauseLivePreviews);
        Assert.True(working.Clients.RestorePositions);
    }

    [Fact]
    public void The_stream_deck_icon_always_comes_from_the_file()
    {
        // Set from the Stream Deck while this profile had unsaved changes here
        var working = new Profile { Thumbnails = { Opacity = 40 } };
        var saved = new Profile();
        var file = new Profile { Icon = new ProfileIcon { Kind = ProfileIconKind.Symbol, Symbol = "pick" } };

        EditingSession.MergeEngineChanges(working, saved, file);

        Assert.Equal("pick", working.Icon?.Symbol);
        Assert.Equal(40, working.Thumbnails.Opacity);

        // And removed again
        EditingSession.MergeEngineChanges(working, saved, new Profile());
        Assert.Null(working.Icon);
    }

    [Fact]
    public void A_character_removed_here_isnt_brought_back_by_a_layout_save()
    {
        var saved = new Profile { Characters = { ["Alt One"] = new CharacterSettings() } };
        var working = new Profile();
        var file = new Profile { Characters = { ["Alt One"] = new CharacterSettings { Thumbnail = new PixelPoint(1, 2) } } };

        EditingSession.MergeEngineChanges(working, saved, file);

        Assert.Empty(working.Characters);
    }

    [Fact]
    public void Changes_to_another_profiles_file_are_ignored()
    {
        var session = NewSession("Mining");
        var replaced = false;
        session.WorkingCopyReplaced += (_, _) => replaced = true;

        _engine.RaiseSettingsChanged("Pvp");

        Assert.False(replaced);
    }

    [Fact]
    public void The_engine_writing_app_json_keeps_unsaved_app_wide_changes_and_takes_the_last_profile()
    {
        var session = NewSession("Mining");
        session.App.Bindings.Add(new Binding { Hotkey = Hotkey.Parse("Pause"), Action = new ToggleSuspendAction() });
        session.MarkChanged();

        _store.SaveApp(new AppSettings { LastProfile = "Mining" });
        _engine.RaiseSettingsChanged(null);

        Assert.Equal("Mining", session.App.LastProfile);
        Assert.Single(session.App.Bindings);
        Assert.True(session.IsAppDirty);
    }

    // ## Files with problems

    [Fact]
    public async Task A_profile_that_cant_be_read_is_never_saved_over()
    {
        File.WriteAllText(_store.ProfileFile("Broken"), "{ \"thumbnails\": { \"opacity\": ");
        var session = NewSession("Broken");

        Assert.NotNull(session.ProfileLoadError);
        session.Profile.Thumbnails.Opacity = 50;
        session.MarkChanged();
        Assert.False(await session.SaveAsync());

        Assert.Single(session.Problems);
        Assert.Equal("{ \"thumbnails\": { \"opacity\": ", FileText("Broken"));
    }

    [Fact]
    public async Task A_profile_with_problems_opens_so_they_can_be_fixed()
    {
        File.WriteAllText(_store.ProfileFile("Odd"), "{ \"schema\": 2, \"thumbnails\": { \"opacity\": 300 } }");
        var session = NewSession("Odd");

        Assert.Null(session.ProfileLoadError);
        Assert.Equal(300, session.Profile.Thumbnails.Opacity);

        session.Profile.Thumbnails.Opacity = 70;
        session.MarkChanged();
        Assert.True(await session.SaveAsync());
        Assert.Equal(70, _store.LoadProfile("Odd").Thumbnails.Opacity);
    }

    [Fact]
    public void Renaming_the_edited_profile_keeps_editing_it()
    {
        var session = NewSession("Mining");
        session.Profile.Thumbnails.Opacity = 33;
        session.MarkChanged();

        _store.RenameProfile("Mining", "Ore");
        session.NotifyProfileRenamed("Mining", "Ore");

        Assert.Equal("Ore", session.ProfileName);
        Assert.Equal(33, session.Profile.Thumbnails.Opacity);
        Assert.Equal(["Ore", "Pvp"], session.ProfileNames);
    }

    // ## Edits pages hold outside the working copy

    [Fact]
    public async Task Pending_edits_make_the_session_dirty_and_keep_save_from_writing()
    {
        _engine.Connect("Mining");
        var session = NewSession("Mining");
        var pending = new List<PendingEdit>();
        session.RegisterPendingEdits(() => pending);
        var before = FileText("Mining");
        Assert.False(session.IsDirty);

        session.Profile.Thumbnails.Opacity = 42;
        pending.Add(new PendingEdit("Something isn't finished.", IsAppWide: false));
        pending.Add(new PendingEdit("Nor is this.", IsAppWide: true));
        session.MarkChanged();

        Assert.True(session.IsProfileDirty);
        Assert.True(session.IsAppDirty);
        Assert.False(await session.SaveAsync());
        Assert.Equal(["Something isn't finished.", "App-wide: Nor is this."], session.Problems);
        Assert.Equal(before, FileText("Mining"));
        Assert.Equal(0, _engine.Reloads);

        // Finishing them clears the list and lets Save write
        pending.Clear();
        session.MarkChanged();
        Assert.False(session.HasProblems);
        Assert.False(session.IsAppDirty);
        Assert.True(await session.SaveAsync());
        Assert.Equal(42, _store.LoadProfile("Mining").Thumbnails.Opacity);
    }

    [Fact]
    public async Task Pending_edits_alone_are_unsaved_changes_for_closing_and_switching()
    {
        var session = NewSession("Mining");
        var pending = new List<PendingEdit> { new("A binding has no hotkey yet.", IsAppWide: false) };
        var registration = session.RegisterPendingEdits(() => pending);
        Assert.True(session.IsDirty);

        _prompts.Answer = UnsavedChangesChoice.Cancel;
        Assert.False(await session.ConfirmCloseAsync());
        Assert.False(await session.OpenProfileAsync("Pvp"));
        Assert.Equal("Mining", session.ProfileName);

        // Choosing Save can't save them, so the window stays and the problem is listed
        _prompts.Answer = UnsavedChangesChoice.Save;
        Assert.False(await session.ConfirmCloseAsync());
        Assert.Equal(["A binding has no hotkey yet."], session.Problems);
        Assert.Equal(3, _prompts.Asked);

        registration.Dispose();
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void A_page_that_drops_its_pending_edits_when_the_working_copy_is_replaced_is_clean_after()
    {
        var session = NewSession("Mining");
        var pending = new List<PendingEdit> { new("Unfinished.", IsAppWide: false) };
        session.RegisterPendingEdits(() => pending);
        session.WorkingCopyReplaced += (_, e) =>
        {
            if (e.Reason is WorkingCopyChange.Loaded or WorkingCopyChange.Discarded)
                pending.Clear();
        };
        Assert.True(session.IsDirty);

        session.Discard();

        Assert.False(session.IsDirty);
    }

    // ## Changes written at once

    [Fact]
    public async Task Apply_and_write_changes_app_json_and_keeps_the_unsaved_app_wide_changes()
    {
        _engine.Connect("Pvp");
        var session = NewSession("Mining");
        session.App.Bindings.Add(new Binding { Hotkey = Hotkey.Parse("F12"), Action = new MinimizeAllAction() });
        session.Profile.Thumbnails.Opacity = 21;
        session.MarkChanged();
        WorkingCopyReplacedEventArgs? replaced = null;
        session.WorkingCopyReplaced += (_, e) => replaced = e;

        var written = await session.ApplyAndWriteAsync(appChange: a => a.Bindings.Add(new Binding { Hotkey = Hotkey.Parse("Ctrl + Alt + S"), Action = new ToggleSuspendAction() }));

        Assert.True(written);
        // The file has only the change
        Assert.Equal(["Ctrl + Alt + S"], _store.LoadApp().Bindings.Select(b => b.Hotkey.ToString()));
        // The working copy has both, and only the user's own binding is still unsaved
        Assert.Equal(["F12", "Ctrl + Alt + S"], session.App.Bindings.Select(b => b.Hotkey.ToString()));
        Assert.True(session.IsAppDirty);
        Assert.True(session.IsProfileDirty);
        Assert.Equal(1, _engine.Reloads);
        Assert.Equal(WorkingCopyChange.Applied, replaced?.Reason);
        Assert.True(replaced?.App);

        // Saving now writes both, and discarding afterwards would have kept the change
        Assert.True(await session.SaveAsync());
        Assert.Equal(2, _store.LoadApp().Bindings.Count);
    }

    [Fact]
    public async Task Apply_and_write_without_unsaved_changes_leaves_nothing_unsaved()
    {
        var session = NewSession("Mining");

        Assert.True(await session.ApplyAndWriteAsync(
            profileChange: p => p.Groups[0].Name = "Ore",
            appChange: a => a.LastProfile = "Mining"));

        Assert.False(session.IsDirty);
        Assert.Equal("Ore", session.Profile.Groups[0].Name);
        Assert.Equal("Ore", _store.LoadProfile("Mining").Groups[0].Name);
        Assert.Equal("Mining", _store.LoadApp().LastProfile);
        Assert.Equal("Mining", session.App.LastProfile);
        // Without the engine nothing is reloaded
        Assert.Equal(0, _engine.Reloads);
    }

    [Fact]
    public async Task Apply_and_write_to_the_edited_profile_keeps_its_unsaved_changes()
    {
        _engine.Connect("Mining");
        var session = NewSession("Mining");
        session.Profile.Thumbnails.Opacity = 11;
        session.MarkChanged();

        Assert.True(await session.ApplyAndWriteAsync(profileChange: p => p.Groups[0].Name = "Ore"));

        var file = _store.LoadProfile("Mining");
        Assert.Equal("Ore", file.Groups[0].Name);
        Assert.NotEqual(11, file.Thumbnails.Opacity);
        Assert.Equal("Ore", session.Profile.Groups[0].Name);
        Assert.Equal(11, session.Profile.Thumbnails.Opacity);
        Assert.True(session.IsProfileDirty);
        Assert.False(session.IsAppDirty);
        // The engine uses the profile, so it reloads
        Assert.Equal(1, _engine.Reloads);

        // Discard goes back to the file, change included
        session.Discard();
        Assert.Equal("Ore", session.Profile.Groups[0].Name);
        Assert.False(session.IsDirty);
    }

    [Fact]
    public async Task Apply_and_write_takes_what_the_engine_wrote_since()
    {
        var session = NewSession("Mining");
        // The engine remembered another profile, and its event hasn't arrived yet
        var app = _store.LoadApp();
        app.LastProfile = "Mining";
        _store.SaveApp(app);

        Assert.True(await session.ApplyAndWriteAsync(appChange: a => a.Bindings.Add(new Binding { Hotkey = Hotkey.Parse("F7"), Action = new ToggleSuspendAction() })));

        Assert.Equal("Mining", _store.LoadApp().LastProfile);
        Assert.Equal("Mining", session.App.LastProfile);
        Assert.False(session.IsDirty);
    }

    [Fact]
    public async Task Apply_and_write_never_writes_over_a_file_that_cant_be_read()
    {
        File.WriteAllText(_store.ProfileFile("Broken"), "{ \"thumbnails\": ");
        var session = NewSession("Broken");

        Assert.False(await session.ApplyAndWriteAsync(profileChange: p => p.Thumbnails.Opacity = 12));

        Assert.Equal("{ \"thumbnails\": ", FileText("Broken"));
        Assert.Equal(12, session.Profile.Thumbnails.Opacity);
        Assert.True(session.IsProfileDirty);
    }

    // ## Fakes

    private sealed class FakeEngine : ObservableObject, IEngineConnection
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

        public int Reloads { get; private set; }
        public string? ReloadError { get; set; }

        public event EventHandler<string?>? SettingsChanged;
        public event EventHandler<LayoutTarget>? LayoutChanged;
        public event EventHandler? Exiting { add { } remove { } }

        public void Connect(string profile)
        {
            IsConnected = true;
            CurrentProfile = profile;
        }

        public void Disconnect()
        {
            IsConnected = false;
            CurrentProfile = null;
        }

        public void SetCurrent(string profile) => CurrentProfile = profile;

        public void RaiseSettingsChanged(string? profile) => SettingsChanged?.Invoke(this, profile);

        public void RaiseLayoutChanged(LayoutTarget target) => LayoutChanged?.Invoke(this, target);

        public Task RefreshAsync() => Task.CompletedTask;

        public Task<string?> SwitchProfileAsync(string profile, bool restoreClients = true) => Task.FromResult<string?>(null);

        public Task<string?> ReloadAsync()
        {
            Reloads++;
            return Task.FromResult(ReloadError);
        }

        public Task<LayoutResult> LayoutAsync(LayoutTarget target, LayoutOperation operation) => Task.FromResult(new LayoutResult(null, false));

        public Task<RecordResult> RecordHotkeyAsync(TimeSpan timeout, PixelRect? stopArea = null) => Task.FromResult(new RecordResult(null, null));

        public Task CancelRecordAsync() => Task.CompletedTask;

        public Task<string?> RunActionAsync(BindingAction action) => Task.FromResult<string?>(null);
    }

    private sealed class FakePrompts : IPromptService
    {
        public UnsavedChangesChoice Answer { get; set; } = UnsavedChangesChoice.Cancel;
        public int Asked { get; private set; }

        public Task<UnsavedChangesChoice> AskUnsavedChangesAsync(string message)
        {
            Asked++;
            return Task.FromResult(Answer);
        }

        public bool ConfirmAnswer { get; set; } = true;
        /// <summary>When set, the next question waits for it (a dialog still open).</summary>
        public TaskCompletionSource<bool>? PendingConfirm { get; set; }
        public int Confirms { get; private set; }
        public string? LastConfirm { get; private set; }

        public Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK", bool destructive = false, string cancelText = "Cancel")
        {
            Confirms++;
            LastConfirm = message;
            if (PendingConfirm is { } pending)
            {
                PendingConfirm = null;
                return pending.Task;
            }
            return Task.FromResult(ConfirmAnswer);
        }

        public Task ShowMessageAsync(string title, string message, bool error = false) => Task.CompletedTask;

        public Task<string?> AskTextAsync(string title, string message, string initialText = "", Func<string, string?>? validate = null, string confirmText = "OK", IReadOnlyList<string>? suggestions = null) =>
            Task.FromResult<string?>(null);
    }
}
