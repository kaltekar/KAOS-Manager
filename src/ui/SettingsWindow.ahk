; The settings window: profile bar at the top, sidebar of sections on the left and the selected
; section on the right. Each section is a SettingsPage subclass registered in Sections below.
class SettingsWindow {
    static Instance := "", AltLeft := false
    static SideW := 240, TopH := 56

    ; Sidebar layout: a one-element array is a heading, otherwise [page class, icon, title]
    static Sections := [
        ["This profile"],
        [CharactersPage, "users", "Characters"],
        [HotkeyGroupsPage, "arrows_shuffle", "Hotkey groups"],
        [HotkeysScopePage, "keyboard", "Hotkeys and scope"],
        [ThumbnailsPage, "photo", "Thumbnails"],
        [ThumbnailLayoutPage, "layout_dashboard", "Thumbnail layout"],
        [ClientBehaviorPage, "app_window", "Client behavior"],
        [PerformancePage, "gauge", "Performance"],
        ["All profiles"],
        [SuspendHotkeyPage, "player_pause", "Suspend hotkey"],
        [""],
        [AboutPage, "info_circle", "About"]
    ]

    ; Opens the window, or brings it to the front. PageTitle selects a section; Rect ([x, y, w, h] in
    ; pixels, client size) places a newly opened window, as when it reopens after a restart
    static Open(App, PageTitle := "", Rect := "") {
        if !IsObject(SettingsWindow.Instance)
            SettingsWindow.Instance := SettingsWindow(App, Rect)
        Win := SettingsWindow.Instance
        if (PageTitle != "")
            for Page in Win.Pages
                if (Page.Title = PageTitle)
                    Win.Select(Page)
        WinActivate("ahk_id " Win.Gui.Hwnd)
    }

    __New(App, Rect := "") {
        this.App := App
        if !App.HasProp("NeedRestart")
            App.NeedRestart := 0
        G := this.Gui := Gui("+Resize -DPIScale +OwnDialogs +MinSize" Ui.S(880) "x" Ui.S(640), SETTINGS_WINDOW_TITLE)
        Ui.Init(G)
        this.History := []
        Ui.OnBack := ObjBindMethod(this, "Back")
        G.OnEvent("Escape", (*) => this.Back())
        if !SettingsWindow.AltLeft {
            HotIf((*) => IsObject(SettingsWindow.Instance) && WinActive("ahk_id " SettingsWindow.Instance.Gui.Hwnd))
            Hotkey("!Left", (*) => SettingsWindow.Instance.Back())
            HotIf()
            SettingsWindow.AltLeft := true
        }

        ; Top bar
        this.Badge := Ui.Label(G, "ALT", Ui.C.Accent, , 11, 700)
        this.AppTitle := Ui.Label(G, APP_NAME, , , 10)
        this.ProfileIcon := Ui.Glyph(G, Icons.user_circle, , Ui.C.Text2, 14)
        this.ProfileDDL := G.Add("DDL", "Background" Ui.C.Field)
        Ui.DarkDDL(this.ProfileDDL)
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

        ; Notices are chips in the top bar, so they never take space from a section: unsaved thumbnail and
        ; client layouts (save or put back), and changes that need a restart
        this.Chips := [
            this.Chip("Thumbs", Icons.layout_grid, Ui.C.Accent, "Thumbnails moved", [
                [Icons.device_floppy, "Save the thumbnail positions and sizes", (*) => this.SaveLayout("Thumbs")],
                [Icons.arrow_back_up, "Put the thumbnails back where they were saved", (*) => this.RevertLayout("Thumbs")]]),
            this.Chip("Clients", Icons.app_window, Ui.C.Accent, "Clients moved", [
                [Icons.device_floppy, "Save the client positions", (*) => this.SaveLayout("Clients")],
                [Icons.arrow_back_up, "Put the clients back where they were saved", (*) => this.RevertLayout("Clients")]]),
            this.Chip("Restart", Icons.alert_triangle, Ui.C.Warn, "Restart to apply changes", [
                [Icons.refresh, "Some changes take effect after EVE-ALT restarts. Restart now", (*) => this.Restart()]])
        ]
        this.Moved := Map("Thumbs", false, "Clients", false)
        this.LayoutTimer := ObjBindMethod(this, "CheckLayouts")
        SetTimer(this.LayoutTimer, 1000)

        Ui.Stack(G)
        Ui.Sizers[G.Hwnd] := ObjBindMethod(this, "Layout") ; live while the edge is dragged, unlike G.OnEvent("Size")
        G.OnEvent("Close", (*) => this.Close())
        this.RefreshProfiles()
        this.Current := ""
        G.Show(SettingsWindow.OnScreen(Rect) ? Format("x{} y{} w{} h{}", Rect*) : "w" Ui.S(1040) " h" Ui.S(760))
        this.Select(this.Pages[1])
    }

