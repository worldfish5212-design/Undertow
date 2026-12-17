"""Undertow / K-99B combat field edits, v053. No online dependencies."""
import argparse, hashlib, json, math, struct
from pathlib import Path
from fractions import Fraction
from functools import lru_cache
import numpy as np
from scipy import signal as sg
import soundfile as sf
import pyloudnorm as pyln

ROOT=Path(__file__).resolve().parent.parent
REF=ROOT/'realistic_refs'
S=48000
def catalog():
    files={}
    for folder in (REF/'wav48',REF/'combat_v053'/'wav48'):
        manifest=json.loads((folder/'manifest.json' if (folder/'manifest.json').exists() else folder.parent/'manifest.json').read_text('utf-8-sig'))
        for path in sorted(folder.glob('*.wav')):
            if path.name.startswith('USER_REF'): continue
            key=path.stem.split('_')[-1] if path.name.startswith('fs_') else path.stem
            assert key not in files, key
            files[key]=(path,manifest[path.name])
    return files
def vecdb(x):return 20*np.log10(np.maximum(x,1e-10))
def inspect(path):
    y,s=sf.read(path,always_2d=True)
    assert s==S
    x=y.mean(axis=1)
    ms=len(x)//48
    r=x[:ms*48].reshape(-1,48)
    e=np.mean(r*r,axis=1)
    p=np.max(abs(r),axis=1)
    def pool(x,n):return np.convolve(x,np.ones(n)/n,'same')
    sharp=pool(e,4)**.5
    body=pool(e,38)**.5
    pre=np.r_[np.zeros(30),pool(e,50)[:-30]]**.5
    score=(sharp+.4*body+.08*p)/(pre+.013*sharp.max())**.64
    peaks=sg.find_peaks(np.r_[0,score,0],distance=133)[0]-1
    events=[]
    for i in sorted(peaks,key=lambda k:-score[k])[:22]:
        a=max(0,i-22)
        k=np.argmax(sharp[a:i+3]>.16*sharp[i])+a
        if i>10 and sharp[k]<.018*sharp.max(): continue
        start=max(0,k-2)
        z=x[start*48:(k+90)*48]
        f=np.fft.rfftfreq(len(z),1/S)
        q=abs(np.fft.rfft(z))**2
        events.append([start,round(vecdb(p[start:k+40].max())),round(vecdb(sharp[i])-vecdb(pre[i]+1e-6)),round(np.sum(f*q)/(q.sum()+1e-20)),int(np.sum(abs(z)>.999))])
    f,power=sg.welch(x,S,nperseg=12000)
    bands=np.histogram(f,[0,60,160,600,2500,8000,24001],weights=power)[0]
    env=[round(vecdb(np.sqrt(np.mean(e[j:j+100])))) for j in range(0,ms,100)]
    return dict(sec=round(len(x)/S,4),clip=int((abs(y)>=.999).sum()),peak=round(vecdb(abs(x).max()),2),bands=np.round(bands*100/bands.sum(),1).tolist(),events=events,env=env)
def survey():
    files=catalog()
    print('Sources',len(files))
    for key,(path,meta) in files.items():
        row=inspect(path)
        print(key[:36],row['sec'],row['clip'],row['bands'],*[str(t[0])+':'+str(t[1]) for t in row['events'][:8]],flush=True)
    for name in ('A_Steel_Full_Stereo24','BC_Arc_Thunder','Wave_02_Abyss_Full_Stereo24'):
        path=ROOT/'user_masters'/(name+'.wav')
        row=inspect(path)
        x,s=sf.read(path)
        x=x[(8 if not name.startswith('Wave') else 1)*s:].mean(axis=1)
        print(name,row['bands'],round(pyln.Meter(s).integrated_loudness(x),2),round(vecdb(abs(x).max()/np.std(x)),2))



OUT=Path(__file__).resolve().parent
SEED=990053
FILES=catalog()
METER=pyln.Meter(S)
NAMES={
 'boss_death_tear':(230400,'Keel failure','The first split opens into three overlapping buckles. Slowed latch chatter moves against a lower groan. The last plate lets go into two differently pitched water fronts and a close gurgle.'),
 'boss_death_cookoff':(249600,'Magazine cook-off','Seven main fronts at 0.050, 0.763, 1.347, 2.129, 2.823, 3.418 and 3.929 s. Short, enclosed reports give way to exposed exhaust. The largest report breaks out into two rolling thunder perspectives.'),
 'boss_death_implosion':(230400,'Pressure collapse','Ice, a tiny glass fracture and a binding latch give way to the pile strike. A short, band-limited depth impact sits inside it. Two softer water returns at 0.947 and 1.634 s lose their upper edge before the ocean closes in.'),
 'railgun_ap_penetrate':(115200,'Armor penetration','A tight crack and a tearing plate share the first few milliseconds. Two darker interior hits at 0.122 and 0.279 s lead into a receding vapor jet and loose metal inside the hull.'),
 'railgun_flak_airburst':(105600,'Open-air burst','A close snap outruns the body of the report. Brief, offset pieces of flyby tape disperse into an outdoor thunder tail. The only convolution here comes from distant thunder.'),
 'railgun_flak_shred':(105600,'Fragment strikes','Twenty-three individual punctures in uneven clusters cross a heavier three-layer spar break. A pressure release briefly masks the last hits, leaving a small metal rattle behind.')}
def n(t): return round(t*S)
def db(x): return float(20*np.log10(max(1e-12,float(x))))
def amp(d): return 10**(d/20)
def rms(y): return np.sqrt(np.mean(y*y))
def peak(y): return np.max(np.abs(y))
def sha(b): return hashlib.sha256(b).hexdigest()
def ramp(t):
    t=np.clip(t,0,1)
    return t*t*(3-2*t)
def fade(x,a,r):
    for t,z in ((a,x),(r,x[::-1])):
        m=min(len(x),max(2,n(t)))
        z[:m]*=ramp(np.linspace(0,1,m))
    return x
