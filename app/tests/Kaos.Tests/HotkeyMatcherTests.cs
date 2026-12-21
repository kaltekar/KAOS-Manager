using Kaos.Core.Hotkeys;
using Kaos.Engine.Hotkeys;

namespace Kaos.Tests;

/// <summary>What the matcher did with one event, with the binding it fired resolved through the table.</summary>
internal sealed record Hit(HookDecision Decision, CompiledBinding? Binding)
{
    public bool Block => Decision.Block;
    public bool Fires => Decision.Fires;
    public int Count => Decision.Count;
    public bool RecordingEnded => Decision.RecordingEnded;

    /// <summary>The fired binding's hotkey as text, or null when nothing fired.</summary>
    public string? Fired => Decision.Fires ? Binding?.Binding.Hotkey.ToString() : null;
}

/// <summary>
/// A matcher with a table, driven by synthetic input. Every binding's target counts as logged in unless a
/// test says otherwise with <see cref="HotkeyTable.UpdateTargets"/>.
/// </summary>
internal sealed class Rig
{
    public HotkeyMatcher M { get; } = new();
    public HotkeyTable T { get; private set; }

    public Rig(params Binding[] profile) : this(new HotkeyTable([], profile, HotkeyCondition.Always)) { }

    public Rig(HotkeyTable table)
    {
        T = table;
        table.UpdateTargets(_ => true);
        M.Table = table;
    }

    public static Rig With(Binding[] profile, Binding[] app, HotkeyCondition profileDefault = HotkeyCondition.Always) =>
        new(new HotkeyTable(app, profile, profileDefault));

    public void Use(HotkeyTable table)
    {
        T = table;
        table.UpdateTargets(_ => true);
        M.Table = table;
    }

    // HookDecision.Pass is default(HookDecision), whose Binding is 0 with Count 0: only a decision that fires names a binding
    private Hit Resolve(HookDecision d) => new(d, d.Binding >= 0 && d.Binding < T.Bindings.Count && d.Count > 0 ? T.Bindings[d.Binding] : null);

    public Hit Down(int vk, nint extra = 0) => Resolve(M.OnKey(vk, true, extra));
    public Hit Up(int vk, nint extra = 0) => Resolve(M.OnKey(vk, false, extra));
    public Hit Wheel(int delta, bool horizontal = false, nint extra = 0) => Resolve(M.OnWheel(horizontal, delta, extra));

    /// <summary>Presses and releases a key, returning what the press did.</summary>
    public Hit Tap(int vk)
    {
        var hit = Down(vk);
        Up(vk);
        return hit;
    }
}

public sealed class HotkeyMatcherTests
{
    private const int LShift = 0xA0, RShift = 0xA1, LCtrl = 0xA2, RCtrl = 0xA3, LAlt = 0xA4, RAlt = 0xA5, LWin = 0x5B, RWin = 0x5C;
    private const int F1 = 0x70, F2 = 0x71, F5 = 0x74, F12 = 0x7B, F21 = 0x84;
    private const int A = 0x41, W = 0x57, Three = 0x33, Space = 0x20, CapsLock = 0x14, Escape = 0x1B;
    private const int LeftButton = 1, RightButton = 2, MiddleButton = 4, XButton1 = 5, XButton2 = 6;

    private static Binding Bind(string hotkey, string character = "Alt One", HotkeyCondition? when = null,
        bool allowExtra = false, bool blockHeld = false, BindingAction? action = null) => new()
    {
        Hotkey = Hotkey.Parse(hotkey),
        Action = action ?? new ActivateCharacterAction { Character = character },
        When = when,
        AllowExtraModifiers = allowExtra,
        BlockHeldKeys = blockHeld,
    };

    private static string? CharacterOf(Hit hit) => (hit.Binding?.Binding.Action as ActivateCharacterAction)?.Character;

    // ## Plain triggers

    [Fact]
    public void PlainTriggerFiresOnceOnKeyDown()
    {
        var r = new Rig(Bind("F1"));
        var down = r.Down(F1);
        Assert.Equal("F1", down.Fired);
        Assert.Equal(1, down.Count);
        Assert.False(r.Up(F1).Fires);
    }

    [Fact]
    public void KeyWithoutBindingPassesThrough()
    {
        var r = new Rig(Bind("F1"));
        var hit = r.Down(F2);
        Assert.False(hit.Block);
        Assert.False(hit.Fires);
        Assert.False(r.Up(F2).Block);
    }

    [Fact]
    public void EmptyTablePassesEverything()
    {
        var r = new Rig();
        Assert.False(r.Down(F1).Block);
        Assert.False(r.Up(F1).Block);
        Assert.False(r.Wheel(120).Block);
    }

    [Fact]
    public void AFiringBindingsKeyIsAlwaysBlocked()
    {
        // The app never lets a hotkey through to the game: key, its repeat and release, wheel and mouse button
        var r = new Rig(Bind("F1"), Bind("WheelUp", character: "Alt Two"), Bind("XButton1", character: "Alt Three"));
        Assert.True(r.Down(F1).Block);
        Assert.True(r.Down(F1).Block);
        Assert.True(r.Up(F1).Block);
        Assert.True(r.Wheel(120).Block);
        Assert.True(r.Down(XButton1).Block);
        Assert.True(r.Up(XButton1).Block);
    }

    [Fact]
    public void BlockedKeyDownBlocksItsKeyUp()
    {
        var r = new Rig(Bind("F1"));
        r.Down(F1);
        Assert.True(r.Up(F1).Block);
    }

    [Fact]
    public void KeyUpWithoutKeyDownPasses()
    {
        var r = new Rig(Bind("F1"));
        Assert.False(r.Up(F1).Block);
    }

    [Fact]
    public void BlockedStateEndsWithTheKeyUp()
    {
        var r = new Rig(Bind("F1"));
        r.Tap(F1);
        r.Use(new HotkeyTable([], [], HotkeyCondition.Always));
        Assert.False(r.Down(F1).Block);
        Assert.False(r.Up(F1).Block);
    }

    [Fact]
    public void AutoRepeatNeverFiresAgain()
    {
        var r = new Rig(Bind("F1"));
        Assert.True(r.Down(F1).Fires);
        Assert.False(r.Down(F1).Fires);
        Assert.False(r.Down(F1).Fires);
        r.Up(F1);
        Assert.True(r.Down(F1).Fires);
    }

    [Fact]
    public void AutoRepeatIsBlockedWhenTheFirstDownWas()
    {
        var r = new Rig(Bind("F1"));
        r.Down(F1);
        Assert.True(r.Down(F1).Block);
    }

    [Fact]
    public void AutoRepeatOfUnboundKeyPasses()
    {
        var r = new Rig(Bind("F1"));
        r.Down(F2);
        Assert.False(r.Down(F2).Block);
    }

    // ## A blocked press stays blocked until its release

    [Fact]
    public void KeyUpStaysBlockedWhenTheTableIsReplaced()
    {
        var r = new Rig(Bind("F1"));
        Assert.True(r.Down(F1).Block);
        r.Use(new HotkeyTable([], [], HotkeyCondition.Always));
        Assert.True(r.Up(F1).Block);
    }

