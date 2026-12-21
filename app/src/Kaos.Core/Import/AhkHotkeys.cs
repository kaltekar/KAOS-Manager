using Kaos.Core.Hotkeys;

namespace Kaos.Core.Import;

/// <summary>An AutoHotkey hotkey converted to the new format, with the binding options its symbols asked for.</summary>
/// <param name="Hotkey">The combination.</param>
/// <param name="AllowExtraModifiers">The AHK hotkey had *: it also fires with other modifiers held.</param>
/// <param name="Notes">Where the new hotkey behaves differently from the old one.</param>
public sealed record AhkHotkey(Hotkey Hotkey, bool AllowExtraModifiers, IReadOnlyList<string> Notes);

/// <summary>
/// Reads AutoHotkey hotkey text, as the AHK version stored it, into the new format:
/// <list type="bullet">
/// <item>^ Ctrl, ! Alt, + Shift, # Win; with &lt; or &gt; in front, the left or right one (&lt;^ is LeftCtrl).</item>
/// <item>"a &amp; b": a is held, b triggers ("XButton1 &amp; 1" becomes XButton1 + 1).</item>
/// <item>~ (the key also reaches the game) is dropped with a note: the app never passes keys to the game. * allows extra modifiers, $ is dropped.</item>
/// <item>AHK key names (LControl, PgUp, AppsKey, NumpadDot, vk41...) become the new names.</item>
/// </list>
/// </summary>
public static class AhkHotkeys
{
    // AHK names that differ from the new ones. Names that are the same in both (F1, Numpad1, XButton1,
    // Space, a letter or digit) are found by KeyNames directly
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Control"] = "Ctrl", ["LControl"] = "LeftCtrl", ["LCtrl"] = "LeftCtrl", ["RControl"] = "RightCtrl", ["RCtrl"] = "RightCtrl",
        ["LShift"] = "LeftShift", ["RShift"] = "RightShift", ["LAlt"] = "LeftAlt", ["RAlt"] = "RightAlt",
        ["LWin"] = "LeftWin", ["RWin"] = "RightWin",
        ["LButton"] = "LeftButton", ["RButton"] = "RightButton", ["MButton"] = "MiddleButton",
        ["Esc"] = "Escape", ["BS"] = "Backspace", ["Del"] = "Delete", ["Ins"] = "Insert",
        ["PgUp"] = "PageUp", ["PgDn"] = "PageDown", ["Return"] = "Enter", ["AppsKey"] = "Menu",
        ["NumpadDot"] = "NumpadDecimal", ["NumpadDiv"] = "NumpadDivide", ["NumpadMult"] = "NumpadMultiply",
        ["NumpadSub"] = "NumpadSubtract", ["Media_Prev"] = "MediaPrevious",
        ["CtrlBreak"] = "Vk03", ["Sleep"] = "Vk5F", ["Help"] = "Vk2F",
    };

    // Number pad keys AHK tells apart from the main keys by scan code; the new version goes by virtual key,
    // which they share with the main key
    private static readonly Dictionary<string, string> NumpadNavigation = new(StringComparer.OrdinalIgnoreCase)
    {
        ["NumpadEnter"] = "Enter", ["NumpadIns"] = "Insert", ["NumpadEnd"] = "End", ["NumpadDown"] = "Down",
        ["NumpadPgDn"] = "PageDown", ["NumpadLeft"] = "Left", ["NumpadClear"] = "Clear", ["NumpadRight"] = "Right",
        ["NumpadHome"] = "Home", ["NumpadUp"] = "Up", ["NumpadPgUp"] = "PageUp", ["NumpadDel"] = "Delete",
    };

    // Characters AHK accepts as key names, with their key on a US layout
    private static readonly Dictionary<char, string> Punctuation = new()
    {
        [';'] = "Semicolon", ['='] = "Equals", [','] = "Comma", ['-'] = "Minus", ['.'] = "Period", ['/'] = "Slash",
        ['`'] = "Backquote", ['['] = "LeftBracket", ['\\'] = "Backslash", [']'] = "RightBracket", ['\''] = "Quote",
    };

    /// <summary>Converts AHK hotkey text. False with a plain-English reason when it can't be read.</summary>
    public static bool TryConvert(string? text, out AhkHotkey result, out string error)
    {
        result = null!;
        var notes = new List<string>();
        var t = (text ?? "").Trim();
        if (t.Length == 0)
        {
            error = "The hotkey is empty.";
            return false;
        }

        // "F1 Up" fired when the key was released
        if (t.Length > 3 && t.EndsWith(" up", StringComparison.OrdinalIgnoreCase))
        {
            t = t[..^3].TrimEnd();
            notes.Add($"\"{text!.Trim()}\" fired when the key was released; it now fires when the key goes down.");
        }

        // "a & b": a is held. An & on its own (or as the key after modifiers) is a key, not a combination
        string? first = null;
        var amp = t.IndexOf('&', 1);
        if (amp > 0 && amp < t.Length - 1)
        {
            first = t[..amp].Trim();
            t = t[(amp + 1)..].Trim();
            if (first.Length == 0 || t.Length == 0)
            {
                error = $"\"{text}\" isn't a hotkey.";
                return false;
            }
        }

        var held = new List<InputKey>();
        if (first is not null)
        {
            if (!ReadPart(first, held, notes, out var prefixKey, out var prefixPassThrough, out _, out error))
                return false;
            held.Add(prefixKey);
            if (!prefixKey.IsModifier && !prefixPassThrough)
                notes.Add($"In the old version {prefixKey} did nothing on its own while it was part of \"{text!.Trim()}\"; now it still does its normal job.");
        }

        if (!ReadPart(t, held, notes, out var trigger, out var passThrough, out var extraModifiers, out error))
            return false;
        if (passThrough)
            notes.Add($"\"{text!.Trim()}\" let {trigger} through to the game; now the game doesn't get it.");

        // Two held keys the same (^Ctrl & 1): keep one
        var distinct = new List<InputKey>();
        foreach (var k in held)
        {
            if (!distinct.Contains(k))
                distinct.Add(k);
        }

        try
        {
            result = new AhkHotkey(new Hotkey(trigger, distinct), extraModifiers, notes);
        }
        catch (ArgumentException e)
        {
            error = $"\"{text!.Trim()}\" can't be used: {e.Message}";
            return false;
        }
        error = "";
        return true;
    }

    /// <summary>Reads one side of a hotkey: modifier symbols, then a key name.</summary>
    private static bool ReadPart(string part, List<InputKey> held, List<string> notes, out InputKey key,
        out bool passThrough, out bool extraModifiers, out string error)
    {
        passThrough = extraModifiers = false;
        key = default;
        var i = 0;
        char? side = null;
        // A symbol is only a prefix while something follows it: "^+" is Ctrl and the + key
        for (; i < part.Length - 1 && "~*$<>^!+#".Contains(part[i]); i++)
        {
            var c = part[i];
            switch (c)
            {
                case '~': passThrough = true; break;
                case '*': extraModifiers = true; break;
                case '<' or '>': side = c; break;
                case '^' or '!' or '+' or '#':
                    held.Add(Modifier(c, side));
                    side = null;
                    break;
            }
        }
        var name = part[i..].Trim();
        if (!TryKey(name, notes, out key))
        {
            error = name.Length == 0 ? $"\"{part}\" has no key." : $"\"{name}\" isn't a key the new version knows.";
            return false;
        }
        error = "";
        return true;
    }

    private static InputKey Modifier(char symbol, char? side) => (symbol, side) switch
    {
        ('^', '<') => InputKey.Parse("LeftCtrl"),
        ('^', '>') => InputKey.Parse("RightCtrl"),
        ('^', _) => InputKey.Ctrl,
        ('!', '<') => InputKey.Parse("LeftAlt"),
        ('!', '>') => InputKey.Parse("RightAlt"),
        ('!', _) => InputKey.Alt,
        ('+', '<') => InputKey.Parse("LeftShift"),
        ('+', '>') => InputKey.Parse("RightShift"),
        ('+', _) => InputKey.Shift,
        ('#', '<') => InputKey.Parse("LeftWin"),
        ('#', '>') => InputKey.Parse("RightWin"),
        _ => InputKey.Win,
    };

    /// <summary>An AHK key name as a key of the new version.</summary>
    private static bool TryKey(string name, List<string> notes, out InputKey key)
    {
        key = default;
        if (name.Length == 0)
            return false;
        if (name.Length == 1 && Punctuation.TryGetValue(name[0], out var punctuation))
        {
            notes.Add($"The key \"{name}\" was taken to be {punctuation}, where it is on a US keyboard. Check it if you use another layout.");
            return KeyNames.TryParse(punctuation, out key);
        }
        if (NumpadNavigation.TryGetValue(name, out var shared))
        {
            notes.Add($"{name} is now {shared}: the new version doesn't tell the number pad's key from the main {shared} key.");
            return KeyNames.TryParse(shared, out key);
        }
        if (Aliases.TryGetValue(name, out var alias))
            return KeyNames.TryParse(alias, out key);

        // vk41sc01E: the virtual key is enough
        if (name.StartsWith("vk", StringComparison.OrdinalIgnoreCase) && name.Length > 4
            && name.IndexOf("sc", StringComparison.OrdinalIgnoreCase) == 4)
            name = name[..4];
        if (KeyNames.TryParse(name, out key))
            return true;
        // Browser_Back, Volume_Mute, Launch_App1...
        return name.Contains('_') && KeyNames.TryParse(name.Replace("_", ""), out key);
    }
}
