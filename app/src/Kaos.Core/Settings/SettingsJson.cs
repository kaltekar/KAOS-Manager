using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kaos.Core.Settings;

/// <summary>
/// JSON for settings files, generated at compile time so it works under NativeAOT. Property names are
/// camelCase. Comments and trailing commas are allowed, because the files are edited by hand until the
/// settings app exists. Unknown properties are an error rather than ignored, so a typo in a hand edit is
/// reported instead of silently dropping the setting.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    AllowOutOfOrderMetadataProperties = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(Profile))]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext
{
    /// <summary>
    /// The context the files are read and written with. As <see cref="Default"/>, but characters are
    /// written as they are, so a hand-edited file shows "Ctrl + Alt + 4" and accented names rather than
    /// \u002B escapes. The relaxed encoder only matters for JSON embedded in HTML, which these files never are.
    /// </summary>
    /// <remarks>
    /// Made on first use: <see cref="Default"/> is set up in the generated part of this class, and static
    /// fields in different parts have no fixed order. Two threads may each make one; either is fine.
    /// </remarks>
    public static SettingsJsonContext Files => s_files ??= new(new JsonSerializerOptions(Default.Options)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    private static SettingsJsonContext? s_files;
}

/// <summary>
/// Settings as JSON text, exactly as the files are written. The settings app uses it to copy settings and
/// to tell whether a working copy differs from the saved file.
/// </summary>
public static class SettingsJson
{
    public static string Serialize(Profile profile) => JsonSerializer.Serialize(profile, SettingsJsonContext.Files.Profile);

    public static string Serialize(AppSettings app) => JsonSerializer.Serialize(app, SettingsJsonContext.Files.AppSettings);

    /// <summary>Reads a profile without checking it. Throws <see cref="JsonException"/> for text that isn't a profile.</summary>
    public static Profile DeserializeProfile(string json) =>
        JsonSerializer.Deserialize(json, SettingsJsonContext.Files.Profile) ?? throw new JsonException("The profile is empty.");

    /// <summary>Reads app-wide settings without checking them. Throws <see cref="JsonException"/> for text that isn't app settings.</summary>
    public static AppSettings DeserializeApp(string json) =>
        JsonSerializer.Deserialize(json, SettingsJsonContext.Files.AppSettings) ?? throw new JsonException("The settings are empty.");

    /// <summary>A deep copy, made through JSON so it can't miss a setting added later.</summary>
    public static Profile Clone(Profile profile) => DeserializeProfile(Serialize(profile));

    public static AppSettings Clone(AppSettings app) => DeserializeApp(Serialize(app));
}
