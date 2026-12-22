using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Undertow.Acoustics;
using Undertow.Display;
using Undertow.Platform;
using Undertow.Tracks;
using UnityEngine;

namespace Undertow.Stores
{
    /// <summary>
    /// Hands submarine-launched missiles that have native Nuclear Option counterparts (AShM-300, AGM-99, IRM-S2U) over
    /// to Nuclear Option's real Spawner.SpawnMissile (docs/SPEC.md 7.3): from a vertical cell the real missile is
    /// spawned inside the open cell and cold-launched (docs/SPEC.md 9.3, <see cref="SubLaunchColdLaunch"/>); from a
    /// tube or a surface/air release it takes over at the breach. The AShM-300T is a rocket torpedo of Undertow's own
    /// (docs/SPEC.md 9.2) and is never handed to the stock AShM-300.
    /// This gives them stock VLSBooster ignition & physical booster jettison, wing unfold animation, stock flight &
    /// detonation audio, stock M-map icons & radar tracking, vanilla 3rd-person follow camera (with enemy lost-lock
    /// hold), CIWS/SAM interceptability, and real Warhead.Detonate physical hull explosions.
    /// </summary>
    internal static class StockMissileHandoff
    {
        internal const float BreachClearanceM = 3.5f;
        internal const float BoosterLaunchPitchDeg = 82f;
        internal const float BoosterLaunchSpeed = 24f;
        internal const float DirectLaunchPitchDeg = 50f;
        internal const float DirectLaunchSpeed = 32f;

        private static readonly Dictionary<string, MissileDefinition> cachedDefs = new Dictionary<string, MissileDefinition>(StringComparer.Ordinal);
        private static readonly FieldInfo MissileSeekerField = AccessTools.Field(typeof(Missile), "seeker");
        private static readonly FieldInfo MissileInfoField = AccessTools.Field(typeof(Missile), "info");
        private static readonly FieldInfo SeekerTargetField = AccessTools.Field(typeof(MissileSeeker), "targetUnit");
        private static readonly FieldInfo SeekerMissileField = AccessTools.Field(typeof(MissileSeeker), "missile");
        private static readonly FieldInfo OptGuidanceField = AccessTools.Field(typeof(OpticalSeekerCruiseMissile), "guidance");
        private static readonly FieldInfo OptKnownPosField = AccessTools.Field(typeof(OpticalSeekerCruiseMissile), "knownPos");
        private static readonly FieldInfo OptAimPosField = AccessTools.Field(typeof(OpticalSeekerCruiseMissile), "aimPos");
        private static readonly Dictionary<Type, FieldInfo> knownPosFields = new Dictionary<Type, FieldInfo>();
        private static readonly Dictionary<Type, FieldInfo> knownVelFields = new Dictionary<Type, FieldInfo>();
        private static bool installed;

        /// <summary>
        /// Installs a surgical guard on OpticalSeekerCruiseMissile.SlowChecks so submarine-launched map-pin cruise
        /// missiles (with no targetUnit yet) do not self-destruct at t = 10 s before reaching the target area.
        /// Vanilla missiles without SubLaunchGuidanceBridge bypass immediately.
        /// </summary>
        internal static void Install(Harmony harmony)
        {
            if (installed || harmony == null) return;
            MethodInfo slowChecks = AccessTools.Method(typeof(OpticalSeekerCruiseMissile), "SlowChecks");
            MethodInfo prefix = AccessTools.Method(typeof(StockMissileHandoff), "PrefixCruiseSlowChecks");
            if (slowChecks != null && prefix != null)
            {
                harmony.Patch(slowChecks, prefix: new HarmonyMethod(prefix));
                installed = true;
            }
        }

