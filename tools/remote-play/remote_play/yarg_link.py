"""Localhost UDP link to YARG's RemotePlay module.

Keeps a ClockSync from YARG's input clock (InputState.currentTime) to the
host clock, so a press already converted to host time can be handed to YARG
in its own clock domain. Messages are small JSON datagrams (see protocol.py).
"""
from __future__ import annotations

import asyncio
import logging
import time
from typing import Callable

from .clock import ClockSync
from .protocol import BadMessage, decode, encode

log = logging.getLogger("remote_play.yarg")

YARG_PORT = 36110
SYNC_EVERY_S = 0.5


class YargLink(asyncio.DatagramProtocol):
    def __init__(self, on_message: Callable[[dict], None] = lambda m: None,
                 on_connect: Callable[[], None] = lambda: None,
                 clock: Callable[[], float] = time.perf_counter):
        self.now = clock
        self.on_message = on_message
        self.on_connect = on_connect
        self.sync = ClockSync(window=16)
        self.transport: asyncio.DatagramTransport | None = None
        self.last_heard: float | None = None
        self._task: asyncio.Task | None = None

    # --- lifecycle -------------------------------------------------------
    @classmethod
    async def open(cls, host: str = "127.0.0.1", port: int = YARG_PORT, **kw) -> "YargLink":
        loop = asyncio.get_running_loop()
        link = cls(**kw)
        await loop.create_datagram_endpoint(lambda: link, remote_addr=(host, port))
        link._task = asyncio.create_task(link._sync_loop())
        return link

    def close(self) -> None:
        if self._task:
            self._task.cancel()
        if self.transport:
            self.transport.close()

    def connection_made(self, transport) -> None:
        self.transport = transport

    def error_received(self, exc) -> None:
        # Windows reports "port unreachable" from an earlier send when YARG is not running
        log.debug("UDP error (YARG not listening?): %s", exc)

    # --- state -------------------------------------------------------------
    @property
    def connected(self) -> bool:
        return self.last_heard is not None and self.now() - self.last_heard < 3.0

    def send(self, msg: dict) -> None:
        if self.transport:
            self.transport.sendto(encode(msg).encode())

    def to_yarg_time(self, host_t: float) -> float | None:
        return self.sync.to_remote(host_t) if self.sync.ready else None

    # --- receive -----------------------------------------------------------
    def datagram_received(self, data: bytes, addr) -> None:
        t1 = self.now()
        try:
            msg = decode(data)
        except BadMessage as exc:
            log.warning("bad datagram from YARG: %s", exc)
            return
        was_connected = self.connected
        self.last_heard = t1
        if not was_connected:
            self.on_connect()       # YARG (re)started: it must hear about players again
        if msg["t"] == "sync" and isinstance(msg.get("h"), (int, float)) \
                and isinstance(msg.get("y"), (int, float)):
            self.sync.add(float(msg["h"]), float(msg["y"]), t1)
            return
        self.on_message(msg)

    async def _sync_loop(self) -> None:
        while True:
            self.send({"t": "sync", "h": self.now()})
            await asyncio.sleep(SYNC_EVERY_S)
