# To do

Open items for EVE-ALT Preview. Add new items at the end of the list they belong to; move finished items to Done with the commit that finished them.

## Open

### Decide the role of the Default profile

The Default profile is still treated specially, behavior carried over unchanged from EVE-X Preview:

- It's read-only in the settings window (`SettingsPage.IsDefaultProfile`, `ReadOnly` and `ProfileScoped` in `src/ui/SettingsWindow.ahk`, plus the notices and disabled controls in `src/ui/pages/`).
- It can't be deleted or copied (`SettingsWindow.RefreshProfiles` and `DeleteProfile`).
- It's the profile the app switches to when the active profile is deleted.
- It's recreated from the built-in defaults whenever `profiles\Default.json` is missing (`SettingsStore.Load` in `src/SettingsStore.ahk`), so deleting the file by hand silently replaces it with a fresh copy.

Nothing technical requires any of this. Default is stored like any other profile, and new profiles start from the built-in template in `Lib/DefaultJSON.ahk`, not from the user's Default profile.

Options:

- **Normal profiles only:** every profile is editable, any profile can be deleted except the last one, deleting the active profile switches to another, and the loader only creates a profile when no profile files exist at all.
- **Keep Default, editable:** drop the read-only behavior, but keep Default undeletable as the fallback.

## Done
