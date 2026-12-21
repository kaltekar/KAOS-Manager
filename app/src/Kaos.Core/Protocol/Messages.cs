using System.Text.Json.Serialization;
using Kaos.Core.Hotkeys;
using Kaos.Core.Settings;

namespace Kaos.Core.Protocol;

/// <summary>
/// A message on the engine's pipe: a request from a client (settings app, Stream Deck plugin, a second
/// start of the engine), the engine's response to it, or an event the engine pushes to subscribed clients.
/// Every message has a "type". Requests carry an id that their response repeats; events have id 0.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
// Requests
[JsonDerivedType(typeof(HelloRequest), "hello")]
[JsonDerivedType(typeof(GetStateRequest), "getState")]
[JsonDerivedType(typeof(SubscribeRequest), "subscribe")]
[JsonDerivedType(typeof(SwitchProfileRequest), "switchProfile")]
[JsonDerivedType(typeof(ReloadRequest), "reload")]
[JsonDerivedType(typeof(LayoutRequest), "layout")]
[JsonDerivedType(typeof(RecordHotkeyRequest), "recordHotkey")]
[JsonDerivedType(typeof(CancelRecordRequest), "cancelRecord")]
[JsonDerivedType(typeof(RunActionRequest), "runAction")]
[JsonDerivedType(typeof(OpenSettingsRequest), "openSettings")]
[JsonDerivedType(typeof(SetProfileIconRequest), "setProfileIcon")]
[JsonDerivedType(typeof(QuitRequest), "quit")]
// Responses
[JsonDerivedType(typeof(HelloResponse), "helloResponse")]
[JsonDerivedType(typeof(OkResponse), "ok")]
[JsonDerivedType(typeof(ErrorResponse), "error")]
[JsonDerivedType(typeof(StateResponse), "state")]
[JsonDerivedType(typeof(LayoutResponse), "layoutResponse")]
[JsonDerivedType(typeof(RecordedResponse), "recorded")]
// Events
[JsonDerivedType(typeof(ProfileChangedEvent), "profileChanged")]
[JsonDerivedType(typeof(CharacterOnlineEvent), "characterOnline")]
[JsonDerivedType(typeof(CharacterOfflineEvent), "characterOffline")]
[JsonDerivedType(typeof(LayoutChangedEvent), "layoutChanged")]
[JsonDerivedType(typeof(SuspendedChangedEvent), "suspendedChanged")]
[JsonDerivedType(typeof(SettingsChangedEvent), "settingsChanged")]
[JsonDerivedType(typeof(ExitingEvent), "exiting")]
public abstract class PipeMessage
{
    public int Id { get; set; }
}

public abstract class Request : PipeMessage;

public abstract class Response : PipeMessage;

public abstract class PipeEvent : PipeMessage;

// ## Requests

/// <summary>First request on every connection. The engine answers with <see cref="HelloResponse"/>, or an error when the versions don't match.</summary>
public sealed class HelloRequest : Request
{
    public int ProtocolVersion { get; set; } = PipeProtocol.Version;

    /// <summary>Who is connecting, for the engine's log: "settings", "streamdeck", "engine".</summary>
    public string Client { get; set; } = "";
}

/// <summary>Answered with <see cref="StateResponse"/>.</summary>
public sealed class GetStateRequest : Request;

/// <summary>From now on the engine sends this connection every event.</summary>
public sealed class SubscribeRequest : Request;

public sealed class SwitchProfileRequest : Request
{
    public required string Profile { get; set; }

    /// <summary>
    /// Move the clients to the profile's saved window positions (when it restores positions), as a switch
    /// normally does. Left out (null) means true, so older clients behave as before; false keeps the
    /// windows where they are (the settings app renaming the profile in use).
    /// </summary>
    public bool? RestoreClients { get; set; }
}

/// <summary>
/// Sets a profile's Stream Deck icon (from the Stream Deck plugin), or removes it when <see cref="Icon"/> is
/// null. Any profile, not only the loaded one; the engine writes its file and sends settingsChanged.
/// </summary>
public sealed class SetProfileIconRequest : Request
{
    public required string Profile { get; set; }
    public ProfileIcon? Icon { get; set; }
}

/// <summary>Settings files changed: read them again and apply them.</summary>
public sealed class ReloadRequest : Request;

public enum LayoutTarget
{
    [JsonStringEnumMemberName("thumbnails")] Thumbnails,
    [JsonStringEnumMemberName("clients")] Clients,
}

