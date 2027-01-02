'use strict';
// The connection to the Stream Deck app (SDK version 2 WebSocket protocol). Stream Deck starts the plugin
// with -port, -pluginUUID, -registerEvent and -info; Node 24's built-in WebSocket does the rest.

const { EventEmitter } = require('node:events');

class StreamDeck extends EventEmitter {
  #ws = null;
  #port;
  #uuid;
  #registerEvent;

  constructor(argv) {
    super();
    const args = {};
    for (let i = 0; i < argv.length - 1; i++) {
      if (argv[i].startsWith('-')) args[argv[i].slice(1)] = argv[i + 1];
    }
    this.#port = args.port;
    this.#uuid = args.pluginUUID;
    this.#registerEvent = args.registerEvent;
    try {
      this.info = JSON.parse(args.info || '{}');
    } catch {
      this.info = {};
    }
  }

  connect() {
    if (!this.#port) throw new Error('Started without -port: this runs from Stream Deck.');
    this.#ws = new WebSocket(`ws://127.0.0.1:${this.#port}`);
    this.#ws.addEventListener('open', () => this.#send({ event: this.#registerEvent, uuid: this.#uuid }));
    this.#ws.addEventListener('message', (e) => {
      let message;
      try {
        message = JSON.parse(e.data);
      } catch {
        return;
      }
      if (message.event) this.emit(message.event, message);
    });
    // Stream Deck starts the plugin again when it needs it
    this.#ws.addEventListener('close', () => this.emit('closed'));
  }

  setTitle(context, title) {
    this.#send({ event: 'setTitle', context, payload: { title, target: 0 } });
  }

  /** An image (data URI) for every state; none puts back the manifest's image. */
  setImage(context, image) {
    this.#send({ event: 'setImage', context, payload: image ? { image, target: 0 } : { target: 0 } });
  }

  setState(context, state) {
    this.#send({ event: 'setState', context, payload: { state } });
  }

  setFeedback(context, payload) {
    this.#send({ event: 'setFeedback', context, payload });
  }

  /** Shows one of the plugin's own Stream Deck profiles on a device; with none, goes back to the previous one. */
  switchToProfile(device, profile) {
    this.#send({ event: 'switchToProfile', context: this.#uuid, device, payload: profile ? { profile } : {} });
  }

  showAlert(context) {
    this.#send({ event: 'showAlert', context });
  }

  setSettings(context, settings) {
    this.#send({ event: 'setSettings', context, payload: settings });
  }

  sendToPropertyInspector(context, action, payload) {
    this.#send({ event: 'sendToPropertyInspector', context, action, payload });
  }

  /** Answers a request that has an id (an AI assistant's). Such an answer has no context. */
  reply(event, id, payload) {
    this.#send({ event, id, payload });
  }

  #send(message) {
    if (this.#ws?.readyState === WebSocket.OPEN) this.#ws.send(JSON.stringify(message));
  }
}

module.exports = { StreamDeck };
