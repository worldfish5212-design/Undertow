// Undertow · 水面舰艇正式模型生成器（第 1 步，Node，无第三方依赖）
// node tools/build_ships.js
// 读 ship_geometry.js 的两艘舰，输出：
//   build/<id>.json            三档 LOD 的分部件网格（Blender 坐标）、材质表、挂点、安装件单件
//   out/<id>/<id>_albedo.png   颜色图集（sRGB）
//   out/<id>/<id>_mask.png     R=金属度 G=1 B=0 A=光滑度（线性）
//   out/manifest.json          顶层 ships 数组，Unity 根局部坐标
// 轴向：生成坐标 x 艏→艉、y 上、z 左舷。
//   Unity (X,Y,Z) = (-z, y, L/2-x)：向前 +Z、向上 +Y、右舷 +X，水线 Y=0，Z=0 在舰长中点。
//   build 里整舰网格和挂点用 FBX 的右手 Y-up 坐标 (z, y, L/2-x)（Unity 导入时把 X 取反）；安装件单件用 Blender 的 Z-up (z, x, y)。
'use strict';
const fs = require('fs'), path = require('path');
const { Canvas } = require('../../../stores/concepts/r3/tools/r3_engine.js');
const { buildFathom, buildDynamoS, Geo } = require('./ship_geometry.js');
const ROOT = path.resolve(__dirname, '..');
const r4 = v => Math.round(v * 1e4) / 1e4;

// 质感 → [金属度, 光滑度]（索引同 ship_geometry 的 FIN）
const FINMS = [[0, 0.32], [0, 0.12], [0, 0.08], [0.9, 0.62], [1, 0.65], [1, 0.55], [0.8, 0.45]];
// 自动减面：零件包围盒对角线小于阈值（米）的，在该档丢掉
const LOD_MIN = [0, 1.25, 4.2];
const PART_ORDER = ['hull', 'superstructure', 'deck_gear', 'fit_slot324', 'fit_vls_rdt22', 'fit_vls_ashm300t', 'fit_tow_doors', 'fit_lockers', 'fit_atr10'];
const PART_NOTE = { hull: '舰体、甲板、声呐罩、桨舵', superstructure: '舰桥、桅、烟囱、机库', deck_gear: '原版武器的支撑台（主炮座、近防炮座）、原版垂发区平台、挡浪板、飞行甲板舰缘网', fit_slot324: '324 舰载安装槽（两舷各一）', fit_vls_rdt22: 'RDT-22 垂发盖组', fit_vls_ashm300t: 'AShM-300T 垂发盖组', fit_tow_doors: '拖曳设备门', fit_lockers: '器材箱 MD-6 / NM-2', fit_atr10: 'ATR-10 Palisade 反鱼雷拦截火箭发射架（两座）' };

