using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using Kaos.Core.Hotkeys;
using Kaos.Core.Settings;
using Kaos.Settings.Editing;
using Kaos.Settings.Shell;

namespace Kaos.Settings.Pages.AppWide;

/// <summary>
/// The App settings page: settings in app.json, which apply whichever profile is loaded, and the settings
/// and log folders. Add an app-wide setting as a property reading and writing
/// <see cref="PageViewModelBase.App"/> (or a <see cref="HotkeySlot"/> with isAppWide), and a row in the page.
/// </summary>
/// <remarks>
/// The log folder is app.json's <c>logFolder</c>, an edit saved like any other. The settings folder is
/// changed at once: after a confirm, only the pointer file in the default folder is written
/// (<see cref="SettingsLocation"/>; no settings file is copied, moved or deleted), and the engine and this
/// window restart on it. A folder without settings starts with the defaults.
/// </remarks>
public sealed class AppSettingsPageViewModel : PageViewModelBase
{
    private readonly IFolderActions _folders;
    private readonly string _defaultRoot;

    public AppSettingsPageViewModel(PageContext context) : this(context, new FolderActions(), SettingsStore.DefaultRoot) { }

    /// <param name="folders">The folder dialog, Explorer and restart (tests replace them).</param>
    /// <param name="defaultRoot">The default settings folder, where the pointer file goes (tests use a temporary one).</param>
    public AppSettingsPageViewModel(PageContext context, IFolderActions folders, string defaultRoot) : base(context)
    {
        _folders = folders;
        _defaultRoot = defaultRoot;
        SuspendHotkey = new(context.Session, isAppWide: true, () => new ToggleSuspendAction());
        OpenSettingsFolderCommand = new AsyncRelayCommand(() => OpenAsync(SettingsFolder));
        ChangeSettingsFolderCommand = new AsyncRelayCommand(ChangeSettingsFolderAsync, () => CanMoveSettings);
        ResetSettingsFolderCommand = new AsyncRelayCommand(() => MoveSettingsAsync(_defaultRoot), () => CanMoveSettings && !IsDefaultSettingsFolder);
        OpenLogFolderCommand = new AsyncRelayCommand(() => OpenAsync(LogFolder));
        ChangeLogFolderCommand = new RelayCommand(ChangeLogFolder);
        ResetLogFolderCommand = new RelayCommand(() => SetLogFolder(null), () => App.LogFolder is not null);
        Session.PropertyChanged += OnSessionPropertyChanged;
    }

    /// <summary>The app-wide hotkey that turns all hotkeys off and on again; it keeps working while they're off.</summary>
    public HotkeySlot SuspendHotkey { get; }

    // ## Settings folder

    public string SettingsFolder => Context.Store.Root;

    public bool IsDefaultSettingsFolder => SettingsLocation.SameFolder(SettingsFolder, _defaultRoot);

    /// <summary>
    /// Moving needs no unsaved changes (the restart would lose them), and isn't offered for a folder given
    /// with --settings-root, which the pointer file doesn't change.
    /// </summary>
    public bool CanMoveSettings => !Context.Options.IsTestInstance && !Session.IsDirty;

    /// <summary>Why the settings folder can't be changed now, for the buttons' tooltip; null when it can.</summary>
    public string? SettingsFolderLocked =>
        Context.Options.IsTestInstance ? "Set with --settings-root"
        : Session.IsDirty ? "Save or cancel your changes first"
        : null;

    public IAsyncRelayCommand OpenSettingsFolderCommand { get; }
    public IAsyncRelayCommand ChangeSettingsFolderCommand { get; }
    public IAsyncRelayCommand ResetSettingsFolderCommand { get; }

    private async Task ChangeSettingsFolderAsync()
    {
        if (_folders.PickFolder("Settings folder", SettingsFolder) is { } folder)
            await MoveSettingsAsync(folder);
    }

    /// <summary>Points the settings at another folder and restarts on it, after asking. Nothing is copied.</summary>
    public async Task MoveSettingsAsync(string folder)
    {
        if (!CanMoveSettings || string.IsNullOrWhiteSpace(folder))
            return;
        string target;
        try
        {
            target = Path.GetFullPath(folder);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            await Prompts.ShowMessageAsync("Settings folder", $"{folder} can't be used: {e.Message}", error: true);
            return;
        }
        if (SettingsLocation.SameFolder(target, SettingsFolder))
            return;

        var message = SettingsLocation.ContainsSettings(target)
            ? $"Use the settings in {target}? KAOS Manager restarts."
            : $"Use {target}? It has no settings, so KAOS Manager restarts with the defaults.";
        if (!await Prompts.ConfirmAsync("Settings folder", message, "Use"))
            return;

        try
        {
            // The pointer is only followed to a folder that exists
            Directory.CreateDirectory(target);
            SettingsLocation.WritePointer(_defaultRoot, target);
            AppLog.Info($"Settings folder is now {target}.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            AppLog.Warn($"Changing the settings folder to {target} failed: {e.Message}");
            await Prompts.ShowMessageAsync("Settings folder", $"{target} can't be used: {e.Message}", error: true);
            return;
        }
        _folders.Restart(restartEngine: Engine.IsConnected);
    }

    // ## Log folder

    /// <summary>The log folder app.json asks for (both logs move there when it is saved), or the default one.</summary>
    public string LogFolder => App.LogFolder ?? SettingsLocation.DefaultLogFolder;

    public IAsyncRelayCommand OpenLogFolderCommand { get; }
    public IRelayCommand ChangeLogFolderCommand { get; }
    public IRelayCommand ResetLogFolderCommand { get; }

    private void ChangeLogFolder()
    {
        if (_folders.PickFolder("Log folder", LogFolder) is { } folder)
            SetLogFolder(folder);
    }

    /// <summary>Sets app.json's log folder; the default folder (or null) is written as nothing.</summary>
    public void SetLogFolder(string? folder)
    {
        var value = folder is null || SettingsLocation.SameFolder(folder, SettingsLocation.DefaultLogFolder) ? null : Path.GetFullPath(folder);
        if (SetModel(App.LogFolder, value, v => App.LogFolder = v, nameof(LogFolder)))
            ResetLogFolderCommand.NotifyCanExecuteChanged();
    }

    // ## Both

    private async Task OpenAsync(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            _folders.OpenFolder(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException)
        {
            AppLog.Warn($"Could not open {folder}: {e.Message}");
            await Prompts.ShowMessageAsync("Open folder", $"{folder} can't be opened: {e.Message}", error: true);
        }
    }

    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EditingSession.IsDirty) or null or "")
        {
            OnPropertyChanged(nameof(CanMoveSettings));
            OnPropertyChanged(nameof(SettingsFolderLocked));
            ChangeSettingsFolderCommand.NotifyCanExecuteChanged();
            ResetSettingsFolderCommand.NotifyCanExecuteChanged();
        }
    }

    protected override void OnWorkingCopyReplaced(WorkingCopyReplacedEventArgs e)
    {
        base.OnWorkingCopyReplaced(e);
        ResetLogFolderCommand.NotifyCanExecuteChanged();
    }
}
