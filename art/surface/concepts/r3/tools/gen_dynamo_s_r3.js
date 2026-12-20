// Undertow · Dynamo-S 整舰三视图 r3 生成器（可编辑源）。只画 Dynamo-S；r2 签稿和它的生成器原样保留在 ../r2/。
// 用法：node tools/gen_dynamo_s_r3.js   →  ../dynamo_s_r3_three_view.png、../dynamo_s_r3_join_detail.png
// 前半（画笔、Geo、舰体、安装件、原版武器占位）抄自已签的 r2/tools/gen_surface_r2.js，没有改；r3 新写的部分从“r3 · Dynamo-S 整舰重新设计”开始。
// 数值只是画图用的相对比例，图上不出尺寸。全部为原创架空外观，只有外表；画图引擎沿用 stores/concepts/r3/tools/r3_engine.js。
'use strict';
const path = require('path');
const { Canvas, Font, Mesh, render, hex } = require('../../../../stores/concepts/r3/tools/r3_engine.js');
const OUT = path.resolve(__dirname, '..');
const F = { st: new Font('C:/Windows/Fonts/bahnschrift.ttf'), zh: new Font('C:/Windows/Fonts/msyh.ttc'), zb: new Font('C:/Windows/Fonts/msyhbd.ttc') };
const FIN = { paint: 0, rubber: 1, anechoic: 2, steel: 3, copper: 4, bronze: 5, dark_steel: 6 };
const D2R = Math.PI / 180;
const norm = a => { const l = Math.hypot(a[0], a[1], a[2]) || 1; return [a[0] / l, a[1] / l, a[2] / l]; };
const sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const lerp = (a, b, t) => [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t];
const dist = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1], a[2] - b[2]);

// ───────── 配色（反照率；渲染后略亮）─────────
const K = { LT: '#2F8B97', RB: '#7660A8', DY: '#4C8F62', HE: '#E7B821', haz: '#D9A520', black: '#17191B', steel: '#80858A', dsteel: '#3A3C3F', bronze: '#8E7448' };
const PAL = {
  BDF: { name: 'BDF', hull: '#7B8892', upper: '#8A969E', roof: '#5A646C', deck: '#414950', fdeck: '#32393F', boot: '#20262B', anti: '#2F3D49', fit: '#6C7983', fitTop: '#4C565E', fitDark: '#3A434A', glass: '#16212A', mark: '#C6CFD4', id: '#3A5C94', line: '#D5DADC', sensor: '#2A3138', edge: '#909BA2' },
  PALA: { name: 'PALA', hull: '#88857B', upper: '#97948A', roof: '#646157', deck: '#4D4941', fdeck: '#3B3833', boot: '#1B1B1C', anti: '#7A382C', fit: '#77705F', fitTop: '#55503F', fitDark: '#4B4841', glass: '#1C2123', mark: '#E2DED2', id: '#8E2A22', line: '#DAD6CB', sensor: '#2E2D2A', edge: '#A09C90' },
};

// ───────── 贴图画笔（单位：米）─────────
function pen(cv, ppm) {
  const P = {
    cv, ppm,
    rect(x, y, w, h, col, a = 1) { cv.rect(x * ppm, y * ppm, (x + w) * ppm, (y + h) * ppm, hex(col), a); },
    line(x0, y0, x1, y1, wd, col, a = 1) { cv.line(x0 * ppm, y0 * ppm, x1 * ppm, y1 * ppm, wd * ppm, hex(col), a); },
    dash(x0, y0, x1, y1, wd, col, on = 1.2, off = 0.8) { const l = Math.hypot(x1 - x0, y1 - y0), ux = (x1 - x0) / l, uy = (y1 - y0) / l; for (let s = 0; s < l; s += on + off) { const e = Math.min(l, s + on); P.line(x0 + ux * s, y0 + uy * s, x0 + ux * e, y0 + uy * e, wd, col); } },
    poly(pts, col, a = 1) { cv.fill([pts.map(p => [p[0] * ppm, p[1] * ppm])], hex(col), a); },
    frame(x, y, w, h, lw, col, a = 1) { P.rect(x, y, w, lw, col, a); P.rect(x, y + h - lw, w, lw, col, a); P.rect(x, y, lw, h, col, a); P.rect(x + w - lw, y, lw, h, col, a); },
    ring(cx, cy, r, wd, col, a = 1) { const o = [], i = []; for (let k = 0; k < 48; k++) { const t = k / 48 * 2 * Math.PI; o.push([(cx + r * Math.cos(t)) * ppm, (cy + r * Math.sin(t)) * ppm]); i.push([(cx + (r - wd) * Math.cos(-t)) * ppm, (cy + (r - wd) * Math.sin(-t)) * ppm]); } cv.fill([o, i], hex(col), a); },
    disc(cx, cy, r, col, a = 1) { const o = []; for (let k = 0; k < 32; k++) { const t = k / 32 * 2 * Math.PI; o.push([cx + r * Math.cos(t), cy + r * Math.sin(t)]); } P.poly(o, col, a); },
    text(str, x, y, hM, col, align = 'c', a = 1) { if (!P.flip) { F.st.draw(cv, str, x * ppm, y * ppm, hM / 0.72 * ppm, hex(col), align, a); return; } const Lo = F.st.layout(str, hM / 0.72 * ppm), ox = x * ppm - (align === 'c' ? Lo.width / 2 : align === 'r' ? Lo.width : 0); cv.fill(Lo.contours.map(ct => ct.map(q => [ox + Lo.width - q[0], q[1] + y * ppm])), hex(col), a); },
    brackets(cx, cy, w, h, lw, col) { for (const s of [-1, 1]) { const x = cx + s * w / 2; P.line(x, cy - h / 2, x + s * h * 0.3, cy, lw, col); P.line(x + s * h * 0.3, cy, x, cy + h / 2, lw, col); } },
    hazard(x, y, w, h, c1 = K.haz, c2 = K.black) { P.rect(x, y, w, h, c1); const s = h * 1.1; for (let k = -2; k * s * 2 < w + h; k++) { const x0 = x + k * s * 2; let q = [[x0, y + h], [x0 + s, y + h], [x0 + s + h, y], [x0 + h, y]]; q = clipX(q, x, x + w); if (q.length > 2) P.poly(q, c2); } },
    plating(seed, rh = 1.5) { let r = seed * 7919 + 13; const rnd = () => (r = (r * 16807) % 2147483647) / 2147483647, Wm = cv.w / ppm, Hm = cv.h / ppm; for (let y = 0; y < Hm; y += rh) { if (y > 0) P.rect(0, y, Wm, 0.05, '#000000', 0.15); let x = -rnd() * 3; while (x < Wm) { const w = 2.2 + rnd() * 3.6, tone = rnd(); P.rect(x, y, w, rh, tone > 0.5 ? '#FFFFFF' : '#000000', 0.07 * Math.abs(tone - 0.5)); P.rect(x + w, y, 0.05, rh, '#000000', 0.13); x += w; } } },
  };
  return P;
}
function clipX(poly, x0, x1) { const clip = (pts, x, keepGreater) => { const out = []; for (let i = 0; i < pts.length; i++) { const a = pts[i], b = pts[(i + 1) % pts.length], ia = keepGreater ? a[0] >= x : a[0] <= x, ib = keepGreater ? b[0] >= x : b[0] <= x; if (ia) out.push(a); if (ia !== ib) { const t = (x - a[0]) / (b[0] - a[0]); out.push([x, a[1] + (b[1] - a[1]) * t]); } } return out; }; return clip(clip(poly, x0, true), x1, false); }

