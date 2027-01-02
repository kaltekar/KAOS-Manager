'use strict';
// What an AI assistant in Stream Deck (8 and later) can ask the plugin: how an action's settings look
// (ea/<action>/settings-schema.json, the same files the manifest points at) and which names to put in them.
// It only reads what the engine already reported; it asks the engine for nothing and runs no actions.

const fs = require('node:fs');
const path = require('node:path');

const ACTIONS = ['panel', 'profile', 'action', 'dial'];
const names = (description) => ({ type: 'array', items: { type: 'string' }, description });

const NAMES_METHOD = {
  name: 'get_kaos_manager_names',
  description: 'Lists the names a KAOS Manager key needs: the profiles, the groups of the loaded profile and the characters that are logged in. Call this before writing any settings. It changes nothing.',
  inputSchema: { type: 'object', properties: {}, additionalProperties: false },
  outputSchema: {
    type: 'object',
    additionalProperties: false,
    required: ['running', 'profiles', 'groups', 'characters'],
    properties: {
      running: { type: 'boolean', description: 'Whether KAOS Manager is running. The lists are empty when it is not.' },
      loadedProfile: { type: 'string' },
      profiles: names('Every KAOS Manager profile.'),
      groups: names('The character groups of the loaded profile only.'),
      characters: names('The characters that are logged in now.'),
    },
  },
};

const failed = (code, message) => ({ error: { code, message } });

function assistantContext(uuid, prefix, log) {
  const action = ACTIONS.find((a) => prefix + a === uuid);
  if (!action) return failed(-32601, `No AI configuration for "${uuid}".`);
  try {
    const settingsSchema = JSON.parse(fs.readFileSync(path.join(__dirname, '..', 'ea', action, 'settings-schema.json'), 'utf8'));
    return { result: { settingsSchema, methods: [NAMES_METHOD], status: 'configure' } };
  } catch (e) {
    log(`Reading the AI settings schema failed: ${e.message}`);
    return failed(-32603, 'The settings schema could not be read.');
  }
}

function assistantMethod(name, engine) {
  if (name !== NAMES_METHOD.name) return failed(-32601, `Unknown method "${name}".`);
  const s = engine.state;
  return {
    result: {
      running: engine.connected,
      ...(s.profile && { loadedProfile: s.profile }),
      profiles: s.profiles,
      groups: s.groups,
      characters: s.onlineCharacters,
    },
  };
}

module.exports = { assistantContext, assistantMethod };
