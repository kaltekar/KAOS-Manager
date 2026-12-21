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
/// The settings folder's pointer file, the log folder in app.json, the
/// App settings page's folder rows, and the checks on characters' typed positions. All in temporary folders:
/// the real default folder is never touched.
/// </summary>
public sealed class FoldersTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "KaosFolderTests-" + Guid.NewGuid().ToString("N"));

    public FoldersTests() => Directory.CreateDirectory(_temp);

    public void Dispose()
    {
        if (Directory.Exists(_temp))
            Directory.Delete(_temp, recursive: true);
    }

    private string Folder(string name) => Path.Combine(_temp, name);

    private static void SaveSettings(string root, params string[] profiles)
    {
        var store = new SettingsStore(root);
        store.SaveApp(new AppSettings { LastProfile = profiles.FirstOrDefault() ?? "Default" });
        foreach (var name in profiles)
            store.SaveProfile(name, new Profile { Clients = { MinimizeDelayMs = name.Length } });
    }

    // ## The pointer file

    [Fact]
    public void Without_a_pointer_the_default_folder_is_used()
    {
        var root = Folder("default");

        Assert.Equal(root, SettingsLocation.Resolve(root, out var note));
        Assert.Null(note);
    }

    [Fact]
    public void A_pointer_moves_the_settings_and_clearing_it_brings_them_back()
    {
        var root = Folder("default");
        var moved = Folder("elsewhere");
        Directory.CreateDirectory(moved);

        SettingsLocation.WritePointer(root, moved);
        Assert.Equal(moved, SettingsLocation.Resolve(root, out var note));
        Assert.Null(note);
        Assert.Contains("settingsFolder", File.ReadAllText(SettingsLocation.PointerFile(root)));

        SettingsLocation.WritePointer(root, null);
        Assert.False(File.Exists(SettingsLocation.PointerFile(root)));
        Assert.Equal(root, SettingsLocation.Resolve(root, out _));

        // Pointing at the default folder itself is no pointer at all
        SettingsLocation.WritePointer(root, moved);
        SettingsLocation.WritePointer(root, root + Path.DirectorySeparatorChar);
        Assert.False(File.Exists(SettingsLocation.PointerFile(root)));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{ \"settingsFolder\": 3 }")]
    [InlineData("{ \"settingsFolder\": \"relative\\\\path\" }")]
    [InlineData("[]")]
    public void A_pointer_that_cant_be_used_falls_back_to_the_default_with_a_note(string content)
    {
        var root = Folder("default");
        Directory.CreateDirectory(root);
        File.WriteAllText(SettingsLocation.PointerFile(root), content);

        Assert.Equal(root, SettingsLocation.Resolve(root, out var note));
        Assert.NotNull(note);
    }

    [Fact]
    public void A_pointer_to_a_missing_folder_falls_back_to_the_default()
    {
        var root = Folder("default");
        SettingsLocation.WritePointer(root, Folder("unplugged drive"));

        Assert.Equal(root, SettingsLocation.Resolve(root, out var note));
        Assert.Contains("doesn't exist", note);
    }

    // ## The log folder

    [Fact]
    public void The_log_folder_comes_from_app_json_and_is_written_only_when_set()
    {
        var root = Folder("settings");
        var store = new SettingsStore(root);
        store.SaveApp(new AppSettings());
        Assert.DoesNotContain("logFolder", File.ReadAllText(store.AppFile));
        Assert.Equal(SettingsLocation.DefaultLogFolder, SettingsLocation.LogFolder(root));

        var logs = Folder("logs");
        store.SaveApp(new AppSettings { LogFolder = logs });
        Assert.Equal(logs, SettingsLocation.LogFolder(root));

        // An app.json that can't be read leaves the logs in the default folder
        File.WriteAllText(store.AppFile, "{ broken");
        Assert.Equal(SettingsLocation.DefaultLogFolder, SettingsLocation.LogFolder(root));
    }

    [Fact]
    public void A_saved_log_folder_is_used_at_once()
    {
        Assert.Equal(SettingsLocation.DefaultLogFolder, SettingsLocation.LogFolder(new AppSettings()));
        Assert.Equal(SettingsLocation.DefaultLogFolder, SettingsLocation.LogFolder(new AppSettings { LogFolder = "relative" }));

        var first = Folder("logs1");
        var second = Folder("logs2");
        Assert.Null(AppLog.Init(first));
        try
        {
            AppLog.Follow(SettingsLocation.LogFolder(new AppSettings { LogFolder = second }));
            Assert.Equal(second, AppLog.Directory);
            Assert.Contains("Log continued from " + first, File.ReadAllText(Path.Combine(second, "settings.log")));
            Assert.Contains("The log continues in " + second, File.ReadAllText(Path.Combine(first, "settings.log")));
        }
        finally
        {
            AppLog.Stop();
        }
    }

    // ## Typed positions

    [Fact]
    public void A_character_position_needs_a_size()
    {
        var profile = new Profile();
        profile.Characters["Alt One"] = new CharacterSettings { ThumbnailSize = new PixelSize(0, 10), Window = new WindowPlacement(0, 0, 10, -1, false) };

        var problems = profile.Validate();

        Assert.Contains(problems, p => p.Contains("thumbnail of Alt One"));
        Assert.Contains(problems, p => p.Contains("window of Alt One"));

        profile.Characters.Clear();
        profile.Thumbnails.Size = new PixelSize(10, 0);
        Assert.Contains(profile.Validate(), p => p.Contains("thumbnails.size"));
    }

    // ## The App settings page

    private (AppSettingsPageViewModel Page, EditingSession Session, Folders Folders, Prompts Prompts, Engine Engine) NewPage(
        string defaultRoot, string? settingsRoot = null, bool testInstance = false)
    {
        var store = new SettingsStore(settingsRoot ?? defaultRoot);
        if (store.ListProfiles().Count == 0)
            SaveSettings(store.Root, "Mining");
        var engine = new Engine();
        var prompts = new Prompts();
        var session = new EditingSession(store, engine, prompts, "Mining");
        var options = new AppOptions(testInstance ? store.Root : null, null);
        var context = new PageContext(session, engine, prompts, store, options, _ => { });
        var folders = new Folders();
        return (new AppSettingsPageViewModel(context, folders, defaultRoot), session, folders, prompts, engine);
    }

    [Fact]
    public async Task Changing_to_an_empty_folder_copies_nothing_points_there_and_restarts()
    {
        var root = Folder("default");
        var target = Folder("new home");
        Directory.CreateDirectory(target);
        var (page, _, folders, prompts, engine) = NewPage(root);
        Assert.True(page.IsDefaultSettingsFolder);
        Assert.False(page.ResetSettingsFolderCommand.CanExecute(null));
        engine.Connected = true;
        var before = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order().ToArray();

        folders.Picks.Enqueue(target);
        await page.ChangeSettingsFolderCommand.ExecuteAsync(null);

        Assert.Contains("no settings", prompts.LastMessage);
        // Nothing is copied: the programs start with the defaults there
        Assert.Empty(Directory.GetFileSystemEntries(target));
        Assert.Equal(target, SettingsLocation.Resolve(root, out _));
        Assert.Equal([true], folders.Restarts);
        // The old files stay as they were; only the pointer file is new
        var after = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order().ToArray();
        Assert.Equal(before.Append(SettingsLocation.PointerFile(root)).Order(), after);
    }

    [Fact]
    public async Task Changing_to_a_folder_with_settings_uses_them_as_they_are()
    {
        var root = Folder("default");
        var target = Folder("existing");
        SaveSettings(target, "Theirs");
        var before = Directory.GetFiles(target, "*", SearchOption.AllDirectories).Order().ToArray();
        var (page, _, folders, prompts, _) = NewPage(root);

        await page.MoveSettingsAsync(target);

        Assert.Contains("Use the settings in", prompts.LastMessage);
        Assert.Equal(before, Directory.GetFiles(target, "*", SearchOption.AllDirectories).Order().ToArray());
        Assert.Equal(target, SettingsLocation.Resolve(root, out _));
        Assert.Equal([false], folders.Restarts);
    }

    [Fact]
    public async Task Changing_to_a_folder_that_isnt_there_yet_makes_it_so_the_pointer_is_followed()
    {
        var root = Folder("default");
        var target = Folder("later");
        var (page, _, folders, _, _) = NewPage(root);

        await page.MoveSettingsAsync(target);

        Assert.True(Directory.Exists(target));
        Assert.Empty(Directory.GetFileSystemEntries(target));
        Assert.Equal(target, SettingsLocation.Resolve(root, out _));
        Assert.Single(folders.Restarts);
    }

    [Fact]
    public async Task Saying_no_or_cancelling_the_picker_changes_nothing()
    {
        var root = Folder("default");
        var (page, _, folders, prompts, _) = NewPage(root);

        await page.ChangeSettingsFolderCommand.ExecuteAsync(null); // picker cancelled
        prompts.ConfirmAnswer = false;
        await page.MoveSettingsAsync(Folder("other"));

        Assert.False(File.Exists(SettingsLocation.PointerFile(root)));
        Assert.False(Directory.Exists(Folder("other")));
        Assert.Empty(folders.Restarts);
    }

    [Fact]
    public async Task Resetting_points_back_at_the_default_folder()
    {
        var root = Folder("default");
        var moved = Folder("moved");
        SaveSettings(root, "Mining");
        SaveSettings(moved, "Mining");
        SettingsLocation.WritePointer(root, moved);
        var (page, _, folders, _, _) = NewPage(root, settingsRoot: moved);
        Assert.False(page.IsDefaultSettingsFolder);
        Assert.True(page.ResetSettingsFolderCommand.CanExecute(null));

        await page.ResetSettingsFolderCommand.ExecuteAsync(null);

        Assert.False(File.Exists(SettingsLocation.PointerFile(root)));
        Assert.Single(folders.Restarts);
    }

    [Fact]
    public void The_settings_folder_stays_put_with_unsaved_changes_or_a_command_line_folder()
    {
        var (page, session, _, _, _) = NewPage(Folder("default"));
        Assert.True(page.CanMoveSettings);
        Assert.Null(page.SettingsFolderLocked);

        session.Profile.Clients.AlwaysMaximize = true;
        session.MarkChanged();
        Assert.False(page.ChangeSettingsFolderCommand.CanExecute(null));
        Assert.Contains("Save", page.SettingsFolderLocked);

        var test = NewPage(Folder("default2"), testInstance: true).Page;
        Assert.False(test.CanMoveSettings);
        Assert.Contains("--settings-root", test.SettingsFolderLocked);
    }

    [Fact]
    public void The_log_folder_is_an_app_json_edit_and_resets_to_nothing()
    {
        var (page, session, folders, _, _) = NewPage(Folder("default"));
        Assert.Equal(SettingsLocation.DefaultLogFolder, page.LogFolder);
        Assert.False(page.ResetLogFolderCommand.CanExecute(null));

        var logs = Folder("logs");
        folders.Picks.Enqueue(logs);
        page.ChangeLogFolderCommand.Execute(null);

        Assert.Equal(logs, session.App.LogFolder);
        Assert.Equal(logs, page.LogFolder);
        Assert.True(session.IsAppDirty);
        Assert.True(page.ResetLogFolderCommand.CanExecute(null));

        page.ResetLogFolderCommand.Execute(null);
        Assert.Null(session.App.LogFolder);
        Assert.False(session.IsAppDirty);

        // Picking the default folder is the same as no folder
        page.SetLogFolder(SettingsLocation.DefaultLogFolder);
        Assert.Null(session.App.LogFolder);
    }

    [Fact]
    public async Task Open_makes_the_folder_and_shows_it()
    {
        var (page, _, folders, _, _) = NewPage(Folder("default"));
        var logs = Folder("logs to open");
        page.SetLogFolder(logs);

        await page.OpenLogFolderCommand.ExecuteAsync(null);
        await page.OpenSettingsFolderCommand.ExecuteAsync(null);

        Assert.True(Directory.Exists(logs));
        Assert.Equal([logs, page.SettingsFolder], folders.Opened);
    }

    // ## Test doubles

    private sealed class Folders : IFolderActions
    {
        public Queue<string> Picks { get; } = new();
        public List<string> Opened { get; } = [];
        public List<bool> Restarts { get; } = [];

        public string? PickFolder(string title, string initialFolder) => Picks.TryDequeue(out var folder) ? folder : null;

        public void OpenFolder(string folder) => Opened.Add(folder);

        public void Restart(bool restartEngine) => Restarts.Add(restartEngine);
    }

    private sealed class Engine : ObservableObject, IEngineConnection
    {
        public bool Connected { get; set; }
        public bool IsConnected => Connected;
        public string EngineVersion => "1.0";
        public string? CurrentProfile => Connected ? "Mining" : null;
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

    private sealed class Prompts : IPromptService
    {
        public bool ConfirmAnswer { get; set; } = true;
        public string LastMessage { get; private set; } = "";

        public Task<UnsavedChangesChoice> AskUnsavedChangesAsync(string message) => Task.FromResult(UnsavedChangesChoice.Cancel);

        public Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK", bool destructive = false, string cancelText = "Cancel")
        {
            LastMessage = message;
            return Task.FromResult(ConfirmAnswer);
        }

        public Task ShowMessageAsync(string title, string message, bool error = false)
        {
            LastMessage = message;
            return Task.CompletedTask;
        }

        public Task<string?> AskTextAsync(string title, string message, string initialText = "", Func<string, string?>? validate = null, string confirmText = "OK", IReadOnlyList<string>? suggestions = null) =>
            Task.FromResult<string?>(null);
    }
}
