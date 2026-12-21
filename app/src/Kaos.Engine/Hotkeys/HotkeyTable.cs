using Kaos.Core.Hotkeys;

namespace Kaos.Engine.Hotkeys;

/// <summary>Where a binding comes from. Profile bindings win over app-wide ones on the same hotkey.</summary>
internal enum BindingSource { Profile, App }

/// <summary>One binding, prepared for the matcher: every lookup it needs is an array index or a bit test.</summary>
internal sealed class CompiledBinding
{
    public required Binding Binding { get; init; }
    public required BindingSource Source { get; init; }

    /// <summary>Position in its file, for messages and as the last tie-breaker.</summary>
    public required int Order { get; init; }

    /// <summary>The condition in effect: the binding's own, or the profile's default.</summary>
    public required HotkeyCondition When { get; init; }

    /// <summary>
    /// Held keys as pairs of input codes, either of which counts as held: the two sides of an either-side
    /// modifier, or the same code twice for any other key.
    /// </summary>
    public required ushort[] HeldA { get; init; }
    public required ushort[] HeldB { get; init; }

    /// <summary>Modifier keys (bits as in <see cref="HotkeyTable.ModifierBit"/>) that the held keys cover.</summary>
    public required byte CoveredModifiers { get; init; }

    /// <summary>Held keys that aren't modifiers, blocked from other programs when <see cref="Binding.BlockHeldKeys"/> is set.</summary>
    public required ushort[] BlockedHeld { get; init; }

    /// <summary>How many held keys are side-specific (or not modifiers at all), for picking the most specific binding.</summary>
    public required int SpecificHeld { get; init; }

    public bool AllowExtraModifiers => Binding.AllowExtraModifiers;
    public bool IsToggleSuspend => Binding.Action is ToggleSuspendAction;

    /// <summary>
    /// The action works on characters (activate a character, cycle a group), so the binding is in effect
    /// only while one of them is logged in; see <see cref="HotkeyTable.TargetOnline"/>.
    /// </summary>
    public bool NeedsTarget => Binding.Action is ActivateCharacterAction or CycleGroupAction;

    public override string ToString() => $"{Binding.Hotkey} ({(Source == BindingSource.Profile ? "profile" : "app.json")} #{Order + 1})";
}

/// <summary>
/// The bindings of app.json and the current profile, compiled into lookup tables by trigger. Built on the
/// main thread whenever settings or the profile change and then never changed, so the hook thread can use
/// it without locks: a new table replaces the old one as a whole. The one exception is the per-binding
/// "target online" flags (<see cref="TargetOnline"/>), which the main thread keeps up to date as clients
/// log in and out: each is a single bool written and read with Volatile.
/// </summary>
internal sealed class HotkeyTable
{
    /// <summary>Input codes run from 1 to <see cref="InputKey.WinCode"/>; an array this long covers them all.</summary>
    public const int CodeCount = InputKey.WinCode + 1;

    // The side-specific modifier keys the hooks report, in bit order for the modifier masks
    private static readonly ushort[] ModifierCodes = [0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C];
    private static readonly byte[] ModifierBits = BuildModifierBits();

    private static int _lastVersion;

    /// <summary>Identifies this table in messages from the hook thread, so an action fired from an older table is recognised.</summary>
    public int Version { get; }

    /// <summary>Every binding in effect, indexed by the numbers the matcher reports.</summary>
    public IReadOnlyList<CompiledBinding> Bindings { get; }

    // Per side-specific input code: the bindings it triggers, most specific first
    private readonly int[]?[] _byTrigger = new int[]?[CodeCount];
    // Per input code: the bindings that block it while it's held
    private readonly int[]?[] _blockingHeld = new int[]?[CodeCount];
    // Per binding: its target is logged in (always true for actions without one). Written by the main
    // thread, read by the hook thread; starts false for bindings with a target until UpdateTargets runs.
    private readonly bool[] _targetOnline;

    /// <summary>App-wide bindings that are not used because the profile binds the same hotkey.</summary>
    public IReadOnlyList<Binding> Overridden { get; }

    public static HotkeyTable Empty { get; } = new([], [], HotkeyCondition.EveRunning);