    [Fact]
    public void KeyUpStaysBlockedWhenTheConditionStopsHolding()
    {
        var r = new Rig(Bind("F1", when: HotkeyCondition.EveActive));
        r.M.EveActive = true;
        Assert.True(r.Down(F1).Block);
        r.M.EveActive = false;
        Assert.True(r.Up(F1).Block);
    }

    [Fact]
    public void KeyUpStaysBlockedWhenHotkeysGetSuspended()
    {
        var r = new Rig(Bind("F1"));
        Assert.True(r.Down(F1).Block);
        r.M.Suspended = true;
        Assert.True(r.Up(F1).Block);
    }

    [Fact]
    public void RepeatStaysBlockedWhenTheTableIsReplaced()
    {
        var r = new Rig(Bind("F1"));
        r.Down(F1);
        r.Use(new HotkeyTable([], [], HotkeyCondition.Always));
        Assert.True(r.Down(F1).Block);
        Assert.False(r.Down(F1).Fires);
    }

    [Fact]
    public void PassedKeyDownIsNotBlockedOnKeyUpAfterTableChange()
    {
        var r = new Rig();
        Assert.False(r.Down(F1).Block);
        r.Use(new HotkeyTable([], [Bind("F1")], HotkeyCondition.Always));
        Assert.False(r.Up(F1).Block);
    }

    // ## Held keys

    [Theory]
    [InlineData(LCtrl)]
    [InlineData(RCtrl)]
    public void EitherSideCtrlMatchesBothSides(int ctrl)
    {
        var r = new Rig(Bind("Ctrl + F1"));
        r.Down(ctrl);
        Assert.Equal("Ctrl + F1", r.Down(F1).Fired);
    }

    [Theory]
    [InlineData(LShift)]
    [InlineData(RShift)]
    public void EitherSideShiftMatchesBothSides(int shift)
    {
        var r = new Rig(Bind("Shift + F1"));
        r.Down(shift);
        Assert.True(r.Down(F1).Fires);
    }

    [Theory]
    [InlineData(LAlt)]
    [InlineData(RAlt)]
    public void EitherSideAltMatchesBothSides(int alt)
    {
        var r = new Rig(Bind("Alt + F1"));
        r.Down(alt);
        Assert.True(r.Down(F1).Fires);
    }

    [Theory]
    [InlineData(LWin)]
    [InlineData(RWin)]
    public void EitherSideWinMatchesBothSides(int win)
    {
        var r = new Rig(Bind("Win + F1"));
        r.Down(win);
        Assert.True(r.Down(F1).Fires);
    }

    [Fact]
    public void SideSpecificModifierMatchesOnlyThatSide()
    {
        var r = new Rig(Bind("LeftCtrl + F1"));
        r.Down(RCtrl);
        Assert.False(r.Down(F1).Fires);
        r.Up(F1);
        r.Up(RCtrl);
        r.Down(LCtrl);
        Assert.True(r.Down(F1).Fires);
    }

    [Fact]
    public void HeldKeyNotDownMeansNoFire()
    {
        var r = new Rig(Bind("Ctrl + F1"));
        var hit = r.Down(F1);
        Assert.False(hit.Fires);
        Assert.False(hit.Block);
    }

    [Fact]
    public void HeldKeyReleasedBeforeTheTriggerMeansNoFire()
    {
        var r = new Rig(Bind("Ctrl + F1"));
        r.Down(LCtrl);
        r.Up(LCtrl);
        Assert.False(r.Down(F1).Fires);
    }

    [Fact]
    public void AllHeldKeysMustBeDown()
    {
        var r = new Rig(Bind("Ctrl + Shift + F1"));
        r.Down(LCtrl);
        Assert.False(r.Down(F1).Fires);
        r.Up(F1);
        r.Down(RShift);
        Assert.True(r.Down(F1).Fires);
    }

    [Fact]
    public void CapsLockCanBeHeld()
    {
        var r = new Rig(Bind("CapsLock + 3"));
        Assert.False(r.Down(CapsLock).Fires);
        Assert.Equal("CapsLock + 3", r.Down(Three).Fired);
    }

    [Fact]
    public void ThreeWithoutCapsLockDoesNotFire()
    {
        var r = new Rig(Bind("CapsLock + 3"));
        Assert.False(r.Down(Three).Fires);
    }

    [Fact]
    public void SpaceCanBeHeld()
    {
        var r = new Rig(Bind("Space + F1"));
        r.Down(Space);
        Assert.True(r.Down(F1).Fires);
    }

    [Fact]
    public void MouseButtonCanBeHeldForTheWheel()
    {
        var r = new Rig(Bind("RightButton + WheelUp"));
        Assert.False(r.Wheel(120).Fires);
        r.Down(RightButton);
        Assert.Equal("RightButton + WheelUp", r.Wheel(120).Fired);
    }

    [Fact]
    public void XButtonCanBeHeld()
    {
        var r = new Rig(Bind("XButton1 + F2"));
        r.Down(XButton1);
        Assert.True(r.Down(F2).Fires);
    }

    [Fact]
    public void GenericVirtualKeysCountAsTheLeftKey()
    {
        var r = new Rig(Bind("LeftCtrl + LeftShift + LeftAlt + F1"));
        r.Down(0x11);
        r.Down(0x10);
        r.Down(0x12);
        Assert.True(r.M.IsDown(LCtrl));
        Assert.True(r.M.IsDown(LShift));
        Assert.True(r.M.IsDown(LAlt));
        Assert.True(r.Down(F1).Fires);
        r.Up(0x11);
        Assert.False(r.M.IsDown(LCtrl));
    }

    [Fact]
    public void GenericCtrlAsTriggerCountsAsLeftCtrl()
    {
        var r = new Rig(Bind("LeftCtrl"));
        Assert.True(r.Down(0x11).Fires);
    }

    [Fact]
    public void InvalidCodesPass()
    {
        var r = new Rig(Bind("F1"));
        Assert.False(r.Down(0).Block);
        Assert.False(r.Down(0xFF).Block);
        Assert.False(r.Down(0x200).Block);
    }

    // ## Extra modifiers

    [Fact]
    public void ExtraModifierPreventsFiring()
    {
        var r = new Rig(Bind("Ctrl + F1"));
        r.Down(LCtrl);
        r.Down(LShift);
        Assert.False(r.Down(F1).Fires);
    }

    [Fact]
    public void ExtraModifierOnPlainKeyPreventsFiring()
    {
        var r = new Rig(Bind("F1"));
        r.Down(LShift);
        var hit = r.Down(F1);
        Assert.False(hit.Fires);
        Assert.False(hit.Block);
    }

    [Fact]
    public void WrongSideOfSpecificModifierCountsAsExtra()
    {
        var r = new Rig(Bind("LeftCtrl + F1"));
        r.Down(LCtrl);
        r.Down(RCtrl);
        Assert.False(r.Down(F1).Fires);
    }

    [Fact]
    public void BothSidesOfAnEitherSideModifierAreCovered()
    {
        var r = new Rig(Bind("Ctrl + F1"));
        r.Down(LCtrl);
        r.Down(RCtrl);
        Assert.True(r.Down(F1).Fires);
    }

    [Fact]
    public void AllowExtraModifiersAllowsThem()
    {
        var r = new Rig(Bind("Ctrl + F1", allowExtra: true));
        r.Down(LCtrl);
        r.Down(LShift);
        r.Down(RAlt);
        Assert.True(r.Down(F1).Fires);
    }

