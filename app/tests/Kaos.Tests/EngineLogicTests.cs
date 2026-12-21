using Kaos.Core.Hotkeys;
using Kaos.Core.Settings;
using Kaos.Engine.Host;

namespace Kaos.Tests;

public sealed class EngineLogicTests
{
    private static readonly RgbColor White = RgbColor.Parse("#FFFFFF");
    private static readonly RgbColor Grey = RgbColor.Parse("#8A8A8A");
    private static readonly RgbColor Cyan = RgbColor.Parse("#00FFFF");
    private static readonly RgbColor Red = RgbColor.Parse("#FF0000");
    private static readonly RgbColor Green = RgbColor.Parse("#00FF00");

    private static ThumbnailSettings Thumbnails(bool active = true, bool inactive = true) => new()
    {
        Opacity = 80,
        AlwaysOnTop = false,
        Background = RgbColor.Parse("#102030"),
        Label = new LabelSettings { Show = true, Color = RgbColor.Parse("#FAC57A") },
        ActiveBorder = new BorderSettings { Show = active, Color = White, Thickness = 3 },
        InactiveBorder = new BorderSettings { Show = inactive, Color = Grey, Thickness = 2 },
    };

    private static CharacterSettings WithColors(RgbColor? label = null, RgbColor? active = null, RgbColor? inactive = null) =>
        new() { Colors = new CharacterColors { Label = label, ActiveBorder = active, InactiveBorder = inactive } };

    // ## Appearance