def bp(x,lo,hi,order=3):
    return sg.sosfilt(sg.butter(order,[lo,hi],btype='bandpass',fs=S,output='sos'),x)
@lru_cache(None)
def lookup(key):
    matches=[v for k,v in FILES.items() if str(key)==k or (isinstance(key,str) and key in k)]
    if len(matches)!=1: raise KeyError(key)
    path,meta=matches[0]
    if not meta['license'].lower().startswith(('cc0','us gov public domain','public domain')):
        raise ValueError(path)
    return path,meta

class Mix:
    def __init__(self,name,lo,hi):
        self.name=name
        self.x=np.zeros(NAMES[name][0])
        self.lo,self.hi=lo,hi
        self.rows=[]
        self.power={}
    def rec(self,at,key,start,rate,dur,lo,hi,gain,a=.00055,r=None,tau=None,role=''):
        """Onsets on output clock, source in-point before resampling. No cycling."""
        frames=n(dur)
        speed=Fraction(str(rate)).limit_denominator(1000)
        count=math.ceil(frames*speed)
        path,_=lookup(key)
        raw,sr=sf.read(path,start=n(start),frames=count,always_2d=True)
        if sr!=S or len(raw)!=count or peak(raw)>=.999:
            raise ValueError((key,start,rate,dur,len(raw),count,peak(raw)))
        y=sg.resample_poly(raw.mean(axis=1),speed.denominator,speed.numerator,window=('kaiser',9))[:frames]
        y=bp(y,lo,hi)
        r=min(dur*.42,.31) if r is None else r
        fade(y,a,r)
        y*=gain/peak(y)
        if tau: y*=np.exp(-np.arange(frames)/(S*tau))
        self.rows.append((role,at,key,n(start)/S,(n(start)+count)/S,rate,dur,lo,hi,gain,a,r,tau))
        if role=='IR': return y
        i=n(at)
        if i+frames>len(self.x): raise ValueError((key,at,dur))
        self.x[i:i+frames]+=y
        self.power[key]=self.power.get(key,0)+float(np.sum(y*y))
    def space(self,delay,key,start,rate,dur,lo,hi,wet):
        # A recorded decay drives the entire send. Broad magnitude smoothing
        # reduces resonant buildup without constructing an artificial tail.
        h=self.rec(delay,key,start,rate,dur,lo,hi,1,.002,dur*.26,role='IR')
        from scipy.ndimage import gaussian_filter1d
        H=np.fft.rfft(h)
        p=gaussian_filter1d(abs(H)**2,sigma=75*dur)
        h=np.fft.irfft(H/(p+.003*p.max())**.36,len(h))
        fade(h,.002,dur*.22)
        out=sg.fftconvolve(bp(self.x,lo,hi,2),h)[:len(self.x)-n(delay)]
        self.x[n(delay):]+=out*(rms(self.x)/rms(out))*amp(wet)
        self.room=(delay,wet)
    def master(self,drive=1):
        x=bp(self.x,self.lo,self.hi,4)
        # Mild knee only at the loudest crests. No added oscillators or noise.
        x=np.tanh(x*(drive/peak(x)))
        x=bp(x,self.lo*.78,min(self.hi*1.22,21000),2)
        w=fade(np.ones_like(x),.000105,.32 if len(x)<150000 else .49)
        w[-48:]=0
        x=w*(x-np.sum(x*w)/w.sum())
        y=np.rint(x*amp(-1.25)*32768/peak(x)).astype(np.int64)
        # Distribute sub-LSB rounding residual, avoiding fades and peaks.
        diff=int(y.sum())
        rng=np.random.default_rng(SEED+list(NAMES).index(self.name))
        ids=rng.choice(np.flatnonzero((abs(y)>80)&(abs(y)<26000)),abs(diff),replace=False)
        y[ids]-=np.sign(diff)
        assert y.sum()==0 and peak(y)<32767
        self.drive=drive
        self.pcm=y.astype('<i2')
        return self

def tear():
    m=Mix('boss_death_tear',29,13700)
    e=m.rec
    # Opening split, dry leading edge, steel chattering down the length of the ship.
    e(0,812592,.0005,.56,.249,310,10500,.83,.00015,.09,.095)
    e(0,340598,.469,.61,.89,90,11600,.96,.00022,.25)
    e(0,335976,0,.47,2.16,42,3300,1.23,.00016,.64,1.14)
    e(.006,487143,20.856,.49,.72,76,6800,.57,.002,.18)
    e(.012,675793,1.154,.69,1.51,35,2600,.78,.009,.66,.53)
    e(.028,218888,1.034,.52,1.14,30,1150,.85)
    e(.115,451708,1.267,.31,1.96,132,4550,.53,.036,.54)
    e(.294,878048,2.69,.35,2.39,89,850,.139,.29,.72)
    e(.579,675850,15.845,.57,1.17,85,4900,.41,.009,.44,.68)
    e(.734,703248,.17,.46,1.59,48,5100,.59,.008,.58,.83)
    e(.77,675793,14.871,.55,1.35,31,870,.67,.012,.57,1)
    e(1.017,429130,.672,.39,.93,106,2900,.20,.021,.31)
    e(1.306,487143,8.00,.44,1.46,68,4700,.68,.018,.53,.76)
    e(1.373,406197,.318,.56,2.42,29,2350,.79,.003,.68)
    e(1.485,483166,1.86,.29,.63,169,1420,.067,.085,.23)
    e(1.759,451708,18.43,.37,1.76,148,3200,.35,.065,.54)
    e(2.03,453383,20.02,.43,1.28,520,8100,.215,.005,.34)
    e(2.186,675256,4.746,.51,1.17,40,3200,.71,.022,.31,.72)
    e(2.524,675850,.683,.4,1.27,102,4650,.52,.066,.59)
    e(2.701,340598,2.775,.44,1.69,59,4700,.74)
    e(2.738,703247,.112,.55,1.94,36,6100,.75,.012,.63)
    e(2.811,675793,2.008,.71,1.68,31,1400,.8,.019,.57,.64)
    # A trickle under the plates, then water close to the microphone.
    e(1.925,760050,12.93,.46,2.868,95,5400,.45,.93,.98)
    e(2.78,523022,3.39,.68,2.009,135,10900,.57,.36,.84)
    e(2.969,178734,3.497,.86,1.68,450,12000,.32,.153,.93)
    e(3.043,'bubbles',16.998,1.29,1.726,78,1640,.34,.19,.89)
    e(3.418,487143,20.861,.39,1.25,92,1810,.21,.012,.67)
    m.space(.027,406197,.656,.65,1.53,70,4900,-12.8)
    return m.master(.74)


