; Hotkey groups: a list of groups, and a details page per group with its two hotkeys and cycle order
class HotkeyGroupsPage extends SettingsPage {
    Build() {
        G := this.G, B := Ui.C.Card
        this.View := "list", this.Sel := "", this.Names := [], this.Members := []
        L := this.LCtrls := [], D := this.DCtrls := []

        ;## List view
        this.Head := this.Own(Ui.Label(G, "Hotkey groups", , , 20, 600), L)
        this.Intro := this.Own(Ui.Label(G, "Each group cycles through its characters in order with a next and a previous hotkey. Characters who aren't logged in are skipped.", Ui.C.Text2, , 10, , "+0x4000"), L)
        this.Notice := this.Own(Ui.Label(G, "The Default profile is a template and can't be changed. Create or copy a profile to edit groups.", Ui.C.Text2, , 10), L)
        this.BtnNew := this.Own(Ui.IconButton(G, Icons.plus, "New group", (*) => this.NewGroup()), L)
        this.BtnEdit := this.Own(Ui.IconButton(G, Icons.pencil, "Edit group", (*) => this.Selected() != "" ? this.OpenDetails(this.Selected()) : 0), L)
        this.BtnDelete := this.Own(Ui.IconButton(G, Icons.trash, "Delete group", (*) => this.DeleteGroup()), L)
        this.Heads := []
        for Name in ["Group", "Next client", "Previous client", "Characters"]
            this.Heads.Push(this.Own(Ui.Label(G, Name, Ui.C.Text2, , 9), L))
        this.LV := this.Own(Ui.List(G, ["Group", "Next", "Previous", "Characters"], ObjBindMethod(this, "GroupCells")), L)
        this.LV.OnEvent("DoubleClick", (lv, Row) => Row ? this.OpenDetails(this.Names[Row]) : 0)
        this.Empty := this.Own(Ui.Label(G, "No hotkey groups yet. Create one with the + button.", Ui.C.Text2, Ui.C.List, 10, , "Center"), L)

        ;## Details view
        this.BackBtn := this.Own(Ui.IconButton(G, Icons.arrow_left, "Back (Esc)", (*) => this.Back()), D)
        this.Crumb := this.Own(Ui.Label(G, "Hotkey groups", Ui.C.Text2, , 20, 400, "+0x100"), D)
        this.Crumb.OnEvent("Click", (*) => this.ShowList())
        Ui.Tip(G, this.Crumb, "Back to all groups")
        this.Chevron := this.Own(Ui.Glyph(G, Icons.chevron_right, , Ui.C.Text2, 14), D)
        this.DName := this.Own(Ui.Label(G, "", , , 20, 600), D)

        this.RName := SettingsRow(this, Icons.tag, "Name", "", D)
        this.NameField := this.RName.Add(Ui.Field(G, ""), 220, 32)
        this.NameField.OnEvent("LoseFocus", (*) => this.Rename(Trim(this.NameField.Value)))

        this.HkRows := Map()
        for Spec in [["ForwardsHotkey", Icons.player_track_next, "Next client"], ["BackwardsHotkey", Icons.player_track_prev, "Previous client"]] {
            Key := Spec[1]
            Row := SettingsRow(this, Spec[2], Spec[3], "", D)
            Clear := Row.Add(Ui.IconButton(G, Icons.x, "Clear", ObjBindMethod(this, "SetHotkey", Key, ""), true, B), 32, 32)
            Rec := Row.Add(Ui.IconButton(G, Icons.player_record, "Record a hotkey: press the key or mouse button", ObjBindMethod(this, "RecordHotkey", Key), false, B), 32, 32)
            Fld := Row.Add(Ui.Field(G, "", ObjBindMethod(this, "HotkeyTyped", Key)), 170, 32)
            this.HkRows[Key] := { Row: Row, Field: Fld, Rec: Rec, Clear: Clear }
        }

        this.OrderLabel := this.Own(Ui.Label(G, "Cycle order", , , 12, 600), D)
        this.BtnAddOnline := this.Own(Ui.IconButton(G, Icons.users_plus, "Add everyone who's logged in", (*) => this.AddOnlineMembers()), D)
        this.BtnAddMember := this.Own(Ui.IconButton(G, Icons.user_plus, "Add characters", (*) => this.AddMemberMenu()), D)
        this.BtnUp := this.Own(Ui.IconButton(G, Icons.arrow_up, "Move up", (*) => this.MoveMember(-1)), D)
        this.BtnDown := this.Own(Ui.IconButton(G, Icons.arrow_down, "Move down", (*) => this.MoveMember(1)), D)
        this.BtnRemoveMember := this.Own(Ui.IconButton(G, Icons.user_minus, "Remove from group", (*) => this.RemoveMember()), D)
        this.MHeads := []
        for Name in ["#", "Character", "Status"]
            this.MHeads.Push(this.Own(Ui.Label(G, Name, Ui.C.Text2, , 9), D))
        this.MLV := this.Own(Ui.List(G, ["#", "Character", "Status"], ObjBindMethod(this, "MemberCells")), D)
        Ui.DragRows(this.MLV, ObjBindMethod(this, "DropMember"))
        this.MEmpty := this.Own(Ui.Label(G, "No characters in this group yet.", Ui.C.Text2, Ui.C.List, 10, , "Center"), D)
    }

