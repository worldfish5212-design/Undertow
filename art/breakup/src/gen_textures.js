// Undertow - breakup: the six tiling colour maps (original, fully procedural, no outside assets).
//   node art/breakup/src/gen_textures.js   -> out/<family>_rim.png, out/<family>_inside.png, out/texture_stats.json
//
// <family>_rim.png     the broken edge of the skin: lip, flaps, stub ends. Light bare metal.
//                      u runs ALONG the edge, v runs ACROSS the thickness (v = 0 at the outer skin). Drag marks
//                      run across the thickness; the layers of the plate show as bands along the edge.
//                      It also reads acceptably at other orientations.
// <family>_inside.png  the recessed wall behind the lip. Evolved from art/damage ut_fracture_*: the same shard
//                      language, but lifted well off black, with more light edges. Isotropic.
// Values are sRGB ALBEDO (daylight in game shows a matt albedo about 2.3x lighter). Each map is scaled at the
// end so that its mean equals rimMean / insideMean of its family in design.js: the tints in profiles.json
// are relative to that.
'use strict';
const path = require('path'), fs = require('fs');
const { hash, mod, clamp, smooth, lerp, vnoise, vnoise2, fbm, fbm2, cells, writePng, readPng } = require('./lib.js');
const design = require('./design.js');
const SIZE = 512, SS = 2, OUT = path.resolve(__dirname, '..', 'out');

// ---- edit here ---------------------------------------------------------------------------------------------
const RIM = {
    surface: {      // heavy plate: 4 coarse layers, one oxide-brown, dark seams, coarse drag marks, chipped
        seed: 101, metal: [92, 89, 84], light: [150, 144, 134], dark: [38, 37, 36],
        bands: [   // from the outer skin inward: [end v, tone, colour or null]
            [0.10, 0.55, [46, 50, 54]],       // paint + plate edge in shade
            [0.42, 1.00, null], [0.47, 0.35, null],
            [0.66, 0.80, [96, 70, 54]],       // oxide layer
            [0.70, 0.35, null], [1.00, 0.92, null]],
        wobble: 0.035, streakU: 40, streakV: 3, streak: 0.42, chips: 9, chip: 0.5, spark: 0.5, grain: 3,
    },
    submarine: {    // dark matt coating on the outside, then one thick band of light cold steel with chevrons
        seed: 202, metal: [84, 94, 104], light: [150, 164, 178], dark: [30, 34, 38],
        bands: [[0.20, 0.20, [22, 24, 26]], [0.24, 0.50, null], [0.86, 1.00, null], [0.90, 0.45, null], [1.00, 0.72, null]],
        wobble: 0.03, streakU: 22, streakV: 2, streak: 0.30, chevron: 0.22, chips: 5, chip: 0.4, spark: 0.6, grain: 2,
    },
    aircraft: {     // thin bright sheet: hairline drag marks, a thin primer band inside, tiny nicks
        seed: 303, metal: [118, 122, 124], light: [176, 180, 182], dark: [60, 64, 66],
        bands: [[0.07, 0.60, [70, 80, 90]], [0.80, 1.00, null], [0.83, 0.55, null], [1.00, 0.85, [112, 120, 78]]],
        wobble: 0.02, streakU: 96, streakV: 4, streak: 0.30, chips: 16, chip: 0.3, spark: 0.7, grain: 3,
    },
};
const INSIDE = {
    surface: {      // mid-size shards of plate, a share of oxide, medium light torn edges
        seed: 11, deep: [22, 22, 23], mid: [52, 50, 48], alt: [66, 46, 36], edge: [120, 114, 104],
        cells: 6, sub: 15, warp: 0.014, jag: 0.006, altShare: 0.20,
        coreDark: 0.36, facetTilt: 0.34, subTone: 0.18, rimShare: 0.32, rimMin: 0.035, rimMax: 0.085, crease: 0.30, grain: 2.4,
    },
    submarine: {    // large heavy blue-grey blocks, few thick cold light edges, matt coating fragments
        seed: 23, deep: [16, 19, 22], mid: [42, 49, 56], alt: [20, 21, 22], edge: [124, 138, 150],
        cells: 4, sub: 9, warp: 0.014, jag: 0.004, altShare: 0.20,
        coreDark: 0.40, facetTilt: 0.38, subTone: 0.14, rimShare: 0.36, rimMin: 0.050, rimMax: 0.110, crease: 0.34, grain: 1.6,
    },
    aircraft: {     // small light shards in primer green, bare-metal pieces, hairline bright edges
        seed: 37, deep: [32, 35, 29], mid: [74, 80, 62], alt: [104, 108, 110], edge: [170, 174, 170],
        cells: 11, sub: 27, warp: 0.008, jag: 0.006, altShare: 0.18,
        coreDark: 0.30, facetTilt: 0.28, subTone: 0.20, rimShare: 0.36, rimMin: 0.016, rimMax: 0.038, crease: 0.22, grain: 2.6,
    },
};

