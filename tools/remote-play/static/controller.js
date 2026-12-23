// YARG Remote Play controller page. Protocol: remote_play/protocol.py.
// Every press/release is sent at once with its event.timeStamp (same clock as
// performance.now()) minus this phone's touch-latency offset; the host converts it to
// YARG's clock, so Wi-Fi delay up to the engine margin does not change the judgement.
"use strict";

const $ = (id) => document.getElementById(id);
const params = new URLSearchParams(location.search);
const TOKEN = params.get("s") || "";
const store = window.localStorage;

function randomId() {
  const a = new Uint8Array(12);
  crypto.getRandomValues(a);              // works on plain http, unlike randomUUID
  return Array.from(a, (x) => x.toString(16).padStart(2, "0")).join("");
}
const RID = store.getItem("rp_rid") || randomId();
store.setItem("rp_rid", RID);
// So the host's log can say which phone (cookie: sent with every request, even the page
// load) and which tab of it (sent with the live connection and with problem reports).
document.cookie = `rp_rid=${RID}; path=/; max-age=31536000; SameSite=Lax`;
const TAB = randomId().slice(0, 2);

const MENU = { up: 16, down: 17, left: 18, right: 19, ok: 20, back: 21, start: 22 };
const KEYMAP = {
  keys: { a: 0, s: 1, d: 2, f: 3, g: 4, 1: 0, 2: 1, 3: 2, 4: 3, 5: 4, " ": 5 },
  drums: { " ": 0, d: 1, f: 2, j: 3, k: 4, 1: 1, 2: 2, 3: 3, 4: 4 },
  menu: { ArrowUp: 16, ArrowDown: 17, ArrowLeft: 18, ArrowRight: 19, Enter: 20,
          Escape: 21, Backspace: 21, p: 22 },
};

const S = {
  ws: null, inst: null, name: "", slot: 0, margin: 0,
  yarg: { mode: "menu", paused: false, song: null }, manual: null,
  offset: Number(store.getItem("rp_offset") || 0),
  vibrate: store.getItem("rp_vibrate") !== "0",
  lefty: store.getItem("rp_lefty") === "1",
  down: new Map(),          // button -> number of fingers/keys holding it
  pointers: new Map(),      // pointerId -> button
  lastTs: 0, retry: null, joined: false,
  joining: false, tries: 0, helloTimer: null, reported: new Set(), replaced: false,
  lastHit: new Map(),        // drum button -> timeStamp of its last hit
};

// ------------------------------------------------------------------ connection
function connect() {
  clearTimeout(S.retry);
  clearTimeout(S.helloTimer);
  // One live socket per tab: an earlier attempt (a second tap, a retry) is dropped and its
  // handlers can no longer touch this tab's state.
  if (S.ws) {
    const prev = S.ws;
    prev.onopen = prev.onmessage = prev.onclose = null;
    try { prev.close(); } catch { /* already closed */ }
  }
  let ws;
  try { ws = new WebSocket(`ws://${location.host}/ws?tab=${TAB}`); } catch (e) {
    joinFailed(`this browser can't open the live connection (${e.message || e})`);
    return;
  }
  S.ws = ws;
  S.replaced = false;
  let opened = false;
  ws.onopen = () => {
    opened = true;
    ws.send(JSON.stringify({ t: "hello", token: TOKEN, name: S.name, inst: S.inst, rid: RID }));
  };
  ws.onmessage = (ev) => {
    const now = performance.now();
    let m;
    try { m = JSON.parse(ev.data); } catch { return; }
    if (m.t === "ping") { send({ t: "pong", h: m.h, c: now }); return; }
    onMessage(m);
  };
  ws.onclose = (ev) => {
    if (S.ws !== ws) return;
    clearTimeout(S.helloTimer);
    if (S.replaced) { setConn(false); releaseAll(performance.now(), false); return; }
    setConn(false);
    releaseAll(performance.now(), false);
    if (S.joined) { S.retry = setTimeout(connect, 1000); return; }
    if (S.joining) joinFailed(closeReason(ev.code, opened));
  };
  if (S.joining) {
    S.helloTimer = setTimeout(() => {
      if (S.joined || !S.joining) return;
      $("join-msg").textContent = "The host isn't answering yet...";
      report(ws.readyState === WebSocket.OPEN
        ? "connected, but the host hasn't let this phone in after 6 seconds"
        : "still trying to open the live connection after 6 seconds");
    }, 6000);
  }
}

