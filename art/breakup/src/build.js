// Undertow - breakup: rebuild everything and check it.
//   node art/breakup/src/build.js            profiles.json -> textures -> meshes + preview -> checks
//   node art/breakup/src/build.js --check    checks only, on what is already in out/ and preview/
'use strict';
const fs = require('fs'), path = require('path'), { execFileSync } = require('child_process');
const ROOT = path.resolve(__dirname, '..'), run = (f, ...a) => execFileSync(process.execPath, [path.join(__dirname, f), ...a], { stdio: 'inherit' });
const { readPng } = require('./lib.js');

if (!process.argv.includes('--check')) { run('build_profiles.js'); run('gen_textures.js'); run('preview.js', '--big'); }
else run('build_profiles.js', '--check');

const errs = [], need = f => { if (!fs.existsSync(path.join(ROOT, f))) errs.push(`missing ${f}`); return path.join(ROOT, f); };
const doc = JSON.parse(fs.readFileSync(need('out/profiles.json'), 'utf8'));
// the contract's own keys must be there, with the contract's types, in every style
for (const f of doc.families) {
    for (const k of ['amplitude', 'wavelength', 'grid']) if (typeof f[k] !== 'number') errs.push(`${f.id}.${k}`);
    for (const kind of ['rim', 'inside']) {
        const file = need(`out/${f.id}_${kind}.png`); if (!fs.existsSync(file)) continue;
        const img = readPng(file); let mn = 255, sum = 0;
        for (let i = 0; i < img.px.length; i++) { mn = Math.min(mn, img.px[i]); sum += img.px[i]; }
        if (!(img.w === img.h && (img.w === 512 || img.w === 1024))) errs.push(`${f.id}_${kind}.png is ${img.w}x${img.h}`);
        if (mn < 6) errs.push(`${f.id}_${kind}.png has near-black pixels (min ${mn})`);
        // bright parts must read in daylight: brightest 5 % shown at 2.3x should be above mid grey
        const lum = []; for (let i = 0; i < img.px.length; i += 3) lum.push(0.2126 * img.px[i] + 0.7152 * img.px[i + 1] + 0.0722 * img.px[i + 2]);
        lum.sort((a, b) => a - b); const p95 = lum[Math.floor(lum.length * 0.95)] * 2.3;
        if (p95 < (kind === 'rim' ? 200 : 120)) errs.push(`${f.id}_${kind}.png: bright parts show at only ${p95.toFixed(0)} / 255 in daylight`);
    }
    for (const s of f.styles) {
        for (const k of ['depth', 'lip']) if (typeof s[k] !== 'number') errs.push(`${f.id}.${s.id}.${k}`);
        for (const k of ['profile', 'tabs', 'ribs', 'rimColor', 'insideColor']) if (!Array.isArray(s[k])) errs.push(`${f.id}.${s.id}.${k}`);
        for (const t of s.tabs) if (Object.keys(t).join() !== 'at,width,length,bend') errs.push(`${f.id}.${s.id} tab keys`);
        for (const r of s.ribs) if (Object.keys(r).join() !== 'u,v,length,width,tilt') errs.push(`${f.id}.${s.id} rib keys`);
        const obj = need(`out/meshes/${f.id}_${s.id}.obj`);
        if (fs.existsSync(obj) && /NaN|Infinity/.test(fs.readFileSync(obj, 'utf8'))) errs.push(`${f.id}_${s.id}.obj has non-finite numbers`);
    }
}
// preview: in every cell the rim must show clearly lighter than both the inside and the hull paint, and the
// rim line must really move along the axis
const st = JSON.parse(fs.readFileSync(need('preview/preview_stats.json'), 'utf8')); need('preview/breakup_board.png');
for (const [id, c] of Object.entries(st.cells)) {
    if (c.nonFinite) errs.push(`${id}: ${c.nonFinite} non-finite coordinates`);
    if (c.shown.rimY < c.shown.insideY * 1.3) errs.push(`${id}: rim (${c.shown.rimY}) not clearly lighter than inside (${c.shown.insideY})`);
    if (c.shown.rimY < c.shown.hullY * 1.15) errs.push(`${id}: rim (${c.shown.rimY}) not lighter than hull paint (${c.shown.hullY})`);
    if (c.shown.insideY < 30) errs.push(`${id}: inside shows almost black (${c.shown.insideY})`);
    if (c.rimSwing < 0.2) errs.push(`${id}: rim line swings only ${c.rimSwing} R`);
}
if (Object.keys(st.cells).length !== 9) errs.push('preview does not have 9 cells');
if (errs.length) { console.error('BREAKUP CHECK FAILED\n  ' + errs.join('\n  ')); process.exit(1); }
console.log('BREAKUP CHECK OK: profiles.json (3 x 3), 6 textures, 9 meshes, board');
