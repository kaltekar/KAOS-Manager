namespace Kaos.Core.Settings;

/// <summary>A rectangle in screen pixels.</summary>
public record struct PixelRect(int X, int Y, int W, int H);

public record struct PixelSize(int W, int H);

public record struct PixelPoint(int X, int Y);

/// <summary>Where an EVE client's window was saved: its normal (not maximized) rectangle, and whether it was maximized.</summary>
public record struct WindowPlacement(int X, int Y, int W, int H, bool Maximized);

/// <summary>
/// A position as the files hold it: <c>{ "x": 20, "y": 20 }</c>. Files from before the shared thumbnail
/// size (2026-12-19) also had the size here, <c>"w"</c> and <c>"h"</c>; they're read (see
/// <see cref="ThumbnailSizes.Adopt"/>) and never written.
/// </summary>
internal struct StoredPosition
{
    public int X { get; set; }
    public int Y { get; set; }

    [System.Text.Json.Serialization.JsonInclude]
    internal int? W { get; set; }

    [System.Text.Json.Serialization.JsonInclude]
    internal int? H { get; set; }

    /// <summary>The size an older file had here, or null.</summary>
    internal readonly PixelSize? OldSize => W is { } w && H is { } h ? new PixelSize(w, h) : null;
}