def cookoff():
    m=Mix('boss_death_cookoff',27,14200)
    e=m.rec
    e(0,453383,20.029,.72,.57,330,7200,.19,.006,.25)
    e(.05,438534,2.12,.74,.8,39,2900,.9,.001,.39,.51)
    e(.047,406197,.323,.69,1.16,44,2300,.68,.001,.43,.49)
    e(.054,486037,21.467,.81,.58,91,5300,.46,.0003,.22,.27)
    e(.069,675793,1.151,.66,.69,33,1320,.59,.008,.31,.43)
    e(.236,703248,.149,.83,.92,190,7300,.27,.003,.32)
    e(.763,486037,7.04,.7,.92,44,4200,.84,.001,.38,.4)
    e(.771,340598,2.776,.65,1.01,80,4200,.53)
    e(.782,685417,2.99,1.25,.42,42,180,.23,.021,.23,.25)
    e(.985,438534,20.832,.93,.37,73,2600,.32,.003,.19,.19)
    e(1.347,438534,7.02,.61,.83,34,2900,.85,.002,.35,.44)
    e(1.348,336009,.02055,.78,.56,94,9400,.83,.00008,.22)
    e(1.354,675793,14.886,.82,.8,40,1450,.63,.01,.29,.42)
    e(1.52,703247,.144,.84,1.06,137,6650,.45,.002,.41)
    e(1.78,453383,21.926,.65,.85,460,9900,.24,.01,.31)
    e(2.129,486037,13.698,.79,.85,53,7100,.74,.00042,.37,.36)
    e(2.142,218888,1.033,.65,.76,38,1600,.71)
    e(2.171,438534,15.16,.83,.66,63,2800,.47,.001,.35,.38)
    e(2.466,340598,.466,.87,.62,157,6050,.35)
    e(2.823,438534,8.856,.76,.68,35,2500,.72,.001,.31,.43)
    e(2.832,486037,1.779,.87,.5,88,7500,.58,.00033,.27,.29)
    e(2.847,675793,2.018,.6,.53,32,1280,.52,.005,.23,.39)
    e(3.09,703248,.484,.63,.78,75,6900,.32)
    e(3.418,438534,19.432,.94,.48,63,3400,.58,.002,.24,.27)
    e(3.412,406197,.557,.82,.68,76,4600,.47,.006,.26,.37)
    e(3.49,486037,15.203,1.12,.35,118,7900,.37,.0003,.17,.19)
    # Exhaust has distinct vents and gaps. Avoid the clipped steam chuffs.
    e(.42,'Artemis',13.92,.78,3.84,105,5900,.51,.51,.47)
    e(.734,'Boiler',1.977,.69,1.32,540,8400,.245,.091,.49)
    e(1.39,'Steam_engine',32.4,.59,.435,750,9800,.25,.009,.22)
    e(2.183,'Steam_engine',35.898,.71,.81,650,9100,.235,.027,.41)
    e(2.911,'Artemis',18.31,1.09,1.76,225,8800,.4,.22,.72)
    # Final magazine, broader and closer, followed by falling iron.
    e(3.929,336009,.02054,.59,1.22,68,11800,1.24,.00009,.56)
    e(3.93,438534,24.925,.54,1.249,31,3900,1.04,.002,.53,.68)
    e(3.943,486037,8.761,.65,1.23,45,6800,.91,.003,.57,.54)
    e(3.958,675793,1.157,.58,1.19,34,1420,.85,.016,.55,.56)
    e(3.947,869468,.009,.93,.31,36,220,.18,.013,.21,.25)
    e(3.973,458015,.872,.69,1.22,46,3260,.68,.024,.39,.91)
    e(4.104,505113,1.654,.68,1.076,76,2900,.47,.05,.47,.93)
    e(4.047,703247,.254,.75,1.14,118,7800,.41,.014,.46,.59)
    e(4.34,340598,3.632,.66,.811,142,6400,.24,.003,.38)
    m.space(.033,406197,.704,.81,1.15,112,4500,-15)
    return m.master(.92)

