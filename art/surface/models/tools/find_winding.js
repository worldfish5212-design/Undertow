// Undertow · 排查用：列出 build/<id>.json 某档 LOD 里被两个以上面同向走过的边（绕序不一致 / 三面共边）
// node tools/find_winding.js ut_fathom 0
'use strict';
const path = require('path');
const [id, lod = '0'] = process.argv.slice(2);
const d = require(path.resolve(__dirname, '..', 'build', id + '.json'));
let total = 0;
for (const M of d.lods[+lod].meshes) {
  const dir = new Map(), V = i => M.verts.slice(i * 3, i * 3 + 3), U = p => [-p[0], p[1], p[2]].map(v => v.toFixed(3)).join(', ');
  for (let i = 0; i < M.tris.length; i += 3) for (let k = 0; k < 3; k++) { const a = M.tris[i + k], b = M.tris[i + (k + 1) % 3], key = a + '>' + b; (dir.get(key) || dir.set(key, []).get(key)).push(i / 3); }
  for (const [key, faces] of dir) if (faces.length > 1) { total++; const [a, b] = key.split('>').map(Number), rev = dir.get(b + '>' + a) || []; console.log(`${M.name}: 边 (${U(V(a))}) → (${U(V(b))}) [Unity]，同向面 ${faces.length} 个、反向面 ${rev.length} 个`); for (const f of [...faces, ...rev]) { const p = [0, 1, 2].map(k => V(M.tris[f * 3 + k])), e1 = p[1].map((v, k) => v - p[0][k]), e2 = p[2].map((v, k) => v - p[0][k]), n = [e1[1] * e2[2] - e1[2] * e2[1], e1[2] * e2[0] - e1[0] * e2[2], e1[0] * e2[1] - e1[1] * e2[0]], l = Math.hypot(...n); console.log(`    面 ${f} 法线(Unity) ${[-n[0] / l, n[1] / l, n[2] / l].map(v => v.toFixed(2))} 材质 ${M.slots[M.mat[f]]}`); } }
}
console.log('共', total);
