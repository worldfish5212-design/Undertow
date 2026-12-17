"""Undertow / K-99B impact masters. Run with Python 3, standard library only."""
from array import array
from hashlib import sha256
from math import exp, log10, sin, sqrt, tanh, tau
from pathlib import Path
from random import Random
import sys
import wave

RATE = 44100
PEAK = round(32768 * 10 ** (-1 / 20))
ROOT = Path(__file__).resolve().parent


class Take:
    def __init__(self, seconds, seed):
        self.x = [0.] * round(seconds * RATE)
        self.rand = Random(seed).uniform

    def layer(self, start, length, gain, attack, decay):
        offset = round(start * RATE)
        count = min(round(length * RATE), len(self.x) - offset)
        release = min(.055 * RATE, count * .23)
        for i in range(count):
            u = i / count
            env = min(1., i / (RATE * attack), (count - 1 - i) / release)
            yield offset + i, u, gain * env * exp(-decay * u)

    def bend(self, start, length, hz, end, gain, attack=.001, decay=4.,
             curve=1., flutter=0., harmonic=0.):
        phase = 0.
        for i, u, a in self.layer(start, length, gain, attack, decay):
            t = u * length
            wobble = flutter * (sin(39*t) + .38*sin(113*t))
            phase += tau / RATE * (end + (hz-end)*(1-u)**curve + wobble)
            self.x[i] += a * (sin(phase) + harmonic*sin(2*phase))

    def rush(self, start, length, gain, low, high, attack=.002, decay=4.):
        slow, fast = (1-exp(-tau*f/RATE) for f in (low, high))
        lo = hi = 0.
        for i, _, a in self.layer(start, length, gain, attack, decay):
            n = self.rand(-1, 1)
            lo += slow * (n-lo)
            hi += fast * (n-hi)
            self.x[i] += a * (hi-lo)

    def plate(self, start, length, hz, gain, sag, attack):
        # Inharmonic modes of a flexing panel. Higher modes die out first.
        for ratio in (1., 1.46, 2.79, 4.13, 6.37):
            f = hz * ratio
            self.bend(start, length, f, f*sag, gain/ratio, attack,
                      2.8 + .7*ratio, 2., .012*f)

    def debris(self, start, end, count, pitch):
        for _ in range(count):
            u = self.rand(0, 1)
            t = start + (end-start)*u
            g = self.rand(.18, .61)*(1-.86*u)
            f = pitch*self.rand(.56, 1.9)
            gap = self.rand(.017, .079)
            for bounce in range(3):
                self.rush(t, .027, g, 800, 10900, .00012)
                self.bend(t, .115, f*1.04, f, .23*g, .00022)
                self.bend(t, .063, f*2.71, f*2.68, .12*g, .00014)
                t += gap
                gap *= .58
                g *= .54

    def master(self, name, reflections):
        # Short enclosed returns for hulls, darker distant returns outdoors.
        for delay, gain, cutoff in reflections:
            n = round(delay * RATE)
            alpha = 1-exp(-tau*cutoff/RATE)
            reflected = 0.
            for i in range(n, len(self.x)):
                reflected += alpha * (self.x[i-n] - reflected)
                self.x[i] += gain * reflected
        last = len(self.x)-1
        y = [tanh(.68*v)*min(1., i/6, (last-i)/4000)
             for i, v in enumerate(self.x)]
        scale = PEAK / max(map(abs, y))
        pcm = array('h', (round(v*scale) for v in y))
        if sys.byteorder != 'little':
            pcm.byteswap()
        path = ROOT / (name + '.wav')
        with wave.open(str(path), 'wb') as out:
            out.setparams((1, 2, RATE, 0, 'NONE', 'NONE'))
            out.writeframes(pcm.tobytes())
        with wave.open(str(path), 'rb') as src:
            assert src.getparams()[:5] == (1, 2, RATE, len(y), 'NONE')
            data = array('h', src.readframes(len(y)))
        if sys.byteorder != 'little':
            data.byteswap()
        peak = max(map(abs, data))
        clips = sum(v <= -32768 or v >= 32767 for v in data)
        assert len(data) == len(y) and peak == PEAK and clips == 0
        assert data[0] == data[-1] == 0
        rms = sqrt(sum(v*v for v in data)/len(data))
        print(f'{path.name} {len(data)} frames {len(data)/RATE:.3f}s '
              f'peak {20*log10(peak/32768):.3f} RMS {20*log10(rms/32768):.2f} '
              f'dBFS clips {clips} {sha256(path.read_bytes()).hexdigest()}')


