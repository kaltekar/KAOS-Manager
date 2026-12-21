using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kaos.Core.Hotkeys;
using Kaos.Core.Settings;
using Kaos.Settings.Controls;
using Kaos.Settings.Editing;
using Kaos.Settings.Pages.Characters;
using Kaos.Settings.Services;
using Kaos.Settings.Shell;

namespace Kaos.Settings.Pages.Groups;

/// <summary>
/// The Groups page: the profile's groups in order, and the selected group's hotkeys (Next and Previous)
/// and members in order. A group's order is the order its hotkeys cycle through it. Group names are unique
/// ignoring case; renaming a group also updates this profile's cycleGroup bindings that use the old name,
/// and deleting it removes them.
/// </summary>
public sealed class GroupsPageViewModel : PageViewModelBase
{
    private GroupRow? _selected;
    private MemberRow? _selectedMember;

    public GroupsPageViewModel(PageContext context) : base(context)
    {
        AddGroupCommand = new AsyncRelayCommand(AddGroupAsync);
        EditGroupCommand = new AsyncRelayCommand(EditGroupAsync, () => _selected is not null);
        RemoveGroupCommand = new AsyncRelayCommand(RemoveGroupAsync, () => _selected is not null);
        MoveGroupUpCommand = new RelayCommand(() => MoveGroup(-1), () => CanMoveGroup(-1));
        MoveGroupDownCommand = new RelayCommand(() => MoveGroup(1), () => CanMoveGroup(1));
        AddMemberCommand = new AsyncRelayCommand(AddMemberAsync, () => _selected is not null);
        AddActiveClientsCommand = new RelayCommand(AddActiveClients, () => MissingOnline().Count > 0);
        RemoveMemberCommand = new RelayCommand(RemoveMember, () => _selectedMember is not null);
        MoveMemberUpCommand = new RelayCommand(() => MoveMember(-1), () => CanMoveMember(-1));
        MoveMemberDownCommand = new RelayCommand(() => MoveMember(1), () => CanMoveMember(1));
        GroupReorder = new ReorderTarget((_, from, to) => GroupDragged(from, to));
        MemberReorder = new ReorderTarget((_, from, to) => MemberDragged(from, to));
        NextHotkey = new HotkeySlot(Session, isAppWide: false, () => CycleTarget(CycleDirection.Forward));
        PreviousHotkey = new HotkeySlot(Session, isAppWide: false, () => CycleTarget(CycleDirection.Back));
        Engine.PropertyChanged += OnEnginePropertyChanged;
        Rebuild();
    }

    public ObservableCollection<GroupRow> Groups { get; } = [];

    /// <summary>The selected group's members, in cycling order.</summary>
    public ObservableCollection<MemberRow> Members { get; } = [];

    /// <summary>Dragging a group by its handle (the list has already moved it).</summary>
    public IReorderTarget GroupReorder { get; }

    /// <summary>Dragging a member by its handle (the list has already moved it).</summary>
    public IReorderTarget MemberReorder { get; }

    public IAsyncRelayCommand AddGroupCommand { get; }
    public IAsyncRelayCommand EditGroupCommand { get; }
    public IAsyncRelayCommand RemoveGroupCommand { get; }
    public IRelayCommand MoveGroupUpCommand { get; }
    public IRelayCommand MoveGroupDownCommand { get; }
    public IAsyncRelayCommand AddMemberCommand { get; }
    public IRelayCommand AddActiveClientsCommand { get; }
    public IRelayCommand RemoveMemberCommand { get; }
    public IRelayCommand MoveMemberUpCommand { get; }
    public IRelayCommand MoveMemberDownCommand { get; }

    /// <summary>The selected group's hotkey to the next member.</summary>
    public HotkeySlot NextHotkey { get; }

    /// <summary>The selected group's hotkey to the previous member.</summary>
    public HotkeySlot PreviousHotkey { get; }

    // ## Groups

    /// <summary>The selected group. Setting null is ignored: the list sends it while it is rebuilt.</summary>
    public GroupRow? SelectedGroup
    {
        get => _selected;
        set
        {
            if (value is null || ReferenceEquals(value, _selected))
                return;
            _selected = value;
            OnSelectedGroupChanged();
        }
    }

    public bool HasSelection => _selected is not null;

    public string SelectedName => _selected?.Name ?? "";

    private CycleGroupAction? CycleTarget(CycleDirection direction) =>
        _selected is null ? null : new CycleGroupAction { Group = _selected.Name, Direction = direction };

    /// <summary>Asks for a name and adds the group at the end, selected.</summary>
    private async Task AddGroupAsync()
    {
        var typed = await Prompts.AskTextAsync("New group", "", "", n => ValidateName(n.Trim(), except: null), "Add");
        var name = typed?.Trim();
        if (name is null || ValidateName(name, except: null) is not null)
            return;
        var group = new CharacterGroup { Name = name };
        Profile.Groups.Add(group);
        var row = new GroupRow(group);
        Groups.Add(row);
        MarkChanged();
        _selected = row;
        OnSelectedGroupChanged();
    }

