"""Render only Clip 3's door and unfold cues with Python 3 and NumPy."""
import hashlib
import random
import struct
import wave
from math import cos, exp, log10, sin, sqrt, tanh, tau
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parent
SR = 44100
RAD = tau / SR
PEAK = round(32768 * 10 ** (-1.2 / 20))


def smooth(x):
    x = max(0., min(1., x))
    return x * x * (3 - 2 * x)


def gate(t, length, attack, release):
    return smooth(t / attack) * smooth((length - t) / release)


def band(rng, hz, q):
    """Unit RMS constant-frequency bandpass excited by white noise."""
    w = RAD * hz
    a = sin(w) / (2 * q)
    b, c = 2 * cos(w) / (1 + a), (a - 1) / (1 + a)
    gain = sqrt(12 * a / (1 + a))
    x1 = x2 = y1 = y2 = 0.
    while True:
        x = rng.random() - .5
        y = gain * (x - x2) + b * y1 + c * y2
        x2, x1, y2, y1 = x1, x, y1, y
        yield y


class Hull:
    def __init__(self, seconds, seed):
        self.mix = [0.] * round(seconds * SR)
        self.rng = random.Random(seed)

    def span(self, start, length):
        first = round(start * SR)
        for i in range(first, min(len(self.mix), round((start + length) * SR))):
            yield i, (i - first) / SR

    def vent(self, start, length, level, hz=1700, attack=.014):
        # Turbulent low jet underneath a narrower valve whistle.
        air, jet, valve = [band(self.rng, f, q) for f, q in
                           ((hz, .84), (hz * .26, 1.2), (hz * 1.68, 5))]
        for i, t in self.span(start, length):
            env = gate(t, length, attack, length * .6)
            env *= (.65 + .35 * exp(-7*t)) * (1 + .09*sin(69*t))
            self.mix[i] += level * env * (.63*next(air) + .58*next(jet) + .28*next(valve))

    def strike(self, start, level, pitch=1., bright=1., tail=1.):
        # Contact fracture, falling pressure transient and inharmonic plate modes.
        crunch = band(self.rng, 650*pitch, .82)
        edge = band(self.rng, 3200, .9)
        body = band(self.rng, 94*pitch, 1.6)
        for i, t in self.span(start, .58):
            thump = sin(tau*pitch*(46*t + 2.1*(1-exp(-34*t))))
            v = (.86*thump + .34*next(body))*exp(-8.8*t)
            v += bright*(.64*next(crunch)*exp(-39*t) + .49*next(edge)*exp(-112*t))
            self.mix[i] += level * gate(t, .58, .001, .1)*v
        for hz, amp, decay in ((69,.45,.19),(113,.32,.22),(187,.26,.18),
                               (314,.22,.23),(489,.18,.185),(817,.15,.145),
                               (1267,.12,.12),(2023,.095,.088),(3449,.06,.049)):
            freq = hz*pitch*self.rng.uniform(.979,1.021)
            self.ring(start, freq, level*amp*(bright if hz>200 else 1), decay*tail)

    def ring(self, start, freq, level, decay):
        phase = self.rng.random()*tau
        for i, t in self.span(start, 6*decay):
            self.mix[i] += level * min(1,t/.002)*exp(-t/decay)*sin(tau*freq*t + phase)

    def drive(self, start, length, level, low, high, pump, teeth=0, strain=.5):
        """Torque sweep, rough bearing friction, pump bank and two offset racks."""
        load, friction, oil, wobble = [band(self.rng, f, q) for f,q in
                                       ((76,1.45),(325,1.2),(1540,1.1),(13,1.6))]
        shaft = motor = travel = flex = 0.
        for i,t in self.span(start, length):
            u = t / length
            speed = .36*u + .64*smooth(u)
            drift = next(wobble)
            rpm = (low + (high-low)*speed)*(1 + .009*drift + .016*sin(13*t))
            shaft += RAD*rpm
            motor += RAD*(pump[0] + (pump[1]-pump[0])*speed)*(1 + .003*drift)
            travel += teeth*(.76 + .44*speed + .018*drift)/SR
            flex += RAD*(136 + 33*sin(3.8*t) + 8*sin(17*t) + 2*drift)
            # Two tooth faces strike in close succession, followed by backlash.
            a, b = travel % 1, (travel-.34) % 1
            mesh = (exp(-12*a) + .78*exp(-13*b)) if teeth else 0.
            grind = (.32*next(load) + .19*sin(shaft) + .12*sin(shaft*1.51)
                     + .087*sin(2.03*shaft + .6*sin(23*t)))
            grind *= .87 + .17*sin(11*t) + .95*mesh
            grind += (.076 + .35*mesh)*next(friction) + (.035 + .096*mesh)*next(oil)
            servo = (sin(motor) + sin(motor*1.006+1) + sin(motor*.991+3)
                     + sin(motor*1.012+2) + .48*sin(2*motor))
            bind = (.55 + .45*sin(8.7*t + 1.3*sin(4*t)))**2
            groan = sin(flex + .72*sin(flex*.51)) + .45*sin(2.71*flex) + .26*sin(4.14*flex)
            env = gate(t,length,min(.23,length*.19),min(.32,length*.21))
            self.mix[i] += level*env*(grind + .075*servo + strain*bind*.29*groan)

    def pcm(self):
        # Unequal damped hull returns. Gentle saturation preserves impact headroom.
        for delay, gain in ((.021,.22),(.047,.17),(.083,.14),(.129,.105)):
            offset = round(SR*delay)
            echo = 0.
            for i in range(offset,len(self.mix)):
                echo += .32*(self.mix[i-offset]-echo)
                self.mix[i] += gain*echo
        x = self.mix
        dc = 0.
        for i,v in enumerate(x):
            dc += .0026*(v-dc)
            x[i] = tanh(.78*(v-dc))*gate(i,len(x)-1,130,3300)
        scale = PEAK/max(map(abs,x))
        return struct.pack(f'<{len(x)}h', *(round(v*scale) for v in x))


