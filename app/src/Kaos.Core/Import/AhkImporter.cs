using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kaos.Core.Hotkeys;
using Kaos.Core.Settings;

namespace Kaos.Core.Import;

/// <summary>
/// Converts the AutoHotkey version's settings to the new format. The AHK version keeps them in
/// %APPDATA%\EVE-ALT Preview\profiles: one file per profile (&lt;name&gt;.json, with characters Windows doesn't
/// allow written as %XX) and the app-wide settings in EVE-ALT-Preview.json in the same folder. Only reads;
/// never writes into the old folder.
/// </summary>
/// <remarks>
/// What maps where:
/// <list type="bullet">
/// <item>Client Settings: MinimizeInactiveClients, Minimize_Delay, AlwaysMaximize, TrackClientPossitions (restore positions), Dont_Minimize_Clients (never minimize).</item>
/// <item>Thumbnail Settings: every setting, to <c>thumbnails</c>; ShowAllColoredBorders is the inactive border.</item>
/// <item>Hotkey Settings.Global_Hotkeys: on means hotkeys work while EVE runs, off while an EVE client is in front.</item>
/// <item>Thumbnail Positions, Client Possitions, Thumbnail Visibility, Custom Colors: per character.</item>
/// <item>Hotkeys (per character): activateCharacter bindings. Hotkey Groups: groups plus cycleGroup bindings.</item>
/// <item>global_Settings.Suspend_Hotkeys_Hotkey: an app-wide toggleSuspend binding that always works.</item>
/// </list>
/// </remarks>
public static partial class AhkImporter
{
    /// <summary>The AHK version's app-wide settings file, in the profiles folder. Never a profile.</summary>
    public const string AppFileName = "EVE-ALT-Preview.json";

    /// <summary>Where the AHK version keeps its profiles: %APPDATA%\EVE-ALT Preview\profiles.</summary>
    public static string DefaultFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EVE-ALT Preview", "profiles");

    // Settings that were app-wide before version 1.4.0; the AHK version gives a profile without its own
    // value the app-wide one
    private static readonly Dictionary<string, string> MovedToProfiles = new()
    {
        ["Minimize_Delay"] = "Client Settings",
        ["PauseLivePreviews"] = "Thumbnail Settings",
        ["ThumbnailStartLocation"] = "Thumbnail Settings",
        ["ThumbnailBackgroundColor"] = "Thumbnail Settings",
        ["ThumbnailSnap"] = "Thumbnail Settings",
        ["ThumbnailSnap_Distance"] = "Thumbnail Settings",
        ["ThumbnailMinimumSize"] = "Thumbnail Settings",
        ["Global_Hotkeys"] = "Hotkey Settings",
    };

