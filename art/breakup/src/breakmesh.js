// Undertow - breakup: reference reading of out/profiles.json as real geometry.
// This is the artist's own interpretation of the contract, used for the preview board and the OBJ templates.
// The game-side mesh editor is free to do it differently; this file shows what each number is meant to do.
//
// Space: x = u (right), y = v (up), z = cut axis, +z points out of the broken face into the gap. The piece
// lies at z < 0. All lengths are in section radii (R = sqrt(area / pi) of the section outline = 1).
'use strict';
const { hash, clamp, lerp, smooth } = require('./lib.js');
const TAU = Math.PI * 2;

// ---- section outlines: closed polygons, start at the top on the centre line, run toward +u ---------------------
// (invented stand-ins with the right character; not taken from any model)
function mirror(half) { return half.concat(half.slice(1, -1).reverse().map(([u, v]) => [-u, v])); }
const OUTLINES = {
    hull: () => mirror([[0, 0.62], [0.5, 0.60], [1.0, 0.56], [0.97, 0.2], [0.9, -0.1], [0.72, -0.42], [0.4, -0.66], [0.08, -0.8], [0, -0.82]]),
    pressure: () => { const p = []; for (let i = 0; i < 96; i++) { const a = i / 96 * TAU; p.push([Math.sin(a), Math.min(0.9, Math.cos(a))]); } return p; },
    fuselage: () => { const p = [], e = 2 / 2.6; for (let i = 0; i < 96; i++) { const a = i / 96 * TAU, s = Math.sin(a), c = Math.cos(a); p.push([0.85 * Math.sign(s) * Math.abs(s) ** e, 1.05 * Math.sign(c) * Math.abs(c) ** e]); } return p; },
    boom: () => { const p = []; for (let i = 0; i < 96; i++) { const a = i / 96 * TAU; p.push([0.82 * Math.sin(a), Math.cos(a) * (Math.cos(a) > 0 ? 1.0 : 0.9)]); } return p; },
    wing: () => {           // a thick-ish aerofoil, leading edge toward +u
        const up = [], lo = [], n = 40, c = 2.8, th = 0.15;
        for (let i = 0; i <= n; i++) {
            const x = 0.5 - 0.5 * Math.cos(i / n * Math.PI);
            const yt = 5 * th * (0.2969 * Math.sqrt(x) - 0.126 * x - 0.3516 * x * x + 0.2843 * x ** 3 - 0.1036 * x ** 4) * c;
            const cam = 0.06 * c * x * (1 - x);
            up.push([(0.42 - x) * c, cam + yt]); lo.push([(0.42 - x) * c, cam - yt]);
        }
        // start on the upper surface above the origin, run to the leading edge (+u), back along the lower surface
        const loop = up.slice().reverse().concat(lo.slice(1, -1));        // TE .. LE (upper), LE .. TE (lower)
        let k = 0; for (let i = 0; i < n; i++) if (loop[i][0] <= 0 && loop[i + 1][0] > 0) k = i + 1;
        return loop.slice(k).concat(loop.slice(0, k));
    },
};