    [Fact]
    public void NonModifierKeysHeldNeverCountAsExtra()
    {
        var r = new Rig(Bind("F1"));
        r.Down(W);
        r.Down(LeftButton);
        r.Down(Space);
        Assert.True(r.Down(F1).Fires);
    }

    [Fact]
    public void ModifierTriggerDoesNotCountItself()
    {
        var r = new Rig(Bind("Ctrl"));
        Assert.True(r.Down(LCtrl).Fires);
    }

    [Fact]
    public void ModifierTriggerWithExtraModifierDoesNotFire()
    {
        var r = new Rig(Bind("Ctrl"));
        r.Down(LShift);
        Assert.False(r.Down(LCtrl).Fires);
    }

    [Fact]
    public void ModifierTriggerWithExtraModifierFiresWhenAllowed()
    {
        var r = new Rig(Bind("Ctrl", allowExtra: true));
        r.Down(LShift);
        Assert.True(r.Down(LCtrl).Fires);
    }

    // ## Most specific binding wins

    [Fact]
    public void MoreHeldKeysBeatsFewerWithAllowExtra()
    {
        var r = new Rig(Bind("F1", "Plain", allowExtra: true), Bind("Ctrl + F1", "WithCtrl"));
        r.Down(LCtrl);
        Assert.Equal("WithCtrl", CharacterOf(r.Down(F1)));
    }

    [Fact]
    public void MoreHeldKeysWinsRegardlessOfFileOrder()
    {
        var r = new Rig(Bind("Ctrl + F1", "WithCtrl"), Bind("F1", "Plain", allowExtra: true));
        r.Down(LCtrl);
        Assert.Equal("WithCtrl", CharacterOf(r.Down(F1)));
    }

    [Fact]
    public void LessSpecificBindingIsUsedWithoutTheHeldKey()
    {
        var r = new Rig(Bind("F1", "Plain", allowExtra: true), Bind("Ctrl + F1", "WithCtrl"));
        Assert.Equal("Plain", CharacterOf(r.Down(F1)));
    }

    [Fact]
    public void SideSpecificBeatsEitherSide()
    {
        var r = new Rig(Bind("Ctrl + A", "Either"), Bind("LeftCtrl + A", "Left"));
        r.Down(LCtrl);
        Assert.Equal("Left", CharacterOf(r.Down(A)));
    }

    [Fact]
    public void EitherSideUsedWhenTheSpecificSideIsNotDown()
    {
        var r = new Rig(Bind("Ctrl + A", "Either"), Bind("LeftCtrl + A", "Left"));
        r.Down(RCtrl);
        Assert.Equal("Either", CharacterOf(r.Down(A)));
    }

    [Fact]
    public void ProfileBindingBeatsAppBindingOnTheSameHotkey()
    {
        var r = Rig.With([Bind("F1", "Profile")], [Bind("F1", "App")]);
        var hit = r.Down(F1);
        Assert.Equal("Profile", CharacterOf(hit));
        Assert.Equal(BindingSource.Profile, hit.Binding!.Source);
    }

    [Fact]
    public void OverriddenListsTheAppBinding()
    {
        var app = Bind("F1", "App");
        var r = Rig.With([Bind("F1", "Profile")], [app, Bind("F2", "App2")]);
        Assert.Single(r.T.Overridden);
        Assert.Same(app, r.T.Overridden[0]);
        Assert.Equal(2, r.T.Bindings.Count);
    }

    [Fact]
    public void OverrideIgnoresTheOrderOfHeldKeys()
    {
        var r = Rig.With([Bind("Shift + Ctrl + A", "Profile")], [Bind("Ctrl + Shift + A", "App")]);
        Assert.Single(r.T.Overridden);
        r.Down(LCtrl);
        r.Down(LShift);
        Assert.Equal("Profile", CharacterOf(r.Down(A)));
    }

    [Fact]
    public void AppBindingIsUsedWhenTheProfileHasNone()
    {
        var r = Rig.With([Bind("F2", "Profile")], [Bind("F1", "App")]);
        var hit = r.Down(F1);
        Assert.Equal("App", CharacterOf(hit));
        Assert.Equal(BindingSource.App, hit.Binding!.Source);
        Assert.Empty(r.T.Overridden);
    }

    [Fact]
    public void ProfileBeatsAppWhenBothMatchWithEqualSpecificity()
    {
        var r = Rig.With([Bind("Shift + F1", "Profile", allowExtra: true)], [Bind("Ctrl + F1", "App", allowExtra: true)]);
        r.Down(LCtrl);
        r.Down(LShift);
        Assert.Equal("Profile", CharacterOf(r.Down(F1)));
    }

    [Fact]
    public void FileOrderBreaksTheLastTie()
    {
        var r = new Rig(Bind("Ctrl + F1", "First", allowExtra: true), Bind("Shift + F1", "Second", allowExtra: true));
        r.Down(LCtrl);
        r.Down(LShift);
        Assert.Equal("First", CharacterOf(r.Down(F1)));
    }

    [Fact]
    public void FileOrderAmongAppBindings()
    {
        var r = Rig.With([], [Bind("Ctrl + F1", "First", allowExtra: true), Bind("Shift + F1", "Second", allowExtra: true)]);
        r.Down(LCtrl);
        r.Down(LShift);
        Assert.Equal("First", CharacterOf(r.Down(F1)));
    }

    [Fact]
    public void DuplicateHotkeyInTheProfileUsesTheFirst()
    {
        var r = new Rig(Bind("F1", "First"), Bind("F1", "Second"));
        Assert.Single(r.T.Bindings);
        Assert.Equal("First", CharacterOf(r.Down(F1)));
    }

    [Fact]
    public void LessSpecificBindingIsUsedWhenTheSpecificOnesConditionFails()
    {
        var r = new Rig(
            Bind("F1", "Plain", when: HotkeyCondition.Always, allowExtra: true),
            Bind("Ctrl + F1", "WithCtrl", when: HotkeyCondition.EveActive));
        r.Down(LCtrl);
        Assert.Equal("Plain", CharacterOf(r.Down(F1)));
        r.Up(F1);
        r.M.EveActive = true;
        Assert.Equal("WithCtrl", CharacterOf(r.Down(F1)));
    }

    // ## Modifier triggers

    [Theory]
    [InlineData(LCtrl)]
    [InlineData(RCtrl)]
    public void EitherSideModifierTriggerFiresOnBothSides(int ctrl)
    {
        var r = new Rig(Bind("Ctrl"));
        var hit = r.Down(ctrl);
        Assert.Equal("Ctrl", hit.Fired);
        Assert.True(hit.Block);
        Assert.True(r.Up(ctrl).Block);
    }

    [Fact]
    public void SideSpecificModifierTriggerFiresOnlyOnThatSide()
    {
        var r = new Rig(Bind("RightCtrl"));
        Assert.False(r.Down(LCtrl).Fires);
        r.Up(LCtrl);
        Assert.True(r.Down(RCtrl).Fires);
    }

