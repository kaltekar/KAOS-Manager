using System.Text.Json.Serialization;
using Kaos.Core.Hotkeys;

namespace Kaos.Core.Settings;

/// <summary>
/// Everything one profile holds. Each profile is complete on its own: there's no inheritance between
/// profiles, so two profiles that differ in one setting are simply two files.
/// </summary>
public sealed class Profile : IJsonOnDeserialized
{
    public const int CurrentSchema = 2;

    /// <summary>
    /// What was dropped when the file was read (bindings for actions that no longer exist), as notes for the
    /// log. Empty for a profile made in code or read without such bindings. Not part of the file.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<string> DroppedOnLoad { get; private set; } = [];

    void IJsonOnDeserialized.OnDeserialized()
    {
        DroppedOnLoad = RemovedBindings.Drop(Bindings);
        AdoptOldThumbnailSizes();
    }

    /// <summary>
    /// Files from before the shared thumbnail size kept a size in the new-thumbnail place and in every saved
    /// thumbnail. Without a <c>size</c> in the file, the shared size becomes the most common saved size (or
    /// the new thumbnail's, when no character has a saved thumbnail); a character whose saved size differs
    /// from the shared size keeps it as its own. The file takes the new shape when it's next saved.
    /// </summary>
    private void AdoptOldThumbnailSizes()
    {
        var saved = new List<(CharacterSettings Character, PixelSize Size)>();
        foreach (var c in Characters.Values)
        {
            if (c.TakeOldThumbnailSize() is { } size)
                saved.Add((c, size));
        }
        var newThumbnail = Thumbnails.TakeOldNewThumbnailSize();
        if (saved.Count == 0 && newThumbnail is null)
            return;
        ThumbnailSizes.Adopt(this, Thumbnails.SizeInFile ? null : newThumbnail ?? Thumbnails.Size, saved);
    }

    public int Schema { get; set; } = CurrentSchema;
    public ClientSettings Clients { get; set; } = new();
    public ThumbnailSettings Thumbnails { get; set; } = new();

    /// <summary>When this profile's hotkeys work, unless a binding says otherwise.</summary>
    public HotkeyCondition HotkeysWhen { get; set; } = HotkeyCondition.EveRunning;

    /// <summary>Per-character settings by character name. Names are matched ignoring case, as EVE does.</summary>
    public Dictionary<string, CharacterSettings> Characters
    {
        get;
        set => field = new Dictionary<string, CharacterSettings>(value, StringComparer.OrdinalIgnoreCase);
    } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Character groups, in the order they're shown. Cycling goes through a group in list order.</summary>
    public List<CharacterGroup> Groups { get; set; } = [];

    public List<Binding> Bindings { get; set; } = [];

    /// <summary>How the profile looks on the Stream Deck; null shows the app's logo.</summary>
    public ProfileIcon? Icon { get; set; }

    /// <summary>Settings for a character, or null when the profile has none for it.</summary>
    public CharacterSettings? Character(string name) => Characters.GetValueOrDefault(name);

    public CharacterGroup? Group(string name) => Groups.Find(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Problems that make the profile unusable as it is, as messages for the user. Empty when it's fine.</summary>
    public List<string> Validate()
    {
        var problems = new List<string>();
        if (Schema != CurrentSchema)
            problems.Add($"schema is {Schema}; this version reads schema {CurrentSchema}.");
        Thumbnails.Validate(problems);
        if (Clients.MinimizeDelayMs is < 0 or > 10_000)
            problems.Add("clients.minimizeDelayMs must be between 0 and 10000.");
        foreach (var (name, c) in Characters)
        {
            if (c.ThumbnailSize is { } t && (t.W < 1 || t.H < 1))
                problems.Add($"The thumbnail of {name} must have a width and height of at least 1.");
            if (c.Window is { } w && (w.W < 1 || w.H < 1))
                problems.Add($"The window of {name} must have a width and height of at least 1.");
        }

        var groupNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in Groups)
        {
            if (string.IsNullOrWhiteSpace(g.Name))
                problems.Add("A group has no name.");
            else if (!groupNames.Add(g.Name))
                problems.Add($"There are two groups called \"{g.Name}\".");
        }

        CheckBindings(Bindings, problems);
        foreach (var b in Bindings)
        {
            if (b.Hotkey is not null && b.Action is CycleGroupAction c && Group(c.Group) is null)
                problems.Add($"{b.Hotkey} cycles the group \"{c.Group}\", which doesn't exist.");
        }
        return problems;
    }

