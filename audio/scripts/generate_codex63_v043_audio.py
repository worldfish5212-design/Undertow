"""Undertow K-99B 0.0.43. Run with Python 3, no external audio or dependencies."""
from array import array
from hashlib import sha256
from math import cos, exp, log10, sin, sqrt, tanh, tau
from pathlib import Path
from random import Random
import sys
import wave

RATE = 44100
STEP = tau / RATE
ROOT = Path(__file__).resolve().parent


def rms(x):
    return sqrt(sum(v*v for v in x) / len(x))


def smooth(x):
    x = min(1., max(0., x))
    return x*x*(3-2*x)


def band(rng, n, low, high):
    """Butterworth high/low pairs with a short pre-roll. Return unit RMS."""
    x = [rng.uniform(-1, 1) for _ in range(n + 4410)]
    for freq, sign in ((low, -1), (high, 1)):
        w = STEP*freq
        c, a = cos(w), sin(w)/sqrt(2)
        b = (1-sign*c)/(2*(1+a))
        p, q = 2*c/(1+a), (a-1)/(1+a)
        u = v = y = z = 0.
        for i, sample in enumerate(x):
            out = b*(sample+2*sign*u+v) + p*y + q*z
            v, u, z, y = u, sample, y, out
            x[i] = out
    x = x[4410:]
    scale = 1/rms(x)
    return [s*scale for s in x]


def bubbles(x, rng, start, span, count, gain, burst=False):
    # Tiny rising resonances. Large bubbles ring longer and sit lower.
    for _ in range(count):
        pos = rng.random()**(2.2 if burst else 1)
        offset = round((start+span*pos)*RATE)
        f = 490 * 8**rng.random()
        life = rng.uniform(4, 12)/f
        level = gain*rng.uniform(.14, 1)**2
        if burst:
            level *= exp(-2.7*pos)
        for j in range(min(len(x)-offset, round(7*life*RATE))):
            t = j/RATE
            env = min(1, 2*f*t)*exp(-t/life)
            x[offset+j] += level*env*sin(tau*f*t*(1+.064*t/life))


def canyon(x):
    # Early wall returns feed a four-path orthogonal feedback delay network.
    wet = [0.]*len(x)
    for delay, gain in ((.061, .23), (.119, -.17), (.247, .14), (.453, .09)):
        d = round(delay*RATE)
        y = 0.
        for i in range(d, len(x)):
            y += .23*(x[i-d]-y)
            wet[i] += y*gain
    lines = [[0.]*n for n in (3163, 4091, 5501, 6971)]
    state = [0.]*4
    for i, early in enumerate(wet):
        a, b, c, d = state
        mix = (a+b+c+d, a-b+c-d, a+b-c-d, a-b-c+d)
        for k, line in enumerate(lines):
            idx = i % len(line)
            state[k] += .17*(line[idx]-state[k])
            line[idx] = early + .392*mix[k]
        x[i] += early + .32*(a+b-c+d)


