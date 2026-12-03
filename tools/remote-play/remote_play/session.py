"""Who is connected: a session token and a fixed number of player slots.

A slot number is also the remote device's serial inside YARG (remote-1 ...),
so a player who reconnects with the same rejoin id gets the same slot back and
YARG keeps their profile and bindings.
"""
from __future__ import annotations

import secrets
import string
from dataclasses import dataclass, field

from .clock import ClockSync, DelayTracker

TOKEN_ALPHABET = string.ascii_uppercase.replace("O", "").replace("I", "") + "23456789"


def new_token(n: int = 6) -> str:
    return "".join(secrets.choice(TOKEN_ALPHABET) for _ in range(n))


@dataclass
class Player:
    slot: int
    rid: str
    name: str
    inst: str
    connected: bool = True
    margin_ms: int = 60
    inputs: int = 0
    late: int = 0
    clock: ClockSync = field(default_factory=ClockSync)
    delay: DelayTracker = field(default_factory=DelayTracker)

    def summary(self) -> dict:
        rtt50, rtt99 = self.clock.rtt(0.5), self.clock.rtt(0.99)
        d50, d99 = self.delay.quantile(0.5), self.delay.quantile(0.99)
        ms = (lambda v: None if v is None else round(v * 1000, 1))
        return {"slot": self.slot, "name": self.name, "inst": self.inst,
                "connected": self.connected, "margin_ms": self.margin_ms,
                "inputs": self.inputs, "late": self.late,
                "rtt_ms": {"p50": ms(rtt50), "p99": ms(rtt99)},
                "delay_ms": {"p50": ms(d50), "p99": ms(d99)}}


class SessionFull(Exception):
    pass


class Session:
    def __init__(self, max_players: int = 4, token: str | None = None):
        self.max_players = max_players
        self.token = token or new_token()
        self.players: dict[int, Player] = {}

    def check_token(self, token) -> bool:
        return isinstance(token, str) and secrets.compare_digest(token.upper(), self.token)

    def join(self, rid: str, name: str, inst: str) -> tuple[Player, bool]:
        """(player, rejoined). Same rid -> same slot (name/instrument updated)."""
        for p in self.players.values():
            if p.rid == rid:
                p.name, p.inst, p.connected = name, inst, True
                return p, True
        free = [s for s in range(1, self.max_players + 1) if s not in self.players]
        if not free:
            # reuse the slot of someone who left, oldest first
            gone = [p for p in self.players.values() if not p.connected]
            if not gone:
                raise SessionFull(f"all {self.max_players} slots are taken")
            del self.players[gone[0].slot]
            free = [gone[0].slot]
        p = Player(free[0], rid, name, inst)
        self.players[p.slot] = p
        return p, False

    def leave(self, slot: int) -> None:
        if slot in self.players:
            self.players[slot].connected = False

    def kick(self, slot: int) -> None:
        self.players.pop(slot, None)