// ---- rim -----------------------------------------------------------------------------------------------------
function shadeRim(m, u, v, C, rgb) {
    const s = m.seed * 1000;
    // layers: band edges wobble along the edge
    const vv = mod(v + m.wobble * (fbm2(u, v, 6, 1, s + 1, 3) - 0.5) * 2 + 0.006 * (vnoise2(u, v, 48, 1, s + 2) - 0.5) * 2, 1);
    let tone = 1, tint = null, prev = 0, edgeDist = 1;
    for (const b of m.bands) { if (vv < b[0]) { tone = b[1]; tint = b[2]; edgeDist = Math.min(vv - prev, b[0] - vv); break; } prev = b[0]; }
    // drag marks across the thickness: long in v, narrow in u
    const st = fbm2(u, v, m.streakU, m.streakV, s + 10, 3), st2 = vnoise2(u, v, m.streakU * 3, m.streakV, s + 14);
    let t = 0.50 + m.streak * (st - 0.5) * 2 + 0.12 * (st2 - 0.5) * 2;
    if (m.chevron) {            // shallow chevrons: ridges that zig-zag across the steel band
        const z = Math.abs(mod(u * 14 + 0.5 * Math.abs(mod(v * 2, 1) - 0.5) * 4 + 0.6 * vnoise(u, v, 6, s + 20), 1) - 0.5) * 2;
        t += m.chevron * (smooth(0.55, 1, z) - 0.25);
    }
    t += 0.14 * (fbm(u, v, 3, s + 30, 2) - 0.5) * 2;
    // chips: flat nicks with one lit edge
    cells(u, v, m.chips, s + 40, C);
    const isChip = hash(C.ia, 3, s + 41) < 0.30;
    if (isChip) t -= m.chip * 0.5 * (1 - smooth(0.25, 0.50, C.d1));
    const lit = smooth(0.05, 0.0, C.e) * (C.ny < -0.2 ? 1 : 0.25) * (hash(Math.min(C.ia, C.ib), Math.max(C.ia, C.ib), s + 42) < 0.45 ? 1 : 0);
    // sparkle: thin bright ridges along the drag marks
    const sp = smooth(0.74, 0.90, vnoise2(u, v, m.streakU * 2, m.streakV * 2, s + 50)) * m.spark;
    t = clamp(t, 0, 1) * tone;
    const seam = 1 - smooth(0, 0.012, edgeDist);
    const g = (hash(Math.floor(u * SIZE * SS), Math.floor(v * SIZE * SS), s + 90) - 0.5) * 2 * m.grain;
    for (let c = 0; c < 3; c++) {
        const base = tint ? tint[c] : m.metal[c];
        let col = lerp(m.dark[c], base, clamp(t * 1.6, 0, 1));
        col = lerp(col, m.light[c], clamp(Math.max(sp, lit * 0.8) * tone + clamp(t - 0.62, 0, 1) * 0.9, 0, 1) * (tint ? 0.45 : 1));
        col = lerp(col, m.dark[c], seam * 0.55);
        rgb[c] = col + g;
    }
}

