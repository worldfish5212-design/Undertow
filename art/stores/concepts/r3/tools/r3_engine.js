// Undertow stores r3 concept-art engine. Node built-ins only (no packages).
// - Canvas: RGBA raster with anti-aliased polygon fill
// - Font: minimal TrueType reader (outlines) for stencil text on hulls and for sheet labels
// - Tex: a hull paint sheet laid out as (station s) x (angle theta), with marking helpers
// - Mesh builders: loft (body of stations), revolve (rings, nozzles), fin, block, plate, blades
// - render(): z-buffered software rasteriser, soft-faceted shading, orthographic or perspective
// Art only: outer appearance of fictional game props. No dimensions are drawn anywhere.
'use strict';
const fs = require('fs');
const zlib = require('zlib');

// ───────────────────────── small maths ─────────────────────────
const hex = h => [parseInt(h.slice(1, 3), 16), parseInt(h.slice(3, 5), 16), parseInt(h.slice(5, 7), 16)];
const sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
const add = (a, b) => [a[0] + b[0], a[1] + b[1], a[2] + b[2]];
const mul = (a, k) => [a[0] * k, a[1] * k, a[2] * k];
const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const norm = a => { const l = Math.hypot(a[0], a[1], a[2]) || 1; return [a[0] / l, a[1] / l, a[2] / l]; };
const D2R = Math.PI / 180;

// ───────────────────────── PNG ─────────────────────────
const crcTable = (() => { const t = new Uint32Array(256); for (let n = 0; n < 256; n++) { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; t[n] = c >>> 0; } return t; })();
function crc32(buf) { let c = 0xffffffff; for (let i = 0; i < buf.length; i++) c = crcTable[(c ^ buf[i]) & 255] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; }
function writePNG(file, w, h, rgba) {
  const raw = Buffer.alloc((w * 4 + 1) * h);
  for (let y = 0; y < h; y++) { raw[y * (w * 4 + 1)] = 0; Buffer.from(rgba.buffer, rgba.byteOffset + y * w * 4, w * 4).copy(raw, y * (w * 4 + 1) + 1); }
  const chunk = (type, data) => { const len = Buffer.alloc(4); len.writeUInt32BE(data.length); const td = Buffer.concat([Buffer.from(type), data]); const crc = Buffer.alloc(4); crc.writeUInt32BE(crc32(td)); return Buffer.concat([len, td, crc]); };
  const ihdr = Buffer.alloc(13); ihdr.writeUInt32BE(w, 0); ihdr.writeUInt32BE(h, 4); ihdr[8] = 8; ihdr[9] = 6;
  fs.writeFileSync(file, Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ihdr), chunk('IDAT', zlib.deflateSync(raw, { level: 6 })), chunk('IEND', Buffer.alloc(0))]));
}

