// Adds the deck button to the YouTube player and tells the hub what is playing, so the deck can offer to take over.
const video = () => document.querySelector('#movie_player video');
// Where YouTube's own volume slider stands, 0 to 1.
const volume = () => { const p = document.querySelector('.ytp-volume-panel')?.getAttribute('aria-valuenow'); return p == null ? undefined : p / 100; };
const title = () => document.title.replace(/^\(\d+\) /, '').replace(/ - YouTube$/, '');
const watching = () => location.pathname === '/watch' || location.pathname.startsWith('/shorts/');
const send = (path, body) => chrome.runtime.sendMessage({ path, body }).catch(() => false);

async function playOnDeck() {
  const v = video(); if (!watching()) return false;
  const ok = await send('/play', { url: location.href, title: title(), time: v ? v.currentTime : 0, volume: volume(), share: true });
  if (!ok) flash('Knobwave is not running');
  return ok;
}
function flash(text) {
  const d = document.createElement('div'); d.textContent = text;
  d.style.cssText = 'position:fixed;left:50%;bottom:80px;transform:translateX(-50%);background:#1d2025;color:#f2eee6;font:500 15px system-ui;padding:12px 18px;border-radius:10px;z-index:99999';
  document.body.append(d); setTimeout(() => d.remove(), 2500);
}
function addButton() {
  const bar = document.querySelector('#movie_player .ytp-right-controls'); if (!bar || document.getElementById('ax310-button')) return;
  const b = document.createElement('button'); b.id = 'ax310-button'; b.className = 'ytp-button'; b.title = 'Play on AX310'; b.setAttribute('aria-label', 'Play on AX310');
  b.style.cssText = 'display:inline-flex;align-items:center;justify-content:center;vertical-align:top';
  const NS = 'http://www.w3.org/2000/svg', s = document.createElementNS(NS, 'svg'); s.setAttribute('viewBox', '0 0 24 24'); s.style.cssText = 'width:24px;height:24px;flex:none';
  const p = document.createElementNS(NS, 'path'); p.setAttribute('fill', '#fff'); p.setAttribute('fill-rule', 'evenodd');
  p.setAttribute('d', 'M4 3h16a2 2 0 0 1 2 2v9a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2zm0 2v9h16V5zm6 1.5 5 3-5 3zM5 18h3v3H5zm5.500 0h3v3h-3zM16 18h3v3h-3z');
  s.append(p); b.append(s); b.addEventListener('click', e => { e.stopPropagation(); playOnDeck(); });
  bar.prepend(b);
}
let last = '';
function report(gone) {
  const v = video(), playing = !gone && watching() && v && !v.paused && document.querySelector('.ad-showing') === null;
  const key = playing ? location.href + Math.round(v.currentTime / 5) + '/' + volume() : ''; if (key === last) return; last = key;
  send('/now', playing ? { url: location.href, title: title(), time: v.currentTime, playing: true, volume: volume() } : {});
}
for (const e of ['playing', 'pause', 'seeked', 'ended', 'volumechange']) document.addEventListener(e, () => { addButton(); report(false); }, true);
document.addEventListener('yt-navigate-finish', () => { addButton(); report(false); });
window.addEventListener('pagehide', () => report(true));
chrome.runtime.onMessage.addListener((m, _, reply) => { if (m === 'play-on-deck') { if (!watching()) { reply(null); return; } playOnDeck().then(reply); return true; } });
addButton();
