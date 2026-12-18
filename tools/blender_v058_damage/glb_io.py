"""Raw glTF/GLB reader (numpy only) for the shipped Rev15 K-99B and v057 packs.

Coordinates stay in the glTF / Unity model frame (metres, +Z bow, +Y up, +X starboard).
The Undertow loader reads glTF positions verbatim, so damage GLBs share this frame.
"""
import json
import struct
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[3]
MODELS = ROOT / 'dist/Undertow/models'
REV15 = MODELS / 'K99B/K99B_Rev15_Undertow.glb'
SETUP = MODELS / 'K99B/K99B_Rev15_Unity_Setup.json'

_DT = {5120: 'i1', 5121: 'u1', 5122: '<i2', 5123: '<u2', 5125: '<u4', 5126: '<f4'}
_NC = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4, 'MAT4': 16}


class Glb:
    def __init__(self, path):
        self.path = Path(path)
        data = self.path.read_bytes()
        assert data[:4] == b'glTF'
        n = struct.unpack_from('<I', data, 12)[0]
        self.g = json.loads(data[20:20 + n])
        self.bin_off = 28 + n
        self.data = data

    def accessor(self, i):
        a = self.g['accessors'][i]
        v = self.g['bufferViews'][a['bufferView']]
        dt = np.dtype(_DT[a['componentType']])
        nc = _NC[a['type']]
        off = self.bin_off + v.get('byteOffset', 0) + a.get('byteOffset', 0)
        stride = v.get('byteStride', 0)
        if stride and stride != dt.itemsize * nc:
            raw = np.frombuffer(self.data, 'u1', a['count'] * stride, off).reshape(a['count'], stride)
            arr = raw[:, :dt.itemsize * nc].copy().view(dt).reshape(a['count'], nc)
        else:
            arr = np.frombuffer(self.data, dt, a['count'] * nc, off).reshape(a['count'], nc).copy()
        if a.get('normalized') and dt.kind in 'iu':
            arr = arr.astype('f4') / np.iinfo(dt).max
        return arr if nc > 1 else arr[:, 0]

    def image_bytes(self, i):
        im = self.g['images'][i]
        v = self.g['bufferViews'][im['bufferView']]
        off = self.bin_off + v.get('byteOffset', 0)
        return self.data[off:off + v['byteLength']]

    def mesh(self, name):
        """Concatenate primitives of a mesh. Returns dict of arrays + per-triangle material names."""
        m = next(m for m in self.g['meshes'] if m['name'] == name)
        out = dict(P=[], N=[], UV=[], J=[], W=[], T=[], mat=[])
        base = 0
        for p in m['primitives']:
            at = p['attributes']
            P = self.accessor(at['POSITION'])
            out['P'].append(P)
            out['N'].append(self.accessor(at['NORMAL']))
            out['UV'].append(self.accessor(at['TEXCOORD_0']))
            out['J'].append(self.accessor(at['JOINTS_0']).astype('i4') if 'JOINTS_0' in at else np.zeros((len(P), 4), 'i4'))
            out['W'].append(self.accessor(at['WEIGHTS_0']) if 'WEIGHTS_0' in at else np.tile([1, 0, 0, 0], (len(P), 1)).astype('f4'))
            idx = self.accessor(p['indices']).astype('i8').reshape(-1, 3) + base
            out['T'].append(idx)
            out['mat'] += [self.g['materials'][p['material']]['name']] * len(idx)
            base += len(P)
        for k in ('P', 'N', 'UV', 'J', 'W', 'T'):
            out[k] = np.concatenate(out[k])
        out['mat'] = np.array(out['mat'])
        # dominant joint -> node name
        skin = self.g['skins'][0] if self.g.get('skins') else None
        if skin:
            names = [self.g['nodes'][j]['name'] for j in skin['joints']]
            dom = out['J'][np.arange(len(out['J'])), out['W'].argmax(1)]
            out['bone'] = np.array(names, dtype=object)[dom]
        return out

    def mesh_names(self):
        return [m['name'] for m in self.g['meshes']]


