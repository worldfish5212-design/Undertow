using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Undertow.Platform;

namespace Undertow.Content
{
    // Lifetime follows the effect, including delayed Start on inactive children.
    internal sealed class ManagedWave : MonoBehaviour { internal bool Suppress; }

    internal static class SubmarineShock
    {
        internal static void Install(Harmony h)
        {
            var contact = AccessTools.Inner(typeof(Shockwave), "InfluencedObject");
            h.Patch(AccessTools.Method(typeof(Shockwave), "Start"),
                prefix: new HarmonyMethod(typeof(SubmarineShock), "StartWave"),
                transpiler: new HarmonyMethod(typeof(SubmarineShock), "WaveInstructions"),
                finalizer: new HarmonyMethod(typeof(SubmarineShock), "LeaveWave"));
            h.Patch(AccessTools.Method(typeof(Shockwave), "Update"),
                prefix: new HarmonyMethod(typeof(SubmarineShock), "EnterWave"),
                transpiler: new HarmonyMethod(typeof(SubmarineShock), "WaveInstructions"),
                finalizer: new HarmonyMethod(typeof(SubmarineShock), "LeaveWave"));
            h.Patch(AccessTools.Method(contact, "IsInteractable"),
                postfix: new HarmonyMethod(typeof(SubmarineShock), "FilterContact"));
            h.Patch(AccessTools.Method(contact, "HasShockwaveReached"),
                prefix: new HarmonyMethod(typeof(SubmarineShock), "BeforeContact"),
                finalizer: new HarmonyMethod(typeof(SubmarineShock), "AfterContact"));
        }

        // Keep stock Start/Update (including the vapor material, telemetry and fade).
        // In 0.35 Start has one three-argument overlap and Update walks the list backwards.
        private static IEnumerable<CodeInstruction> WaveInstructions(IEnumerable<CodeInstruction> instructions)
        {
            foreach (var ins in instructions)
            {
                var method = ins.operand as System.Reflection.MethodInfo;
                if (method != null && method.DeclaringType == typeof(Physics) &&
                    method.Name == "OverlapSphereNonAlloc" && method.GetParameters().Length == 3)
                {
                    yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ldarg_0);
                    ins.operand = AccessTools.Method(typeof(SubmarineShock), "Overlap");
                }
                else if (method != null && method.Name == "RemoveAt" && method.DeclaringType.IsGenericType &&
                    method.DeclaringType.GetGenericTypeDefinition() == typeof(List<>))
                {
                    ins.opcode = System.Reflection.Emit.OpCodes.Call;
                    ins.operand = AccessTools.Method(typeof(SubmarineShock), "RemoveContact")
                        .MakeGenericMethod(method.DeclaringType.GetGenericArguments());
                }
                yield return ins;
            }
        }

        private static int Overlap(Vector3 centre, float radius, Collider[] buffer, Shockwave wave)
        {
            var marker = wave.GetComponent<ManagedWave>();
            return marker && marker.Suppress ? 0 : Physics.OverlapSphereNonAlloc(centre, radius, buffer);
        }

        private static void RemoveContact<T>(List<T> list, int index)
        {
            if (managed)
            {
                list[index] = list[list.Count - 1];
                index = list.Count - 1;
            }
            list.RemoveAt(index);
        }

        internal static void Manage(Shockwave wave, bool suppress)
        {
            var marker = wave.GetComponent<ManagedWave>() ?? wave.gameObject.AddComponent<ManagedWave>();
            marker.Suppress = suppress;
            if (!suppress) return;
            AccessTools.Field(typeof(Shockwave), "disruptClouds").SetValue(wave, false);
            foreach (string field in new[] { "groundDecal", "waterDecal" })
            {
                var info = AccessTools.Field(typeof(Shockwave), field);
                var decal = info.GetValue(wave) as GameObject;
                if (decal && decal != wave.gameObject) decal.SetActive(false);
                info.SetValue(wave, null);
            }
        }

        internal static Vector3 Centre(SubmarinePlatform boat)
        {
            return boat.Ship.transform.TransformPoint(boat.Hull.BuoyancyCentreLocal);
        }

        internal static bool Submerged(SubmarinePlatform boat, bool underwater)
        {
            return boat && boat.HasDepth &&
                UnderwaterNuclearCoupling.Applies(Datum.LocalSeaY - Centre(boat).y, underwater);
        }

        // InfluencedObject has no wave reference. Scope the marker to the stock
        // callbacks that collect and process contacts, restoring it even on exceptions.
        [System.ThreadStatic] private static bool managed;

        private static void EnterWave(Shockwave __instance, out bool __state)
        {
            __state = managed;
            managed = __instance.GetComponent<ManagedWave>();
        }