// ───────── 几何：平面拼板（与原版舰艇同一种切面语言）─────────
class Geo {
  constructor() { this.M = new Mesh(F.st); this.t = this.M.t; this.seed = 1; }
  m(col, fin = 'paint') { return { color: hex(col), fin: FIN[fin] }; }
  tri(a, b, c, m, uv) { this.t.push({ p: [a, b, c], n: null, uv: uv || null, mat: m }); }
  quad(a, b, c, d, m, uv) { this.tri(a, b, c, m, uv && [uv[0], uv[1], uv[2]]); this.tri(a, c, d, m, uv && [uv[0], uv[2], uv[3]]); }
  fan(p, m) { for (let i = 1; i < p.length - 1; i++) this.tri(p[0], p[i], p[i + 1], m); }
  // 贴图四边形：a=左上 b=右上 c=右下 d=左下；draw(pen, 宽, 高) 以米为单位
  tquad(a, b, c, d, wM, hM, base, draw, o = {}) { const ppm = o.ppm || 40, W = Math.max(8, Math.round(wM * ppm)), H = Math.max(8, Math.round(hM * ppm)), cv = new Canvas(W, H, hex(base)), fin = new Uint8Array(W * H).fill(FIN[o.fin || 'paint']); if (draw) draw(pen(cv, ppm), wM, hM); const e = 0.002; this.quad(a, b, c, d, { tex: { w: W, h: H, cv, fin } }, [[e, e], [1 - e, e], [1 - e, 1 - e], [e, 1 - e]]); }
  tstrip(a, b, c, d, wM, hM, base, draw, o = {}) { const ppm = o.ppm || 40, W = Math.max(8, Math.round(wM * ppm)), H = Math.max(8, Math.round(hM * ppm)), cv = new Canvas(W, H, hex(base)), fin = new Uint8Array(W * H).fill(FIN[o.fin || 'paint']); if (draw) draw(pen(cv, ppm), wM, hM); const m = { tex: { w: W, h: H, cv, fin } }, N = 12, e = 0.002; for (let k = 0; k < N; k++) { const s0 = k / N, s1 = (k + 1) / N, u0 = e + (1 - 2 * e) * s0, u1 = e + (1 - 2 * e) * s1; this.quad(lerp(a, b, s0), lerp(a, b, s1), lerp(d, c, s1), lerp(d, c, s0), m, [[u0, e], [u1, e], [u1, 1 - e], [u0, 1 - e]]); } }
  box(x0, x1, y0, y1, z0, z1, col, fin = 'paint', top) { const m = this.m(col, fin), mt = top ? this.m(top, fin) : m, p = (x, y, z) => [x, y, z]; this.quad(p(x0, y1, z0), p(x1, y1, z0), p(x1, y1, z1), p(x0, y1, z1), mt); this.quad(p(x0, y0, z0), p(x1, y0, z0), p(x1, y0, z1), p(x0, y0, z1), m); this.quad(p(x0, y0, z1), p(x1, y0, z1), p(x1, y1, z1), p(x0, y1, z1), m); this.quad(p(x0, y0, z0), p(x1, y0, z0), p(x1, y1, z0), p(x0, y1, z0), m); this.quad(p(x0, y0, z0), p(x0, y0, z1), p(x0, y1, z1), p(x0, y1, z0), m); this.quad(p(x1, y0, z0), p(x1, y0, z1), p(x1, y1, z1), p(x1, y1, z0), m); }
  cyl(p0, p1, r, n, col, fin = 'paint', r1 = r, capCol) { const d = norm(sub(p1, p0)), a = norm(Math.abs(d[1]) > 0.9 ? cross(d, [1, 0, 0]) : cross(d, [0, 1, 0])), b = cross(d, a), m = this.m(col, fin), mc = capCol ? this.m(capCol, fin) : m, R0 = [], R1 = []; for (let k = 0; k < n; k++) { const t = (k + 0.5) / n * 2 * Math.PI, c = Math.cos(t), s = Math.sin(t), o = [a[0] * c + b[0] * s, a[1] * c + b[1] * s, a[2] * c + b[2] * s]; R0.push([p0[0] + o[0] * r, p0[1] + o[1] * r, p0[2] + o[2] * r]); R1.push([p1[0] + o[0] * r1, p1[1] + o[1] * r1, p1[2] + o[2] * r1]); } for (let k = 0; k < n; k++) { const j = (k + 1) % n; this.quad(R0[k], R0[j], R1[j], R1[k], m); } this.fan(R0, mc); this.fan(R1, mc); }
  // 舱室块：八角平面的斜壁台体。f/a = 前后壁内收，w0/w1 = 底/顶半宽，ch = [纵向, 横向] 切角
  house(o) {
    const { x0, x1, y0, y1, w0, w1 = w0, f = 0, a = 0, z = 0, col, fin = 'paint' } = o, ch = o.ch || [0, 0], ch1 = o.ch1 || [ch[0] * w1 / w0, ch[1] * w1 / w0];
    const ring = (xa, xb, w, c, y) => [[xa, y, z - w + c[1]], [xa, y, z + w - c[1]], [xa + c[0], y, z + w], [xb - c[0], y, z + w], [xb, y, z + w - c[1]], [xb, y, z - w + c[1]], [xb - c[0], y, z - w], [xa + c[0], y, z - w]];
    const B = ring(x0, x1, w0, ch, y0), T = ring(x0 + f, x1 - a, w1, ch1, y1), m = this.m(col, fin), sd = this.seed++;
    for (let i = 0; i < 8; i++) { const j = (i + 1) % 8, wM = dist(B[i], B[j]); if (wM < 1e-6) continue; const hM = dist(lerp(T[i], T[j], 0.5), lerp(B[i], B[j], 0.5)), dr = o.draw && o.draw[i]; if (o.tex !== false && (dr || (i % 2 === 0 && wM > 1.5))) this.tstrip(T[i], T[j], B[j], B[i], wM, hM, col, (p, w, h) => { if (!o.plain) p.plating(sd * 8 + i, o.rh || 1.6); if (dr) dr(p, w, h); }, { ppm: o.ppm || 26, fin }); else this.quad(T[i], T[j], B[j], B[i], m); }
    if (o.roofDraw) { const zs = T.map(q => q[2]), xs = T.map(q => q[0]), xa = Math.min(...xs), xb = Math.max(...xs), za = Math.min(...zs), zb = Math.max(...zs), W = Math.round((xb - xa) * 30), H = Math.round((zb - za) * 30), cv = new Canvas(W, H, hex(o.top || col)); o.roofDraw(pen(cv, 30), xb - xa, zb - za); const mt = { tex: { w: W, h: H, cv, fin: new Uint8Array(W * H) } }, uv = q => [Math.min(0.998, Math.max(0.002, (q[0] - xa) / (xb - xa))), Math.min(0.998, Math.max(0.002, (q[2] - za) / (zb - za)))]; for (let i = 1; i < 7; i++) this.tri(T[0], T[i], T[i + 1], mt, [uv(T[0]), uv(T[i]), uv(T[i + 1])]); }
    else this.fan(T, this.m(o.top || col, fin));
    return { B, T, o };
  }
  // 沿舱室块外壁的一圈带（舷窗带、识别带、阵面）
  belt(h, t0, t1, col, fin = 'paint', faces = [0, 1, 2, 3, 4, 5, 6, 7], proud = 0.06) { const m = this.m(col, fin), ringAt = t => { const R = h.B.map((b, i) => lerp(b, h.T[i], t)), c = [0, 0, 0]; R.forEach(p => { c[0] += p[0] / 8; c[2] += p[2] / 8; }); return R.map(p => { const d = norm([p[0] - c[0], 0, p[2] - c[2]]); return [p[0] + d[0] * proud * 1.4, p[1], p[2] + d[2] * proud * 1.4]; }); }, A = ringAt(t0), Bq = ringAt(t1); for (const i of faces) { const j = (i + 1) % 8; if (dist(A[i], A[j]) < 1e-6) continue; this.quad(Bq[i], Bq[j], A[j], A[i], m); } }
  xf(fn, map, nmap) { const n0 = this.t.length; fn(); for (let i = n0; i < this.t.length; i++) { const t = this.t[i]; t.p = t.p.map(map); if (t.n) t.n = t.n.map(nmap || (q => q)); } }
  // 安装：先绕本地 x 轴内倾 tilt°，再绕 y 轴转 yaw°（本地 +z → 舰体 +x 为 90°），再平移
  at(pos, yaw, fn, tilt = 0) { const c = Math.cos(yaw * D2R), s = Math.sin(yaw * D2R), ct = Math.cos(tilt * D2R), stl = Math.sin(tilt * D2R), R = q => { const y = q[1] * ct + q[2] * stl, z = q[2] * ct - q[1] * stl, x = q[0]; return [x * c + z * s, y, -x * s + z * c]; }; this.xf(fn, q => { const r = R(q); return [r[0] + pos[0], r[1] + pos[1], r[2] + pos[2]]; }, R); }
  pitch(pivot, deg, fn) { const c = Math.cos(deg * D2R), s = Math.sin(deg * D2R), R = q => [q[0] * c + q[1] * s, -q[0] * s + q[1] * c, q[2]]; this.xf(fn, q => { const r = R(sub(q, pivot)); return [r[0] + pivot[0], r[1] + pivot[1], r[2] + pivot[2]]; }, R); }
  bounds() { const lo = [1e9, 1e9, 1e9], hi = [-1e9, -1e9, -1e9]; for (const t of this.t) for (const p of t.p) for (let i = 0; i < 3; i++) { lo[i] = Math.min(lo[i], p[i]); hi[i] = Math.max(hi[i], p[i]); } return { lo, hi }; }
}

// ───────── 舰体：折角线贯通的拼板艇体 ─────────
// 站位：{x, k 龙骨深, b [半宽, 高] 舭, w 水线半宽, bt 水线带上缘半宽, n [半宽, 高] 折角线, d [半宽, 高] 甲板边, xo 各点纵向偏移}
function hull(G, ST, P, cfg) {
  const L = cfg.L, Bh = cfg.Bh, rings = ST.map(s => s.pts || [[s.x, s.k, 0], [s.x, s.b[1], s.b[0]], [s.x, 0, s.w], [s.x, 0.7, s.bt], [s.x, s.n[1], s.n[0]], [s.x, s.d[1], s.d[0]]].map((p, i) => [p[0] + (s.xo ? s.xo[i] : 0), p[1], p[2]]));
  const ppm = 30, mkTex = (hm, draw, seed, flip) => { const W = Math.round(L * ppm), H = Math.round(hm * ppm), cv = new Canvas(W, H, hex(P.hull)), p = pen(cv, ppm); p.flip = flip; p.plating(seed, hm / 2.01); if (draw) draw(p, hm); return { tex: { w: W, h: H, cv, fin: new Uint8Array(W * H) } }; };
  const matsOf = fl => [G.m(P.anti), G.m(P.anti), G.m(P.boot), mkTex(cfg.h3, cfg.strake3, 31, fl), mkTex(cfg.h4, cfg.strake4, 47, fl)], flat = [G.m(P.anti), G.m(P.anti), G.m(P.boot), G.m(P.hull), G.m(P.hull)];
  const cu = x => Math.min(0.9995, Math.max(0.0005, x / L));
  for (const sg of [1, -1]) { const mats = matsOf(sg < 0), S = p => [p[0], p[1], p[2] * sg]; for (let i = 0; i < rings.length - 1; i++) for (let k = 0; k < 5; k++) { const a = S(rings[i][k]), b = S(rings[i + 1][k]), c = S(rings[i + 1][k + 1]), d = S(rings[i][k + 1]); G.quad(d, c, b, a, mats[k], k >= 3 ? [[cu(d[0]), 0.003], [cu(c[0]), 0.003], [cu(b[0]), 0.997], [cu(a[0]), 0.997]] : null); } }
  for (const R of [rings[0], rings[rings.length - 1]]) for (let k = 0; k < 5; k++) { const a = R[k], b = R[k + 1]; if (a[2] < 1e-6 && b[2] < 1e-6) continue; G.quad([a[0], a[1], a[2]], [b[0], b[1], b[2]], [b[0], b[1], -b[2]], [a[0], a[1], -a[2]], flat[k]); }
  // 甲板：平面投影贴图，x 沿舰长、y = 横向
  const ppd = 28, W = Math.round(L * ppd), H = Math.round(2 * Bh * ppd), cv = new Canvas(W, H, hex(P.deck)), dk = rings.map(r => r[5]);
  const dz = x => { for (let i = 0; i < dk.length - 1; i++) if (x >= dk[i][0] && x <= dk[i + 1][0]) { const t = (x - dk[i][0]) / Math.max(1e-6, dk[i + 1][0] - dk[i][0]); return dk[i][2] + (dk[i + 1][2] - dk[i][2]) * t; } return 0; };
  const dy = x => { if (x <= dk[0][0]) return dk[0][1]; for (let i = 0; i < dk.length - 1; i++) if (x >= dk[i][0] && x <= dk[i + 1][0]) { const t = (x - dk[i][0]) / Math.max(1e-6, dk[i + 1][0] - dk[i][0]); return dk[i][1] + (dk[i + 1][1] - dk[i][1]) * t; } return dk[dk.length - 1][1]; };
  const pd = pen(cv, ppd), Z = z => z + Bh; cfg.deck(pd, Z, dz);
  for (let x = dk[0][0]; x < dk[dk.length - 1][0]; x += 0.2) { const w = dz(x); for (const s of [-1, 1]) pd.rect(x, Z(s * w) - (s > 0 ? 0.5 : 0), 0.22, 0.5, P.edge); }
  const md = { tex: { w: W, h: H, cv, fin: new Uint8Array(W * H) } }, uv = p => [cu(p[0]), Math.min(0.998, Math.max(0.002, (p[2] + Bh) / (2 * Bh)))];
  for (let i = 0; i < dk.length - 1; i++) { const a = dk[i], b = dk[i + 1], am = [a[0], a[1], -a[2]], bm = [b[0], b[1], -b[2]]; G.quad(am, bm, b, a, md, [uv(am), uv(bm), uv(b), uv(a)]); }
  return { rings, dy, dz };
}