    [Fact]
    public void ModifierTriggerIsBlockedWhenItFires()
    {
        var r = new Rig(Bind("Ctrl"));
        var hit = r.Down(LCtrl);
        Assert.True(hit.Fires);
        Assert.True(hit.Block);
        Assert.True(r.M.IsDown(LCtrl));
    }

    // ## Blocking held keys

    [Fact]
    public void HeldKeyPassesWhenTappedAloneByDefault()
    {
        var r = new Rig(Bind("CapsLock + 3"));
        Assert.False(r.Down(CapsLock).Block);
        Assert.False(r.Up(CapsLock).Block);
    }

    [Fact]
    public void HeldKeyPassesWhenUsedAsHeldByDefault()
    {
        var r = new Rig(Bind("CapsLock + 3"));
        Assert.False(r.Down(CapsLock).Block);
        Assert.True(r.Down(Three).Block);
        r.Up(Three);
        Assert.False(r.Up(CapsLock).Block);
    }

    [Fact]
    public void BlockHeldKeysBlocksTheHeldKeyDownAndUp()
    {
        var r = new Rig(Bind("CapsLock + 3", blockHeld: true));
        var down = r.Down(CapsLock);
        Assert.True(down.Block);
        Assert.False(down.Fires);
        Assert.True(r.Down(CapsLock).Block);
        Assert.True(r.Down(Three).Fires);
        r.Up(Three);
        Assert.True(r.Up(CapsLock).Block);
    }

    [Fact]
    public void BlockHeldKeysBlocksTheKeyWhenTappedAlone()
    {
        var r = new Rig(Bind("CapsLock + 3", blockHeld: true));
        Assert.True(r.Down(CapsLock).Block);
        Assert.True(r.Up(CapsLock).Block);
    }

    [Fact]
    public void BlockHeldKeysDoesNotBlockWhenTheConditionFails()
    {
        var r = new Rig(Bind("CapsLock + 3", when: HotkeyCondition.EveActive, blockHeld: true));
        Assert.False(r.Down(CapsLock).Block);
        Assert.False(r.Up(CapsLock).Block);
        r.M.EveActive = true;
        Assert.True(r.Down(CapsLock).Block);
    }

    [Fact]
    public void BlockHeldKeysDoesNotBlockWhileSuspended()
    {
        var r = new Rig(Bind("CapsLock + 3", blockHeld: true));
        r.M.Suspended = true;
        Assert.False(r.Down(CapsLock).Block);
        Assert.False(r.Up(CapsLock).Block);
    }

    [Fact]
    public void BlockHeldKeysNeverBlocksModifiers()
    {
        var r = new Rig(Bind("Ctrl + F1", blockHeld: true));
        Assert.False(r.Down(LCtrl).Block);
        Assert.True(r.Down(F1).Fires);
        Assert.False(r.Up(LCtrl).Block);
    }

    [Fact]
    public void BlockHeldKeysBlocksOnlyTheNonModifierHeldKeys()
    {
        var r = new Rig(Bind("Ctrl + Space + F1", blockHeld: true));
        Assert.False(r.Down(RCtrl).Block);
        Assert.True(r.Down(Space).Block);
        Assert.True(r.Down(F1).Fires);
    }

    [Fact]
    public void BlockHeldKeyReleaseStaysBlockedAfterSuspend()
    {
        var r = new Rig(Bind("CapsLock + 3", blockHeld: true));
        Assert.True(r.Down(CapsLock).Block);
        r.M.Suspended = true;
        Assert.True(r.Up(CapsLock).Block);
    }

    [Fact]
    public void BlockHeldKeysOfAnotherBindingDoNotAffectUnrelatedKeys()
    {
        var r = new Rig(Bind("CapsLock + 3", blockHeld: true));
        Assert.False(r.Down(Space).Block);
    }

    // ## Conditions

    [Fact]
    public void EveActiveConditionNeedsEveActive()
    {
        var r = new Rig(Bind("F1", when: HotkeyCondition.EveActive));
        r.M.EveRunning = true;
        var hit = r.Down(F1);
        Assert.False(hit.Fires);
        Assert.False(hit.Block);
        r.Up(F1);
        r.M.EveActive = true;
        Assert.True(r.Down(F1).Fires);
    }

    [Fact]
    public void EveRunningConditionWorksWithEveRunning()
    {
        var r = new Rig(Bind("F1", when: HotkeyCondition.EveRunning));
        Assert.False(r.Down(F1).Fires);
        r.Up(F1);
        r.M.EveRunning = true;
        Assert.True(r.Down(F1).Fires);
    }

    [Fact]
    public void EveRunningConditionAlsoWorksWithEveActive()
    {
        var r = new Rig(Bind("F1", when: HotkeyCondition.EveRunning));
        r.M.EveActive = true;
        Assert.True(r.Down(F1).Fires);
    }

    [Fact]
    public void AlwaysConditionNeedsNoFlags()
    {
        var r = new Rig(Bind("F1", when: HotkeyCondition.Always));
        Assert.True(r.Down(F1).Fires);
    }

    [Theory]
    [InlineData(HotkeyCondition.EveActive, false, false, false)]
    [InlineData(HotkeyCondition.EveActive, true, false, false)]
    [InlineData(HotkeyCondition.EveActive, false, true, true)]
    [InlineData(HotkeyCondition.EveRunning, false, false, false)]
    [InlineData(HotkeyCondition.EveRunning, true, false, true)]
    [InlineData(HotkeyCondition.Always, false, false, true)]
    public void ProfileDefaultConditionAppliesToBindingsWithoutOne(HotkeyCondition profileDefault, bool running, bool active, bool fires)
    {
        var r = Rig.With([Bind("F1")], [Bind("F2")], profileDefault);
        r.M.EveRunning = running;
        r.M.EveActive = active;
        Assert.Equal(fires, r.Down(F1).Fires);
        Assert.Equal(fires, r.Down(F2).Fires);
    }

    [Fact]
    public void ExplicitConditionOverridesTheProfileDefault()
    {
        var r = Rig.With([Bind("F1", when: HotkeyCondition.Always)], [], HotkeyCondition.EveActive);
        Assert.True(r.Down(F1).Fires);
    }

    [Fact]
    public void CompiledBindingReportsTheEffectiveCondition()
    {
        var r = Rig.With([Bind("F1")], [Bind("F2", when: HotkeyCondition.Always)], HotkeyCondition.EveActive);
        Assert.Equal(HotkeyCondition.EveActive, r.T.Bindings.Single(b => b.Binding.Hotkey.ToString() == "F1").When);
        Assert.Equal(HotkeyCondition.Always, r.T.Bindings.Single(b => b.Binding.Hotkey.ToString() == "F2").When);
    }

    // ## Target logged in

    private static Func<BindingAction, bool> OnlyOnline(params string[] characters) => action =>
        action is ActivateCharacterAction a && characters.Contains(a.Character);

    [Fact]
    public void CharacterBindingIsNotInEffectWhileItsCharacterIsOffline()
    {
        var r = new Rig(Bind("F1"));
        r.T.UpdateTargets(_ => false);
        var down = r.Down(F1);
        Assert.False(down.Fires);
        Assert.False(down.Block);
        Assert.False(r.Down(F1).Block);
        Assert.False(r.Up(F1).Block);

        r.T.UpdateTargets(_ => true);
        var again = r.Down(F1);
        Assert.True(again.Fires);
        Assert.True(again.Block);
    }

