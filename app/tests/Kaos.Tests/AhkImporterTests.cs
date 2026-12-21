using System.Text.Json.Nodes;
using Kaos.Core.Hotkeys;
using Kaos.Core.Import;
using Kaos.Core.Settings;

namespace Kaos.Tests;

/// <summary>The AutoHotkey version's profiles converted to the new format. All characters are made up.</summary>
public sealed class AhkImporterTests : IDisposable
{
    // A profile as the AHK version writes it, with a value of each kind and the forms its JSON library uses
    // (numbers as text, 0/1 for on/off, colors with and without #)
    private const string FullProfile = """
    {
        "Client Settings": {
            "MinimizeInactiveClients": 1,
            "Minimize_Delay": "250",
            "AlwaysMaximize": false,
            "TrackClientPossitions": true,
            "Dont_Minimize_Clients": ["Vela Anstar", "Example Name1", " "]
        },
        "Thumbnail Settings": {
            "ShowThumbnailTextOverlay": true,
            "ThumbnailTextColor": "#a0b0c0",
            "ThumbnailTextSize": "14",
            "ThumbnailTextPosition": "BottomRight",
            "ThumbnailTextFont": "Segoe UI\n",
            "ThumbnailTextMargins": { "x": 7, "y": "9" },
            "ShowClientHighlightBorder": 1,
            "ClientHighligtColor": "0x00FF00",
            "ClientHighligtBorderthickness": "3",
            "HideThumbnailsOnLostFocus": "1",
            "ThumbnailOpacity": 65,
            "ShowThumbnailsAlwaysOnTop": 0,
            "ShowAllColoredBorders": 1,
            "InactiveClientBorderthickness": 5,
            "InactiveClientBorderColor": "12, 34, 56",
            "PauseLivePreviews": true,
            "ThumbnailStartLocation": { "x": -40, "y": 30, "width": 320, "height": "180" },
            "ThumbnailBackgroundColor": "rgb(1, 2, 3)",
            "ThumbnailSnap": 0,
            "ThumbnailSnap_Distance": 35,
            "ThumbnailMinimumSize": { "width": 60, "height": 40 }
        },
        "Hotkey Settings": { "Global_Hotkeys": 1 },
        "Hotkeys": [
            { "Vela Anstar": "F1" },
            { "Korin Dask": "^F2" },
            { "Mira Solen": "" },
            { "Example Name1": "1" }
        ],
        "Thumbnail Positions": {
            "Vela Anstar": { "x": 100, "y": "-200", "width": 300, "height": 170 }
        },
        "Client Possitions": {
            "Korin Dask": { "x": 0, "y": 0, "width": 1920, "height": 1080, "IsMaximized": "1" },
            "Mira Solen": { "x": 10, "y": 20, "width": 1280, "height": 720, "IsMaximized": 0 }
        },
        "Thumbnail Visibility": { "Tavik Orr": 1 },
        "Hotkey Groups": {
            "Haulers": { "Characters": ["Korin Dask", "Mira Solen", "korin dask"], "ForwardsHotkey": "F21", "BackwardsHotkey": "+F21" },
            "Scouts": { "Characters": ["Tavik Orr"], "ForwardsHotkey": "", "BackwardsHotkey": "" }
        },
        "Custom Colors": {
            "cColorActive": "1",
            "cColors": {
                "CharNames": ["Example Char", "Vela Anstar", "Korin Dask"],
                "TextColor": ["FFFFFF", "ff0000", ""],
                "Bordercolor": ["FFFFFF", "", "#0000FF"],
                "IABordercolor": ["FFFFFF", "00FF00"]
            }
        }
    }
    """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "KaosAhkTests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private static Profile Convert(string json, out IReadOnlyList<string> notes)
    {
        var result = AhkImporter.ConvertProfile("Test", json);
        Assert.Null(result.Error);
        Assert.NotNull(result.Profile);
        Assert.Empty(result.Profile.Validate());
        notes = result.Notes;
        return result.Profile;
    }

    private static Profile Convert(string json) => Convert(json, out _);

    // ## Profile settings

