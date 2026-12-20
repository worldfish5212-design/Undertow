// Undertow - breakup design r1 (hand-authored; this is the editable source of out/profiles.json).
//   node art/breakup/src/build.js      -> out/profiles.json, textures, meshes, preview
//
// Conventions (also in README.md):
//   Section plane: u = right (+X starboard for a hull cut across Z; +Z for a wing cut across X), v = up (+Y).
//   "at" and the profile run once round the boundary loop (share of its length), starting at the top on the
//   centre line and running toward +u: about 0.25 = +u side, 0.5 = bottom, 0.75 = -u side. profile[i] sits at turn i / profile.length.
//   profile value: 1 = the skin on this face reaches furthest out into the gap and carries the tallest lip,
//                  0 = the skin is torn furthest back and pushed in.
//   tab.bend:  < 0 curls in toward the axis, > 0 peels outward; |1| is about 150 degrees of curl.
//   rib (u, v): direction from the section centre, hypot(u, v) = share of the way out to the skin.
//   rib.tilt:  lean away from the cut axis, |1| = 60 degrees; sign = which way round the section it leans.
//   Colours are sRGB 0..1 ALBEDO (the game's daylight shows a matt albedo about 2.3x lighter).
'use strict';

const P = s => s.trim().split(/\s+/).map(Number);                       // profile samples x100
const T = rows => rows.map(([at, width, length, bend]) => ({ at, width, length, bend }));
const R = rows => rows.map(([u, v, length, width, tilt]) => ({ u, v, length, width, tilt }));
const pr = s => P(s).map(x => x / 100);

