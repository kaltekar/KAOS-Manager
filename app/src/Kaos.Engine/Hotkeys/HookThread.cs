using System.Runtime.InteropServices;
using Kaos.Core.Hotkeys;
using Kaos.Core.Settings;
using Kaos.Engine.Native;
using static Kaos.Engine.Native.Win32;

namespace Kaos.Engine.Hotkeys;

/// <summary>
/// The thread that owns the low-level keyboard and mouse hooks. It runs its own message loop (Windows calls
/// the hooks from it) and does nothing but feed input to the <see cref="HotkeyMatcher"/> and pass what it
/// decides on: actions and finished recordings go to the main window with <c>PostMessage</c>. The hook
/// path doesn't allocate and calls no window functions, so it stays well inside the time Windows allows
/// a low-level hook before it removes it.
/// </summary>
/// <remarks>
/// A watchdog on this thread checks every few seconds that the hooks still see input: when
/// <c>GetLastInputInfo</c> reports input the hooks never saw, Windows has removed them (it does that
/// silently to slow hooks), and they are installed again.
/// </remarks>
internal sealed unsafe class HookThread : IDisposable
{
    // Thread messages from the main thread
    private const uint WM_HOOK_RECORD = WM_APP + 1, WM_HOOK_CANCEL_RECORD = WM_APP + 2, WM_HOOK_FORGET_KEYS = WM_APP + 3;

    private const uint WatchdogMs = 5000;
    // Input this much newer than anything the hooks saw means they are gone
    private const int MissedInputMs = 1000;
    // Key state is only compared with Windows' after this long without input, so a key that was just
    // pressed can't be caught half-way
    private const int ResyncQuietMs = 2000;
    // Reinstalls are logged at most this often (the secure desktop, where the hooks see nothing, would fill the log)
    private const int ReinstallLogMs = 10 * 60 * 1000;
    // Far more notches than one wheel event ever brings; keeps a bogus delta from flooding the main window
    private const int MaxFiresPerEvent = 10;

    // The hook callbacks are static (function pointers); there is only ever one hook thread
    private static HookThread? _current;
    private static readonly Func<int, bool> IsDownNow = IsKeyDownNow;

    private readonly HotkeyMatcher _matcher;
    private readonly nint _notifyWindow;
    private readonly uint _firedMessage, _recordedMessage;
    private readonly ManualResetEventSlim _started = new();
    private Thread? _thread;
    private uint _threadId;
    private nint _keyboardHook, _mouseHook;
    private nuint _watchdogTimer;
    private volatile bool _installed;

    // Tick count of the last event either hook saw
    private int _lastSeen;
    private int _lastReinstallLog = int.MinValue;
    private int _reinstallsNotLogged;

    // The recording in progress on this thread, and the finished one waiting for the main thread
    private int _recordId;
    // Where a left click stops the recording: set on the main thread before the record message, used here
    private PixelRect? _pendingStopArea, _stopArea;
    private readonly Lock _resultLock = new();
    private int _resultId;
    private ushort _resultTrigger;
    private readonly ushort[] _resultHeld = new ushort[HotkeyTable.CodeCount];
    private int _resultHeldCount;
    private bool _resultRecorded;

    /// <param name="notifyWindow">The main window, which gets the two messages below.</param>
    /// <param name="firedMessage">Posted for each action: wParam is the table version, lParam the binding index.</param>
    /// <param name="recordedMessage">Posted when a recording ends: wParam is the recording id; see <see cref="TakeRecording"/>.</param>
    public HookThread(HotkeyMatcher matcher, nint notifyWindow, uint firedMessage, uint recordedMessage)
    {
        _matcher = matcher;
        _notifyWindow = notifyWindow;
        _firedMessage = firedMessage;
        _recordedMessage = recordedMessage;
    }

    /// <summary>Both hooks are in place.</summary>
    public bool Installed => _installed;