    /// <summary>
    /// Problems with a file's bindings that don't depend on the rest of the file: a binding without a hotkey
    /// or action (a hand-edited null, which the JSON reader lets through), the same hotkey bound twice (held
    /// keys in any order count as the same hotkey), and actions missing what they need.
    /// </summary>
    internal static void CheckBindings(List<Binding> bindings, List<string> problems)
    {
        var hotkeys = new HashSet<Hotkey>();
        var reported = new HashSet<Hotkey>();
        foreach (var b in bindings)
        {
            // Declared non-null, but null in a file reads as null
            if (b.Hotkey is null)
            {
                problems.Add("A binding has no hotkey.");
                continue;
            }
            if (b.Action is null)
            {
                problems.Add($"{b.Hotkey} has no action.");
                continue;
            }
            if (!hotkeys.Add(b.Hotkey) && reported.Add(b.Hotkey))
                problems.Add($"{b.Hotkey} is bound twice.");
            var missing = b.Action switch
            {
                ActivateCharacterAction a when string.IsNullOrWhiteSpace(a.Character) => "a character",
                CycleGroupAction c when string.IsNullOrWhiteSpace(c.Group) => "a group",
                SwitchProfileAction s when string.IsNullOrWhiteSpace(s.Profile) => "a profile",
                _ => null,
            };
            if (missing is not null)
                problems.Add($"The action of {b.Hotkey} needs {missing}.");
        }
    }
}

public sealed class ClientSettings
{
    /// <summary>Minimize the other clients after switching to one. Characters set to never minimize stay open.</summary>
    public bool MinimizeInactive { get; set; }
    public int MinimizeDelayMs { get; set; } = 100;
    public bool AlwaysMaximize { get; set; }

    /// <summary>Move clients back to their saved window positions when they log in.</summary>
    public bool RestorePositions { get; set; }
}

public sealed class ThumbnailSettings
{
    /// <summary>0–100 percent.</summary>
    public int Opacity { get; set; } = 80;
    public bool AlwaysOnTop { get; set; } = true;
    public bool HideWhenEveUnfocused { get; set; }

    /// <summary>
    /// Hide the thumbnail of the active client (the one the active border marks: the client in front, or the
    /// last one used while another program is), showing it again when another client becomes active.
    /// </summary>
    public bool HideActive { get; set; }
    public bool PauseLivePreviews { get; set; }

    /// <summary>Shown while a preview is paused or not available yet.</summary>
    public RgbColor Background { get; set; } = RgbColor.Parse("#57504E");

    /// <summary>
    /// The size of every thumbnail whose character has no size of its own (<see cref="CharacterSettings.ThumbnailSize"/>).
    /// Resizing such a thumbnail with the mouse changes it for all of them.
    /// </summary>
    public PixelSize Size
    {
        get;
        set
        {
            field = value;
            SizeInFile = true;
        }
    } = new(250, 140);

    // Whether Size was set (by the file, when read): a file without it is from before the shared size
    [JsonIgnore]
    internal bool SizeInFile { get; private set; }

    /// <summary>Where a thumbnail goes for a character without a saved place (and at character select).</summary>
    [JsonIgnore]
    public PixelPoint NewThumbnail { get; set; } = new(20, 20);

    [JsonInclude, JsonPropertyName("newThumbnail")]
    internal StoredPosition NewThumbnailInFile
    {
        get => new() { X = NewThumbnail.X, Y = NewThumbnail.Y };
        set
        {
            NewThumbnail = new PixelPoint(value.X, value.Y);
            _oldNewThumbnailSize = value.OldSize;
        }
    }

    private PixelSize? _oldNewThumbnailSize;

    /// <summary>The new thumbnail's size from a file from before the shared size, once (it's then forgotten).</summary>
    internal PixelSize? TakeOldNewThumbnailSize()
    {
        var size = _oldNewThumbnailSize;
        _oldNewThumbnailSize = null;
        return size;
    }

    public PixelSize MinimumSize { get; set; } = new(50, 50);
    public bool Snap { get; set; } = true;
    public int SnapDistance { get; set; } = 20;

    /// <summary>
    /// The settings app's chain between width and height boxes of thumbnail sizes (the thumbnail size, the
    /// minimum, a character's own size): typing one side changes the other to keep the shape. The engine ignores it;
    /// Shift while resizing a thumbnail with the mouse keeps the shape whatever this says.
    /// </summary>
    public bool KeepProportions { get; set; }

    public LabelSettings Label { get; set; } = new();
    public BorderSettings ActiveBorder { get; set; } = new() { Show = true, Color = RgbColor.Parse("#E36A0D"), Thickness = 4 };
    public BorderSettings InactiveBorder { get; set; } = new() { Show = false, Color = RgbColor.Parse("#8A8A8A"), Thickness = 2 };

    /// <summary>
    /// "perCharacterColors" from older files, read and dropped: a character's own colors now always apply
    /// where it sets them. Never written.
    /// </summary>
    [JsonInclude, JsonPropertyName("perCharacterColors")]
    internal bool? RemovedPerCharacterColors { get => null; set { } }

