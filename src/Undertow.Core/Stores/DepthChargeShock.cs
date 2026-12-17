using System;

namespace Undertow.Stores
{
    /// <summary>The underwater shock of one airborne depth-charge model (Pass 3A-2).</summary>
    public sealed class DepthChargeSpec
    {
        public string Model;
        public float MassKg;
        /// <summary>Damage at the burst point (the card's hit points), applied to the nearest intact part.</summary>
        public float DirectHp;
        /// <summary>Within this 3D distance the wave keeps 65..100 % of its strength, m.</summary>
        public float InnerRadiusM;
        /// <summary>...and at this one it has died away to nothing, m.</summary>
        public float OuterRadiusM;
        /// <summary>The influence fuse goes off this close to a hostile submarine, 3D m.</summary>
        public float ProximityRadiusM;
        /// <summary>The deepest it can be set to, m.</summary>
        public float MaxDepthM;
        /// <summary>Its depth with no target under it, m.</summary>
        public float DefaultDepthM;
        public float SinkSpeedMps;
        /// <summary>The breach the wave opens in a pressure hull at full strength (0..1 of a compartment).</summary>
        public float HullBreachStrength;
        /// <summary>The size of its blast and water column (1 = DCB-200).</summary>
        public float EffectScale;
        /// <summary>A pod that splits into six DCB-200 in the air (DCB-C6).</summary>
        public bool IsMultiUnit;

        internal DepthChargeSpec(string model, float massKg, float directHp, float innerRadiusM, float outerRadiusM, float proximityRadiusM,
            float maxDepthM, float defaultDepthM, float sinkSpeedMps, float hullBreachStrength, float effectScale, bool isMultiUnit)
        {
            Model = model;
            MassKg = massKg;
            DirectHp = directHp;
            InnerRadiusM = innerRadiusM;
            OuterRadiusM = outerRadiusM;
            ProximityRadiusM = proximityRadiusM;
            MaxDepthM = maxDepthM;
            DefaultDepthM = defaultDepthM;
            SinkSpeedMps = sinkSpeedMps;
            HullBreachStrength = hullBreachStrength;
            EffectScale = effectScale;
            IsMultiUnit = isMultiUnit;
        }
    }

    /// <summary>
    /// Pure arithmetic (Pass 3A-2, no engine calls; checked offline): the 3D hydrostatic pressure wave of an airborne
    /// depth charge - its spherical attenuation, damage and hull breach at a distance, its influence fuse - and the
    /// DCB-C6 pod's six-unit underwater spread (3 rows along the heading × 2 columns across it, staggered depths).
    /// </summary>
    public static class DepthChargeShock
    {
        public enum NuclearDepthContactAction
        {
            IgnoreHoldForSafeEscape = 0,
            DetonateWave = 1,
            SafeDud = 2
        }

        /// <summary>
        /// Disposition when a conventional depth charge (DCB-200 / DCB-500 / DCB-1500 / DCB-C6) contacts solid geometry
        /// before its preset depth fuse fires (v0.0.48 Fix 6): any underwater contact or direct hit on a hostile vessel
        /// triggers the full 3D hydrostatic pressure wave (<c>FinishDepthChargeWave</c>), while dry-land / friendly
        /// surface strikes end safely without an underwater plume.
        /// </summary>
        public enum DepthChargeContactAction
        {
            Ignore = 0,
            DetonateWave = 1,
            SafeDud = 2
        }

        /// <summary>
        /// Pure dry-land / shoreline guard (v0.0.48 B2): sounded water depth at or below 1.0 m is dry land or shoreline,
        /// never open water for an underwater depth-charge hydrostatic wave.
        /// </summary>
        public static bool IsDryLandEntry(float waterDepthM)
        {
            return !float.IsNaN(waterDepthM) && !float.IsInfinity(waterDepthM) && waterDepthM <= 1.0f;
        }

        public static DepthChargeContactAction EvaluateConventionalDepthChargeContact(
            bool inWaterSink, bool overWater, bool hitHostileVessel, bool hitTerrain, bool hitFriendlyOrStructure)
        {
            if (hitTerrain && !overWater) return DepthChargeContactAction.SafeDud;
            if (inWaterSink && overWater) return DepthChargeContactAction.DetonateWave;
            if (hitHostileVessel) return DepthChargeContactAction.DetonateWave;
            if (hitTerrain || hitFriendlyOrStructure) return DepthChargeContactAction.SafeDud;
            return overWater ? DepthChargeContactAction.DetonateWave : DepthChargeContactAction.SafeDud;
        }

