; The settings window: profile bar at the top, sidebar of sections on the left and the selected
; section on the right. Each section is a SettingsPage subclass registered in Sections below.
class SettingsWindow {
    static Instance := ""
    static SideW := 240, TopH := 56

    ; Sidebar layout: a one-element array is a heading, otherwise [page class, icon, title]
    static Sections := [
        ["This profile"],
        [CharactersPage, "users", "Characters"],
        [PlaceholderPage, "arrows_shuffle", "Hotkey groups"],
        [PlaceholderPage, "photo", "Thumbnails"],
        [PlaceholderPage, "app_window", "Client behavior"],
        ["All profiles"],
        [PlaceholderPage, "keyboard", "Hotkeys and scope"],
        [PlaceholderPage, "layout_dashboard", "Thumbnail layout"],
        [PlaceholderPage, "gauge", "Performance"],
        [""],
        [PlaceholderPage, "info_circle", "About"]
    ]

    static Open(App) {
        if IsObject(SettingsWindow.Instance) {
            WinActivate("ahk_id " SettingsWindow.Instance.Gui.Hwnd)
            return
        }
        SettingsWindow.Instance := SettingsWindow(App)
    }

    __New(App) {
        this.App := App
        if !App.HasProp("NeedRestart")
            App.NeedRestart := 0
        G := this.Gui := Gui("+Resize -DPIScale +OwnDialogs +MinSize" Ui.S(880) "x" Ui.S(640), SETTINGS_WINDOW_TITLE)
        Ui.Init(G)

        ; Top bar
        this.Badge := Ui.Label(G, "ALT", Ui.C.Accent, , 11, 700)
        this.AppTitle := Ui.Label(G, APP_NAME, , , 10)
        this.ProfileIcon := Ui.Glyph(G, Icons.user_circle, , Ui.C.Text2, 14)
        this.ProfileDDL := G.Add("DDL", "Background" Ui.C.Field)
        Ui.Theme(this.ProfileDDL.Hwnd, "DarkMode_CFD")
        Ui.Tip(G, this.ProfileDDL, "Active profile")
        this.ProfileDDL.OnEvent("Change", (*) => this.SwitchProfile(this.ProfileDDL.Text))
        this.BtnNew := Ui.IconButton(G, Icons.plus, "New profile", (*) => this.NewProfile(false))
        this.BtnCopy := Ui.IconButton(G, Icons.copy, "Copy profile", (*) => this.NewProfile(true))
        this.BtnDelete := Ui.IconButton(G, Icons.trash, "Delete profile", (*) => this.DeleteProfile())
        this.TopLine := G.Add("Text", "Background2D2D2D")

        ; Sidebar and pages
        this.SideItems := [], this.Pages := []
        for s in SettingsWindow.Sections {
            if (s.Length = 1) {
                this.SideItems.Push(Ui.Label(G, s[1], Ui.C.Text2, , 9))
                continue
            }
            Page := s[1](this, s[3], Icons.%s[2]%)
            Page.Nav := Ui.NavItem(G, Icons.%s[2]%, s[3], ObjBindMethod(this, "Select", Page))
            this.SideItems.Push(Page.Nav), this.Pages.Push(Page)
        }

        ; Restart banner
        this.BannerCard := Ui.Card(G)
        this.BannerIcon := Ui.Glyph(G, Icons.alert_triangle, Ui.C.Card, Ui.C.Warn, 13)
        this.BannerText := Ui.Label(G, "Some changes take effect after EVE-ALT restarts", , Ui.C.Card)
        this.BannerBtn := Ui.IconButton(G, Icons.refresh, "Restart EVE-ALT now", (*) => Reload(), false, Ui.C.Card)

        Ui.Stack(G)
        G.OnEvent("Size", (g, MinMax, w, h) => MinMax = -1 ? 0 : this.Layout(w, h))
        G.OnEvent("Close", (*) => this.Close())
        this.RefreshProfiles()
        this.Current := ""
        this.Select(this.Pages[1])
        G.Show("w" Ui.S(1040) " h" Ui.S(760))
    }

