using System.Text.Json.Serialization;

namespace Kaos.Core.Hotkeys;

/// <summary>When a binding's hotkey works.</summary>
public enum HotkeyCondition
{
    /// <summary>Only while an EVE client is the foreground window.</summary>
    [JsonStringEnumMemberName("eveActive")] EveActive,
    /// <summary>While at least one EVE client is running, whichever window is in front.</summary>
    [JsonStringEnumMemberName("eveRunning")] EveRunning,
    /// <summary>Always, even with no EVE client running.</summary>
    [JsonStringEnumMemberName("always")] Always,
}

/// <summary>A hotkey and what it does.</summary>
public sealed class Binding
{
    public required Hotkey Hotkey { get; set; }
    public required BindingAction Action { get; set; }

    /// <summary>When the hotkey works. Empty uses the profile's default.</summary>
    public HotkeyCondition? When { get; set; }

    /// <summary>Also trigger while other modifiers than the held keys are down.</summary>
    public bool AllowExtraModifiers { get; set; }

    /// <summary>
    /// Keep the held keys that aren't modifiers (CapsLock in "CapsLock + 3") from reaching other programs
    /// while this binding is in effect, so they only work as part of the combination. Off by default: such
    /// a key then still does its normal job, also when it's tapped on its own. Ctrl, Shift, Alt and Win are
    /// never blocked.
    /// </summary>
    public bool BlockHeldKeys { get; set; }

    /// <summary>
    /// "passThrough" from older files, read and dropped: a binding's key never reaches the game, because the
    /// app never passes input to an EVE client. Never written.
    /// </summary>
    [JsonInclude, JsonPropertyName("passThrough")]
    internal bool? RemovedPassThrough { get => null; set { } }
}

public enum CycleDirection
{
    [JsonStringEnumMemberName("forward")] Forward,
    [JsonStringEnumMemberName("back")] Back,
}

/// <summary>What a binding does. Stored with a "type" property naming the action.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(ActivateCharacterAction), "activateCharacter")]
[JsonDerivedType(typeof(CycleGroupAction), "cycleGroup")]
[JsonDerivedType(typeof(SwitchProfileAction), "switchProfile")]
[JsonDerivedType(typeof(ToggleSuspendAction), "toggleSuspend")]
[JsonDerivedType(typeof(TogglePausePreviewsAction), "togglePausePreviews")]
[JsonDerivedType(typeof(ToggleMinimizeInactiveAction), "toggleMinimizeInactive")]
[JsonDerivedType(typeof(MinimizeAllAction), "minimizeAll")]
[JsonDerivedType(typeof(RemovedSaveThumbnailLayoutAction), "saveThumbnailLayout")]
[JsonDerivedType(typeof(RemovedOpenSettingsAction), "openSettings")]
public abstract class BindingAction;

/// <summary>Brings the character's client to the front.</summary>
public sealed class ActivateCharacterAction : BindingAction
{
    public required string Character { get; set; }
}

/// <summary>Brings the next (or previous) logged-in character of a group to the front.</summary>
public sealed class CycleGroupAction : BindingAction
{
    public required string Group { get; set; }
    public CycleDirection Direction { get; set; }
}

public sealed class SwitchProfileAction : BindingAction
{
    public required string Profile { get; set; }
}

/// <summary>Turns all hotkeys off and on again. A binding with this action keeps working while suspended.</summary>
public sealed class ToggleSuspendAction : BindingAction;

public sealed class TogglePausePreviewsAction : BindingAction;

/// <summary>Turns "Minimize inactive clients" on or off for this session, without changing the profile.</summary>
public sealed class ToggleMinimizeInactiveAction : BindingAction;

public sealed class MinimizeAllAction : BindingAction;

/// <summary>
/// An action older files can still hold but that no longer exists. Read so the file still loads; the binding
/// is then dropped (<see cref="RemovedBindings.Drop"/>), so these never reach the engine or the settings app.
/// </summary>
internal abstract class RemovedAction : BindingAction
{
    /// <summary>The action's name in the file.</summary>
    [JsonIgnore]
    public abstract string Name { get; }
}

internal sealed class RemovedSaveThumbnailLayoutAction : RemovedAction
{
    public override string Name => "saveThumbnailLayout";
}

internal sealed class RemovedOpenSettingsAction : RemovedAction
{
    public override string Name => "openSettings";
}

/// <summary>Drops bindings whose action no longer exists, when a file is read.</summary>
internal static class RemovedBindings
{
    /// <summary>Removes them from the list, and returns a short note for each one removed.</summary>
    public static List<string> Drop(List<Binding>? bindings)
    {
        var notes = new List<string>();
        // A hand-edited "bindings": null reads as null
        bindings?.RemoveAll(b =>
        {
            if (b?.Action is not RemovedAction removed)
                return false;
            notes.Add($"The {b.Hotkey?.ToString() ?? "(no hotkey)"} hotkey for {removed.Name} was dropped: that action no longer exists.");
            return true;
        });
        return notes;
    }
}