    [Fact]
    public void GroupBindingFollowsItsTargetFlag()
    {
        var cycle = new CycleGroupAction { Group = "Miners", Direction = CycleDirection.Forward };
        var r = new Rig(Bind("F21", action: cycle));
        Assert.True(r.T.Bindings[0].NeedsTarget);
        r.T.UpdateTargets(a => a is not CycleGroupAction);
        Assert.False(r.Down(F21).Block);
        r.Up(F21);
        r.T.UpdateTargets(_ => true);
        Assert.True(r.Down(F21).Fires);
    }

    [Fact]
    public void NewTableStartsWithCharacterAndGroupTargetsOffline()
    {
        var table = new HotkeyTable([], [
            Bind("F1"),
            Bind("F2", action: new CycleGroupAction { Group = "Miners" }),
            Bind("F5", action: new SwitchProfileAction { Profile = "Pvp" }),
        ], HotkeyCondition.Always);
        Assert.False(table.TargetOnline(0));
        Assert.False(table.TargetOnline(1));
        Assert.True(table.TargetOnline(2));
        Assert.False(table.TargetOnline(3));
        Assert.False(table.TargetOnline(-1));
    }

    [Fact]
    public void ActionsWithoutATargetAreUnaffected()
    {
        var r = new Rig(
            Bind("F1", action: new SwitchProfileAction { Profile = "Pvp" }),
            Bind("F2", action: new ToggleSuspendAction()),
            Bind("F5", action: new TogglePausePreviewsAction()),
            Bind("F12", action: new ToggleMinimizeInactiveAction()),
            Bind("A", action: new MinimizeAllAction()));
        Assert.Equal(0, r.T.UpdateTargets(_ => false));
        Assert.All(r.T.Bindings, b => Assert.False(b.NeedsTarget));
        foreach (var key in new[] { F1, F2, F5, F12, A })
            Assert.True(r.Tap(key).Fires);
    }

    [Fact]
    public void UpdateTargetsCountsChangedFlags()
    {
        var r = new Rig(Bind("F1", character: "Alt One"), Bind("F2", character: "Alt Two"));
        Assert.Equal(1, r.T.UpdateTargets(OnlyOnline("Alt One")));
        Assert.Equal(0, r.T.UpdateTargets(OnlyOnline("Alt One")));
        Assert.True(r.T.TargetOnline(0));
        Assert.False(r.T.TargetOnline(1));
    }

    [Fact]
    public void PressBlockedWhileOnlineStaysBlockedAfterLogout()
    {
        // Half a press must never reach the game: the release of a blocked key-down stays blocked
        var r = new Rig(Bind("F1"));
        Assert.True(r.Down(F1).Block);
        r.T.UpdateTargets(_ => false);
        Assert.True(r.Down(F1).Block);
        Assert.True(r.Up(F1).Block);
    }

    [Fact]
    public void PressPassedWhileOfflinePassesItsReleaseAfterLogin()
    {
        var r = new Rig(Bind("F1"));
        r.T.UpdateTargets(_ => false);
        Assert.False(r.Down(F1).Block);
        r.T.UpdateTargets(_ => true);
        Assert.False(r.Down(F1).Block);
        Assert.False(r.Up(F1).Block);
    }

    [Fact]
    public void AnotherBindingOnTheKeyFiresWhenTheMoreSpecificOnesTargetIsOffline()
    {
        var r = new Rig(Bind("Ctrl + F1", character: "Alt One"), Bind("F1", character: "Alt Two", allowExtra: true));
        r.T.UpdateTargets(OnlyOnline("Alt Two"));
        r.Down(LCtrl);
        var hit = r.Down(F1);
        Assert.True(hit.Fires);
        Assert.Equal("Alt Two", CharacterOf(hit));
    }

    [Fact]
    public void HeldKeysOfAnOfflineBindingAreNotBlocked()
    {
        var r = new Rig(Bind("CapsLock + 3", blockHeld: true));
        r.T.UpdateTargets(_ => false);
        Assert.False(r.Down(CapsLock).Block);
        Assert.False(r.Down(Three).Block);
    }

    [Fact]
    public void WheelOfAnOfflineBindingPasses()
    {
        var r = new Rig(Bind("WheelUp"));
        r.T.UpdateTargets(_ => false);
        var hit = r.Wheel(120);
        Assert.False(hit.Fires);
        Assert.False(hit.Block);
    }

    [Fact]
    public void ToggleSuspendWorksWhileSuspendedWithEveryCharacterOffline()
    {
        var r = new Rig(Bind("F1"), Bind("F12", action: new ToggleSuspendAction()));
        r.T.UpdateTargets(_ => false);
        r.M.Suspended = true;
        Assert.True(r.Down(F12).Fires);
    }

    [Fact]
    public void RecordingStillBlocksKeysOfOfflineBindings()
    {
        // Only a recording blocks keys that aren't in effect; the settings window being in front doesn't
        var r = new Rig(Bind("F1"));
        r.T.UpdateTargets(_ => false);
        r.M.StartRecording();
        Assert.True(r.Down(F1).Block);
        Assert.True(r.Up(F1).RecordingEnded);
    }

    // ## Suspending

    [Fact]
    public void ToggleSuspendWorksWhateverItsConditionAndWithNoEveClient()
    {
        var r = Rig.With([], [Bind("F12", action: new ToggleSuspendAction()), Bind("F11", action: new ToggleSuspendAction(), when: HotkeyCondition.EveActive)],
            HotkeyCondition.EveActive);
        Assert.False(r.M.EveRunning);
        Assert.False(r.M.EveActive);
        const int F11 = 0x7A;
        Assert.True(r.Tap(F12).Fires);
        Assert.True(r.Tap(F11).Fires);
        r.M.Suspended = true;
        Assert.True(r.Tap(F12).Fires);
    }

    [Fact]
    public void WhileSuspendedOnlyToggleSuspendFires()
    {
        var r = new Rig(Bind("F1"), Bind("F12", action: new ToggleSuspendAction()));
        r.M.Suspended = true;
        Assert.False(r.Down(F1).Fires);
        var toggle = r.Down(F12);
        Assert.True(toggle.Fires);
        Assert.IsType<ToggleSuspendAction>(toggle.Binding!.Binding.Action);
        Assert.True(toggle.Block);
    }

    [Fact]
    public void WhileSuspendedOtherKeysPassUntouched()
    {
        var r = new Rig(Bind("F1"));
        r.M.Suspended = true;
        var hit = r.Down(F1);
        Assert.False(hit.Block);
        Assert.False(r.Down(F1).Block);
        Assert.False(r.Up(F1).Block);
    }

    [Fact]
    public void WheelPassesWhileSuspended()
    {
        var r = new Rig(Bind("WheelUp"));
        r.M.Suspended = true;
        var hit = r.Wheel(120);
        Assert.False(hit.Fires);
        Assert.False(hit.Block);
    }

    // ## Wheel

    [Fact]
    public void OneNotchFiresOnce()
    {
        var r = new Rig(Bind("WheelUp"));
        var hit = r.Wheel(120);
        Assert.Equal("WheelUp", hit.Fired);
        Assert.Equal(1, hit.Count);
        Assert.True(hit.Block);
    }