// ───────────────────────── Canvas ─────────────────────────
class Canvas {
  constructor(w, h, bg) { this.w = w; this.h = h; this.d = new Uint8ClampedArray(w * h * 4); if (bg) { for (let i = 0; i < w * h; i++) { this.d[i * 4] = bg[0]; this.d[i * 4 + 1] = bg[1]; this.d[i * 4 + 2] = bg[2]; this.d[i * 4 + 3] = 255; } } }
  px(x, y, c, a) { if (x < 0 || y < 0 || x >= this.w || y >= this.h || a <= 0) return; const i = (y * this.w + x) * 4, d = this.d; if (a > 1) a = 1; d[i] += (c[0] - d[i]) * a; d[i + 1] += (c[1] - d[i + 1]) * a; d[i + 2] += (c[2] - d[i + 2]) * a; d[i + 3] = Math.max(d[i + 3], 255 * a); }
  rect(x0, y0, x1, y1, c, a = 1) { // anti-aliased axis-aligned rectangle
    const xa = Math.max(0, Math.floor(x0)), xb = Math.min(this.w - 1, Math.ceil(x1) - 1), ya = Math.max(0, Math.floor(y0)), yb = Math.min(this.h - 1, Math.ceil(y1) - 1);
    for (let y = ya; y <= yb; y++) { const cy = Math.min(y + 1, y1) - Math.max(y, y0); if (cy <= 0) continue; for (let x = xa; x <= xb; x++) { const cx = Math.min(x + 1, x1) - Math.max(x, x0); if (cx > 0) this.px(x, y, c, a * cx * cy); } }
  }
  fill(contours, c, a = 1) { // non-zero winding, 4 sub-scanlines
    let ymin = 1e9, ymax = -1e9, xmin = 1e9, xmax = -1e9; const edges = [];
    for (const ct of contours) for (let i = 0; i < ct.length; i++) { const p = ct[i], q = ct[(i + 1) % ct.length]; if (p[1] !== q[1]) edges.push([p[0], p[1], q[0], q[1]]); ymin = Math.min(ymin, p[1]); ymax = Math.max(ymax, p[1]); xmin = Math.min(xmin, p[0]); xmax = Math.max(xmax, p[0]); }
    const ya = Math.max(0, Math.floor(ymin)), yb = Math.min(this.h - 1, Math.floor(ymax)), xa = Math.max(0, Math.floor(xmin)), xb = Math.min(this.w - 1, Math.floor(xmax)); if (xb < xa || yb < ya) return;
    const cov = new Float32Array(xb - xa + 2), SS = 4;
    for (let y = ya; y <= yb; y++) {
      cov.fill(0);
      for (let s = 0; s < SS; s++) {
        const sy = y + (s + 0.5) / SS, xs = [];
        for (const e of edges) if ((e[1] <= sy) !== (e[3] <= sy)) xs.push([e[0] + (sy - e[1]) * (e[2] - e[0]) / (e[3] - e[1]), e[3] > e[1] ? 1 : -1]);
        xs.sort((p, q) => p[0] - q[0]); let wind = 0, start = 0;
        for (const x of xs) { if (wind === 0) start = x[0]; wind += x[1]; if (wind === 0) { const A = Math.max(start, xa), B = Math.min(x[0], xb + 1); for (let px = Math.floor(A); px < B; px++) cov[px - xa] += (Math.min(B, px + 1) - Math.max(A, px)) / SS; } }
      }
      for (let x = xa; x <= xb; x++) if (cov[x - xa] > 0.003) this.px(x, y, c, a * cov[x - xa]);
    }
  }
  line(x0, y0, x1, y1, wd, c, a = 1) { const dx = x1 - x0, dy = y1 - y0, l = Math.hypot(dx, dy) || 1, nx = -dy / l * wd / 2, ny = dx / l * wd / 2; this.fill([[[x0 + nx, y0 + ny], [x1 + nx, y1 + ny], [x1 - nx, y1 - ny], [x0 - nx, y0 - ny]]], c, a); }
  blit(img, x, y) { // img: {w,h,d} RGBA straight alpha
    x = Math.round(x); y = Math.round(y);
    for (let j = 0; j < img.h; j++) { const yy = y + j; if (yy < 0 || yy >= this.h) continue; for (let i = 0; i < img.w; i++) { const xx = x + i; if (xx < 0 || xx >= this.w) continue; const s = (j * img.w + i) * 4, a = img.d[s + 3] / 255; if (a <= 0) continue; const t = (yy * this.w + xx) * 4; this.d[t] += (img.d[s] - this.d[t]) * a; this.d[t + 1] += (img.d[s + 1] - this.d[t + 1]) * a; this.d[t + 2] += (img.d[s + 2] - this.d[t + 2]) * a; this.d[t + 3] = 255; } }
  }
  save(file) { writePNG(file, this.w, this.h, this.d); }
}

