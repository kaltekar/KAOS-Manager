using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kaos.Core.Hotkeys;
using Kaos.Core.Settings;

namespace Kaos.Settings.Editing;

/// <summary>
/// The hotkey of one thing (a group's Next, a character, suspending hotkeys...): "the binding for X" in the
/// profile's or app.json's binding list, edited where X is shown. Setting a hotkey changes the binding, or
/// adds one when there's none; clearing it removes the binding. When old files hold several bindings for the
/// same thing, the first is shown and edited and the others are left alone.
/// </summary>
/// <remarks>
/// Slots live as long as their page (the target can change, a selected group say), and follow the session:
/// after any change or a new working copy they read the model again and work out <see cref="Problem"/>.
/// </remarks>
public sealed class HotkeySlot : ObservableObject
{
    private readonly EditingSession _session;
    private readonly Func<BindingAction?> _target;
    private string? _problem;

    /// <param name="session">The working copies.</param>
    /// <param name="isAppWide">The binding is in app.json (works in every profile) rather than the profile.</param>
    /// <param name="target">The action the hotkey is for, now; null when there's nothing to bind (no group selected).</param>
    public HotkeySlot(EditingSession session, bool isAppWide, Func<BindingAction?> target)
    {
        _session = session;
        _target = target;
        IsAppWide = isAppWide;
        ClearCommand = new RelayCommand(() => Hotkey = null, () => Hotkey is not null);
        session.Changed += (_, _) => Refresh();
        session.WorkingCopyReplaced += (_, _) => Refresh();
        Refresh();
    }

    public bool IsAppWide { get; }

    public IRelayCommand ClearCommand { get; }

    /// <summary>There's something to bind (the target isn't null).</summary>
    public bool IsAvailable => _target() is not null;

    /// <summary>The binding shown: the first one for the target, or null.</summary>
    public Binding? Binding => _target() is { } target ? Find(Bindings, target) : null;

    /// <summary>The hotkey; null for none. Setting null removes the binding.</summary>
    public Hotkey? Hotkey
    {
        get => Binding?.Hotkey;
        set
        {
            if (_target() is not { } target)
                return;
            var binding = Binding;
            // Compared as written, so retyping the held keys in another order is kept
            if (binding?.Hotkey?.ToString() == value?.ToString())
                return;
            if (value is null)
                Bindings.Remove(binding!);
            else if (binding is null)
                Bindings.Add(new Binding { Hotkey = value, Action = HotkeyTargets.Copy(target) });
            else
                binding.Hotkey = value;
            _session.MarkChanged();
            Refresh();
        }
    }

    /// <summary>Why this hotkey can't work as it is (also used by another binding, say), for the box's outline and tooltip; null when fine.</summary>
    public string? Problem
    {
        get => _problem;
        private set
        {
            if (SetProperty(ref _problem, value))
                OnPropertyChanged(nameof(HasProblem));
        }
    }

    public bool HasProblem => Problem is not null;

    /// <summary>Reads the model again: the target or the bindings may have changed.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(Hotkey));
        OnPropertyChanged(nameof(IsAvailable));
        Problem = Binding is { } binding ? HotkeyTargets.ProblemOf(binding, _session.Profile, _session.App) : null;
        ClearCommand.NotifyCanExecuteChanged();
    }

    private List<Binding> Bindings => IsAppWide ? _session.App.Bindings : _session.Profile.Bindings;

    private static Binding? Find(List<Binding> bindings, BindingAction target) =>
        bindings.Find(b => b?.Action is { } action && HotkeyTargets.SameTarget(action, target));
}

/// <summary>What bindings are for, in words, and the checks on hotkeys across the profile and app.json.</summary>
public static class HotkeyTargets
{
    /// <summary>The two actions do the same thing: the same type and the same character, group and direction, or profile (names ignoring case).</summary>
    public static bool SameTarget(BindingAction a, BindingAction b) => (a, b) switch
    {
        (ActivateCharacterAction x, ActivateCharacterAction y) => SameName(x.Character, y.Character),
        (CycleGroupAction x, CycleGroupAction y) => SameName(x.Group, y.Group) && x.Direction == y.Direction,
        (SwitchProfileAction x, SwitchProfileAction y) => SameName(x.Profile, y.Profile),
        _ => a.GetType() == b.GetType(),
    };