    [Fact]
    public void TwoNotchesInOneEventFireTwice()
    {
        var r = new Rig(Bind("WheelUp"));
        Assert.Equal(2, r.Wheel(240).Count);
    }

    [Fact]
    public void PartNotchesAccumulateToOneFire()
    {
        var r = new Rig(Bind("WheelUp"));
        var first = r.Wheel(40);
        Assert.False(first.Fires);
        Assert.True(first.Block);
        Assert.False(r.Wheel(40).Fires);
        var third = r.Wheel(40);
        Assert.Equal(1, third.Count);
        Assert.True(third.Fires);
        Assert.False(r.Wheel(40).Fires);
    }

    [Fact]
    public void LargerThanANotchKeepsTheRemainder()
    {
        var r = new Rig(Bind("WheelUp"));
        Assert.Equal(1, r.Wheel(200).Count);
        Assert.Equal(1, r.Wheel(40).Count);
    }

    [Fact]
    public void DirectionChangeResetsTheRemainder()
    {
        var r = new Rig(Bind("WheelUp"), Bind("WheelDown"));
        Assert.False(r.Wheel(80).Fires);
        var down = r.Wheel(-120);
        Assert.Equal("WheelDown", down.Fired);
        Assert.Equal(1, down.Count);
    }

    [Fact]
    public void WheelDownFromNegativeDelta()
    {
        var r = new Rig(Bind("WheelDown"));
        Assert.Equal("WheelDown", r.Wheel(-120).Fired);
    }

    [Fact]
    public void HorizontalWheelDirections()
    {
        var r = new Rig(Bind("WheelLeft"), Bind("WheelRight"));
        Assert.Equal("WheelRight", r.Wheel(120, horizontal: true).Fired);
        Assert.Equal("WheelLeft", r.Wheel(-120, horizontal: true).Fired);
    }

    [Fact]
    public void VerticalAndHorizontalRemaindersAreSeparate()
    {
        var r = new Rig(Bind("WheelUp"), Bind("WheelRight"));
        r.Wheel(80);
        Assert.False(r.Wheel(80, horizontal: true).Fires);
        Assert.True(r.Wheel(40).Fires);
        Assert.True(r.Wheel(40, horizontal: true).Fires);
    }

    [Fact]
    public void WheelWithoutBindingPasses()
    {
        var r = new Rig(Bind("WheelUp"));
        var hit = r.Wheel(-120);
        Assert.False(hit.Fires);
        Assert.False(hit.Block);
    }

    [Fact]
    public void ZeroWheelDeltaPasses()
    {
        var r = new Rig(Bind("WheelUp"));
        Assert.False(r.Wheel(0).Block);
    }

    [Fact]
    public void WheelWithHeldModifier()
    {
        var r = new Rig(Bind("Ctrl + WheelUp"));
        Assert.False(r.Wheel(120).Fires);
        r.Down(RCtrl);
        Assert.Equal("Ctrl + WheelUp", r.Wheel(120).Fired);
    }

    [Fact]
    public void WheelWithExtraModifierDoesNotFire()
    {
        var r = new Rig(Bind("WheelUp"));
        r.Down(LShift);
        Assert.False(r.Wheel(120).Fires);
    }

    [Fact]
    public void WheelDoesNotLeaveKeyStateBehind()
    {
        var r = new Rig(Bind("WheelUp"));
        r.Wheel(120);
        r.Wheel(120);
        Assert.True(r.Wheel(120).Fires);
    }

    // ## Mouse buttons

    [Theory]
    [InlineData(LeftButton, "LeftButton")]
    [InlineData(RightButton, "RightButton")]
    [InlineData(MiddleButton, "MiddleButton")]
    [InlineData(XButton1, "XButton1")]
    [InlineData(XButton2, "XButton2")]
    public void MouseButtonTriggers(int button, string name)
    {
        var r = new Rig(Bind(name));
        var down = r.Down(button);
        Assert.Equal(name, down.Fired);
        Assert.True(down.Block);
        Assert.True(r.Up(button).Block);
    }

    [Fact]
    public void MouseButtonWithModifier()
    {
        var r = new Rig(Bind("Ctrl + XButton2"));
        Assert.False(r.Down(XButton2).Fires);
        r.Up(XButton2);
        r.Down(LCtrl);
        Assert.True(r.Down(XButton2).Fires);
    }

    [Theory]
    [InlineData(0x1234)]
    [InlineData(0xFF515700)]
    [InlineData(0)]
    public void OtherExtraInfoBehavesLikeRealInput(long extra)
    {
        var r = new Rig(Bind("Ctrl + F1"), Bind("WheelUp"));
        r.Down(LCtrl, (nint)extra);
        Assert.True(r.M.IsDown(LCtrl));
        var hit = r.Down(F1, (nint)extra);
        Assert.True(hit.Fires);
        Assert.True(hit.Block);
        Assert.True(r.Up(F1, (nint)extra).Block);
        Assert.False(r.Wheel(120, extra: (nint)extra).Fires);
    }

    [Fact]
    public void OtherExtraInfoWheelFires()
    {
        var r = new Rig(Bind("WheelUp"));
        Assert.True(r.Wheel(120, extra: 0x1234).Fires);
    }

    // ## Recording

    [Fact]
    public void StartRecordingEntersRecordState()
    {
        var r = new Rig();
        Assert.Equal(RecordOutcome.None, r.M.RecordState);
        Assert.False(r.M.IsRecording);
        r.M.StartRecording();
        Assert.Equal(RecordOutcome.Recording, r.M.RecordState);
        Assert.True(r.M.IsRecording);
        Assert.Null(r.M.RecordedHotkey());
    }

    [Fact]
    public void BindingsDoNotFireWhileRecording()
    {
        var r = new Rig(Bind("F1"), Bind("Ctrl"));
        r.M.StartRecording();
        var hit = r.Down(LCtrl);
        Assert.False(hit.Fires);
        Assert.True(hit.Block);
        var f1 = r.Down(F1);
        Assert.False(f1.Fires);
        Assert.True(f1.Block);
        Assert.False(f1.RecordingEnded);
        Assert.True(r.Up(F1).RecordingEnded);
    }

    [Fact]
    public void NewKeyDownsAndTheirUpsAreBlockedWhileRecording()
    {
        var r = new Rig();
        r.M.StartRecording();
        Assert.True(r.Down(LShift).Block);
        Assert.True(r.Down(LShift).Block);
        Assert.True(r.Down(A).Block);
        Assert.True(r.Up(A).Block);
        Assert.True(r.Up(LShift).Block);
    }

    [Fact]
    public void KeyUpOfAKeyAlreadyDownBeforeRecordingPasses()
    {
        var r = new Rig();
        r.Down(LCtrl);
        r.M.StartRecording();
        var up = r.Up(LCtrl);
        Assert.False(up.Block);
        Assert.False(up.RecordingEnded);
        Assert.True(r.M.IsRecording);
    }

    [Fact]
    public void RepeatOfAKeyDownBeforeRecordingIsBlocked()
    {
        var r = new Rig();
        r.Down(W);
        r.M.StartRecording();
        Assert.True(r.Down(W).Block);
        Assert.True(r.M.IsRecording);
        Assert.False(r.Up(W).Block);
        Assert.True(r.M.IsRecording);
    }