// ───────────────────────── TrueType outlines ─────────────────────────
class Font {
  constructor(file) {
    const b = this.b = fs.readFileSync(file); let off = 0; if (b.toString('latin1', 0, 4) === 'ttcf') off = b.readUInt32BE(12);
    const n = b.readUInt16BE(off + 4); this.t = {};
    for (let i = 0; i < n; i++) { const o = off + 12 + i * 16; this.t[b.toString('latin1', o, o + 4)] = b.readUInt32BE(o + 8); }
    this.upm = b.readUInt16BE(this.t.head + 18); this.locFmt = b.readInt16BE(this.t.head + 50); this.nHM = b.readUInt16BE(this.t.hhea + 34);
    const cm = this.t.cmap, nt = b.readUInt16BE(cm + 2); this.c4 = 0; this.c12 = 0;
    for (let i = 0; i < nt; i++) { const pid = b.readUInt16BE(cm + 4 + i * 8), o = cm + b.readUInt32BE(cm + 8 + i * 8), f = b.readUInt16BE(o); if (f === 4 && (pid === 3 || pid === 0)) this.c4 = o; if (f === 12) this.c12 = o; }
    this.cache = new Map();
  }
  gid(cp) {
    const b = this.b;
    if (this.c4) { const o = this.c4, sc = b.readUInt16BE(o + 6) / 2; for (let i = 0; i < sc; i++) { const end = b.readUInt16BE(o + 14 + i * 2); if (cp <= end) { const st = b.readUInt16BE(o + 16 + sc * 2 + i * 2); if (cp < st) return 0; const dl = b.readInt16BE(o + 16 + sc * 4 + i * 2), ro = b.readUInt16BE(o + 16 + sc * 6 + i * 2); if (ro === 0) return (cp + dl) & 0xffff; const g = b.readUInt16BE(o + 16 + sc * 6 + i * 2 + ro + (cp - st) * 2); return g ? (g + dl) & 0xffff : 0; } } }
    return 0;
  }
  adv(g) { const b = this.b, i = Math.min(g, this.nHM - 1); return b.readUInt16BE(this.t.hmtx + i * 4); }
  glyph(g) { // → contours in font units, y up
    if (this.cache.has(g)) return this.cache.get(g);
    const b = this.b, lo = this.t.loca, o0 = this.locFmt ? b.readUInt32BE(lo + g * 4) : b.readUInt16BE(lo + g * 2) * 2, o1 = this.locFmt ? b.readUInt32BE(lo + g * 4 + 4) : b.readUInt16BE(lo + g * 2 + 2) * 2;
    let out = [];
    if (o1 > o0) {
      let p = this.t.glyf + o0; const nc = b.readInt16BE(p); p += 10;
      if (nc >= 0) {
        const ends = []; for (let i = 0; i < nc; i++) { ends.push(b.readUInt16BE(p)); p += 2; } const np = nc ? ends[nc - 1] + 1 : 0; p += 2 + b.readUInt16BE(p);
        const fl = []; while (fl.length < np) { const f = b[p++]; fl.push(f); if (f & 8) { let r = b[p++]; while (r--) fl.push(f); } }
        const xs = [], ys = []; let v = 0;
        for (let i = 0; i < np; i++) { const f = fl[i]; if (f & 2) { const d = b[p++]; v += f & 16 ? d : -d; } else if (!(f & 16)) { v += b.readInt16BE(p); p += 2; } xs.push(v); } v = 0;
        for (let i = 0; i < np; i++) { const f = fl[i]; if (f & 4) { const d = b[p++]; v += f & 32 ? d : -d; } else if (!(f & 32)) { v += b.readInt16BE(p); p += 2; } ys.push(v); }
        let s = 0;
        for (const e of ends) {
          const pts = []; for (let i = s; i <= e; i++) pts.push([xs[i], ys[i], fl[i] & 1]); s = e + 1; if (pts.length < 2) continue;
          const full = []; for (let i = 0; i < pts.length; i++) { const a = pts[i], c = pts[(i + 1) % pts.length]; full.push(a); if (!a[2] && !c[2]) full.push([(a[0] + c[0]) / 2, (a[1] + c[1]) / 2, 1]); }
          let st = full.findIndex(q => q[2]); if (st < 0) continue; const ct = [], n = full.length;
          for (let i = 0; i < n; i++) { const a = full[(st + i) % n]; if (a[2]) ct.push([a[0], a[1]]); else { const p0 = full[(st + i - 1 + n) % n], p2 = full[(st + i + 1) % n]; for (let k = 1; k < 6; k++) { const t = k / 6, u = 1 - t; ct.push([u * u * p0[0] + 2 * u * t * a[0] + t * t * p2[0], u * u * p0[1] + 2 * u * t * a[1] + t * t * p2[1]]); } } }
          out.push(ct);
        }
      } else {
        for (;;) {
          const f = b.readUInt16BE(p), gi = b.readUInt16BE(p + 2); p += 4; let dx, dy;
          if (f & 1) { dx = b.readInt16BE(p); dy = b.readInt16BE(p + 2); p += 4; } else { dx = b.readInt8(p); dy = b.readInt8(p + 1); p += 2; }
          let a = 1, bb = 0, c = 0, d = 1; const f2 = () => { const v = b.readInt16BE(p) / 16384; p += 2; return v; };
          if (f & 8) a = d = f2(); else if (f & 64) { a = f2(); d = f2(); } else if (f & 128) { a = f2(); bb = f2(); c = f2(); d = f2(); }
          for (const ct of this.glyph(gi)) out.push(ct.map(q => [q[0] * a + q[1] * c + dx, q[0] * bb + q[1] * d + dy]));
          if (!(f & 32)) break;
        }
      }
    }
    this.cache.set(g, out); return out;
  }
  // layout: returns {contours:[...], width} in em units scaled by size; origin at left baseline, y down
  layout(str, size, stretch = 1) { const k = size / this.upm; let x = 0; const cs = []; for (const ch of str) { const g = this.gid(ch.codePointAt(0)); for (const ct of this.glyph(g)) cs.push(ct.map(q => [(x + q[0]) * k * stretch, -q[1] * k])); x += this.adv(g); } return { contours: cs, width: x * k * stretch }; }
  draw(cv, str, x, y, size, c, align = 'l', a = 1) { const L = this.layout(str, size); const ox = align === 'r' ? x - L.width : align === 'c' ? x - L.width / 2 : x; cv.fill(L.contours.map(ct => ct.map(q => [q[0] + ox, q[1] + y])), c, a); return L.width; }
}