// Before joining, a failed connection used to leave the page on "Connecting..." forever.
// Now it says why, retries, and tells the host (plain HTTP gets through when the WebSocket
// doesn't), so the failure shows up in host.log, the dashboard and YARG's dialog.
// WebSocket close codes, in words (shown to the player and sent to the host's log).
function closeReason(code, opened) {
  if (!opened) {
    return "this phone reached the game's page but not its live connection. Something between " +
      "the phone and the laptop is blocking it - most often a VPN or iCloud Private Relay on the " +
      "phone, a guest or isolated Wi-Fi network, or the phone being on mobile data";
  }
  switch (code) {
    case 1000: return "the host ended the connection before letting you in";
    case 1001: return "the host is shutting down or restarting";
    case 1008:
    case 1009: return "the host didn't accept what this page sent - reload the page";
    case 1011: return "the host hit an internal error - check its log";
    case 1012:
    case 1013: return "the host is restarting - it should come back in a moment";
    default:   return "the connection to the laptop dropped (weak Wi-Fi, or the phone switched networks)";
  }
}

function joinFailed(why) {
  S.tries += 1;
  $("join-msg").textContent = `Not connected: ${why}. Retrying (${S.tries})...`;
  report(`join failed: ${why}`);
  S.retry = setTimeout(connect, 2000);
}

function report(msg) {
  if (S.reported.has(msg)) return;   // once per distinct problem, not once per retry
  S.reported.add(msg);
  try {
    fetch(`/api/clientlog?tab=${TAB}`, { method: "POST", keepalive: true,
      body: JSON.stringify({ msg }) }).catch(() => {});
  } catch { /* nothing more we can do */ }
}

function send(m) {
  if (S.ws && S.ws.readyState === WebSocket.OPEN) S.ws.send(JSON.stringify(m));
}

function onMessage(m) {
  switch (m.t) {
    case "welcome":
      clearTimeout(S.helloTimer);
      S.joined = true; S.joining = false; S.tries = 0;
      S.slot = m.slot; S.inst = m.inst; S.margin = m.margin_ms;
      store.setItem("rp_inst", S.inst);
      $("join").classList.add("hidden"); $("play").classList.remove("hidden");
      $("who").textContent = `${S.name || "Player"} · ${S.inst === "keys" ? "Keys" : "Drums"} · P${S.slot}`;
      setConn(true); render();
      // First time on this phone: check its timing before playing (Skip is offered).
      if (!S.calOffered && store.getItem("rp_calibrated") !== "1" && !params.get("demo")) {
        S.calOffered = true;
        showCalibration(true);
      }
      break;
    case "replaced":
      // This phone opened the controller again in another tab (a new QR scan); that tab
      // has the slot now. Stop here instead of taking it back.
      S.replaced = true; S.joined = false; S.joining = false;
      clearTimeout(S.retry); clearTimeout(S.helloTimer);
      $("play").classList.add("hidden"); $("settings").classList.add("hidden");
      hideCalibration();
      $("join").classList.remove("hidden");
      $("join-msg").textContent = "This controller is open in another tab now. " +
        "Close this tab, or pick an instrument to play here instead.";
      break;
    case "margin": S.margin = m.ms; stats(); break;
    case "state": S.yarg = m; S.manual = null; render(); break;
    case "error":
      if (!S.joined) {
        // the host refused (wrong link, full...): retrying won't help
        S.joining = false; clearTimeout(S.helloTimer); clearTimeout(S.retry);
        $("join-msg").textContent = m.msg;
      }
      else { $("stats").textContent = m.msg; }
      if (/removed|wrong|full/.test(m.msg)) { S.joined = false; }
      break;
  }
}

function setConn(ok) { $("conn").className = "dot" + (ok ? " ok" : ""); stats(); }
function stats() { $("stats").textContent = S.margin ? `margin ${S.margin} ms` : ""; }

// ------------------------------------------------------------------ input
function emit(b, pressed, ts) {
  // event times can tie or (rarely) step back across pointers; keep them increasing
  let t = ts - S.offset;
  if (t <= S.lastTs) t = S.lastTs + 0.01;
  S.lastTs = t;
  send({ t: "in", b, p: pressed ? 1 : 0, ts: t });
}

