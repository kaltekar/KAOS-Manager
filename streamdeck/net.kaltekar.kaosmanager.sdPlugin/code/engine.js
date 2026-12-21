'use strict';
// The connection to the KAOS Manager engine: its named pipe, one JSON message per line (see
// app/src/Kaos.Core/Protocol). The plugin is only a client: it asks the engine to switch profiles and run
// actions, and shows what the engine reports. It never sends input to anything.

const net = require('node:net');
const { execFileSync } = require('node:child_process');
const { EventEmitter } = require('node:events');

const PROTOCOL_VERSION = 1;
const RETRY_MS = 3000;
const POLL_MS = 5000;
const REQUEST_TIMEOUT_MS = 10000;
// Longest partial line kept from the pipe
const MAX_LINE = 1024 * 1024;

/** The pipe is per Windows user: KAOS-Manager-<SID>. */
function userSid() {
  try {
    // Windows' own whoami, by path: another one earlier on PATH (Git's, say) takes other arguments
    const whoami = require('node:path').join(process.env.SystemRoot || 'C:\\Windows', 'System32', 'whoami.exe');
    const out = execFileSync(whoami, ['/user', '/fo', 'csv', '/nh'], { encoding: 'utf8', windowsHide: true });
    const match = out.match(/"(S-[0-9-]+)"/);
    if (match) return match[1];
  } catch {
    // Falls back to the name, as the engine does when it has no SID
  }
  return process.env.USERNAME || '';
}

function emptyState() {
  return { profile: '', profiles: [], groups: [], onlineCharacters: [], suspended: false, previewsPaused: false, minimizeInactive: false, profileIcons: {} };
}

class Engine extends EventEmitter {
  #log;
  #socket = null;
  #buffer = '';
  #nextId = 1;
  #pending = new Map();
  #retryTimer = null;
  #pollTimer = null;
  #pipes;

  /** True once hello, subscribe and the first state have gone through. */
  connected = false;
  state = emptyState();

  constructor(log) {
    super();
    this.#log = log;
    const base = 'KAOS-Manager-' + userSid();
    // The normal engine first; a test copy (--settings-root) listens on the -test pipe
    this.#pipes = [base, base + '-test'];
  }

  start() {
    this.#connect(0);
  }

  /** Sends a request and resolves with the engine's response (which may be an error response). */
  request(message, timeoutMs = REQUEST_TIMEOUT_MS) {
    if (!this.#socket) return Promise.reject(new Error('The engine is not running.'));
    const id = this.#nextId++;
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        this.#pending.delete(id);
        reject(new Error(`No answer to ${message.type}.`));
      }, timeoutMs);
      this.#pending.set(id, { resolve, reject, timer });
      this.#socket.write(JSON.stringify({ ...message, id }) + '\n');
    });
  }

  /** Asks for the state again and announces it. */
  async refresh() {
    if (!this.connected) return;
    try {
      const response = await this.request({ type: 'getState' });
      if (response.type === 'state') this.#setState(response.state);
    } catch (e) {
      this.#log(`getState failed: ${e.message}`);
    }
  }

  // Tries each pipe in turn; when none answers, tries again a little later
  #connect(index) {
    if (index >= this.#pipes.length) {
      this.#retryTimer = setTimeout(() => this.#connect(0), RETRY_MS);
      return;
    }
    const name = this.#pipes[index];
    const socket = net.connect('\\\\.\\pipe\\' + name);
    let opened = false;
    socket.setEncoding('utf8');
    socket.on('connect', () => {
      opened = true;
      this.#socket = socket;
      this.#buffer = '';
      this.#handshake(name);
    });
    socket.on('data', (chunk) => this.#onData(chunk));
    socket.on('error', (e) => {
      if (!opened) {
        socket.destroy();
        this.#connect(index + 1);
      } else {
        this.#log(`Pipe error: ${e.message}`);
      }
    });
    socket.on('close', () => {
      if (opened) this.#onClosed();
    });
  }

  async #handshake(name) {
    try {
      const hello = await this.request({ type: 'hello', protocolVersion: PROTOCOL_VERSION, client: 'streamdeck' });
      if (hello.type !== 'helloResponse') throw new Error(hello.message || `Unexpected answer ${hello.type}.`);
      await this.request({ type: 'subscribe' });
      const response = await this.request({ type: 'getState' });
      if (response.type !== 'state') throw new Error(response.message || `Unexpected answer ${response.type}.`);
      this.connected = true;
      this.#log(`Connected to the engine ${hello.appVersion} on ${name.endsWith('-test') ? 'the test pipe' : 'its pipe'}.`);
      this.#setState(response.state);
      this.#pollTimer = setInterval(() => this.refresh(), POLL_MS);
    } catch (e) {
      this.#log(`Connecting to the engine failed: ${e.message}`);
      this.#socket?.destroy();
    }
  }

  #onData(chunk) {
    this.#buffer += chunk;
    if (this.#buffer.length > MAX_LINE) {
      this.#log(`The engine sent more than ${MAX_LINE} characters without a line break; dropping the connection.`);
      this.#buffer = '';
      this.#socket?.destroy();
      return;
    }
    let newline;
    while ((newline = this.#buffer.indexOf('\n')) >= 0) {
      const line = this.#buffer.slice(0, newline).trim();
      this.#buffer = this.#buffer.slice(newline + 1);
      if (!line) continue;
      let message;
      try {
        message = JSON.parse(line);
      } catch {
        this.#log('The engine sent a line that is not JSON.');
        continue;
      }
      const pending = message.id ? this.#pending.get(message.id) : undefined;
      if (pending) {
        this.#pending.delete(message.id);
        clearTimeout(pending.timer);
        pending.resolve(message);
      } else {
        this.#onEvent(message);
      }
    }
  }

  #onEvent(message) {
    if (!this.connected) return;
    const s = this.state;
    switch (message.type) {
      case 'profileChanged':
        s.profile = message.profile;
        this.emit('change');
        // The new profile has other groups
        this.refresh();
        break;
      case 'characterOnline':
        if (!s.onlineCharacters.some((c) => sameName(c, message.character))) s.onlineCharacters.push(message.character);
        this.emit('change');
        break;
      case 'characterOffline':
        s.onlineCharacters = s.onlineCharacters.filter((c) => !sameName(c, message.character));
        this.emit('change');
        break;
      case 'suspendedChanged':
        s.suspended = !!message.suspended;
        this.emit('change');
        break;
      case 'settingsChanged':
        this.refresh();
        break;
    }
  }

  #onClosed() {
    const wasConnected = this.connected;
    this.#socket = null;
    this.connected = false;
    this.state = emptyState();
    clearInterval(this.#pollTimer);
    for (const { reject, timer } of this.#pending.values()) {
      clearTimeout(timer);
      reject(new Error('The engine closed the connection.'));
    }
    this.#pending.clear();
    if (wasConnected) {
      this.#log('The engine went away; reconnecting.');
      this.emit('change');
    }
    this.#retryTimer = setTimeout(() => this.#connect(0), RETRY_MS);
  }

  #setState(state) {
    const next = { ...emptyState(), ...state };
    // The regular refresh usually finds nothing new
    if (JSON.stringify(next) === JSON.stringify(this.state)) return;
    this.state = next;
    this.emit('change');
  }
}

function sameName(a, b) {
  return (a || '').trim().toLowerCase() === (b || '').trim().toLowerCase();
}

module.exports = { Engine, sameName };
