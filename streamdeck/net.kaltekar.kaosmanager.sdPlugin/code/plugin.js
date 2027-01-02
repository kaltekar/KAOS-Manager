'use strict';
// KAOS Manager for Stream Deck: keys that switch the engine's profile and run its actions, and a dial
// (Stream Deck +) that picks a profile. All the work is the engine's; this only asks it over its pipe.

const fs = require('node:fs');
const path = require('node:path');
const { Engine, sameName } = require('./engine');
const { StreamDeck } = require('./streamdeck');
const { ACTIONS, actionMessage, wrap } = require('./keys');
const Icons = require('./icons');
const { Portraits } = require('./portraits');
const { assistantContext, assistantMethod } = require('./assistant');

const PREFIX = 'net.kaltekar.kaosmanager.';
const PROFILE = PREFIX + 'profile';
const ACTION = PREFIX + 'action';
const DIAL = PREFIX + 'dial';
const PANEL = PREFIX + 'panel';

// The Stream Deck profiles the plugin ships (manifest Profiles), one per device type, which the KAOS panel
// key opens: Stream Deck, Stream Deck Mobile, Virtual Stream Deck (all 5 x 3)
const PANEL_PROFILES = { 0: 'profiles/KAOS Manager (Stream Deck)', 3: 'profiles/KAOS Manager (Mobile)', 11: 'profiles/KAOS Manager (Virtual)' };

// How long a profile turned to on the dial waits to be pressed before the dial shows the loaded one again
const DIAL_PICK_MS = 6000;

// ## Log: next to the plugin, kept small

const logFile = path.join(__dirname, '..', 'logs', 'plugin.log');
const MAX_LOG_BYTES = 256 * 1024;
try {
  fs.mkdirSync(path.dirname(logFile), { recursive: true });
  if (fs.existsSync(logFile) && fs.statSync(logFile).size > MAX_LOG_BYTES) fs.renameSync(logFile, logFile + '.old');
} catch {
  // Logging is best effort
}

function log(message) {
  const time = new Date().toISOString().replace('T', ' ').slice(0, 23);
  try {
    fs.appendFileSync(logFile, `${time} ${message}\n`);
  } catch {
    // Logging is best effort
  }
}

// ## State

const deck = new StreamDeck(process.argv.slice(2));
const engine = new Engine(log);
const dataDir = path.join(process.env.LOCALAPPDATA || path.join(__dirname, '..'), 'KAOS Manager', 'streamdeck');
const portraits = new Portraits(path.join(dataDir, 'portraits'), log);

// ## Profile icons
// Each KAOS profile's Stream Deck icon is kept in the profile itself (the engine's profile files) and comes
// with the engine's state, so Switch profile keys and the KAOS panel draw the same icon, set once per
// profile. Keys only remember which profile they load.

function iconOf(profile) {
  const icons = engine.state.profileIcons || {};
  const key = Object.keys(icons).find((name) => sameName(name, profile));
  return key ? icons[key] : null;
}

/** What a profile shows: { glyph, color } or { initials, color } or { image } (a portrait), or null for the logo. */
function faceOf(profile) {
  const icon = iconOf(profile);
  if (!icon) return null;
  const color = (Object.hasOwn(Icons.COLORS, icon.color) ? Icons.COLORS[icon.color] : Icons.COLORS.violet);
  switch (icon.kind) {
    case 'symbol':
      return { glyph: icon.symbol || 'crosshair', color };
    case 'initials':
      return { initials: (icon.initials || '').trim() || Icons.initialsOf(profile), color };
    case 'portrait': {
      const image = portraits.get(icon.character);
      return image ? { image, color } : { glyph: 'character', color };
    }
    default:
      return null;
  }
}

/**
 * Keys set up before icons moved into the profiles kept the icon in the key's own settings: the first time
 * such a key is seen with the engine running, its icon goes to the profile (unless the profile has one
 * already) and the key's settings drop it.
 */
// Symbols from before the Tabler set, as their Tabler names
const RENAMED_SYMBOLS = { mining: 'pick', cyno: 'flame', market: 'building-store', scout: 'eye', fleet: 'users-group' };

function moveKeyIcon(context, c) {
  const st = c.settings;
  if (!st.icon || c.moving || !engine.connected || !st.profile) return;
  c.moving = true;
  const icon =
    st.icon === 'glyph' ? { kind: 'symbol', symbol: (Object.hasOwn(RENAMED_SYMBOLS, st.glyph) ? RENAMED_SYMBOLS[st.glyph] : st.glyph) || 'crosshair', color: st.color }
    : st.icon === 'initials' ? { kind: 'initials', initials: st.initials || undefined, color: st.color }
    : st.icon === 'portrait' ? { kind: 'portrait', character: st.character, color: st.color }
    : null;
  const done = () => {
    c.settings = { profile: st.profile };
    deck.setSettings(context, c.settings);
    c.moving = false;
  };
  if (!icon || iconOf(st.profile)) return done();
  engine.request({ type: 'setProfileIcon', profile: st.profile, icon }).then(
    (r) => {
      if (r.type === 'error') log(`Moving the icon to "${st.profile}" failed: ${r.message}`);
      done();
      engine.refresh();
    },
    (e) => {
      log(`Moving the icon to "${st.profile}" failed: ${e.message}`);
      c.moving = false;
    },
  );
}

