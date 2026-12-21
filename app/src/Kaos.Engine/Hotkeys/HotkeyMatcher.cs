using Kaos.Core.Hotkeys;

namespace Kaos.Engine.Hotkeys;

/// <summary>What the hook does with one input event, and which binding (if any) it fires.</summary>
internal readonly struct HookDecision
{
    public static readonly HookDecision Pass = new(false, -1, 0, 0, false);
    public static readonly HookDecision BlockOnly = new(true, -1, 0, 0, false);

    /// <summary>Keep the event from every other program.</summary>
    public readonly bool Block;

    /// <summary>Index of the binding to run in <see cref="HotkeyTable.Bindings"/>, or -1.</summary>
    public readonly int Binding;

    /// <summary>How many times to run it: 1 for a key or button, one per notch for the wheel.</summary>
    public readonly int Count;

    /// <summary>The <see cref="HotkeyTable.Version"/> the binding index belongs to.</summary>
    public readonly int TableVersion;

    /// <summary>This event finished a recording (a combination was captured, or Escape cancelled it).</summary>
    public readonly bool RecordingEnded;

    public HookDecision(bool block, int binding, int count, int tableVersion, bool recordingEnded)
    {
        Block = block;
        Binding = binding;
        Count = count;
        TableVersion = tableVersion;
        RecordingEnded = recordingEnded;
    }

    public bool Fires => Binding >= 0 && Count > 0;

    public override string ToString() =>
        $"{(Block ? "block" : "pass")}{(Fires ? $", fire #{Binding} x{Count}" : "")}{(RecordingEnded ? ", recording ended" : "")}";
}

internal enum RecordOutcome { None, Recording, Recorded, Cancelled }

/// <summary>
/// Matches input against the bindings and records combinations. No Windows calls and no allocation in the
/// input path: it's called from inside the low-level hooks, which Windows removes when they're slow.
/// </summary>
/// <remarks>
/// <para>Threads: the input methods, the recorder and <see cref="Resync"/> run on the hook thread only.
/// <see cref="Table"/> and the condition flags are written by the main thread and read here; a table is
/// never changed after it's built, so swapping the reference is enough (apart from its per-binding
/// "target online" flags, each a single volatile bool).</para>
/// <para>Rules (see "Matching" and "Phase 2 decisions" in Rewrite Design.md):</para>
/// <list type="bullet">
/// <item>A binding fires on its trigger's first key-down, once per press: auto-repeat never fires it again. Its trigger is always blocked: the game never sees it.</item>
/// <item>Its held keys must all be down. Ctrl, Shift, Alt and Win match either side; side-specific names only that side; any key can be held.</item>
/// <item>Without allowExtraModifiers, no other modifier may be down. Other held non-modifier keys (W while moving, say) never matter.</item>
/// <item>Of several bindings that match, the one with the most held keys wins, then the more side-specific, then the profile's, then the first in the file.</item>
/// <item>A blocked key-down blocks its repeats and its key-up, so other programs never see half a press, even when the table changes in between.</item>
/// <item>A non-modifier held key passes through (it works normally when tapped alone) unless a binding in effect sets blockHeldKeys.</item>
/// <item>Each wheel notch (120 units, collected across smaller steps) is one press.</item>
/// <item>Injected input (Stream Deck, macro software) counts as real. The engine itself never sends input.</item>
/// <item>While suspended only toggleSuspend bindings work. They always work, whatever their condition, so hotkeys can always be turned back on. While recording no binding works and every press is blocked.</item>
/// <item>A binding that activates a character or cycles a group is in effect only while its character, or a member of
/// its group, is logged in (<see cref="HotkeyTable.TargetOnline"/>); otherwise its key passes untouched, like an unbound key.</item>
/// <item>Recording ends when the first key pressed during it is released (or on a wheel notch): the keys down then are the
/// combination, and the one pressed last is the trigger. So Ctrl + Alt + 4, CapsLock + 3 and CapsLock alone all record.</item>
/// </list>
/// </remarks>
internal sealed class HotkeyMatcher
{
    private const int WheelNotch = 120;
    private const ushort Escape = 0x1B;

    private HotkeyTable _table = HotkeyTable.Empty;

