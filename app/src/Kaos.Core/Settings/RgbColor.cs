using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kaos.Core.Settings;

/// <summary>An opaque color, written as "#RRGGBB".</summary>
[JsonConverter(typeof(RgbColorJsonConverter))]
public readonly record struct RgbColor(byte R, byte G, byte B)
{
    /// <summary>The color as a Win32 COLORREF (0x00BBGGRR).</summary>
    public uint ColorRef => (uint)(R | G << 8 | B << 16);

    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";

    public static RgbColor Parse(string text) =>
        TryParse(text, out var color) ? color : throw new FormatException($"\"{text}\" is not a color. Use #RRGGBB, for example #FAC57A.");

    /// <summary>Accepts "#RRGGBB" and "RRGGBB", ignoring case.</summary>
    public static bool TryParse(string? text, out RgbColor color)
    {
        color = default;
        var s = text.AsSpan().Trim();
        if (s.StartsWith("#"))
            s = s[1..];
        if (s.Length != 6 || !uint.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var v))
            return false;
        color = new RgbColor((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }
}

internal sealed class RgbColorJsonConverter : JsonConverter<RgbColor>
{
    public override RgbColor Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.GetString();
        return RgbColor.TryParse(text, out var color) ? color : throw new JsonException($"\"{text}\" is not a color. Use #RRGGBB, for example #FAC57A.");
    }

    public override void Write(Utf8JsonWriter writer, RgbColor value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
