"""End to end through the real host: a simulated phone (its own clock, injected Wi-Fi
delay) and a fake YARG (its own clock, answering syncs over UDP like
RemotePlayController does). Checks that a press reaches YARG stamped with the moment it
happened in YARG's clock, whatever the delay on the way."""
import asyncio
import json
import statistics
import time

import aiohttp
import pytest
from aiohttp.test_utils import TestServer

from remote_play.server import Host
from remote_play.session import Session
from remote_play.yarg_link import YargLink

PHONE_OFFSET_MS = 987_654.0      # phone clock = host clock * 1000 + this
YARG_OFFSET_S = 4_321.0          # YARG clock  = host clock + this


class FakeYarg(asyncio.DatagramProtocol):
    def __init__(self):
        self.got: list[dict] = []
        self.transport = None

    def connection_made(self, transport):
        self.transport = transport

    def datagram_received(self, data, addr):
        msg = json.loads(data)
        if msg["t"] == "sync":
            reply = {"t": "sync", "h": msg["h"], "y": time.perf_counter() + YARG_OFFSET_S}
            self.transport.sendto(json.dumps(reply).encode(), addr)
        else:
            self.got.append(msg)


async def _run(delays_ms: list[float]):
    loop = asyncio.get_running_loop()
    yarg = FakeYarg()
    ytrans, _ = await loop.create_datagram_endpoint(lambda: yarg, local_addr=("127.0.0.1", 0))
    yport = ytrans.get_extra_info("sockname")[1]

    host = Host(Session(token="TEST22"), port=0)
    host.link = await YargLink.open(port=yport, on_message=host.on_yarg_message)
    server = TestServer(host.app())
    await server.start_server()
    presses = []
    try:
        async with aiohttp.ClientSession() as http:
            ws = await http.ws_connect(server.make_url("/ws"))

            async def answer_pings():
                async for m in ws:
                    msg = json.loads(m.data)
                    if msg["t"] == "ping":
                        await ws.send_str(json.dumps(
                            {"t": "pong", "h": msg["h"], "c": time.perf_counter() * 1000 + PHONE_OFFSET_MS}))
            await ws.send_str(json.dumps({"t": "hello", "token": "test22", "name": "Bot",
                                          "inst": "drums", "rid": "rid-12345678"}))
            reader = asyncio.create_task(answer_pings())
            await asyncio.sleep(1.2)                  # fast pings + YARG syncs settle

            for i, d in enumerate(delays_ms):
                pressed = time.perf_counter()
                presses.append(pressed)
                await asyncio.sleep(d / 1000)         # the press spends d ms on Wi-Fi
                ts = pressed * 1000 + PHONE_OFFSET_MS
                await ws.send_str(json.dumps({"t": "in", "b": 1 + i % 4, "p": 1, "ts": ts}))
                await ws.send_str(json.dumps({"t": "in", "b": 1 + i % 4, "p": 0, "ts": ts + 30}))
                await asyncio.sleep(0.02)
            await asyncio.sleep(0.2)
            reader.cancel()
            player = host.session.players[1]
            summary = player.summary()
            await ws.close()
        await asyncio.sleep(0.2)
    finally:
        host.link.close()
        await server.close()
        ytrans.close()
    return yarg.got, presses, summary


@pytest.mark.parametrize("delays_ms", [[0] * 10, [5, 40, 12, 80, 25, 60, 3, 33, 90, 15]])
def test_press_reaches_yarg_at_true_time(delays_ms):
    got, presses, summary = asyncio.run(_run(delays_ms))
    kinds = [m["t"] for m in got]
    assert kinds[0] == "join" and got[0]["inst"] == "drums" and got[0]["s"] == 1
    assert kinds[-1] == "leave"

    downs = [m for m in got if m["t"] == "in" and m["p"] == 1]
    assert len(downs) == len(presses)
    errors_ms = [(m["y"] - (p + YARG_OFFSET_S)) * 1000 for m, p in zip(downs, presses)]
    # loopback clock sync is sub-millisecond; injected delay must not leak into the stamp
    assert max(abs(e) for e in errors_ms) < 3.0, errors_ms
    assert abs(statistics.median(errors_ms)) < 1.5

    # the host measured the delay it was given
    assert summary["delay_ms"]["p99"] >= max(delays_ms) - 2
    assert summary["inputs"] == 2 * len(presses)


def test_bad_token_is_refused():
    async def go():
        host = Host(Session(token="GOOD22"), port=0)
        server = TestServer(host.app())
        await server.start_server()
        try:
            async with aiohttp.ClientSession() as http:
                ws = await http.ws_connect(server.make_url("/ws"))
                await ws.send_str(json.dumps({"t": "hello", "token": "BAD", "name": "x",
                                              "inst": "keys", "rid": "rid-12345678"}))
                msg = json.loads((await ws.receive()).data)
                closed = (await ws.receive()).type
                return msg, closed, dict(host.session.players)
        finally:
            await server.close()

    msg, closed, players = asyncio.run(go())
    assert msg["t"] == "error" and "link" in msg["msg"]
    assert closed in (aiohttp.WSMsgType.CLOSE, aiohttp.WSMsgType.CLOSED)
    assert players == {}


