# Kaos.Settings

The settings window (`KAOS-Manager-Settings.exe`): WPF, Fluent dark theme, MVVM with CommunityToolkit.Mvvm. The engine starts it from its own folder; it talks to the engine over the pipe. See "Settings app" in `Rewrite Design.md` for what each page must do.

```
App.xaml(.cs)        start-up: options, single instance, connection, session, window
AppOptions.cs        --settings-root <folder> (also selects the test pipe; else the default folder or where its
                     location.json points), --page <key>: profiles, thumbnails, characters, groups, app or about,
                     --after <pid> (wait for that process to end first: the window restarting itself)
Editing/             EditingSession: working copies, dirty tracking, save, discard, merging engine writes;
                     HotkeySlot: a hotkey edited where it applies; SizeChain: keep proportions between two boxes
Services/            EngineConnection (pipe), PromptService (dialogs)
Shell/               ShellWindow, ShellViewModel, PageContext, PageInfo (the page list),
                     LayoutButtonsViewModel (the top bar's layout Save and Revert)
Controls/            shared controls, converters, SettingRow
Themes/Styles.xaml   shared styles and converters, merged in App.xaml
Pages/<Name>/        one folder per page
```

## Writing a page

Each page owns only its folder, `Pages/<Name>/`: `<Name>Page.xaml(.cs)`, `<Name>PageViewModel.cs`, and any other files it needs (row view models, converters, dialogs, P/Invoke). Don't edit anything outside it: the shell, the session, the controls, the styles and the csproj are shared. If a page needs something shared changed, say so instead.

The page's constructor is fixed: `public <Name>Page(PageContext context)`, which creates its view model. Pages are made the first time they're shown and then kept for the whole session.

`PageContext` holds:

- `Session` (`EditingSession`): `Profile` and `App` are the working copies of the active profile and `app.json`. `ProfileName`, `ProfileNames`, `IsEditingCurrentProfile`, `IsDirty`, `IsProfileDirty`, `IsAppDirty`, `Problems`, `Notice`. Methods: `MarkChanged`, `SaveAsync`, `Discard`, `OpenProfileAsync`, `Load`, `RefreshProfileNames`, `NotifyProfileRenamed`, `RegisterPendingEdits`, `ApplyAndWriteAsync` (see below).
- `Engine` (`IEngineConnection`): `IsConnected`, `CurrentProfile`, `Profiles`, `OnlineCharacters`, `Suspended`, `PreviewsPaused`, `StatusText`; events `SettingsChanged` and `LayoutChanged`; requests `SwitchProfileAsync(profile, restoreClients = true)` (false keeps the game windows where they are), `ReloadAsync`, `LayoutAsync(target, operation)`, `RecordHotkeyAsync`, `CancelRecordAsync`, `RunActionAsync`, `RefreshAsync`. Requests return an error message, or null when they worked; they never throw. Properties change on the UI thread, so bind to them directly.
- `Prompts` (`IPromptService`): `ConfirmAsync`, `ShowMessageAsync`, `AskTextAsync` (with validation), `AskUnsavedChangesAsync`.
- `Store` (`SettingsStore`): for whole-profile operations (create, rename, delete, list).
- `Options`, and `Navigate(key)` to show another page (the same keys as `--page`).

### View models

Derive from `Pages/PageViewModelBase`. Keep view models free of WPF types so they can be tested.

**Read and write the working copy directly; keep no settings of your own.** A property reads from `Profile`/`App` and writes back with `SetModel`, which also marks the change:

```csharp
public int Opacity
{
    get => Profile.Thumbnails.Opacity;
    set => SetModel(Profile.Thumbnails.Opacity, value, v => Profile.Thumbnails.Opacity = v);
}
```

After any other change to the model (adding to a list, removing a character, reordering), call `MarkChanged()` (`Session.MarkChanged()`). That recomputes `IsDirty`, which enables Save and Cancel (`Discard`). Nothing is written until the user saves.

Always go through `Profile` and `App` each time: after a reload they're new objects. When the working copy is replaced (another profile opened, Cancel, the engine saving a layout, a change written with `ApplyAndWriteAsync`) `OnWorkingCopyReplaced` is called; `e.Reason` says why (`Loaded`, `Discarded`, `FileChanged`, `Merged`, `Applied`), `e.Profile` and `e.App` which copy changed. By default it raises PropertyChanged for every property, which is enough for plain properties; pages with collections override it and rebuild them. `OnNavigatedTo()` is called each time the page is shown: refresh lists that other pages can change (groups, characters, profile names).

Validation happens on Save (`Profile.Validate`, `AppSettings.Validate`), and the problems are listed in the window's bottom bar. Pages may show problems on their own rows too, but must not block typing.

