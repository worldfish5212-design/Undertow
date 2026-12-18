"""Shared raster/vector helpers for the StatusDisplay blueprint builder.

Pure numpy (Blender 5.2's bundled Python). Everything is drawn at SS x the
final resolution and box-filtered down, so every PNG shares one exact grid.
"""
import gzip, struct, zlib, sys, json
from pathlib import Path
import numpy as np

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / 'art' / 'tools'))
import airframe_io  # noqa: E402

OUT_RES = 512
SS = 4
RES = OUT_RES * SS
SAFE = 460


def load(name):
    raw = gzip.decompress((ROOT / 'dist/Undertow/models' / (name + '.utrefit')).read_bytes())
    unit, mats, parts = airframe_io.read(name, raw)
    out = {}
    for (lod, p), (pivot, v, no, uv, groups) in parts.items():
        if lod:
            continue
        pts = (v + np.asarray(pivot)).astype(np.float64)
        tris, tmat = [], []
        for m, idx in groups.items():
            tris.append(idx)
            tmat += [m.split('_', 1)[1]] * len(idx)
        out[p] = (pts, np.concatenate(tris), np.array(tmat))
    return out


class Frame:
    """Unity metres (x starboard, z nose) -> supersampled pixel coords."""

    def __init__(self, xmin, xmax, zmin, zmax, safe=SAFE):
        self.s = min(safe / (xmax - xmin), safe / (zmax - zmin)) * SS
        self.cx = (xmin + xmax) / 2
        self.cz = (zmin + zmax) / 2

    def px(self, x, z):
        return (RES / 2 + (np.asarray(x) - self.cx) * self.s,
                RES / 2 - (np.asarray(z) - self.cz) * self.s)

    def m(self, col, row):
        return (self.cx + (np.asarray(col) - RES / 2) / self.s,
                self.cz - (np.asarray(row) - RES / 2) / self.s)


