using Kaos.Engine.Native;
using Kaos.Engine.Tray;

namespace Kaos.Tests;

public sealed class IconFileTests
{
    /// <summary>A made-up .ico file: the header and one directory entry per (width, bit count), each image a few bytes.</summary>
    private static byte[] Ico(params (int Width, int Bits)[] images)
    {
        const int imageLength = 4;
        var bytes = new byte[6 + 16 * images.Length + imageLength * images.Length];
        bytes[2] = 1;
        bytes[4] = (byte)images.Length;
        for (var i = 0; i < images.Length; i++)
        {
            var e = 6 + 16 * i;
            bytes[e] = (byte)(images[i].Width == 256 ? 0 : images[i].Width);
            bytes[e + 1] = bytes[e];
            bytes[e + 6] = (byte)images[i].Bits;
            BitConverter.TryWriteBytes(bytes.AsSpan(e + 8), imageLength);
            BitConverter.TryWriteBytes(bytes.AsSpan(e + 12), 6 + 16 * images.Length + imageLength * i);
        }
        return bytes;
    }

    [Theory]
    [InlineData(16, 16)]
    [InlineData(20, 24)]   // the smallest larger one
    [InlineData(24, 24)]
    [InlineData(40, 256)]
    [InlineData(300, 256)] // nothing larger: the largest
    public void Pick_takes_the_exact_size_else_the_next_larger(int size, int expected)
    {
        var ico = Ico((16, 32), (24, 32), (256, 32));
        Assert.Equal(expected, IconFile.Pick(ico, size)?.Width);
    }

    [Fact]
    public void Pick_prefers_more_colors_among_equal_sizes()
    {
        var ico = Ico((16, 8), (16, 32), (16, 4));
        var entry = IconFile.Pick(ico, 16);
        Assert.Equal(32, entry?.BitCount);
        Assert.Equal(6 + 16 * 3 + 4, entry?.Offset);
    }

    [Fact]
    public void Pick_refuses_what_isnt_an_icon_file()
    {
        Assert.Null(IconFile.Pick([], 16));
        Assert.Null(IconFile.Pick([0, 0, 2, 0, 1, 0], 16));   // a cursor file
        var truncated = Ico((16, 32));
        Assert.Null(IconFile.Pick(truncated.AsSpan(0, truncated.Length - 1), 16));
    }

    [Fact]
    public void The_suspend_icon_is_embedded_in_the_engine_and_loads()
    {
        using (var stream = typeof(IconFile).Assembly.GetManifestResourceStream(TrayIcon.SuspendIconResource))
            Assert.NotNull(stream);

        var icon = IconFile.LoadEmbedded(TrayIcon.SuspendIconResource, 16);
        Assert.NotEqual(0, icon);
        Assert.True(Win32.DestroyIcon(icon));
    }

    [Fact]
    public void A_missing_resource_gives_no_icon() =>
        Assert.Equal(0, IconFile.LoadEmbedded("No.Such.Icon.ico", 16));
}
