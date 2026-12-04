"""Remote Play host: serves the controller page, runs one WebSocket per phone, and
forwards timestamped presses to YARG over localhost UDP.

Timing path of one press:
  page:  ts = event.timeStamp - device latency   (page clock, ms)
  host:  press_host = player.clock.to_local(ts/1000)       (phone->host offset)
         delay      = arrival_host - press_host            (transport delay, measured)
         y          = link.to_yarg_time(press_host)        (host->YARG offset)
  YARG:  queues the state event at y; the player's engine runs margin_ms behind, so the
         press is judged at y as long as delay + one frame < margin.
"""
from __future__ import annotations

import asyncio
import collections
import json
import logging
import re
import socket
import time
from pathlib import Path

from aiohttp import WSMsgType, web

from .clock import engine_margin_ms
from .protocol import BadMessage, check_input, check_instrument, clean_name, decode, encode
from .session import Player, Session, SessionFull
from .yarg_link import YargLink

log = logging.getLogger("remote_play")

STATIC = Path(__file__).resolve().parent.parent / "static"
PING_FAST_S, PING_FAST_N, PING_SLOW_S = 0.1, 20, 1.0
FRAME_S = 0.034          # up to two 60 fps frames between arrival and the engine seeing it
MARGIN_STEP_MS = 5       # resend a margin only when it moved this much


def lan_addresses() -> list[str]:
    """This machine's IPv4 addresses that a phone on the same network could reach;
    the default-route one first. (The UDP 'connect' sends nothing.)"""
    found: list[str] = []
    try:
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as s:
            s.connect(("10.255.255.255", 1))
            found.append(s.getsockname()[0])
    except OSError:
        pass
    try:
        for info in socket.getaddrinfo(socket.gethostname(), None, socket.AF_INET):
            ip = info[4][0]
            if ip not in found:
                found.append(ip)
    except OSError:
        pass
    return [ip for ip in found if not ip.startswith(("127.", "169.254."))] or ["127.0.0.1"]


