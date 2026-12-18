"""UTRF (.utrefit) reader for the fleet boats (numpy). Points are in the UT_Model frame
(metres, +Z bow, +Y up) = the frame SubmarineBattleDamage places ruins/seals in."""
import gzip
import struct
from pathlib import Path

import numpy as np

MODELS = Path(__file__).resolve().parents[3] / 'dist/Undertow/models'
BOATS = ['Murmur', 'Scylla', 'Warden', 'Maelstrom']


def parts(boat):
    f = (MODELS / (boat + '.utrefit')).open('rb')
    if f.peek(2)[:2] == b'\x1f\x8b':
        f = gzip.GzipFile(fileobj=f)
    data = f.read()
    o = [0]

    def read(fmt):
        v = struct.unpack_from('<' + fmt, data, o[0]); o[0] += struct.calcsize('<' + fmt); return v

    def count():
        return read('i')[0]

    def string():
        n = count(); s = data[o[0]:o[0] + n].decode(); o[0] += n; return s
    assert read('4si') == (b'UTRF', 1)
    assert read('B') == (0,) and string() == 'UT_' + boat
    mats = {}
    for _ in range(count()):
        k = string(); mats[k] = read('6fB')
    out = []
    for _ in range(count()):
        name = string()
        lod = read('B')[0]
        center = np.array(read('3f'))
        n = count()
        P = np.frombuffer(data, '<f4', n * 3, o[0]).reshape(n, 3).astype('f8') + center; o[0] += n * 12
        X = np.frombuffer(data, '<f4', n * 5, o[0]).reshape(n, 5).astype('f8'); o[0] += n * 20
        faces = {}
        for _ in range(count()):
            m = string(); k = count()
            faces[m] = np.frombuffer(data, '<i4', k, o[0]).reshape(-1, 3).astype('i8'); o[0] += 4 * k
        out.append(dict(name=name, lod=lod, P=P, X=X, faces=faces))
    assert o[0] == len(data)
    return out, mats


if __name__ == '__main__':
    for b in BOATS:
        ps, mats = parts(b)
        print('==', b, {k: tuple(round(x, 3) for x in v) for k, v in mats.items()})
        for p in ps:
            if p['lod']:
                continue
            print('  ', p['name'], len(p['P']), sum(len(v) for v in p['faces'].values()), p['P'].min(0).round(2), p['P'].max(0).round(2),
                  list(p['faces']), p['X'][:1].round(2))
