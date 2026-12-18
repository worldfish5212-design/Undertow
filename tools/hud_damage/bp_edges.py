"""Visible feature edges of real mesh parts (creases, material seams, open borders)."""
import numpy as np


def feature_edges(pts, tris, tmat, crease_deg=32, mats_ignore=(), seam_pairs_ignore=()):
    """Return (E,2,3) edge endpoints in metres."""
    key = np.round(pts / 2e-4).astype(np.int64)
    _, inv = np.unique(key, axis=0, return_inverse=True)
    inv = inv.ravel()
    T = inv[tris]
    P = np.zeros((inv.max() + 1, 3))
    P[inv] = pts
    good = (T[:, 0] != T[:, 1]) & (T[:, 1] != T[:, 2]) & (T[:, 0] != T[:, 2])
    T = T[good]; M = tmat[good]
    n = np.cross(P[T[:, 1]] - P[T[:, 0]], P[T[:, 2]] - P[T[:, 0]])
    ln = np.linalg.norm(n, axis=1)
    ok = ln > 1e-12
    T, M, n, ln = T[ok], M[ok], n[ok], ln[ok]
    n = n / ln[:, None]
    e = np.concatenate([T[:, [0, 1]], T[:, [1, 2]], T[:, [2, 0]]])
    f = np.tile(np.arange(len(T)), 3)
    e.sort(1)
    k = e[:, 0] * (len(P) + 1) + e[:, 1]
    order = np.argsort(k, kind='stable')
    k, e, f = k[order], e[order], f[order]
    starts = np.r_[0, np.nonzero(np.diff(k))[0] + 1]
    counts = np.diff(np.r_[starts, len(k)])
    out = []
    # boundary edges
    b = starts[counts == 1]
    sel_b = ~np.isin(M[f[b]], mats_ignore)
    out.append(e[b][sel_b])
    # manifold pairs
    p = starts[counts == 2]
    f0, f1 = f[p], f[p + 1]
    cosang = np.einsum('ij,ij->i', n[f0], n[f1])
    crease = cosang < np.cos(np.radians(crease_deg))
    m0, m1 = M[f0], M[f1]
    seam = m0 != m1
    ign = np.isin(m0, mats_ignore) | np.isin(m1, mats_ignore)
    for a, bb in seam_pairs_ignore:
        ign |= ((m0 == a) & (m1 == bb)) | ((m0 == bb) & (m1 == a))
    both_ign = np.isin(m0, mats_ignore) & np.isin(m1, mats_ignore)
    sel = ((crease & ~both_ign) | (seam & ~ign))
    out.append(e[p][sel])
    # non-manifold
    nm = starts[counts > 2]
    out.append(e[nm])
    E = np.concatenate(out)
    return P[E]


def visible_segments(fr, E, zbuf, tol=0.06, step=0.9, min_len=3.0, min_edge=3.0):
    """Split edges into visible runs using the top-down height buffer.

    Returns list of (N,2) px polylines.
    """
    from bp_core import RES
    res = []
    x0, y0 = fr.px(E[:, 0, 0], E[:, 0, 2])
    x1, y1 = fr.px(E[:, 1, 0], E[:, 1, 2])
    L = np.hypot(x1 - x0, y1 - y0)
    for i in np.nonzero(L >= min_edge)[0]:
        n = int(L[i] / step) + 2
        t = np.linspace(0, 1, n)
        x = x0[i] + (x1[i] - x0[i]) * t
        y = y0[i] + (y1[i] - y0[i]) * t
        h = E[i, 0, 1] + (E[i, 1, 1] - E[i, 0, 1]) * t
        xi = np.clip(x.astype(int), 0, RES - 1); yi = np.clip(y.astype(int), 0, RES - 1)
        # sample a 3x3 neighbourhood max so edges lying on silhouettes survive
        zb = zbuf[yi, xi]
        for dy, dx in ((0, 1), (1, 0), (0, -1), (-1, 0)):
            zb = np.minimum(zb, zbuf[np.clip(yi + dy, 0, RES - 1), np.clip(xi + dx, 0, RES - 1)])
        vis = h >= zb - tol
        if not vis.any():
            continue
        # runs
        d = np.diff(np.r_[0, vis.astype(int), 0])
        for s, t_ in zip(np.nonzero(d == 1)[0], np.nonzero(d == -1)[0]):
            if (t_ - s) * L[i] / n >= min_len or vis.all():
                res.append(np.stack([x[s:t_], y[s:t_]], -1))
    return res
