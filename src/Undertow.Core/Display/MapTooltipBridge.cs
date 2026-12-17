using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Undertow.Helm;
using Undertow.Stores;
using UnityEngine;
using UnityEngine.UI;

namespace Undertow.Display
{
    /// <summary>
    /// The stock M-map tooltip's red attack line and ETA for weapons that steer for a point rather than a tracked
    /// unit (docs/SPEC.md 8.3): Undertow torpedo bodies, submarine-launched cruise missiles, and any missile with a
    /// valid aimpoint. It draws exactly as the vanilla tooltip does for a missile with a target.
    /// </summary>
    internal static class MapTooltipBridge
    {
        private static FieldInfo lineField, itemsField, iconField, aimPointField;
        private static MapToolTip activeTooltip;
        private static bool installed, warned;

        internal static int Drawn { get; private set; }

        internal static void Install(Harmony harmony)
        {
            if (installed || harmony == null) return;
            MethodInfo refresh = AccessTools.Method(typeof(MapToolTip), "RefreshMissileUnitTooltip", new[] { typeof(Unit) });
            lineField = AccessTools.Field(typeof(MapToolTip), "line1");
            itemsField = AccessTools.Field(typeof(MapToolTip), "listToolTips");
            iconField = AccessTools.Field(typeof(MapToolTip), "icon");
            aimPointField = AccessTools.Field(typeof(Missile), "aimPoint");
            if (refresh == null || lineField == null || itemsField == null || iconField == null)
                throw new MissingMemberException("MapToolTip.RefreshMissileUnitTooltip contract has changed");
            harmony.Patch(refresh, postfix: new HarmonyMethod(typeof(MapTooltipBridge), "Postfix"),
                transpiler: new HarmonyMethod(typeof(MapTooltipBridge), "FilterTargetLookup"));
            installed = true;
        }

        // The stock method ignores TryGetUnit's return value. Clear its out parameter before
        // either TryGetKnownPosition or the map's still-populated icon lookup can run.
        internal static IEnumerable<CodeInstruction> FilterTargetLookup(IEnumerable<CodeInstruction> instructions)
        {
            var lookup = ((TargetLookup)UnitRegistry.TryGetUnit).Method;
            var filtered = ((TargetLookup)TryVisibleTarget).Method;
            int matches = 0;
            foreach (var instruction in instructions)
            {
                if (lookup.Equals(instruction.operand))
                {
                    instruction.operand = filtered;
                    matches++;
                }
                yield return instruction;
            }
            if (matches != 1) throw new MissingMethodException("Unexpected missile tooltip target lookup");
        }

        private delegate bool TargetLookup(PersistentID? id, out Unit target);

        private static bool TryVisibleTarget(PersistentID? id, out Unit target)
        {
            if (UnitRegistry.TryGetUnit(id, out target) && target && !SubmarineMapFog.HiddenTooltipTarget(target))
                return true;
            target = null;
            return false;
        }

        private static bool TryOwnAim(Missile missile, out GlobalPosition aim, out Vector3 velocity)
        {
            aim = default(GlobalPosition);
            velocity = Vector3.zero;
            var body = TorpedoEntity.Of(missile);
            var station = HelmStation.Instance;
            if (!body || !body.Run || body.Run.OwnerShip != station.Boat.Ship || body.Run.Resolved) return false;
            var run = body.Run;
            velocity = body.EstimatedVelocity;
            // CurrentAimpoint can follow a seeker lock. Use only the captain's orders or measured track.
            if (run.WireIntact && run.WireGuide.HasCustomWaypoint)
                aim = new GlobalPosition((float)run.WireGuide.WaypointX, -run.WireGuide.OrderedDepthM,
                    (float)run.WireGuide.WaypointZ);
            else
            {
                var track = run.TrackId > 0 ? station.FindOwnTrack(run.TrackId) : null;
                if (track == null || track.Empty || track.Dropped) return false;
                aim = new GlobalPosition((float)track.X, 0f, (float)track.Z);
            }
            return Valid(aim);
        }

        /// <summary>
        /// The vanilla attack line and ETA towards an aimpoint (pure, checked offline). Map-local distance is the
        /// level distance times <paramref name="mapDisplayFactor"/>; the line's on-screen length multiplies that by
        /// the map image's scale; its z rotation is minus the signed bearing from north (+z) to the aimpoint; the ETA
        /// is the straight distance over the closing speed, no less than 0.1 m/s. False when there is no line to draw.
        /// </summary>
        internal static bool ComputeAttackLine(GlobalPosition from, GlobalPosition aim, Vector3 velocity, float mapDisplayFactor,
            float mapImageScaleX, out float lineLengthPx, out float zEulerDeg, out float etaSeconds)
        {
            double dx = (double)aim.x - from.x, dy = (double)aim.y - from.y, dz = (double)aim.z - from.z;
            double flat = Math.Sqrt(dx * dx + dz * dz);
            double straight = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            lineLengthPx = (float)(flat * mapDisplayFactor * mapImageScaleX);
            zEulerDeg = flat > 1e-4 ? (float)(-Math.Atan2(dx, dz) * 180.0 / Math.PI) : 0f;
            double closing = 0.1;
            if (straight > 1e-6)
            {
                double along = (velocity.x * dx + velocity.y * dy + velocity.z * dz) / straight;
                if (along > closing) closing = along;
            }
            etaSeconds = (float)(straight / closing);
            return flat > 1e-3 && !float.IsNaN(lineLengthPx) && !float.IsInfinity(lineLengthPx) &&
                !float.IsNaN(etaSeconds) && !float.IsInfinity(etaSeconds);
        }