**Hotkeys.** There's no hotkeys page: each hotkey is set next to what it affects (a group's Next and Previous, a character, the profile's details, App settings). Use a `HotkeySlot` (`Editing/HotkeySlot.cs`) for each: `new HotkeySlot(Session, isAppWide, () => target)`, where the target is the action the hotkey is for (a `CycleGroupAction` for the selected group, say; null when there's nothing selected). It edits "the binding for X" in `Profile.Bindings` or `App.Bindings`: the first binding whose action does the same thing (`HotkeyTargets.SameTarget`); setting a hotkey changes it or adds one with the default options, null removes it, and further bindings for the same thing (old files) are left alone. Make slots once per page and call `Refresh()` when the target changes (another group selected); they follow the session by themselves. Show one with `<controls:HotkeyBox Hotkey="{Binding Slot.Hotkey}" Problem="{Binding Slot.Problem}" />`. `Problem` names any other binding in effect at the same time with the same hotkey ("Also used by group Bridgers: Next") or a left or right mouse button on its own; Save refuses both (`HotkeyTargets.Problems`, with `Profile.Validate` and `AppSettings.Validate` for the same hotkey twice in one file). The app never sends input to the EVE client, so there's no option to pass a hotkey through to the game.

**Edits held outside the working copy.** A page that keeps something the model can't hold yet reports it with `Session.RegisterPendingEdits(() => ...)`, returning a `PendingEdit(problem, isAppWide)` for each, and calls `MarkChanged()` when the answer changes. Pending edits count as unsaved changes (Save and Cancel enabled, closing and switching profile ask) and as problems: Save writes nothing while there are any, and lists them (app-wide ones prefixed "App-wide: "). After the working copy is replaced the session asks again, so a page that drops them on `Loaded` or `Discarded` needs nothing more.

**Changes that must be written now.** For a change made by the program rather than typed by the user, which has to reach the files at once (the Profiles page pointing switch-profile hotkeys at a renamed profile, the AHK import adding the old suspend hotkey to `app.json`), use `Session.ApplyAndWriteAsync(profileChange, appChange)`. Each file is read again, changed and written, and the same change is made to the working copy, so the user's other unsaved changes are kept and stay unsaved; the engine reloads when it uses a written file. Each delegate is called for the file and for the working copy, so it must make the same change to both (and not depend on how many times it ran). It returns false when a file couldn't be read or written; the change is then only in the working copy, waiting for Save.