// resample a polygon to N points by arc length, scaled so that sqrt(area / pi) = 1
function section(name, N) {
    let poly = OUTLINES[name]();
    let area = 0; for (let i = 0; i < poly.length; i++) { const a = poly[i], b = poly[(i + 1) % poly.length]; area += a[0] * b[1] - b[0] * a[1]; }
    // R = sqrt(area / pi); a wing is so flat that this would make every flap tiny, so there R = chord / 3.4
    let k = 1 / Math.sqrt(Math.abs(area) / 2 / Math.PI);
    if (name === 'wing') k = 3.4 / (Math.max(...poly.map(p => p[0])) - Math.min(...poly.map(p => p[0])));
    poly = poly.map(([u, v]) => [u * k, v * k]);
    const seg = [], n = poly.length; let total = 0;
    for (let i = 0; i < n; i++) { const a = poly[i], b = poly[(i + 1) % n]; const l = Math.hypot(b[0] - a[0], b[1] - a[1]); seg.push(l); total += l; }
    const pts = []; let i = 0, acc = 0;
    for (let j = 0; j < N; j++) {
        const s = j / N * total;
        while (acc + seg[i] < s) { acc += seg[i]; i++; }
        const f = (s - acc) / seg[i], a = poly[i], b = poly[(i + 1) % n];
        pts.push([lerp(a[0], b[0], f), lerp(a[1], b[1], f)]);
    }
    // inward normals
    const nrm = pts.map((p, j) => {
        const a = pts[(j + N - 1) % N], b = pts[(j + 1) % N]; let tx = b[0] - a[0], ty = b[1] - a[1]; const l = Math.hypot(tx, ty); tx /= l; ty /= l;
        let nx = -ty, ny = tx; if (nx * -p[0] + ny * -p[1] < 0 && Math.hypot(p[0], p[1]) > 0.2) { nx = -nx; ny = -ny; }
        return [nx, ny, tx, ty];
    });
    return { name, pts, nrm, length: total, N };
}
// distance from the origin to the outline along direction (sin a, cos a)
function rayOut(sec, a) {
    const dx = Math.sin(a), dy = Math.cos(a), P = sec.pts, N = sec.N; let best = 0;
    for (let i = 0; i < N; i++) {
        const p = P[i], q = P[(i + 1) % N], ex = q[0] - p[0], ey = q[1] - p[1], den = dx * ey - dy * ex;
        if (Math.abs(den) < 1e-9) continue;
        const t = (p[0] * ey - p[1] * ex) / den, s = (p[0] * dy - p[1] * dx) / den;
        if (t > 0 && s >= 0 && s <= 1) best = Math.max(best, t);
    }
    return best;
}

function sampleProfile(profile, t) {
    const n = profile.length, x = ((t % 1) + 1) % 1 * n, i = Math.floor(x), f = x - i;
    return lerp(profile[i % n], profile[(i + 1) % n], f);
}

