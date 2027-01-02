# Stream Deck plugin

Keys that switch KAOS Manager's profile and run its actions, and a dial (Stream Deck +) that picks a profile. The plugin is only a client of the engine's pipe: the engine does everything, and the plugin sends no input to the game or anything else.

## Actions

- **Switch profile**: loads the profile chosen in its settings. Lit while that profile is loaded.
- **Action**: suspend hotkeys (lit while suspended), pause live previews (lit while paused), toggle minimize inactive, minimize all, a character (brings it to the front; lit while it's logged in), a group (next or previous member) or open settings.
- **KAOS panel**: opens the plugin's own Stream Deck profile, "KAOS Manager", and shows live info: the loaded profile as its title, a badge with the number of logged-in clients, an amber frame while hotkeys are suspended, dim while the engine isn't running. It shows the loaded profile's icon instead of the ALT mark when the profile has one. Set to Back, it returns to the previous Stream Deck profile (the starter profile has one in its top-left corner).
- **Profile dial**: turn to pick a profile, press (or tap the screen) to load it. An unpressed pick goes back to the loaded profile after a few seconds.

Key images:

- Each action has its own symbol; a key with an indicator dims its symbol when off and gets an accent frame when on.
- Each KAOS profile has a Stream Deck icon, chosen in a Switch profile key's settings: the logo (also the choice that leaves an image set with Stream Deck's "Set from file" alone), a symbol, initials or a character's portrait, in one of eight colors. It's kept in the KAOS profile's own file (`icon`, written by the engine through the `setProfileIcon` request), so every key for that profile and the KAOS panel show it. Keys set up before this kept the icon in their own settings; the plugin moves it into the profile the first time it sees such a key.
- A Character key, and a profile key set to Portrait, show the character's portrait (dimmed while the character is offline). Portraits come from CCP's public web services without logging in: ESI turns the name into a character ID, and images.evetech.net has the picture. Each is fetched once and kept in `%LOCALAPPDATA%\KAOS Manager\streamdeck\portraits`. Only the character's name is sent, and nothing goes to the game client.

A key that can't do its job (the engine isn't running, the character isn't logged in) shows Stream Deck's alert.

## AI assistants

Stream Deck 8 and later has an MCP server that lets an AI assistant work with Stream Deck. Through it, an assistant can:

- read what each of the four actions does and which settings it has;
- place and set up the plugin's keys;
- ask for the names those settings need, with the plugin's one method, `get_kaos_manager_names`: the profiles, the loaded profile's groups and the logged-in characters. It only reads what the engine already reported and changes nothing;
- press keys, but only on Stream Deck's virtual "MCP Deck". Such a press does what a press on a real key does. It can't turn dials.

## How it's built

Plain JavaScript on the Node.js 24 that Stream Deck ships, with no packages and no build step (Stream Deck SDK version 2, the WebSocket protocol):

- `code/plugin.js`: the keys and the dial.
- `code/engine.js`: the engine's pipe, `\\.\pipe\KAOS-Manager-<user SID>` (a test engine started with `--settings-root` uses the `-test` pipe, which the plugin tries when the normal one isn't there). It reconnects every few seconds while the engine isn't running.
- `code/streamdeck.js`: the connection to the Stream Deck app.
- `code/keys.js`: titles and the actions keys send.
- `code/icons.js`: the key images, drawn as SVG (symbols, initials, portraits); the property inspector uses it too.
- `code/tabler.js`: the symbols, from [Tabler Icons](https://tabler.io/icons) (MIT, `code/TABLER-LICENSE.txt`), fetched by `python streamdeck/make_tabler.py`; the icon list is in that script.
- `code/portraits.js`: fetches and keeps the portraits.
- `code/assistant.js`: answers an AI assistant's questions: an action's settings and `get_kaos_manager_names`.
- `ea/<action>/`: what an AI assistant reads about each action, named in `manifest.json`: `action.md` (what it does and needs) and `settings-schema.json` (its settings). Keep both in step with the action's settings in `ui/` and `code/`.
- `ui/`: the settings shown under a key in Stream Deck.
- `profiles/`: the Stream Deck profiles the KAOS panel key opens, one per 5 x 3 device type (Stream Deck, Stream Deck Mobile, Virtual Stream Deck), made by `python streamdeck/make_profiles.py` from a profile exported from the Stream Deck app (`profile-source/`). A plugin may only switch to profiles it ships, and a bundled profile installs only on its own device type. Stream Deck installs them once, with the plugin, as editable profiles; keep the name "KAOS Manager". To change the starting layout, export a new profile over the one in `profile-source/` and run the script again.
- `imgs/`: made by `python streamdeck/make_images.py` from `assets/logo-256.png`.

It needs Stream Deck 7 or later (for Node.js 24), and 8 or later for AI assistants. Its log is `logs/plugin.log` in the installed plugin folder.

## Installing

```powershell
powershell -ExecutionPolicy Bypass -File streamdeck\install.ps1
```

This copies the plugin to `%APPDATA%\Elgato\StreamDeck\Plugins` and restarts Stream Deck. Running it again updates the plugin; keys already placed keep their settings.

## Data sent to CCP

Only this plugin contacts CCP, for portraits on keys set to show one: it sends the character's name to CCP's ESI to look up its ID, then downloads the portrait from CCP's image server. The plugin sends nothing else over the internet.

An AI assistant you connect to Stream Deck can read the names of your profiles, groups and logged-in characters (see [AI assistants](#ai-assistants)). The plugin gives them only to Stream Deck, when the assistant asks.

## CCP Games

© 2014 CCP hf. All rights reserved. "EVE", "EVE Online", "CCP", and all related logos and images are trademarks or registered trademarks of CCP hf.

This material is used with limited permission of CCP Games. No official affiliation or endorsement by CCP Games is stated or implied.