def elevator(h):
    h.drive(0,5.91,1.22,38,91,(184,413),6.8,.41)
    h.vent(.04,.76,.16,1120)
    for t,p in ((.29,1.18),(.43,1.39),(1.64,.86),(1.83,1.06),(3.48,1.2),(3.59,1.5)):
        h.strike(t,.76,p,1.13,.69)
        h.vent(t,.21,.115)
    for t in (4.67,4.77,4.98,5.12):
        h.strike(t,.44,1.88,1.31,.44)
    h.vent(5.35,.62,.17)
    h.strike(5.57,1.05,.87,.72,.6)
    h.strike(5.69,.68,1.23,1,.43)


# The elevator above keeps its original 44.1 kHz clock.
RATE = 48000
DURATION = 13.60


def ramp(x):
    u = np.clip(x, 0., 1.)
    return u*u*(3.-2.*u)


def window(t, length, attack, release):
    return ramp(t/attack) * ramp((length-t)/release)


def phase(hz):
    return (tau/RATE) * np.cumsum(hz)


class Cycle:
    """One continuous mix. All cue times are seconds from Clip 4's frame 70."""

    def __init__(self, duration=DURATION, seed=4404):
        self.rng = np.random.default_rng(seed)
        self.mix = np.zeros(round(duration*RATE))
        self.load = np.zeros_like(self.mix)

    def span(self, start, end):
        a, b = round(start*RATE), min(len(self.mix), round(end*RATE))
        return slice(a, b), np.arange(b-a) / RATE

    def noise(self, t, hz, width):
        """Unit RMS turbulence in a band with soft skirts. No source recordings."""
        n = len(t)
        f = np.fft.rfftfreq(n, 1/RATE)
        spectrum = np.fft.rfft(self.rng.standard_normal(n))
        spectrum[0] = 0
        y = np.fft.irfft(spectrum / np.hypot(1., ((f-hz)/width)**2), n)
        return y / np.sqrt(np.mean(y*y))

    def pump(self):
        # Accumulate demand first, then integrate a single pair of shafts through
        # all eight movements. The chamber tone persists between pressure peaks.
        _, t = self.span(0, DURATION)
        demand = np.tanh(self.load)
        drift = self.noise(t, 2.3, 1.9)
        coast = 1 - .54*ramp((t-13.35)/.29)
        p = phase((74.6 + 5.4*demand + .76*drift)*coast)
        q = phase((57.8 + 1.4*demand + .53*np.sin(4.8*t))*coast)
        oil = (.051*np.sin(p) + .036*np.sin(q) + .019*np.sin(2*p+.7)
               + .012*np.sin(3*q) + .009*np.sin(5*p+.3*np.sin(q)))
        oil += (.026*self.noise(t, 45, 7) + .024*self.noise(t, 89, 20)
                + .016*self.noise(t, 143, 23) + .010*self.noise(t, 298, 75)
                + .006*self.noise(t, 484, 36) + .004*self.noise(t, 1555, 510))
        self.mix += oil * (1 + .52*demand + .045*drift) * ramp(t/.057)

    def air(self, start, end, gain, hz, attack=.005):
        # The bright nozzle edge dies away first, leaving lower turbulent air.
        ix, t = self.span(start, end)
        d = end-start
        fast = self.noise(t, hz, .39*hz)
        body = self.noise(t, .39*hz, .24*hz)
        breath = self.noise(t, .117*hz, .078*hz)
        flutter = 1 + .085*self.noise(t, 24, 18)
        rush = .63*fast*np.exp(-1.8*t/d) + .52*body + .43*breath
        self.mix[ix] += gain * window(t, d, attack, .66*d) * flutter * rush

    # Centre frequencies estimated from the clips. The same casting rings on
    # opening and closing, with different damping and contact excitation.
    MODES = {
        'door': (78, 114, 172, 298, 393, 585, 904, 1265, 1850, 3300),
        'bolt': (119, 147, 207, 301, 487, 728, 1084, 1306, 2227, 4447),
        'ring': (79, 116, 147, 253, 360, 518, 653, 996, 1644, 2644),
        'seat': (58, 94, 139, 253, 375, 587, 868, 1140, 1993, 2646),
    }

    def hit(self, start, kind, gain, pitch=1., decay=1., edge=1.):
        # Finite contact, then a slightly delayed force through the structure.
        ix, t = self.span(start, start + .95*decay)
        bolt = kind == 'bolt'
        attack = .00045 if bolt else .0012
        impact = (.42*self.noise(t, 3880, 2550)*np.exp(-t/.006)
                  + .32*self.noise(t, 1110, 840)*np.exp(-t/.018))
        v = impact*edge
        mass = np.maximum(0, t-.004)
        base = self.MODES[kind][0]*pitch
        v += (.62*np.sin(tau*base*(.82*mass + .008*(1-np.exp(-mass/.019))))
              + .29*self.noise(t, 1.46*base, .67*base)*ramp(mass/.008)
              ) * np.exp(-mass/(.095*decay))
        weights = (.36, .29, .28, .23, .20, .18, .16, .13, .095, .064)
        for j, (freq, amp) in enumerate(zip(self.MODES[kind], weights)):
            f = freq*pitch*self.rng.uniform(.996, 1.004)
            life = decay*(.046 + .155/(1+(f/780)**1.4))
            phi = self.rng.uniform(0, tau)
            tone = np.sin(tau*f*t + phi) + .34*np.sin(tau*f*1.009*t - phi)
            v += amp*(edge if j >= 4 else 1.) * tone*np.exp(-t/life)
        self.mix[ix] += gain * window(t, .95*decay, attack, .13*decay) * v

    def snap(self, start, gain, pitch, decay=.36):
        self.hit(start, 'bolt', gain, pitch, decay, 1.27)
        self.hit(start+.014/pitch, 'bolt', .33*gain, pitch*1.15, .19, 1.14)

    def travel(self, start, end, voice, gain, pitches, rate, force):
        """Pitch at start, under load and before stopping. Rate is contacts/s."""
        ix, t = self.span(start, end)
        d = end-start
        u = t/d
        release = .075 if voice == 'chain' else min(.25, .14*d)
        env = window(t, d, min(.24, .16*d), release)
        self.load[ix] += force*window(t, d, min(.19, .10*d), min(.18, .14*d))
        shake = self.noise(t, 8, 6)
        low, cruise, finish = pitches
        run = ramp(u/(.86 if voice == 'chain' else .33))
        rpm = low + (cruise-low)*run + (finish-cruise)*ramp((u-.79)/.21)
        rpm *= 1 + .005*shake + .004*np.sin(21*t)
        mesh = phase(rpm)
        shaft = mesh/13
        # Tooth-passing sidebands, with an eccentric shaft and pressure ripple.
        gear = (np.sin(mesh+.39*np.sin(shaft)) + .31*np.sin(mesh+shaft+.8)
                + .22*np.sin(mesh-2*shaft) + .23*np.sin(2*mesh+.58*np.sin(shaft)))
        growl = (.43*self.noise(t, 78, 24) + .31*self.noise(t, 143, 42)
                 + .21*self.noise(t, 253, 68) + .22*np.sin(2*shaft+.3*np.sin(shaft)))
        rub = (.38*self.noise(t, 397, 132) + .23*self.noise(t, 920, 370)
               + .15*self.noise(t, 2040, 620))
        scrape = self.noise(t, 4840, 1900)
        # Timing jitter and paired contact faces keep the rack from sounding
        # like a loop. Mesh, bearing pulses and roller strikes share one clock.
        travel = np.cumsum(rate*rpm/cruise * (1+.043*shake)) / RATE
        tooth = travel % 1
        chatter = np.exp(-15*tooth) + .61*np.exp(-18*((tooth-.31) % 1))
        flex = .5 + .5*np.sin(2.7*shaft/13 + .69*shake)
        if voice == 'hoist':
            v = .95*growl + .41*gear + (.42+.93*chatter)*rub
            v += .15*np.sin(shaft*6+.37*np.sin(shaft)) + .045*scrape
            # Let the second, louder motor come forward during the ascent.
            if start < 2:
                env *= 1 - .44*window(t+start-2.62, 1.94, .23, .26)
        elif voice == 'breech':
            v = (.90*growl + .51*gear + .23*np.sin(shaft*5.33+.63*np.sin(shaft))
                 + (.55+.44*flex+.97*chatter)*rub + .062*scrape)
            v += .19*self.noise(t, 556, 21) + .15*self.noise(t, 597, 14)
        elif voice == 'chain':
            env *= .68+.50*run
            v = (1.12*growl + .21*gear + (.45+1.58*chatter)*rub
                 + (.056+.075*run+.050*flex)*scrape
                 + .14*self.noise(t, 868, 31) + .12*self.noise(t, 1993, 74))
            # Guide squeal emerges under high load, through a narrow band.
            v += .13*run*flex*np.sin(2.41*mesh + .54*np.sin(shaft))
        elif voice == 'return':
            v = .76*growl + .33*gear + .36*rub + .089*scrape
            v += .21*self.noise(t, 1140, 355) + .13*np.sin(3*shaft)
        else:  # door and bridge slides
            v = growl + .14*gear + (.58+.35*flex)*rub + .115*scrape
            v += .22*self.noise(t, 375, 32) + .085*self.noise(t, 1644, 73)
        self.mix[ix] += gain * env * (1+.085*shake) * v

        if voice in ('hoist', 'chain', 'breech'):
            # Individual link impacts excite the guide, dying before the next.
            for k, i in enumerate(np.flatnonzero(np.diff(np.floor(travel)))):
                level = gain*env[i]*self.rng.uniform(.68, 1.43)
                if k % 5 == 0:
                    level *= 1.35
                j, r = self.span(start+i/RATE, start+i/RATE+.066)
                tick = (.31*self.noise(r, 2630, 1730)*np.exp(-r/.003)
                        + .33*np.sin(tau*638*r)*np.exp(-r/.012)
                        + .48*np.sin(tau*212*r)*np.exp(-r/.022))
                self.mix[j] += level*window(r, .066, .0006, .012)*tick

    def pcm(self):
        self.pump()
        return self.finish(.012, .25)

    def finish(self, attack, release):
        # A single synthetic room impulse for the whole performance. Short
        # specular returns give way to a darker, diffuse steel compartment.
        _, r = self.span(0, .64)
        ir = np.zeros_like(r)
        for delay, gain in ((.0097,.15), (.0171,-.11), (.0253,.13),
                            (.0394,.092), (.0517,-.074), (.0779,.066)):
            ir[round(delay*RATE)] = gain
        ir += ramp((r-.012)/.026) * (
            .006*self.noise(r, 3650, 2970)*np.exp(-r/.057) +
            .004*self.noise(r, 915, 730)*np.exp(-r/.104))
        frames = len(self.mix)
        n = 1 << (frames + len(ir) - 1).bit_length()
        f = np.fft.rfftfreq(n, 1/RATE)
        # Preserve the direct 44-81 Hz modes instead of cancelling them with
        # early reflections. Roll off subsonics before the soft peak control.
        room = .77*np.fft.rfft(ir, n) / np.hypot(1, f/4100)
        room *= f**2/(f**2 + 185**2)
        bass = 1 + .27/(1 + (f/105)**4)
        response = .86*bass*(1+room) * f**3/np.hypot(f**3, 31**3)
        x = np.fft.irfft(np.fft.rfft(self.mix, n)*response, n)[:frames]
        _, t = self.span(0, frames/RATE)
        x = np.tanh(x) * window(t, frames/RATE, attack, release)
        return np.rint(x * (PEAK/np.max(np.abs(x)))).astype('<i2')