    internal void Validate(List<string> problems)
    {
        if (Opacity is < 0 or > 100)
            problems.Add("thumbnails.opacity must be between 0 and 100.");
        if (Size.W < 1 || Size.H < 1)
            problems.Add("thumbnails.size must have a width and height of at least 1.");
        if (MinimumSize.W < 1 || MinimumSize.H < 1)
            problems.Add("thumbnails.minimumSize must be at least 1 by 1.");
        if (SnapDistance is < 0 or > 500)
            problems.Add("thumbnails.snapDistance must be between 0 and 500.");
        if (Label.Size is < 4 or > 96)
            problems.Add("thumbnails.label.size must be between 4 and 96.");
        if (string.IsNullOrWhiteSpace(Label.Font))
            problems.Add("thumbnails.label.font is empty.");
        if (ActiveBorder.Thickness is < 1 or > 50 || InactiveBorder.Thickness is < 1 or > 50)
            problems.Add("Border thickness must be between 1 and 50.");
    }
}

public enum LabelPosition
{
    [JsonStringEnumMemberName("topLeft")] TopLeft,
    [JsonStringEnumMemberName("topRight")] TopRight,
    [JsonStringEnumMemberName("bottomLeft")] BottomLeft,
    [JsonStringEnumMemberName("bottomRight")] BottomRight,
    [JsonStringEnumMemberName("center")] Center,
}

/// <summary>The character name shown on a thumbnail.</summary>
public sealed class LabelSettings
{
    public bool Show { get; set; } = true;
    public string Font { get; set; } = "Gill Sans MT";

    /// <summary>Size in points.</summary>
    public int Size { get; set; } = 12;
    public RgbColor Color { get; set; } = RgbColor.Parse("#FAC57A");
    public LabelPosition Position { get; set; } = LabelPosition.TopLeft;
    public PixelPoint Margin { get; set; } = new(15, 5);
}

public sealed class BorderSettings
{
    public bool Show { get; set; }
    public RgbColor Color { get; set; }
    public int Thickness { get; set; } = 2;
}

public sealed class CharacterSettings
{
    /// <summary>Saved thumbnail position (its top-left corner). Empty uses the profile's new-thumbnail place.</summary>
    [JsonIgnore]
    public PixelPoint? Thumbnail { get; set; }

    [JsonInclude, JsonPropertyName("thumbnail")]
    internal StoredPosition? ThumbnailInFile
    {
        get => Thumbnail is { } p ? new StoredPosition { X = p.X, Y = p.Y } : null;
        set
        {
            Thumbnail = value is { } v ? new PixelPoint(v.X, v.Y) : null;
            _oldThumbnailSize = value?.OldSize;
        }
    }

    /// <summary>The thumbnail's own size. Empty uses the profile's shared size (<see cref="ThumbnailSettings.Size"/>).</summary>
    public PixelSize? ThumbnailSize { get; set; }

    private PixelSize? _oldThumbnailSize;

    /// <summary>The saved thumbnail's size from a file from before the shared size, once (it's then forgotten).</summary>
    internal PixelSize? TakeOldThumbnailSize()
    {
        var size = _oldThumbnailSize;
        _oldThumbnailSize = null;
        return size;
    }

    /// <summary>Saved client window position.</summary>
    public WindowPlacement? Window { get; set; }

    /// <summary>Colors used instead of the profile's thumbnail colors, each one where it's set.</summary>
    public CharacterColors? Colors { get; set; }

    // Left out when off, so a character listed without settings of its own is written as {}
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NeverMinimize { get; set; }

    /// <summary>Don't show a thumbnail for this character ("Disable thumbnail").</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hidden { get; set; }

    /// <summary>
    /// Added to the settings app's Characters list (Add character, Add all characters, an import). The
    /// settings app's bookkeeping only: the engine ignores it, and an entry the engine makes for a saved
    /// position leaves it off. Files without it list an entry that has settings of its own
    /// (<see cref="HasOwnSettings"/>); see the settings app's KnownCharacters.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Listed { get; set; }

    /// <summary>Settings that differ from the profile's defaults other than the layout (positions, thumbnail size): colors, never minimize, disable thumbnail.</summary>
    [JsonIgnore]
    public bool HasOwnSettings => Colors is not null || NeverMinimize || Hidden;
}

/// <summary>A character's own colors. Each one left empty uses the thumbnail default.</summary>
public sealed class CharacterColors
{
    public RgbColor? Label { get; set; }
    public RgbColor? ActiveBorder { get; set; }
    public RgbColor? InactiveBorder { get; set; }
}

public sealed class CharacterGroup
{
    public required string Name { get; set; }
    public List<string> Characters { get; set; } = [];
}
