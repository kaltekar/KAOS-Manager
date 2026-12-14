#Requires AutoHotkey v2.0

#Include <DefaultJSON> ; The Default Settings Values
#Include <JSON>
#Include <LiveThumb>
#Include <../src/Main_Class>
#Include <../src/ThumbWindow>
#Include <../src/TrayMenu>
#Include <../src/Propertys>
#Include <../src/SettingsStore>
#Include <../src/ui/Icons>
#Include <../src/ui/Ui>
#Include <../src/ui/Pickers>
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
APP_VERSION := "1.6.0"
;@Ahk2Exe-Let U_version = %A_PriorLine~U)^(.+"){1}(.+)".*$~$2%
SETTINGS_WINDOW_TITLE := APP_NAME " - Settings"
; Settings live in the user's AppData, like a normal installed app, so the exe can sit in a read-only folder
DATA_DIR := A_AppData "\" APP_NAME
; One file per profile, plus the app-wide settings file
PROFILES_DIR := DATA_DIR "\profiles"
; Where versions up to 1.5.0 kept them: a profiles folder in the working directory (next to the exe). Copied on
; first start; the old folder is left as a backup
OLD_PROFILES_DIR := "profiles"
; App-wide settings. Its name is reserved: the profile loader skips it and no profile can use it
SETTINGS_NAME := "EVE-ALT-Preview.json"
SETTINGS_FILE := PROFILES_DIR "\" SETTINGS_NAME
; Where versions before profiles kept the settings file (next to the exe); moved into PROFILES_DIR on start
OLD_SETTINGS_FILE := SETTINGS_NAME
; Settings file used by EVE-X Preview, copied to SETTINGS_FILE on first start
LEGACY_SETTINGS_FILE := "EVE-X-Preview.json"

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

Ui.EnableDarkMenus()
Ui.LoadIconFont()
Call := Main_Class()

; A restart from the settings window reopens it: /settings "<section>" [x y w h]
if (A_Args.Length >= 2 && A_Args[1] = "/settings")
    SettingsWindow.Open(Call, A_Args[2], A_Args.Length >= 6 ? [A_Args[3], A_Args[4], A_Args[5], A_Args[6]] : "")



Load_JSON() => SettingsStore.Load()

;Compare the User json wit the default Json to check if any key changed for possible future updates.
; Lists are left as they are: merging them by position would mix the defaults' example entries into the user's lists
JsonMergeNoOverwrite(obj1, obj2) {
    for key, value in obj1 {
        if (obj2.Has(key)) {
            if (value is Map && obj2[key] is Map)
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