def loader():
    h = Cycle()
    # 70-82. Two panels release slightly out of step.
    h.air(0, .49, .112, 2680, .016)
    h.hit(.065, 'door', .49, .94, .64)
    h.hit(.132, 'door', .32, 1.08, .53)
    h.travel(.14, .91, 'slide', .151, (241, 392, 209), 9, .92)
    h.hit(.837, 'door', .24, .87, .51, .73)
    h.hit(.884, 'door', .17, 1.04, .48, .67)

    # 82-112. The rack remains audible under the opening movement.
    h.travel(.90, 4.90, 'hoist', .152, (171, 337, 206), 8.7, .83)
    h.air(.90, 1.38, .059, 1430, .072)
    h.snap(2.750, .45, 1.06)
    h.air(2.79, 3.24, .104, 4450)
    h.snap(2.942, .51, .92, .41)
    h.travel(3.15, 4.31, 'breech', .175, (415, 518, 489), 16.2, 1.2)
    h.hit(4.328, 'ring', .59, 1.006, .58, 1.07)
    h.hit(4.373, 'bolt', .21, .81, .32)
    h.hit(4.837, 'door', .25, 1.19, .51, .68)

    # 112-118. Bridge travel and two pairs of jaws.
    h.travel(4.90, 5.63, 'slide', .164, (269, 445, 293), 11, .93)
    h.air(4.90, 5.61, .086, 2370, .117)
    for t, g, p in ((5.501,.29,1.21), (5.539,.37,1.02),
                    (5.614,.33,1.12), (5.668,.43,.83)):
        h.hit(t, 'bolt', g, p, .38)

    # 118-139. Valve lip, two-stage jet, accelerating links, then contact,
    # full seating load and a short secondary knock through the casting.
    h.hit(5.705, 'bolt', .28, 1.32, .21, 1.38)
    h.air(5.70, 5.98, .195, 6740, .001)
    h.air(5.843, 6.23, .128, 2645, .009)
    h.travel(5.90, 8.20, 'chain', .185, (243, 587, 542), 18.8, 1.44)
    h.air(5.90, 8.31, .112, 3240, 1.07)
    h.hit(8.201, 'bolt', .39, .93, .38)
    h.hit(8.264, 'seat', .97, 1., 1.21, .82)
    h.hit(8.367, 'seat', .51, .81, .83, .67)
    h.air(8.35, 8.66, .134, 7120, .004)

    # 139-156. Carrier return overlaps the first turn of the closing motor.
    h.travel(8.45, 9.67, 'return', .149, (565, 455, 269), 10, .74)
    h.air(8.56, 9.54, .066, 2460, .15)
    h.snap(9.45, .32, 1.29, .28)
    h.hit(9.542, 'door', .42, 1.14, .48)
    h.travel(9.55, 10.15, 'slide', .127, (367, 310, 184), 9, .68)

    # 152-163. Same ring and motor as the opening, harder contact under load.
    h.travel(9.95, 10.86, 'breech', .198, (435, 519, 503), 17.9, 1.43)
    h.hit(10.88, 'ring', 1.03, .996, .98, .86)
    h.hit(10.956, 'bolt', .54, .86, .57, 1.08)
    h.snap(11.041, .48, 1.12)
    h.snap(11.203, .52, .998)
    h.air(11.265, 11.61, .104, 4680)
    h.hit(11.405, 'ring', .61, .92, .59, .82)
    h.snap(11.442, .29, .87, .27)

    # 163-180. Lighter, faster descent and the last double-panel seal.
    h.travel(11.55, 13.10, 'hoist', .131, (418, 357, 179), 12.6, .64)
    h.air(11.62, 12.37, .053, 1810, .12)
    h.travel(12.89, 13.22, 'slide', .14, (308, 372, 202), 10, .92)
    h.air(12.98, 13.43, .083, 2110, .049)
    h.hit(13.20, 'door', .64, .94, .69, .76)
    h.hit(13.239, 'door', .28, 1.08, .5, .76)
    return h.pcm()