        /// <summary>
        /// Pure guard (v0.0.48 Fix 6): when a sinking depth charge's native Missile body is externally destroyed or
        /// disabled underwater before resolving, conventional charges sympathetically fire their pressure wave rather
        /// than vanishing silently; DCB-N15 still honors its 8 s safe-escape window.
        /// </summary>
        public static bool ShouldSympatheticDetonateOnBodyLost(
            bool isDepthCharge, bool isNuclear, bool inWaterSink, float waterAgeSec, bool alreadyResolvedOrScored, bool bodyAlreadyDetonated)
        {
            if (!isDepthCharge || !inWaterSink || alreadyResolvedOrScored || bodyAlreadyDetonated) return false;
            if (isNuclear) return !ShouldHoldOnSeabedForSafeEscape(waterAgeSec);
            return true;
        }

        /// <summary>
        /// Pure sink-phase timeout (v0.0.48 Fix 6): measured against underwater sink age (<c>motion.PhaseTime</c>),
        /// never total elapsed air-fall + sink time, so high-altitude drops into deep water never silently dud.
        /// </summary>
        public static float MaxSinkDurationSeconds(DepthChargeSpec spec, float cardEnduranceSeconds)
        {
            float needed = spec != null ? (spec.MaxDepthM / Math.Max(1f, spec.SinkSpeedMps)) + 30f : 60f;
            return Math.Max(cardEnduranceSeconds, needed);
        }

        /// <summary>
        /// Pure sibling-collision guard (v0.0.48 Fix 6): friendly depth charges dropped together in a salvo or DCB-C6
        /// spread always pass through each other rather than colliding after the 4 s launcher-clearance timer.
        /// </summary>
        public static bool ShouldIgnoreDepthChargeSiblingCollision(bool selfIsDepthCharge, bool otherIsDepthCharge, bool sameFaction)
        {
            return selfIsDepthCharge && otherIsDepthCharge && sameFaction;
        }

        public const string NuclearDepthBombModel = "DCB-N15";
        public const float NuclearYieldKt = 15f;
        public const float NuclearLethalRadiusM = 1100f;
        public const float NuclearBreachRadiusM = 2100f;
        public const float NuclearSafeEscapeSec = 8.0f;
        public const float NuclearDefaultBurstDepthM = 180f;
        public const float NuclearMinBurstDepthM = 35f;
        public const float NuclearShallowFloorDepthM = 10f;
        public const float NuclearMaxBurstDepthM = 260f;

        public static bool IsNuclearDepthBomb(string model)
        {
            return model == NuclearDepthBombModel;
        }

        public static bool CanReleaseNuclearDepthBomb(bool tacticalAllowed)
        {
            return tacticalAllowed;
        }

        public static bool ShouldHoldOnSeabedForSafeEscape(float waterAgeSec)
        {
            return float.IsNaN(waterAgeSec) || waterAgeSec < NuclearSafeEscapeSec;
        }

        /// <summary>
        /// Pure collision/contact disposition for DCB-N15 (B07): while sinking inside the 8 s safe-escape window,
        /// physical/seabed contact holds safely without terminating early; after 8 s underwater it triggers the wave;
        /// dry-land/air impact before water entry ends safely as a dud.
        /// </summary>
        public static NuclearDepthContactAction EvaluateNuclearDepthBombContact(bool inWaterSink, float waterAgeSec)
        {
            if (!inWaterSink) return NuclearDepthContactAction.SafeDud;
            return ShouldHoldOnSeabedForSafeEscape(waterAgeSec)
                ? NuclearDepthContactAction.IgnoreHoldForSafeEscape
                : NuclearDepthContactAction.DetonateWave;
        }