const FLAM_MS = 45;   // a second touch on the same drum this soon is the same hit
function hold(b, ts) {
  const n = S.down.get(b) || 0;
  if (S.inst === "drums" && b < 16) {
    // Finger + palm, or two fingers landing together, would otherwise be two hits, and
    // the extra one an overhit (combo and Star Power lost). Real repeated notes on one
    // pad are much further apart (16ths at 200 BPM: 75 ms).
    const last = S.lastHit.get(b);
    if (last !== undefined && ts - last < FLAM_MS) { S.down.set(b, n + 1); mark(b, true); return; }
    S.lastHit.set(b, ts);
  }
  if (n > 0 && S.inst === "drums" && b < 16) emit(b, false, ts - 7);   // second finger = new hit
  S.down.set(b, n + 1);
  if (n === 0 || (S.inst === "drums" && b < 16)) emit(b, true, ts);
  if (S.vibrate && b < 16 && navigator.vibrate) navigator.vibrate(12);
  mark(b, true);
}

function release(b, ts) {
  const n = S.down.get(b) || 0;
  if (n <= 0) return;
  S.down.set(b, n - 1);
  if (n === 1) { emit(b, false, ts); mark(b, false); }
}

function releaseAll(ts, sendIt = true) {
  for (const [b, n] of S.down) if (n > 0) { if (sendIt) emit(b, false, ts); mark(b, false); }
  S.down.clear(); S.pointers.clear();
}

// zones: element -> button id, measured when a pad is shown or the screen turns
let zones = [];
function measure(pad) {
  zones = [];
  pad.querySelectorAll("[data-z]").forEach((el) => zones.push([el.getBoundingClientRect(), Number(el.dataset.z), el]));
}
// snap: a touch outside every zone (the gaps between drum pads, the gap above the kick)
// counts as the nearest one instead of being dropped - glass gives no feel for edges.
function hit(x, y, snap = false) {
  let best = -1, bestD = Infinity;
  for (const [r, b, el] of zones) {
    if (x >= r.left && x <= r.right && y >= r.top && y <= r.bottom) return b;
    if (!snap || !el.closest(".pad") || el.closest(".pad").classList.contains("hidden")) continue;
    const dx = Math.max(r.left - x, 0, x - r.right), dy = Math.max(r.top - y, 0, y - r.bottom);
    const d = dx * dx + dy * dy;
    if (d < bestD) { bestD = d; best = b; }
  }
  return best;
}
function mark(b, on) { for (const [, z, el] of zones) if (z === b) el.classList.toggle("on", on); }

function wirePad(pad, slide, snap = false) {
  pad.addEventListener("pointerdown", (e) => {
    e.preventDefault();
    const b = hit(e.clientX, e.clientY, snap);
    if (b < 0) return;
    S.pointers.set(e.pointerId, b);
    hold(b, e.timeStamp);
  });
  if (slide) pad.addEventListener("pointermove", (e) => {
    if (!S.pointers.has(e.pointerId)) return;
    const b = hit(e.clientX, e.clientY), old = S.pointers.get(e.pointerId);
    if (b === old) return;
    release(old, e.timeStamp);
    S.pointers.set(e.pointerId, b);
    if (b >= 0) hold(b, e.timeStamp);
  });
  const up = (e) => {
    if (!S.pointers.has(e.pointerId)) return;
    const b = S.pointers.get(e.pointerId);
    S.pointers.delete(e.pointerId);
    if (b >= 0) release(b, e.timeStamp);
  };
  pad.addEventListener("pointerup", up);
  pad.addEventListener("pointercancel", up);
  pad.addEventListener("contextmenu", (e) => e.preventDefault());
}

// Fast taps and chords look like double-tap-zoom and pinch-zoom to the browser. CSS
// touch-action stops that on modern browsers; iOS Safari ignores user-scalable=no, so
// also block its pinch gesture events and multi-finger moves while playing.
function blockBrowserZoom() {
  const playing = () => !$("play").classList.contains("hidden") || !$("calib").classList.contains("hidden");
  for (const type of ["gesturestart", "gesturechange", "gestureend"]) {
    document.addEventListener(type, (e) => e.preventDefault(), { passive: false });
  }
  document.addEventListener("touchmove", (e) => {
    if (e.touches.length > 1 || playing()) e.preventDefault();
  }, { passive: false });
  document.addEventListener("dblclick", (e) => e.preventDefault(), { passive: false });
}
blockBrowserZoom();