# Clip 3. Convert absolute keyframes to the nearest millisecond once, so
# successive phases never accumulate rounding error.
def cue(frame, origin):
    return round((frame-origin)/12.9, 3)


class Assembly(Cycle):
    """One hydraulic supply feeding successive actuators on the same hull."""

    def supply(self, stop):
        _, t = self.span(0, len(self.mix)/RATE)
        pressure = np.tanh(self.load)
        surge = self.noise(t, 1.6, 1.25)
        ripple = self.noise(t, 11, 6)
        coast = 1 - .39*ramp((t-stop+.055)/.19)
        p = phase((58 + 7*pressure + .68*surge + .31*ripple)*coast)
        q = phase((81 + 5*pressure + .96*surge + .61*np.sin(6.1*t))*coast)
        body = (.062*np.sin(p + .17*np.sin(q/7)) + .047*np.sin(q)
                + .029*np.sin(2*p+.5) + .017*np.sin(3*q)
                + .043*self.noise(t, 54, 14) + .037*self.noise(t, 109, 36)
                + .023*self.noise(t, 208, 64) + .012*self.noise(t, 481, 161)
                + .006*self.noise(t, 1390, 503))
        self.mix += body * (1 + .42*pressure + .052*surge) * ramp(t/.039) * coast

    def hinge(self, start, end, gain, pitches, strain, force):
        """Variable-speed mesh with paired teeth and a binding journal."""
        ix, t = self.span(start, end)
        d = end-start
        u = t/d
        on = window(t, d, min(.21, d*.12), min(.17, d*.12))
        # Braking lowers tooth speed while pressure against the stop rises.
        pull = ramp(u/.86)
        brake = ramp((u-.79)/.21)
        load = force*(.54 + .46*pull + .22*brake)
        self.load[ix] += on*load
        drift = self.noise(t, 2.2, 1.77)
        shake = self.noise(t, 12, 8)
        low, high, last = pitches
        hz = low + (high-low)*(.42*ramp(u/.21) + .58*pull) + (last-high)*brake
        mesh = phase(hz*(1 + .013*drift + .004*shake))
        shaft = mesh/17
        gear = (np.sin(mesh+.57*np.sin(shaft)) + .34*np.sin(mesh-shaft+.7)
                + .26*np.sin(2*mesh+.76*np.sin(shaft)) + .18*np.sin(3*mesh))
        tooth = shaft/(2*tau) + .026*shake
        # Soft-edged bearing knocks, staggered on the two contact faces.
        def knock(x):
            a = x % 1
            return ramp(a/.032)*np.exp(-12*a)

        chatter = knock(tooth) + .69*knock(tooth-.32)
        roll = (.44*self.noise(t, 69, 22) + .37*self.noise(t, 129, 39)
                + .24*self.noise(t, 235, 79) + .19*np.sin(4*shaft+.57*np.sin(shaft)))
        rub = (.39*self.noise(t, 398, 144) + .24*self.noise(t, 815, 276)
               + .18*self.noise(t, 1760, 607) + .085*self.noise(t, 4130, 1600))
        # Stick-slip excites a bending mode independently of the gear pitch.
        bind = (.5+.5*np.sin(4.7*t + .94*np.sin(2.5*t) + .31*drift))**2
        bend = phase((106 + 39*load + 17*bind + 3.6*drift + .95*shake))
        groan = (np.sin(bend+.64*np.sin(.51*bend)) + .57*np.sin(2.63*bend)
                 + .32*np.sin(4.17*bend+.34*shake) + .24*self.noise(t, 617, 26))
        motion = ((.79+.39*chatter)*roll + (.49+1.03*chatter+.16*bind)*rub
                  + (.35+.06*drift)*gear + strain*(.13+.62*bind)*groan)
        self.mix[ix] += gain * on * (.75+.31*load) * (1+.062*shake) * motion

    def strain(self, start, end, pitch, gain):
        # The journal sticks, sings under tension, then slips. Air through
        # the relief valve gets brighter as the load comes off.
        ix, t = self.span(start, end)
        d = end-start
        u = t/d
        jitter = self.noise(t, 19, 16)
        bend = 1 + .31*ramp(u/.64) - .22*ramp((u-.67)/.33)
        p = phase(pitch*bend*(1+.016*jitter+.023*np.sin(32*t)))
        flex = (np.sin(p+.5*np.sin(.46*p)) + .63*np.sin(1.78*p+.31*jitter)
                + .46*np.sin(3.41*p) + .28*np.sin(5.93*p+.59*jitter))
        grit = self.noise(t, 1340, 390) + .62*self.noise(t, 3480, 1580)
        stress = (.83+.17*jitter)*flex + (.39+.68*u)*grit
        self.mix[ix] += gain * window(t, d, .52*d, .38*d) * stress

    def contact(self, start, pitch, gain):
        # A short, hard edge ahead of the lower casting modes. The partials
        # begin in phase and disperse into an inharmonic metallic clank.
        ix, t = self.span(start, start+.112)
        env = window(t, .112, .00022, .032)
        for f, amp, decay in ((534, .55, .037), (891, .46, .029), (1292, .39, .024),
                              (2041, .36, .018), (3431, .29, .011), (5717, .24, .006)):
            self.mix[ix] += gain*env*amp*np.exp(-t/decay)*np.cos(tau*f*pitch*(t-.0007))

    def mating(self, start):
        self.contact(start, .82, 1.08)
        self.hit(start, 'seat', 1.22, .92, 1.24, 1.36)
        self.hit(start+.021, 'ring', .61, 1.08, .81, 1.47)
        self.hit(start+.069, 'door', .31, .83, .82, .72)
        # Longitudinal modes radiate past the first pressure surge. Near
        # degenerate pairs beat slowly as the clamps damp the structure.
        ix, t = self.span(start, start+2.1)
        for f, level, decay in ((43,.26,.48), (71,.17,.61), (73.4,.14,.53),
                                (144,.15,.46), (219,.109,.52), (363,.094,.39),
                                (586,.088,.45), (931,.055,.33), (1527,.04,.23)):
            angle = tau*f*t + self.rng.uniform(0, tau)
            self.mix[ix] += level*window(t, 2.1, .104, .46)*np.exp(-t/decay)*np.sin(angle)