// ---- inside (shard language of art/damage/src/gen_fracture.js, re-tuned) ----------------------------------------
const LIGHT = [0.6, -0.8];
function shadeInside(m, u, v, A, B, rgb) {
    const s = m.seed * 1000;
    const wu = u + m.warp * (fbm(u, v, 4, s + 1, 3) - 0.5) * 2 + m.jag * (vnoise(u, v, 48, s + 5) - 0.5) * 2;
    const wv = v + m.warp * (fbm(u, v, 4, s + 2, 3) - 0.5) * 2 + m.jag * (vnoise(u, v, 48, s + 6) - 0.5) * 2;
    cells(wu, wv, m.cells, s + 10, A);
    cells(wu, wv, m.sub, s + 20, B);
    const r1 = hash(A.ia, 1, s + 30), r2 = hash(A.ia, 2, s + 30), r3 = hash(A.ia, 3, s + 30);
    const ang = r2 * 6.28318;
    let t = 0.36 + 0.52 * r1;
    const k = m.cells / m.sub, qx = lerp(A.ax, A.ax - B.ax * k, 0.8), qy = lerp(A.ay, A.ay - B.ay * k, 0.8);
    t += m.facetTilt * (qx * Math.cos(ang) + qy * Math.sin(ang));
    t -= m.coreDark * (1 - smooth(0.0, 0.62, Math.sqrt(qx * qx + qy * qy)));
    t += m.subTone * (hash(B.ia, 7, s + 40) - 0.5) * 2;
    t -= 0.10 * (1 - smooth(0, 0.05, B.e));
    t += 0.10 * (fbm(u, v, 3, s + 50, 2) - 0.5) * 2;
    const lo = Math.min(A.ia, A.ib), hi = Math.max(A.ia, A.ib);
    const pick = hash(lo, hi, s + 60), wr = hash(lo, hi, s + 61);
    const taper = smooth(0.26, 0.60, fbm(u, v, 24, s + 80, 2));
    let rim = 0;
    if (pick < m.rimShare) {
        const w = lerp(m.rimMin, m.rimMax, wr) * (0.25 + 0.75 * taper);
        rim = 1 - smooth(w * 0.55, w, A.e);
        rim *= (A.nx * LIGHT[0] + A.ny * LIGHT[1] > 0 ? 1 : 0.5) * (0.55 + 0.45 * taper);
    }
    t -= m.crease * (1 - smooth(0, 0.045, A.e)) * (1 - rim);
    t = clamp(t, 0, 1);
    const isAlt = r3 < m.altShare;
    const g = (hash(Math.floor(u * SIZE * SS), Math.floor(v * SIZE * SS), s + 90) - 0.5) * 2 * m.grain;
    for (let c = 0; c < 3; c++) {
        let col = lerp(m.deep[c], isAlt ? m.alt[c] : m.mid[c], t);
        col = lerp(col, m.edge[c], rim);
        rgb[c] = col + g;
    }
}

