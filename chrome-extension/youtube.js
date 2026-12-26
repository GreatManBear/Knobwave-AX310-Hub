// Adds the deck button to the YouTube player and tells the hub what is playing, so the deck can offer to take over.
const video = () => document.querySelector('#movie_player video');
// Where YouTube's own volume slider stands, 0 to 1.
const volume = () => { const p = document.querySelector('.ytp-volume-panel')?.getAttribute('aria-valuenow'); return p == null ? undefined : p / 100; };
const own = () => location.pathname === '/watch' || location.pathname.startsWith('/shorts/');
// In YouTube's small player a video goes on while the page around it is another one. Closed, that player is still there but takes no room.
const small = () => { const v = video(); return !own() && !!v && v.readyState > 0 && (!v.paused || v.getClientRects().length > 0); };
const watching = () => own() || small();
// The page's address and title are the video's own only on its own page; elsewhere the player knows them.
let before = { url: '', title: '' };
const pageTitle = () => document.title.replace(/^\(\d+\) /, '').replace(/ - YouTube$/, '');
const titleLink = () => document.querySelector('#movie_player .ytp-title-link');
function address() {
  if (own()) return location.href; const a = titleLink()?.href, id = document.querySelector('ytd-watch-flexy[video-id]')?.getAttribute('video-id');
  return a && /[?&]v=[\w-]/.test(a) ? a : id ? 'https://www.youtube.com/watch?v=' + id : before.url || location.href;
}
const title = () => own() ? pageTitle() : navigator.mediaSession?.metadata?.title || titleLink()?.textContent.trim() || before.title || pageTitle();
const send = (path, body) => chrome.runtime.sendMessage({ path, body }).catch(() => false);

async function playOnDeck() {
  const v = video(); if (!watching()) return false;
  const ok = await send('/play', { url: address(), title: title(), time: v ? v.currentTime : 0, volume: volume(), share: true });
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
  const key = playing ? address() + Math.round(v.currentTime / 5) + '/' + volume() : ''; if (key === last) return; last = key;
  if (playing && own()) before = { url: location.href, title: title() };
  send('/now', playing ? { url: address(), title: title(), time: v.currentTime, playing: true, volume: volume() } : {});
}