    [Fact]
    public void ReleasingTheTriggerEndsRecording()
    {
        var r = new Rig();
        r.M.StartRecording();
        r.Down(LCtrl);
        r.Down(RShift);
        Assert.False(r.Down(F5).RecordingEnded);
        Assert.True(r.M.IsRecording);
        var hit = r.Up(F5);
        Assert.True(hit.RecordingEnded);
        Assert.True(hit.Block);
        Assert.Equal(RecordOutcome.Recorded, r.M.RecordState);
        Assert.False(r.M.IsRecording);
        Assert.Equal("Ctrl + Shift + F5", r.M.RecordedHotkey()!.ToString());
    }

    [Fact]
    public void CtrlAltDigitRecords()
    {
        var r = new Rig();
        r.M.StartRecording();
        r.Down(LCtrl);
        r.Down(LAlt);
        r.Down(0x34);
        r.Up(0x34);
        Assert.Equal("Ctrl + Alt + 4", r.M.RecordedHotkey()!.ToString());
    }

    [Fact]
    public void ReleasingAModifierFirstStillRecordsTheWholeCombination()
    {
        var r = new Rig();
        r.M.StartRecording();
        r.Down(LCtrl);
        r.Down(LAlt);
        r.Down(0x34);
        Assert.True(r.Up(LCtrl).RecordingEnded);
        Assert.Equal("Ctrl + Alt + 4", r.M.RecordedHotkey()!.ToString());
        // The keys still down had their key-downs blocked, so their key-ups are blocked too
        Assert.True(r.Up(LAlt).Block);
        Assert.True(r.Up(0x34).Block);
    }

    [Fact]
    public void HeldNonModifierKeyRecordsAsHeld()
    {
        var r = new Rig();
        r.M.StartRecording();
        Assert.False(r.Down(CapsLock).RecordingEnded);
        r.Down(Three);
        r.Up(Three);
        Assert.Equal("CapsLock + 3", r.M.RecordedHotkey()!.ToString());
    }

    [Fact]
    public void CapsLockAloneRecordsAsTheTrigger()
    {
        var r = new Rig();
        r.M.StartRecording();
        r.Down(CapsLock);
        Assert.True(r.Up(CapsLock).RecordingEnded);
        Assert.Equal("CapsLock", r.M.RecordedHotkey()!.ToString());
    }

    [Fact]
    public void HeldMouseButtonRecordsAsHeld()
    {
        var r = new Rig();
        r.M.StartRecording();
        r.Down(XButton1);
        r.Down(Three);
        r.Up(Three);
        Assert.Equal("XButton1 + 3", r.M.RecordedHotkey()!.ToString());
    }

    [Fact]
    public void HeldModifiersAreRecordedWithoutSideInFixedOrder()
    {
        var r = new Rig();
        r.M.StartRecording();
        r.Down(RWin);
        r.Down(LAlt);
        r.Down(RShift);
        r.Down(RCtrl);
        r.Down(A);
        r.Up(A);
        Assert.Equal("Ctrl + Shift + Alt + Win + A", r.M.RecordedHotkey()!.ToString());
    }

    [Fact]
    public void KeyHeldBeforeRecordingIsNotPartOfTheCombination()
    {
        var r = new Rig();
        r.Down(W);
        r.M.StartRecording();
        r.Down(F5);
        r.Up(F5);
        Assert.Equal("F5", r.M.RecordedHotkey()!.ToString());
    }

    [Theory]
    [InlineData(LCtrl, "LeftCtrl")]
    [InlineData(RCtrl, "RightCtrl")]
    [InlineData(LShift, "LeftShift")]
    [InlineData(RAlt, "RightAlt")]
    [InlineData(RWin, "RightWin")]
    public void ModifierPressedAndReleasedAloneIsRecorded(int modifier, string expected)
    {
        var r = new Rig();
        r.M.StartRecording();
        Assert.False(r.Down(modifier).RecordingEnded);
        Assert.True(r.M.IsRecording);
        var up = r.Up(modifier);
        Assert.True(up.RecordingEnded);
        Assert.True(up.Block);
        Assert.Equal(expected, r.M.RecordedHotkey()!.ToString());
    }

    [Fact]
    public void ModifierAloneRecordedAfterRepeats()
    {
        var r = new Rig();
        r.M.StartRecording();
        r.Down(RCtrl);
        r.Down(RCtrl);
        r.Down(RCtrl);
        r.Up(RCtrl);
        Assert.Equal("RightCtrl", r.M.RecordedHotkey()!.ToString());
    }

    [Fact]
    public void HeldCtrlWithLeftAltTappedRecordsBoth()
    {
        var r = new Rig();
        r.M.StartRecording();
        r.Down(RCtrl);
        r.Down(LAlt);
        Assert.True(r.Up(LAlt).RecordingEnded);
        Assert.Equal("Ctrl + LeftAlt", r.M.RecordedHotkey()!.ToString());
    }

    [Fact]
    public void EscapeAloneCancels()
    {
        var r = new Rig();
        r.M.StartRecording();
        Assert.True(r.Down(Escape).Block);
        Assert.True(r.M.IsRecording);
        var up = r.Up(Escape);
        Assert.True(up.RecordingEnded);
        Assert.True(up.Block);
        Assert.Equal(RecordOutcome.Cancelled, r.M.RecordState);
        Assert.False(r.M.IsRecording);
        Assert.Null(r.M.RecordedHotkey());
    }

    [Fact]
    public void ShiftEscapeIsRecorded()
    {
        var r = new Rig();
        r.M.StartRecording();
        r.Down(LShift);
        r.Down(Escape);
        r.Up(Escape);
        Assert.Equal(RecordOutcome.Recorded, r.M.RecordState);
        Assert.Equal("Shift + Escape", r.M.RecordedHotkey()!.ToString());
    }

    [Fact]
    public void EscapeWithAKeyHeldBeforeRecordingStillCancels()
    {
        var r = new Rig();
        r.Down(W);
        r.M.StartRecording();
        r.Down(Escape);
        r.Up(Escape);
        Assert.Equal(RecordOutcome.Cancelled, r.M.RecordState);
    }

    [Fact]
    public void MouseButtonIsRecorded()
    {
        var r = new Rig();
        r.M.StartRecording();
        Assert.False(r.Down(XButton1).RecordingEnded);
        Assert.True(r.Up(XButton1).RecordingEnded);
        Assert.Equal("XButton1", r.M.RecordedHotkey()!.ToString());
    }

    [Fact]
    public void WheelNotchIsRecordedWithModifier()
    {
        var r = new Rig(Bind("Ctrl + WheelUp"));
        r.M.StartRecording();
        r.Down(LCtrl);
        var hit = r.Wheel(120);
        Assert.False(hit.Fires);
        Assert.True(hit.Block);
        Assert.True(hit.RecordingEnded);
        Assert.Equal("Ctrl + WheelUp", r.M.RecordedHotkey()!.ToString());
        Assert.True(r.Up(LCtrl).Block);
    }

    [Fact]
    public void HorizontalWheelIsRecorded()
    {
        var r = new Rig();
        r.M.StartRecording();
        r.Wheel(-120, horizontal: true);
        Assert.Equal("WheelLeft", r.M.RecordedHotkey()!.ToString());
    }

