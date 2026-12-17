using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace Undertow.Stores
{
    /// <summary>What a torpedo's seeker listens or looks for (decides which decoys can pull it off).</summary>
    public enum TorpedoSeekerKind { Inertial = 0, Passive = 1, ActivePassive = 2, WakeHoming = 3 }

    /// <summary>Soft kill (seduce the seeker) or hard kill (destroy the torpedo in the water).</summary>
    public enum CountermeasureLayer { SoftDecoy = 0, HardKill = 1 }

    /// <summary>How a countermeasure moves once it is out of its launcher.</summary>
    public enum CountermeasureMotionKind { HoverJammer = 0, MobileEvasive = 1, TowedStern = 2, HomingInterceptor = 3, BallisticRocketBarrage = 4 }

    /// <summary>One underwater countermeasure model (Core 0.0.27). Speeds m/s, rates deg/s, times s, levels dB.</summary>
    public sealed class CountermeasureSpec
    {
        public string Model, NameZh, NameEn;
        public CountermeasureLayer Layer;
        public CountermeasureMotionKind Motion;
        public float EnduranceSeconds;
        public float CruiseSpeedMps, SinkSpeedMps;
        public float TurnRateDegPerSec, PitchRateDegPerSec;
        public float SourceLevelDb;
        /// <summary>Soft decoy: the reach inside which it can seduce a seeker, m.</summary>
        public float EffectRadiusM;
        /// <summary>Hard kill: blast radius that destroys a torpedo, m.</summary>
        public float KillRadiusM;
        public float MinEngageRangeM, MaxEngageRangeM;
        public int SalvoCount = 1;
        public float SalvoIntervalSec;
        public float TowCableLengthM, TowDepthM;
        /// <summary>How strongly it attracts a passive, an active/passive and a wake-homing seeker (0..1).</summary>
        public float PassiveWeight, ActiveWeight, WakeWeight;
    }

    /// <summary>The six-model countermeasure catalogue (pure, offline-testable).</summary>
    public static class CountermeasureSpecs
    {
        public static readonly CountermeasureSpec Nm2 = new CountermeasureSpec
        {
            Model = "NM-2", NameZh = "喧声弹", NameEn = "Clamor Noise Maker",
            Layer = CountermeasureLayer.SoftDecoy, Motion = CountermeasureMotionKind.HoverJammer,
            EnduranceSeconds = 90f, CruiseSpeedMps = 4f, SinkSpeedMps = 0.15f, SourceLevelDb = 154f, EffectRadiusM = 450f,
            PassiveWeight = 0.80f, ActiveWeight = 0.45f, WakeWeight = 0.00f
        };

        public static readonly CountermeasureSpec Sd5 = new CountermeasureSpec
        {
            Model = "SD-5", NameZh = "幻影机动诱饵", NameEn = "Phantom Mobile Decoy",
            Layer = CountermeasureLayer.SoftDecoy, Motion = CountermeasureMotionKind.MobileEvasive,
            EnduranceSeconds = 150f, CruiseSpeedMps = 6.2f, TurnRateDegPerSec = 24f, SourceLevelDb = 148f, EffectRadiusM = 950f,
            PassiveWeight = 0.85f, ActiveWeight = 0.90f, WakeWeight = 0.15f
        };

        public static readonly CountermeasureSpec Td1 = new CountermeasureSpec
        {
            Model = "TD-1", NameZh = "塞壬拖曳诱饵", NameEn = "Siren Towed Decoy",
            Layer = CountermeasureLayer.SoftDecoy, Motion = CountermeasureMotionKind.TowedStern,
            EnduranceSeconds = 240f, SourceLevelDb = 158f, EffectRadiusM = 1100f, TowCableLengthM = 260f, TowDepthM = 12f,
            PassiveWeight = 0.88f, ActiveWeight = 0.88f, WakeWeight = 0.42f
        };

        public static readonly CountermeasureSpec Md6 = new CountermeasureSpec
        {
            Model = "MD-6", NameZh = "模仿机动诱饵", NameEn = "Mimic Mobile Decoy",
            Layer = CountermeasureLayer.SoftDecoy, Motion = CountermeasureMotionKind.MobileEvasive,
            EnduranceSeconds = 120f, CruiseSpeedMps = 7.2f, TurnRateDegPerSec = 26f, SourceLevelDb = 155f, EffectRadiusM = 900f,
            PassiveWeight = 0.85f, ActiveWeight = 0.85f, WakeWeight = 0.55f
        };

        public static readonly CountermeasureSpec Att16 = new CountermeasureSpec
        {
            Model = "ATT-16", NameZh = "哨兵反鱼雷鱼雷", NameEn = "Picket Anti-Torpedo",
            Layer = CountermeasureLayer.HardKill, Motion = CountermeasureMotionKind.HomingInterceptor,
            EnduranceSeconds = 85f, CruiseSpeedMps = 42f, TurnRateDegPerSec = 65f, PitchRateDegPerSec = 35f, SourceLevelDb = 132f,
            KillRadiusM = 18f, MinEngageRangeM = 80f, MaxEngageRangeM = 2500f, SalvoCount = 1
        };

        public static readonly CountermeasureSpec Atr10 = new CountermeasureSpec
        {
            Model = "ATR-10", NameZh = "栅栏反鱼雷火箭深弹", NameEn = "Palisade Anti-Torpedo Rocket",
            Layer = CountermeasureLayer.HardKill, Motion = CountermeasureMotionKind.BallisticRocketBarrage,
            EnduranceSeconds = 45f, CruiseSpeedMps = 185f, SinkSpeedMps = 24f, SourceLevelDb = 136f,
            KillRadiusM = 24f, MinEngageRangeM = 350f, MaxEngageRangeM = 2500f, SalvoCount = 4, SalvoIntervalSec = 0.22f
        };

        /// <summary>Every model in catalogue order: NM-2, SD-5, TD-1, MD-6, ATT-16, ATR-10.</summary>
        public static readonly ReadOnlyCollection<CountermeasureSpec> All =
            Array.AsReadOnly(new CountermeasureSpec[] { Nm2, Sd5, Td1, Md6, Att16, Atr10 });

        public static CountermeasureSpec For(string model)
        {
            switch (model)
            {
                case "NM-2": return Nm2;
                case "SD-5": return Sd5;
                case "TD-1": return Td1;
                case "MD-6": return Md6;
                case "ATT-16": return Att16;
                case "ATR-10": return Atr10;
                default: return null;
            }
        }

        public static bool IsCountermeasure(string model) { return For(model) != null; }

        public static bool IsSoftDecoy(string model)
        {
            CountermeasureSpec spec = For(model);
            return spec != null && spec.Layer == CountermeasureLayer.SoftDecoy;
        }

        public static bool IsHardKill(string model)
        {
            CountermeasureSpec spec = For(model);
            return spec != null && spec.Layer == CountermeasureLayer.HardKill;
        }
    }

    /// <summary>
    /// The arithmetic of the layered torpedo defence (Core 0.0.27): seeker seduction, the detection and hard-kill
    /// envelopes, intercept lead, the ATR-10 arc and the decoys' own motions. No Unity native calls: every method here
    /// runs in the offline regression on the desktop CLR.
    /// </summary>
    public static class CountermeasureLogic
    {
        /// <summary>Acoustic / warning detection range of an incoming torpedo, m.</summary>
        public const float ThreatDetectRangeM = 6000f;
        /// <summary>The hard-kill intercept envelope, m.</summary>
        public const float HardKillEngageRangeM = 2500f;
        /// <summary>A wire-guided torpedo's operator rejects decoys: the seduction score is multiplied by this.</summary>
        public const float WireGuidanceResistance = 0.65f;
        /// <summary>A seduced torpedo detonates harmlessly once this close to its decoy, m.</summary>
        public const float DecoyDetonationRadiusM = 15f;
        /// <summary>One incoming torpedo is engaged again no sooner than this, s.</summary>
        public const float HardKillReengageSeconds = 10f;
        /// <summary>Own-sonar close warning: a hostile torpedo this near is always known, m.</summary>
        public const float CloseWarningRangeM = 3200f;
        /// <summary>Score at and above which a seeker transfers its lock to the decoy.</summary>
        public const float SeductionThreshold = 0.50f;
        /// <summary>Within this the decoy is heard whatever way the seeker looks, m.</summary>
        public const float SeekerConeBypassM = 150f;
        /// <summary>Cosine of the seeker's half-cone (the same 70 degrees the seeker's acquisition uses).</summary>
        public const float SeekerConeCos = 0.34f;

        // automatic deployment envelopes (TorpedoDefenseController)
        public const float EscortTowedDecoyRangeM = 4000f, EscortMobileDecoyRangeM = 3500f, EscortNoiseMakerRangeM = 1800f;
        public const float EscortMobileDecoyCooldown = 25f, EscortNoiseMakerCooldown = 18f;
        public const float SubMobileDecoyRangeM = 3200f, SubNoiseMakerRangeM = 1500f, SubDecoyCooldown = 20f;
        /// <summary>A hard-kill interceptor that has lost every torpedo self-destructs after this, s.</summary>
        public const float InterceptorLostSeconds = 6f;
        /// <summary>A hard-kill interceptor looks for a new torpedo this far around it, m.</summary>
        public const float InterceptorReacquireRangeM = 1500f;
        /// <summary>Decoys run out over this, ATT-16 runs up over this, s.</summary>
        public const float DecoyRunUpSeconds = 2.5f, InterceptorRunUpSeconds = 1.8f;
        /// <summary>Peak and period of the mobile decoys' serpentine weave.</summary>
        public const float SerpentineAmplitudeDeg = 18f, SerpentineRate = 0.22f, MobileDivergenceDeg = 45f;
        /// <summary>Spacing of the ATR-10 picket line along the target's track, m.</summary>
        public const float Atr10SalvoSpacingM = 24f;
        /// <summary>Core 0.0.30: an ATR-10 salvo is fired at a hostile submarine only this shallow (keel depth), m.</summary>
        public const float Atr10SubMaxDepthM = 60f;
        /// <summary>Core 0.0.30: the hull damage an ATR-10 depth charge does to a submarine inside its kill radius.</summary>
        public const float Atr10SubDamageHp = 10f;
        /// <summary>Rockets of one anti-submarine ATR-10 salvo.</summary>
        public const int Atr10SubSalvoCount = 4;

        /// <summary>
        /// An ATR-10 salvo may be laid on a hostile submarine (Core 0.0.30): within the launcher's 350..2500 m and no
        /// deeper than <see cref="Atr10SubMaxDepthM"/>.
        /// </summary>
        public static bool CanAtr10EngageSubmarine(float distanceM, float subDepthM)
        {
            CountermeasureSpec spec = CountermeasureSpecs.Atr10;
            if (float.IsNaN(distanceM) || float.IsNaN(subDepthM)) return false;
            return distanceM >= spec.MinEngageRangeM && distanceM <= spec.MaxEngageRangeM && subDepthM <= Atr10SubMaxDepthM;
        }

        /// <summary>
        /// A depth charge going off at <paramref name="blast"/> reaches a submarine's hull (pure): the distance from the blast
        /// to the hull's axis (a segment of <paramref name="lengthM"/> along <paramref name="forward"/>), less half the beam,
        /// is within the kill radius.
        /// </summary>
        public static bool Atr10BlastReachesHull(Vector3 blast, Vector3 centre, Vector3 forward, float lengthM, float beamM, float killRadiusM)
        {
            Vector3 axis = forward.sqrMagnitude > 1e-8f ? forward.normalized : Vector3.forward;
            float half = Math.Max(0f, lengthM * .5f);
            float along = Vector3.Dot(blast - centre, axis);
            if (along > half) along = half;
            if (along < -half) along = -half;
            float d = (blast - (centre + axis * along)).magnitude - Math.Max(0f, beamM * .5f);
            return d <= killRadiusM;
        }

        public static TorpedoSeekerKind SeekerKindOf(string torpedoModel)
        {
            switch (torpedoModel)
            {
                case "ST-533": return TorpedoSeekerKind.Inertial;
                case "LT-324": return TorpedoSeekerKind.Passive;
                case "WH-650": return TorpedoSeekerKind.WakeHoming;
                case "HT-533":
                case "LT-324G":
                case "RDT-22":
                case "AShM-300T":
                case "ST-533G":
                case "Poseidon":
                    return TorpedoSeekerKind.ActivePassive;
                default: return TorpedoSeekerKind.Inertial;
            }
        }

        public static float DecoyWeightForSeeker(CountermeasureSpec decoy, TorpedoSeekerKind seeker)
        {
            if (decoy == null || decoy.Layer != CountermeasureLayer.SoftDecoy || seeker == TorpedoSeekerKind.Inertial) return 0f;
            switch (seeker)
            {
                case TorpedoSeekerKind.Passive: return decoy.PassiveWeight;
                case TorpedoSeekerKind.ActivePassive: return decoy.ActiveWeight;
                case TorpedoSeekerKind.WakeHoming: return decoy.WakeWeight;
                default: return 0f;
            }
        }

        /// <summary>
        /// How strongly a decoy pulls a seeker (deterministic, 0 .. ~2.5): its weight for that seeker, its distance
        /// inside its effect radius, how much nearer than the real target it is, its source level over the target's
        /// (not for a wake homer) and the wire operator's resistance.
        /// </summary>
        public static float EvaluateSeekerSeduction(TorpedoSeekerKind seeker, CountermeasureSpec decoy, float decoyDistanceM,
            float targetDistanceM, float decoySourceDb, float targetSourceDb, bool wireGuided, bool inSeekerCone)
        {
            if (float.IsNaN(decoyDistanceM) || decoyDistanceM < 0f) return 0f;
            if (!inSeekerCone && decoyDistanceM > SeekerConeBypassM) return 0f;
            float w = DecoyWeightForSeeker(decoy, seeker);
            if (w <= 0f || decoyDistanceM > decoy.EffectRadiusM) return 0f;
            float distScore = Mathf.Clamp01(1f - decoyDistanceM / Mathf.Max(1f, decoy.EffectRadiusM));
            float prox = 1f;
            if (targetDistanceM > 0f) prox = Mathf.Clamp(targetDistanceM / Mathf.Max(80f, decoyDistanceM), 0.45f, 1.85f);
            float dbGain = seeker == TorpedoSeekerKind.WakeHoming ? 1.0f :
                Mathf.Clamp(1f + (decoySourceDb - targetSourceDb) / 30f, 0.55f, 1.65f);
            float wire = wireGuided ? WireGuidanceResistance : 1.0f;
            return w * (0.35f + 0.65f * distScore) * prox * dbGain * wire;
        }

        public static bool ShouldSeduce(float seductionScore) { return seductionScore >= SeductionThreshold; }

        public static bool CanDetectThreat(float distanceM) { return distanceM >= 0f && distanceM <= ThreatDetectRangeM; }

        public static bool CanEngageHardKill(CountermeasureSpec spec, float distanceM)
        {
            return spec != null && spec.Layer == CountermeasureLayer.HardKill && distanceM >= spec.MinEngageRangeM &&
                distanceM <= Math.Min(HardKillEngageRangeM, spec.MaxEngageRangeM);
        }

        /// <summary>
        /// Where an interceptor at <paramref name="interceptorSpeed"/> meets a target moving in a straight line: the
        /// smallest positive root of |d + v t| = s t. True for an exact collision point within
        /// <paramref name="maxLeadSeconds"/> (0 or less: no limit). Otherwise (no root: a faster target running away,
        /// or a lead longer than the limit) a finite fallback ahead of the target on its track: the head-on closing
        /// time |d| / (s + |v|), clamped. Never NaN.
        /// </summary>
        public static bool ComputeInterceptLead(Vector3 interceptorPos, float interceptorSpeed, Vector3 targetPos, Vector3 targetVel,
            float maxLeadSeconds, out Vector3 interceptPoint, out float timeToIntercept)
        {
            interceptPoint = targetPos;
            timeToIntercept = 0f;
            if (!Finite(interceptorPos) || !Finite(targetPos)) return false;
            if (!Finite(targetVel)) targetVel = Vector3.zero;
            double limit = maxLeadSeconds > 0f ? maxLeadSeconds : double.MaxValue;
            double dx = (double)targetPos.x - interceptorPos.x, dy = (double)targetPos.y - interceptorPos.y, dz = (double)targetPos.z - interceptorPos.z;
            double vx = targetVel.x, vy = targetVel.y, vz = targetVel.z;
            double c = dx * dx + dy * dy + dz * dz;
            if (c < 1e-8) return true;
            double s = float.IsNaN(interceptorSpeed) ? 0.0 : Math.Max(0.0, interceptorSpeed);
            double vv = vx * vx + vy * vy + vz * vz;
            double t = -1.0;
            if (s > 1e-4)
            {
                double a = vv - s * s;
                double b = 2.0 * (dx * vx + dy * vy + dz * vz);
                if (Math.Abs(a) < 1e-6 * Math.Max(1.0, s * s))
                {
                    if (b < -1e-9) t = -c / b;
                }
                else
                {
                    double disc = b * b - 4.0 * a * c;
                    if (disc >= 0.0)
                    {
                        double sq = Math.Sqrt(disc);
                        double t1 = (-b - sq) / (2.0 * a), t2 = (-b + sq) / (2.0 * a);
                        double lo = Math.Min(t1, t2), hi = Math.Max(t1, t2);
                        t = lo > 1e-6 ? lo : hi > 1e-6 ? hi : -1.0;
                    }
                }
            }
            bool exact = t > 0.0 && !double.IsNaN(t) && !double.IsInfinity(t) && t <= limit;
            if (!exact)
            {
                double closing = s + Math.Sqrt(vv);
                t = closing > 1e-4 ? Math.Sqrt(c) / closing : 0.0;
                if (t > limit) t = limit;
                if (double.IsNaN(t) || double.IsInfinity(t) || t < 0.0) t = 0.0;
            }
            timeToIntercept = (float)t;
            interceptPoint = new Vector3((float)(targetPos.x + vx * t), (float)(targetPos.y + vy * t), (float)(targetPos.z + vz * t));
            return exact;
        }

        public static float ComputeAtr10ApexMetres(float horizontalRangeM)
        {
            return Mathf.Clamp(45f + horizontalRangeM * 0.055f, 45f, 160f);
        }

        /// <summary>
        /// The ATR-10's arc as a quadratic Bezier over u in [0, 1] from the launcher to its water entry. The control
        /// point stands above the midpoint at H + sqrt((H - y0)(H - y2)), H = max(y0, y2) + apex, so the arc's top is
        /// exactly at H.
        /// </summary>
        public static Vector3 ComputeAtr10ArcPoint(Vector3 launchPos, Vector3 entryPos, float apexM, float u)
        {
            float t = Mathf.Clamp01(u);
            float peak = Mathf.Max(launchPos.y, entryPos.y) + Mathf.Max(0f, apexM);
            float controlY = peak + Mathf.Sqrt(Mathf.Max(0f, (peak - launchPos.y) * (peak - entryPos.y)));
            Vector3 control = new Vector3((launchPos.x + entryPos.x) * 0.5f, controlY, (launchPos.z + entryPos.z) * 0.5f);
            float a = (1f - t) * (1f - t), b = 2f * t * (1f - t), c = t * t;
            return new Vector3(a * launchPos.x + b * control.x + c * entryPos.x,
                a * launchPos.y + b * control.y + c * entryPos.y,
                a * launchPos.z + b * control.z + c * entryPos.z);
        }

        /// <summary>The length of the ATR-10 arc, by <paramref name="segments"/> straight pieces, m.</summary>
        public static float EstimateArcLength(Vector3 launchPos, Vector3 entryPos, float apexM, int segments)
        {
            int n = Math.Max(2, segments);
            float length = 0f;
            Vector3 prev = launchPos;
            for (int i = 1; i <= n; i++)
            {
                Vector3 p = ComputeAtr10ArcPoint(launchPos, entryPos, apexM, (float)i / n);
                length += (p - prev).magnitude;
                prev = p;
            }
            return length;
        }

        /// <summary>
        /// Where one ATR-10 of a salvo goes into the water: ahead of the torpedo by the whole time of the arc and the
        /// sink to its depth, offset along its track by <paramref name="offsetAlongTrackM"/> (the picket line), on the
        /// sea (y = 0). Global metres. False on non-finite input.
        /// </summary>
        public static bool ComputeAtr10Aim(Vector3 launchPos, Vector3 targetPos, Vector3 targetVel, float offsetAlongTrackM,
            out Vector3 entryPoint, out float apexM, out float flightSeconds, out float sinkSeconds)
        {
            entryPoint = new Vector3(targetPos.x, 0f, targetPos.z);
            apexM = ComputeAtr10ApexMetres(0f);
            flightSeconds = 0f;
            sinkSeconds = 0f;
            if (!Finite(launchPos) || !Finite(targetPos)) return false;
            if (!Finite(targetVel)) targetVel = Vector3.zero;
            CountermeasureSpec spec = CountermeasureSpecs.Atr10;
            Vector3 along = new Vector3(targetVel.x, 0f, targetVel.z);
            along = along.sqrMagnitude > 1e-4f ? along / along.magnitude : Vector3.zero;
            float total = 0f;
            for (int i = 0; i < 4; i++)
            {
                Vector3 predicted = targetPos + targetVel * total;
                entryPoint = new Vector3(predicted.x + along.x * offsetAlongTrackM, 0f, predicted.z + along.z * offsetAlongTrackM);
                float range = Flat(entryPoint - launchPos);
                apexM = ComputeAtr10ApexMetres(range);
                flightSeconds = EstimateArcLength(launchPos, entryPoint, apexM, 16) / spec.CruiseSpeedMps;
                sinkSeconds = Mathf.Max(0f, -predicted.y) / spec.SinkSpeedMps;
                total = flightSeconds + sinkSeconds;
            }
            return Finite(entryPoint);
        }

        /// <summary>Closing speed of a threat on its target (positive: getting nearer), m/s.</summary>
        public static float ClosingSpeed(Vector3 threatPos, Vector3 threatVel, Vector3 ownPos, Vector3 ownVel)
        {
            Vector3 to = ownPos - threatPos;
            float d = to.magnitude;
            if (d < 1e-3f) return 0f;
            return Vector3.Dot(threatVel - ownVel, to / d);
        }

        /// <summary>Compass bearing of a horizontal offset (x east, z north), 0..360 degrees.</summary>
        public static float BearingDeg(float dx, float dz)
        {
            float b = Mathf.Atan2(dx, dz) * Mathf.Rad2Deg;
            return b < 0f ? b + 360f : b;
        }

        /// <summary>The level unit vector of a compass heading.</summary>
        public static Vector3 HeadingVector(float headingDeg)
        {
            float r = headingDeg * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(r), 0f, Mathf.Cos(r));
        }

        /// <summary>
        /// Turns a direction towards another by at most <paramref name="maxYawDeg"/> in heading and
        /// <paramref name="maxPitchDeg"/> in pitch (pitch held within 60 degrees). Unit vector out.
        /// </summary>
        public static Vector3 SteerToward(Vector3 current, Vector3 desired, float maxYawDeg, float maxPitchDeg)
        {
            if (current.sqrMagnitude < 1e-8f) current = Vector3.forward;
            if (desired.sqrMagnitude < 1e-8f) return current.normalized;
            current.Normalize();
            desired.Normalize();
            float yawCur = Mathf.Atan2(current.x, current.z) * Mathf.Rad2Deg;
            float yawDes = Mathf.Atan2(desired.x, desired.z) * Mathf.Rad2Deg;
            float pitchCur = Mathf.Asin(Mathf.Clamp(current.y, -1f, 1f)) * Mathf.Rad2Deg;
            float pitchDes = Mathf.Asin(Mathf.Clamp(desired.y, -1f, 1f)) * Mathf.Rad2Deg;
            float dyaw = DeltaAngle(yawCur, yawDes);
            float yaw = yawCur + Mathf.Clamp(dyaw, -Mathf.Abs(maxYawDeg), Mathf.Abs(maxYawDeg));
            float pitch = Mathf.Clamp(pitchCur + Mathf.Clamp(pitchDes - pitchCur, -Mathf.Abs(maxPitchDeg), Mathf.Abs(maxPitchDeg)), -60f, 60f);
            float yr = yaw * Mathf.Deg2Rad, pr = pitch * Mathf.Deg2Rad;
            float cp = Mathf.Cos(pr);
            return new Vector3(cp * Mathf.Sin(yr), Mathf.Sin(pr), cp * Mathf.Cos(yr));
        }

        /// <summary>Shortest signed difference between two angles, degrees in (-180, 180].</summary>
        public static float DeltaAngle(float from, float to)
        {
            float d = (to - from) % 360f;
            if (d > 180f) d -= 360f;
            if (d <= -180f) d += 360f;
            return d;
        }

        /// <summary>NM-2: lateral drift speed, decelerating linearly to a hover over the run-up, m/s.</summary>
        public static float HoverDriftSpeed(float cruiseSpeed, float secondsInWater)
        {
            return Mathf.Max(0f, cruiseSpeed) * Mathf.Clamp01(1f - Mathf.Max(0f, secondsInWater) / DecoyRunUpSeconds);
        }

        /// <summary>SD-5 / MD-6 / ATT-16: speed during the run-up from an ejection speed to cruise, m/s.</summary>
        public static float RunUpSpeed(float ejectSpeed, float cruiseSpeed, float seconds, float runUpSeconds)
        {
            float f = runUpSeconds > 0f ? Mathf.Clamp01(Mathf.Max(0f, seconds) / runUpSeconds) : 1f;
            return ejectSpeed + (cruiseSpeed - ejectSpeed) * f;
        }

        /// <summary>A mobile decoy's heading: its diverging base course weaving +-18 degrees.</summary>
        public static float SerpentineHeading(float baseHeadingDeg, float age)
        {
            float h = baseHeadingDeg + Mathf.Sin(age * SerpentineRate) * SerpentineAmplitudeDeg;
            h %= 360f;
            return h < 0f ? h + 360f : h;
        }

        /// <summary>A mobile decoy's base course: the launcher's heading turned 45 degrees to the side it is ejected.</summary>
        public static float DivergingHeading(float launcherHeadingDeg, bool starboard)
        {
            float h = (launcherHeadingDeg + (starboard ? MobileDivergenceDeg : -MobileDivergenceDeg)) % 360f;
            return h < 0f ? h + 360f : h;
        }

        /// <summary>
        /// The point <paramref name="distance"/> metres back along a ship's track: from <paramref name="start"/>
        /// (its stern now) through the recorded stern positions, newest first; past the oldest one straight on along
        /// the track's last direction (or <paramref name="fallbackBack"/>). Horizontal only (y = 0).
        /// </summary>
        public static Vector3 PointAlongTrack(Vector3 start, IList<Vector3> crumbsNewestFirst, float distance, Vector3 fallbackBack)
        {
            Vector3 prev = new Vector3(start.x, 0f, start.z);
            float left = Mathf.Max(0f, distance);
            Vector3 lastDir = new Vector3(fallbackBack.x, 0f, fallbackBack.z);
            lastDir = lastDir.sqrMagnitude > 1e-6f ? lastDir.normalized : Vector3.back;
            if (crumbsNewestFirst != null)
            {
                for (int i = 0; i < crumbsNewestFirst.Count; i++)
                {
                    Vector3 p = new Vector3(crumbsNewestFirst[i].x, 0f, crumbsNewestFirst[i].z);
                    Vector3 seg = p - prev;
                    float len = seg.magnitude;
                    if (len < 1e-3f) continue;
                    if (len >= left) return prev + seg * (left / len);
                    left -= len;
                    lastDir = seg / len;
                    prev = p;
                }
            }
            return prev + lastDir * left;
        }

        /// <summary>The TD-1 cable runs straight aft out of the transom fairlead this far before it follows the track, m (0.0.28).</summary>
        public const float TowFairleadLeadM = 2.5f;
        /// <summary>... and blends onto the ship's track over this much more cable, m.</summary>
        public const float TowFairleadBlendM = 12f;
        /// <summary>The cable's sag midway, m.</summary>
        public const float TowCableSagM = 1.2f;

        /// <summary>
        /// A point <paramref name="distanceAlong"/> metres down the TD-1 cable (pure, 0.0.28): the first
        /// <see cref="TowFairleadLeadM"/> leave the stern fairlead straight along <paramref name="back"/> (the ship's aft
        /// direction), then the cable curves smoothly onto the recorded stern track (<see cref="PointAlongTrack"/>) and ends
        /// exactly at the towed body. Horizontal blend; height from the fairlead down to the body with a slight sag. So the
        /// cable never cuts sideways through the hull, even in a hard turn.
        /// </summary>
        public static Vector3 ComputeTowCablePoint(Vector3 stern, Vector3 back, IList<Vector3> crumbsNewestFirst, float distanceAlong,
            float payoutM, Vector3 bodyPos)
        {
            float payout = Mathf.Max(0f, payoutM);
            float d = Mathf.Clamp(distanceAlong, 0f, payout);
            if (payout <= 1e-4f || d >= payout) return bodyPos;
            Vector3 aft = new Vector3(back.x, 0f, back.z);
            aft = aft.sqrMagnitude > 1e-6f ? aft.normalized : Vector3.back;
            Vector3 straight = new Vector3(stern.x, 0f, stern.z) + aft * d;
            Vector3 track = PointAlongTrack(stern, crumbsNewestFirst, d, aft);
            float w = Mathf.Clamp01((d - TowFairleadLeadM) / TowFairleadBlendM);
            w = w * w * (3f - 2f * w);
            Vector3 flat = straight + (track - straight) * w;
            // the last stretch eases onto the body itself, wherever the track says it should be
            float tail = Mathf.Clamp01((d - (payout - TowFairleadBlendM)) / TowFairleadBlendM);
            if (payout > TowFairleadLeadM + TowFairleadBlendM && tail > 0f)
            {
                tail = tail * tail * (3f - 2f * tail);
                Vector3 bodyFlat = new Vector3(bodyPos.x, 0f, bodyPos.z), end = PointAlongTrack(stern, crumbsNewestFirst, payout, aft);
                flat += (bodyFlat - end) * tail;
            }
            float f = d / payout;
            float y = stern.y + (bodyPos.y - stern.y) * f - Mathf.Sin(f * Mathf.PI) * TowCableSagM;
            return new Vector3(flat.x, y, flat.z);
        }

        private static float Flat(Vector3 v) { return Mathf.Sqrt(v.x * v.x + v.z * v.z); }

        private static bool Finite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
                !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        }
    }
}
