; Settings storage. App-wide settings live in SETTINGS_FILE and each profile in its own file,
; PROFILES_DIR\<name>.json. In memory everything stays one map ("global_Settings" plus "_Profiles"),
; so the rest of the app is unaware of the split.
class SettingsStore {
    ; Last text written or read per file key ("" for the main file, else the profile name). Files whose
    ; text hasn't changed aren't rewritten, and only profiles in here have their file deleted with them
    static Written := Map()

    static Load() {
        Defaults := JSON.Load(default_JSON)
        ; Carry over settings from an existing EVE-X Preview install; the old file is left as a backup
        if (!FileExist(SETTINGS_FILE) && FileExist(LEGACY_SETTINGS_FILE))
            FileCopy(LEGACY_SETTINGS_FILE, SETTINGS_FILE)

        Main := Map()
        if FileExist(SETTINGS_FILE) {
            try {
                Main := SettingsStore.Parse(FileRead(SETTINGS_FILE, "UTF-8"), ["global_Settings", "_Profiles"])
                if Main.Has("_Profiles") { ; single file: may still need converting from the EVE-X alpha versions
                    MergeJson()
                    Main := JSON.Load(FileRead(SETTINGS_FILE, "UTF-8"))
                }
            }
            catch {
                if (Ui.MsgBox("The settings file " SETTINGS_FILE " can't be read. Start with default app-wide settings?`n`nProfiles in the " PROFILES_DIR " folder are kept.", APP_NAME, "OKCancel Icon!") = "Cancel")
                    ExitApp()
                FileCopy(SETTINGS_FILE, SETTINGS_FILE ".unreadable", 1)
                Main := Map()
            }
        }

        ; Settings saved before the split keep every profile in the main file; move them out
        Profiles := Map(), FromSingleFile := Main.Has("_Profiles")
        if FromSingleFile {
            FileCopy(SETTINGS_FILE, SETTINGS_FILE ".bak", 1)
            Profiles := Main["_Profiles"]
            Main.Delete("_Profiles")
        }

        Unreadable := []
        if DirExist(PROFILES_DIR) {
            Loop Files PROFILES_DIR "\*.json" {
                Name := SettingsStore.Decode(SubStr(A_LoopFileName, 1, -5))
                try p := SettingsStore.Parse(FileRead(A_LoopFileFullPath, "UTF-8"), ["Thumbnail Settings"])
                catch {
                    Unreadable.Push(A_LoopFileName)
                    continue
                }
                if !(FromSingleFile && Profiles.Has(Name))
                    Profiles[Name] := p, SettingsStore.Written[Name] := JSON.Dump(p, , "    ")
            }
        }
        if Unreadable.Length {
            List := ""
            for f in Unreadable
                List .= "`n    " f
            Ui.MsgBox("These profile files can't be read and were skipped. They're left unchanged:" List, APP_NAME, "Icon!")
        }

        ; Fill in settings that are missing, for example after an update added new ones. The main file's
        ; text is recorded first so it's only rewritten when something in it actually changes
        Data := Map("global_Settings", Main.Has("global_Settings") ? Main["global_Settings"] : Map(), "_Profiles", Profiles)
        if (FileExist(SETTINGS_FILE) && !FromSingleFile)
            SettingsStore.Written[""] := JSON.Dump(Map("global_Settings", Data["global_Settings"]), , "    ")
        JsonMergeNoOverwrite(Defaults["global_Settings"], Data["global_Settings"])
        ; The minimize delay used to be app-wide: profiles without their own start with that value
        OldDelay := Data["global_Settings"].Get("Minimize_Delay", "")
        if (OldDelay != "")
            for Name, p in Profiles
                if (p.Has("Client Settings") && !p["Client Settings"].Has("Minimize_Delay"))
                    p["Client Settings"]["Minimize_Delay"] := OldDelay
        Template := Defaults["_Profiles"]["Default"]
        if !Profiles.Has("Default")
            Profiles["Default"] := SettingsStore.Copy(Template)
        for Name, p in Profiles
            JsonMergeNoOverwrite(SettingsStore.Copy(Template), p) ; a copy each, so no two profiles share objects
        SettingsStore.RenameCollisions(Data)
        if !Profiles.Has(Data["global_Settings"]["LastUsedProfile"])
            Data["global_Settings"]["LastUsedProfile"] := "Default"

        SettingsStore.Save(Data)
        return Data
    }

