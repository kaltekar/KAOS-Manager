using System.Globalization;

namespace Kaos.Core.Hotkeys;

/// <summary>
/// Names for keys and mouse buttons, as stored in settings files and shown in the UI. Names are matched
/// ignoring case. Every virtual key without a name here can still be used as "Vk" plus two hex digits,
/// for example "Vk3A", so any key a keyboard sends can be bound.
/// </summary>
public static class KeyNames
{
    private static readonly Dictionary<ushort, string> NameOf = [];
    private static readonly Dictionary<string, ushort> CodeOf = new(StringComparer.OrdinalIgnoreCase);

    static KeyNames()
    {
        // Mouse
        Add(0x01, "LeftButton"); Add(0x02, "RightButton"); Add(0x04, "MiddleButton");
        Add(0x05, "XButton1"); Add(0x06, "XButton2");
        Add(InputKey.WheelUpCode, "WheelUp"); Add(InputKey.WheelDownCode, "WheelDown");
        Add(InputKey.WheelLeftCode, "WheelLeft"); Add(InputKey.WheelRightCode, "WheelRight");

        // Modifiers: either side, then sided
        Add(0x11, "Ctrl"); Add(0x10, "Shift"); Add(0x12, "Alt"); Add(InputKey.WinCode, "Win");
        Add(0xA2, "LeftCtrl"); Add(0xA3, "RightCtrl"); Add(0xA0, "LeftShift"); Add(0xA1, "RightShift");
        Add(0xA4, "LeftAlt"); Add(0xA5, "RightAlt"); Add(0x5B, "LeftWin"); Add(0x5C, "RightWin");

        // Letters, digits, function keys
        for (var c = 'A'; c <= 'Z'; c++)
            Add(c, c.ToString());
        for (var d = 0; d <= 9; d++)
            Add((ushort)('0' + d), d.ToString(CultureInfo.InvariantCulture));
        for (var f = 1; f <= 24; f++)
            Add((ushort)(0x70 + f - 1), "F" + f.ToString(CultureInfo.InvariantCulture));

        // Numpad
        for (var n = 0; n <= 9; n++)
            Add((ushort)(0x60 + n), "Numpad" + n.ToString(CultureInfo.InvariantCulture));
        Add(0x6A, "NumpadMultiply"); Add(0x6B, "NumpadAdd"); Add(0x6C, "NumpadSeparator");
        Add(0x6D, "NumpadSubtract"); Add(0x6E, "NumpadDecimal"); Add(0x6F, "NumpadDivide");

        // Editing and navigation
        Add(0x08, "Backspace"); Add(0x09, "Tab"); Add(0x0C, "Clear"); Add(0x0D, "Enter"); Add(0x13, "Pause");
        Add(0x14, "CapsLock"); Add(0x1B, "Escape"); Add(0x20, "Space"); Add(0x21, "PageUp"); Add(0x22, "PageDown");
        Add(0x23, "End"); Add(0x24, "Home"); Add(0x25, "Left"); Add(0x26, "Up"); Add(0x27, "Right"); Add(0x28, "Down");
        Add(0x2C, "PrintScreen"); Add(0x2D, "Insert"); Add(0x2E, "Delete"); Add(0x5D, "Menu");
        Add(0x90, "NumLock"); Add(0x91, "ScrollLock");

        // Punctuation (names for a US layout; the key is the same on other layouts)
        Add(0xBA, "Semicolon"); Add(0xBB, "Equals"); Add(0xBC, "Comma"); Add(0xBD, "Minus"); Add(0xBE, "Period");
        Add(0xBF, "Slash"); Add(0xC0, "Backquote"); Add(0xDB, "LeftBracket"); Add(0xDC, "Backslash");
        Add(0xDD, "RightBracket"); Add(0xDE, "Quote"); Add(0xE2, "IntlBackslash");

        // Media and browser keys
        Add(0xA6, "BrowserBack"); Add(0xA7, "BrowserForward"); Add(0xA8, "BrowserRefresh"); Add(0xA9, "BrowserStop");
        Add(0xAA, "BrowserSearch"); Add(0xAB, "BrowserFavorites"); Add(0xAC, "BrowserHome");
        Add(0xAD, "VolumeMute"); Add(0xAE, "VolumeDown"); Add(0xAF, "VolumeUp");
        Add(0xB0, "MediaNext"); Add(0xB1, "MediaPrevious"); Add(0xB2, "MediaStop"); Add(0xB3, "MediaPlayPause");
        Add(0xB4, "LaunchMail"); Add(0xB5, "LaunchMedia"); Add(0xB6, "LaunchApp1"); Add(0xB7, "LaunchApp2");
    }

    private static void Add(ushort code, string name)
    {
        NameOf.Add(code, name);
        CodeOf.Add(name, code);
    }

    /// <summary>Every key that has a name, in a stable order.</summary>
    public static IEnumerable<InputKey> Named => NameOf.Keys.Order().Select(c => new InputKey(c));

    public static string Format(InputKey key) =>
        NameOf.TryGetValue(key.Code, out var name) ? name
        : key.Code is >= 0x01 and <= 0xFE ? "Vk" + key.Code.ToString("X2", CultureInfo.InvariantCulture)
        : "Invalid";

    public static bool TryParse(string? name, out InputKey key)
    {
        key = default;
        name = name?.Trim();
        if (string.IsNullOrEmpty(name))
            return false;
        if (CodeOf.TryGetValue(name, out var code))
        {
            key = new InputKey(code);
            return true;
        }
        if (name.Length == 4 && name.StartsWith("Vk", StringComparison.OrdinalIgnoreCase)
            && ushort.TryParse(name.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code)
            && code is >= 0x01 and <= 0xFE)
        {
            key = new InputKey(code);
            return true;
        }
        return false;
    }
}