def implosion():
    m=Mix('boss_death_implosion',23,2580)
    e=m.rec
    e(0,610933,15.9366,.32,.22,180,3700,.47,.00025,.078)
    e(.004,'Ice-Calv',17.979,.66,.41,57,2200,.41,.003,.16)
    e(.036,451708,10.802,.28,.224,108,1640,.43,.014,.091)
    e(.092,340598,.47,.46,.163,193,2040,.32,.001,.071,.14)
    e(.121,610933,15.287,.43,.145,390,2600,.33,.001,.06)
    e(.048,878048,1.497,.34,.23,98,760,.072,.049,.056)
    # Collapse: the hammer head and frame carry the edge, the water carries the mass.
    e(.248,'Pile',1.041,.68,.79,70,2630,1.17,.001,.32,.36)
    e(.257,877023,0,1.08,1.29,32,1550,1.08,.00032,.47,.72)
    e(.258,147879,0,1.16,.41,29,176,.59,.0008,.21,.201)
    e(.263,406197,.321,.68,1.19,38,780,.86,.002,.48,.38)
    e(.269,159402,.226,.75,1.77,78,525,.74,.006,.56,.51)
    e(.276,675793,1.151,.56,.96,43,594,.71,.015,.48,.4)
    e(.278,'Quake',14.56,3.73,.714,24,123,.46,.031,.29,.35)
    e(.303,'Ice-Calv',23.966,.79,1.37,86,1340,.46,.054,.44,.56)
    e(.332,519008,.012,.55,1.46,131,1440,.26,.017,.67,.5)
    # Two short pressure returns, distinct underwater recordings and depths.
    e(.947,324924,.388,.89,.68,31,558,.73,.004,.31,.29)
    e(.948,'Pile',5.043,.57,.54,64,890,.53,.003,.27,.28)
    e(.965,147879,.131,1.38,.37,32,159,.33,.011,.22,.21)
    e(.969,'Quake',15.82,3.1,.56,24,111,.24,.026,.24,.29)
    e(1.012,877023,.427,.77,1.12,47,490,.32,.039,.54,.66)
    e(1.634,147879,.002,.86,.55,25,149,.25,.012,.27,.24)
    e(1.639,324924,.39,.694,.92,29,402,.49,.009,.43,.44)
    e(1.655,'Ice-Calv',11.422,.65,1.38,50,690,.365,.018,.54,.56)
    e(1.68,'Quake',26.03,3.48,.68,27,109,.18,.029,.28,.36)
    # In the wash, the irregular ice and water motion replace the impulses.
    e(.31,'bubbles',25.39,1.17,4.46,83,1570,.33,.19,1.41,1.92)
    e(.681,'Quiet-AWI',2.21,.76,4.09,49,1100,.108,.26,1.52,2.15)
    e(1.438,'Ice-Calv',21.595,.71,3.339,45,690,.218,.17,1.27,1.54)
    e(1.773,877023,.728,.82,2.984,52,568,.169,.14,1.13,1.39)
    e(2.265,'bubbles',8.04,.93,2.45,121,1230,.09,.18,1.08,1.38)
    m.space(.043,'Ice-Calv',18.22,.75,1.89,46,1040,-11.9)
    return m.master(1.14)




def penetrate():
    m=Mix('railgun_ap_penetrate',33,16900)
    e=m.rec
    e(0,336009,.020535,.93,.608,73,15900,1.51,.000063,.29)
    e(0,438510,13.816,1.27,.321,360,13500,.53,.00021,.14,.122)
    e(0,721072,.823,.89,1.48,43,6300,.89,.00027,.61,.364)
    e(.00035,812592,.00089,.68,.207,185,14000,.91,.00011,.076,.103)
    e(.0013,675951,1.621,.51,.673,270,8100,.48,.00027,.31,.174)
    e(.003,218888,1.036,.77,.901,44,4300,1.12,.00063,.34,.41)
    e(.006,487143,16.641,.68,.762,115,7700,.67,.004,.34,.265)
    e(.011,340598,2.778,.72,.968,102,6500,.77,.00047,.34,.32)
    e(.039,675850,15.846,.79,.741,347,7900,.35,.004,.29,.33)
    # Interior strikes and gas jet.
    e(.122,406197,.322,.73,1.921,41,2600,1.12,.001,.63,.52)
    e(.126,675793,1.157,.75,.54,36,1900,.77,.004,.24,.25)
    e(.147,675256,4.751,.79,.61,86,5600,.56,.008,.27,.33)
    e(.279,335976,0,.54,2.08,41,2310,.89,.00038,.72,.88)
    e(.284,675793,14.879,.66,.61,34,1040,.64,.012,.28,.31)
    e(.298,487143,20.859,.65,.63,155,3900,.42,.014,.29,.31)
    e(.104,582631,.123,1.45,.079,1570,11600,.167,.001,.041)
    e(.146,'Can_of',6.615,1.28,.46,820,9100,.24,.006,.18,.24)
    e(.163,750166,.411,.48,.759,480,8700,.287,.011,.37,.367)
    # Let the steel retain its own ring after the jet.
    e(.385,703247,.408,.68,1.848,122,5550,.407,.024,.58,.723)
    e(.508,812592,.155,.63,.56,230,6400,.224,.002,.26)
    e(.764,453383,20.035,.66,1.512,430,8800,.163,.013,.61,.57)
    e(1.132,340598,3.632,.68,1.216,125,5650,.112,.003,.5)
    m.space(.017,406197,.639,.72,1.36,91,5600,-11.4)
    return m.master(.91)

def airburst():
    m=Mix('railgun_flak_airburst',55,17700)
    e=m.rec
    e(0,336009,.02056,1.15,.46,78,16700,2.16,.000063,.22,.154)
    e(0,721072,.82342,1.12,.639,60,9200,1.09,.00025,.29,.194)
    e(0,486037,21.468,1.26,.55,89,14400,.98,.000083,.23,.147)
    e(.001,486037,13.699,1.07,.643,91,11200,.73,.0004,.34,.191)
    e(.004,438510,9.79,1.51,.249,260,14100,.58,.00038,.12,.095)
    e(.008,438534,2.122,1.04,.503,69,3600,.76,.001,.25,.201)
    # Stray fragments, short enough to omit the rhythmic train on the tapes.
    e(.021,675953,11.037,1.38,.069,1120,13500,.249,.00041,.043)
    e(.032,438858,14.307,1.23,.481,260,8900,.425,.008,.23,.24)
    e(.048,675600,.018,1.56,.079,880,14700,.245,.001,.043)
    e(.071,438510,17.593,1.12,.338,580,9900,.304,.002,.22,.18)
    e(.095,675953,1.645,1.02,.09,1220,11300,.16,.002,.074)
    e(.132,675600,.721,1.31,.086,1070,12300,.159,.004,.048)
    e(.16,438858,4.911,.91,.574,437,7800,.305,.011,.33,.273)
    e(.179,675953,12.71,1.53,.071,820,12800,.132,.002,.06)
    e(.211,675600,1.719,.89,.23,750,7900,.089,.023,.13)
    e(.287,438510,13.938,1.22,.378,590,8600,.155,.035,.18,.214)
    e(.36,675953,5.725,1.16,.143,970,10900,.071,.006,.082)
    e(.429,675600,1.809,1.28,.335,640,7500,.096,.023,.18)
    # Outdoor decay only. Start the roll behind the expanding front.
    e(.156,534023,2.286,.97,2.034,75,4450,.55,.1,.53,.87)
    e(.269,505113,1.887,1.08,1.919,93,3850,.55,.066,.5,.96)
    e(.456,458015,1.451,.81,1.722,80,2370,.31,.116,.51,.93)
    m.space(.072,505113,2.82,1.12,.868,121,3590,-18.3)
    return m.master(1.56)