public enum LayoutOperation
{
    /// <summary>Has the layout moved away from the saved one? Answered with <see cref="LayoutResponse"/>.</summary>
    [JsonStringEnumMemberName("query")] Query,
    [JsonStringEnumMemberName("save")] Save,
    [JsonStringEnumMemberName("revert")] Revert,
}

public sealed class LayoutRequest : Request
{
    public LayoutTarget Target { get; set; }
    public LayoutOperation Operation { get; set; }
}

/// <summary>
/// Captures the next key combination. Bindings are paused meanwhile, and no key or button pressed while
/// recording reaches other programs. Answered with <see cref="RecordedResponse"/> once a combination is
/// pressed, or with no hotkey after Escape (pressed on its own), a <see cref="CancelRecordRequest"/>, a
/// newer recordHotkey or the timeout. The connection can send other requests while it waits.
/// </summary>
public sealed class RecordHotkeyRequest : Request
{
    public const int DefaultTimeoutMs = 15_000, MinTimeoutMs = 1_000, MaxTimeoutMs = 60_000;

    /// <summary>How long to wait for a combination. The engine keeps it between 1 and 60 seconds.</summary>
    public int TimeoutMs { get; set; } = DefaultTimeoutMs;

    /// <summary>
    /// A screen area, in physical pixels, where a left click stops the recording instead of being recorded:
    /// the settings window's Stop button. The click itself reaches the window. Null when there's none.
    /// </summary>
    public PixelRect? StopArea { get; set; }
}

public sealed class CancelRecordRequest : Request;

/// <summary>Runs an action as if its hotkey had been pressed.</summary>
public sealed class RunActionRequest : Request
{
    public required BindingAction Action { get; set; }
}

public sealed class OpenSettingsRequest : Request;

public sealed class QuitRequest : Request
{
    /// <summary>Closes open settings windows too, as the tray's Exit does (--quit, used by the installer).</summary>
    public bool CloseSettings { get; set; }
}

// ## Responses

public sealed class HelloResponse : Response
{
    public int ProtocolVersion { get; set; } = PipeProtocol.Version;
    public string AppVersion { get; set; } = "";
}

public sealed class OkResponse : Response;

public sealed class ErrorResponse : Response
{
    public required string Message { get; set; }
}

public sealed class StateResponse : Response
{
    public required EngineState State { get; set; }
}

public sealed class LayoutResponse : Response
{
    public bool Changed { get; set; }
}

public sealed class RecordedResponse : Response
{
    /// <summary>The combination pressed, or null when recording was cancelled or timed out.</summary>
    public Hotkey? Hotkey { get; set; }
}

/// <summary>What the engine is doing right now.</summary>
public sealed class EngineState
{
    public required string Profile { get; set; }

    /// <summary>Every profile, in the profile list's order (<see cref="AppSettings.ProfileOrder"/>).</summary>
    public List<string> Profiles { get; set; } = [];

    /// <summary>The current profile's groups, in its order.</summary>
    public List<string> Groups { get; set; } = [];

    /// <summary>Characters logged in on a running client.</summary>
    public List<string> OnlineCharacters { get; set; } = [];
    public bool Suspended { get; set; }
    public bool PreviewsPaused { get; set; }
    /// <summary>Whether inactive clients get minimized, after any toggle this session.</summary>
    public bool MinimizeInactive { get; set; }

    /// <summary>The Stream Deck icon of each profile that has one, by profile name.</summary>
    public Dictionary<string, ProfileIcon> ProfileIcons { get; set; } = [];
}

// ## Events

public sealed class ProfileChangedEvent : PipeEvent
{
    public required string Profile { get; set; }
}

public sealed class CharacterOnlineEvent : PipeEvent
{
    public required string Character { get; set; }
}

public sealed class CharacterOfflineEvent : PipeEvent
{
    public required string Character { get; set; }
}

public sealed class LayoutChangedEvent : PipeEvent
{
    public LayoutTarget Target { get; set; }
}

public sealed class SuspendedChangedEvent : PipeEvent
{
    public bool Suspended { get; set; }
}

/// <summary>The engine wrote a settings file (a layout save), so an open settings window should reload it.</summary>
public sealed class SettingsChangedEvent : PipeEvent
{
    /// <summary>The profile whose file changed, or null for the app-wide settings.</summary>
    public string? Profile { get; set; }
}

/// <summary>The engine is exiting at the user's request (the tray's Exit), so an open settings window closes too.</summary>
public sealed class ExitingEvent : PipeEvent;
