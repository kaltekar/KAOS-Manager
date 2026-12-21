using Kaos.Core.Settings;

namespace Kaos.Settings.Editing;

/// <summary>
/// The chain between a width box and a height box (<see cref="ThumbnailSettings.KeepProportions"/>): while
/// it's on, typing one side sets the other so the pair keeps its shape. The shape is the one the pair had
/// when it was first typed in after <see cref="Reset"/>, so typing a number digit by digit ("2", "25",
/// "250") doesn't wear it away through rounding. Reset it when the chain is turned on and whenever the
/// pair changes some other way (another character selected, Forget, a new working copy).
/// </summary>
public sealed class SizeChain
{
    private PixelSize? _shape;

    /// <summary>Forgets the shape; the next edit takes the pair's shape at that moment.</summary>
    public void Reset() => _shape = null;

    /// <summary>The height to go with a typed <paramref name="width"/>, for a pair that is <paramref name="current"/> now.</summary>
    public int HeightFor(int width, PixelSize current, int minimum, int maximum)
    {
        var shape = _shape ??= current;
        return Follow(width, shape.W, shape.H, minimum, maximum);
    }

    /// <summary>The width to go with a typed <paramref name="height"/>, for a pair that is <paramref name="current"/> now.</summary>
    public int WidthFor(int height, PixelSize current, int minimum, int maximum)
    {
        var shape = _shape ??= current;
        return Follow(height, shape.H, shape.W, minimum, maximum);
    }

    /// <summary>
    /// <paramref name="value"/> × <paramref name="to"/> / <paramref name="from"/>, rounded to the nearest
    /// whole number (halves up) and kept between the limits. A shape without size (0) can't be followed:
    /// the other side is then <paramref name="to"/>, within the limits.
    /// </summary>
    public static int Follow(int value, int from, int to, int minimum, int maximum)
    {
        if (from < 1 || to < 1)
            return Math.Clamp(to, minimum, maximum);
        var scaled = ((long)value * to * 2 + from) / ((long)from * 2); // value * to / from, rounded half up
        return (int)Math.Clamp(scaled, minimum, maximum);
    }
}