Positions (`CharacterSettings.Thumbnail`, a top-left corner, and `Window`) are saved by the engine (layout buttons, dragging) and can also be typed on the Characters page; Forget sets one to null (the thumbnail's Forget clears its own size too). A character without one shows where it would go, and typing a number saves the whole position (or window rectangle). **Thumbnail sizes:** every thumbnail has the profile's shared size (`ThumbnailSettings.Size`, "Thumbnail size" on the Thumbnails page) unless its character has its own (`CharacterSettings.ThumbnailSize`): the Characters page's "Own size" check box, off showing the shared size in disabled boxes, on starting from the shared size. Sizes are at least 1 (`Profile.Validate`). `ThumbnailSizes.For(t, character)` gives a thumbnail's size.

**Layout buttons.** Save and Revert for the thumbnail layout (positions, the shared size and own sizes, which the engine's mouse resizing changes) and the client positions sit in the window's top bar, left of the active profile (`ShellViewModel.ThumbnailLayout` and `ClientLayout`, each a `Shell/LayoutButtonsViewModel`), so they're there on every page. They use `Engine.LayoutAsync`, and are on only while the engine runs, the window edits its profile, and its `Query` answers that the layout changed. They ask again when the engine connects or loads another profile, on `Engine.LayoutChanged` for their layout, after Save or Revert, and on the window's 2-second timer while the engine runs (`ShellViewModel.PollLayoutsAsync`, started by `ShellWindow`; client windows moved by hand raise no event). A failed Save or Revert shows the engine's message under the buttons.

**Characters.** The Characters page lists only the characters added to it (`KnownCharacters.Listed`): characters are added when their settings should differ from the defaults, not because the engine saved a position for them or they're in a group. Add character and Add all characters set `CharacterSettings.Listed` on the entry (making it, or keeping an existing one's positions). Files from before the flag list entries with their own settings (`HasOwnSettings`: colors, never minimize, disable thumbnail), empty entries and characters with a hotkey (`KnownCharacters.ListsCharacter`); nothing is rewritten on load, and an edit that would take the selected character off the list sets the flag. The engine ignores the flag. Remove (after asking) clears the character's hotkey, colors and options and unlists it, but keeps its positions and group places; an entry left empty goes. Online characters get a green dot but aren't listed until added. A character's own colors always apply where set.

**Keep proportions.** A chain toggle (`IconToggleButtonStyle`, glyph E71B, tooltip "Keep proportions") sits between the width and height of each thumbnail size: thumbnail size and minimum size on the Thumbnails page, a character's own size on the Characters page (not the client window). All bind `Profile.Thumbnails.KeepProportions`, so it's one setting. Each pair has a `SizeChain` (`Editing/SizeChain.cs`) that remembers the pair's shape from its first edit after `Reset()`; reset it when the chain is turned on and when the pair changes some other way (another character selected, Forget, a new working copy, the page shown again), so typing a number digit by digit keeps the shape.

**One active profile.** The window always edits the active profile: the engine's current profile, or while the engine isn't running the one it starts with. The session follows the engine: when the engine loads another profile (a hotkey, or the engine starting later), the session opens it, asking first (Save / Don't save) when the profile has unsaved changes; app-wide changes are kept. So `IsEditingCurrentProfile` is normally true while the engine runs. To make another profile active, do what selecting it in the Profiles page's list does: `Session.OpenProfileAsync(name)` first (it asks about unsaved changes; stop when it returns false), then `Engine.SwitchProfileAsync(name)` (the session then finds the names equal and does nothing), or without the engine set `lastProfile` with `ApplyAndWriteAsync`.

**App-wide settings** (`app.json`, whichever profile is loaded) go on the App settings page (`Pages/AppWide`): a property on `AppSettingsPageViewModel` reading and writing `App` (or a `HotkeySlot` with `isAppWide: true`) and a row in the page. The page also has the **folders**, behind `IFolderActions` (folder dialog, Explorer, restart) so tests answer in code: the log folder is `App.LogFolder` (an edit saved like any other; on Save the settings log moves there at once, and the engine's when it reloads); the settings folder is changed at once with `SettingsLocation` (`Kaos.Core/Settings`): after a short confirm, write the pointer file `location.json` in the default folder (`WritePointer`), then restart the engine (`--replace`, when it was running) and the window (`--after`). Nothing is copied, moved or deleted: a folder without settings starts with the defaults. Changing it isn't offered with unsaved changes or with `--settings-root`.

**Thumbnails preview.** The Thumbnails page's title and preview sit above its `ScrollViewer`, so the preview stays in view. `ThumbnailsPageViewModel.Preview` is a `ThumbnailPreview` (WPF-free: sizes, colors, and alignments and the label margin as strings the bindings convert) at the shared thumbnail size, made again whenever any property of the page changes.

Profile operations: after creating, renaming or deleting a file, call `Session.RefreshProfileNames()`; after renaming the active profile, `Session.NotifyProfileRenamed(old, new)`; to change the active profile's or `app.json`'s file as part of the operation, `Session.ApplyAndWriteAsync` (never write those files with `Store` directly); `Session.Load(name)` opens a profile without asking. The Profiles page's **Import…** reads picked files of either version with `ProfileImporter.ReadFiles` (`Kaos.Core/Import`): this version's profiles (a `schema` number at the top) as they are, 1.x profiles converted by `AhkImporter`. The picked profiles are shown in a modal dialog (`ImportWindow`, a view over `ImportViewModel`). **Export…** copies the selected profile's saved file (the working copy only when it has no file yet). The file dialogs and the import dialog are behind `IProfileDialogs`, so tests answer them in code. The list's order is `profileOrder` in `app.json`, used only by this list and written at once with `ApplyAndWriteAsync` (not an edit waiting for Save). The details pane beside the list holds the active profile's own settings: the app-wide Load hotkey (a `switchProfile` binding in `app.json` for the active profile; renaming the profile updates it), the hotkey scope drop-down (`HotkeyScopeViewModel`), the Pause live previews hotkey, and Clients (`ClientSettingsViewModel`, with the Toggle minimize inactive and Minimize all hotkeys, and Hide active client's thumbnail, stored as `Thumbnails.HideActive`; the client layout buttons are in the top bar). To add a section, add a view model property on `ProfilesPageViewModel` and a header and rows in the pane. Requests that need the engine (layouts, recording) are disabled while `Engine.IsConnected` is false (give such buttons `ToolTipService.ShowOnDisabled="True"` so their tooltip still shows).

**Show state through controls, not text.** Keep labels short; prefer enabled/disabled buttons with tooltips, badges and the status dot over status lines, hints and explanations. Use a message dialog only for real failures.

### XAML

Pages are `UserControl`s inside a `ScrollViewer`, content in a `StackPanel Margin="32,24,32,32" MaxWidth="1000"` as the existing pages do. Use the shared resources rather than colors and sizes of your own, and `DynamicResource` for theme brushes (`TextFillColorSecondaryBrush`, `SystemFillColorCriticalBrush`, `CardBackgroundFillColorDefaultBrush`...).

- Text styles: `PageTitleStyle`, `SectionHeaderStyle`, `HintTextStyle`, `ErrorTextStyle`, `WarningTextStyle`, `FieldLabelStyle`, `IconStyle` (Segoe Fluent Icons glyph; `IconFont` is the font family).
- `CardStyle` (a `Border` grouping settings), `IconButtonStyle` (a button whose content is a glyph; give it a ToolTip), `IconToggleButtonStyle` (the same for a `ToggleButton`), `AccentButtonStyle` (Fluent's, for the main action).
- Converters: `VisibleWhenTrue`, `VisibleWhenFalse`, `VisibleWhenSet` (not null, empty string or empty collection), `VisibleWhenEmpty`, `Not`, `ColorToBrush` (`RgbColor` or `RgbColor?`).
- Text boxes bound to the model: use `UpdateSourceTrigger=PropertyChanged`, so Save sees what was typed.
- A button whose content has its own colors (a red icon, say) isn't dimmed by the theme when disabled: dim it yourself, as `HotkeyBox` does.

Add `xmlns:controls="clr-namespace:Kaos.Settings.Controls"` for the controls below.

## Shared controls

- **`SettingRow`**: a card with `Header`, optional `Description` and `Glyph` on the left, its content (the control) on the right. Don't use `Description` to explain a setting (keep the UI terse); it's only for a value worth showing, such as a folder's path.
  `<controls:SettingRow Header="Opacity"><controls:NumberBox .../></controls:SettingRow>`
- **`NumberBox`**: a plain text box (no spin buttons) of a fixed width, so it doesn't change size while typing. `Value` (int, two-way), `Minimum`, `Maximum`, `Step`, `Suffix` ("%", "ms", "px", shown as text after the box). Valid in-range text is passed on as typed; out of range shows red and goes to the nearest limit when focus leaves or Enter is pressed. The Up and Down keys step by `Step`, and so does the mouse wheel while the box has the focus (otherwise the wheel scrolls the page). Use the model's limits (see `ThumbnailSettings.Validate`).
- **`ColorPicker`**: `Color` (two-way; bind to an `RgbColor` or to an `RgbColor?`). For a nullable color set `AllowDefault="True"` and `DefaultColor` (the color used when null, shown as the preview); an empty text box (or Clear in the flyout) then sets null, and the empty box is all that says so (no "Default" label). Swatches, the session's recent colors, a `#RRGGBB` box and "More colors…" (the Windows color dialog). A shorter entry is completed when it's finished (Enter or leaving the box): three digits are `#RGB` shorthand (`F80` is `#FF8800`), anything else is filled with zeros on the right (`FF` is `#FF0000`, `00FF` is `#00FF00`).
- **`FontPicker`**: `FontName` (string, two-way). Installed GDI fonts (the ones the engine draws with) with type-to-search; Up/Down/Enter/Escape work in the box; a font that isn't installed shows a warning icon. `FontPicker.InstalledFonts` lists them.
- **`HotkeyBox`**: `Hotkey` (`Hotkey?`, two-way), `Problem` (string: a red outline, with the text as the box's tooltip), read-only `HasError` and `IsRecording`, optional `Engine` (defaults to the app's connection). Typed text is parsed with `Hotkey.TryParse` as you type: valid text sets `Hotkey` at once; an empty box or the clear button (✕) sets null; invalid text shows the error under the box and leaves `Hotkey` at its last good value (Escape puts the text back). Record asks the engine to record the next combination (15 seconds; Escape on its own cancels, handled by the engine); the button is disabled with a tooltip while the engine isn't running.

## Building and publishing

`dotnet build app/Kaos.sln` builds it with everything else. To publish the self-contained single exe (about 70 MB):

```
dotnet publish app/src/Kaos.Settings -p:PublishProfile=win-x64
```

The output goes to `bin/publish/win-x64/`; put `KAOS-Manager-Settings.exe` next to `KAOS-Manager.exe`. To try it on test files without the real settings: `KAOS-Manager-Settings.exe --settings-root <folder>` (it then talks to a test engine started with the same folder). Each settings folder has its own single-instance names, so windows on different test folders can be open at once next to the normal one.

The shell's navigation items, the active profile's name and the Save and Cancel buttons have UI Automation names, so the window can be checked with UI Automation (Inspect, or `System.Windows.Automation` from PowerShell).