def setup():
    return json.loads(SETUP.read_bytes().decode('utf-8-sig'))


def art(p):
    """Setup JSON art coords (Blender, -Y bow) -> model/glTF coords."""
    return np.array([p[0], p[2], -p[1]], 'f8')


# ------------------------------------------------------------------------------------------
# Animation sampling + linear blend skinning (lets the wreck bake real Rev15 clip poses)
# ------------------------------------------------------------------------------------------
def _quat_mat(q):
    x, y, z, w = q / np.linalg.norm(q)
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


class Poser:
    def __init__(self, glb):
        self.glb = glb
        g = glb.g
        self.parent = {}
        for i, n in enumerate(g['nodes']):
            for c in n.get('children', []):
                self.parent[c] = i
        self.rest = [dict(t=np.array(n.get('translation', [0, 0, 0]), 'f8'), r=np.array(n.get('rotation', [0, 0, 0, 1]), 'f8'),
                          s=np.array(n.get('scale', [1, 1, 1]), 'f8')) for n in g['nodes']]
        skin = g['skins'][0]
        self.joints = skin['joints']
        self.ibm = glb.accessor(skin['inverseBindMatrices']).reshape(-1, 4, 4).transpose(0, 2, 1)  # column-major -> row

    def clip(self, name):
        return next(a for a in self.glb.g['animations'] if a['name'] == name)

    def duration(self, name):
        a = self.clip(name)
        return max(self.glb.g['accessors'][s['input']]['max'][0] for s in a['samplers'])

    def local(self, clip=None, t=0.0, overrides=None):
        L = [dict(t=r['t'].copy(), r=r['r'].copy(), s=r['s'].copy()) for r in self.rest]
        if clip:
            a = self.clip(clip)
            for ch in a['channels']:
                s = a['samplers'][ch['sampler']]
                T = self.glb.accessor(s['input']).reshape(-1)
                V = self.glb.accessor(s['output'])
                path = ch['target']['path'][0]
                if path not in 'trs':
                    continue
                k = np.searchsorted(T, t, side='right') - 1
                if k < 0:
                    v = V[0]
                elif k >= len(T) - 1 or s.get('interpolation', 'LINEAR') == 'STEP':
                    v = V[min(k, len(T) - 1)]
                else:
                    u = (t - T[k]) / max(T[k + 1] - T[k], 1e-9)
                    a0, a1 = V[k].astype('f8'), V[k + 1].astype('f8')
                    if path == 'r' and np.dot(a0, a1) < 0:
                        a1 = -a1
                    v = a0 * (1 - u) + a1 * u
                L[ch['target']['node']][path] = np.array(v, 'f8')
        for node, M in (overrides or {}).items():
            L[node]['post'] = M
        return L

    def world(self, L):
        W = {}

        def get(i):
            if i in W:
                return W[i]
            l = L[i]
            M = np.eye(4)
            M[:3, :3] = _quat_mat(l['r']) * l['s'][None, :]
            M[:3, 3] = l['t']
            if 'post' in l:
                M = M @ l['post']
            P = get(self.parent[i]) if i in self.parent else np.eye(4)
            W[i] = P @ M
            return W[i]
        for i in range(len(L)):
            get(i)
        return W

    def skin(self, mesh, W):
        """mesh: dict from Glb.mesh(); returns skinned positions (N,3) in model frame."""
        Mj = np.array([W[j] @ self.ibm[k] for k, j in enumerate(self.joints)])   # (J,4,4)
        P = np.concatenate([mesh['P'], np.ones((len(mesh['P']), 1))], 1)
        out = np.zeros((len(P), 3))
        for k in range(4):
            w = mesh['W'][:, k]
            sel = w > 0
            if not sel.any():
                continue
            M = Mj[mesh['J'][sel, k]]
            out[sel] += w[sel, None] * np.einsum('nij,nj->ni', M, P[sel])[:, :3]
        return out
