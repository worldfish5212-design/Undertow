// Undertow · 水面舰艇正式模型：几何与涂装（可编辑源）
// 由签稿的 surface/concepts/r2/tools/gen_surface_r2.js 的 buildFathom / buildDynamoS / FIT 适配而来：
//   外形数值、涂装和标识与签稿相同；为了成为能单面渲染的游戏网格，这里另外做了
//   · 每个面朝外的绕序（凸体按形心定向，贴片按“左上-右上-右下-左下”定向）
//   · 被贴片盖住的面不再生成；薄片改成有厚度的实体
//   · 每个三角带 部件名 / LOD 掩码 / 所属零件的尺寸（供自动减面）
//   · 原版可动武器（主炮、近防炮）只留底座，位置另由挂点给出
// 坐标（本文件内）：x 自艏向艉，y 向上（水线 y=0），z 朝左舷。导出时再换到 Unity 轴向。
// 全部为原创架空外观，只有外表；不含任何原版模型或贴图。
'use strict';
const { Canvas, Font, hex } = require('../../../stores/concepts/r3/tools/r3_engine.js');
const F = { st: new Font('C:/Windows/Fonts/bahnschrift.ttf') };
const FIN = { paint: 0, rubber: 1, anechoic: 2, steel: 3, copper: 4, bronze: 5, dark_steel: 6 };
const D2R = Math.PI / 180;
const norm = a => { const l = Math.hypot(a[0], a[1], a[2]) || 1; return [a[0] / l, a[1] / l, a[2] / l]; };
const sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const lerp = (a, b, t) => [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t];
const dist = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1], a[2] - b[2]);

// ───────── 配色（与签稿 r2 相同）─────────
const K = { LT: '#2F8B97', RB: '#7660A8', DY: '#4C8F62', HE: '#E7B821', haz: '#D9A520', black: '#17191B', steel: '#80858A', dsteel: '#3A3C3F', bronze: '#8E7448' };
const PAL = {
  BDF: { name: 'BDF', hull: '#868D94', upper: '#9299A0', roof: '#5B626A', deck: '#3F4347', fdeck: '#36393D', boot: '#23282D', anti: '#2E3C48', fit: '#7A828A', fitTop: '#565E66', fitDark: '#3B4148', glass: '#18242F', mark: '#D4DBE0', id: '#2E5C96', line: '#DCE2E6', sensor: '#2D343B', edge: '#9CA3AA' },
  PALA: { name: 'PALA', hull: '#7A8086', upper: '#868C93', roof: '#53585E', deck: '#3C3F42', fdeck: '#34373A', boot: '#1E2023', anti: '#6E2F28', fit: '#6E747B', fitTop: '#4E5359', fitDark: '#363A3F', glass: '#1A2026', mark: '#DCE0E3', id: '#9A2B26', line: '#D6DADF', sensor: '#2B2F34', edge: '#91979E' },
};

// ───────── 贴图画笔（单位：米）─────────
function clipX(poly, x0, x1) { const clip = (pts, x, keepGreater) => { const out = []; for (let i = 0; i < pts.length; i++) { const a = pts[i], b = pts[(i + 1) % pts.length], ia = keepGreater ? a[0] >= x : a[0] <= x, ib = keepGreater ? b[0] >= x : b[0] <= x; if (ia) out.push(a); if (ia !== ib) { const t = (x - a[0]) / (b[0] - a[0]); out.push([x, a[1] + (b[1] - a[1]) * t]); } } return out; }; return clip(clip(poly, x0, true), x1, false); }
function pen(cv, ppm, finish) {
  const P = {
    cv, ppm,
    fin(x,y,w,h,code) {
      const value = typeof code === 'string' ? FIN[code] : code;
      if (value === undefined) throw Error('Unknown finish '+code);
      const l=Math.max(0,Math.round(x*ppm)), r=Math.min(cv.w,Math.round((x+w)*ppm));
      if (r<=l) return;
      for(let j=Math.max(0,Math.round(y*ppm));j<Math.min(cv.h,Math.round((y+h)*ppm));j++)
        finish.fill(value,j*cv.w+l,j*cv.w+r);
    },
    rect(x, y, w, h, col, a = 1) { cv.rect(x * ppm, y * ppm, (x + w) * ppm, (y + h) * ppm, hex(col), a); },
    line(x0, y0, x1, y1, wd, col, a = 1) { cv.line(x0 * ppm, y0 * ppm, x1 * ppm, y1 * ppm, wd * ppm, hex(col), a); },
    dash(x0, y0, x1, y1, wd, col, on = 1.2, off = 0.8) { const l = Math.hypot(x1 - x0, y1 - y0), ux = (x1 - x0) / l, uy = (y1 - y0) / l; for (let s = 0; s < l; s += on + off) { const e = Math.min(l, s + on); P.line(x0 + ux * s, y0 + uy * s, x0 + ux * e, y0 + uy * e, wd, col); } },
    poly(pts, col, a = 1) { cv.fill([pts.map(p => [p[0] * ppm, p[1] * ppm])], hex(col), a); },
    frame(x, y, w, h, lw, col, a = 1) { P.rect(x, y, w, lw, col, a); P.rect(x, y + h - lw, w, lw, col, a); P.rect(x, y, lw, h, col, a); P.rect(x + w - lw, y, lw, h, col, a); },
    ring(cx, cy, r, wd, col, a = 1) { const o = [], i = []; for (let k = 0; k < 48; k++) { const t = k / 48 * 2 * Math.PI; o.push([(cx + r * Math.cos(t)) * ppm, (cy + r * Math.sin(t)) * ppm]); i.push([(cx + (r - wd) * Math.cos(-t)) * ppm, (cy + (r - wd) * Math.sin(-t)) * ppm]); } cv.fill([o, i], hex(col), a); },
    disc(cx, cy, r, col, a = 1) { const o = []; for (let k = 0; k < 32; k++) { const t = k / 32 * 2 * Math.PI; o.push([cx + r * Math.cos(t), cy + r * Math.sin(t)]); } P.poly(o, col, a); },
    text(str, x, y, hM, col, align = 'c', a = 1) { if (!P.flip) { F.st.draw(cv, str, x * ppm, y * ppm, hM / 0.72 * ppm, hex(col), align, a); return; } const Lo = F.st.layout(str, hM / 0.72 * ppm), ox = x * ppm - (align === 'c' ? Lo.width / 2 : align === 'r' ? Lo.width : 0); cv.fill(Lo.contours.map(ct => ct.map(q => [ox + Lo.width - q[0], q[1] + y * ppm])), hex(col), a); },
    brackets(cx, cy, w, h, lw, col) { for (const s of [-1, 1]) { const x = cx + s * w / 2; P.line(x, cy - h / 2, x + s * h * 0.3, cy, lw, col); P.line(x + s * h * 0.3, cy, x, cy + h / 2, lw, col); } },
    hazard(x, y, w, h, c1 = K.haz, c2 = K.black) { P.fin(x,y,w,h,FIN.paint); P.rect(x, y, w, h, c1); const s = h * 1.1; for (let k = -2; k * s * 2 < w + h; k++) { const x0 = x + k * s * 2; let q = [[x0, y + h], [x0 + s, y + h], [x0 + s + h, y], [x0 + h, y]]; q = clipX(q, x, x + w); if (q.length > 2) P.poly(q, c2); } },
    plating(seed, rh = 1.5) {
      let r = Math.abs(seed * 7919 + 13);
      const rnd = () => (r = (r * 16807) % 2147483647) / 2147483647;
      const width = cv.w / ppm, height = cv.h / ppm, seam = Math.max(.026,1/ppm);
      for(let row=0; row*rh<height; row++) {
        const y=row*rh;
        if(row) {
          P.rect(0,y,width,seam,'#101921',.16);
          P.rect(0,y+seam,width,seam,'#EEF6FA',.085);
        }
        for(let x=-.35-(row%2)*2-rnd(); x<width;) {
          const w=3.2+2.4*rnd(), tone=rnd()-.5;
          P.rect(x,y,w,rh,tone>0?'#DFEBF4':'#14222F',.093*Math.abs(tone));
          P.rect(x,y,seam,rh,'#101921',.14);
          P.rect(x+seam,y,seam,rh,'#E7F3FF',.08);
          // Layer narrow runoff over a faint wider wash. Vary both the
          // length and opacity so streaks die out across successive seams.
          for(let i=0;i<3;i++) {
            const start=x+w*rnd(), length=rh*(.25+1.4*rnd());
            const tint=rnd()<.61?'#25333F':'#ECF6FA', gauge=.04+.12*rnd();
            for(let k=0;k<7;k++) {
              const a=(7-k)/7, v=y+seam*2+k*length/7;
              P.rect(start-gauge,v,gauge*3,length/7,tint,.018*a);
              P.rect(start,v,gauge*a,length/7,tint,.037*a);
            }
          }
          x+=w;
        }
      }
    },
  };
  return P;
}