    [Fact]
    public void Client_and_thumbnail_settings_are_converted()
    {
        var p = Convert(FullProfile, out var notes);

        Assert.True(p.Clients.MinimizeInactive);
        Assert.Equal(250, p.Clients.MinimizeDelayMs);
        Assert.False(p.Clients.AlwaysMaximize);
        Assert.True(p.Clients.RestorePositions);

        var t = p.Thumbnails;
        Assert.Equal(65, t.Opacity);
        Assert.False(t.AlwaysOnTop);
        Assert.True(t.HideWhenEveUnfocused);
        Assert.True(t.PauseLivePreviews);
        Assert.Equal(new RgbColor(1, 2, 3), t.Background);
        Assert.Equal(new PixelPoint(-40, 30), t.NewThumbnail);
        // The only saved thumbnail's size is shared (the new thumbnail's, 320 x 180, isn't used)
        Assert.Equal(new PixelSize(300, 170), t.Size);
        Assert.Equal(new PixelSize(60, 40), t.MinimumSize);
        Assert.False(t.Snap);
        Assert.Equal(35, t.SnapDistance);
        Assert.True(t.Label.Show);
        Assert.Equal("Segoe UI", t.Label.Font);
        Assert.Equal(14, t.Label.Size);
        Assert.Equal(RgbColor.Parse("#A0B0C0"), t.Label.Color);
        Assert.Equal(LabelPosition.BottomRight, t.Label.Position);
        Assert.Equal(new PixelPoint(7, 9), t.Label.Margin);
        Assert.True(t.ActiveBorder.Show);
        Assert.Equal(RgbColor.Parse("#00FF00"), t.ActiveBorder.Color);
        Assert.Equal(3, t.ActiveBorder.Thickness);
        Assert.True(t.InactiveBorder.Show);
        Assert.Equal(new RgbColor(12, 34, 56), t.InactiveBorder.Color);
        Assert.Equal(5, t.InactiveBorder.Thickness);
        Assert.Equal(RgbColor.Parse("#FF0000"), p.Character("Vela Anstar")!.Colors!.Label);
        Assert.Equal(HotkeyCondition.EveRunning, p.HotkeysWhen);
        Assert.Empty(notes);
    }

    [Fact]
    public void The_most_common_saved_thumbnail_size_is_shared_and_the_others_are_own_sizes()
    {
        var p = Convert("""
        {
            "Thumbnail Settings": { "ThumbnailStartLocation": { "x": 5, "y": 6, "width": 320, "height": 180 } },
            "Thumbnail Positions": {
                "Alt One": { "x": 0, "y": 0, "width": 200, "height": 100 },
                "Alt Two": { "x": 200, "y": 0, "width": 200, "height": 100 },
                "Big Alt": { "x": 400, "y": 0, "width": 400, "height": 225 }
            }
        }
        """);

        Assert.Equal(new PixelSize(200, 100), p.Thumbnails.Size);
        Assert.Equal(new PixelPoint(5, 6), p.Thumbnails.NewThumbnail);
        Assert.Null(p.Character("Alt One")!.ThumbnailSize);
        Assert.Null(p.Character("Alt Two")!.ThumbnailSize);
        Assert.Equal(new PixelPoint(400, 0), p.Character("Big Alt")!.Thumbnail);
        Assert.Equal(new PixelSize(400, 225), p.Character("Big Alt")!.ThumbnailSize);
    }

    [Fact]
    public void Without_saved_thumbnails_the_new_thumbnail_size_is_shared()
    {
        var p = Convert("""{ "Thumbnail Settings": { "ThumbnailStartLocation": { "x": 5, "y": 6, "width": 320, "height": 180 } } }""");

        Assert.Equal(new PixelSize(320, 180), p.Thumbnails.Size);
    }

    [Fact]
    public void Missing_settings_keep_the_defaults()
    {
        var p = Convert("""{ "Thumbnail Settings": {} }""", out var notes);

        Assert.Equal(SettingsJson.Serialize(new Profile()), SettingsJson.Serialize(p));
        Assert.Empty(notes);
    }

    [Fact]
    public void Global_hotkeys_off_means_hotkeys_work_while_eve_is_in_front()
    {
        var p = Convert("""{ "Thumbnail Settings": {}, "Hotkey Settings": { "Global_Hotkeys": 0 } }""");

        Assert.Equal(HotkeyCondition.EveActive, p.HotkeysWhen);
    }

