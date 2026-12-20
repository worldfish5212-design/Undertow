// Undertow - writes out/profiles.json from src/design.js and checks it against the readable contract.
//   node art/breakup/src/build_profiles.js           write + validate
//   node art/breakup/src/build_profiles.js --check   validate the file already in out/ only
'use strict';
const fs = require('fs'), path = require('path');
const OUT = path.resolve(__dirname, '..', 'out', 'profiles.json');
const r3 = x => Math.round(x * 1000) / 1000;

function build() {
    const d = require('./design.js');
    const doc = {
        schema: d.schema, revision: d.revision,
        conventions: {
            units: 'amplitude / wavelength / grid / tile: game model units (m). depth, lip, tab.length, rib.length, rib.width, edgeThickness: share of the section radius. tab.width: share of one full turn.',
            turn: 'at and profile[i] (at = i / profile.length) are shares of the length of the boundary loop, starting at the top on the centre line and running toward +u: about 0.25 = +u side, 0.5 = bottom, 0.75 = -u side. u = +X for a cut across Z, +Z for a cut across X; v = +Y.',
            profile: '1 = skin reaches furthest into the gap, tallest lip. 0 = torn furthest back and pushed in. Reference reading (src/breakmesh.js): axial offset = (p - 0.5) * amplitude - 0.35 * depth * R * (1 - p)^2; lip height = lip * R * (0.2 + 0.8 p); inward push of the skin near the rim = (0.5 * lip + 0.25 * depth) * R * (1 - p)^1.5, fading over (0.2 + 1.5 * lip) * R behind the rim.',
            bend: '< 0 curls in toward the axis, > 0 peels outward, |1| = about 150 degrees.',
            ribs: 'direction atan2(u, v) from the section centre, hypot(u, v) = share of the way to the skin; tilt |1| = 60 degrees off the cut axis.',
            mate: 'the opposite face of the same cut: sample the profile at (at + shift), as 1 - p when invert; tabs at (at + shift), length * tabScale, bend negated. Optional.',
            colors: 'sRGB 0..1 albedo. rimColor / insideColor = flat colour without a texture. With the family texture use rimTint / insideTint as the material colour (texture * tint).',
        },
        families: d.families.map(f => ({
            id: f.id, amplitude: f.amplitude, wavelength: f.wavelength, grid: f.grid,
            rimTexture: `${f.id}_rim.png`, insideTexture: `${f.id}_inside.png`, tile: f.tile,
            refRadius: f.refRadius, layers: f.layers, edgeThickness: f.edgeThickness,
            smoothness: f.smoothness, metallic: f.metallic,
            styles: f.styles.map(s => ({
                id: s.id, depth: s.depth, lip: s.lip, profile: s.profile, tabs: s.tabs, ribs: s.ribs,
                rimColor: f.rimMean.map((c, i) => r3(c * s.rimTint[i])),
                insideColor: f.insideMean.map((c, i) => r3(c * s.insideTint[i])),
                rimTint: s.rimTint, insideTint: s.insideTint, mate: s.mate,
            })),
        })),
    };
    // compact but readable: one line per profile / tab / rib
    let text = JSON.stringify(doc, null, 2);
    text = text.replace(/\[\s*(-?[\d.]+(?:,\s*-?[\d.]+)*)\s*\]/g, (m, a) => `[${a.replace(/\s+/g, ' ')}]`);
    text = text.replace(/\{\s*("(?:at|u|shift)":[^{}]*?)\s*\}/g, (m, a) => `{ ${a.replace(/\s*\n\s*/g, ' ')} }`);
    fs.mkdirSync(path.dirname(OUT), { recursive: true });
    fs.writeFileSync(OUT, text + '\n');
}

