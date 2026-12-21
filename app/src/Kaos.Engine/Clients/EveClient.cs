namespace Kaos.Engine.Clients;

/// <summary>
/// One EVE client window. The tracker keeps <see cref="Title"/> and <see cref="Character"/> up to date, so
/// they always describe the window as last seen; the window handle and process never change.
/// </summary>
internal sealed class EveClient
{
    public nint Hwnd { get; }

    public uint ProcessId { get; }

    /// <summary>The window title as last seen.</summary>
    public string Title { get; private set; }

    /// <summary>The logged-in character's name, or "" at character select (title "EVE").</summary>
    public string Character { get; private set; }

    public bool AtCharacterSelect => Character.Length == 0;

    internal EveClient(nint hwnd, uint processId, string title, string character)
    {
        Hwnd = hwnd;
        ProcessId = processId;
        Title = title;
        Character = character;
    }

    /// <summary>Stores a new title and returns the character it had before.</summary>
    internal string Update(string title, string character)
    {
        var previous = Character;
        Title = title;
        Character = character;
        return previous;
    }

    /// <summary>
    /// Reads a client title: "EVE" at character select, "EVE - Name" once logged in. Returns false for any
    /// other title. "EVE" has to stand alone as a word, so a title like "EVEREST" isn't taken for a client.
    /// </summary>
    internal static bool TryParseTitle(string title, out string character)
    {
        character = "";
        if (!title.StartsWith("EVE", StringComparison.OrdinalIgnoreCase))
            return false;
        var rest = title.AsSpan(3);
        if (rest.Length > 0 && (char.IsLetterOrDigit(rest[0]) || rest[0] == '_'))
            return false;
        rest = rest.TrimStart();
        if (rest.Length > 0 && rest[0] == '-')
            rest = rest[1..];
        character = rest.Trim().ToString();
        return true;
    }

    public override string ToString() => Character.Length == 0 ? $"EVE client {Hwnd:X} (character select)" : $"EVE client {Hwnd:X} ({Character})";
}