        private static bool PrefixCruiseSlowChecks(OpticalSeekerCruiseMissile __instance)
        {
            if (!__instance || SeekerMissileField == null || SeekerTargetField == null) return true;
            Missile m = SeekerMissileField.GetValue(__instance) as Missile;
            if (!m || m.disabled) return true;
            SubLaunchGuidanceBridge bridge = m.GetComponent<SubLaunchGuidanceBridge>();
            if (!bridge) return true; // untouched vanilla missile
            Unit tgt = SeekerTargetField.GetValue(__instance) as Unit;
            if (tgt && !tgt.disabled) return true; // has a live targetUnit: stock SlowChecks behaves normally

            // Map-pin launch with no targetUnit yet: keep stock radar-alt, tangibility and stall checks without
            // self-detonating solely because targetUnit == null.
            m.UpdateRadarAlt();
            if (m.timeSinceSpawn > 10f && (m.LosingGround() || m.speed < 100f))
                m.Detonate(m.rb ? m.rb.linearVelocity : Vector3.zero, false, false);
            if (!m.IsTangible() && m.timeSinceSpawn > 2f)
                m.SetTangible(true);
            return false;
        }

        /// <summary>Maps Undertow missile model keys to candidate Nuclear Option stock missile names; null if custom-only.</summary>
        internal static string[] StockDefinitionCandidates(string model)
        {
            if (string.IsNullOrEmpty(model)) return null;
            if (model == "AShM-300") return new[] { "AShM-300", "AShM1" };
            if (model == "AGM-99") return new[] { "AGM-99", "AGM99", "AShM-300", "AShM1" };
            if (model == "IRM-S2U") return new[] { "IRM-S2", "IRM-S1" };
            return null;
        }

        internal static bool Supports(string model)
        {
            return StockDefinitionCandidates(model) != null;
        }

        /// <summary>
        /// Computes a clean above-water spawn pose and initial velocity so vanilla Missile.DetectCollisions never
        /// mistakes the breach point for a water impact and VLSBooster pitches cleanly onto the target bearing.
        /// </summary>
        internal static void ComputeLaunchPose(Vector3 breachLocal, float seaY, Vector3 targetLocal, bool hasVlsBooster,
            bool airTarget, out Vector3 spawnLocal, out Quaternion rotation, out Vector3 velocity)
        {
            spawnLocal = new Vector3(breachLocal.x, Mathf.Max(breachLocal.y, seaY) + BreachClearanceM, breachLocal.z);
            Vector3 toTarget = targetLocal - spawnLocal;
            Vector3 flat = new Vector3(toTarget.x, 0f, toTarget.z);
            float flatLen = flat.magnitude;
            Vector3 flatDir = flatLen > 1e-3f ? flat / flatLen : Vector3.forward;

            float pitchDeg;
            float speed;
            if (hasVlsBooster)
            {
                pitchDeg = BoosterLaunchPitchDeg;
                speed = BoosterLaunchSpeed;
            }
            else if (airTarget && flatLen > 1f)
            {
                float directPitch = Mathf.Atan2(Mathf.Max(0f, toTarget.y), flatLen) * Mathf.Rad2Deg;
                pitchDeg = Mathf.Clamp(Mathf.Max(directPitch, 25f), 20f, 75f);
                speed = DirectLaunchSpeed;
            }
            else
            {
                pitchDeg = DirectLaunchPitchDeg;
                speed = DirectLaunchSpeed;
            }

            float rad = pitchDeg * Mathf.Deg2Rad;
            Vector3 launchDir = (flatDir * Mathf.Cos(rad) + Vector3.up * Mathf.Sin(rad)).normalized;
            // For near-vertical pitch, use -flatDir as up fallback if needed so basis is never degenerate.
            Vector3 upRef = Mathf.Abs(Vector3.Dot(launchDir, Vector3.up)) > 0.995f ? -flatDir : Vector3.up;
            rotation = ManagedLookRotation(launchDir, upRef);
            velocity = launchDir * speed;
        }

