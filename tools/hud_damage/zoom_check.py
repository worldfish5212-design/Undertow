import sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).parent))
from bp_core import *
src, x0, y0, w, h, k, dst = sys.argv[-7:]
x0, y0, w, h, k = map(int, (x0, y0, w, h, k))
img = read_png(src).astype(np.float32)
a = img[..., 3:4] / 255
bg = np.array([14, 20, 27], np.float32)
c = bg * (1 - a) + img[..., :3] * a
c = c[y0:y0 + h, x0:x0 + w]
c = np.repeat(np.repeat(c, k, 0), k, 1)
write_rgba(dst, c.astype(np.uint8))
