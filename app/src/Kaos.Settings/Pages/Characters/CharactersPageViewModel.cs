using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kaos.Core.Hotkeys;
using Kaos.Core.Settings;
using Kaos.Settings.Editing;
using Kaos.Settings.Shell;

namespace Kaos.Settings.Pages.Characters;

/// <summary>
/// The Characters page. The list holds the characters added to it (<see cref="KnownCharacters.Listed"/>):
/// only characters whose settings should differ from the profile's defaults are added, so an entry the
/// engine makes for a saved position or a place in a group doesn't list a character. Online characters are
/// marked; they're added with Add all characters (or one by one with Add character), which marks each one's
/// entry <see cref="CharacterSettings.Listed"/>. The selected one's settings are read from and written to
/// its entry, made when a setting changes for a character that has none. Remove clears the character's own
/// settings (colors, options, hotkey) and takes it off the list; its saved positions and its places in
/// groups stay, as they belong to the layout and the groups.
/// </summary>
public sealed class CharactersPageViewModel : PageViewModelBase
{
    /// <summary>The client window place shown (and used as the start) for a character without a saved one.</summary>
    public static readonly WindowPlacement DefaultWindow = new(0, 0, 1280, 720, Maximized: false);

    private readonly Dictionary<string, CharacterRow> _rows = new(StringComparer.OrdinalIgnoreCase);
    private readonly SizeChain _thumbnailChain = new();
    private CharacterRow? _selected;

    public CharactersPageViewModel(PageContext context) : base(context)
    {
        AddCommand = new AsyncRelayCommand(AddAsync);
        AddOnlineCommand = new RelayCommand(AddOnline, () => MissingOnline().Count > 0);
        RemoveCommand = new AsyncRelayCommand(RemoveAsync, () => CanRemove);
        ForgetThumbnailCommand = new RelayCommand(ForgetThumbnail, () => HasThumbnailPosition || OwnThumbnailSize);
        ForgetWindowCommand = new RelayCommand(ForgetWindow, () => HasWindowPosition);
        Hotkey = new HotkeySlot(Session, isAppWide: false,
            () => _selected is null ? null : new ActivateCharacterAction { Character = _selected.Name });
        Engine.PropertyChanged += OnEnginePropertyChanged;
        Refresh();
    }

    /// <summary>The rows, sorted by name.</summary>
    public ObservableCollection<CharacterRow> Characters { get; } = [];

    /// <summary>Asks for a name and adds the character.</summary>
    public IAsyncRelayCommand AddCommand { get; }

    /// <summary>Adds every character online now that isn't listed yet.</summary>
    public IRelayCommand AddOnlineCommand { get; }

    public IAsyncRelayCommand RemoveCommand { get; }
    public IRelayCommand ForgetThumbnailCommand { get; }
    public IRelayCommand ForgetWindowCommand { get; }

    /// <summary>The selected character's hotkey, which brings its client to the front.</summary>
    public HotkeySlot Hotkey { get; }

    /// <summary>The selected character. Selecting one changes nothing in the profile.</summary>
    public CharacterRow? SelectedCharacter
    {
        get => _selected;
        set
        {
            if (ReferenceEquals(value, _selected))
                return;
            _selected = value;
            _thumbnailChain.Reset();
            OnPropertyChanged(string.Empty);
            Hotkey.Refresh();
            UpdateCommands();
        }
    }

    public bool HasSelection => _selected is not null;

    private CharacterSettings? Current => _selected is null ? null : Profile.Character(_selected.Name);

    public string SelectedName => _selected?.Name ?? "";

    // ## Colors

    public RgbColor? LabelColor
    {
        get => Current?.Colors?.Label;
        set => ChangeColor(LabelColor, value, (c, v) => c.Label = v);
    }

    public RgbColor? ActiveBorderColor
    {
        get => Current?.Colors?.ActiveBorder;
        set => ChangeColor(ActiveBorderColor, value, (c, v) => c.ActiveBorder = v);
    }

    public RgbColor? InactiveBorderColor
    {
        get => Current?.Colors?.InactiveBorder;
        set => ChangeColor(InactiveBorderColor, value, (c, v) => c.InactiveBorder = v);
    }

    /// <summary>The profile's colors, used where the character sets none; shown in the preview.</summary>
    public RgbColor DefaultLabelColor => Profile.Thumbnails.Label.Color;
    public RgbColor DefaultActiveBorderColor => Profile.Thumbnails.ActiveBorder.Color;
    public RgbColor DefaultInactiveBorderColor => Profile.Thumbnails.InactiveBorder.Color;