def shred():
    m=Mix('railgun_flak_shred',68,17400)
    e=m.rec
    # Output time, reel, exact take head, speed, length, HP, LP, peak trim.
    hits=[
     (0,675951,1.62131,1.08,.17,480,14200,.89),
     (.002,812592,.00077,1.19,.116,195,15800,.92),
     (.014,438510,17.593,1.24,.141,106,10300,.76),
     (.037,675951,8.4476,1.32,.105,570,15100,.54),
     (.049,675600,.019,1.52,.074,1120,14100,.39),
     (.081,675256,4.758,1.36,.185,172,9200,.74),
     (.092,675951,21.761,.91,.183,410,11300,.64),
     (.133,675951,5.348,1.55,.092,610,15800,.47),
     (.153,592388,.006,1.24,.157,330,16400,.63),
     (.159,675953,12.7097,1.39,.099,860,13900,.37),
     (.178,675951,12.8811,1.17,.109,617,16100,.51),
     (.233,438510,9.7902,1.09,.158,119,9100,.81),
     (.241,675951,2.8412,.85,.206,390,11400,.62),
     (.272,675256,6.956,.94,.249,132,8900,.85),
     (.313,675951,17.0259,1.45,.095,610,14300,.45),
     (.328,812592,.154,.88,.303,217,12800,.66),
     (.371,675951,25.6862,1.62,.103,760,15000,.51),
     (.392,675600,.928,1.14,.091,710,12800,.336),
     (.456,675951,11.0666,1.02,.144,432,12200,.58),
     (.469,592388,.848,1.34,.189,270,16100,.51),
     (.507,675951,23.9348,1.26,.147,461,13800,.46),
     (.592,675953,11.0371,1.47,.121,510,12700,.358),
     (.657,675951,27.0297,.93,.264,370,10700,.43)]
    assert len(set((h[1],h[2]) for h in hits))==len(hits)==23
    for hit in hits:
        e(*hit,a=.00012 if hit[0]==0 else .00042,r=hit[4]*.47,tau=hit[4]*(.36 if hit[1] in (675951,675600,675953) else .57),role='hit')
    e(.222,218888,1.033,.88,.74,70,4700,1.19,.001,.37,.35)
    e(.268,675850,15.846,.95,.421,201,9600,.47,.003,.19,.24)
    e(.343,592388,.29,.81,.729,269,13900,.41,.017,.32,.308)
    e(.364,750166,.409,.54,1.619,547,9700,.361,.021,.612,1.27)
    e(.408,'Air_duster_short',1.047,.71,.56,1220,14300,.187,.002,.29,.33)
    e(.51,438858,22.076,1.49,1.316,206,5470,.223,.125,.672,.75)
    e(.583,703248,.476,1.04,1.569,210,6300,.273,.011,.43,.75)
    e(.717,453383,20.023,1.08,1.479,356,9900,.197,.009,.34,1.12)
    e(1.056,592388,1.572,1.21,.775,460,12500,.073,.048,.33,.51)
    m.space(.008,340598,3.046,1.25,.414,215,7210,-16.8)
    return m.master(.83)

RECIPES=(tear,cookoff,implosion,penetrate,airburst,shred)





def wav_header(frames):
    return struct.pack('<4sI4s4sIHHIIHH4sI',b'RIFF',36+2*frames,b'WAVE',b'fmt ',16,1,1,S,2*S,2,16,b'data',2*frames)

def encode(m):
    return wav_header(len(m.pcm))+m.pcm.tobytes()

def rights(key):
    label=lookup(key)[1]['license']
    if label.startswith('CC0'): return 'CC0'
    if key=='Artemis': return 'NASA PD'
    if label.endswith('(NOAA)'): return 'NOAA PD'
    return 'Other PD'

def metrics(m,blob):
    frames=NAMES[m.name][0]
    if blob[:44]!=wav_header(frames) or len(blob)!=44+2*frames:
        raise ValueError(m.name+' failed canonical header or data length')
    pcm=np.frombuffer(blob[44:],'<i2')
    x=pcm/32768.
    pk=db(peak(x))
    rr=db(rms(x))
    tail=db(rms(x[-4800:]))
    clips=int(np.count_nonzero((pcm==32767)|(pcm==-32768)))
    edges=[0,25,60,160,600,2500,8000,24000]
    p=abs(np.fft.rfft(x))**2
    p[1:-1]*=2
    b=np.histogram(np.fft.rfftfreq(len(x),1/S),edges,weights=p)[0]
    ratios={f'{lo}-{hi}':round(float(v/p.sum()),8) for lo,hi,v in zip(edges,edges[1:],b)}
    # Require a persistent spectral line to be strong in every overlapping frame.
    window=np.lib.stride_tricks.sliding_window_view
    W=window(x,12000)[::2400]
    P=abs(np.fft.rfft(W*np.hanning(12000),axis=1))**2
    R=P/np.maximum(1e-20,P.sum(axis=1,keepdims=True))
    R[np.sqrt(np.mean(W**2,axis=1))<amp(-50)]=0
    line=float(window(R,7,axis=0).min(axis=2).max())
    t90=float(np.argmax(abs(x)>=.9*peak(x))/48)
    if not (-1.5<=pk<=-1 and not clips and abs(x.mean())<1e-4 and tail< -50
            and pcm[0]==pcm[-1]==0 and pcm.sum()==0 and line<.25
            and (m.name!='railgun_flak_airburst' or t90<2)):
        raise ValueError((m.name,pk,clips,x.mean(),tail,line,t90))
    fraction={k:round(sum(v for i,v in m.power.items() if rights(i)==k)/sum(m.power.values()),7)
              for k in ('CC0','NOAA PD','NASA PD','Other PD')}
    if fraction['Other PD']>.05: raise ValueError('Source mix outside requested range')
    return dict(frames=frames,duration_s=frames/S,sample_rate_hz=S,channels=1,bits_per_sample=16,
                encoding='signed PCM little-endian',header_bytes=44,canonical_riff=True,
                peak_dbfs=round(pk,5),rms_dbfs=round(rr,5),integrated_lufs=round(float(METER.integrated_loudness(x)),5),
                crest_db=round(pk-rr,5),dc_offset=float(x.mean()),clipped_samples=clips,
                first_pcm=int(pcm[0]),last_pcm=int(pcm[-1]),tail_100ms_rms_dbfs=round(tail,5),
                first_90pct_peak_ms=round(t90,4),peak_time_s=round(float(abs(x).argmax()/S),6),
                band_energy_ratios_hz=ratios,largest_persistent_bin_fraction=round(line,6),
                tonal_dominance_detected=False,unique_sources=len(set(row[2] for row in m.rows)),
                recorded_layers=len(m.rows)-1,recorded_decay_irs=1,generated_sound_layers=0,
                isolated_layer_energy_by_license=fraction,sha256=sha(blob),passed=True)