// ═════════ 安装件（两舰共用同一套语言；本地坐标：x 沿舰长，y 向上，z 朝外）═════════
const FIT = {
  // 324 槽：四联装管口嵌在舱壁外的浅围框里，上翻盖。墙面在 z=0
  slot324(G, P, open) {
    const d = 0.34, fr = P.fit;
    G.box(-2.15, 2.15, 1.22, 1.55, 0, d, fr); G.box(-2.15, 2.15, 0, 0.3, 0, d, fr); G.box(-2.15, -1.8, 0.3, 1.22, 0, d, fr); G.box(1.8, 2.15, 0.3, 1.22, 0, d, fr);
    G.quad([-2.15, 1.55, d], [2.15, 1.55, d], [2.0, 1.75, 0], [-2.0, 1.75, 0], G.m(fr)); G.quad([-2.15, 0, d], [2.15, 0, d], [2.0, -0.18, 0], [-2.0, -0.18, 0], G.m(P.fitDark));
    for (const x of [-1.5, 0, 1.5]) G.box(x - 0.16, x + 0.16, 1.2, 1.36, d, d + 0.07, P.fitDark);
    const door = (p, w, h) => { p.frame(0.04, 0.04, w - 0.08, h - 0.08, 0.035, '#000000', 0.45); p.rect(w / 2 - 0.02, 0.04, 0.04, h - 0.08, '#000000', 0.3); p.text('324', w * 0.25, h * 0.66, 0.3, P.mark); p.rect(w * 0.56, h * 0.36, 0.5, 0.09, K.LT); p.rect(w * 0.56, h * 0.52, 0.5, 0.09, K.DY); p.rect(w * 0.80, h * 0.34, 0.42, 0.28, P.id); p.hazard(0.1, h - 0.16, w - 0.2, 0.1); };
    if (!open) G.tquad([-1.8, 1.22, d + 0.02], [1.8, 1.22, d + 0.02], [1.8, 0.3, d + 0.02], [-1.8, 0.3, d + 0.02], 3.6, 0.92, P.upper, door, { ppm: 60 });
    else {
      G.quad([-1.8, 1.22, 0.03], [1.8, 1.22, 0.03], [1.8, 0.3, 0.03], [-1.8, 0.3, 0.03], G.m('#121517'));
      for (const x of [-1.275, -0.425, 0.425, 1.275]) { G.cyl([x, 0.76, 0.03], [x, 0.76, 0.31], 0.26, 10, K.steel, 'steel', 0.26, '#101214'); G.cyl([x, 0.76, 0.31], [x, 0.76, 0.33], 0.19, 10, '#1B1C1E', 'rubber'); G.cyl([x, 0.76, 0.17], [x, 0.76, 0.24], 0.275, 10, x < 0 ? K.LT : K.DY); }
      const a = 18 * D2R, y1 = 1.24 + 0.92 * Math.sin(a), z1 = d + 0.92 * Math.cos(a);
      G.tquad([-1.8, y1, z1], [1.8, y1, z1], [1.8, 1.24, d + 0.02], [-1.8, 1.24, d + 0.02], 3.6, 0.92, P.upper, p => p.frame(0.04, 0.04, 3.52, 0.84, 0.035, '#000000', 0.45), { ppm: 60 });
      G.quad([-1.8, y1 + 0.03, z1], [1.8, y1 + 0.03, z1], [1.8, 1.27, d + 0.02], [-1.8, 1.27, d + 0.02], G.m(P.upper));
      for (const x of [-1.72, 1.72]) G.cyl([x, 0.45, d - 0.05], [x, y1 - 0.25, z1 - 0.35], 0.035, 6, K.steel, 'steel');
    }
  },
  // RDT-22 垂发盖组（Fathom）：4×4 方格小盖，平贴甲板，中缝一条排气格栅，浅色盖 + 紫色助飞角标
  vlsRDT(G, P) {
    G.house({ x0: -3.05, x1: 3.05, y0: -0.4, y1: 0.42, w0: 3.25, w1: 3.05, f: 0.2, a: 0.2, ch: [0.35, 0.35], col: P.fit, top: P.fitTop, tex: false });
    G.box(-2.7, 2.7, 0.42, 0.5, -0.17, 0.17, '#1A1E21'); for (let k = 0; k < 9; k++) G.box(-2.6 + k * 0.65 - 0.03, -2.6 + k * 0.65 + 0.03, 0.5, 0.53, -0.17, 0.17, P.fitDark);
    for (const x of [-1.98, -0.66, 0.66, 1.98]) for (const z of [-2.1, -0.82, 0.82, 2.1]) {
      G.box(x - 0.55, x + 0.55, 0.42, 0.54, z - 0.55, z + 0.55, '#A7B1B6');
      G.tquad([x - 0.55, 0.541, z - 0.55], [x + 0.55, 0.541, z - 0.55], [x + 0.55, 0.541, z + 0.55], [x - 0.55, 0.541, z + 0.55], 1.1, 1.1, '#A7B1B6', p => { p.frame(0.05, 0.05, 1.0, 1.0, 0.03, '#000000', 0.4); const o = z > 0; p.poly(o ? [[1.05, 1.05], [0.62, 1.05], [1.05, 0.62]] : [[1.05, 0.05], [0.62, 0.05], [1.05, 0.48]], K.RB); p.disc(0.55, 0.55, 0.09, '#000000', 0.35); }, { ppm: 60 });
      const zi = z > 0 ? z - 0.55 : z + 0.55; G.box(x - 0.4, x + 0.4, 0.5, 0.6, zi - 0.07, zi + 0.07, P.fitDark);
    }
  },
  // AShM-300T 垂发盖组（Dynamo-S）：2×8 长方大盖，高围框、中脊、外侧排气缝，深色盖 + 黄带 + 紫角标
  vlsT(G, P) {
    G.house({ x0: -7.0, x1: 7.0, y0: -0.4, y1: 1.2, w0: 3.55, w1: 2.85, f: 0.75, a: 0.75, ch: [0.6, 0.6], col: P.fit, top: P.fitTop, rh: 0.9, draw: { 2: (p, w, h) => { p.text('AShM-300T', w * 0.5, h * 0.72, 0.42, P.mark); p.rect(w * 0.5 - 2.6, h * 0.34, 0.55, 0.36, P.id); p.rect(w * 0.5 + 2.1, h * 0.36, 0.7, 0.1, K.RB); p.rect(w * 0.5 + 2.1, h * 0.56, 0.7, 0.1, K.HE); } } });
    G.box(-6.1, 6.1, 1.2, 1.58, -0.3, 0.3, P.fitDark); for (let k = 0; k < 9; k++) { const x = -6.2 + k * 1.55; G.box(x - 0.09, x + 0.09, 1.2, 1.66, -0.42, 0.42, P.fit); }
    for (const sg of [-1, 1]) G.box(-6.0, 6.0, 1.2, 1.24, sg * 2.5 - 0.09, sg * 2.5 + 0.09, '#141516');
    for (let k = 0; k < 8; k++) for (const sg of [-1, 1]) {
      const x = -5.425 + k * 1.55, za = sg > 0 ? 0.42 : -2.32, zb = za + 1.9;
      G.box(x - 0.68, x + 0.68, 1.2, 1.34, za, zb, '#66634F');
      G.tquad([x - 0.68, 1.341, za], [x + 0.68, 1.341, za], [x + 0.68, 1.341, zb], [x - 0.68, 1.341, zb], 1.36, 1.9, '#66634F', p => { p.frame(0.05, 0.05, 1.26, 1.8, 0.035, '#000000', 0.45); const y = sg > 0 ? 1.3 : 0.38; p.rect(0.05, y, 1.26, 0.2, K.HE); p.rect(0.05, y + (sg > 0 ? 0.27 : -0.14), 1.26, 0.07, K.RB); p.disc(0.3, 0.95, 0.07, '#000000', 0.4); p.disc(1.06, 0.95, 0.07, '#000000', 0.4); }, { ppm: 60 });
    }
    for (const x of [-6.75, 6.75]) G.box(x - 0.12, x + 0.12, 1.2, 1.5, -0.6, 0.6, P.fitDark);
  },
  // 拖曳设备门（墙面 z=0）：vds = 变深声呐大门（仅 Fathom）；array = 拖曳阵导缆口；td1 = TD-1 诱饵门
  vdsDoor(G, P, open) {
    const d = 0.26;
    G.box(-3.0, 3.0, 3.5, 3.95, 0, d, P.fit); G.box(-3.0, 3.0, -0.3, 0, 0, d + 0.1, P.fitDark); G.box(-3.0, -2.55, 0, 3.5, 0, d, P.fit); G.box(2.55, 3.0, 0, 3.5, 0, d, P.fit);
    G.cyl([-2.9, -0.42, d + 0.2], [2.9, -0.42, d + 0.2], 0.2, 10, K.steel, 'steel'); for (const x of [-2.95, 2.95]) G.box(x - 0.12, x + 0.12, -0.7, -0.2, 0, d + 0.45, P.fitDark);
    for (const sg of [-1, 1]) for (const y of [0.6, 1.75, 2.9]) G.box(sg * 2.55 - 0.1, sg * 2.55 + 0.1, y - 0.18, y + 0.18, d, d + 0.1, P.fitDark);
    const leaf = (sg, bare) => (p, w, h) => { p.plating(sg + 5, 1.2); p.frame(0.04, 0.04, w - 0.08, h - 0.08, 0.04, '#000000', 0.45); p.hazard(0.12, h - 0.42, w - 0.24, 0.28); if (!bare) { if (sg < 0) p.text('VDS', w * 0.5, 1.1, 0.42, P.mark); else p.rect(w * 0.5 - 0.4, 0.72, 0.8, 0.5, P.id); } p.rect(sg < 0 ? w - 0.3 : 0.12, h * 0.45, 0.18, 0.5, '#000000', 0.5); };
    if (!open) for (const sg of [-1, 1]) { const xa = sg < 0 ? -2.55 : 0, xb = xa + 2.55; G.tquad([xa, 3.5, d * 0.7], [xb, 3.5, d * 0.7], [xb, 0, d * 0.7], [xa, 0, d * 0.7], 2.55, 3.5, P.upper, leaf(sg), { ppm: 44 }); }
    else {
      G.quad([-2.55, 3.5, 0.03], [2.55, 3.5, 0.03], [2.55, 0, 0.03], [-2.55, 0, 0.03], G.m('#111416'));
      for (const sg of [-1, 1]) { const c = Math.cos(72 * D2R), s = Math.sin(72 * D2R), xh = sg * 2.55, xo = xh - sg * 2.55 * c, zo = d + 2.55 * s; G.tquad(sg < 0 ? [xo, 3.5, zo] : [xh, 3.5, d], sg < 0 ? [xh, 3.5, d] : [xo, 3.5, zo], sg < 0 ? [xh, 0, d] : [xo, 0, zo], sg < 0 ? [xo, 0, zo] : [xh, 0, d], 2.55, 3.5, P.upper, leaf(sg, true), { ppm: 44 }); }
      for (const x of [-1.1, 1.1]) G.box(x - 0.09, x + 0.09, 0.05, 0.3, 0.03, 0.9, K.haz);
      G.cyl([0, 1.25, 0.05], [0, 1.25, 0.75], 0.82, 10, '#23272B', 'anechoic', 0.6); G.cyl([0, 1.25, 0.75], [0, 1.25, 0.95], 0.6, 10, '#191B1D', 'rubber', 0.3); G.cyl([0, 1.25, 0.3], [0, 1.25, 0.42], 0.84, 10, K.HE);
      G.box(-0.06, 0.06, 2.0, 3.3, 0.05, 0.55, '#3A434A'); G.box(-1.3, 1.3, 2.05, 2.2, 0.05, 0.4, '#3A434A');
    }
  },
  arrayPort(G, P) {
    G.house({ x0: -0.95, x1: 0.95, y0: -0.95, y1: 0.95, w0: 0.01, w1: 0.01, col: P.fit, tex: false }); // 占位，实际板件在下面
    G.box(-0.95, 0.95, -0.95, 0.95, 0, 0.12, P.fit);
    G.cyl([0, 0, 0.12], [0, 0, 0.5], 0.62, 12, K.steel, 'steel', 0.5, '#0E1011'); G.cyl([0, 0, 0.5], [0, 0, 0.52], 0.36, 12, '#0E1011', 'rubber');
    for (const [x, y] of [[-0.78, -0.78], [0.78, -0.78], [-0.78, 0.78], [0.78, 0.78]]) G.cyl([x, y, 0.12], [x, y, 0.17], 0.07, 6, P.fitDark);
    G.box(-0.7, 0.7, 1.05, 1.32, 0, 0.1, P.fitDark);
  },
  td1Port(G, P) {
    G.box(-0.85, 0.85, -0.75, 0.85, 0, 0.16, P.fit);
    G.tquad([-0.65, 0.68, 0.17], [0.65, 0.68, 0.17], [0.65, -0.55, 0.17], [-0.65, -0.55, 0.17], 1.3, 1.23, P.upper, (p, w, h) => { p.frame(0.03, 0.03, w - 0.06, h - 0.06, 0.035, '#000000', 0.45); p.text('TD-1', w / 2, 0.52, 0.2, P.mark); p.rect(0.2, 0.68, w - 0.4, 0.09, K.DY); p.hazard(0.1, h - 0.22, w - 0.2, 0.12); }, { ppm: 60 });
    for (const x of [-0.4, 0.4]) G.box(x - 0.1, x + 0.1, 0.66, 0.82, 0.16, 0.24, P.fitDark);
    G.cyl([-0.7, -0.95, 0.3], [0.7, -0.95, 0.3], 0.13, 8, K.steel, 'steel'); for (const x of [-0.75, 0.75]) G.box(x - 0.06, x + 0.06, -1.1, -0.7, 0, 0.42, P.fitDark);
  },
  // 器材箱（甲板 y=0，正面朝 +z）：md6 = 长箱斜盖；nm2 = 短箱，顶上四个圆抛口盖
  locker(G, P, kind) {
    const hl = kind === 'md6' ? 1.6 : 0.95, name = kind === 'md6' ? 'MD-6' : 'NM-2';
    for (const x of [-hl + 0.3, hl - 0.3]) G.box(x - 0.12, x + 0.12, 0, 0.14, -0.6, 0.6, P.fitDark);
    G.box(-hl, hl, 0.14, 0.95, -0.55, 0.55, P.fit);
    G.tquad([-hl, 0.95, 0.552], [hl, 0.95, 0.552], [hl, 0.14, 0.552], [-hl, 0.14, 0.552], 2 * hl, 0.81, P.fit, (p, w, h) => { p.frame(0.03, 0.03, w - 0.06, h - 0.06, 0.03, '#000000', 0.4); p.text(name, w * 0.42, 0.5, 0.24, P.mark); p.rect(0.14, 0.6, w - 0.28, 0.07, K.DY); p.rect(w - 0.42, 0.14, 0.28, 0.2, P.id); }, { ppm: 70 });
    for (const x of kind === 'md6' ? [-1.25, 1.02] : [-0.8, 0.46]) G.box(x - 0.05, x + 0.05, 0.14, 0.95, 0.55, 0.62, P.fitDark);
    if (kind === 'md6') { const m = G.m(P.upper), a = [-hl - 0.04, 0.95, -0.6], b = [hl + 0.04, 0.95, -0.6], c = [hl + 0.04, 0.95, 0.62], dd = [-hl - 0.04, 0.95, 0.62], e = [-hl - 0.04, 1.3, -0.6], f = [hl + 0.04, 1.3, -0.6], g = [hl + 0.04, 1.06, 0.62], h2 = [-hl - 0.04, 1.06, 0.62]; G.quad(e, f, g, h2, m); G.quad(a, b, f, e, m); G.quad(dd, c, g, h2, m); G.quad(a, dd, h2, e, m); G.quad(b, c, g, f, m); for (const x of [-0.9, 0.9]) G.box(x - 0.18, x + 0.18, 1.02, 1.1, 0.6, 0.68, K.steel, 'steel'); }
    else { G.box(-hl - 0.03, hl + 0.03, 0.95, 1.03, -0.58, 0.58, P.upper); for (const x of [-0.45, 0.45]) for (const z of [-0.27, 0.27]) { G.cyl([x, 1.03, z], [x, 1.13, z], 0.2, 10, P.fitDark, 'paint', 0.2, '#15181A'); } }
  },
  // ATR-10 Palisade 反鱼雷拦截火箭发射架（Dynamo-S，编制两座、共 40 枚）：八角座 + 耳轴 + 4×5 管口方箱，前口朝 -x。只画外观
  atrRack(G, P, elev = 24) {
    G.cyl([0, 0, 0], [0, 0.32, 0], 1.35, 8, P.fitDark); G.cyl([0, 0.32, 0], [0, 1.0, 0], 0.8, 8, P.fit, 'paint', 0.62);
    for (const sg of [-1, 1]) { G.box(-0.4, 0.4, 0.9, 2.15, sg * 1.2 - 0.12, sg * 1.2 + 0.12, P.fit); G.cyl([0, 1.85, sg * 1.3], [0, 1.85, sg * 1.42], 0.26, 8, K.steel, 'steel'); }
    G.box(-0.5, 0.5, 0.9, 1.05, -1.2, 1.2, P.fit);
    G.pitch([0, 1.85, 0], elev, () => {
      G.box(-1.35, 1.25, 1.2, 2.5, -1.02, 1.02, P.fit, 'paint', P.fitTop);
      G.tquad([-1.36, 2.5, -1.02], [-1.36, 2.5, 1.02], [-1.36, 1.2, 1.02], [-1.36, 1.2, -1.02], 2.04, 1.3, '#2B2A26', (p, w, h) => { for (let r = 0; r < 4; r++) for (let c = 0; c < 5; c++) { const x = 0.22 + c * 0.4, y = 0.2 + r * 0.3; p.disc(x, y, 0.135, K.steel); p.disc(x, y, 0.105, '#0C0C0D'); } p.frame(0, 0, w, h, 0.05, P.fit); }, { ppm: 90 });
      G.tquad([-1.35, 2.5, 1.021], [1.25, 2.5, 1.021], [1.25, 1.2, 1.021], [-1.35, 1.2, 1.021], 2.6, 1.3, P.fit, (p, w, h) => { p.frame(0.04, 0.04, w - 0.08, h - 0.08, 0.03, '#000000', 0.4); p.rect(0.25, 0.04, 0.16, h - 0.08, K.HE); p.rect(0.47, 0.04, 0.07, h - 0.08, K.DY); p.text('ATR-10', 2.02, 0.36, 0.2, P.mark); p.rect(1.84, 0.56, 0.4, 0.26, P.id); p.hazard(0.7, h - 0.24, 1.0, 0.1); }, { ppm: 70 });
      for (const x of [-0.7, 0, 0.7]) G.box(x - 0.05, x + 0.05, 2.5, 2.57, -1.04, 1.04, P.fitDark);
      G.box(1.25, 1.4, 1.3, 2.4, -0.9, 0.9, '#2B2A26');
    });
  },
};