// ───────────────────────── hull paint sheet ─────────────────────────
// x = station s (nose → tail), y = theta (0° = top, 90° = the side seen in the side view), wraps.
const FIN = { paint: 0, rubber: 1, anechoic: 2, steel: 3, copper: 4, bronze: 5, dark_steel: 6 };
const FINSPEC = [[0.10, 14], [0.03, 6], [0.02, 5], [0.45, 26], [0.5, 22], [0.4, 22], [0.25, 18]];
class Tex {
  constructor(s0, s1, rRef, font) { this.s0 = s0; this.s1 = s1; this.r = rRef; this.font = font; this.w = 2600; this.ppm = this.w / (s1 - s0); this.h = Math.max(320, Math.min(1500, Math.round(2 * Math.PI * rRef * this.ppm))); this.ypm = this.h / (2 * Math.PI * rRef); this.cv = new Canvas(this.w, this.h, [128, 128, 128]); this.fin = new Uint8Array(this.w * this.h); }
  X(s) { return (s - this.s0) * this.ppm; } Y(th) { return th / 360 * this.h; }
  _wrap(fn) { fn(0); fn(-this.h); fn(this.h); }
  _fin(x0, y0, x1, y1, f) { for (let y = Math.max(0, Math.round(y0)); y < Math.min(this.h, Math.round(y1)); y++) for (let x = Math.max(0, Math.round(x0)); x < Math.min(this.w, Math.round(x1)); x++) this.fin[y * this.w + x] = f; }
  zone(s0, s1, col, fin = 'paint', th0 = 0, th1 = 360) { const c = hex(col); this._wrap(o => { this.cv.rect(this.X(s0), this.Y(th0) + o, this.X(s1), this.Y(th1) + o, c); this._fin(this.X(s0), this.Y(th0) + o, this.X(s1), this.Y(th1) + o, FIN[fin]); }); }
  band(s, w, col, fin = 'paint') { this.zone(s - w / 2, s + w / 2, col, fin); }
  shade(s0, s1, th0, th1, k) { const d = this.cv.d; this._wrap(o => { for (let y = Math.max(0, Math.round(this.Y(th0) + o)); y < Math.min(this.h, Math.round(this.Y(th1) + o)); y++) for (let x = Math.max(0, Math.round(this.X(s0))); x < Math.min(this.w, Math.round(this.X(s1))); x++) { const i = (y * this.w + x) * 4; d[i] *= k; d[i + 1] *= k; d[i + 2] *= k; } }); }
  seam(s, rivets = true) { const lw = 0.005; this.shade(s - lw / 2, s + lw / 2, 0, 360, 0.62); if (rivets) { const n = Math.max(8, Math.round(2 * Math.PI * this.r / 0.07)); for (let k = 0; k < n; k++) for (const sg of [-1, 1]) this.shade(s + sg * 0.018 - 0.004, s + sg * 0.018 + 0.004, (k + 0.5) * 360 / n - 0.004 / this.r / D2R / 2, (k + 0.5) * 360 / n + 0.004 / this.r / D2R / 2, 0.7); } }
  rectM(s, th, w, h, col, mirror = true) { const c = hex(col), hy = h * this.ypm / 2; for (const t of mirror ? [th, 360 - th] : [th]) this._wrap(o => this.cv.rect(this.X(s - w / 2), this.Y(t) - hy + o, this.X(s + w / 2), this.Y(t) + hy + o, c)); }
  frame(s, th, w, h, col, dash = false, mirror = true, lw = 0.006) {
    const seg = (sa, sb, ha, hb) => this.rectM((sa + sb) / 2, th + (ha + hb) / 2 / this.r / D2R, Math.abs(sb - sa) + (ha === hb ? 0 : lw), Math.abs(hb - ha) + (ha === hb ? lw : 0), col, false);
    const all = () => { if (!dash) { seg(s - w / 2, s + w / 2, -h / 2, -h / 2); seg(s - w / 2, s + w / 2, h / 2, h / 2); seg(s - w / 2, s - w / 2, -h / 2, h / 2); seg(s + w / 2, s + w / 2, -h / 2, h / 2); } else { const d = Math.min(0.03, w / 4.6, h / 2.6), g = d * 0.6; for (let x = -w / 2; x < w / 2 - 1e-6; x += d + g) { const e = Math.min(x + d, w / 2); seg(s + x, s + e, -h / 2, -h / 2); seg(s + x, s + e, h / 2, h / 2); } for (let y = -h / 2; y < h / 2 - 1e-6; y += d + g) { const e = Math.min(y + d, h / 2); seg(s - w / 2, s - w / 2, y, e); seg(s + w / 2, s + w / 2, y, e); } } };
    all(); if (mirror) { const t0 = th; th = 360 - th; all(); th = t0; }
  }
  poly(s, th, pts, col, mirror = true) { // pts in metres (ds, dh) relative to centre; dh along the girth
    const c = hex(col); for (const [t, f] of mirror ? [[th, 1], [360 - th, -1]] : [[th, 1]]) this._wrap(o => this.cv.fill(pts.map(ct => ct.map(q => [this.X(s + f * q[0]), this.Y(t) + o + f * q[1] * this.ypm])), c));
  }
  text(str, s, th, hm, col, mirror = true, stretch = 1.16) {
    const c = hex(col), L = this.font.layout(str, 1, stretch), cap = 0.72; // em units
    for (const [t, f] of mirror ? [[th, 1], [360 - th, -1]] : [[th, 1]]) this._wrap(o => { const cs = L.contours.map(ct => ct.map(q => [this.X(s + f * (q[0] - L.width / 2) * hm / cap), this.Y(t) + o + f * (q[1] + cap / 2) * hm / cap * this.ypm])); for (const dx of [-0.8, 0, 0.8]) this.cv.fill(cs.map(ct => ct.map(q => [q[0] + dx, q[1]])), c); });
  }
  cross(s, th, sz, col) { this.frame(s, th, sz, sz, col, false, true, 0.007); const a = sz / 2, w = 0.0035; this.poly(s, th, [[[-a, -a + w], [-a + w, -a], [a, a - w], [a - w, a]], [[a, -a + w], [a - w, -a], [-a, a - w], [-a + w, a]]], col); }
  lift(s, th, col) { const r = 0.022, w = 0.004, ring = (R, dir) => { const p = []; for (let k = 0; k < 20; k++) { const a = dir * k / 20 * 2 * Math.PI; p.push([R * Math.cos(a), R * Math.sin(a)]); } return p; }; this.poly(s, th, [ring(r, 1), ring(r - w, -1)], col); this.rectM(s, th, 0.066, w, col); this.rectM(s, th, w, 0.066, col); }
  arrows(s, th, hm, col) { const w = hm * 0.16; for (let k = 0; k < 3; k++) { const x = (k - 1) * hm * 0.62; this.poly(s, th, [[[x - hm * 0.25, 0], [x + hm * 0.2, -hm / 2], [x + hm * 0.2 + w, -hm / 2], [x - hm * 0.25 + w, 0], [x + hm * 0.2 + w, hm / 2], [x + hm * 0.2, hm / 2]]], col); } }
  hatch(s, th, w, h, col) { const n = Math.max(3, Math.round(w / 0.035)), d = w / n; const pts = []; for (let k = 0; k < n; k++) { const x = -w / 2 + k * d; pts.push([[x, h / 2], [x + d * 0.5, h / 2], [x + d * 0.5 + h * 0.6, -h / 2], [x + h * 0.6, -h / 2]]); } this.poly(s, th, pts, col); }
  slots(s, n, w, h, col, th0 = 9) { for (let k = 0; k < n; k++) this.rectM(s, th0 + k * 360 / n, w, h, col, false); }
  tag(s, th) { this.rectM(s, th, 0.05, 0.022, '#762A28'); }
  hinge(s, th, col = '#2F2F31') { this.rectM(s - 0.03, th, 0.035, 0.016, col); this.rectM(s + 0.03, th, 0.035, 0.016, col); }
  patch(s, th, col, w = 0.11, h = 0.07) { this.rectM(s, th, w, h, col); this.frame(s, th, w, h, '#A5A6A5', false, true, 0.004); }
  tiles(s0, s1, size) { for (let s = s0; s < s1; s += size) this.shade(s - 0.002, s + 0.002, 0, 360, 0.82); const n = Math.round(2 * Math.PI * this.r / size); for (let k = 0; k < n; k++) for (let s = s0, j = 0; s < s1; s += size, j++) { const t = (k + (j % 2) * 0.5) * 360 / n; this.shade(s, Math.min(s1, s + size), t - 0.15, t + 0.15, 0.82); } }
  lineS(th, s0, s1, col, lw = 0.005) { this.rectM((s0 + s1) / 2, th, s1 - s0, lw, col); }
  weather(seed = 1) { // soft mottling + faint streaks along the length; keeps paint looking handled, not dirty
    let r = seed * 9301 + 49297; const rnd = () => (r = (r * 233280 + 12345) % 2147483647) / 2147483647; const gw = 48, gh = 24, g = new Float32Array((gw + 1) * (gh + 1)); for (let i = 0; i < g.length; i++) g[i] = rnd(); for (let x = 0; x <= gw; x++) g[gh * (gw + 1) + x] = g[x];
    const st = new Float32Array(this.h); for (let i = 0; i < this.h; i++) st[i] = rnd(); const d = this.cv.d;
    for (let y = 0; y < this.h; y++) { const fy = y / this.h * gh, y0 = Math.floor(fy), ty = fy - y0; for (let x = 0; x < this.w; x++) { const fx = x / this.w * gw, x0 = Math.floor(fx), tx = fx - x0; const v = (g[y0 * (gw + 1) + x0] * (1 - tx) + g[y0 * (gw + 1) + x0 + 1] * tx) * (1 - ty) + (g[(y0 + 1) * (gw + 1) + x0] * (1 - tx) + g[(y0 + 1) * (gw + 1) + x0 + 1] * tx) * ty; const k = 0.94 + 0.09 * v + 0.025 * (st[y] - 0.5) + 0.02 * (rnd() - 0.5); const i = (y * this.w + x) * 4; d[i] *= k; d[i + 1] *= k; d[i + 2] *= k; } }
  }
}

