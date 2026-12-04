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
  joining: false, tries: 0, helloTimer: null, reported: new Set(),
};

// ------------------------------------------------------------------ connection
function connect() {
  clearTimeout(S.retry);
  clearTimeout(S.helloTimer);
  let ws;
  try { ws = new WebSocket(`ws://${location.host}/ws`); } catch (e) {
    joinFailed(`this browser can't open the live connection (${e.message || e})`);
    return;
  }
  S.ws = ws;
  let opened = false;
  ws.onopen = () => {
    opened = true;
    send({ t: "hello", token: TOKEN, name: S.name, inst: S.inst, rid: RID });
  };
  ws.onmessage = (ev) => {
    const now = performance.now();
    let m;
    try { m = JSON.parse(ev.data); } catch { return; }
    if (m.t === "ping") { send({ t: "pong", h: m.h, c: now }); return; }
    onMessage(m);
  };
  ws.onclose = (ev) => {
    clearTimeout(S.helloTimer);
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
    fetch("/api/clientlog", { method: "POST", keepalive: true,
      body: JSON.stringify({ msg: `${msg} | ${navigator.userAgent}` }) }).catch(() => {});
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

function hold(b, ts) {
  const n = S.down.get(b) || 0;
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
function hit(x, y) {
  for (const [r, b] of zones) if (x >= r.left && x <= r.right && y >= r.top && y <= r.bottom) return b;
  return -1;
}
function mark(b, on) { for (const [, z, el] of zones) if (z === b) el.classList.toggle("on", on); }

function wirePad(pad, slide) {
  pad.addEventListener("pointerdown", (e) => {
    e.preventDefault();
    const b = hit(e.clientX, e.clientY);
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
  const playing = () => !$("play").classList.contains("hidden") || !$("tap").classList.contains("hidden");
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

// Tap test: tap along to a steady flash; the median lag of taps behind flashes
// estimates this phone's touch + screen delay.
$("btn-tap").onclick = () => {
  const box = $("tap"), flash = $("tap-flash"), msg = $("tap-msg");
  const PERIOD = 600, BEATS = 16, SKIP = 4;
  const flashes = [], taps = [];
  box.classList.remove("hidden");
  msg.textContent = "Tap the screen each time it flashes";
  const start = performance.now() + 800;
  let beat = 0;
  function frame(now) {
    if (beat < BEATS && now >= start + beat * PERIOD) {
      flash.classList.add("on"); flashes.push(now); beat++;
      setTimeout(() => flash.classList.remove("on"), 90);
    }
    if (beat < BEATS || now < start + BEATS * PERIOD) requestAnimationFrame(frame);
    else finish();
  }
  function onTap(e) { e.preventDefault(); taps.push(e.timeStamp); }
  function finish() {
    box.removeEventListener("pointerdown", onTap);
    const lags = [];
    for (const t of taps) {
      let best = null;
      for (const f of flashes.slice(SKIP)) if (best === null || Math.abs(t - f) < Math.abs(best)) best = t - f;
      if (best !== null && Math.abs(best) < PERIOD / 2) lags.push(best);
    }
    lags.sort((a, b) => a - b);
    if (lags.length < 6) { msg.textContent = "Not enough taps - try again."; }
    else {
      const med = Math.round(lags[lags.length >> 1]);
      S.offset = Math.max(-60, Math.min(120, med));
      store.setItem("rp_offset", S.offset); showOffset();
      msg.textContent = `Your taps land ${med} ms after the flash. Offset set to ${S.offset} ms.`;
    }
    setTimeout(() => box.classList.add("hidden"), 2200);
  }
  box.addEventListener("pointerdown", onTap);
  requestAnimationFrame(frame);
};

tagZones();
wirePad($("pad-keys"), true);
wirePad($("pad-drums"), false);
wirePad($("pad-menu"), false);

// ?demo=keys|drums|menu shows a layout without joining (nothing is sent)
const DEMO = params.get("demo");
if (["keys", "drums", "menu"].includes(DEMO)) {
  S.name = "Demo";
  onMessage({ t: "welcome", slot: 1, inst: DEMO === "drums" ? "drums" : "keys", margin_ms: 48 });
  if (DEMO === "menu") onMessage({ t: "state", mode: "menu", paused: false, song: "Some Song" });
  else onMessage({ t: "state", mode: "play", paused: false, song: null });
}