// 原版武器位的示意替身（只表示位置与体量，新造型）
const STOCK = {
  gun(G, P) { G.cyl([0, 0, 0], [0, 0.3, 0], 2.0, 10, P.fitDark); const h = G.house({ x0: -2.9, x1: 2.3, y0: 0.3, y1: 2.8, w0: 1.9, w1: 1.15, f: 1.7, a: 0.5, ch: [0.7, 0.6], col: P.upper, top: P.roof, tex: false }); G.cyl([-1.9, 1.7, 0], [-3.6, 1.86, 0], 0.3, 8, P.fitDark); G.cyl([-3.6, 1.86, 0], [-8.0, 2.28, 0], 0.15, 8, K.dsteel, 'dark_steel'); return h; },
  rail(G, P) { G.cyl([0, 0, 0], [0, 0.35, 0], 3.0, 10, P.fitDark); G.house({ x0: -7.0, x1: 4.2, y0: 0.35, y1: 3.2, w0: 2.6, w1: 1.5, f: 5.4, a: 0.9, ch: [0.9, 0.7], col: P.upper, top: P.roof, tex: false }); G.box(-14.2, -3.2, 1.3, 2.4, -0.3, 0.3, '#232527', 'dark_steel'); for (const y of [1.18, 2.2]) G.box(-14.5, -3.2, y, y + 0.32, -0.5, 0.5, K.dsteel, 'dark_steel'); for (const x of [-12.2, -9.2, -6.2]) G.box(x - 0.3, x + 0.3, 1.08, 2.62, -0.6, 0.6, P.fitDark); G.box(-3.8, -3.0, 0.9, 2.8, -0.8, 0.8, P.fitDark); },
  ciws(G, P, s = 1) { G.cyl([0, 0, 0], [0, 0.5 * s, 0], 0.85 * s, 8, P.fitDark); G.house({ x0: -0.8 * s, x1: 0.8 * s, y0: 0.5 * s, y1: 1.9 * s, w0: 0.65 * s, w1: 0.5 * s, f: 0.2 * s, a: 0.2 * s, col: P.upper, tex: false }); G.cyl([0, 1.9 * s, 0], [0, 2.9 * s, 0], 0.42 * s, 8, '#C9CED1', 'paint', 0.3 * s); G.cyl([-0.7 * s, 1.5 * s, 0], [-2.3 * s, 1.62 * s, 0], 0.11 * s, 6, K.dsteel, 'dark_steel'); },
  cells(G, P, x0, x1, y, hw, nx, nz, col) { G.box(x0, x1, y - 0.3, y + 0.22, -hw, hw, P.fitTop); G.tquad([x0, y + 0.221, -hw], [x1, y + 0.221, -hw], [x1, y + 0.221, hw], [x0, y + 0.221, hw], x1 - x0, 2 * hw, P.fitTop, (p, w, h) => { const cw = (w - 0.4) / nx, chh = (h - 0.4) / nz; for (let i = 0; i < nx; i++) for (let j = 0; j < nz; j++) { p.rect(0.2 + i * cw + 0.07, 0.2 + j * chh + 0.07, cw - 0.14, chh - 0.14, col); p.frame(0.2 + i * cw + 0.07, 0.2 + j * chh + 0.07, cw - 0.14, chh - 0.14, 0.03, '#000000', 0.35); } }, { ppm: 40 }); },
};
const doorsDraw = (n, P) => (p, w, h) => { for (let k = 0; k < n; k++) { const x = w * (k + 0.5) / n; p.frame(x - 0.45, h - 2.15, 0.9, 1.95, 0.05, '#000000', 0.4); p.rect(x + 0.22, h - 1.25, 0.1, 0.22, '#000000', 0.45); } };
const hangarDoor = (P, bays, dw, dh, label) => (p, w, h) => { const gap = 0.9, tw = bays * dw + (bays - 1) * gap, x0 = (w - tw) / 2; for (let b = 0; b < bays; b++) { const x = x0 + b * (dw + gap), y = h - dh - 0.05; p.rect(x - 0.2, y - 0.2, dw + 0.4, dh + 0.25, P.fitDark); p.rect(x, y, dw, dh, P.fit); for (let k = 1; k < 7; k++) p.rect(x, y + dh * k / 7, dw, 0.06, '#000000', 0.4); p.hazard(x, h - 0.55, dw, 0.5); if (label) p.text(label[b] || '', x + dw / 2, y + dh * 0.36, 0.55, P.mark); } };
const props = (G, x, y, z, r) => { for (const sg of [-1, 1]) { G.cyl([x - 9, y + 1.2, sg * z * 0.8], [x, y, sg * z], 0.22, 6, K.dsteel, 'dark_steel'); G.at([x, y, sg * z], 0, () => { G.M.blades(5, 0, 0.3, r, r * 0.9, 34, K.bronze, 'bronze', sg * 20); G.cyl([-0.5, 0, 0], [0.7, 0, 0], 0.36, 8, K.bronze, 'bronze', 0.12); }); G.box(x + 2.2, x + 4.8, y - r * 0.9, y + r * 1.15, sg * z - 0.12, sg * z + 0.12, null || '#2A2E33'); } };

