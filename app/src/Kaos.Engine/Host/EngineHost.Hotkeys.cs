using Kaos.Core.Hotkeys;
using Kaos.Core.Protocol;
using Kaos.Engine.Hotkeys;
using Kaos.Engine.Windows;

namespace Kaos.Engine.Host;

// Hotkeys: the bindings table, the condition flags the hook thread reads, running fired bindings, and recording
internal sealed partial class EngineHost
{
    private readonly HotkeyMatcher _matcher = new();
    private HookThread? _hooks;
    // For HotkeyTable.UpdateTargets, made once: it runs on every foreground and client change
    private Func<BindingAction, bool>? _isTargetOnline;
    private Func<string, bool>? _isLoggedIn;

    // The recording in progress, answered when it ends
    private TaskCompletionSource<Response>? _recording;
    private int _recordingId;
    private nuint _recordingTimer;

    private void StartHotkeys()
    {
        _main.HotkeyMessage = OnHotkeyMessage;
        _main.SessionLockChanged = locked =>
        {
            Log.Info(locked ? "Windows locked: hotkey key state cleared." : "Windows unlocked: hotkey key state cleared.");
            _hooks?.ForgetHeldKeys();
        };
        _hooks = new HookThread(_matcher, _main.Hwnd, MainWindow.WM_HOTKEY_FIRED, MainWindow.WM_HOTKEY_RECORDED);
        _hooks.Start();
        if (_hooks.Installed)
        {
            Log.Info("Hotkey hooks installed.");
        }
        else
        {
            Log.Error("The hotkey hooks could not be installed; hotkeys won't work.");
            UserMessage.ShowInBackground("The keyboard and mouse hooks could not be installed, so hotkeys won't work in this session. Details are in the log.");
        }
    }

    private void StopHotkeys()
    {
        FinishRecording(null, "the engine is stopping");
        _hooks?.Dispose();
        _hooks = null;
        _main.HotkeyMessage = null;
        _main.SessionLockChanged = null;
    }

    /// <summary>Compiles app.json's and the profile's bindings into the table the hooks use. Only the table changes, the hooks stay.</summary>
    private void BuildHotkeyTable()
    {
        var table = new HotkeyTable(_app.Bindings, _profile.Bindings, _profile.HotkeysWhen);
        // Before the hook thread sees the table, so a binding whose target is logged in works from the start
        table.UpdateTargets(IsTargetOnline);
        _matcher.Table = table;
        var overridden = table.Overridden.Count > 0
            ? $"; app-wide binding(s) replaced by the profile's: {string.Join(", ", table.Overridden.Select(b => b.Hotkey))}"
            : "";
        Log.Info($"Hotkeys: {table.Bindings.Count} binding(s) in effect{overridden}.");
    }

    /// <summary>
    /// Keeps the flags for the "when" conditions, and which bindings' characters are logged in, up to date.
    /// Called on every foreground or client change (log in, log out, switching character).
    /// </summary>
    private void UpdateHotkeyConditions()
    {
        _matcher.EveActive = _tracker.ForegroundClient is not null;
        _matcher.EveRunning = _tracker.Clients.Count > 0;
        _matcher.Table.UpdateTargets(IsTargetOnline);
    }

    /// <summary>Whether a binding action's character, or a member of its group, is logged in now.</summary>
    private Func<BindingAction, bool> IsTargetOnline => _isTargetOnline ??= action =>
    {
        _isLoggedIn ??= name => _tracker.FindByCharacter(name) is not null;
        return EngineLogic.TargetOnline(action, _profile, _isLoggedIn);
    };

    private void OnHotkeyMessage(uint message, nint wParam, nint lParam)
    {
        if (_disposed)
            return;
        if (message == MainWindow.WM_HOTKEY_FIRED)
            RunHotkey((int)wParam, (int)lParam);
        else if (message == MainWindow.WM_HOTKEY_RECORDED && (int)wParam == _recordingId && _recording is not null)
            FinishRecording(_hooks?.TakeRecording(_recordingId), null);
    }

    private void RunHotkey(int tableVersion, int index)
    {
        var table = _matcher.Table;
        // The settings changed between the key press and now: the binding may mean something else
        if (table.Version != tableVersion || (uint)index >= (uint)table.Bindings.Count)
        {
            Log.Info("A hotkey pressed just before the bindings changed was not run.");
            return;
        }
        var binding = table.Bindings[index];
        Log.Info($"Hotkey {binding}: {binding.Binding.Action.GetType().Name.Replace("Action", "")}.");
        // Messages aren't shown for hotkeys: a box popping up over the game is worse than nothing happening
        if (RunAction(binding.Binding.Action) is { } message)
            Log.Info($"Hotkey {binding.Binding.Hotkey}: {message}");
    }

    // ## Recording

    /// <summary>
    /// Starts capturing the next combination for the settings app. The task is answered when a combination
    /// is pressed, Escape is pressed, the timeout passes, recording is cancelled, or a newer request
    /// replaces this one.
    /// </summary>
    private Task<Response> StartRecording(RecordHotkeyRequest request)
    {
        if (_disposed)
            return Task.FromResult<Response>(Error("The engine is shutting down."));
        if (_hooks is not { Installed: true } hooks)
            return Task.FromResult<Response>(Error("Hotkeys can't be recorded: the keyboard and mouse hooks are not installed."));

        FinishRecording(null, "a newer recording replaced it");
        var timeout = Math.Clamp(request.TimeoutMs, RecordHotkeyRequest.MinTimeoutMs, RecordHotkeyRequest.MaxTimeoutMs);
        _recordingId++;
        _recording = new TaskCompletionSource<Response>(TaskCreationOptions.RunContinuationsAsynchronously);
        hooks.StartRecording(_recordingId, request.StopArea);
        _recordingTimer = _main.StartTimer(timeout, () =>
        {
            _recordingTimer = 0;
            FinishRecording(null, "timed out");
        });
        Log.Info($"Recording a hotkey (up to {timeout} ms).");
        return _recording.Task;
    }

    private Response CancelRecording()
    {
        FinishRecording(null, "cancelled");
        return new OkResponse();
    }

    /// <summary>Answers the recording in progress, if there is one, and stops it on the hook thread.</summary>
    /// <param name="why">Why it ended without a hotkey, for the log; null when it ended on the hook thread.</param>
    private void FinishRecording(Hotkey? hotkey, string? why)
    {
        if (_recording is not { } recording)
            return;
        _recording = null;
        _main.StopTimer(_recordingTimer);
        _recordingTimer = 0;
        // Ended here rather than by a key: the hook thread has to stop too
        if (why is not null)
            _hooks?.CancelRecording(_recordingId);
        Log.Info(hotkey is not null ? $"Recorded the hotkey {hotkey}." : $"Recording ended without a hotkey ({why ?? "Escape"}).");
        recording.TrySetResult(new RecordedResponse { Hotkey = hotkey });
    }
}