    [Fact]
    public void Appearance_copies_the_thumbnail_settings()
    {
        var t = Thumbnails();

        var a = EngineLogic.Appearance(t, "Alt One", null, active: false);

        Assert.Equal(t.Background, a.Background);
        Assert.Equal(204, a.Opacity);
        Assert.False(a.AlwaysOnTop);
        Assert.Equal("Alt One", a.Label);
        Assert.True(a.ShowLabel);
        Assert.Same(t.Label, a.LabelStyle);
        Assert.Equal(t.Label.Color, a.LabelColor);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 3)]
    [InlineData(50, 128)]
    [InlineData(80, 204)]
    [InlineData(99, 252)]
    [InlineData(100, 255)]
    public void Opacity_percent_is_rounded_to_alpha(int percent, int alpha) =>
        Assert.Equal(alpha, EngineLogic.OpacityToAlpha(percent));

    [Fact]
    public void Active_client_gets_the_active_border_and_others_the_inactive_one()
    {
        var t = Thumbnails();

        var active = EngineLogic.Appearance(t, "Alt One", null, active: true);
        var inactive = EngineLogic.Appearance(t, "Alt One", null, active: false);

        Assert.Equal(White, active.BorderColor);
        Assert.Equal(3, active.BorderThickness);
        Assert.Equal(Grey, inactive.BorderColor);
        Assert.Equal(2, inactive.BorderThickness);
    }

    [Fact]
    public void Borders_that_are_turned_off_give_no_border()
    {
        var t = Thumbnails(active: false, inactive: false);

        Assert.Null(EngineLogic.Appearance(t, "Alt One", null, active: true).BorderColor);
        Assert.Null(EngineLogic.Appearance(t, "Alt One", null, active: false).BorderColor);
    }

    [Fact]
    public void An_active_client_has_no_border_when_only_the_inactive_border_is_on()
    {
        var t = Thumbnails(active: false, inactive: true);

        Assert.Null(EngineLogic.Appearance(t, "Alt One", null, active: true).BorderColor);
    }

    [Fact]
    public void Per_character_colors_replace_the_defaults_they_set()
    {
        var t = Thumbnails();
        var own = WithColors(label: Red, active: Cyan, inactive: Green);

        var active = EngineLogic.Appearance(t, "Main", own, active: true);
        var inactive = EngineLogic.Appearance(t, "Main", own, active: false);

        Assert.Equal(Red, active.LabelColor);
        Assert.Equal(Cyan, active.BorderColor);
        Assert.Equal(Green, inactive.BorderColor);
    }

    [Fact]
    public void Per_character_colors_left_empty_use_the_defaults()
    {
        var t = Thumbnails();
        var own = WithColors(active: Cyan);

        Assert.Equal(t.Label.Color, EngineLogic.Appearance(t, "Main", own, active: true).LabelColor);
        Assert.Equal(Grey, EngineLogic.Appearance(t, "Main", own, active: false).BorderColor);
    }

    [Fact]
    public void A_characters_colors_apply_without_any_profile_switch()
    {
        // Old files' "perCharacterColors": false is read and dropped; the character's colors still apply
        var t = SettingsJson.DeserializeProfile("{ \"thumbnails\": { \"perCharacterColors\": false } }").Thumbnails;
        var own = WithColors(label: Red, active: Cyan);

        var active = EngineLogic.Appearance(t, "Main", own, active: true);

        Assert.Equal(Red, active.LabelColor);
        Assert.Equal(Cyan, active.BorderColor);
    }

    // ## Which thumbnails show

    [Theory]
    // hideActive, hideWhenUnfocused, characterSelect, eveInFront, active -> shown
    [InlineData(false, false, false, false, true, true)]
    [InlineData(true, false, false, true, true, false)]
    [InlineData(true, false, false, true, false, true)]
    [InlineData(true, false, true, true, true, false)]
    [InlineData(false, true, false, false, false, false)]
    [InlineData(false, true, true, false, false, true)]
    [InlineData(false, true, false, true, true, true)]
    [InlineData(true, true, false, false, false, false)]
    [InlineData(true, true, false, true, false, true)]
    public void Thumbnails_show_unless_hidden_as_the_active_one_or_while_eve_is_away(
        bool hideActive, bool hideWhenUnfocused, bool characterSelect, bool eveInFront, bool active, bool shown)
    {
        var t = new ThumbnailSettings { HideActive = hideActive, HideWhenEveUnfocused = hideWhenUnfocused };

        Assert.Equal(shown, EngineLogic.ShowThumbnail(t, characterSelect, eveInFront, active));
    }

    [Fact]
    public void Character_select_has_an_empty_label()
    {
        Assert.Equal("", EngineLogic.Appearance(Thumbnails(), "", null, active: false).Label);
    }

    // ## Cycling

    private static readonly string[] Group = ["One", "Two", "Three", "Four"];

    private static Func<string, bool> Online(params string[] names) =>
        name => names.Contains(name, StringComparer.OrdinalIgnoreCase);

    [Theory]
    [InlineData("One", "Two")]
    [InlineData("Two", "Three")]
    [InlineData("Four", "One")]     // wraps around
    [InlineData("two", "Three")]    // names ignore case
    public void Forward_goes_to_the_next_character(string foreground, string expected) =>
        Assert.Equal(expected, EngineLogic.CycleTarget(Group, foreground, CycleDirection.Forward, Online(Group)));

    [Theory]
    [InlineData("Two", "One")]
    [InlineData("One", "Four")]     // wraps around
    public void Back_goes_to_the_previous_character(string foreground, string expected) =>
        Assert.Equal(expected, EngineLogic.CycleTarget(Group, foreground, CycleDirection.Back, Online(Group)));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Not In Group")]
    public void Without_a_group_member_in_front_forward_starts_at_the_first_and_back_at_the_last(string? foreground)
    {
        Assert.Equal("One", EngineLogic.CycleTarget(Group, foreground, CycleDirection.Forward, Online(Group)));
        Assert.Equal("Four", EngineLogic.CycleTarget(Group, foreground, CycleDirection.Back, Online(Group)));
    }

    [Fact]
    public void Characters_that_are_not_online_are_skipped()
    {
        var online = Online("One", "Four");

        Assert.Equal("Four", EngineLogic.CycleTarget(Group, "One", CycleDirection.Forward, online));
        Assert.Equal("One", EngineLogic.CycleTarget(Group, "Four", CycleDirection.Forward, online));
        Assert.Equal("One", EngineLogic.CycleTarget(Group, "Four", CycleDirection.Back, online));
        Assert.Equal("Four", EngineLogic.CycleTarget(Group, null, CycleDirection.Back, online));
        Assert.Equal("One", EngineLogic.CycleTarget(Group, "Two", CycleDirection.Back, online));
    }

    [Fact]
    public void The_only_character_online_cycles_to_itself()
    {
        Assert.Equal("Three", EngineLogic.CycleTarget(Group, "Three", CycleDirection.Forward, Online("Three")));
    }

    [Fact]
    public void Nobody_online_or_an_empty_group_gives_no_target()
    {
        Assert.Null(EngineLogic.CycleTarget(Group, "One", CycleDirection.Forward, Online()));
        Assert.Null(EngineLogic.CycleTarget([], null, CycleDirection.Forward, Online("One")));
    }

    // ## Minimize inactive clients

    [Fact]
    public void Minimizes_all_but_the_activated_the_foreground_character_select_and_never_minimize()
    {
        (nint, string)[] clients =
        [
            (1, "Activated"),
            (2, "Foreground"),
            (3, ""),            // character select
            (4, "Keep Me"),     // never minimize
            (5, "Alt A"),
            (6, "Alt B"),
        ];

        var result = EngineLogic.ClientsToMinimize(clients, activated: 1, foreground: 2,
            name => string.Equals(name, "keep me", StringComparison.OrdinalIgnoreCase));

        Assert.Equal([5, 6], result);
    }

    [Fact]
    public void Nothing_to_minimize_with_one_client()
    {
        Assert.Empty(EngineLogic.ClientsToMinimize([(1, "Only")], activated: 1, foreground: 1, _ => false));
    }

    // ## Thumbnail layout

    [Fact]
    public void Thumbnail_home_is_the_saved_position_or_the_new_thumbnail_place_at_the_own_or_shared_size()
    {
        var t = new ThumbnailSettings { NewThumbnail = new PixelPoint(20, 20), Size = new PixelSize(250, 140) };
        var saved = new CharacterSettings { Thumbnail = new PixelPoint(400, 10) };
        var own = new CharacterSettings { Thumbnail = new PixelPoint(400, 10), ThumbnailSize = new PixelSize(300, 170) };
        var ownOnly = new CharacterSettings { ThumbnailSize = new PixelSize(300, 170) };

        Assert.Equal(new PixelRect(400, 10, 250, 140), EngineLogic.ThumbnailHome(t, saved));
        Assert.Equal(new PixelRect(400, 10, 300, 170), EngineLogic.ThumbnailHome(t, own));
        Assert.Equal(new PixelRect(20, 20, 300, 170), EngineLogic.ThumbnailHome(t, ownOnly));
        Assert.Equal(new PixelRect(20, 20, 250, 140), EngineLogic.ThumbnailHome(t, new CharacterSettings()));
        Assert.Equal(new PixelRect(20, 20, 250, 140), EngineLogic.ThumbnailHome(t, null));
    }

    [Fact]
    public void A_thumbnail_takes_the_current_shared_size_unless_it_has_its_own()
    {
        var t = new ThumbnailSettings { NewThumbnail = new PixelPoint(20, 20), Size = new PixelSize(250, 140) };
        var shared = new PixelSize(320, 180); // a mouse resize changed it, not saved yet

        Assert.Equal(new PixelRect(5, 6, 320, 180), EngineLogic.ThumbnailPlace(t, new CharacterSettings { Thumbnail = new PixelPoint(5, 6) }, shared));
        Assert.Equal(new PixelRect(20, 20, 100, 50), EngineLogic.ThumbnailPlace(t, new CharacterSettings { ThumbnailSize = new PixelSize(100, 50) }, shared));
    }

    [Fact]
    public void The_thumbnail_layout_changed_with_the_shared_size_a_position_or_an_own_size()
    {
        var t = new ThumbnailSettings { NewThumbnail = new PixelPoint(20, 20), Size = new PixelSize(250, 140) };
        var plain = new CharacterSettings { Thumbnail = new PixelPoint(0, 0) };
        var own = new CharacterSettings { Thumbnail = new PixelPoint(300, 0), ThumbnailSize = new PixelSize(100, 50) };
        (PixelRect, bool, CharacterSettings?)[] asSaved = [(new(0, 0, 250, 140), false, plain), (new(300, 0, 100, 50), true, own)];

        Assert.False(EngineLogic.ThumbnailLayoutChanged(t, t.Size, asSaved));
        // The shared size changed, even with no thumbnail shown
        Assert.True(EngineLogic.ThumbnailLayoutChanged(t, new PixelSize(300, 170), []));
        Assert.False(EngineLogic.ThumbnailLayoutChanged(t, new PixelSize(251, 139), [])); // within a pixel
        // Moved
        Assert.True(EngineLogic.ThumbnailLayoutChanged(t, t.Size, [(new(10, 0, 250, 140), false, plain)]));
        // Got its own size (Ctrl + resize), even back at the shared size
        Assert.True(EngineLogic.ThumbnailLayoutChanged(t, t.Size, [(new(0, 0, 250, 140), true, plain)]));
        // A character without a saved place, at the new-thumbnail place
        Assert.False(EngineLogic.ThumbnailLayoutChanged(t, t.Size, [(new(20, 20, 250, 140), false, null)]));
    }

    [Theory]
    // Dragged, own, dragged has own, only dragged (Ctrl), follows
    [InlineData(true, false, false, false, true)]
    [InlineData(true, true, true, false, true)]
    [InlineData(true, false, false, true, true)]
    [InlineData(false, false, false, false, true)]   // shares the dragged one's size
    [InlineData(false, true, false, false, false)]   // has its own
    [InlineData(false, false, false, true, false)]   // Ctrl: only the dragged one
    [InlineData(false, false, true, false, false)]   // the dragged one has its own
    public void A_resize_moves_the_thumbnails_sharing_the_dragged_ones_size(bool dragged, bool own, bool draggedOwn, bool only, bool follows) =>
        Assert.Equal(follows, EngineLogic.FollowsResize(dragged, own, draggedOwn, only));

    [Fact]
    public void A_resize_changes_the_shared_size_or_an_own_size()
    {
        var shared = new PixelSize(250, 140);
        var size = new PixelSize(300, 170);

        Assert.Equal((size, false), EngineLogic.AfterResize(shared, draggedHasOwnSize: false, onlyDragged: false, size));
        Assert.Equal((shared, true), EngineLogic.AfterResize(shared, draggedHasOwnSize: false, onlyDragged: true, size));
        Assert.Equal((shared, true), EngineLogic.AfterResize(shared, draggedHasOwnSize: true, onlyDragged: false, size));
    }

    [Theory]
    [InlineData(100, 100, 250, 140, false)]
    [InlineData(101, 99, 251, 139, false)]  // within a pixel
    [InlineData(102, 100, 250, 140, true)]
    [InlineData(100, 98, 250, 140, true)]
    [InlineData(100, 100, 252, 140, true)]
    [InlineData(100, 100, 250, 142, true)]
    public void A_thumbnail_counts_as_moved_beyond_one_pixel(int x, int y, int w, int h, bool moved) =>
        Assert.Equal(moved, EngineLogic.ThumbnailMoved(new PixelRect(x, y, w, h), new PixelRect(100, 100, 250, 140)));

    [Fact]
    public void The_settings_apps_listed_mark_makes_no_difference_to_the_engine()
    {
        var t = Thumbnails();
        var unlisted = new CharacterSettings { Thumbnail = new PixelPoint(5, 6), ThumbnailSize = new PixelSize(70, 80), Colors = new CharacterColors { ActiveBorder = Cyan } };
        var listed = new CharacterSettings { Listed = true, Thumbnail = unlisted.Thumbnail, ThumbnailSize = unlisted.ThumbnailSize, Colors = unlisted.Colors };

        Assert.Equal(EngineLogic.ThumbnailHome(t, listed), EngineLogic.ThumbnailHome(t, unlisted));
        Assert.Equal(EngineLogic.Appearance(t, "Alt", listed, active: true), EngineLogic.Appearance(t, "Alt", unlisted, active: true));
        Assert.Equal(Cyan, EngineLogic.Appearance(t, "Alt", unlisted, active: true).BorderColor);
    }

    // ## Resizing with the mouse

    private static readonly PixelSize Start = new(250, 140);
    private static readonly PixelSize Minimum = new(50, 50);

    [Theory]
    [InlineData(50, -20, 300, 120)]
    [InlineData(-300, 500, 50, 640)]   // never under the minimum
    [InlineData(0, 0, 250, 140)]
    public void Resizing_is_free_without_shift(int dx, int dy, int w, int h) =>
        Assert.Equal(new PixelSize(w, h), EngineLogic.ResizedThumbnail(Start, dx, dy, Minimum, keepShape: false));

    [Theory]
    [InlineData(50, 0, 300, 168)]      // width leads
    [InlineData(0, 70, 375, 210)]      // height leads
    [InlineData(10, 70, 375, 210)]     // the axis moved further, relative to the size, leads
    [InlineData(100, -5, 350, 196)]
    [InlineData(-125, 0, 125, 70)]
    [InlineData(0, 0, 250, 140)]
    [InlineData(-240, 0, 89, 50)]      // shrunk only until a side reaches the minimum
    public void Shift_keeps_the_shape_from_the_start_of_the_resize(int dx, int dy, int w, int h) =>
        Assert.Equal(new PixelSize(w, h), EngineLogic.ResizedThumbnail(Start, dx, dy, Minimum, keepShape: true));

    [Fact]
    public void Shift_on_a_thumbnail_without_size_resizes_freely() =>
        Assert.Equal(new PixelSize(60, 50), EngineLogic.ResizedThumbnail(new PixelSize(0, 0), 60, 10, Minimum, keepShape: true));

    // ## Hotkey targets

    private static Profile WithGroups() => new()
    {
        Groups =
        [
            new CharacterGroup { Name = "Miners", Characters = ["Miner One", "Miner Two"] },
            new CharacterGroup { Name = "Empty" },
        ],
    };

    private static Func<string, bool> LoggedIn(params string[] names) =>
        name => names.Contains(name, StringComparer.OrdinalIgnoreCase);

    [Theory]
    [InlineData("Alt One", true)]
    [InlineData("alt one", true)]
    [InlineData("Alt Two", false)]
    public void A_character_hotkey_targets_its_character(string character, bool online) =>
        Assert.Equal(online, EngineLogic.TargetOnline(new ActivateCharacterAction { Character = character }, new Profile(), LoggedIn("Alt One")));

    [Theory]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "Miner Two" }, true)]
    [InlineData(new[] { "Miner One", "Miner Two" }, true)]
    [InlineData(new[] { "Someone Else" }, false)]
    public void A_group_hotkey_needs_a_member_logged_in(string[] online, bool expected) =>
        Assert.Equal(expected, EngineLogic.TargetOnline(new CycleGroupAction { Group = "miners" }, WithGroups(), LoggedIn(online)));

    [Theory]
    [InlineData("Empty")]
    [InlineData("Missing")]
    public void A_group_hotkey_without_members_has_no_target(string group) =>
        Assert.False(EngineLogic.TargetOnline(new CycleGroupAction { Group = group }, WithGroups(), _ => true));

    [Fact]
    public void Other_actions_have_no_target_to_wait_for()
    {
        BindingAction[] actions =
        [
            new SwitchProfileAction { Profile = "Pvp" }, new ToggleSuspendAction(), new TogglePausePreviewsAction(),
            new ToggleMinimizeInactiveAction(), new MinimizeAllAction(),
        ];
        Assert.All(actions, a => Assert.True(EngineLogic.TargetOnline(a, new Profile(), _ => false)));
    }

    // ## Tray and suspend feedback

    [Theory]
    [InlineData(false, false, "KAOS Manager - Main")]
    [InlineData(true, false, "KAOS Manager - Main (file has errors)")]
    [InlineData(false, true, "KAOS Manager - Main (hotkeys suspended)")]
    [InlineData(true, true, "KAOS Manager - Main (file has errors) (hotkeys suspended)")]
    public void The_tray_tooltip_names_the_profile_and_says_when_hotkeys_are_suspended(bool errors, bool suspended, string expected) =>
        Assert.Equal(expected, EngineLogic.TrayTooltip("KAOS Manager", "Main", errors, suspended));

    [Fact]
    public void The_suspend_note_says_what_happened() =>
        Assert.Equal(("Hotkeys disabled", "Hotkeys enabled"), (EngineLogic.SuspendNote(true), EngineLogic.SuspendNote(false)));

    // ## Restoring client positions

    private static readonly WindowPlacement Saved = new(100, 50, 1280, 720, false);

    [Theory]
    [InlineData(true, false, true, true)]
    [InlineData(false, false, true, false)]  // the profile doesn't restore positions
    [InlineData(true, true, true, false)]    // at character select
    [InlineData(true, false, false, false)]  // nothing saved
    public void A_client_goes_back_to_its_saved_position_only_when_the_profile_restores_them(bool restore, bool characterSelect, bool hasSaved, bool moves)
    {
        var own = hasSaved ? new CharacterSettings { Window = Saved } : new CharacterSettings();
        var placement = EngineLogic.RestorePlacement(new ClientSettings { RestorePositions = restore }, characterSelect, own);
        Assert.Equal(moves ? Saved : null, placement);
    }

    [Fact]
    public void A_character_without_settings_stays_put() =>
        Assert.Null(EngineLogic.RestorePlacement(new ClientSettings { RestorePositions = true }, false, null));
}