// 飞行甲板舰缘网：外倾的分段网框
function nets(G, P, x0, x1, dz, y, sternX) {
  const m = G.m(P.fitDark), mf = G.m(P.edge), seg = (a, b, a2, b2) => { G.quad(a, b, b2, a2, m); G.quad(a2, b2, [b2[0], b2[1] + 0.09, b2[2]], [a2[0], a2[1] + 0.09, a2[2]], mf); };
  for (const sg of [-1, 1]) for (let x = x0; x < x1 - 0.5; x += 2.7) { const xb = Math.min(x1, x + 2.45); seg([x, y, sg * dz(x)], [xb, y, sg * dz(xb)], [x, y + 0.3, sg * (dz(x) + 1.15)], [xb, y + 0.3, sg * (dz(xb) + 1.15)]); }
  if (sternX !== undefined) { const w = dz(x1); for (let z = -w + 0.3; z < w - 0.5; z += 2.7) { const zb = Math.min(w - 0.3, z + 2.45); seg([sternX, y, z], [sternX, y, zb], [sternX + 1.15, y + 0.3, z], [sternX + 1.15, y + 0.3, zb]); } }
}

// ═════════════════════════════════════════════════════════════════════════════
// r3 · Dynamo-S 整舰重新设计（概念签稿用，只画外观）
// 以上的画笔、Geo、舰体、安装件、原版武器占位都沿用已签 r2 生成器的写法；以下是 r3 新写的部分。
// 坐标：x 自艏向艉，y 向上（水线 y=0），z 朝左舷。三视图、详图、斜视都由同一个 buildDynamoS('r3') 的几何投影。
// buildDynamoS('old') 是现在正式模型（refit12）的舰岛外形，只用来在详图里画旧稿轮廓做对照。
// ═════════════════════════════════════════════════════════════════════════════
const vadd = (a, b) => [a[0] + b[0], a[1] + b[1], a[2] + b[2]], vmul = (a, k) => [a[0] * k, a[1] * k, a[2] * k], vdot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
// 八点平面环：前后切角分开给。cf / cr = [纵向, 横向]
const ring8 = (xa, xb, w, cf, cr, y) => [[xa, y, -w + cf[1]], [xa, y, w - cf[1]], [xa + cf[0], y, w], [xb - cr[0], y, w], [xb, y, w - cr[1]], [xb, y, -w + cr[1]], [xb - cr[0], y, -w], [xa + cf[0], y, -w]];
// 两个环之间的折面壳（同 house，但上下环自己给，所以前后切角、前后倾都可以不同）。面号：0 前 2 左舷 4 后 6 右舷
function shell(G, B, T, o) {
  const m = G.m(o.col), sd = G.seed++;
  for (let i = 0; i < 8; i++) {
    const j = (i + 1) % 8, wM = dist(B[i], B[j]); if (wM < 1e-6 || (o.omit && o.omit.includes(i))) continue;
    const hM = dist(lerp(T[i], T[j], 0.5), lerp(B[i], B[j], 0.5)), dr = o.draw && o.draw[i];
    if (o.tex !== false && (dr || (i % 2 === 0 && wM > 1.5))) G.tstrip(T[i], T[j], B[j], B[i], wM, hM, o.col, (p, w, h) => { p.plating(sd * 8 + i, o.rh || 1.6); if (dr) dr(p, w, h); }, { ppm: o.ppm || 26 });
    else G.quad(T[i], T[j], B[j], B[i], m);
  }
  if (o.top !== false) {
    if (o.roofDraw) { const zs = T.map(q => q[2]), xs = T.map(q => q[0]), xa = Math.min(...xs), xb = Math.max(...xs), za = Math.min(...zs), zb = Math.max(...zs), W = Math.round((xb - xa) * 30), H = Math.round((zb - za) * 30), cv = new Canvas(W, H, hex(o.top || o.col)); o.roofDraw(pen(cv, 30), xb - xa, zb - za, xa); const mt = { tex: { w: W, h: H, cv, fin: new Uint8Array(W * H) } }, uv = q => [Math.min(0.998, Math.max(0.002, (q[0] - xa) / (xb - xa))), Math.min(0.998, Math.max(0.002, (q[2] - za) / (zb - za)))]; for (let i = 1; i < 7; i++) G.tri(T[0], T[i], T[i + 1], mt, [uv(T[0]), uv(T[i]), uv(T[i + 1])]); }
    else G.fan(T, G.m(o.top || o.col));
  }
  return { B, T, o };
}
// 贴着壳面的一圈色带（窗带、识别带、肩线带）：每个面沿自己的法线抬出 proud，不会和壁面打架
function band(G, h, t0, t1, col, fin = 'paint', faces = [0, 1, 2, 3, 4, 5, 6, 7], proud = 0.07) {
  const m = G.m(col, fin), c = [0, 0, 0]; h.B.forEach(p => { c[0] += p[0] / 8; c[1] += (p[1] + h.T[0][1]) / 16; c[2] += p[2] / 8; });
  for (const i of faces) { const j = (i + 1) % 8; if (dist(h.B[i], h.B[j]) < 1e-6) continue; let n = norm(cross(sub(h.B[j], h.B[i]), sub(h.T[i], h.B[i]))); if (vdot(n, sub(h.B[i], c)) < 0) n = vmul(n, -1); const o = vmul(n, proud), q = (k, t) => vadd(lerp(h.B[k], h.T[k], t), o); G.quad(q(i, t1), q(j, t1), q(j, t0), q(i, t0), m); }
}
// 八边圆台座（与正式模型 refit12 的座面一致：顶面中心就是原版炮台的落座点）
const seat = (G, P, rb, rt, h) => { G.cyl([0, -0.3, 0], [0, h, 0], rb, 8, P.fitDark, 'paint', rt, P.fitTop); G.cyl([0, -0.3, 0], [0, 0.14, 0], rb + 0.28, 8, P.fit, 'paint', rb + 0.2, P.fitDark); };

// r3 舰岛的几个站位（x）与高度，图上的基准线也用它们
const R3 = { A: 53, B: 64.03, C: 74, D: 91, E: 118.4, y0: 8.3, ys: 17.73, yc: 21.3, w0: 8.3, ws: 7.4, wc: 5.0, tailW: 2.6, vls: 99.6 };