// ---- The line to Knobwave. It is open while a video plays; the picture is only sent while the deck shows it.
const id = crypto.randomUUID(); let port = null, live = 0, quality = .85, grabbing = null, told = 0, pictured = 0;
function link() {
  if (port || !chrome.runtime?.id) return;
  port = chrome.runtime.connect({ name: 'video' }); port.onMessage.addListener(order); tell();
  port.onDisconnect.addListener(() => { port = null; if (live) setTimeout(link, 500); }); // the extension fell asleep
}
function tell() {
  if (!port) return; const v = video(); told = performance.now();
  port.postMessage({ id, url: address(), title: title(), video: !!v && watching(), time: v?.currentTime ?? 0, duration: Number.isFinite(v?.duration) ? v.duration : 0, playing: !!v && !v.paused, rate: v?.playbackRate ?? 1, captions: captions()?.getAttribute('aria-pressed') === 'true' });
}
const captions = () => document.querySelector('.ytp-subtitles-button');
function order(m) {
  const v = video();
  switch (m.do) {
    case 'start': quality = m.quality / 100; live++; grab(); break;
    case 'stop': live = 0; release(); break;
    case 'play': v?.play().catch(() => {}); break;
    case 'pause': v?.pause(); break;
    case 'seek': if (v) v.currentTime = Math.max(0, Math.min(m.time, v.duration || m.time)); break;
    case 'speed': if (v) { const s = [1, 1.25, 1.5, 2]; v.playbackRate = s[(s.indexOf(v.playbackRate) + 1) % s.length]; } break;
    case 'captions': captions()?.click(); setTimeout(tell, 100); break;
    case 'next': document.querySelector('.ytp-next-button')?.click(); break;
  }
}
// The pictures come from the video as it plays, not from the screen: no page around it, and also when the tab is covered or behind another.
const canvas = Object.assign(document.createElement('canvas'), { width: 800, height: 480 }), pen = canvas.getContext('2d', { alpha: false });
function show(picture, w, h) {
  const k = Math.min(800 / w, 480 / h); pen.fillRect(0, 0, 800, 480); pen.drawImage(picture, (800 - w * k) / 2, (480 - h * k) / 2, w * k, h * k); subtitles();
  pictured = performance.now();
  // toDataURL and not convertToBlob: that one is held back to one a second once the tab has been hidden for ten (measured 2026-12-24).
  let q = quality, file; do file = canvas.toDataURL('image/jpeg', q).slice(23); while (file.length > 266000 && (q -= .15) > .2); // the deck takes 200,000 bytes at most
  port?.postMessage({ picture: file });
}
// Subtitles lie over the video in the page, so they are written again.
function subtitles() {
  const lines = [...document.querySelectorAll('#movie_player .caption-visual-line')].map(l => l.textContent.trim()).filter(t => t).slice(-3); if (!lines.length) return;
  pen.font = '500 26px Roboto, sans-serif'; pen.textAlign = 'center';
  lines.forEach((t, i) => { const y = 448 - (lines.length - 1 - i) * 36, w = Math.min(780, pen.measureText(t).width + 20); pen.fillStyle = '#000b'; pen.fillRect(400 - w / 2, y - 26, w, 36); pen.fillStyle = '#fff'; pen.fillText(t, 400, y, 770); });
  pen.fillStyle = '#000';
}
const release = () => { grabbing?.track.stop(); grabbing = null; };
async function grab() {
  const v = video(); if (!live || !v?.videoWidth) return; release(); pictured = performance.now();
  try {
    const still = () => show(v, v.videoWidth, v.videoHeight); still(); // also when it is paused
    const stream = v.captureStream(); for (const t of stream.getAudioTracks()) { t.stop(); stream.removeTrack(t); }
    const track = stream.getVideoTracks()[0]; if (!track || !live) return; const mine = grabbing = { track, still, v };
    const reader = new MediaStreamTrackProcessor({ track, maxBufferSize: 1 }).readable.getReader(); let at = -1e9;
    while (grabbing === mine) {
      const { value: f, done } = await reader.read(); if (done) break;
      if (f.timestamp - at < 22000 && f.timestamp >= at) { f.close(); continue; } at = f.timestamp; // the deck shows 30 a second; their times waver by some ms
      try { show(f, f.displayWidth, f.displayHeight); } finally { f.close(); }
    }
    track.stop(); if (grabbing === mine) grabbing = null;
  } catch (e) { release(); port?.postMessage({ fail: String(e) }); }
}

function look() { addButton(); report(false); const v = video(); if (watching() && v && !v.paused) link(); tell(); }
for (const e of ['playing', 'pause', 'seeked', 'ended', 'volumechange', 'ratechange']) document.addEventListener(e, () => {
  look(); const v = video(); if (v?.paused && !own()) setTimeout(tell, 700); // was the small player closed?
  if (live) if (!grabbing || grabbing.v !== v) grab(); else if (v?.paused) grabbing.still();
}, true);
// The next video comes into the same player. The stream of the old one does not end then, it only falls silent (2026-12-24).
document.addEventListener('emptied', e => { if (e.target === grabbing?.v) release(); setTimeout(tell, 700); }, true);
document.addEventListener('loadeddata', () => { if (live && !grabbing) grab(); tell(); }, true);
document.addEventListener('timeupdate', e => {
  if (performance.now() - told > 12000) { link(); tell(); report(false); }
  if (live && e.target === video() && !e.target.paused && performance.now() - pictured > 1500) grab(); // whatever the reason: it plays and no picture comes
}, true);
document.addEventListener('yt-navigate-finish', look);
window.addEventListener('pagehide', () => { report(true); port?.disconnect(); port = null; live = 0; });
chrome.runtime.onMessage.addListener((m, _, reply) => { if (m === 'play-on-deck') { if (!watching()) { reply(null); return; } playOnDeck().then(reply); return true; } });
addButton();
