# Switch profile

## Description

Loads one KAOS Manager profile. A KAOS Manager profile is a saved setup for EVE Online clients; it isn't a Stream Deck profile.

## Pre-requisites

KAOS Manager, a Windows app that manages EVE Online client windows, installed on this PC. It has to be running for a press to work; otherwise the key shows an alert.

The key needs the **profile** name. Call `get_kaos_manager_names` to get the real names. Never guess one. If it reports that KAOS Manager isn't running, ask the user to start it, or to tell you the exact name.

The key writes its own title, so don't set one. The key's picture belongs to the KAOS Manager profile, and the user picks it in the key's settings in Stream Deck.

## Interaction

A press loads the profile. The key is lit while that profile is loaded.

Only press this key when the user asks for it: it acts on their running game clients' windows. KAOS Manager sends no input to the game.