function tagZones() {
  document.querySelectorAll("#pad-keys .lane").forEach((el, i) => (el.dataset.z = i));
  document.querySelector("#pad-keys .sp").dataset.z = 5;
  document.querySelector("#pad-drums .kick").dataset.z = 0;
  document.querySelectorAll("#pad-drums .drum").forEach((el, i) => (el.dataset.z = i + 1));
  document.querySelectorAll("#pad-menu [data-b]").forEach((el) => (el.dataset.z = el.dataset.b));
}

addEventListener("keydown", (e) => {
  if (e.repeat || !S.joined || !$("settings").classList.contains("hidden")) return;
  const map = KEYMAP[current() === "menu" ? "menu" : S.inst] || {};
  const b = map[e.key] ?? KEYMAP.menu[e.key];
  if (b === undefined) return;
  e.preventDefault();
  hold(b, e.timeStamp);
});
addEventListener("keyup", (e) => {
  if (!S.joined) return;
  for (const m of [KEYMAP[S.inst] || {}, KEYMAP.menu]) if (m[e.key] !== undefined) release(m[e.key], e.timeStamp);
});
addEventListener("blur", () => releaseAll(performance.now()));
document.addEventListener("visibilitychange", () => { if (document.hidden) releaseAll(performance.now()); });

// ------------------------------------------------------------------ screens
function current() {
  if (S.manual) return S.manual;
  return S.yarg.mode === "play" && !S.yarg.paused ? "play" : "menu";
}

function render() {
  if (!S.joined) return;
  const mode = current();
  const pad = mode === "menu" ? $("pad-menu") : $(S.inst === "keys" ? "pad-keys" : "pad-drums");
  releaseAll(performance.now());
  for (const id of ["pad-menu", "pad-keys", "pad-drums"]) $(id).classList.toggle("hidden", $(id) !== pad);
  $("btn-mode").textContent = mode === "menu" ? (S.inst === "keys" ? "Keys" : "Drums") : "Menu";
  $("song").textContent = S.yarg.song ? `Now: ${S.yarg.song}` : "";
  document.body.classList.toggle("lefty", S.lefty);
  requestAnimationFrame(() => measure(pad));
}

addEventListener("resize", () => render());

$("btn-mode").onclick = () => { S.manual = current() === "menu" ? "play" : "menu"; render(); };
$("btn-start").addEventListener("pointerdown", (e) => { e.preventDefault(); hold(MENU.start, e.timeStamp); });
$("btn-start").addEventListener("pointerup", (e) => release(MENU.start, e.timeStamp));
$("btn-settings").onclick = () => { releaseAll(performance.now()); $("settings").classList.remove("hidden"); };
$("btn-close").onclick = () => { $("settings").classList.add("hidden"); render(); };
$("btn-switch").onclick = () => {
  send({ t: "inst", inst: S.inst === "keys" ? "drums" : "keys" });
  $("settings").classList.add("hidden");
};

function join(inst) {
  S.inst = inst;
  S.name = ($("name").value || "").trim().slice(0, 16);
  store.setItem("rp_name", S.name);
  $("join-msg").textContent = TOKEN ? "Connecting..." : "This link has no session code - ask the host for the link.";
  if (!TOKEN) return;
  S.joining = true; S.tries = 0;
  goFullscreen();
  connect();
}

async function goFullscreen() {
  try {
    if (document.documentElement.requestFullscreen) await document.documentElement.requestFullscreen();
    if (screen.orientation && screen.orientation.lock) await screen.orientation.lock("landscape");
  } catch { /* iOS / desktop: fine without */ }
  try { if (navigator.wakeLock) await navigator.wakeLock.request("screen"); } catch { /* needs https */ }
}

document.querySelectorAll("#join [data-inst]").forEach((b) => (b.onclick = () => join(b.dataset.inst)));
$("name").value = store.getItem("rp_name") || "";

// ------------------------------------------------------------------ settings
function showOffset() { $("off-val").textContent = `${S.offset} ms`; $("offset").value = S.offset; }
$("offset").oninput = (e) => { S.offset = Number(e.target.value); store.setItem("rp_offset", S.offset); showOffset(); };
$("vibrate").checked = S.vibrate;
$("vibrate").onchange = (e) => { S.vibrate = e.target.checked; store.setItem("rp_vibrate", S.vibrate ? "1" : "0"); };
$("lefty").checked = S.lefty;
$("lefty").onchange = (e) => { S.lefty = e.target.checked; store.setItem("rp_lefty", S.lefty ? "1" : "0"); };
showOffset();