    /// <summary>Starts the thread and waits until it has tried to install the hooks. Check <see cref="Installed"/> afterwards.</summary>
    public void Start()
    {
        if (_thread is not null)
            throw new InvalidOperationException("The hook thread is already running.");
        if (Interlocked.CompareExchange(ref _current, this, null) is not null)
            throw new InvalidOperationException("Another hook thread is running.");
        _thread = new Thread(Run)
        {
            Name = "Input hooks",
            IsBackground = true,
            // Input waits for the hooks: they should never wait behind other work in this process
            Priority = ThreadPriority.AboveNormal,
        };
        _thread.Start();
        if (!_started.Wait(TimeSpan.FromSeconds(5)))
            Log.Error("The hook thread did not start within 5 seconds.");
    }

    /// <summary>Starts recording on the hook thread. <paramref name="id"/> comes back with the result.</summary>
    /// <param name="stopArea">Where a left click stops the recording instead of being recorded, or null.</param>
    public void StartRecording(int id, PixelRect? stopArea = null)
    {
        _pendingStopArea = stopArea;
        PostToThread(WM_HOOK_RECORD, id);
    }

    /// <summary>Stops the recording with this id, if it's still going. No result is posted for it.</summary>
    public void CancelRecording(int id) => PostToThread(WM_HOOK_CANCEL_RECORD, id);

    /// <summary>Forgets the keys held down (Windows was locked or unlocked): see <see cref="HotkeyMatcher.ForgetHeldKeys"/>.</summary>
    public void ForgetHeldKeys() => PostToThread(WM_HOOK_FORGET_KEYS, 0);

    /// <summary>
    /// The result of a finished recording, on the main thread after the recorded message. Null when the
    /// recording was cancelled (Escape) or the id isn't the latest result.
    /// </summary>
    public Hotkey? TakeRecording(int id)
    {
        lock (_resultLock)
        {
            if (id != _resultId || !_resultRecorded)
                return null;
            _resultRecorded = false;
            try
            {
                return HotkeyMatcher.ToHotkey(_resultTrigger, _resultHeld.AsSpan(0, _resultHeldCount));
            }
            catch (ArgumentException e)
            {
                Log.Warn($"The recorded keys don't make a hotkey: {e.Message}");
                return null;
            }
        }
    }

    private void PostToThread(uint message, int id)
    {
        if (_threadId == 0 || !PostThreadMessageW(_threadId, message, id, 0))
            Log.Warn($"Could not reach the hook thread (message 0x{message:X}, error {Marshal.GetLastPInvokeError()}).");
    }

    // ## The thread

    private void Run()
    {
        try
        {
            _threadId = GetCurrentThreadId();
            // Makes the thread's message queue, so thread messages posted from now on aren't lost
            PeekMessageW(out _, 0, WM_USER, WM_USER, PM_NOREMOVE);
            Install();
            _watchdogTimer = SetTimer(0, 0, WatchdogMs, 0);
        }
        catch (Exception e)
        {
            Log.Error("The hook thread could not start.", e);
        }
        finally
        {
            _started.Set();
        }

        try
        {
            while (true)
            {
                var result = GetMessageW(out var msg, 0, 0, 0);
                if (result == 0)
                    break; // WM_QUIT from Dispose
                if (result < 0)
                {
                    Log.Error("GetMessage failed on the hook thread; hotkeys stop working.");
                    break;
                }
                if (msg.Hwnd == 0 && HandleThreadMessage(msg))
                    continue;
                TranslateMessage(msg);
                DispatchMessageW(msg);
            }
        }
        catch (Exception e)
        {
            Log.Error("The hook thread failed; hotkeys stop working.", e);
        }
        finally
        {
            if (_watchdogTimer != 0)
                KillTimer(0, _watchdogTimer);
            Uninstall();
            Interlocked.CompareExchange(ref _current, null, this);
        }
    }