def notes(mixes,stats,keys):
    lines=['# K-99B  /  Combat and loss  ·  v0.0.53','',
    'Six mono audition masters for Undertow. All direct audio and all convolution kernels come from the local recordings. No generated tones, pitch sweeps, noise beds, synthetic sub layers or synthesized reverbs were mixed in. The three user masters and the previous versions are listening and measurement references only.',
    '', '## Reproduction','',
    'From the Undertow root in PowerShell, use the supplied environment. The optional survey prints source duration, near-full-scale sample count, six band percentages and ranked onset candidates in milliseconds with their local peak dBFS. The default build makes two independent renders. Verification rebuilds in memory and checks the six files and reports without writing.','',
    '~~~powershell',
    r"$py = 'python'",
    r"$script = 'audio\k99b_audition\codex63_combat_v053\build_realistic_combat_v053.py'",
    '& $py $script --inspect','& $py $script','& $py $script --verify','~~~','',
    '## Edit and measurement conventions','',
    '- The pre-edit pass ranked 4 ms and 38 ms energy against the preceding 50 ms, then measured local peak, spectral centroid and the full-take spectrum. The short attack edits were refined at sample resolution. The rifle slate, sync beep near 14.79 s on 675850 and overloaded glass break near 16.83 s on 610933 were excluded. Each used source window must remain below 0.999 full scale in every channel.',
    '- Mono fold-down precedes Kaiser polyphase resampling. Rate is relative to real time. In and out are seconds on the local 48 kHz WAV clock, rounded to six decimals with the out-point exclusive. Duration, attack, release and exponential time constant are on the output clock. The attack and release use cubic smoothstep. Gain is the layer peak before exponential attenuation. HP and LP are the third-order Butterworth bandpass edges in Hz.',
    '- The IR row gives the recorded decay, with the output position used as predelay. The impulse responses use the recorded tails to suggest the space. No measured ship response was available. Partial spectral whitening uses 75 Hz Gaussian power smoothing. A second-order bandpass at the IR edges feeds linear convolution. The wet level is relative to dry RMS.',
    '- Mastering uses a fourth-order Butterworth bandpass, peak-normalized tanh with the stated drive, then a second-order cleanup at 0.78 times the lower and 1.22 times the upper edge, capped at 21 kHz. The opening ramp is five samples. The final 490 ms for death or 320 ms for combat taper to a silent last millisecond. A weighted mean correction precedes normalization to -1.25 dBFS. Seed 990053 distributes integer rounding residuals by one count to give a zero PCM sum.',
    '- Source percentages sum the separate dry layer energies before summing or mastering. They are a reproducible proxy, not perceptual percentages. All six use recorded sources exclusively. The manifest labels the water bubbles, steam, boiler and compressed air as public domain without a government attribution. They are counted separately. The NASA pad recording is classified by its manifest title and description.',
    '- The tonal test checks for a fixed 4 Hz bin holding at least 25% of power across seven consecutive 250 ms Hann windows, with 50 ms hops above -50 dBFS. It screens for a dominant steady tone. Provenance and the signal path establish what generated the audio. Band ratios use one-sided power over the full file. LUFS is integrated BS.1770 via pyloudnorm.','']
    for m in mixes:
        q=stats[m.name+'.wav']
        lines += ['## '+NAMES[m.name][1]+'  /  `'+m.name+'.wav`','',NAMES[m.name][2],'',
                  f'{len(m.rows)-1} layers from {q["unique_sources"]} files including the IR. Convolution return {m.room[1]:g} dB. Master passband {m.lo}–{m.hi} Hz with {m.drive:g} drive.','',
                  'Dry energy by source rights  ·  '+'  ·  '.join(f'{k} {100*v:.2f}%' for k,v in q['isolated_layer_energy_by_license'].items() if v),'',
                  '| Part | At s | Source | In s | Out s | Rate | Dur s | HP–LP Hz | Gain | Attack ms | Release ms | Decay s |',
                  '|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|']
        for role,at,key,start,end,rate,dur,lo,hi,g,a,r,tau in sorted(m.rows,key=lambda row:(row[0]=='IR',row[1])):
            lines.append(f'| {role or "dry"} | {at:g} | {key} | {start:.6f} | {end:.6f} | {rate:g} | {dur:g} | {lo}–{hi} | {g:g} | {n(a)/48:.3f} | {n(r)/48:.3f} | {tau or "–"} |')
        lines.append('')
    lines+=['## Source ledger','',
            'Source names, credits, URLs and rights are from the supplied manifests. A is `realistic_refs/combat_v053/wav48`. B is `realistic_refs/wav48`. The links are for attribution only. No downloads are needed.','',
            '| Key | Library | Local WAV | Credit and link | Manifest rights |','|---|---|---|---|---|']
    for k in keys:
        path,meta=lookup(k)
        title=meta['title'].replace('|','/').replace('[','(').replace(']',')')
        link=meta['source'].split('?utm_source=')[0]
        lines.append(f'| {k} | {"A" if path.parent.parent.name=="combat_v053" else "B"} | `{path.name}` | [{title}](<{link}>) | {meta["license"]} |')
    return '\n'.join(lines)+'\n'