        private static bool Valid(GlobalPosition p)
        {
            return !float.IsNaN(p.x) && !float.IsNaN(p.z) && !float.IsInfinity(p.x) && !float.IsInfinity(p.z) &&
                (Math.Abs(p.x) > 1e-3f || Math.Abs(p.z) > 1e-3f);
        }

        /// <summary>Where a missile is steering: a torpedo body's aim, a handed-off missile's goal, or its own aimpoint.</summary>
        private static bool TryGetAim(Missile missile, out GlobalPosition aim, out Vector3 velocity)
        {
            aim = default(GlobalPosition);
            velocity = missile.rb ? missile.rb.linearVelocity : Vector3.zero;
            TorpedoEntity body = TorpedoEntity.Of(missile);
            if (body != null)
            {
                velocity = body.EstimatedVelocity;
                return body.TryGetAimpoint(out aim) && Valid(aim);
            }
            SubLaunchGuidanceBridge bridge = missile.GetComponent<SubLaunchGuidanceBridge>();
            if (bridge && bridge.TryGetAimpoint(out aim) && Valid(aim)) return true;
            if (aimPointField == null) return false;
            object raw = aimPointField.GetValue(missile);
            if (!(raw is GlobalPosition)) return false;
            aim = (GlobalPosition)raw;
            return Valid(aim);
        }

        internal static void ClearActiveTooltipLine()
        {
            if (!activeTooltip || lineField == null) return;
            try
            {
                Image previous = lineField.GetValue(activeTooltip) as Image;
                if (previous)
                {
                    previous.enabled = false;
                    previous.rectTransform.sizeDelta = Vector2.zero;
                    previous.rectTransform.localEulerAngles = Vector3.zero;
                }
                var rows = itemsField != null ? itemsField.GetValue(activeTooltip) as List<TooltipItem> : null;
                if (rows != null && rows.Count > 3 && rows[3]) rows[3].Setup(null, Color.white, "", null);
            }
            catch (Exception) { }
        }

        private static void Postfix(MapToolTip __instance, Unit unit)
        {
            try
            {
                if (__instance) activeTooltip = __instance;
                Missile missile = unit as Missile;
                if (!__instance || !missile) return;
                Unit target;
                bool visible = TryVisibleTarget(missile.targetID, out target);
                bool silent = SubmarineMapFog.IsSilentAtHelm();
                bool restricted = silent && !visible;
                if (restricted)
                {
                    // Stock enables even a previously drawn line when there is no target.
                    Image previous = lineField.GetValue(__instance) as Image;
                    if (previous)
                    {
                        previous.enabled = false;
                        previous.rectTransform.sizeDelta = Vector2.zero;
                        previous.rectTransform.localEulerAngles = Vector3.zero;
                    }
                    var rows = itemsField.GetValue(__instance) as List<TooltipItem>;
                    if (rows != null && rows.Count > 3 && rows[3]) rows[3].Setup(null, Color.white, "", null);
                }
                if (missile.disabled) return;
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                if (!map || !map.mapImage) return;
                // only one's own (or a spectator's) weapons show where they are going
                if (map.HQ != null && unit.NetworkHQ != map.HQ) return;
                // vanilla only draws a non-zero red line when the target is both known to HQ and has a live UnitMapIcon
                GlobalPosition known;
                UnitMapIcon targetIcon;
                if (visible && unit.NetworkHQ &&
                    unit.NetworkHQ.TryGetKnownPosition(target, out known) && DynamicMap.TryGetMapIcon(target, out targetIcon) && targetIcon) return;
                GlobalPosition aim;
                Vector3 velocity;
                if (silent)
                {
                    if (!TryOwnAim(missile, out aim, out velocity)) return;
                }
                else if (!TryGetAim(missile, out aim, out velocity)) return;
                float length, angle, eta;
                if (!ComputeAttackLine(missile.GlobalPosition(), aim, velocity, map.mapDisplayFactor,
                    map.mapImage.transform.localScale.x, out length, out angle, out eta)) return;
                Image line = lineField.GetValue(__instance) as Image;
                if (!line) return;
                line.rectTransform.sizeDelta = new Vector2(1f, length);
                line.rectTransform.localEulerAngles = new Vector3(0f, 0f, angle);
                Color red = Color.red;
                red.a = .6f;
                line.color = red;
                line.enabled = true;
                List<TooltipItem> items = itemsField.GetValue(__instance) as List<TooltipItem>;
                if (items != null && items.Count > 3 && items[3])
                    items[3].Setup(null, Color.white, string.Format("ETA {0:F1}s", eta), null);
                Drawn++;
            }
            catch (Exception ex)
            {
                if (warned) return;
                warned = true;
                UndertowPlugin.Log.LogWarning("Undertow map attack line: " + ex.Message);
            }
        }
    }
}