// ───────────────────────── mesh builders ─────────────────────────
class Mesh {
  constructor(font) { this.t = []; this.font = font; }
  tri(p, mat, n = null, uv = null) { this.t.push({ p, n, uv, mat }); }
  quad(a, b, c, d, mat, na, nb, nc, nd, ua, ub, uc, ud) { this.tri([a, b, c], mat, na ? [na, nb, nc] : null, ua ? [ua, ub, uc] : null); this.tri([a, c, d], mat, na ? [na, nc, nd] : null, ua ? [ua, uc, ud] : null); }
  // st: [s, r, {wx, wy, sq, dy}] — repeat a station s with two radii for a hard step.
  loft(st, o = {}) {
    const N = o.sides || 20, ph = o.phase || 0, s0 = st[0][0], s1 = st[st.length - 1][0], rRef = o.rRef || Math.max(...st.map(q => q[1]));
    const T = new Tex(s0, s1, rRef, this.font); if (o.paint) o.paint(T); const mat = { tex: T };
    const P = (i, k) => { const q = st[i], e = q[2] || {}, th = 2 * Math.PI * (k + ph) / N, a = q[1] * (e.wx || 1), b = q[1] * (e.wy || 1), p = 2 + 6 * (e.sq || 0), cs = Math.cos(th), sn = Math.sin(th), rho = Math.pow(Math.pow(Math.abs(sn), p) + Math.pow(Math.abs(cs), p), -1 / p); return [q[0], b * rho * cs + (e.dy || 0), a * rho * sn]; };
    const NS = st.length, V = [], Nn = [];
    for (let i = 0; i < NS; i++) { V.push([]); for (let k = 0; k <= N; k++) V[i].push(P(i, k)); }
    for (let i = 0; i < NS; i++) { Nn.push([]); for (let k = 0; k <= N; k++) { const dth = sub(P(i, k + 1), P(i, k - 1)); let ia = Math.max(0, i - 1), ib = Math.min(NS - 1, i + 1); let ds = sub(V[ib][k], V[ia][k]); if (Math.abs(ds[0]) < 1e-6) ds = [1e-4, ds[1], ds[2]]; Nn[i].push(norm(cross(dth, ds))); } }
    for (let i = 0; i < NS - 1; i++) { if (st[i + 1][0] - st[i][0] < 1e-7 && Math.abs(st[i + 1][1] - st[i][1]) < 1e-7) continue; const fl = st[i + 1][0] - st[i][0] < 1e-7; for (let k = 0; k < N; k++) { const u0 = (st[i][0] - s0) / (s1 - s0), u1 = (st[i + 1][0] - s0) / (s1 - s0), v0 = (k + ph) / N, v1 = (k + 1 + ph) / N; const nx = fl ? [st[i + 1][1] > st[i][1] ? -1 : 1, 0, 0] : null; this.quad(V[i][k], V[i][k + 1], V[i + 1][k + 1], V[i + 1][k], mat, nx || Nn[i][k], nx || Nn[i][k + 1], nx || Nn[i + 1][k + 1], nx || Nn[i + 1][k], [u0, v0], [u0, v1], [u1, v1], [u1, v0]); } }
    const cap = (i, col, fin, dir) => { const c = [st[i][0], (st[i][2] || {}).dy || 0, 0], m = { color: hex(col), fin: FIN[fin || 'paint'] }; for (let k = 0; k < N; k++) this.tri([c, V[i][k], V[i][k + 1]], m, [[dir, 0, 0], [dir, 0, 0], [dir, 0, 0]]); };
    if (o.capF) cap(0, o.capF, o.capFfin, -1); if (o.capB) cap(NS - 1, o.capB, o.capBfin, 1);
    return T;
  }
  // profile: [[s, r], ...] revolved; consecutive points form faces (close it yourself by repeating the first point)
  revolve(prof, col, fin = 'paint', o = {}) {
    const N = o.sides || 20, ph = o.phase || 0, m = { color: hex(col), fin: FIN[fin] }, pt = (q, k) => { const th = 2 * Math.PI * (k + ph) / N; return [q[0], q[1] * Math.cos(th), q[1] * Math.sin(th)]; };
    for (let i = 0; i < prof.length - 1; i++) { const a = prof[i], b = prof[i + 1], ds = b[0] - a[0], dr = b[1] - a[1], l = Math.hypot(ds, dr) || 1; let ns = -dr / l, nr = ds / l; if (o.flip) { ns = -ns; nr = -nr; } for (let k = 0; k < N; k++) { const nk = kk => { const th = 2 * Math.PI * (kk + ph) / N; return [ns, nr * Math.cos(th), nr * Math.sin(th)]; }; this.quad(pt(a, k), pt(a, k + 1), pt(b, k + 1), pt(b, k), m, nk(k), nk(k + 1), nk(k + 1), nk(k)); } }
  }
  ring(s0, s1, rOut, rIn, col, fin = 'paint', o = {}) { const c = Math.min(0.012, (s1 - s0) * 0.2); this.revolve([[s0, rIn], [s0, rOut - c], [s0 + c, rOut], [s1 - c, rOut], [s1, rOut - c], [s1, rIn]], col, fin, o); if (o.inner) this.revolve([[s0, rIn], [s1, rIn]], o.inner, fin, { ...o, flip: true }); }
  nozzle(s0, s1, r0, r1, col, fin = 'copper', o = {}) { const w = 0.012; this.revolve([[s0, r0], [s1, r1], [s1, r1 - w]], col, fin, o); this.revolve([[s1, r1 - w], [s1 - (s1 - s0) * 1.4, r1 * 0.4], [s1 - (s1 - s0) * 1.4, 0]], '#0E0E0F', 'rubber', { ...o, flip: true }); }
  plate(pts, tv, col, fin = 'paint', taper = null) { // pts: 3D polygon (fan-triangulated), tv: half-thickness vector (or fn(i) → vector)
    const m = { color: hex(col), fin: FIN[fin] }, T = i => (typeof tv === 'function' ? tv(i) : tv), A = pts.map((p, i) => add(p, T(i))), B = pts.map((p, i) => sub(p, T(i))), n = pts.length;
    for (let i = 1; i < n - 1; i++) { this.tri([A[0], A[i], A[i + 1]], m); this.tri([B[0], B[i + 1], B[i]], m); }
    for (let i = 0; i < n; i++) { const j = (i + 1) % n; this.quad(A[i], A[j], B[j], B[i], m); }
  }
  fin(thDeg, pts, t, col, fin = 'paint', taper = 0.45) { const th = thDeg * D2R, er = [0, Math.cos(th), Math.sin(th)], et = [0, -Math.sin(th), Math.cos(th)], rs = pts.map(q => q[1]), r0 = Math.min(...rs), r1 = Math.max(...rs); this.plate(pts.map(q => add([q[0], 0, 0], mul(er, q[1]))), i => mul(et, t / 2 * (1 - (1 - taper) * (pts[i][1] - r0) / Math.max(1e-6, r1 - r0))), col, fin); }
  fins(n, phase, pts, t, col, fin, taper) { for (let k = 0; k < n; k++) this.fin(phase + k * 360 / n, pts, t, col, fin, taper); }
  block(thDeg, s0, s1, r0, h, w, col, fin = 'paint', slope = true) { const b = slope ? Math.min(h, (s1 - s0) * 0.35) : 0; this.fin(thDeg, [[s0, r0 - 0.012], [s0 + b, r0 + h], [s1 - b, r0 + h], [s1, r0 - 0.012]], w, col, fin, 1); }
  blades(n, s, r0, r1, chord, pitchDeg, col, fin = 'bronze', phase = 0) { const p = pitchDeg * D2R; for (let k = 0; k < n; k++) { const th = (phase + k * 360 / n) * D2R, er = [0, Math.cos(th), Math.sin(th)], et = [0, -Math.sin(th), Math.cos(th)], c = add(mul(et, Math.cos(p)), [Math.sin(p), 0, 0]), nv = norm(cross(c, er)), at = (r, k2) => add(add([s, 0, 0], mul(er, r)), mul(c, k2 * chord / 2)); this.plate([at(r0, -0.7), at(r1, -1), at(r1, 1), at(r0, 0.7)], mul(nv, 0.006), col, fin); } }
}