function buildDynamoS(variant = 'r3') {
  const G = new Geo(), P = PAL.PALA, L = 150, mx = -1.95, doorX = R3.E;
  const H = hull(G, [
    { pts: [[8, -6.3, 0], [3.5, -4.6, 0], [0, 0, 0], [0.5, 0.7, 0], [4.6, 4.6, 0], [9.5, 9.2, 0]] },
    { x: 19, k: -6.5, b: [2.4, -5.6], w: 4.6, bt: 4.7, n: [4.0, 4.4], d: [3.0, 9.0] },
    { x: 36, k: -6.5, b: [5.5, -5.8], w: 8.2, bt: 8.3, n: [7.5, 4.3], d: [6.4, 8.7] },
    { x: 57, k: -6.5, b: [7.4, -6.0], w: 10.2, bt: 10.3, n: [9.6, 4.2], d: [8.6, 8.5] },
    { x: 92, k: -6.5, b: [7.6, -6.0], w: 10.2, bt: 10.3, n: [9.6, 4.2], d: [8.6, 8.5] },
    { x: 126, k: -6.0, b: [7.0, -5.0], w: 10.0, bt: 10.1, n: [9.4, 4.2], d: [8.5, 8.5] },
    { x: 142, k: -2.8, b: [5.5, -2.2], w: 9.3, bt: 9.5, n: [9.1, 4.2], d: [8.4, 8.5] },
    { x: 150, k: -0.6, b: [4.8, -0.4], w: 8.6, bt: 8.9, n: [8.7, 4.2], d: [8.2, 8.5], xo: [0, 0, 0, 0, 0, -2.0] },
  ], P, {
    L, Bh: 11.5, h3: 3.6, h4: 4.6,
    strake3: (p, h) => { for (const x of [60, 78, 98, 116]) p.rect(x, h * 0.25, 1.2, 0.45, '#000000', 0.45); },
    strake4: (p, h) => { p.text('552', 33, h * 0.72, 2.6, P.mark); p.rect(41.5, h * 0.3, 2.2, 1.4, P.id); p.rect(41.5, h * 0.3 + 1.55, 2.2, 0.3, P.mark); p.text('DYNAMO-S', 137, h * 0.55, 0.85, P.mark); for (let x = 50; x < 146; x += 11) p.rect(x, h - 0.4, 0.7, 0.22, '#000000', 0.45); },
    deck: (p, Z) => {
      p.rect(doorX - 0.2, 0, 150.8 - doorX + 0.2, 23, P.fdeck);
      for (let x = 12; x < 150; x += 2.8) for (let z = -8.4; z <= 8.4; z += 2.8) p.rect(x - 0.1, Z(z) - 0.1, 0.2, 0.2, '#FFFFFF', 0.12);
      p.frame(128.0 + mx, Z(-7.3), 19.6, 14.6, 0.34, P.line); p.ring(137.6 + mx, Z(0), 5.2, 0.6, P.line); p.ring(137.6 + mx, Z(0), 1.9, 0.26, P.line); p.line(128.0 + mx, Z(0), 147.6 + mx, Z(0), 0.3, K.HE);
      for (const s of [-1, 1]) { p.line(147.6 + mx, Z(s * 7.3), 141.3 + mx, Z(s * 3.8), 0.26, P.line); p.dash(doorX + 1.0, Z(s * 7.8), 148, Z(s * 7.8), 0.3, P.id, 1.4, 1.0); }
      p.text('2', 130.6 + mx, Z(5.2) + 0.65, 1.3, P.line); p.frame(129.2 + mx, Z(5.2) - 1.2, 2.8, 2.4, 0.2, P.line);
      for (let k = 0, zz = -5.07; zz < 5.07 - 1e-6; k++, zz += 0.6) p.rect(doorX + 0.06, Z(zz), 0.42, 0.6, k % 2 ? K.black : K.haz);
      for (const s of [-1, 1]) { p.rect(14, Z(s * 0.7) - 0.3, 3.6, 0.6, P.fitDark); p.disc(19.5, Z(s * 1.3), 0.6, P.fitDark); }
    },
  });
  const dy = H.dy;
  G.M.loft([[-5.0, 0.3, { dy: -4.3 }], [-3.4, 1.8, { dy: -4.3 }], [1.5, 2.6, { dy: -4.3, wy: 0.92 }], [9, 2.3, { dy: -4.4, wy: 0.9 }], [17, 1.2, { dy: -5.0 }], [23, 0.4, { dy: -5.6 }]], { sides: 12, paint: T => { T.zone(-5, 23, P.anti); T.zone(-5, 3.0, '#1B1C1E', 'rubber'); T.band(3.5, 0.5, P.boot); } });
  props(G, 139, -4.4, 4.6, 2.4);
  // 艏甲板：主炮座（折面长台）+ 原版主炮占位、原版垂发区、前一对近防炮座 + 原版近防炮占位。位置与正式模型 refit12 的挂点相同
  const gx = 31.5, gy = 9.35;
  G.house({ x0: gx - 6.5, x1: gx + 7.8, y0: 8.3, y1: dy(gx - 6.5) + 0.16, w0: 4.2, w1: 4.12, f: 0.05, a: 0.05, ch: [2.3, 1.7], col: P.fit, top: P.fitDark, tex: false });
  G.house({ x0: gx - 6.2, x1: gx + 7.5, y0: 8.3, y1: gy, w0: 3.9, w1: 3.4, f: 0.5, a: 0.4, ch: [2.2, 1.6], col: P.fitDark, top: P.fitTop, tex: false });
  G.at([gx, gy - 0.3, 0], 0, () => STOCK.rail(G, P));
  STOCK.cells(G, P, 39.5, 48.5, dy(44) - 0.02, 3.4, 8, 4, '#5B584D');
  for (const sg of [-1, 1]) { G.at([50.6, dy(50.6), sg * 5.9], 0, () => seat(G, P, 1.7, 1.4, 0.9)); G.at([50.6, dy(50.6) + 0.4, sg * 5.9], 0, () => STOCK.ciws(G, P, 1.15)); }

  const sideDoors = (p, w, h) => { doorsDraw(4, P)(p, w, h); const x = w * 0.62 - 3.1, y = h - 4.6; p.rect(x - 0.15, y - 0.15, 6.5, 2.9, P.fitDark); p.rect(x, y, 6.2, 2.6, P.fit); for (let k = 1; k < 6; k++) p.rect(x, y + 2.6 * k / 6, 6.2, 0.05, '#000000', 0.4); p.rect(x - 4.0, y + 0.5, 1.5, 1.0, P.id); for (const q of [0.3, 0.52, 0.86]) p.rect(w * q - 0.6, 5.2, 1.2, 0.4, '#000000', 0.42); };
  const doorTex = (p, w, h) => { const dw = 10.15, dh = 8.19, x = (w - dw) / 2, y = h - dh - 0.05; p.rect(x - 0.4, y - 0.7, dw + 0.8, dh + 0.75, P.fitDark); p.rect(x, y, dw, dh, '#2A2925'); for (let k = 1; k < 10; k++) p.rect(x, y + dh * k / 10, dw, 0.07, '#000000', 0.45); p.rect(x + dw / 2 - 0.06, y, 0.12, dh, '#000000', 0.5); p.text('IBIS', x + dw * 0.25, y - 0.14, 0.42, P.mark); p.text('IBIS', x + dw * 0.75, y - 0.14, 0.42, P.mark); p.hazard(x, h - 0.5, dw, 0.45); };
  const roofLines = (vx, x0r) => (p, w, h, xa) => { for (let x = 1.2; x < w; x += 2.8) for (let z = 0.95; z < h; z += 2.8) p.rect(x - 0.1, z - 0.1, 0.2, 0.2, '#FFFFFF', 0.1); for (const z of [0.45, h - 0.65]) p.line(x0r - xa + 0.6, z + 0.1, w - 0.6, z + 0.1, 0.2, P.line, 0.45); const v = vx - xa; p.rect(v - 6.75, h / 2 - 3.35, 13.5, 6.7, '#000000', 0.22); p.frame(v - 6.95, h / 2 - 3.55, 13.9, 7.1, 0.14, P.id, 0.85); };
  let vlsX;
  if (variant === 'r3') {
    // ── r3 舰岛：一个壳，从舰桥前缘一直到机库门 ──
    // 下层主体：两舷各一个斜面，从前到后不断；肩线（顶沿）在 ys，一条直线通到机库门；前端是一个整面的前倾面，切角放大成两块斜向的肩面
    const k1 = R3.ws / R3.w0, cf = [4.5, 3.0], cr = [1.2, 1.2], run = 8.0;
    const B1 = ring8(R3.A, R3.E, R3.w0, cf, cr, R3.y0), T1 = ring8(R3.A + run, R3.E - 0.9, R3.ws, [cf[0] * k1, cf[1] * k1], [cr[0] * k1, cr[1] * k1], R3.ys);
    vlsX = R3.vls;
    const body = shell(G, B1, T1, { col: P.upper, top: P.roof, rh: 2.0, draw: { 2: sideDoors, 6: sideDoors, 4: doorTex }, roofDraw: roofLines(vlsX, R3.D) });
    // 上层桥冠：坐在肩线上，前倾面与主体的前倾面是同一个面，侧壁从肩线起向内收（肩线处只是一道折线，没有台阶）
    const k2 = R3.wc / R3.ws, cf1 = [cf[0] * k1, cf[1] * k1], B2 = ring8(R3.A + run, R3.C, R3.ws, cf1, [0, 0], R3.ys), T2 = ring8(R3.B, R3.C, R3.wc, [cf1[0] * k2, cf1[1] * k2], [0, 0], R3.yc);
    const crown = shell(G, B2, T2, { col: P.upper, top: P.roof, rh: 1.8, omit: [4], roofDraw: (p, w, h) => { p.frame(0.5, 0.5, w - 1.0, h - 1.0, 0.1, '#000000', 0.28); p.rect(w * 0.45, h / 2 - 1.6, w * 0.42, 3.2, '#000000', 0.2); } });
    // 尾坡：桥冠后端不立墙，顶面沿一道长坡落到肩线，同时两侧向中线收窄，在 D 收成一条短棱。三个面：坡面 + 两块三角侧面
    const Ab = sg => [R3.C, R3.ys, sg * R3.ws], At = sg => [R3.C, R3.yc, sg * R3.wc], Cq = sg => [R3.D, R3.ys, sg * R3.tailW];
    G.tstrip(At(1), At(-1), Cq(-1), Cq(1), 2 * R3.wc, dist(At(1), Cq(1)), P.roof, (p, w, h) => { p.frame(0.5, 0.4, w - 1.0, h - 0.8, 0.1, '#000000', 0.28); for (let y = 2.4; y < h - 1; y += 2.4) p.rect(0.8, y, w - 1.6, 0.06, '#000000', 0.3); }, { ppm: 26 });
    for (const sg of [-1, 1]) {
      const A = Ab(sg), Bt = At(sg), C = Cq(sg), n = vmul(norm(cross(sub(C, A), sub(Bt, A))), sg > 0 ? -1 : 1), nn = n[2] * sg < 0 ? vmul(n, -1) : n, o = vmul(nn, 0.07), Pq = (u, t) => vadd(lerp(lerp(A, Bt, t), C, u), o);
      G.tri(A, Bt, C, G.m(P.upper));
      G.tri(Pq(0, 0.86), Pq(0, 0.99), Pq(0.97, 0.5), G.m(P.id));                                   // 识别红带沿坡沿收到尾尖
      G.quad(Pq(0.06, 0.62), Pq(0.42, 0.62), Pq(0.42, 0.2), Pq(0.06, 0.2), G.m(P.sensor, 'dark_steel')); // 阵面板跟着三角面走
    }
    // 涂装：窗带绕桥冠前面和两侧；识别红带压在桥冠顶沿；一道深色肩线带贴着肩线从艏到机库门
    band(G, crown, 0.26, 0.56, P.glass, 'steel', [7, 0, 1, 2, 6]); band(G, crown, 0.86, 0.99, P.id, 'paint', [7, 0, 1, 2, 6]);
    band(G, body, 0.935, 0.985, P.sensor, 'paint', [7, 0, 1, 2, 6], 0.06); band(G, body, 0.60, 0.80, P.sensor, 'dark_steel', [0], 0.08);
    for (const sg of [-1, 1]) G.at([82, 8.75, sg * 8.29], sg > 0 ? 0 : 180, () => FIT.slot324(G, P, false), 5.5);
    for (const sg of [-1, 1]) { G.at([94.4, R3.ys, sg * 6.5], sg > 0 ? 0 : 180, () => FIT.locker(G, P, 'nm2')); G.at([104.8, R3.ys, sg * 6.5], sg > 0 ? 0 : 180, () => FIT.locker(G, P, 'md6')); }
  } else {
    // ── 旧稿（正式模型 refit12 现状）：截顶舰桥 + 顶层，后面一段同高的连体舱室直接顶在舰桥后壁上 ──
    const dh = G.house({ x0: 53, x1: 89, y0: 8.3, y1: 19.6, w0: 8.2, w1: 4.8, f: 9.5, a: 6.5, ch: [3.0, 2.0], col: P.upper, top: P.roof, rh: 2.3, draw: { 2: doorsDraw(3, P), 6: doorsDraw(3, P) } });
    G.belt(dh, 0.585, 0.665, P.glass, 'steel', [7, 0, 1, 2, 6]); G.belt(dh, 0.74, 0.9, P.sensor, 'dark_steel', [0, 2, 4, 6], 0.1); G.belt(dh, 0.935, 0.99, P.id);
    G.house({ x0: 66.5, x1: 80.0, y0: 19.6, y1: 21.4, w0: 3.4, w1: 2.86, f: 1.5, a: 1.0, ch: [1.3, 0.9], col: P.upper, top: P.roof, tex: false });
    vlsX = 96.6;
    const B1 = ring8(82.4, R3.E, R3.w0, [0, 0], [1.2, 1.2], R3.y0), T1 = ring8(83.4, R3.E - 0.9, R3.ws, [0, 0], [1.07, 1.07], R3.ys);
    shell(G, B1, T1, { col: P.upper, top: P.roof, rh: 2.0, draw: { 2: doorsDraw(2, P), 6: doorsDraw(2, P), 4: doorTex }, roofDraw: roofLines(vlsX, 83.4) });
    for (const sg of [-1, 1]) G.at([80, 8.75, sg * 8.02], sg > 0 ? 0 : 180, () => FIT.slot324(G, P, false), 17);
    for (const sg of [-1, 1]) { G.at([88.2, R3.ys, sg * 6.6], sg > 0 ? 0 : 180, () => FIT.locker(G, P, 'nm2')); G.at([103.6, R3.ys, sg * 6.5], sg > 0 ? 0 : 180, () => FIT.locker(G, P, 'md6')); }
  }
  // 屋面上的东西（两稿相同）：嵌进屋面的 AShM-300T 盖组、后一对近防炮座 + 占位、航空管制室、ATR-10 两座。红外架不装
  G.at([vlsX, R3.ys - 1.14, 0], 0, () => FIT.vlsT(G, P));
  for (const sg of [-1, 1]) { G.at([109, R3.ys, sg * 4.3], 0, () => seat(G, P, 1.7, 1.4, 0.7)); G.at([109, R3.ys + 0.2, sg * 4.3], 180, () => STOCK.ciws(G, P, 1.15)); G.at([doorX - 3.4, R3.ys, sg * 4.9], sg * 108, () => FIT.atrRack(G, P)); }
  const fc = G.house({ x0: doorX - 8.8, x1: doorX - 4.4, y0: R3.ys, y1: R3.ys + 1.9, w0: 2.0, w1: 1.7, f: 0.5, a: 0.9, ch: [0.5, 0.5], col: P.upper, top: P.roof, tex: false }); G.belt(fc, 0.42, 0.8, P.glass, 'steel', [2, 3, 4, 5, 6]);
  nets(G, P, doorX + 0.8, 147.8, H.dz, 8.5, 148);
  G.at([150.02, 2.5, 5.2], 90, () => FIT.arrayPort(G, P)); G.at([150.02, 2.5, -5.2], 90, () => FIT.td1Port(G, P));
  return { G, P, L, variant };
}

