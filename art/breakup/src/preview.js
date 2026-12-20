// Undertow - breakup: 3 x 3 design board, software-rendered from out/profiles.json + the six textures.
//   node art/breakup/src/preview.js   -> preview/breakup_board.png, preview/preview_stats.json, out/meshes/*.obj
// Rows: surface / submarine / aircraft. Columns: tear / buckle / blast. Each cell is real geometry built by
// breakmesh.js from the numbers in profiles.json (nothing is painted on), lit as game daylight (albedo x 2.3).
// The small frame in each cell is the same render at 1/6 size: how it reads from far away.
'use strict';
const fs = require('fs'), path = require('path');
const { clamp, lerp, hash, writePng, readPng } = require('./lib.js');
const { build, toObj } = require('./breakmesh.js');
const ROOT = path.resolve(__dirname, '..');
const doc = JSON.parse(fs.readFileSync(path.join(ROOT, 'out', 'profiles.json'), 'utf8'));

const BIG = process.argv.includes('--big');          // also write every cell at double size to preview/cells/
let CW = 440, CH = 380;
const SS = 2, PAD = 10, HEAD = 34;
const DAYLIGHT = 2.3;
// hull paint as it LOOKS in game (art/damage hullLook); the albedo is this / 2.3
const HULL = { surface: [88, 94, 99], submarine: [48, 53, 56], aircraft: [95, 107, 118] };
const OUTLINE = { surface: ['hull', 'hull', 'hull'], submarine: ['pressure', 'pressure', 'pressure'], aircraft: ['wing', 'boom', 'fuselage'] };
// which side each cell is looked at from, so that its main feature faces the viewer: [side (+1 = from +u), elevation]
const VIEW = { surface: [[1, 0.10], [-1, 0.45], [1, 0.14]], submarine: [[-1, 0.40], [1, 0.06], [-1, 0.10]], aircraft: [[1, 0.30], [-1, 0.40], [1, 0.40]] };
const OUTLINE_LABEL = { hull: 'HULL', pressure: 'HULL', wing: 'WING', boom: 'TAIL BOOM', fuselage: 'FUSELAGE' };

const toLin = new Float32Array(256); for (let i = 0; i < 256; i++) { const c = i / 255; toLin[i] = c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4; }
const lin1 = c => c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
const toS = x => { x = clamp(x, 0, 1); return 255 * (x <= 0.0031308 ? x * 12.92 : 1.055 * x ** (1 / 2.4) - 0.055); };
const EXPOSURE = DAYLIGHT ** 2.2;        // a fully lit matt surface shows at 2.3x its sRGB albedo

function tex(file) { const t = readPng(path.join(ROOT, 'out', file)); return t; }
function sample(t, u, v, out) {
    u = (u - Math.floor(u)) * t.w - 0.5; v = (v - Math.floor(v)) * t.h - 0.5;
    const x0 = Math.floor(u), y0 = Math.floor(v), fx = u - x0, fy = v - y0;
    for (let c = 0; c < 3; c++) {
        const g = (x, y) => toLin[t.px[(((y + t.h) % t.h) * t.w + ((x + t.w) % t.w)) * 3 + c]];
        out[c] = lerp(lerp(g(x0, y0), g(x0 + 1, y0), fx), lerp(g(x0, y0 + 1), g(x0 + 1, y0 + 1), fx), fy);
    }
}

const norm = v => { const l = Math.hypot(v[0], v[1], v[2]) || 1; return [v[0] / l, v[1] / l, v[2] / l]; };
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const SUN = norm([-0.30, 0.78, 0.55]);

