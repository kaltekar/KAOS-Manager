'use strict';
// Shared by the property inspectors: the connection Stream Deck opens for them, the key's settings, and the
// lists the plugin sends from the engine (profiles, groups, online characters). Each page sets PI.onSettings
// and PI.onData.

const PI = {
  settings: {},
  data: { connected: false, profiles: [], groups: [], characters: [], icons: {} },
  onSettings: () => {},
  onData: () => {},
};

let socket = null;
let inspectorUuid = '';
let actionUuid = '';

// Called by Stream Deck when the inspector opens
window.connectElgatoStreamDeckSocket = (port, uuid, registerEvent, info, actionInfo) => {
  inspectorUuid = uuid;
  try {
    const action = JSON.parse(actionInfo);
    actionUuid = action.action;
    PI.settings = action.payload?.settings || {};
  } catch {
    PI.settings = {};
  }
  socket = new WebSocket('ws://127.0.0.1:' + port);
  socket.onopen = () => {
    socket.send(JSON.stringify({ event: registerEvent, uuid }));
    socket.send(JSON.stringify({ event: 'sendToPlugin', action: actionUuid, context: uuid, payload: { request: 'data' } }));
    PI.onSettings(PI.settings);
  };
  socket.onmessage = (e) => {
    const message = JSON.parse(e.data);
    if (message.event === 'sendToPropertyInspector') {
      PI.data = { ...PI.data, ...message.payload };
      PI.onData(PI.data);
    } else if (message.event === 'didReceiveSettings') {
      PI.settings = message.payload?.settings || {};
      PI.onSettings(PI.settings);
    }
  };
};

/** Saves changed settings; the plugin hears of them and redraws the key. */
function saveSettings(changes) {
  PI.settings = { ...PI.settings, ...changes };
  // Stream Deck doesn't send an inspector's own changes back to it, so it redraws here
  PI.onSettings(PI.settings);
  socket?.send(JSON.stringify({ event: 'setSettings', context: inspectorUuid, payload: PI.settings }));
}

/** Sends a request to the plugin (which may pass it on to the engine). */
function sendToPlugin(payload) {
  socket?.send(JSON.stringify({ event: 'sendToPlugin', action: actionUuid, context: inspectorUuid, payload }));
}

/** Fills a select with names, keeping the saved value selectable even when the engine doesn't list it. */
function fillSelect(select, names, current) {
  const list = [...names];
  if (current && !list.some((n) => n.toLowerCase() === current.toLowerCase())) list.unshift(current);
  select.replaceChildren(
    ...(current ? [] : [new Option('', '')]),
    ...list.map((n) => new Option(n, n, false, !!current && n.toLowerCase() === current.toLowerCase())),
  );
}
