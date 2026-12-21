using CommunityToolkit.Mvvm.ComponentModel;
using Kaos.Core.Settings;

namespace Kaos.Settings.Pages.Groups;

/// <summary>One line of the group list: a view of a group in the working copy.</summary>
public sealed class GroupRow(CharacterGroup group) : ObservableObject
{
    public CharacterGroup Group { get; } = group;

    public string Name => Group.Name;

    public int MemberCount => Group.Characters.Count;

    /// <summary>"3 members", for the list.</summary>
    public string MemberCountText => MemberCount == 1 ? "1 member" : $"{MemberCount} members";

    /// <summary>Raises PropertyChanged for what is read from the group, after it was changed.</summary>
    public void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>One member of the selected group.</summary>
public sealed class MemberRow(string name, bool isOnline) : ObservableObject
{
    private bool _isOnline = isOnline;

    public string Name { get; } = name;

    /// <summary>Logged in on a running client now.</summary>
    public bool IsOnline { get => _isOnline; set => SetProperty(ref _isOnline, value); }
}