    // ## Characters

    [Fact]
    public void Per_character_settings_are_joined_into_one_entry_each()
    {
        var p = Convert(FullProfile);

        var vela = p.Character("Vela Anstar")!;
        Assert.Equal(new PixelPoint(100, -200), vela.Thumbnail);
        Assert.Null(vela.ThumbnailSize);
        Assert.Null(vela.Window);
        Assert.True(vela.NeverMinimize);
        Assert.Equal(RgbColor.Parse("#FF0000"), vela.Colors!.Label);
        Assert.Null(vela.Colors.ActiveBorder);
        Assert.Equal(RgbColor.Parse("#00FF00"), vela.Colors.InactiveBorder);

        var korin = p.Character("Korin Dask")!;
        Assert.Equal(new WindowPlacement(0, 0, 1920, 1080, true), korin.Window);
        Assert.Null(korin.Colors!.Label);
        Assert.Equal(RgbColor.Parse("#0000FF"), korin.Colors.ActiveBorder);
        Assert.False(korin.NeverMinimize);

        // Listed with an empty hotkey: still one of the profile's characters
        var mira = p.Character("Mira Solen")!;
        Assert.Equal(new WindowPlacement(10, 20, 1280, 720, false), mira.Window);
        Assert.Null(mira.Colors);

        Assert.True(p.Character("Tavik Orr")!.Hidden);
    }

    [Fact]
    public void Characters_from_the_old_characters_page_or_with_their_own_settings_are_listed()
    {
        var p = Convert("""
            {
                "Thumbnail Settings": {},
                "Client Settings": { "Dont_Minimize_Clients": ["Stays Open"] },
                "Hotkeys": [ { "Vela Anstar": "F1" }, { "Mira Solen": "" } ],
                "Thumbnail Positions": {
                    "Vela Anstar": { "x": 1, "y": 2, "width": 300, "height": 170 },
                    "Only Moved": { "x": 1, "y": 2, "width": 300, "height": 170 }
                },
                "Client Possitions": { "Only Placed": { "x": 0, "y": 0, "width": 1920, "height": 1080, "IsMaximized": 0 } },
                "Thumbnail Visibility": { "Tavik Orr": 1 },
                "Hotkey Groups": { "Scouts": { "Characters": ["Group Member"], "ForwardsHotkey": "", "BackwardsHotkey": "" } }
            }
            """);

        // On the old Characters page (a hotkey, even an empty one), or with settings of their own
        Assert.True(p.Character("Vela Anstar")!.Listed);
        Assert.True(p.Character("Mira Solen")!.Listed);
        Assert.True(p.Character("Stays Open")!.Listed);
        Assert.True(p.Character("Tavik Orr")!.Listed);
        // Saved positions alone don't list a character, nor does a group
        Assert.False(p.Character("Only Moved")!.Listed);
        Assert.False(p.Character("Only Placed")!.Listed);
        Assert.Null(p.Character("Group Member"));
    }

    [Fact]
    public void The_examples_of_a_new_ahk_profile_are_left_out()
    {
        var p = Convert(FullProfile);

        Assert.DoesNotContain(p.Characters.Keys, n => n.StartsWith("Example", StringComparison.Ordinal));
        Assert.DoesNotContain(p.Bindings, b => b.Action is ActivateCharacterAction { Character: "Example Name1" });
        Assert.Equal(["Vela Anstar", "Korin Dask", "Mira Solen", "Tavik Orr"], p.Characters.Keys);
    }

    [Fact]
    public void Unreadable_character_values_are_left_out_with_a_note()
    {
        var p = Convert("""
        {
            "Thumbnail Settings": {},
            "Thumbnail Positions": { "Vela Anstar": { "x": "left", "y": 0, "width": 10, "height": 10 } },
            "Custom Colors": { "cColorActive": 1, "cColors": { "CharNames": ["Vela Anstar"], "TextColor": ["purple"], "Bordercolor": ["#123456"] } }
        }
        """, out var notes);

        var vela = p.Character("Vela Anstar")!;
        Assert.Null(vela.Thumbnail);
        Assert.Null(vela.Colors!.Label);
        Assert.Equal(RgbColor.Parse("#123456"), vela.Colors.ActiveBorder);
        Assert.Contains(notes, n => n.Contains("thumbnail position of Vela Anstar"));
        Assert.Contains(notes, n => n.Contains("\"purple\""));
    }

