from pathlib import Path
import struct,gzip,json
models=Path(__file__).resolve().parents[3]/'dist/Undertow/models'
boats=['Murmur','Scylla','Warden','Maelstrom']
setup=json.loads(next((models/'K99B').glob('*.json')).read_bytes())
def parts(boat,refit=True):
    f=(models/(boat+('.utrefit' if refit else '.utmesh'))).open('rb')
    if f.peek(2)[:2]==b'\x1f\x8b':f=gzip.GzipFile(fileobj=f)
    def read(fmt):return struct.unpack('<'+fmt,f.read(struct.calcsize('<'+fmt)))
    def count():return read('i')[0]
    def string():return f.read(count()).decode()
    assert read('4si')==((b'UTRF' if refit else b'UTMS'),1)
    if refit:assert read('B')==(0,) and string()=='UT_'+boat
    mats={string():read('6fB' if refit else '5f') for _ in range(count())}
    for _ in range(count()):
        name=string()
        lod=read('B')[0] if refit else 0
        center=read('3f')
        if not refit:read('f')
        n=count()
        points=[tuple(a+b for a,b in zip(v,center)) for v in struct.iter_unpack('<3f' if refit else '<6f',f.read(n*(12 if refit else 24)))]
        if refit:f.read(n*20)
        faces={string():read(str(count())+'i') for _ in range(count())}
        if not lod:yield name,points,faces,mats
    assert not f.read()
if __name__=='__main__':
    for b in boats:
        for r in (False,True):
            print(b,r)
            for name,p,faces,mats in parts(b,r):
                if b=='Murmur' and r or name.lower().startswith(('hull','sail','propeller','body','casing')):
                    print(name,len(p),*(tuple(round(f(a),2) for a in zip(*p)) for f in (min,max)),list(faces)[:4])

