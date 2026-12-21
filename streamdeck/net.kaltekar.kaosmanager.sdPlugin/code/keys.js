'use strict';
// What the keys show and send: the engine's binding actions a key can run, and titles that fit a key.

const { sameName } = require('./engine');

// ## Actions a key can run, as the engine's binding actions

const ACTIONS = {
  toggleSuspend: { title: 'Suspend\nhotkeys', glyph: 'suspend', lit: (s) => s.suspended },
  togglePausePreviews: { title: 'Pause\npreviews', glyph: 'pausePreviews', lit: (s) => s.previewsPaused },
  toggleMinimizeInactive: { title: 'Minimize\ninactive', glyph: 'minimizeInactive', lit: (s) => s.minimizeInactive },
  minimizeAll: { title: 'Minimize\nall', glyph: 'minimizeAll' },
  activateCharacter: { title: (st) => wrap(st.character || 'Character'), glyph: 'character', lit: (s, st) => s.onlineCharacters.some((c) => sameName(c, st.character)) },
  cycleGroup: { title: (st) => wrap(st.group || 'Group'), glyph: (st) => (st.direction === 'back' ? 'groupBack' : 'groupForward') },
  openSettings: { title: 'Settings', glyph: 'settings' },
};

function actionMessage(settings) {
  const kind = settings.kind || 'toggleSuspend';
  switch (kind) {
    case 'openSettings':
      return { type: 'openSettings' };
    case 'activateCharacter':
      return { type: 'runAction', action: { type: kind, character: (settings.character || '').trim() } };
    case 'cycleGroup':
      return { type: 'runAction', action: { type: kind, group: (settings.group || '').trim(), direction: settings.direction === 'back' ? 'back' : 'forward' } };
    default:
      return { type: 'runAction', action: { type: kind } };
  }
}

/** Breaks a name into short lines at spaces (and after " - "), so it fits a key. */
function wrap(text, width = 9, maxLines = 4) {
  const words = String(text).replace(/\s+-\s+/g, ' - ').split(/\s+/).filter(Boolean);
  const lines = [];
  let line = '';
  for (const word of words) {
    if (line && (line + ' ' + word).length > width) {
      lines.push(line);
      line = word === '-' ? '' : word;
    } else {
      line = line ? (word === '-' ? line + ' -' : line + ' ' + word) : word === '-' ? '' : word;
    }
  }
  if (line) lines.push(line);
  return lines.slice(0, maxLines).join('\n');
}

module.exports = { ACTIONS, actionMessage, wrap };