// ---- render, scale the mean to the family target, write ---------------------------------------------------------
function render(fn, target) {
    const f = new Float32Array(SIZE * SIZE * 3), rgb = [0, 0, 0], n = SIZE * SS, sum = [0, 0, 0];
    for (let y = 0; y < SIZE; y++) for (let x = 0; x < SIZE; x++) {
        let r = 0, g = 0, b = 0;
        for (let j = 0; j < SS; j++) for (let i = 0; i < SS; i++) {
            fn((x * SS + i + 0.5) / n, (y * SS + j + 0.5) / n, rgb);
            r += rgb[0]; g += rgb[1]; b += rgb[2];
        }
        const o = (y * SIZE + x) * 3, k = 1 / (SS * SS);
        f[o] = r * k; f[o + 1] = g * k; f[o + 2] = b * k; sum[0] += f[o]; sum[1] += f[o + 1]; sum[2] += f[o + 2];
    }
    const px = new Uint8Array(SIZE * SIZE * 3);
    for (let pass = 0, gain = [0, 1, 2].map(c => target[c] * 255 / (sum[c] / (SIZE * SIZE))); pass < 1; pass++)
        for (let i = 0; i < f.length; i++) px[i] = clamp(Math.round(f[i] * gain[i % 3]), 0, 255);
    return px;
}
function stats(file) {
    const img = readPng(file), n = img.w * img.h, mean = [0, 0, 0], lum = new Float32Array(n);
    let mn = 255, mx = 0;
    for (let i = 0; i < n; i++) {
        const r = img.px[i * 3], g = img.px[i * 3 + 1], b = img.px[i * 3 + 2];
        mean[0] += r; mean[1] += g; mean[2] += b; lum[i] = 0.2126 * r + 0.7152 * g + 0.0722 * b;
        mn = Math.min(mn, r, g, b); mx = Math.max(mx, r, g, b);
    }
    const sorted = Float32Array.from(lum).sort(), q = p => +sorted[Math.min(n - 1, Math.floor(p * n))].toFixed(1);
    // seam check: the difference across the wrap, as a share of the largest difference between any two
    // neighbouring columns / rows inside the image. Below 1 = the wrap is not the hardest line in the map.
    const d = (i, j) => Math.abs(img.px[i * 3] - img.px[j * 3]) + Math.abs(img.px[i * 3 + 1] - img.px[j * 3 + 1]) + Math.abs(img.px[i * 3 + 2] - img.px[j * 3 + 2]);
    const col = new Float64Array(img.w), row = new Float64Array(img.h);
    for (let y = 0; y < img.h; y++) for (let x = 0; x < img.w; x++) {
        const i = y * img.w + x;
        col[x] += d(i, y * img.w + (x + 1) % img.w); row[y] += d(i, ((y + 1) % img.h) * img.w + x);
    }
    const seam = a => a[a.length - 1] / Math.max(...a.subarray(0, a.length - 1));
    const wrap = Math.max(seam(col), seam(row)), inner = 1;
    return {
        file: path.basename(file), width: img.w, height: img.h, bitDepth: img.depth, sRGBChunk: img.srgb, bytes: img.bytes,
        meanRGB: mean.map(x => +(x / n).toFixed(1)), meanSRGB01: mean.map(x => +(x / n / 255).toFixed(3)), min: mn, max: mx,
        luma: { p01: q(0.01), p05: q(0.05), p50: q(0.5), p95: q(0.95), p99: q(0.99) },
        seamRatio: +(wrap / inner).toFixed(2),
    };
}

const report = { generator: 'art/breakup/src/gen_textures.js', colorSpace: 'sRGB albedo, 8-bit RGB, opaque', textures: {} };
let bad = 0;
for (const fam of design.families) {
    const A = {}, B = {}, C = {};
    const jobs = [['rim', (u, v, rgb) => shadeRim(RIM[fam.id], u, v, C, rgb), fam.rimMean],
                  ['inside', (u, v, rgb) => shadeInside(INSIDE[fam.id], u, v, A, B, rgb), fam.insideMean]];
    for (const [kind, fn, target] of jobs) {
        const file = path.join(OUT, `${fam.id}_${kind}.png`);
        writePng(file, SIZE, SIZE, render(fn, target));
        const st = stats(file); report.textures[`${fam.id}_${kind}`] = st;
        const off = Math.max(...st.meanSRGB01.map((x, i) => Math.abs(x - target[i])));
        const ok = st.min >= 6 && st.luma.p01 >= 8 && off < 0.012 && st.seamRatio < 1 && st.width === SIZE;
        if (!ok) bad++;
        console.log(`${ok ? 'ok ' : 'BAD'} ${st.file.padEnd(22)} mean ${st.meanRGB.join(',').padEnd(17)} min ${st.min} max ${st.max}  luma p01 ${st.luma.p01} p50 ${st.luma.p50} p99 ${st.luma.p99}  seam ${st.seamRatio}`);
    }
}
fs.writeFileSync(path.join(OUT, 'texture_stats.json'), JSON.stringify(report, null, 2) + '\n');
if (bad) { console.error(`${bad} texture(s) failed the checks`); process.exit(1); }