        /// <summary>Managed orthonormal LookRotation (matches UnityEngine.Quaternion.LookRotation without native ECalls).</summary>
        private static Quaternion ManagedLookRotation(Vector3 forward, Vector3 up)
        {
            Vector3 f = forward.normalized;
            Vector3 r = Vector3.Cross(up, f).normalized;
            Vector3 u = Vector3.Cross(f, r);
            float m00 = r.x, m01 = u.x, m02 = f.x;
            float m10 = r.y, m11 = u.y, m12 = f.y;
            float m20 = r.z, m21 = u.z, m22 = f.z;
            float tr = m00 + m11 + m22;
            float x, y, z, w;
            if (tr > 0f)
            {
                float s = Mathf.Sqrt(tr + 1f) * 2f;
                w = 0.25f * s;
                x = (m21 - m12) / s;
                y = (m02 - m20) / s;
                z = (m10 - m01) / s;
            }
            else if (m00 > m11 && m00 > m22)
            {
                float s = Mathf.Sqrt(1f + m00 - m11 - m22) * 2f;
                w = (m21 - m12) / s;
                x = 0.25f * s;
                y = (m01 + m10) / s;
                z = (m02 + m20) / s;
            }
            else if (m11 > m22)
            {
                float s = Mathf.Sqrt(1f + m11 - m00 - m22) * 2f;
                w = (m02 - m20) / s;
                x = (m01 + m10) / s;
                y = 0.25f * s;
                z = (m12 + m21) / s;
            }
            else
            {
                float s = Mathf.Sqrt(1f + m22 - m00 - m11) * 2f;
                w = (m10 - m01) / s;
                x = (m02 + m20) / s;
                y = (m12 + m21) / s;
                z = 0.25f * s;
            }
            return new Quaternion(x, y, z, w);
        }

        internal static MissileDefinition ResolveDefinition(string model)
        {
            string[] candidates = StockDefinitionCandidates(model);
            if (candidates == null) return null;
            MissileDefinition cached;
            if (cachedDefs.TryGetValue(model, out cached) && cached && cached.unitPrefab) return cached;

            for (int c = 0; c < candidates.Length; c++)
            {
                string want = candidates[c];
                MissileDefinition found = FindDefinitionByName(want);
                if (found && found.unitPrefab)
                {
                    cachedDefs[model] = found;
                    return found;
                }
            }
            return null;
        }