    private bool HandleThreadMessage(in MSG msg)
    {
        try
        {
            switch (msg.Message)
            {
                case WM_TIMER when (nuint)msg.WParam == _watchdogTimer:
                    Watchdog();
                    return true;
                case WM_HOOK_RECORD:
                    _recordId = (int)msg.WParam;
                    _stopArea = _pendingStopArea;
                    _matcher.StartRecording();
                    return true;
                case WM_HOOK_CANCEL_RECORD:
                    if (_recordId == (int)msg.WParam)
                        _matcher.CancelRecording();
                    return true;
                case WM_HOOK_FORGET_KEYS:
                    _matcher.ForgetHeldKeys();
                    return true;
            }
        }
        catch (Exception e)
        {
            Log.Error($"Hook thread message 0x{msg.Message:X}", e);
            return true;
        }
        return false;
    }

    private void Install()
    {
        var module = GetModuleHandleW(null);
        _keyboardHook = SetWindowsHookExW(WH_KEYBOARD_LL, &KeyboardProc, module, 0);
        if (_keyboardHook == 0)
            Log.Error($"The keyboard hook could not be installed: error {Marshal.GetLastPInvokeError()}.");
        _mouseHook = SetWindowsHookExW(WH_MOUSE_LL, &MouseProc, module, 0);
        if (_mouseHook == 0)
            Log.Error($"The mouse hook could not be installed: error {Marshal.GetLastPInvokeError()}.");
        _installed = _keyboardHook != 0 && _mouseHook != 0;
        _lastSeen = Environment.TickCount;
    }

    private void Uninstall()
    {
        _installed = false;
        // A hook Windows already removed fails to unhook; there's nothing more to do about it
        if (_keyboardHook != 0)
            UnhookWindowsHookEx(_keyboardHook);
        if (_mouseHook != 0)
            UnhookWindowsHookEx(_mouseHook);
        _keyboardHook = _mouseHook = 0;
    }

    private void Watchdog()
    {
        var info = new LASTINPUTINFO { CbSize = (uint)sizeof(LASTINPUTINFO) };
        if (GetLastInputInfo(ref info) && (int)(info.DwTime - (uint)_lastSeen) > MissedInputMs)
        {
            Uninstall();
            Install();
            // That input is accounted for: the same gap mustn't reinstall again
            _lastSeen = (int)info.DwTime;
            var now = Environment.TickCount;
            if (now - _lastReinstallLog >= ReinstallLogMs || _lastReinstallLog == int.MinValue)
            {
                var more = _reinstallsNotLogged > 0 ? $" ({_reinstallsNotLogged} more time(s) since the last message)" : "";
                Log.Warn($"Windows saw input the hotkey hooks did not; hooks installed again{more}. {(_installed ? "" : "Installing them failed.")}");
                _lastReinstallLog = now;
                _reinstallsNotLogged = 0;
            }
            else
            {
                _reinstallsNotLogged++;
            }
        }

        if (Environment.TickCount - _lastSeen >= ResyncQuietMs)
        {
            var released = _matcher.Resync(IsDownNow);
            if (released > 0)
                Log.Info($"{released} key(s) were up although their release was never seen; hotkey key state corrected.");
        }
    }

    /// <summary>
    /// Whether Windows has a key down. Mouse buttons are taken as down: Windows reports the physical
    /// buttons here, which differ from the hooks' when the buttons are swapped, and they hardly ever stick.
    /// </summary>
    private static bool IsKeyDownNow(int code) => code <= 0x06 || (GetAsyncKeyState(code) & 0x8000) != 0;

    // ## Hooks

    [UnmanagedCallersOnly]
    private static nint KeyboardProc(int code, nint wParam, nint lParam)
    {
        if (code == HC_ACTION && _current is { } self)
        {
            try
            {
                var k = (KBDLLHOOKSTRUCT*)lParam;
                self._lastSeen = Environment.TickCount;
                var down = (uint)wParam is WM_KEYDOWN or WM_SYSKEYDOWN;
                var decision = self._matcher.OnKey((int)k->VkCode, down, k->DwExtraInfo);
                if (self.Decide(decision))
                    return 1;
            }
            catch (Exception e)
            {
                Log.Error("Keyboard hook", e);
            }
        }
        return CallNextHookEx(0, code, wParam, lParam);
    }