        private static void LeaveWave(bool __state) { managed = __state; }

        internal static bool SkipNative(bool managedWave, bool submerged)
        {
            return managedWave || submerged;
        }

        // Stock Warhead.Detonate assigns kt before Start. One Start per wave,
        // independent of collider count, overlap buffer size or frame rate.
        private static void StartWave(Shockwave __instance, float ___yieldKilotons, PersistentID ___ownerID, out bool __state)
        {
            EnterWave(__instance, out __state);
            if (managed || !UnderwaterNuclearCoupling.StockNuclear(___yieldKilotons) || !NuclearEffects.ServerActive()) return;
            foreach (var boat in new List<SubmarinePlatform>(SubmarineRegistry.All))
                if (boat && boat.Ship && !boat.Ship.disabled && Submerged(boat, false))
                    Deliver(boat, __instance.transform.position, ___yieldKilotons, ___ownerID);
        }

        private static SubmarinePlatform Boat(Rigidbody body, IDamageable target)
        {
            var part = target as UnitPart;
            Ship ship = part ? part.parentUnit as Ship : null;
            if (!ship && body) ship = body.GetComponent<Ship>();
            if (!ship && target is Boss.K99BStarboardBay && (Boss.K99BStarboardBay)target) ship = target.GetUnit() as Ship;
            return SubmarineRegistry.PlatformOf(ship);
        }

        // Managed blasts already strike every submarine directly or by coupling.
        private static void FilterContact(Rigidbody ___rb, IDamageable ___damageable, ref bool __result)
        {
            if (!__result) return;
            if (managed && ___damageable is UnitPart) { __result = false; return; }
            var sub = Boat(___rb, ___damageable);
            if (sub && SkipNative(managed, Submerged(sub, false))) __result = false;
        }

        private static int mapFrame = -1, mapContacts;
        private static bool BeforeContact(Vector3 __0, float __1, Collider ___collider,
            float ___averageRadius, Rigidbody ___rb, IDamageable ___damageable, float blastYield, ref bool __result, out bool __state)
        {
            __state = false;
            if (managed && ___damageable is MapBuilding && ___collider)
            {
                if (mapFrame != Time.frameCount) { mapFrame = Time.frameCount; mapContacts = 0; }
                float reach = __1 + ___averageRadius;
                if (mapContacts >= 8 || (___collider.bounds.center - __0).sqrMagnitude > reach * reach)
                {
                    __result = false;
                    return false;
                }
                ++mapContacts;
            }
            var sub = Boat(___rb, ___damageable);
            if (!sub) return true;
            if (!managed && blastYield <= UnderwaterNuclearCoupling.StockThresholdKg)
            {
                if (!DepthProtection.Shielded(sub)) return true;
                __result = true;
                return false;
            }
            if (SkipNative(managed, Submerged(sub, false)))
            {
                __result = true;
                return false;
            }
            // A shallow boat still receives the native wave inside the conventional shield.
            __state = true;
            DepthProtection.BeginUnderwaterWeapon();
            return true;
        }

        private static void AfterContact(bool __state)
        {
            if (__state) DepthProtection.EndUnderwaterWeapon();
        }

        internal static void Deliver(SubmarinePlatform sub, Vector3 at, float kt, PersistentID owner)
        {
            if (!sub.Ship.IsServer || sub.Ship.disabled) return;
            Vector3 centre = Centre(sub);
            var hit = UnderwaterNuclearCoupling.Evaluate(kt, Mathf.Max(0, at.y - Datum.LocalSeaY),
                Vector3.Distance(at, centre), sub.Fortress);
            if (!(hit.Loss > 0)) return;
            var end = Vector3.Dot(at - centre, sub.Ship.transform.forward) >= 0 ?
                FloodCompartmentId.Bow : FloodCompartmentId.Stern;
            if (sub.Fortress && sub.Fortress.Damage != null)
                sub.Fortress.Damage.Shock(hit, FloodCompartmentId.Midships);
            else
            {
                DepthProtection.BeginUnderwaterWeapon();
                try { sub.ShockHull(hit.Loss, owner); }
                finally { DepthProtection.EndUnderwaterWeapon(); }
                if (sub.Flooding != null) sub.Flooding.InflictBreach(FloodCompartmentId.Midships, hit.Breach, hit.Water);
            }
            if (hit.Broach && !sub.Ship.disabled)
            {
                if (sub.Flooding != null) sub.Flooding.InflictBreach(end, hit.Breach * .75f, hit.Water * .8f);
                sub.BroachAfterShock();
            }
        }
    }
}
