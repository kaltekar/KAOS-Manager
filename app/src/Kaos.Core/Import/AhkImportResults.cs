using Kaos.Core.Hotkeys;
using Kaos.Core.Settings;

namespace Kaos.Core.Import;

/// <summary>Which version wrote a profile file being imported.</summary>
public enum ProfileFormat
{
    /// <summary>EVE-ALT Preview 1.x, the AutoHotkey version: converted with <see cref="AhkImporter"/>.</summary>
    Ahk,
    /// <summary>This version's own format (a profile with a "schema" number), read as it is.</summary>
    Current,
}

/// <summary>One profile to import: from the AutoHotkey version (converted), or a profile file of this version.</summary>
public sealed class AhkProfileImport
{
    /// <summary>The profile's name where it came from (its file name, decoded for the AHK version).</summary>
    public required string OldName { get; init; }

    /// <summary>Which version wrote it; null when the file couldn't be opened or read as JSON, so it's unknown.</summary>
    public ProfileFormat? Format { get; init; } = ProfileFormat.Ahk;

    /// <summary>The name to import it under: <see cref="OldName"/>, or a changed one when the old name can't be a file name now.</summary>
    public required string Name { get; init; }

    /// <summary>The converted profile, which passes <see cref="Profile.Validate"/>. Null when the old profile couldn't be read.</summary>
    public Profile? Profile { get; init; }

    /// <summary>Why the old profile couldn't be read, or null.</summary>
    public string? Error { get; init; }

    /// <summary>Things that didn't convert exactly, in plain English: hotkeys that couldn't be read, values set to the nearest limit.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
}

/// <summary>The app-wide settings of the AutoHotkey version, converted.</summary>
public sealed class AhkAppImport
{
    /// <summary>App-wide bindings: the suspend hotkey.</summary>
    public IReadOnlyList<Binding> Bindings { get; init; } = [];

    /// <summary>The profile the old version had loaded last, or null.</summary>
    public string? LastProfile { get; init; }

    public IReadOnlyList<string> Notes { get; init; } = [];
}

/// <summary>Everything found in a folder of the AutoHotkey version's profiles, or in the files picked to import.</summary>
public sealed class AhkFolderImport
{
    /// <summary>The folder read; for picked files, the folder of the first one.</summary>
    public required string Folder { get; init; }

    /// <summary>Why the folder couldn't be read at all, or null.</summary>
    public string? Error { get; init; }

    /// <summary>The profiles found, sorted by name.</summary>
    public IReadOnlyList<AhkProfileImport> Profiles { get; init; } = [];

    /// <summary>The app-wide settings (EVE-ALT-Preview.json), or null when the folder has none.</summary>
    public AhkAppImport? App { get; init; }
}
