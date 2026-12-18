"""Composite review sheet: clean + simulated damage over dark and sky backgrounds."""
import numpy as np
from bp_core import write_rgba

DAMAGE = {
    'Skua': {'engine_L': (1, .15, .1), 'wing_out_R': (1, .85, .1), 'fuselage_R': (1, .5, .08), 'tail': (1, .85, .1)},
    'Angler': {'tail_rotor': (1, .15, .1), 'engine_R': (1, .85, .1), 'rotor': (1, .5, .08)},
}


def bg_dark(h, w):
    img = np.zeros((h, w, 3), np.float32)
    img[:] = np.array([14, 20, 27]) / 255
    yy, xx = np.mgrid[:h, :w]
    grid = ((xx % 64) < 1) | ((yy % 64) < 1)
    img[grid] = np.array([30, 40, 50]) / 255
    return img


def bg_sky(h, w):
    t = np.linspace(0, 1, h)[:, None, None]
    top = np.array([92, 124, 166]) / 255
    bot = np.array([168, 198, 226]) / 255
    return np.broadcast_to(top * (1 - t) + bot * t, (h, w, 3)).astype(np.float32).copy()


def over(img, a, col, k=1.0):
    a = (a * k)[..., None]
    return img * (1 - a) + np.array(col, np.float32) * a


def panel(bg, base, parts, dmg):
    img = bg.copy()
    if dmg is None:
        return over(img, base, (1, 1, 1))
    img = over(img, base, (1, 1, 1), .85)
    for k, col in dmg.items():
        img = over(img, parts[k], col)
    return img


def sheet(previews, path):
    rows = []
    for name, (base, parts) in previews.items():
        h, w = base.shape
        cells = [panel(bg_dark(h, w), base, parts, None), panel(bg_sky(h, w), base, parts, None),
                 panel(bg_dark(h, w), base, parts, DAMAGE[name]), panel(bg_sky(h, w), base, parts, DAMAGE[name])]
        sep = np.ones((h, 4, 3), np.float32) * .05
        row = []
        for c in cells:
            row += [c, sep]
        rows.append(np.concatenate(row[:-1], 1))
        rows.append(np.ones((4, rows[-1].shape[1], 3), np.float32) * .05)
    img = np.concatenate(rows[:-1], 0)
    write_rgba(path, (np.clip(img, 0, 1) * 255 + .5).astype(np.uint8))