# ---------------------------------------------------------------- raster
def raster(tri_xy, tri_h, ids, zbuf=None, idbuf=None, cover=None):
    """Rasterise projected triangles (N,3,2 px) with heights (N,3).

    Two passes: max-height per pixel, then ids where the sample wins. If
    `cover` (bool image) is given, also marks plain coverage.
    """
    if zbuf is None:
        zbuf = np.full((RES, RES), -1e9)
        idbuf = np.full((RES, RES), -1, np.int32)
    lo = np.floor(tri_xy.min(1)).astype(int)
    hi = np.ceil(tri_xy.max(1)).astype(int)
    size = np.maximum(hi - lo).max(1) if False else (hi - lo).max(1)
    a = tri_xy[:, 0]; b = tri_xy[:, 1]; c = tri_xy[:, 2]
    area = (b[:, 0] - a[:, 0]) * (c[:, 1] - a[:, 1]) - (b[:, 1] - a[:, 1]) * (c[:, 0] - a[:, 0])
    keep = np.abs(area) > 1e-9
    passes = []
    buckets = [2, 4, 8, 16, 32, 64, 128, 256, 512, 1024, 2048]
    for k, S in enumerate(buckets):
        sel = keep & (size <= S) & ((size > buckets[k - 1]) if k else True)
        idx = np.nonzero(sel)[0]
        if not len(idx):
            continue
        chunk = max(1, 4_000_000 // (S * S))
        gy, gx = np.mgrid[0:S, 0:S]
        gx = gx.ravel(); gy = gy.ravel()
        for i0 in range(0, len(idx), chunk):
            I = idx[i0:i0 + chunk]
            X = lo[I, 0][:, None] + gx[None]
            Y = lo[I, 1][:, None] + gy[None]
            px = X + .5; py = Y + .5
            A = a[I]; B = b[I]; C = c[I]; ar = area[I][:, None]
            w0 = ((B[:, 0:1] - px) * (C[:, 1:2] - py) - (B[:, 1:2] - py) * (C[:, 0:1] - px)) / ar
            w1 = ((C[:, 0:1] - px) * (A[:, 1:2] - py) - (C[:, 1:2] - py) * (A[:, 0:1] - px)) / ar
            w2 = 1 - w0 - w1
            ins = (w0 >= -1e-6) & (w1 >= -1e-6) & (w2 >= -1e-6) & (X >= 0) & (Y >= 0) & (X < RES) & (Y < RES)
            H = tri_h[I]
            d = w0 * H[:, 0:1] + w1 * H[:, 1:2] + w2 * H[:, 2:3]
            fl = (Y * RES + X)[ins]
            dv = d[ins]
            iv = np.broadcast_to(ids[I][:, None], ins.shape)[ins]
            np.maximum.at(zbuf.ravel(), fl, dv)
            passes.append((fl, dv, iv))
            if cover is not None:
                cover.ravel()[fl] = True
    for fl, dv, iv in passes:
        win = dv >= zbuf.ravel()[fl] - 1e-7
        idbuf.ravel()[fl[win]] = iv[win]
    return zbuf, idbuf


def cover_of(fr, pts, tris, sel=None):
    t = tris if sel is None else tris[sel]
    x, y = fr.px(pts[:, 0], pts[:, 2])
    xy = np.stack([x, y], -1)[t]
    cov = np.zeros((RES, RES), bool)
    raster(xy, pts[:, 1][t], np.zeros(len(t), np.int32), cover=cov)
    return cov


# ---------------------------------------------------------------- morphology
def disc_offsets(r):
    R = int(np.ceil(r))
    return [(dy, dx) for dy in range(-R, R + 1) for dx in range(-R, R + 1) if dx * dx + dy * dy <= r * r + 1e-6]


def shift(m, dy, dx):
    o = np.zeros_like(m)
    H, W = m.shape
    o[max(dy, 0):H + min(dy, 0), max(dx, 0):W + min(dx, 0)] = m[max(-dy, 0):H + min(-dy, 0), max(-dx, 0):W + min(-dx, 0)]
    return o


def dilate(m, r):
    o = m.copy()
    for dy, dx in disc_offsets(r):
        if dy or dx:
            o |= shift(m, dy, dx)
    return o


def erode(m, r):
    return ~dilate(~m, r)


def boundary(m):
    """Thin inner boundary of a bool mask."""
    e = m & ~(shift(m, 1, 0) & shift(m, -1, 0) & shift(m, 0, 1) & shift(m, 0, -1))
    return e


def id_edges(idbuf):
    """Pixels where the visible id changes (one side marked)."""
    e = np.zeros(idbuf.shape, bool)
    e[:, :-1] |= idbuf[:, :-1] != idbuf[:, 1:]
    e[:-1, :] |= idbuf[:-1, :] != idbuf[1:, :]
    return e


def fill_holes(m):
    """Flood background from the border; anything unreached is inside."""
    bg = np.zeros_like(m)
    bg[0, :] = ~m[0, :]; bg[-1, :] = ~m[-1, :]; bg[:, 0] = ~m[:, 0]; bg[:, -1] = ~m[:, -1]
    free = ~m
    while True:
        n = bg | (dilate(bg, 1.5) & free)
        for _ in range(30):
            n = n | (dilate(n, 1.5) & free)
        if (n == bg).all():
            break
        bg = n
    return ~bg


# ---------------------------------------------------------------- vector ink
class Ink:
    """Thin point cloud, later dilated into an anti-aliased stroke."""

    def __init__(self):
        self.m = np.zeros((RES, RES), bool)

    def pts(self, x, y, clip=None):
        x = np.round(np.asarray(x) - .5).astype(int)
        y = np.round(np.asarray(y) - .5).astype(int)
        ok = (x >= 0) & (y >= 0) & (x < RES) & (y < RES)
        x, y = x[ok], y[ok]
        if clip is not None:
            k = clip[y, x]
            x, y = x[k], y[k]
        self.m[y, x] = True

    def seg(self, p, q, clip=None, dash=None):
        p = np.asarray(p, float); q = np.asarray(q, float)
        L = np.hypot(*(q - p))
        n = max(2, int(L / .45) + 1)
        t = np.linspace(0, 1, n)
        if dash:
            on, off = dash
            dist = t * L
            t = t[(dist % (on + off)) < on]
        self.pts(p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t, clip)

    def poly(self, P, closed=False, clip=None, dash=None):
        P = list(P)
        if closed:
            P = P + [P[0]]
        if dash:
            # continuous dash pattern along the polyline
            P = np.asarray(P, float)
            d = np.r_[0, np.cumsum(np.hypot(*np.diff(P, axis=0).T))]
            n = max(2, int(d[-1] / .45) + 1)
            s = np.linspace(0, d[-1], n)
            s = s[(s % sum(dash)) < dash[0]]
            self.pts(np.interp(s, d, P[:, 0]), np.interp(s, d, P[:, 1]), clip)
            return
        for a, b in zip(P[:-1], P[1:]):
            self.seg(a, b, clip)

    def circle(self, c, r, clip=None, dash=None, n=None, a0=0, a1=2 * np.pi):
        n = n or max(24, int(r * 1.2))
        t = np.linspace(a0, a1, n + 1)
        self.poly(np.stack([c[0] + r * np.cos(t), c[1] + r * np.sin(t)], -1), clip=clip, dash=dash)

    def add_mask(self, m):
        self.m |= m

    def stroke(self, r):
        return dilate(self.m, r)


def down(m):
    """Box-filter SSxSS to output resolution -> float coverage [0,1]."""
    f = m.astype(np.float32)
    return f.reshape(OUT_RES, SS, OUT_RES, SS).mean((1, 3))


def write_png(path, alpha, rgb=(255, 255, 255)):
    """Straight-alpha RGBA; colour is constant so premultiplied == clean."""
    path.parent.mkdir(parents=True, exist_ok=True)
    a = np.clip(np.round(alpha * 255), 0, 255).astype(np.uint8)
    H, W = a.shape
    img = np.zeros((H, W, 4), np.uint8)
    img[..., 0], img[..., 1], img[..., 2] = rgb
    img[..., 3] = a
    img[a == 0, :3] = 0 if False else img[a == 0, :3]
    write_rgba(path, img)


def write_rgba(path, img):
    H, W = img.shape[:2]
    ch = img.shape[2]
    raw = b''.join(b'\0' + img[y].tobytes() for y in range(H))

    def chunk(k, b):
        return struct.pack('>I', len(b)) + k + b + struct.pack('>I', zlib.crc32(k + b) & 0xffffffff)
    ct = {3: 2, 4: 6}[ch]
    data = (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', W, H, 8, ct, 0, 0, 0))
            + chunk(b'IDAT', zlib.compress(raw, 9)) + chunk(b'IEND', b''))
    Path(path).write_bytes(data)


def read_png(path):
    d = Path(path).read_bytes()
    assert d[:8] == b'\x89PNG\r\n\x1a\n'
    i = 8; idat = b''; W = H = ct = None
    while i < len(d):
        n = struct.unpack('>I', d[i:i + 4])[0]; k = d[i + 4:i + 8]; b = d[i + 8:i + 8 + n]
        if k == b'IHDR':
            W, H, bd, ct = struct.unpack('>IIBB', b[:10])
            assert bd == 8
        elif k == b'IDAT':
            idat += b
        i += 12 + n
    ch = {2: 3, 6: 4}[ct]
    raw = zlib.decompress(idat)
    img = np.zeros((H, W * ch), np.uint8)
    stride = W * ch + 1
    prev = np.zeros(W * ch, np.int32)
    for y in range(H):
        f = raw[y * stride]; line = np.frombuffer(raw[y * stride + 1:(y + 1) * stride], np.uint8).astype(np.int32)
        assert f == 0, 'only filter 0 written'
        img[y] = line
    return img.reshape(H, W, ch)