    // Per input code: down right now, and whether this press's key-down was blocked
    private readonly bool[] _down = new bool[HotkeyTable.CodeCount];
    private readonly bool[] _blocked = new bool[HotkeyTable.CodeCount];
    // Side-specific modifiers down right now, as HotkeyTable.ModifierBit bits
    private byte _modifiers;
    // Wheel movement short of a whole notch
    private int _wheelVertical, _wheelHorizontal;

    // Recorder
    private RecordOutcome _record;
    private ushort _recordTrigger;
    private readonly ushort[] _recordHeld = new ushort[HotkeyTable.CodeCount];
    private int _recordHeldCount;
    // Keys pressed since recording started (keys already down then aren't part of the combination), and the
    // one pressed last, which is the trigger
    private readonly bool[] _recordPressed = new bool[HotkeyTable.CodeCount];
    private ushort _recordLast;

    /// <summary>The compiled bindings. Set by the main thread; read once per event.</summary>
    public HotkeyTable Table
    {
        get => Volatile.Read(ref _table);
        set => Volatile.Write(ref _table, value);
    }

    /// <summary>An EVE client is the foreground window. Kept up to date by the main thread.</summary>
    public volatile bool EveActive;

    /// <summary>At least one EVE client exists. Kept up to date by the main thread.</summary>
    public volatile bool EveRunning;

    /// <summary>Hotkeys are suspended: only toggleSuspend bindings work.</summary>
    public volatile bool Suspended;

    public bool IsRecording => _record == RecordOutcome.Recording;

    public RecordOutcome RecordState => _record;

    /// <summary>A key or mouse button went down or up.</summary>
    /// <param name="code">Virtual-key code as the hook reports it (mouse buttons 1, 2, 4, 5, 6).</param>
    /// <param name="extraInfo">The event's extra information (unused).</param>
    public HookDecision OnKey(int code, bool down, nint extraInfo)
    {
        code = Normalize(code);
        if (code is <= 0 or >= 0xFF)
            return HookDecision.Pass;
        return down ? KeyDown(code) : KeyUp(code);
    }

    /// <summary>The wheel turned. <paramref name="delta"/> is as Windows reports it: positive is up (or right), 120 per notch.</summary>
    public HookDecision OnWheel(bool horizontal, int delta, nint extraInfo)
    {
        if (delta == 0)
            return HookDecision.Pass;
        int code = horizontal
            ? delta > 0 ? InputKey.WheelRightCode : InputKey.WheelLeftCode
            : delta > 0 ? InputKey.WheelUpCode : InputKey.WheelDownCode;

        if (_record == RecordOutcome.Recording)
        {
            // A notch can't be held, so it ends the recording at once as the trigger
            Record(code);
            return new HookDecision(true, -1, 0, 0, recordingEnded: true);
        }

        // Collect part-notches from smooth-scrolling wheels; a change of direction starts again
        ref var rest = ref horizontal ? ref _wheelHorizontal : ref _wheelVertical;
        if (rest != 0 && (rest > 0) != (delta > 0))
            rest = 0;
        rest += delta;
        var notches = Math.Abs(rest / WheelNotch);
        rest %= WheelNotch;

        var table = Table;
        var fire = Find(table, code);
        if (fire < 0)
            return HookDecision.Pass;
        // A part-notch fires nothing but goes where the whole notch will: to the binding, not the game
        return new HookDecision(true, fire, notches, table.Version, false);
    }

    private HookDecision KeyDown(int code)
    {
        var repeat = _down[code];
        _down[code] = true;
        _modifiers |= HotkeyTable.ModifierBit(code);

        if (_record == RecordOutcome.Recording)
            return RecordDown(code, repeat);
        // Auto-repeat: never fires again, and goes wherever the first key-down went
        if (repeat)
            return _blocked[code] ? HookDecision.BlockOnly : HookDecision.Pass;

        var table = Table;
        var fire = Find(table, code);
        var block = fire >= 0 || HeldKeyBlocked(table, code);
        _blocked[code] = block;
        return new HookDecision(block, fire, fire >= 0 ? 1 : 0, table.Version, false);
    }