    Own(Ctrl, List) {
        List.Push(Ctrl)
        if Ctrl.HasProp("Frame")
            List.Push(Ctrl.Frame)
        return Ctrl
    }

    Groups => this.App._JSON["_Profiles"][this.App.LastUsedProfile]["Hotkey Groups"]

    Show(On) {
        this.ShowView()
        super.Show(On)
    }

    ShowView() {
        for c in this.LCtrls
            c.Visible := this.View = "list"
        for c in this.DCtrls
            c.Visible := this.View = "details"
        if (this.View = "list")
            this.Empty.Visible := this.Names.Length = 0, this.Notice.Visible := this.IsDefaultProfile
        else
            this.MEmpty.Visible := this.Members.Length = 0
    }

    ProfileChanged() {
        this.View := "list"
    }

    Back() {
        if (this.View != "details")
            return false
        this.ShowList()
        return true
    }

    Refresh() {
        if (this.View = "details" && !this.Groups.Has(this.Sel))
            this.View := "list"
        this.FillGroups()
        if (this.View = "details")
            this.LoadDetails()
        this.ReadOnly([this.BtnNew, this.BtnDelete, this.NameField, this.BtnAddOnline, this.BtnAddMember, this.BtnUp, this.BtnDown, this.BtnRemoveMember])
        for Key, h in this.HkRows
            this.ReadOnly([h.Field, h.Rec, h.Clear])
        this.ShowView()
    }

    Layout(X, Y, W, H) {
        if (this.View = "details")
            return this.LayoutDetails(X, Y, W, H)
        Ui.Move(this.Head, X, Y, W, 40)
        y := Y + 50
        Ui.Move(this.Intro, X, y, W, 24), y += 30
        if this.IsDefaultProfile
            Ui.Move(this.Notice, X, y, W, 24), y += 30
        Bx := X + W - 32
        for Btn in [this.BtnDelete, this.BtnEdit, this.BtnNew]
            Ui.Move(Btn, Bx, y, 32, 32), Bx -= 38
        y += 42
        Cols := [Max(160, W - 400), 140, 140, 120], Hx := X
        for i, w in Cols
            Ui.Move(this.Heads[i], Hx + 10, y, w - 10, 22), Hx += w
        Ui.SetColumns(this.LV, Cols)
        y += 26
        Ui.Move(this.LV, X, y, W, Y + H - y)
        Ui.Move(this.Empty, X, y + 40, W, 30)
        return ""
    }