    ; Top-bar notice: icon, text and buttons ([icon, tooltip, handler] each) on a card
    Chip(Key, Icon, IconHex, Str, Buttons) {
        G := this.Gui
        c := { Key: Key, Str: Str, Card: Ui.Card(G), Icon: Ui.Glyph(G, Icon, Ui.C.Card, IconHex, 11), Text: Ui.Label(G, Str, , Ui.C.Card, 9.5), Btns: [] }
        for b in Buttons
            c.Btns.Push(Ui.IconButton(G, b[1], b[2], b[3], true, Ui.C.Card))
        return c
    }

    ChipShown(c) => c.Key = "Restart" ? !!this.App.NeedRestart : this.Moved[c.Key]

    ; Every second while the window is open: shows or hides the moved-layout chips
    CheckLayouts() {
        try {
            t := this.App.ThumbnailLayoutChanged(), c := this.App.ClientLayoutChanged()
        } catch
            return
        if (t != this.Moved["Thumbs"] || c != this.Moved["Clients"]) {
            this.Moved["Thumbs"] := t, this.Moved["Clients"] := c
            this.Relayout()
        }
    }

    SaveLayout(Key) {
        if (Key = "Thumbs")
            this.App.Save_ThumbnailPossitions()
        else
            this.App.Client_Possitions()
        SetTimer(this.App.Save_Settings_Delay_Timer, -200)
        this.CheckLayouts()
        if IsObject(this.Current)
            this.Current.Refresh() ; character details show the saved thumbnail rectangle
    }

    RevertLayout(Key) {
        if (Key = "Thumbs")
            this.App.RevertThumbnailLayout()
        else
            this.App.RevertClientPositions()
        Sleep(150)
        this.CheckLayouts()
    }

    ; True when Rect holds four numbers and its top-left area is on a connected monitor
    static OnScreen(Rect) {
        if !(IsObject(Rect) && Rect.Length = 4)
            return false
        for v in Rect
            if !IsInteger(v)
                return false
        Pt := ((Rect[1] + 60) & 0xFFFFFFFF) | ((Rect[2] + 20) << 32)
        return DllCall("MonitorFromPoint", "Int64", Pt, "UInt", 0, "Ptr") != 0 ; MONITOR_DEFAULTTONULL
    }

    ; Saves, restarts EVE-ALT so every setting (and the active profile) takes effect, and reopens this
    ; window on the same section, at the same position and size
    Restart() {
        this.App.SaveJsonToFile()
        WinGetPos(&x, &y, , , "ahk_id " this.Gui.Hwnd)
        this.Gui.GetClientPos(, , &w, &h)
        Args := Format(' /settings "{}" {} {} {} {}', this.Current.Title, x, y, w, h)
        Run(A_IsCompiled ? '"' A_ScriptFullPath '" /restart' Args : '"' A_AhkPath '" /restart "' A_ScriptFullPath '"' Args, A_WorkingDir)
        ExitApp()
    }

    ; Selects a section from the sidebar; the section left is remembered for Back()
    Select(Page, *) {
        if (this.Current == Page)
            return
        if IsObject(this.Current)
            this.History.Push(this.Current)
        this.ShowPage(Page)
    }

    ; Back: a details view returns to its list first, otherwise the previously visited section opens.
    ; Bound to the back buttons, Esc, Alt+Left and the mouse back button
    Back(*) {
        if (IsObject(this.Current) && this.Current.Back())
            return
        if this.History.Length
            this.ShowPage(this.History.Pop())
    }

    ShowPage(Page) {
        if IsObject(this.Current)
            this.Current.Show(false), this.Current.Nav.Spec.Selected := false, this.Current.Nav.Redraw()
        this.Current := Page
        Page.Nav.Spec.Selected := true, Page.Nav.Redraw()
        Page.ScrollY := 0
        Page.Refresh()
        this.Relayout()
        Page.Show(true)
    }

