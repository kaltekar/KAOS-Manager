using System.Runtime.InteropServices;
using Kaos.Engine.Native;
using Kaos.Engine.Windows;
using static Kaos.Engine.Native.Win32;

namespace Kaos.Engine.Tray;

/// <summary>
/// The notification-area icon and its menu. Everything here runs on the main thread: Windows delivers the
/// icon's messages to <see cref="MainWindow"/>, and the menu has to be shown from the thread that owns that window.
/// </summary>
internal sealed unsafe partial class TrayIcon : IDisposable
{
    private const uint IconId = 1;
    private const int MaxTipLength = 127;
    private const int IdiApplication = 32512;
    private const int SM_CXSMICON = 49;

    /// <summary>The suspend icon's manifest resource name, the LogicalName in Kaos.Engine.csproj.</summary>
    internal const string SuspendIconResource = "Kaos.Engine.Icon-Suspend.ico";

    private readonly MainWindow _main;
    private readonly Func<IReadOnlyList<TrayMenuItem>> _buildMenu;
    private readonly nint _normalIcon, _suspendIcon;
    private readonly bool _ownsNormalIcon, _ownsSuspendIcon;
    private string _tooltip;
    private bool _suspended;
    private bool _menuOpen;
    private bool _disposed;

    /// <summary>Double click or keyboard select on the icon (a single click opens the menu).</summary>
    public Action? DefaultAction { get; set; }

    /// <summary>
    /// The menu closed, after the chosen item (if any) ran. While it was open this process had the focus,
    /// which the client tracker's hooks don't report, so anything that depends on the foreground window
    /// has to look again here.
    /// </summary>
    public Action? MenuClosed { get; set; }

    /// <param name="buildMenu">Called each time the menu opens, so it always reflects the current state.</param>
    public TrayIcon(MainWindow main, string tooltip, Func<IReadOnlyList<TrayMenuItem>> buildMenu)
    {
        _main = main;
        _buildMenu = buildMenu;
        _tooltip = Clip(tooltip);

        var path = Environment.ProcessPath;
        var normal = ExtractSmallIcon(path, 0);
        _ownsNormalIcon = normal != 0;
        _normalIcon = normal != 0 ? normal : LoadIconW(0, IdiApplication);

        // The suspend icon is Icon-Suspend.ico, embedded in the exe as a manifest resource (see the project
        // file), at the size the exe's own small icon has; without it the normal icon is used
        var suspend = IconFile.LoadEmbedded(SuspendIconResource, Native.GetSystemMetrics(SM_CXSMICON));
        if (suspend == 0)
            Log.Warn("The suspend tray icon could not be loaded; the normal icon shows while hotkeys are suspended.");
        _ownsSuspendIcon = suspend != 0;
        _suspendIcon = suspend != 0 ? suspend : _normalIcon;

        // MainWindow's callbacks are single delegates, so this class is their only user
        _main.TrayMessage = OnTrayMessage;
        _main.TaskbarCreated = () => Notify(NIM_ADD);
        Notify(NIM_ADD);
    }

    public void SetTooltip(string text)
    {
        _tooltip = Clip(text);
        Notify(NIM_MODIFY);
    }

    public void SetSuspended(bool suspended)
    {
        if (_suspended == suspended)
            return;
        _suspended = suspended;
        Notify(NIM_MODIFY);
        Log.Info($"Tray icon: {(suspended ? "suspend" : "normal")} icon{(_suspendIcon == _normalIcon ? " (no suspend icon loaded)" : "")}.");
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _main.TrayMessage = null;
        _main.TaskbarCreated = null;
        var data = NewData(0);
        Shell_NotifyIconW(NIM_DELETE, data);
        if (_ownsNormalIcon)
            DestroyIcon(_normalIcon);
        if (_ownsSuspendIcon)
            DestroyIcon(_suspendIcon);
    }

    private static string Clip(string text) => text.Length > MaxTipLength ? text[..MaxTipLength] : text;

    private static nint ExtractSmallIcon(string? path, int index)
    {
        if (path is null)
            return 0;
        nint small = 0;
        ExtractIconExW(path, index, null, &small, 1);
        return small; // stays 0 when the exe has no icon at this index
    }

    private NOTIFYICONDATAW NewData(uint flags)
    {
        var data = new NOTIFYICONDATAW
        {
            CbSize = (uint)sizeof(NOTIFYICONDATAW),
            HWnd = _main.Hwnd,
            UID = IconId,
            UFlags = flags,
            UCallbackMessage = MainWindow.WM_TRAY,
            HIcon = _suspended ? _suspendIcon : _normalIcon,
        };
        _tooltip.AsSpan().CopyTo(new Span<char>(data.SzTip, MaxTipLength));
        return data;
    }

