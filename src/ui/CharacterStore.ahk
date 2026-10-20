; One record per character for the active profile. The profile stores per-character settings in
; separate lists (hotkeys, custom colors, never-minimize, hidden thumbnails, hotkey groups); Load joins
; them and Save writes them back in the same format, so nothing else in the app has to change.
class CharacterStore {
    __New(App) {
        this.App := App
    }

    Profile => this.App._JSON["_Profiles"][this.App.LastUsedProfile]

    ; Characters in stored order, followed by logged-in characters that have no settings yet
    Load() {
        p := this.Profile, List := [], ByName := Map()
        ByName.CaseSense := false

        for m in p["Hotkeys"]
            for Name, Key in m
                Get(Name, true).Hotkey := Key

        cc := p["Custom Colors"]["cColors"]
        for i, Name in cc["CharNames"] {
            if (Trim(Name) = "")
                continue
            c := Get(Name, true)
            c.Border := At(cc["Bordercolor"], i), c.Text := At(cc["TextColor"], i)
            c.IABorder := cc.Has("IABordercolor") ? At(cc["IABordercolor"], i) : ""
        }
        for Name in p["Client Settings"]["Dont_Minimize_Clients"]
            Get(Name, true).NeverMinimize := true
        for Name in p["Thumbnail Visibility"]
            Get(Name, true).Hidden := true
        for GroupName, Group in p["Hotkey Groups"]
            for Pos, Name in Group["Characters"]
                Get(Name, true).Groups.Push({ Group: GroupName, Pos: Pos })
        for Name in this.OnlineNames()
            Get(Name, false).Online := true
        return List

        Get(Name, Stored) {
            Name := Trim(Name)
            if !ByName.Has(Name) {
                c := { Name: Name, Hotkey: "", Border: "", Text: "", IABorder: "", NeverMinimize: false
                     , Hidden: false, Groups: [], Online: false, Stored: Stored }
                ByName[Name] := c, List.Push(c)
            }
            if Stored
                ByName[Name].Stored := true
            return ByName[Name]
        }
        At(Arr, i) => Arr.Length >= i ? Arr[i] : ""
    }

    ; Names of the characters currently logged in (window title "EVE - <name>")
    OnlineNames() {
        Names := []
        for hwnd in WinGetList(this.App.EVEExe) {
            try Title := this.App.CleanTitle(WinGetTitle("ahk_id " hwnd))
            catch
                continue
            if (Title != "" && Title != "EVE")
                Names.Push(Title)
        }
        return Names
    }

    ; Writes the records back. Logged-in characters without any settings are not stored
    Save(List) {
        p := this.Profile
        Hotkeys := [], Names := [], Border := [], Text := [], IABorder := [], DontMin := [], Hidden := Map()
        for c in List {
            HasColors := c.Border != "" || c.Text != "" || c.IABorder != ""
            if (c.Stored || c.Hotkey != "" || HasColors || c.NeverMinimize || c.Hidden) {
                c.Stored := true
                Hotkeys.Push(Map(c.Name, c.Hotkey))
            }
            if HasColors
                Names.Push(c.Name), Border.Push(c.Border), Text.Push(c.Text), IABorder.Push(c.IABorder)
            if c.NeverMinimize
                DontMin.Push(c.Name)
            if c.Hidden
                Hidden[c.Name] := 1
        }
        p["Hotkeys"] := Hotkeys
        p["Custom Colors"]["cColors"]["CharNames"] := Names
        p["Custom Colors"]["cColors"]["Bordercolor"] := Border
        p["Custom Colors"]["cColors"]["TextColor"] := Text
        p["Custom Colors"]["cColors"]["IABordercolor"] := IABorder
        p["Client Settings"]["Dont_Minimize_Clients"] := DontMin
        p["Thumbnail Visibility"] := Hidden
        this.Changed()
    }

    ; Removes a character from every list, hotkey groups included
    Remove(List, c) {
        for i, x in List
            if (x == c) {
                List.RemoveAt(i)
                break
            }
        for GroupName, Group in this.Profile["Hotkey Groups"] {
            Kept := []
            for Name in Group["Characters"]
                if (Name != c.Name)
                    Kept.Push(Name)
            Group["Characters"] := Kept
        }
        for Key in ["Thumbnail Positions", "Client Possitions"] ; saved thumbnail and client window positions
            if (this.Profile.Has(Key) && this.Profile[Key].Has(c.Name))
                this.Profile[Key].Delete(c.Name)
        this.Save(List)
    }

    ; Saves the settings file shortly and flags that the tool must restart to apply the change
    Changed() {
        this.App.NeedRestart := 1
        SetTimer(this.App.Save_Settings_Delay_Timer, -200)
    }
}
