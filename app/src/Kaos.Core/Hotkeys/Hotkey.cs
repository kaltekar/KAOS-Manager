using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kaos.Core.Hotkeys;

/// <summary>
/// A key combination: keys that must be held, then the key or button that triggers it. Written as key
/// names joined by "+", the last one being the trigger: "Ctrl + XButton1", "CapsLock + 3", "F21".
/// Any key can be held, not only modifiers.
/// </summary>
[JsonConverter(typeof(HotkeyJsonConverter))]
public sealed class Hotkey : IEquatable<Hotkey>
{
    public IReadOnlyList<InputKey> Hold { get; }
    public InputKey Press { get; }

    public Hotkey(InputKey press, params IEnumerable<InputKey> hold)
    {
        var held = hold.ToArray();
        if (Validate(press, held) is { } error)
            throw new ArgumentException(error);
        Hold = held;
        Press = press;
    }

    /// <summary>Why the combination can't be used, or null when it can.</summary>
    private static string? Validate(InputKey press, InputKey[] held)
    {
        if (!press.IsValid)
            return "The trigger is not a valid key.";
        foreach (var k in held)
        {
            if (!k.IsValid)
                return "A held key is not a valid key.";
            if (k.IsWheel)
                return $"{k} can only be the last key: the wheel can't be held.";
            if (k.Matches(press) || press.Matches(k))
                return $"{k} is both held and the trigger.";
        }
        for (var i = 0; i < held.Length; i++)
            for (var j = i + 1; j < held.Length; j++)
                if (held[i].Matches(held[j]) || held[j].Matches(held[i]))
                    return $"{held[i]} and {held[j]} overlap.";
        return null;
    }

    public override string ToString() => string.Join(" + ", Hold.Append(Press).Select(KeyNames.Format));

    public static Hotkey Parse(string text) =>
        TryParse(text, out var hotkey, out var error) ? hotkey : throw new FormatException(error);

    public static bool TryParse(string? text, out Hotkey hotkey, out string error)
    {
        hotkey = null!;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "The hotkey is empty.";
            return false;
        }
        var keys = new List<InputKey>();
        foreach (var part in text.Split('+'))
        {
            if (!KeyNames.TryParse(part, out var key))
            {
                error = part.Trim().Length == 0 ? $"\"{text}\" has an empty key next to a +." : $"\"{part.Trim()}\" is not a key name.";
                return false;
            }
            keys.Add(key);
        }
        var held = keys.Take(keys.Count - 1).ToArray();
        if (Validate(keys[^1], held) is { } problem)
        {
            error = problem;
            return false;
        }
        hotkey = new Hotkey(keys[^1], held);
        error = "";
        return true;
    }

    // Held keys count as a set: "Ctrl + Shift + A" equals "Shift + Ctrl + A"
    public bool Equals(Hotkey? other) =>
        other is not null && Press == other.Press && Hold.Count == other.Hold.Count && Hold.All(other.Hold.Contains);

    public override bool Equals(object? obj) => Equals(obj as Hotkey);

    public override int GetHashCode()
    {
        var hash = Press.GetHashCode();
        foreach (var k in Hold)
            hash ^= k.GetHashCode() * 397;
        return hash;
    }
}

internal sealed class HotkeyJsonConverter : JsonConverter<Hotkey>
{
    public override Hotkey Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Hotkey.TryParse(reader.GetString(), out var hotkey, out var error) ? hotkey : throw new JsonException(error);

    public override void Write(Utf8JsonWriter writer, Hotkey value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
