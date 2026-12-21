using CommunityToolkit.Mvvm.ComponentModel;
using Kaos.Core.Hotkeys;
using Kaos.Core.Protocol;
using Kaos.Core.Settings;
using Kaos.Settings;
using Kaos.Settings.Editing;
using Kaos.Settings.Pages.AppWide;
using Kaos.Settings.Services;
using Kaos.Settings.Shell;

namespace Kaos.Tests;

/// <summary>
/// Hotkeys edited where they apply (<see cref="HotkeySlot"/>), the checks across the profile and app.json,
/// and the App settings page. Test files in a temp folder; names are made up.
/// </summary>
public sealed class HotkeySlotTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "KaosTests-" + Guid.NewGuid().ToString("N"));
    private readonly SettingsStore _store;
    private readonly FakeEngine _engine = new();
    private readonly FakePrompts _prompts = new();

    public HotkeySlotTests()
    {
        _store = new SettingsStore(_root);
        _store.SaveProfile("Mining", new Profile
        {
            Groups = [new CharacterGroup { Name = "Miners", Characters = ["Alt One", "Alt Two"] }],
            Bindings =
            [
                new Binding { Hotkey = Hotkey.Parse("F21"), Action = new CycleGroupAction { Group = "Miners" } },
                new Binding { Hotkey = Hotkey.Parse("F22"), Action = new CycleGroupAction { Group = "Miners", Direction = CycleDirection.Back } },
            ],
        });
        _store.SaveApp(new AppSettings
        {
            LastProfile = "Mining",
            Bindings = [new Binding { Hotkey = Hotkey.Parse("Pause"), Action = new ToggleSuspendAction() }],
        });
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private EditingSession NewSession() => new(_store, _engine, _prompts, "Mining");

    private static HotkeySlot Slot(EditingSession session, BindingAction target, bool isAppWide = false) => new(session, isAppWide, () => target);

    private static string[] Hotkeys(List<Binding> bindings) => bindings.Select(b => b.Hotkey.ToString()).ToArray();

    // ## Editing "the binding for X"

    [Fact]
    public void Shows_the_binding_for_its_target()
    {
        var session = NewSession();

        Assert.Equal("F22", Slot(session, new CycleGroupAction { Group = "MINERS", Direction = CycleDirection.Back }).Hotkey?.ToString());
        Assert.Null(Slot(session, new CycleGroupAction { Group = "Scouts" }).Hotkey);
        Assert.Equal("Pause", Slot(session, new ToggleSuspendAction(), isAppWide: true).Hotkey?.ToString());
        // The profile has no suspend binding of its own
        Assert.Null(Slot(session, new ToggleSuspendAction()).Hotkey);
    }

    [Fact]
    public void Setting_a_hotkey_adds_a_binding_with_defaults_and_clearing_removes_it()
    {
        var session = NewSession();
        var slot = Slot(session, new MinimizeAllAction());
        Assert.False(slot.ClearCommand.CanExecute(null));

        slot.Hotkey = Hotkey.Parse("Ctrl + M");

        var added = session.Profile.Bindings[^1];
        Assert.IsType<MinimizeAllAction>(added.Action);
        Assert.Null(added.When);
        Assert.False(added.AllowExtraModifiers);
        Assert.False(added.BlockHeldKeys);
        Assert.True(session.IsProfileDirty);
        Assert.False(session.IsAppDirty);
        Assert.True(slot.ClearCommand.CanExecute(null));

        slot.ClearCommand.Execute(null);

        Assert.Null(slot.Hotkey);
        Assert.Equal(["F21", "F22"], Hotkeys(session.Profile.Bindings));
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void Changing_the_hotkey_changes_the_binding_and_keeps_its_options()
    {
        var session = NewSession();
        session.Profile.Bindings[0].When = HotkeyCondition.Always;
        session.Profile.Bindings[0].BlockHeldKeys = true;
        var slot = Slot(session, new CycleGroupAction { Group = "Miners" });

        slot.Hotkey = Hotkey.Parse("CapsLock + 1");

        var binding = session.Profile.Bindings[0];
        Assert.Equal("CapsLock + 1", binding.Hotkey.ToString());
        Assert.Equal(HotkeyCondition.Always, binding.When);
        Assert.True(binding.BlockHeldKeys);
        Assert.Equal(2, session.Profile.Bindings.Count);
    }

    [Fact]
    public void The_hotkey_keeps_the_order_it_was_typed_in()
    {
        var session = NewSession();
        var slot = Slot(session, new CycleGroupAction { Group = "Miners" });
        slot.Hotkey = Hotkey.Parse("Ctrl + Shift + A");

        slot.Hotkey = Hotkey.Parse("Shift + Ctrl + A");

        Assert.Equal("Shift + Ctrl + A", session.Profile.Bindings[0].Hotkey.ToString());
    }

    [Fact]
    public void With_several_bindings_for_the_same_thing_the_first_is_edited_and_the_others_are_left_alone()
    {
        var session = NewSession();
        session.Profile.Bindings.Add(new Binding { Hotkey = Hotkey.Parse("F23"), Action = new CycleGroupAction { Group = "miners" } });
        session.MarkChanged();
        var slot = Slot(session, new CycleGroupAction { Group = "Miners" });
        Assert.Equal("F21", slot.Hotkey?.ToString());

        slot.Hotkey = Hotkey.Parse("F24");
        Assert.Equal(["F24", "F22", "F23"], Hotkeys(session.Profile.Bindings));

        // Cleared: the first goes, and the next one shows
        slot.Hotkey = null;
        Assert.Equal(["F22", "F23"], Hotkeys(session.Profile.Bindings));
        Assert.Equal("F23", slot.Hotkey?.ToString());
    }

    [Fact]
    public void Without_a_target_nothing_is_shown_or_changed()
    {
        var session = NewSession();
        var slot = new HotkeySlot(session, isAppWide: false, () => null);

        slot.Hotkey = Hotkey.Parse("F5");

        Assert.False(slot.IsAvailable);
        Assert.Null(slot.Hotkey);
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void A_slot_follows_discard_and_another_page_changing_the_bindings()
    {
        var session = NewSession();
        var slot = Slot(session, new CycleGroupAction { Group = "Miners" });
        var changes = 0;
        slot.PropertyChanged += (_, e) => changes += e.PropertyName == nameof(HotkeySlot.Hotkey) ? 1 : 0;

        session.Profile.Bindings[0].Hotkey = Hotkey.Parse("F9");
        session.MarkChanged();
        Assert.Equal("F9", slot.Hotkey?.ToString());

        session.Discard();
        Assert.Equal("F21", slot.Hotkey?.ToString());
        Assert.True(changes >= 2);
    }

    // ## Problems: used elsewhere, every click

    [Fact]
    public void A_hotkey_used_by_another_binding_is_a_problem_naming_where()
    {
        var session = NewSession();
        var pause = Slot(session, new TogglePausePreviewsAction());
        var suspend = Slot(session, new ToggleSuspendAction(), isAppWide: true);

        pause.Hotkey = Hotkey.Parse("F21");
        Assert.Equal("Also used by group Miners: Next", pause.Problem);

        pause.Hotkey = Hotkey.Parse("Pause");
        Assert.Equal("Also used by Suspend hotkeys", pause.Problem);
        Assert.Equal("Also used by Pause live previews", suspend.Problem);
        Assert.True(suspend.HasProblem);

        pause.Hotkey = Hotkey.Parse("F5");
        Assert.Null(pause.Problem);
        Assert.Null(suspend.Problem);
    }

    [Fact]
    public void Held_keys_in_another_order_are_the_same_hotkey()
    {
        var session = NewSession();
        var a = Slot(session, new TogglePausePreviewsAction());
        var b = Slot(session, new MinimizeAllAction());

        a.Hotkey = Hotkey.Parse("Ctrl + Shift + A");
        b.Hotkey = Hotkey.Parse("Shift + Ctrl + A");

        Assert.Equal("Also used by Minimize all", a.Problem);
        Assert.Equal("Also used by Pause live previews", b.Problem);
    }

    [Fact]
    public void A_left_or_right_mouse_button_on_its_own_is_a_problem()
    {
        var session = NewSession();
        var slot = Slot(session, new MinimizeAllAction());

        slot.Hotkey = Hotkey.Parse("LeftButton");
        Assert.Contains("every click", slot.Problem);

        slot.Hotkey = Hotkey.Parse("Ctrl + LeftButton");
        Assert.Null(slot.Problem);
        slot.Hotkey = Hotkey.Parse("XButton1");
        Assert.Null(slot.Problem);
    }

    // ## Save refuses what can't work

    [Fact]
    public async Task Save_refuses_the_same_hotkey_twice_in_the_profile()
    {
        var session = NewSession();
        var before = File.ReadAllText(_store.ProfileFile("Mining"));
        Slot(session, new MinimizeAllAction()).Hotkey = Hotkey.Parse("F21");

        Assert.False(await session.SaveAsync());

        Assert.Contains(session.Problems, p => p.Contains("F21") && p.Contains("twice"));
        Assert.Equal(before, File.ReadAllText(_store.ProfileFile("Mining")));
    }

    [Fact]
    public async Task Save_refuses_a_hotkey_in_both_the_profile_and_app_json_and_lists_it()
    {
        var session = NewSession();
        var pause = Slot(session, new TogglePausePreviewsAction());
        pause.Hotkey = Hotkey.Parse("Pause");

        Assert.False(await session.SaveAsync());

        var problem = Assert.Single(session.Problems);
        Assert.Contains("Pause live previews", problem);
        Assert.Contains("Suspend hotkeys", problem);
        Assert.DoesNotContain(_store.LoadProfile("Mining").Bindings, b => b.Action is TogglePausePreviewsAction);

        // Fixed: the problem goes as soon as it changes, and Save writes it
        pause.Hotkey = Hotkey.Parse("F5");
        Assert.Empty(session.Problems);
        Assert.True(await session.SaveAsync());
        Assert.Equal(["F21", "F22", "F5"], Hotkeys(_store.LoadProfile("Mining").Bindings));
    }

    [Fact]
    public async Task Save_refuses_an_app_wide_hotkey_the_profile_uses()
    {
        var session = NewSession();
        Slot(session, new SwitchProfileAction { Profile = "Mining" }, isAppWide: true).Hotkey = Hotkey.Parse("F22");

        Assert.True(session.IsAppDirty);
        Assert.False(session.IsProfileDirty);
        Assert.False(await session.SaveAsync());
        Assert.Contains(session.Problems, p => p.Contains("F22") && p.Contains("profile Mining: Load hotkey"));
    }

    [Fact]
    public async Task Save_refuses_a_mouse_button_on_its_own()
    {
        var session = NewSession();
        Slot(session, new MinimizeAllAction()).Hotkey = Hotkey.Parse("RightButton");

        Assert.False(await session.SaveAsync());
        Assert.Contains(session.Problems, p => p.Contains("every click"));
    }

    // ## App settings page

    [Fact]
    public void The_suspend_hotkey_is_in_app_json()
    {
        var session = NewSession();
        var context = new PageContext(session, _engine, _prompts, _store, new AppOptions(null, null), _ => { });
        var page = new AppSettingsPageViewModel(context);
        Assert.Equal("Pause", page.SuspendHotkey.Hotkey?.ToString());

        page.SuspendHotkey.Hotkey = Hotkey.Parse("Ctrl + Pause");

        Assert.Equal("Ctrl + Pause", Assert.Single(session.App.Bindings).Hotkey.ToString());
        Assert.True(session.IsAppDirty);
        Assert.False(session.IsProfileDirty);
    }

    // ## Test doubles

    private sealed class FakeEngine : ObservableObject, IEngineConnection
    {
        public bool IsConnected => false;
        public string EngineVersion => "";
        public string? CurrentProfile => null;
        public IReadOnlyList<string> Profiles => [];
        public IReadOnlyList<string> OnlineCharacters => [];
        public bool Suspended => false;
        public bool PreviewsPaused => false;
        public string StatusText => "";

        public event EventHandler<string?>? SettingsChanged { add { } remove { } }
        public event EventHandler<LayoutTarget>? LayoutChanged { add { } remove { } }
        public event EventHandler? Exiting { add { } remove { } }

        public Task RefreshAsync() => Task.CompletedTask;
        public Task<string?> SwitchProfileAsync(string profile, bool restoreClients = true) => Task.FromResult<string?>(null);
        public Task<string?> ReloadAsync() => Task.FromResult<string?>(null);
        public Task<LayoutResult> LayoutAsync(LayoutTarget target, LayoutOperation operation) => Task.FromResult(new LayoutResult(null, false));
        public Task<RecordResult> RecordHotkeyAsync(TimeSpan timeout, PixelRect? stopArea = null) => Task.FromResult(new RecordResult(null, null));
        public Task CancelRecordAsync() => Task.CompletedTask;
        public Task<string?> RunActionAsync(BindingAction action) => Task.FromResult<string?>(null);
    }

    private sealed class FakePrompts : IPromptService
    {
        public Task<UnsavedChangesChoice> AskUnsavedChangesAsync(string message) => Task.FromResult(UnsavedChangesChoice.DontSave);
        public Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK", bool destructive = false, string cancelText = "Cancel") => Task.FromResult(true);
        public Task ShowMessageAsync(string title, string message, bool error = false) => Task.CompletedTask;
        public Task<string?> AskTextAsync(string title, string message, string initialText = "", Func<string, string?>? validate = null, string confirmText = "OK", IReadOnlyList<string>? suggestions = null) =>
            Task.FromResult<string?>(null);
    }
}
