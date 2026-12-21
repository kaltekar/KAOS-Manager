using Kaos.Core.Settings;
using Kaos.Settings.Controls;

namespace Kaos.Tests;

/// <summary>What the color picker's text box accepts when an entry is finished.</summary>
public class ColorPickerTests
{
    [Theory]
    [InlineData("#FAC57A", "#FAC57A")]
    [InlineData("fac57a", "#FAC57A")]
    [InlineData(" #f80 ", "#FF8800")]
    [InlineData("000", "#000000")]
    public void Accepts_six_and_three_digit_colors(string typed, string expected)
    {
        Assert.True(ColorPicker.TryParseTyped(typed, out var color));
        Assert.Equal(RgbColor.Parse(expected), color);
    }

    [Theory]
    [InlineData("FF", "#FF0000")]
    [InlineData("00FF", "#00FF00")]
    [InlineData("#F", "#F00000")]
    [InlineData("#00", "#000000")]
    [InlineData("12345", "#123450")]
    [InlineData(" #00ff ", "#00FF00")]
    public void Shorter_entries_are_filled_with_zeros_on_the_right(string typed, string expected)
    {
        Assert.True(ColorPicker.TryParseTyped(typed, out var color));
        Assert.Equal(RgbColor.Parse(expected), color);
    }

    [Theory]
    [InlineData("#1234567")]
    [InlineData("#GGG")]
    [InlineData("F G")]
    [InlineData("#")]
    [InlineData("##FF")]
    [InlineData("")]
    public void Rejects_anything_else(string typed) => Assert.False(ColorPicker.TryParseTyped(typed, out _));
}