    [UnmanagedCallersOnly]
    private static nint MouseProc(int code, nint wParam, nint lParam)
    {
        if (code == HC_ACTION && _current is { } self)
        {
            try
            {
                var m = (MSLLHOOKSTRUCT*)lParam;
                self._lastSeen = Environment.TickCount;
                var message = (uint)wParam;
                // Movement is by far the most frequent event and never matters to the matcher
                if (message == WM_LBUTTONDOWN && self._matcher.IsRecording && self._stopArea is { } stop
                    && m->Pt.X >= stop.X && m->Pt.X < stop.X + stop.W && m->Pt.Y >= stop.Y && m->Pt.Y < stop.Y + stop.H)
                {
                    // The Stop button: end the recording with nothing, and let the click through to it
                    self._matcher.CancelRecording();
                    self.PublishRecording();
                }
                else if (message != WM_MOUSEMOVE)
                {
                    var decision = message switch
                    {
                        WM_LBUTTONDOWN or WM_LBUTTONUP => self._matcher.OnKey(0x01, message == WM_LBUTTONDOWN, m->DwExtraInfo),
                        WM_RBUTTONDOWN or WM_RBUTTONUP => self._matcher.OnKey(0x02, message == WM_RBUTTONDOWN, m->DwExtraInfo),
                        WM_MBUTTONDOWN or WM_MBUTTONUP => self._matcher.OnKey(0x04, message == WM_MBUTTONDOWN, m->DwExtraInfo),
                        WM_XBUTTONDOWN or WM_XBUTTONUP => (m->MouseData >> 16) switch
                        {
                            1 => self._matcher.OnKey(0x05, message == WM_XBUTTONDOWN, m->DwExtraInfo),
                            2 => self._matcher.OnKey(0x06, message == WM_XBUTTONDOWN, m->DwExtraInfo),
                            _ => HookDecision.Pass,
                        },
                        WM_MOUSEWHEEL => self._matcher.OnWheel(false, (short)(m->MouseData >> 16), m->DwExtraInfo),
                        WM_MOUSEHWHEEL => self._matcher.OnWheel(true, (short)(m->MouseData >> 16), m->DwExtraInfo),
                        _ => HookDecision.Pass,
                    };
                    if (self.Decide(decision))
                        return 1;
                }
            }
            catch (Exception e)
            {
                Log.Error("Mouse hook", e);
            }
        }
        return CallNextHookEx(0, code, wParam, lParam);
    }

    /// <summary>Passes the matcher's decision on to the main thread. Returns whether to block the event.</summary>
    private bool Decide(in HookDecision decision)
    {
        if (decision.Fires)
        {
            var count = Math.Min(decision.Count, MaxFiresPerEvent);
            for (var i = 0; i < count; i++)
                PostMessageW(_notifyWindow, _firedMessage, decision.TableVersion, decision.Binding);
        }
        if (decision.RecordingEnded)
            PublishRecording();
        return decision.Block;
    }

    private void PublishRecording()
    {
        lock (_resultLock)
        {
            _resultId = _recordId;
            _resultRecorded = _matcher.RecordState == RecordOutcome.Recorded;
            _resultTrigger = _matcher.RecordedTrigger;
            var held = _matcher.RecordedHeld;
            held.CopyTo(_resultHeld);
            _resultHeldCount = held.Length;
        }
        PostMessageW(_notifyWindow, _recordedMessage, _recordId, 0);
    }

    public void Dispose()
    {
        if (_thread is null)
            return;
        if (_threadId != 0)
            PostThreadMessageW(_threadId, WM_QUIT, 0, 0);
        if (_thread.Join(TimeSpan.FromSeconds(2)))
            Log.Info("Hotkey hooks removed.");
        else
            Log.Warn("The hook thread did not stop within 2 seconds.");
        _thread = null;
        _started.Dispose();
    }
}