    public HotkeyTable(IReadOnlyList<Binding> app, IReadOnlyList<Binding> profile, HotkeyCondition profileDefault)
    {
        Version = Interlocked.Increment(ref _lastVersion);
        var list = new List<CompiledBinding>();
        var profileHotkeys = new HashSet<Hotkey>();
        for (var i = 0; i < profile.Count; i++)
        {
            // The same hotkey twice in a file is a validation error; should one get here anyway, the first one counts
            if (profileHotkeys.Add(profile[i].Hotkey))
                list.Add(Compile(profile[i], BindingSource.Profile, i, profileDefault));
        }
        var overridden = new List<Binding>();
        var appHotkeys = new HashSet<Hotkey>();
        for (var i = 0; i < app.Count; i++)
        {
            if (profileHotkeys.Contains(app[i].Hotkey))
                overridden.Add(app[i]);
            else if (appHotkeys.Add(app[i].Hotkey))
                list.Add(Compile(app[i], BindingSource.App, i, profileDefault));
        }
        Bindings = list;
        Overridden = overridden;
        _targetOnline = new bool[list.Count];
        for (var i = 0; i < list.Count; i++)
            _targetOnline[i] = !list[i].NeedsTarget;

        var byTrigger = new List<int>[CodeCount];
        var blocking = new List<int>[CodeCount];
        for (var i = 0; i < list.Count; i++)
        {
            foreach (var code in SideCodes(list[i].Binding.Hotkey.Press))
                (byTrigger[code] ??= []).Add(i);
            foreach (var code in list[i].BlockedHeld)
                (blocking[code] ??= []).Add(i);
        }
        for (var code = 0; code < CodeCount; code++)
        {
            if (byTrigger[code] is { } candidates)
            {
                // Most held keys first, then the more side-specific, then profile before app, then file order
                candidates.Sort((x, y) =>
                {
                    var (a, b) = (list[x], list[y]);
                    var c = b.HeldA.Length.CompareTo(a.HeldA.Length);
                    if (c == 0) c = b.SpecificHeld.CompareTo(a.SpecificHeld);
                    if (c == 0) c = a.Source.CompareTo(b.Source);
                    if (c == 0) c = a.Order.CompareTo(b.Order);
                    return c;
                });
                _byTrigger[code] = [.. candidates];
            }
            if (blocking[code] is { } blockers)
                _blockingHeld[code] = [.. blockers];
        }
    }

    /// <summary>Bindings triggered by a side-specific input code, most specific first; null when none.</summary>
    public int[]? Triggered(int code) => (uint)code < CodeCount ? _byTrigger[code] : null;

    /// <summary>Bindings that block this input code while it's held; null when none.</summary>
    public int[]? BlockingHeld(int code) => (uint)code < CodeCount ? _blockingHeld[code] : null;

    /// <summary>
    /// Whether a binding's target is logged in: its character, or at least one member of its group. A
    /// binding whose target isn't is not in effect, so its key passes untouched, as the old app's hotkeys
    /// were only registered while their client existed. Always true for actions without a target.
    /// Read by the hook thread.
    /// </summary>
    public bool TargetOnline(int index) => (uint)index < (uint)_targetOnline.Length && Volatile.Read(ref _targetOnline[index]);

    /// <summary>
    /// Sets the "target online" flag of every binding that has a target. Main thread only: when clients log
    /// in or out, and on a new table before it's given to the matcher.
    /// </summary>
    /// <param name="isTargetOnline">Whether an action's target is logged in.</param>
    /// <returns>How many flags changed.</returns>
    public int UpdateTargets(Func<BindingAction, bool> isTargetOnline)
    {
        var changed = 0;
        for (var i = 0; i < _targetOnline.Length; i++)
        {
            if (!Bindings[i].NeedsTarget)
                continue;
            var online = isTargetOnline(Bindings[i].Binding.Action);
            if (online == _targetOnline[i])
                continue;
            Volatile.Write(ref _targetOnline[i], online);
            changed++;
        }
        return changed;
    }

    /// <summary>The bit for a side-specific modifier code in a modifier mask, or 0 for other keys.</summary>
    public static byte ModifierBit(int code) => (uint)code < CodeCount ? ModifierBits[code] : (byte)0;

    private static CompiledBinding Compile(Binding binding, BindingSource source, int order, HotkeyCondition profileDefault)
    {
        var hold = binding.Hotkey.Hold;
        var heldA = new ushort[hold.Count];
        var heldB = new ushort[hold.Count];
        byte covered = 0;
        var specific = 0;
        var blocked = new List<ushort>();
        for (var i = 0; i < hold.Count; i++)
        {
            var key = hold[i];
            var codes = SideCodes(key);
            heldA[i] = codes[0];
            heldB[i] = codes[^1];
            foreach (var code in codes)
                covered |= ModifierBit(code);
            if (!key.IsEitherSideModifier)
                specific++;
            if (binding.BlockHeldKeys && !key.IsModifier)
                blocked.Add(key.Code);
        }
        return new CompiledBinding
        {
            Binding = binding,
            Source = source,
            Order = order,
            When = binding.When ?? profileDefault,
            HeldA = heldA,
            HeldB = heldB,
            CoveredModifiers = covered,
            BlockedHeld = [.. blocked],
            SpecificHeld = specific,
        };
    }

    /// <summary>The side-specific codes the hooks report for a key: both sides of Ctrl, Shift, Alt and Win.</summary>
    internal static ushort[] SideCodes(InputKey key) => key.Code switch
    {
        0x10 => [0xA0, 0xA1],
        0x11 => [0xA2, 0xA3],
        0x12 => [0xA4, 0xA5],
        InputKey.WinCode => [0x5B, 0x5C],
        _ => [key.Code],
    };

    private static byte[] BuildModifierBits()
    {
        var bits = new byte[CodeCount];
        for (var i = 0; i < ModifierCodes.Length; i++)
            bits[ModifierCodes[i]] = (byte)(1 << i);
        return bits;
    }
}
