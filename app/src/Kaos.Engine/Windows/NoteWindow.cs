using System.Runtime.InteropServices;
using Kaos.Engine.Native;
using static Kaos.Engine.Native.Win32;

namespace Kaos.Engine.Windows;

/// <summary>
/// A short note near the mouse cursor that goes away by itself, like the old app's ToolTip ("Hotkeys
/// disabled"). It never takes the focus from the game: a topmost, click-through tool window that is never
/// activated (WS_EX_NOACTIVATE, shown with SWP_NOACTIVATE, no SetForegroundWindow). Main thread only.
/// </summary>
internal sealed unsafe partial class NoteWindow : NativeWindow
{
    private const uint WS_BORDER = 0x00800000;
    private const int COLOR_INFOTEXT = 23, COLOR_INFOBK = 24;
    private const uint DT_SINGLELINE = 0x20, DT_NOPREFIX = 0x800, DT_CALCRECT = 0x400, DT_CENTER = 0x1, DT_VCENTER = 0x4;
    private const int TRANSPARENT = 1, FW_NORMAL = 400;
    private const uint DEFAULT_CHARSET = 1, CLEARTYPE_QUALITY = 5;
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const nuint HideTimer = 1;

    // In pixels at 96 DPI: the gap from the cursor (clear of the arrow, as a tooltip sits), and the padding around the text
    private const int CursorGap = 16, PadX = 6, PadY = 3, FontPoints = 9;

    private string _text = "";
    private nint _font;
    private uint _fontDpi;
    private bool _disposed;

    public NoteWindow()
    {
        // Layered with full opacity so WS_EX_TRANSPARENT makes it click-through; painted the ordinary way
        Create("KaosNote", WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED | WS_EX_TRANSPARENT,
            WS_POPUP | WS_BORDER, 0, 0, 1, 1);
        SetLayeredWindowAttributes(Hwnd, 0, 255, LWA_ALPHA);
    }

    /// <summary>Shows <paramref name="text"/> near the cursor for <paramref name="milliseconds"/>; a note already showing is replaced.</summary>
    public void Show(string text, int milliseconds)
    {
        if (_disposed || Hwnd == 0)
            return;
        _text = text;
        GetCursorPos(out var cursor);
        var monitor = Native.MonitorFromPoint(cursor, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { CbSize = (uint)sizeof(MONITORINFO) };
        if (!Native.GetMonitorInfoW(monitor, ref info))
            info.RcWork = new RECT(cursor.X - 400, cursor.Y - 300, cursor.X + 400, cursor.Y + 300);
        if (Native.GetDpiForMonitor(monitor, 0, out var dpi, out _) != 0 || dpi == 0)
            dpi = 96;

        var font = GetFont(dpi);
        var textSize = Measure(font, text);
        var w = textSize.Cx + 2 * Scale(PadX, dpi) + 2;
        var h = textSize.Cy + 2 * Scale(PadY, dpi) + 2;
        var gap = Scale(CursorGap, dpi);
        // Below and right of the cursor, kept on the cursor's monitor
        var x = Math.Clamp(cursor.X + gap, info.RcWork.Left, Math.Max(info.RcWork.Left, info.RcWork.Right - w));
        var y = cursor.Y + gap + h <= info.RcWork.Bottom ? cursor.Y + gap : cursor.Y - gap - h;
        y = Math.Clamp(y, info.RcWork.Top, Math.Max(info.RcWork.Top, info.RcWork.Bottom - h));

        if (!SetWindowPos(Hwnd, HWND_TOPMOST, x, y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW))
            Log.Warn($"The note \"{text}\" could not be shown: SetWindowPos failed.");
        else
            Log.Info($"Note \"{text}\" shown at {x},{y} ({w} x {h}).");
        InvalidateRect(Hwnd, 0, true);
        // Setting the same timer again restarts it
        SetTimer(Hwnd, HideTimer, (uint)Math.Max(1, milliseconds), 0);
    }

    protected override nint? OnMessage(uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_MOUSEACTIVATE:
                return MA_NOACTIVATE;
            case WM_TIMER when (nuint)wParam == HideTimer:
                KillTimer(Hwnd, HideTimer);
                SetWindowPos(Hwnd, 0, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_HIDEWINDOW);
                return 0;
            case WM_ERASEBKGND:
                return 1;
            case WM_PAINT:
                Paint();
                return 0;
            default:
                return null;
        }
    }

    private void Paint()
    {
        var dc = BeginPaint(Hwnd, out var ps);
        try
        {
            GetClientRect(Hwnd, out var rect);
            FillRect(dc, rect, Native.GetSysColorBrush(COLOR_INFOBK));
            SetBkMode(dc, TRANSPARENT);
            SetTextColor(dc, Native.GetSysColor(COLOR_INFOTEXT));
            var old = _font != 0 ? SelectObject(dc, _font) : 0;
            fixed (char* text = _text)
                DrawTextW(dc, text, _text.Length, ref rect, DT_SINGLELINE | DT_NOPREFIX | DT_CENTER | DT_VCENTER);
            if (old != 0)
                SelectObject(dc, old);
        }
        finally
        {
            EndPaint(Hwnd, ps);
        }
    }

    private SIZE Measure(nint font, string text)
    {
        var dc = GetDC(Hwnd);
        try
        {
            var old = font != 0 ? SelectObject(dc, font) : 0;
            var rect = new RECT(0, 0, 0, 0);
            fixed (char* p = text)
                DrawTextW(dc, p, text.Length, ref rect, DT_SINGLELINE | DT_NOPREFIX | DT_CALCRECT);
            if (old != 0)
                SelectObject(dc, old);
            return new SIZE(rect.Width, rect.Height);
        }
        finally
        {
            ReleaseDC(Hwnd, dc);
        }
    }

    /// <summary>The system's UI font at <paramref name="dpi"/>; made again only when the DPI changes.</summary>
    private nint GetFont(uint dpi)
    {
        if (_font != 0 && _fontDpi == dpi)
            return _font;
        var font = CreateFontW(-Scale(FontPoints * 96 / 72, dpi), 0, 0, 0, FW_NORMAL, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, "Segoe UI");
        if (font == 0)
            return _font;
        if (_font != 0)
            DeleteObject(_font);
        _font = font;
        _fontDpi = dpi;
        return font;
    }

    private static int Scale(int pixels, uint dpi) => (int)Math.Round(pixels * dpi / 96.0);

    public override void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (Hwnd != 0)
            KillTimer(Hwnd, HideTimer);
        base.Dispose();
        if (_font != 0)
            DeleteObject(_font);
        _font = 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public uint CbSize;
        public RECT RcMonitor, RcWork;
        public uint DwFlags;
    }

    // Used only here, so they are kept out of the shared Win32 class
    private static partial class Native
    {
        [LibraryImport("user32.dll")]
        public static partial nint MonitorFromPoint(POINT point, uint flags);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool GetMonitorInfoW(nint monitor, ref MONITORINFO info);

        [LibraryImport("shcore.dll")]
        public static partial int GetDpiForMonitor(nint monitor, int dpiType, out uint dpiX, out uint dpiY);

        [LibraryImport("user32.dll")]
        public static partial uint GetSysColor(int index);

        [LibraryImport("user32.dll")]
        public static partial nint GetSysColorBrush(int index);
    }
}