// 已签概念稿的轮廓常量：从签稿生成器源码里读 R3 表，与正式模型用的数逐项比较（差 > 0.05 就报错，不出文件）
function signedProfile(pf, L) {
  const src = fs.readFileSync(path.resolve(ROOT, '..', pf.source), 'utf8'), m = src.match(/const R3 = \{([^}]*)\}/); if (!m) throw new Error('签稿生成器里找不到 R3 表');
  const signed = {}; for (const kv of m[1].split(',')) { const [k, v] = kv.split(':').map(t => t.trim()); signed[k] = parseFloat(v); }
  // /*BAY r2*/ revised 里列出的是有意改动的常量（理由写在值里），不参与“差 > 0.05 就报错”，但照样记进清单
  const revised = pf.revised || {}, kept = Object.keys(pf.constants).filter(k => !(k in revised));
  // /*BAY r3*/ 尾坡脚必须落在垂发围框（vls ± 7.0）前沿之前：D ≤ vls − 7.3（QA 用 vls − 7.1 复核）
  if (!(pf.constants.D <= pf.constants.vls - 7.3)) throw new Error('尾坡脚 D ' + pf.constants.D + ' 压到垂发围框前沿 ' + (pf.constants.vls - 7.0));
  const diff = kept.filter(k => !(Math.abs(signed[k] - pf.constants[k]) <= 0.05)); if (diff.length) throw new Error('正式模型的舰岛轮廓与已签 r3 不一致: ' + diff.map(k => k + ' 签稿 ' + signed[k] + ' / 模型 ' + pf.constants[k]).join('，'));
  return { concept: 'art/surface/concepts/r3/dynamo_s_r3_three_view.png', generator: 'art/surface/' + pf.source, note: '舰岛轮廓常量（概念稿坐标：x 自艏向艉、y 上、半宽）除 revised 所列外与签稿生成器的 R3 表逐项一致；points 是这些棱线的端点，Unity 根局部坐标，三档 LOD 里都有对应顶点', constants_signed: signed, constants_model: pf.constants, revised, max_abs_diff: Math.max(...kept.map(k => Math.abs(signed[k] - pf.constants[k]))),
    revised_diff: Object.fromEntries(Object.keys(revised).map(k => [k, +(pf.constants[k] - signed[k]).toFixed(3)])),
    points: pf.points.map(([name, x, y, z]) => ({ name, position: [r4(-z) + 0, r4(y), r4(L / 2 - x)] })),
    edges: pf.edges.flatMap(([name, p, q]) => ['_port', '_stbd'].map(sd => ({ name: name + sd, from: p + sd, to: q + sd }))) };
}
function buildShip(make) {
  const cache = new Map(), S = make(cache), { G, P, L, id } = S;
  // 安装件单件（只进 .blend 的 KIT 集合），和舰上的共用贴图
  const kit = S.kit.map(([name, key, fn]) => { const g = new Geo(cache); g.keyed(key + ':' + P.name, () => fn(g)); return { name, tris: g.t.filter(t => t.mask === null || t.mask.includes('0')) }; });
  const inLod = (t, l) => (t.mask === null || t.mask.includes(String(l))) && (l === 0 || t.force || t.size >= LOD_MIN[l]);

  // ── 材质：一张图集材质（贴图面 + 油漆纯色面）+ 非油漆质感的纯色材质 ──
  // A solid slot has one base colour. Route secondary alloys and acoustic
  // window panels through their own atlas swatches instead of tinting them all alike.
  const solidName = ({mat:m}) => {
    if (m.tex || m.finName === 'paint') return null;
    if (m.hex === P.glass) return 'glass';
    if (m.hex === P.sensor) return 'sensor';
    return ({'#80858A':'steel','#8E7448':'bronze','#1B1C1E':'rubber','#3A3C3F':'darksteel'})[m.hex] || null;
  };
  const mats = [{ name: id + '_atlas', rgba: [1, 1, 1, 1], atlas: true }], matIdx = new Map([[null, 0]]);
  const SOLID = { glass: [0.55, 0.86], steel: FINMS[3], bronze: FINMS[5], rubber: FINMS[1], sensor: FINMS[6], darksteel: FINMS[6] };
  const lin = c => +(c / 255).toFixed(4);
  const all = [...G.t, ...kit.flatMap(k => k.tris)];
  for (const t of all) { const s = solidName(t); t.sm = s; if (s && !matIdx.has(s)) { matIdx.set(s, mats.length); mats.push({ name: id + '_' + s, rgba: [...t.mat.color.map(lin), 1], atlas: false, metallic: SOLID[s][0], smoothness: SOLID[s][1] }); } }

  // ── 图集：贴图 + 纯色色块，按高度排架 ──
  const W = 4096, PAD = 4, SW = 16, items = [], texSet = new Set(), swKey = new Map();
  for (const t of all) { if (t.mat.tex) { if (!texSet.has(t.mat.tex)) { texSet.add(t.mat.tex); items.push({ w: t.mat.tex.w, h: t.mat.tex.h, tex: t.mat.tex }); } } else { const k = t.mat.hex + ':' + t.mat.fin; if (!swKey.has(k)) { const it = { w: SW, h: SW, col: t.mat.color, fin: t.mat.fin }; swKey.set(k, it); items.push(it); } } }
  items.sort((a, b) => b.h - a.h || b.w - a.w);
  let x = 0, y = 0, sh = 0; for (const it of items) { const w = it.w + 2 * PAD, h = it.h + 2 * PAD; if (w > W) throw new Error('贴图比图集宽: ' + it.w); if (x + w > W) { x = 0; y += sh; sh = 0; } it.x = x + PAD; it.y = y + PAD; x += w; sh = Math.max(sh, h); }
  const used = y + sh; let H = 512; while (H < used) H *= 2;
  if (H>4096) throw Error(id + ' exceeds 4K atlas height: ' + used);
  const alb = new Canvas(W, H, [0x60, 0x66, 0x6a]), mask = new Canvas(W, H, [0, 255, 0]);
  for (let i = 0; i < W * H; i++) mask.d[i * 4 + 3] = Math.round(FINMS[0][1] * 255);
  for (const it of items) {
    for (let j = -PAD; j < it.h + PAD; j++) for (let i = -PAD; i < it.w + PAD; i++) {
      const o = ((it.y + j) * W + it.x + i) * 4; let c, finish=it.fin;
      if (it.tex) { const sx = Math.min(it.w - 1, Math.max(0, i)), sy = Math.min(it.h - 1, Math.max(0, j)), s = (sy * it.w + sx) * 4, d = it.tex.cv.d; finish=it.tex.fin[s / 4]; c = [d[s], d[s + 1], d[s + 2]]; } else c = it.col;
      const [metallic,smoothness]=FINMS[finish], R=Math.round(metallic*255), Asm=Math.round(smoothness*255);
      alb.d[o] = c[0]; alb.d[o + 1] = c[1]; alb.d[o + 2] = c[2]; alb.d[o + 3] = 255; mask.d[o] = R; mask.d[o + 1] = 255; mask.d[o + 2] = 0; mask.d[o + 3] = Asm;
    }
    if (it.tex) it.tex.at = it;
  }
  const outDir = path.join(ROOT, 'out', id); fs.mkdirSync(outDir, { recursive: true });
  alb.save(path.join(outDir, id + '_albedo.png')); mask.save(path.join(outDir, id + '_mask.png'));

  // ── 每个三角的图集 UV（v 向上）──
  const sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]], cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]], len = a => Math.hypot(a[0], a[1], a[2]);
  const uvOf = t => {
    if (t.mat.tex) { const it = t.mat.tex.at; return t.uv.map(q => [(it.x + q[0] * it.w) / W, 1 - (it.y + q[1] * it.h) / H]); }
    // 纯色面：把三角按自身形状缩进色块里，UV 不退化
    const it = swKey.get(t.mat.hex + ':' + t.mat.fin), [a, b, c] = t.p, e1 = sub(b, a), e2 = sub(c, a), l1 = len(e1) || 1, ux = e1.map(v => v / l1), n = cross(e1, e2), vy = cross(n, ux), lv = len(vy) || 1, q = [[0, 0], [l1, 0], [e2[0] * ux[0] + e2[1] * ux[1] + e2[2] * ux[2], (e2[0] * vy[0] + e2[1] * vy[1] + e2[2] * vy[2]) / lv]];
    const x0 = Math.min(...q.map(v => v[0])), x1 = Math.max(...q.map(v => v[0])), y1 = Math.max(...q.map(v => v[1])), s = (SW - 4) / Math.max(x1 - x0, y1, 1e-6);
    return q.map(v => [(it.x + 2 + (v[0] - x0) * s) / W, 1 - (it.y + 2 + v[1] * s) / H]);
  };
  // ── 网格：按零件焊点（零件之间不焊，各自是独立壳）──
  const toB = p => [r4(p[2]), r4(p[1]), r4(L / 2 - p[0])], kitB = p => [r4(p[2]), r4(p[0]), r4(p[1])];
  const mesh = (name, tris, map) => {
    const verts = [], vi = new Map(), faces = [], uv = [], mi = [], slots = [], slotOf = new Map(); let dropped = 0;
    for (const t of tris) {
      const P3 = t.p.map(map), e1 = sub(P3[1], P3[0]), e2 = sub(P3[2], P3[0]); if (len(cross(e1, e2)) < 2e-6) { dropped++; continue; }
      const f = P3.map(p => { const k = (t.u || 0) + '|' + p.join(','); let i = vi.get(k); if (i === undefined) { i = verts.length / 3; vi.set(k, i); verts.push(...p); } return i; });
      if (f[0] === f[1] || f[1] === f[2] || f[0] === f[2]) { dropped++; continue; }
      const m = matIdx.get(t.sm); if (!slotOf.has(m)) { slotOf.set(m, slots.length); slots.push(mats[m].name); }
      faces.push(...f); mi.push(slotOf.get(m)); for (const q of uvOf(t)) uv.push(+q[0].toFixed(6), +q[1].toFixed(6));
    }
    return { name, verts, tris: faces, uv, mat: mi, slots, n: mi.length, dropped };
  };
  const lods = [0, 1, 2].map(l => {
    const sel = G.t.filter(t => inLod(t, l)), node = `${id}_LOD${l}`;
    const parts = l === 2 ? [mesh(node + '_ship', sel, toB)] : PART_ORDER.filter(p => sel.some(t => t.part === p)).map(p => mesh(`${node}_${p}`, sel.filter(t => t.part === p), toB));
    return { node, meshes: parts, tris: parts.reduce((s, m) => s + m.n, 0) };
  });
  const kitOut = kit.map(k => mesh(`KIT_${id}_${k.name}`, k.tris, kitB));
  // ── 包围盒、挂点（Unity 根局部坐标）──
  const toU = p => [r4(-p[2]), r4(p[1]), r4(L / 2 - p[0])], lo = [1e9, 1e9, 1e9], hi = [-1e9, -1e9, -1e9];
  for (const t of G.t) if (inLod(t, 0)) for (const p of t.p) { const u = toU(p); for (let k = 0; k < 3; k++) { lo[k] = Math.min(lo[k], u[k]); hi[k] = Math.max(hi[k], u[k]); } }
  const order = ['Anchor_Bow', 'Anchor_Stern', 'Anchor_DeckLanding', 'Anchor_HangarDoor', 'Anchor_MainGun', 'Anchor_CIWS_01', 'Anchor_CIWS_02', 'Anchor_CIWS_03', 'Anchor_CIWS_04', 'Anchor_RadarSpin', 'Anchor_MountSeatPlanes'].filter(n => S.anchors[n]);
  const z0 = v => v.map(c => c + 0), sockets = order.map(n => ({ name: n, position: z0(toU(S.anchors[n])) })), anchorsB = order.map(n => ({ name: n, position: z0(toB(S.anchors[n])) }));
  // 座面表（Unity 根局部坐标）：plane_y = 支撑台顶面高 = 挂点 y；flat_samples 是顶面上保证为平面的点的 [X, Z]，QA 在三档 LOD 上逐点核对
  const mount_seats = S.seats.map(q => { const u = toU(q.pos); return { socket: q.anchor, kind: q.kind, position: z0(u), plane_y: u[1], plane_normal: [0, 1, 0], support: q.support, support_part: 'deck_gear', in_lods: [0, 1, 2], shape: q.shape,
    flat_samples: q.samples.map(([dx, dz]) => [r4(u[0] - dz) + 0, r4(u[2] - dx) + 0]), native_mount: q.native, native_pivot_above_plane: q.rise }; });
  fs.mkdirSync(path.join(ROOT, 'build'), { recursive: true });
  fs.writeFileSync(path.join(ROOT, 'build', id + '.json'), JSON.stringify({ id, albedo: `out/${id}/${id}_albedo.png`, mask: `out/${id}/${id}_mask.png`, materials: mats, lods, anchors: anchorsB, kit: kitOut, halfLength: L / 2 }));
  const partsOf = l => lods[l].meshes.map(m => ({ mesh: m.name, tris: m.n, materials: m.slots }));
  console.log(`${id}: LOD ${lods.map(l => l.tris).join(' / ')} 三角；图集 ${W}×${H}（用到 ${used} 行，${items.length} 块）；材质 ${mats.length}；退化丢弃 ${lods.map(l => l.meshes.reduce((s, m) => s + m.dropped, 0)).join('/')}`);
  return {
    id, name: S.name, faction: S.faction,
    fbx: `${id}/${id}.fbx`, textures: { albedo: `${id}/${id}_albedo.png`, mask: `${id}/${id}_mask.png`, size: [W, H], mask_channels: 'R=金属度 G=1 B=0 A=光滑度' },
    lods: lods.map(l => ({ node: l.node, tris: l.tris })),
    bounds: { min: lo, max: hi },
    sockets,
    mount_seats,
    ...(S.profile ? { signed_profile: signedProfile(S.profile, L) } : {}),
    hangar_bay: (() => { const H = S.hangar, B = H.bay, N = S.native; return { note: '/*BAY r2*/ 净空机库盒：Unity 根局部坐标（模型米）；native_* 是原版（游戏舰体）米，与 Core SurfaceHullSkin.HangarBayDimensions 相同', min: [r4(-B.hw), r4(B.y0), r4(L / 2 - B.x1)], max: [r4(B.hw), r4(B.y1), r4(L / 2 - B.x0)],
      native_half_width: r4(B.hw * N.sx), native_height: r4((B.y1 - H.sill) * N.sy), native_depth: r4((B.x1 - B.x0) * N.sz), mouth_half_width: r4(H.hw), mouth_top_y: r4(H.top), interior_half_width: r4(H.rw), interior_ceiling_y: r4(H.cy), interior_front_z: r4(L / 2 - H.xb), roof_y: r4(H.roofY) }; })(),
    // /*BAY r3*/ 排布净距（生成坐标 x）：Dynamo-S 尾坡脚 / 垂发围框 / 机库内室前端壁 / 净空盒前沿；Fathom 机库壳前壁 / 舯部围壳。QA 另在 FBX 上复核
    ...(S.layout ? { layout_clearance: S.layout } : {}),
    ...(S.roofline ? { roofline: { note: '后部连体舱室顶面与机库屋面同高；垂发盖组嵌在屋面里，只有围框（+0.06）、舱盖（+0.20）、中脊（+0.52）高出屋面。points 是 Unity 根局部 [X, Z]；LOD1/2 的舱盖画在围框顶面上，量到的是围框顶高', ...S.roofline, points: S.roofline.points.map(([k, x, z]) => ({ surface: k, xz: [r4(-z) + 0, r4(L / 2 - x) + 0] })) } } : {}),
    materials: mats,
    lod_meshes: [0, 1, 2].map(partsOf),
  };
}