    Select(Page, *) {
        if (this.Current == Page)
            return
        if IsObject(this.Current)
            this.Current.Show(false), this.Current.Nav.Spec.Selected := false, this.Current.Nav.Redraw()
        this.Current := Page
        Page.Nav.Spec.Selected := true, Page.Nav.Redraw()
        Page.Refresh()
        Page.Show(true)
        this.Relayout()
    }

    Relayout() {
        this.Gui.GetClientPos(, , &w, &h)
        this.Layout(w, h)
    }

    ; w and h are pixels; everything below is placed in 96-DPI units
    Layout(w, h) {
        W := w * 96 / A_ScreenDPI, H := h * 96 / A_ScreenDPI, TopH := SettingsWindow.TopH, SideW := SettingsWindow.SideW

        Ui.Move(this.Badge, 18, 14, 34, 28)
        Ui.Move(this.AppTitle, 56, 14, 220, 28)
        x := W - 16 - 32
        for Btn in [this.BtnDelete, this.BtnCopy, this.BtnNew]
            Ui.Move(Btn, x, 12, 32, 32), x -= 38
        Ui.Move(this.ProfileDDL, x - 214, 15, 220, 300)
        Ui.Move(this.ProfileIcon, x - 246, 12, 28, 32)
        Ui.Move(this.TopLine, 0, TopH - 1, W, 1)

        y := TopH + 6
        for Item in this.SideItems {
            if (Item.Type = "Text")
                Ui.Move(Item, 22, y + 8, SideW - 30, 24), y += 34
            else
                Ui.Move(Item, 8, y, SideW - 16, 38), y += 40
        }

        Banner := this.App.NeedRestart ? 56 : 0
        for c in [this.BannerCard, this.BannerIcon, this.BannerText, this.BannerBtn]
            c.Visible := Banner > 0
        X := SideW + 16, Y := TopH + 18, CW := W - X - 28, CH := H - Y - 20 - Banner
        if Banner {
            By := H - 16 - 46
            Ui.Move(this.BannerCard, X, By, CW, 46)
            Ui.Move(this.BannerIcon, X + 14, By, 28, 46)
            Ui.Move(this.BannerText, X + 50, By + 8, CW - 120, 30)
            Ui.Move(this.BannerBtn, X + CW - 46, By + 7, 32, 32)
        }
        this.Current.Layout(X, Y, CW, CH)
        for c in [this.BannerCard, this.BannerIcon, this.BannerText, this.BannerBtn]
            c.Redraw()
    }

    ; Called by pages after a setting changed
    Changed() {
        this.Relayout()
    }

    ;## Profiles

    RefreshProfiles() {
        Names := []
        for Name in this.App._JSON["_Profiles"]
            Names.Push(Name)
        this.ProfileDDL.Delete()
        this.ProfileDDL.Add(Names)
        this.ProfileDDL.Choose(this.App.LastUsedProfile)
        this.BtnDelete.Enabled := this.App.LastUsedProfile != "Default"
        this.BtnCopy.Enabled := this.App.LastUsedProfile != "Default"
    }

    SwitchProfile(Name) {
        this.App.LastUsedProfile := Name
        this.AfterProfileChange()
    }

    AfterProfileChange() {
        this.App.NeedRestart := 1
        SetTimer(this.App.Save_Settings_Delay_Timer, -200)
        this.RefreshProfiles()
        for Page in this.Pages
            Page.ProfileChanged()
        this.Current.Refresh()
        this.Relayout()
    }

