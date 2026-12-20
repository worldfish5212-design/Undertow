// Undertow - breakup: shared helpers (periodic noise, PNG in/out). Node built-ins only.
'use strict';
const fs = require('fs'), path = require('path'), zlib = require('zlib');

function hash(x, y, s) {
    let n = Math.imul(x | 0, 374761393) ^ Math.imul(y | 0, 668265263) ^ Math.imul(s | 0, 0x9E3779B1);
    n = Math.imul(n ^ (n >>> 13), 1274126177);
    n = Math.imul(n ^ (n >>> 15), 0x85EBCA6B);
    return ((n ^ (n >>> 16)) >>> 0) / 4294967296;
}
const mod = (a, n) => ((a % n) + n) % n;
const clamp = (x, a, b) => Math.min(b, Math.max(a, x));
const smooth = (a, b, x) => { const t = clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); };
const lerp = (a, b, t) => a + (b - a) * t;

// value noise, periodic over [0,1) with separate periods per axis (so it can be stretched and still tile)
function vnoise2(u, v, pu, pv, seed) {
    const x = u * pu, y = v * pv, ix = Math.floor(x), iy = Math.floor(y);
    const fx = x - ix, fy = y - iy, sx = fx * fx * (3 - 2 * fx), sy = fy * fy * (3 - 2 * fy);
    const a = hash(mod(ix, pu), mod(iy, pv), seed), b = hash(mod(ix + 1, pu), mod(iy, pv), seed);
    const c = hash(mod(ix, pu), mod(iy + 1, pv), seed), d = hash(mod(ix + 1, pu), mod(iy + 1, pv), seed);
    return lerp(lerp(a, b, sx), lerp(c, d, sx), sy);
}
const vnoise = (u, v, p, seed) => vnoise2(u, v, p, p, seed);
function fbm(u, v, period, seed, oct) {
    let s = 0, a = 0.5, n = 0;
    for (let o = 0; o < oct; o++, period *= 2, a *= 0.5) { s += a * vnoise(u, v, period, seed + o * 17); n += a; }
    return s / n;
}
function fbm2(u, v, pu, pv, seed, oct) {
    let s = 0, a = 0.5, n = 0;
    for (let o = 0; o < oct; o++, pu *= 2, pv *= 2, a *= 0.5) { s += a * vnoise2(u, v, pu, pv, seed + o * 17); n += a; }
    return s / n;
}
// wrapped cell noise: nearest site, distance to the border with the second nearest, direction to that neighbour
function cells(u, v, N, seed, out) {
    const x = u * N, y = v * N, ix = Math.floor(x), iy = Math.floor(y);
    let d1 = 1e9, d2 = 1e9, ax = 0, ay = 0, bx = 0, by = 0, ia = 0, ib = 0;
    for (let j = -2; j <= 2; j++) for (let i = -2; i <= 2; i++) {
        const cx = ix + i, cy = iy + j, wx = mod(cx, N), wy = mod(cy, N);
        const px = cx + 0.12 + 0.76 * hash(wx, wy, seed) - x, py = cy + 0.12 + 0.76 * hash(wx, wy, seed + 1) - y;
        const d = px * px + py * py;
        if (d < d1) { d2 = d1; bx = ax; by = ay; ib = ia; d1 = d; ax = px; ay = py; ia = wx + wy * N; }
        else if (d < d2) { d2 = d; bx = px; by = py; ib = wx + wy * N; }
    }
    const sx = bx - ax, sy = by - ay, sl = Math.sqrt(sx * sx + sy * sy) || 1;
    out.d1 = Math.sqrt(d1); out.ax = ax; out.ay = ay; out.ia = ia; out.ib = ib;
    out.e = (d2 - d1) / (2 * sl); out.nx = sx / sl; out.ny = sy / sl;
    return out;
}

// ---- PNG: 8-bit RGB, sRGB chunk, filter 0 ----
function chunk(type, data) {
    const len = Buffer.alloc(4); len.writeUInt32BE(data.length);
    const body = Buffer.concat([Buffer.from(type, 'ascii'), data]);
    const crc = Buffer.alloc(4); crc.writeUInt32BE(zlib.crc32(body) >>> 0);
    return Buffer.concat([len, body, crc]);
}
function writePng(file, w, h, px) {
    const ihdr = Buffer.alloc(13);
    ihdr.writeUInt32BE(w, 0); ihdr.writeUInt32BE(h, 4); ihdr[8] = 8; ihdr[9] = 2;
    const raw = Buffer.alloc((w * 3 + 1) * h);
    for (let y = 0; y < h; y++) Buffer.from(px.buffer, px.byteOffset + y * w * 3, w * 3).copy(raw, y * (w * 3 + 1) + 1);
    fs.mkdirSync(path.dirname(file), { recursive: true });
    fs.writeFileSync(file, Buffer.concat([
        Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ihdr), chunk('sRGB', Buffer.from([0])),
        chunk('IDAT', zlib.deflateSync(raw, { level: 9 })), chunk('IEND', Buffer.alloc(0))]));
}
function readPng(file) {
    const b = fs.readFileSync(file), idat = [];
    let p = 8, w = 0, h = 0, type = 0, depth = 0, srgb = false;
    while (p < b.length) {
        const len = b.readUInt32BE(p), t = b.toString('ascii', p + 4, p + 8), d = b.subarray(p + 8, p + 8 + len);
        if (t === 'IHDR') { w = d.readUInt32BE(0); h = d.readUInt32BE(4); depth = d[8]; type = d[9]; }
        if (t === 'sRGB') srgb = true;
        if (t === 'IDAT') idat.push(d);
        p += 12 + len;
    }
    if (depth !== 8 || type !== 2) throw new Error(`${file}: not 8-bit RGB`);
    const raw = zlib.inflateSync(Buffer.concat(idat)), px = new Uint8Array(w * h * 3);
    for (let y = 0; y < h; y++) {
        if (raw[y * (w * 3 + 1)] !== 0) throw new Error('unexpected filter');
        px.set(raw.subarray(y * (w * 3 + 1) + 1, (y + 1) * (w * 3 + 1)), y * w * 3);
    }
    return { w, h, depth, type, srgb, px, bytes: b.length };
}

module.exports = { hash, mod, clamp, smooth, lerp, vnoise, vnoise2, fbm, fbm2, cells, writePng, readPng };