function renderCell(family, style, outlineName, view) {
    const W = CW * SS, H = CH * SS, mesh = build(family, style, outlineName);
    const rimT = tex(family.rimTexture), insT = tex(family.insideTexture);
    const hullAlb = HULL[family.id].map(c => lin1(c / 255 / DAYLIGHT));
    const mats = {
        hull: { flat: hullAlb, id: 1 },
        rim: { t: rimT, tint: style.rimTint.map(lin1), id: 2 },
        inside: { t: insT, tint: style.insideTint.map(lin1), id: 3 },
        stub: { t: rimT, tint: style.rimTint.map(c => lin1(c * 0.78)), id: 2 },
    };
    // camera: three-quarter view onto the broken face
    let ext = 0; for (const p of mesh.sec.pts) ext = Math.max(ext, Math.hypot(p[0], p[1]));
    const wide = outlineName === 'wing';
    const target = [0, wide ? 0.0 : -0.02, -0.30], dir = norm(wide ? [0.42 * view[0], view[1], 0.82] : [0.74 * view[0], view[1], 0.58]);
    const dist = (wide ? 3.3 : 4.8) * Math.max(ext, 1.05), eye = [0, 1, 2].map(i => target[i] + dir[i] * dist);
    const fwd = norm([0, 1, 2].map(i => target[i] - eye[i])), right = norm(cross(fwd, [0, 1, 0])), up = cross(right, fwd);
    const focal = H / 2 / Math.tan(15 * Math.PI / 180);
    const proj = v => { const d = [v[0] - eye[0], v[1] - eye[1], v[2] - eye[2]], z = dot(d, fwd); return [W / 2 + dot(d, right) / z * focal, H * 0.50 - dot(d, up) / z * focal, z]; };

    const zb = new Float32Array(W * H).fill(1e9), img = new Float32Array(W * H * 3), mid = new Uint8Array(W * H);
    // sky above, sea below
    for (let y = 0; y < H; y++) {
        const f = y / H, sky = [lerp(0.46, 0.62, f * 1.7), lerp(0.56, 0.70, f * 1.7), lerp(0.70, 0.78, f * 1.7)], sea = [lerp(0.16, 0.10, (f - 0.58) * 2.4), lerp(0.25, 0.17, (f - 0.58) * 2.4), lerp(0.32, 0.23, (f - 0.58) * 2.4)];
        const c = f < 0.58 ? sky : sea;
        for (let x = 0; x < W; x++) { const o = (y * W + x) * 3; img[o] = lin1(c[0]); img[o + 1] = lin1(c[1]); img[o + 2] = lin1(c[2]); }
    }
    // shadow map from the sun (orthographic)
    const SM = 1400, sr = norm(cross(SUN, [0, 0, 1])), su = cross(sr, SUN), sdepth = new Float32Array(SM * SM).fill(1e9), SR = 4.2;
    const sproj = v => [(dot(v, sr) / SR * 0.5 + 0.5) * SM, (dot(v, su) / SR * 0.5 + 0.5) * SM, -dot(v, SUN)];
    for (const t of mesh.tris) {
        const pa = sproj(t.v[0]), pb = sproj(t.v[1]), pc = sproj(t.v[2]);
        const x0 = Math.max(0, Math.floor(Math.min(pa[0], pb[0], pc[0]))), x1 = Math.min(SM - 1, Math.ceil(Math.max(pa[0], pb[0], pc[0])));
        const y0 = Math.max(0, Math.floor(Math.min(pa[1], pb[1], pc[1]))), y1 = Math.min(SM - 1, Math.ceil(Math.max(pa[1], pb[1], pc[1])));
        const area = (pb[0] - pa[0]) * (pc[1] - pa[1]) - (pb[1] - pa[1]) * (pc[0] - pa[0]);
        if (Math.abs(area) < 1e-9) continue;
        for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) {
            const px = x + 0.5, py = y + 0.5;
            const w0 = ((pb[0] - px) * (pc[1] - py) - (pb[1] - py) * (pc[0] - px)) / area, w1 = ((pc[0] - px) * (pa[1] - py) - (pc[1] - py) * (pa[0] - px)) / area, w2 = 1 - w0 - w1;
            if (w0 < -0.01 || w1 < -0.01 || w2 < -0.01) continue;
            const z = w0 * pa[2] + w1 * pb[2] + w2 * pc[2], o = y * SM + x;
            if (z < sdepth[o]) sdepth[o] = z;
        }
    }
    const lit = (x, y, z) => {
        const p = sproj([x, y, z]), X = Math.floor(p[0]), Y = Math.floor(p[1]); let s = 0;
        for (let j = -1; j <= 1; j++) for (let i = -1; i <= 1; i++) { const xx = clamp(X + i, 0, SM - 1), yy = clamp(Y + j, 0, SM - 1); s += p[2] - 0.035 <= sdepth[yy * SM + xx] ? 1 : 0; }
        return s / 9;
    };
    const col = [0, 0, 0];
    for (const t of mesh.tris) {
        const [a, b, c] = t.v, n0 = norm(cross([b[0] - a[0], b[1] - a[1], b[2] - a[2]], [c[0] - a[0], c[1] - a[1], c[2] - a[2]]));
        const toEye = [eye[0] - a[0], eye[1] - a[1], eye[2] - a[2]], facing = dot(n0, toEye) > 0;
        // geometric winding in breakmesh is not kept consistent: decide front by "normal points away from the axis / into the gap"
        const n = facing ? n0 : [-n0[0], -n0[1], -n0[2]];
        const seesFront = facing;
        const m = mats[seesFront ? t.front : t.back];
        const pa = proj(a), pb = proj(b), pc = proj(c);
        if (pa[2] < 0.05 || pb[2] < 0.05 || pc[2] < 0.05) continue;
        const ndl = Math.max(0, dot(n, SUN)), amb = 0.30 + 0.16 * (n[1] * 0.5 + 0.5);
        const x0 = Math.max(0, Math.floor(Math.min(pa[0], pb[0], pc[0]))), x1 = Math.min(W - 1, Math.ceil(Math.max(pa[0], pb[0], pc[0])));
        const y0 = Math.max(0, Math.floor(Math.min(pa[1], pb[1], pc[1]))), y1 = Math.min(H - 1, Math.ceil(Math.max(pa[1], pb[1], pc[1])));
        const area = (pb[0] - pa[0]) * (pc[1] - pa[1]) - (pb[1] - pa[1]) * (pc[0] - pa[0]);
        if (Math.abs(area) < 1e-9) continue;
        for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) {
            const px = x + 0.5, py = y + 0.5;
            const w0 = ((pb[0] - px) * (pc[1] - py) - (pb[1] - py) * (pc[0] - px)) / area;
            const w1 = ((pc[0] - px) * (pa[1] - py) - (pc[1] - py) * (pa[0] - px)) / area, w2 = 1 - w0 - w1;
            if (w0 < 0 || w1 < 0 || w2 < 0) continue;
            const iz = w0 / pa[2] + w1 / pb[2] + w2 / pc[2], z = 1 / iz, o = y * W + x;
            if (z >= zb[o]) continue;
            zb[o] = z;
            const k0 = w0 / pa[2] * z, k1 = w1 / pb[2] * z, k2 = w2 / pc[2] * z;
            const ao = k0 * a[5] + k1 * b[5] + k2 * c[5];
            if (m.flat) {
                col[0] = m.flat[0]; col[1] = m.flat[1]; col[2] = m.flat[2];
            } else {
                sample(m.t, k0 * a[3] + k1 * b[3] + k2 * c[3], k0 * a[4] + k1 * b[4] + k2 * c[4], col);
                col[0] *= m.tint[0]; col[1] *= m.tint[1]; col[2] *= m.tint[2];
            }
            const sh = ndl > 0 ? lit(k0 * a[0] + k1 * b[0] + k2 * c[0], k0 * a[1] + k1 * b[1] + k2 * c[1], k0 * a[2] + k1 * b[2] + k2 * c[2]) : 0;
            const L = (amb * ao + 0.74 * ndl * sh) * EXPOSURE;
            img[o * 3] = col[0] * L; img[o * 3 + 1] = col[1] * L; img[o * 3 + 2] = col[2] * L; mid[o] = m.id;
        }
    }
    // downsample to the cell, keep per-material display luminance for the report
    const out = new Float32Array(CW * CH * 3), acc = { 1: [0, 0], 2: [0, 0], 3: [0, 0] };
    for (let y = 0; y < CH; y++) for (let x = 0; x < CW; x++) for (let c = 0; c < 3; c++) {
        let s = 0; for (let j = 0; j < SS; j++) for (let i = 0; i < SS; i++) s += Math.min(1, img[((y * SS + j) * W + x * SS + i) * 3 + c]);
        out[(y * CW + x) * 3 + c] = s / (SS * SS);
    }
    for (let o = 0; o < W * H; o++) if (mid[o]) {
        const Y = 0.2126 * toS(img[o * 3]) + 0.7152 * toS(img[o * 3 + 1]) + 0.0722 * toS(img[o * 3 + 2]);
        acc[mid[o]][0] += Y; acc[mid[o]][1]++;
    }
    const share = k => +(acc[k][1] / (W * H)).toFixed(4), lum = k => acc[k][1] ? +(acc[k][0] / acc[k][1]).toFixed(1) : 0;
    return { lin: out, mesh, report: { outline: outlineName, ...mesh.stats, shown: { hullY: lum(1), rimY: lum(2), insideY: lum(3) }, share: { hull: share(1), rim: share(2), inside: share(3) } } };
}