    /// <summary>Asks for a new name for the selected group.</summary>
    private async Task EditGroupAsync()
    {
        if (_selected is not { } row)
            return;
        var typed = await Prompts.AskTextAsync("Rename group", "", row.Name, n => ValidateName(n.Trim(), row.Group), "Rename");
        var name = typed?.Trim();
        if (name is null || ValidateName(name, row.Group) is not null)
            return;
        Rename(row, name);
    }

    /// <summary>Deletes the selected group and its hotkeys, after asking.</summary>
    private async Task RemoveGroupAsync()
    {
        if (_selected is not { } row)
            return;
        if (!await Prompts.ConfirmAsync("Delete group", $"Delete \"{row.Name}\"?", "Delete", destructive: true))
            return;
        var index = Groups.IndexOf(row);
        Profile.Bindings.RemoveAll(b => b?.Action is CycleGroupAction c && SameName(c.Group, row.Name));
        Profile.Groups.Remove(row.Group);
        Groups.Remove(row);
        _selected = Groups.Count == 0 ? null : Groups[Math.Min(index, Groups.Count - 1)];
        MarkChanged();
        OnSelectedGroupChanged();
    }

    private bool CanMoveGroup(int step) => _selected is not null && Groups.IndexOf(_selected) + step >= 0 && Groups.IndexOf(_selected) + step < Groups.Count;

    private void MoveGroup(int step)
    {
        if (!CanMoveGroup(step) || _selected is not { } row)
            return;
        var from = Groups.IndexOf(row);
        Groups.Move(from, from + step);
        Profile.Groups.RemoveAt(from);
        Profile.Groups.Insert(from + step, row.Group);
        MarkChanged();
        MoveGroupUpCommand.NotifyCanExecuteChanged();
        MoveGroupDownCommand.NotifyCanExecuteChanged();
    }

    /// <summary>A group was dragged from <paramref name="from"/> to <paramref name="to"/> in <see cref="Groups"/>.</summary>
    internal void GroupDragged(int from, int to)
    {
        var group = Profile.Groups[from];
        Profile.Groups.RemoveAt(from);
        Profile.Groups.Insert(to, group);
        MarkChanged();
        MoveGroupUpCommand.NotifyCanExecuteChanged();
        MoveGroupDownCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Renames a group and points this profile's hotkeys that cycle it (any case of the old name) at the new name.</summary>
    private void Rename(GroupRow row, string name)
    {
        var old = row.Group.Name;
        if (string.Equals(old, name, StringComparison.Ordinal))
            return;
        foreach (var action in Profile.Bindings.Select(b => b?.Action).OfType<CycleGroupAction>().Where(a => SameName(a.Group, old)))
            action.Group = name;
        row.Group.Name = name;
        row.Refresh();
        OnPropertyChanged(nameof(SelectedName));
        MarkChanged();
    }

    /// <summary>Why a group can't have this name, or null. <paramref name="except"/> is the group being renamed.</summary>
    private string? ValidateName(string name, CharacterGroup? except)
    {
        if (name.Length == 0)
            return "A group needs a name.";
        if (Profile.Groups.Any(g => !ReferenceEquals(g, except) && SameName(g.Name, name)))
            return $"There's already a group called \"{name}\".";
        return null;
    }

    private static bool SameName(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void OnSelectedGroupChanged()
    {
        RebuildMembers();
        OnPropertyChanged(nameof(SelectedGroup));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectedName));
        NextHotkey.Refresh();
        PreviousHotkey.Refresh();
        UpdateGroupCommands();
    }

    private void UpdateGroupCommands()
    {
        EditGroupCommand.NotifyCanExecuteChanged();
        RemoveGroupCommand.NotifyCanExecuteChanged();
        MoveGroupUpCommand.NotifyCanExecuteChanged();
        MoveGroupDownCommand.NotifyCanExecuteChanged();
        AddMemberCommand.NotifyCanExecuteChanged();
        AddActiveClientsCommand.NotifyCanExecuteChanged();
    }

    // ## Members

    public MemberRow? SelectedMember
    {
        get => _selectedMember;
        set
        {
            if (!SetProperty(ref _selectedMember, value))
                return;
            UpdateMemberCommands();
        }
    }

    private static bool IsMember(CharacterGroup group, string name) =>
        group.Characters.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Asks for a character's name, suggesting the logged-in ones not in the group yet, and adds it at the end
    /// of the selected group, selected.
    /// </summary>
    private async Task AddMemberAsync()
    {
        if (_selected is not { } row)
            return;
        string? Problem(string text) =>
            text.Trim() is not { Length: > 0 } name ? "Type a character's name."
            : IsMember(row.Group, name) ? $"{name} is already in this group."
            : null;
        var typed = await Prompts.AskTextAsync("Add member", "", "", Problem, "Add", MissingOnline());
        if (typed is null || Problem(typed) is not null || !ReferenceEquals(row, _selected))
            return;
        // A known character is added the way it is spelled elsewhere
        var name = typed.Trim();
        name = KnownCharacters.Merge(Profile, Engine.OnlineCharacters).Find(n => SameName(n, name)) ?? name;
        AddMembers(row, [name]);
    }