    ; Writes the main file and every profile file whose content changed, and deletes the files of
    ; profiles that were removed
    static Save(Data) {
        if !DirExist(PROFILES_DIR)
            DirCreate(PROFILES_DIR)
        SettingsStore.WriteIfChanged("", SETTINGS_FILE, Map("global_Settings", Data["global_Settings"]))
        for Name, p in Data["_Profiles"]
            SettingsStore.WriteIfChanged(Name, SettingsStore.FileFor(Name), p)
        for Name in SettingsStore.Written.Clone() {
            if (Name != "" && !Data["_Profiles"].Has(Name)) {
                try FileDelete(SettingsStore.FileFor(Name))
                SettingsStore.Written.Delete(Name)
            }
        }
    }

    static WriteIfChanged(Key, Path, Obj) {
        Text := JSON.Dump(Obj, , "    ")
        if (SettingsStore.Written.Has(Key) && SettingsStore.Written[Key] == Text && FileExist(Path))
            return
        ; Write a temporary file first, then replace, so a failed write never leaves a half-written file
        f := FileOpen(Path ".tmp", "w", "UTF-8")
        f.Write(Text)
        f.Close()
        FileMove(Path ".tmp", Path, 1)
        SettingsStore.Written[Key] := Text
    }

    static FileFor(Name) => PROFILES_DIR "\" SettingsStore.Encode(Name) ".json"

    ; True when Name would use the same file as an existing profile (Windows file names ignore case)
    static NameTaken(Profiles, Name) {
        for Existing in Profiles
            if (SettingsStore.Encode(Existing) = SettingsStore.Encode(Name))
                return true
        return false
    }

    ; Profiles whose names differ only in case would share a file; rename the later ones "Name (2)"
    static RenameCollisions(Data) {
        Profiles := Data["_Profiles"], Seen := Map()
        Seen.CaseSense := false
        for Name in Profiles.Clone() {
            if !Seen.Has(SettingsStore.Encode(Name)) {
                Seen[SettingsStore.Encode(Name)] := true
                continue
            }
            n := 2
            while Seen.Has(SettingsStore.Encode(New := Name " (" n ")"))
                n++
            Profiles[New] := Profiles[Name], Profiles.Delete(Name), Seen[SettingsStore.Encode(New)] := true
            if (Data["global_Settings"]["LastUsedProfile"] == Name)
                Data["global_Settings"]["LastUsedProfile"] := New
        }
    }

    static Copy(Obj) => JSON.Load(JSON.Dump(Obj))

    ; Parses a settings file. The JSON library accepts some damaged text (for example "{" followed by
    ; junk gives an empty object), so the result must also contain one of the keys every such file has
    static Parse(Text, AnyOfKeys) {
        Obj := JSON.Load(Text)
        if (Obj is Map)
            for Key in AnyOfKeys
                if Obj.Has(Key)
                    return Obj
        throw Error("not a settings file")
    }

    ; Profile name to file name: characters Windows doesn't allow (and %) become %XX
    static Encode(Name) {
        Out := ""
        Loop Parse Name {
            c := A_LoopField
            Out .= (InStr('\/:*?"<>|%', c) || Ord(c) < 32) ? Format("%{:02X}", Ord(c)) : c
        }
        ; A trailing dot or space would be dropped by Windows
        if RegExMatch(Out, "[. ]$")
            Out := SubStr(Out, 1, -1) Format("%{:02X}", Ord(SubStr(Out, -1)))
        return Out
    }

    static Decode(Str) {
        Out := "", i := 1
        while (i <= StrLen(Str)) {
            if (SubStr(Str, i, 1) = "%" && RegExMatch(SubStr(Str, i + 1, 2), "^[0-9A-Fa-f]{2}$"))
                Out .= Chr(Integer("0x" SubStr(Str, i + 1, 2))), i += 3
            else
                Out .= SubStr(Str, i, 1), i += 1
        }
        return Out
    }
}