// ---- 5 x 7 lettering ------------------------------------------------------------------------------------------------
const F = {
    A: '0e11111f111111', B: '1e11111e11111e', C: '0e11101010110e', D: '1e11111111111e', E: '1f10101e10101f', F: '1f10101e101010',
    G: '0e11101711110f', H: '1111111f111111', I: '0e04040404040e', J: '0702020202120c', K: '11121418141211', L: '1010101010101f',
    M: '111b1515111111', N: '11191513111111', O: '0e11111111110e', P: '1e11111e101010', Q: '0e11111115120d', R: '1e11111e141211',
    S: '0f10100e01011e', T: '1f040404040404', U: '1111111111110e', V: '1111111111 0a04'.replace(' ', ''), W: '1111111515 1b11'.replace(' ', ''),
    X: '11110a040a1111', Y: '11110a04040404', Z: '1f01020408101f',
    0: '0e11131519110e', 1: '040c040404040e', 2: '0e11010204081f', 3: '1e01010e01011e', 4: '02060a121f0202', 5: '1f101e0101110e',
    6: '0608101e11110e', 7: '1f010204080808', 8: '0e11110e11110e', 9: '0e11110f01020c',
    '.': '00000000000404', '-': '0000000e000000', '/': '01010204081010', ' ': '00000000000000', ':': '00040400040400', '+': '0004041f040400',
};
function text(px, W, H, x, y, str, scale, rgb) {
    for (const ch of str.toUpperCase()) {
        const g = F[ch] || F[' '];
        for (let r = 0; r < 7; r++) {
            const bits = parseInt(g.substr(r * 2, 2), 16);
            for (let c = 0; c < 5; c++) if (bits & (16 >> c)) for (let j = 0; j < scale; j++) for (let i = 0; i < scale; i++) {
                const X = x + c * scale + i, Y = y + r * scale + j;
                if (X >= 0 && X < W && Y >= 0 && Y < H) { const o = (Y * W + X) * 3; px[o] = rgb[0]; px[o + 1] = rgb[1]; px[o + 2] = rgb[2]; }
            }
        }
        x += 6 * scale;
    }
}