    // ## Options

    public bool NeverMinimize
    {
        get => Current?.NeverMinimize ?? false;
        set => Change(NeverMinimize, value, s => s.NeverMinimize = value);
    }

    /// <summary>"Disable thumbnail": no thumbnail for this character.</summary>
    public bool Hidden
    {
        get => Current?.Hidden ?? false;
        set => Change(Hidden, value, s => s.Hidden = value);
    }

    // ## Positions
    // The engine saves them with the layout buttons; they can also be typed here. A character without a
    // saved one shows where it would go (the profile's new-thumbnail place, or a default window), and typing
    // a number saves the whole position (or window rectangle). The thumbnail's size is the profile's shared
    // size unless the character has its own: typing a width or height gives it one, and typing the shared
    // size back (or Forget) makes it follow the shared size again.

    public bool HasThumbnailPosition => Current?.Thumbnail is not null;

    public bool HasWindowPosition => Current?.Window is not null;

    private PixelPoint ThumbnailShown => Current?.Thumbnail ?? Profile.Thumbnails.NewThumbnail;

    private PixelSize ThumbnailSizeShown => ThumbnailSizes.For(Profile.Thumbnails, Current);

    private WindowPlacement WindowShown => Current?.Window ?? DefaultWindow;

    public int ThumbnailX { get => ThumbnailShown.X; set => SetThumbnail(ThumbnailShown with { X = value }); }
    public int ThumbnailY { get => ThumbnailShown.Y; set => SetThumbnail(ThumbnailShown with { Y = value }); }

    /// <summary>The thumbnail has its own size rather than the profile's shared size.</summary>
    public bool OwnThumbnailSize => Current?.ThumbnailSize is not null;

    /// <summary>The thumbnail's width: its own, else the shared one. Typing a size gives the character its own.</summary>
    public int ThumbnailWidth
    {
        get => ThumbnailSizeShown.W;
        set
        {
            value = Math.Max(1, value);
            var shown = ThumbnailSizeShown;
            var height = KeepProportions ? _thumbnailChain.HeightFor(value, shown, 1, MaxSize) : shown.H;
            SetThumbnailSize(new PixelSize(value, height));
        }
    }

    public int ThumbnailHeight
    {
        get => ThumbnailSizeShown.H;
        set
        {
            value = Math.Max(1, value);
            var shown = ThumbnailSizeShown;
            var width = KeepProportions ? _thumbnailChain.WidthFor(value, shown, 1, MaxSize) : shown.W;
            SetThumbnailSize(new PixelSize(width, value));
        }
    }

    // The limit of the page's size boxes
    private const int MaxSize = 32_767;

    /// <summary>The chain between the thumbnail's width and height: the profile's, shared with the Thumbnails page.</summary>
    public bool KeepProportions
    {
        get => Profile.Thumbnails.KeepProportions;
        set
        {
            if (SetModel(Profile.Thumbnails.KeepProportions, value, v => Profile.Thumbnails.KeepProportions = v))
                _thumbnailChain.Reset();
        }
    }

    public int WindowX { get => WindowShown.X; set => SetWindow(WindowShown with { X = value }); }
    public int WindowY { get => WindowShown.Y; set => SetWindow(WindowShown with { Y = value }); }
    public int WindowWidth { get => WindowShown.W; set => SetWindow(WindowShown with { W = Math.Max(1, value) }); }
    public int WindowHeight { get => WindowShown.H; set => SetWindow(WindowShown with { H = Math.Max(1, value) }); }
    public bool WindowMaximized { get => WindowShown.Maximized; set => SetWindow(WindowShown with { Maximized = value }); }

    private void SetThumbnail(PixelPoint position)
    {
        if (_selected is null || Current?.Thumbnail == position)
            return;
        Change<PixelPoint?>(Current?.Thumbnail, position, s => s.Thumbnail = position, nameof(HasThumbnailPosition));
    }

    private void SetThumbnailSize(PixelSize size)
    {
        PixelSize? own = size == Profile.Thumbnails.Size ? null : size;
        if (_selected is null || Current?.ThumbnailSize == own)
            return;
        Change(Current?.ThumbnailSize, own, s => s.ThumbnailSize = own, nameof(OwnThumbnailSize));
    }