def doors():
    h = Assembly(5.10, 6301)
    release, inner, stop = (cue(f, 1) for f in (8, 20, 65))
    h.snap(.008, .52, 1.14, .32)
    h.air(.024, .67, .163, 2890, .016)
    h.hit(.128, 'bolt', .72, .89, .55, 1.33)
    h.hit(.162, 'door', .36, 1.15, .46)
    h.hit(.373, 'seat', .88, 1.08, .64)
    h.snap(.486, .34, .91, .27)
    h.air(.42, 1.19, .134, 1610, .087)

    # Outer leaves engage first. The inner hinges pick up at frame 20.
    h.hinge(release, stop, .196, (159, 324, 138), .93, .89)
    h.hit(inner, 'door', .38, .87, .47, .66)
    h.air(inner, inner+.64, .104, 2380)
    h.hinge(inner, stop-.022, .153, (213, 439, 201), .77, .85)
    h.air(4.54, 5.08, .107, 1820, .21)
    h.hit(stop-.019, 'door', .59, 1.08, .29, 1.09)
    h.hit(stop, 'seat', 1.22, .92, .47, .98)
    h.hit(stop+.022, 'ring', .64, 1.14, .27, 1.31)
    h.contact(stop+.022, 1.19, .54)
    h.supply(stop)
    h.strain(.61, 1.45, 273, .057)
    h.strain(1.87, 3.16, 185, .069)
    h.strain(3.44, 4.64, 318, .062)
    h.air(.61, 4.97, .068, 3540, .47)
    h.air(.16, .57, .139, 5630)
    return h.finish(.004, .092)


