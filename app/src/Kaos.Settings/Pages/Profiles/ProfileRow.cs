using CommunityToolkit.Mvvm.ComponentModel;

namespace Kaos.Settings.Pages.Profiles;

/// <summary>A profile in the list.</summary>
public sealed class ProfileRow(string name) : ObservableObject
{
    private bool _isActive;

    public string Name { get; } = name;

    /// <summary>The active profile: the one the window edits and the engine uses (or starts with).</summary>
    public bool IsActive { get => _isActive; set => SetProperty(ref _isActive, value); }
}