// ------------------------------------------------------------------ timing check
// Tap along to a metronome click played by this phone. People sync to sound much more
// tightly than to a flash, and in the game they play to the music, so the result is the
// delay between "I tapped on the beat" and the tap's timestamp: the touch screen's delay
// plus the player's own habit. Clicks are timed at the moment they leave the speaker
// (AudioContext.getOutputTimestamp), so the phone's audio delay is not counted.
const CAL = { PERIOD_S: 0.6, COUNT_IN: 4, BEATS: 16, MIN_GOOD: 10, MAX_SPREAD_MS: 35 };
let calRun = null;   // the running check, or null

function showCalibration(firstJoin) {
  releaseAll(performance.now());
  $("settings").classList.add("hidden");
  $("calib").classList.remove("hidden");
  $("calib-start").textContent = "Start";
  $("calib-skip").textContent = firstJoin ? "Skip" : "Cancel";
  $("calib-buttons").classList.remove("hidden");
  $("calib-msg").textContent = "Turn the sound up. You'll hear 4 count-in clicks, then tap anywhere on " +
    "the screen on every click (16 more). Takes about 15 seconds. No clicks? Turn the volume up, " +
    "and on iPhone flip the silent switch off.";
}

function hideCalibration() {
  if (calRun) calRun.stop();
  $("calib").classList.add("hidden");
  render();
}

function startCalibration() {
  const AC = window.AudioContext || window.webkitAudioContext;
  if (!AC) { $("calib-msg").textContent = "This browser can't play the clicks - set the offset by hand in Settings."; return; }
  const unmute = unmuteOnIPhone();
  const ctx = new AC({ latencyHint: "interactive" });
  ctx.resume();
  const flash = $("tap-flash"), box = $("calib");
  const total = CAL.COUNT_IN + CAL.BEATS;
  const t0 = ctx.currentTime + 0.6;
  const beats = [];
  for (let i = 0; i < total; i++) {
    const t = t0 + i * CAL.PERIOD_S;
    beats.push(t);
    const osc = ctx.createOscillator(), gain = ctx.createGain();
    osc.frequency.value = i < CAL.COUNT_IN ? 1500 : 1000;
    gain.gain.setValueAtTime(0.0001, t);
    gain.gain.exponentialRampToValueAtTime(0.9, t + 0.002);
    gain.gain.exponentialRampToValueAtTime(0.0001, t + 0.05);
    osc.connect(gain).connect(ctx.destination);
    osc.start(t); osc.stop(t + 0.06);
  }
  // performance.now() at which context time t is heard
  const heardAt = (t) => {
    const ts = ctx.getOutputTimestamp ? ctx.getOutputTimestamp() : null;
    if (ts && ts.performanceTime > 0) return ts.performanceTime + (t - ts.contextTime) * 1000;
    const lat = ctx.outputLatency || ctx.baseLatency || 0;
    return performance.now() + (t - ctx.currentTime + lat) * 1000;
  };
  const taps = [];
  const onTap = (e) => { e.preventDefault(); taps.push(e.timeStamp); };
  box.addEventListener("pointerdown", onTap);
  $("calib-buttons").classList.add("hidden");
  $("calib-msg").textContent = "Listen... (count-in)";

  let shown = -1, raf = 0;
  const frame = () => {
    const now = performance.now();
    let i = shown;
    while (i + 1 < total && now >= heardAt(beats[i + 1])) i++;
    if (i !== shown) {
      shown = i;
      flash.className = i < CAL.COUNT_IN ? "count" : "on";
      setTimeout(() => { flash.className = ""; }, 90);
      if (i === CAL.COUNT_IN - 1) $("calib-msg").textContent = "Tap on every click now";
    }
    if (now < heardAt(beats[total - 1]) + CAL.PERIOD_S * 700) raf = requestAnimationFrame(frame);
    else finish();
  };
  raf = requestAnimationFrame(frame);

  function cleanup() {
    cancelAnimationFrame(raf);
    box.removeEventListener("pointerdown", onTap);
    flash.className = "";
    ctx.close().catch(() => {});
    unmute.stop();
    calRun = null;
  }
  function finish() {
    const heard = beats.slice(CAL.COUNT_IN).map(heardAt);
    cleanup();
    const r = calibrationResult(heard, taps);
    $("calib-buttons").classList.remove("hidden");
    $("calib-start").textContent = "Again";
    if (!r.ok) {
      $("calib-skip").textContent = "Skip";
      $("calib-msg").textContent = r.why + " Try again - tap on each click, not ahead of it.";
      return;
    }
    S.offset = Math.max(-60, Math.min(120, r.lag));
    store.setItem("rp_offset", S.offset); store.setItem("rp_calibrated", "1"); showOffset();
    $("calib-skip").textContent = "Play";
    $("calib-msg").textContent = `Your taps land ${r.lag} ms after the click (steady to about ` +
      `${r.spread} ms). Offset set to ${S.offset} ms.`;
  }
  calRun = { stop: cleanup };
}

