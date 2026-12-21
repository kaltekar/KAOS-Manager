using System.Text.Json.Serialization;

namespace Kaos.Core.Settings;

/// <summary>
/// How the profile looks on the Stream Deck: on its Switch profile keys and on the KAOS panel key while it's
/// loaded. Set from the Stream Deck plugin (through the engine); the app itself doesn't show it. A profile
/// without one shows the app's logo.
/// </summary>
public sealed class ProfileIcon
{
    public ProfileIconKind Kind { get; set; }

    /// <summary>For <see cref="ProfileIconKind.Symbol"/>: a Tabler icon name, such as "crosshair".</summary>
    public string? Symbol { get; set; }

    /// <summary>A color name from the plugin's palette ("violet", "amber"…); the plugin's default when left out.</summary>
    public string? Color { get; set; }

    /// <summary>For <see cref="ProfileIconKind.Initials"/>: up to four characters; made from the profile's name when left out.</summary>
    public string? Initials { get; set; }

    /// <summary>For <see cref="ProfileIconKind.Portrait"/>: the character whose EVE portrait is shown.</summary>
    public string? Character { get; set; }
}

public enum ProfileIconKind
{
    [JsonStringEnumMemberName("symbol")] Symbol,
    [JsonStringEnumMemberName("initials")] Initials,
    [JsonStringEnumMemberName("portrait")] Portrait,
}