    // The examples the AHK version puts in a new profile
    private static readonly HashSet<string> Placeholders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Example Name1", "Example Name2", "Example Name3", "Example Name4", "Example Char",
    };

    private static readonly JsonDocumentOptions ReadOptions = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>Reads every profile and the app-wide settings in a folder of the AHK version.</summary>
    public static AhkFolderImport ReadFolder(string folder)
    {
        if (!Directory.Exists(folder))
            return new AhkFolderImport { Folder = folder, Error = "The folder doesn't exist." };

        var profiles = new List<AhkProfileImport>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AhkAppImport? app = null;
        JsonObject? appWide = null;
        JsonObject? embedded = null;
        try
        {
            var appFile = Path.Combine(folder, AppFileName);
            if (File.Exists(appFile))
                app = ReadAppFile(appFile, out appWide, out embedded);

            foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
            {
                var fileName = Path.GetFileName(path);
                if (!string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fileName, AppFileName, StringComparison.OrdinalIgnoreCase))
                    continue;
                var name = DecodeName(Path.GetFileNameWithoutExtension(path));
                string text;
                try
                {
                    text = File.ReadAllText(path);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    profiles.Add(Failed(name, $"The file can't be opened: {e.Message}"));
                    names.Add(name);
                    continue;
                }
                profiles.Add(ConvertProfile(name, text, appWide));
                names.Add(name);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new AhkFolderImport { Folder = folder, Error = "The folder can't be read: " + e.Message };
        }

        if (embedded is not null)
        {
            foreach (var (name, node) in embedded)
            {
                if (names.Add(name))
                    profiles.Add(ConvertProfile(name, node, appWide));
            }
        }

        profiles.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.OldName, b.OldName));
        return new AhkFolderImport { Folder = folder, Profiles = profiles, App = app };
    }

    /// <summary>Converts one AHK profile file's text.</summary>
    /// <param name="appWide">The old app-wide settings ("global_Settings"), for profiles older than 1.4.0 that rely on them.</param>
    public static AhkProfileImport ConvertProfile(string oldName, string json, JsonObject? appWide = null)
    {
        JsonNode? node;
        try
        {
            node = Parse(json);
        }
        catch (Exception e) when (IsReadError(e))
        {
            return Failed(oldName, "The file isn't readable JSON: " + e.Message);
        }
        return ConvertProfile(oldName, node, appWide);
    }

    /// <summary>Converts one AHK profile.</summary>
    public static AhkProfileImport ConvertProfile(string oldName, JsonNode? node, JsonObject? appWide = null)
    {
        if (node is not JsonObject root || !(root.ContainsKey("Thumbnail Settings") || root.ContainsKey("Client Settings") || root.ContainsKey("Hotkeys")))
            return Failed(oldName, "It isn't a profile file.");

        var notes = new List<string>();
        var name = UsableName(oldName, notes);
        Profile profile;
        try
        {
            profile = new ProfileConverter(root, appWide, notes).Convert();
        }
        catch (Exception e) when (IsReadError(e))
        {
            return Failed(oldName, "It can't be converted: " + e.Message);
        }

        // The converter keeps every value in range; this is the last line of defence
        if (profile.Validate() is { Count: > 0 } problems)
            return Failed(oldName, "It can't be converted: " + string.Join(" ", problems));
        return new AhkProfileImport { OldName = oldName, Name = name, Profile = profile, Notes = notes };
    }

    /// <summary>Converts the AHK version's app-wide settings file (EVE-ALT-Preview.json).</summary>
    public static AhkAppImport ConvertApp(string json)
    {
        try
        {
            return ConvertApp(Parse(json) as JsonObject);
        }
        catch (Exception e) when (IsReadError(e))
        {
            return new AhkAppImport { Notes = [$"{AppFileName} can't be read, so the old app-wide hotkeys aren't imported: {e.Message}"] };
        }
    }

    /// <summary>
    /// Reads the AHK version's app-wide settings file: its app-wide hotkeys, the old app-wide settings
    /// ("global_Settings") that profiles older than 1.4.0 rely on, and the profiles kept in it ("_Profiles")
    /// by versions from before profiles had their own files. A file that can't be read gives a note.
    /// </summary>
    /// <exception cref="IOException">The file can't be opened.</exception>
    /// <exception cref="UnauthorizedAccessException">The file can't be opened.</exception>
    internal static AhkAppImport ReadAppFile(string path, out JsonObject? appWide, out JsonObject? embedded)
    {
        appWide = null;
        embedded = null;
        try
        {
            var root = Parse(File.ReadAllText(path)) as JsonObject;
            appWide = root?["global_Settings"] as JsonObject;
            embedded = root?["_Profiles"] as JsonObject;
            return ConvertApp(root);
        }
        catch (Exception e) when (IsReadError(e))
        {
            return new AhkAppImport { Notes = [$"{AppFileName} can't be read, so the old app-wide hotkeys aren't imported: {e.Message}"] };
        }
    }

    private static AhkAppImport ConvertApp(JsonObject? root)
    {
        var notes = new List<string>();
        var bindings = new List<Binding>();
        var settings = root?["global_Settings"] as JsonObject;
        if (Text(settings?["Suspend_Hotkeys_Hotkey"]) is { Length: > 0 } suspend)
        {
            if (AhkHotkeys.TryConvert(suspend, out var hotkey, out var error))
            {
                bindings.Add(new Binding
                {
                    Hotkey = hotkey.Hotkey,
                    Action = new ToggleSuspendAction(),
                    When = HotkeyCondition.Always,
                    AllowExtraModifiers = hotkey.AllowExtraModifiers,
                });
                notes.AddRange(hotkey.Notes);
            }
            else
            {
                notes.Add($"The suspend hotkey \"{suspend}\" can't be read, so it isn't imported. {error}");
            }
        }
        var last = Text(settings?["LastUsedProfile"]);
        return new AhkAppImport { Bindings = bindings, LastProfile = string.IsNullOrWhiteSpace(last) ? null : last, Notes = notes };
    }

    /// <summary>A file name of the AHK version back to the profile name: %XX is the character with that code.</summary>
    public static string DecodeName(string fileName) =>
        PercentCode().Replace(fileName, m => ((char)int.Parse(m.Groups[1].ValueSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString());

    /// <summary>
    /// The old name when it can be a profile name now, otherwise a usable one (the AHK version allowed
    /// characters like : and ? in names, kept as %XX in its file names).
    /// </summary>
    internal static string UsableName(string oldName, List<string> notes)
    {
        if (SettingsStore.ProblemWithName(oldName) is not { } problem)
            return oldName;
        var invalid = Path.GetInvalidFileNameChars();
        var name = new string(oldName.Select(c => Array.IndexOf(invalid, c) >= 0 ? '-' : c).ToArray()).Trim().TrimEnd('.').Trim();
        if (name.Length > 100)
            name = name[..100].Trim().TrimEnd('.').Trim();
        // Still not usable (a reserved name such as CON.x, say): put a word in front, which no rule forbids
        if (SettingsStore.ProblemWithName(name) is not null)
            name = name.Length == 0 ? "Imported profile" : ("Imported " + name)[..Math.Min(100, name.Length + 9)].Trim().TrimEnd('.').Trim();
        if (SettingsStore.ProblemWithName(name) is not null)
            name = "Imported profile";
        notes.Add($"The name \"{oldName}\" can't be used for a profile now, so it's imported as \"{name}\". {problem}");
        return name;
    }

    internal static AhkProfileImport Failed(string oldName, string error, ProfileFormat? format = ProfileFormat.Ahk) =>
        new() { OldName = oldName, Name = oldName, Error = error, Format = format };

    internal static JsonNode? Parse(string json) => JsonNode.Parse(json, documentOptions: ReadOptions);

    internal static bool IsReadError(Exception e) =>
        e is JsonException or ArgumentException or InvalidOperationException or FormatException or OverflowException;

    [GeneratedRegex("%([0-9A-Fa-f]{2})")]
    private static partial Regex PercentCode();

    // ## Reading values written by the AHK JSON library: numbers, booleans and strings are used interchangeably

    /// <summary>A value as text: strings as they are, numbers and booleans as written.</summary>
    internal static string? Text(JsonNode? node) => node switch
    {
        null => null,
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        JsonValue v when v.GetValueKind() is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => v.ToJsonString(),
        _ => null,
    };

    /// <summary>An on/off value: false for "", 0, "0" and false; true for anything else. Null when missing.</summary>
    internal static bool? Flag(JsonNode? node)
    {
        if (node is not JsonValue v)
            return null;
        switch (v.GetValueKind())
        {
            case JsonValueKind.True: return true;
            case JsonValueKind.False: return false;
            case JsonValueKind.Number: return v.GetValue<double>() != 0;
            case JsonValueKind.String:
                var s = v.GetValue<string>().Trim();
                return !(s.Length == 0 || s == "0" || s.Equals("false", StringComparison.OrdinalIgnoreCase));
            default: return null;
        }
    }

    /// <summary>A whole number, from a number or from text ("20", " 4\n", "2.0"). Null when it isn't one.</summary>
    internal static int? Number(JsonNode? node)
    {
        double value;
        if (node is JsonValue v && v.GetValueKind() == JsonValueKind.Number)
            value = v.GetValue<double>();
        else if (Text(node) is { } text && double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            value = parsed;
        else
            return null;
        if (double.IsNaN(value) || value is > int.MaxValue or < int.MinValue)
            return null;
        return (int)Math.Round(value);
    }

    /// <summary>A color as the AHK version wrote them: "#RRGGBB", "RRGGBB", "0xRRGGBB", "255, 255, 255" or "rgb(255, 255, 255)".</summary>
    internal static RgbColor? Color(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var t = text.Trim();
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            t = t[2..];
        if (RgbColor.TryParse(t, out var color))
            return color;
        var m = DecimalColor().Match(t);
        if (m.Success && byte.TryParse(m.Groups[1].ValueSpan, CultureInfo.InvariantCulture, out var r)
            && byte.TryParse(m.Groups[2].ValueSpan, CultureInfo.InvariantCulture, out var g)
            && byte.TryParse(m.Groups[3].ValueSpan, CultureInfo.InvariantCulture, out var b))
            return new RgbColor(r, g, b);
        return null;
    }

    [GeneratedRegex(@"^(?:rgb\s*\(?)?\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\)?$", RegexOptions.IgnoreCase)]
    private static partial Regex DecimalColor();

    /// <summary>Converts one profile, collecting notes as it goes.</summary>
    private sealed class ProfileConverter(JsonObject root, JsonObject? appWide, List<string> notes)
    {
        private readonly Profile _profile = new();
        private PixelSize _newThumbnailSize = new ThumbnailSettings().Size;
        private readonly List<(CharacterSettings, PixelSize)> _savedThumbnailSizes = [];

        public Profile Convert()
        {
            ConvertClients();
            ConvertThumbnails();
            if (Flag(Setting("Hotkey Settings", "Global_Hotkeys")) is { } global)
                _profile.HotkeysWhen = global ? HotkeyCondition.EveRunning : HotkeyCondition.EveActive;
            ConvertCharacters();
            // 1.x saved a size with every thumbnail: the most common one is shared, the others are characters' own
            ThumbnailSizes.Adopt(_profile, _newThumbnailSize, _savedThumbnailSizes);
            ConvertGroupsAndHotkeys();
            return _profile;
        }

        private JsonObject? Section(string name) => root[name] as JsonObject;

        /// <summary>A profile setting, or for one that used to be app-wide and is missing, the old app-wide value.</summary>
        private JsonNode? Setting(string section, string key)
        {
            if (Section(section) is { } s && s.TryGetPropertyValue(key, out var value) && value is not null)
                return value;
            return MovedToProfiles.TryGetValue(key, out var movedTo) && movedTo == section ? appWide?[key] : null;
        }

        private void ConvertClients()
        {
            const string S = "Client Settings";
            var c = _profile.Clients;
            c.MinimizeInactive = Flag(Setting(S, "MinimizeInactiveClients")) ?? c.MinimizeInactive;
            c.MinimizeDelayMs = Int(Setting(S, "Minimize_Delay"), c.MinimizeDelayMs, 0, 10_000, "The minimize delay");
            c.AlwaysMaximize = Flag(Setting(S, "AlwaysMaximize")) ?? c.AlwaysMaximize;
            c.RestorePositions = Flag(Setting(S, "TrackClientPossitions")) ?? c.RestorePositions;
        }

        private void ConvertThumbnails()
        {
            const string S = "Thumbnail Settings";
            var t = _profile.Thumbnails;
            t.Opacity = Int(Setting(S, "ThumbnailOpacity"), t.Opacity, 0, 100, "The thumbnail opacity");
            t.AlwaysOnTop = Flag(Setting(S, "ShowThumbnailsAlwaysOnTop")) ?? t.AlwaysOnTop;
            t.HideWhenEveUnfocused = Flag(Setting(S, "HideThumbnailsOnLostFocus")) ?? t.HideWhenEveUnfocused;
            t.PauseLivePreviews = Flag(Setting(S, "PauseLivePreviews")) ?? t.PauseLivePreviews;
            t.Background = ColorSetting(Setting(S, "ThumbnailBackgroundColor"), t.Background, "The thumbnail background color");

            if (Setting(S, "ThumbnailStartLocation") is JsonObject start)
            {
                var d = t.NewThumbnail;
                t.NewThumbnail = new PixelPoint(
                    Int(start["x"], d.X, int.MinValue, int.MaxValue, "The new thumbnail's x"),
                    Int(start["y"], d.Y, int.MinValue, int.MaxValue, "The new thumbnail's y"));
                // The size of a new thumbnail; the shared size is chosen from it and the saved ones later
                _newThumbnailSize = new PixelSize(
                    Int(start["width"], _newThumbnailSize.W, 1, int.MaxValue, "The new thumbnail's width"),
                    Int(start["height"], _newThumbnailSize.H, 1, int.MaxValue, "The new thumbnail's height"));
            }
            if (Setting(S, "ThumbnailMinimumSize") is JsonObject minimum)
            {
                var d = t.MinimumSize;
                t.MinimumSize = new PixelSize(
                    Int(minimum["width"], d.W, 1, int.MaxValue, "The minimum thumbnail width"),
                    Int(minimum["height"], d.H, 1, int.MaxValue, "The minimum thumbnail height"));
            }
            t.Snap = Flag(Setting(S, "ThumbnailSnap")) ?? t.Snap;
            t.SnapDistance = Int(Setting(S, "ThumbnailSnap_Distance"), t.SnapDistance, 0, 500, "The snap distance");

            var label = t.Label;
            label.Show = Flag(Setting(S, "ShowThumbnailTextOverlay")) ?? label.Show;
            if (Text(Setting(S, "ThumbnailTextFont")) is { } font)
            {
                if (string.IsNullOrWhiteSpace(font))
                    notes.Add($"The label font was empty, so it's {label.Font}.");
                else
                    label.Font = font.Trim();
            }
            label.Size = Int(Setting(S, "ThumbnailTextSize"), label.Size, 4, 96, "The label size");
            label.Color = ColorSetting(Setting(S, "ThumbnailTextColor"), label.Color, "The label color");
            if (Text(Setting(S, "ThumbnailTextPosition")) is { } position)
            {
                if (Enum.TryParse<LabelPosition>(position.Trim(), ignoreCase: true, out var p) && Enum.IsDefined(p))
                    label.Position = p;
                else
                    notes.Add($"The label position \"{position}\" isn't one the new version knows, so the label is at the top left.");
            }
            if (Setting(S, "ThumbnailTextMargins") is JsonObject margins)
            {
                label.Margin = new PixelPoint(
                    Int(margins["x"], label.Margin.X, -2000, 2000, "The label's x margin"),
                    Int(margins["y"], label.Margin.Y, -2000, 2000, "The label's y margin"));
            }

            var active = t.ActiveBorder;
            active.Show = Flag(Setting(S, "ShowClientHighlightBorder")) ?? active.Show;
            active.Color = ColorSetting(Setting(S, "ClientHighligtColor"), active.Color, "The active border color");
            active.Thickness = Int(Setting(S, "ClientHighligtBorderthickness"), active.Thickness, 1, 50, "The active border thickness");
            var inactive = t.InactiveBorder;
            inactive.Show = Flag(Setting(S, "ShowAllColoredBorders")) ?? inactive.Show;
            inactive.Color = ColorSetting(Setting(S, "InactiveClientBorderColor"), inactive.Color, "The inactive border color");
            inactive.Thickness = Int(Setting(S, "InactiveClientBorderthickness"), inactive.Thickness, 1, 50, "The inactive border thickness");
        }

        private void ConvertCharacters()
        {
            // Characters listed with a hotkey (even an empty one) are the ones the old Characters page showed,
            // so they're on the new one's list too
            foreach (var (name, _) in CharacterHotkeys())
                Character(name).Listed = true;

            // A character's own colors now always apply. The old version used them only with its per-character
            // colors switch on (off by default), so with it off they're left out and the thumbnails look the same.
            var colorsOn = Flag(Section("Custom Colors")?["cColorActive"]) ?? false;
            if (Section("Custom Colors")?["cColors"] is JsonObject offColors && !colorsOn && offColors["CharNames"] is JsonArray { Count: > 0 })
                notes.Add("Per-character colors were switched off, so the characters' own colors aren't imported (they now always apply).");
            else if (colorsOn && Section("Custom Colors")?["cColors"] is JsonObject onColors)
            {
                var colors = onColors;
                var names = colors["CharNames"] as JsonArray ?? new JsonArray();
                for (var i = 0; i < names.Count; i++)
                {
                    if (CharacterName(Text(names[i])) is not { } name)
                        continue;
                    var cc = new CharacterColors
                    {
                        Label = CharacterColor(colors, "TextColor", i, name, "label"),
                        ActiveBorder = CharacterColor(colors, "Bordercolor", i, name, "active border"),
                        InactiveBorder = CharacterColor(colors, "IABordercolor", i, name, "inactive border"),
                    };
                    if (cc.Label is not null || cc.ActiveBorder is not null || cc.InactiveBorder is not null)
                        Character(name).Colors = cc;
                }
            }

            foreach (var item in Section("Client Settings")?["Dont_Minimize_Clients"] as JsonArray ?? new JsonArray())
            {
                if (CharacterName(Text(item)) is { } name)
                    Character(name).NeverMinimize = true;
            }

            // The AHK version hides a thumbnail when the name is listed at all, whatever the value
            foreach (var (key, _) in Section("Thumbnail Visibility") ?? new JsonObject())
            {
                if (CharacterName(key) is { } name)
                    Character(name).Hidden = true;
            }

            foreach (var (key, value) in Section("Thumbnail Positions") ?? new JsonObject())
            {
                if (CharacterName(key) is not { } name)
                    continue;
                if (Rect(value) is { W: >= 1, H: >= 1 } r)
                {
                    var character = Character(name);
                    character.Thumbnail = new PixelPoint(r.X, r.Y);
                    _savedThumbnailSizes.Add((character, new PixelSize(r.W, r.H)));
                }
                else
                    notes.Add($"The saved thumbnail position of {name} can't be read, so it's left out.");
            }

            foreach (var (key, value) in Section("Client Possitions") ?? new JsonObject())
            {
                if (CharacterName(key) is not { } name)
                    continue;
                if (Rect(value) is { W: >= 1, H: >= 1 } r)
                    Character(name).Window = new WindowPlacement(r.X, r.Y, r.W, r.H, Flag(value?["IsMaximized"]) ?? false);
                else
                    notes.Add($"The saved window position of {name} can't be read, so it's left out.");
            }

            // Characters with settings of their own are listed on the Characters page; saved positions alone
            // don't list one (the engine saves those for every character)
            foreach (var settings in _profile.Characters.Values)
            {
                if (settings.HasOwnSettings)
                    settings.Listed = true;
            }
        }

        private void ConvertGroupsAndHotkeys()
        {
            var bound = new Dictionary<Hotkey, string>();

            foreach (var (key, value) in Section("Hotkey Groups") ?? new JsonObject())
            {
                var name = key.Trim();
                if (name.Length == 0)
                {
                    name = UniqueGroupName("Group");
                    notes.Add($"A hotkey group had no name, so it's called \"{name}\".");
                }
                else if (_profile.Group(name) is not null)
                {
                    var renamed = UniqueGroupName(name);
                    notes.Add($"There were two hotkey groups called \"{name}\" (names now ignore case), so the second is called \"{renamed}\".");
                    name = renamed;
                }

                var group = new CharacterGroup { Name = name };
                foreach (var item in value?["Characters"] as JsonArray ?? new JsonArray())
                {
                    if (CharacterName(Text(item)) is { } member && !group.Characters.Contains(member, StringComparer.OrdinalIgnoreCase))
                        group.Characters.Add(member);
                }
                _profile.Groups.Add(group);

                AddBinding(bound, Text(value?["ForwardsHotkey"]), new CycleGroupAction { Group = name, Direction = CycleDirection.Forward },
                    $"cycling the group {name} forward");
                AddBinding(bound, Text(value?["BackwardsHotkey"]), new CycleGroupAction { Group = name, Direction = CycleDirection.Back },
                    $"cycling the group {name} back");
            }

            foreach (var (name, hotkey) in CharacterHotkeys())
                AddBinding(bound, hotkey, new ActivateCharacterAction { Character = name }, $"switching to {name}");
        }

        private void AddBinding(Dictionary<Hotkey, string> bound, string? text, BindingAction action, string what)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;
            if (!AhkHotkeys.TryConvert(text, out var hotkey, out var error))
            {
                notes.Add($"The hotkey \"{text.Trim()}\" for {what} can't be read, so it's left out. {error}");
                return;
            }
            if (bound.TryGetValue(hotkey.Hotkey, out var first))
            {
                notes.Add($"{hotkey.Hotkey} was used for both {first} and {what}. A hotkey now does one thing, so only {first} is kept.");
                return;
            }
            bound[hotkey.Hotkey] = what;
            _profile.Bindings.Add(new Binding
            {
                Hotkey = hotkey.Hotkey,
                Action = action,
                AllowExtraModifiers = hotkey.AllowExtraModifiers,
            });
            notes.AddRange(hotkey.Notes.Select(n => $"For {what}: {n}"));
        }

        /// <summary>The per-character hotkeys: a list of one-entry objects, name to hotkey text (empty for none).</summary>
        private IEnumerable<(string Name, string? Hotkey)> CharacterHotkeys()
        {
            foreach (var entry in root["Hotkeys"] as JsonArray ?? new JsonArray())
            {
                if (entry is not JsonObject o)
                    continue;
                foreach (var (key, value) in o)
                {
                    if (CharacterName(key) is { } name)
                        yield return (name, Text(value));
                }
            }
        }

        private static string? CharacterName(string? text)
        {
            var name = text?.Trim();
            return string.IsNullOrEmpty(name) || name == "EVE" || Placeholders.Contains(name) ? null : name;
        }

        private CharacterSettings Character(string name)
        {
            if (!_profile.Characters.TryGetValue(name, out var c))
                _profile.Characters[name] = c = new CharacterSettings();
            return c;
        }

        private RgbColor? CharacterColor(JsonObject colors, string list, int index, string name, string what)
        {
            if (colors[list] is not JsonArray values || index >= values.Count || Text(values[index]) is not { } text || text.Trim().Length == 0)
                return null;
            if (Color(text) is { } color)
                return color;
            notes.Add($"The {what} color \"{text}\" of {name} isn't a color, so it's left at the default.");
            return null;
        }

        private string UniqueGroupName(string name)
        {
            for (var n = 2; ; n++)
            {
                var candidate = $"{name} ({n})";
                if (_profile.Group(candidate) is null)
                    return candidate;
            }
        }

        private static PixelRect? Rect(JsonNode? node) =>
            node is JsonObject o && Number(o["x"]) is { } x && Number(o["y"]) is { } y && Number(o["width"]) is { } w && Number(o["height"]) is { } h
                ? new PixelRect(x, y, w, h)
                : null;

        /// <summary>A number setting: missing keeps the default; unreadable keeps the default with a note; out of range goes to the nearest limit with a note.</summary>
        private int Int(JsonNode? node, int fallback, int min, int max, string what)
        {
            if (node is null || Text(node) is { } t && t.Trim().Length == 0)
                return fallback;
            if (Number(node) is not { } value)
            {
                notes.Add($"{what} \"{Text(node) ?? node.ToJsonString()}\" isn't a number, so it's {fallback}.");
                return fallback;
            }
            if (value < min || value > max)
            {
                var clamped = Math.Clamp(value, min, max);
                var allowed = max == int.MaxValue ? $"at least {min}" : $"{min} to {max}";
                notes.Add($"{what} was {value}; the new version allows {allowed}, so it's {clamped}.");
                return clamped;
            }
            return value;
        }

        private RgbColor ColorSetting(JsonNode? node, RgbColor fallback, string what)
        {
            var text = Text(node);
            if (string.IsNullOrWhiteSpace(text))
                return fallback;
            if (Color(text) is { } color)
                return color;
            notes.Add($"{what} \"{text}\" isn't a color, so it's {fallback}.");
            return fallback;
        }
    }
}