    [Theory]
    [InlineData("\"cColorActive\": 0,")]
    [InlineData("\"cColorActive\": \"0\",")]
    [InlineData("")]
    public void Character_colors_are_left_out_when_the_old_switch_for_them_was_off(string flag)
    {
        // They now always apply, so importing them would change how the thumbnails look
        var p = Convert($$"""
        {
            "Thumbnail Settings": {},
            "Thumbnail Visibility": { "Vela Anstar": 1 },
            "Custom Colors": { {{flag}} "cColors": { "CharNames": ["Vela Anstar"], "TextColor": ["#FF0000"], "Bordercolor": ["#123456"] } }
        }
        """, out var notes);

        Assert.Null(p.Character("Vela Anstar")!.Colors);
        Assert.Contains(notes, n => n.Contains("Per-character colors were switched off"));
    }

    // ## Groups and hotkeys

    [Fact]
    public void Groups_keep_their_members_in_order_and_their_hotkeys_become_cycle_bindings()
    {
        var p = Convert(FullProfile);

        Assert.Equal(["Haulers", "Scouts"], p.Groups.Select(g => g.Name));
        // The repeated member (another case) is dropped
        Assert.Equal(["Korin Dask", "Mira Solen"], p.Groups[0].Characters);
        Assert.Equal(["Tavik Orr"], p.Groups[1].Characters);

        var forward = Assert.Single(p.Bindings, b => b.Hotkey.ToString() == "F21");
        Assert.Equal(("Haulers", CycleDirection.Forward), (((CycleGroupAction)forward.Action).Group, ((CycleGroupAction)forward.Action).Direction));
        var back = Assert.Single(p.Bindings, b => b.Hotkey.ToString() == "Shift + F21");
        Assert.Equal(CycleDirection.Back, ((CycleGroupAction)back.Action).Direction);
        Assert.Null(forward.When);
    }

    [Fact]
    public void Character_hotkeys_become_activate_bindings()
    {
        var p = Convert(FullProfile);

        var bindings = p.Bindings.Where(b => b.Action is ActivateCharacterAction)
            .Select(b => (b.Hotkey.ToString(), ((ActivateCharacterAction)b.Action).Character));
        Assert.Equal([("F1", "Vela Anstar"), ("Ctrl + F2", "Korin Dask")], bindings);
    }

    [Fact]
    public void Group_names_that_differ_only_in_case_are_made_unique()
    {
        var p = Convert("""
        {
            "Thumbnail Settings": {},
            "Hotkey Groups": {
                "Miners": { "Characters": ["Jessa Quill"], "ForwardsHotkey": "F22" },
                "miners": { "Characters": ["Tavik Orr"], "ForwardsHotkey": "F23" }
            }
        }
        """, out var notes);

        Assert.Equal(["Miners", "miners (2)"], p.Groups.Select(g => g.Name));
        Assert.Equal("miners (2)", ((CycleGroupAction)p.Bindings[1].Action).Group);
        Assert.Contains(notes, n => n.Contains("two hotkey groups called \"miners\""));
    }

    [Fact]
    public void A_hotkey_used_twice_keeps_the_first_use_with_a_note()
    {
        var p = Convert("""
        {
            "Thumbnail Settings": {},
            "Hotkeys": [ { "Vela Anstar": "F5" }, { "Korin Dask": "F5" } ],
            "Hotkey Groups": { "Pair": { "Characters": ["Vela Anstar", "Korin Dask"], "ForwardsHotkey": "F5" } }
        }
        """, out var notes);

        var binding = Assert.Single(p.Bindings);
        Assert.IsType<CycleGroupAction>(binding.Action);
        Assert.Equal(2, notes.Count(n => n.Contains("F5 was used for both cycling the group Pair forward")));
    }