/** Every key and dial on the decks: context -> { action, settings, controller, pick, pickTimer }. */
const contexts = new Map();
/** Contexts whose property inspector is open. */
const inspectors = new Set();
/** Each device's type (Stream Deck's numbering), to pick the panel profile made for it. */
const deviceTypes = new Map((deck.info?.devices || []).map((d) => [d.id, d.type]));

// What each key last showed, so only changes go to Stream Deck
function setTitle(c, context, title) {
  if (c.shown.title !== title) deck.setTitle(context, (c.shown.title = title));
}

function setState(c, context, state) {
  if (c.shown.state !== state) deck.setState(context, (c.shown.state = state));
}

// A key starts with no image of the plugin's, so a Logo key leaves an image set from file alone
function setImage(c, context, image) {
  if (c.shown.image !== image) deck.setImage(context, (c.shown.image = image));
}

function setFeedback(c, context, feedback) {
  const json = JSON.stringify(feedback);
  if (c.shown.feedback !== json) {
    c.shown.feedback = json;
    deck.setFeedback(context, feedback);
  }
}

function render(context) {
  const c = contexts.get(context);
  if (!c) return;
  const s = engine.state;
  const on = engine.connected;
  switch (c.action) {
    case PROFILE: {
      const loaded = !!(on && c.settings.profile && sameName(s.profile, c.settings.profile));
      setTitle(c, context, wrap(c.settings.profile || 'Profile'));
      setState(c, context, loaded ? 1 : 0);
      setImage(c, context, profileImage(c.settings.profile, loaded));
      moveKeyIcon(context, c);
      break;
    }
    case ACTION: {
      const kind = ACTIONS[c.settings.kind] ? c.settings.kind : 'toggleSuspend';
      const a = ACTIONS[kind];
      setTitle(c, context, typeof a.title === 'function' ? a.title(c.settings) : a.title);
      const lit = on && !!a.lit?.(s, c.settings);
      setState(c, context, lit ? 1 : 0);
      // Every key dims while the engine isn't running, lit or not
      setImage(c, context, actionImage(kind, a, c.settings, !on ? false : a.lit ? lit : null));
      break;
    }
    case PANEL: {
      setTitle(c, context, on ? wrap(s.profile || '') : 'Offline');
      setState(c, context, on && s.suspended ? 1 : 0);
      setImage(c, context, Icons.panelKey({ connected: on, suspended: s.suspended, online: s.onlineCharacters.length, back: c.settings.mode === 'back', face: on ? faceOf(s.profile) : null }));
      break;
    }
    case DIAL: {
      const name = c.pick ?? s.profile;
      setFeedback(c, context, {
        title: c.pick && !sameName(c.pick, s.profile) ? 'Press to load' : 'Profile',
        value: on ? name || '' : '—',
      });
      break;
    }
  }
}

/** A Switch profile key's image: its profile's icon, or the logo (the manifest's image). */
function profileImage(profile, lit) {
  const face = faceOf(profile);
  if (!face) return null;
  if (face.image) return Icons.portraitKey(face.image, face.color, lit);
  if (face.glyph) return Icons.glyphKey(face.glyph, face.color, lit);
  return Icons.initialsKey(face.initials, face.color, lit);
}

/** An Action key's image: its glyph, or for a character the portrait once it's fetched. */
function actionImage(kind, a, st, lit) {
  if (kind === 'activateCharacter') {
    const portrait = portraits.get(st.character);
    if (portrait) return Icons.portraitKey(portrait, null, lit);
  }
  return Icons.glyphKey(typeof a.glyph === 'function' ? a.glyph(st) : a.glyph, null, lit);
}

function renderAll() {
  for (const context of contexts.keys()) render(context);
  for (const context of inspectors) sendInspectorData(context);
}

function sendInspectorData(context) {
  const c = contexts.get(context);
  if (!c) return;
  const s = engine.state;
  deck.sendToPropertyInspector(context, c.action, {
    connected: engine.connected,
    profiles: s.profiles,
    groups: s.groups,
    characters: s.onlineCharacters,
    icons: s.profileIcons || {},
  });
}

// ## What the keys and dial do

