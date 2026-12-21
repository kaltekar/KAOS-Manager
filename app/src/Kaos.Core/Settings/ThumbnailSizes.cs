namespace Kaos.Core.Settings;

/// <summary>
/// Thumbnail sizes: one size shared by the profile's thumbnails (<see cref="ThumbnailSettings.Size"/>), and a
/// character's own size where it has one (<see cref="CharacterSettings.ThumbnailSize"/>).
/// </summary>
public static class ThumbnailSizes
{
    /// <summary>The size of a character's thumbnail: its own, else the shared size.</summary>
    public static PixelSize For(ThumbnailSettings t, CharacterSettings? character) => character?.ThumbnailSize ?? t.Size;

    /// <summary>
    /// The shared size for settings from before there was one: the size most of the characters' saved
    /// thumbnails have (the first of those met, on a tie), else the new thumbnail's size.
    /// </summary>
    public static PixelSize SharedFrom(PixelSize newThumbnail, IEnumerable<PixelSize> saved)
    {
        // Sizes in the order first met, with how many have each
        var counts = new Dictionary<PixelSize, int>();
        var order = new List<PixelSize>();
        foreach (var size in saved)
        {
            if (!counts.TryAdd(size, 1))
                counts[size]++;
            else
                order.Add(size);
        }
        PixelSize? best = null;
        foreach (var size in order)
        {
            if (best is null || counts[size] > counts[best.Value])
                best = size;
        }
        return best ?? newThumbnail;
    }

    /// <summary>
    /// Takes in saved thumbnails that each had a size, as files from before the shared size (and the 1.x
    /// app) have them. With <paramref name="newThumbnail"/> (the settings had no shared size yet), the shared
    /// size is chosen first (<see cref="SharedFrom"/>); then a character whose saved size differs from the
    /// shared size, and has no own size yet, gets it as its own.
    /// </summary>
    public static void Adopt(Profile profile, PixelSize? newThumbnail, IReadOnlyList<(CharacterSettings Character, PixelSize Size)> saved)
    {
        var t = profile.Thumbnails;
        if (newThumbnail is { } n)
            t.Size = SharedFrom(n, saved.Select(s => s.Size));
        foreach (var (character, size) in saved)
        {
            if (character.ThumbnailSize is null && size != t.Size)
                character.ThumbnailSize = size;
        }
    }
}
