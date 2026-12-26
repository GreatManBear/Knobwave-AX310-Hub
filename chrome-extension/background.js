const hub = 'http://localhost:47310';
const send = (path, body) => fetch(hub + path, { method: 'POST', body: JSON.stringify(body) }).then(r => r.ok).catch(() => false);

chrome.runtime.onInstalled.addListener(() => {
  chrome.contextMenus.create({ id: 'link', title: 'Play link on AX310', contexts: ['link'] });
  chrome.contextMenus.create({ id: 'page', title: 'Play this page on AX310', contexts: ['page', 'video'] });
});
chrome.contextMenus.onClicked.addListener((info, tab) => info.menuItemId === 'link' ? send('/play', { url: info.linkUrl, time: 0 }) : playTab(tab));
chrome.action.onClicked.addListener(playTab);

// On YouTube the page script knows the position; elsewhere just send the address.
async function playTab(tab) {
  const ok = await chrome.tabs.sendMessage(tab.id, 'play-on-deck').catch(() => null);
  if (ok === null) await send('/play', { url: tab.url, time: 0 });
}
chrome.runtime.onMessage.addListener((m, sender, reply) => { send(m.path, m.body).then(reply); return true; });

// The line between a playing tab and Knobwave: what plays and its picture one way, play, pause and so on the other.
chrome.runtime.onConnect.addListener(port => {
  if (port.name !== 'video') return;
  const line = new WebSocket(hub.replace('http', 'ws') + '/live'), early = [];
  line.onopen = () => { for (const m of early.splice(0)) line.send(m); };
  line.onmessage = e => { const m = JSON.parse(e.data); if (m.do !== 'ping') port.postMessage(m); };
  line.onclose = () => { try { port.postMessage({ do: 'stop' }); } catch { } port.disconnect(); }; // Knobwave is gone: no more pictures
  port.onDisconnect.addListener(() => line.close());
  port.onMessage.addListener(m => {
    if (m.picture) { if (line.readyState === 1 && line.bufferedAmount < 300000) line.send(Uint8Array.fromBase64(m.picture)); }
    else if (line.readyState === 1) line.send(JSON.stringify(m)); else if (line.readyState === 0) early.push(JSON.stringify(m));
  });
});