    [Fact]
    public void A_hotkey_that_cant_be_read_is_left_out_with_a_note()
    {
        var p = Convert("""
        {
            "Thumbnail Settings": {},
            "Hotkeys": [ { "Vela Anstar": "Joy1" }, { "Korin Dask": "sc029" }, { "Mira Solen": "F3" } ]
        }
        """, out var notes);

        var binding = Assert.Single(p.Bindings);
        Assert.Equal("F3", binding.Hotkey.ToString());
        Assert.Contains(notes, n => n.Contains("\"Joy1\" for switching to Vela Anstar"));
        Assert.Contains(notes, n => n.Contains("\"sc029\""));
        // The characters stay, without a hotkey
        Assert.NotNull(p.Character("Vela Anstar"));
    }

    [Theory]
    [InlineData("F21", "F21")]
    [InlineData("^F1", "Ctrl + F1")]
    [InlineData("!+a", "Alt + Shift + A")]
    [InlineData("#1", "Win + 1")]
    [InlineData("<^>!F5", "LeftCtrl + RightAlt + F5")]
    [InlineData(">+Numpad3", "RightShift + Numpad3")]
    [InlineData("ctrl & 1", "Ctrl + 1")]
    [InlineData("Xbutton1 & 1", "XButton1 + 1")]
    [InlineData("^XButton1 & 1", "Ctrl + XButton1 + 1")]
    [InlineData("LControl & RButton", "LeftCtrl + RightButton")]
    [InlineData("CapsLock & 3", "CapsLock + 3")]
    [InlineData("$F15", "F15")]
    [InlineData("NumpadDot", "NumpadDecimal")]
    [InlineData("NumpadMult", "NumpadMultiply")]
    [InlineData("PgUp", "PageUp")]
    [InlineData("AppsKey", "Menu")]
    [InlineData("Esc", "Escape")]
    [InlineData("MButton", "MiddleButton")]
    [InlineData("WheelDown", "WheelDown")]
    [InlineData("Browser_Back", "BrowserBack")]
    [InlineData("Media_Prev", "MediaPrevious")]
    [InlineData("vk41", "A")]
    [InlineData("vk3Asc027", "Vk3A")]
    public void Ahk_hotkey_text_converts(string ahk, string expected)
    {
        Assert.True(AhkHotkeys.TryConvert(ahk, out var hotkey, out var error), error);
        Assert.Equal(expected, hotkey.Hotkey.ToString());
        Assert.False(hotkey.AllowExtraModifiers);
    }

    [Fact]
    public void Tilde_is_dropped_with_a_note_and_star_becomes_extra_modifiers()
    {
        // The app never lets a key through to the game, so ~ can't be kept
        Assert.True(AhkHotkeys.TryConvert("~F13", out var passed, out _));
        Assert.Contains(passed.Notes, n => n.Contains("through to the game"));
        Assert.True(AhkHotkeys.TryConvert("*F14", out var wild, out _));
        Assert.True(wild.AllowExtraModifiers);
        Assert.Empty(wild.Notes);
        Assert.True(AhkHotkeys.TryConvert("~*^F16", out var both, out _));
        Assert.Equal("Ctrl + F16", both.Hotkey.ToString());
        Assert.True(both.AllowExtraModifiers);

        var p = Convert("""{ "Thumbnail Settings": {}, "Hotkeys": [ { "Vela Anstar": "~*F13" } ] }""");
        Assert.True(p.Bindings[0].AllowExtraModifiers);
        Assert.DoesNotContain("passThrough", SettingsJson.Serialize(p));
    }

    [Theory]
    [InlineData("NumpadEnd", "End", "number pad")]
    [InlineData("NumpadEnter", "Enter", "number pad")]
    [InlineData(";", "Semicolon", "US keyboard")]
    [InlineData("F1 Up", "F1", "released")]
    [InlineData("XButton2 & 4", "XButton2 + 4", "normal job")]
    public void Hotkeys_that_behave_differently_now_come_with_a_note(string ahk, string expected, string noteText)
    {
        Assert.True(AhkHotkeys.TryConvert(ahk, out var hotkey, out var error), error);
        Assert.Equal(expected, hotkey.Hotkey.ToString());
        Assert.Contains(hotkey.Notes, n => n.Contains(noteText));
    }