    Relayout() {
        this.Gui.GetClientPos(, , &w, &h)
        this.Layout(w, h)
    }

    ; w and h are pixels; everything below is placed in layout units
    Layout(w, h) {
        W := Ui.Units(w), H := Ui.Units(h), TopH := SettingsWindow.TopH, SideW := SettingsWindow.SideW

        Ui.Move(this.Badge, 18, 14, 34, 28)
        Ui.Move(this.AppTitle, 56, 14, 220, 28)
        x := W - 16 - 32
        for Btn in [this.BtnDelete, this.BtnCopy, this.BtnNew]
            Ui.Move(Btn, x, 12, 32, 32), x -= 38
        Ui.Move(this.ProfileDDL, x - 214, 15, 220, 300)
        Ui.Move(this.ProfileIcon, x - 246, 12, 28, 32)
        ; Chips right to left from the profile picker; without room for all, they drop their text
        Shown := [], Room := x - 246 - 16 - 290, Full := 0
        for c in this.Chips {
            Vis := this.ChipShown(c)
            for Ctrl in [c.Card, c.Icon, c.Text, c.Btns*]
                Ctrl.Visible := Vis
            if Vis
                Shown.Push(c), Full += Ui.TextWidth(c.Str, 9.5) + 52 + 34 * c.Btns.Length
        }
        Short := Full + 10 * (Shown.Length - 1) > Room
        Cx := x - 246 - 16
        for c in Shown {
            Tw := Short ? 0 : Ui.TextWidth(c.Str, 9.5) + 12
            Bw := 36 + Tw + 34 * c.Btns.Length, Bx := Cx - Bw
            c.Text.Visible := !Short
            Ui.Move(c.Card, Bx, 10, Bw, 36)
            Ui.Move(c.Icon, Bx + 8, 11, 24, 34)
            if !Short
                Ui.Move(c.Text, Bx + 36, 14, Tw, 28)
            for i, b in c.Btns
                Ui.Move(b, Bx + 36 + Tw + 34 * (i - 1), 12, 32, 32)
            Cx := Bx - 10
        }
        Ui.Move(this.TopLine, 0, TopH - 1, W, 1)
        ; Repaint the whole top bar: moving its right-aligned controls otherwise leaves stale pixels behind
        rc := Buffer(16)
        NumPut("Int", 0, "Int", 0, "Int", w, "Int", Ui.S(TopH), rc)
        DllCall("RedrawWindow", "Ptr", this.Gui.Hwnd, "Ptr", rc, "Ptr", 0, "UInt", 0x485) ; RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW

        y := TopH + 6
        for Item in this.SideItems {
            if (Item.Type = "Text")
                Ui.Move(Item, 22, y + 8, SideW - 30, 24), y += 34
            else
                Ui.Move(Item, 8, y, SideW - 16, 38), y += 40
        }

        X := SideW + 16, Y := TopH + 18, CW := W - X - 12, CH := H - Y - 12
        if IsObject(this.Current) {
            this.Current.Rect := [X, Y, CW, CH]
            Ui.Move(this.Current.G, X, Y, CW, CH)
            this.Current.DoLayout()
        }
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

    ; The active profile changed: restart so it loads (hotkeys, thumbnails and client handling are set
    ; up from it at startup), reopening this window where it was
    AfterProfileChange() {
        this.Restart()
    }

    NewProfile(Copy) {
        Res := Ui.InputBox(Copy ? "Name for the copy of " this.App.LastUsedProfile : "Name for the new profile", Copy ? "Copy profile" : "New profile")
        Name := Trim(Res.Value)
        if (Res.Result != "OK" || Name = "")
            return
        if RegExMatch(Name, '[\\/:*?"<>|]') {
            Ui.MsgBox("A profile name can't contain any of these characters: \ / : * ? `" < > |", "New profile", "Icon!")
            return
        }
        if SettingsStore.NameTaken(this.App._JSON["_Profiles"], Name) {
            Ui.MsgBox(Name ".json" = SETTINGS_NAME ? Name " is the name of the app-wide settings file, so a profile can't use it."
                : "A profile named " Name " already exists.", "New profile", "Icon!")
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
        if (Ui.MsgBox("Delete the profile " Name "? This can't be undone.", "Delete profile", "YesNo Icon! Default2") != "Yes")
            return
        this.App._JSON["_Profiles"].Delete(Name)
        this.App.LastUsedProfile := "Default"
        this.AfterProfileChange()
    }

    Close() {
        SetTimer(this.LayoutTimer, 0)
        for Page in this.Pages
            Page.Destroy()
        for Hwnd in this.Gui
            if Ui.Drawers.Has(Hwnd)
                Ui.Drawers.Delete(Hwnd)
        Ui.Sizers.Delete(this.Gui.Hwnd)
        this.Gui.Destroy()
        SettingsWindow.Instance := "", Ui.OnBack := ""
        if (this.App.NeedRestart)
            Reload()
    }
}

; Base class for a settings section. Each page is a child window in the content area, so it clips and
; scrolls on its own. Layout(X, Y, W, H) places the controls (Y is already shifted by the scroll
; position) and returns the bottom of the content, or "" for pages that fit the window by design
class SettingsPage {
    __New(Win, Title, Icon) {
        this.Win := Win, this.App := Win.App, this.Title := Title, this.Icon := Icon, this.ScrollY := 0, this.Fits := false, this.Loading := false
        this.Loaders := [], this.Bound := [], this.ProfileScoped := false, this.Rect := [0, 0, 100, 100]
        G := this.G := Gui("-Caption -DPIScale +Parent" Win.Gui.Hwnd)
        Ui.Init(G)
        Ui.Theme(G.Hwnd, "DarkMode_Explorer") ; dark scrollbar
        Ui.Scrollers[G.Hwnd] := this
        G.OnEvent("Escape", (*) => Win.Back())
        this.Build()
        Ui.Stack(G)
    }

    IsDefaultProfile => this.App.LastUsedProfile = "Default"

    ; Shown at the rectangle the window laid out; a plain Show() would auto-size and center the page
    Show(On) {
        if !On
            return this.G.Hide()
        r := this.Rect
        this.G.Show("NA x" Ui.S(r[1]) " y" Ui.S(r[2]) " w" Ui.S(r[3]) " h" Ui.S(r[4]))
        this.DoLayout()
    }

    DoLayout() {
        this.G.GetClientPos(, , &w, &h)
        W := Ui.Units(w), H := Ui.Units(h)
        Bottom := this.Layout(0, -this.ScrollY, W - 16, H)
        this.Fits := Bottom = ""
        if this.Fits {
            ; A page that fits never scrolls, so a scroll position left over from another view is dropped
            if this.ScrollY {
                this.ScrollY := 0
                return this.DoLayout()
            }
            DllCall("ShowScrollBar", "Ptr", this.G.Hwnd, "Int", 1, "Int", false)
            return
        }
        ContentH := Bottom + this.ScrollY + 16
        MaxY := Max(0, ContentH - H)
        if (this.ScrollY > MaxY) {
            this.ScrollY := MaxY
            return this.DoLayout()
        }
        si := Buffer(28, 0)
        NumPut("UInt", 28, "UInt", 0x7, "Int", 0, "Int", Ui.S(ContentH), "UInt", Ui.S(H), "Int", Ui.S(this.ScrollY), si) ; SIF_RANGE | SIF_PAGE | SIF_POS
        DllCall("SetScrollInfo", "Ptr", this.G.Hwnd, "Int", 1, "Ptr", si, "Int", true)
        DllCall("ShowScrollBar", "Ptr", this.G.Hwnd, "Int", 1, "Int", ContentH > H)
    }

    ; Places a list at Top and gives it the rest of the page's height (H, as passed to Layout), so only
    ; the list scrolls. Returns "" (the page fits), or, when the window is too short for even MinH, the
    ; list's bottom so the page scrolls instead. The page bottom comes from H and the scroll position,
    ; not from Layout's Y: variable names ignore case, so layouts that track "y" overwrite Y
    ListToBottom(LV, X, Top, W, H, MinH := 110) {
        ListH := H - this.ScrollY - Top
        if (ListH >= MinH) {
            Ui.Move(LV, X, Top, W, ListH)
            return ""
        }
        Ui.Move(LV, X, Top, W, MinH)
        return Top + MinH
    }

    ; Mouse wheel and scrollbar messages for this page
    OnScroll(Msg, wParam) {
        if this.Fits ; for example the mouse wheel passed up from a list that is already at its end
            return
        Old := this.ScrollY
        if (Msg = 0x20A) { ; WM_MOUSEWHEEL
            Delta := (wParam >> 16) & 0xFFFF
            Delta := Delta > 0x7FFF ? Delta - 0x10000 : Delta
            this.ScrollY -= Delta / 120 * 60
        }
        else { ; WM_VSCROLL
            switch wParam & 0xFFFF {
                case 0: this.ScrollY -= 40
                case 1: this.ScrollY += 40
                case 2: this.ScrollY -= 300
                case 3: this.ScrollY += 300
                case 5: this.ScrollY := Ui.Units((wParam >> 16) & 0xFFFF)
                case 6: this.ScrollY := 0
                case 7: this.ScrollY := 100000
            }
        }
        this.ScrollY := Max(0, this.ScrollY)
        if (this.ScrollY != Old)
            this.DoLayout()
    }

    ; Page heading with an optional "all profiles" badge. Returns the y below it
    AddHeader(AllProfiles := false) {
        this.HeadLabel := Ui.Label(this.G, this.Title, , , 20, 600)
        this.HeadBadge := AllProfiles ? Ui.Badge(this.G, "all profiles") : ""
    }

    LayoutHeader(X, Y, W) {
        TW := Ui.TextWidth(this.Title, 20, 600) + 8
        Ui.Move(this.HeadLabel, X, Y, TW, 40)
        if IsObject(this.HeadBadge)
            Ui.Move(this.HeadBadge, X + TW + 8, Y + 11, Ui.TextWidth("all profiles", 8) + 14, 20)
        return Y + 56
    }

    ; Stores a setting through the app's property, saves shortly, and flags a restart when needed
    Set(Prop, Value, Restart := true) {
        if this.Loading
            return
        this.App.%Prop% := Value
        this.Saved(Restart)
    }

    ; Same for map-valued settings such as ThumbnailStartLocation["x"]
    SetKey(Prop, Key, Value, Restart := true) {
        if this.Loading
            return
        this.App.%Prop%[Key] := Value
        this.Saved(Restart)
    }

    Saved(Restart) {
        if Restart
            this.App.NeedRestart := 1
        SetTimer(this.App.Save_Settings_Delay_Timer, -200)
        this.AfterSet()
        this.Win.Changed()
    }

    ; Called after any setting on this page changed
    AfterSet() {
    }

    ;## Bindings: controls tied to an app property, loaded by Refresh().
    ;## Prop is a property name, or [Prop, Key] for map-valued settings

    GetSetting(Prop) => IsObject(Prop) ? this.App.%Prop[1]%[Prop[2]] : this.App.%Prop%
    StoreSetting(Prop, Value, Restart) => IsObject(Prop) ? this.SetKey(Prop[1], Prop[2], Value, Restart) : this.Set(Prop, Value, Restart)

    BindToggle(Row, Prop, Restart := true, OnChange := "") {
        t := Row.Add(Ui.Toggle(this.G, 0, (c) => (this.StoreSetting(Prop, c.Value ? 1 : 0, Restart), IsObject(OnChange) ? OnChange(c.Value) : 0)), 40, 20)
        this.Loaders.Push(() => this.Put(t, this.GetSetting(Prop) ? 1 : 0))
        this.Bound.Push(t)
        return t
    }

    ; Whole-number field. Values below MinValue or not numbers aren't stored
    BindNumber(Row, Prop, W := 64, Restart := true, MinValue := 0) {
        f := Row.Add(Ui.Field(this.G, "", (e, *) => IsInteger(Trim(e.Value)) && Trim(e.Value) >= MinValue ? this.StoreSetting(Prop, Trim(e.Value) + 0, Restart) : 0), W, 32)
        this.Loaders.Push(() => this.Put(f, this.GetSetting(Prop)))
        this.Bound.Push(f)
        return f
    }

    BindText(Row, Prop, W := 170, Restart := true) {
        f := Row.Add(Ui.Field(this.G, "", (e, *) => Trim(e.Value) != "" ? this.StoreSetting(Prop, Trim(e.Value), Restart) : 0), W, 32)
        this.Loaders.Push(() => this.Put(f, this.GetSetting(Prop)))
        this.Bound.Push(f)
        return f
    }

    ; Hex field with a swatch that opens the color picker. Adds the field first (it ends up on the right)
    BindColor(Row, Prop, Restart := true) {
        f := Row.Add(Ui.Field(this.G, "", (e, *) => SetHex(Trim(e.Value, " #"), false)), 90, 32)
        s := Row.Add(Ui.Swatch(this.G, "", (*) => (Hex := Ui.PickColor(this.G.Hwnd, s.Color)) != "" ? SetHex(Hex, true) : 0), 32, 32)
        Ui.Tip(this.G, s, "Pick a color")
        this.Loaders.Push(() => (this.Put(f, this.GetSetting(Prop)), s.Color := this.GetSetting(Prop), s.Redraw()))
        this.Bound.Push(f, s)
        return f

        SetHex(Hex, UpdateField) {
            if (this.Loading || !RegExMatch(Hex, "^[0-9A-Fa-f]{6}$"))
                return
            s.Color := StrLower(Hex), s.Redraw()
            if UpdateField
                this.Put(f, StrLower(Hex))
            this.StoreSetting(Prop, StrLower(Hex), Restart)
        }
    }

    ; Small caption inside a row, such as "px" or "Left"
    RowCaption(Row, Str, W := 30) => Row.Add(Ui.Label(this.G, Str, Ui.C.Text2, Ui.C.Card, 10, , "Right"), W, 24)

    ; Sets a control's value without triggering this page's change handlers
    Put(Ctrl, Value) {
        this.Loading := true
        Ctrl.Value := Value
        if Ctrl.HasProp("Spec")
            Ctrl.Redraw()
        this.Loading := false
    }

    ; Disables the given controls when the Default profile (a read-only template) is active
    ReadOnly(Ctrls) {
        for c in Ctrls
            c.Enabled := !this.IsDefaultProfile
    }

    Destroy() {
        for Hwnd in this.G
            if Ui.Drawers.Has(Hwnd)
                Ui.Drawers.Delete(Hwnd)
        Ui.Scrollers.Delete(this.G.Hwnd)
    }

    ; Loads every bound control; profile pages are read-only on the Default profile
    Refresh() {
        for Load in this.Loaders
            Load()
        if this.ProfileScoped
            this.ReadOnly(this.Bound)
        this.AfterSet()
    }

    ; Returns true when the page handled Back itself (for example by leaving a details view)
    Back() {
        return false
    }

    Build() {
    }
    Layout(X, Y, W, H) {
    }
    ProfileChanged() {
    }
}

; A card with an icon, a title, an optional description and controls on the right.
; Icon "" makes an indented sub-row without an icon
class SettingsRow {
    __New(Page, Icon, Title, Sub := "", List := "") {
        G := Page.G, this.Right := [], this.Page := Page, this.List := List
        this.Card := this.Own(Ui.Card(G))
        this.Icon := Icon = "" ? "" : this.Own(Ui.Glyph(G, Icon, Ui.C.Card))
        this.Title := this.Own(Ui.Label(G, Title, , Ui.C.Card, 10.5))
        this.Sub := Sub = "" ? "" : this.Own(Ui.Label(G, Sub, Ui.C.Text2, Ui.C.Card, 9, , "+0x4000"))
    }

    Own(Ctrl) {
        if IsObject(this.List) {
            this.List.Push(Ctrl)
            if Ctrl.HasProp("Frame")
                this.List.Push(Ctrl.Frame)
        }
        return Ctrl
    }

    Height => this.Sub = "" ? 60 : 70

    ; Adds a control on the right; rows lay them out right to left in the order added
    Add(Ctrl, W, H) {
        this.Right.Push({ Ctrl: Ctrl, W: W, H: H })
        return this.Own(Ctrl)
    }

    Layout(X, Y, W) {
        H := this.Height, Rx := X + W - 16
        for r in this.Right {
            Rx -= r.W
            if r.Ctrl.HasProp("Frame")
                Ui.MoveField(r.Ctrl, Rx, Y + (H - r.H) / 2, r.W, r.H)
            else
                Ui.Move(r.Ctrl, Rx, Y + (H - r.H) / 2, r.W, r.H), r.Ctrl.Redraw()
            Rx -= 8
        }
        Ui.Move(this.Card, X, Y, W, H), this.Card.Redraw()
        if IsObject(this.Icon)
            Ui.Move(this.Icon, X + 14, Y + 1, 30, H - 2), this.Icon.Redraw() ; inset so it doesn't cover the card border
        Tx := X + 56, Tw := Rx - Tx - 8
        if (this.Sub = "")
            Ui.Move(this.Title, Tx, Y + 1, Tw, H - 2)
        else
            Ui.Move(this.Title, Tx, Y + 12, Tw, 24), Ui.Move(this.Sub, Tx, Y + 36, Tw, 20)
        return Y + H
    }
}
