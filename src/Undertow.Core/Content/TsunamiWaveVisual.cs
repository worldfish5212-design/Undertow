using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Content
{
    /// <summary>
    /// What the 2 Mt Poseidon's wave looks like (docs/SPEC.md 9.4), driven every frame by <see cref="PoseidonTsunamiEffect"/>
    /// with the crest's own radius and height, so what is seen is where the sweep strikes:
    /// 1. a sculpted ring-shaped bore of sea water, 128 segments round and 12 ribs across, its foot and its back buried
    ///    under the sea, a steep concave front that pitches forward into a curling lip, a rounded crown at the crest height
    ///    and a broad swell behind; lit PBR water with a procedural albedo and normal map, and a whitewater layer that
    ///    climbs the face and spills over the crest;
    /// 2. two ring emitters of the embedded water_splash atlas: a curtain of spray thrown off the crest, and the boil at the foot;
    /// 3. a flat apron of churned foam trailing behind the wave;
    /// 4. (in <see cref="PoseidonTsunamiEffect"/>) surf plumes where it strikes a hull or the shore, and along shoal water.
    /// For its last 6 s it sinks back into the sea. The geometry, the undulation, the fading and the three textures are
    /// pure and checked offline (no Unity native calls in them).
    /// 0.0.24: the front is no longer one rigid extrusion. Every 15-35° sector is somewhere in its own breaking cycle
    /// (<see cref="BreakingWaveState"/>): swelling taller, pitching its lip forward into a plunging barrel, or collapsing
    /// into a whitewater bore whose foot surges ahead, and every stretch goes round that cycle every 2-3 s. Its back is a
    /// broad gentle slope (<see cref="RearSlopeDepth"/>) and two lower swells follow it out (<see cref="SwellTrain"/>),
    /// so it is a wave train rising out of the sea, not a tube on glass. Two counter-phased whitewater curtains pour
    /// down its face, and two dense arcs of tumbling spray and boiling foam face the camera
    /// (<see cref="CameraArcStartDeg"/>) on top of the thinner 360° mist ring.
    /// </summary>
    public sealed class TsunamiWaveVisual : MonoBehaviour
    {
        internal const int RadialSegments = 128;
        internal const int ProfileRibs = 12;
        /// <summary>Vertices round the ring: the seam column is repeated so the texture wraps.</summary>
        internal const int Columns = RadialSegments + 1;
        internal const int ApronBands = 4;
        internal const int TextureSize = 256;
        /// <summary>Texture repeats round the ring.</summary>
        internal const float RingTiles = 40f;
        /// <summary>How fast the whitewater climbed the face in 0.0.23, texture lengths per second (now it pours down: <see cref="CurtainScrollPerSecond"/>).</summary>
        internal const float FlowScrollPerSecond = .38f;
        internal const float SubsideSeconds = 6f, EmissionRampSeconds = 5f;
        internal const float ApronHeightM = .40f;
        internal const float Smoothness = .62f, Metallic = .03f, BumpScale = 1.35f;
        private const string SplashKey = "water_splash";

        // ---- 0.0.24: the breaking front
        /// <summary>How far a collapsing sector's foam surges ahead of the foot at most, m.</summary>
        internal const float FootSurgeMaxM = 18f;
        /// <summary>The breaking cycle comes in over the wave's first seconds, s.</summary>
        internal const float BreakingRampSeconds = 1.5f;
        // the curl's and the collapse's reshaping of the cross-section (× wave depth across, × crest up)
        internal const float LipPitch = .13f, BarrelHollow = .035f, LipDroop = .035f;
        internal const float BoreSurge = .03f, LipFall = .03f, CrownSlump = .12f;
        /// <summary>The front's combined height scale eases off from this and never reaches <see cref="FrontHeightCeiling"/>.</summary>
        internal const float FrontHeightKnee = 1.04f, FrontHeightCeiling = 1.16f;
        internal static readonly Color OceanBounce = new Color(.03f, .14f, .19f);

        // ---- 0.0.24: the two whitewater curtains pouring down the face
        internal const float CurtainScrollPerSecond = .55f, CascadeScrollPerSecond = .82f;
        internal const float CurtainOffsetM = .35f, CascadeOffsetM = 1.15f;
        /// <summary>The second curtain's texture is staggered from the first by this much, along and across.</summary>
        internal const float CascadePhase = .5f, CascadeUPhase = .37f;

        // ---- 0.0.24: the swells following the bore
        internal const int SwellRibs = 9;
        internal const float SecondarySwellRatio = .48f, TertiarySwellRatio = .24f;
        /// <summary>A following swell is only drawn this far out from the burst, m; it rises over the next <see cref="SwellRiseM"/>.</summary>
        internal const float SwellMinRadiusM = 40f, SwellRiseM = 160f;
        /// <summary>A swell's crest stands this far into its width from the front; its edges are buried this deep, m.</summary>
        internal const float SwellCrestV = .5f, SwellBuryM = 1.8f;

        // ---- 0.0.24: the camera-facing surf
        internal const float CameraArcDeg = 110f;
        /// <summary>The 360° ring emitters are kept as a thinner distant mist at this share of their 0.0.23 rates.</summary>
        internal const float MistRingShare = .5f;
        internal const float SprayOutwardMps = 24f, SprayUpwardMps = 14f, SprayGravity = 1.6f, SpraySpinDegPerSec = 85f;
        internal const int SprayMaxParticles = 1400, RollerMaxParticles = 1200;
        internal const float RollerOutwardMps = 18f, RollerHeightM = 1.5f, RollerRadiusFactor = .24f, RollerSpinDegPerSec = 60f;
        internal const float RollerSizeMinM = 24f, RollerSizeMaxM = 62f;
        internal const float SurfAlpha = .72f;

        // the cross-section's knots (one rib on each): v, radial offset (× wave depth), height (× crest + metres)
        internal static readonly float[] RibV = { 0f, .10f, .18f, .26f, .32f, .36f, .40f, .44f, .50f, .56f, .75f, 1f };
        private static readonly float[] KnotRadial = { .26f, .20f, .09f, .03f, .04f, .07f, .11f, .08f, 0f, -.08f, -.70f, -1.65f };
        private static readonly float[] KnotCrest = { 0f, 0f, .22f, .55f, .80f, .92f, .965f, .985f, 1f, .985f, .42f, 0f };
        private static readonly float[] KnotSea = { -2.5f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, -2.2f };
        /// <summary>How much of the whitewater layer shows on each rib: the boil at the foot, streaks up the face, the lip and crown.</summary>
        private static readonly float[] RibFlowAlpha = { .85f, .75f, .45f, .35f, .45f, .65f, .90f, .90f, .80f, .60f, .25f, 0f };

        // ---------------------------------------------------------------- pure: the shape

        /// <summary>The wave's depth front to back, m (pure): 2.4 × the crest, held to 45-115 m.</summary>
        internal static float WaveDepth(float crestHeight)
        {
            return Mathf.Clamp(crestHeight * 2.4f, 45f, 115f);
        }

        private static float KnotValue(bool height, int i, float crest, float depth)
        {
            return height ? KnotCrest[i] * crest + KnotSea[i] : KnotRadial[i] * depth;
        }

        private static float Secant(bool height, int i, float crest, float depth)
        {
            return (KnotValue(height, i + 1, crest, depth) - KnotValue(height, i, crest, depth)) / (RibV[i + 1] - RibV[i]);
        }

        /// <summary>The shape-preserving (PCHIP) slope at a knot: no overshoot, so the crown never rises above the crest.</summary>
        private static float KnotSlope(bool height, int i, float crest, float depth)
        {
            int last = RibV.Length - 1;
            if (i == 0) return Secant(height, 0, crest, depth);
            if (i == last) return Secant(height, last - 1, crest, depth);
            float dl = Secant(height, i - 1, crest, depth), dr = Secant(height, i, crest, depth);
            if (dl * dr <= 0f) return 0f;
            float hl = RibV[i] - RibV[i - 1], hr = RibV[i + 1] - RibV[i];
            float w1 = 2f * hr + hl, w2 = hr + 2f * hl;
            return (w1 + w2) / (w1 / dl + w2 / dr);
        }

        private static float Interpolate(bool height, float v, float crest, float depth)
        {
            int last = RibV.Length - 1;
            if (!(v > 0f)) return KnotValue(height, 0, crest, depth);
            if (v >= 1f) return KnotValue(height, last, crest, depth);
            int k = 0;
            while (k < last - 1 && v > RibV[k + 1]) k++;
            float h = RibV[k + 1] - RibV[k];
            float t = (v - RibV[k]) / h;
            float t2 = t * t, t3 = t2 * t;
            return (2f * t3 - 3f * t2 + 1f) * KnotValue(height, k, crest, depth) + (t3 - 2f * t2 + t) * h * KnotSlope(height, k, crest, depth) +
                (-2f * t3 + 3f * t2) * KnotValue(height, k + 1, crest, depth) + (t3 - t2) * h * KnotSlope(height, k + 1, crest, depth);
        }

        /// <summary>
        /// One point of the wave's cross-section (pure), <paramref name="v"/> 0 at the buried foot ahead of the crest to 1
        /// at the back of the swell: the foot 0.26 × depth ahead and 2.5 m under the sea; the steep concave face rising
        /// from the sea at v 0.10 to 0.92 × the crest at 0.36, leaning back then pitching forward into the lip at 0.40;
        /// the rounded crown at the crest height (v 0.50, on the crest's own radius); the swell sweeping back 1.65 × depth
        /// and 2.2 m under the sea. <paramref name="radialOffsetM"/> is outward from the crest's radius.
        /// </summary>
        internal static void ProfilePoint(float v, float crestHeight, float waveDepthM, out float radialOffsetM, out float heightM)
        {
            ProfilePoint(v, crestHeight, waveDepthM, 0f, 0f, out radialOffsetM, out heightM);
        }

        /// <summary>
        /// One point of the cross-section in a stage of breaking (pure, 0.0.24): the 0.0.23 section (exactly, at no curl
        /// and no collapse) reshaped by <paramref name="curlAmount"/> 0-1 (the lip pitching forward up to 0.13 × depth
        /// over a deepening barrel and drooping 0.035 × crest at its tip) and <paramref name="collapseAmount"/> 0-1 (the
        /// lip and crown slumping up to 0.12 × crest, the lip falling back and the lower face surging forward as a bore).
        /// The foot (v 0), the crown (v 0.5) and everything behind it are left where they were.
        /// </summary>
        internal static void ProfilePoint(float v, float crestHeight, float waveDepthM, float curlAmount, float collapseAmount, out float radialOffsetM, out float heightM)
        {
            radialOffsetM = Interpolate(false, v, crestHeight, waveDepthM);
            heightM = Interpolate(true, v, crestHeight, waveDepthM);
            float curl = Mathf.Clamp01(curlAmount), collapse = Mathf.Clamp01(collapseAmount);
            if (!(curl > 0f) && !(collapse > 0f)) return;
            float dr, dh;
            BreakingOffsets(v, curl, collapse, out dr, out dh);
            radialOffsetM += dr * waveDepthM;
            heightM += dh * crestHeight;
        }

        /// <summary>The curl's and the collapse's reshaping of the section at <paramref name="v"/> (pure): across × depth, up × crest; none from the crown back.</summary>
        internal static void BreakingOffsets(float v, float curl, float collapse, out float radialPerDepth, out float heightPerCrest)
        {
            if (!(v > 0f) && !(v < 0f)) v = 0f;
            // the lip pitches out as one piece, symmetric about v 0.40, so the ribs either side of its tip move together
            // and the sheet turns over it without folding
            float lip = 1f - Smooth(0f, .10f, Mathf.Abs(v - .40f));
            float tip = 1f - Smooth(0f, .05f, Mathf.Abs(v - .40f));
            float barrel = Smooth(.12f, .24f, v) * (1f - Smooth(.28f, .37f, v));
            float bore = Smooth(0f, .06f, v) * (1f - Smooth(.14f, .30f, v));
            float slump = Smooth(.28f, .38f, v) * (1f - Smooth(.44f, .50f, v));
            if (v >= .5f) { lip = 0f; tip = 0f; barrel = 0f; bore = 0f; slump = 0f; }
            radialPerDepth = curl * (LipPitch * lip - BarrelHollow * barrel) + collapse * (BoreSurge * bore - LipFall * lip);
            heightPerCrest = -curl * LipDroop * tip - collapse * CrownSlump * slump;
        }

        /// <summary>
        /// Where each stretch of the front is in its breaking cycle (pure, 0.0.24). Four harmonics travel round the ring
        /// (6, 11, 17 and 3 to the turn, so it closes on itself every 2π) at their own rates in time, so at any moment
        /// neighbouring 15-35° sectors are at different stages and any one stretch swells, plunges, collapses and reforms
        /// every 2-3 s. <paramref name="curlPhase"/> 0-1: under 0.3 a rising swell (<paramref name="crestMul"/> up to 1.22,
        /// no pitch); 0.3-0.7 a plunging barrel (<paramref name="pitchForward"/> 0.7-1, peaking at 0.5); over 0.7 a
        /// collapsing whitewater bore (<paramref name="crestMul"/> 0.88 down to 0.74, the pitch relaxing, the foam at the
        /// foot surging up to 18 m forward in <paramref name="radialJitterM"/>).
        /// </summary>
        internal static void BreakingWaveState(float angleRad, float ageSec, out float curlPhase, out float pitchForward, out float crestMul, out float radialJitterM)
        {
            float a = angleRad, t = ageSec;
            float s = .40f * Mathf.Sin(6f * a - 1.9f * t) + .27f * Mathf.Cos(11f * a + 2.4f * t) + .18f * Mathf.Sin(17f * a - 3.1f * t) + .15f * Mathf.Cos(3f * a - .8f * t);
            if (!(s >= -1f && s <= 1f)) s = 0f;
            // a little gain, eased so it never pins at the ends: 0.03-0.97
            float g = 1.3f * s;
            float p = .5f + .5f * g / (1f + .3f * Mathf.Abs(g));
            curlPhase = p;
            crestMul = 1.22f - .48f * p * p * (3f - 2f * p);
            float x = (p - .5f) / .366f;
            pitchForward = Mathf.Clamp01(1f - x * x);
            radialJitterM = FootSurgeMaxM * Smooth(.62f, .95f, p);
        }

        /// <summary>How much of a sector's collapse is under way at <paramref name="curlPhase"/> (pure): 0 to 0.6, all of it from 0.95.</summary>
        internal static float CollapseAmount(float curlPhase)
        {
            return Smooth(.6f, .95f, curlPhase);
        }

        /// <summary>How strongly the front breaks (pure): coming in over the first 1.5 s, and less for a small yield.</summary>
        internal static float BreakingStrength(float ageSec, float scale)
        {
            return Smooth(0f, BreakingRampSeconds, ageSec) * Mathf.Clamp(scale, .4f, 1f);
        }

        /// <summary>
        /// How much of the curl and collapse a section this tall for its depth can take (pure): all of it from a crest of
        /// 0.28 × its depth (every crest over 12.5 m), less for a low wave held to the 45 m depth floor, so a plunging
        /// lip stays in scale with the wave and the sheet never folds over it.
        /// </summary>
        internal static float BreakingAspect(float crestHeight, float waveDepthM)
        {
            return Mathf.Clamp01(3.6f * crestHeight / Mathf.Max(1f, waveDepthM));
        }

        /// <summary>
        /// The front's height scale (pure): the undulation's and the breaking cycle's together, eased off from 1.04 so the
        /// crown never stands higher than 1.16 × the crest the sweep strikes with.
        /// </summary>
        internal static float FrontHeightScale(float organicMul, float crestMul)
        {
            float x = organicMul * crestMul;
            if (!(x > FrontHeightKnee)) return x;
            float d = x - FrontHeightKnee, room = FrontHeightCeiling - FrontHeightKnee;
            return FrontHeightKnee + room * d / (d + room);
        }

        /// <summary>How much of the foot's surge a point of the section takes (pure): all of it at the foot, none from v 0.2 up.</summary>
        internal static float FootSurgeWeight(float v)
        {
            return 1f - Smooth(0f, .2f, v);
        }

        /// <summary>The broad back of the bore, m (pure, 0.0.24): 3.8 × the crest, 95-210 m, so it rises gently out of the sea.</summary>
        internal static float RearSlopeDepth(float crestHeight)
        {
            return Mathf.Clamp(crestHeight * 3.8f, 95f, 210f);
        }

        /// <summary>
        /// A softened vertex normal (pure): the curl's underside never faces straight down into black shadow, and near
        /// the foot (v under 0.14) the water's normal leans up towards the sea's own so there is no dark seam.
        /// </summary>
        internal static Vector3 SoftenNormal(Vector3 n, float v)
        {
            if (n.y < 0f) n.y *= .25f;
            float lift = .6f * (1f - Smooth(0f, .14f, v));
            if (lift > 0f) n = n + (Vector3.up - n) * lift;
            float len = n.magnitude;
            return len > 1e-6f ? n / len : Vector3.up;
        }

        /// <summary>
        /// The living front (pure): three harmonics round the ring (5, 11 and 19 to the turn, so it closes on itself)
        /// drifting with time; the height ×0.84-1.16 and the front ±11 m in and out.
        /// </summary>
        internal static void OrganicWaveFactor(float angleRad, float ageSec, out float heightMul, out float radialJitterM)
        {
            float a = angleRad, t = ageSec;
            heightMul = 1f + .08f * Mathf.Sin(5f * a + .65f * t) + .05f * Mathf.Sin(11f * a - 1.05f * t) + .03f * Mathf.Sin(19f * a + 1.75f * t);
            radialJitterM = 6f * Mathf.Sin(5f * a + .65f * t + 1.3f) + 3.5f * Mathf.Sin(11f * a - 1.05f * t + .4f) + 1.5f * Mathf.Sin(19f * a + 1.75f * t + 2.1f);
        }

        /// <summary>The wave's height scale (pure): 1 until its last 6 s, then easing to 0 at <see cref="PoseidonTsunamiEffect.Seconds"/>.</summary>
        internal static float SubsidenceFactor(float ageSec)
        {
            float start = PoseidonTsunamiEffect.Seconds - SubsideSeconds;
            if (!(ageSec > start)) return 1f;
            if (ageSec >= PoseidonTsunamiEffect.Seconds) return 0f;
            float u = (ageSec - start) / SubsideSeconds;
            return 1f - u * u * (3f - 2f * u);
        }

        /// <summary>A height as the wave sinks (pure): scaled down and drawn 3 m under the sea when gone.</summary>
        internal static float SubsideHeight(float heightM, float factor)
        {
            return heightM * factor - (1f - factor) * 3f;
        }

        /// <summary>The spray's emission scale (pure): 1 until the last 5 s, then down to 0.</summary>
        internal static float EmissionFade(float ageSec)
        {
            float start = PoseidonTsunamiEffect.Seconds - EmissionRampSeconds;
            if (!(ageSec > start)) return 1f;
            if (ageSec >= PoseidonTsunamiEffect.Seconds) return 0f;
            float u = (ageSec - start) / EmissionRampSeconds;
            return 1f - u * u * (3f - 2f * u);
        }

        /// <summary>Crest spray per second (pure): with the ring's length, 70-300.</summary>
        internal static float CrestEmissionRate(float radiusM)
        {
            return Mathf.Clamp(radiusM * .09f, 70f, 300f);
        }

        /// <summary>Foot boil per second (pure): 60-240.</summary>
        internal static float FootEmissionRate(float radiusM)
        {
            return Mathf.Clamp(radiusM * .075f, 60f, 240f);
        }

        /// <summary>
        /// How much of the swell's reach behind the crest fits inside the ring (pure): near the burst the back of the
        /// wave is drawn in so it never crosses the centre.
        /// </summary>
        internal static float RearCompression(float radiusM, float waveDepthM)
        {
            return Mathf.Clamp01(radiusM * .85f / Mathf.Max(1f, 1.65f * waveDepthM));
        }

        /// <summary>The foam apron's reach (pure): from just ahead of the crest back by 140-340 m, never inside 30 m.</summary>
        internal static void ApronRadii(float radiusM, float crestHeight, out float outerM, out float innerM)
        {
            float trailWidth = Mathf.Clamp(120f + radiusM * .06f, 140f, 340f);
            outerM = radiusM + WaveDepth(crestHeight) * .18f;
            innerM = Mathf.Max(30f, radiusM - trailWidth);
        }

        /// <summary>
        /// The bore's vertices, normals and tangents for this frame (pure), <see cref="Columns"/> × <see cref="ProfileRibs"/>,
        /// index rib × Columns + column, in the wave's own space (the burst's point on the sea at the origin, x = sin, z = cos).
        /// Normals by central differences round the ring and across the profile, facing out of the front and up off the back.
        /// While it sinks the curl relaxes with the height, so the sheet never folds.
        /// 0.0.24: each column is cut in its own stage of breaking (<see cref="BreakingWaveState"/> through the 7-argument
        /// <see cref="ProfilePoint(float, float, float, float, float, out float, out float)"/>), its back sweeps out over
        /// <see cref="RearSlopeDepth"/>, a collapsing sector's foot surges ahead, and the normals are softened at the foot
        /// and under the curl (<see cref="SoftenNormal"/>).
        /// </summary>
        internal static void BuildWaveGeometry(float radiusM, float crestHeight, float ageSec, float scale, Vector3[] vertices, Vector3[] normals, Vector4[] tangents)
        {
            float depth = WaveDepth(crestHeight);
            float rearDepth = RearSlopeDepth(crestHeight);
            float back = RearCompression(radiusM, rearDepth);
            float rearScale = rearDepth / depth * back;
            float fade = SubsidenceFactor(ageSec);
            float jitterScale = Mathf.Clamp(scale, .4f, 1f);
            // the breaking relaxes as the wave sinks, with its curl; a low wave on the 45 m floor of the depth curls less
            float breaking = BreakingStrength(ageSec, scale) * fade * BreakingAspect(crestHeight, depth);
            float surgeScale = breaking * Mathf.Clamp(crestHeight / 40f, .35f, 1f);
            var colR = new float[ProfileRibs];
            var colH = new float[ProfileRibs];
            for (int j = 0; j < Columns; j++)
            {
                // the seam column is the first one again, exactly
                int jj = j == RadialSegments ? 0 : j;
                float a = jj * (2f * Mathf.PI / RadialSegments);
                float sin = jj == 0 ? 0f : Mathf.Sin(a), cos = jj == 0 ? 1f : Mathf.Cos(a);
                float phase, pitch, crestMul, surge;
                BreakingWaveState(a, ageSec, out phase, out pitch, out crestMul, out surge);
                float curl = pitch * breaking, collapse = CollapseAmount(phase) * breaking;
                for (int i = 0; i < ProfileRibs; i++)
                {
                    float r, h;
                    ProfilePoint(RibV[i], crestHeight, depth, curl, collapse, out r, out h);
                    if (RibV[i] > .5f) r *= rearScale;
                    // as it sinks the curl relaxes into a plain slope, so the flattening sheet never folds over itself
                    // (pinned at the crown, so the crest stays on the crest's own radius)
                    float relaxed = RibV[i] <= .5f ? Mathf.Lerp(.26f * depth, 0f, RibV[i] / .5f) : Mathf.Lerp(0f, -1.65f * rearDepth * back, (RibV[i] - .5f) / .5f);
                    colR[i] = Mathf.Lerp(relaxed, r, fade);
                    colH[i] = h;
                }
                float mul, jitter;
                OrganicWaveFactor(a, ageSec, out mul, out jitter);
                float heightMul = FrontHeightScale(mul, 1f + (crestMul - 1f) * breaking);
                jitter *= jitterScale;
                float footSurge = surge * surgeScale;
                for (int i = 0; i < ProfileRibs; i++)
                {
                    float rr = Mathf.Max(2f, radiusM + colR[i] + jitter + footSurge * FootSurgeWeight(RibV[i]));
                    float y = SubsideHeight(colH[i] * heightMul, fade);
                    vertices[i * Columns + j] = new Vector3(sin * rr, y, cos * rr);
                }
            }
            if (normals == null) return;
            for (int i = 0; i < ProfileRibs; i++)
            {
                int down = Math.Max(0, i - 1), up = Math.Min(ProfileRibs - 1, i + 1);
                for (int j = 0; j < Columns; j++)
                {
                    int left = j == 0 ? RadialSegments - 1 : j - 1;
                    int right = j == RadialSegments ? 1 : j + 1;
                    Vector3 tu = vertices[i * Columns + right] - vertices[i * Columns + left];
                    Vector3 tv = vertices[up * Columns + j] - vertices[down * Columns + j];
                    Vector3 n = Vector3.Cross(tu, tv);
                    float len = n.magnitude;
                    normals[i * Columns + j] = SoftenNormal(len > 1e-6f ? n / len : Vector3.up, RibV[i]);
                    if (tangents != null)
                    {
                        float lu = tu.magnitude;
                        Vector3 t = lu > 1e-6f ? tu / lu : Vector3.right;
                        tangents[i * Columns + j] = new Vector4(t.x, t.y, t.z, 1f);
                    }
                }
            }
        }

        /// <summary>The foam apron's vertices (pure): <see cref="Columns"/> × (bands + 1) rings, the leading one following the front's undulation.</summary>
        internal static void BuildApronGeometry(float radiusM, float crestHeight, float ageSec, float scale, Vector3[] vertices)
        {
            float outer, inner;
            ApronRadii(radiusM, crestHeight, out outer, out inner);
            float jitterScale = Mathf.Clamp(scale, .4f, 1f);
            for (int j = 0; j < Columns; j++)
            {
                int jj = j == RadialSegments ? 0 : j;
                float a = jj * (2f * Mathf.PI / RadialSegments);
                float sin = jj == 0 ? 0f : Mathf.Sin(a), cos = jj == 0 ? 1f : Mathf.Cos(a);
                float mul, jitter;
                OrganicWaveFactor(a, ageSec, out mul, out jitter);
                for (int k = 0; k <= ApronBands; k++)
                {
                    float f = k / (float)ApronBands;
                    float rr = Mathf.Max(1f, Mathf.Lerp(outer, inner, f) + jitter * jitterScale * (1f - f));
                    vertices[k * Columns + j] = new Vector3(sin * rr, ApronHeightM, cos * rr);
                }
            }
        }

        /// <summary>The triangles of a grid <see cref="Columns"/> wide and <paramref name="rows"/> high, facing along +u × +v.</summary>
        internal static int[] GridTriangles(int rows)
        {
            var tris = new int[RadialSegments * (rows - 1) * 6];
            int n = 0;
            for (int i = 0; i < rows - 1; i++)
                for (int j = 0; j < RadialSegments; j++)
                {
                    int a = i * Columns + j, b = a + 1, c = a + Columns, d = c + 1;
                    tris[n++] = a; tris[n++] = b; tris[n++] = c;
                    tris[n++] = b; tris[n++] = d; tris[n++] = c;
                }
            return tris;
        }

        // ---------------------------------------------------------------- pure: the swells following the bore (0.0.24)

        /// <summary>How far behind the bore's crest the secondary swell rolls, m (pure): 110 m + 1.4 × the crest, 115-185 m.</summary>
        internal static float SecondarySwellOffset(float crestHeight)
        {
            return Mathf.Clamp(110f + crestHeight * 1.4f, 115f, 185f);
        }

        /// <summary>How far behind the bore's crest the tertiary swell rolls, m (pure): 230 m + 2.2 × the crest, 235-340 m.</summary>
        internal static float TertiarySwellOffset(float crestHeight)
        {
            return Mathf.Clamp(230f + crestHeight * 2.2f, 235f, 340f);
        }

        /// <summary>
        /// One of the swells following the bore out (pure): <paramref name="train"/> 1 the secondary (0.48 × the crest,
        /// 70-140 m across), 2 the tertiary (0.24 × the crest, 80-170 m across). False (and no height) until its crest is
        /// more than 40 m out; it rises to its full height over the next 160 m, so it never pops in.
        /// </summary>
        internal static bool SwellTrain(float radiusM, float crestHeight, int train, out float swellRadiusM, out float swellHeightM, out float widthM)
        {
            bool second = train == 1;
            swellRadiusM = radiusM - (second ? SecondarySwellOffset(crestHeight) : TertiarySwellOffset(crestHeight));
            widthM = second ? Mathf.Clamp(crestHeight * 3f, 70f, 140f) : Mathf.Clamp(crestHeight * 3.6f, 80f, 170f);
            if (!(swellRadiusM > SwellMinRadiusM))
            {
                swellHeightM = 0f;
                return false;
            }
            swellHeightM = (second ? SecondarySwellRatio : TertiarySwellRatio) * crestHeight * Smooth(SwellMinRadiusM, SwellMinRadiusM + SwellRiseM, swellRadiusM);
            return true;
        }

        /// <summary>A swell's rise across it (pure): 0 at its front (v 0) and back (v 1) edges, 1 at its crest (v 0.5, on a rib), a smooth sinusoidal roll between.</summary>
        internal static float SwellBell(float v)
        {
            return v <= SwellCrestV ? Smooth(0f, SwellCrestV, v) : 1f - Smooth(SwellCrestV, 1f, v);
        }

        /// <summary>One point of a swell's cross-section (pure): from half its width ahead of its crest to half behind, its edges buried 1.8 m.</summary>
        internal static void SwellProfilePoint(float v, float swellHeightM, float widthM, out float radialOffsetM, out float heightM)
        {
            float bell = SwellBell(v);
            radialOffsetM = widthM * (SwellCrestV - v);
            heightM = swellHeightM * bell - SwellBuryM * (1f - bell);
        }

        /// <summary>Where on the bore's albedo a swell's rib samples (pure): the deep ocean at its edges, the sunlit sea on its crest.</summary>
        internal static float SwellUvV(float v)
        {
            return .97f - .30f * SwellBell(v);
        }

        /// <summary>The swells' breaking cycle and undulation are the bore's own, turned and delayed so they never move in step with it.</summary>
        internal static void SwellPhase(int train, float angleRad, float ageSec, out float angle, out float age)
        {
            angle = angleRad + (train == 1 ? 1.7f : 3.1f);
            age = ageSec - (train == 1 ? 1.1f : 2.3f);
        }

        /// <summary>
        /// A following swell's vertices and normals (pure), <see cref="Columns"/> × <see cref="SwellRibs"/>, index rib ×
        /// Columns + column: rolling round the ring with its own phase of the undulation and of the breaking cycle (at
        /// under half its strength), drawn in near the burst and sinking away with the bore.
        /// </summary>
        internal static void BuildSwellGeometry(int train, float swellRadiusM, float swellHeightM, float widthM, float ageSec, float scale, Vector3[] vertices, Vector3[] normals)
        {
            float fade = SubsidenceFactor(ageSec);
            float jitterScale = Mathf.Clamp(scale, .4f, 1f) * .6f;
            float back = Mathf.Clamp01(swellRadiusM * .85f / Mathf.Max(1f, (1f - SwellCrestV) * widthM));
            for (int j = 0; j < Columns; j++)
            {
                int jj = j == RadialSegments ? 0 : j;
                float a = jj * (2f * Mathf.PI / RadialSegments);
                float sin = jj == 0 ? 0f : Mathf.Sin(a), cos = jj == 0 ? 1f : Mathf.Cos(a);
                float sa, st;
                SwellPhase(train, a, ageSec, out sa, out st);
                float phase, pitch, crestMul, surge, mul, jitter;
                BreakingWaveState(sa, st, out phase, out pitch, out crestMul, out surge);
                OrganicWaveFactor(sa, st, out mul, out jitter);
                float heightMul = mul * (1f + .45f * (crestMul - 1f));
                for (int i = 0; i < SwellRibs; i++)
                {
                    float r, h;
                    SwellProfilePoint(i / (float)(SwellRibs - 1), swellHeightM, widthM, out r, out h);
                    if (r < 0f) r *= back;
                    float rr = Mathf.Max(2f, swellRadiusM + r + jitter * jitterScale);
                    vertices[i * Columns + j] = new Vector3(sin * rr, SubsideHeight(h * heightMul, fade), cos * rr);
                }
            }
            if (normals != null) SheetNormals(vertices, SwellRibs, normals);
        }

        /// <summary>Unit normals of a ring sheet by central differences (pure), facing along +u × +v.</summary>
        internal static void SheetNormals(Vector3[] vertices, int rows, Vector3[] normals)
        {
            for (int i = 0; i < rows; i++)
            {
                int down = Math.Max(0, i - 1), up = Math.Min(rows - 1, i + 1);
                for (int j = 0; j < Columns; j++)
                {
                    int left = j == 0 ? RadialSegments - 1 : j - 1;
                    int right = j == RadialSegments ? 1 : j + 1;
                    Vector3 tu = vertices[i * Columns + right] - vertices[i * Columns + left];
                    Vector3 tv = vertices[up * Columns + j] - vertices[down * Columns + j];
                    Vector3 n = new Vector3(tu.y * tv.z - tu.z * tv.y, tu.z * tv.x - tu.x * tv.z, tu.x * tv.y - tu.y * tv.x);
                    float len = n.magnitude;
                    normals[i * Columns + j] = len > 1e-6f ? n / len : Vector3.up;
                }
            }
        }

        /// <summary>The whitewater on the secondary swell's crest (pure): only where that stretch is collapsing, 0.8 at most.</summary>
        internal static float SwellFoamAlpha(float v, float curlPhase)
        {
            float band = Smooth(.20f, .45f, v) * (1f - Smooth(.55f, .80f, v));
            return .8f * band * Smooth(.45f, .85f, curlPhase);
        }

        /// <summary>The secondary swell's whitewater patches this frame (pure), one alpha per vertex of its sheet.</summary>
        internal static void BuildSwellFoamColours(float ageSec, Color32[] colours)
        {
            for (int j = 0; j < Columns; j++)
            {
                int jj = j == RadialSegments ? 0 : j;
                float sa, st, phase, pitch, crestMul, surge;
                SwellPhase(1, jj * (2f * Mathf.PI / RadialSegments), ageSec, out sa, out st);
                BreakingWaveState(sa, st, out phase, out pitch, out crestMul, out surge);
                for (int i = 0; i < SwellRibs; i++)
                    colours[i * Columns + j] = new Color32(255, 255, 255, ToByte(SwellFoamAlpha(i / (float)(SwellRibs - 1), phase)));
            }
        }

        // ---------------------------------------------------------------- pure: the whitewater curtains (0.0.24)

        /// <summary>The 0.0.23 whitewater layer's alpha at <paramref name="v"/> (pure), between its ribs.</summary>
        internal static float FlowAlphaAt(float v)
        {
            if (!(v > 0f)) return RibFlowAlpha[0];
            int last = RibV.Length - 1;
            if (v >= 1f) return RibFlowAlpha[last];
            int k = 0;
            while (k < last - 1 && v > RibV[k + 1]) k++;
            return Mathf.Lerp(RibFlowAlpha[k], RibFlowAlpha[k + 1], (v - RibV[k]) / (RibV[k + 1] - RibV[k]));
        }

        /// <summary>
        /// How much of a whitewater curtain shows at <paramref name="v"/> on a stretch at <paramref name="curlPhase"/> (pure),
        /// 0-1: <paramref name="layer"/> 0 the sheet 0.35 m off the face (the 0.0.23 layer, thickening as the lip
        /// plunges and most of all as it collapses), 1 the curtain 1.15 m off pouring from the lip down the face and the
        /// boil at the foot, full once the lip has gone over (late in the plunge and through the collapse), thin over a rising swell.
        /// </summary>
        internal static float CurtainAlpha(int layer, float v, float curlPhase)
        {
            float x = (curlPhase - .5f) / .366f;
            float plunge = Mathf.Clamp01(1f - x * x);
            float collapse = CollapseAmount(curlPhase);
            if (layer == 0) return Mathf.Clamp01(FlowAlphaAt(v) * (.55f + .30f * plunge + .45f * collapse));
            float pour = Smooth(.16f, .34f, v) * (1f - Smooth(.46f, .56f, v));
            float boil = 1f - Smooth(.04f, .16f, v);
            // the curtain pours once the lip has gone over: thin on a rising swell, full late in the plunge and through the collapse
            float over = Smooth(.35f, .65f, curlPhase);
            return Mathf.Clamp01(.85f * pour * (.12f + .88f * over) + .70f * boil * (.35f + .65f * collapse));
        }

        /// <summary>A curtain's alpha this frame (pure), one per vertex of the bore's grid, following each column's stage of breaking.</summary>
        internal static void BuildCurtainColours(int layer, float ageSec, Color32[] colours)
        {
            for (int j = 0; j < Columns; j++)
            {
                int jj = j == RadialSegments ? 0 : j;
                float phase, pitch, crestMul, surge;
                BreakingWaveState(jj * (2f * Mathf.PI / RadialSegments), ageSec, out phase, out pitch, out crestMul, out surge);
                for (int i = 0; i < ProfileRibs; i++)
                    colours[i * Columns + j] = new Color32(255, 255, 255, ToByte(CurtainAlpha(layer, RibV[i], phase)));
            }
        }

        // ---------------------------------------------------------------- pure: the camera-facing surf (0.0.24)

        /// <summary>
        /// The Y rotation, degrees 0-360 (pure), to give a flat Circle emitter shape (rotated 90° about X, so its arc runs
        /// from bearing 90° + yaw back towards bearing 90° + yaw - arc) so its <paramref name="arcDeg"/> arc is centred on
        /// the camera's bearing from <paramref name="epicenter"/> (bearing = atan2(x, z), 0° along +z, 90° along +x). A
        /// camera straight over the burst (or no reading) faces the arc along +z.
        /// </summary>
        internal static float CameraArcStartDeg(Vector3 epicenter, Vector3 cameraPos, float arcDeg)
        {
            float dx = cameraPos.x - epicenter.x, dz = cameraPos.z - epicenter.z;
            float d2 = dx * dx + dz * dz;
            float bearing = d2 > 1e-4f && !float.IsInfinity(d2) ? Mathf.Atan2(dx, dz) * Mathf.Rad2Deg : 0f;
            float arc = float.IsNaN(arcDeg) ? 0f : arcDeg;
            return Mathf.Repeat(bearing - 90f + arc * .5f, 360f);
        }

        /// <summary>The bearing, degrees, of the point <paramref name="thetaDeg"/> round such an arc (pure): 90° + yaw - θ.</summary>
        internal static float ArcPointBearingDeg(float yawDeg, float thetaDeg)
        {
            return Mathf.Repeat(90f + yawDeg - thetaDeg, 360f);
        }

        /// <summary>The plunging spray thrown off the lip towards the camera, per second (pure): 140-280 with the ring's size.</summary>
        internal static float PlungeSprayRate(float radiusM)
        {
            return Mathf.Clamp(radiusM * .06f, 140f, 280f);
        }

        /// <summary>The boiling foam rollers at the foot towards the camera, per second (pure): 120-220.</summary>
        internal static float PlungeRollerRate(float radiusM)
        {
            return Mathf.Clamp(radiusM * .05f, 120f, 220f);
        }

        /// <summary>The plunging spray's cloud sizes, m (pure): 0.9-1.9 × the crest, held to 22-52 and 36-82 m.</summary>
        internal static void PlungeSpraySize(float crestHeight, out float minM, out float maxM)
        {
            minM = Mathf.Clamp(crestHeight * .9f, 22f, 52f);
            maxM = Mathf.Clamp(crestHeight * 1.9f, 36f, 82f);
        }

        /// <summary>
        /// How fast the crest is running out, m/s (pure), from two frames of its radius: the surf is thrown off at this
        /// plus its own burst so it rides with the wave instead of being left behind it. <paramref name="fallback"/> when
        /// no time has passed.
        /// </summary>
        internal static float CrestSpeedMps(float prevRadiusM, float prevAgeSec, float radiusM, float ageSec, float fallback)
        {
            float dt = ageSec - prevAgeSec;
            if (!(dt > 1e-4f)) return fallback;
            float speed = (radiusM - prevRadiusM) / dt;
            return speed >= 0f && speed <= 400f ? speed : Mathf.Clamp(float.IsNaN(speed) ? fallback : speed, 0f, 400f);
        }

        // ---------------------------------------------------------------- pure: the textures

        private static float Hash01(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)x * 374761393u + (uint)y * 668265263u + (uint)seed * 2246822519u;
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFFu) / 16777215f;
            }
        }

        private static int Wrap(int i, int period)
        {
            if (period <= 0) return i;
            int m = i % period;
            return m < 0 ? m + period : m;
        }

        /// <summary>Value noise on a lattice that repeats every <paramref name="px"/> × <paramref name="py"/> cells (pure).</summary>
        private static float PeriodicNoise(float x, float y, int px, int py, int seed)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            float fx = x - xi, fy = y - yi;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            int x0 = Wrap(xi, px), x1 = Wrap(xi + 1, px), y0 = Wrap(yi, py), y1 = Wrap(yi + 1, py);
            float a = Hash01(x0, y0, seed), b = Hash01(x1, y0, seed), c = Hash01(x0, y1, seed), d = Hash01(x1, y1, seed);
            return (a + (b - a) * fx) + ((c + (d - c) * fx) - (a + (b - a) * fx)) * fy;
        }

        /// <summary>Seamless fractal noise over the unit square (pure), 0-1: <paramref name="fx"/> × <paramref name="fy"/> cells at the first octave.</summary>
        private static float Fbm(float u, float v, int fx, int fy, int octaves, int seed)
        {
            float sum = 0f, amp = 1f, total = 0f;
            for (int o = 0; o < octaves; o++)
            {
                int px = fx << o, py = fy << o;
                sum += amp * PeriodicNoise(u * px, v * py, px, py, seed + o * 101);
                total += amp;
                amp *= .5f;
            }
            return sum / total;
        }

        private static float Smooth(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static byte ToByte(float f)
        {
            return (byte)Mathf.Clamp(Mathf.RoundToInt(f * 255f), 0, 255);
        }

        private static Color Hex(int rgb)
        {
            return new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);
        }

        internal static readonly Color FootFoam = Hex(0xCFEAF0), FootTurquoise = Hex(0x62B2C4), WallDeep = Hex(0x0E4D64),
            WallTurquoise = Hex(0x26849E), CrestFoam = Hex(0xECF6F9), RearDeep = Hex(0x0C455A);
        /// <summary>The game's own sunlit cerulean sea (0.0.24): the wave's foot and back blend into it with no seam.</summary>
        internal static readonly Color OceanSunlit = Hex(0x156782), OceanDeep = Hex(0x115A74);

        /// <summary>
        /// The bore's albedo (pure, sRGB, row 0 at the foot): across the cross-section v, the frothy turquoise-white
        /// boil at the buried foot (0-0.08), then the sea's own sunlit cerulean where the face leaves it (0.08-0.14) rising
        /// and lit to turquoise up the wall (0.14-0.34), the churning white lip and crown with ragged tongues of foam
        /// hanging down the face (0.34-0.55), and the back slope easing from the sunlit sea into the game's open-ocean
        /// cerulean (0.65-1, 0.0.24: no darker than the sea round it); streaked up the face, seamless round the ring.
        /// </summary>
        internal static Color32[] BuildWaveAlbedoPixels(int size)
        {
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)(size - 1);
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float streak = Fbm(u, v, 24, 3, 4, 11);
                    float turb = Fbm(u, v, 8, 8, 4, 23);
                    float tongue = Fbm(u, 0f, 20, 1, 3, 37);
                    // the plunging foot: froth thickest at the very bottom
                    float froth = Mathf.Clamp01(.35f + 1.1f * (turb - .5f) + .55f * (1f - v / .14f));
                    Color c = Color.Lerp(FootTurquoise, FootFoam, froth);
                    // the wall leaves the sea in the sea's own sunlit cerulean and rises into backlit turquoise, streaked
                    Color wall = Color.Lerp(OceanSunlit, WallTurquoise, Smooth(.12f, .34f, v)) * (.88f + .24f * streak);
                    c = Color.Lerp(c, wall, Smooth(.07f, .13f, v));
                    // the lip and crown, tongues of foam hanging down the face
                    float foamStart = .34f - .13f * tongue * tongue;
                    float lip = Smooth(foamStart - .025f, foamStart + .015f, v) * (1f - Smooth(.53f, .60f, v));
                    Color foam = Color.Lerp(CrestFoam, Color.Lerp(WallTurquoise, CrestFoam, .55f), .25f * Mathf.Clamp01(1.6f * (turb - .45f)));
                    c = Color.Lerp(c, foam, lip);
                    // the broad back: frothy turquoise behind the crown easing into the sunlit sea, then the open ocean
                    float rt = Smooth(.55f, .65f, v);
                    Color rear = Color.Lerp(Color.Lerp(WallTurquoise, FootTurquoise, .35f), OceanSunlit, rt);
                    rear = Color.Lerp(rear, OceanDeep, Smooth(.65f, .90f, v));
                    rear = Color.Lerp(rear, CrestFoam, Smooth(.58f, .72f, turb) * (1f - Smooth(.55f, .80f, v)) * .7f);
                    c = Color.Lerp(c, rear, Smooth(.53f, .60f, v));
                    // soft, low-contrast light on the back so it lies on the sea like the sea
                    float shade = Mathf.Lerp(.93f + .14f * streak, .95f + .06f * streak, Smooth(.60f, .75f, v));
                    pixels[y * size + x] = new Color32(ToByte(c.r * shade), ToByte(c.g * shade), ToByte(c.b * shade), 255);
                }
            }
            return pixels;
        }

        /// <summary>
        /// The bore's tangent-space normal map (pure, linear, seamless both ways): rolling ripples and finer chop drawn out
        /// up the face; encoded (n + 1) / 2 in RGB with A = 1, which also reads right through Unity's RG/AG unpacking.
        /// </summary>
        internal static Color32[] BuildWaveNormalPixels(int size)
        {
            var height = new float[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size, v = y / (float)size;
                    height[y * size + x] = Fbm(u, v, 16, 16, 4, 51) + .5f * Fbm(u, v, 48, 6, 2, 67);
                }
            const float strength = 8f;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int xl = Wrap(x - 1, size), xr = Wrap(x + 1, size), yd = Wrap(y - 1, size), yu = Wrap(y + 1, size);
                    float dx = (height[y * size + xr] - height[y * size + xl]) * .5f * strength;
                    float dy = (height[yu * size + x] - height[yd * size + x]) * .5f * strength;
                    float inv = 1f / Mathf.Sqrt(dx * dx + dy * dy + 1f);
                    float nx = -dx * inv, ny = -dy * inv, nz = inv;
                    pixels[y * size + x] = new Color32(ToByte(nx * .5f + .5f), ToByte(ny * .5f + .5f), ToByte(nz * .5f + .5f), 255);
                }
            return pixels;
        }

        /// <summary>Streaks of whitewater (pure, seamless both ways), drawn out along v: white, the streaks in the alpha.</summary>
        internal static Color32[] BuildWhitewaterStreakPixels(int size)
        {
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size, v = y / (float)size;
                    float streak = Fbm(u, v, 32, 4, 4, 71);
                    float body = Fbm(u, v, 8, 8, 3, 83);
                    float a = Smooth(.42f, .78f, streak) * (.45f + .55f * body);
                    pixels[y * size + x] = new Color32(240, 248, 250, ToByte(a));
                }
            return pixels;
        }

        /// <summary>
        /// The second, outer curtain (pure, 0.0.24, seamless both ways): tumbling sheets of aerated whitewater drawn out
        /// down the face, their edges torn ragged by fine noise; bluish where thin, white where thick, the sheets in the alpha.
        /// </summary>
        internal static Color32[] BuildCascadeCurtainPixels(int size)
        {
            var pixels = new Color32[size * size];
            Color thin = Hex(0xBFE3EC), thick = Hex(0xF4FAFC);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size, v = y / (float)size;
                    float sheet = Fbm(u, v, 28, 2, 4, 131);
                    float tumble = Fbm(u, v, 12, 12, 3, 149);
                    float fringe = Fbm(u, v, 64, 64, 2, 157);
                    float n = .65f * sheet + .35f * tumble + .22f * (fringe - .5f);
                    float a = Smooth(.47f, .55f, n) * (.55f + .45f * tumble);
                    Color c = Color.Lerp(thin, thick, Smooth(.40f, .80f, tumble));
                    pixels[y * size + x] = new Color32(ToByte(c.r), ToByte(c.g), ToByte(c.b), ToByte(a));
                }
            return pixels;
        }

        /// <summary>The apron's alpha across it (pure), v 0 at the leading edge to 1 at the trailing: 0, up to 0.72 just behind the wave, back to 0.</summary>
        internal static float ApronEnvelope(float v)
        {
            if (v <= .12f) return .72f * Smooth(0f, .12f, v);
            return .72f * (1f - Smooth(.12f, 1f, v));
        }

        /// <summary>
        /// The trailing foam apron (pure, sRGB, row 0 at the leading edge, seamless round the ring): churned streaky
        /// whitewater whose alpha is 0 at the leading edge, peaks at 0.72 just behind the wave and is gone at the trailing edge.
        /// </summary>
        internal static Color32[] BuildFoamApronPixels(int size)
        {
            var pixels = new Color32[size * size];
            Color thin = Hex(0x9FD3DD), thick = Hex(0xF0F8FA);
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)(size - 1);
                float envelope = ApronEnvelope(v);
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float boil = Fbm(u, v, 24, 10, 4, 91);
                    float streak = Fbm(u, v, 40, 3, 3, 97);
                    float m = Mathf.Clamp(.35f + 1.3f * (.6f * boil + .4f * streak - .5f) + .3f, .35f, 1f);
                    Color c = Color.Lerp(thin, thick, m);
                    pixels[y * size + x] = new Color32(ToByte(c.r), ToByte(c.g), ToByte(c.b), ToByte(envelope * m));
                }
            }
            return pixels;
        }

        // ---------------------------------------------------------------- the Unity shell

        private static Texture2D albedoTex, normalTex, streakTex, apronTex, curtainTex;

        private Mesh waveMesh, flowMesh, cascadeMesh, apronMesh, swellFoamMesh;
        private MeshRenderer waveRenderer, flowRenderer, cascadeRenderer, apronRenderer, swellFoamRenderer;
        private Material waveMaterial, flowMaterial, cascadeMaterial, apronMaterial, swellFoamMaterial;
        private ParticleSystem crestSpray, footFoam, plungeSpray, plungeRollers;
        private Vector3[] waveVerts, flowVerts, cascadeVerts, apronVerts, swellFoamVerts;
        private Vector3[] waveNormals;
        private Vector4[] waveTangents;
        private Color32[] flowColours, cascadeColours, swellFoamColours;
        // 0.0.24: the secondary [0] and tertiary [1] swells
        private Mesh[] swellMeshes;
        private MeshRenderer[] swellRenderers;
        private Vector3[][] swellVerts, swellNormals;
        private float lastRadius = float.NaN, lastAge, rideSpeed, arcYaw;

        private static Texture2D MakeTexture(string name, Color32[] pixels, bool linear, bool clampV)
        {
            var tex = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, true, linear) { name = name, hideFlags = HideFlags.HideAndDontSave };
            tex.SetPixels32(pixels);
            tex.wrapModeU = TextureWrapMode.Repeat;
            tex.wrapModeV = clampV ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;
            tex.Apply(true, true);
            return tex;
        }

        private static void EnsureTextures()
        {
            if (!albedoTex) albedoTex = MakeTexture("UT_TsunamiAlbedo", BuildWaveAlbedoPixels(TextureSize), false, true);
            if (!normalTex) normalTex = MakeTexture("UT_TsunamiNormal", BuildWaveNormalPixels(TextureSize), true, false);
            if (!streakTex) streakTex = MakeTexture("UT_TsunamiStreaks", BuildWhitewaterStreakPixels(TextureSize), false, false);
            if (!apronTex) apronTex = MakeTexture("UT_TsunamiApron", BuildFoamApronPixels(TextureSize), false, true);
            if (!curtainTex) curtainTex = MakeTexture("UT_TsunamiCascade", BuildCascadeCurtainPixels(TextureSize), false, false);
        }

        /// <summary>
        /// The wet, lit, two-sided water of the bore and its swells: URP Lit, else Standard, else the sprite shader.
        /// 0.0.24: softer (smoothness 0.62) with a faint emissive bounce of the sunlit sea, so the underside of the curl
        /// is never a black pipe.
        /// </summary>
        private static Material WaterMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader) shader = Shader.Find("Standard");
            if (!shader) shader = Shader.Find("Sprites/Default");
            if (!shader) return null;
            var m = new Material(shader) { name = "UT_TsunamiWater", hideFlags = HideFlags.HideAndDontSave };
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", albedoTex);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", albedoTex);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
            if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
            if (m.HasProperty("_BumpMap"))
            {
                m.SetTexture("_BumpMap", normalTex);
                if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", BumpScale);
                m.EnableKeyword("_NORMALMAP");
            }
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", Smoothness);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", Smoothness);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", Metallic);
            // the sea's light bounced up under the curl
            if (m.HasProperty("_EmissionColor"))
            {
                m.SetColor("_EmissionColor", OceanBounce);
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            // seen from ahead or from behind
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            return m;
        }

        /// <summary>
        /// A see-through, alpha-blended material for foam: the sprite shader every build of the game has (the same one
        /// the mod's splashes use), else URP's particle shader set to transparent, else the built-in one. Never opaque.
        /// </summary>
        private static Material FoamMaterial(string name, Texture2D tex)
        {
            Shader shader = Shader.Find("Sprites/Default");
            bool urp = false;
            if (!shader) { shader = Shader.Find("Universal Render Pipeline/Particles/Unlit"); urp = shader; }
            if (!shader) shader = Shader.Find("Particles/Standard Unlit");
            if (!shader) return null;
            var m = new Material(shader) { name = name, hideFlags = HideFlags.HideAndDontSave };
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (urp || m.HasProperty("_SrcBlend"))
            {
                if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
                if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
                if (m.HasProperty("_Mode")) m.SetFloat("_Mode", 2f);
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.EnableKeyword("_ALPHABLEND_ON");
            }
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            m.renderQueue = 3000;
            return m;
        }

        private MeshRenderer Child(string name, Mesh mesh, Material material, bool shadows, out MeshFilter filter)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = shadows ? ShadowCastingMode.TwoSided : ShadowCastingMode.Off;
            r.receiveShadows = shadows;
            return r;
        }

        private static Mesh GridMesh(string name, int rows, Vector3[] verts, Vector2[] uv, Color32[] colours)
        {
            var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
            mesh.MarkDynamic();
            mesh.vertices = verts;
            mesh.uv = uv;
            if (colours != null) mesh.colors32 = colours;
            mesh.triangles = GridTriangles(rows);
            return mesh;
        }

        /// <summary>The wave's visual on <paramref name="parent"/> (the tsunami's own object at the burst's point on the sea).</summary>
        internal static TsunamiWaveVisual Attach(Transform parent, float radiusM, float crestHeight, float scale)
        {
            var go = new GameObject("UT_TsunamiWave");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            var visual = go.AddComponent<TsunamiWaveVisual>();
            visual.Build();
            visual.UpdateWave(radiusM, crestHeight, 0f, scale);
            return visual;
        }

        private void Build()
        {
            EnsureTextures();
            // 1: the bore and the two whitewater curtains pouring down it
            int n = Columns * ProfileRibs;
            waveVerts = new Vector3[n]; flowVerts = new Vector3[n]; cascadeVerts = new Vector3[n];
            waveNormals = new Vector3[n]; waveTangents = new Vector4[n];
            flowColours = new Color32[n]; cascadeColours = new Color32[n];
            var uv = new Vector2[n];
            var cuv = new Vector2[n];
            for (int i = 0; i < ProfileRibs; i++)
                for (int j = 0; j < Columns; j++)
                {
                    float u = j / (float)RadialSegments * RingTiles;
                    uv[i * Columns + j] = new Vector2(u, RibV[i]);
                    // the outer curtain's sheets a little broader than the inner's
                    cuv[i * Columns + j] = new Vector2(u * .8f, RibV[i]);
                    flowColours[i * Columns + j] = new Color32(255, 255, 255, ToByte(RibFlowAlpha[i]));
                    cascadeColours[i * Columns + j] = new Color32(255, 255, 255, 0);
                }
            MeshFilter filter;
            waveMesh = GridMesh("UT_TsunamiBore", ProfileRibs, waveVerts, uv, null);
            waveMaterial = WaterMaterial();
            if (waveMaterial) waveRenderer = Child("UT_TsunamiBore", waveMesh, waveMaterial, true, out filter);
            flowMesh = GridMesh("UT_TsunamiFlow", ProfileRibs, flowVerts, uv, flowColours);
            flowMaterial = FoamMaterial("UT_TsunamiFlow", streakTex);
            if (flowMaterial) flowRenderer = Child("UT_TsunamiFlow", flowMesh, flowMaterial, false, out filter);
            cascadeMesh = GridMesh("UT_TsunamiCascade", ProfileRibs, cascadeVerts, cuv, cascadeColours);
            cascadeMaterial = FoamMaterial("UT_TsunamiCascade", curtainTex);
            if (cascadeMaterial)
            {
                cascadeMaterial.renderQueue = 3001;
                cascadeRenderer = Child("UT_TsunamiCascade", cascadeMesh, cascadeMaterial, false, out filter);
            }
            // 3: the foam apron behind it
            int an = Columns * (ApronBands + 1);
            apronVerts = new Vector3[an];
            var auv = new Vector2[an];
            var anormals = new Vector3[an];
            for (int k = 0; k <= ApronBands; k++)
                for (int j = 0; j < Columns; j++)
                {
                    auv[k * Columns + j] = new Vector2(j / (float)RadialSegments * RingTiles, k / (float)ApronBands);
                    anormals[k * Columns + j] = Vector3.up;
                }
            var white = new Color32[an];
            for (int i = 0; i < an; i++) white[i] = new Color32(255, 255, 255, 255);
            apronMesh = GridMesh("UT_TsunamiApron", ApronBands + 1, apronVerts, auv, white);
            apronMesh.normals = anormals;
            apronMaterial = FoamMaterial("UT_TsunamiApron", apronTex);
            if (apronMaterial) apronRenderer = Child("UT_TsunamiApron", apronMesh, apronMaterial, false, out filter);
            // 0.0.24: the secondary and tertiary swells following it out, in the bore's own water, and the secondary's whitewater
            int sn = Columns * SwellRibs;
            var suv = new Vector2[sn];
            var fuv = new Vector2[sn];
            for (int i = 0; i < SwellRibs; i++)
                for (int j = 0; j < Columns; j++)
                {
                    float sv = i / (float)(SwellRibs - 1);
                    suv[i * Columns + j] = new Vector2(j / (float)RadialSegments * RingTiles, SwellUvV(sv));
                    fuv[i * Columns + j] = new Vector2(j / (float)RadialSegments * RingTiles * .6f, sv);
                }
            swellMeshes = new Mesh[2];
            swellRenderers = new MeshRenderer[2];
            swellVerts = new Vector3[2][];
            swellNormals = new Vector3[2][];
            for (int k = 0; k < 2; k++)
            {
                string name = k == 0 ? "UT_TsunamiSwell2" : "UT_TsunamiSwell3";
                swellVerts[k] = new Vector3[sn];
                swellNormals[k] = new Vector3[sn];
                swellMeshes[k] = GridMesh(name, SwellRibs, swellVerts[k], suv, null);
                if (waveMaterial) swellRenderers[k] = Child(name, swellMeshes[k], waveMaterial, true, out filter);
            }
            swellFoamVerts = new Vector3[sn];
            swellFoamColours = new Color32[sn];
            swellFoamMesh = GridMesh("UT_TsunamiSwellFoam", SwellRibs, swellFoamVerts, fuv, swellFoamColours);
            swellFoamMaterial = FoamMaterial("UT_TsunamiSwellFoam", streakTex);
            if (swellFoamMaterial) swellFoamRenderer = Child("UT_TsunamiSwellFoam", swellFoamMesh, swellFoamMaterial, false, out filter);
            // 2: the distant 360° mist off the crest and at the foot, and the dense surf on the arc facing the camera
            Material splash = StoreWake.Surface(SplashKey);
            if (splash)
            {
                crestSpray = RingEmitter("UT_TsunamiCrestSpray", splash, 1800, 2.4f, 3.8f, 16f, 9f, .45f, .80f, 3, .05f);
                footFoam = RingEmitter("UT_TsunamiFootFoam", splash, 1400, 1.6f, 2.8f, 4f, 2.5f, .2f, .85f, 1, .06f);
                plungeSpray = CameraArcEmitter("UT_TsunamiPlungeSpray", splash, SprayMaxParticles, 2.2f, 3.4f, SprayOutwardMps, SprayUpwardMps,
                    SprayGravity, 3, SpraySpinDegPerSec);
                plungeRollers = CameraArcEmitter("UT_TsunamiPlungeRollers", splash, RollerMaxParticles, 2.2f, 3.8f, RollerOutwardMps, 2f,
                    .12f, 1, RollerSpinDegPerSec);
            }
        }

        /// <summary>A flat ring emitter of the splash atlas, emitting nothing until <see cref="UpdateWave"/> sets its rate.</summary>
        private ParticleSystem RingEmitter(string name, Material material, int most, float lifeMin, float lifeMax, float outward, float upward,
            float gravity, float alpha, int cell, float thickness)
        {
            var go = new GameObject(name);
            go.SetActive(false);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = true; main.loop = true; main.duration = 5f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            main.startSpeed = new ParticleSystem.MinMaxCurve(outward * .75f, outward * 1.15f);
            main.startSize = new ParticleSystem.MinMaxCurve(10f, 20f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.2832f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = gravity;
            main.maxParticles = most;
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 100f;
            shape.radiusThickness = thickness;
            shape.arc = 360f;
            shape.rotation = new Vector3(90f, 0f, 0f);       // the circle lies flat on the sea, emitting outward
            shape.randomDirectionAmount = .15f;
            var emission = ps.emission;
            emission.rateOverTime = 0f;
            var velocity = ps.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.World;
            velocity.x = new ParticleSystem.MinMaxCurve(0f, 0f);
            velocity.y = new ParticleSystem.MinMaxCurve(upward * .75f, upward * 1.2f);
            velocity.z = new ParticleSystem.MinMaxCurve(0f, 0f);
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1.3f, AnimationCurve.EaseInOut(0f, .55f, 1f, 1f));
            var sheet = ps.textureSheetAnimation;
            sheet.enabled = true; sheet.numTilesX = 2; sheet.numTilesY = 2;
            sheet.startFrame = new ParticleSystem.MinMaxCurve((cell + .02f) / 4f);
            sheet.frameOverTime = 0f;
            var fade = ps.colorOverLifetime;
            fade.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(alpha, .2f), new GradientAlphaKey(alpha * .85f, .6f), new GradientAlphaKey(0f, 1f) });
            fade.color = gradient;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            go.SetActive(true);
            return ps;
        }

        /// <summary>
        /// 0.0.24: a dense arc emitter (<see cref="CameraArcDeg"/> of the ring) kept facing the camera by
        /// <see cref="AimCameraArcs"/>: big soft clouds of the splash atlas tumbling as they fly (±<paramref name="spinDegPerSec"/>),
        /// fading 0 -> 0.72 -> 0.
        /// </summary>
        private ParticleSystem CameraArcEmitter(string name, Material material, int most, float lifeMin, float lifeMax, float outward, float upward,
            float gravity, int cell, float spinDegPerSec)
        {
            ParticleSystem ps = RingEmitter(name, material, most, lifeMin, lifeMax, outward, upward, gravity, SurfAlpha, cell, .04f);
            var shape = ps.shape;
            shape.arc = CameraArcDeg;
            shape.randomDirectionAmount = .22f;
            var spin = ps.rotationOverLifetime;
            spin.enabled = true;
            spin.z = new ParticleSystem.MinMaxCurve(-spinDegPerSec * Mathf.Deg2Rad, spinDegPerSec * Mathf.Deg2Rad);
            var fade = ps.colorOverLifetime;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(.86f, .94f, .97f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(SurfAlpha, .25f), new GradientAlphaKey(SurfAlpha * .8f, .65f), new GradientAlphaKey(0f, 1f) });
            fade.color = gradient;
            var size = ps.sizeOverLifetime;
            size.size = new ParticleSystem.MinMaxCurve(1.35f, AnimationCurve.EaseInOut(0f, .6f, 1f, 1f));
            return ps;
        }

        /// <summary>The wave this frame: its crest's radius and height (both already at the yield's scale), its age and that scale.</summary>
        internal void UpdateWave(float radiusM, float crestHeight, float ageSec, float scale)
        {
            float fade = SubsidenceFactor(ageSec);
            bool shown = fade > 0f;
            float depth = WaveDepth(crestHeight);
            float reach = radiusM + depth * .45f + FootSurgeMaxM + 15f;
            var bounds = new Bounds(new Vector3(0f, crestHeight * .55f, 0f), new Vector3(2f * reach, crestHeight * 1.3f + 12f, 2f * reach));
            // 1: the bore and its two curtains, each column in its own stage of breaking
            if (waveMesh)
            {
                BuildWaveGeometry(radiusM, crestHeight, ageSec, scale, waveVerts, waveNormals, waveTangents);
                waveMesh.vertices = waveVerts;
                waveMesh.normals = waveNormals;
                waveMesh.tangents = waveTangents;
                waveMesh.bounds = bounds;
                // the whitewater stands off the water, so it never fights it for depth
                for (int i = 0; i < waveVerts.Length; i++)
                {
                    flowVerts[i] = waveVerts[i] + waveNormals[i] * CurtainOffsetM;
                    cascadeVerts[i] = waveVerts[i] + waveNormals[i] * CascadeOffsetM;
                }
                flowMesh.vertices = flowVerts;
                BuildCurtainColours(0, ageSec, flowColours);
                flowMesh.colors32 = flowColours;
                flowMesh.bounds = bounds;
                if (cascadeMesh)
                {
                    cascadeMesh.vertices = cascadeVerts;
                    BuildCurtainColours(1, ageSec, cascadeColours);
                    cascadeMesh.colors32 = cascadeColours;
                    cascadeMesh.bounds = bounds;
                }
            }
            if (waveRenderer) waveRenderer.enabled = shown;
            if (flowRenderer) flowRenderer.enabled = shown;
            if (cascadeRenderer) cascadeRenderer.enabled = shown;
            if (flowMaterial)
            {
                // the whitewater pouring down over the curl and the face
                Vector2 offset = new Vector2(0f, Mathf.Repeat(ageSec * CurtainScrollPerSecond, 1f));
                if (flowMaterial.HasProperty("_MainTex")) flowMaterial.SetTextureOffset("_MainTex", offset);
                if (flowMaterial.HasProperty("_BaseMap")) flowMaterial.SetTextureOffset("_BaseMap", offset);
                flowMaterial.color = new Color(1f, 1f, 1f, fade);
            }
            if (cascadeMaterial)
            {
                // the outer curtain faster, staggered along and across from the inner one
                Vector2 offset = new Vector2(CascadeUPhase, Mathf.Repeat(ageSec * CascadeScrollPerSecond + CascadePhase, 1f));
                if (cascadeMaterial.HasProperty("_MainTex")) cascadeMaterial.SetTextureOffset("_MainTex", offset);
                if (cascadeMaterial.HasProperty("_BaseMap")) cascadeMaterial.SetTextureOffset("_BaseMap", offset);
                cascadeMaterial.color = new Color(1f, 1f, 1f, fade);
            }
            // 3: the apron, fading in as the wave forms and out as it sinks
            if (apronMesh)
            {
                BuildApronGeometry(radiusM, crestHeight, ageSec, scale, apronVerts);
                apronMesh.vertices = apronVerts;
                apronMesh.bounds = new Bounds(Vector3.zero, new Vector3(2f * reach, 2f, 2f * reach));
            }
            if (apronRenderer) apronRenderer.enabled = shown;
            if (apronMaterial)
            {
                apronMaterial.SetTextureOffset(apronMaterial.HasProperty("_BaseMap") && !apronMaterial.HasProperty("_MainTex") ? "_BaseMap" : "_MainTex",
                    new Vector2(Mathf.Repeat(ageSec * .012f, 1f), .012f * Mathf.Sin(ageSec * 1.7f)));
                apronMaterial.color = new Color(1f, 1f, 1f, fade * Mathf.Clamp01(ageSec / 1.5f));
            }
            // 0.0.24: the swells following it out
            UpdateSwells(radiusM, crestHeight, ageSec, scale, shown, fade);
            // 2: the distant mist and the boil all round, thinning out over the last 5 s
            float spray = EmissionFade(ageSec);
            if (crestSpray)
            {
                crestSpray.transform.localPosition = new Vector3(0f, crestHeight * .76f, 0f);
                var shape = crestSpray.shape; shape.radius = Mathf.Max(1f, radiusM);
                var main = crestSpray.main; main.startSize = new ParticleSystem.MinMaxCurve(crestHeight * .65f, crestHeight * 1.35f);
                var emission = crestSpray.emission; emission.rateOverTime = CrestEmissionRate(radiusM) * spray * MistRingShare;
            }
            if (footFoam)
            {
                footFoam.transform.localPosition = new Vector3(0f, 2f, 0f);
                var shape = footFoam.shape; shape.radius = Mathf.Max(1f, radiusM + depth * .22f);
                var main = footFoam.main; main.startSize = new ParticleSystem.MinMaxCurve(crestHeight * .45f, crestHeight * .95f);
                var emission = footFoam.emission; emission.rateOverTime = FootEmissionRate(radiusM) * spray * MistRingShare;
            }
            // 0.0.24: the dense surf on the arc facing the camera, riding out with the crest
            rideSpeed = float.IsNaN(lastRadius) ? 0f : CrestSpeedMps(lastRadius, lastAge, radiusM, ageSec, rideSpeed);
            lastRadius = radiusM; lastAge = ageSec;
            if (plungeSpray || plungeRollers) AimCameraArcs(radiusM, crestHeight, depth, spray);
        }

        /// <summary>The secondary and tertiary swells this frame, each drawn only once it is clear of the burst.</summary>
        private void UpdateSwells(float radiusM, float crestHeight, float ageSec, float scale, bool shown, float fade)
        {
            if (swellMeshes == null) return;
            for (int k = 0; k < 2; k++)
            {
                if (!swellMeshes[k]) continue;
                float r, h, w;
                bool on = SwellTrain(radiusM, crestHeight, k + 1, out r, out h, out w) && shown;
                if (on)
                {
                    BuildSwellGeometry(k + 1, r, h, w, ageSec, scale, swellVerts[k], swellNormals[k]);
                    swellMeshes[k].vertices = swellVerts[k];
                    swellMeshes[k].normals = swellNormals[k];
                    swellMeshes[k].RecalculateTangents();
                    float reach = r + w + 30f;
                    swellMeshes[k].bounds = new Bounds(new Vector3(0f, h * .5f, 0f), new Vector3(2f * reach, h * 1.4f + 8f, 2f * reach));
                    if (k == 0 && swellFoamMesh)
                    {
                        for (int i = 0; i < swellFoamVerts.Length; i++) swellFoamVerts[i] = swellVerts[0][i] + swellNormals[0][i] * .3f;
                        swellFoamMesh.vertices = swellFoamVerts;
                        BuildSwellFoamColours(ageSec, swellFoamColours);
                        swellFoamMesh.colors32 = swellFoamColours;
                        swellFoamMesh.bounds = swellMeshes[0].bounds;
                    }
                }
                if (swellRenderers[k]) swellRenderers[k].enabled = on;
                if (k == 0 && swellFoamRenderer) swellFoamRenderer.enabled = on;
            }
            if (swellFoamMaterial)
            {
                swellFoamMaterial.SetTextureOffset(swellFoamMaterial.HasProperty("_BaseMap") && !swellFoamMaterial.HasProperty("_MainTex") ? "_BaseMap" : "_MainTex",
                    new Vector2(Mathf.Repeat(ageSec * .02f, 1f), Mathf.Repeat(ageSec * .25f, 1f)));
                swellFoamMaterial.color = new Color(1f, 1f, 1f, fade);
            }
        }

        /// <summary>
        /// The two camera-facing surf arcs this frame: turned round the burst to centre on <see cref="Camera.main"/>'s
        /// bearing (<see cref="CameraArcStartDeg"/>), on the crest (the plunging spray, off the lip) and ahead of the foot
        /// (the boiling rollers), thrown out at the crest's own speed plus their burst so they ride with the wave.
        /// </summary>
        private void AimCameraArcs(float radiusM, float crestHeight, float depth, float spray)
        {
            Camera eye = Camera.main;
            if (eye) arcYaw = CameraArcStartDeg(Vector3.zero, transform.InverseTransformPoint(eye.transform.position), CameraArcDeg);
            if (plungeSpray)
            {
                plungeSpray.transform.localPosition = new Vector3(0f, crestHeight * .8f, 0f);
                var shape = plungeSpray.shape;
                shape.radius = Mathf.Max(1f, radiusM);
                shape.rotation = new Vector3(90f, arcYaw, 0f);
                float lo, hi;
                PlungeSpraySize(crestHeight, out lo, out hi);
                var main = plungeSpray.main;
                main.startSize = new ParticleSystem.MinMaxCurve(lo, hi);
                main.startSpeed = new ParticleSystem.MinMaxCurve(rideSpeed + SprayOutwardMps * .75f, rideSpeed + SprayOutwardMps * 1.15f);
                var emission = plungeSpray.emission; emission.rateOverTime = PlungeSprayRate(radiusM) * spray;
            }
            if (plungeRollers)
            {
                plungeRollers.transform.localPosition = new Vector3(0f, RollerHeightM, 0f);
                var shape = plungeRollers.shape;
                shape.radius = Mathf.Max(1f, radiusM + depth * RollerRadiusFactor);
                shape.rotation = new Vector3(90f, arcYaw, 0f);
                var main = plungeRollers.main;
                main.startSize = new ParticleSystem.MinMaxCurve(RollerSizeMinM, RollerSizeMaxM);
                main.startSpeed = new ParticleSystem.MinMaxCurve(rideSpeed + RollerOutwardMps * .75f, rideSpeed + RollerOutwardMps * 1.15f);
                var emission = plungeRollers.emission; emission.rateOverTime = PlungeRollerRate(radiusM) * spray;
            }
        }

        private void OnDestroy()
        {
            if (waveMesh) Destroy(waveMesh);
            if (flowMesh) Destroy(flowMesh);
            if (cascadeMesh) Destroy(cascadeMesh);
            if (apronMesh) Destroy(apronMesh);
            if (swellFoamMesh) Destroy(swellFoamMesh);
            if (swellMeshes != null) foreach (Mesh m in swellMeshes) if (m) Destroy(m);
            if (waveMaterial) Destroy(waveMaterial);
            if (flowMaterial) Destroy(flowMaterial);
            if (cascadeMaterial) Destroy(cascadeMaterial);
            if (apronMaterial) Destroy(apronMaterial);
            if (swellFoamMaterial) Destroy(swellFoamMaterial);
        }
    }
}
