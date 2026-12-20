// Undertow · 水面舰艇正式模型：一键重建
// node tools/run_all.js            三步全跑：Node 生成 → Blender 建源并导出 FBX → Blender 重导入检查与预览
// node tools/run_all.js node|build|qa   只跑其中几步
'use strict';
const { spawnSync } = require('child_process'), path = require('path'), fs = require('fs');
const ROOT = path.resolve(__dirname, '..');
const BLENDER = process.env.BLENDER || 'C:/Program Files/Blender Foundation/Blender 5.2/blender.exe';
const QA_SKILL = process.env.BLENDER_ASSET_QA || path.join(process.env.USERPROFILE || '', '.agents/skills/blender-asset-qa/scripts');
const steps = process.argv.slice(2), want = s => !steps.length || steps.includes(s);
const run = (cmd, args, log) => { const r = spawnSync(cmd, args, { encoding: 'utf8', maxBuffer: 1 << 28 }); const out = (r.stdout || '') + (r.stderr || ''); if (log) fs.writeFileSync(log, out); const keep = out.split(/\r?\n/).filter(l => /^(FBX|BLEND|QA|PREVIEW|Error|Traceback|  File|\w*Error|RuntimeError|WARN)/.test(l) || /Error/.test(l)); console.log(keep.join('\n')); if (r.status !== 0) { console.log(out.split(/\r?\n/).slice(-30).join('\n')); process.exit(r.status || 1); } };
for (const d of ['qa', 'preview', 'build', 'out']) fs.mkdirSync(path.join(ROOT, d), { recursive: true });
if (want('node')) { const r = spawnSync(process.execPath, [path.join(__dirname, 'build_ships.js')], { stdio: 'inherit' }); if (r.status) process.exit(r.status); }
if (want('build')) run(BLENDER, ['-b', '--factory-startup', '-P', path.join(__dirname, 'blender_build.py'), '--', ROOT], path.join(ROOT, 'qa', 'blender_build.log'));
if (want('qa')) run(BLENDER, ['-b', '--factory-startup', '-P', path.join(__dirname, 'blender_qa.py'), '--', ROOT, QA_SKILL], path.join(ROOT, 'qa', 'blender_qa.log'));