        /// <summary>
        /// Safe mid-water burst depth for DCB-N15 over a sounded seabed (pure), m:
        /// deep water (>= 42 m): min(default 180 m, 0.85 * seabed) inside [35, 260] m;
        /// shallow coastal water ([12, 42) m): clamped to [10 m, seabed - 2 m];
        /// ultra-shallow water (< 12 m): seabed - 2 m (or 0.5 * seabed when seabed < 4 m), always strictly above bottom.
        /// </summary>
        public static float NuclearDepthBombBurstDepth(float seabedDepthM)
        {
            if (float.IsNaN(seabedDepthM) || float.IsInfinity(seabedDepthM) || seabedDepthM <= 0f)
                return NuclearDefaultBurstDepthM;
            if (seabedDepthM < 12f)
                return seabedDepthM >= 4f ? seabedDepthM - 2f : seabedDepthM * 0.5f;
            float scaled = seabedDepthM * 0.85f;
            if (scaled < NuclearMinBurstDepthM)
            {
                float cap = Math.Max(NuclearShallowFloorDepthM, seabedDepthM - 2f);
                return Math.Max(NuclearShallowFloorDepthM, Math.Min(scaled, cap));
            }
            return Math.Min(NuclearMaxBurstDepthM, Math.Min(NuclearDefaultBurstDepthM, scaled));
        }

        /// <summary>Safe-escape fuse rule for DCB-N15 (pure): requires >= 8 s post-entry before detonating at depth or seabed.</summary>
        public static bool ShouldDetonateNuclearDepthBomb(float waterAgeSec, float depthM, float targetBurstDepthM, float seabedDepthM)
        {
            if (float.IsNaN(waterAgeSec) || waterAgeSec < NuclearSafeEscapeSec) return false;
            float goal = targetBurstDepthM > 0f && !float.IsNaN(targetBurstDepthM) ? targetBurstDepthM : NuclearDefaultBurstDepthM;
            float minArmDepth = Math.Min(8f, goal);
            if (float.IsNaN(depthM) || depthM < minArmDepth) return false;
            if (depthM >= goal) return true;
            return !float.IsNaN(seabedDepthM) && !float.IsInfinity(seabedDepthM) && seabedDepthM > 0f &&
                depthM >= Math.Max(0.5f, seabedDepthM - 2f);
        }

        /// <summary>
        /// Pure guard (R2-12): a bodyless local nuclear detonation fallback is allowed only offline/singleplayer;
        /// in multiplayer, DCB-N15 detonation FX must travel through the authoritative native body Mirage RPC.
        /// </summary>
        public static bool ShouldUseBodylessLocalNuclearFallback(bool hasLiveBody, bool isMultiplayer)
        {
            return !hasLiveBody && !isMultiplayer;
        }

        public static DepthChargeSpec SpecFor(string model)
        {
            switch (model)
            {
                case "DCB-200": return new DepthChargeSpec("DCB-200", 200f, 24f, 55f, 100f, 20f, 180f, 50f, 12f, 0.30f, 1.0f, false);
                case "DCB-500": return new DepthChargeSpec("DCB-500", 500f, 48f, 95f, 165f, 30f, 260f, 70f, 15f, 0.55f, 1.5f, false);
                case "DCB-1500": return new DepthChargeSpec("DCB-1500", 1500f, 95f, 165f, 265f, 42f, 380f, 100f, 18f, 0.90f, 2.4f, false);
                case "DCB-C6": return new DepthChargeSpec("DCB-C6", 520f, 24f, 55f, 100f, 20f, 180f, 50f, 12f, 0.30f, 1.0f, true);
                case "DCB-N15": return new DepthChargeSpec("DCB-N15", 850f, 3500f, NuclearLethalRadiusM, NuclearBreachRadiusM, 120f, NuclearMaxBurstDepthM, NuclearDefaultBurstDepthM, 17f, 1.0f, 6.0f, false);
                default: return null;
            }
        }

        /// <summary>
        /// The share of the wave's strength at a 3D distance: 1.0 at the burst falling linearly to 0.65 at the inner
        /// radius, then a quadratic decay to 0 at the outer radius (0 beyond, and for a negative distance).
        /// </summary>
        public static float Attenuation(DepthChargeSpec spec, float dist3D)
        {
            if (spec == null || dist3D < 0f || float.IsNaN(dist3D) || dist3D >= spec.OuterRadiusM) return 0f;
            if (dist3D <= spec.InnerRadiusM) return 1.0f - 0.35f * (dist3D / spec.InnerRadiusM);
            float u = 1f - (dist3D - spec.InnerRadiusM) / (spec.OuterRadiusM - spec.InnerRadiusM);
            return 0.65f * u * u;
        }