// ───────── 几何 ─────────
class Geo {
  constructor(cache) { this.t = []; this.seed = 1; this.cache = cache || new Map(); this._part = 'misc'; this._mask = null; this._force = false; this._depth = 0; this._key = null; this._kn = 0; this._uid = 0; }
  m(col, fin = 'paint') { return { color: hex(col), fin: FIN[fin], finName: fin, hex: col.toUpperCase() }; }
  tri(a, b, c, m, uv) { this.t.push({ p: [a, b, c], uv: uv || null, mat: m, part: this._part, mask: this._mask, force: this._force }); }
  quad(a, b, c, d, m, uv) { this.tri(a, b, c, m, uv && [uv[0], uv[1], uv[2]]); this.tri(a, c, d, m, uv && [uv[0], uv[2], uv[3]]); }
  fan(p, m) { const q = p.filter((v, i) => dist(v, p[(i + 1) % p.length]) > 1e-6); for (let i = 1; i < q.length - 1; i++) this.tri(q[0], q[i], q[i + 1], m); }
  // 状态：部件名、LOD 掩码（嵌套取交集）、强制保留、贴图去重键
  part(name, fn) { const p = this._part; this._part = name; fn(); this._part = p; }
  L(mask, fn) { const m = this._mask; this._mask = m === null ? mask : [...mask].filter(c => m.includes(c)).join(''); fn(); this._mask = m; }
  keep(fn) { const f = this._force; this._force = true; fn(); this._force = f; }
  keyed(prefix, fn) { const k = this._key, n = this._kn; this._key = prefix; this._kn = 0; fn(); this._key = k; this._kn = n; }
  // 一个“零件”：结束时给其中的三角记下零件的包围盒对角线，自动减面用
  unit(fn) { const n0 = this.t.length; this._depth++; fn(); this._depth--; if (this._depth === 0) { const lo = [1e9, 1e9, 1e9], hi = [-1e9, -1e9, -1e9]; for (let i = n0; i < this.t.length; i++) for (const p of this.t[i].p) for (let k = 0; k < 3; k++) { lo[k] = Math.min(lo[k], p[k]); hi[k] = Math.max(hi[k], p[k]); } const s = dist(lo, hi), id = ++this._uid; for (let i = n0; i < this.t.length; i++) if (this.t[i].size === undefined) { this.t[i].size = s; this.t[i].u = id; } } }
  // 让 fn 里新建、尚未定向的三角都背向 ref（缺省取它们的形心）
  orient(ref, fn) { const n0 = this.t.length; fn(); if (!ref) { ref = [0, 0, 0]; let n = 0; for (let i = n0; i < this.t.length; i++) for (const p of this.t[i].p) { ref[0] += p[0]; ref[1] += p[1]; ref[2] += p[2]; n++; } ref = ref.map(v => v / Math.max(1, n)); } for (let i = n0; i < this.t.length; i++) { const t = this.t[i]; if (t.o) continue; const [a, b, c] = t.p, nn = cross(sub(b, a), sub(c, a)), ct = [(a[0] + b[0] + c[0]) / 3, (a[1] + b[1] + c[1]) / 3, (a[2] + b[2] + c[2]) / 3]; if (dot(nn, sub(ct, ref)) < 0) { t.p = [a, c, b]; if (t.uv) t.uv = [t.uv[0], t.uv[2], t.uv[1]]; } t.o = true; } }
  tex(wM, hM, base, draw, o = {}) { const key = o.key || (this._key ? this._key + '#' + this._kn++ : null); if (key && this.cache.has(key)) return this.cache.get(key); const ppm = o.ppm || 40, W = Math.max(8, Math.round(wM * ppm)), H = Math.max(8, Math.round(hM * ppm)), cv = new Canvas(W, H, hex(base)), fin = new Uint8Array(W * H).fill(FIN[o.fin || 'paint']); if (draw) draw(pen(cv, ppm, fin), wM, hM); const T = { w: W, h: H, cv, fin }; if (key) this.cache.set(key, T); return T; }
  // 贴图四边形：a=左上 b=右上 c=右下 d=左下（从看得见的一面看）。strips>1 时沿宽度分条，梯形面不出折痕
  tquad(a, b, c, d, wM, hM, base, draw, o = {}) { const m = { tex: this.tex(wM, hM, base, draw, o) }, N = o.strips || 1, e = 0.002, n0 = this.t.length; this.unit(() => { for (let k = 0; k < N; k++) { const s0 = k / N, s1 = (k + 1) / N, u0 = e + (1 - 2 * e) * s0, u1 = e + (1 - 2 * e) * s1; this.quad(lerp(a, b, s0), lerp(d, c, s0), lerp(d, c, s1), lerp(a, b, s1), m, [[u0, e], [u0, 1 - e], [u1, 1 - e], [u1, e]]); } }); if (!o.loose) for (let i = n0; i < this.t.length; i++) this.t[i].o = true; }
  // 长方体；skip 里列出不生成的面：t b +z -z -x +x
  box(x0, x1, y0, y1, z0, z1, col, fin = 'paint', top, skip = '') { const m = this.m(col, fin), mt = top ? this.m(top, fin) : m, p = (x, y, z) => [x, y, z], s = skip.split(' '); this.unit(() => this.orient([(x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2], () => { if (!s.includes('t')) this.quad(p(x0, y1, z0), p(x1, y1, z0), p(x1, y1, z1), p(x0, y1, z1), mt); if (!s.includes('b')) this.quad(p(x0, y0, z0), p(x1, y0, z0), p(x1, y0, z1), p(x0, y0, z1), m); if (!s.includes('+z')) this.quad(p(x0, y0, z1), p(x1, y0, z1), p(x1, y1, z1), p(x0, y1, z1), m); if (!s.includes('-z')) this.quad(p(x0, y0, z0), p(x1, y0, z0), p(x1, y1, z0), p(x0, y1, z0), m); if (!s.includes('-x')) this.quad(p(x0, y0, z0), p(x0, y0, z1), p(x0, y1, z1), p(x0, y1, z0), m); if (!s.includes('+x')) this.quad(p(x1, y0, z0), p(x1, y0, z1), p(x1, y1, z1), p(x1, y1, z0), m); })); }
  // 棱柱 / 棱台；caps：'end' 只封 p1 一端（p0 一端坐在别的面上），'both'，'none'
  cyl(p0, p1, r, n, col, fin = 'paint', r1 = r, capCol, caps = 'end') { const d = norm(sub(p1, p0)), a = norm(Math.abs(d[1]) > 0.9 ? cross(d, [1, 0, 0]) : cross(d, [0, 1, 0])), b = cross(d, a), m = this.m(col, fin), mc = capCol ? this.m(capCol, fin) : m, R0 = [], R1 = []; for (let k = 0; k < n; k++) { const t = (k + 0.5) / n * 2 * Math.PI, c = Math.cos(t), s = Math.sin(t), o = [a[0] * c + b[0] * s, a[1] * c + b[1] * s, a[2] * c + b[2] * s]; R0.push([p0[0] + o[0] * r, p0[1] + o[1] * r, p0[2] + o[2] * r]); R1.push([p1[0] + o[0] * r1, p1[1] + o[1] * r1, p1[2] + o[2] * r1]); } this.unit(() => this.orient(lerp(p0, p1, 0.5), () => { for (let k = 0; k < n; k++) { const j = (k + 1) % n; this.quad(R0[k], R0[j], R1[j], R1[k], m); } if (caps === 'both') this.fan(R0, mc); if (caps !== 'none') this.fan(R1, mc); })); }
  // 纺锤体（声呐罩）：st = [x, 半径, 轴线高度, 竖向压扁]；cols[i] 是第 i 段的 [颜色, 质感]
  spindle(st, cols, n = 10) { const ring = s => { const R = []; for (let k = 0; k < n; k++) { const t = (k + 0.5) / n * 2 * Math.PI; R.push([s[0], s[2] + s[1] * (s[3] || 1) * Math.cos(t), s[1] * Math.sin(t)]); } return R; }, R = st.map(ring); this.unit(() => { for (let i = 0; i < st.length - 1; i++) this.orient([(st[i][0] + st[i + 1][0]) / 2, (st[i][2] + st[i + 1][2]) / 2, 0], () => { const m = this.m(cols[i][0], cols[i][1]); for (let k = 0; k < n; k++) { const j = (k + 1) % n; this.quad(R[i][k], R[i][j], R[i + 1][j], R[i + 1][k], m); } }); this.orient([st[1][0], st[1][2], 0], () => this.fan(R[0], this.m(cols[0][0], cols[0][1]))); this.orient([st[st.length - 2][0], st[st.length - 2][2], 0], () => this.fan(R[R.length - 1], this.m(cols[cols.length - 1][0], cols[cols.length - 1][1]))); }); }
  // 舱室块：八角平面的斜壁台体。f/a = 前后壁内收，w0/w1 = 底/顶半宽，ch = [纵向, 横向] 切角
  // draw[i]：第 i 个侧面的贴图（0 前 2 左舷 4 后 6 右舷）；roofDraw：舱顶贴图（x 沿舰长、y 横向）
  house(o) {
    const { x0, x1, y0, y1, w0, w1 = w0, f = 0, a = 0, z = 0, col, fin = 'paint' } = o, ch = o.ch || [0, 0], ch1 = o.ch1 || [ch[0] * w1 / w0, ch[1] * w1 / w0];
    const ring = (xa, xb, w, c, y) => [[xa, y, z - w + c[1]], [xa, y, z + w - c[1]], [xa + c[0], y, z + w], [xb - c[0], y, z + w], [xb, y, z + w - c[1]], [xb, y, z - w + c[1]], [xb - c[0], y, z - w], [xa + c[0], y, z - w]];
    const B = o.B || ring(x0, x1, w0, ch, y0), T = o.T || ring(x0 + f, x1 - a, w1, ch1, y1), m = this.m(col, fin), sd = this.seed++, ctr = [(x0 + x1 + f - a) / 2, (y0 + y1) / 2, z];
    this.unit(() => this.orient(ctr, () => {
      for (let i = 0; i < 8; i++) {
        const j = (i + 1) % 8, wM = dist(B[i], B[j]); if (wM < 1e-6) continue; if (o.omit && o.omit.includes(i)) continue;
        const wT = dist(T[i], T[j]), hM = dist(lerp(T[i], T[j], 0.5), lerp(B[i], B[j], 0.5)), dr = o.draw && o.draw[i];
        if (o.tex !== false && !(o.flat && o.flat.includes(i)) && (dr || (i % 2 === 0 && wM > 1.5))) {
          const fn = (p, w, h) => { if (!o.plain) p.plating(sd * 8 + i, o.rh || 1.6); if (dr) dr(p, w, h, {B,T,i,strips:Math.min(wT,wM) / Math.max(wT,wM)<.9 ? 4 : 1}); }, opt = { ppm: o.ppm || 30, fin, loose: true, key: this._key ? undefined : 'h' + sd + ':' + i + ':' + col };
          const T2 = this.tex(wM, hM, col, fn, opt), go = n => this.tquad(T[i], T[j], B[j], B[i], wM, hM, col, null, { ...opt, key: undefined, strips: n, _tex: T2 });
          // 上下边差得多的梯形面：LOD0 分 4 条，远档一整块
          if (Math.min(wT, wM) / Math.max(wT, wM) < 0.9) { this.L('0', () => this._tq(T[i], T[j], B[j], B[i], T2, 4)); this.L('12', () => this._tq(T[i], T[j], B[j], B[i], T2, 1)); } else this._tq(T[i], T[j], B[j], B[i], T2, 1);
        } else if (wT < 1e-6) this.tri(B[i], B[j], T[i], m); else this.quad(T[i], T[j], B[j], B[i], m);
      }
      if (o.roofDraw) { const zs = T.map(q => q[2]), xs = T.map(q => q[0]), xa = Math.min(...xs), xb = Math.max(...xs), za = Math.min(...zs), zb = Math.max(...zs), T3 = this.tex(xb - xa, zb - za, o.top || col, o.roofDraw, { ppm: o.roofPpm || 44 }), mt = { tex: T3 }, uv = q => [Math.min(0.998, Math.max(0.002, (q[0] - xa) / (xb - xa))), Math.min(0.998, Math.max(0.002, (q[2] - za) / (zb - za)))], q = T.filter((v, i) => dist(v, T[(i + 1) % 8]) > 1e-6); for (let i = 1; i < q.length - 1; i++) this.tri(q[0], q[i], q[i + 1], mt, [uv(q[0]), uv(q[i]), uv(q[i + 1])]); }
      else if (o.top !== false) {
        // A zero longitudinal chamfer leaves three collinear corners on
        // the Fathom hangar roof. Fan from a true corner on that rectangle.
        const roof = ch[0] === 0 && ch[1] > 0 && !o.T ? [T[2],T[3],T[6],T[7]] : T;
        this.fan(roof, this.m(o.top || col, fin));
      }
      if (o.bottom) this.fan(B, m);
    }));
    return { B, T, o, ctr };
  }
  _tq(a, b, c, d, T, N) { const m = { tex: T }, e = 0.002; for (let k = 0; k < N; k++) { const s0 = k / N, s1 = (k + 1) / N, u0 = e + (1 - 2 * e) * s0, u1 = e + (1 - 2 * e) * s1; this.quad(lerp(a, b, s0), lerp(a, b, s1), lerp(d, c, s1), lerp(d, c, s0), m, [[u0, e], [u1, e], [u1, 1 - e], [u0, 1 - e]]); } }
  // 沿舱室块外壁凸起的一圈带（舷窗带、识别带、阵面带），上下各带一道回到壁面的小沿
  belt(h, t0, t1, col, fin = 'paint', faces = [0, 1, 2, 3, 4, 5, 6, 7], proud = 0.05, lips = 'lu') { const m = this.m(col, fin), wall = t => h.B.map((b, i) => lerp(b, h.T[i], t)), out = R => { const c = [0, 0, 0]; R.forEach(p => { c[0] += p[0] / 8; c[2] += p[2] / 8; }); return R.map(p => { const d = norm([p[0] - c[0], 0, p[2] - c[2]]); return [p[0] + d[0] * proud * 1.4, p[1], p[2] + d[2] * proud * 1.4]; }); }, W0 = wall(t0), W1 = wall(t1), A = out(W0), Bq = out(W1); this.unit(() => this.orient(h.ctr, () => { for (const i of faces) { const j = (i + 1) % 8; if (dist(A[i], A[j]) < 1e-6) continue; this.quad(Bq[i], Bq[j], A[j], A[i], m); if (lips.includes('l')) this.quad(A[i], A[j], W0[j], W0[i], m); if (t1 < 0.999 && lips.includes('u')) this.quad(W1[i], W1[j], Bq[j], Bq[i], m); } })); for (let i = this.t.length - 1; i >= 0 && this.t[i].mat === m; i--) { const [a, b, c] = this.t[i].p, n = cross(sub(b, a), sub(c, a)); if (Math.abs(n[1]) > 0.9 * Math.hypot(n[0], n[1], n[2])) { const up = dist(a, W0[0]) < 1e9 && Math.abs(a[1] - W0[0][1]) < 1e-6 && Math.abs(b[1] - W0[0][1]) < 1e-6 ? -1 : 1; if (n[1] * up < 0) { this.t[i].p = [a, c, b]; } } } }
  xf(fn, map) { const n0 = this.t.length; fn(); for (let i = n0; i < this.t.length; i++) this.t[i].p = this.t[i].p.map(map); }
  // 安装：先绕本地 x 轴内倾 tilt°，再绕 y 轴转 yaw°（本地 +z → 舰体 +x 为 90°），再平移
  at(pos, yaw, fn, tilt = 0) { const c = Math.cos(yaw * D2R), s = Math.sin(yaw * D2R), ct = Math.cos(tilt * D2R), stl = Math.sin(tilt * D2R); this.xf(fn, q => { const y = q[1] * ct + q[2] * stl, z = q[2] * ct - q[1] * stl, x = q[0]; return [x * c + z * s + pos[0], y + pos[1], -x * s + z * c + pos[2]]; }); }
  pitch(pivot, deg, fn) { const c = Math.cos(deg * D2R), s = Math.sin(deg * D2R); this.xf(fn, q => { const r = sub(q, pivot); return [r[0] * c + r[1] * s + pivot[0], -r[0] * s + r[1] * c + pivot[1], r[2] + pivot[2]]; }); }
  rotX(deg, fn) { const c = Math.cos(deg * D2R), s = Math.sin(deg * D2R); this.xf(fn, q => [q[0], q[1] * c - q[2] * s, q[1] * s + q[2] * c]); }
}

// ───────── 舰体：折角线贯通的拼板艇体 ─────────
function hull(G, ST, P, cfg) {
  const L = cfg.L, Bh = cfg.Bh, rings = ST.map(s => s.pts || [[s.x, s.k, 0], [s.x, s.b[1], s.b[0]], [s.x, 0, s.w], [s.x, 0.7, s.bt], [s.x, s.n[1], s.n[0]], [s.x, s.d[1], s.d[0]]].map((p, i) => [p[0] + (s.xo ? s.xo[i] : 0), p[1], p[2]]));
  if (cfg.native) cfg.native(rings);
  const ppm = 27, mkTex = (hm, draw, seed, flip) => G.tex(L, hm, P.hull, (p, w, h) => { p.flip = flip; p.plating(seed, hm / 2.01); if (draw) draw(p, hm); }, { ppm, key: `hull:${P.name}:${seed}:${flip}` });
  const flat = [G.m(P.anti), G.m(P.anti), G.m(P.boot), G.m(P.hull), G.m(P.hull)], cu = x => Math.min(0.9995, Math.max(0.0005, x / L));
  const ref = c => [0.7 * c[0] + 0.15 * L, 1.5, 0], n0 = G.t.length;
  for (const sg of [1, -1]) { const mats = [flat[0], flat[1], flat[2], { tex: mkTex(cfg.h3, cfg.strake3, 31, sg < 0) }, { tex: mkTex(cfg.h4, cfg.strake4, 47, sg < 0) }], S = p => [p[0], p[1], p[2] * sg]; for (let i = 0; i < rings.length - 1; i++) for (let k = 0; k < 5; k++) { const a = S(rings[i][k]), b = S(rings[i + 1][k]), c = S(rings[i + 1][k + 1]), d = S(rings[i][k + 1]), uv = k >= 3 ? [[cu(d[0]), 0.003], [cu(c[0]), 0.003], [cu(b[0]), 0.997], [cu(a[0]), 0.997]] : null; if (dist(a, d) < 1e-6) G.tri(c, b, a, mats[k], uv && [uv[1], uv[2], uv[3]]); else G.quad(d, c, b, a, mats[k], uv); } }
  for (const R of [rings[0], rings[rings.length - 1]]) for (let k = 0; k < 5; k++) { const a = R[k], b = R[k + 1]; if (a[2] < 1e-6 && b[2] < 1e-6) continue; if (a[2] < 1e-6) G.tri([a[0], a[1], 0], [b[0], b[1], b[2]], [b[0], b[1], -b[2]], flat[k]); else G.quad([a[0], a[1], a[2]], [b[0], b[1], b[2]], [b[0], b[1], -b[2]], [a[0], a[1], -a[2]], flat[k]); }
  // 甲板：平面投影贴图，x 沿舰长、y = 横向
  const dk = rings.map(r => r[5]);
  const at = (x, k) => { if (x <= dk[0][0]) return dk[0][k]; for (let i = 0; i < dk.length - 1; i++) if (x >= dk[i][0] && x <= dk[i + 1][0]) { const t = (x - dk[i][0]) / Math.max(1e-6, dk[i + 1][0] - dk[i][0]); return dk[i][k] + (dk[i + 1][k] - dk[i][k]) * t; } return dk[dk.length - 1][k]; }, dz = x => at(x, 2), dy = x => at(x, 1);
  const TD = G.tex(L, 2 * Bh, P.deck, pd => { const Z = z => z + Bh; cfg.deck(pd, Z, dz); for (let x = dk[0][0]; x < dk[dk.length - 1][0]; x += 0.2) { const w = dz(x); for (const s of [-1, 1]) pd.rect(x, Z(s * w) - (s > 0 ? 0.5 : 0), 0.22, 0.5, P.edge); }
    // Restore painted landing lines, numerals, deck edges and chevrons over the rubber layer.
    const {cv,ppm}=pd;
    for(let j=0;j<cv.h;j++) for(let i=0;i<cv.w;i++){
      const o=(j*cv.w+i)*4;
      if(Math.max(cv.d[o],cv.d[o+1],cv.d[o+2])>109) pd.fin(i/ppm,j/ppm,1/ppm,1/ppm,FIN.paint);
    }
  }, { ppm: 27, key: 'deck:' + P.name });
  const md = { tex: TD }, uv = p => [cu(p[0]), Math.min(0.998, Math.max(0.002, (p[2] + Bh) / (2 * Bh)))];
  for (let i = 0; i < dk.length - 1; i++) { const a = dk[i], b = dk[i + 1], am = [a[0], a[1], -a[2]], bm = [b[0], b[1], -b[2]]; if (a[2] < 1e-6) G.tri(bm, b, a, md, [uv(bm), uv(b), uv(a)]); else G.quad(am, bm, b, a, md, [uv(am), uv(bm), uv(b), uv(a)]); }
  // 艏柱处落在中线面上的三角两舷重合，去掉
  for (let i = G.t.length - 1; i >= n0; i--) if (G.t[i].p.every(q => Math.abs(q[2]) < 1e-6)) G.t.splice(i, 1);
  for (let i = n0; i < G.t.length; i++) { const t = G.t[i], [a, b, c] = t.p, nn = cross(sub(b, a), sub(c, a)), ct = [(a[0] + b[0] + c[0]) / 3, (a[1] + b[1] + c[1]) / 3, (a[2] + b[2] + c[2]) / 3]; if (dot(nn, sub(ct, ref(ct))) < 0) { t.p = [a, c, b]; if (t.uv) t.uv = [t.uv[0], t.uv[2], t.uv[1]]; } t.o = true; t.size = 1e3; }
  return { rings, dy, dz };
}

// ═════════ 六类固定安装件（本地坐标：x 沿舰长，y 向上，z 朝外）═════════
// Use one square grid for the close geometry, distant roof and standalone fittings.
// Each cell owns half the seam on each side.
function squareBank(G,P,long) {
  const pitch=long?1.55:1.375, nx=long?8:4, nz=16/nx;
  const base=long?1.2:.42, top=base+(long ? .14 : .12);
  const cells=[];
  for(let i=0;i<nx;i++) for(let j=0;j<nz;j++) {
    const x=(i-(nx-1)*.5)*pitch, z=long?(j?1.45:-1.45):(j-1.5)*pitch;
    cells.push([x,z]);
  }
  const h=pitch/2-.0275, size=2*h;
  const coaming=roofDraw=>G.house({x0:long?-6.75:-3.05,x1:long?6.75:3.05,
    y0:-.4,y1:base,w0:long?3.35:3.25,w1:long?2.94:3.05,
    f:long ? .32 : .12,a:long ? .32 : .12,ch:long?[.32,.32]:[.2,.2],
    col:P.fit,top:P.fitDark,tex:false,roofDraw});
  function lid(p,x,z,sign) {
    p.rect(x,z,size,size,P.fitTop);
    p.frame(x+.04,z+.04,size-.08,size-.08,.035,P.hull,.92);
    p.frame(x+.09,z+.09,size-.18,size-.18,.032,P.fitDark);
    const edge=z+(sign>0 ? .16 : size-.26);
    p.hazard(x+h-.22,edge,.44,.10);
    for(const dx of [.17,size-.17]) p.disc(x+dx,z+h,.042,P.fitDark);
  }
  G.L('0',()=>{
    coaming(null);
    if(long) {
      G.box(-6.15,6.15,base,1.58,-.37,.37,P.fitDark,'paint',null,'b');
      for(let i=-4;i<=4;i++) {
        const x=i*pitch;
        G.box(x-.068,x+.068,base,1.66,-.48,.48,P.fit,'paint',P.fitTop,'b');
      }
      for(const sign of [-1,1]) G.box(-6,6,base,1.24,sign*2.55-.08,sign*2.55+.08,P.fitTop,'paint',null,'b');
    }
    for(const [x,z] of cells) {
      // Full-pitch base with a 27.5 mm chamfer inside each cell. Adjacent
      // cells meet only at the lower edge and have no coincident side faces.
      const row=(r,y)=>[[-1,-1],[1,-1],[1,1],[-1,1]].map(([i,j])=>[x+i*r,y,z+j*r]);
      const lower=row(pitch/2,base), upper=row(h,top);
      G.unit(()=>G.orient([x,(base+top)/2,z],()=>{
        for(let i=0;i<4;i++) {
          const j=(i+1)%4;
          G.quad(lower[i],lower[j],upper[j],upper[i],G.m(P.fit));
        }
      }));
      G.tquad([x-h,top,z-h],[x+h,top,z-h],[x+h,top,z+h],[x-h,top,z+h],
        size,size,P.fitTop,p=>lid(p,0,0,Math.sign(z)),{ppm:80,key:P.name+':lid:'+Math.sign(z)});
    }
  });
  G.L('12',()=>coaming((p,w,d)=>{
    for(const [x,z] of cells) lid(p,w/2+x-h,d/2+z-h,Math.sign(z));
    if(long) {
      p.rect(w/2-6.15,d/2-.37,12.3,.74,P.fitTop);
      for(let i=-4;i<=4;i++) p.rect(w/2+i*pitch-.068,d/2-.48,.136,.96,P.fit);
    }
  }));
}

const FIT = {
  // 324 舰载安装槽：四联装管口藏在舱壁外的浅围框和上翻盖后面。墙面在 z=0
  slot324(G, P) {
    const d = 0.34, fr = P.fit;
    G.box(-2.15, 2.15, 1.22, 1.55, 0, d, fr, 'paint', null, '-z'); G.box(-2.15, 2.15, 0, 0.3, 0, d, fr, 'paint', null, '-z'); G.box(-2.15, -1.8, 0.3, 1.22, 0, d, fr, 'paint', null, '-z t b'); G.box(1.8, 2.15, 0.3, 1.22, 0, d, fr, 'paint', null, '-z t b');
    G.unit(() => G.orient([0, 0.75, -1], () => { G.quad([-2.15, 1.55, d], [2.15, 1.55, d], [2.0, 1.75, 0], [-2.0, 1.75, 0], G.m(fr)); G.quad([-2.15, 0, d], [2.15, 0, d], [2.0, -0.18, 0], [-2.0, -0.18, 0], G.m(P.fitDark)); }));
    for (const x of [-1.5, 0, 1.5]) G.box(x - 0.16, x + 0.16, 1.2, 1.36, d, d + 0.07, P.fitDark, 'paint', null, '-z');
    G.tquad([-1.8, 1.22, d - 0.04], [1.8, 1.22, d - 0.04], [1.8, 0.3, d - 0.04], [-1.8, 0.3, d - 0.04], 3.6, 0.92, P.upper, (p, w, h) => { p.frame(0.04, 0.04, w - 0.08, h - 0.08, 0.035, '#000000', 0.45); p.rect(w / 2 - 0.02, 0.04, 0.04, h - 0.08, '#000000', 0.3); p.text('324', w * 0.25, h * 0.66, 0.3, P.mark); p.rect(w * 0.56, h * 0.36, 0.5, 0.09, K.LT); p.rect(w * 0.56, h * 0.52, 0.5, 0.09, K.DY); p.rect(w * 0.80, h * 0.34, 0.42, 0.28, P.id); p.hazard(0.1, h - 0.16, w - 0.2, 0.1); }, { ppm: 70 });
  },
  // RDT-22 垂发盖组（Fathom）：4×4 方格小盖，平贴甲板，中缝一条排气格栅
  vlsRDT(G,P) { squareBank(G,P,false); },
  vlsT(G,P) { squareBank(G,P,true); },
  vdsDoor(G, P) {
    const d = 0.26;
    G.box(-3.0, 3.0, 3.5, 3.95, 0, d, P.fit, 'paint', null, '-z'); G.box(-3.0, 3.0, -0.3, 0, 0, d + 0.1, P.fitDark, 'paint', null, '-z'); G.box(-3.0, -2.55, 0, 3.5, 0, d, P.fit, 'paint', null, '-z t b'); G.box(2.55, 3.0, 0, 3.5, 0, d, P.fit, 'paint', null, '-z t b');
    G.cyl([-2.9, -0.42, d + 0.2], [2.9, -0.42, d + 0.2], 0.2, 8, K.steel, 'steel', 0.2, null, 'none'); for (const x of [-2.95, 2.95]) G.box(x - 0.12, x + 0.12, -0.7, -0.2, 0, d + 0.45, P.fitDark, 'paint', null, '-z');
    for (const sg of [-1, 1]) for (const y of [0.6, 1.75, 2.9]) G.box(sg * 2.55 - 0.1, sg * 2.55 + 0.1, y - 0.18, y + 0.18, d, d + 0.1, P.fitDark, 'paint', null, '-z');
    const leaf = sg => (p, w, h) => { p.plating(sg + 5, 1.2); p.frame(0.04, 0.04, w - 0.08, h - 0.08, 0.04, '#000000', 0.45); p.hazard(0.12, h - 0.42, w - 0.24, 0.28); if (sg < 0) p.text('VDS', w * 0.5, 1.1, 0.42, P.mark); else p.rect(w * 0.5 - 0.4, 0.72, 0.8, 0.5, P.id); p.rect(sg < 0 ? w - 0.3 : 0.12, h * 0.45, 0.18, 0.5, '#000000', 0.5); };
    for (const sg of [-1, 1]) { const xa = sg < 0 ? -2.55 : 0, xb = xa + 2.55; G.tquad([xa, 3.5, d * 0.7], [xb, 3.5, d * 0.7], [xb, 0, d * 0.7], [xa, 0, d * 0.7], 2.55, 3.5, P.upper, leaf(sg), { ppm: 50 }); }
  },
  arrayPort(G, P) {
    G.box(-0.95, 0.95, -0.95, 0.95, 0, 0.12, P.fit, 'paint', null, '-z');
    G.cyl([0, 0, 0.12], [0, 0, 0.5], 0.62, 10, K.steel, 'steel', 0.5, '#0E1011');
    for (const [x, y] of [[-0.78, -0.78], [0.78, -0.78], [-0.78, 0.78], [0.78, 0.78]]) G.cyl([x, y, 0.12], [x, y, 0.17], 0.07, 6, P.fitDark);
    G.box(-0.7, 0.7, 1.05, 1.32, 0, 0.1, P.fitDark, 'paint', null, '-z');
  },
  td1Port(G, P) {
    G.box(-0.85, 0.85, -0.75, 0.85, 0, 0.16, P.fit, 'paint', null, '-z');
    G.box(-0.65, 0.65, -0.55, 0.68, 0.16, 0.2, P.upper, 'paint', null, '-z +z');
    G.tquad([-0.65, 0.68, 0.2], [0.65, 0.68, 0.2], [0.65, -0.55, 0.2], [-0.65, -0.55, 0.2], 1.3, 1.23, P.upper, (p, w, h) => { p.frame(0.03, 0.03, w - 0.06, h - 0.06, 0.035, '#000000', 0.45); p.text('TD-1', w / 2, 0.52, 0.2, P.mark); p.rect(0.2, 0.68, w - 0.4, 0.09, K.DY); p.hazard(0.1, h - 0.22, w - 0.2, 0.12); }, { ppm: 70 });
    for (const x of [-0.4, 0.4]) G.box(x - 0.1, x + 0.1, 0.66, 0.82, 0.2, 0.27, P.fitDark, 'paint', null, '-z');
    G.L('0', () => { G.cyl([-0.7, -0.95, 0.3], [0.7, -0.95, 0.3], 0.13, 8, K.steel, 'steel', 0.13, null, 'none'); for (const x of [-0.75, 0.75]) G.box(x - 0.06, x + 0.06, -1.1, -0.7, 0, 0.42, P.fitDark, 'paint', null, '-z'); });
  },
  // 器材箱（甲板 y=0，正面朝 +z）：md6 = 长箱斜盖；nm2 = 短箱，顶上四个圆抛口盖
  locker(G, P, kind) {
    const hl = kind === 'md6' ? 1.6 : 0.95, name = kind === 'md6' ? 'MD-6' : 'NM-2';
    for (const x of [-hl + 0.3, hl - 0.3]) G.box(x - 0.12, x + 0.12, 0, 0.14, -0.6, 0.6, P.fitDark, 'paint', null, 'b t');
    G.box(-hl, hl, 0.14, 0.95, -0.55, 0.55, P.fit, 'paint', null, '+z t');
    G.tquad([-hl, 0.95, 0.55], [hl, 0.95, 0.55], [hl, 0.14, 0.55], [-hl, 0.14, 0.55], 2 * hl, 0.81, P.fit, (p, w, h) => { p.frame(0.03, 0.03, w - 0.06, h - 0.06, 0.03, '#000000', 0.4); p.text(name, w * 0.42, 0.5, 0.24, P.mark); p.rect(0.14, 0.6, w - 0.28, 0.07, K.DY); p.rect(w - 0.42, 0.14, 0.28, 0.2, P.id); }, { ppm: 80 });
    for (const x of kind === 'md6' ? [-1.25, 1.02] : [-0.8, 0.46]) G.box(x - 0.05, x + 0.05, 0.14, 0.92, 0.55, 0.62, P.fitDark, 'paint', null, '-z');
    if (kind === 'md6') {
      const m = G.m(P.upper), X = hl + 0.04, a = [-X, 0.95, -0.6], b = [X, 0.95, -0.6], c = [X, 0.95, 0.62], dd = [-X, 0.95, 0.62], e = [-X, 1.3, -0.6], f = [X, 1.3, -0.6], g = [X, 1.06, 0.62], h2 = [-X, 1.06, 0.62];
      G.unit(() => G.orient([0, 1.05, 0], () => { G.quad(e, f, g, h2, m); G.quad(a, b, f, e, m); G.quad(dd, c, g, h2, m); G.quad(a, dd, h2, e, m); G.quad(b, c, g, f, m); G.quad(a, b, c, dd, m); }));
      for (const x of [-0.9, 0.9]) G.box(x - 0.18, x + 0.18, 1.0, 1.08, 0.62, 0.68, K.steel, 'steel', null, '-z');
    } else { G.box(-hl - 0.03, hl + 0.03, 0.95, 1.03, -0.58, 0.58, P.upper); for (const x of [-0.45, 0.45]) for (const z of [-0.27, 0.27]) G.cyl([x, 1.03, z], [x, 1.13, z], 0.2, 8, P.fitDark, 'paint', 0.2, '#15181A'); }
  },
  // ATR-10 Palisade 反鱼雷拦截火箭发射架（Dynamo-S，编制两座、共 40 枚）：八角座 + 耳轴 + 4×5 管口方箱，前口朝 -x。只是外观
  atrRack(G, P, elev = 24) {
    G.cyl([0, 0, 0], [0, 0.32, 0], 1.35, 8, P.fitDark); G.cyl([0, 0.32, 0], [0, 1.0, 0], 0.8, 8, P.fit, 'paint', 0.62);
    for (const sg of [-1, 1]) { G.box(-0.4, 0.4, 0.9, 2.15, sg * 1.2 - 0.12, sg * 1.2 + 0.12, P.fit); G.cyl([0, 1.85, sg * 1.3], [0, 1.85, sg * 1.42], 0.26, 8, P.fitTop, 'paint'); }
    G.box(-0.5, 0.5, 0.93, 1.05, -1.15, 1.15, P.fit);
    G.pitch([0, 1.85, 0], elev, () => {
      G.box(-1.35, 1.25, 1.2, 2.5, -1.02, 1.02, P.fit, 'paint', P.fitTop, '-x +z');
      G.tquad([-1.35, 2.5, -1.02], [-1.35, 2.5, 1.02], [-1.35, 1.2, 1.02], [-1.35, 1.2, -1.02], 2.04, 1.3, P.fitDark, (p, w, h) => { for (let r = 0; r < 4; r++) for (let c = 0; c < 5; c++) { const x = 0.22 + c * 0.4, y = 0.2 + r * 0.3; p.disc(x, y, 0.135, P.hull); p.disc(x, y, 0.105, '#0C0C0D'); } p.frame(0, 0, w, h, 0.05, P.fit); }, { ppm: 100 });
      G.tquad([-1.35, 2.5, 1.02], [1.25, 2.5, 1.02], [1.25, 1.2, 1.02], [-1.35, 1.2, 1.02], 2.6, 1.3, P.fit, (p, w, h) => { p.frame(0.04, 0.04, w - 0.08, h - 0.08, 0.03, '#000000', 0.4); p.rect(0.25, 0.04, 0.16, h - 0.08, K.HE); p.rect(0.47, 0.04, 0.07, h - 0.08, K.DY); p.text('ATR-10', 2.02, 0.36, 0.2, P.mark); p.rect(1.84, 0.56, 0.4, 0.26, P.id); p.hazard(0.7, h - 0.24, 1.0, 0.1); }, { ppm: 80 });
      for (const x of [-0.7, 0, 0.7]) G.box(x - 0.05, x + 0.05, 2.5, 2.57, -1.0, 1.0, P.fitDark, 'paint', null, 'b');
      G.box(1.25, 1.4, 1.3, 2.4, -0.9, 0.9, P.fitDark, 'paint', null, '-x');
    });
  },
};
const fit = (G, P, name, key, fn) => G.part(name, () => G.keyed(key + ':' + P.name, fn));

// 原版可动武器的底座（炮塔、炮管由游戏原版预制体挂在同名挂点上，这里不烘进模型）
// /*REFIT12*/ 座面规则：每个 Anchor_MainGun / Anchor_CIWS_* 都在一块真实的支撑台顶面中心，顶面是一整块水平面，三档 LOD 都保留（keep）。
// 挂点 = 原版炮台最低接触面要贴平的位置，不是炮台转轴；转轴在挂点正上方 rise 米处（原版单位，见各舰的 seats 表）。
const BASE = {
  // 圆台座：rb 底半径、rt 顶半径（n 边形外接圆）、h 顶面高出安装面；sink 埋进安装面的深度；LOD0 另带一圈踢脚
  seat(G, P, rb, rt, h, n = 8, sink = 0.3, skirt = 0.14) {
    G.keep(() => G.cyl([0, -sink, 0], [0, h, 0], rb, n, P.fitDark, 'paint', rt, P.fitTop));
    G.L('0', () => G.cyl([0, -sink, 0], [0, skirt, 0], rb + 0.28, n, P.fit, 'paint', rb + 0.2, P.fitDark));
  },
  // /*R4*/ 高台座（Fathom 近防炮）：八边棱台身（底半径 rb → rm，高到 hm，埋进安装面 sink）+ 顶部倒角环（rm → rt，到 h）+ 整块水平顶面。
  // 两段共用同一圈顶点（第一段不封顶），顶面只有一块；三档 LOD 都保留。LOD0 另加一圈贴着安装面的踢脚
  pedestal(G, P, rb, rm, rt, hm, h, n = 8, sink = 0.3) {
    G.keep(() => { G.cyl([0, -sink, 0], [0, hm, 0], rb, n, P.fit, 'paint', rm, null, 'none'); G.cyl([0, hm, 0], [0, h, 0], rm, n, P.fitDark, 'paint', rt, P.fitTop); });
    G.L('0', () => G.cyl([0, -sink, 0], [0, 0.16, 0], rb + 0.22, n, P.fitDark, 'paint', rb + 0.14, P.fitDark));
  },
  // 座面上保证是平面的采样点（生成坐标相对挂点的 [dx, dz]），QA 逐档向下打射线核对
  ring(r, n = 8) { const o = [[0, 0]]; for (let k = 0; k < n; k++) { const t = k / n * 2 * Math.PI; o.push([+(r * Math.cos(t)).toFixed(4), +(r * Math.sin(t)).toFixed(4)]); } return o; },
};
const seatRec = (anchor, kind, pos, support, shape, samples, rise, native) => ({ anchor, kind, pos, support, shape, samples, rise, native });
const doorsDraw = n => (p,w,h,face) => {
  for(let k=0;k<n;k++) ultra.doorStencil(p,w,h,face,(k+.5)/n);
};
const hangarDoor = (P, bays, dw, dh, label) => (p, w, h) => { const gap = 0.9, tw = bays * dw + (bays - 1) * gap, x0 = (w - tw) / 2; for (let b = 0; b < bays; b++) { const x = x0 + b * (dw + gap), y = h - dh - 0.05; p.rect(x - 0.2, y - 0.2, dw + 0.4, dh + 0.25, P.fitDark); p.rect(x, y, dw, dh, P.fit); for (let k = 1; k < 7; k++) p.rect(x, y + dh * k / 7, dw, 0.06, '#000000', 0.4); p.hazard(x, h - 0.55, dw, 0.5); if (label) p.text(label[b] || '', x + dw / 2, y + dh * 0.36, 0.55, P.mark); } };
// ═════════ 原版对位与机库门洞 /*HANGAR-FIT r1*/ ═════════
// NATIVE：原版舰（Frigate1 / Destroyer1）的实测，Unity 根局部坐标（+Z 向前、+Y 向上、+X 右舷，水线 Y=0，Z=0 在舰长中点）。
// 模型按 1:1 导出（build_ships.js：Unity = (-z, y, L/2 - x)），游戏里由 Core 的固定公式对到原版：
//   C = Anchor_Bow / Anchor_Stern 的中点（y 取 0）；sz = 原版舰长 / (Bz - Sz)；sy = 原版着舰点高 / Anchor_DeckLanding 的 y；sx = 原版舰宽 / 近档（LOD0）全宽 W。
//   这里把 Anchor_DeckLanding 的 y 取成 甲板高 × 原版着舰点高 / 原版门槛高，于是 sy = 原版门槛高 / 甲板高：甲板面正好落在原版门槛高度，着舰点在其上几厘米（同原版）。
//   W 由艇体最大宽与飞行甲板舰缘网外沿（甲板边 + 1.15）取大；nativeVerify 在建完后按实际网格复核 W 与艏艉挂点，对不上就报错。
// nativeFit 把原版的门槛、着舰点、门洞尺寸逆算回本文件坐标，机库与甲板标识照它摆；改原版数值或缩放只动这里。
// 需要别的缩放时给 NATIVE[id].scale = { sx, sy, sz }（缺的项仍按上式）。
const NATIVE = {
  ut_fathom: { length: 120.01, beam: 15, deckLanding: [0, 6.77, -48.98], deckClearZ: [-56.35, -41.13], hangarDoorSill: [0, 6.71, -34.23], hangarOpening: [8.2, 4.88], bay: [5.1, 6.0, 22.5] },
  ut_dynamos: { length: 161.98, beam: 21.84, deckLanding: [0, 6.27, -66.55], deckClearZ: [-78.98, -52.52], hangarDoorSill: [0, 6.22, -46.36], hangarOpening: [10.76, 5.99], bay: [6.6, 6.8, 23.0] },
};
// /*BAY r3*/ 0.0.33：两舰机库进深向前加长（Fathom 17.0 → 22.5，Dynamo-S 18.0 → 23.0 原版米），停放的 SAH-46 / SH-52 / SH-90 机头不再穿出前舱壁；
// 宽、高不变。Core 的 SurfaceHullCarve.HangarBayDimensions 要同步成同样的三个数。
// /*BAY r2*/ Core 0.0.32：bay = 净空机库 [半宽, 门槛以上净高, 门槛起向前的进深]，单位是原版（游戏舰体）米，与 Core 的
// SurfaceHullSkin.HangarBayDimensions 逐项相同；游戏里按这个盒子把整舰网格里落进机库的面裁掉。hangarPlan 把门洞、内室和
// 舱室外壳都让到这个盒子之外（各留 BAY_MARGIN），所以裁切只会碰到本不该在机库里的东西。
const BAY_MARGIN = 0.2, BAY_FLOOR = 0.1;
function nativeFit(id, rings, o) {
  const N = NATIVE[id], sc = N.scale || {}, dk = rings.map(r => r[5]); let hb = 0; for (const r of rings) for (const p of r) hb = Math.max(hb, Math.abs(p[2]));
  const at = (x, k) => { if (x <= dk[0][0]) return dk[0][k]; for (let i = 0; i < dk.length - 1; i++) if (x <= dk[i + 1][0]) return dk[i][k] + (dk[i + 1][k] - dk[i][k]) * (x - dk[i][0]) / Math.max(1e-6, dk[i + 1][0] - dk[i][0]); return dk[dk.length - 1][k]; };
  const sz = sc.sz || N.length / (o.sternX - o.bowX), xMid = (o.bowX + o.sternX) / 2, X = zu => xMid - zu / sz;
  const doorX = X(N.hangarDoorSill[2]), landX = X(N.deckLanding[2]), sillY = at(doorX, 1), sy = sc.sy || N.hangarDoorSill[1] / sillY;
  const netX = Math.min(o.nets[0], doorX + o.nets[1]), W = 2 * Math.max(hb, at(netX, 2) + 1.15), sx = sc.sx || N.beam / W;
  return { id, sx, sy, sz, xMid, bowX: o.bowX, sternX: o.sternX, W, netX, doorX, landX, sillY, landY: N.deckLanding[1] / sy, openW: N.hangarOpening[0] / sx, openH: N.hangarOpening[1] / sy, clearX: [X(N.deckClearZ[1]), X(N.deckClearZ[0])],
    bayHalf: N.bay[0] / sx, bayH: N.bay[1] / sy, bayD: N.bay[2] / sz, bayFloor: BAY_FLOOR / sy,
    toNative: p => [-p[2] * sx, p[1] * sy, (xMid - p[0]) * sz], fromNative: u => [xMid - u[2] / sz, u[1] / sy, -u[0] / sx] };
}
function nativeVerify(G, NF, A) { let lo = 1e9, hi = -1e9; for (const t of G.t) if (t.mask === null || t.mask.includes('0')) for (const p of t.p) { lo = Math.min(lo, p[2]); hi = Math.max(hi, p[2]); } const bad = []; if (!(NATIVE[NF.id].scale || {}).sx && Math.abs(hi - lo - NF.W) > 1e-4) bad.push('LOD0 全宽 ' + (hi - lo).toFixed(4) + ' ≠ 对位用的 ' + NF.W.toFixed(4)); if (A.Anchor_Bow[0] !== NF.bowX || A.Anchor_Stern[0] !== NF.sternX) bad.push('Anchor_Bow / Anchor_Stern 的 x 与对位用的艏艉 ' + NF.bowX + ' / ' + NF.sternX + ' 不一致'); if (bad.length) throw new Error('原版对位前提变了（' + NF.id + '）：' + bad.join('；') + '。请同步 nativeFit 的参数'); }
// 机库的摆法：o 是签稿的舱室块参数（x0 y0 y1 w0 w1 f a ch）。后壁脚落在原版门槛（x1 = doorX）；门洞取原版净宽净高；
// 舱顶不够高时抬到 门洞顶 + 门楣 + 0.2；内室在外壳里尽量取宽（两侧各留到 1 m）、取深（到前壁内 0.7）。
function hangarPlan(NF, o) {
  // /*BAY r2*/ 门洞至少比净空盒每边大 BAY_MARGIN（原版门洞更大时取原版）
  const hw = Math.max(NF.openW / 2, NF.bayHalf + BAY_MARGIN), jw = 0.36, hh = 0.62 / NF.sy, sill = NF.sillY, top = sill + Math.max(NF.openH, NF.bayH + BAY_MARGIN), x1 = NF.doorX, ch = o.ch || [0, 0];
  const y1 = Math.max(o.y1, top + hh + 0.2), cy = y1 - 0.3, xi = x1 - o.a - 0.35, xb = o.x0 + o.f + 0.7;
  const ringAt = y => { const t = (y - o.y0) / (y1 - o.y0), k = 1 + (o.w1 / o.w0 - 1) * t, xa = o.x0 + o.f * t, xe = x1 - o.a * t, w = o.w0 * k, c = [ch[0] * k, ch[1] * k]; return [[xa, -w + c[1]], [xa, w - c[1]], [xa + c[0], w], [xe - c[0], w], [xe, w - c[1]], [xe, -w + c[1]], [xe - c[0], -w], [xa + c[0], -w]]; };
  const inside = (R, x, z, m) => R.every((a, i) => { const b = R[(i + 1) % 8], ex = b[0] - a[0], ez = b[1] - a[1], l = Math.hypot(ex, ez); return l < 1e-6 || ((x - a[0]) * ez - (z - a[1]) * ex) / l >= m; });
  const RC = ringAt(cy), RH = ringAt(top + hh); let rw = hw + jw + 1.0;
  while (rw > hw + jw + 0.1 && !(inside(RC, xi, rw, 0.15) && inside(RC, xb, rw, 0.15))) rw -= 0.05;
  if (!(inside(RC, xi, rw, 0.15) && inside(RC, xb, rw, 0.15)) || !inside(RH, RH[4][0] - 0.02, hw + jw, 0) || xi - xb < 4) throw new Error('机库外壳放不下原版门洞: ' + NF.id);
  // /*BAY r2*/ 净空盒（本文件坐标）：内室两侧壁、顶、前端壁都要在盒外 BAY_MARGIN 以上
  const bay = { x0: x1 - NF.bayD, x1, y0: sill + NF.bayFloor, y1: sill + NF.bayH, hw: NF.bayHalf };
  const bad = [];
  if (rw < bay.hw + BAY_MARGIN) bad.push('内室半宽 ' + rw.toFixed(2) + ' < 净空 ' + bay.hw.toFixed(2) + ' + ' + BAY_MARGIN);
  if (cy < bay.y1 + BAY_MARGIN) bad.push('内室顶 ' + cy.toFixed(2) + ' < 净空顶 ' + bay.y1.toFixed(2) + ' + ' + BAY_MARGIN);
  if (xb > bay.x0 - BAY_MARGIN) bad.push('内室前端壁 ' + xb.toFixed(2) + ' > 净空前沿 ' + bay.x0.toFixed(2) + ' - ' + BAY_MARGIN);
  if (bad.length) throw new Error('机库内室装不下净空盒（' + NF.id + '）：' + bad.join('；'));
  return { house: { ...o, x1, y1 }, x0: o.x0, x1, roofY: y1, hw, jw, hh, sill, top, cy, xi, xb, rw, bay };
}
// 机库内的甲板：比飞行甲板再暗一档，一条引导中线，门槛外一道警示块（画在甲板图上，不另出面）
function hangarFloor(p, Z, HG, P) { const x = HG.xb - 0.3, w = HG.x1 - x, z = HG.rw + 0.3; p.rect(x, Z(-z), w, 2 * z, P.fdeck); p.rect(x,Z(-z),w,2*z,'#FFFFFF',.055);
  p.fin(x,Z(-z),w,2*z,FIN.rubber);
  p.fin(HG.x1+.06,Z(-HG.hw),.42,2*HG.hw,FIN.paint); p.line(HG.xb + 1.5, Z(0), HG.x1 + 0.5, Z(0), 0.2, P.line, 0.5); for (let k = 0, zz = -HG.hw; zz < HG.hw - 1e-6; k++, zz += 0.6) p.rect(HG.x1 + 0.06, Z(zz), 0.42, Math.min(0.6, HG.hw - zz), k % 2 ? K.black : K.haz); }
// 机库门洞：h 是 omit 了后壁（面 4）的机库舱室块。这里补上：开了洞的后壁、竖直的门框（两柱一楣，后表面在门槛平面上）、
// 朝里的暗色内室（两侧壁、顶、前端壁、门框背后的内后壁）。门扇不做，用原版可动门。三档 LOD 都保留。
function hangarBay(G, P, h, HG, labels) {
  const { hw, jw, hh, sill, top, cy, xi, xb, rw, x1 } = HG, Bp = h.B[4], Bs = h.B[5], Tp = h.T[4], Ts = h.T[5], y0 = Bp[1], y1 = Tp[1], e = 0.002;
  const zo = hw + jw, zh = hw + jw / 2, yh = top + hh / 2, yf = sill - 0.05, xm = (xb + xi) / 2, ym = (yf + cy) / 2;
  const shade = (c, f) => '#' + [1, 3, 5].map(i => Math.round(parseInt(c.substr(i, 2), 16) * f).toString(16).padStart(2, '0')).join('');
  G.keep(() => {
    // 后壁：洞口取到门框厚度的一半，洞边藏在门框实体里
    const wM = dist(Bp, Bs), hM = dist(lerp(Tp, Ts, 0.5), lerp(Bp, Bs, 0.5)), mw = { tex: G.tex(wM, hM, P.upper, p => p.plating(977, 1.6), { ppm: 30, key: 'hgwall:' + P.name }) };
    const W = (z, y) => { const t = (y - y0) / (y1 - y0), a = lerp(Bp, Tp, t), b = lerp(Bs, Ts, t), zz = z === 'p' ? a[2] : z === 's' ? b[2] : z; return [[a[0], y, zz], [e + (1 - 2 * e) * (a[2] - zz) / (a[2] - b[2]), e + (1 - 2 * e) * (1 - t)]]; };
    const wq = (...c) => { const q = c.map(v => W(v[0], v[1])); G.quad(q[0][0], q[1][0], q[2][0], q[3][0], mw, q.map(v => v[1])); };
    G.unit(() => G.orient(h.ctr, () => { wq(['p', yh], [zh, yh], [zh, y0], ['p', y0]); wq([-zh, yh], ['s', yh], ['s', y0], [-zh, y0]); wq(['p', y1], [zh, y1], [zh, yh], ['p', yh]); wq([zh, y1], [-zh, y1], [-zh, yh], [zh, yh]); wq([-zh, y1], ['s', y1], ['s', yh], [-zh, yh]); }));
    // 内室（面朝里）：/*BAY r2*/ 浅中灰舱壁、灰白顶，不再是黑洞（Core 另在净空盒里放一间亮的舱室）
    const mS = G.m(shade(P.upper, 0.86)), mC = G.m(shade(P.mark, 0.92)), mB = G.m(shade(P.upper, 0.74)), fq = (ref, a, b, c, d, m) => G.orient(ref, () => G.quad(a, b, c, d, m));
    G.unit(() => {
      for (const s of [-1, 1]) fq([xm, ym, s * (rw + 9)], [xb, yf, s * rw], [xi, yf, s * rw], [xi, cy, s * rw], [xb, cy, s * rw], mS);
      fq([xm, cy + 9, 0], [xb, cy, -rw], [xi, cy, -rw], [xi, cy, rw], [xb, cy, rw], mC);
      fq([xb - 9, ym, 0], [xb, yf, -rw], [xb, yf, rw], [xb, cy, rw], [xb, cy, -rw], mB);
      for (const s of [-1, 1]) { fq([xi + 9, ym, 0], [xi, yf, s * hw], [xi, yf, s * rw], [xi, top, s * rw], [xi, top, s * hw], mB); fq([xi + 9, ym, 0], [xi, top, s * hw], [xi, top, s * rw], [xi, cy, s * rw], [xi, cy, s * hw], mB); }
      fq([xi + 9, ym, 0], [xi, top, -hw], [xi, top, hw], [xi, cy, hw], [xi, cy, -hw], mB);
    });
    // 门框：两柱一楣，竖直，穿出内倾的后壁；后表面贴图（柱脚警示段、楣上识别字）
    G.unit(() => { for (const s of [-1, 1]) G.box(xi, x1, yf, top, Math.min(s * hw, s * zo), Math.max(s * hw, s * zo), P.fitDark, 'paint', null, 't b -x +x'); G.box(xi, x1, top, top + hh, -zo, zo, P.fitDark, 'paint', null, 'b -x +x'); /* 门楣底面只做门洞净宽这一段：压在柱顶上的部分看不见，做出来会和柱外侧面、楣侧面三面共边 */ G.orient([(xi + x1) / 2, top + 1, 0], () => G.quad([xi, top, -hw], [x1, top, -hw], [x1, top, hw], [xi, top, hw], G.m(P.fitDark))); });
    for (const s of [1, -1]) { const za = s > 0 ? zo : -hw, zb = za - jw; G.tquad([x1, top, za], [x1, top, zb], [x1, yf, zb], [x1, yf, za], jw, top - yf, P.fitDark, (p, w, hg) => { p.rect(0, 0, 0.04, hg, '#000000', 0.35); p.rect(w - 0.04, 0, 0.04, hg, '#000000', 0.35); for (let k = 0; k < 4; k++) p.rect(0, hg - 0.05 - (k + 1) * 0.3, w, 0.3, k % 2 ? K.black : K.haz); }, { ppm: 50, key: 'hgjamb:' + P.name }); }
    G.tquad([x1, top + hh, zo], [x1, top + hh, -zo], [x1, top, -zo], [x1, top, zo], 2 * zo, hh, P.fitDark, (p, w, hg) => { const th = hg * 0.5, n = labels.length; p.frame(0.05, 0.05, w - 0.1, hg - 0.1, 0.04, '#000000', 0.4); labels.forEach((s, k) => p.text(s, w * (k + 0.5) / n, hg / 2 + th / 2, th, P.mark)); for (let k = 1; k < n; k++) p.rect(w * k / n - 0.05, 0.05, 0.1, hg - 0.1, P.id); for (const x of [0.3, w - 1.2]) p.rect(x, hg * 0.3, 0.9, hg * 0.4, P.id); }, { ppm: 60, key: 'hghead:' + P.name });
  });
}
const ultra = require('./ship_ultra_details');
const { ring8 } = ultra;
// 飞行甲板舰缘网：外倾的分段网框（有厚度的薄板，上面画网格）。LOD1 每舷并成一长块
function nets(G, P, x0, x1, dz, y, sternX) {
  const netDraw = n => (p, w, h) => { const sw = w / n; for (let k = 0; k < n; k++) { const x = k * sw; for (let u = 0.2; u < sw - 0.05; u += 0.2) p.rect(x + u, 0, 0.03, h, P.edge, 0.55); p.frame(x + 0.02, 0.02, sw - 0.14, h - 0.04, 0.08, P.edge); p.rect(x + sw - 0.12, 0, 0.12, h, '#000000', 0.35); } for (let v = 0.2; v < h; v += 0.2) p.rect(0, v, w, 0.03, P.edge, 0.55); };
  // 一块网框：贴图顶面 + 底面 + 外沿和两端（靠舷的一边埋在舰体里，不做）
  const panel = (a, b, a2, b2, n, key) => G.unit(() => { const w = dist(a, b), h = dist(a, a2), dn = q => [q[0], q[1] - 0.07, q[2]], m = G.m(P.fitDark), c = [a, b, a2, b2].reduce((s, q) => [s[0] + q[0] / 4, s[1] + (q[1] - 0.035) / 4, s[2] + q[2] / 4], [0, 0, 0]); G.orient(c, () => { G.tquad(a2, b2, b, a, w, h, P.fitDark, netDraw(n), { ppm: 40, key, loose: true }); G.quad(dn(a), dn(b), dn(b2), dn(a2), m); G.quad(a2, b2, dn(b2), dn(a2), m); G.quad(a, a2, dn(a2), dn(a), m); G.quad(b, b2, dn(b2), dn(b), m); }); });
  const run = (xa, xb, n, key) => { for (const sg of [-1, 1]) panel([xa, y, sg * dz(xa)], [xb, y, sg * dz(xb)], [xa, y + 0.3, sg * (dz(xa) + 1.15)], [xb, y + 0.3, sg * (dz(xb) + 1.15)], n, key); };
  G.L('0', () => { for (let x = x0; x < x1 - 0.5; x += 2.7) run(x, Math.min(x1, x + 2.45), 1, 'net1:' + P.name); if (sternX !== undefined) { const w = dz(x1); for (let z = -w + 0.3; z < w - 0.5; z += 2.7) { const zb = Math.min(w - 0.3, z + 2.45); panel([sternX, y, z], [sternX, y, zb], [sternX + 1.15, y + 0.3, z], [sternX + 1.15, y + 0.3, zb], 1, 'net1:' + P.name); } } });
  G.L('1', () => { run(x0, x1, 8, 'net8:' + P.name); if (sternX !== undefined) { const w = dz(x1) - 0.3; panel([sternX, y, -w], [sternX, y, w], [sternX + 1.15, y + 0.3, -w], [sternX + 1.15, y + 0.3, w], 8, 'net8:' + P.name); } });
}

// ═════════ Fathom（BDF）═════════
function buildFathom(cache) {
  const G = new Geo(cache), P = PAL.BDF, L = 140, A = {}, SEATS = [];
  let H, NF, HG;
  G.part('hull', () => G.keep(() => {
    H = hull(G, [
      { pts: [[12.5, -4.7, 0], [10.5, -3.2, 0], [6.6, 0, 0], [5.9, 0.7, 0], [1.6, 7.3, 0], [0, 9.7, 0]] },
      { x: 15, k: -5, b: [1.3, -4.2], w: 2.3, bt: 2.6, n: [4.5, 7.0], d: [4.1, 9.2] },
      { x: 31, k: -5, b: [3.5, -4.4], w: 5.1, bt: 5.4, n: [7.0, 6.6], d: [6.5, 8.5] },
      { x: 50, k: -5, b: [5.2, -4.5], w: 7.2, bt: 7.4, n: [8.3, 6.2], d: [7.8, 8.0] },
      { x: 76, k: -5, b: [5.8, -4.5], w: 7.9, bt: 8.0, n: [8.6, 6.0], d: [8.0, 7.8] },
      { x: 108, k: -5, b: [5.4, -4.2], w: 7.8, bt: 7.9, n: [8.5, 6.0], d: [7.9, 7.8] },
      { x: 128, k: -3.3, b: [4.3, -2.6], w: 7.2, bt: 7.4, n: [8.2, 6.0], d: [7.7, 7.8] },
      { x: 140, k: -1.0, b: [3.6, -0.6], w: 6.6, bt: 6.9, n: [7.9, 6.0], d: [7.5, 7.8] },
    ], P, {
      L, Bh: 9.5, h3: 5.4, h4: 1.9,
      native: R => { NF = nativeFit('ut_fathom', R, { bowX: 0, sternX: 140, nets: [114.6, 0.6] }); HG = hangarPlan(NF, { x0: 80.8, y0: 7.5, y1: 14.4, w0: 7.4, w1: 7.1, f: 1.2, a: 0.6, ch: [0, 0.3] }); },
      strake3: (p, h) => { ultra.draft(p,h,P); p.text('714', 25, h * 0.74, 2.5, P.mark); p.brackets(25, h * 0.74 - 1.25, 7.6, 3.6, 0.28, P.mark); p.rect(33.5, h * 0.36, 1.7, 1.1, P.id); p.text('FATHOM', 129, h * 0.52, 0.8, P.mark); for (const x of [52, 68, 96, 112]) p.rect(x, h * 0.3, 0.9, 0.35, '#000000', 0.4); },
      strake4: p => ultra.scuppers(p,P),
      deck: (p, Z) => {
        const mx = NF.landX - 126.2; p.rect(HG.x1 - 0.5, 0, 140.5 - HG.x1 + 0.5, 19, P.fdeck); ultra.nonskid(p,P,HG.x1); hangarFloor(p, Z, HG, P);
        for (let x = 4; x < 140; x += 2.6) for (let z = -7.8; z <= 7.8; z += 2.6) p.rect(x - 0.09, Z(z) - 0.09, 0.18, 0.18, '#FFFFFF', 0.13);
        p.frame(114.6 + mx, Z(-6.5), 23.6, 13, 0.3, P.line); p.ring(126.2 + mx, Z(0), 4.6, 0.34, P.line); p.dash(114.6 + mx, Z(0), 138.2 + mx, Z(0), 0.26, P.line, 1.5, 1.0); p.line(126.2 + mx, Z(-6.5), 126.2 + mx, Z(6.5), 0.22, P.line);
        p.brackets(132.6 + mx, Z(3.9), 2.0, 2.0, 0.2, P.line); p.text('1', 132.6 + mx, Z(3.9) + 0.6, 1.2, P.line);
        for (const s of [-1, 1]) p.dash(NF.netX, Z(s * 7.0), 139, Z(s * 7.0), 0.18, P.id, 0.9, 0.9);
        p.line(8, Z(0), 19, Z(0), 0.12, P.line, 0.45); for (const s of [-1, 1]) { p.rect(6.5, Z(s * 1.1) - 0.35, 3.2, 0.7, P.fitDark); p.disc(11, Z(s * 1.5), 0.55, P.fitDark); }
      },
    });
    // 水下：艏声呐罩、桨舵
  }));
  G.part('hull', () => ultra.underwater({G,P,H,K,D:false}));
  const dy = H.dy, ctx = {G,K,P,H,HG,NF,D:L===150};
  // /*W10*/ 舯部腰身围壳：桥楼后壁 → 烟囱围壳之间原来是一段 01 甲板凹槽（顶线 17.4 → 10.9 → 16.55）。现在补两级台阶式隐身围壳：
  //   前级 WA（58.8 → 65.4，顶 14.2）前端整块埋进桥楼后部，后级 WB（64.6 → 73.0，顶 14.8，前壁内倾 0.9）后端埋进舯部围壳下段的斜前壁；
  //   顶线 = 桥楼 17.4 → 腰身 14.2 / 14.8 → 冠段斜前壁升到 16.55 → 机库 ≈15.9，不再有深谷。两级侧壁都内倾（与桥楼 / 舯部围壳同向），
  //   侧壁比相邻块各收进 3–13 cm，不共面
  const WA = { x0: 58.8, x1: 65.4, y1: 14.2, w0: 5.56, w1: 5.14 }, WB = { x0: 64.6, x1: 73.0, y1: 14.8, w0: 5.48, w1: 5.0, f: 0.9 };
  G.part('deck_gear', () => {
    // 挡浪板（V 形薄楔）
    ultra.foredeck({G,P,H,K,HG,D:false});
    // 主炮底座、近防炮底座（炮塔用原版预制体）
    // /*REFIT12*/ 主炮座：十边圆台，顶面高度与签稿挂点相同（甲板 + 0.36），顶面加大成一整块平面；近防炮座 01 桥楼前、02 机库顶，各一座八边圆台
    G.at([27, dy(27), 0], 0, () => BASE.seat(G, P, 2.5, 2.15, 0.36, 10, 0.3, 0.2)); A.Anchor_MainGun = [27, dy(27) + 0.36, 0];
    // /*R4*/ 两座近防炮都改坐在高台座上：01 = 桥楼前倾风挡之前 01 甲板顶上的 1.2 m 高八边台（前方、两舷射界全开，台脚离桥楼前壁脚 0.2 m 以上）；
    // 02 = 机库顶中线 1.05 m 高的倒角八边台（挂点 = 台顶平面中心，远高于机库屋面，炮座整圈贴平、绝不埋进屋面）
    G.at([45.2, 10.9, 0], 0, () => BASE.pedestal(G, P, 1.85, 1.7, 1.48, 0.95, 1.2)); A.Anchor_CIWS_01 = [45.2, 10.9 + 1.2, 0];
    G.at([101, HG.roofY, 0], 0, () => BASE.pedestal(G, P, 2.1, 1.9, 1.55, 0.8, 1.05)); A.Anchor_CIWS_02 = [101, HG.roofY + 1.05, 0];
    SEATS.push(seatRec('Anchor_MainGun', 'main_gun', A.Anchor_MainGun, '艏甲板上的十边圆台炮座', { type: 'frustum', sides: 10, top_radius: 2.15, base_radius: 2.5, height_above_deck: 0.36 }, BASE.ring(1.85, 10), 1.425, 'frigate1_cannon_turret'));
    SEATS.push(seatRec('Anchor_CIWS_01', 'ciws', A.Anchor_CIWS_01, '01 甲板舱室顶前部（桥楼风挡前）的八边高台座', { type: 'beveled_pedestal', sides: 8, top_radius: 1.48, bevel_radius: 1.7, base_radius: 1.85, height_above_roof: 1.2 }, BASE.ring(1.15), 0.086853, 'frigate1_CIWSTurret（左舷座）'));
    SEATS.push(seatRec('Anchor_CIWS_02', 'ciws', A.Anchor_CIWS_02, '机库顶中线的倒角八边高台座', { type: 'beveled_pedestal', sides: 8, top_radius: 1.55, bevel_radius: 1.9, base_radius: 2.1, height_above_roof: 1.05 }, BASE.ring(1.15), 0.086853, 'frigate1_CIWSTurret（右舷座）'));
    nets(G, P, NF.netX, 139.7, H.dz, 7.8, 140);
  });
  fit(G, P, 'fit_vls_rdt22', 'rdt', () => G.at([35.5, dy(35.5) - 0.1, 0], 0, () => FIT.vlsRDT(G, P)));
  G.part('superstructure', () => {
    // 01 甲板舱室（烟囱后断开一处）、驾驶室
    ultra.waist(ctx,doorsDraw);
    // /*R4*/ 上层建筑顶线改成自艏向艉逐级下降：桥楼顶 BR_Y（17.4）> 舯部/烟囱围壳顶 MS_Y（16.55，排气罩到 16.72）> 加长机库顶 HG.roofY（≈15.9）。
    // 桥楼是一整块大前倾（≈30°）的隐身台体；舯部围壳 = 下段（01 甲板 → 机库屋面高，顶不封）+ 冠段（到 MS_Y，后端 3.4 m 长的缓坡直接落到机库屋面上），
    // 没有任何竖直断崖。/*W10*/ 桥楼与围壳之间补两级腰身围壳（WA 14.2 / WB 14.8）。
    const BR_Y = 17.4, MS_Y = 16.55;
    const louvres = (p,w,h) => p.rect(w*.72,h*.36,.95,.42,P.id);
    // 舯部围壳下段：前壁与冠段前壁同一斜率；后端 x1 82.4 落在机库前壁（80.8 → 82.0）与机库内室前端壁（82.7）之间，不伸进机库
    // 宽度取到机库壳的 3/4，机库前壁在两舷只露出窄窄一条；后壁（面 4）整块藏在机库壳里，不生成
    const msl = G.house({ x0: 69.6, x1: 82.4, y0: 10.9, y1: HG.roofY, w0: 5.6, w1: 5.0, f: 2.7, a: 0, ch: [1.0, 0.8], col: P.upper, top: false, omit: [4], rh: 1.2, draw: { 2: louvres, 6: louvres } });
    // 冠段：底圈就是下段的顶圈；后壁是落到机库屋面的缓坡
    const msc = G.house({ B: msl.T, x0: 69.6 + 2.7, x1: 82.4, y0: HG.roofY, y1: MS_Y, w0: 5.0, w1: 4.6, f: 0.32, a: 3.4, ch: [1.0 * 5.0 / 5.6, 0.8 * 5.0 / 5.6], col: P.upper, top: P.roof, tex: true, roofDraw:(p,w,h)=>{ p.plating(617); ultra.soot(p,3.2,h/2); ultra.soot(p,4.97,h/2); } });
    G.belt(msc, 0.05, 0.6, P.id, 'paint', [7, 0, 1, 2, 6], 0.03, 'l');
    // 隐身排气罩：冠段顶面上一块很低的倒角平台，顶面是两组暗色百叶排气栅
    G.keep(() => G.house({ x0: 73.6, x1: 77.8, y0: MS_Y, y1: 16.72, w0: 2.0, w1: 1.85, f: 0.12, a: 0.12, ch: [0.4, 0.4], col: P.fitDark, top: '#1B1E21', tex: false,
      roofDraw: (p, w, h) => { const cw = (w - 0.5) / 2; for (let k = 0; k < 2; k++) { const x = 0.25 + k * cw; p.rect(x + 0.05, 0.2, cw - 0.1, h - 0.4, '#0D0F11'); for (let s = 0.1; s < h - 0.45; s += 0.2) p.rect(x + 0.05, 0.2 + s, cw - 0.1, 0.06, '#3A3F44'); } p.frame(0, 0, w, h, 0.06, '#000000', 0.4); } }));
    // /*W10*/ 腰身围壳两级（无切角的内倾台体）：WA 前壁埋在桥楼后部（58.8 处桥楼全宽 5.19–5.9 > WA），后壁埋在 WB 里；
    // WB 后壁埋在舯部围壳下段里（73.0 处围壳全宽 5.13–5.6 > WB），只露出 WA 顶面之上 0.6 m 的一道斜前壁台阶。埋住的端壁不生成
    // 侧壁贴图 u：左舷（面 2）自艏向艉、右舷（面 6）自艉向艏；门都放在离 WA 后端 2 m（x ≈ 63.4），远离桥楼后切角
    const waistDoor = aft => (p, w, h) => { const x = aft ? w - 2.0 : 2.0, xi = aft ? w - 3.6 : 2.7; p.frame(x - 0.45, h - 2.15, 0.9, 1.95, 0.05, '#000000', 0.4); p.rect(x + (aft ? 0.22 : -0.32), h - 1.25, 0.1, 0.22, '#000000', 0.45); p.rect(xi, h * 0.3, 0.9, 0.35, P.id); };
    const wa = G.house({ x0: WA.x0, x1: WA.x1, y0: 10.9, y1: WA.y1, w0: WA.w0, w1: WA.w1, col: P.upper, top: P.roof, omit: [0, 4], draw: { 2: waistDoor(true), 6: waistDoor(false) } });
    ultra.door3d(ctx,wa,[(WA.x1-WA.x0-2)/(WA.x1-WA.x0)]);
    G.belt(wa, 0.9, 0.97, P.fitDark, 'paint', [2, 6], 0.03, 'l');
    // WB 侧壁：三组百叶 + 识别块，全排在露出围壳斜前壁之前的一段（x 65.6 → 69.9）；fx = 自 WB 前端起的米数，右舷镜像
    const waistLouvres = port => (p, w, h) => { const X = (fx, ww) => port ? fx : w - fx - ww; for (let k = 0; k < 3; k++) { const x = X(1.0 + k * 1.25, 0.85); p.rect(x, h * 0.34, 0.85, h * 0.34, P.fitDark); for (let j = 1; j < 6; j++) p.rect(x, h * 0.34 + h * 0.34 * j / 6, 0.85, 0.04, '#000000', 0.45); } p.rect(X(4.85, 0.9), h * 0.4, 0.9, 0.5, P.id); };
    G.house({ x0: WB.x0, x1: WB.x1, y0: 10.9, y1: WB.y1, w0: WB.w0, w1: WB.w1, f: WB.f, col: P.upper, top: P.roof, omit: [4], rh: 1.2,
      roofDraw: (p,w,h) => { p.plating(685); ultra.accessHatch(p,P,2.8,h/2); }, draw: { 2: waistLouvres(true), 6: waistLouvres(false) } });
    const br = G.house({ x0: 47.5, x1: 61.6, y0: 10.9, y1: BR_Y, w0: 5.9, w1: 4.5, f: 3.7, a: 1.1, ch: [1.9, 1.5], col: P.upper, top: P.roof, draw: { 2: doorsDraw(2), 6: doorsDraw(2) } });
    G.belt(br, 0.72, 0.87, P.glass, 'steel', [7, 0, 1, 2, 6]);
    ultra.bridge(ctx,br);
    ultra.door3d(ctx,br,[.25,.75]);
    ultra.flanks(ctx,msl);
    ultra.exhaust(ctx);
    G.belt(br, 0.36, 0.5, P.sensor, 'dark_steel', [1, 7], 0.04);
    G.keep(()=>G.house({ x0: 51.8, x1: 54.0, y0: BR_Y, y1: BR_Y + 0.9, w0: 1.6, w1: 1.2, f: 0.4, a: 0.3, col: P.fitDark, tex: false }));
    // 分层轻桅：封闭下段 + 平台 + 细上段 + 顶平台；桥楼抬高后下段缩短，整桅只高出 R3 约 0.9 m
    let mast;
    const MT = BR_Y + 2.8, dM = MT - 19.4;
    G.keep(() => {
      mast = G.house({ x0: 54.3, x1: 60.3, y0: BR_Y, y1: MT, w0: 2.3, w1: 1.6, f: 0.8, a: 0.8, ch: [0.6, 0.6], col: P.upper, tex: false, top: false, omit: [0, 2, 4, 6] });
      G.house({ x0: 53.4, x1: 60.6, y0: MT, y1: MT + 0.35, w0: 3.0, w1: 3.0, ch: [1.1, 1.1], col: P.fitDark, top: P.roof, tex: false, bottom: true });
      const m2 = G.house({ x0: 55.7, x1: 59.1, y0: MT + 0.35, y1: 23.6 + dM, w0: 1.15, w1: 0.75, f: 0.5, a: 0.5, ch: [0.3, 0.3], col: P.upper, tex: false, top: false });
      G.belt(m2, 0.56, 0.82, P.id);
      G.house({ x0: 55.3, x1: 59.5, y0: 23.6 + dM, y1: 23.85 + dM, w0: 1.9, w1: 1.9, ch: [0.6, 0.6], col: P.fitDark, top: P.roof, tex: false, bottom: true });
    });
    ultra.mastFarm(ctx,mast);
    G.box(57.0, 57.5, 21.5 + dM, 21.75 + dM, -3.7, 3.7, P.fitDark); for (const sg of [-1, 1]) G.cyl([57.25, 21.75 + dM, sg * 3.4], [57.25, 23.1 + dM, sg * 3.4], 0.09, 5, P.fitDark);
    // /*R4*/ 对海搜索雷达：静态白色天线条删掉，只留桅顶基座（侧壁不封顶）+ 一块圆顶板；Anchor_RadarSpin = 顶板上表面中心，运行时在这里装旋转天线条。
    // 原来的桅顶鞭状天线在天线条的扫掠圈（半径 2.7）里，挪到平台后缘、全在扫掠面以下
    const RS_Y = 24.6 + dM, RS_TOP = RS_Y + 0.08;
    G.keep(() => { G.cyl([57.4, 23.85 + dM, 0], [57.4, RS_Y, 0], 0.28, 8, P.fitDark, 'paint', 0.28, null, 'none'); G.cyl([57.4, RS_Y, 0], [57.4, RS_TOP, 0], 0.5, 12, P.fitDark, 'paint', 0.5, P.fitTop, 'both'); });
    A.Anchor_RadarSpin = [57.4, RS_TOP, 0];
    G.cyl([60.25, MT + 0.35, 0], [60.5, MT + 3.6, 0], 0.07, 5, P.fitDark);
    // 机库（单机位 Angler）、航空管制室
    let hangar;
    G.keep(()=>{ hangar=G.house({ ...HG.house, col: P.upper, top: P.roof, omit: [4], draw: { 2: doorsDraw(1), 6: doorsDraw(1) } }); hangarBay(G,P,hangar,HG,['ANGLER']); });
    ultra.door3d(ctx,hangar,[.5]);
    const fc = G.house({ x0: HG.x1 - 5.8, x1: HG.x1 - 1.0, y0: HG.roofY, y1: HG.roofY + 2.1, w0: 1.7, w1: 1.4, f: 0.4, a: 0.9, z: -3.6, ch: [0.4, 0.4], col: P.upper, top: P.roof, tex: false }); G.belt(fc, 0.4, 0.8, P.glass, 'steel', [2, 3, 4, 5, 6]);
    ultra.flight(ctx,fc);
    ultra.upperDetails(ctx);
  });
  for (const sg of [-1, 1]) {
    // /*BAY r2*/ 器材箱整对搬到机库顶前部（相对位置不变，Core 的 FittingFraction 照旧）
    fit(G, P, 'fit_lockers', 'md6', () => G.at([91.0, HG.roofY, sg * 5.2], sg > 0 ? 0 : 180, () => FIT.locker(G, P, 'md6')));
    fit(G, P, 'fit_lockers', 'nm2', () => G.at([94.4, HG.roofY, sg * 5.2], sg > 0 ? 0 : 180, () => FIT.locker(G, P, 'nm2')));
    // /*BAY r3*/ 324 槽贴在加长机库壳的舯部侧壁上（壁面内倾角与壁面同，槽背埋进壁面 4 cm）
    const hs = HG.house, wy = 7.95, wz = hs.w0 - (hs.w0 - hs.w1) * (wy - hs.y0) / (hs.y1 - hs.y0) - 0.04, wt = Math.atan((hs.w0 - hs.w1) / (hs.y1 - hs.y0)) / D2R;
    fit(G, P, 'fit_slot324', 'slot', () => G.at([85.6, wy, sg * wz], sg > 0 ? 0 : 180, () => FIT.slot324(G, P), wt));
  }
  // 艉板：VDS 大门居中，两侧拖曳阵口与 TD-1 门
  fit(G, P, 'fit_tow_doors', 'vds', () => G.at([140, 1.55, 0], 90, () => FIT.vdsDoor(G, P)));
  fit(G, P, 'fit_tow_doors', 'arr', () => G.at([140, 3.3, 5.6], 90, () => FIT.arrayPort(G, P)));
  fit(G, P, 'fit_tow_doors', 'td1', () => G.at([140, 3.3, -5.6], 90, () => FIT.td1Port(G, P)));
  Object.assign(A, { Anchor_Bow: [0, 9.7, 0], Anchor_Stern: [140, 7.8, 0], Anchor_DeckLanding: [NF.landX, NF.landY, 0], Anchor_HangarDoor: [NF.doorX, NF.sillY, 0], Anchor_MountSeatPlanes: [L / 2, 0, 0] });
  ultra.verifyDetails(ctx,A);
  nativeVerify(G, NF, A);
  const LAYOUT = { note: '生成坐标 x（自艏向艉，米）：/*BAY r3*/ 加长机库壳前壁、内室前端壁、净空盒前沿、舯部围壳、排气罩；/*R4*/ 顶线高度（生成坐标 y）桥楼 > 舯部围壳 > 机库', hangar_house_front: HG.x0, hangar_interior_front: +HG.xb.toFixed(4), hangar_bay_front: +HG.bay.x0.toFixed(4), midships_casing: [69.6, 82.4], waist_casing: [WA.x0, WB.x1], exhaust_casing: [73.6, 77.8], interior_to_bay_clear: +(HG.bay.x0 - HG.xb).toFixed(4), casing_to_interior_clear: +(HG.xb - 82.4).toFixed(4),
    roofline_y: { bridge: 17.4, waist_fwd: WA.y1, waist_aft: WB.y1, midships_crown: 16.55, exhaust_top: 16.72, hangar_roof: +HG.roofY.toFixed(4), ciws_02_seat: +(HG.roofY + 1.05).toFixed(4), radar_spin: A.Anchor_RadarSpin[1] } };
  if (LAYOUT.casing_to_interior_clear < 0.2 || !(LAYOUT.roofline_y.bridge > LAYOUT.roofline_y.exhaust_top && LAYOUT.roofline_y.midships_crown > LAYOUT.roofline_y.hangar_roof)) throw new Error('Fathom 上层建筑顶线/排布冲突: ' + JSON.stringify(LAYOUT));
  // /*W10*/ 腰身两级：前级低于后级、后级低于机库屋面（台阶向艉逐级抬到冠段）；后级埋进舯部围壳斜前壁、不碰机库壳前壁
  if (!(WA.y1 < WB.y1 && WB.y1 < HG.roofY && WB.x0 + WB.f * (WA.y1 - 10.9) / (WB.y1 - 10.9) <= WA.x1 && WB.x1 > 69.6 + 2.7 * (WB.y1 - 10.9) / (HG.roofY - 10.9) + 1.0 && WB.x1 < HG.x0 - 0.5)) throw new Error('Fathom 腰身围壳排布冲突: ' + JSON.stringify({ WA, WB, roofY: HG.roofY, hangarFront: HG.x0 }));
  return { G, P, L, layout: LAYOUT, id: 'ut_fathom', name: 'Fathom', faction: 'BDF', anchors: A, native: NF, hangar: HG, seats: SEATS,
    kit: [['slot324', 'slot', g => FIT.slot324(g, P)], ['vls_rdt22', 'rdt', g => FIT.vlsRDT(g, P)], ['vds_door', 'vds', g => FIT.vdsDoor(g, P)], ['array_port', 'arr', g => FIT.arrayPort(g, P)], ['td1_port', 'td1', g => FIT.td1Port(g, P)], ['locker_md6', 'md6', g => FIT.locker(g, P, 'md6')], ['locker_nm2', 'nm2', g => FIT.locker(g, P, 'nm2')]] };
}

// ═════════ Dynamo-S（PALA）═════════
// 原版 Dynamo 家族的轮廓：内倾穿浪艏、自水线起整体内倾的舷侧、舯部一座低宽的一体式截顶舰桥、低平的长后甲板
function buildDynamoS(cache) {
  const G = new Geo(cache), P = PAL.PALA, L = 150, A = {}, SEATS = [];
  let YV, ROOF; // /*REFIT12b*/ 后部连体舱室顶面高（= 机库屋面高）与顶线测量表
  let H, NF, HG;
  G.part('hull', () => G.keep(() => {
    H = hull(G, [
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
      native: R => { NF = nativeFit('ut_dynamos', R, { bowX: 9.5, sternX: 148, nets: [127.8, 0.8] }); HG = hangarPlan(NF, { x0: 96.0, y0: 8.3, y1: 14.3, w0: 8.3, w1: 7.4, f: 1.2, a: 0.9, ch: [0.5, 0.5] }); },
      strake3: (p, h) => { ultra.draft(p,h,P); for (const x of [60, 78, 98, 116]) p.rect(x, h * 0.25, 1.2, 0.45, '#000000', 0.45); },
      strake4: (p, h) => { p.text('552', 33, h * 0.72, 2.6, P.mark); p.rect(41.5, h * 0.3, 2.2, 1.4, P.id); p.rect(41.5, h * 0.3 + 1.55, 2.2, 0.3, P.mark); p.text('DYNAMO-S', 137, h * 0.55, 0.85, P.mark); ultra.scuppers(p,P); },
      deck: (p, Z) => {
        const mx = NF.landX - 137.6; p.rect(HG.x1 - 0.2, 0, 150.8 - HG.x1 + 0.2, 23, P.fdeck); ultra.nonskid(p,P,HG.x1); hangarFloor(p, Z, HG, P);
        for (let x = 12; x < 150; x += 2.8) for (let z = -8.4; z <= 8.4; z += 2.8) p.rect(x - 0.1, Z(z) - 0.1, 0.2, 0.2, '#FFFFFF', 0.12);
        for (const s of [-1, 1]) ultra.accessHatch(p, P, 44.2, Z(s*1.65));
        p.frame(128.0 + mx, Z(-7.3), 19.6, 14.6, 0.34, P.line); p.ring(137.6 + mx, Z(0), 5.2, 0.6, P.line); p.ring(137.6 + mx, Z(0), 1.9, 0.26, P.line); p.line(128.0 + mx, Z(0), 147.6 + mx, Z(0), 0.3, K.HE);
        for (const s of [-1, 1]) { p.line(147.6 + mx, Z(s * 7.3), 141.3 + mx, Z(s * 3.8), 0.26, P.line); p.dash(Math.min(128.0, HG.x1 + 1.0), Z(s * 7.8), 148, Z(s * 7.8), 0.3, P.id, 1.4, 1.0); }
        p.text('2', 130.6 + mx, Z(5.2) + 0.65, 1.3, P.line); p.frame(129.2 + mx, Z(5.2) - 1.2, 2.8, 2.4, 0.2, P.line);
        for (const s of [-1, 1]) { p.rect(14, Z(s * 0.7) - 0.3, 3.6, 0.6, P.fitDark); p.disc(19.5, Z(s * 1.3), 0.6, P.fitDark); }
      },
    });
    // 水下：加大的艏声呐罩（改型特征）
  }));
  G.part('hull', () => ultra.underwater({G,P,H,K,D:true}));
  const dy = H.dy, ctx = {G,K,P,H,HG,NF,D:L===150};
  G.part('deck_gear', () => {
    // /*REFIT12*/ 主炮座：艏甲板上一座折面长台，顶面是一整块水平面，盖住原版炮罩的整个投影（转轴前 5.7 m、后 7.1 m、半宽 3.4 m），不做假炮
    ultra.foredeck({G,P,H,K,HG,D:true});
    const gx = 31.5, gy = 9.35;
    G.keep(() => G.house({ x0: gx - 6.2, x1: gx + 7.5, y0: dy(gx + 7.5) - 0.3, y1: gy, w0: 3.9, w1: 3.4, f: 0.5, a: 0.4, ch: [2.2, 1.6], col: P.fitDark, top: P.fitTop, tex: false,
      roofDraw: (p, w, h) => { const cx = 5.7, cy = h / 2; p.frame(0.18, 0.18, w - 0.36, h - 0.36, 0.07, '#000000', 0.3); p.ring(cx, cy, 2.75, 0.07, P.line, 0.55); p.ring(cx, cy, 2.6, 0.16, '#000000', 0.45); for (let k = 0; k < 12; k++) { const t = (k + 0.5) / 12 * 2 * Math.PI; p.disc(cx + 2.25 * Math.cos(t), cy + 2.25 * Math.sin(t), 0.09, '#000000', 0.5); } p.line(cx - 4.9, cy, cx - 3.1, cy, 0.12, P.line, 0.5); for (const s of [-1, 1]) p.hazard(w - 2.3, cy + s * 2.2 - 0.14, 1.6, 0.28); } }));
    G.L('0', () => G.house({ x0: gx - 6.5, x1: gx + 7.8, y0: dy(gx + 7.8) - 0.3, y1: dy(gx - 6.5) + 0.16, w0: 4.2, w1: 4.12, f: 0.05, a: 0.05, ch: [2.3, 1.7], col: P.fit, top: P.fitDark, tex: false }));
    A.Anchor_MainGun = [gx, gy, 0];
    SEATS.push(seatRec('Anchor_MainGun', 'main_gun', A.Anchor_MainGun, '艏甲板上的折面长台炮座', { type: 'faceted_plinth', top_fore: 5.7, top_aft: 7.1, top_half_width: 3.4, corner_cut: [1.92, 1.39], height_above_deck: [+(gy - dy(gx - 6.2)).toFixed(3), +(gy - dy(gx + 7.5)).toFixed(3)] }, [[0, 0], [-3.5, 3.1], [-3.5, -3.1], [4.9, 3.1], [4.9, -3.1], [-5.4, 1.8], [-5.4, -1.8], [6.8, 1.8], [6.8, -1.8], [0, 3.1], [0, -3.1]], 1.234234, 'turret_F'));
    // 近防炮底座 ×4：01 左舷前、02 右舷前、03 左舷后、04 右舷后
    // /*REFIT12*/ 每座一个八边圆台：前一对在舰桥前的甲板两舷，后一对在机库顶前部两舷
    let n = 1; for (const [x, y, z, h, where] of [[50.6, dy(50.6), 5.9, 0.9, '舰桥前甲板'], [109.0, HG.roofY, 4.3, 0.7, '机库顶前部']]) for (const sg of [1, -1]) { const nm = 'Anchor_CIWS_0' + n++; G.at([x, y, sg * z], 0, () => BASE.seat(G, P, 1.7, 1.4, h)); A[nm] = [x, y + h, sg * z]; SEATS.push(seatRec(nm, 'ciws', A[nm], where + (sg > 0 ? '左舷' : '右舷') + '的八边圆台', { type: 'frustum', sides: 8, top_radius: 1.4, base_radius: 1.7, height_above_surface: h }, BASE.ring(1.15), 0, ['CIWS_FL', 'CIWS_FR', 'CIWS_RL', 'CIWS_RR'][n - 2])); }
    nets(G, P, NF.netX, 147.8, H.dz, 8.5, 148);
  });
  // /*R3*/ 舰岛：按已签的 concepts/r3（dynamo_s_r3_three_view.png / dynamo_s_r3_join_detail.png，生成器 concepts/r3/tools/gen_dynamo_s_r3.js）建。
  // 舰桥、后部垂发屋面、机库是同一个壳：两舷各一个斜面从舰岛前缘通到机库门，肩线（顶沿）一条直线；前倾面从甲板到桥冠顶是同一个面；
  // 桥冠坐在肩线上，后端不立墙，沿一道长尾坡落到肩线并向中线收窄。站位 A–E 和各高度、半宽与签稿生成器的 R3 表逐项相同（build_ships.js 会核对）。
  // /*BAY r2*/ Core 0.0.32：6.8 m 净高的机库让整条肩线升到 ys ≈ 19.04（原签稿 17.73）。/*BAY r3*/ 0.0.33：23 m 进深的机库再把垂发模块推到 90.5（原 99.6），
  // 桥冠升到 23.2（原 21.3）、后端 C 前移到 72、尾坡脚 D 收到 83（原 91）。这些（及由它们推出的 B）是有意改动，列在 REVISED 里。
  // /*BAY r3*/ 0.0.33：机库进深 23.0 m（原版米）让净空盒前沿到 x ≈ 98.7，内室前端壁 97.9。垂发模块（围框 14 m）整块挪到 90.5（83.5–97.5），
  // 完全在机库前端壁之前；桥冠后端 C 前移到 72、冠顶升到 23.2，尾坡 D 收到 83.0，坡脚在垂发围框前沿之前 0.5 m（D ≤ vls − 7.3，与任何垂发格零重叠）。
  const R3 = { A: 53, run: 8.0, C: 72, D: 83.0, yc: 23.2, wc: 5.0, tailW: 2.6, vls: 90.5, cf: [4.5, 3.0] };
  const REVISED = { ys: '0.0.32 机库净高 6.8 m（原版米）：肩线 = 机库屋面升高', yc: '0.0.33 桥冠升到 23.2（冠高约 4.2 m），更高的驱逐舰桥冠', vls: '0.0.33 垂发前移到 90.5：整块在 23 m 机库净空与内室前端壁之前', C: '0.0.33 桥冠后端前移 2 m，给缩短的尾坡让位', D: '0.0.33 尾坡脚收到 83.0，落在垂发围框前沿（vls − 7）之前，零重叠', B: '由 ys / yc 推出' };
  if (!(R3.D <= R3.vls - 7.3)) throw new Error('Dynamo-S 尾坡脚 D ' + R3.D + ' 压到垂发围框前沿 ' + (R3.vls - 6.75));
  G.part('superstructure', () => {
    YV = HG.roofY;
    const hs = HG.house, y0 = hs.y0, ys = HG.roofY, k1 = hs.w1 / hs.w0, cf1 = [R3.cf[0] * k1, R3.cf[1] * k1], k2 = R3.wc / hs.w1, slope = R3.run / (ys - y0), xB = R3.A + R3.run + slope * (R3.yc - ys);
    R3.B = xB; R3.E = HG.x1; R3.y0 = y0; R3.ys = ys; R3.w0 = hs.w0; R3.ws = hs.w1;
    // 贴图：肩线带画在壁面贴图的上沿（各面都画，绕前端连成一圈）；侧壁另有舱门、卷帘、识别块；前倾面有一块阵面
    const stripe = (p, w) => { p.rect(0, 0.3, w, 0.55, P.sensor); p.rect(0, 0.85, w, 0.05, '#000000', 0.35); };
    const doorT=.2/(ys-y0), xa=R3.A+R3.cf[0]+doorT*(R3.run+cf1[0]-R3.cf[0]);
    const xe=HG.x1-hs.ch[0]-doorT*(hs.a+hs.ch[0]*(k1-1));
    const slots = [.125, (75.5-xa)/(xe-xa), .625, .875];
    const sideDraw = port => (p,w,h,face) => {
      stripe(p,w);
      for(const u of slots) ultra.doorStencil(p,w,h,face,port?u:1-u);
      p.rect(w*(port?.51:.49)-.75,h-4,1.5,1,P.id);
      for(const q of [.3,.52,.86]) p.rect(w*q-.6,5.2,1.2,.4,'#000000',.42);
    };
    let body, crown;
    const frontDraw = (p, w, h) => { stripe(p, w); p.rect(w * 0.14, h * 0.22, w * 0.72, h * 0.2, P.sensor); p.frame(w * 0.14, h * 0.22, w * 0.72, h * 0.2, 0.06, '#000000', 0.4); };
    const roofDraw = (p, w, h) => { const xa = R3.A + R3.run; for (let x = 1.2; x < w; x += 2.8) for (let z = 0.95; z < h; z += 2.8) p.rect(x - 0.1, z - 0.1, 0.2, 0.2, '#FFFFFF', 0.1); for (const z of [0.45, h - 0.65]) p.line(R3.D - xa + 0.6, z + 0.1, w - 0.6, z + 0.1, 0.2, P.line, 0.45); const v = R3.vls - xa; p.rect(v - 6.75, h / 2 - 3.35, 13.5, 6.7, '#000000', 0.22); p.frame(v - 6.95, h / 2 - 3.55, 13.9, 7.1, 0.14, P.id, 0.85); };
    G.keep(() => {
      // 下层主体（含机库）：后壁（面 4）由 hangarBay 补成带真门洞的壁、门框和内室，尺寸和位置与上一版相同
      const B1 = ring8(R3.A, HG.x1, hs.w0, R3.cf, hs.ch, y0), T1 = ring8(R3.A + R3.run, HG.x1 - hs.a, hs.w1, cf1, [hs.ch[0] * k1, hs.ch[1] * k1], ys);
      body = G.house({ B: B1, T: T1, x0: R3.A, x1: HG.x1, y0, y1: ys, w0: hs.w0, w1: hs.w1, f: R3.run, a: hs.a, col: P.upper, top: P.roof, rh: 2.0, omit: [4], draw: { 0: frontDraw, 1: stripe, 7: stripe, 2: sideDraw(true), 6: sideDraw(false) }, roofDraw });
      hangarBay(G, P, body, HG, ['IBIS', 'IBIS']);
      // 上层桥冠：底环就是主体顶环的前段，前倾面与主体前倾面共面；侧壁从肩线起内收到 wc；后端（面 4）不做，接尾坡
      const B2 = ring8(R3.A + R3.run, R3.C, hs.w1, cf1, [0, 0], ys), T2 = ring8(xB, R3.C, R3.wc, [cf1[0] * k2, cf1[1] * k2], [0, 0], R3.yc);
      crown = G.house({ B: B2, T: T2, x0: R3.A + R3.run, x1: R3.C + 6, y0: ys, y1: R3.yc, w0: hs.w1, w1: R3.wc, f: xB - R3.A - R3.run, a: 0, col: P.upper, top: P.roof, rh: 1.8, omit: [4], roofDraw: (p, w, h) => { p.frame(0.5, 0.5, w - 1.0, h - 1.0, 0.1, '#000000', 0.28); p.rect(w * 0.45, h / 2 - 1.6, w * 0.42, 3.2, '#000000', 0.2); } });
      G.belt(crown, 0.26, 0.56, P.glass, 'steel', [7, 0, 1, 2, 6]); G.belt(crown, 0.86, 0.99, P.id, 'paint', [7, 0, 1, 2, 6]);
      // 尾坡：坡面一块 + 两块三角侧面。识别红带沿坡沿收到尾尖、阵面板跟着三角面走，都画在三角面的贴图里
      const Ab = sg => [R3.C, ys, sg * hs.w1], At = sg => [R3.C, R3.yc, sg * R3.wc], Cq = sg => [R3.D, ys, sg * R3.tailW], ref = [(R3.C + R3.D) / 2, ys - 3, 0];
      const lenR = dist(At(1), Cq(1)), lenF = dist(Ab(1), Cq(1)), hF = dist(Ab(1), At(1));
      G.unit(() => G.orient(ref, () => {
        G.tquad(At(1), At(-1), Cq(-1), Cq(1), 2 * R3.wc, lenR, P.roof, (p, w, h) => { ultra.soot(p,w*.3,h*.43,true); ultra.soot(p,w*.7,h*.43,true); p.frame(0.5, 0.4, w - 1.0, h - 0.8, 0.1, '#000000', 0.28); for (let y = 2.4; y < h - 1; y += 2.4) p.rect(0.8, y, w - 1.6, 0.06, '#000000', 0.3); }, { ppm: 26, loose: true, strips: 4, key: 'r3ramp' });
        const mf = { tex: G.tex(lenF, hF, P.upper, (p, w, h) => { p.plating(733, 1.6); p.poly([[0, 0.05 * h], [0, 0.2 * h], [w * 0.97, h * 0.985], [w * 0.985, h * 0.94]], P.id); p.poly([[w * 0.06, h * 0.44], [w * 0.4, h * 0.62], [w * 0.4, h * 0.86], [w * 0.06, h * 0.8]], P.sensor); p.frame(0, 0, w, h, 0.04, '#000000', 0.2); }, { ppm: 30, key: 'r3flank' }) }, e = 0.002;
        for (const sg of [-1, 1]) G.tri(Ab(sg), At(sg), Cq(sg), mf, [[e, 1 - e], [e, e], [1 - e, 1 - e]]);
      }));
    });
    ultra.door3d(ctx,body,slots);
    ultra.bridge(ctx,crown);
    ultra.flanks(ctx,body);
    ultra.exhaust(ctx,R3);
    ultra.mastFarm(ctx,null,R3);
    const fc = G.house({ x0: HG.x1 - 8.8, x1: HG.x1 - 4.4, y0: HG.roofY, y1: HG.roofY + 1.9, w0: 2.0, w1: 1.7, f: 0.5, a: 0.9, ch: [0.5, 0.5], col: P.upper, top: P.roof, tex: false }); G.belt(fc, 0.42, 0.8, P.glass, 'steel', [2, 3, 4, 5, 6]);
    ultra.flight(ctx,fc);
    ultra.upperDetails(ctx);
  });
  // 屋面（垂发屋面与机库屋面是同一块）：嵌进屋面的 AShM-300T 模块、器材箱；舰岛侧壁脚下的 324 槽；机库顶两座 ATR-10 Palisade 发射架
  // /*BAY r3*/ 垂发井（围框 x ±7.0，井底在屋面下 1.54 m，低于机库内室顶）必须整块在机库内室前端壁与净空盒之前
  const LAYOUT = { note: '生成坐标 x（自艏向艉，米）：尾坡脚 D、垂发围框前后沿、机库内室前端壁、净空盒前沿', tail_foot_D: R3.D, vls_center: R3.vls, vls_fore_edge: R3.vls - 6.75, vls_aft_edge: R3.vls + 6.75, hangar_interior_front: +HG.xb.toFixed(4), hangar_bay_front: +HG.bay.x0.toFixed(4),
    tail_to_vls_clear: +(R3.vls - 6.75 - R3.D).toFixed(4), vls_to_interior_clear: +(HG.xb - R3.vls - 6.75).toFixed(4), vls_to_bay_clear: +(HG.bay.x0 - R3.vls - 6.75).toFixed(4) };
  if (LAYOUT.tail_to_vls_clear < 0.3 || LAYOUT.vls_to_interior_clear < 0.2 || LAYOUT.vls_to_bay_clear < 0.2) throw new Error('Dynamo-S 舰岛排布冲突: ' + JSON.stringify(LAYOUT));
  fit(G, P, 'fit_vls_ashm300t', 'vlst', () => G.at([R3.vls, YV - 1.14, 0], 0, () => FIT.vlsT(G, P)));
  for (const sg of [-1, 1]) {
    fit(G, P, 'fit_slot324', 'slot', () => G.at([82, 8.75, sg * (R3.w0 - (R3.w0 - R3.ws) * (8.75 - R3.y0) / (R3.ys - R3.y0) - 0.04)], sg > 0 ? 0 : 180, () => FIT.slot324(G, P), Math.atan((R3.w0 - R3.ws) / (R3.ys - R3.y0)) / D2R));
    fit(G, P, 'fit_lockers', 'nm2', () => G.at([94.4, YV, sg * 6.5], sg > 0 ? 0 : 180, () => FIT.locker(G, P, 'nm2')));
    fit(G, P, 'fit_lockers', 'md6', () => G.at([104.8, YV, sg * 6.5], sg > 0 ? 0 : 180, () => FIT.locker(G, P, 'md6')));
    fit(G, P, 'fit_atr10', 'atr', () => G.at([HG.x1 - 3.4, HG.roofY, sg * 4.9], sg * 108, () => FIT.atrRack(G, P)));
  }
  fit(G, P, 'fit_tow_doors', 'arr', () => G.at([150, 2.5, 5.2], 90, () => FIT.arrayPort(G, P)));
  fit(G, P, 'fit_tow_doors', 'td1', () => G.at([150, 2.5, -5.2], 90, () => FIT.td1Port(G, P)));
  Object.assign(A, { Anchor_Bow: [9.5, 9.2, 0], Anchor_Stern: [148, 8.5, 0], Anchor_DeckLanding: [NF.landX, NF.landY, 0], Anchor_HangarDoor: [NF.doorX, NF.sillY, 0], Anchor_MountSeatPlanes: [L / 2, 0, 0] });
  // /*REFIT12b*/ 顶线测量表（生成坐标 [x, z, 期望高, 说明]）：QA 在三档 FBX 上逐点向下打射线量实际高度
  ROOF = { reference: 'hangar_roof', hangar_roof_y: HG.roofY, aft_house_roof_y: YV, vls_coaming_top_y: +(YV + 0.06).toFixed(4), vls_lid_top_y: +(YV + 0.2).toFixed(4), vls_ridge_top_y: +(YV + 0.52).toFixed(4),
    points: [['hangar_roof', 112, 6.0], ['hangar_roof', 112, -6.0], ['hangar_roof', 116.5, 0], ['aft_house_roof', R3.D + 0.3, 0], ['aft_house_roof', 86, 6.5], ['aft_house_roof', 86, -6.5], ['aft_house_roof', R3.vls, 5.5], ['aft_house_roof', R3.vls, -5.5], ['aft_house_roof', 104.0, 0], ['vls_coaming_top', R3.vls, 2.75], ['vls_coaming_top', R3.vls, -2.75], ['vls_lid_top', R3.vls - 5.425, 1.37], ['vls_lid_top', R3.vls + 5.425, -1.37]] };
  // /*R3*/ 签稿轮廓的关键顶点（生成坐标）：QA 在三档 FBX 里逐点找顶点，核对棱线落在签稿位置
  const kp = (n, x, y, z) => [[n + '_port', x, y, z], [n + '_stbd', x, y, -z]], k1r = R3.ws / R3.w0, k2r = R3.wc / R3.ws;
  const PROFILE = { source: 'concepts/r3/tools/gen_dynamo_s_r3.js', revised: REVISED, constants: { A: R3.A, B: +R3.B.toFixed(2), C: R3.C, D: R3.D, E: +R3.E.toFixed(1), y0: R3.y0, ys: +R3.ys.toFixed(2), yc: R3.yc, w0: R3.w0, ws: R3.ws, wc: R3.wc, tailW: R3.tailW, vls: R3.vls },
    points: [...kp('A_front_foot', R3.A, R3.y0, R3.w0 - R3.cf[1]), ...kp('A_side_foot', R3.A + R3.cf[0], R3.y0, R3.w0), ...kp('shoulder_front', R3.A + R3.run, R3.ys, R3.ws - R3.cf[1] * k1r), ...kp('shoulder_corner', R3.A + R3.run + R3.cf[0] * k1r, R3.ys, R3.ws), ...kp('B_crown_top_front', R3.B, R3.yc, R3.wc - R3.cf[1] * k1r * k2r), ...kp('crown_top_corner', R3.B + R3.cf[0] * k1r * k2r, R3.yc, R3.wc), ...kp('C_crown_top_aft', R3.C, R3.yc, R3.wc), ...kp('C_shoulder', R3.C, R3.ys, R3.ws), ...kp('D_tail_tip', R3.D, R3.ys, R3.tailW), ...kp('E_shoulder_aft', HG.x1 - HG.house.a - HG.house.ch[0] * k1r, R3.ys, R3.ws), ...kp('E_foot_aft', HG.x1 - HG.house.ch[0], R3.y0, R3.w0)],
    edges: [['foot_line', 'A_side_foot', 'E_foot_aft'], ['shoulder_line', 'shoulder_corner', 'E_shoulder_aft'], ['front_rake_lower', 'A_front_foot', 'shoulder_front'], ['front_rake_upper', 'shoulder_front', 'B_crown_top_front'], ['front_chamfer_lower', 'A_side_foot', 'shoulder_corner'], ['crown_top_edge', 'crown_top_corner', 'C_crown_top_aft'], ['crown_aft_edge', 'C_shoulder', 'C_crown_top_aft'], ['tail_ramp_edge', 'C_crown_top_aft', 'D_tail_tip'], ['tail_foot_edge', 'C_shoulder', 'D_tail_tip']] };
  ultra.verifyDetails(ctx,A,ROOF);
  nativeVerify(G, NF, A);
  return { G, P, L, roofline: ROOF, profile: PROFILE, layout: LAYOUT, id: 'ut_dynamos', name: 'Dynamo-S', faction: 'PALA', anchors: A, native: NF, hangar: HG, seats: SEATS,
    kit: [['slot324', 'slot', g => FIT.slot324(g, P)], ['vls_ashm300t', 'vlst', g => FIT.vlsT(g, P)], ['array_port', 'arr', g => FIT.arrayPort(g, P)], ['td1_port', 'td1', g => FIT.td1Port(g, P)], ['locker_md6', 'md6', g => FIT.locker(g, P, 'md6')], ['locker_nm2', 'nm2', g => FIT.locker(g, P, 'nm2')], ['atr10', 'atr', g => FIT.atrRack(g, P)]] };
}

module.exports = { buildFathom, buildDynamoS, Geo, FIN, PAL, NATIVE, nativeFit, hangarPlan };