function validate() {
    const doc = JSON.parse(fs.readFileSync(OUT, 'utf8')), errs = [], notes = [];
    const num = x => typeof x === 'number' && Number.isFinite(x);
    const rng = (where, x, lo, hi) => { if (!num(x) || x < lo || x > hi) errs.push(`${where} = ${x} not in ${lo}..${hi}`); };
    const FAM = ['surface', 'submarine', 'aircraft'], STY = ['tear', 'buckle', 'blast'];
    if (!Array.isArray(doc.families) || doc.families.map(f => f.id).join() !== FAM.join()) errs.push('families must be surface, submarine, aircraft');
    let count = 0;
    for (const f of doc.families || []) {
        const air = f.id === 'aircraft';
        rng(`${f.id}.amplitude`, f.amplitude, air ? 0.13 : 0.9, air ? 0.38 : 2.6);
        rng(`${f.id}.wavelength`, f.wavelength, air ? 0.8 : 6, air ? 2.5 : 14);
        rng(`${f.id}.grid`, f.grid, 0.01, f.amplitude);
        if ((f.styles || []).map(s => s.id).join() !== STY.join()) errs.push(`${f.id}.styles must be tear, buckle, blast`);
        for (const s of f.styles || []) {
            const w = `${f.id}.${s.id}`; count++;
            rng(`${w}.depth`, s.depth, 0.01, 1); rng(`${w}.lip`, s.lip, 0.01, 1);
            const p = s.profile || [], n = p.length;
            if (n < 12) errs.push(`${w}.profile has ${n} samples`);
            p.forEach((x, i) => rng(`${w}.profile[${i}]`, x, 0, 1));
            // not mirror-symmetric port/starboard (k = 0) nor top/bottom (k = n / 2); "any axis" is only reported,
            // because a profile with one tongue always has a near-axis through that tongue
            const mean = p.reduce((a, b) => a + b, 0) / n, va = p.reduce((a, b) => a + (b - mean) ** 2, 0);
            const mirror = k => { let c = 0; for (let i = 0; i < n; i++) c += (p[i] - mean) * (p[(k - i + 2 * n) % n] - mean); return c / va; };
            let best = -1; for (let k = 0; k < n; k++) best = Math.max(best, mirror(k));
            const lr = mirror(0), tb = mirror(n >> 1);
            if (lr > 0.6) errs.push(`${w}.profile is close to left/right symmetric (r = ${lr.toFixed(2)})`);
            if (tb > 0.6) errs.push(`${w}.profile is close to top/bottom symmetric (r = ${tb.toFixed(2)})`);
            if (Math.abs(p[0] - p[n - 1]) < 0.02) errs.push(`${w}.profile first and last samples are equal`);
            const span = Math.max(...p) - Math.min(...p);
            if (span < 0.6) errs.push(`${w}.profile span ${span.toFixed(2)} is too flat`);
            if (!s.tabs || !s.tabs.length) errs.push(`${w}.tabs is empty`);
            (s.tabs || []).forEach((t, i) => {
                rng(`${w}.tabs[${i}].at`, t.at, 0, 1); rng(`${w}.tabs[${i}].width`, t.width, 0, 0.18);
                rng(`${w}.tabs[${i}].length`, t.length, 0, 0.65); rng(`${w}.tabs[${i}].bend`, t.bend, -1, 1);
            });
            if (!s.ribs || !s.ribs.length) errs.push(`${w}.ribs is empty`);
            (s.ribs || []).forEach((r, i) => {
                rng(`${w}.ribs[${i}].u`, r.u, -1, 1); rng(`${w}.ribs[${i}].v`, r.v, -1, 1);
                if (Math.hypot(r.u, r.v) > 0.95) errs.push(`${w}.ribs[${i}] lies outside the skin`);
                rng(`${w}.ribs[${i}].length`, r.length, 0, 0.55); rng(`${w}.ribs[${i}].width`, r.width, 0, 0.12);
                rng(`${w}.ribs[${i}].tilt`, r.tilt, -1, 1);
            });
            for (const k of ['rimColor', 'insideColor']) {
                const c = s[k];
                if (!Array.isArray(c) || c.length !== 3) { errs.push(`${w}.${k} missing`); continue; }
                c.forEach((x, i) => rng(`${w}.${k}[${i}]`, x, 0.03, 1));
            }
            const lum = c => 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];
            if (lum(s.rimColor) < lum(s.insideColor) * 1.4) errs.push(`${w}: rim is not clearly lighter than the inside`);
            const inward = s.tabs.filter(t => t.bend < 0).length;
            notes.push(`${w.padEnd(17)} depth ${s.depth.toFixed(2)} lip ${s.lip.toFixed(2)}  profile ${n} (mirror L/R ${lr.toFixed(2)} T/B ${tb.toFixed(2)} any ${best.toFixed(2)}, span ${span.toFixed(2)})  tabs ${s.tabs.length} (${inward} in)  ribs ${s.ribs.length}  rim Y ${lum(s.rimColor).toFixed(3)} inside Y ${lum(s.insideColor).toFixed(3)}`);
        }
    }
    if (count !== 9) errs.push(`expected 9 styles, found ${count}`);
    console.log(notes.join('\n'));
    if (errs.length) { console.error('PROFILES INVALID\n  ' + errs.join('\n  ')); process.exit(1); }
    console.log(`profiles.json OK: 3 families, ${count} styles -> ${OUT}`);
}

if (!process.argv.includes('--check')) build();
validate();