class Host:
    def __init__(self, session: Session, port: int, link: YargLink | None = None,
                 clock=time.perf_counter):
        self.session = session
        self.port = port
        self.now = clock
        self.link = link
        self.sockets: dict[int, web.WebSocketResponse] = {}
        self.yarg_state: dict = {"t": "state", "mode": "menu", "song": None, "paused": False}
        self.stopped = asyncio.Event()   # set by /api/shutdown (YARG's "Stop Session")
        # what happened, newest last: phones loading the page, connecting, joining, being
        # refused or dropping, and the YARG link. Logged too (host.log); shown on the
        # dashboard and in YARG's Remote Play dialog.
        self.events: collections.deque = collections.deque(maxlen=50)

    def event(self, msg: str) -> None:
        log.info("%s", msg)
        self.events.append({"t": time.strftime("%H:%M:%S"), "msg": msg})

    # ---------------------------------------------------------------- links
    def join_url(self, ip: str) -> str:
        return f"http://{ip}:{self.port}/?s={self.session.token}"

    def on_yarg_connect(self) -> None:
        self.event("game linked")
        for p in self.session.players.values():
            if p.connected:
                self._to_yarg({"t": "join", "s": p.slot, "name": p.name, "inst": p.inst,
                               "margin_ms": p.margin_ms})

    def on_yarg_message(self, msg: dict) -> None:
        if msg.get("t") == "state":
            changed = msg != self.yarg_state
            self.yarg_state = msg
            if changed:
                for ws in list(self.sockets.values()):
                    asyncio.ensure_future(self._send(ws, msg))

    # ---------------------------------------------------------------- per press
    def handle_input(self, player: Player, msg: dict, arrival: float) -> dict:
        """Validate and time one press. Returns the datagram for YARG."""
        b, p, ts_ms = check_input(msg, player.inst)
        y = None
        if player.clock.ready:
            press = player.clock.to_local(ts_ms / 1000.0)
            delay = arrival - press
            player.delay.add(delay)
            if delay + FRAME_S > player.margin_ms / 1000.0:
                player.late += 1
            if self.link is not None:
                y = self.link.to_yarg_time(press)
        player.inputs += 1
        return {"t": "in", "s": player.slot, "b": b, "p": p, "y": y}

    def update_margin(self, player: Player) -> bool:
        """Re-derive the engine margin from measured delay; True if it changed enough to send."""
        want = engine_margin_ms(player.delay.quantile(0.99), player.clock.rtt(0.5), FRAME_S)
        if abs(want - player.margin_ms) >= MARGIN_STEP_MS:
            player.margin_ms = want
            return True
        return False

    # ---------------------------------------------------------------- web
    async def _send(self, ws: web.WebSocketResponse, msg: dict) -> None:
        if not ws.closed:
            try:
                await ws.send_str(encode(msg))
            except ConnectionError:
                pass

    def _to_yarg(self, msg: dict) -> None:
        if self.link is not None:
            self.link.send(msg)

    async def _ping_loop(self, ws: web.WebSocketResponse, player: Player) -> None:
        n = 0
        while not ws.closed:
            await self._send(ws, {"t": "ping", "h": self.now()})
            n += 1
            if n % 5 == 0 and self.update_margin(player):
                self._to_yarg({"t": "margin", "s": player.slot, "ms": player.margin_ms})
                await self._send(ws, {"t": "margin", "ms": player.margin_ms})
            await asyncio.sleep(PING_FAST_S if n < PING_FAST_N else PING_SLOW_S)

    async def ws_handler(self, request: web.Request) -> web.WebSocketResponse:
        ws = web.WebSocketResponse(heartbeat=10.0, max_msg_size=4096)
        await ws.prepare(request)
        _set_nodelay(request)
        src = _who(request)
        self.event(f"{src}: connection opened")
        player: Player | None = None
        pinger: asyncio.Task | None = None
        try:
            async for raw in ws:
                if raw.type != WSMsgType.TEXT:
                    continue
                arrival = self.now()
                try:
                    msg = decode(raw.data)
                    kind = msg["t"]
                    if player is None:
                        if kind != "hello":
                            raise BadMessage("say hello first")
                        player = self._hello(msg)
                        old = self.sockets.get(player.slot)
                        # Claim the slot BEFORE closing the old socket: its handler's cleanup
                        # runs during the close and would otherwise mark this player gone.
                        self.sockets[player.slot] = ws
                        if old is not None and old is not ws:
                            # Same phone, newer tab (each QR scan opens one) or a reconnect.
                            # Tell the old one to stand down, or the two tabs take the slot
                            # from each other every second and neither stays joined.
                            await self._send(old, {"t": "replaced"})
                            await old.close()
                            self.event(f"{src}: {player.name} moved to a newer tab or connection")
                        self.event(f"{src}: {player.name} joined on {player.inst} (P{player.slot})")
                        await self._send(ws, {"t": "welcome", "slot": player.slot,
                                              "inst": player.inst, "margin_ms": player.margin_ms})
                        await self._send(ws, self.yarg_state)
                        self._to_yarg({"t": "join", "s": player.slot, "name": player.name,
                                       "inst": player.inst, "margin_ms": player.margin_ms})
                        pinger = asyncio.create_task(self._ping_loop(ws, player))
                    elif kind == "in":
                        self._to_yarg(self.handle_input(player, msg, arrival))
                    elif kind == "pong":
                        h, c = msg.get("h"), msg.get("c")
                        if isinstance(h, (int, float)) and isinstance(c, (int, float)):
                            player.clock.add(float(h), float(c) / 1000.0, arrival)
                    elif kind == "inst":
                        player.inst = check_instrument(msg.get("inst"))
                        self._to_yarg({"t": "join", "s": player.slot, "name": player.name,
                                       "inst": player.inst, "margin_ms": player.margin_ms})
                        await self._send(ws, {"t": "welcome", "slot": player.slot,
                                              "inst": player.inst, "margin_ms": player.margin_ms})
                except BadMessage as exc:
                    await self._send(ws, {"t": "error", "msg": str(exc)})
                    if player is None:
                        self.event(f"{src}: refused - {exc}")
                        break
                except SessionFull as exc:
                    self.event(f"{src}: refused - {exc}")
                    await self._send(ws, {"t": "error", "msg": str(exc)})
                    break
        except Exception as exc:
            self.event(f"{src}: connection error - {type(exc).__name__}: {exc}")
            raise
        finally:
            who = player.name if player is not None else "phone (not joined)"
            self.event(f"{src}: {who} disconnected - {_close_reason(ws.close_code)}")
            if pinger:
                pinger.cancel()
            if player is not None and self.sockets.get(player.slot) is ws:
                del self.sockets[player.slot]
                self.session.leave(player.slot)
                self._to_yarg({"t": "leave", "s": player.slot})
        return ws

    def _hello(self, msg: dict) -> Player:
        if not self.session.check_token(msg.get("token")):
            raise BadMessage("wrong or expired session link - ask the host for the current one")
        rid = msg.get("rid")
        if not isinstance(rid, str) or not 8 <= len(rid) <= 64:
            raise BadMessage("bad rejoin id")
        player, _ = self.session.join(rid, clean_name(msg.get("name")),
                                      check_instrument(msg.get("inst")))
        return player

    async def index(self, request: web.Request) -> web.FileResponse:
        self.event(f"{_who(request)}: page opened")
        return web.FileResponse(STATIC / "index.html", headers={"Cache-Control": "no-store"})

    async def client_log(self, request: web.Request) -> web.Response:
        """A phone reporting a problem it hit (e.g. its WebSocket closing before it joined).
        Plain HTTP, so it gets through even when the WebSocket doesn't."""
        raw = (await request.content.read(2048)).decode("utf-8", "replace")
        try:
            msg = str(json.loads(raw).get("msg", ""))
        except (ValueError, AttributeError):
            msg = raw
        self.event(f"{_who(request)}: phone reports: {msg[:300]}")
        return web.json_response({"ok": True})

    async def status(self, request: web.Request) -> web.Response:
        if not _is_local(request):
            raise web.HTTPForbidden()
        return web.json_response({
            "token": self.session.token,
            "urls": [self.join_url(ip) for ip in lan_addresses()],
            "yarg": {"connected": bool(self.link and self.link.connected),
                     "rtt_ms": (round(self.link.sync.rtt(0.5) * 1000, 2)
                                if self.link and self.link.sync.ready else None),
                     "state": self.yarg_state},
            "players": [p.summary() for p in sorted(self.session.players.values(),
                                                    key=lambda p: p.slot)],
            "events": list(self.events)[-20:],
        })

    async def kick(self, request: web.Request) -> web.Response:
        if not _is_local(request):
            raise web.HTTPForbidden()
        slot = int(request.match_info["slot"])
        ws = self.sockets.pop(slot, None)
        self.session.kick(slot)
        self._to_yarg({"t": "leave", "s": slot})
        if ws is not None:
            await self._send(ws, {"t": "error", "msg": "removed by the host"})
            await ws.close()
        return web.json_response({"ok": True})

    async def dashboard(self, request: web.Request) -> web.FileResponse:
        if not _is_local(request):
            raise web.HTTPForbidden()
        return web.FileResponse(STATIC / "host.html", headers={"Cache-Control": "no-store"})

    async def qr(self, request: web.Request) -> web.Response:
        if not _is_local(request):
            raise web.HTTPForbidden()
        import segno
        url = request.query.get("u") or self.join_url(lan_addresses()[0])
        return web.Response(text=segno.make(url, error="m").svg_inline(scale=8, border=2),
                            content_type="image/svg+xml")

    async def qr_png(self, request: web.Request) -> web.Response:
        """The join QR as PNG, for YARG's in-game Remote Play dialog (Unity can't load SVG)."""
        if not _is_local(request):
            raise web.HTTPForbidden()
        import io
        import segno
        url = request.query.get("u") or self.join_url(lan_addresses()[0])
        buf = io.BytesIO()
        segno.make(url, error="m").save(buf, kind="png", scale=8, border=2)
        return web.Response(body=buf.getvalue(), content_type="image/png",
                            headers={"Cache-Control": "no-store"})

    async def shutdown(self, request: web.Request) -> web.Response:
        """Stop the host on YARG's "Stop Session", whoever started it."""
        if not _is_local(request):
            raise web.HTTPForbidden()
        self.stopped.set()
        return web.json_response({"ok": True})

    def app(self) -> web.Application:
        app = web.Application()
        app.on_response_prepare.append(_no_stale_static)
        app.router.add_get("/", self.index)
        app.router.add_get("/ws", self.ws_handler)
        app.router.add_get("/host", self.dashboard)
        app.router.add_get("/api/status", self.status)
        app.router.add_post("/api/kick/{slot:\\d+}", self.kick)
        app.router.add_get("/qr.svg", self.qr)
        app.router.add_get("/qr.png", self.qr_png)
        app.router.add_post("/api/shutdown", self.shutdown)
        app.router.add_post("/api/clientlog", self.client_log)
        app.router.add_static("/static", STATIC)
        return app