def barrel():
    h = Assembly(12.60, 63110)
    mate, locked, rest = (cue(f, 110) for f in (215, 238, 270))
    h.air(0, .91, .139, 1530, .022)
    h.hinge(0, mate, .218, (134, 389, 171), 1.08, 1.28)
    # Uneven catches under increasing load. Keep the swing in one take.
    for t, gain, pitch in ((.164,.33,.93), (1.74,.24,1.11), (3.38,.29,.81),
                           (5.83,.32,.88), (7.41,.39,.79)):
        h.hit(t, 'door', gain, pitch, .47, .63)
    h.air(3.57, 5.46, .084, 1220, .58)
    h.air(6.72, mate+.04, .125, 1870, .91)
    h.mating(mate)

    h.air(mate+.054, mate+.66, .205, 4760, .009)
    h.air(mate+.121, locked, .133, 2010, .092)
    h.travel(mate, locked, 'breech', .21, (241, 495, 286), 14.7, 1.37)
    h.snap(locked-.071, .84, 1.16, .18)
    h.hit(locked-.053, 'seat', .86, 1.21, .22, .91)
    h.contact(locked-.071, .92, .49)
    h.hit(locked, 'bolt', .72, .83, .41, 1.52)
    h.contact(locked+.012, 1.36, .69)
    h.hit(locked+.025, 'seat', 1.02, .91, .83, .88)

    h.hinge(locked, rest, .173, (231, 267, 105), .44, .78)
    h.air(locked+.14, locked+.89, .088, 1420, .13)
    h.hit(rest, 'seat', .95, 1.03, .53, .94)
    h.hit(rest+.018, 'bolt', .37, .91, .31, .97)
    h.air(rest+.038, 12.60, .213, 3880, .006)
    h.supply(rest)
    h.strain(.73, 2.23, 184, .051)
    h.strain(2.57, 3.49, 267, .043)
    h.strain(4.24, 5.76, 213, .061)
    h.strain(6.61, 8.07, 348, .072)
    h.air(.09, mate, .065, 3550, 1.64)
    h.air(mate+.098, mate+.86, .214, 5610, .019)
    h.air(rest+.022, 12.60, .144, 4950, .024)
    return h.finish(.008, .103)