const ships = [buildFathom, buildDynamoS].map(buildShip);
fs.writeFileSync(path.join(ROOT, 'build', 'index.json'), JSON.stringify({ ids: ships.map(s => s.id) }));
fs.writeFileSync(path.join(ROOT, 'out', 'manifest.json'), JSON.stringify({
  schema: 'undertow.surface.models/1', generated: new Date().toISOString().slice(0, 10), revision: 'r3',
  space: { note: 'Unity 根局部坐标，单位米', forward: '+Z', up: '+Y', starboard: '+X', waterline: 'Y=0', origin: '水线面上、舰长中点、中线' },
  hierarchy: '<id>（根空节点）→ <id>_LOD0 / _LOD1 / _LOD2（空节点组，各带若干子网格）；Anchor_* 空节点直接挂在根下，不随 LOD 切换',
  parts: PART_NOTE,
  sockets_note: 'Anchor_MainGun / Anchor_CIWS_* 是座面接触点：各自支撑台顶面（水平面）的中心，三档 LOD 里都有这块顶面。模型里只有支撑台，没有炮塔和炮管。Fathom 的 CIWS：01 桥楼前中线、02 机库顶中线。Dynamo-S 的 CIWS：01 左舷前、02 右舷前、03 左舷后、04 右舷后。',
  mount_seat_rule: {
    marker: 'Anchor_MountSeatPlanes',
    marker_note: '不渲染的空节点，固定在根原点 [0,0,0]，FBX 里也有同名空节点。有它 = 本文件的炮位挂点按“座面接触点”定义；没有它 = 旧稿（挂点曾被当作炮台转轴用）。它不是安装点，不要往上挂东西。',
    definition: '挂点 = 原版炮台最低接触面（炮罩底圈 / 转台底面）要贴平的位置，在支撑台顶面上，不是炮台转轴。',
    flush: '转轴位置 = 挂点 + 舰体上方向 × native_pivot_above_plane。这个量按原版炮台自身的米算（炮台不随舰体缩放），加在换算到舰体空间之后的挂点上，不要再乘舰体的 y 缩放。',
    old_rule_warning: '如果接入代码还按旧规则把转轴直接放到挂点上（rise = 0）：Fathom 主炮会下沉 1.425 m，Fathom 近防炮下沉 0.087 m，Dynamo-S 主炮下沉 1.234 m 埋进炮座；只有 Dynamo-S 的四座近防炮（rise = 0）不受影响。',
    rise_source: 'native_pivot_above_plane 取自 src/Undertow.SelfTest/SurfaceHullAlignmentTest.cs 里对已安装原版网格的实测值，美术侧没有重新测量；原版数值若变，以那边为准。',
    seat_sizes_note: 'shape 和 flat_samples 是舰体模型自身的米。游戏里舰体按挂点对位后有非等比缩放（x / y / z 各不相同），座面尺寸随之缩放，原版炮台不缩放。',
  },
  ships,
}, null, 1));
