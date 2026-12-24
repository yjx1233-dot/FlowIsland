'use strict';

const session = crypto.randomUUID();
let port, timer, active, running = false, again = false;

function send(item, name, count, state) {
  if (!port) {
    const connection = chrome.runtime.connectNative('io.flowisland.downloads');
    connection.onDisconnect.addListener(() => {
      void chrome.runtime.lastError;
      if (port === connection) port = null;
    });
    port = connection;
  }
  const received = item.bytesReceived;
  const total = item.totalBytes;
  if (!Number.isSafeInteger(received) || received < 0) return;
  port.postMessage([session + '-' + item.id, name, received,
    Number.isSafeInteger(total) && total > 0 && total >= received ? total : -1,
    count, state]);
}

// onChanged does not report every byte. Poll only while a download is live.
async function refresh() {
  if (running) { again = true; return; }
  running = true;
  clearTimeout(timer);
  let polling = false;
  try {
    const list = await chrome.downloads.search({ state: 'in_progress', orderBy: ['-startTime'] });
    const visible = list.filter(item => !item.incognito && !item.paused);
    polling = visible.length > 0;
    const ready = visible.filter(item => item.filename && item.filename.split(/[\\/]/).pop());
    if (ready.length) {
      const item = ready[0];
      active = { id: item.id, name: item.filename.split(/[\\/]/).pop(), bytesReceived: item.bytesReceived };
      send(item, active.name, ready.length, 'active');
    } else if (active) {
      // Only inspect the just-observed ID. A missing item, pause or interruption
      // must never be promoted to a successful completion.
      const [item] = await chrome.downloads.search({ id: active.id });
      if (item && !item.incognito && item.state === 'complete') {
        send(item, item.filename.split(/[\\/]/).pop() || active.name, 0, 'complete');
      } else {
        send(active, active.name, 0, 'cancel');
      }
      active = null;
    }
  } catch {
    // Uninstalled host, closed port or unavailable API: disk monitoring remains.
    if (port) port.disconnect();
    port = null;
  } finally {
    running = false;
    if (again) { again = false; timer = setTimeout(refresh, 0); }
    else if (polling) timer = setTimeout(refresh, 750);
    else if (port) {
      timer = setTimeout(() => { if (port) port.disconnect(); port = null; }, 1000);
    }
  }
}

chrome.downloads.onCreated.addListener(item => { if (!item.incognito) refresh(); });
chrome.downloads.onChanged.addListener(delta => {
  if (delta.filename || delta.state || delta.paused || delta.totalBytes) refresh();
});
chrome.runtime.onStartup.addListener(refresh);
chrome.runtime.onInstalled.addListener(refresh);