module.exports = {
    schema: 1,
    revision: 'breakup-r1',
    families: [
        // ---------------------------------------------------------------------------------------------------
        // SURFACE: heavy plate, several layers, coarse rips. Steps come in blocks of two or three samples.
        {
            id: 'surface', amplitude: 2.1, wavelength: 11.0, grid: 0.6,
            refRadius: 7.5, layers: 4, edgeThickness: 0.05, tile: 7.0, smoothness: 0.22, metallic: 0.0,
            rimMean: [0.300, 0.290, 0.275], insideMean: [0.155, 0.148, 0.142],
            styles: [
                {   // the deck lets go and tears back; the starboard bilge plating hangs on as one long tongue
                    id: 'tear', depth: 0.34, lip: 0.10,
                    profile: pr('15 34 30 52 47 71 66 88 100 96 90 97 78 42 38 55 24 8 20 5 14 18 10 22'),
                    tabs: T([[0.335, 0.075, 0.62, -0.25], [0.46, 0.05, 0.46, 0.15], [0.185, 0.09, 0.26, -0.50],
                             [0.615, 0.05, 0.18, -0.70], [0.935, 0.06, 0.10, -0.85]]),
                    ribs: R([[-0.35, 0.42, 0.22, 0.11, -0.30], [0.40, 0.10, 0.34, 0.10, 0.20],
                             [0.42, -0.38, 0.50, 0.12, 0.10], [-0.50, -0.25, 0.15, 0.08, -0.60]]),
                    rimTint: [1, 1, 1], insideTint: [0.90, 0.90, 0.90],
                    mate: { shift: 0.37, invert: true, tabScale: 0.5 },
                },
                {   // the deck is in compression: big folds across the top and upper sides, bigger to port
                    id: 'buckle', depth: 0.16, lip: 0.16,
                    profile: pr('78 30 85 36 70 22 62 48 40 44 36 42 38 33 40 46 38 58 25 74 20 90 34 95'),
                    tabs: T([[0.02, 0.16, 0.20, -0.90], [0.105, 0.12, 0.16, 0.55], [0.19, 0.14, 0.22, -0.75],
                             [0.80, 0.13, 0.18, 0.60], [0.875, 0.17, 0.26, -1.00], [0.955, 0.10, 0.14, 0.45],
                             [0.52, 0.08, 0.08, -0.40]]),
                    ribs: R([[-0.30, 0.55, 0.18, 0.12, 0.80], [0.35, 0.50, 0.14, 0.11, -0.70],
                             [0.00, 0.10, 0.24, 0.10, 0.50], [-0.45, -0.20, 0.12, 0.09, -0.35]]),
                    rimTint: [0.84, 0.85, 0.87], insideTint: [1, 1, 1],
                    mate: { shift: 0.29, invert: true, tabScale: 0.8 },
                },
                {   // a bite out of the starboard side, low; its edges cave in; fragments lie on that side
                    id: 'blast', depth: 0.52, lip: 0.08,
                    profile: pr('62 70 55 66 48 20 6 0 4 10 2 16 44 58 50 64 57 72 60 52 68 58 74 56'),
                    tabs: T([[0.20, 0.07, 0.24, -0.95], [0.47, 0.09, 0.30, -0.80], [0.335, 0.05, 0.12, -0.60],
                             [0.63, 0.04, 0.10, 0.50], [0.86, 0.05, 0.13, 0.35], [0.05, 0.035, 0.08, -0.30]]),
                    ribs: R([[0.55, -0.15, 0.10, 0.07, 0.90], [0.30, -0.45, 0.16, 0.05, -0.80],
                             [0.62, -0.50, 0.07, 0.09, 0.40], [0.10, -0.10, 0.20, 0.06, -0.50],
                             [-0.30, 0.30, 0.08, 0.05, 0.70], [-0.55, -0.30, 0.12, 0.04, -0.95],
                             [0.35, 0.25, 0.06, 0.08, -0.20]]),
                    rimTint: [0.80, 0.77, 0.74], insideTint: [0.74, 0.71, 0.69],
                    mate: { shift: 0.08, invert: false, tabScale: 0.7 },
                },
            ],
        },
        // ---------------------------------------------------------------------------------------------------
        // SUBMARINE: dark skin, light broken faces. Thick shell: few features, long arcs, bold.
        {
            id: 'submarine', amplitude: 1.4, wavelength: 8.0, grid: 0.45,
            refRadius: 4.5, layers: 3, edgeThickness: 0.07, tile: 5.0, smoothness: 0.3, metallic: 0.0,
            rimMean: [0.270, 0.300, 0.335], insideMean: [0.115, 0.135, 0.155],
            styles: [
                {   // one broad tongue of skin stays on, upper port; the lower starboard quarter is torn far back
                    id: 'tear', depth: 0.28, lip: 0.12,
                    profile: pr('66 50 40 34 22 18 8 12 4 16 10 26 30 44 40 58 72 68 86 94 100 92 98 80'),
                    tabs: T([[0.83, 0.08, 0.64, -0.18], [0.94, 0.05, 0.42, 0.22], [0.72, 0.06, 0.28, -0.45],
                             [0.10, 0.08, 0.14, -0.70], [0.40, 0.05, 0.10, -0.85]]),
                    ribs: R([[-0.60, 0.45, 0.30, 0.07, -0.25], [0.15, 0.70, 0.16, 0.06, 0.40],
                             [0.55, -0.40, 0.10, 0.08, 0.60], [-0.20, -0.65, 0.20, 0.05, -0.50]]),
                    rimTint: [1, 1, 1], insideTint: [0.90, 0.90, 0.90],
                    mate: { shift: 0.41, invert: true, tabScale: 0.45 },
                },
                {   // crushed: three unequal deep folds on the starboard-low side, the rest only ripples
                    id: 'buckle', depth: 0.14, lip: 0.20,
                    profile: pr('55 60 52 64 38 82 24 90 30 70 12 86 28 66 34 50 58 46 54 60 48 56 62 50'),
                    tabs: T([[0.215, 0.15, 0.24, -1.00], [0.30, 0.10, 0.18, 0.50], [0.375, 0.16, 0.28, -0.85],
                             [0.46, 0.12, 0.20, 0.60], [0.545, 0.14, 0.22, -0.70], [0.77, 0.09, 0.10, -0.50],
                             [0.02, 0.08, 0.08, 0.30]]),
                    ribs: R([[0.50, -0.10, 0.14, 0.10, -0.90], [0.25, -0.55, 0.18, 0.09, 0.75],
                             [-0.10, 0.20, 0.10, 0.07, 0.40]]),
                    rimTint: [0.84, 0.85, 0.87], insideTint: [1, 1, 1],
                    mate: { shift: 0.33, invert: true, tabScale: 0.8 },
                },
                {   // a bite out of the port side, low; two big in-curled flaps frame it
                    id: 'blast', depth: 0.46, lip: 0.10,
                    profile: pr('60 52 66 58 70 62 54 68 60 72 64 50 58 40 14 2 8 0 12 36 62 56 70 64'),
                    tabs: T([[0.575, 0.08, 0.32, -0.90], [0.80, 0.10, 0.36, -0.75], [0.69, 0.05, 0.14, -0.55],
                             [0.30, 0.04, 0.09, 0.40], [0.12, 0.05, 0.11, -0.35], [0.44, 0.035, 0.07, 0.60]]),
                    ribs: R([[-0.55, -0.20, 0.12, 0.08, -0.85], [-0.30, -0.50, 0.18, 0.05, 0.90],
                             [-0.65, -0.50, 0.06, 0.09, 0.30], [-0.05, -0.15, 0.22, 0.05, 0.55],
                             [0.35, 0.30, 0.07, 0.06, -0.60], [0.20, -0.60, 0.09, 0.04, 0.95]]),
                    rimTint: [0.80, 0.78, 0.76], insideTint: [0.74, 0.72, 0.70],
                    mate: { shift: 0.06, invert: false, tabScale: 0.7 },
                },
            ],
        },
        // ---------------------------------------------------------------------------------------------------
        // AIRCRAFT: thin skin, fine saw teeth, curled edges, short broken stringers just inside the skin.
        {
            id: 'aircraft', amplitude: 0.27, wavelength: 1.6, grid: 0.07,
            refRadius: 0.9, layers: 2, edgeThickness: 0.012, tile: 1.6, smoothness: 0.35, metallic: 0.0,
            rimMean: [0.390, 0.405, 0.410], insideMean: [0.170, 0.180, 0.140],
            styles: [
                {   // the upper +u skin peels off as a long strip; the lower skin snaps short
                    id: 'tear', depth: 0.40, lip: 0.05,
                    profile: pr('78 70 92 100 84 96 70 58 36 44 20 30 10 22 6 18 2 14 24 12 34 26 52 46'),
                    tabs: T([[0.118, 0.045, 0.65, 0.30], [0.208, 0.03, 0.48, -0.50], [0.033, 0.025, 0.36, 0.65],
                             [0.963, 0.03, 0.20, -0.90], [0.383, 0.03, 0.16, -1.00], [0.633, 0.045, 0.12, -0.80],
                             [0.783, 0.025, 0.22, 0.90]]),
                    ribs: R([[0.00, 0.86, 0.42, 0.025, 0.10], [0.34, 0.80, 0.50, 0.02, -0.30],
                             [-0.36, 0.78, 0.26, 0.025, 0.25], [0.70, 0.45, 0.18, 0.02, 0.60],
                             [0.82, -0.20, 0.12, 0.02, -0.70], [-0.80, 0.10, 0.24, 0.02, -0.40],
                             [0.30, -0.80, 0.10, 0.025, 0.80], [-0.40, -0.76, 0.14, 0.02, -0.90],
                             [-0.05, 0.05, 0.20, 0.05, 0.35]]),
                    rimTint: [1, 1, 1], insideTint: [0.90, 0.90, 0.90],
                    mate: { shift: 0.44, invert: true, tabScale: 0.4 },
                },
                {   // bent sideways: a fan of tight folds over the upper -u quarter, the +u side almost clean
                    id: 'buckle', depth: 0.20, lip: 0.09,
                    profile: pr('34 62 50 44 56 48 52 40 46 54 42 50 58 46 52 60 30 78 18 92 26 84 12 72'),
                    tabs: T([[0.683, 0.07, 0.16, -1.00], [0.728, 0.06, 0.20, 0.70], [0.773, 0.08, 0.24, -0.90],
                             [0.818, 0.06, 0.18, 0.80], [0.863, 0.08, 0.26, -1.00], [0.908, 0.05, 0.14, 0.60],
                             [0.958, 0.07, 0.18, -0.80], [0.333, 0.04, 0.08, -0.50], [0.163, 0.03, 0.06, 0.40]]),
                    ribs: R([[-0.84, 0.20, 0.22, 0.02, 0.90], [-0.80, -0.30, 0.28, 0.02, -0.85],
                             [-0.55, 0.68, 0.16, 0.02, 0.70], [-0.25, 0.82, 0.20, 0.025, -0.60],
                             [0.60, 0.62, 0.10, 0.02, 0.30], [0.85, 0.00, 0.08, 0.02, -0.20],
                             [0.10, -0.84, 0.12, 0.02, 0.50]]),
                    rimTint: [0.86, 0.87, 0.88], insideTint: [1, 1, 1],
                    mate: { shift: 0.27, invert: true, tabScale: 0.8 },
                },
                {   // a hole through the upper +u quarter; confetti of small curled shards all round
                    id: 'blast', depth: 0.60, lip: 0.04,
                    profile: pr('58 50 22 4 10 0 8 30 62 50 70 56 66 48 72 54 64 46 68 52 74 60 66 72'),
                    tabs: T([[0.07, 0.05, 0.30, -1.00], [0.30, 0.06, 0.38, -0.90], [0.18, 0.03, 0.14, -0.70],
                             [0.42, 0.025, 0.16, 0.85], [0.56, 0.03, 0.10, -0.60], [0.69, 0.02, 0.18, 1.00],
                             [0.83, 0.035, 0.12, -0.80], [0.95, 0.025, 0.20, 0.70]]),
                    ribs: R([[0.45, 0.72, 0.08, 0.02, -1.00], [0.75, 0.40, 0.14, 0.02, 0.90],
                             [0.20, 0.85, 0.06, 0.025, 0.60], [0.82, -0.15, 0.20, 0.02, -0.50],
                             [-0.30, 0.80, 0.24, 0.02, 0.30], [-0.80, 0.25, 0.16, 0.02, -0.70],
                             [-0.60, -0.60, 0.12, 0.02, 0.80], [0.25, -0.82, 0.18, 0.025, -0.35],
                             [0.30, 0.30, 0.10, 0.06, 0.75], [0.50, 0.10, 0.05, 0.04, -0.90]]),
                    rimTint: [0.82, 0.80, 0.78], insideTint: [0.72, 0.70, 0.68],
                    mate: { shift: 0.05, invert: false, tabScale: 0.7 },
                },
            ],
        },
    ],
};