async function send(context, message) {
  try {
    const response = await engine.request(message);
    if (response.type === 'error') {
      log(`${message.type} refused: ${response.message}`);
      deck.showAlert(context);
    }
  } catch (e) {
    log(`${message.type} failed: ${e.message}`);
    deck.showAlert(context);
  }
  engine.refresh();
}

function onKeyDown(context, device) {
  const c = contexts.get(context);
  if (!c) return;
  // Switching Stream Deck profiles needs no engine
  if (c.action === PANEL) {
    if (c.settings.mode === 'back') {
      deck.switchToProfile(device, null);
      return;
    }
    const profile = PANEL_PROFILES[deviceTypes.get(device)];
    if (profile) deck.switchToProfile(device, profile);
    else {
      log(`No KAOS Manager Stream Deck profile for this device (type ${deviceTypes.get(device)}).`);
      deck.showAlert(context);
    }
    return;
  }
  if (!engine.connected) {
    deck.showAlert(context);
    return;
  }
  if (c.action === PROFILE) {
    if (!c.settings.profile) deck.showAlert(context);
    else send(context, { type: 'switchProfile', profile: c.settings.profile });
  } else if (c.action === ACTION) {
    send(context, actionMessage(c.settings));
  }
}

function onDialRotate(context, ticks) {
  const c = contexts.get(context);
  const profiles = engine.state.profiles;
  if (!c || !engine.connected || profiles.length === 0) return;
  const from = c.pick ?? engine.state.profile;
  let index = profiles.findIndex((p) => sameName(p, from));
  if (index < 0) index = 0;
  index = (((index + ticks) % profiles.length) + profiles.length) % profiles.length;
  c.pick = profiles[index];
  clearTimeout(c.pickTimer);
  c.pickTimer = setTimeout(() => {
    c.pick = null;
    render(context);
  }, DIAL_PICK_MS);
  render(context);
}

function onDialPress(context) {
  const c = contexts.get(context);
  if (!c) return;
  if (!engine.connected) {
    deck.showAlert(context);
    return;
  }
  const pick = c.pick;
  clearTimeout(c.pickTimer);
  c.pick = null;
  if (pick && !sameName(pick, engine.state.profile)) send(context, { type: 'switchProfile', profile: pick });
  render(context);
}

// ## Stream Deck events

deck.on('willAppear', (m) => {
  contexts.set(m.context, { action: m.action, settings: m.payload?.settings || {}, controller: m.payload?.controller, pick: null, pickTimer: null, shown: { image: null } });
  render(m.context);
});

deck.on('willDisappear', (m) => {
  const c = contexts.get(m.context);
  if (c) clearTimeout(c.pickTimer);
  contexts.delete(m.context);
  inspectors.delete(m.context);
});

deck.on('didReceiveSettings', (m) => {
  const c = contexts.get(m.context);
  if (!c) return;
  c.settings = m.payload?.settings || {};
  render(m.context);
});

deck.on('deviceDidConnect', (m) => deviceTypes.set(m.device, m.deviceInfo?.type));
deck.on('keyDown', (m) => onKeyDown(m.context, m.device));
// Stream Deck flips a two-state key by itself when it's released; put back the state the engine reports
deck.on('keyUp', (m) => {
  const c = contexts.get(m.context);
  if (!c) return;
  c.shown.state = undefined;
  render(m.context);
});
deck.on('dialRotate', (m) => onDialRotate(m.context, m.payload?.ticks || 0));
deck.on('dialDown', (m) => onDialPress(m.context));
deck.on('touchTap', (m) => onDialPress(m.context));

deck.on('propertyInspectorDidAppear', (m) => {
  inspectors.add(m.context);
  sendInspectorData(m.context);
});
deck.on('propertyInspectorDidDisappear', (m) => inspectors.delete(m.context));
deck.on('sendToPlugin', (m) => {
  const p = m.payload || {};
  if (p.request === 'data') sendInspectorData(m.context);
  // A Switch profile key's settings changed its profile's icon (null puts back the logo)
  else if (p.request === 'setIcon' && p.profile) send(m.context, { type: 'setProfileIcon', profile: p.profile, icon: p.icon || undefined });
});

// An AI assistant in Stream Deck (8 and later) asks what an action's settings are, and for the names they use
deck.on('getConfigurationContext', (m) => deck.reply('didReceiveConfigurationContext', m.id, assistantContext(m.action, PREFIX, log)));
deck.on('invokeMethod', (m) => deck.reply('didInvokeMethod', m.id, assistantMethod(m.payload?.name, engine)));

deck.on('closed', () => process.exit(0));

engine.on('change', renderAll);
portraits.on('ready', renderAll);

log(`Plugin starting (Stream Deck ${deck.info?.application?.version || '?'}, Node ${process.version}).`);
deck.connect();
engine.start();

