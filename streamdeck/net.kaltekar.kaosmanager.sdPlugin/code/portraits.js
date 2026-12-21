'use strict';
// Character portraits from CCP's public web services, no login: ESI turns a name into a character ID, and
// the image server has the portrait. Each is fetched once and kept on disk (outside the plugin folder, so
// reinstalling the plugin keeps them). This talks to CCP's web API only, never to the game client.

const fs = require('node:fs');
const path = require('node:path');
const { EventEmitter } = require('node:events');

const ESI_IDS = 'https://esi.evetech.net/universe/ids/?datasource=tranquility';
// CCP's compatibility-date scheme replaces /latest/ and /vN/ paths; a fixed date keeps ESI's answers stable
const ESI_COMPATIBILITY_DATE = '2026-12-01';
const PORTRAIT = (id) => `https://images.evetech.net/characters/${id}/portrait?size=256`;
const VERSION = (() => {
  try {
    return String(JSON.parse(fs.readFileSync(path.join(__dirname, '..', 'manifest.json'), 'utf8')).Version).trim() || '0';
  } catch {
    return '0';
  }
})();
const HEADERS = {
  'User-Agent': `KAOS-Manager-StreamDeck/${VERSION} (+https://github.com/kaltekar/KAOS-Manager)`,
  Accept: 'application/json',
};
const MAX_IMAGE_BYTES = 512 * 1024;
const IMAGE_TYPES = new Set(['image/jpeg', 'image/png']);
const TIMEOUT_MS = 10000;
// After a failed fetch (no network, ESI down), when to try again
const RETRY_MS = 5 * 60 * 1000;
// A name ESI doesn't know (a typo, a deleted character) is asked again after this
const UNKNOWN_MS = 24 * 60 * 60 * 1000;

class Portraits extends EventEmitter {
  #dir;
  #log;
  #index = {};
  #images = new Map();
  #busy = new Set();
  #failedAt = new Map();

  constructor(dir, log) {
    super();
    this.#dir = dir;
    this.#log = log;
    try {
      this.#index = JSON.parse(fs.readFileSync(this.#indexFile(), 'utf8'));
    } catch {
      this.#index = {};
    }
  }

  /** The portrait as a data URI, or null while it's being fetched (a 'ready' event follows) or unknown. */
  get(name) {
    const key = (name || '').trim().toLowerCase();
    if (!key) return null;
    if (this.#images.has(key)) return this.#images.get(key);
    const entry = this.#index[key];
    if (entry?.file) {
      try {
        const image = 'data:image/jpeg;base64,' + fs.readFileSync(path.join(this.#dir, entry.file)).toString('base64');
        this.#images.set(key, image);
        return image;
      } catch {
        // The file went missing: fetch it again
      }
    }
    if (entry?.unknownAt && Date.now() - entry.unknownAt < UNKNOWN_MS) return null;
    if (Date.now() - (this.#failedAt.get(key) || 0) < RETRY_MS) return null;
    if (!this.#busy.has(key)) this.#fetch(name.trim(), key);
    return null;
  }

  async #fetch(name, key) {
    this.#busy.add(key);
    try {
      const ids = await fetch(ESI_IDS, {
        method: 'POST',
        headers: { ...HEADERS, 'Content-Type': 'application/json', 'X-Compatibility-Date': ESI_COMPATIBILITY_DATE },
        body: JSON.stringify([name]),
        signal: AbortSignal.timeout(TIMEOUT_MS),
      });
      if (!ids.ok) throw new Error(`ESI answered ${ids.status}`);
      const found = ((await ids.json()).characters || []).find((c) => c.name.toLowerCase() === key);
      if (!found) {
        this.#log(`No EVE character is called "${name}".`);
        this.#index[key] = { unknownAt: Date.now() };
        this.#save();
        return;
      }
      if (!Number.isSafeInteger(found.id) || found.id <= 0 || String(found.id).length > 12) throw new Error('ESI gave an invalid character id.');
      const picture = await fetch(PORTRAIT(found.id), { headers: { 'User-Agent': HEADERS['User-Agent'] }, signal: AbortSignal.timeout(TIMEOUT_MS) });
      if (!picture.ok) throw new Error(`The image server answered ${picture.status}`);
      const type = (picture.headers.get('content-type') || '').split(';')[0].trim().toLowerCase();
      if (!IMAGE_TYPES.has(type)) throw new Error(`The image server sent ${type || 'no content type'}, not an image.`);
      const length = Number(picture.headers.get('content-length'));
      if (length > MAX_IMAGE_BYTES) throw new Error('The portrait is too large.');
      const bytes = Buffer.from(await picture.arrayBuffer());
      if (bytes.length > MAX_IMAGE_BYTES) throw new Error('The portrait is too large.');
      const file = `${found.id}.jpg`;
      fs.mkdirSync(this.#dir, { recursive: true });
      fs.writeFileSync(path.join(this.#dir, file), bytes);
      this.#index[key] = { id: found.id, file };
      this.#save();
      this.#images.set(key, 'data:image/jpeg;base64,' + bytes.toString('base64'));
      this.#log(`Portrait of ${found.name} saved.`);
      this.emit('ready', name);
    } catch (e) {
      this.#failedAt.set(key, Date.now());
      this.#log(`Fetching the portrait of "${name}" failed: ${e.message}`);
    } finally {
      this.#busy.delete(key);
    }
  }

  #indexFile() {
    return path.join(this.#dir, 'index.json');
  }

  #save() {
    try {
      fs.mkdirSync(this.#dir, { recursive: true });
      fs.writeFileSync(this.#indexFile(), JSON.stringify(this.#index, null, 1));
    } catch (e) {
      this.#log(`Saving the portrait list failed: ${e.message}`);
    }
  }
}

module.exports = { Portraits };