// ═════════ 版式 ═════════
const BG = [220, 225, 226], INK = hex('#1E262C'), GREY = hex('#5E6A72'), RULE = hex('#AEB7BB'), REDL = hex('#B3261E'), WATER = hex('#CBD7DC');
const tx = (cv, s, x, y, size, col = INK, align = 'l', bold = false) => (bold ? F.zb : F.zh).draw(cv, s, x, y, size, col, align);
const CAMS = { side: { f: [0, 0, -1], u: [0, 1, 0] }, top: { f: [0, -1, 0], u: [0, 0, -1] }, front: { f: [1, 0, 0], u: [0, 1, 0] }, rear: { f: [-1, 0, 0], u: [0, 1, 0] } };
const bowQ = { f: norm([0.60, -0.40, -0.69]), u: [0, 1, 0], persp: 2.4 }, sternQ = { f: norm([-0.60, -0.44, -0.67]), u: [0, 1, 0], persp: 2.4 };
const cap = (cv, s, x, y, size = 27) => tx(cv, s, x, y, size, GREY);
const tri2 = (cv, x, y, s, dir, col) => cv.fill([[[x, y], [x + dir * s, y - s * 0.55], [x + dir * s, y + s * 0.55]]], col);
const dashV = (cv, x, y0, y1, col, a = 0.55) => { for (let y = y0; y < y1; y += 14) cv.rect(x - 1, y, x + 1, Math.min(y1, y + 8), col, a); };
const crop = (im, x, y, w, h) => { x = Math.round(x); y = Math.round(y); w = Math.round(w); h = Math.round(h); const d = new Uint8ClampedArray(w * h * 4); for (let j = 0; j < h; j++) { const sy = y + j; if (sy < 0 || sy >= im.h) continue; for (let i = 0; i < w; i++) { const sx = x + i; if (sx < 0 || sx >= im.w) continue; const s = (sy * im.w + sx) * 4, o = (j * w + i) * 4; d[o] = im.d[s]; d[o + 1] = im.d[s + 1]; d[o + 2] = im.d[s + 2]; d[o + 3] = im.d[s + 3]; } } return { w, h, d }; };
// 一张图的外轮廓线（只取外沿），用来把旧稿轮廓压到新稿上
const outline = (im, col, r = 2) => { const { w, h } = im, d = new Uint8ClampedArray(w * h * 4), A = (x, y) => x >= 0 && y >= 0 && x < w && y < h && im.d[(y * w + x) * 4 + 3] > 128; for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) { if (A(x, y)) continue; let e = false; for (let j = -r; j <= r && !e; j++) for (let i = -r; i <= r; i++) if (A(x + i, y + j)) { e = true; break; } if (e) { const o = (y * w + x) * 4; d[o] = col[0]; d[o + 1] = col[1]; d[o + 2] = col[2]; d[o + 3] = 255; } } return { w, h, d }; };
const dashed = (im, n = 18, on = 11) => { for (let y = 0; y < im.h; y++) for (let x = 0; x < im.w; x++) if ((x + y) % n >= on) im.d[(y * im.w + x) * 4 + 3] = 0; return im; };
// 只留 x ≥ x0 的部分（斜视详图用：从艉后看，切口在背面，看不见）
function clipFwd(M, x0) { const out = { t: [], font: M.font }; for (const t of M.t) { const V = t.p.map((p, i) => ({ p, uv: t.uv ? t.uv[i] : null })), R = []; for (let i = 0; i < 3; i++) { const a = V[i], b = V[(i + 1) % 3], ia = a.p[0] >= x0, ib = b.p[0] >= x0; if (ia) R.push(a); if (ia !== ib) { const k = (x0 - a.p[0]) / (b.p[0] - a.p[0]); R.push({ p: lerp(a.p, b.p, k), uv: a.uv ? [a.uv[0] + (b.uv[0] - a.uv[0]) * k, a.uv[1] + (b.uv[1] - a.uv[1]) * k] : null }); } } for (let i = 1; i < R.length - 1; i++) out.t.push({ p: [R[0].p, R[i].p, R[i + 1].p], n: null, uv: t.uv ? [R[0].uv, R[i].uv, R[i + 1].uv] : null, mat: t.mat }); } return out; }

const STN = [['A', R3.A, '舰岛前缘'], ['B', R3.B, '桥冠顶前沿'], ['C', R3.C, '尾坡起点'], ['D', R3.D, '尾坡收尖'], ['E', R3.E, '机库门']];

function mainSheet(S, Old) {
  const W = 3600, Hh = 2760, cv = new Canvas(W, Hh, BG), G = S.G, P = S.P, b = G.bounds(), ox = 150;
  cv.rect(40, 40, 54, Hh - 40, hex(P.id));
  tx(cv, 'Dynamo-S 反潜改型驱逐舰 · 整舰三视图 r3', 90, 112, 70, INK, 'l', true); tx(cv, 'PALA · 推荐造型：连贯舰岛。舰桥、后部垂发屋面、机库是同一个壳，肩线一条直线从艏通到机库门', 92, 166, 32, GREY);
  tx(cv, 'Undertow 暗流 · 原创架空外观 · 概念签稿 r3（待签）', W - 60, 96, 30, INK, 'r'); tx(cv, '只表示外观 · 侧 / 俯 / 艏三视由同一几何投影，同一比例 · 图上不出尺寸', W - 60, 142, 25, GREY, 'r');
  cv.rect(60, 190, W - 60, 192, RULE);
  const sc = Math.min(3300 / (b.hi[0] - b.lo[0]), 800 / (b.hi[1] - b.lo[1])), oy = 330;
  const side = render(G.M, CAMS.side, { scale: sc }), X = x => ox + 6 + (x - b.lo[0]) * sc, Y = y => oy + 6 + (b.hi[1] - y) * sc;
  cv.rect(ox - 50, Y(0), ox + side.w + 50, Y(b.lo[1]) + 12, WATER); cv.rect(ox - 50, Y(0) - 1.5, ox + side.w + 50, Y(0) + 1.5, hex('#8FA6B1'));
  cv.blit(side, ox, oy); tx(cv, '水线', ox + side.w + 44, Y(0) - 10, 24, hex('#6F8792'), 'r');
  cap(cv, '侧视（左舷）', 64, oy - 92, 30);
  const ends = (yy) => { tri2(cv, 70, yy, 22, 1, INK); tx(cv, '艏', 100, yy + 11, 30, INK, 'l', true); tri2(cv, W - 70, yy, 22, -1, INK); tx(cv, '艉', W - 100, yy + 11, 30, INK, 'r', true); };
  ends(Y(13.5));
  const labels = [['原版主炮（占位）· 折面炮座', 27, 11.6, 17, 1], ['原版垂发区', 44, 9.3, 40, 0], ['前近防炮 ×2（原版占位）', 50.6, 12.2, 49.5, 1], ['桥冠 · 窗带 · 识别红带', 68, 20.4, 66, 0], ['尾坡（顶面落到肩线）', 82.5, 19.3, 83, 1], ['肩线：一条直线到机库门', 88, 17.5, 97, 0], ['AShM-300T 垂发 2×8（嵌入屋面）', 99.6, 17.9, 104.5, 1], ['后近防炮 ×2', 109, 20.3, 117, 0], ['ATR-10 发射架 ×2', 115, 20.6, 126, 1], ['机库 · Ibis ×2', 117.6, 13, 132, 0], ['飞行甲板 · 舰缘网', 137, 8.9, 143, 1]];
  for (const [t, x, y, lx, row] of labels) { const px = X(x), py = Y(y), ly = oy - 30 - row * 46, lxp = X(lx); cv.line(lxp, ly + 8, px, py, 2.2, INK, 0.8); cv.fill([[[px - 5, py - 5], [px + 5, py - 5], [px + 5, py + 5], [px - 5, py + 5]]], INK); tx(cv, t, lxp, ly, 29, INK, 'c'); }
  const lowY = Y(b.lo[1]) + 58;
  for (const [t, x, y, lx0, al] of [['内倾穿浪艏', 2.6, 3.4, -4.5, 'l'], ['加大艏声呐罩', 3, -4.4, 20, 'l'], ['324 槽（两舷）', 82, 9.6, 82, 'c'], ['拖曳阵口 / TD-1 门', 150, 2.5, 150, 'r']]) { const px = X(x), py = Y(y), lpx = X(lx0); cv.line(lpx, lowY - 28, px, py, 2.2, INK, 0.8); cv.fill([[[px - 5, py - 5], [px + 5, py - 5], [px + 5, py + 5], [px - 5, py + 5]]], INK); tx(cv, t, lpx, lowY, 29, INK, al); }
  // 俯视：与侧视同一比例、同一纵向位置
  const toy = lowY + 86, top = render(G.M, CAMS.top, { scale: sc }); cv.blit(top, ox, toy); cap(cv, '俯视（与侧视同比例、纵向对齐；图下方是左舷）', 64, toy - 12, 30); ends(toy + top.h / 2);
  // 纵向基准线 A–E：侧视与俯视共用
  for (const [k, x] of STN) { const px = X(x); dashV(cv, px, Y(b.hi[1]) + 4, toy + top.h - 4, REDL, 0.5); const cy = lowY + 34; cv.fill([[...Array(20)].map((_, i) => [px + 19 * Math.cos(i / 20 * 6.2832), cy + 19 * Math.sin(i / 20 * 6.2832)])], REDL); F.st.draw(cv, k, px, cy + 10, 28, [255, 255, 255], 'c'); }
  tx(cv, '基准线  ' + STN.map(s => s[0] + ' ' + s[2]).join('   ·   '), X(R3.A) - 30, toy + top.h + 34, 26, REDL, 'l');
  const by = toy + top.h + 78; cv.rect(60, by - 14, W - 60, by - 12, RULE);
  // 艏视 / 艉视：与侧视同一比例的 2 倍
  const availH = Hh - by - 90, se = Math.min(sc * 2, (availH - 30) / (b.hi[1] - b.lo[1]));
  const fr = render(G.M, CAMS.front, { scale: se }), re = render(G.M, CAMS.rear, { scale: se }), vy = by + 26;
  const wy = vy + 6 + (b.hi[1] - 0) * se; cv.rect(100, wy, 140 + fr.w + 50 + re.w + 40, vy + fr.h + 4, WATER); cv.rect(100, wy - 1.5, 140 + fr.w + 50 + re.w + 40, wy + 1.5, hex('#8FA6B1'));
  cv.blit(fr, 140, vy); cv.blit(re, 140 + fr.w + 50, vy);
  tx(cv, '艏视（从艏向艉看）', 140 + fr.w / 2, vy + fr.h + 46, 30, INK, 'c', true); tx(cv, '艉视（从艉向艏看）', 140 + fr.w + 50 + re.w / 2, vy + fr.h + 46, 30, INK, 'c', true);
  tx(cv, '艏视、艉视为侧视比例的 ' + (se / sc).toFixed(1) + ' 倍', 140, vy + fr.h + 84, 24, GREY);
  const px0 = 140 + fr.w + 50 + re.w + 80, pw = 1330, ph = Math.floor((availH + 40) / 2);
  const pa = render(G.M, bowQ, { fit: [pw, ph] }), pb = render(G.M, sternQ, { fit: [pw, ph] });
  cv.blit(pa, px0 + (pw - pa.w) / 2, by + 4); cv.blit(pb, px0 + (pw - pb.w) / 2, by + ph + 14); cap(cv, '透视 · 艏侧（辅助）', px0, by + 30); cap(cv, '透视 · 艉侧（辅助）', px0, by + ph + 40);
  // 右栏
  const cx = px0 + pw + 40; let y = by + 36; tx(cv, '推荐造型要点', cx, y, 32, INK, 'l', true); y += 50;
  for (const n of ['舰桥、垂发屋面、机库并成一个舰岛壳', '两舷各一个斜面，肩线一条直线通到机库门', '前倾面一整面：甲板 → 肩线 → 桥冠顶', '桥冠后端不立墙：长尾坡落到肩线并收窄', '垂发屋面与机库屋面同高，盖组嵌入', '顶面只留桥冠平顶，无桅、无零散小盒', '主炮、四座近防炮、飞行甲板、机库门位置不变']) { cv.rect(cx, y - 17, cx + 10, y - 7, hex(P.id)); tx(cv, n, cx + 26, y, 25, INK); y += 41; }
  y += 14; tx(cv, '配色（同 r2）', cx, y, 32, INK, 'l', true); y += 24;
  const pal = [['舰体暖灰', P.hull], ['上层建筑', P.upper], ['舱顶', P.roof], ['甲板', P.deck], ['飞行甲板', P.fdeck], ['水线带黑', P.boot], ['水下氧化红', P.anti], ['PALA 识别红', P.id], ['窗带', P.glass], ['模块件灰褐', P.fit]];
  pal.forEach(([n, c], i) => { const xx = cx + (i % 2) * 330, yy = y + Math.floor(i / 2) * 48; cv.rect(xx, yy, xx + 66, yy + 36, hex(c)); cv.rect(xx, yy, xx + 66, yy + 2, RULE); tx(cv, n, xx + 80, yy + 27, 24, INK); });
  y += Math.ceil(pal.length / 2) * 48 + 48; tx(cv, '同比例侧影：现状 / r3', cx, y, 32, INK, 'l', true); y += 16;
  const k = 4.2; for (const [T, nm] of [[Old, '现状（正式模型 refit12）'], [S, 'r3 推荐']]) { const im = render(T.G.M, CAMS.side, { scale: k }); cv.blit(im, cx, y); tx(cv, nm, cx + 6, y + im.h + 26, 24, GREY); y += im.h + 46; }
  cv.save(path.join(OUT, 'dynamo_s_r3_three_view.png'));
}