    NewProfile(Copy) {
        Res := InputBox(Copy ? "Name for the copy of " this.App.LastUsedProfile : "Name for the new profile", Copy ? "Copy profile" : "New profile", "w300 h110")
        Name := Trim(Res.Value)
        if (Res.Result != "OK" || Name = "")
            return
        if RegExMatch(Name, '[\\/:*?"<>|]') {
            MsgBox("A profile name can't contain any of these characters: \ / : * ? `" < > |", "New profile", "Icon!")
            return
        }
        if this.App._JSON["_Profiles"].Has(Name) {
            MsgBox("A profile named " Name " already exists.", "New profile", "Icon!")
            return
        }
        Source := Copy ? this.App._JSON["_Profiles"][this.App.LastUsedProfile] : this.App.default_JSON["_Profiles"]["Default"]
        this.App._JSON["_Profiles"][Name] := JSON.Load(JSON.Dump(Source)) ; deep copy
        this.App.LastUsedProfile := Name
        this.AfterProfileChange()
    }

    DeleteProfile() {
        Name := this.App.LastUsedProfile
        if (Name = "Default")
            return
        if (MsgBox("Delete the profile " Name "? This can't be undone.", "Delete profile", "YesNo Icon! Default2") != "Yes")
            return
        this.App._JSON["_Profiles"].Delete(Name)
        this.App.LastUsedProfile := "Default"
        this.AfterProfileChange()
    }

    Close() {
        for Hwnd in this.Gui
            if Ui.Drawers.Has(Hwnd)
                Ui.Drawers.Delete(Hwnd)
        this.Gui.Destroy()
        SettingsWindow.Instance := ""
        if (this.App.NeedRestart)
            Reload()
    }
}

; Base class for a settings section. Controls created through Own() are shown and hidden with the page
class SettingsPage {
    __New(Win, Title, Icon) {
        this.Win := Win, this.G := Win.Gui, this.App := Win.App, this.Title := Title, this.Icon := Icon
        this.Ctrls := []
        this.Build()
        this.Show(false)
    }

    Own(Ctrl, List := "") {
        (List = "" ? this.Ctrls : List).Push(Ctrl)
        if Ctrl.HasProp("Frame")
            (List = "" ? this.Ctrls : List).Push(Ctrl.Frame)
        return Ctrl
    }

    Show(On) {
        for c in this.Ctrls
            c.Visible := On
    }

    IsDefaultProfile => this.App.LastUsedProfile = "Default"

    Build() {
    }
    Layout(X, Y, W, H) {
    }
    Refresh() {
    }
    ProfileChanged() {
    }
}

; A card with an icon, a title, an optional description and controls on the right
class SettingsRow {
    __New(Page, List, Icon, Title, Sub := "") {
        G := Page.G, this.Right := []
        this.Card := Page.Own(Ui.Card(G), List)
        this.Icon := Page.Own(Ui.Glyph(G, Icon, Ui.C.Card), List)
        this.Title := Page.Own(Ui.Label(G, Title, , Ui.C.Card, 10.5), List)
        this.Sub := Sub = "" ? "" : Page.Own(Ui.Label(G, Sub, Ui.C.Text2, Ui.C.Card, 9, , "+0x4000"), List)
        this.Page := Page, this.List := List
    }

    Height => this.Sub = "" ? 60 : 70

    ; Adds a control on the right; rows lay them out right to left in the order added
    Add(Ctrl, W, H) {
        this.Right.Push({ Ctrl: Ctrl, W: W, H: H })
        return this.Page.Own(Ctrl, this.List)
    }

    Layout(X, Y, W) {
        H := this.Height, Rx := X + W - 16
        for r in this.Right {
            Rx -= r.W
            if r.Ctrl.HasProp("Frame")
                Ui.MoveField(r.Ctrl, Rx, Y + (H - r.H) / 2, r.W, r.H)
            else
                Ui.Move(r.Ctrl, Rx, Y + (H - r.H) / 2, r.W, r.H)
            Rx -= 8
        }
        Ui.Move(this.Card, X, Y, W, H)
        Ui.Move(this.Icon, X + 14, Y + 1, 30, H - 2) ; inset so it doesn't cover the card border
        Tw := Rx - (X + 56) - 8
        if (this.Sub = "")
            Ui.Move(this.Title, X + 56, Y + 1, Tw, H - 2)
        else
            Ui.Move(this.Title, X + 56, Y + 12, Tw, 24), Ui.Move(this.Sub, X + 56, Y + 36, Tw, 20)
        return Y + H
    }
}

; Sections that aren't built yet
class PlaceholderPage extends SettingsPage {
    Build() {
        this.Head := this.Own(Ui.Label(this.G, this.Title, , , 20, 600))
        this.Note := this.Own(Ui.Label(this.G, "This section moves here in the next step. Use the current settings window from the tray menu until then.", Ui.C.Text2, , 10))
    }
    Layout(X, Y, W, H) {
        Ui.Move(this.Head, X, Y, W, 40)
        Ui.Move(this.Note, X, Y + 50, W, 24)
    }
}
