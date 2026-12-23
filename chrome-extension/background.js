const hub = 'http://localhost:47310';
const send = (path, body) => fetch(hub + path, { method: 'POST', body: JSON.stringify(body) }).then(r => r.ok).catch(() => false);

chrome.runtime.onInstalled.addListener(() => {
  chrome.contextMenus.create({ id: 'link', title: 'Play link on AX310', contexts: ['link'] });
  chrome.contextMenus.create({ id: 'page', title: 'Play this page on AX310', contexts: ['page', 'video'] });
});
chrome.contextMenus.onClicked.addListener((info, tab) => info.menuItemId === 'link' ? send('/play', { url: info.linkUrl, time: 0 }) : playTab(tab));
chrome.action.onClicked.addListener(playTab);

// On YouTube the page script knows the position and pauses the tab; elsewhere just send the address.
async function playTab(tab) {
  const ok = await chrome.tabs.sendMessage(tab.id, 'play-on-deck').catch(() => null);
  if (ok === null) await send('/play', { url: tab.url, time: 0 });
}
chrome.runtime.onMessage.addListener((m, sender, reply) => { send(m.path, m.body).then(reply); return true; });
