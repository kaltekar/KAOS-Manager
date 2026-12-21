using Kaos.Core.Settings;
using Kaos.Engine.Native;
using static Kaos.Engine.Native.Win32;

namespace Kaos.Engine.Clients;

/// <summary>Things the engine does to an EVE client window: bring it to the front, minimize, close, save and restore its position.</summary>
internal static unsafe class ClientActions
{
    // How far a window may be from its saved place before it counts as moved
    private const int Tolerance = 2;
    // A maximized window sits wherever its monitor puts it, so only a move to another monitor counts
    private const int MaximizedPositionTolerance = 40;

    /// <summary>Brings a client to the front, restoring (or maximizing) it first when it is minimized.</summary>
    public static void Activate(nint hwnd, bool maximize)
    {
        if (hwnd == 0 || !IsWindow(hwnd))
            return;
        var minimized = IsIconic(hwnd);
        if (!minimized && GetForegroundWindow() == hwnd)
            return;

        // No input is ever sent to bring a client forward (EVE's rules forbid input to the client): only
        // window calls. Windows may refuse SetForegroundWindow; the fallback shares the foreground
        // window's input state for a moment instead.
        if (minimized)
            ShowWindowAsync(hwnd, maximize ? SW_MAXIMIZE : SW_RESTORE);
        if (!SetForegroundWindow(hwnd) && !SetForegroundWithAttachedInput(hwnd))
            Log.Warn($"Could not bring window {hwnd:X} to the front");
        // After the switch, so the client doesn't show at the wrong size first. Also catches a client
        // that is under heavy load and ignored the maximize.
        if (!minimized && maximize && !IsZoomed(hwnd))
            ShowWindowAsync(hwnd, SW_MAXIMIZE);
    }

    /// <summary>
    /// The fallback when Windows refuses the switch, which it does while a key that reached the window in
    /// front is still held (the Ctrl of Ctrl + Alt + 4, say). Sharing that window's input state for a
    /// moment lets us switch, as AutoHotkey does. Only a fallback, never with a window that has stopped
    /// responding (attaching to it could hold this thread up), and logged each time.
    /// </summary>
    private static bool SetForegroundWithAttachedInput(nint hwnd)
    {
        var foreground = GetForegroundWindow();
        if (foreground != 0 && IsHungAppWindow(foreground))
        {
            Log.Warn($"Window {foreground:X} in front is not responding: not attaching to it to bring {hwnd:X} forward");
            return false;
        }
        var foregroundThread = GetWindowThreadProcessId(foreground, out _);
        var ownThread = GetCurrentThreadId();
        Log.Info($"Windows refused to bring {hwnd:X} forward; sharing the input state of window {foreground:X} for the switch");
        var attached = foregroundThread != 0 && foregroundThread != ownThread && AttachThreadInput(ownThread, foregroundThread, true);
        try
        {
            BringWindowToTop(hwnd);
            return SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
                AttachThreadInput(ownThread, foregroundThread, false);
        }
    }

    /// <summary>Minimizes the client and lets Windows activate the next window, as its minimize button does, without waiting for it.</summary>
    public static void Minimize(nint hwnd) => ShowWindowAsync(hwnd, SW_MINIMIZE);

    /// <summary>
    /// Minimizes without activating another window and without waiting for the client, which is what
    /// "minimize inactive clients" needs: the client in front must stay in front.
    /// </summary>
    public static void MinimizeInBackground(nint hwnd) => ShowWindowAsync(hwnd, SW_FORCEMINIMIZE);

    /// <summary>Asks the client to close, as its close button does (EVE may ask for confirmation).</summary>
    public static void Close(nint hwnd) => PostMessageW(hwnd, WM_SYSCOMMAND, SC_CLOSE, 0);

    /// <summary>
    /// The window's normal (not maximized, not minimized) rectangle and whether it is maximized. Minimized
    /// windows report what they will return to. Null when the window is gone.
    /// </summary>
    public static WindowPlacement? GetPlacement(nint hwnd)
    {
        var wp = new WINDOWPLACEMENT { Length = (uint)sizeof(WINDOWPLACEMENT) };
        if (!GetWindowPlacement(hwnd, ref wp))
            return null;
        var maximized = wp.ShowCmd == SW_SHOWMAXIMIZED
            || (wp.ShowCmd == SW_SHOWMINIMIZED && (wp.Flags & WPF_RESTORETOMAXIMIZED) != 0);
        var r = wp.RcNormalPosition;
        return new WindowPlacement(r.Left, r.Top, r.Width, r.Height, maximized);
    }

    /// <summary>Moves a client to a saved place and shows it there, maximized or not, without taking focus.</summary>
    public static void RestorePlacement(nint hwnd, WindowPlacement saved)
    {
        // Start from the current placement so the parts we don't save (where it minimizes to) stay as they are
        var wp = new WINDOWPLACEMENT { Length = (uint)sizeof(WINDOWPLACEMENT) };
        if (!GetWindowPlacement(hwnd, ref wp))
            return;
        wp.Flags = 0;
        wp.ShowCmd = (uint)(saved.Maximized ? SW_SHOWMAXIMIZED : SW_SHOWNOACTIVATE);
        wp.RcNormalPosition = new RECT(saved.X, saved.Y, saved.X + saved.W, saved.Y + saved.H);
        SetWindowPlacement(hwnd, wp);
    }

    /// <summary>
    /// Whether a client has been moved, resized or (un)maximized since <paramref name="saved"/>. Minimized
    /// clients never differ, because where they come back can't be compared. Both sides are placements
    /// (workspace coordinates), so a taskbar at the top or left doesn't make every window look moved.
    /// </summary>
    public static bool DiffersFrom(nint hwnd, WindowPlacement saved)
    {
        if (IsIconic(hwnd) || GetPlacement(hwnd) is not { } now)
            return false;
        if (now.Maximized != saved.Maximized)
            return true;

        var positionTolerance = now.Maximized ? MaximizedPositionTolerance : Tolerance;
        if (Math.Abs(now.X - saved.X) > positionTolerance || Math.Abs(now.Y - saved.Y) > positionTolerance)
            return true;
        // The size of a maximized window is whatever the monitor gives it
        return !now.Maximized && (Math.Abs(now.W - saved.W) > Tolerance || Math.Abs(now.H - saved.H) > Tolerance);
    }
}