// ---- the board ----------------------------------------------------------------------------------------------------
const BW = PAD + 3 * (CW + PAD), BH = HEAD + 3 * (CH + PAD), board = new Uint8Array(BW * BH * 3);
for (let i = 0; i < BW * BH; i++) { board[i * 3] = 17; board[i * 3 + 1] = 19; board[i * 3 + 2] = 22; }
const stats = { generator: 'art/breakup/src/preview.js', daylightGain: DAYLIGHT, cells: {} };
fs.mkdirSync(path.join(ROOT, 'out', 'meshes'), { recursive: true });
text(board, BW, BH, PAD, 10, 'UNDERTOW BREAKUP R1', 2, [150, 158, 166]);
doc.families.forEach((fam, row) => fam.styles.forEach((style, colI) => {
    const outline = OUTLINE[fam.id][colI], r = renderCell(fam, style, outline, VIEW[fam.id][colI]);
    const ox = PAD + colI * (CW + PAD), oy = HEAD + row * (CH + PAD);
    for (let y = 0; y < CH; y++) for (let x = 0; x < CW; x++) for (let c = 0; c < 3; c++) board[((oy + y) * BW + ox + x) * 3 + c] = Math.round(toS(r.lin[(y * CW + x) * 3 + c]));
    // far inset: 1/6 size, box filtered, lower right
    const K = 6, iw = Math.floor(CW / K), ih = Math.floor(CH / K), ix = ox + CW - iw - 8, iy = oy + CH - ih - 8;
    for (let y = -2; y < ih + 2; y++) for (let x = -2; x < iw + 2; x++) {
        const o = ((iy + y) * BW + ix + x) * 3;
        if (x < 0 || y < 0 || x >= iw || y >= ih) { board[o] = 232; board[o + 1] = 236; board[o + 2] = 240; continue; }
        for (let c = 0; c < 3; c++) { let s = 0; for (let j = 0; j < K; j++) for (let i = 0; i < K; i++) s += r.lin[((y * K + j) * CW + x * K + i) * 3 + c]; board[o + c] = Math.round(toS(s / (K * K))); }
    }
    text(board, BW, BH, ix, iy - 12, 'FAR 1/6', 1, [240, 244, 248]);
    text(board, BW, BH, ox + 8, oy + 8, `${fam.id} / ${style.id}`, 2, [248, 250, 252]);
    text(board, BW, BH, ox + 8, oy + 28, `${OUTLINE_LABEL[outline]}  DEPTH ${style.depth.toFixed(2)}  LIP ${style.lip.toFixed(2)}  TABS ${style.tabs.length}  RIBS ${style.ribs.length}`, 1, [226, 232, 238]);
    stats.cells[`${fam.id}_${style.id}`] = r.report;
    if (BIG) {
        CW *= 2; CH *= 2; const b = renderCell(fam, style, outline, VIEW[fam.id][colI]), px = new Uint8Array(CW * CH * 3);
        for (let i = 0; i < px.length; i++) px[i] = Math.round(toS(b.lin[i]));
        writePng(path.join(ROOT, 'preview', 'cells', `${fam.id}_${style.id}.png`), CW, CH, px); CW /= 2; CH /= 2;
    }
    fs.writeFileSync(path.join(ROOT, 'out', 'meshes', `${fam.id}_${style.id}.obj`), toObj(r.mesh, `${fam.id}_${style.id}`));
    const s = r.report;
    console.log(`${(fam.id + '/' + style.id).padEnd(17)} ${outline.padEnd(9)} tris ${s.triangles}  rim swing ${s.rimSwing}R  reach +${s.reach}R  shown Y hull ${s.shown.hullY} rim ${s.shown.rimY} inside ${s.shown.insideY}  rim share ${(s.share.rim * 100).toFixed(1)}%`);
}));
writePng(path.join(ROOT, 'preview', 'breakup_board.png'), BW, BH, board);
fs.writeFileSync(path.join(ROOT, 'preview', 'preview_stats.json'), JSON.stringify(stats, null, 2) + '\n');
console.log(`board ${BW}x${BH} -> preview/breakup_board.png`);
