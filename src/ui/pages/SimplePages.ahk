; Sections that are a plain column of settings rows

; Client behavior: minimizing, maximizing and saved positions for this profile
class ClientBehaviorPage extends SettingsPage {
    Build() {
        G := this.G, this.ProfileScoped := true
        this.AddHeader()
        this.Notice := Ui.Label(G, "The Default profile is a template and can't be changed. Create or copy a profile to edit client behavior.", Ui.C.Text2, , 10)

        r := this.RMin := SettingsRow(this, Icons.arrows_minimize, "Minimize inactive clients", "Characters set to never minimize stay open. Minimized clients show a frozen preview.")
        this.BindToggle(r, "MinimizeInactiveClients", false)
        r := this.RDelay := SettingsRow(this, "", "Delay before minimizing, in milliseconds")
        this.BindNumber(r, "Minimizeclients_Delay", 80, true, 50)
        r := this.RMax := SettingsRow(this, Icons.arrows_maximize, "Always maximize clients", "Keeps the overview from shifting when the PC is under heavy load")
        this.BindToggle(r, "AlwaysMaximize", false)

        r := this.RRestore := SettingsRow(this, Icons.map_pin, "Restore client positions", "Move clients back to their saved positions when they open")
        this.BindToggle(r, "TrackClientPossitions", false, (On) => TrayCheck("Restore Client Positions", On))
        this.BtnSaveClients := r.Add(Ui.IconButton(G, Icons.device_floppy, "Save the current client positions", (*) => this.SaveClientPositions(), false, Ui.C.Card), 32, 32)
        r := this.RThumbPos := SettingsRow(this, Icons.layout_grid, "Thumbnail positions", "Thumbnail positions are only kept when you save them")
        this.BtnSaveThumbs := r.Add(Ui.IconButton(G, Icons.device_floppy, "Save the current thumbnail positions", (*) => this.SaveThumbnailPositions(), false, Ui.C.Card), 32, 32)
        this.Bound.Push(this.BtnSaveClients, this.BtnSaveThumbs)
        this.Status := Ui.Label(G, "", Ui.C.Text2, , 10)
    }

    Refresh() {
        super.Refresh()
        this.Notice.Visible := this.IsDefaultProfile
        this.Status.Text := ""
    }

    SaveClientPositions() {
        this.App.Client_Possitions()
        this.Status.Text := "Client positions saved at " FormatTime(, "HH:mm:ss")
    }

    SaveThumbnailPositions() {
        this.App.Save_ThumbnailPossitions()
        this.Status.Text := "Thumbnail positions saved at " FormatTime(, "HH:mm:ss")
    }

    Layout(X, Y, W, H) {
        y := this.LayoutHeader(X, Y, W)
        if this.IsDefaultProfile
            Ui.Move(this.Notice, X, y - 10, W, 24), y += 22
        y := this.RMin.Layout(X, y, W) + 4
        y := this.RDelay.Layout(X, y, W) + 4
        y := this.RMax.Layout(X, y, W) + 12
        y := this.RRestore.Layout(X, y, W) + 4
        y := this.RThumbPos.Layout(X, y, W) + 8
        Ui.Move(this.Status, X, y, W, 24)
        return y + 24
    }
}

; Hotkeys and scope: when this profile's hotkeys work
class HotkeysScopePage extends SettingsPage {
    Build() {
        G := this.G, this.ProfileScoped := true
        this.AddHeader()
        this.Notice := Ui.Label(G, "The Default profile is a template and can't be changed. Create or copy a profile to edit the hotkey scope.", Ui.C.Text2, , 10)
        r := this.RScope := SettingsRow(this, Icons.world, "Hotkeys work", "Everywhere, or only while an EVE client is in front")
        this.Scope := r.Add(G.Add("DDL", "Background" Ui.C.Field, ["Everywhere", "Only while an EVE client is in front"]), 260, 30)
        Ui.DarkDDL(this.Scope)
        this.Scope.OnEvent("Change", (c, *) => this.Set("Global_Hotkeys", c.Value = 1 ? 1 : 0))
        this.Loaders.Push(() => this.Put(this.Scope, this.App.Global_Hotkeys ? 1 : 2))
        this.Bound.Push(this.Scope)

        this.RHelp := HotkeySyntaxRow(this)
    }

    Refresh() {
        super.Refresh()
        this.Notice.Visible := this.IsDefaultProfile
    }

    Layout(X, Y, W, H) {
        y := this.LayoutHeader(X, Y, W)
        if this.IsDefaultProfile
            Ui.Move(this.Notice, X, y - 10, W, 24), y += 22
        y := this.RScope.Layout(X, y, W) + 12
        return this.RHelp.Layout(X, y, W)
    }
}

