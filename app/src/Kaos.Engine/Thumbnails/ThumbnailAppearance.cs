using Kaos.Core.Settings;

namespace Kaos.Engine.Thumbnails;

/// <summary>
/// Everything that decides how one thumbnail looks. The engine works it out from the profile (and the
/// character's own colors, and whether the client is active), so the thumbnail itself knows nothing
/// about profiles.
/// </summary>
/// <param name="Background">Shown while the preview is paused or the client has no picture yet.</param>
/// <param name="Opacity">0-255, applied to the whole thumbnail window like the old app did.</param>
/// <param name="AlwaysOnTop">Keep the thumbnail above normal windows.</param>
/// <param name="Label">The character name. An empty label shows nothing.</param>
/// <param name="ShowLabel">False hides the label without losing the text.</param>
/// <param name="LabelStyle">Font, size in points, position and margin. Only these values are read, at the time it's set.</param>
/// <param name="LabelColor">The label color, which can differ from the profile's when a character has its own.</param>
/// <param name="BorderColor">Null for no border.</param>
/// <param name="BorderThickness">Border width in pixels.</param>
internal sealed record ThumbnailAppearance(
    RgbColor Background,
    byte Opacity,
    bool AlwaysOnTop,
    string Label,
    bool ShowLabel,
    LabelSettings LabelStyle,
    RgbColor LabelColor,
    RgbColor? BorderColor,
    int BorderThickness);