def audition(mixes,stats):
    rows=[]
    for i,m in enumerate(mixes):
        name=m.name+'.wav'
        q=stats[name]
        old,s=sf.read(ROOT/'rejected_synth_v053'/name)
        assert old.ndim==1 and s==S and len(old)==len(m.pcm)
        lu=[float(METER.integrated_loudness(old)),q['integrated_lufs']]
        cards=[]
        for j,x in enumerate((old,m.pcm/32768)):
            bars=''.join(f'M{2*k+1} {28-h}v{2*h}' for k,seg in enumerate(np.array_split(x,180))
                         for h in [max(1,round(26*(peak(seg)/peak(x))**.65))])
            label=['A · Original','B · Field mix'][j]
            url=['../rejected_synth_v053/','./'][j]+name
            cards.append(f"""<div class="take {'new' if j else ''}" data-trim="{amp(min(lu)-lu[j]):.8f}">
<button aria-label="Play {NAMES[m.name][1]} {label}"><i></i>{label}<small>{lu[j]:.1f} LUFS</small></button>
<div class="wave"><svg viewBox="0 0 360 56" preserveAspectRatio="none" aria-hidden="true"><path d="{bars}"/></svg><b></b>
<input type="range" min="0" max="{q['duration_s']}" value="0" step="0.001" aria-label="Seek {label} {NAMES[m.name][1]}"></div>
<audio src="{url}" preload="auto"></audio></div>""")
        rows.append(f"""<article><div class="cue"><em>0{i+1} &nbsp;/&nbsp; {q['duration_s']:.2f} s</em>
<h2>{NAMES[m.name][1]}</h2><code>{name}</code></div>{''.join(cards)}</article>""")
    return r"""<!doctype html>
<html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Undertow · K-99B combat audition</title>
<style>
*{box-sizing:border-box}body{margin:0;background:#0a1218;color:#ebf2f5;font:15px/1.5 system-ui,sans-serif}
main{max-width:1190px;margin:auto;padding:42px 28px}header{display:flex;justify-content:space-between;align-items:flex-end;gap:16px;flex-wrap:wrap}
em,small,code,footer,output{font:12px/1.5 ui-monospace,Consolas,monospace;color:#9aafbd}
em{letter-spacing:.1em;color:#7cd9ce}h1{font-size:clamp(26px,4vw,42px);letter-spacing:-.045em;margin:3px 0}
h2{font-size:18px;letter-spacing:-.02em;margin:3px 0}p{color:#abc0cc;margin:4px 0 18px}a{color:#80e1d1}
nav{position:sticky;top:0;background:#0a1218f7;border:1px solid #29414e;border-radius:10px;display:flex;align-items:center;gap:15px;flex-wrap:wrap;padding:12px 16px;z-index:3}
button{cursor:pointer;background:#1b303d;border:1px solid #395261;border-radius:6px;color:inherit;padding:7px 13px;font:inherit;font-weight:600}
label{display:flex;align-items:center;gap:7px;font-size:14px}input{accent-color:#6fe0cd}#vol{width:105px}output{margin-left:auto;color:#9ce4d9}
article{display:grid;grid-template-columns:minmax(242px,.85fr) 1fr 1fr;gap:16px;align-items:center;padding:16px 0;border-bottom:1px solid #253944}
.take{--ink:#d4b995;border:1px solid #293d48;border-radius:9px;overflow:hidden;background:#101f28;color:var(--ink)}
.new{--ink:#79ded0}.take button{display:flex;gap:9px;align-items:center;width:100%;border:none;background:none;padding:9px 14px 5px}
.take small{margin-left:auto;color:inherit;opacity:.87}.take:hover,.active{border-color:var(--ink)}.active{background:#1a323d}
i{display:block;border:6px solid transparent;border-left:9px solid;width:0;height:0}.active i{width:9px;height:12px;border:solid;border-width:0 3px;margin-right:6px}
.wave{height:51px;position:relative;margin:3px 14px 10px}.wave>*{position:absolute;inset:0;display:block;height:100%;width:100%;margin:0}
svg{stroke:currentColor;stroke-width:1.25;opacity:.73}.active svg{opacity:1}.wave b{width:0;background:#ffffff12;border-right:2px solid #fff;visibility:hidden}
.wave input{opacity:0;cursor:crosshair}.wave:focus-within,button:focus-visible{outline:2px solid #fff;outline-offset:-2px}
footer{display:flex;flex-wrap:wrap;gap:18px;padding:17px 0}footer a:first-of-type{margin-left:auto}
@media(max-width:830px){article{grid-template-columns:1fr 1fr;gap:9px}.cue{grid-column:1/-1}main{padding:19px 14px}.cue h2{display:inline;margin-left:8px}code{display:block}.take button{font-size:13px;padding:9px;flex-wrap:wrap}.take small{font-size:10px}nav{gap:10px;padding:9px}output{margin-left:0}}
@media(max-width:470px){.take small{width:100%;text-align:left}.wave{margin:2px 8px 8px}#vol{width:76px}nav{font-size:13px}output{width:100%}}
</style><main><header><div><em>UNDERTOW &nbsp; / &nbsp; K-99B &nbsp; / &nbsp; v0.0.53</em><h1>Combat &amp; hull loss</h1></div>
<em>6 CUES &nbsp; · &nbsp; MONO &nbsp; · &nbsp; 48 kHz &nbsp; · &nbsp; PCM 16</em></header>
<p>A plays the old synth pass. B plays the new field mix. Scrub either waveform to seek. Press A or B to switch at the same moment. Space pauses or resumes.</p>
<nav><button id="stop">Stop</button><label><input id="match" type="checkbox" checked>Match loudness</label>
<label>Level <input type="range" id="vol" min="0" max="1" step=".01" value=".65"></label>
<output aria-live="polite">Ready</output></nav>
""" + '\n'.join(rows) + r"""
<footer><span>Matching attenuates the louder take in each pair. Readouts show original LUFS.</span>
<a href="./SOURCES_AND_MIX_NOTES.md">Mix notes</a><a href="./verification.json">Verification</a></footer></main>
<script>
const all=[...document.querySelectorAll('.take')], statusLine=document.querySelector('output'),
match=document.querySelector('#match'),vol=document.querySelector('#vol');
let current=null, token=0;
const audioOf=el=>el.querySelector('audio');
function levels(){for(const el of all) audioOf(el).volume=Number(vol.value)*(match.checked?Number(el.dataset.trim):1)}
function draw(el){
 const a=audioOf(el),slider=el.querySelector('input'),line=el.querySelector('b');
 slider.value=a.currentTime;line.style.width=(100*a.currentTime/slider.max)+'%';
 line.style.visibility=a.currentTime>0?'visible':'hidden';
}
function animate(el,id){if(id!==token)return;draw(el);if(!audioOf(el).paused)requestAnimationFrame(()=>animate(el,id))}
function stop(clear=true){
 token++;if(current){const a=audioOf(current);a.pause();current.classList.remove('active');
 if(clear){a.currentTime=0;draw(current);current=null}}
 statusLine.textContent=clear?'Ready':'Paused';
}
async function play(el,t=0){
 stop();current=el;const a=audioOf(el),id=token;
 try{levels();a.currentTime=t;await a.play();if(id!==token)return;
 el.classList.add('active');statusLine.textContent=el.parentNode.querySelector('h2').textContent+' / '+(el.classList.contains('new')?'B':'A');
 animate(el,id)}catch(e){if(id===token)statusLine.textContent='Cannot play '+a.getAttribute('src')}
}
for(const el of all){
 const a=audioOf(el),slider=el.querySelector('input');
 el.querySelector('button').onclick=()=>current===el&&!a.paused?stop(false):play(el,current===el?a.currentTime:0);
 slider.oninput=()=>{const t=Number(slider.value);if(current!==el){stop();current=el}a.currentTime=t;draw(el)};
 slider.onchange=()=>{if(a.paused)play(el,Number(slider.value))};
 a.onended=()=>{if(current===el)stop()};
}
document.querySelector('#stop').onclick=()=>stop();vol.oninput=match.onchange=levels;levels();
document.addEventListener('keydown',e=>{
 if(e.metaKey||e.ctrlKey||e.altKey||e.repeat)return;
 const key=e.key.toLowerCase();
 if(key==='escape')stop();
 if(key===' '&&current&&e.target.tagName!=='INPUT'){
 e.preventDefault();const a=audioOf(current);a.paused?play(current,a.currentTime):stop(false)}
 if(key==='a'||key==='b'){
 const row=(current||all[0]).parentNode;
 play(row.querySelectorAll('.take')[key==='b'?1:0],current?audioOf(current).currentTime:0)}
});
</script></html>
"""