def render(name, pcm, duration):
    path = ROOT / f'k99b_mech_{name}.wav'
    frames = round(duration*RATE)
    peak = np.max(np.abs(pcm.astype(float)))
    assert pcm.dtype == '<i2' and pcm.shape == (frames,)
    assert peak == PEAK and pcm[0] == pcm[-1] == 0
    # Include the attack and final decay as well as all active travel.
    power = np.r_[0., np.cumsum((pcm.astype(float)/32768)**2)]
    w = RATE//4
    means = (power[w:] - power[:-w])/w
    floor = 10*log10(means.min())
    assert floor > -28
    with wave.open(str(path), 'wb') as out:
        out.setparams((1, 2, RATE, 0, 'NONE', 'not compressed'))
        out.writeframes(pcm.tobytes())
    with wave.open(str(path), 'rb') as src:
        assert src.getparams()[:5] == (1, 2, RATE, frames, 'NONE')
        assert src.readframes(frames) == pcm.tobytes()
    print(f'{path.name} {frames} frames {duration:.2f}s peak {20*log10(peak/32768):.3f} '
          f'RMS {10*log10(power[-1]/frames):.2f} min 250 ms {floor:.2f} dBFS '
          f'at {means.argmin()/RATE:.4f}s SHA256 {hashlib.sha256(path.read_bytes()).hexdigest()}')


if __name__ == '__main__':
    render('unlatch_doors', doors(), 5.10)
    render('barrel_unfold_lock', barrel(), 12.60)