; Suspend hotkey: app-wide, the same in every profile
class SuspendHotkeyPage extends SettingsPage {
    Build() {
        G := this.G
        this.AddHeader()
        r := this.RSuspend := SettingsRow(this, Icons.player_pause, "Suspend hotkeys", "Turns all EVE-ALT hotkeys off and back on, whichever profile is loaded")
        r.Add(Ui.IconButton(G, Icons.x, "Clear", (*) => this.SetSuspend(""), true, Ui.C.Card), 32, 32)
        r.Add(Ui.IconButton(G, Icons.player_record, "Record a hotkey: press the key or mouse button", (*) => this.RecordSuspend(), false, Ui.C.Card), 32, 32)
        this.SuspendField := r.Add(Ui.Field(G, "", (e, *) => this.Set("Suspend_Hotkeys_Hotkey", Trim(e.Value))), 170, 32)
        this.Loaders.Push(() => this.Put(this.SuspendField, this.App.Suspend_Hotkeys_Hotkey))
        SendMessage(0x1501, 1, StrPtr("Not set"), this.SuspendField) ; EM_SETCUEBANNER
        this.RHelp := HotkeySyntaxRow(this)
    }

    SetSuspend(Key) {
        this.Put(this.SuspendField, Key)
        this.Set("Suspend_Hotkeys_Hotkey", Key)
    }

    RecordSuspend() {
        Old := this.App.Suspend_Hotkeys_Hotkey
        this.Put(this.SuspendField, "Press a key or mouse button…")
        Ui.RecordHotkey((k) => this.SetSuspend(k = "" ? Old : k))
    }

    Layout(X, Y, W, H) {
        y := this.LayoutHeader(X, Y, W)
        y := this.RSuspend.Layout(X, y, W) + 12
        return this.RHelp.Layout(X, y, W)
    }
}

; How hotkeys are written, with a link to the AutoHotkey reference
HotkeySyntaxRow(Page) {
    r := SettingsRow(Page, Icons.help_circle, "Hotkey syntax", "Keys, mouse buttons and modifiers: ^ Ctrl, + Shift, ! Alt, # Win, * any modifiers. Example: ^F1")
    r.Add(Ui.IconButton(Page.G, Icons.external_link, "Open the AutoHotkey hotkey reference", (*) => Run("https://www.autohotkey.com/docs/v2/Hotkeys.htm"), true, Ui.C.Card), 32, 32)
    return r
}

; Thumbnail layout: where new thumbnails appear, minimum size, snapping and background color
class ThumbnailLayoutPage extends SettingsPage {
    Build() {
        this.ProfileScoped := true
        this.AddHeader()
        this.Notice := Ui.Label(this.G, "The Default profile is a template and can't be changed. Create or copy a profile to edit the thumbnail layout.", Ui.C.Text2, , 10)
        r := this.RNew := SettingsRow(this, Icons.square_plus, "New thumbnails", "Position and size of a thumbnail before you've saved one for it")
        for Key in ["height", "width", "y", "x"] {
            this.BindNumber(r, ["ThumbnailStartLocation", Key], 60, false, Key = "x" || Key = "y" ? -100000 : 1)
            this.RowCaption(r, StrUpper(SubStr(Key, 1, 1)), 18)
        }
        r := this.RMin := SettingsRow(this, Icons.dimensions, "Minimum size", "Thumbnails can't be resized below this")
        for Key in ["height", "width"] {
            this.BindNumber(r, ["ThumbnailMinimumSize", Key], 60, false, 1)
            this.RowCaption(r, StrUpper(SubStr(Key, 1, 1)), 18)
        }
        r := this.RSnap := SettingsRow(this, Icons.magnet, "Snap thumbnails together", "Thumbnails dragged within this distance line up with each other")
        this.BindToggle(r, "ThumbnailSnap", false)
        this.RowCaption(r, "px", 22)
        this.BindNumber(r, "ThumbnailSnap_Distance", 60, false, 1)
        r := this.RBg := SettingsRow(this, Icons.paint, "Background color", "Shown while a preview is paused or not available yet")
        this.BindColor(r, "ThumbnailBackgroundColor")
    }

    Refresh() {
        super.Refresh()
        this.Notice.Visible := this.IsDefaultProfile
    }

    Layout(X, Y, W, H) {
        y := this.LayoutHeader(X, Y, W)
        if this.IsDefaultProfile
            Ui.Move(this.Notice, X, y - 10, W, 24), y += 22
        y := this.RNew.Layout(X, y, W) + 4
        y := this.RMin.Layout(X, y, W) + 4
        y := this.RSnap.Layout(X, y, W) + 4
        return this.RBg.Layout(X, y, W)
    }
}

