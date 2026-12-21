using CommunityToolkit.Mvvm.ComponentModel;

namespace Kaos.Settings.Pages.Characters;

/// <summary>One line of the character list.</summary>
public sealed class CharacterRow(string name, bool isOnline) : ObservableObject
{
    private string _name = name;
    private bool _isOnline = isOnline;

    public string Name { get => _name; set => SetProperty(ref _name, value); }

    /// <summary>Logged in on a running client now.</summary>
    public bool IsOnline { get => _isOnline; set => SetProperty(ref _isOnline, value); }
}
