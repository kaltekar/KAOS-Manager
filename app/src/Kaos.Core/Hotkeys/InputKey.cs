using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kaos.Core.Hotkeys;

/// <summary>
/// One key or mouse button. Codes 1–254 are Windows virtual-key codes (1, 2, 4, 5 and 6 are the mouse
/// buttons); higher codes are inputs Windows has no virtual key for: the wheel directions and "either Win key".
/// In JSON and in the UI a key is its name, see <see cref="KeyNames"/>.
/// </summary>
[JsonConverter(typeof(InputKeyJsonConverter))]
public readonly record struct InputKey(ushort Code)
{
    public const ushort WheelUpCode = 0x101, WheelDownCode = 0x102, WheelLeftCode = 0x103, WheelRightCode = 0x104, WinCode = 0x105;

    // Either-side modifiers. Ctrl, Shift and Alt are Windows' own generic virtual keys
    public static readonly InputKey Ctrl = new(0x11), Shift = new(0x10), Alt = new(0x12), Win = new(WinCode);

    public bool IsValid => Code is >= 0x01 and <= 0xFE || Code is >= WheelUpCode and <= WinCode;

    public bool IsWheel => Code is >= WheelUpCode and <= WheelRightCode;

    /// <summary>Ctrl, Shift, Alt or Win without a side: matches the left and the right key.</summary>
    public bool IsEitherSideModifier => Code is 0x10 or 0x11 or 0x12 or WinCode;

    /// <summary>A modifier key, with or without a side.</summary>
    public bool IsModifier => IsEitherSideModifier || Code is >= 0xA0 and <= 0xA5 || Code is 0x5B or 0x5C;

    /// <summary>
    /// True when pressing <paramref name="actual"/> (always a side-specific key, as the input hooks report
    /// them) counts as this key: the same key, or the left or right key of an either-side modifier.
    /// </summary>
    public bool Matches(InputKey actual) => Code switch
    {
        0x11 => actual.Code is 0x11 or 0xA2 or 0xA3,
        0x10 => actual.Code is 0x10 or 0xA0 or 0xA1,
        0x12 => actual.Code is 0x12 or 0xA4 or 0xA5,
        WinCode => actual.Code is WinCode or 0x5B or 0x5C,
        _ => Code == actual.Code,
    };

    public override string ToString() => KeyNames.Format(this);

    public static InputKey Parse(string name) =>
        KeyNames.TryParse(name, out var key) ? key : throw new FormatException($"\"{name}\" is not a key name.");
}

internal sealed class InputKeyJsonConverter : JsonConverter<InputKey>
{
    public override InputKey Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var name = reader.GetString() ?? throw new JsonException("A key name is missing.");
        return KeyNames.TryParse(name, out var key) ? key : throw new JsonException($"\"{name}\" is not a key name.");
    }

    public override void Write(Utf8JsonWriter writer, InputKey value, JsonSerializerOptions options) =>
        writer.WriteStringValue(KeyNames.Format(value));
}
