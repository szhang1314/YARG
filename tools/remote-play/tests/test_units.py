import random

import pytest

from remote_play.clock import ClockSync, DelayTracker, engine_margin_ms, quantile
from remote_play.protocol import BadMessage, check_input, clean_name, decode
from remote_play.session import Session, SessionFull


# ---------------------------------------------------------------- clock
def test_clock_exact_with_symmetric_trip():
    c = ClockSync()
    # remote clock = local + 1000; 10 ms each way
    c.add(t0=5.000, remote=1005.010, t1=5.020)
    assert c.offset() == pytest.approx(-1000.0)
    assert c.to_local(1005.010) == pytest.approx(5.010)
    assert c.to_remote(5.010) == pytest.approx(1005.010)


def test_clock_picks_min_rtt_sample_under_wifi_jitter():
    rng = random.Random(1)
    true_offset = -1234.5
    c = ClockSync(window=32)
    t = 0.0
    for _ in range(32):
        up, down = 0.003 + rng.expovariate(1 / 0.02), 0.003 + rng.expovariate(1 / 0.02)
        remote = (t + up) - true_offset
        c.add(t, remote, t + up + down)
        t += 1.0
    # error of the chosen sample <= half its rtt; best of 32 jittery trips is small
    assert abs(c.offset() - true_offset) < 0.005
    assert c.rtt(0.5) > c.rtt(0.0)


def test_clock_ignores_negative_rtt_and_needs_samples():
    c = ClockSync()
    c.add(2.0, 0.0, 1.0)
    assert not c.ready
    with pytest.raises(RuntimeError):
        c.offset()


def test_quantile_and_delay_tracker():
    assert quantile([3, 1, 2], 0.5) == 2
    d = DelayTracker(window=3)
    for x in (0.01, 0.02, 0.03, 0.04):
        d.add(x)
    assert d.delays == [0.02, 0.03, 0.04]
    assert d.quantile(1.0) == 0.04


def test_engine_margin():
    assert engine_margin_ms(0.030, frame_s=0.017) == 47
    assert engine_margin_ms(None, rtt_p50_s=0.050, frame_s=0.017) == 42   # half rtt + frame
    assert engine_margin_ms(None) == 57                                    # 40 ms default
    assert engine_margin_ms(0.0) == 20                                     # floor
    assert engine_margin_ms(1.0) == 150                                    # ceiling


# ---------------------------------------------------------------- protocol
def test_decode_rejects_garbage():
    for raw in ("not json", "[1,2]", '{"x":1}', '{"t":5}'):
        with pytest.raises(BadMessage):
            decode(raw)
    assert decode('{"t":"in"}') == {"t": "in"}


def test_check_input():
    assert check_input({"b": 5, "p": 1, "ts": 12.5}, "keys") == (5, 1, 12.5)
    assert check_input({"b": 20, "p": 0, "ts": 1}, "drums") == (20, 0, 1.0)     # menu ok
    for bad in ({"b": 5, "p": 1, "ts": 1},          # no star power button on drums
                {"b": True, "p": 1, "ts": 1},
                {"b": 1, "p": 2, "ts": 1},
                {"b": 1, "p": 1, "ts": "x"},
                {"b": 1, "p": 1, "ts": float("nan")}):
        with pytest.raises(BadMessage):
            check_input(bad, "drums")


def test_clean_name():
    assert clean_name("<b>Sam</b>") == "bSamb"          # no markup survives (dashboard uses innerHTML)
    assert clean_name("  Zoë-2 ") == "Zoë-2"
    assert clean_name("") == "Player"
    assert len(clean_name("x" * 40)) == 16


# ---------------------------------------------------------------- session
def test_session_rejoin_keeps_slot_and_full_session():
    s = Session(max_players=2, token="ABC234")
    assert s.check_token("abc234") and not s.check_token("nope") and not s.check_token(None)
    a, re_a = s.join("rid-aaaa", "A", "keys")
    b, _ = s.join("rid-bbbb", "B", "drums")
    assert (a.slot, b.slot, re_a) == (1, 2, False)
    with pytest.raises(SessionFull):
        s.join("rid-cccc", "C", "keys")
    s.leave(1)
    again, rejoined = s.join("rid-aaaa", "A2", "drums")
    assert (again.slot, rejoined, again.inst, again.connected) == (1, True, "drums", True)
    s.leave(2)
    c, _ = s.join("rid-cccc", "C", "keys")        # takes the slot B left
    assert c.slot == 2


def test_yarg_restart_reannounces_connected_players():
    from remote_play.server import Host

    class FakeLink:
        def __init__(self):
            self.sent = []

        def send(self, msg):
            self.sent.append(msg)

    s = Session(token="ABC234")
    a, _ = s.join("rid-aaaa", "A", "keys")
    b, _ = s.join("rid-bbbb", "B", "drums")
    s.leave(b.slot)
    host = Host(s, port=0)
    host.link = FakeLink()
    host.on_yarg_connect()
    assert host.link.sent == [{"t": "join", "s": a.slot, "name": "A", "inst": "keys",
                               "margin_ms": a.margin_ms}]