; Performance: options that trade features for lower CPU and GPU use
class PerformancePage extends SettingsPage {
    Build() {
        this.ProfileScoped := true
        this.AddHeader()
        this.Notice := Ui.Label(this.G, "The Default profile is a template and can't be changed. Create or copy a profile to edit performance options. The tray menu item still pauses live previews.", Ui.C.Text2, , 10)
        r := this.RPause := SettingsRow(this, Icons.player_pause, "Pause live previews", "Thumbnails stay clickable but stop showing the live client view. Saves about 0.5% GPU.")
        this.Pause := r.Add(Ui.Toggle(this.G, 0, (c) => this.SetPaused(c.Value)), 40, 20)
        this.Loaders.Push(() => this.Put(this.Pause, this.App.PauseLivePreviews ? 1 : 0))
        this.Bound.Push(this.Pause)
    }

    Refresh() {
        super.Refresh()
        this.Notice.Visible := this.IsDefaultProfile
    }

    ; Uses the same toggle as the tray menu item, so live previews pause right away
    SetPaused(On) {
        if (!!this.App.PauseLivePreviews != !!On)
            this.App.ToggleLivePreviews()
        TrayCheck("Pause Live Previews", On)
    }

    Layout(X, Y, W, H) {
        y := this.LayoutHeader(X, Y, W)
        if this.IsDefaultProfile
            Ui.Move(this.Notice, X, y - 10, W, 24), y += 22
        return this.RPause.Layout(X, y, W)
    }
}

; About: version, credits, license and where the settings live
class AboutPage extends SettingsPage {
    Build() {
        G := this.G
        this.Logo := G.Add("Picture", "w" Ui.S(64) " h" Ui.S(64) " Icon1", A_IsCompiled ? A_ScriptFullPath : A_ScriptDir "\Icon.ico")
        this.Name := Ui.Label(G, APP_NAME, , , 20, 600)
        this.Sub := Ui.Label(G, APP_SUBTITLE, Ui.C.Accent, , 11)
        this.Ver := Ui.Label(G, "Version " APP_VERSION, Ui.C.Text2, , 10)
        this.RFork := SettingsRow(this, Icons.git_fork, "An independent fork of EVE-X Preview by g0nzo83", "EVE-X Preview follows the approach of EVE-O Preview")
        this.RLicense := SettingsRow(this, Icons.license, "MIT License", "Icons by Tabler Icons (MIT, Paweł Kuna). See LICENSE and NOTICE for details.")
        r := this.RFile := SettingsRow(this, Icons.folder, "Settings file", " ")
        r2 := this.RProfiles := SettingsRow(this, Icons.folder_open, "Profiles folder", " ")
        r2.Add(Ui.IconButton(G, Icons.folder_open, "Open the profiles folder", (*) => Run('explorer.exe "' this.ProfilesPath() '"'), true, Ui.C.Card), 32, 32)
        r.Add(Ui.IconButton(G, Icons.folder_open, "Show the settings file in File Explorer", (*) => Run('explorer.exe /select,"' this.SettingsPath() '"'), true, Ui.C.Card), 32, 32)
    }

    SettingsPath() {
        Loop Files, SETTINGS_FILE
            return A_LoopFileFullPath
        return A_WorkingDir "\" SETTINGS_FILE
    }

    ProfilesPath() {
        Loop Files, PROFILES_DIR, "D"
            return A_LoopFileFullPath
        return A_WorkingDir "\" PROFILES_DIR
    }

    Refresh() {
        this.RProfiles.Sub.Text := this.ProfilesPath() "  (one file per profile, plus the settings file)"
        this.RFile.Sub.Text := this.SettingsPath()
    }

    Layout(X, Y, W, H) {
        Ui.Move(this.Logo, X, Y + 4, 64, 64)
        Ui.Move(this.Name, X + 84, Y, W - 90, 36)
        Ui.Move(this.Sub, X + 84, Y + 34, W - 90, 22)
        Ui.Move(this.Ver, X + 84, Y + 56, W - 90, 22)
        y := Y + 96
        y := this.RFork.Layout(X, y, W) + 4
        y := this.RLicense.Layout(X, y, W) + 4
        y := this.RFile.Layout(X, y, W) + 4
        return this.RProfiles.Layout(X, y, W)
    }
}

; Keeps a tray menu check mark in step with a setting changed in the settings window
TrayCheck(Item, On) {
    try On ? A_TrayMenu.Check(Item) : A_TrayMenu.Uncheck(Item)
}
