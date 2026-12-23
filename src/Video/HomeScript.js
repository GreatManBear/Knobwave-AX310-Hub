// Runs only in home.google.com inside the hub's own signed-in browser. Reads the device tiles whenever Google changes
// them (nothing polls), and presses the same buttons you would. Google offers no API for PCs.
(() => {
  if (window.top !== window || location.hostname !== 'home.google.com' || window.__gh) return;
  const dry = false; // tests turn this on: report what would be pressed, press nothing
  const post = o => window.chrome.webview.postMessage({ home: o });
  const text = (e, q) => e?.querySelector(q)?.textContent.trim() ?? '';

  // What the page itself loads about the home, read as it arrives and kept only here: its tiles leave out the live
  // picture and the extra switches (a floodlight) of cameras from other makers, which Google does have.
  const net = { base: '', head: null, home: null, toggles: {} }, X = XMLHttpRequest.prototype, open = X.open, setHead = X.setRequestHeader;
  X.open = function (m, u) {
    const f = /^(.*\.v1\.)\w+\/(GetTraits|GetHomeGraph)$/.exec(u); this.__head = f && {}; if (f) { net.base = f[1]; net.head = this.__head; this.addEventListener('load', () => learn(f[2], this)); }
    return open.apply(this, arguments);
  };
  X.setRequestHeader = function (k, v) { if (this.__head) this.__head[k] = v; return setHead.apply(this, arguments); };
  const seek = (x, hit, depth = 12) => { if (!Array.isArray(x) || depth < 0) return null; if (hit(x)) return x; for (const y of x) { const f = seek(y, hit, depth - 1); if (f) return f; } return null; };
  const named = (x, name, depth) => seek(x, y => y[0] === name && Array.isArray(y[1]), depth)?.[1];
  const fields = v => v?.[4]?.[0] ?? []; // [[name, value], …] of a structured value; a value is [_, number, text, yes/no, fields, list]
  const learn = (what, x) => {
    if (x.status !== 200) return; let j; try { j = JSON.parse(x.responseText); } catch { return; }
    if (what === 'GetHomeGraph') net.home = j;
    else seek(j, y => { if (Array.isArray(y[0]) && /^[\da-f-]{36}$/.test(y[0][0]) && Array.isArray(y[1])) { const t = named(y[1], 'currentToggleSettings', 6); if (t) net.toggles[y[0][0]] = Object.fromEntries(fields(t).map(([k, v]) => [k, !!v[3]])); } return false; }, 6);
    soon();
  };
  /// A camera's entry in Google's list, when Google can stream it to a browser.
  const cloudCam = name => seek(net.home, x => x[3] === name && /\.CAMERA$|\.DOORBELL$/.test(x[5]) && Array.isArray(x[6]) && x[6].includes('action.devices.traits.CameraStream') && JSON.stringify(x).includes('"webrtc"'), 9);
  const lampOf = name => { const c = cloudCam(name), t = c && net.toggles[c[0][0]]?.floodlight_toggle; return t === undefined || t === null ? null : { id: c[0][0], on: t }; };
  const update = (cam, trait, params) => new Promise((ok, no) => {
    const x = new XMLHttpRequest(); x.open('POST', net.base + 'HomeControlService/UpdateTraits'); x.withCredentials = true; x.timeout = 12000; for (const k in net.head) x.setRequestHeader(k, net.head[k]);
    x.onload = () => { if (x.status === 200) try { ok(JSON.parse(x.responseText)); } catch (e) { no(e); } else no(Object.assign(Error('Google answered ' + x.status), { status: x.status })); }; x.onerror = x.ontimeout = () => no(Error('no answer from Google'));
    x.send(JSON.stringify([[[[cam[0][0], cam[0][1].slice(0, 2)], [[trait, params]]]]]));
  });
  // Some makers' servers refuse web pages, so the hub sends this one request.
  let asked = 0; const waiting = {}; const exchange = (url, token, body) => new Promise((ok, no) => { const id = ++asked; waiting[id] = { ok, no }; setTimeout(() => { if (waiting[id]) { delete waiting[id]; no(Error('no answer from the camera')); } }, 15000); post({ exchange: { id, url, token, body: JSON.stringify(body) } }); });

  const kinds = { 'ghw-tile-lock-unlock': 'lock', 'ghw-tile-open-close': 'cover', 'ghw-tile-temperature-setting': 'climate', 'ghw-tile-temperature-control': 'sensor', 'ghw-mini-player': 'live', 'ghw-tile-on-off': 'switch' };
  const read = tile => {
    const tag = Object.keys(kinds).find(k => tile.querySelector(k)); if (!tag) return null;
    let kind = kinds[tag]; const box = tile.querySelector(tag), icon = text(box, 'mat-icon'), sub = text(box, '.subtitle').replace(/\s+/g, ' '), room = tile.closest('.tile-container')?.previousElementSibling?.textContent.trim() ?? '';
    const button = box.querySelector('button'), off = button?.classList.contains('offline') || /^(offline|loading|connecting)/i.test(sub) || !sub && tag !== 'ghw-mini-player' && tag !== 'ghw-tile-temperature-setting', on = button?.classList.contains('active');
    const d = { tile, room, kind, name: text(box, '.title'), state: sub.toLowerCase(), level: null, target: null, current: null };
    if (kind === 'switch') { if (/^light/.test(icon)) d.kind = 'light'; else if (/^videocam/.test(icon)) d.kind = 'camera'; d.state = off ? 'unavailable' : on ? 'on' : 'off'; const w = box.querySelector('.slider')?.style.width; if (w) d.level = parseFloat(w) / 100; }
    else if (kind === 'climate') {
      d.name = text(box, '.name'); const m = (box.querySelector('[aria-label*="tile"]')?.getAttribute('aria-label') ?? '').match(/tile, ([^,]+)(?:, ([\d.]+))?/); d.state = (m?.[1] ?? 'unavailable').toLowerCase();
      if (m?.[2]) d.target = parseFloat(m[2]); const c = parseFloat(text(box, '.ambient-temp').replace(/[^\d.-]/g, '')); if (!isNaN(c)) d.current = c;
    }
    else if (kind === 'live') { d.name = text(box, '.footer-name'); d.state = text(box, '.status-text').toLowerCase() || 'off'; }
    else if (off) d.state = 'unavailable';
    d.id = d.kind + '.' + d.room + '/' + d.name; return d.name ? d : null;
  };
  const all = () => { const n = {}; return [...document.querySelectorAll('ghw-device-tile')].map(read).filter(Boolean).map(d => { n[d.id] = (n[d.id] ?? 0) + 1; if (n[d.id] > 1) d.id += '#' + n[d.id]; return d; }); };
  const find = id => all().find(d => d.id === id);

  // Google's question after a tap (a PIN, a yes). Every dialog gets a number: a wrong PIN brings a new one.
  let questions = 0, dropUntil = 0, noteUntil = 0; const challenge = () => [...document.querySelectorAll('ghw-challenge-dialog')].at(-1);
  const question = () => {
    const q = challenge(), box = q ?? [...document.querySelectorAll('mat-dialog-container, [role=dialog]')].at(-1); if (!box) return null; box.__no ??= ++questions;
    if (q && Date.now() < dropUntil) { q.querySelector('.dialog-actions.secondary')?.click(); return null; }
    return { id: box.__no, kind: !q ? 'other' : q.querySelector('input') ? 'pin' : 'confirm' };
  };

  let sent = '', timer = 0, cam = null;
  const send = () => {
    timer = 0; const ask = question(), note = Date.now() < noteUntil ? document.querySelector('mat-snack-bar-container, simple-snack-bar')?.innerText.trim().split('\n')[0].slice(0, 80) ?? '' : '';
    const devices = all().map(({ tile, ...d }) => d);
    for (const d of [...devices]) if (d.kind === 'camera') { d.stream = !!cloudCam(d.name); const l = lampOf(d.name); if (l) devices.push({ id: 'light.' + d.room + '/' + d.name + ' floodlight', kind: 'light', name: 'Floodlight', room: d.room, state: d.state === 'unavailable' ? d.state : l.on ? 'on' : 'off', level: null, target: null, current: null }); }
    const o = { devices, ask, note, camera: !!cam?.drawn }, s = JSON.stringify(o); if (s !== sent) { sent = s; post(o); }
  };
  const soon = () => { timer ||= setTimeout(send, 120); };
  document.addEventListener('DOMContentLoaded', () => { new MutationObserver(soon).observe(document.body, { subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: ['class', 'style', 'aria-label', 'title'] }); soon(); });

  const press = (d, b) => { if (!b || b.getAttribute('aria-disabled') === 'true') { post({ did: 'nothing to press for ' + d?.id }); return; } if (dry) post({ did: `would press "${b.title}" on ${d.id}` }); else b.click(); };
  /// Opens a camera from another maker the way Google's own apps do: Google names the stream and hands out a pass for it.
  const cloud = async (c, name, draw, tries = 0) => {
    const pc = new RTCPeerConnection(), wait = ms => new Promise(k => setTimeout(k, ms)); let over = false;
    const again = async why => {
      if (over) return; over = true; pc.close(); if (cam !== c) return; if (c.drawn) { c.drawn = false; tries = 0; soon(); }
      post({ did: `${name}: ${why}` }); await wait(Math.min(30000, 1500 * 2 ** tries)); if (cam === c) cloud(c, name, draw, tries + 1);
    };
    c.end = () => { over = true; pc.close(); };
    try {
      const entry = cloudCam(name); if (!entry || !net.head) throw Error('Google has no picture for it');
      const reply = named(await update(entry, 'cameraStream', [['streamToChromecast', [null, null, null, false]], ['cameraStreamProtocol', [null, null, 'webrtc']]]), 'cameraStream', 8) ?? [];
      const get = k => reply.find(x => x[0] === k)?.[1]?.[2] ?? ''; if (!get('cameraStreamSignalingUrl')) throw Error('Google gave no stream'); if (over) return;
      if (get('iceServers')) pc.setConfiguration({ iceServers: JSON.parse(get('iceServers')) });
      pc.ontrack = e => { if (e.track.kind === 'video') draw(e.track, () => again('picture ended')); };
      pc.onconnectionstatechange = () => { if (pc.connectionState === 'failed') again('connection lost'); };
      const theirs = get('offer'), enough = new Promise(k => { pc.onicecandidate = e => { if (!e.candidate) k(); else if (e.candidate.type === 'relay') setTimeout(k, 150); }; });
      if (theirs) { await pc.setRemoteDescription({ type: 'offer', sdp: theirs }); await pc.setLocalDescription(await pc.createAnswer()); }
      else {
        pc.addTransceiver('audio', { direction: 'sendrecv' }); const v = pc.addTransceiver('video', { direction: 'recvonly' });
        v.setCodecPreferences(RTCRtpReceiver.getCapabilities('video').codecs.filter(k => k.mimeType !== 'video/H264' || !k.sdpFmtpLine || /42001f|42e01f/.test(k.sdpFmtpLine))); await pc.setLocalDescription(await pc.createOffer());
      }
      await Promise.race([enough, wait(1500)]); if (over) return;
      const text = await exchange(get('cameraStreamSignalingUrl'), get('cameraStreamAuthToken'), { action: pc.localDescription.type, deviceId: entry[0][1][1], sdp: pc.localDescription.sdp });
      if (!over && !theirs) await pc.setRemoteDescription({ type: 'answer', sdp: JSON.parse(text).sdp });
      setTimeout(() => { if (!c.drawn) again('no picture arrived'); }, 12000);
    } catch (e) { if (e.status === 401 || e.status === 403) location.reload(); else again(e.message); }
  };
  window.__gh = {
    answer(id, status, text) { const w = waiting[id]; delete waiting[id]; if (w) status === 200 ? w.ok(text) : w.no(Error('the camera answered ' + status)); },
    /// Answers Google's question; an empty text just agrees.
    reply(text) {
      const q = challenge(), i = q?.querySelector('input'); if (!q) return; if (dry) { post({ did: 'would answer the question' }); return; }
      if (i) { Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(i, text); i.dispatchEvent(new Event('input', { bubbles: true })); }
      setTimeout(() => q.querySelector('.dialog-actions.primary')?.click(), 60);
    },
    /// Takes back a question, also one that is still on its way.
    cancel() { dropUntil = Date.now() + 8000; challenge()?.querySelector('.dialog-actions.secondary')?.click(); soon(); },
    tap(id) {
      dropUntil = 0; noteUntil = Date.now() + 25000;
      if (id.endsWith(' floodlight')) {
        const d = all().find(x => x.kind === 'camera' && 'light.' + x.room + '/' + x.name + ' floodlight' === id), c = d && cloudCam(d.name), l = d && lampOf(d.name); if (!l) return; const on = !l.on; if (dry) { post({ did: `would turn ${id} ${on ? 'on' : 'off'}` }); return; }
        const show = v => { net.toggles[l.id].floodlight_toggle = v; soon(); }; show(on);
        update(c, 'toggles', [['currentToggleSettings', [null, null, null, null, [[['floodlight_toggle', [null, null, null, on]]]]]]]).then(r => { learn('GetTraits', { status: 200, responseText: JSON.stringify(r) }); }, e => { show(!on); post({ did: 'floodlight: ' + e.message }); }); return;
      }
      const d = find(id); if (d) press(d, d.tile.querySelector('.on-off-tile, .lock-unlock-tile, .open-close-tile')); },
    step(id, n) { const d = find(id); const b = d?.tile.querySelector(n > 0 ? '[aria-label^="Increase temp"]' : '[aria-label^="Decrease temp"]'); if (b) press(d, b); },
    /// Where to drag for a level, as [from x, to x, y], or null.
    drag(id, to) {
      const d = find(id), b = d?.tile.querySelector('.on-off-tile.drag-anywhere'); if (!b || d.level === null) return null; b.scrollIntoView({ block: 'center' }); const r = b.getBoundingClientRect(), x = v => r.left + Math.min(r.width - 3, Math.max(3, v * r.width));
      const p = [x(d.level), x(to), r.top + r.height / 2], hit = document.elementFromPoint(p[0], p[2]); if (!b.contains(hit)) { post({ did: 'level: something covers ' + id }); return null; }
      if (dry) { post({ did: `would drag ${id} from ${Math.round(p[0] - r.left)} to ${Math.round(p[1] - r.left)} of ${Math.round(r.width)}` }); return null; } return p;
    },
    /// Shows a camera's live picture over the whole page. The tiles underneath keep working.
    camera(name) {
      if (cam?.streams && cam.streams === name) return; // still connecting, or showing it
      cam?.end?.(); cam?.remove(); cam = null; if (name === null) { soon(); return; }
      const d = all().find(x => (x.kind === 'live' || x.kind === 'camera') && (!name || x.name === name)); if (!d || d.state === 'off') { soon(); return; }
      // Drawn on a canvas: graphics drivers "enhance" large videos and stamp a badge on them.
      const c = document.createElement('canvas'), g = c.getContext('2d', { alpha: false });
      for (const [k, x] of Object.entries({ position: 'fixed', inset: '0', width: '100vw', height: '100vh', 'object-fit': 'contain', background: '#000', 'z-index': '2147483000', 'pointer-events': 'none' })) c.style.setProperty(k, x);
      // Pictures come straight from the stream: the browser stops announcing frames of a video that is covered up.
      let track = null;
      const draw = async (t, ended) => {
        if (!t || t === track || cam !== c) return; track = t; const copy = t.clone(), reader = new MediaStreamTrackProcessor({ track: copy }).readable.getReader();
        try {
          while (cam === c && track === t) {
            const { value: f, done } = await reader.read(); if (done) break;
            if (c.width !== f.displayWidth || c.height !== f.displayHeight) { c.width = f.displayWidth; c.height = f.displayHeight; }
            g.drawImage(f, 0, 0); f.close(); if (!c.drawn) { c.drawn = true; soon(); }
          }
        } finally { copy.stop(); if (cam === c && track === t) { track = null; ended(); } }
      };
      document.body.append(c); cam = c;
      if (d.kind === 'camera') { c.streams = d.name; cloud(c, d.name, draw); return; }
      const v = d.tile.querySelector('video'); if (!v) { c.remove(); cam = null; soon(); return; } d.tile.scrollIntoView({ block: 'center' });
      const run = () => draw((v.srcObject ?? (v.readyState > 1 ? v.captureStream() : null))?.getVideoTracks()[0], () => { if (!v.isConnected) { cam = null; c.remove(); soon(); } });
      for (const e of ['loadeddata', 'playing']) v.addEventListener(e, run); run();
    }
  };
})();
