"""Procedural tiling PBR maps for the v058 cutaway materials (numpy only).

Every M_UT58_* material gets albedo (sRGB), tangent-space normal (linear) and a glTF
metallicRoughness map (G = roughness, B = metallic). Maps tile seamlessly at 1 repeat per
UV unit; geometry uses box-projected UVs at 2.5 m per repeat.
No emissive maps: the underwater wreck never glows.
"""
import struct
import zlib

import numpy as np

N = 256


def _png(rgb):
    h, w, c = rgb.shape
    raw = b''.join(b'\0' + row.tobytes() for row in rgb.astype('u1'))

    def chunk(k, b):
        return struct.pack('>I', len(b)) + k + b + struct.pack('>I', zlib.crc32(k + b))
    return (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 2 if c == 3 else 6, 0, 0, 0))
            + chunk(b'IDAT', zlib.compress(raw, 9)) + chunk(b'IEND', b''))


def _noise(rng, octaves=(4, 8, 16, 32), amps=(1, .5, .25, .125)):
    """Periodic value noise built from random Fourier-free bilinear lattices."""
    out = np.zeros((N, N))
    y, x = np.mgrid[:N, :N] / N
    for o, a in zip(octaves, amps):
        g = rng.random((o, o))
        fx, fy = x * o, y * o
        x0, y0 = np.floor(fx).astype(int), np.floor(fy).astype(int)
        tx, ty = fx - x0, fy - y0
        tx, ty = tx * tx * (3 - 2 * tx), ty * ty * (3 - 2 * ty)
        x1, y1 = (x0 + 1) % o, (y0 + 1) % o
        x0, y0 = x0 % o, y0 % o
        v = (g[y0, x0] * (1 - tx) * (1 - ty) + g[y0, x1] * tx * (1 - ty) + g[y1, x0] * (1 - tx) * ty + g[y1, x1] * tx * ty)
        out += a * v
    out -= out.min()
    return out / max(out.max(), 1e-9)


def _seams(nx, ny, width=1.5):
    y, x = np.mgrid[:N, :N]
    sx, sy = N / nx, N / ny
    dx = np.minimum(x % sx, sx - x % sx)
    dy = np.minimum(y % sy, sy - y % sy)
    return np.clip(1 - np.minimum(dx, dy) / width, 0, 1)


def _normal(height, strength):
    gx = (np.roll(height, -1, 1) - np.roll(height, 1, 1)) * strength
    gy = (np.roll(height, -1, 0) - np.roll(height, 1, 0)) * strength
    n = np.stack([-gx, gy, np.ones_like(gx)], -1)
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    return ((n * .5 + .5) * 255).round()


# name: (base sRGB colour, variation, roughness, metallic, seams (nx,ny) or None, normal strength, extra)
SPEC = {
    'M_UT58_Bulkhead':   ((214, 210, 196), 16, .62, .0, (2, 4), 2.2, 'panel'),
    'M_UT58_ZincPrimer': ((96, 122, 92), 18, .70, .05, None, 1.4, 'mottle'),
    'M_UT58_RedOxide':   ((122, 46, 30), 20, .74, .03, (8, 8), 1.6, 'tiles'),
    'M_UT58_TornSteel':  ((150, 148, 142), 26, .38, .86, None, 3.2, 'scratch'),
    'M_UT58_Soot':       ((30, 28, 27), 10, .88, .10, None, 1.8, 'mottle'),
    'M_UT58_HydraulicYellow': ((196, 150, 32), 12, .46, .10, None, .8, 'smooth'),
    'M_UT58_FireMainRed':     ((164, 30, 26), 12, .48, .08, None, .8, 'smooth'),
    'M_UT58_CableTray':  ((88, 92, 96), 14, .55, .62, (1, 8), 1.6, 'panel'),
    'M_UT58_Cable':      ((24, 24, 26), 6, .70, .0, None, .6, 'smooth'),
    'M_UT58_AnechoicTile': ((22, 24, 27), 8, .82, .0, (6, 6), 2.6, 'tiles'),
    'M_UT58_DeckPlate':  ((118, 120, 118), 18, .66, .35, (2, 2), 2.0, 'tread'),
    'M_UT58_HullPaint':  ((40, 44, 50), 10, .64, .10, (2, 6), 1.2, 'panel'),
    'M_UT58_HullPaintLow': ((60, 26, 24), 10, .70, .05, (2, 6), 1.2, 'panel'),
}


def maps(name, seed=58):
    """Return (albedo_png, normal_png, mr_png, mean_linear_rgb, roughness, metallic)."""
    base, var, rough, metal, seams, nstr, kind = SPEC[name]
    rng = np.random.default_rng(zlib.crc32(name.encode()) + seed)
    n1 = _noise(rng)
    n2 = _noise(rng, (16, 32, 64), (1, .6, .3))
    height = .35 * n1 + .25 * n2
    tone = (n1 - .5) * 2
    if seams:
        s = _seams(*seams, 1.6)
        height -= .9 * s
        tone -= .9 * s
    if kind == 'scratch':
        y, x = np.mgrid[:N, :N]
        for _ in range(40):
            a = rng.uniform(0, np.pi)
            c = rng.uniform(0, N, 2)
            d = np.abs((x - c[0]) * np.sin(a) - (y - c[1]) * np.cos(a))
            d = np.minimum(d, N - d)
            height -= .25 * np.clip(1 - d / 1.2, 0, 1) * (rng.random() < .6)
        tone += .6 * (n2 - .5)
    if kind == 'tread':
        y, x = np.mgrid[:N, :N]
        u, v = (x % 16) - 8, (y % 16) - 8
        bump = np.where(((x // 16 + y // 16) % 2 == 0), np.clip(1 - np.abs(u + v) / 2.2, 0, 1) * (np.abs(u - v) < 6),
                        np.clip(1 - np.abs(u - v) / 2.2, 0, 1) * (np.abs(u + v) < 6))
        height += .4 * bump
    if kind == 'mottle':
        tone += .8 * (n2 - .5)
    if kind == 'tiles':
        tone += .4 * (n2 - .5)
    alb = np.clip(np.array(base)[None, None, :] + tone[..., None] * var, 0, 255)
    nrm = _normal(height, nstr)
    r = np.clip(rough + (n2 - .5) * .12 + (0.1 if seams else 0) * 0, .04, 1)
    m = np.full_like(r, metal)
    if kind == 'scratch':
        m = np.clip(metal - .25 * (n1 < .3), 0, 1)
    mr = np.stack([np.full_like(r, 255), r * 255, m * 255], -1).round()
    lin = (np.array(base) / 255.0) ** 2.2
    return _png(alb), _png(nrm), _png(mr), tuple(float(c) for c in lin), rough, metal
