using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Undertow.Platform;

namespace Undertow.Content
{
    // Lifetime follows the effect, including delayed Start on inactive children.
    internal sealed class ManagedWave : MonoBehaviour { }

    internal static class SubmarineShock
    {
        internal static void Install(Harmony h)
        {
            var contact = AccessTools.Inner(typeof(Shockwave), "InfluencedObject");
            h.Patch(AccessTools.Method(typeof(Shockwave), "Start"),
                prefix: new HarmonyMethod(typeof(SubmarineShock), "StartWave"),
                finalizer: new HarmonyMethod(typeof(SubmarineShock), "LeaveWave"));
            h.Patch(AccessTools.Method(typeof(Shockwave), "Update"),
                prefix: new HarmonyMethod(typeof(SubmarineShock), "EnterWave"),
                finalizer: new HarmonyMethod(typeof(SubmarineShock), "LeaveWave"));
            h.Patch(AccessTools.Method(contact, "IsInteractable"),
                postfix: new HarmonyMethod(typeof(SubmarineShock), "FilterContact"));
            h.Patch(AccessTools.Method(contact, "HasShockwaveReached"),
                prefix: new HarmonyMethod(typeof(SubmarineShock), "BeforeContact"),
                finalizer: new HarmonyMethod(typeof(SubmarineShock), "AfterContact"));
        }

        internal static void Manage(Shockwave wave)
        {
            wave.gameObject.AddComponent<ManagedWave>();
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
            var sub = Boat(___rb, ___damageable);
            if (sub && SkipNative(managed, Submerged(sub, false))) __result = false;
        }

        private static bool BeforeContact(Rigidbody ___rb, IDamageable ___damageable, float blastYield, ref bool __result, out bool __state)
        {
            __state = false;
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
