// Runs only in home.google.com inside the hub's own signed-in browser. It works with the data the page itself loads
// (which devices there are, what each can do, how it stands), not with the page's buttons: those show what was asked
// for, not what happened. Google offers no API for PCs.
(() => {
  if (window.top !== window || location.hostname !== 'home.google.com' || window.__gh) return;
  const dry = false; // tests turn this on: report what would be sent, send nothing
  const post = o => window.chrome.webview.postMessage({ home: o });
  const text = (e, q) => e?.querySelector(q)?.textContent.trim() ?? '';

  // A value travels as [_, number, text, yes/no, [[[name, value], …]], [[value, …]]].
  const val = v => !Array.isArray(v) ? null : v[1] ?? v[2] ?? (v[3] !== null && v[3] !== undefined ? !!v[3] : v[4] ? obj(v[4][0]) : v[5] ? (v[5][0] ?? []).map(val) : null);
  const obj = pairs => Object.fromEntries((pairs ?? []).filter(Array.isArray).map(([k, v]) => [k, val(v)]));
  const wrap = v => typeof v === 'boolean' ? [null, null, null, v] : typeof v === 'number' ? [null, v] : [null, null, v];
  /// Device id -> its traits, from an answer of GetTraits or UpdateTraits.
  const answers = j => new Map((j?.[0] ?? []).filter(x => x?.[0]?.[0]).map(([id, traits]) => [id[0], Object.fromEntries((traits ?? []).map(t => [t[0], obj(t[1])]))]));

  const peers = new Set(), calls = new Map(), ufrag = sdp => /a=ice-ufrag:(\S+)/.exec(sdp ?? '')?.[1], Peer = window.RTCPeerConnection;
  window.RTCPeerConnection = class extends Peer { constructor(...a) { super(...a); for (const p of peers) if (p.connectionState === 'closed') peers.delete(p); peers.add(this); } };
  const net = { base: '', head: null, devices: new Map(), states: new Map(), at: 0 }, X = XMLHttpRequest.prototype, open = X.open, setHead = X.setRequestHeader, sendIt = X.send;
  X.open = function (m, u) {
    const f = /^(.*\.v1\.)\w+\/(GetTraits|GetHomeGraph)$/.exec(u); this.__head = f && {};
    if (!f && /^post$/i.test(m)) this.addEventListener('load', () => { // the answer that opens a camera's stream names it; talking needs that name
      let j; try { if (!/mediaStreamId/.test(this.responseText)) return; j = JSON.parse(this.responseText); } catch { return; } const u = ufrag(j.sdp); if (u) { calls.set(u, j.mediaStreamId); if (calls.size > 40) calls.delete(calls.keys().next().value); }
    });
    if (f) this.addEventListener('load', () => { if (this.status !== 200) return; net.base = f[1]; net.head = this.__head; learn(f[2], this.responseText); });
    return open.apply(this, arguments);
  };
  X.setRequestHeader = function (k, v) { if (this.__head) this.__head[k] = v; return setHead.apply(this, arguments); };
  const learn = (what, body) => {
    let j; try { j = JSON.parse(body); } catch { return; }
    if (what === 'GetTraits') { for (const [id, t] of answers(j)) net.states.set(id, t); net.at = Date.now(); soon(); return; }
    const homes = (j[1] ?? []).filter(h => Array.isArray(h?.[6])), found = new Map();
    for (const h of homes) {
      const rooms = {}; for (const r of h[5] ?? []) for (const m of r?.[4] ?? []) if (m?.[0]?.[0]) rooms[m[0][0]] = (homes.length > 1 ? h[1] + ' ' : '') + r[2];
      for (const x of h[6]) if (x?.[0]?.[0] && /^action\.devices\.types\./.test(x[5])) {
        const type = t => t.split('.').pop(), like = (x[20] ?? []).map(type);
        found.set(x[0][0], { id: x[0][0], maker: x[0][1]?.slice(0, 2), name: String(x[17]?.[0] || x[3] || '').trim(), room: rooms[x[0][0]] ?? '', type: type(x[5]), like, can: new Set((x[6] ?? []).map(type)), info: obj(x[19]?.[0]), raw: x });
      }
    }
    for (const d of found.values()) { if (d.type === 'DEVICE_GROUP') d.members = [...new Set(JSON.stringify(d.raw).match(/[\da-f]{8}-[\da-f-]{27}/g) ?? [])].map(i => found.get(i)).filter(m => m && m !== d && m.can.has('OnOff')); delete d.raw; }
    net.devices = found; soon();
  };

  const call = (method, body) => new Promise((ok, no) => {
    const x = new XMLHttpRequest(); open.call(x, 'POST', net.base + (method.includes('/') ? method : 'HomeControlService/' + method)); x.withCredentials = true; x.timeout = 12000; for (const k in net.head) setHead.call(x, k, net.head[k]);
    x.addEventListener('load', () => { if (x.status === 200) try { ok(JSON.parse(x.responseText)); } catch (e) { no(e); } else no(Object.assign(Error('Google answered ' + x.status), { status: x.status })); });
    for (const e of ['error', 'timeout']) x.addEventListener(e, () => no(Error('No answer from Google')));
    sendIt.call(x, JSON.stringify(body));
  });
  const update = (devices, trait, params) => call('UpdateTraits', [devices.map(d => [[d.id, d.maker], [[trait, Object.entries(params).map(([k, v]) => [k, Array.isArray(v) ? v : wrap(v)])]]])]);
  const restart = () => { const t = +sessionStorage.hubRestart || 0; if (Date.now() - t > 60000) { sessionStorage.hubRestart = Date.now(); location.reload(); } }; // the login needs renewing
  let asking = null; /// Asks Google how everything stands now.
  const refresh = () => asking ??= net.head ? call('GetTraits', [[...net.devices.values()].filter(d => d.type !== 'ROUTINE').map(d => [d.id])]).then(j => { for (const [id, t] of answers(j)) net.states.set(id, t); net.at = Date.now(); soon(); }, e => { if (e.status === 401 || e.status === 403) restart(); }).finally(() => { asking = null; }) : Promise.resolve();
  setInterval(() => { if (net.head && Date.now() - net.at > 30000) refresh(); else if (Date.now() - net.at > 60000) soon(); }, 5000); // the page asks about every 24 seconds by itself

  // Some makers' servers refuse web pages, so the hub sends this one request.
  let asked = 0; const waiting = {}; const exchange = (url, token, body) => new Promise((ok, no) => { const id = ++asked; waiting[id] = { ok, no }; setTimeout(() => { if (waiting[id]) { delete waiting[id]; no(Error('no answer from the camera')); } }, 15000); post({ exchange: { id, url, token, body: JSON.stringify(body) } }); });

  /// Google's own cameras play in a tile of the page.
  const live = () => [...document.querySelectorAll('ghw-device-tile')].filter(t => t.querySelector('ghw-mini-player')).map(tile => ({ tile, kind: 'live', name: text(tile, '.footer-name'), room: tile.closest('.tile-container')?.previousElementSibling?.textContent.trim() ?? '', state: text(tile, '.status-text').toLowerCase() || 'off' })).filter(d => d.name);
  const words = s => String(s).replace(/([a-z])([A-Z])/g, '$1 $2').replace(/_/g, ' ').toLowerCase();
  const openings = { GARAGE: 'garage', GATE: 'gate', DOOR: 'door' };

  /// What the hub shows for one device, by what the device can do. `is` says how to change it.
  const entities = (d, tiles) => {
    const s = net.states.get(d.id), can = t => d.can.has(t), out = [], up = s?.deviceStatus?.online !== false && (s?.deviceStatus?.online || !s?.deviceStatus?.error), on = s?.onOff?.onOff, i = d.info, cls = (d.like[0] ?? d.type).toLowerCase();
    const add = (kind, state, more = {}) => out.push({ kind, name: d.name, room: d.room, state: up ? String(state ?? 'unclear') : 'unavailable', cls, level: null, target: null, current: null, unit: '', colour: can('ColorSetting') && i.colorModel !== undefined, white: can('ColorSetting') && !!i.colorTemperatureRange, is: { d }, ...more });
    if (d.members) {
      const m = d.members.filter(x => net.states.get(x.id)?.deviceStatus?.online), lit = m.filter(x => net.states.get(x.id).onOff?.onOff), bright = lit.map(x => net.states.get(x.id).brightness?.brightness).filter(x => x > 0);
      if (d.members.length > 1) out.push({ kind: d.like.includes('LIGHT') ? 'light' : 'switch', name: d.name, room: d.room || d.members[0].room, state: m.length ? lit.length ? 'on' : 'off' : 'unavailable', cls: 'group', level: m.some(x => x.can.has('Brightness')) ? (bright.length ? bright.reduce((a, b) => a + b, 0) / bright.length / 100 : lit.length ? 1 : 0) : null, target: null, current: null, unit: '', colour: m.some(x => x.info.colorModel !== undefined), white: m.some(x => x.info.colorTemperatureRange), is: { d, all: m } });
    }
    else if (!s) return out;
    else if (can('LockUnlock')) { const l = s.lockUnlock ?? {}; add('lock', l.isJammed ? 'jammed' : l.isLocked === undefined || l.isLocked === null ? 'unclear' : l.isLocked ? 'locked' : 'unlocked'); }
    else if (can('OpenClose')) { const p = s.openClose?.openPercent; add(i.queryOnlyOpenClose ? 'binary_sensor' : 'cover', p === undefined || p === null ? 'unclear' : i.queryOnlyOpenClose ? p > 0 ? 'on' : 'off' : p > 0 ? 'open' : 'closed', { cls: openings[d.type] ?? (i.queryOnlyOpenClose ? 'opening' : 'blind'), level: i.discreteOnlyOpenClose || i.queryOnlyOpenClose || p === undefined ? null : p / 100 }); }
    else if (/^(CAMERA|DOORBELL)$/.test(d.type)) {
      if (!tiles.some(t => t.name === d.name)) add('camera', on === false ? 'off' : 'on', { stream: can('CameraStream') && !/^nest-/.test(d.maker?.[0]) && (i.cameraStreamSupportedProtocols ?? []).includes('webrtc') });
      const names = Object.fromEntries((i.availableToggles ?? []).map(t => [t.name, (t.name_values?.find(n => n.lang === 'en') ?? t.name_values?.[0])?.name_synonym?.[0]]));
      for (const [k, v] of Object.entries(s.toggles?.currentToggleSettings ?? {})) add(/light|lamp/i.test(k + names[k]) ? 'light' : 'switch', v ? 'on' : 'off', { name: names[k] || words(k), cls: 'camera', key: d.name + ' ' + words(k), is: { d, toggle: k } });
    }
    else if (can('TemperatureSetting')) {
      const t = s.temperatureSetting ?? {}, f = i.thermostatTemperatureUnit === 'F' ? 'F' : 'C', now = t['ambientAirTemperature' + f];
      if (i.queryOnlyTemperatureSetting || t.mode === 'sensor') { if (now !== undefined && now !== null) add('sensor', now, { cls: 'temperature', unit: '°' + f }); }
      else add('climate', t.mode, { target: t.mode === 'off' ? null : t['thermostatTemperatureSetpoint' + f] ?? null, current: now ?? null, modes: [i.availableThermostatModes ?? []].flat().flatMap(x => String(x).split(',')) });
    }
    else if (can('SensorState')) for (const x of s.sensorState?.currentSensorStateData ?? []) { const w = x.currentSensorState ? words(x.currentSensorState) : x.rawValue ?? ''; if (w !== '' && w !== 'unknown') add('sensor', w, { name: s.sensorState.currentSensorStateData.length > 1 ? d.name + ' ' + words(x.name) : d.name, cls: /smoke|carbon|leak|gas|motion|occupancy|glass|tamper/i.test(x.name) ? /^(high|.*detected)$/.test(w) && !/^no /.test(w) ? 'alert' : 'safety' : '' }); }
    else if (can('MediaState') || can('Volume') || can('TransportControl')) {
      const p = s.mediaState?.playbackState, playing = on !== false && /^(playing|paused)$/.test(p), power = can('OnOff') && !i.queryOnlyOnOff && !/^(DISPLAY|SPEAKER)/.test(d.type);
      add('media_player', on === false ? 'off' : playing ? p : on ? 'on' : 'idle', { cls: /TV|SETTOP|STREAMING|CONSOLE|RECEIVER/.test(d.type) ? 'tv' : 'speaker', level: i.commandOnlyVolume || typeof s.volume?.currentVolume !== 'number' ? null : s.volume.currentVolume / (i.volumeMaxLevel || 100), is: { d, play: playing, power } });
    }
    else if (can('StartStop') || can('Dock')) { const r = s.startStop?.startStop; add(/VACUUM|MOP|MOWER/.test(d.type) ? 'vacuum' : 'appliance', r === 'start' ? 'running' : r === 'pause' ? 'paused' : r === 'stop' ? 'stopped' : on ? 'on' : 'off'); }
    else if (can('OnOff')) {
      const light = d.type === 'LIGHT' || d.like.includes('LIGHT') || can('ColorSetting'), fan = can('FanSpeed') || /^(FAN|AIRPURIFIER|HOOD|VENTILATOR|AIRCOOLER)$/.test(d.type);
      add(i.queryOnlyOnOff ? 'sensor' : light ? 'light' : fan ? 'fan' : 'switch', on === undefined || on === null ? 'off' : on ? 'on' : 'off', { level: can('Brightness') && !i.commandOnlyBrightness && !i.queryOnlyOnOff ? (s.brightness?.brightness ?? 0) / 100 : null });
    }
    return out;
  };

  // What was asked for and not seen yet. Lights show it at once; locks and doors say "unlocking" until Google reports it.
  const wanted = new Map(); const secure = e => e.kind === 'lock' || e.kind === 'cover';
  const all = () => {
    const tiles = live(), n = {}, now = Date.now(), old = now - net.at > 75000;
    return [...tiles, ...[...net.devices.values()].flatMap(d => entities(d, tiles))].map(e => {
      e.id = e.kind + '.' + e.room + '/' + (e.key ?? e.name); n[e.id] = (n[e.id] ?? 0) + 1; if (n[e.id] > 1) e.id += '#' + n[e.id]; e.real = e.state;
      const w = wanted.get(e.id); if (w) { if (now > w.until || w.met(e)) wanted.delete(e.id); else Object.assign(e, w.show); } else if (old && secure(e) && e.state !== 'unavailable') e.state = 'checking'; return e;
    });
  };

  let sent = '', timer = 0, cam = null, turn = 0;
  /// The way back to the camera's speaker, when the stream has one.
  const line = () => { const t = cam?.pc?.connectionState === 'connected' && cam.pc.getTransceivers().find(t => t.receiver.track?.kind === 'audio'); return t && /send/.test(t.currentDirection ?? '') && (!cam.d || cam.sid) ? t.sender : null; };
  const hear = on => { if (!cam) return; cam.ear?.pause(); cam.ear = null; if (on && cam.sound) { const a = cam.ear = new Audio(); a.srcObject = new MediaStream([cam.sound]); a.play().catch(e => { post({ did: 'sound: ' + e.message }); }); } soon(); };
  /// Google's own cameras are told when someone starts (1) and stops (2) talking.
  const tellCamera = async (c, how) => { if (!c.d) return; const j = await call('CameraService/SendTalkback', [[c.d.id], c.sid, how]); if (j?.[0] !== 1) throw Error('The camera did not take the call'); };
  const hush = async () => { turn++; const c = cam, v = c?.voiced; if (!v) return; c.voiced = null; soon(); v.stop?.(); await v.sender.replaceTrack(v.before).catch(() => { }); await tellCamera(c, 2).catch(e => { post({ did: 'end of talk: ' + e.message }); }); };
  /// Sends this sound to the camera's speaker. `make` opens it, so a microphone is only on while it is needed.
  const speak = async (make, length) => {
    const c = cam, sender = line(), mine = ++turn; if (!sender) { post({ said: 'This camera cannot talk' }); return; }
    const before = sender.track; let s; try {
      s = await make(); if (mine !== turn || cam !== c) { s.stop?.(); return; }
      if (dry) { post({ did: 'would talk' }); s.stop?.(); return; }
      c.voiced = { sender, before, stop: s.stop }; soon(); await sender.replaceTrack(s.track); await tellCamera(c, 1); s.start?.(); post({ did: 'talking' });
      setTimeout(() => { if (mine === turn) hush(); }, length ?? 60000); if (s.over) s.over.then(() => { if (mine === turn) hush(); });
    } catch (e) { s?.stop?.(); if (c.voiced) { c.voiced = null; sender.replaceTrack(before).catch(() => { }); } soon(); post({ did: 'talk: ' + e.message }); post({ said: e.name === 'NotAllowedError' || e.name === 'NotFoundError' ? 'No microphone' : e.message }); }
  };
  const send = () => { timer = 0; const o = { devices: all().map(({ tile, is, key, real, ...e }) => e), camera: !!cam?.drawn, call: { sound: !!cam?.sound, talk: !!line(), hearing: !!cam?.ear, talking: !!cam?.voiced } }, s = JSON.stringify(o); if (s !== sent) { sent = s; post(o); } };
  const soon = () => { timer ||= setTimeout(send, 60); };
  document.addEventListener('DOMContentLoaded', () => { new MutationObserver(soon).observe(document.body, { subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: ['class'] }); soon(); });

  /// How Google answered a command: null when it took it.
  const refusal = j => {
    for (const t of answers(j).values()) { const e = t.deviceStatus?.challenge || t.deviceStatus?.error; if (e) return e; } return null;
  };
  const replies = { pinNeeded: 'pin', challengeFailedPinNeeded: 'wrong', pinIncorrect: 'wrong', tooManyFailedAttempts: 'blocked', ackNeeded: 'yes' };
  /// Opens a camera from another maker the way Google's own apps do: Google names the stream and hands out a pass for it.
  const cloud = async (c, d, draw, tries = 0) => {
    const name = d.name;
    const pc = new RTCPeerConnection(), wait = ms => new Promise(k => setTimeout(k, ms)); let over = false;
    const again = async why => {
      if (over) return; over = true; pc.close(); if (cam !== c) return; if (c.drawn) { c.drawn = false; tries = 0; soon(); }
      post({ did: `${name}: ${why}` }); await wait(Math.min(30000, 1500 * 2 ** tries)); if (cam === c) cloud(c, d, draw, tries + 1);
    };
    c.end = () => { over = true; pc.close(); };
    try {
      if (!net.head) throw Error('Google is not ready');
      const reply = answers(await update([d], 'cameraStream', { streamToChromecast: false, cameraStreamProtocol: 'webrtc' })).get(d.id)?.cameraStream ?? {};
      const get = k => reply[k] ?? ''; if (!get('cameraStreamSignalingUrl')) throw Error('Google gave no stream'); if (over) return;
      if (get('iceServers')) pc.setConfiguration({ iceServers: JSON.parse(get('iceServers')) });
      pc.ontrack = e => { if (e.track.kind === 'video') draw(e.track, () => again('picture ended')); else { c.sound = e.track; if (c.ear) hear(true); soon(); } }; c.pc = pc;
      pc.onconnectionstatechange = () => { if (pc.connectionState === 'failed') again('connection lost'); };
      const theirs = get('offer'), enough = new Promise(k => { pc.onicecandidate = e => { if (!e.candidate) k(); else if (e.candidate.type === 'relay') setTimeout(k, 150); }; });
      if (theirs) { await pc.setRemoteDescription({ type: 'offer', sdp: theirs }); await pc.setLocalDescription(await pc.createAnswer()); }
      else {
        pc.addTransceiver('audio', { direction: 'sendrecv' }); const v = pc.addTransceiver('video', { direction: 'recvonly' });
        v.setCodecPreferences(RTCRtpReceiver.getCapabilities('video').codecs.filter(k => k.mimeType !== 'video/H264' || !k.sdpFmtpLine || /42001f|42e01f/.test(k.sdpFmtpLine))); await pc.setLocalDescription(await pc.createOffer());
      }
      await Promise.race([enough, wait(1500)]); if (over) return;
      const text = await exchange(get('cameraStreamSignalingUrl'), get('cameraStreamAuthToken'), { action: pc.localDescription.type, deviceId: d.maker[1], sdp: pc.localDescription.sdp });
      if (!over && !theirs) await pc.setRemoteDescription({ type: 'answer', sdp: JSON.parse(text).sdp });
      setTimeout(() => { if (!over) { post({ did: 'camera sound: ' + pc.getTransceivers().filter(t => t.receiver.track?.kind === 'audio').map(t => t.currentDirection) }); soon(); } }, 4000);
      setTimeout(() => { if (!c.drawn) again('no picture arrived'); }, 12000);
    } catch (e) { if (e.status === 401 || e.status === 403) restart(); else again(e.message); }
  };
  window.__gh = {
    /// For the test on a real home: what each kind of device can do, without names.
    describe() { if (dry) for (const d of net.devices.values()) post({ did: 'KIND ' + JSON.stringify({ type: d.type, can: [...d.can], info: d.info, state: net.states.get(d.id) }) }); },
    refresh() { soon(); refresh(); }, hear, hush,
    talk() { speak(async () => { const m = await navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: true, noiseSuppression: true, autoGainControl: true } }); return { track: m.getAudioTracks()[0], stop: () => m.getTracks().forEach(t => t.stop()) }; }); },
    /// A spoken reply, as a WAV file.
    say(wav) {
      speak(async () => {
        const x = new AudioContext(), b = await x.decodeAudioData(Uint8Array.from(atob(wav), k => k.charCodeAt(0)).buffer), out = x.createMediaStreamDestination(), s = x.createBufferSource(); s.buffer = b; s.connect(out);
        return { track: out.stream.getAudioTracks()[0], start: () => s.start(x.currentTime + .5), over: new Promise(k => { s.onended = () => setTimeout(k, 600); }), stop: () => { x.close().catch(() => { }); } };
      }, 30000);
    },
    /// what: mode, white (kelvin) or colour (0xRRGGBB).
    async choose(id, what, value) {
      const e = all().find(x => x.id === id); if (!e?.is) return; const { d, all: members } = e.is, white = d => { const r = d.info.colorTemperatureRange; return r ? Math.min(r.temperatureMaxK, Math.max(r.temperatureMinK, value)) : null; };
      const to = what === 'mode' ? [d] : (members ?? [d]).filter(x => what === 'white' ? white(x) : x.info.colorModel !== undefined), jobs = to.map(x => [x, what === 'mode' ? 'temperatureSetting' : 'color', what === 'mode' ? { mode: value } : what === 'white' ? { colorTemperature: white(x) } : { colorRGB: value }]);
      if (dry) { post({ did: `would send ${what} ${value} to ${id}` }); return; }
      if (what === 'mode') { wanted.set(id, { show: { state: value }, met: x => x.real === value, until: Date.now() + 9000 }); soon(); }
      try { for (const [x, trait, params] of jobs) { const no = refusal(await update([x], trait, params)); if (no) throw Error(words(no)); } setTimeout(refresh, 1500); } catch (x) { wanted.delete(id); soon(); post({ did: what + ': ' + x.message }); post({ said: e.name + ': ' + x.message }); }
    },
    answer(id, status, text) { const w = waiting[id]; delete waiting[id]; if (w) status === 200 ? w.ok(text) : w.no(Error('the camera answered ' + status)); },
    /// Switches something and reports under this number how it went: pin, wrong, blocked, yes, failed, sent, then done or quiet.
    async set(no, id, want, pin, yes) {
      const tell = (reply, note = '') => post({ reply: { no, reply, note } }), e = all().find(x => x.id === id); if (!e?.is) { tell('failed', 'It is not there any more'); return; }
      const { d, all: members, toggle, play, power } = e.is, to = members ?? [d]; let trait = 'onOff', params = { onOff: want }, show = { state: want ? 'on' : 'off' }, until = 8000;
      if (e.kind === 'lock') { trait = 'lockUnlock'; params = { isLocked: !want }; show = { state: want ? 'unlocking' : 'locking' }; until = 60000; }
      else if (e.kind === 'cover') { trait = 'openClose'; params = { isOpen: want, openPercent: want ? 100 : 0 }; show = { state: want ? 'opening' : 'closing', level: null }; until = 90000; }
      else if (e.kind === 'vacuum' || e.kind === 'appliance') { if (d.can.has('StartStop')) { trait = 'startStop'; params = { startStop: want ? 'start' : 'stop' }; show = { state: want ? 'running' : 'stopped' }; } }
      else if (toggle) { trait = 'toggles'; params = { currentToggleSettings: [null, null, null, null, [[[toggle, wrap(want)]]]] }; }
      else if (play) { trait = 'mediaState'; params = { playbackState: e.state === 'playing' ? 'paused' : 'playing' }; show = { state: params.playbackState }; }
      else if (e.kind === 'media_player' && !power) { tell('failed', 'Nothing is playing'); return; }
      if (dry) { post({ did: `would send ${trait} ${JSON.stringify(params)} to ${id}${to.length > 1 ? ' x' + to.length : ''}${pin ? ' with a PIN' : ''}` }); tell('sent'); return; }
      if (pin) params.pin = pin; const met = x => secure(e) ? x.real === (e.kind === 'lock' ? want ? 'unlocked' : 'locked' : want ? 'open' : 'closed') : x.real === show.state;
      if (!secure(e)) { wanted.set(id, { show, met, until: Date.now() + until }); soon(); }
      const began = Date.now(), log = s => { if (secure(e)) post({ did: `${e.kind} to ${want ? 'open' : 'close'}: ${s} after ${((Date.now() - began) / 1000).toFixed(1)} s` }); };
      let no_ = null; try { no_ = refusal(await update(to, trait, params)); if (no_ === 'ackNeeded' && yes) { log('asked if sure'); no_ = refusal(await update(to, trait, { ...params, ack: true })); } log(no_ ? 'refused, ' + no_ : 'accepted'); } catch (x) { no_ = x.message; if (x.status === 401 || x.status === 403) { tell('failed', 'Google wants a fresh start. Try again.'); restart(); return; } }
      if (no_) { wanted.delete(id); soon(); const r = replies[no_]; tell(r === 'pin' && pin ? 'wrong' : r ?? 'failed', r ? '' : no_ === 'deviceOffline' ? 'It is offline' : /[ ]/.test(no_) ? no_ : words(no_).replace(/^./, c => c.toUpperCase())); return; }
      if (secure(e)) { wanted.set(id, { show, met, until: Date.now() + until }); soon(); } tell('sent');
      // Google took it. Now watch the device itself: only its own report counts.
      const pause = ms => new Promise(k => setTimeout(k, ms));
      if (!secure(e)) { for (const ms of [1500, 3000]) { await pause(ms); await refresh(); } tell('done'); return; }
      for (const end = Date.now() + until; Date.now() < end;) {
        await pause(Date.now() - began < 30000 ? 600 : 2000); // only this one device, so it can be asked often
        try { for (const [i, t] of answers(await call('GetTraits', [[[d.id]]]))) net.states.set(i, t); } catch (x) { if (x.status === 401 || x.status === 403) break; continue; }
        const now = all().find(x => x.id === id); if (now && met(now)) { log('done'); soon(); tell('done'); return; }
      }
      log('no report'); wanted.delete(id); soon(); tell('quiet');
    },
    async level(id, v) {
      const e = all().find(x => x.id === id); if (!e?.is || e.level === null) return; const { d, all: members } = e.is, n = Math.max(e.kind === 'light' ? 1 : 0, Math.round(v * 100));
      const [trait, params] = e.kind === 'media_player' ? ['volume', { currentVolume: Math.round(v * (d.info.volumeMaxLevel || 100)) }] : e.kind === 'cover' ? ['openClose', { isOpen: n > 0, openPercent: n }] : ['brightness', { brightness: n }], to = (members ?? [d]).filter(x => trait !== 'brightness' || x.can.has('Brightness'));
      if (dry) { post({ did: `would send ${trait} ${JSON.stringify(params)} to ${id}` }); return; }
      wanted.set(id, { show: { level: v, ...(e.kind === 'light' ? { state: 'on' } : {}) }, met: x => Math.abs(x.level - v) < .015, until: Date.now() + 8000 }); soon();
      try { const no = refusal(await update(to, trait, params)); if (no) throw Error(no); setTimeout(refresh, 1500); } catch (x) { wanted.delete(id); soon(); post({ did: 'level: ' + x.message }); }
    },
    /// The thermostat's own buttons in the page, which know its limits and modes.
    step(id, n) {
      const e = all().find(x => x.id === id), t = e && [...document.querySelectorAll('ghw-tile-temperature-setting')].find(x => text(x, '.name') === e.name), b = t?.querySelector(n > 0 ? '[aria-label^="Increase temp"]' : '[aria-label^="Decrease temp"]');
      if (!b || b.getAttribute('aria-disabled') === 'true') { post({ did: 'no temperature button for ' + id }); return; } if (dry) { post({ did: `would press "${b.title || b.getAttribute('aria-label')}" on ${id}` }); return; }
      const to = e.target + n * (e.is.d.info.thermostatTemperatureUnit === 'F' ? 1 : .5); wanted.set(id, { show: { target: to }, met: x => x.target === to, until: Date.now() + 9000 }); soon(); b.click(); setTimeout(refresh, 4000);
    },
    /// Shows a camera's live picture over the whole page.
    camera(id) {
      if (cam?.streams && cam.streams === id) return; // still connecting, or showing it
      if (cam) { hush(); hear(false); } cam?.end?.(); cam?.remove(); cam = null; if (id === null) { soon(); return; }
      const d = all().find(x => x.id === id); if (!d || d.state === 'off' || d.kind === 'camera' && !d.stream) { soon(); return; }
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
      if (d.kind === 'camera') { c.streams = id; cloud(c, d.is.d, draw); return; }
      const v = d.tile.querySelector('video'); if (!v) { c.remove(); cam = null; soon(); return; } d.tile.scrollIntoView({ block: 'center' });
      const attach = () => {
        const t = v.srcObject?.getVideoTracks?.()[0], pc = t && [...peers].find(p => p.getReceivers().some(r => r.track?.id === t.id)); if (!pc || cam !== c) return;
        c.pc = pc; c.d = [...net.devices.values()].find(x => x.name === d.name && /^(CAMERA|DOORBELL)$/.test(x.type)) ?? null; c.sid = calls.get(ufrag(pc.remoteDescription?.sdp)); c.sound = pc.getReceivers().find(r => r.track?.kind === 'audio')?.track ?? null; if (!c.d) c.pc = null;
        if (c.ear) hear(true); soon(); post({ did: `camera sound: ${pc.getTransceivers().filter(t => t.receiver.track?.kind === 'audio').map(t => t.currentDirection)}, line ${c.sid ? 'known' : 'unknown'}` });
      };
      const run = () => { setTimeout(attach, 300); return draw((v.srcObject ?? (v.readyState > 1 ? v.captureStream() : null))?.getVideoTracks()[0], () => { if (!v.isConnected) { cam = null; c.remove(); soon(); } }); };
      for (const e of ['loadeddata', 'playing']) v.addEventListener(e, run); run();
    }
  };
})();