def penetrate():
    s = Take(2.6, 826301)
    s.rush(0, .039, 2.9, 530, 16100, .00013)
    s.bend(.0004, .021, 7600, 930, .56, .00016, 3, 2)
    s.rush(.006, .102, 3.7, 190, 4600, .0004, 5)
    s.bend(0, .045, 140, 32, 1.54, .0009, .37, 1.6, harmonic=.24)
    # Crossfade the pressure edge into sustained sub and turbulent blowout.
    s.bend(.034, .54, 34, 27, 1.16, .011, 2.8, harmonic=.23)
    s.rush(.012, .79, 5.8, 35, 670, .006)
    s.rush(.030, .67, 1.16, 1740, 13200, .032, 2.6)
    s.rush(.050, .72, 2.1, 280, 3200, .12, 2.2)
    for t, g in ((.032, 1), (.091, .89), (.179, .75), (.304, .57), (.463, .36)):
        s.rush(t, .071, 1.86*g, 620, 9800, .00027)
        s.bend(t, .102, 490, 78, .61*g, .0006, 3, 3)
        s.plate(t, .43, s.rand(348, 570), .22*g, .59, .004)
        for _ in range(9):
            z = t+s.rand(.002, .083)
            s.bend(z, .13, s.rand(1180, 3580), s.rand(420, 1120),
                   .072*g, .006, 3, 1.6, 94)
    for t, f, g in ((.22, 97, .48), (.48, 143, .26), (.93, 83, .21)):
        s.plate(t, 2.6-t, f, g, .65, .104)
        s.rush(t, 2.6-t, 7*g, 26, 345, .057, 3.3)
    for f in (219, 221.3, 613, 1057):
        s.bend(.241, 2.32, f*1.015, f, .081*(219/f)**.6, .012, 3.4)
    s.debris(.24, 2.14, 39, 735)
    s.master('railgun_ap_penetrate', ((.023,.23,3900), (.073,.19,2160),
                                     (.131,.16,1280), (.239,.13,720), (.417,.09,410)))


def shred():
    s = Take(2.2, 826302)
    s.rush(0, .06, 2.54, 670, 14600, .00014, 5)
    s.rush(.004, .21, 3.46, 89, 2300, .0007, 5)
    s.bend(.001, .23, 180, 53, 1.14, .001, 4, 4, harmonic=.21)
    # Five uneven volleys, with independent entry, skin flex and exit ping.
    for onset, count, spacing in ((.02, 5, .018), (.139, 4, .023),
                                  (.257, 6, .019), (.412, 5, .021), (.548, 4, .018)):
        for k in range(count):
            t = onset + (k+s.rand(0, .65))*spacing
            g = s.rand(.57, 1.13)
            f = s.rand(249, 672)
            s.rush(t, .016, 2.31*g, 1250, 15300, .00009, 5)
            s.bend(t, .013, s.rand(3400, 7300), 830, .42*g, .0001, 4, 3)
            s.bend(t+.001, .062, f, .38*f, .74*g, .00045, 4, 3)
            s.rush(t+.002, .064, 1.93*g, 290, 4180, .0003)
            z = t + s.rand(.004, .012)
            s.rush(z, .043, .87*g, 2300, 10800, .00019)
            s.plate(z, .18, f*2.41, .22*g, .94, .00035)
    s.rush(.039, .79, .66, 1080, 8900, .14, 1.6)
    s.rush(.35, 1.85, 1.57, 81, 1480, .26, 2.9)
    s.rush(.43, 1.74, .46, 1600, 7800, .24, 3.4)
    s.plate(.358, 1.54, 194, .28, .62, .14)
    s.plate(.637, 1.53, 378, .19, .86, .009)
    s.plate(.87, 1.31, 113, .16, .72, .094)
    s.debris(.35, 1.92, 47, 1140)
    s.master('railgun_flak_shred', ((.0067,.21,6100), (.016,.18,4200),
                                    (.037,.15,2400), (.084,.11,1190)))


def airburst():
    s = Take(2.4, 826303)
    s.rush(0, .046, 3.12, 410, 16500, .00012, 5)
    s.bend(.0006, .026, 8100, 1270, .53, .00015, 3, 2)
    s.rush(.008, .034, 2.17, 1600, 12900, .00013)
    s.plate(.009, .144, 972, .29, .69, .00025)
    s.rush(.012, .23, 4.1, 135, 3700, .0008, 5)
    s.bend(.008, .49, 125, 31, 1.37, .002, 3, 6, harmonic=.24)
    s.rush(.026, .65, 6.1, 38, 830, .004)
    s.rush(.03, .42, 1.24, 2100, 14800, .031, 3)
    s.rush(.054, .42, 2.37, 390, 3600, .091, 2.6)
    for _ in range(49):
        t = .031 + .321*s.rand(0, 1)**1.7
        g = s.rand(.19, .77)*(1-t*2)
        s.rush(t, .024, g, 2520, 13800, .00015)
        s.bend(t, .086, s.rand(1670, 5300), s.rand(510, 1130),
               .16*g, .002, 3, 2)
    # Separate thunder fronts, successively longer attacks and less treble.
    for t, g in ((.20, 1), (.311, .84), (.50, .68), (.79, .54),
                 (1.08, .36), (1.41, .24), (1.77, .13)):
        d = min(1.46, 2.4-t)
        s.rush(t, d, 6.9*g, 24, 310/(1+t), .061*t, 3.2)
        s.rush(t, d*.72, 2.91*g, 103, 1570/(1+2*t), .028*t, 4.7)
        s.bend(t, d, s.rand(48, 65), 28, .22*g, .069, 3)
    s.master('railgun_flak_airburst', ((.097,.15,1470), (.183,.14,790),
                                       (.376,.11,430), (.637,.08,270)))


if __name__ == '__main__':
    penetrate()
    shred()
    airburst()