    private HookDecision KeyUp(int code)
    {
        var blocked = _blocked[code];
        // Decided before the key is marked up: it's still part of the combination being released
        var ended = _record == RecordOutcome.Recording && _recordPressed[code];
        if (ended)
            FinishRecording();
        _blocked[code] = false;
        _down[code] = false;
        _modifiers &= (byte)~HotkeyTable.ModifierBit(code);

        if (ended)
            return new HookDecision(true, -1, 0, 0, recordingEnded: true);
        return blocked ? HookDecision.BlockOnly : HookDecision.Pass;
    }

    /// <summary>The binding to fire for a trigger code with the keys down now, or -1.</summary>
    private int Find(HotkeyTable table, int trigger)
    {
        if (table.Triggered(trigger) is not { } candidates)
            return -1;
        var triggerBit = HotkeyTable.ModifierBit(trigger);
        foreach (var index in candidates)
        {
            var b = table.Bindings[index];
            if (!InEffect(table, index))
                continue;
            if (!b.AllowExtraModifiers && (_modifiers & ~b.CoveredModifiers & ~triggerBit) != 0)
                continue;
            if (AllHeld(b))
                return index;
        }
        return -1;
    }

    private bool AllHeld(CompiledBinding b)
    {
        for (var i = 0; i < b.HeldA.Length; i++)
        {
            if (!_down[b.HeldA[i]] && !_down[b.HeldB[i]])
                return false;
        }
        return true;
    }

    /// <summary>
    /// The binding's condition holds now, its target (character or group member) is logged in, and hotkeys
    /// aren't suspended (or it is the suspend toggle).
    /// </summary>
    private bool InEffect(HotkeyTable table, int index)
    {
        var b = table.Bindings[index];
        // The suspend toggle works whatever its condition says
        if (b.IsToggleSuspend)
            return true;
        if (Suspended)
            return false;
        if (!table.TargetOnline(index))
            return false;
        return b.When switch
        {
            HotkeyCondition.EveActive => EveActive,
            HotkeyCondition.EveRunning => EveRunning || EveActive,
            _ => true,
        };
    }

    private bool HeldKeyBlocked(HotkeyTable table, int code)
    {
        if (table.BlockingHeld(code) is not { } blockers)
            return false;
        foreach (var index in blockers)
        {
            if (InEffect(table, index))
                return true;
        }
        return false;
    }

    // ## Recorder

    /// <summary>Starts capturing the next combination. Bindings stop working until it ends.</summary>
    public void StartRecording()
    {
        _record = RecordOutcome.Recording;
        Array.Clear(_recordPressed);
        _recordLast = 0;
        _recordHeldCount = 0;
        _recordTrigger = 0;
    }

    /// <summary>Stops recording without a result (cancelRecord, the timeout, a newer request).</summary>
    public void CancelRecording()
    {
        if (_record == RecordOutcome.Recording)
            _record = RecordOutcome.Cancelled;
    }

    private HookDecision RecordDown(int code, bool repeat)
    {
        // Nothing pressed while recording reaches other programs. The key-up of a key that was already
        // down when recording started still passes, so no program is left with a key stuck down.
        if (repeat)
            return HookDecision.BlockOnly;
        _blocked[code] = true;
        _recordPressed[code] = true;
        _recordLast = (ushort)code;
        return HookDecision.BlockOnly;
    }

    /// <summary>The first key pressed during recording is being released: the keys down now are the combination.</summary>
    private void FinishRecording()
    {
        // Escape on its own cancels, as the protocol says; with other keys it's an ordinary combination
        if (_recordLast == Escape && !OtherPressedKeyDown(Escape))
            _record = RecordOutcome.Cancelled;
        else
            Record(_recordLast);
    }

    private bool OtherPressedKeyDown(int code)
    {
        for (var c = 1; c < _down.Length; c++)
        {
            if (c != code && _down[c] && _recordPressed[c])
                return true;
        }
        return false;
    }

    /// <summary>Records a trigger with the keys pressed during recording that are still down as its held keys.</summary>
    private void Record(int trigger)
    {
        _recordTrigger = (ushort)trigger;
        _recordHeldCount = 0;
        for (var c = 1; c < _down.Length; c++)
        {
            if (c != trigger && _down[c] && _recordPressed[c])
                _recordHeld[_recordHeldCount++] = (ushort)c;
        }
        _record = RecordOutcome.Recorded;
    }

