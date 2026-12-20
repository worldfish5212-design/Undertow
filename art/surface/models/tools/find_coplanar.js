// Undertow · 排查用：列出 build/<id>.json 某档 LOD 里共面重叠的三角对（同向 = 闪烁，反向 = 背靠背）
// node tools/find_coplanar.js ut_fathom 0 [网格名片段]
'use strict';
const path = require('path');
const [id, lod = '0', pick = ''] = process.argv.slice(2);
const d = require(path.resolve(__dirname, '..', 'build', id + '.json'));
const sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]], cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]], dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const T = [];
for (const M of d.lods[+lod].meshes) { if (pick && !M.name.includes(pick)) continue; for (let i = 0; i < M.tris.length; i += 3) { const p = [0, 1, 2].map(k => M.verts.slice(M.tris[i + k] * 3, M.tris[i + k] * 3 + 3)), n = cross(sub(p[1], p[0]), sub(p[2], p[0])), l = Math.hypot(...n); T.push({ m: M.name, p, n: n.map(v => v / l), c: [0, 1, 2].map(k => (p[0][k] + p[1][k] + p[2][k]) / 3), mat: M.slots[M.mat[i / 3]] }); } }
const inside = (q, t) => { for (let k = 0; k < 3; k++) { const a = t.p[k], b = t.p[(k + 1) % 3]; if (dot(cross(sub(b, a), sub(q, a)), t.n) < -1e-9) return false; } return true; };
const out = new Map();
for (let i = 0; i < T.length; i++) for (let j = 0; j < T.length; j++) { if (i === j) continue; const a = T[i], b = T[j], dd = dot(a.n, b.n); if (Math.abs(dd) < 0.999) continue; if (Math.abs(dot(sub(a.c, b.p[0]), b.n)) > 1e-3) continue; if (!inside(a.c, b)) continue; const k = `${dd > 0 ? '同向' : '反向'} ${a.m.replace(id + '_', '')} 法线 ${a.n.map(v => v.toFixed(2))} 位置(Unity) ${[-a.c[0], a.c[1], a.c[2]]/* build 是 FBX 右手 Y-up，X 取反即 Unity */.map(v => v.toFixed(2))}`; out.set(k, (out.get(k) || 0) + 1); }
for (const [k, v] of out) console.log(v, k);
console.log('共', [...out.values()].reduce((s, v) => s + v, 0));