// iPhones mute Web Audio when the ring/silent switch is on (it plays as "ambient" sound),
// so the clicks were silent. Media playback ignores the switch: declare it (iOS 17+), and
// for older iOS play a silent looping <audio> clip during the check, which switches the
// page's audio to playback. Must start inside the tap on Start. Harmless elsewhere.
function unmuteOnIPhone() {
  try { if (navigator.audioSession) navigator.audioSession.type = "playback"; } catch { /* old Safari */ }
  const rate = 8000, n = rate / 10;                       // 0.1 s of silence, 8-bit mono WAV
  const bytes = new Uint8Array(44 + n);
  const dv = new DataView(bytes.buffer);
  const str = (o, s) => { for (let i = 0; i < s.length; i++) bytes[o + i] = s.charCodeAt(i); };
  str(0, "RIFF"); dv.setUint32(4, 36 + n, true); str(8, "WAVEfmt ");
  dv.setUint32(16, 16, true); dv.setUint16(20, 1, true); dv.setUint16(22, 1, true);
  dv.setUint32(24, rate, true); dv.setUint32(28, rate, true); dv.setUint16(32, 1, true);
  dv.setUint16(34, 8, true); str(36, "data"); dv.setUint32(40, n, true);
  bytes.fill(128, 44);                                     // 8-bit silence is 128
  const url = URL.createObjectURL(new Blob([bytes], { type: "audio/wav" }));
  const el = new Audio(url);
  el.loop = true;
  el.setAttribute("playsinline", "");
  el.play().catch(() => { /* not needed or not allowed; Web Audio still tries */ });
  return { stop() { el.pause(); URL.revokeObjectURL(url); } };
}

// Lag of each tap behind its nearest beat; drop strays (more than 3 spreads from the
// median), then the mean of the rest. Too few or too uneven taps -> ask for another go.
function calibrationResult(heard, taps) {
  const half = CAL.PERIOD_S * 500;
  const lags = [];
  for (const t of taps) {
    let best = null;
    for (const h of heard) if (best === null || Math.abs(t - h) < Math.abs(best)) best = t - h;
    if (best !== null && Math.abs(best) < half) lags.push(best);
  }
  if (lags.length < CAL.MIN_GOOD) {
    return { ok: false, why: `Only ${lags.length} taps landed near a click (need ${CAL.MIN_GOOD}).` };
  }
  const median = (xs) => { const s = xs.slice().sort((a, b) => a - b); return s[s.length >> 1]; };
  const med = median(lags);
  const spread = Math.max(1.4826 * median(lags.map((x) => Math.abs(x - med))), 5);
  const kept = lags.filter((x) => Math.abs(x - med) <= 3 * spread);
  const lag = Math.round(kept.reduce((a, b) => a + b, 0) / kept.length);
  if (kept.length < CAL.MIN_GOOD || spread > CAL.MAX_SPREAD_MS) {
    return { ok: false, why: `Your taps were too uneven to measure (about ${Math.round(spread)} ms apart from beat to beat).` };
  }
  return { ok: true, lag, spread: Math.round(spread) };
}

$("btn-tap").onclick = () => showCalibration(false);
$("calib-start").onclick = () => startCalibration();
$("calib-skip").onclick = () => hideCalibration();

tagZones();
wirePad($("pad-keys"), true);
wirePad($("pad-drums"), false, true);
wirePad($("pad-menu"), false);

// ?demo=keys|drums|menu shows a layout without joining (nothing is sent)
const DEMO = params.get("demo");
if (["keys", "drums", "menu"].includes(DEMO)) {
  S.name = "Demo";
  onMessage({ t: "welcome", slot: 1, inst: DEMO === "drums" ? "drums" : "keys", margin_ms: 48 });
  if (DEMO === "menu") onMessage({ t: "state", mode: "menu", paused: false, song: "Some Song" });
  else onMessage({ t: "state", mode: "play", paused: false, song: null });
}