    LayoutDetails(X, Y, W, H) {
        Ui.Move(this.BackBtn, X, Y + 4, 32, 32)
        X += 44, W -= 44
        CrumbW := Ui.TextWidth("Hotkey groups", 20) + 6
        Ui.Move(this.Crumb, X, Y, CrumbW, 40)
        Ui.Move(this.Chevron, X + CrumbW + 4, Y + 2, 24, 38)
        Ui.Move(this.DName, X + CrumbW + 34, Y, W - CrumbW - 40, 40)
        y := this.RName.Layout(X, Y + 60, W) + 12
        y := this.HkRows["ForwardsHotkey"].Row.Layout(X, y, W) + 4
        y := this.HkRows["BackwardsHotkey"].Row.Layout(X, y, W) + 22
        Ui.Move(this.OrderLabel, X, y, 200, 32)
        Bx := X + W - 32
        for Btn in [this.BtnRemoveMember, this.BtnDown, this.BtnUp, this.BtnAddMember, this.BtnAddOnline]
            Ui.Move(Btn, Bx, y, 32, 32), Bx -= 38
        y += 42
        Cols := [60, Max(160, W - 280), 220], Hx := X
        for i, w in Cols
            Ui.Move(this.MHeads[i], Hx + 10, y, w - 10, 22), Hx += w
        Ui.SetColumns(this.MLV, Cols)
        y += 26
        ListH := Max(220, Y + H - y)
        Ui.Move(this.MLV, X, y, W, ListH)
        Ui.Move(this.MEmpty, X, y + 40, W, 30)
        for c in this.DCtrls
            c.Redraw()
        return y + ListH
    }

    ;## Group list

    FillGroups() {
        Keep := this.Selected()
        this.Names := []
        for Name in this.Groups
            this.Names.Push(Name)
        this.LV.Delete()
        for i, Name in this.Names {
            this.LV.Add(, Name)
            if (Name = Keep)
                this.LV.Modify(i, "Select Focus")
        }
        this.Empty.Visible := this.View = "list" && this.Names.Length = 0
    }

    GroupCells(Row) {
        if (Row > this.Names.Length)
            return ""
        g := this.Groups[this.Names[Row]]
        Hk(k) => k = "" ? { Text: "None", Color: Ui.C.Text2 } : k
        return [this.Names[Row], Hk(g["ForwardsHotkey"]), Hk(g["BackwardsHotkey"]), String(g["Characters"].Length)]
    }

    Selected() {
        Row := this.LV.GetNext(0)
        return Row ? this.Names[Row] : ""
    }

    NewGroup() {
        Res := Ui.InputBox("Name for the new hotkey group", "New hotkey group")
        Name := Trim(Res.Value)
        if (Res.Result != "OK" || Name = "")
            return
        if this.Groups.Has(Name)
            return this.OpenDetails(Name)
        this.Groups[Name] := Map("Characters", [], "ForwardsHotkey", "", "BackwardsHotkey", "")
        this.Changed()
        this.FillGroups()
        this.OpenDetails(Name)
    }

    DeleteGroup() {
        if ((Name := this.Selected()) = "")
            return
        if (Ui.MsgBox("Delete the hotkey group " Name "?", "Delete hotkey group", "YesNo Icon! Default2") != "Yes")
            return
        this.Groups.Delete(Name)
        this.Changed()
        this.FillGroups()
        this.ShowView()
    }

    Changed() {
        this.App.NeedRestart := 1
        SetTimer(this.App.Save_Settings_Delay_Timer, -200)
        this.Win.Changed()
    }

    ;## Group details

    OpenDetails(Name) {
        this.Sel := Name, this.View := "details", this.ScrollY := 0
        this.LoadDetails()
        this.ShowView()
        this.Win.Relayout()
    }

    ShowList() {
        this.View := "list", this.ScrollY := 0
        this.FillGroups()
        this.ShowView()
        this.Win.Relayout()
    }

    LoadDetails() {
        g := this.Groups[this.Sel]
        this.DName.Text := this.Sel
        this.Put(this.NameField, this.Sel)
        for Key, h in this.HkRows
            this.Put(h.Field, g[Key])
        this.FillMembers()
    }

    FillMembers(SelectRow := 0) {
        this.Members := this.Groups[this.Sel]["Characters"]
        this.Online := Map()
        this.Online.CaseSense := false
        for Name in CharacterStore(this.App).OnlineNames()
            this.Online[Name] := true
        this.MLV.Delete()
        for i, Name in this.Members
            this.MLV.Add(, i, Name)
        if SelectRow
            this.MLV.Modify(SelectRow, "Select Focus Vis")
        this.MEmpty.Visible := this.View = "details" && this.Members.Length = 0
    }

