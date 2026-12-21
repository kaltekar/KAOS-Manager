using System.Text.Json.Serialization;
using Kaos.Core.Hotkeys;

namespace Kaos.Core.Settings;

/// <summary>Settings that apply whichever profile is loaded.</summary>
public sealed class AppSettings : IJsonOnDeserialized
{
    /// <summary>As <see cref="Profile.DroppedOnLoad"/>: bindings dropped when the file was read. Not part of the file.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> DroppedOnLoad { get; private set; } = [];

    void IJsonOnDeserialized.OnDeserialized() => DroppedOnLoad = RemovedBindings.Drop(Bindings);

    public int Schema { get; set; } = Profile.CurrentSchema;

    /// <summary>The profile loaded at start-up.</summary>
    public string LastProfile { get; set; } = "";

    /// <summary>Bindings that work in every profile, such as suspending hotkeys or switching profiles.</summary>
    public List<Binding> Bindings { get; set; } = [];

    /// <summary>
    /// The order of the profiles in the settings window's list; null (not written) for alphabetical. Profiles
    /// not in it come after the listed ones, alphabetically. Only the settings window uses it.
    /// </summary>
    public List<string>? ProfileOrder { get; set; }

    /// <summary>
    /// <paramref name="names"/> in the profile list's order: those in <paramref name="order"/> first, as
    /// listed there, then the rest alphabetically.
    /// </summary>
    public static List<string> OrderProfiles(IEnumerable<string> names, IReadOnlyList<string>? order)
    {
        var remaining = names.ToList();
        var result = new List<string>();
        foreach (var wanted in order ?? [])
        {
            var index = remaining.FindIndex(n => string.Equals(n.Trim(), wanted?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                continue;
            result.Add(remaining[index]);
            remaining.RemoveAt(index);
        }
        result.AddRange(remaining.Order(StringComparer.OrdinalIgnoreCase));
        return result;
    }

    /// <summary>
    /// Where the engine and the settings app write their logs; null (not written) for the default, a "logs"
    /// folder next to the settings. Read at start-up, so a change applies the next time each one starts.
    /// </summary>
    public string? LogFolder { get; set; }

    /// <summary>Problems that make app.json unusable as it is, as messages for the user. Empty when it's fine.</summary>
    public List<string> Validate()
    {
        var problems = new List<string>();
        if (Schema != Profile.CurrentSchema)
            problems.Add($"schema is {Schema}; this version reads schema {Profile.CurrentSchema}.");
        Profile.CheckBindings(Bindings, problems);
        return problems;
    }
}