    /// <summary>Adds the icon (NIM_ADD, also after Explorer restarts) or updates it (NIM_MODIFY).</summary>
    private void Notify(uint message)
    {
        if (_disposed)
            return;
        try
        {
            // NIF_SHOWTIP is needed because version 4 hides the tooltip unless it's asked for
            var data = NewData(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
            if (!Shell_NotifyIconW(message, data))
            {
                // Right after logging in Explorer may not have a taskbar yet; TaskbarCreated adds the icon later
                Log.Warn($"Shell_NotifyIcon({message}) failed; the tray icon is not shown for now.");
                return;
            }
            if (message == NIM_ADD)
            {
                // Version 4 delivers the click position in the message and the events used below
                data.UVersion = NOTIFYICON_VERSION_4;
                Shell_NotifyIconW(NIM_SETVERSION, data);
            }
        }
        catch (Exception e)
        {
            Log.Error("Updating the tray icon failed.", e);
        }
    }

    // A click waits out the double-click time before opening the menu, so a double click opens settings instead
    private nuint _clickTimer;
    private long _ignoreSelectUntil;

    private void OnTrayMessage(uint evt, int x, int y)
    {
        switch (evt)
        {
            case WM_CONTEXTMENU:
                CancelClick();
                ShowMenu(x, y);
                break;
            case NIN_SELECT:
                // A double click arrives as select, double-click, select: the second select is part of it
                if (_clickTimer != 0 || Environment.TickCount64 < _ignoreSelectUntil)
                    break;
                _clickTimer = _main.StartTimer((int)GetDoubleClickTime(), () =>
                {
                    _clickTimer = 0;
                    ShowMenu(x, y);
                });
                break;
            case WM_LBUTTONDBLCLK:
                CancelClick();
                _ignoreSelectUntil = Environment.TickCount64 + GetDoubleClickTime();
                Run(DefaultAction);
                break;
            case NIN_KEYSELECT:
                Run(DefaultAction);
                break;
        }
    }

    private void CancelClick()
    {
        if (_clickTimer != 0)
            _main.StopTimer(_clickTimer);
        _clickTimer = 0;
    }

    private void ShowMenu(int x, int y)
    {
        // The menu loop dispatches messages, so a second click on the icon can arrive while it's open
        if (_menuOpen)
            return;
        _menuOpen = true;
        Action? chosen = null;
        nint menu = 0;
        try
        {
            var commands = new List<TrayMenuItem>();
            menu = BuildMenu(_buildMenu(), commands);

            // Without being the foreground window the menu would not close when the user clicks elsewhere
            SetForegroundWindow(_main.Hwnd);
            var command = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_NONOTIFY, x, y, _main.Hwnd, 0);
            // The documented workaround for the same reason: a message to the window ends the menu's tracking state
            PostMessageW(_main.Hwnd, WM_NULL, 0, 0);

            if (command > 0 && command <= commands.Count)
                chosen = commands[command - 1].OnClick;
        }
        catch (Exception e)
        {
            Log.Error("The tray menu failed.", e);
        }
        finally
        {
            if (menu != 0)
                DestroyMenu(menu); // also destroys its submenus
            _menuOpen = false;
        }
        Run(chosen);
        Run(MenuClosed);
    }

    /// <summary>
    /// Builds the native menu. Each clickable item gets the next command number (starting at 1) and is
    /// added to <paramref name="commands"/> at that number minus one, to look up what was chosen.
    /// </summary>
    private static nint BuildMenu(IReadOnlyList<TrayMenuItem> items, List<TrayMenuItem> commands)
    {
        var menu = CreatePopupMenu();
        var position = 0;
        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                AppendMenuW(menu, MF_SEPARATOR, 0, null);
                position++;
                continue;
            }

            // A single & would turn the next letter into an underlined shortcut; profile names can contain one
            var text = item.Text.Replace("&", "&&");
            var flags = MF_STRING;
            if (item.Checked)
                flags |= MF_CHECKED;
            // A submenu with nothing in it would just open an empty box
            if (!item.Enabled || item.Children is { Count: 0 })
                flags |= MF_GRAYED;

            if (item.Children is { Count: > 0 })
            {
                var submenu = BuildMenu(item.Children, commands);
                AppendMenuW(menu, flags | MF_POPUP, (nuint)submenu, text);
            }
            else
            {
                commands.Add(item);
                AppendMenuW(menu, flags, (nuint)commands.Count, text);
            }
            if (item.IsDefault)
                Native.SetMenuDefaultItem(menu, (uint)position, 1);
            position++;
        }
        return menu;
    }

    private static void Run(Action? action)
    {
        if (action is null)
            return;
        try
        {
            action();
        }
        catch (Exception e)
        {
            Log.Error("A tray action failed.", e);
        }
    }

    // Used only here, so they are kept out of the shared Win32 class
    private static partial class Native
    {
        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool SetMenuDefaultItem(nint menu, uint item, uint byPosition);

        [LibraryImport("user32.dll")]
        public static partial int GetSystemMetrics(int index);
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDoubleClickTime();
}
