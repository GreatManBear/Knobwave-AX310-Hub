// Runs inside pages in the deck's own player: fills the screen with the video, reports state on real player events
// (nothing polls), and offers the few controls the deck draws itself.
(() => {
  if (window.top !== window || window.__ax) return;
  const root = () => document.documentElement;
  const css = `
html.ax-fill, html.ax-fill body { overflow: hidden !important }
html.ax-fill #masthead-container { display: none !important }
.ax-player { position: fixed !important; inset: 0 !important; width: 100vw !important; height: 100vh !important; max-width: none !important; max-height: none !important; z-index: 2147483000 !important; background: #000 !important }
.ax-player .html5-video-container { position: absolute !important; inset: 0 !important; width: 100% !important; height: 100% !important }
.ax-player video, video.ax-player { position: absolute !important; left: 0 !important; top: 0 !important; width: 100% !important; height: 100% !important; object-fit: contain !important }
.ax-player:not(.ad-showing) :is(.ytp-chrome-top, .ytp-chrome-bottom, .ytp-gradient-top, .ytp-gradient-bottom, .ytp-ce-element, .ytp-pause-overlay, .branding-img, .ytp-cards-teaser, .ytp-bezel-text-wrapper, .ytp-bezel, .ytp-spinner-message) { display: none !important }`;
  const video = () => [...document.querySelectorAll('video')].filter(v => v.readyState > 0).sort((a, b) => b.clientWidth * b.clientHeight - a.clientWidth * a.clientHeight)[0];
  const watchId = () => location.hostname.endsWith('youtube.com') && location.pathname === '/watch' ? new URLSearchParams(location.search).get('v') : null;
  const filled = () => root().classList.contains('ax-fill');
  const typing = a => !!a && (a.isContentEditable || a.tagName === 'TEXTAREA' || a.tagName === 'INPUT' && !/^(button|checkbox|radio|submit|range|file|image|reset|color)$/.test(a.type));
  let sent = 0, leftFull = null;

  const post = now => {
    const t = performance.now(); if (!now && t - sent < 450) return; sent = t;
    const v = video();
    window.chrome.webview.postMessage({
      url: location.href, title: document.title.replace(/^\(\d+\) /, '').replace(/ - YouTube$/, ''), hasVideo: !!v, filled: filled(), typing: typing(document.activeElement), typingY: typing(document.activeElement) ? document.activeElement.getBoundingClientRect().bottom * 480 / innerHeight : 0,
      time: v ? v.currentTime : 0, duration: v && isFinite(v.duration) ? v.duration : 0, paused: v ? v.paused : true, rate: v ? v.playbackRate : 1,
      ad: !!document.querySelector('.ad-showing'), captions: document.querySelector('.ytp-subtitles-button')?.getAttribute('aria-pressed') === 'true', quality: document.getElementById('movie_player')?.getPlaybackQuality?.() ?? '', volume: loud(v)
    });
  };
  const loud = v => { const p = document.getElementById('movie_player'); return p?.getVolume ? p.isMuted?.() ? 0 : p.getVolume() / 100 : v ? v.muted ? 0 : v.volume : -1; };
  const fill = on => {
    document.querySelectorAll('.ax-player').forEach(e => e.classList.remove('ax-player')); root().classList.remove('ax-fill');
    const v = on && video();
    if (v) {
      if (!document.getElementById('ax-css')) { const s = document.createElement('style'); s.id = 'ax-css'; s.textContent = css; document.head.append(s); }
      (v.closest('.html5-video-player') || v).classList.add('ax-player'); root().classList.add('ax-fill'); leftFull = null;
    }
    window.dispatchEvent(new Event('resize')); post(true);
  };
  const click = q => document.querySelector(q)?.click();
  // The deck has 480 lines, so more than 480p is only work: YouTube is asked for that once per video.
  const lines = 'large'; let asked = '';
  const limit = () => { const p = document.getElementById('movie_player'), key = location.href + document.querySelector('.ad-showing'); if (!lines || !p?.setPlaybackQualityRange || asked === key || !p.getAvailableQualityLevels?.().includes(lines)) return; asked = key; p.setPlaybackQualityRange(lines, lines); };
  let jumped = 0;
  window.__ax = {
    // Stay with the player on the PC: small differences by going a little faster or slower, big ones with a jump.
    follow(t, play, rate) {
      const v = video(); if (!v || document.querySelector('.ad-showing')) return;
      if (v.paused === play) { if (play) v.play()?.catch?.(() => {}); else v.pause(); }
      const d = t === null ? 0 : t - v.currentTime; let r = rate;
      if (!play) { if (Math.abs(d) > .3) v.currentTime = t; }
      else if (Math.abs(d) > 1.5) { if (performance.now() - jumped > 4000) { jumped = performance.now(); v.currentTime = t + .3; } }
      else if (Math.abs(d) > .06) r = rate * (1 + Math.max(-.25, Math.min(.25, Math.round(d * 10) / 20 || Math.sign(d) * .05)));
      if (Math.abs(v.playbackRate - r) > .001) v.playbackRate = r;
    },
    volume(x) { const p = document.getElementById('movie_player'); if (p?.setVolume) { p.unMute?.(); p.setVolume(Math.round(x * 100)); } else { const v = video(); if (v) { v.muted = false; v.volume = x; } } },
    auto: true, fill, leave() { leftFull = watchId(); fill(false); },
    toggle() { const v = video(); if (v) v.paused ? v.play() : v.pause(); }, pause() { video()?.pause(); },
    seek(t) { const v = video(); if (v) { v.currentTime = Math.max(0, Math.min(t, v.duration || t)); post(true); } }, skip(d) { const v = video(); if (v) this.seek(v.currentTime + d); },
    next() { click('.ytp-next-button'); }, captions() { click('.ytp-subtitles-button'); setTimeout(() => post(true), 100); },
    speed() { const v = video(), s = [1, 1.25, 1.5, 2]; if (v) v.playbackRate = s[(s.indexOf(v.playbackRate) + 1) % s.length]; }
  };
  for (const e of ['timeupdate', 'play', 'pause', 'loadedmetadata', 'seeked', 'ratechange', 'ended']) document.addEventListener(e, () => post(e !== 'timeupdate'), true);
  document.addEventListener('playing', () => { limit(); const id = watchId(); if (window.__ax.auto && id && id !== leftFull && !filled()) fill(true); }, true);
  for (const e of ['focusin', 'focusout']) document.addEventListener(e, () => setTimeout(() => post(true), 60), true);
  document.addEventListener('yt-navigate-finish', () => { if (!watchId() && filled()) fill(false); else post(true); });
  document.addEventListener('DOMContentLoaded', () => post(true));
})();