function detailSheet(S, Old) {
  const W = 3600, Hh = 2620, cv = new Canvas(W, Hh, BG), P = S.P, s = 21.5, xa = 46, xb = 124, cw = Math.round((xb - xa) * s), gap = 70, x1 = 90, x2 = x1 + cw + gap;
  cv.rect(40, 40, 54, Hh - 40, hex(P.id));
  tx(cv, 'Dynamo-S r3 · 连接处详图：舰桥 → 垂发屋面 → 机库', 90, 112, 66, INK, 'l', true); tx(cv, '左列是现状（正式模型 refit12），右列是 r3 推荐。同一比例、同一取景；右列的红色虚线是现状的外轮廓', 92, 166, 30, GREY);
  tx(cv, 'Undertow 暗流 · 原创架空外观 · 概念签稿 r3（待签）', W - 60, 96, 30, INK, 'r'); tx(cv, '艏在左，艉在右 · 只表示外观 · 图上不出尺寸', W - 60, 142, 25, GREY, 'r');
  cv.rect(60, 190, W - 60, 192, RULE);
  const view = (T, cam, y0m, y1m, isTop) => { const b = T.G.bounds(), im = render(T.G.M, cam, { scale: s }); return isTop ? crop(im, 6 + (xa - b.lo[0]) * s, im.h / 2 - (y1m - y0m) / 2 * s, cw, (y1m - y0m) * s) : crop(im, 6 + (xa - b.lo[0]) * s, 6 + (b.hi[1] - y1m) * s, cw, (y1m - y0m) * s); };
  const X = (x0, x) => x0 + (x - xa) * s;
  // 侧视
  let y = 300; const so = view(Old, CAMS.side, 3, 24.5), sn = view(S, CAMS.side, 3, 24.5), Ys = yy => y + (24.5 - yy) * s;
  tx(cv, '侧视 · 现状', x1, y - 22, 34, INK, 'l', true); tx(cv, '侧视 · r3 推荐', x2, y - 22, 34, INK, 'l', true);
  cv.blit(so, x1, y); cv.blit(sn, x2, y); cv.blit(dashed(outline(so, REDL, 2)), x2, y);
  const note = (x0, x, yy, lx, ly, t, col = INK, al = 'l') => { const px = X(x0, x), py = Ys(yy), qx = X(x0, lx), qy = Ys(ly); cv.line(qx, qy, px, py, 2.4, col, 0.9); cv.fill([[[px - 6, py - 6], [px + 6, py - 6], [px + 6, py + 6], [px - 6, py + 6]]], col); tx(cv, t, qx + (al === 'l' ? 8 : -8), qy + 9, 27, col, al); };
  note(x1, 83.0, 18.6, 91, 22.6, '舰桥后壁在这里竖着截断，后面的舱室像另贴的一块', REDL);
  note(x1, 82.4, 13, 60, 4.6, '侧壁在舰桥后角换了一个面，出一道竖缝', REDL);
  note(x2, 82.5, 19.5, 88, 23.2, '尾坡：桥冠顶面沿一道长坡落到肩线，没有竖墙');
  note(x2, 97, 17.73, 100, 21.2, '肩线从艏到机库门是一条直线');
  note(x2, 61, 13, 49, 4.6, '两舷各一个斜面，从舰岛前缘通到机库门，中间不换面');
  for (const [k, x] of STN) { const px = X(x2, x); dashV(cv, px, y + 6, y + sn.h + 26, REDL, 0.5); F.st.draw(cv, k, px, y + sn.h + 56, 28, REDL, 'c'); }
  // 俯视
  y += so.h + 150; const to = view(Old, CAMS.top, -11.5, 11.5, true), tn = view(S, CAMS.top, -11.5, 11.5, true), Yt = z => y + (z + 11.5) * s;
  tx(cv, '俯视 · 现状', x1, y - 22, 34, INK, 'l', true); tx(cv, '俯视 · r3 推荐', x2, y - 22, 34, INK, 'l', true);
  cv.blit(to, x1, y); cv.blit(tn, x2, y);
  const noteT = (x0, x, z, lx, lz, t, col = INK, al = 'l') => { const px = X(x0, x), py = Yt(z), qx = X(x0, lx), qy = Yt(lz); cv.line(qx, qy, px, py, 2.4, col, 0.9); cv.fill([[[px - 6, py - 6], [px + 6, py - 6], [px + 6, py + 6], [px - 6, py + 6]]], col); tx(cv, t, qx + (al === 'l' ? 8 : -8), qy + 9, 27, col, al); };
  noteT(x1, 83.4, 5.6, 88, 12.4, '两块平面在这里相撞：梯形舰桥顶住一块长方形', REDL);
  noteT(x2, 83, 4.6, 78, 12.4, '桥冠向后收窄成尾坡，屋面从两侧逐渐放宽');
  noteT(x2, 60, 6.6, 50, -12.6, '前端切角放大成两块斜肩面，外形从前缘起就是一个整体');
  for (const [k, x] of STN) { const px = X(x2, x); dashV(cv, px, y + 6, y + tn.h - 6, REDL, 0.4); }
  // 后斜视（r3）
  y += to.h + 120; tx(cv, '后斜视 · r3 推荐（从左舷艉后上方看连接处）', x1, y - 22, 34, INK, 'l', true);
  const cam = { f: norm([-0.66, -0.47, -0.59]), u: [0, 1, 0], persp: 2.6 }, ph = Hh - y - 60, pv = render(clipFwd(S.G.M, 38), cam, { fit: [2300, ph] }); cv.blit(pv, x1, y + (ph - pv.h) / 2);
  const po = render(clipFwd(Old.G.M, 38), cam, { fit: [1060, 520] }), rx = x1 + 2300 + 60; cv.blit(po, rx, y + 10); tx(cv, '同角度 · 现状', rx, y + po.h + 44, 28, GREY);
  let ny = y + po.h + 110; tx(cv, '连接处改了什么', rx, ny, 32, INK, 'l', true); ny += 50;
  for (const n of ['舰桥不再是单独的截顶块：下半并进舰岛主体，', '    上半留作桥冠坐在肩线上', '舰岛两舷斜面与机库侧壁是同一个面', '桥冠后壁取消，换成长尾坡 + 两块三角侧面', '舰桥原后壁、后部舱室前端外壳都重新分面', '窗带、红带、肩线带跟着新折面收口', '屋面装备、炮座、机库门、飞行甲板不变']) { if (!n.startsWith(' ')) cv.rect(rx, ny - 17, rx + 10, ny - 7, hex(P.id)); tx(cv, n.trim(), rx + 26, ny, 25, INK); ny += 40; }
  cv.save(path.join(OUT, 'dynamo_s_r3_join_detail.png'));
}

const t0 = Date.now(), New = buildDynamoS('r3'), Old = buildDynamoS('old');
mainSheet(New, Old); console.log('dynamo_s_r3_three_view.png', New.G.t.length, 'tris');
detailSheet(New, Old); console.log('dynamo_s_r3_join_detail.png');
console.log('done in', ((Date.now() - t0) / 1000).toFixed(1), 's →', OUT);
