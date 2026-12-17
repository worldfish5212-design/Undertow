"""Render only the rapid stow. Run with Python 3 and NumPy (reference 2.3.5)."""
import hashlib
import wave
from math import tau
from pathlib import Path

import numpy as np

from generate_codex63_v044_mech_audio import Assembly, RATE, window

ROOT = Path(__file__).resolve().parent
NAME = "k99b_mech_emergency_stow.wav"
CLOSE = (270 - 1) / 110
LENGTH = 3.20


def render():
    h = Assembly(LENGTH, 63052)
    # Pilot valve, bypass jet and two loaded dogs breaking free.
    h.contact(.004, 1.19, .32)
    h.snap(.006, .43, 1.21, .24)
    h.air(.009, .29, .208, 5210, .002)
    h.air(.037, .42, .149, 1890, .012)
    h.hit(.062, "bolt", .60, .87, .39, 1.22)
    h.hit(.101, "ring", .46, .83, .58)
    h.snap(.188, .27, 1.02, .21)

    # Two cylinders take load out of step. The rack runs under the hinge,
    # with turbulent flow and a narrow relief port under peak pressure.
    seat = (160 - 1) / 110
    h.hinge(.218, 1.55, .163, (325, 411, 289), .70, 1.27)
    h.travel(.248, seat, "hoist", .147, (287, 358, 265), 23, 1.19)
    h.air(.205, 1.56, .086, 3780, .17)
    ix, t = h.span(.22, 1.55)
    oil = (.033*h.noise(t, 1810, 137) + .026*h.noise(t, 3510, 1130)
           + .017*h.noise(t, 5240, 670))
    h.mix[ix] += window(t, 1.33, .21, .24)*oil*(1+.18*h.noise(t, 14, 9))
    for start, pitch in ((.47, .98), (.815, .82), (1.19, 1.11)):
        h.hit(start, "door", .19, pitch, .31, .65)
    for dt, gain, pitch in ((-.048, .32, 1.17), (0, .49, .94), (.052, .34, .84)):
        h.hit(seat+dt, "seat", gain, pitch, .49, .72)
    h.air(1.43, 1.79, .115, 2390)

    # Well guides take up slack before the spine leaves move at frame 65.
    h.travel(1.58, 2.38, "slide", .149, (291, 372, 247), 13, .93)
    h.hinge((270-65)/110, CLOSE, .121, (225, 328, 188), .68, 1.04)
    for start, gain, pitch in ((1.95, .43, 1.17), (2.15, .53, .96), (2.32, .61, .87)):
        h.contact(start, pitch, gain*.67)
        h.hit(start, "door", gain, pitch, .45, 1.12)
        h.hit(start+.019, "bolt", gain*.38, pitch, .25)

    # Hard gasket stop, bolt throw, then load transferred to the hull.
    h.contact(CLOSE, .84, 1.12)
    h.hit(CLOSE, "seat", 1.17, .92, .81, 1.21)
    h.snap(CLOSE+.011, .56, .89, .31)
    h.air(CLOSE+.015, 3.11, .136, 3840, .011)
    h.air(CLOSE+.051, 3.17, .078, 1260, .048)
    ix, t = h.span(CLOSE, LENGTH)
    for hz, gain, life in ((43, .26, .21), (71, .19, .23), (73.4, .13, .18), (114, .12, .16)):
        h.mix[ix] += gain*np.sin(tau*hz*t)*np.exp(-t/life)*window(t, LENGTH-CLOSE, .024, .32)

    # Stop the pump at closure, leaving the passive modes and vent alone.
    pump = Assembly(LENGTH, 5201)
    pump.load = h.load
    pump.supply(CLOSE)
    _, t = h.span(0, LENGTH)
    h.mix += .74*pump.mix*window(t, CLOSE+.09, .013, .19)
    h.mix *= .78
    x = h.finish(.002, .43).astype(float)

    # Remove the exact integer DC residual without shifting either fade.
    w = window(t, LENGTH, .03, .28)
    y = x - w*(x.sum()/w.sum())
    pcm = np.rint(y).astype(np.int32)
    residual = int(pcm.sum())
    if residual:
        # Adjust the samples nearest the rounding boundary by one LSB each.
        order = np.argsort((y-pcm)*np.sign(residual), kind="stable")
        pcm[order[:abs(residual)]] -= np.sign(residual)
    assert abs(pcm).max() < 32767
    return pcm.astype("<i2")


def verify(path):
    with wave.open(str(path), "rb") as src:
        assert src.getparams()[:3] == (1, 2, 48000) and src.getcomptype() == "NONE"
        pcm = np.frombuffer(src.readframes(src.getnframes()), "<i2")
        assert len(pcm) == src.getnframes()
    duration = len(pcm)/RATE
    assert 3.10 <= duration <= 3.35 and pcm.sum() == pcm[0] == pcm[-1] == 0
    x = pcm/32768.
    peak = 20*np.log10(abs(x).max())
    stamp = abs(x).argmax()/RATE

    def rms(a, b):
        return 10*np.log10(np.mean(x[round(a*RATE):round(b*RATE)]**2))

    levels = [rms(a, b) for a, b in ((0, duration), (0, .28), (.3, 1.37), (2.30, 2.55),
                                     (2.56, 2.76), (2.86, 3.05), (duration-.1, duration))]
    print(f"Peak {peak:.2f} dBFS at {stamp:.6f}s. RMS full, release, run, slam, early/late tail, last 100 ms",
          np.round(levels, 2))
    full, release, run, slam, early, late, end = levels
    assert -3 <= peak <= -.5 and 2.44 <= stamp <= 2.46
    assert -21 <= full <= -13 and release > -22 and run > -23 and slam > run+2
    assert slam > early > -35 and early > late+6 and late > end and end < -48
    assert abs(x[-RATE//10:]).max() < 10**(-48/20)
    for a in np.arange(.3, 1.31, .1):
        assert rms(a, a+.1) > -27
    for a in (1.95, 2.15, 2.32, CLOSE):
        assert rms(a, a+.04) > rms(a-.05, a)+2

    def band_fraction(a, b, lo, hi):
        samples = x[round(a*RATE):round(b*RATE)]
        power = abs(np.fft.rfft(samples*np.hanning(len(samples))))**2
        hz = np.fft.rfftfreq(len(samples), 1/RATE)
        return power[(hz >= lo) & (hz < hi)].sum()/power.sum()

    # Guard against losing the pressure jet or burying the rack in bass.
    assert band_fraction(0, .28, 1500, 6000) > .08
    assert .4 < band_fraction(.3, 1.37, 60, 350) < .8
    assert band_fraction(.3, 1.37, 400, 2200) > .10
    assert band_fraction(.3, 1.37, 1500, 6000) > .04
    assert band_fraction(2.6, 3.1, 40, 130) > .35


if __name__ == "__main__":
    master = ROOT / NAME
    with wave.open(str(master), "wb") as dst:
        dst.setparams((1, 2, RATE, 0, "NONE", "not compressed"))
        dst.writeframes(render().tobytes())
    verify(master)
    stage = ROOT.parents[2] / "dist" / "Undertow" / "audio" / "k99b" / NAME
    stage.parent.mkdir(parents=True, exist_ok=True)
    stage.write_bytes(master.read_bytes())
    assert stage.read_bytes() == master.read_bytes()
    print(NAME, hashlib.sha256(master.read_bytes()).hexdigest())