        /// <summary>The wave at a 3D distance: damage (hp), the breach it opens and the water already in it.</summary>
        public static void EvaluateWave(DepthChargeSpec spec, float dist3D, out float damageHp, out float breachDelta, out float initialWater)
        {
            float f = Attenuation(spec, dist3D);
            damageHp = spec != null ? spec.DirectHp * f : 0f;
            breachDelta = spec != null ? spec.HullBreachStrength * f : 0f;
            initialWater = spec != null ? 0.14f * spec.HullBreachStrength * f : 0f;
        }

        /// <summary>
        /// The influence fuse: armed below 4 m and above its deepest setting, it fires inside the proximity sphere of
        /// a submarine, or once it is over the boat (inside the inner radius) and down to within 4 m above its depth.
        /// </summary>
        public static bool ShouldTriggerProximity(DepthChargeSpec spec, float currentDepthM, float targetDepthM, float horizontalDistM)
        {
            if (spec == null || currentDepthM < 4f || currentDepthM > spec.MaxDepthM) return false;
            float dy = currentDepthM - targetDepthM;
            float dist3D = (float)Math.Sqrt(horizontalDistM * horizontalDistM + dy * dy);
            return dist3D <= spec.ProximityRadiusM || (horizontalDistM <= spec.InnerRadiusM && currentDepthM >= targetDepthM - 4f);
        }

        // ---------------------------------------------------------------- the DCB-C6 pod's spread

        public const int SpreadCount = 6;
        /// <summary>The pod opens at or below this height, m...</summary>
        public const float SpreadReleaseAltitudeM = 180f;
        /// <summary>...and no sooner than this after its release, s.</summary>
        public const float SpreadMinElapsedSec = 0.85f;
        /// <summary>The pattern's length along the heading: rows at -65, 0, +65 m.</summary>
        public const float SpreadLengthM = 130f;
        /// <summary>...and its width across it: columns at -27.5, +27.5 m.</summary>
        public const float SpreadWidthM = 55f;
        /// <summary>The largest sideways kick a unit is given, m/s.</summary>
        public const float SpreadMaxKickMps = 28f;
        /// <summary>The depths the six units are set to, m (each column 35 / 75 / 120 m).</summary>
        public static readonly float[] StaggeredDepthsM = { 35f, 75f, 120f, 35f, 75f, 120f };

        /// <summary>Whether the pod opens now: low enough after its minimum time, or about to meet the sea.</summary>
        public static bool ShouldSplitSpread(float altitudeM, float elapsedSec, float downSpeedMps)
        {
            return (elapsedSec >= SpreadMinElapsedSec && (altitudeM <= SpreadReleaseAltitudeM || altitudeM <= Math.Max(35f, downSpeedMps * 1.4f))) ||
                   (altitudeM <= 25f && elapsedSec >= 0.2f);
        }

        /// <summary>
        /// One unit of the spread: its place in the pattern (horizontal metres from the pod's aim, rotated to the
        /// heading: 0 = +Z, 90 = +X), the sideways velocity that carries it there over the rest of its fall (at most
        /// <see cref="SpreadMaxKickMps"/>), and the depth it is set to.
        /// </summary>
        public static void ComputeSpreadUnit(int index, float headingDeg, float remainingFallSec, out float offsetX, out float offsetZ,
            out float velKickX, out float velKickZ, out float triggerDepthM)
        {
            if (index < 0) index = 0;
            if (index > SpreadCount - 1) index = SpreadCount - 1;
            int r = (index % 3) - 1;
            float c = index < 3 ? -0.5f : 0.5f;
            float along = r * (SpreadLengthM * 0.5f);
            float across = c * SpreadWidthM;
            double rad = headingDeg * Math.PI / 180.0;
            double sin = Math.Sin(rad), cos = Math.Cos(rad);
            offsetX = (float)(along * sin + across * cos);
            offsetZ = (float)(along * cos - across * sin);
            float t = Math.Max(1.6f, float.IsNaN(remainingFallSec) ? 0f : remainingFallSec);
            float kx = offsetX / t, kz = offsetZ / t;
            float k = (float)Math.Sqrt(kx * kx + kz * kz);
            if (k > SpreadMaxKickMps)
            {
                float s = SpreadMaxKickMps / k;
                kx *= s;
                kz *= s;
            }
            velKickX = kx;
            velKickZ = kz;
            triggerDepthM = StaggeredDepthsM[index];
        }
    }
}