    /// <summary>The trigger of the last recording, valid when <see cref="RecordState"/> is Recorded.</summary>
    public ushort RecordedTrigger => _recordTrigger;

    /// <summary>The keys held for the last recording, as the hooks reported them.</summary>
    public ReadOnlySpan<ushort> RecordedHeld => _recordHeld.AsSpan(0, _recordHeldCount);

    /// <summary>The last recording as a hotkey, or null when there is none. Allocates: not for the hook path.</summary>
    public Hotkey? RecordedHotkey() =>
        _record == RecordOutcome.Recorded ? ToHotkey(_recordTrigger, RecordedHeld) : null;

    /// <summary>
    /// Builds the hotkey for a recorded trigger and held keys. Held modifiers are written without a side
    /// ("Ctrl", not "LeftCtrl"), which is what people mean nearly always; the trigger keeps its side, so a
    /// modifier pressed on its own records as "RightCtrl". When the trigger and a held key are two sides of
    /// one modifier, the held one keeps its side too.
    /// </summary>
    public static Hotkey ToHotkey(ushort trigger, ReadOnlySpan<ushort> held)
    {
        var press = new InputKey(trigger);
        var hold = new List<InputKey>();
        foreach (var code in held)
        {
            var key = new InputKey(code);
            var generic = Generic(code);
            if (generic is { } g && !g.Matches(press))
                key = g;
            if (!hold.Contains(key))
                hold.Add(key);
        }
        hold.Sort((a, b) => Rank(a).CompareTo(Rank(b)));
        return new Hotkey(press, hold);

        static int Rank(InputKey k) => k.Code switch
        {
            0x11 or 0xA2 or 0xA3 => 0,
            0x10 or 0xA0 or 0xA1 => 1,
            0x12 or 0xA4 or 0xA5 => 2,
            InputKey.WinCode or 0x5B or 0x5C => 3,
            _ => 4 + k.Code,
        };
    }

    private static InputKey? Generic(ushort code) => code switch
    {
        0xA0 or 0xA1 => InputKey.Shift,
        0xA2 or 0xA3 => InputKey.Ctrl,
        0xA4 or 0xA5 => InputKey.Alt,
        0x5B or 0x5C => InputKey.Win,
        _ => null,
    };

    // ## Keeping the key state right

    /// <summary>
    /// Forgets keys the matcher believes are down but Windows says are up: their key-up was missed (on the
    /// secure desktop, say, or while the hooks were gone), and a stuck Ctrl would stop every binding without
    /// Ctrl. Keys whose key-down was blocked are left alone, because Windows never saw them go down.
    /// </summary>
    /// <returns>How many keys were released.</returns>
    public int Resync(Func<int, bool> isDown)
    {
        var released = 0;
        for (var c = 1; c < _down.Length; c++)
        {
            if (_down[c] && !_blocked[c] && !isDown(c))
            {
                _down[c] = false;
                _modifiers &= (byte)~HotkeyTable.ModifierBit(c);
                released++;
            }
        }
        return released;
    }

    /// <summary>
    /// Forgets every key the matcher believes is down, blocked ones too: after Windows is locked or unlocked,
    /// when key-ups can go to the lock screen unseen. A blocked key's state can't be checked with Windows
    /// (<see cref="Resync"/>), so without this a key held while locking could stay down for good.
    /// </summary>
    public void ForgetHeldKeys()
    {
        Array.Clear(_down);
        Array.Clear(_blocked);
        _modifiers = 0;
        _wheelVertical = _wheelHorizontal = 0;
    }

    /// <summary>Whether the matcher believes a key is down, for tests and the log.</summary>
    public bool IsDown(int code) => (uint)code < (uint)_down.Length && _down[code];

    /// <summary>Generic Ctrl, Shift and Alt (sent by some software) count as the left key.</summary>
    private static int Normalize(int code) => code switch
    {
        0x10 => 0xA0,
        0x11 => 0xA2,
        0x12 => 0xA4,
        _ => code,
    };
}