    [Fact]
    public void A_modifier_held_with_and_does_not_get_the_block_note()
    {
        Assert.True(AhkHotkeys.TryConvert("Shift & F1", out var hotkey, out _));
        Assert.Empty(hotkey.Notes);
        Assert.True(AhkHotkeys.TryConvert("~CapsLock & 2", out var passed, out _));
        Assert.Empty(passed.Notes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Joy1")]
    [InlineData("sc029")]
    [InlineData("^")]
    [InlineData("a & ")]
    [InlineData("ö")]
    [InlineData("^Ctrl")]
    [InlineData("^+")] // Ctrl and the + key, which has no name
    public void Hotkeys_that_cant_be_read_say_why(string ahk)
    {
        Assert.False(AhkHotkeys.TryConvert(ahk, out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    // ## Values out of range

    [Fact]
    public void Values_outside_the_limits_go_to_the_nearest_limit_with_a_note()
    {
        var p = Convert("""
        {
            "Client Settings": { "Minimize_Delay": 20000 },
            "Thumbnail Settings": {
                "ThumbnailOpacity": 150,
                "ThumbnailSnap_Distance": -5,
                "ThumbnailTextSize": 200,
                "ClientHighligtBorderthickness": 0,
                "InactiveClientBorderthickness": "80",
                "ThumbnailStartLocation": { "x": 0, "y": 0, "width": 0, "height": 100 },
                "ThumbnailMinimumSize": { "width": -3, "height": 20 }
            }
        }
        """, out var notes);

        Assert.Equal(10_000, p.Clients.MinimizeDelayMs);
        Assert.Equal(100, p.Thumbnails.Opacity);
        Assert.Equal(0, p.Thumbnails.SnapDistance);
        Assert.Equal(96, p.Thumbnails.Label.Size);
        Assert.Equal(1, p.Thumbnails.ActiveBorder.Thickness);
        Assert.Equal(50, p.Thumbnails.InactiveBorder.Thickness);
        Assert.Equal(1, p.Thumbnails.Size.W);
        Assert.Equal(1, p.Thumbnails.MinimumSize.W);
        Assert.Equal(8, notes.Count);
        Assert.Contains("The thumbnail opacity was 150; the new version allows 0 to 100, so it's 100.", notes);
    }

    [Fact]
    public void Values_that_arent_numbers_colors_or_positions_keep_the_default_with_a_note()
    {
        var p = Convert("""
        {
            "Thumbnail Settings": {
                "ThumbnailTextSize": "big",
                "ThumbnailTextColor": "not a color",
                "ThumbnailTextPosition": "Middle",
                "ThumbnailTextFont": " "
            }
        }
        """, out var notes);

        var defaults = new Profile().Thumbnails.Label;
        Assert.Equal(defaults.Size, p.Thumbnails.Label.Size);
        Assert.Equal(defaults.Color, p.Thumbnails.Label.Color);
        Assert.Equal(LabelPosition.TopLeft, p.Thumbnails.Label.Position);
        Assert.Equal(defaults.Font, p.Thumbnails.Label.Font);
        Assert.Equal(4, notes.Count);
    }

    [Fact]
    public void Text_that_isnt_a_profile_is_an_error()
    {
        Assert.NotNull(AhkImporter.ConvertProfile("Broken", "{ not json").Error);
        Assert.NotNull(AhkImporter.ConvertProfile("Other", """{ "name": "something else" }""").Error);
        Assert.Null(AhkImporter.ConvertProfile("Broken", "{ not json").Profile);
    }

    [Fact]
    public void Every_converted_profile_survives_a_save_and_load()
    {
        var p = Convert(FullProfile);

        var json = SettingsJson.Serialize(p);
        Assert.Equal(json, SettingsJson.Serialize(SettingsJson.DeserializeProfile(json)));
    }

    // ## App-wide settings

    [Fact]
    public void The_suspend_hotkey_becomes_an_app_wide_binding_that_always_works()
    {
        var app = AhkImporter.ConvertApp("""{ "global_Settings": { "Suspend_Hotkeys_Hotkey": "^!s", "LastUsedProfile": "Hauling" } }""");

        var binding = Assert.Single(app.Bindings);
        Assert.Equal("Ctrl + Alt + S", binding.Hotkey.ToString());
        Assert.IsType<ToggleSuspendAction>(binding.Action);
        Assert.Equal(HotkeyCondition.Always, binding.When);
        Assert.Equal("Hauling", app.LastProfile);
        Assert.Empty(new AppSettings { Bindings = [.. app.Bindings] }.Validate());
    }

    [Fact]
    public void No_suspend_hotkey_gives_no_app_wide_binding()
    {
        Assert.Empty(AhkImporter.ConvertApp("""{ "global_Settings": { "Suspend_Hotkeys_Hotkey": "", "LastUsedProfile": "Default" } }""").Bindings);

        var bad = AhkImporter.ConvertApp("""{ "global_Settings": { "Suspend_Hotkeys_Hotkey": "Joy3" } }""");
        Assert.Empty(bad.Bindings);
        Assert.Contains(bad.Notes, n => n.Contains("\"Joy3\""));
    }

    // ## Folders

    [Fact]
    public void A_folder_lists_its_profiles_and_the_app_wide_settings()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "Mining.json"), FullProfile);
        // The AHK version writes : as %3A in file names
        File.WriteAllText(Path.Combine(_folder, "Fleet%3A Main.json"), """{ "Thumbnail Settings": { "ThumbnailOpacity": 90 } }""");
        File.WriteAllText(Path.Combine(_folder, "Broken.json"), "{ \"Thumbnail Settings\": ");
        File.WriteAllText(Path.Combine(_folder, "Mining.json.bak"), FullProfile);
        // Before 1.4.0 the snap distance was app-wide; a profile without its own uses it
        File.WriteAllText(Path.Combine(_folder, AhkImporter.AppFileName), """
            { "global_Settings": { "Suspend_Hotkeys_Hotkey": "Pause", "LastUsedProfile": "Mining", "ThumbnailSnap_Distance": 44 } }
            """);

        var found = AhkImporter.ReadFolder(_folder);

        Assert.Null(found.Error);
        Assert.Equal(["Broken", "Fleet: Main", "Mining"], found.Profiles.Select(p => p.OldName));
        Assert.NotNull(found.Profiles[0].Error);
        var fleet = found.Profiles[1];
        Assert.Equal("Fleet- Main", fleet.Name);
        Assert.Contains(fleet.Notes, n => n.Contains("imported as \"Fleet- Main\""));
        Assert.Equal(90, fleet.Profile!.Thumbnails.Opacity);
        Assert.Equal(44, fleet.Profile.Thumbnails.SnapDistance);
        Assert.Equal(35, found.Profiles[2].Profile!.Thumbnails.SnapDistance);
        Assert.Equal("Pause", Assert.Single(found.App!.Bindings).Hotkey.ToString());
    }

    [Fact]
    public void Profiles_kept_inside_an_old_single_settings_file_are_found_too()
    {
        Directory.CreateDirectory(_folder);
        var single = new JsonObject
        {
            ["global_Settings"] = new JsonObject { ["Suspend_Hotkeys_Hotkey"] = "" },
            ["_Profiles"] = new JsonObject { ["Old One"] = JsonNode.Parse("""{ "Thumbnail Settings": { "ThumbnailOpacity": 30 } }""") },
        };
        File.WriteAllText(Path.Combine(_folder, AhkImporter.AppFileName), single.ToJsonString());

        var found = AhkImporter.ReadFolder(_folder);

        Assert.Equal(30, Assert.Single(found.Profiles).Profile!.Thumbnails.Opacity);
    }

    [Fact]
    public void A_missing_folder_says_so()
    {
        Assert.NotNull(AhkImporter.ReadFolder(_folder).Error);
    }

    [Theory]
    [InlineData("Plain", "Plain")]
    [InlineData("50%25 off", "50% off")]
    [InlineData("Trailing%2E", "Trailing.")]
    [InlineData("Not%zzcode", "Not%zzcode")]
    public void File_names_are_decoded_like_the_ahk_version(string fileName, string name)
    {
        Assert.Equal(name, AhkImporter.DecodeName(fileName));
    }
}
