# Action

## Description

Runs one KAOS Manager action: suspend its hotkeys, pause its live previews, minimize clients, bring one character's client to the front, step through a group of characters, or open its settings.

## Pre-requisites

KAOS Manager, a Windows app that manages EVE Online client windows, installed on this PC. It has to be running for a press to work; otherwise the key shows an alert.

Set **kind**. Two kinds need more:

- **activateCharacter** needs **character**.
- **cycleGroup** needs **group**, and **direction** to go backwards.

Call `get_kaos_manager_names` to get the real names. Never guess one. If it reports that KAOS Manager isn't running, ask the user to start it, or to tell you the exact name. It lists only characters that are logged in and groups of the loaded profile, so a name the user gives can still be right when it isn't listed.

The key writes its own title, so don't set one.

## Interaction

A press runs the action. The keys for suspend, pause and minimize inactive toggle, and are lit while on. A character key is lit while that character is logged in, and shows an alert if they aren't.

Only press this key when the user asks for it: it acts on their running game clients' windows. KAOS Manager sends no input to the game.