    /// <summary>A copy, so a new binding doesn't share the target's action.</summary>
    public static BindingAction Copy(BindingAction action) => action switch
    {
        ActivateCharacterAction a => new ActivateCharacterAction { Character = a.Character },
        CycleGroupAction c => new CycleGroupAction { Group = c.Group, Direction = c.Direction },
        SwitchProfileAction s => new SwitchProfileAction { Profile = s.Profile },
        ToggleSuspendAction => new ToggleSuspendAction(),
        TogglePausePreviewsAction => new TogglePausePreviewsAction(),
        ToggleMinimizeInactiveAction => new ToggleMinimizeInactiveAction(),
        MinimizeAllAction => new MinimizeAllAction(),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action.GetType().Name, "Unknown action."),
    };

    /// <summary>Where a binding is set, as the window names it: "group Bridgers: Next", "Suspend hotkeys".</summary>
    public static string Describe(BindingAction? action) => action switch
    {
        ActivateCharacterAction a => $"character {a.Character}",
        CycleGroupAction c => $"group {c.Group}: {(c.Direction == CycleDirection.Forward ? "Next" : "Previous")}",
        SwitchProfileAction s => $"profile {s.Profile}: Load hotkey",
        ToggleSuspendAction => "Suspend hotkeys",
        TogglePausePreviewsAction => "Pause live previews",
        ToggleMinimizeInactiveAction => "Toggle minimize inactive",
        MinimizeAllAction => "Minimize all",
        null => "a binding without an action",
        _ => action.GetType().Name,
    };

    /// <summary>
    /// Why a binding's hotkey can't work as it is, or null: another binding that can be in effect at the same
    /// time (in the profile or in app.json) uses it, or it's a left or right mouse button on its own, which
    /// would take every click.
    /// </summary>
    public static string? ProblemOf(Binding binding, Profile profile, AppSettings app)
    {
        if (binding.Hotkey is not { } hotkey)
            return null;
        var others = profile.Bindings.Concat(app.Bindings)
            .Where(b => b is not null && !ReferenceEquals(b, binding) && hotkey.Equals(b.Hotkey))
            .Select(b => Describe(b.Action))
            .ToList();
        var problems = new List<string>();
        if (others.Count > 0)
            problems.Add("Also used by " + string.Join(", ", others));
        if (TakesEveryClick(hotkey))
            problems.Add("Takes every click on its own");
        return problems.Count == 0 ? null : string.Join(". ", problems);
    }

    /// <summary>
    /// Problems across the two files, for Save: a hotkey bound in both the profile and app.json (both are in
    /// effect while the profile is loaded), and a left or right mouse button on its own. The same hotkey twice
    /// in one file is <see cref="Profile.Validate"/>'s and <see cref="AppSettings.Validate"/>'s.
    /// </summary>
    public static List<string> Problems(Profile profile, AppSettings app)
    {
        var problems = new List<string>();
        var reported = new HashSet<Hotkey>();
        foreach (var b in profile.Bindings)
        {
            if (b?.Hotkey is not { } hotkey || !reported.Add(hotkey))
                continue;
            var appWide = app.Bindings.Where(a => hotkey.Equals(a?.Hotkey)).Select(a => Describe(a.Action)).ToList();
            if (appWide.Count > 0)
                problems.Add($"{hotkey} is used by both {Describe(b.Action)} and {string.Join(", ", appWide)}.");
        }
        foreach (var b in profile.Bindings.Concat(app.Bindings))
        {
            if (b?.Hotkey is { } hotkey && TakesEveryClick(hotkey))
                problems.Add($"{hotkey} on its own would take every click ({Describe(b.Action)}).");
        }
        return problems;
    }

    /// <summary>The left or right mouse button with nothing held: the binding would take every such click.</summary>
    public static bool TakesEveryClick(Hotkey hotkey) => hotkey.Hold.Count == 0 && hotkey.Press.Code is 0x01 or 0x02;

    private static bool SameName(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
