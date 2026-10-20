#Requires AutoHotkey v2.0

#Include <DefaultJSON> ; The Default Settings Values
#Include <JSON>
#Include <LiveThumb>
#Include <../src/Main_Class>
#Include <../src/ThumbWindow>
#Include <../src/TrayMenu>
#Include <../src/Propertys>
#Include <../src/Settings_Gui>
#Include <../src/ui/Icons>
#Include <../src/ui/Ui>
#Include <../src/ui/CharacterStore>
#Include <../src/ui/SettingsWindow>
#Include <../src/ui/pages/CharactersPage>
#Include <../src/ui/pages/HotkeyGroupsPage>
#Include <../src/ui/pages/ThumbnailsPage>
#Include <../src/ui/pages/SimplePages>

#SingleInstance Force
Persistent
ListLines False
KeyHistory 0

CoordMode "Mouse", "Screen" ; to track Window Mouse possition while DragMoving the thumbnails
SetWinDelay -1
FileEncoding("UTF-8") ; Encoding for JSSON file

SetTitleMatchMode 3

A_MaxHotKeysPerInterval := 10000 

; Application identity
APP_NAME := "EVE-ALT Preview"
APP_SUBTITLE := "Alt Locator Tool"
APP_VERSION := "1.2.0"
;@Ahk2Exe-Let U_version = %A_PriorLine~U)^(.+"){1}(.+)".*$~$2%
SETTINGS_WINDOW_TITLE := APP_NAME " - Settings"
SETTINGS_FILE := "EVE-ALT-Preview.json"
; Settings file used by EVE-X Preview, copied to SETTINGS_FILE on first start
LEGACY_SETTINGS_FILE := "EVE-X-Preview.json"

/*
TODO #########################
*/

;@Ahk2Exe-SetVersion %U_version%
;@Ahk2Exe-SetFileVersion %U_version%
;@Ahk2Exe-SetCopyright (c) 2024 g0nzo83; (c) 2026 Kaltekar
;@Ahk2Exe-SetDescription EVE-ALT Preview - Alt Locator Tool
;@Ahk2Exe-SetProductName EVE-ALT Preview
;@Ahk2Exe-ExeName EVE-ALT-Preview

;@Ahk2Exe-AddResource icon.ico, 160  ; Replaces 'H on blue'
;@Ahk2Exe-AddResource icon-suspend.ico, 206  ; Replaces 'S on green'
;@Ahk2Exe-AddResource icon.ico, 207  ; Replaces 'H on red'
;@Ahk2Exe-AddResource icon-suspend.ico, 208  ; Replaces 'S on red'

;@Ahk2Exe-SetMainIcon icon.ico
;@Ahk2Exe-AddResource assets\icons\tabler-icons-subset.ttf, TABLERICONS

if !(A_IsCompiled)
    TraySetIcon("icon.ico",,true)
A_IconTip := APP_NAME " - " APP_SUBTITLE

; Catch all unhandled Errors to prevent the Script from stopping 
OnError(Error_Handler)

Settings_Gui.EnableDarkMenus()
Ui.LoadIconFont()
Call := Main_Class()



Load_JSON() {
    DJSON := JSON.Load(default_JSON)
    ; Carry over settings from an existing EVE-X Preview install; the old file is left as a backup
    if (!FileExist(SETTINGS_FILE) && FileExist(LEGACY_SETTINGS_FILE))
        FileCopy(LEGACY_SETTINGS_FILE, SETTINGS_FILE)
    if !(FileExist(SETTINGS_FILE)) {
        FileAppend(JSON.Dump(DJSON,,"    " ), SETTINGS_FILE)
        _JSON :=  JSON.Load(FileRead(SETTINGS_FILE))
        return _JSON
    }
    else {
        Try {
            if (FileExist(SETTINGS_FILE)) {
                ;if needed because of Backward combativity from the alpha versions 
                MergeJson()
            }
            _JSON := JsonMergeNoOverwrite(
                                            DJSON,
                                            JSON.Load(FileRead(SETTINGS_FILE))
                                        )
            FileDelete(SETTINGS_FILE)   
            FileAppend(JSON.Dump(_JSON,,"    " ), SETTINGS_FILE)
        }
        catch as e  {
            value := MsgBox("The settings file is corrupted. Do you want to create a new one?",,"OKCancel")
            if (value = "Cancel") 
                ExitApp()

            FileDelete(SETTINGS_FILE)
            FileAppend(JSON.Dump(DJSON,, "    "), SETTINGS_FILE)
            _JSON :=  JSON.Load(FileRead(SETTINGS_FILE))
        }
    }
    return _JSON
}

;Compare the User json wit the default Json to check if any key changed for possible future updates.
JsonMergeNoOverwrite(obj1, obj2) {
    for key, value in obj1 {
        if (obj2.Has(key)) {
            if (IsObject(value) && IsObject(obj2[key]))
                obj2[key] := JsonMergeNoOverwrite(value, obj2[key])
        } else {
            obj2[key] := value
        }
    }
    return obj2
}


;THis function is only used to merge the Json from old versions into the new one 
MergeJson(Settingsfile := SETTINGS_FILE, dJson := JSON.Load(default_JSON)) {    
    ;Load the content from the existing Json File
    fileObj := FileOpen(Settingsfile,"r", "Utf-8")
    JsonRaw := fileObj.Read(), fileObj.Close()
    OldJson := JSON.Load(JsonRaw)
    savetofile := 0

       
    for Profiles, settings in OldJson["_Profiles"] {
        if (Profiles = "Default") {
           continue
        }
        dJson["_Profiles"][Profiles] := Map()
        for k, v in settings { 
            if (OldJson["_Profiles"][Profiles].Has("ClientPossitions")) { 
                savetofile := 1
                if (k = "ClientPossitions")
                    dJson["_Profiles"][Profiles]["Client Possitions"] := v            
                else if (k = "ClientSettings")
                    dJson["_Profiles"][Profiles]["Client Settings"] :=  v
                else if (k = "ThumbnailSettings")
                    dJson["_Profiles"][Profiles]["Thumbnail Settings"] := v
                else if (k = "ThumbnailPositions")
                    dJson["_Profiles"][Profiles]["Thumbnail Positions"] :=  v
                else if (k = "Thumbnail_visibility")
                    dJson["_Profiles"][Profiles]["Thumbnail Visibility"] := v
                else if (k = "Custom_Colors")
                    dJson["_Profiles"][Profiles]["Custom Colors"] := dJson["_Profiles"]["Default"]["Custom Colors"]
                else if (k = "Hotkey_Groups")
                    dJson["_Profiles"][Profiles]["Hotkey Groups"] := v
                else if (k = "Hotkeys") {
                    if (Type(v) = "Map") {
                        Arr := []
                        for char, hotkey in v
                            Arr.Push(Map(char, hotkey))
                        dJson["_Profiles"][Profiles]["Hotkeys"] := Arr
                    }                
                }
            }
        }
    }
    if savetofile {
        dJson["global_Settings"] := OldJson["global_Settings"]  
        
        fileObj := FileOpen(Settingsfile,"w", "Utf-8")
        fileObj.Write(JSON.Dump(dJson,, "    ")), fileObj.Close()
    }
}

; Hanles unmanaged Errors
Error_Handler(Thrown, Mode) {
    return -1
}