using static Kaos.Engine.Native.Win32;

namespace Kaos.Engine.Tray;

/// <summary>
/// Dark popup menus for this process (the tray menu included). Windows has no public API for it: the
/// calls are undocumented uxtheme.dll exports found by ordinal, the same ones the AutoHotkey version used.
/// </summary>
internal static unsafe class DarkMenus
{
    private const int SetPreferredAppModeOrdinal = 135, FlushMenuThemesOrdinal = 136;
    private const int ForceDark = 2;

    /// <summary>Call once at start-up, before the first menu opens. Never throws: on a Windows without the exports the menus stay light.</summary>
    public static void Enable()
    {
        try
        {
            var module = LoadLibraryExW("uxtheme.dll", 0, LOAD_LIBRARY_SEARCH_SYSTEM32);
            if (module == 0)
                return;
            var setPreferredAppMode = GetProcAddress(module, SetPreferredAppModeOrdinal);
            var flushMenuThemes = GetProcAddress(module, FlushMenuThemesOrdinal);
            if (setPreferredAppMode != 0)
                ((delegate* unmanaged<int, int>)setPreferredAppMode)(ForceDark);
            if (flushMenuThemes != 0)
                ((delegate* unmanaged<void>)flushMenuThemes)();
        }
        catch (Exception e)
        {
            Log.Warn("Dark menus are not available: " + e.Message);
        }
    }
}