def pulse():
    rng = Random(99630431)
    n = round(3.8*RATE)
    x = [0.]*n
    hull = band(rng, n, 47, 205)
    foam = band(rng, n, 610, 3500)
    crack = band(rng, n, 2250, 8100)
    fire = round(.320*RATE)
    for i in range(fire):
        t = i/RATE
        u = i/fire
        phase = tau*t*(320+565*u)
        coil = sin(phase)+.23*sin(2*phase)+.18*sin(phase+tau*12*t)
        x[i] = (.11+.30*u*u)*coil*smooth(t/.024)*smooth((.320-t)/.006)
        x[i] += (.45*sin(tau*(61*t+.92*(1-exp(-92*t))))+.14*hull[i])*exp(-21*t)
        x[i] += .19*crack[i]*exp(-162*t)
    for i in range(fire, n):
        t = (i-fire)/RATE
        # Integrated exponential pitch plunge, settling onto 34 Hz.
        phase = tau*(34*t+76*.128*(1-exp(-t/.128)))
        boom = (1.42*sin(phase)+.38*sin(2*phase+.17)*exp(-3*t))*exp(-2.55*t)
        boom += .36*hull[i]*exp(-2.9*t)
        bell = .85*sin(tau*640*t)*exp(-4.6*t)+.52*sin(tau*1280*t)*exp(-7*t)
        bell += .26*sin(tau*643.2*t)*exp(-3.5*t)+.16*sin(tau*2027*t)*exp(-13*t)
        snap = crack[i]*(.52*exp(-105*t)+.112*exp(-7*t))
        snap += foam[i]*(.24*exp(-8*t)+.061*exp(-1.47*t)*(1+.29*sin(19*t)))
        x[i] = smooth(t/.0018)*boom+smooth(t/.00042)*(bell+snap)
    bubbles(x, rng, .320, .71, 590, .45, True)
    bubbles(x, rng, .950, 2.48, 440, .18, True)
    for k, freq in enumerate((319, 477.4, 636.7, 952, 1284, 1593)):
        start = round((.82+.071*k)*RATE)
        for i in range(start, n):
            t = (i-start)/RATE
            env = .052*smooth(t/.26)*exp(-(1.1+.12*k)*t)
            x[i] += env*sin(tau*freq*t+.62*sin(6*t+k))
    canyon(x)
    return [tanh(.79*v)*smooth(i/42)*smooth((n-1-i)/17000) for i,v in enumerate(x)]


def vent():
    rng = Random(99630432)
    n, overlap = round(4.8*RATE), round(.83*RATE)
    size = n+overlap
    duct = band(rng, size, 85, 260)
    throat = band(rng, size, 114, 148)
    steam = band(rng, size, 600, 1580)
    jet = band(rng, size, 1410, 3190)
    mist = band(rng, size, 2890, 5200)
    x = [0.]*size
    for i in range(size):
        t = i/RATE
        gust = .13*sin(3.6*t)+.085*sin(7.45*t+2)+.04*sin(15.2*t)
        air = (.78*duct[i]+.29*throat[i])*(1+.61*gust+.081*sin(5*t))
        hiss = (.50*steam[i]+.37*jet[i])*(1+gust)
        hiss += .205*mist[i]*(1+gust+.19*sin(10*t+1))
        x[i] = air+hiss
    bubbles(x, rng, 0, size/RATE, 925, 1.48)
    for t in (.36, 1.21, 2.59, 3.17, 4.36, 5.11):
        bubbles(x, rng, t, .29, 53, 2.1, True)
    # The tail continues through sample zero. Equal power for unrelated noise.
    for i in range(overlap):
        angle = .25*tau*smooth(i/(overlap-1))
        x[i] = cos(angle)*x[n+i]+sin(angle)*x[i]
    x = x[:n]
    dc = sum(x)/n
    x = [tanh(.215*(v-dc)) for v in x]
    # Place the file boundary on a naturally flat pair inside the blend.
    split = min(range(overlap//3, 2*overlap//3), key=lambda i: abs(x[i]-x[i-1]))
    return x[split:]+x[:split]


def master(name, x, loop=False):
    gain = 32768*(10**(-16/20)/rms(x) if loop else 10**(-1/20)/max(map(abs,x)))
    pcm = array('h', (round(v*gain) for v in x))
    peak = max(map(abs, pcm))
    assert peak < 32767
    if loop:
        assert peak <= 32768*10**(-2.5/20) and abs(pcm[0]-pcm[-1]) <= 1
    else:
        assert pcm[0] == pcm[-1] == 0
    print(name, len(pcm), 'samples, peak %.6f RMS %.6f dBFS' %
          (20*log10(peak/32768), 20*log10(rms(pcm)/32768)))
    if sys.byteorder != 'little':
        pcm.byteswap()
    path = ROOT / (name+'.wav')
    with wave.open(str(path), 'wb') as f:
        f.setparams((1, 2, RATE, 0, 'NONE', 'NONE'))
        f.writeframes(pcm.tobytes())
    print(sha256(path.read_bytes()).hexdigest())


if __name__ == '__main__':
    master('k99b_acoustic_shock_pulse', pulse())
    master('k99b_radiator_vent', vent(), True)