        private static bool MatchesDefinition(MissileDefinition def, string want)
        {
            if (!def || !def.unitPrefab) return false;
            if (string.Equals(def.unitName, want, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(def.jsonKey, want, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(def.name, want, StringComparison.OrdinalIgnoreCase))
                return true;
            Missile m = def.unitPrefab.GetComponent<Missile>();
            if (m && MissileInfoField != null)
            {
                WeaponInfo info = MissileInfoField.GetValue(m) as WeaponInfo;
                if (info && (string.Equals(info.weaponName, want, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(info.shortName, want, StringComparison.OrdinalIgnoreCase)))
                    return true;
            }
            return false;
        }

        private static MissileDefinition FindDefinitionByName(string want)
        {
            Encyclopedia enc = GameEncyclopedia.Current;
            if (enc != null && enc.missiles != null)
            {
                for (int i = 0; i < enc.missiles.Count; i++)
                    if (MatchesDefinition(enc.missiles[i], want)) return enc.missiles[i];
            }
            MissileDefinition[] all = Resources.FindObjectsOfTypeAll<MissileDefinition>();
            if (all != null)
            {
                for (int i = 0; i < all.Length; i++)
                    if (MatchesDefinition(all[i], want)) return all[i];
            }
            return null;
        }

        /// <summary>
        /// Spawns the real vanilla Missile on the server at the surface breach point and attaches a guidance bridge
        /// so map-pin and submarine sonar-track launches steer accurately into the target area.
        /// </summary>
        internal static bool TryHandOff(string model, Vector3 breachLocal, GlobalPosition goal, Unit targetUnit,
            Unit sender, SubmarinePlatform ownerBoat, int trackId, OrdnanceEntry trackedEntry, out Missile spawned)
        {
            spawned = null;
            if (!sender || !sender.IsServer || !Supports(model)) return false;
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            if (!spawner) return false;
            MissileDefinition def = ResolveDefinition(model);
            if (!def || !def.unitPrefab) return false;

            try
            {
                bool hasBooster = def.unitPrefab.GetComponentInChildren<VLSBooster>(true) != null;
                Vector3 targetLocal = GlobalPositionExtensions.ToLocalPosition(goal);
                if (targetUnit && !targetUnit.disabled) targetLocal = targetUnit.transform.position;

                Vector3 spawnPos;
                Quaternion rot;
                Vector3 vel;
                ComputeLaunchPose(breachLocal, Datum.LocalSeaY, targetLocal, hasBooster, model == "IRM-S2U", out spawnPos, out rot, out vel);

                spawned = spawner.SpawnMissile(def, spawnPos, rot, vel, targetUnit, sender);
                if (!spawned) return false;

                SubLaunchGuidanceBridge bridge = spawned.gameObject.AddComponent<SubLaunchGuidanceBridge>();
                bridge.Initialize(spawned, ownerBoat, sender, targetUnit, goal, trackId, model);

                if (trackedEntry != null) OrdnanceFollowCamera.HandOffToUnit(trackedEntry, spawned);
                return true;
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogWarning("Undertow stock missile handoff failed for " + model + ": " + ex.Message);
                spawned = null;
                return false;
            }
        }

        /// <summary>
        /// Where the real missile starts in its cell (pure, docs/SPEC.md 9.3): straight under the open hatch, recessed
        /// <see cref="ColdLaunchProfile.VlsRecessMetres"/>, nose up.
        /// </summary>
        internal static Vector3 ColdLaunchSpawnPoint(Vector3 cellMouth)
        {
            return cellMouth - Vector3.up * ColdLaunchProfile.VlsRecessMetres;
        }

        /// <summary>
        /// Spawns the real stock missile inside the submarine's open vertical cell and cold-launches it (docs/SPEC.md
        /// 9.3): no capsule, no swap at the surface. The guidance bridge steers it to the track or pin afterwards.
        /// </summary>
        internal static bool TrySpawnColdLaunch(string model, Vector3 cellMouth, GlobalPosition goal, Unit targetUnit,
            Unit sender, SubmarinePlatform ownerBoat, int trackId, OrdnanceEntry trackedEntry, bool ownHelm, out Missile spawned)
        {
            spawned = null;
            if (!sender || !sender.IsServer || !Supports(model)) return false;
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            if (!spawner) return false;
            MissileDefinition def = ResolveDefinition(model);
            if (!def || !def.unitPrefab) return false;
            try
            {
                bool hasBooster = def.unitPrefab.GetComponentInChildren<VLSBooster>(true) != null;
                Vector3 targetLocal = GlobalPositionExtensions.ToLocalPosition(goal);
                if (targetUnit && !targetUnit.disabled) targetLocal = targetUnit.transform.position;
                Vector3 at = ColdLaunchSpawnPoint(cellMouth);
                Vector3 flat = new Vector3(targetLocal.x - at.x, 0f, targetLocal.z - at.z);
                float bearing = flat.sqrMagnitude > 1e-4f ? Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg : (sender ? sender.transform.eulerAngles.y : 0f);
                float pitch = ColdLaunchProfile.TargetPitch(model == "IRM-S2U", flat.magnitude, targetLocal.y - (Datum.origin ? Datum.LocalSeaY : 0f));
                Vector3 carrier = sender.rb ? sender.rb.linearVelocity : Vector3.zero;
                // nose straight up, belly towards the target's bearing: the pitch-over stays in that vertical plane
                Quaternion upright = Quaternion.Euler(-90f, bearing, 0f);
                spawned = spawner.SpawnMissile(def, at, upright, new Vector3(carrier.x, 0f, carrier.z), targetUnit, sender);
                if (!spawned) return false;
                SubLaunchColdLaunch cold = spawned.gameObject.AddComponent<SubLaunchColdLaunch>();
                cold.Begin(spawned, sender, bearing, pitch, cellMouth, carrier, ownHelm);
                SubLaunchGuidanceBridge bridge = spawned.gameObject.AddComponent<SubLaunchGuidanceBridge>();
                bridge.Initialize(spawned, ownerBoat, sender, targetUnit, goal, trackId, model);
                if (trackedEntry != null) OrdnanceFollowCamera.HandOffToUnit(trackedEntry, spawned);
                return true;
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogWarning("Undertow cold launch failed for " + model + ": " + ex.Message);
                if (spawned) { try { spawned.Detonate(Vector3.up, false, false); } catch (Exception) { } }
                spawned = null;
                return false;
            }
        }

        internal static void ApplySeekerPoint(Missile missile, GlobalPosition goal, Vector3 targetVel, bool updateGuidedAimPos)
        {
            if (!missile || MissileSeekerField == null) return;
            object seeker = MissileSeekerField.GetValue(missile);
            if (seeker == null) return;

            OpticalSeekerCruiseMissile cruise = seeker as OpticalSeekerCruiseMissile;
            if (cruise != null)
            {
                // Never override Missile.SetAimpoint directly during VLSBooster vertical climb; OpticalSeekerCruiseMissile
                // transfers knownPos -> aimPos automatically once guidanceDelay expires and computes sea-skimming terrain clearance.
                if (OptKnownPosField != null) OptKnownPosField.SetValue(cruise, goal);
                if (updateGuidedAimPos && OptGuidanceField != null && OptAimPosField != null && (bool)OptGuidanceField.GetValue(cruise))
                    OptAimPosField.SetValue(cruise, goal);
                return;
            }

            Type st = seeker.GetType();
            FieldInfo known;
            if (!knownPosFields.TryGetValue(st, out known))
            {
                known = AccessTools.Field(st, "knownPos");
                knownPosFields[st] = known;
            }
            if (known != null && known.FieldType == typeof(GlobalPosition)) known.SetValue(seeker, goal);

            FieldInfo kvel;
            if (!knownVelFields.TryGetValue(st, out kvel))
            {
                kvel = AccessTools.Field(st, "knownVel");
                knownVelFields[st] = kvel;
            }
            if (kvel != null && kvel.FieldType == typeof(Vector3)) kvel.SetValue(seeker, targetVel);
        }

        internal static void BindSeekerTarget(Missile missile, Unit target)
        {
            if (!missile || !target || target.disabled) return;
            missile.SetTarget(target);
            if (MissileSeekerField == null || SeekerTargetField == null) return;
            object seeker = MissileSeekerField.GetValue(missile);
            if (seeker != null) SeekerTargetField.SetValue(seeker, target);
        }
    }

    /// <summary>
    /// Ensures a vanilla Missile spawned from a submarine breach flies to the submarine's sonar track or map pin even
    /// when the target is not in FactionHQ.trackingDatabase, acquires hostile targets near map pins, and feeds midcourse
    /// sonar updates for AShM-300T.
    /// </summary>
    internal sealed class SubLaunchGuidanceBridge : MonoBehaviour
    {
        private Missile missile;
        private SubmarinePlatform boat;
        private Unit sender;
        private Unit targetUnit;
        private GlobalPosition goal;
        private int trackId;
        private string model;
        private bool midcourseTrack;
        private int initialTicks;
        private float nextTrackUpdate;
        private float nextPinScan;

        /// <summary>Where the handed-off missile is being steered now (docs/SPEC.md 8.3: the map's red attack line).</summary>
        internal GlobalPosition CurrentGoal
        {
            get { return targetUnit && !targetUnit.disabled ? targetUnit.GlobalPosition() : goal; }
        }

        internal bool TryGetAimpoint(out GlobalPosition aim)
        {
            aim = CurrentGoal;
            return missile && !missile.disabled;
        }

        internal void Initialize(Missile m, SubmarinePlatform ownerBoat, Unit launchUnit, Unit target, GlobalPosition aim, int id, string modelKey)
        {
            missile = m;
            boat = ownerBoat;
            sender = launchUnit;
            targetUnit = target;
            goal = aim;
            trackId = id;
            model = modelKey;
            midcourseTrack = modelKey == "AShM-300T";
            initialTicks = 0;
            nextTrackUpdate = 0f;
            nextPinScan = 0f;
            PushAim(false);
        }

        private bool TargetKnownToHQ()
        {
            if (!targetUnit || targetUnit.disabled || !sender || !sender.NetworkHQ) return false;
            GlobalPosition pos;
            return sender.NetworkHQ.TryGetKnownPosition(targetUnit, out pos);
        }

        private void PushAim(bool updateGuidedAimPos)
        {
            if (!missile || missile.disabled) return;
            Vector3 vel = Vector3.zero;
            GlobalPosition point = goal;
            if (targetUnit && !targetUnit.disabled)
            {
                if (targetUnit.rb) vel = targetUnit.rb.linearVelocity;
                if (TargetKnownToHQ()) return; // native seeker already has valid HQ tracking
                point = targetUnit.GlobalPosition();
            }
            StockMissileHandoff.ApplySeekerPoint(missile, point, vel, updateGuidedAimPos);
        }

        private Unit ScanHostileNearGoal(float radius)
        {
            if (!sender || !sender.NetworkHQ || UnitRegistry.allUnits == null) return null;
            bool air = model == "IRM-S2U";
            bool allowGround = model == "AGM-99";
            float best = radius * radius;
            Unit pick = null;
            for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
            {
                Unit u = UnitRegistry.allUnits[i];
                if (!u || u == sender || u.disabled || !u.NetworkHQ || u.NetworkHQ == sender.NetworkHQ) continue;
                if (air)
                {
                    if (!(u is Aircraft)) continue;
                }
                else if (allowGround)
                {
                    if (u is Aircraft || u is Missile) continue;
                }
                else
                {
                    if (!(u is Ship)) continue;
                }
                if (u is Ship && u.GlobalPosition().y < -5f) continue; // optical seeker does not acquire deep submarines
                GlobalPosition gp = u.GlobalPosition();
                float dx = gp.x - goal.x, dz = gp.z - goal.z;
                float d2 = dx * dx + dz * dz;
                if (d2 >= best) continue;
                best = d2;
                pick = u;
            }
            return pick;
        }

        private void FixedUpdate()
        {
            if (!missile || missile.disabled)
            {
                enabled = false;
                return;
            }
            // Missile.LocalStart runs on start/first frame and sets knownPos = owner.forward * 100 km when HQ lacks
            // tracking. Re-seed knownPos cleanly over the first 3 physics ticks without disturbing VLSBooster climb.
            if (initialTicks < 3)
            {
                initialTicks++;
                PushAim(false);
            }

            // Map-pin cruise launch with no locked unit: acquire any hostile surface target near the pin once airborne,
            // or arm cleanly for terminal impact on the pin coordinates if none is present.
            if ((!targetUnit || targetUnit.disabled) && Time.time >= nextPinScan)
            {
                nextPinScan = Time.time + 0.5f;
                Unit found = ScanHostileNearGoal(3000f);
                if (found)
                {
                    targetUnit = found;
                    goal = found.GlobalPosition();
                    StockMissileHandoff.BindSeekerTarget(missile, found);
                    StockMissileHandoff.ApplySeekerPoint(missile, goal, found.rb ? found.rb.linearVelocity : Vector3.zero, true);
                }
                else if (missile.timeSinceSpawn > 5f)
                {
                    GlobalPosition here = missile.GlobalPosition();
                    float dx = goal.x - here.x, dz = goal.z - here.z;
                    if (dx * dx + dz * dz < 900f * 900f)
                    {
                        missile.Arm();
                        missile.SetAimpoint(new GlobalPosition(goal.x, 0f, goal.z), Vector3.zero);
                    }
                }
            }

            if (!midcourseTrack || trackId <= 0 || !boat || !boat.Ship || boat.Ship.disabled) return;
            if (Time.time < nextTrackUpdate) return;
            nextTrackUpdate = Time.time + 0.5f;

            AcousticDriver driver = AcousticDriver.Instance;
            AcousticCarrier carrier = driver ? driver.CarrierOf(boat.Ship) : null;
            Track track = carrier != null && carrier.Own != null ? carrier.Own.Find(trackId) : null;
            if (track == null || track.Empty || track.Dropped) return;
            if (double.IsNaN(track.X) || double.IsNaN(track.Z)) return;

            GlobalPosition cur = missile.GlobalPosition();
            double mdx = track.X - cur.x, mdz = track.Z - cur.z;
            if (mdx * mdx + mdz * mdz < 4000.0 * 4000.0)
            {
                // Terminal seeker takes over cleanly inside 4 km.
                midcourseTrack = false;
                return;
            }
            goal = new GlobalPosition((float)track.X, 4f, (float)track.Z);
            float spd = track.HasMotion ? track.SpeedKnots * AcousticModel.KnotsToMps : 0f;
            float rad = track.CourseDeg * Mathf.Deg2Rad;
            Vector3 tvel = track.HasMotion ? new Vector3(Mathf.Sin(rad) * spd, 0f, Mathf.Cos(rad) * spd) : Vector3.zero;
            StockMissileHandoff.ApplySeekerPoint(missile, goal, tvel, true);
        }
    }
}
