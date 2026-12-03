"""Clock alignment between two machines' monotonic clocks (NTP-style).

A ping is sent at local time t0, the far side answers with its own clock
reading r, and the answer arrives at local time t1. If the two legs of the
trip took equally long, r happened at local (t0 + t1) / 2, so

    offset = (t0 + t1) / 2 - r        and        local = remote + offset

Wi-Fi delay is asymmetric and spiky, but the error of one sample is at most
half its round trip, so the sample with the SMALLEST round trip in a recent
window is the most trustworthy one -- that is the estimate used.

All times are seconds (floats).
"""
from __future__ import annotations

from dataclasses import dataclass


@dataclass(frozen=True)
class Sample:
    rtt: float
    offset: float


def quantile(values: list[float], q: float) -> float:
    """Nearest-rank quantile (q in [0, 1]) of a non-empty list."""
    if not values:
        raise ValueError("quantile of an empty list")
    s = sorted(values)
    k = min(len(s) - 1, max(0, int(round(q * (len(s) - 1)))))
    return s[k]


class ClockSync:
    """Offset from a remote clock to the local one, from ping exchanges."""

    def __init__(self, window: int = 32):
        self.window = window
        self.samples: list[Sample] = []

    def add(self, t0: float, remote: float, t1: float) -> None:
        rtt = t1 - t0
        if rtt < 0:
            return
        self.samples.append(Sample(rtt, (t0 + t1) / 2.0 - remote))
        del self.samples[:-self.window]

    @property
    def ready(self) -> bool:
        return bool(self.samples)

    def offset(self) -> float:
        if not self.samples:
            raise RuntimeError("no clock samples yet")
        return min(self.samples, key=lambda s: s.rtt).offset

    def to_local(self, remote_t: float) -> float:
        return remote_t + self.offset()

    def to_remote(self, local_t: float) -> float:
        return local_t - self.offset()

    def rtt(self, q: float) -> float | None:
        return quantile([s.rtt for s in self.samples], q) if self.samples else None


class DelayTracker:
    """Recent one-way input delays (arrival - press, seconds) and the engine
    margin they call for."""

    def __init__(self, window: int = 200):
        self.window = window
        self.delays: list[float] = []

    def add(self, delay: float) -> None:
        self.delays.append(delay)
        del self.delays[:-self.window]

    def quantile(self, q: float) -> float | None:
        return quantile(self.delays, q) if self.delays else None


def engine_margin_ms(p99_delay_s: float | None, rtt_p50_s: float | None = None,
                     frame_s: float = 0.017, lo: int = 20, hi: int = 150) -> int:
    """How far behind real time a remote player's engine should run (the
    profile's InputCalibrationMilliseconds): the 99th-percentile input delay
    plus one game frame (Unity applies queued events at the next update),
    clamped. Before any input has been measured, half the ping round trip
    stands in for the one-way delay."""
    base = p99_delay_s if p99_delay_s is not None else (rtt_p50_s / 2.0 if rtt_p50_s else 0.040)
    return int(min(hi, max(lo, round((max(base, 0.0) + frame_s) * 1000))))
