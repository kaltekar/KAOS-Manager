using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kaos.Core.Protocol;

/// <summary>
/// The engine's pipe: one JSON message per line, UTF-8. Both programs and the Stream Deck plugin use
/// this format, so any change that breaks old clients raises <see cref="Version"/>.
/// </summary>
public static class PipeProtocol
{
    public const int Version = 1;

    /// <summary>Longest line accepted, in bytes. Longer input closes the connection.</summary>
    public const int MaxMessageBytes = 1 << 20;

    /// <summary>The pipe name for the current Windows user (without the \\.\pipe\ prefix). Each user has their own engine.</summary>
    public static string PipeName { get; } = "KAOS-Manager-" + (WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName);

    /// <summary>The message as one line of JSON, without the line break.</summary>
    public static string Encode(PipeMessage message) => JsonSerializer.Serialize(message, PipeJsonContext.Default.PipeMessage);

    public static byte[] EncodeLine(PipeMessage message) => Encoding.UTF8.GetBytes(Encode(message) + "\n");

    /// <summary>Reads one line. Throws <see cref="FormatException"/> for anything that isn't a known message.</summary>
    public static PipeMessage Decode(string line)
    {
        if (Encoding.UTF8.GetByteCount(line) > MaxMessageBytes)
            throw new FormatException("The message is too long.");
        try
        {
            return JsonSerializer.Deserialize(line, PipeJsonContext.Default.PipeMessage)
                ?? throw new FormatException("The message is empty.");
        }
        catch (JsonException e)
        {
            throw new FormatException("The message can't be read: " + e.Message, e);
        }
        catch (NotSupportedException e)
        {
            // Raised for a missing or unknown "type"
            throw new FormatException("The message can't be read: " + e.Message, e);
        }
    }
}

// Unknown properties are ignored here (unlike settings files), so a newer client's extra fields don't break an older engine
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    AllowOutOfOrderMetadataProperties = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(PipeMessage))]
internal sealed partial class PipeJsonContext : JsonSerializerContext;
