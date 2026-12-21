using Kaos.Core.Settings;

namespace Kaos.Settings.Pages.Characters;

/// <summary>
/// Works out which characters a profile knows about: those it has settings or a hotkey for, those online
/// now and those in its groups. Shared by the Characters and Groups pages.
/// </summary>
public static class KnownCharacters
{
    /// <summary>
    /// Every character from those sources, once each (names compared ignoring case) and sorted by name. A
    /// name is spelled as the profile's own entry has it, else as the running client reports it, else as a
    /// group has it, else as a hotkey has it.
    /// </summary>
    public static List<string> Merge(Profile profile, IEnumerable<string> online)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? name)
        {
            if (name is not null && name.Trim() is { Length: > 0 } trimmed)
                names.TryAdd(trimmed, trimmed);
        }

        foreach (var name in profile.Characters.Keys)
            Add(name);
        foreach (var name in online)
            Add(name);
        foreach (var group in profile.Groups)
        {
            foreach (var name in group.Characters)
                Add(name);
        }
        foreach (var binding in profile.Bindings)
        {
            if (binding?.Action is Core.Hotkeys.ActivateCharacterAction a)
                Add(a.Character);
        }

        var list = names.Values.ToList();
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    /// <summary>
    /// The characters the Characters page lists, sorted by name: entries marked
    /// <see cref="CharacterSettings.Listed"/> (added with Add character, Add all characters or an import),
    /// and, for files from before the mark, entries with settings of their own
    /// (<see cref="CharacterSettings.HasOwnSettings"/>), empty entries (<c>{}</c>, which only adding made)
    /// and characters with a hotkey. An entry holding only positions (the engine's layout saves) and a group
    /// member don't list a character. A name is spelled as its entry has it, else as its hotkey has it.
    /// </summary>
    public static List<string> Listed(Profile profile)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? name)
        {
            if (name is not null && name.Trim() is { Length: > 0 } trimmed)
                names.TryAdd(trimmed, trimmed);
        }

        foreach (var (name, settings) in profile.Characters)
        {
            if (settings is not null && ListsCharacter(settings))
                Add(name);
        }
        foreach (var binding in profile.Bindings)
        {
            if (binding?.Action is Core.Hotkeys.ActivateCharacterAction a)
                Add(a.Character);
        }

        var list = names.Values.ToList();
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    /// <summary>
    /// An entry that lists its character on the Characters page by itself: marked listed, with settings of its
    /// own, or empty. (A hotkey lists a character too.)
    /// </summary>
    public static bool ListsCharacter(CharacterSettings settings) =>
        settings.Listed || settings.HasOwnSettings || settings is { Thumbnail: null, ThumbnailSize: null, Window: null };

}
