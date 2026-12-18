"""Aggregate QA for the six v058 GLBs -> qa_v058.json
blender -b --factory-startup --python-exit-code 1 -P qa_collect.py
Re-reads every GLB from disk (stream validity, node contract, Torn==Crush) and merges the
Blender-side mesh QA written by the builders (manifold / boundary / inverted / zero-area / NaN)."""
import json
import sys
from pathlib import Path

import numpy as np

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import lib58 as L         # noqa: E402
import glb_io             # noqa: E402

OUT = HERE / 'out'
ZONES = ['WP_Autoloader', 'aft_sam', 'ballast_port', 'ballast_stbd', 'bow', 'cm_port', 'cm_stbd', 'drone_catapult_L',
         'drone_catapult_R', 'flank_sam_port', 'flank_sam_stbd', 'pd_grid', 'port_fore_sam', 'railgun_cooling', 'sail',
         'sail_aesa', 'sail_fcr', 'spine', 'tactical_vls', 'torp_bow', 'torp_waist', 'tow_array', 'twin_stern']
FLEET_KEYS = ['bow', 'bow_seal', 'midships', 'midships_seal', 'stern', 'stern_seal', 'sail', 'Radar']
PAIRS = {'CrushFore': 'TornFore', 'CrushAft': 'TornAft'}


def load(name):
    p = HERE / name
    return json.loads(p.read_text()) if p.exists() else {}


wreck_q = load('qa_wreck_v058.json').get('qa', {})
zones_q = load('qa_zones_v058.json').get('qa', {})
fleet_q = {b: v.get('qa', {}) for b, v in load('qa_fleet_v058.json').items()}

files = {
    'K99B_Wreck_TornHull_v058.glb': (['TornFore', 'CrushFore', 'TornAft', 'CrushAft', 'Blowout', 'Spall'], wreck_q, PAIRS),
    'K99B_BattleDamage_v058.glb': (ZONES, zones_q, None),
}
for b in ['Murmur', 'Scylla', 'Warden', 'Maelstrom']:
    files[b + '_BattleDamage_v058.glb'] = ([b + '_' + k for k in FLEET_KEYS], fleet_q.get(b, {}), None)

KEEP = ('tris', 'verts', 'islands', 'nonmanifold_edges', 'boundary_edges', 'zero_area', 'inverted_islands',
        'flat_sheet_islands', 'nonunit_normals', 'nan', 'bounds', 'pass')
report = dict(version='0.0.58.0', tri_limit=L.TRI_LIMIT, smoothing_deg=30, files={})
all_ok = True
for fn, (expect, mesh_q, pairs) in files.items():
    path = OUT / fn
    g = glb_io.Glb(path)
    aud = L.audit_glb(path, pairs)
    names = [n['name'] for n in g.g['nodes']]
    mats = [m['name'] for m in g.g['materials']]
    emissive = [m['name'] for m in g.g['materials'] if any(m.get('emissiveFactor', [0, 0, 0])) or 'emissiveTexture' in m]
    loader_glow = [m for m in mats if m.endswith('RadiatorCore') or m.endswith('LockGlow') or m == 'M_K99B_Wreck_Embers']
    nodes = {}
    for n in names:
        q = mesh_q.get(n, {})
        a = aud[n]
        d = {k: q[k] for k in KEEP if k in q}
        d.update(gltf_tris=a['tris'], gltf_verts=a['verts'], stream_ok=a['stream_ok'], materials=a['materials'])
        for k in ('same_topology_as', 'topology_match', 'index_buffers_identical'):
            if k in a:
                d[k] = a[k]
        d['ok'] = bool(q.get('pass', False) and a['stream_ok'] and a['tris'] < L.TRI_LIMIT and d.get('topology_match', True)
                       and d.get('index_buffers_identical', True))
        nodes[n] = d
    ok = sorted(names) == sorted(expect) and not emissive and not loader_glow and all(v['ok'] for v in nodes.values())
    all_ok &= ok
    report['files'][fn] = dict(bytes=path.stat().st_size, nodes_expected=len(expect), nodes_found=len(names),
                               node_contract_ok=sorted(names) == sorted(expect), materials=mats,
                               ut58_materials=[m for m in mats if m.startswith('M_UT58_')],
                               emissive_materials=emissive, loader_emissive_names=loader_glow,
                               images=len(g.g.get('images', [])),
                               total_tris=int(sum(v['gltf_tris'] for v in nodes.values())),
                               max_node_tris=int(max(v['gltf_tris'] for v in nodes.values())),
                               ok=bool(ok), nodes=nodes)
report['all_ok'] = bool(all_ok)
(HERE / 'qa_v058.json').write_text(json.dumps(report, indent=1, default=str))
for fn, r in report['files'].items():
    print('FILE', fn, r['ok'], r['nodes_found'], r['total_tris'], r['max_node_tris'], r['bytes'], r['emissive_materials'], r['loader_emissive_names'],
          [n for n, v in r['nodes'].items() if not v['ok']])
print('ALL_OK', report['all_ok'])