def _who(request: web.Request) -> str:
    """Who an event is about, for the log: 'phone 3fa2 (Android Pixel 8 Chrome, 192.168.0.50) tab 7c'.
    The phone id is the start of its rejoin id (the page keeps it in a cookie, so even the
    first page load carries it once the phone has been here before); the tab id tells two
    tabs on one phone apart (WebSocket and phone reports only)."""
    rid = request.cookies.get("rp_rid", "")
    phone = f"phone {rid[:4]}" if re.fullmatch(r"[0-9a-f]{8,64}", rid) else "new phone"
    label = f"{phone} ({_device(request.headers.get('User-Agent', ''))}, {request.remote or '?'})"
    tab = request.query.get("tab", "")
    if re.fullmatch(r"[0-9a-f]{1,8}", tab):
        label += f" tab {tab}"
    return label


def _device(ua: str) -> str:
    """Rough device + browser from a User-Agent ('iPhone Safari', 'Android SM-S918B Chrome')."""
    if "iPhone" in ua:
        dev = "iPhone"
    elif "iPad" in ua:
        dev = "iPad"
    elif "Android" in ua:
        m = re.search(r"Android [\d.]+; ([^;)]+?)(?: Build/[^;)]*)?[;)]", ua)
        model = m.group(1).strip() if m else ""
        # newer Chrome reports the model as just "K"
        dev = f"Android {model}" if model and model != "K" else "Android"
    elif "Windows" in ua:
        dev = "Windows"
    elif "Mac OS" in ua:
        dev = "Mac"
    elif "Linux" in ua:
        dev = "Linux"
    else:
        dev = "unknown device"
    for key, name in (("SamsungBrowser", "Samsung Internet"), ("FxiOS", "Firefox"),
                      ("Firefox", "Firefox"), ("EdgA", "Edge"), ("Edg", "Edge"),
                      ("CriOS", "Chrome"), ("Chrome", "Chrome"), ("Safari", "Safari")):
        if key in ua:
            return f"{dev} {name}"
    return dev


async def _no_stale_static(request: web.Request, response: web.StreamResponse) -> None:
    """Phones must check for a newer controller.js/css on every load (a cheap 304 when
    unchanged); otherwise a phone keeps running an old script after the host updates."""
    if request.path.startswith("/static/"):
        response.headers["Cache-Control"] = "no-cache"


def _close_reason(code: int | None) -> str:
    """A WebSocket close code, in words, for the event log."""
    if code in (1000, 1005):
        return "closed normally"
    if code == 1001:
        return "the phone left or reloaded the page"
    if code in (1008, 1009, 1002, 1003, 1007):
        return "the phone sent something the host couldn't accept"
    if code == 1011:
        return "the host hit an internal error"
    return ("the connection dropped without a goodbye (phone locked or slept, lost Wi-Fi, "
            "or stopped answering keep-alive pings)")


def _is_local(request: web.Request) -> bool:
    return (request.remote or "").startswith(("127.", "::1"))


def _set_nodelay(request: web.Request) -> None:
    sock = request.transport.get_extra_info("socket") if request.transport else None
    if sock is not None:
        try:
            sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        except OSError:
            pass