// ───────────────────────── renderer ─────────────────────────
const LIGHT = norm([-0.30, 0.74, 0.60]), FILL = norm([0.55, -0.55, 0.62]), HALF = norm(add(LIGHT, [0, 0, 1]));
const CAM = {
  side: { f: [0, 0, -1], u: [0, 1, 0] }, top: { f: [0, -1, 0], u: [0, 0, -1] }, front: { f: [1, 0, 0], u: [0, 1, 0] }, rear: { f: [-1, 0, 0], u: [0, 1, 0] },
  perspA: { f: norm([0.66, -0.36, -0.66]), u: [0, 1, 0], persp: 3.2 }, perspB: { f: norm([-0.64, -0.36, -0.68]), u: [0, 1, 0], persp: 3.2 },
};
// opt: {scale} px per metre, or {fit:[w,h]}; returns {w,h,d,scale}
function render(mesh, cam, opt) {
  const f = norm(cam.f), r = norm(cross(f, cam.u)), u = cross(r, f), SS = opt.ss || 3;
  let lo = [1e9, 1e9, 1e9], hi = [-1e9, -1e9, -1e9]; for (const t of mesh.t) for (const p of t.p) for (let i = 0; i < 3; i++) { lo[i] = Math.min(lo[i], p[i]); hi[i] = Math.max(hi[i], p[i]); }
  const c = mul(add(lo, hi), 0.5), size = Math.hypot(hi[0] - lo[0], hi[1] - lo[1], hi[2] - lo[2]), dist = cam.persp ? cam.persp * size : 0;
  const proj = p => { const q = sub(p, c); let x = dot(q, r), y = dot(q, u), z = dot(q, f); if (dist) { const k = dist / (dist + z); x *= k; y *= k; } return [x, y, z]; };
  const PT = mesh.t.map(t => t.p.map(proj)); let x0 = 1e9, x1 = -1e9, y0 = 1e9, y1 = -1e9; for (const t of PT) for (const p of t) { x0 = Math.min(x0, p[0]); x1 = Math.max(x1, p[0]); y0 = Math.min(y0, p[1]); y1 = Math.max(y1, p[1]); }
  const pad = 6, scale = opt.scale || Math.min((opt.fit[0] - 2 * pad) / (x1 - x0), (opt.fit[1] - 2 * pad) / (y1 - y0)), W = Math.ceil((x1 - x0) * scale) + 2 * pad, H = Math.ceil((y1 - y0) * scale) + 2 * pad, w = W * SS, h = H * SS, k = scale * SS;
  const zb = new Float32Array(w * h).fill(1e9), col = new Uint8ClampedArray(w * h * 3), hit = new Uint8Array(w * h);
  for (let ti = 0; ti < mesh.t.length; ti++) {
    const t = mesh.t[ti], P = PT[ti].map(p => [(p[0] - x0) * k + pad * SS, (y1 - p[1]) * k + pad * SS, p[2]]);
    const area = (P[1][0] - P[0][0]) * (P[2][1] - P[0][1]) - (P[2][0] - P[0][0]) * (P[1][1] - P[0][1]); if (Math.abs(area) < 1e-9) continue;
    let fn = norm(cross(sub(t.p[1], t.p[0]), sub(t.p[2], t.p[0]))); let fc = [dot(fn, r), dot(fn, u), -dot(fn, f)];
    const ncs = t.n ? t.n.map(n => [dot(n, r), dot(n, u), -dot(n, f)]) : null;
    if (ncs) { const avg = add(add(ncs[0], ncs[1]), ncs[2]); if (dot(avg, fc) < 0) fc = mul(fc, -1); } else if (fc[2] < 0) fc = mul(fc, -1);
    const bx0 = Math.max(0, Math.floor(Math.min(P[0][0], P[1][0], P[2][0]))), bx1 = Math.min(w - 1, Math.ceil(Math.max(P[0][0], P[1][0], P[2][0]))), by0 = Math.max(0, Math.floor(Math.min(P[0][1], P[1][1], P[2][1]))), by1 = Math.min(h - 1, Math.ceil(Math.max(P[0][1], P[1][1], P[2][1])));
    const m = t.mat, tex = m.tex;
    for (let y = by0; y <= by1; y++) for (let x = bx0; x <= bx1; x++) {
      const px = x + 0.5, py = y + 0.5;
      const w0 = ((P[1][0] - px) * (P[2][1] - py) - (P[2][0] - px) * (P[1][1] - py)) / area, w1 = ((P[2][0] - px) * (P[0][1] - py) - (P[0][0] - px) * (P[2][1] - py)) / area, w2 = 1 - w0 - w1;
      if (w0 < -1e-4 || w1 < -1e-4 || w2 < -1e-4) continue; const z = w0 * P[0][2] + w1 * P[1][2] + w2 * P[2][2], i = y * w + x; if (z >= zb[i]) continue; zb[i] = z; hit[i] = 1;
      let n = fc; if (ncs) { const s = [w0 * ncs[0][0] + w1 * ncs[1][0] + w2 * ncs[2][0], w0 * ncs[0][1] + w1 * ncs[1][1] + w2 * ncs[2][1], w0 * ncs[0][2] + w1 * ncs[1][2] + w2 * ncs[2][2]]; n = norm([fc[0] * 0.5 + s[0] * 0.5, fc[1] * 0.5 + s[1] * 0.5, fc[2] * 0.5 + s[2] * 0.5]); }
      let a0, a1, a2, fi;
      if (tex) { let uu = w0 * t.uv[0][0] + w1 * t.uv[1][0] + w2 * t.uv[2][0], vv = w0 * t.uv[0][1] + w1 * t.uv[1][1] + w2 * t.uv[2][1]; vv -= Math.floor(vv); const tx = Math.min(tex.w - 1, Math.max(0, Math.floor(uu * tex.w))), ty = Math.min(tex.h - 1, Math.floor(vv * tex.h)), j = (ty * tex.w + tx) * 4; a0 = tex.cv.d[j]; a1 = tex.cv.d[j + 1]; a2 = tex.cv.d[j + 2]; fi = tex.fin[ty * tex.w + tx]; }
      else { a0 = m.color[0]; a1 = m.color[1]; a2 = m.color[2]; fi = m.fin; }
      const d1 = Math.max(0, dot(n, LIGHT)), d2 = Math.max(0, dot(n, FILL)), sp = FINSPEC[fi], sh = 0.50 + 0.74 * d1 + 0.14 * d2, spec = sp[0] * Math.pow(Math.max(0, dot(n, HALF)), sp[1]) * 255, rim = fi >= 3 ? 1.06 : 1;
      col[i * 3] = a0 * sh * rim + spec; col[i * 3 + 1] = a1 * sh * rim + spec; col[i * 3 + 2] = a2 * sh * rim + spec;
    }
  }
  const out = new Uint8ClampedArray(W * H * 4);
  for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) { let R = 0, G = 0, B = 0, n = 0; for (let j = 0; j < SS; j++) for (let i = 0; i < SS; i++) { const q = (y * SS + j) * w + x * SS + i; if (hit[q]) { R += col[q * 3]; G += col[q * 3 + 1]; B += col[q * 3 + 2]; n++; } } const o = (y * W + x) * 4; if (n) { out[o] = R / n; out[o + 1] = G / n; out[o + 2] = B / n; out[o + 3] = 255 * n / (SS * SS); } }
  return { w: W, h: H, d: out, scale };
}
// extent of the mesh in metres along the camera's right / up axes (for common-scale layouts)
function extent(mesh, cam) { const f = norm(cam.f), r = norm(cross(f, cam.u)), u = cross(r, f); let x0 = 1e9, x1 = -1e9, y0 = 1e9, y1 = -1e9; for (const t of mesh.t) for (const p of t.p) { const x = dot(p, r), y = dot(p, u); x0 = Math.min(x0, x); x1 = Math.max(x1, x); y0 = Math.min(y0, y); y1 = Math.max(y1, y); } return [x1 - x0, y1 - y0]; }

module.exports = { Canvas, Font, Mesh, Tex, render, extent, CAM, hex, D2R };
