"""K-99B / Cold Current. Deterministic mono masters, standard Python only."""
from array import array
from math import sin, cos, tau, exp, log10, sqrt, tanh
from pathlib import Path
from random import Random
import sys
import wave

RATE = 44100
rng = Random(9963)
folder = Path(__file__).resolve().parent


def bed(seconds):
    return [0.] * round(RATE * seconds)


def sweep(out, start, duration, start_hz, end_hz, level, decay=2., attack=.006, vibrato=0., phase=0.):
    offset = round(start * RATE)
    for j in range(min(len(out)-offset, round(duration*RATE))):
        t = j/RATE
        x = t/duration
        env = min(1., t/attack, (duration-t)/.018) * exp(-decay*x)
        phase += tau/RATE * (start_hz+(end_hz-start_hz)*x + vibrato*sin(39*t))
        out[offset+j] += level*env*sin(phase)


def rush(out, start, duration, level, low, high, decay=3, attack=.004):
    a, b = (1-exp(-tau*f/RATE) for f in (low, high))
    offset = round(start*RATE)
    slow = fast = 0.
    for j in range(min(len(out)-offset, round(duration*RATE))):
        t = j/RATE
        white = rng.uniform(-1, 1)
        slow += a*(white-slow)
        fast += b*(white-fast)
        out[offset+j] += level*(fast-slow)*min(1, t/attack, (duration-t)/.025)*exp(-decay*t/duration)


def impact(out, t, gain):
    rush(out,t,.11,1.2*gain,850,12200,6,.0002)
    rush(out,t,1.85,3*gain,32,420,5)
    sweep(out,t,.21,123,47,gain*.82,3,.001)
    sweep(out,t+.03,1.7,51,26,gain*.76,4)
    for k in range(5):
        f = rng.uniform(160,930)
        sweep(out,t,.55,f,f*.83,.07*gain,4,.001,12)


def save(name, x, loop=False, shot=False):
    if not loop:
        # Short asymmetric reflections, followed by a diffuse low-passed tank tail.
        taps = ((.073,.24),(.131,.18),(.239,.14),(.417,.12))
        if shot:
            taps = ((.034,.21),(.097,.16),(.183,.12),(.376,.12),(.637,.08))
        for delay, gain in taps:
            n = round(RATE*delay)
            prev = 0
            for j in range(n,len(x)):
                prev += (.065 if shot else .38)*(x[j-n]-prev)
                x[j] += prev*gain
        x = [tanh(.68*y)*min(1,i/60,(len(x)-i-1)/4000) for i,y in enumerate(x)]
    rms = sqrt(sum(y*y for y in x)/len(x))
    gain = 32768*10**((-28 if loop else -1 if shot else -1.5)/20)/(rms if loop else max(map(abs,x)))
    pcm = array('h',(round(y*gain) for y in x))
    peak = max(map(abs,pcm))
    assert peak < 32767
    if loop:
        assert abs(pcm[-1]-pcm[0]) < 60
    rms = sqrt(sum(y*y for y in pcm)/len(pcm))
    print(f'{name:25} {len(pcm):7}  peak {20*log10(peak/32768):6.2f}  RMS {20*log10(rms/32768):6.2f} dBFS  clips 0')
    if sys.byteorder != "little":
        pcm.byteswap()
    with wave.open(str(folder/(name+'.wav')), 'wb') as f:
        f.setparams((1,2,RATE,0,'NONE','NONE'))
        f.writeframes(pcm.tobytes())


def charge():
    x = bed(8)
    for j in range(len(x)):
        t = j/RATE
        u = t/8
        phase = tau*(56*t+11*t*t+1.48*t**3)
        gate = .65+.35*cos(tau*(3*t+.9*t*t))
        x[j] = (.09+.25*u)*gate*(sin(phase)+.45*sin(phase*2.003)+.19*sin(phase*4.97))
        x[j] += .18*u*sin(phase*1.51+1.2*sin(phase*3)) + .1*sin(tau*40*t)*gate
    for k in range(6):
        t = 1.5*k
        impact(x,t,.37+.035*k)
        sweep(x,t+.04,1.43,254+90*k,442+136*k,.13,1.7,.08,4)
        rush(x,t,.42,.24,1300,9300)
    rush(x,6.4,1.5,.55,950,8600,.1,1.4)
    sweep(x,7.42,.49,940,1920,.19,.1,.26)
    impact(x,7.865,.97)
    # Preserve the final mechanical latch, leave a short gap before the game cue.
    save('railgun_charge_8s',x)


def ambient():
    # Every oscillator, including the modulation, has an integer cycle count.
    x = bed(8)
    for j in range(len(x)):
        p = tau*j/len(x)
        x[j] = (.64+.07*sin(p))*sin(392*p+.18*sin(2*p)) + .31*sin(588*p)
        x[j] += .15*sin(787*p+.45*sin(p))+.045*sin(1176*p)+.022*sin(2353*p)
    save('k99b_ambient_quiet',x,True)


