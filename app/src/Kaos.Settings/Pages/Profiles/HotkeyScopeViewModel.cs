using Kaos.Core.Hotkeys;
using Kaos.Settings.Editing;
using Kaos.Settings.Shell;

namespace Kaos.Settings.Pages.Profiles;

/// <summary>A choice of the hotkey scope: the value, its name and a tooltip.</summary>
public sealed record HotkeyScopeOption(HotkeyCondition Value, string Title, string Description);

/// <summary>The active profile's hotkey scope (when its hotkeys work), a drop-down in the Profiles page's details.</summary>
public sealed class HotkeyScopeViewModel(PageContext context) : PageViewModelBase(context)
{
    /// <summary>The three scopes, in the drop-down's order.</summary>
    public static IReadOnlyList<HotkeyScopeOption> Options { get; } =
    [
        new(HotkeyCondition.EveActive, "Only while an EVE client is in front", "Hotkeys do nothing while another program is in front."),
        new(HotkeyCondition.EveRunning, "While EVE is running", "Hotkeys also work from other programs while an EVE client is open."),
        new(HotkeyCondition.Always, "Always", "Hotkeys work even with no EVE client open."),
    ];

    /// <summary>When the profile's hotkeys work, unless a binding says otherwise.</summary>
    public HotkeyCondition HotkeysWhen
    {
        get => Profile.HotkeysWhen;
        set => SetModel(Profile.HotkeysWhen, value, v => Profile.HotkeysWhen = v);
    }

    protected override void OnWorkingCopyReplaced(WorkingCopyReplacedEventArgs e) => OnPropertyChanged(nameof(HotkeysWhen));
}
