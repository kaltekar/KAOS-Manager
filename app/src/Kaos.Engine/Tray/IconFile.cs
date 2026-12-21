using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Kaos.Engine.Tray;

/// <summary>
/// Makes an icon handle from the bytes of an .ico file embedded in the exe as a manifest resource. NativeAOT
/// keeps manifest resources, and CreateIconFromResourceEx takes one image of the file as it is (PNG or
/// bitmap), so no Win32 resource compiler is needed for icons beyond the exe's own.
/// </summary>
internal static unsafe partial class IconFile
{
    private const int HeaderSize = 6, EntrySize = 16;

    /// <summary>Where one image of an .ico file is and how big it is.</summary>
    internal readonly record struct Entry(int Width, int Height, int BitCount, int Offset, int Length);

    /// <summary>
    /// The image to use for a <paramref name="size"/>-pixel icon: one that size exactly, else the smallest
    /// larger one (scaled down looks better than up), else the largest; the most colors among equals. Null
    /// when the bytes aren't an icon file or no image lies within them.
    /// </summary>
    public static Entry? Pick(ReadOnlySpan<byte> ico, int size)
    {
        if (ico.Length < HeaderSize || BinaryPrimitives.ReadUInt16LittleEndian(ico) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(ico[2..]) != 1)
            return null;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(ico[4..]);
        Entry? best = null;
        for (var i = 0; i < count; i++)
        {
            var at = HeaderSize + i * EntrySize;
            if (at + EntrySize > ico.Length)
                break;
            var e = ico.Slice(at, EntrySize);
            // A width or height of 0 means 256
            var entry = new Entry(
                e[0] == 0 ? 256 : e[0],
                e[1] == 0 ? 256 : e[1],
                BinaryPrimitives.ReadUInt16LittleEndian(e[6..]),
                (int)Math.Min(int.MaxValue, BinaryPrimitives.ReadUInt32LittleEndian(e[12..])),
                (int)Math.Min(int.MaxValue, BinaryPrimitives.ReadUInt32LittleEndian(e[8..])));
            if (entry.Length <= 0 || entry.Offset < HeaderSize || (long)entry.Offset + entry.Length > ico.Length)
                continue;
            if (best is not { } b || Better(entry, b, size))
                best = entry;
        }
        return best;
    }

    private static bool Better(Entry a, Entry b, int size)
    {
        var ra = Rank(a.Width, size);
        var rb = Rank(b.Width, size);
        if (ra != rb)
            return ra < rb;
        return a.BitCount > b.BitCount;
    }

    // Lower is better: exact, then larger ones by how much larger, then smaller ones by how much smaller
    private static long Rank(int width, int size) =>
        width == size ? 0 : width > size ? width - size : 100_000L + (size - width);

    /// <summary>
    /// An icon handle of <paramref name="size"/> pixels from an embedded .ico file, or 0 when the resource is
    /// missing or Windows can't make the icon. The caller destroys it with DestroyIcon.
    /// </summary>
    /// <param name="resourceName">The manifest resource name (the LogicalName in the project file).</param>
    public static nint LoadEmbedded(string resourceName, int size)
    {
        byte[] bytes;
        using (var stream = typeof(IconFile).Assembly.GetManifestResourceStream(resourceName))
        {
            if (stream is null)
                return 0;
            bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
        }
        if (Pick(bytes, size) is not { } entry)
            return 0;
        fixed (byte* image = &bytes[entry.Offset])
            return Native.CreateIconFromResourceEx(image, (uint)entry.Length, 1, IconVersion, size, size, 0);
    }

    // The version CreateIconFromResourceEx wants for icons since Windows 3.0
    private const uint IconVersion = 0x00030000;

    private static partial class Native
    {
        [LibraryImport("user32.dll")]
        public static partial nint CreateIconFromResourceEx(byte* bits, uint size, int isIcon, uint version, int cx, int cy, uint flags);
    }
}