def tear():
    x = bed(4.8)
    for t, f in [(0,139),(.47,287),(1.21,114),(2.04,186),(2.84,73)]:
        for ratio in (1,1.46,2.79,4.13):
            sweep(x,t,1.73,f*ratio, f*.48*ratio,.29/ratio,1.7,.24,13*ratio)
        for _ in range(12):
            rush(x,t+rng.random()*.72,.093,.55,410,5300,5,.0006)
        impact(x,t+.62,.64)
    rush(x,1.55,3.24,1.75,230,2600,1.9,.44)
    save('boss_death_tear',x)


def cookoff():
    x = bed(5.6)
    for t,g in [(.03,.82),(.39,.54),(1.16,1.05),(1.38,.46),(2.09,.73),(2.92,1.46),(3.79,.8),(4.17,.5)]:
        impact(x,t,g)
        for _ in range(20):
            z = t+rng.random()*.54
            rush(x,z,.034,.39,2400,13000,5,.0001)
            sweep(x,z,.021,3600,1300,.09,3,.0001)
    rush(x,.3,5.29,1.7,18,123,.88,.95)
    save('boss_death_cookoff',x)


def crush():
    x = bed(4.6)
    for k in range(6):
        sweep(x,k*.135,.61,91+k*30,145+k*50,.18,1,.23,18)
    rush(x,0,1.25,1.35,36,1060,.03,1.16)
    impact(x,1.245,1.65)
    sweep(x,1.26,2.98,43,21,1.13,3.3)
    for k,t in enumerate((1.59,2.22,2.69,3.05,3.33,3.55,3.72)):
        sweep(x,t,.8,92+10*k,31,.91*.75**k,4,.012)
        rush(x,t,.78,1.9*.8**k,38,560)
    for _ in range(135):
        f = rng.uniform(155,1100)
        sweep(x,rng.uniform(1.5,4.41),.1,f,f*1.46,.057,4)
    save('boss_death_implosion',x)


def lance(take):
    rng.seed(82630+take)
    pitch = (1., .976, 1.019)[take]
    x = bed(3.6)
    # Arc leader, two pressure edges and a short descending ion whistle.
    rush(x,0,.045,2.5,460,16500,4,.00025)
    sweep(x,.001,.032,6700*pitch,870,.39,3,.0003)
    rush(x,.009/pitch,.036,1.65,2200,12800,4,.00012)
    rush(x,.015,.24,3.4,145,3450,5,.0006)
    rush(x,.026,.52,5.3,42,730,4,.003)
    # Integrate a curved pitch fall. A little second harmonic carries the
    # impulse on speakers that cannot reproduce the fundamental.
    phase = 0.
    for j in range(round(.535*RATE)):
        u = j/(.535*RATE)
        phase += tau*(26+84*(1-u)**(5*pitch))/RATE
        env = min(1,u*145,(1-u)*5)*exp(-1.9*u)
        x[round(.015*RATE)+j] += 1.42*env*(sin(phase)+.24*sin(2*phase))
    # Coupled rails beat slowly against one another as the carriage settles.
    for f,g in ((83,.31),(137,.19),(219,.13),(378,.091),(613,.063),(1057,.037)):
        for detune in (0,1.7):
            hz = f*pitch+detune
            sweep(x,.12+detune*.009,1.36,hz*1.012,hz,g,3.7+f/260,.009,1.3)
    rush(x,.19,1.27,1.48,140,1120,4,.084)
    sweep(x,.215,.63,133,47,.32,4,.005)
    # Overlapping, increasingly dark swells across the water.
    for t,g in ((.35,1),(.59,.68),(.98,.48),(1.46,.33),(2.08,.17),(2.57,.08)):
        t += rng.uniform(0,.053)
        length = min(1.94,3.6-t)
        rush(x,t,length,6.2*g,24,200/(1+t*.5),3,.085*t)
        rush(x,t,length,1.61*g,75,740/(1+t),4,.043*t)
        sweep(x,t,length,54*pitch,29,.18*g,4,.12)
    save(('railgun_fire','railgun_fire_v2','railgun_fire_v3')[take],x,shot=True)


def firing_masters():
    for take in range(3):
        lance(take)
    with wave.open(str(folder/'railgun_charge_and_fire_codex63.wav'),'wb') as master:
        master.setparams((1,2,RATE,0,'NONE','NONE'))
        for name,frames in [('railgun_charge_8s',352800),('railgun_fire',158760)]:
            with wave.open(str(folder/(name+'.wav')),'rb') as source:
                assert source.getparams()[:4] == (1,2,RATE,frames)
                master.writeframes(source.readframes(frames))


if __name__ == '__main__':
    if '--fire-only' not in sys.argv:
        charge()
        ambient()
        tear()
        cookoff()
        crush()
    firing_masters()
