using System.Collections.Concurrent;
using static Kaos.Engine.Native.Win32;

namespace Kaos.Engine.Windows;

/// <summary>
/// The engine's hidden window on the main thread: runs work posted from other threads, timers, and the
/// tray icon's messages. It's a real top-level window rather than a message-only one, because tray menus
/// need a window that can be in the foreground and Explorer's TaskbarCreated message is only broadcast to
/// top-level windows.
/// </summary>
internal sealed class MainWindow : NativeWindow
{
    private const uint WM_RUN_QUEUED = WM_APP + 1;
    public const uint WM_TRAY = WM_APP + 2;
    /// <summary>From the hook thread: run a binding. wParam is the hotkey table version, lParam the binding index.</summary>
    public const uint WM_HOTKEY_FIRED = WM_APP + 3;
    /// <summary>From the hook thread: a recording ended. wParam is the recording id.</summary>
    public const uint WM_HOTKEY_RECORDED = WM_APP + 4;

    private readonly ConcurrentQueue<Action> _queue = new();
    private readonly Dictionary<nuint, (Action Action, bool Repeat)> _timers = [];
    private nuint _nextTimer = 1;

    public uint TaskbarCreatedMessage { get; } = RegisterWindowMessageW("TaskbarCreated");

    /// <summary>Tray icon callbacks: (event, x, y).</summary>
    public Action<uint, int, int>? TrayMessage { get; set; }

    /// <summary>Messages from the hook thread: (message, wParam, lParam).</summary>
    public Action<uint, nint, nint>? HotkeyMessage { get; set; }

    /// <summary>Explorer restarted: the tray icon has to be added again.</summary>
    public Action? TaskbarCreated { get; set; }

    /// <summary>Windows was locked (true) or unlocked (false).</summary>
    public Action<bool>? SessionLockChanged { get; set; }

    private readonly bool _sessionNotifications;

    public MainWindow()
    {
        Create("KaosEngine", WS_EX_TOOLWINDOW, WS_POPUP, 0, 0, 0, 0, title: "KAOS Manager");
        _sessionNotifications = WTSRegisterSessionNotification(Hwnd, NOTIFY_FOR_THIS_SESSION);
        if (!_sessionNotifications)
            Log.Warn("Lock and unlock notifications are unavailable.");
    }

    public override void Dispose()
    {
        if (_sessionNotifications && Hwnd != 0)
            WTSUnRegisterSessionNotification(Hwnd);
        base.Dispose();
    }

    /// <summary>Runs the action on the main thread. Safe to call from any thread.</summary>
    public void Post(Action action)
    {
        _queue.Enqueue(action);
        PostMessageW(Hwnd, WM_RUN_QUEUED, 0, 0);
    }

    /// <summary>Runs the function on the main thread and returns its result to the calling thread.</summary>
    public Task<T> Invoke<T>(Func<T> func)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            try { tcs.SetResult(func()); }
            catch (Exception e) { tcs.SetException(e); }
        });
        return tcs.Task;
    }

    /// <summary>Starts a timer on the main thread. Returns its id for <see cref="StopTimer"/>.</summary>
    public nuint StartTimer(int milliseconds, Action action, bool repeat = false)
    {
        var id = _nextTimer++;
        _timers[id] = (action, repeat);
        SetTimer(Hwnd, id, (uint)Math.Max(1, milliseconds), 0);
        return id;
    }

    public void StopTimer(nuint id)
    {
        if (id != 0 && _timers.Remove(id))
            KillTimer(Hwnd, id);
    }

    protected override nint? OnMessage(uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_RUN_QUEUED:
                while (_queue.TryDequeue(out var action))
                    Guard(action, "posted work");
                return 0;
            case WM_TIMER:
                var id = (nuint)wParam;
                if (_timers.TryGetValue(id, out var timer))
                {
                    if (!timer.Repeat)
                        StopTimer(id);
                    Guard(timer.Action, "timer");
                }
                return 0;
            case WM_TRAY:
                TrayMessage?.Invoke((uint)LoWord(lParam), LoWord(wParam), HiWord(wParam));
                return 0;
            case WM_HOTKEY_FIRED:
            case WM_HOTKEY_RECORDED:
                HotkeyMessage?.Invoke(msg, wParam, lParam);
                return 0;
            case WM_WTSSESSION_CHANGE:
                if (wParam is WTS_SESSION_LOCK or WTS_SESSION_UNLOCK)
                    SessionLockChanged?.Invoke(wParam == WTS_SESSION_LOCK);
                return 0;
            case WM_CLOSE:
                return 0; // only the engine decides when to quit
        }
        if (msg == TaskbarCreatedMessage)
        {
            TaskbarCreated?.Invoke();
            return 0;
        }
        return null;
    }
}
