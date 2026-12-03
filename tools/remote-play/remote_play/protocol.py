"""Messages between controller pages, the host and YARG.

Controller <-> host: JSON over a WebSocket.
  page -> host  {"t":"hello","token":str,"name":str,"inst":"keys"|"drums","rid":str}
                {"t":"in","b":int,"p":0|1,"ts":float ms (page clock, device latency already removed)}
                {"t":"pong","h":float,"c":float ms}          answer to a host ping
                {"t":"inst","inst":"keys"|"drums"}           switch instrument (menus only)
  host -> page  {"t":"welcome","slot":int,"inst":str,"margin_ms":int}
                {"t":"margin","ms":int}                      engine margin changed
                {"t":"error","msg":str}
                {"t":"ping","h":float}                     host clock, seconds
                {"t":"state","mode":"menu"|"play","song":str|None,"paused":bool}

Host <-> YARG: JSON datagrams over localhost UDP (YARG listens on YARG_PORT, answers to
the sender).
  host -> YARG  {"t":"sync","h":float}
                {"t":"join","s":int,"name":str,"inst":str,"margin_ms":int}
                {"t":"leave","s":int}
                {"t":"margin","s":int,"ms":int}              applied by YARG between songs
                {"t":"in","s":int,"b":int,"p":0|1,"y":float|None}
                    y = when it was pressed, in YARG's input clock (InputState.currentTime)
  YARG -> host  {"t":"sync","h":float,"y":float}
                {"t":"state","mode":"menu"|"play","song":str|None,"paused":bool}

Engine margin: YargPlayer.RemoteEngineLag (fork hook). The remote player's engine runs
margin ms behind the song while presses keep their phone timestamps, so a press is judged
at its true time if it reaches YARG within the margin (late ones are judged on arrival).

Buttons (one numbering for both devices; the YARG device has every button):
  keys   0-4 = green red yellow blue orange lane, 5 = star power
  drums  0 = kick, 1 = red, 2 = yellow, 3 = blue, 4 = green pad
  menu   16 up, 17 down, 18 left, 19 right, 20 confirm, 21 back, 22 start (pause)
"""
from __future__ import annotations

import json
import re

INSTRUMENTS = ("keys", "drums")
PLAY_BUTTONS = {"keys": frozenset(range(6)), "drums": frozenset(range(5))}
MENU_BUTTONS = frozenset(range(16, 23))
NAME_MAX = 16
_NAME_OK = re.compile(r"[^\w .'!?-]", re.UNICODE)


class BadMessage(ValueError):
    pass


def decode(raw: str | bytes) -> dict:
    try:
        msg = json.loads(raw)
    except (ValueError, UnicodeDecodeError) as exc:
        raise BadMessage(f"not JSON: {exc}") from None
    if not isinstance(msg, dict) or not isinstance(msg.get("t"), str):
        raise BadMessage("message must be an object with a string 't'")
    return msg


def encode(msg: dict) -> str:
    return json.dumps(msg, separators=(",", ":"))


def clean_name(name) -> str:
    name = _NAME_OK.sub("", str(name or "")).strip()[:NAME_MAX]
    return name or "Player"


def check_instrument(inst) -> str:
    if inst not in INSTRUMENTS:
        raise BadMessage(f"instrument must be one of {INSTRUMENTS}")
    return inst


def check_input(msg: dict, inst: str) -> tuple[int, int, float]:
    """(button, pressed, page timestamp ms) of an "in" message, validated."""
    b, p, ts = msg.get("b"), msg.get("p"), msg.get("ts")
    if not isinstance(b, int) or isinstance(b, bool):
        raise BadMessage("button must be an integer")
    if b not in PLAY_BUTTONS[inst] and b not in MENU_BUTTONS:
        raise BadMessage(f"button {b} is not on the {inst} controller")
    if p not in (0, 1):
        raise BadMessage("p must be 0 or 1")
    if not isinstance(ts, (int, float)) or isinstance(ts, bool) or ts != ts:
        raise BadMessage("ts must be a number")
    return b, p, float(ts)