def test_status_and_pages_served():
    async def go():
        host = Host(Session(token="ABC234"), port=0)
        server = TestServer(host.app(), host="127.0.0.1")
        await server.start_server()
        try:
            async with aiohttp.ClientSession() as http:
                idx = await http.get(server.make_url("/?s=ABC234"))
                js = await http.get(server.make_url("/static/controller.js"))
                st = await (await http.get(server.make_url("/api/status"))).json()
                qr = await http.get(server.make_url("/qr.svg"))
                return idx.status, js.status, st, qr.status, await qr.text()
        finally:
            await server.close()

    idx, js, st, qr, svg = asyncio.run(go())
    assert (idx, js, qr) == (200, 200, 200)
    assert st["token"] == "ABC234" and st["urls"][0].endswith("/?s=ABC234")
    assert st["yarg"]["connected"] is False
    assert svg.lstrip().startswith("<svg")


def test_newer_tab_takes_the_slot_and_the_old_one_is_told():
    """Each QR scan opens a new tab with the same rejoin id. The newest wins, the old one is
    told to stand down, and the player stays connected (no leave sent to YARG)."""
    async def go():
        host = Host(Session(token="GOOD22"), port=0)
        sent = []
        host._to_yarg = sent.append
        server = TestServer(host.app(), host="127.0.0.1")
        await server.start_server()
        hello = json.dumps({"t": "hello", "token": "GOOD22", "name": "p", "inst": "keys",
                            "rid": "rid-12345678"})
        try:
            async with aiohttp.ClientSession() as http:
                old = await http.ws_connect(server.make_url("/ws"))
                await old.send_str(hello)
                assert json.loads((await old.receive()).data)["t"] == "welcome"
                new = await http.ws_connect(server.make_url("/ws"))
                await new.send_str(hello)
                got_old = []
                while True:
                    m = await old.receive()
                    if m.type != aiohttp.WSMsgType.TEXT:
                        break
                    got_old.append(json.loads(m.data)["t"])
                await asyncio.sleep(0.1)
                return got_old, host.session.players[1].connected, [m["t"] for m in sent]
        finally:
            await server.close()

    got_old, connected, to_yarg = asyncio.run(go())
    assert "replaced" in got_old, got_old
    assert connected is True
    assert "leave" not in to_yarg, to_yarg


def test_events_record_refusals_and_phone_reports():
    async def go():
        host = Host(Session(token="GOOD22"), port=0)
        server = TestServer(host.app(), host="127.0.0.1")
        await server.start_server()
        iphone = {"User-Agent": "Mozilla/5.0 (iPhone; CPU iPhone OS 17_5 like Mac OS X) "
                                "AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.5 "
                                "Mobile/15E148 Safari/604.1",
                  "Cookie": "rp_rid=3fa2b1c4d5e6f70812345678"}
        try:
            async with aiohttp.ClientSession(headers=iphone) as http:
                await http.get(server.make_url("/?s=GOOD22"))
                ws = await http.ws_connect(server.make_url("/ws?tab=7c"))
                await ws.send_str(json.dumps({"t": "hello", "token": "BAD", "name": "x",
                                              "inst": "keys", "rid": "rid-12345678"}))
                await ws.receive()
                await ws.receive()
                await http.post(server.make_url("/api/clientlog?tab=7c"),
                                data=json.dumps({"msg": "join failed: code 1006"}))
            async with aiohttp.ClientSession() as http:       # a phone seen for the first time
                await http.get(server.make_url("/?s=GOOD22"))
                await asyncio.sleep(0.05)
                return (await (await http.get(server.make_url("/api/status"))).json())["events"]
        finally:
            await server.close()

    msgs = [e["msg"] for e in asyncio.run(go())]
    me = "phone 3fa2 (iPhone Safari, 127.0.0.1)"
    assert f"{me}: page opened" in msgs, msgs
    assert f"{me} tab 7c: connection opened" in msgs, msgs
    assert any(m.startswith(f"{me} tab 7c: refused - wrong or expired") for m in msgs), msgs
    assert any(m.startswith(f"{me} tab 7c: phone (not joined) disconnected") for m in msgs), msgs
    assert f"{me} tab 7c: phone reports: join failed: code 1006" in msgs, msgs
    assert any(m.startswith("new phone (") and m.endswith("page opened") for m in msgs), msgs


def test_device_names_from_user_agents():
    from remote_play.server import _device
    assert _device("Mozilla/5.0 (Linux; Android 14; SM-S918B Build/UP1A.231005.007; wv) "
                   "AppleWebKit/537.36 Chrome/131.0 Mobile Safari/537.36") == "Android SM-S918B Chrome"
    assert _device("Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) "
                   "Chrome/131.0.0.0 Mobile Safari/537.36") == "Android Chrome"
    assert _device("Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 "
                   "SamsungBrowser/26.0 Chrome/122.0 Mobile Safari/537.36") == "Android Pixel 8 Samsung Internet"
    assert _device("Mozilla/5.0 (iPhone; CPU iPhone OS 17_5 like Mac OS X) AppleWebKit/605.1.15 "
                   "(KHTML, like Gecko) CriOS/131.0 Mobile/15E148 Safari/604.1") == "iPhone Chrome"
    assert _device("") == "unknown device"


def test_qr_png_and_shutdown_for_the_in_game_dialog():
    async def go():
        host = Host(Session(token="ABC234"), port=0)
        server = TestServer(host.app(), host="127.0.0.1")
        await server.start_server()
        try:
            async with aiohttp.ClientSession() as http:
                png = await http.get(server.make_url("/qr.png"))
                body = await png.read()
                was_stopped = host.stopped.is_set()
                bye = await http.post(server.make_url("/api/shutdown"))
                return png.status, png.content_type, body[:8], was_stopped, bye.status, host.stopped.is_set()
        finally:
            await server.close()

    status, ctype, magic, before, bye, after = asyncio.run(go())
    assert (status, ctype) == (200, "image/png")
    assert magic == b"\x89PNG\r\n\x1a\n"
    assert (before, bye, after) == (False, 200, True)
