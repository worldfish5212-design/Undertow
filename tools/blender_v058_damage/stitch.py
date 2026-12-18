"""Tiny PNG contact-sheet helper using Blender image IO (no PIL on this machine)."""
from pathlib import Path

import bpy
import numpy as np

import tex58


def load(p):
    im = bpy.data.images.load(str(p))
    w, h = im.size
    px = np.zeros(w * h * 4, 'f4'); im.pixels.foreach_get(px)
    bpy.data.images.remove(im)
    return px.reshape(h, w, 4)[::-1]


GLYPH = {}


def grid(paths, cols, out, labels=None, pad=6, bg=(.08, .09, .1)):
    tiles = [load(p) for p in paths]
    h = max(t.shape[0] for t in tiles); w = max(t.shape[1] for t in tiles)
    rows = (len(tiles) + cols - 1) // cols
    canvas = np.zeros((rows * h + (rows + 1) * pad, cols * w + (cols + 1) * pad, 3), 'f4')
    canvas[:] = bg
    for i, t in enumerate(tiles):
        r, c = divmod(i, cols)
        y0 = pad + r * (h + pad); x0 = pad + c * (w + pad)
        canvas[y0:y0 + t.shape[0], x0:x0 + t.shape[1]] = t[..., :3]
    Path(out).write_bytes(tex58._png((np.clip(canvas, 0, 1) * 255).round().astype('u1')))
    return out