    /// <summary>The characters online now that aren't in the selected group, in the engine's order.</summary>
    private List<string> MissingOnline() =>
        _selected is not { } row ? [] : Engine.OnlineCharacters.Where(n => !string.IsNullOrWhiteSpace(n) && !IsMember(row.Group, n)).ToList();

    /// <summary>Adds every character online now that isn't in the selected group yet, at the end, in the engine's order.</summary>
    private void AddActiveClients()
    {
        if (_selected is { } row && MissingOnline() is { Count: > 0 } missing)
            AddMembers(row, missing);
    }

    private void AddMembers(GroupRow row, IReadOnlyList<string> names)
    {
        row.Group.Characters.AddRange(names);
        row.Refresh();
        MarkChanged();
        RebuildMembers();
        SelectedMember = Members[^1];
    }

    private void RemoveMember()
    {
        if (_selected is not { } row || _selectedMember is not { } member)
            return;
        var index = Members.IndexOf(member);
        row.Group.Characters.RemoveAt(index);
        row.Refresh();
        MarkChanged();
        RebuildMembers();
        SelectedMember = Members.Count == 0 ? null : Members[Math.Min(index, Members.Count - 1)];
    }

    private bool CanMoveMember(int step) => _selectedMember is not null && Members.IndexOf(_selectedMember) + step >= 0 && Members.IndexOf(_selectedMember) + step < Members.Count;

    private void MoveMember(int step)
    {
        if (!CanMoveMember(step) || _selectedMember is not { } member)
            return;
        MoveMemberTo(member, Members.IndexOf(member) + step);
    }

    /// <summary>A member was dragged from <paramref name="from"/> to <paramref name="to"/> in <see cref="Members"/>.</summary>
    internal void MemberDragged(int from, int to)
    {
        if (_selected is not { } row)
            return;
        var name = row.Group.Characters[from];
        row.Group.Characters.RemoveAt(from);
        row.Group.Characters.Insert(to, name);
        MarkChanged();
        UpdateMemberCommands();
    }

    /// <summary>Moves a member of the selected group to <paramref name="index"/>.</summary>
    public void MoveMemberTo(MemberRow member, int index)
    {
        var from = Members.IndexOf(member);
        if (_selected is not { } row || from < 0 || index < 0 || index >= Members.Count || index == from)
            return;
        Members.Move(from, index);
        var name = row.Group.Characters[from];
        row.Group.Characters.RemoveAt(from);
        row.Group.Characters.Insert(index, name);
        MarkChanged();
        UpdateMemberCommands();
    }

    private void UpdateMemberCommands()
    {
        RemoveMemberCommand.NotifyCanExecuteChanged();
        MoveMemberUpCommand.NotifyCanExecuteChanged();
        MoveMemberDownCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Rebuilds the member list from the selected group.</summary>
    private void RebuildMembers()
    {
        var online = new HashSet<string>(Engine.OnlineCharacters, StringComparer.OrdinalIgnoreCase);
        Members.Clear();
        if (_selected is { } row)
        {
            foreach (var name in row.Group.Characters)
                Members.Add(new MemberRow(name, online.Contains(name)));
        }
        _selectedMember = null;
        OnPropertyChanged(nameof(SelectedMember));
        UpdateMemberCommands();
        AddActiveClientsCommand.NotifyCanExecuteChanged();
    }

    // ## Keeping up to date

    public override void OnNavigatedTo() => Rebuild();

    protected override void OnWorkingCopyReplaced(WorkingCopyReplacedEventArgs e) => Rebuild(keepPosition: e.Reason == WorkingCopyChange.Discarded);

    private void OnEnginePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(IEngineConnection.OnlineCharacters) or null or ""))
            return;
        var online = new HashSet<string>(Engine.OnlineCharacters, StringComparer.OrdinalIgnoreCase);
        // Only the markers change, so the list keeps its selection
        foreach (var member in Members)
            member.IsOnline = online.Contains(member.Name);
        AddActiveClientsCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Rebuilds the lists from the working copy, keeping the selected group when it still exists, or with
    /// <paramref name="keepPosition"/> the group at the same place in the list (after a discard undid a rename).
    /// </summary>
    private void Rebuild(bool keepPosition = false)
    {
        var selectedName = _selected?.Name;
        var selectedIndex = _selected is null ? -1 : Groups.IndexOf(_selected);
        Groups.Clear();
        foreach (var group in Profile.Groups)
            Groups.Add(new GroupRow(group));
        _selected = Groups.FirstOrDefault(g => SameName(g.Name, selectedName));
        if (_selected is null && keepPosition && selectedIndex >= 0 && Groups.Count > 0)
            _selected = Groups[Math.Min(selectedIndex, Groups.Count - 1)];
        // Never an empty details pane while there are groups
        _selected ??= Groups.FirstOrDefault();
        OnSelectedGroupChanged();
    }
}
