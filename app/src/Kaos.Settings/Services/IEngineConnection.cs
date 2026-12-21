using System.ComponentModel;
using Kaos.Core.Hotkeys;
using Kaos.Core.Protocol;
using Kaos.Core.Settings;

namespace Kaos.Settings.Services;

/// <summary>The result of a layout request: an error message, or for a query whether the layout moved.</summary>
public readonly record struct LayoutResult(string? Error, bool Changed);

/// <summary>The result of recording a hotkey: the combination, nothing (cancelled or timed out), or an error message.</summary>
public readonly record struct RecordResult(Hotkey? Hotkey, string? Error);

/// <summary>
/// The settings app's view of the engine. Properties change and events are raised on the UI thread, so
/// pages can bind to them directly. Every request returns an error message (or null when it worked)
/// rather than throwing; while the engine isn't running the message says so.
/// </summary>
public interface IEngineConnection : INotifyPropertyChanged
{
    /// <summary>Connected to a running engine.</summary>
    bool IsConnected { get; }

    /// <summary>The engine's version, empty while not connected.</summary>
    string EngineVersion { get; }

    /// <summary>The engine's current profile, or null while not connected.</summary>
    string? CurrentProfile { get; }

    /// <summary>The profiles the engine knows, as of the last state update. Empty while not connected.</summary>
    IReadOnlyList<string> Profiles { get; }

    /// <summary>Characters logged in on a running client, sorted. Empty while not connected.</summary>
    IReadOnlyList<string> OnlineCharacters { get; }

    bool Suspended { get; }

    bool PreviewsPaused { get; }

    /// <summary>A few words for the window: whether the engine runs.</summary>
    string StatusText { get; }

    /// <summary>The engine wrote a settings file (a layout save): the profile's name, or null for app.json.</summary>
    event EventHandler<string?>? SettingsChanged;

    /// <summary>The thumbnails or clients were moved, saved or reverted.</summary>
    event EventHandler<LayoutTarget>? LayoutChanged;

    /// <summary>The engine is exiting at the user's request (the tray's Exit).</summary>
    event EventHandler? Exiting;

    /// <summary>Asks the engine for its state again (after creating or renaming profiles, say).</summary>
    Task RefreshAsync();

    /// <summary>Makes the engine use another profile.</summary>
    /// <param name="restoreClients">Move the clients to the profile's saved window positions, as a switch normally does. False keeps them where they are (after renaming the profile in use, say).</param>
    Task<string?> SwitchProfileAsync(string profile, bool restoreClients = true);

    /// <summary>Tells the engine to read its settings files again.</summary>
    Task<string?> ReloadAsync();

    Task<LayoutResult> LayoutAsync(LayoutTarget target, LayoutOperation operation);

    /// <summary>
    /// Waits for the user to press a combination; the engine keeps it from other programs. Ends with no
    /// hotkey after Escape, a left click in <paramref name="stopArea"/> (screen pixels), <see cref="CancelRecordAsync"/> or the timeout.
    /// </summary>
    Task<RecordResult> RecordHotkeyAsync(TimeSpan timeout, PixelRect? stopArea = null);

    Task CancelRecordAsync();

    Task<string?> RunActionAsync(BindingAction action);
}