def run(verify):
    mixes=[fn() for fn in RECIPES]
    keys=sorted({row[2] for m in mixes for row in m.rows},key=str)
    stats={}
    hashes={}
    rendered={}
    for m,fn in zip(mixes,RECIPES):
        name=m.name+'.wav'
        path=OUT/name
        blob=encode(m)
        again=encode(fn())
        if again!=blob: raise RuntimeError('Rebuild differs '+name)
        if verify and path.read_bytes()!=blob: raise RuntimeError('Disk WAV differs '+name)
        rendered[name]=blob
        hashes[name]=sha(again)
        stats[name]=metrics(m,path.read_bytes() if verify else blob)
        q=stats[name]
        print(f"{name:27} {q['frames']:6}  peak {q['peak_dbfs']:.3f}  RMS {q['rms_dbfs']:.2f}  LUFS {q['integrated_lufs']:.2f}  crest {q['crest_db']:.2f}  tail {q['tail_100ms_rms_dbfs']:.2f}  DC {q['dc_offset']}  clips {q['clipped_samples']}  {q['sha256']}",flush=True)
    report=dict(seed=SEED,sample_rate_hz=S,source_files=len(keys),
                source_ledger={str(k):dict(filename=lookup(k)[0].name,rights=rights(k),sha256=sha(lookup(k)[0].read_bytes())) for k in keys},
                deterministic_rebuild=dict(byte_identical=True,files_compared=6,second_render_sha256=hashes),
                tonal_screen='Maximum sustained single-bin power fraction across 7 Hann windows of 250 ms at 50 ms hops above -50 dBFS. Fail at 0.25. This test cannot identify provenance.',
                energy_method='Sum of isolated dry layer energies per license divided by total isolated energy. Excludes IR and nonlinear master.',
                files=stats,all_passed=True)
    artifacts={'SOURCES_AND_MIX_NOTES.md':notes(mixes,stats,keys),
               'Combat_V053_Audition.html':audition(mixes,stats),
               'verification.json':json.dumps(report,indent=2,ensure_ascii=False,allow_nan=False)+'\n'}
    rendered.update({k:v.encode('utf-8') for k,v in artifacts.items()})
    for name,content in rendered.items():
        path=OUT/name
        if not verify and (not path.exists() or path.read_bytes()!=content):
            path.write_bytes(content)
        if path.read_bytes()!=content: raise RuntimeError('Saved output differs '+name)
    print(('Verified' if verify else 'Built')+' six masters and three companion files. All six independent re-renders are byte-identical.')

if __name__=='__main__':
    ap=argparse.ArgumentParser(description=__doc__)
    group=ap.add_mutually_exclusive_group()
    group.add_argument('--inspect',action='store_true',help='Survey the 98 source recordings and reference masters')
    group.add_argument('--verify',action='store_true',help='Check disk files against two independent renders, read-only')
    args=ap.parse_args()
    if args.inspect: survey()
    else: run(args.verify)