    [Fact]
    public void CancelRecordingCancels()
    {
        var r = new Rig();
        r.M.StartRecording();
        r.M.CancelRecording();
        Assert.Equal(RecordOutcome.Cancelled, r.M.RecordState);
        Assert.False(r.M.IsRecording);
        Assert.Null(r.M.RecordedHotkey());
    }

    [Fact]
    public void CancelWithKeysDownKeepsTheirKeyUpsBlocked()
    {
        var r = new Rig();
        r.M.StartRecording();
        r.Down(LCtrl);
        r.Down(A);
        r.M.CancelRecording();
        Assert.True(r.Up(A).Block);
        Assert.True(r.Up(LCtrl).Block);
        Assert.Equal(RecordOutcome.Cancelled, r.M.RecordState);
    }

    [Fact]
    public void CancelRecordingWhenNotRecordingLeavesStateAlone()
    {
        var r = new Rig();
        r.M.CancelRecording();
        Assert.Equal(RecordOutcome.None, r.M.RecordState);
        r.M.StartRecording();
        r.Tap(F5);
        r.M.CancelRecording();
        Assert.Equal(RecordOutcome.Recorded, r.M.RecordState);
        Assert.Equal("F5", r.M.RecordedHotkey()!.ToString());
    }

    [Fact]
    public void BindingsWorkAgainAfterRecordingEnds()
    {
        var r = new Rig(Bind("F1"));
        r.M.StartRecording();
        r.Tap(F5);
        Assert.True(r.Down(F1).Fires);
    }

    [Fact]
    public void BindingsWorkAgainAfterRecordingIsCancelled()
    {
        var r = new Rig(Bind("F1"));
        r.M.StartRecording();
        r.M.CancelRecording();
        Assert.True(r.Down(F1).Fires);
    }

    [Fact]
    public void StartingAgainDiscardsThePreviousRecording()
    {
        var r = new Rig();
        r.M.StartRecording();
        r.Tap(F5);
        r.M.StartRecording();
        Assert.Null(r.M.RecordedHotkey());
        r.Tap(F2);
        Assert.Equal("F2", r.M.RecordedHotkey()!.ToString());
    }

    [Fact]
    public void KeysFromAnEarlierRecordingDontCarryOver()
    {
        var r = new Rig();
        r.M.StartRecording();
        r.Down(LCtrl);
        r.Down(A);
        r.M.CancelRecording();
        r.M.StartRecording();
        r.Tap(F2);
        Assert.Equal("F2", r.M.RecordedHotkey()!.ToString());
    }

    [Fact]
    public void ToHotkeyKeepsBothSidesOfOneModifier()
    {
        var hotkey = HotkeyMatcher.ToHotkey(LCtrl, [RCtrl]);
        Assert.Equal("RightCtrl + LeftCtrl", hotkey.ToString());
        Assert.Equal(new InputKey(LCtrl), hotkey.Press);
    }

    [Fact]
    public void RecordedTwoSidesOfOneModifierIsAValidHotkey()
    {
        var r = new Rig();
        r.M.StartRecording();
        r.Down(RCtrl);
        r.Down(LCtrl);
        r.Up(LCtrl);
        Assert.Equal("RightCtrl + LeftCtrl", r.M.RecordedHotkey()!.ToString());
        Assert.NotNull(Hotkey.Parse(r.M.RecordedHotkey()!.ToString()));
    }

    // ## Resync

    [Fact]
    public void ResyncReleasesKeysWindowsSaysAreUp()
    {
        var r = new Rig(Bind("F1"));
        r.Down(LCtrl);
        Assert.False(r.Down(F1).Fires);
        r.Up(F1);
        var released = r.M.Resync(_ => false);
        Assert.Equal(1, released);
        Assert.False(r.M.IsDown(LCtrl));
        Assert.True(r.Down(F1).Fires);
    }

    [Fact]
    public void ResyncKeepsKeysWindowsSaysAreDown()
    {
        var r = new Rig();
        r.Down(LCtrl);
        r.Down(W);
        Assert.Equal(1, r.M.Resync(code => code == LCtrl));
        Assert.True(r.M.IsDown(LCtrl));
        Assert.False(r.M.IsDown(W));
    }

    [Fact]
    public void ResyncLeavesBlockedKeysAlone()
    {
        var r = new Rig(Bind("F1"));
        r.Down(F1);
        Assert.Equal(0, r.M.Resync(_ => false));
        Assert.True(r.M.IsDown(F1));
        Assert.True(r.Down(F1).Block);
        Assert.True(r.Up(F1).Block);
    }

    [Fact]
    public void ResyncWithNothingDownReleasesNothing()
    {
        var r = new Rig();
        Assert.Equal(0, r.M.Resync(_ => false));
    }

    [Fact]
    public void ForgetHeldKeysClearsBlockedKeysAndModifiers()
    {
        var r = new Rig(Bind("F1"), Bind("Ctrl + F2"));
        Assert.True(r.Down(F1).Fires);
        r.Down(LCtrl);
        // Windows was locked with both held; their key-ups went to the lock screen
        r.M.ForgetHeldKeys();
        Assert.False(r.M.IsDown(F1));
        Assert.False(r.M.IsDown(LCtrl));
        Assert.True(r.Down(F1).Fires);
    }

    // ## Table

    [Fact]
    public void TableVersionsAreUnique()
    {
        var a = new HotkeyTable([], [], HotkeyCondition.Always);
        var b = new HotkeyTable([], [], HotkeyCondition.Always);
        Assert.NotEqual(a.Version, b.Version);
    }

    [Fact]
    public void DecisionCarriesTheTableVersion()
    {
        var r = new Rig(Bind("F1"));
        Assert.Equal(r.T.Version, r.Down(F1).Decision.TableVersion);
    }

    [Fact]
    public void EitherSideTriggerIsIndexedUnderBothSideCodes()
    {
        var table = new HotkeyTable([], [Bind("Ctrl")], HotkeyCondition.Always);
        Assert.NotNull(table.Triggered(LCtrl));
        Assert.NotNull(table.Triggered(RCtrl));
        Assert.Null(table.Triggered(F1));
        Assert.Null(table.Triggered(-1));
        Assert.Null(table.Triggered(0x10000));
    }

    [Fact]
    public void BlockingHeldListsOnlyNonModifierHeldKeys()
    {
        var table = new HotkeyTable([], [Bind("Ctrl + CapsLock + 3", blockHeld: true)], HotkeyCondition.Always);
        Assert.NotNull(table.BlockingHeld(CapsLock));
        Assert.Null(table.BlockingHeld(LCtrl));
        Assert.Null(table.BlockingHeld(Three));
    }

    [Fact]
    public void ModifierBitsAreDistinctForSideSpecificModifiersOnly()
    {
        var bits = new[] { LShift, RShift, LCtrl, RCtrl, LAlt, RAlt, LWin, RWin }.Select(HotkeyTable.ModifierBit).ToArray();
        Assert.All(bits, b => Assert.NotEqual(0, b));
        Assert.Equal(bits.Length, bits.Distinct().Count());
        Assert.Equal(0, HotkeyTable.ModifierBit(F1));
        Assert.Equal(0, HotkeyTable.ModifierBit(0x11));
    }
}