    private void SetWindow(WindowPlacement placement)
    {
        if (_selected is null || Current?.Window == placement)
            return;
        Change<WindowPlacement?>(Current?.Window, placement, s => s.Window = placement, nameof(HasWindowPosition));
    }

    public bool CanRemove => _selected is not null;

    // ## Commands

    private async Task AddAsync()
    {
        static string? Problem(string text) => text.Trim().Length == 0 ? "Type the character's name." : null;
        var typed = await Prompts.AskTextAsync("Add character", "", "", Problem, "Add");
        if (typed is null || Problem(typed) is not null)
            return;
        var name = typed.Trim();
        // A listed character is selected rather than added again, whatever the case
        if (_rows.TryGetValue(name, out var existing))
        {
            SelectedCharacter = existing;
            return;
        }
        AddToList(name);
        MarkChanged();
        Refresh();
        SelectedCharacter = _rows.GetValueOrDefault(name);
    }

    /// <summary>The characters online now that aren't listed, in the engine's order.</summary>
    private List<string> MissingOnline() =>
        Engine.OnlineCharacters
            .Select(n => n?.Trim() ?? "")
            .Where(n => n.Length > 0 && !_rows.ContainsKey(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private void AddOnline()
    {
        var missing = MissingOnline();
        if (missing.Count == 0)
            return;
        foreach (var name in missing)
            AddToList(name);
        MarkChanged();
        Refresh();
        if (_selected is null)
            SelectedCharacter = _rows.GetValueOrDefault(missing[0]);
    }

    /// <summary>Marks a character's entry as listed, making the entry (an existing one keeps its positions).</summary>
    private void AddToList(string name)
    {
        if (Profile.Character(name) is { } entry)
            entry.Listed = true;
        else
            Profile.Characters[name] = new CharacterSettings { Listed = true };
    }

    /// <summary>
    /// After asking, clears the selected character's own settings (colors, options, hotkey) and takes it off
    /// the list. Its saved positions and its places in groups stay; an entry left with nothing goes.
    /// </summary>
    private async Task RemoveAsync()
    {
        if (_selected is not { } row)
            return;
        var name = row.Name;
        var message = $"Remove {name}? Its hotkey, colors and options are cleared. Positions and groups stay.";
        if (!await Prompts.ConfirmAsync("Remove character", message, "Remove", destructive: true))
            return;
        // The selection may have changed while the dialog was open
        if (!ReferenceEquals(row, _selected))
            return;

        if (Profile.Character(name) is { } entry)
        {
            entry.Colors = null;
            entry.NeverMinimize = false;
            entry.Hidden = false;
            entry.Listed = false;
            if (entry is { Thumbnail: null, ThumbnailSize: null, Window: null })
                Profile.Characters.Remove(name);
        }
        Profile.Bindings.RemoveAll(b => b?.Action is ActivateCharacterAction a && SameName(a.Character, name));
        MarkChanged();

        var index = Characters.IndexOf(row);
        _selected = null;
        Refresh();
        // The next row takes its place, so a run of removals needs no clicking in between
        _selected = Characters.Count == 0 ? null : Characters[Math.Clamp(index, 0, Characters.Count - 1)];
        OnPropertyChanged(string.Empty);
        Hotkey.Refresh();
        UpdateCommands();
    }

    private bool HasHotkey(string name) =>
        Profile.Bindings.Exists(b => b?.Action is ActivateCharacterAction a && SameName(a.Character, name));

    private static bool SameName(string? a, string? b) =>
        string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Clears the thumbnail's saved position and its own size.</summary>
    private void ForgetThumbnail()
    {
        if (Current is { } c && (c.Thumbnail is not null || c.ThumbnailSize is not null))
        {
            _thumbnailChain.Reset();
            Change<(PixelPoint?, PixelSize?)>((c.Thumbnail, c.ThumbnailSize), (null, null), s =>
            {
                s.Thumbnail = null;
                s.ThumbnailSize = null;
            }, nameof(HasThumbnailPosition));
        }
    }

    private void ForgetWindow()
    {
        if (Current?.Window is not null)
            Change(Current.Window, null, s => s.Window = null, nameof(HasWindowPosition));
    }

    // ## Editing

    private void ChangeColor(RgbColor? current, RgbColor? value, Action<CharacterColors, RgbColor?> apply, [System.Runtime.CompilerServices.CallerMemberName] string? property = null) =>
        Change(current, value, s =>
        {
            apply(s.Colors ??= new CharacterColors(), value);
            // No colors left: no colors object, so the file stays clean
            if (s.Colors is { Label: null, ActiveBorder: null, InactiveBorder: null })
                s.Colors = null;
        }, property);

    /// <summary>
    /// Applies a change to the selected character's entry, making the entry when it has none. A character
    /// listed only for its own settings or hotkey (a file from before <see cref="CharacterSettings.Listed"/>)
    /// is marked listed when the change would take it off the list, so it stays while it's being edited.
    /// </summary>
    private void Change<T>(T current, T value, Action<CharacterSettings> apply, [System.Runtime.CompilerServices.CallerMemberName] string? property = null)
    {
        if (_selected is not { } row || EqualityComparer<T>.Default.Equals(current, value))
            return;
        if (!Profile.Characters.TryGetValue(row.Name, out var settings))
        {
            settings = new CharacterSettings();
            Profile.Characters[row.Name] = settings;
        }
        apply(settings);
        if (!KnownCharacters.ListsCharacter(settings) && !HasHotkey(row.Name))
            settings.Listed = true;

        OnPropertyChanged(property);
        OnPositionsChanged();
        UpdateCommands();
        MarkChanged();
    }

    private void OnPositionsChanged()
    {
        foreach (var name in (string[])[nameof(HasThumbnailPosition), nameof(HasWindowPosition), nameof(OwnThumbnailSize),
            nameof(ThumbnailX), nameof(ThumbnailY), nameof(ThumbnailWidth), nameof(ThumbnailHeight),
            nameof(WindowX), nameof(WindowY), nameof(WindowWidth), nameof(WindowHeight), nameof(WindowMaximized)])
            OnPropertyChanged(name);
    }

    private void UpdateCommands()
    {
        OnPropertyChanged(nameof(CanRemove));
        RemoveCommand.NotifyCanExecuteChanged();
        AddOnlineCommand.NotifyCanExecuteChanged();
        ForgetThumbnailCommand.NotifyCanExecuteChanged();
        ForgetWindowCommand.NotifyCanExecuteChanged();
    }

    // ## Keeping the list up to date

    public override void OnNavigatedTo()
    {
        _thumbnailChain.Reset();
        Refresh();
        OnPropertyChanged(string.Empty);
        UpdateCommands();
    }

    protected override void OnWorkingCopyReplaced(WorkingCopyReplacedEventArgs e)
    {
        _thumbnailChain.Reset();
        Refresh();
        OnPropertyChanged(string.Empty);
        Hotkey.Refresh();
        UpdateCommands();
    }

    private void OnEnginePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Services.IEngineConnection.OnlineCharacters) or null or "")
        {
            Refresh();
            UpdateCommands();
        }
    }

    /// <summary>Rebuilds the list from the profile, keeping the rows (and the selection) of names that remain.</summary>
    private void Refresh()
    {
        var online = new HashSet<string>(Engine.OnlineCharacters, StringComparer.OrdinalIgnoreCase);
        var names = KnownCharacters.Listed(Profile);

        var known = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        foreach (var gone in _rows.Keys.Where(k => !known.Contains(k)).ToList())
            _rows.Remove(gone);
        foreach (var name in names)
        {
            if (_rows.TryGetValue(name, out var row))
            {
                row.Name = name;
                row.IsOnline = online.Contains(name);
            }
            else
            {
                _rows[name] = new CharacterRow(name, online.Contains(name));
            }
        }

        if (_selected is not null)
            _selected = _rows.GetValueOrDefault(_selected.Name);

        Sync(Characters, names.Select(n => _rows[n]).ToList());

        // Never an empty details pane while there are characters
        if (_selected is null && Characters.Count > 0)
        {
            SelectedCharacter = Characters[0];
            return;
        }
        OnPropertyChanged(nameof(SelectedCharacter));
        OnPropertyChanged(nameof(HasSelection));
    }

    /// <summary>Makes <paramref name="list"/> hold <paramref name="wanted"/> (both in the same order) with as few changes as possible, so the list keeps its scroll position.</summary>
    private static void Sync(ObservableCollection<CharacterRow> list, List<CharacterRow> wanted)
    {
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(list[i]))
                list.RemoveAt(i);
        }
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < list.Count && ReferenceEquals(list[i], wanted[i]))
                continue;
            var existing = list.IndexOf(wanted[i]);
            if (existing >= 0)
                list.Move(existing, i);
            else
                list.Insert(i, wanted[i]);
        }
    }
}