    MemberCells(Row) {
        if (Row > this.Members.Length)
            return ""
        Name := this.Members[Row], On := this.Online.Has(Name)
        ReadOnly := this.IsDefaultProfile
        Num(hdc, L, T, R, B) {
            if !ReadOnly ; drag handle
                Ui.Icon(hdc, Icons.grip_vertical, L - Ui.S(6), T, L + Ui.S(10), B, Ui.C.Offline, 10)
            Ui.Text(hdc, Row, L + Ui.S(12), T, R, B, Ui.C.Text2, Ui.Font(Ui.FontName, 10))
        }
        return [Num, On ? Name : { Text: Name, Color: Ui.C.Text2 }
              , On ? "Logged in" : { Text: "Not logged in, skipped", Color: Ui.C.Text2 }]
    }

    Rename(New) {
        Old := this.Sel
        if (this.Loading || New = Old || this.IsDefaultProfile)
            return
        if (New = "" || this.Groups.Has(New)) {
            Ui.MsgBox(New = "" ? "A group needs a name." : "A group named " New " already exists.", "Rename hotkey group", "Icon!")
            return this.Put(this.NameField, Old)
        }
        this.Groups[New] := this.Groups[Old]
        this.Groups.Delete(Old)
        this.Sel := New, this.DName.Text := New
        this.Changed()
    }

    SetHotkey(Key, Value, *) {
        this.Groups[this.Sel][Key] := Value
        this.Put(this.HkRows[Key].Field, Value)
        this.Changed()
    }

    HotkeyTyped(Key, Ed, *) {
        if this.Loading
            return
        this.Groups[this.Sel][Key] := Trim(Ed.Value)
        this.Changed()
    }

    RecordHotkey(Key, *) {
        Old := this.Groups[this.Sel][Key]
        this.Put(this.HkRows[Key].Field, "Press a key or mouse button…")
        Ui.RecordHotkey((k) => this.SetHotkey(Key, k = "" ? Old : k))
    }

    AddMemberMenu() {
        m := Menu(), InGroup := Map()
        InGroup.CaseSense := false
        for Name in this.Members
            InGroup[Name] := true
        n := 0
        for c in CharacterStore(this.App).Load()
            if !InGroup.Has(c.Name)
                m.Add(c.Name, ObjBindMethod(this, "AddMember")), n++
        if n
            m.Add()
        m.Add("Type a name…", (*) => this.AddTypedMember())
        m.Show()
    }

    ; Adds every logged-in character who isn't in the group yet, in the order of the Characters list
    AddOnlineMembers() {
        InGroup := Map()
        InGroup.CaseSense := false
        for Name in this.Members
            InGroup[Name] := true
        Added := 0
        for c in CharacterStore(this.App).Load()
            if (c.Online && !InGroup.Has(c.Name))
                this.Members.Push(c.Name), Added++
        if !Added
            return Ui.MsgBox("Everyone who's logged in is already in " this.Sel ".", "Add logged-in characters", "Iconi")
        this.Changed()
        this.FillMembers(this.Members.Length)
    }

    AddTypedMember() {
        Res := Ui.InputBox("Character name, exactly as it appears in the EVE window title", "Add to " this.Sel)
        if (Res.Result = "OK" && Trim(Res.Value) != "")
            this.AddMember(Trim(Res.Value))
    }

    AddMember(Name, *) {
        this.Members.Push(Name)
        this.Changed()
        this.FillMembers(this.Members.Length)
    }

    MoveMember(Dir) {
        Row := this.MLV.GetNext(0)
        To := Row + Dir
        if (!Row || To < 1 || To > this.Members.Length)
            return
        Name := this.Members.RemoveAt(Row)
        this.Members.InsertAt(To, Name)
        this.Changed()
        this.FillMembers(To)
    }

    ; A member was dragged to a new place in the cycle order
    DropMember(From, To) {
        if this.IsDefaultProfile
            return
        Name := this.Members.RemoveAt(From)
        this.Members.InsertAt(To, Name)
        this.Changed()
        this.FillMembers(To)
    }

    RemoveMember() {
        if !(Row := this.MLV.GetNext(0))
            return
        this.Members.RemoveAt(Row)
        this.Changed()
        this.FillMembers(Min(Row, this.Members.Length))
    }
}
