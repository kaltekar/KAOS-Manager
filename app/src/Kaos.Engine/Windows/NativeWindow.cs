using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kaos.Engine.Native;
using static Kaos.Engine.Native.Win32;

namespace Kaos.Engine.Windows;

/// <summary>
/// A Win32 window owned by a C# object. Messages go to <see cref="OnMessage"/>; an exception there is
/// logged and the message falls back to the default handling, so one bad message can't end the engine.
/// </summary>
internal abstract unsafe class NativeWindow : IDisposable
{
    private const uint WM_NCDESTROY = 0x0082;
    private static readonly HashSet<string> Registered = [];
    private GCHandle _self;

    public nint Hwnd { get; private set; }

    protected static nint Instance { get; } = GetModuleHandleW(null);

    protected void Create(string className, uint exStyle, uint style, int x, int y, int w, int h, nint owner = 0, string? title = null)
    {
        Register(className);
        Hwnd = CreateWindowExW(exStyle, className, title, style, x, y, w, h, owner, 0, Instance, 0);
        if (Hwnd == 0)
            throw new InvalidOperationException($"CreateWindowEx failed for {className}: error {Marshal.GetLastPInvokeError()}");
        _self = GCHandle.Alloc(this);
        SetWindowLongPtrW(Hwnd, GWLP_USERDATA, GCHandle.ToIntPtr(_self));
    }

    private static void Register(string className)
    {
        if (!Registered.Add(className))
            return;
        fixed (char* name = className)
        {
            var wc = new WNDCLASSEXW
            {
                CbSize = (uint)sizeof(WNDCLASSEXW),
                LpfnWndProc = &WndProc,
                HInstance = Instance,
                HCursor = LoadCursorW(0, IDC_ARROW),
                LpszClassName = name,
            };
            if (RegisterClassExW(wc) == 0)
                throw new InvalidOperationException($"RegisterClassEx failed for {className}: error {Marshal.GetLastPInvokeError()}");
        }
    }

    /// <summary>Handles a message. Return null for the default handling.</summary>
    protected abstract nint? OnMessage(uint msg, nint wParam, nint lParam);

    [UnmanagedCallersOnly]
    private static nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        var data = GetWindowLongPtrW(hwnd, GWLP_USERDATA);
        if (data != 0 && GCHandle.FromIntPtr(data).Target is NativeWindow window)
        {
            if (msg == WM_NCDESTROY)
            {
                SetWindowLongPtrW(hwnd, GWLP_USERDATA, 0);
                window._self.Free();
                window.Hwnd = 0;
            }
            else
            {
                try
                {
                    if (window.OnMessage(msg, wParam, lParam) is { } result)
                        return result;
                }
                catch (Exception e)
                {
                    Log.Error($"{window.GetType().Name} message 0x{msg:X4}", e);
                }
            }
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    public virtual void Dispose()
    {
        if (Hwnd != 0)
            DestroyWindow(Hwnd);
        GC.SuppressFinalize(this);
    }

    /// <summary>Runs a callback from Windows, logging instead of letting an exception reach native code.</summary>
    public static void Guard(Action action, [CallerMemberName] string where = "")
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Log.Error(where, e);
        }
    }
}
