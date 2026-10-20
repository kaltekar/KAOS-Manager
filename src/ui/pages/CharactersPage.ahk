; Characters: one list of every character in the profile, and a details page per character
class CharactersPage extends SettingsPage {
    static Cols := [0, 150, 130, 140, 90] ; Character (fills the rest), Hotkey, Colors, Never minimize, Hidden

    Build() {
        G := this.G, B := Ui.C.Card
        this.Store := CharacterStore(this.App)
        this.Chars := [], this.Rows := [], this.Sel := "", this.View := "list", this.Loading := false
        L := this.LCtrls := [], D := this.DCtrls := []

        ;## List view
        this.Head := this.Own(Ui.Label(G, "Characters", , , 20, 600), L)
        this.ColorsRow := SettingsRow(this, L, Icons.palette, "Per-character colors", "Use each character's own border and name colors instead of the thumbnail defaults")
        this.ColorsToggle := this.ColorsRow.Add(Ui.Toggle(G, 0, (c) => this.SetCustomColors(c.Value)), 40, 20)
        this.Notice := this.Own(Ui.Label(G, "The Default profile is a template and can't be changed. Create or copy a profile to edit characters.", Ui.C.Text2, , 10), L)

        this.Search := this.Own(Ui.Field(G, "", (*) => this.Fill(), Ui.C.Back), L)
        SendMessage(0x1501, 1, StrPtr("Search characters"), this.Search) ; EM_SETCUEBANNER
        this.SearchIcon := this.Own(Ui.Glyph(G, Icons.search, Ui.C.Field, Ui.C.Text2, 11), L)
        this.BtnAdd := this.Own(Ui.IconButton(G, Icons.plus, "Add character", (*) => this.AddCharacter()), L)
        this.BtnAddOnline := this.Own(Ui.IconButton(G, Icons.user_plus, "Add logged-in characters", (*) => this.AddOnline()), L)
        this.BtnEdit := this.Own(Ui.IconButton(G, Icons.pencil, "Edit character", (*) => this.Selected() ? this.OpenDetails(this.Selected()) : 0), L)
        this.BtnRemove := this.Own(Ui.IconButton(G, Icons.trash, "Remove character", (*) => this.RemoveCharacter()), L)

        this.Headers := []
        for Name in ["Character", "Hotkey", "Colors", "Never minimize", "Hidden"]
            this.Headers.Push(this.Own(Ui.Label(G, Name, Ui.C.Text2, , 9), L))

        G.SetFont("s10 c" Ui.C.Text, Ui.FontName)
        LV := this.LV := this.Own(G.Add("ListView", "-Hdr -E0x200 -Multi +LV0x10020 NoSortHdr Background" Ui.C.List, ["Character", "Hotkey", "Colors", "Never minimize", "Hidden"]), L)
        Ui.Theme(LV.Hwnd, "DarkMode_Explorer")
        IL := DllCall("comctl32\ImageList_Create", "Int", 1, "Int", Ui.S(34), "UInt", 0x20, "Int", 1, "Int", 1, "Ptr") ; sets the row height
        SendMessage(0x1003, 1, IL, LV) ; LVM_SETIMAGELIST, LVSIL_SMALL
        Ui.Drawers[LV.Hwnd] := ObjBindMethod(this, "DrawRow")
        LV.OnEvent("DoubleClick", (lv, Row) => Row ? this.OpenDetails(this.Rows[Row]) : 0)
        this.Empty := this.Own(Ui.Label(G, "No characters match your search.", Ui.C.Text2, Ui.C.List, 10, , "Center"), L)

        ;## Details view
        this.Crumb := this.Own(Ui.Label(G, "Characters", Ui.C.Text2, , 20, 400, "+0x100"), D)
        this.Crumb.OnEvent("Click", (*) => this.ShowList())
        Ui.Tip(G, this.Crumb, "Back to all characters")
        this.Chevron := this.Own(Ui.Glyph(G, Icons.chevron_right, , Ui.C.Text2, 14), D)
        this.DName := this.Own(Ui.Label(G, "", , , 20, 600), D)
        this.DDot := this.Own(G.Add("Text"), D)
        Ui.Paint(this.DDot, (hdc, w, h, *) => (Ui.Fill(hdc, 0, 0, w, h, Ui.C.Back), Ui.Dot(hdc, w // 2, h // 2, Ui.S(4), IsObject(this.Sel) && this.Sel.Online ? Ui.C.Online : Ui.C.Offline)))
        this.DStatus := this.Own(Ui.Label(G, "", Ui.C.Text2, , 10), D)

        this.RHotkey := SettingsRow(this, D, Icons.keyboard, "Hotkey", "Brings this client to the front")
        this.HkClear := this.RHotkey.Add(Ui.IconButton(G, Icons.x, "Clear", (*) => this.SetHotkey(""), true, B), 32, 32)
        this.HkBtn := this.RHotkey.Add(Ui.IconButton(G, Icons.player_record, "Record a hotkey: press the key or mouse button", (*) => this.RecordHotkey(), false, B), 32, 32)
        this.HkField := this.RHotkey.Add(Ui.Field(G, "", (e, *) => this.Loading ? 0 : this.SetHotkey(Trim(e.Value), false)), 170, 32)

        this.ColorUi := Map()
        for Spec in [["Border", Icons.focus_2, "Active border color", "Border of this client's thumbnail while it's the active client"]
                   , ["Text", Icons.typography, "Name text color", ""]
                   , ["IABorder", Icons.border_outer, "Inactive border color", "Used when borders on inactive clients are turned on"]] {
            Key := Spec[1]
            Row := SettingsRow(this, D, Spec[2], Spec[3], Spec[4])
            Reset := Row.Add(Ui.IconButton(G, Icons.arrow_back_up, "Use the default color", ObjBindMethod(this, "SetColor", Key, ""), true, B), 32, 32)
            Hex := Row.Add(Ui.Field(G, "", ObjBindMethod(this, "ColorTyped", Key)), 110, 32)
            Sw := Row.Add(Ui.Swatch(G, "", ObjBindMethod(this, "PickColor", Key)), 32, 32)
            Ui.Tip(G, Sw, "Pick a color")
            this.ColorUi[Key] := { Row: Row, Hex: Hex, Swatch: Sw, Reset: Reset }
        }

        this.RNeverMin := SettingsRow(this, D, Icons.pin, "Never minimize", "Keep this client open and its preview live when inactive clients are minimized")
        this.NeverMinToggle := this.RNeverMin.Add(Ui.Toggle(G, 0, (c) => this.SetFlag("NeverMinimize", c.Value)), 40, 20)
        this.RHidden := SettingsRow(this, D, Icons.eye_off, "Hide thumbnail", "Don't show a thumbnail for this character")
        this.HiddenToggle := this.RHidden.Add(Ui.Toggle(G, 0, (c) => this.SetFlag("Hidden", c.Value)), 40, 20)
        this.RGroups := SettingsRow(this, D, Icons.arrows_shuffle, "Hotkey groups", "Groups are edited in the Hotkey groups section")
        this.GroupsText := this.RGroups.Add(Ui.Label(G, "", Ui.C.Text2, Ui.C.Card, 10, , "Right"), 300, 24)

        for c in L
            this.Ctrls.Push(c)
        for c in D
            this.Ctrls.Push(c)
    }

    Show(On) {
        for c in this.LCtrls
            c.Visible := On && this.View = "list"
        for c in this.DCtrls
            c.Visible := On && this.View = "details"
        if (On && this.View = "list")
            this.Empty.Visible := this.Rows.Length = 0, this.Notice.Visible := this.IsDefaultProfile
    }

    Layout(X, Y, W, H) {
        if (this.View = "details")
            return this.LayoutDetails(X, Y, W, H)

        Ui.Move(this.Head, X, Y, W, 40)
        y := this.ColorsRow.Layout(X, Y + 56, W) + 12
        Ui.Move(this.Notice, X, y, W, this.IsDefaultProfile ? 24 : 0)
        y += this.IsDefaultProfile ? 32 : 4

        Bx := X + W - 32
        for Btn in [this.BtnRemove, this.BtnEdit, this.BtnAddOnline, this.BtnAdd]
            Ui.Move(Btn, Bx, y, 32, 32), Bx -= 38
        Ui.MoveField(this.Search, X, y, Bx - X + 2, 32)
        Ui.Move(this.Search, X + 34, y + 6, Bx - X - 46, 20)
        Ui.Move(this.SearchIcon, X + 6, y + 4, 24, 24)
        y += 46

        ; Columns: the character column takes whatever the fixed ones leave
        Cols := CharactersPage.Cols.Clone(), Fixed := 0
        for i, c in Cols
            Fixed += c
        Cols[1] := Max(160, W - Fixed - 22)
        this.ColPx := []
        Hx := X
        for i, c in Cols {
            Ui.Move(this.Headers[i], Hx + (i = 1 ? 30 : 8), y, c - 8, 22)
            this.LV.ModifyCol(i, Ui.S(c))
            this.ColPx.Push(Ui.S(c))
            Hx += c
        }
        y += 26
        Ui.Move(this.LV, X, y, W, Y + H - y)
        Ui.Move(this.Empty, X, y + 40, W, 30)
        for c in this.LCtrls
            c.Redraw()
    }

    LayoutDetails(X, Y, W, H) {
        CrumbW := Ui.TextWidth("Characters", 20) + 6
        NameW := Min(Ui.TextWidth(this.Sel.Name, 20, 600) + 8, W - CrumbW - 200)
        Ui.Move(this.Crumb, X, Y, CrumbW, 40)
        Ui.Move(this.Chevron, X + CrumbW + 4, Y + 2, 24, 38)
        Nx := X + CrumbW + 34
        Ui.Move(this.DName, Nx, Y, NameW, 40)
        Ui.Move(this.DDot, Nx + NameW + 10, Y + 10, 16, 22)
        Ui.Move(this.DStatus, Nx + NameW + 28, Y + 8, 140, 26)
        y := Y + 60
        y := this.RHotkey.Layout(X, y, W) + 12
        for Key in ["Border", "Text", "IABorder"]
            y := this.ColorUi[Key].Row.Layout(X, y, W) + 4
        y := this.RNeverMin.Layout(X, y + 8, W) + 4
        y := this.RHidden.Layout(X, y, W) + 4
        this.RGroups.Layout(X, y, W)
        for c in this.DCtrls
            c.Redraw()
    }

    ProfileChanged() {
        this.View := "list"
    }

    Refresh() {
        this.Chars := this.Store.Load()
        this.ColorsToggle.Value := this.App.CustomColorsActive ? 1 : 0
        ReadOnly := this.IsDefaultProfile
        for c in [this.ColorsToggle, this.BtnAdd, this.BtnAddOnline, this.BtnRemove]
            c.Enabled := !ReadOnly
        this.Notice.Visible := ReadOnly && this.View = "list"
        if (this.View = "details") {
            Found := ""
            for c in this.Chars
                if (c.Name = this.Sel.Name)
                    Found := c
            if !Found
                this.View := "list"
            else
                this.Sel := Found, this.LoadDetails()
        }
        this.Fill()
    }

    ;## List

    Fill() {
        Query := Trim(this.Search.Value), Keep := this.Selected()
        this.Rows := []
        for c in this.Chars
            if (Query = "" || InStr(c.Name, Query) || InStr(c.Hotkey, Query))
                this.Rows.Push(c)
        this.LV.Opt("-Redraw")
        this.LV.Delete()
        for i, c in this.Rows {
            this.LV.Add(, c.Name, c.Hotkey)
            if (IsObject(Keep) && c.Name = Keep.Name)
                this.LV.Modify(i, "Select Focus Vis")
        }
        this.LV.Opt("+Redraw")
        this.Empty.Text := this.Chars.Length ? "No characters match your search." : "No characters yet. Add one, or add everyone who's logged in."
        this.Empty.Visible := this.View = "list" && this.Rows.Length = 0 && this.Win.Current == this
    }

    Selected() {
        Row := this.LV.GetNext(0)
        return Row ? this.Rows[Row] : ""
    }

    ; NM_CUSTOMDRAW for the list: every row is drawn here
    DrawRow(hLV, lParam) {
        Stage := NumGet(lParam, 3 * A_PtrSize, "UInt")
        if (Stage = 0x1) ; CDDS_PREPAINT
            return 0x20 ; CDRF_NOTIFYITEMDRAW
        if (Stage != 0x10001) ; CDDS_ITEMPREPAINT
            return 0
        hdc := NumGet(lParam, 4 * A_PtrSize, "Ptr"), Item := NumGet(lParam, 5 * A_PtrSize + 16, "UPtr")
        if (Item >= this.Rows.Length)
            return 0
        c := this.Rows[Item + 1]
        rc := Buffer(16, 0)
        DllCall("SendMessage", "Ptr", hLV, "UInt", 0x100E, "Ptr", Item, "Ptr", rc) ; LVM_GETITEMRECT, LVIR_BOUNDS
        L := NumGet(rc, 0, "Int"), T := NumGet(rc, 4, "Int"), R := NumGet(rc, 8, "Int"), B := NumGet(rc, 12, "Int")
        Sel := DllCall("SendMessage", "Ptr", hLV, "UInt", 0x102C, "Ptr", Item, "Ptr", 2) & 2 ; LVM_GETITEMSTATE, LVIS_SELECTED
        Ui.Fill(hdc, L, T, R, B, Sel ? Ui.C.ListSel : Ui.C.List)
        Ui.Fill(hdc, L, B - 1, R, B, Ui.C.ListLine)

        F := Ui.Font(Ui.FontName, 10), P := Ui.S(8), x := L, Cw := this.ColPx
        Main := c.Online ? Ui.C.Text : Ui.C.Text2
        Ui.Dot(hdc, x + Ui.S(16), (T + B) // 2, Ui.S(4), c.Online ? Ui.C.Online : Ui.C.Offline)
        Ui.Text(hdc, c.Name, x + Ui.S(30), T, x + Cw[1] - P, B, Main, F), x += Cw[1]
        Ui.Text(hdc, c.Hotkey = "" ? "None" : c.Hotkey, x + P, T, x + Cw[2] - P, B, c.Hotkey = "" ? Ui.C.Text2 : Main, F), x += Cw[2]
        if (c.Border != "" || c.Text != "" || c.IABorder != "") {
            s := Ui.S(16), sx := x + P, sy := (T + B - s) // 2
            for Hex in [c.Border, c.Text, c.IABorder] {
                if (Hex = "")
                    Ui.RoundBox(hdc, sx, sy, sx + s, sy + s, Ui.S(3), Ui.C.List, Ui.C.Offline)
                else
                    Ui.RoundBox(hdc, sx, sy, sx + s, sy + s, Ui.S(3), Hex, "555555")
                sx += s + Ui.S(5)
            }
        }
        else
            Ui.Text(hdc, "Default", x + P, T, x + Cw[3] - P, B, Ui.C.Text2, F)
        x += Cw[3]
        Ui.Text(hdc, c.NeverMinimize ? "Yes" : "", x + P, T, x + Cw[4] - P, B, Main, F), x += Cw[4]
        Ui.Text(hdc, c.Hidden ? "Yes" : "", x + P, T, x + Cw[5] - P, B, Main, F)
        return 4 ; CDRF_SKIPDEFAULT
    }

    AddCharacter() {
        Res := InputBox("Character name, exactly as it appears in the EVE window title", "Add character", "w340 h110")
        Name := Trim(Res.Value)
        if (Res.Result != "OK" || Name = "")
            return
        for c in this.Chars
            if (c.Name = Name)
                return this.OpenDetails(c)
        c := { Name: Name, Hotkey: "", Border: "", Text: "", IABorder: "", NeverMinimize: false, Hidden: false, Groups: [], Online: false, Stored: true }
        this.Chars.Push(c)
        this.Save()
        this.OpenDetails(c)
    }

    AddOnline() {
        n := 0
        for c in this.Chars
            if (c.Online && !c.Stored)
                c.Stored := true, n++
        if n
            this.Save(), this.Fill()
        else
            MsgBox("Everyone who's logged in is already in the list.", "Add logged-in characters", "Iconi")
    }

    RemoveCharacter() {
        if !(c := this.Selected())
            return
        Extra := c.Groups.Length ? " It's also removed from its hotkey groups." : ""
        if (MsgBox("Remove " c.Name " and all of its settings from this profile?" Extra, "Remove character", "YesNo Icon! Default2") != "Yes")
            return
        this.Store.Remove(this.Chars, c)
        this.Win.Changed()
        if c.Online ; logged-in characters stay listed, without settings
            this.Chars := this.Store.Load()
        this.Fill()
    }

    SetCustomColors(On) {
        this.App.CustomColorsActive := On
        this.Store.Changed()
        this.Win.Changed()
    }

    Save() {
        this.Store.Save(this.Chars)
        this.Win.Changed()
    }

    ;## Details

    OpenDetails(c) {
        this.Sel := c, this.View := "details"
        this.LoadDetails()
        this.Show(true)
        this.Win.Relayout()
        this.HkField.Focus()
    }

    ShowList() {
        this.View := "list"
        this.Fill()
        this.Show(true)
        this.Win.Relayout()
        this.LV.Focus()
    }

    LoadDetails() {
        c := this.Sel, this.Loading := true
        this.DName.Text := c.Name
        this.DStatus.Text := c.Online ? "Logged in" : "Not logged in"
        this.DDot.Redraw()
        this.HkField.Value := c.Hotkey
        for Key, u in this.ColorUi
            u.Hex.Value := c.%Key%, u.Swatch.Color := c.%Key%, u.Swatch.Redraw()
        this.NeverMinToggle.Value := c.NeverMinimize ? 1 : 0
        this.HiddenToggle.Value := c.Hidden ? 1 : 0
        Groups := ""
        for g in c.Groups
            Groups .= (Groups = "" ? "" : ", ") g.Group " (" Ordinal(g.Pos) ")"
        this.GroupsText.Text := Groups = "" ? "None" : Groups
        ReadOnly := this.IsDefaultProfile
        for Ctrl in [this.HkField, this.HkBtn, this.HkClear, this.NeverMinToggle, this.HiddenToggle]
            Ctrl.Enabled := !ReadOnly
        for Key, u in this.ColorUi
            u.Hex.Enabled := !ReadOnly, u.Swatch.Enabled := !ReadOnly, u.Reset.Enabled := !ReadOnly
        this.Loading := false

        Ordinal(n) => n ((Mod(n, 100) >= 11 && Mod(n, 100) <= 13) ? "th" : Mod(n, 10) = 1 ? "st" : Mod(n, 10) = 2 ? "nd" : Mod(n, 10) = 3 ? "rd" : "th")
    }

    SetHotkey(Key, UpdateField := true) {
        this.Sel.Hotkey := Key
        if UpdateField
            this.Loading := true, this.HkField.Value := Key, this.Loading := false
        this.Save()
    }

    RecordHotkey() {
        Old := this.Sel.Hotkey
        this.Loading := true, this.HkField.Value := "Press a key or mouse button…", this.Loading := false
        Ui.RecordHotkey((Key) => this.SetHotkey(Key = "" ? Old : Key))
    }

    SetColor(Key, Hex, *) {
        this.Sel.%Key% := Hex
        u := this.ColorUi[Key]
        u.Swatch.Color := Hex, u.Swatch.Redraw()
        this.Loading := true, u.Hex.Value := Hex, this.Loading := false
        this.Save()
    }

    ColorTyped(Key, Ed, *) {
        if this.Loading
            return
        v := Trim(Ed.Value, " #")
        if (v = "" || RegExMatch(v, "^[0-9A-Fa-f]{6}$")) {
            this.Sel.%Key% := StrLower(v)
            this.ColorUi[Key].Swatch.Color := StrLower(v), this.ColorUi[Key].Swatch.Redraw()
            this.Save()
        }
    }

    PickColor(Key, *) {
        if this.IsDefaultProfile
            return
        Hex := Ui.PickColor(this.G.Hwnd, this.Sel.%Key%)
        if (Hex != "")
            this.SetColor(Key, Hex)
    }

    SetFlag(Name, On) {
        this.Sel.%Name% := On ? true : false
        this.Save()
    }
}
