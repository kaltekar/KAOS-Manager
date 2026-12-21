using Kaos.Core.Hotkeys;

namespace Kaos.Tests;

public class HotkeyTests
{
    [Fact]
    public void EveryNamedKeyRoundTrips()
    {
        foreach (var key in KeyNames.Named)
        {
            Assert.True(KeyNames.TryParse(key.ToString(), out var parsed), key.ToString());
            Assert.Equal(key, parsed);
        }
    }

    [Fact]
    public void EveryVirtualKeyHasAName()
    {
        // Unnamed keys fall back to "VkXX", so any key a keyboard sends can be bound
        for (ushort code = 1; code <= 0xFE; code++)
        {
            var key = new InputKey(code);
            Assert.True(KeyNames.TryParse(key.ToString(), out var parsed), key.ToString());
            Assert.Equal(key, parsed);
        }
        Assert.Equal("Vk3A", new InputKey(0x3A).ToString());
    }

    [Theory]
    [InlineData("ctrl", 0x11)]
    [InlineData(" F21 ", 0x84)]
    [InlineData("xbutton1", 0x05)]
    [InlineData("vk3a", 0x3A)]
    [InlineData("WheelUp", InputKey.WheelUpCode)]
    public void NamesIgnoreCaseAndSpaces(string name, int code) =>
        Assert.Equal(new InputKey((ushort)code), InputKey.Parse(name));

    [Theory]
    [InlineData("")]
    [InlineData("Ctl")]
    [InlineData("Vk00")]
    [InlineData("VkFF")]
    [InlineData("Vk123")]
    public void UnknownNamesAreRejected(string name) => Assert.False(KeyNames.TryParse(name, out _));

    [Fact]
    public void EitherSideModifiersMatchBothSides()
    {
        Assert.True(InputKey.Ctrl.Matches(InputKey.Parse("LeftCtrl")));
        Assert.True(InputKey.Ctrl.Matches(InputKey.Parse("RightCtrl")));
        Assert.True(InputKey.Win.Matches(InputKey.Parse("RightWin")));
        Assert.False(InputKey.Parse("LeftCtrl").Matches(InputKey.Parse("RightCtrl")));
        Assert.False(InputKey.Ctrl.Matches(InputKey.Parse("LeftShift")));
    }

    [Theory]
    [InlineData("F21", "F21")]
    [InlineData("ctrl+xbutton1", "Ctrl + XButton1")]
    [InlineData("CapsLock + 3", "CapsLock + 3")]
    [InlineData("LeftCtrl + RightShift + WheelDown", "LeftCtrl + RightShift + WheelDown")]
    public void HotkeysParseAndFormat(string text, string formatted) => Assert.Equal(formatted, Hotkey.Parse(text).ToString());

    [Theory]
    [InlineData("", "empty")]
    [InlineData("Ctrl +", "empty key")]
    [InlineData("Ctrl + Banana", "\"Banana\" is not a key name")]
    [InlineData("WheelUp + A", "can't be held")]
    [InlineData("Ctrl + LeftCtrl", "both held and the trigger")]
    [InlineData("Ctrl + RightCtrl + A", "overlap")]
    [InlineData("Shift + Shift + A", "overlap")]
    public void BadHotkeysExplainWhy(string text, string reason)
    {
        Assert.False(Hotkey.TryParse(text, out _, out var error));
        Assert.Contains(reason, error);
    }

    [Fact]
    public void HeldKeysCompareAsASet()
    {
        Assert.Equal(Hotkey.Parse("Ctrl + Shift + A"), Hotkey.Parse("Shift + Ctrl + A"));
        Assert.Equal(Hotkey.Parse("Ctrl + Shift + A").GetHashCode(), Hotkey.Parse("Shift + Ctrl + A").GetHashCode());
        Assert.NotEqual(Hotkey.Parse("Ctrl + A"), Hotkey.Parse("Shift + A"));
        Assert.NotEqual(Hotkey.Parse("Ctrl + A"), Hotkey.Parse("A"));
    }
}