// ---- the mesh ----------------------------------------------------------------------------------------------------
// returns { tris: [{ v: [[x,y,z,u,v,ao] x3], front, back }], stats }   materials: hull, rim, inside, stub
function build(family, style, outlineName, opt = {}) {
    const N = opt.N || 168, sec = section(outlineName, N), seed = (family.id.length * 131 + style.id.length * 17 + style.profile.length) | 0;
    const A = family.amplitude / family.refRadius, th = family.edgeThickness, K = family.layers;
    const mPerR = family.refRadius / family.tile;               // uv scale: tiles per section radius
    const tris = [];
    const V = (x, y, z, u, v, ao = 1) => [x, y, z, u, v, ao];
    const quad = (a, b, c, d, front, back) => { tris.push({ v: [a, b, c], front, back }, { v: [a, c, d], front, back }); };

    // the rim line: the profile, plus a little raggedness at grid size (the game adds its own)
    const gridT = Math.max(2, Math.round(sec.length * family.refRadius / family.grid / 2));
    const P = [], Z = [], PUSH = [], LIP = [];
    for (let i = 0; i < N; i++) {
        const t = i / N, p = sampleProfile(style.profile, t);
        const cell = Math.floor(t * gridT), jag = (hash(cell, 1, seed) - 0.5) * 0.22 * A * (0.4 + 0.6 * smooth(0.0, 0.25, Math.abs((t * gridT) % 1 - 0.5) + 0.25));
        P.push(p); Z.push((p - 0.5) * A - 0.35 * style.depth * (1 - p) ** 2 + jag);
        PUSH.push((0.5 * style.lip + 0.25 * style.depth) * (1 - p) ** 1.5); LIP.push(style.lip * (0.2 + 0.8 * p));
    }
    const zMean = Z.reduce((a, b) => a + b, 0) / N;
    const at = (i, inward, z, u, v, ao) => { const j = ((i % N) + N) % N, p = sec.pts[j], n = sec.nrm[j]; return V(p[0] + n[0] * inward, p[1] + n[1] * inward, z, u, v, ao); };

    // 1. skin: a tube back from the rim; near the rim it is pushed in where the profile is low
    const back = [0, 0.04, 0.10, 0.20, 0.36, 0.60, 1.0, 1.6, 2.4];
    for (let r = 0; r < back.length - 1; r++) for (let i = 0; i < N; i++) {
        const f = s => Math.exp(-s / (0.2 + 1.5 * style.lip)), i1 = i + 1, j1 = i1 % N;
        const z0 = r === back.length - 2 ? -back[r + 1] : null;
        const a = at(i, PUSH[i] * f(back[r]), Z[i] - back[r], i / N, back[r]), b = at(i1, PUSH[j1] * f(back[r]), Z[j1] - back[r], i1 / N, back[r]);
        const c = at(i1, PUSH[j1] * f(back[r + 1]), z0 === null ? Z[j1] - back[r + 1] : z0, i1 / N, back[r + 1]);
        const d = at(i, PUSH[i] * f(back[r + 1]), z0 === null ? Z[i] - back[r + 1] : z0, i / N, back[r + 1]);
        quad(a, b, c, d, 'hull', 'inside');
    }
    // far end cap (only so the piece is closed in the preview)
    for (let i = 0; i < N; i++) tris.push({ v: [V(0, 0, -2.4, 0, 0), at(i + 1, 0, -2.4, 0, 0), at(i, 0, -2.4, 0, 0)], front: 'hull', back: 'hull' });

    // 2. lip: plate edge (its thickness), then the rolled-in lip
    const uR = i => i / N * sec.length * mPerR;
    const ring = [(i) => at(i, PUSH[((i % N) + N) % N], Z[((i % N) + N) % N], uR(i), 0)];
    ring.push(i => { const j = ((i % N) + N) % N; return at(i, PUSH[j] + th, Z[j] + 0.25 * th, uR(i), 0.45); });
    ring.push(i => { const j = ((i % N) + N) % N; return at(i, PUSH[j] + th + 0.55 * LIP[j], Z[j] - 0.10 * LIP[j], uR(i), 0.75); });
    ring.push(i => { const j = ((i % N) + N) % N; return at(i, PUSH[j] + th + LIP[j], Z[j] - 0.60 * LIP[j], uR(i), 1.0, 0.85); });
    for (let r = 0; r < 3; r++) for (let i = 0; i < N; i++) quad(ring[r](i), ring[r + 1](i), ring[r + 1](i + 1), ring[r](i + 1), 'rim', 'rim');

    // 3. inside: K ragged terraces stepping down to an off-centre low point (toward where the profile is low)
    let cx = 0, cy = 0, wsum = 0;
    for (let i = 0; i < N; i++) { const w = (1 - P[i]) ** 2; cx += sec.pts[i][0] * w; cy += sec.pts[i][1] * w; wsum += w; }
    cx = cx / wsum * 0.45; cy = cy / wsum * 0.45;
    const inner = i => { const j = ((i % N) + N) % N, q = ring[3](i); return [q[0], q[1], q[2], j]; };
    const zFloor = Math.min(...Z) - 0.6 * style.lip;
    const ragAt = (k, t) => {           // piecewise-linear ragged outline of layer k: big uneven bites
        const n = 5 + 3 * k, x = t * n, i0 = Math.floor(x), f = x - i0, h = q => hash(((q % n) + n) % n, k, seed + 7);
        return lerp(h(i0), h(i0 + 1), f < 0.7 ? f / 0.7 * 0.25 : 0.25 + (f - 0.7) / 0.3 * 0.75);    // slow rise, sharp step
    };
    const terr = (k, i, low) => {       // k = 1..K, low = bottom of the riser
        const [x, y, z, j] = inner(i), s0 = 1 - (k - 0.35) / K;
        const s = clamp(s0 * (0.78 + 0.34 * ragAt(k, j / N)), 0.10, 0.97) * (low ? 0.97 : 1);
        const kk = (low ? k : k - 1) / K, zz = lerp(z, zFloor, kk ** 0.6) - style.depth * kk ** 0.8;
        const ox = cx * (0.4 + 0.6 * k / K) + 0.10 * (hash(k, 1, seed + 9) - 0.5), oy = cy * (0.4 + 0.6 * k / K) + 0.10 * (hash(k, 2, seed + 9) - 0.5);
        const px = ox + (x - ox) * s, py = oy + (y - oy) * s;
        return V(px, py, zz, px * mPerR, py * mPerR, lerp(1, 0.5, kk));
    };
    for (let i = 0; i < N; i++) {
        const o0 = ring[3](i), o1 = ring[3](i + 1);
        const f0 = V(o0[0], o0[1], o0[2], o0[0] * mPerR, o0[1] * mPerR, 1), f1 = V(o1[0], o1[1], o1[2], o1[0] * mPerR, o1[1] * mPerR, 1);
        let prev0 = f0, prev1 = f1;
        for (let k = 1; k <= K; k++) {
            const t0 = terr(k, i, false), t1 = terr(k, i + 1, false), l0 = terr(k, i, true), l1 = terr(k, i + 1, true);
            quad(prev0, t0, t1, prev1, 'inside', 'inside');             // tread
            const riser = th >= 0.03 && k < K ? 'stub' : 'inside';       // thick plate: the riser is a light broken layer edge
            quad(t0, l0, l1, t1, riser, riser);
            prev0 = l0; prev1 = l1;
        }
        const c0 = V(cx, cy, prev0[2], cx * mPerR, cy * mPerR, 0.5);    // flat floor
        tris.push({ v: [prev0, c0, prev1], front: 'inside', back: 'inside' });
    }

    // 4. tabs: strips of skin that stay on, curling by `bend`
    for (const [ti, tab] of style.tabs.entries()) {
        const cols = Math.max(4, Math.round(tab.width * N)), S = 12, grid = [], gridIn = [], thick = Math.max(th, 0.01);
        const iC = tab.at * N, zC = sampleZ(tab.at);
        for (let c = 0; c <= cols; c++) {
            const col = [], colIn = [], side = c / cols - 0.5, reach = 1 - 0.30 * hash(c, ti, seed + 21) - 0.55 * Math.abs(side) ** 1.5;
            let dr = 0, dz = 0;
            for (let s = 0; s <= S; s++) {
                const f = s / S * reach, taper = 1 - 0.6 * (s / S) ** 1.5;
                const ft = iC + side * tab.width * N * taper, j0 = Math.floor(ft), fr = ft - j0;
                const a = at(j0, 0, 0, 0, 0), b = at(j0 + 1, 0, 0, 0, 0);
                const na = sec.nrm[((j0 % N) + N) % N], nb = sec.nrm[(((j0 + 1) % N) + N) % N];
                const nx = lerp(na[0], nb[0], fr), ny = lerp(na[1], nb[1], fr);
                const push0 = lerp(PUSH[((j0 % N) + N) % N], PUSH[(((j0 + 1) % N) + N) % N], fr);
                if (s > 0) { const phi = tab.bend * 2.62 * ((s - 0.5) / S) * reach, step = tab.length * reach / S; dz += Math.cos(phi) * step; dr += Math.sin(phi) * step; }
                const zb = lerp(sampleZ(ft / N), zC, smooth(0, 0.5, s / S));
                // inward = push at the base, then minus the outward travel of the curl
                const inw = push0 * (1 - s / S) - dr;
                const uu = ft / N * sec.length * mPerR, vv = f * tab.length * mPerR * 2;
                col.push(V(lerp(a[0], b[0], fr) + nx * inw, lerp(a[1], b[1], fr) + ny * inw, zb + dz, uu, vv, 1));
                // the inner face: one plate thickness along the normal of the curled strip
                const phi2 = tab.bend * 2.62 * (s / S) * reach, i2 = inw + thick * Math.cos(phi2), z2 = zb + dz + thick * Math.sin(phi2);
                colIn.push(V(lerp(a[0], b[0], fr) + nx * i2, lerp(a[1], b[1], fr) + ny * i2, z2, uu, vv + 0.45, 1));
            }
            grid.push(col); gridIn.push(colIn);
        }
        for (let c = 0; c < cols; c++) for (let s = 0; s < S; s++) quad(gridIn[c][s], gridIn[c + 1][s], gridIn[c + 1][s + 1], gridIn[c][s + 1], 'rim', 'rim');
        for (let s = 0; s < S; s++) { quad(grid[0][s], grid[0][s + 1], gridIn[0][s + 1], gridIn[0][s], 'rim', 'rim'); quad(grid[cols][s], grid[cols][s + 1], gridIn[cols][s + 1], gridIn[cols][s], 'rim', 'rim'); }
        for (let c = 0; c < cols; c++) quad(grid[c][S], grid[c + 1][S], gridIn[c + 1][S], gridIn[c][S], 'rim', 'rim');
        for (let c = 0; c < cols; c++) for (let s = 0; s < S; s++) quad(grid[c + 1][s], grid[c][s], grid[c][s + 1], grid[c + 1][s + 1], 'hull', 'rim');
    }
    function sampleZ(t) { const x = ((t % 1) + 1) % 1 * N, i = Math.floor(x); return lerp(Z[i % N], Z[(i + 1) % N], x - i); }

    // 5. ribs: broken stubs standing out of the inside wall
    for (const [ri, rib] of style.ribs.entries()) {
        const a = Math.atan2(rib.u, rib.v), rho = Math.min(0.95, Math.hypot(rib.u, rib.v)), ro = rayOut(sec, a);
        const rx = Math.sin(a), ry = Math.cos(a), tx = ry, ty = -rx;            // radial, tangent
        const bx = rx * ro * rho, by = ry * ro * rho, kk = 1 - rho;
        const bz = lerp(sampleZ(a / TAU), zFloor, kk ** 0.6) - style.lip * 0.6 - style.depth * kk ** 0.8 - 0.06;
        const tau = rib.tilt * Math.PI / 3, ax = [tx * Math.sin(tau), ty * Math.sin(tau), Math.cos(tau)];
        const hw = rib.width / 2, ht = Math.max(rib.width * (th >= 0.03 ? 0.35 : 0.2), 0.006), len = rib.length + 0.06 + style.depth * 0.5;
        const corner = (sr, st, l, cut) => {
            const ll = l ? len + cut : 0;
            return V(bx + rx * sr * hw + tx * st * ht + ax[0] * ll, by + ry * sr * hw + ty * st * ht + ax[1] * ll, bz + ax[2] * ll,
                (sr * hw + st * ht + 0.5) * mPerR * 3 + ri * 0.37, ll * mPerR * 2, 1);
        };
        const cuts = [[-1, -1], [1, -1], [1, 1], [-1, 1]].map(([sr, st], q) => (hash(ri, q, seed + 31) - 0.5) * rib.width * 1.4);
        const base = [[-1, -1], [1, -1], [1, 1], [-1, 1]].map(([sr, st]) => corner(sr, st, 0, 0));
        const top = [[-1, -1], [1, -1], [1, 1], [-1, 1]].map(([sr, st], q) => corner(sr, st, 1, cuts[q]));
        for (let q = 0; q < 4; q++) quad(base[q], base[(q + 1) % 4], top[(q + 1) % 4], top[q], 'stub', 'stub');
        quad(top[0], top[1], top[2], top[3], 'rim', 'rim');
    }

    // numbers for the self-check
    let zmin = 1e9, zmax = -1e9, bad = 0;
    for (const t of tris) for (const v of t.v) { for (const x of v) if (!Number.isFinite(x)) bad++; if (v[2] > -2) { zmin = Math.min(zmin, v[2]); } zmax = Math.max(zmax, v[2]); }
    const rimSwing = Math.max(...Z) - Math.min(...Z);
    return { tris, sec, stats: { triangles: tris.length, nonFinite: bad, rimSwing: +rimSwing.toFixed(3), reach: +zmax.toFixed(3), amplitudeR: +A.toFixed(3) } };
}

function toObj(mesh, name) {
    const out = [`# Undertow breakup template ${name} (reference reading of profiles.json; unit = section radius)`, `o ${name}`];
    let n = 0; const faces = { hull: [], rim: [], inside: [], stub: [] };
    for (const t of mesh.tris) {
        for (const v of t.v) { out.push(`v ${v[0].toFixed(4)} ${v[1].toFixed(4)} ${v[2].toFixed(4)}`); }
        n += 3; faces[t.front].push(`f ${n - 2}/${n - 2} ${n - 1}/${n - 1} ${n}/${n}`);
    }
    for (const t of mesh.tris) for (const v of t.v) out.push(`vt ${v[3].toFixed(4)} ${v[4].toFixed(4)}`);
    for (const m of Object.keys(faces)) { out.push(`usemtl ${m}`); out.push(...faces[m]); }
    return out.join('\n') + '\n';
}

module.exports = { build, section, sampleProfile, toObj, OUTLINES };
