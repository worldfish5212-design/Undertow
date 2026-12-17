using System;
using UnityEngine;
using Undertow.Platform;
using Undertow.Tracks;

namespace Undertow.Acoustics
{
    // The stock radar reference remains the aircraft's networked on/off switch only.
    // A server scan produces the same contacts for the native map and the Undertow chart.
    internal sealed class MaritimeSurfaceRadar : MonoBehaviour
    {
        internal enum Echo { None, Ship, Surfaced, Mast }
        private Aircraft plane;
        private TargetDetector control;
        private double due;
        private readonly AcousticSource receiver = new AcousticSource();
        internal int Sweeps, Reports;
        internal bool Emitting { get { return plane && !plane.disabled && control && control.activated && control.IsOperational(); } }

        internal static Echo Classify(bool ship, bool friendly, bool submarine, float immersion, bool exposed)
        {
            if (!ship || friendly) return Echo.None;
            if (!submarine) return Echo.Ship;
            if (immersion <= 1.5f) return Echo.Surfaced;
            return exposed ? Echo.Mast : Echo.None;
        }

        internal static float RangeKm(bool skua, Echo echo, float height, int sea)
        {
            if (echo == Echo.None || !(height >= 0f) || float.IsInfinity(height)) return 0;
            float target = echo == Echo.Ship ? 18f : echo == Echo.Surfaced ? 5f : 1f;
            float limit = echo == Echo.Ship ? (skua ? 80f : 45f) :
                echo == Echo.Surfaced ? (skua ? 45f : 25f) : (skua ? 18f : 12f);
            float clutter = Math.Min(1f, .78f + .18f * SearchRadar.SeaFactor(sea));
            return Math.Min(limit * clutter, 4.12f * (float)(Math.Sqrt(height) + Math.Sqrt(target)));
        }

        internal static void Prepare(GameObject root)
        {
            if (!root.GetComponent<MaritimeSurfaceRadar>()) root.AddComponent<MaritimeSurfaceRadar>();
            foreach (var r in root.GetComponentsInChildren<Radar>(true)) r.enabled = false;
            foreach (var locator in root.GetComponentsInChildren<RadarLocator>(true)) locator.enabled = false;
            foreach (var j in root.GetComponentsInChildren<RadarJammer>(true)) j.enabled = false;
            foreach (var j in root.GetComponentsInChildren<JammingPod>(true)) j.enabled = false;
        }

        private void Start()
        {
            plane = GetComponent<Aircraft>();
            if (!plane) return;
            control = plane.radar;
            if (!control)
            {
                control = gameObject.AddComponent<Radar>();
                control.SetAttachedUnit(plane);
                control.activated = true;
                plane.radar = control;
            }
            control.enabled = false;
            foreach (var r in GetComponentsInChildren<Radar>(true)) r.enabled = false;
            foreach (var j in GetComponentsInChildren<RadarJammer>(true)) j.enabled = false;
        }

        internal static bool Owns(TargetDetector detector)
        {
            if (!(detector is Radar)) return false;
            var a = detector.GetAttachedUnit() as Aircraft;
            return a && a.GetComponent<MaritimeSurfaceRadar>();
        }

        internal static Echo Contact(Unit target, FactionHQ hq)
        {
            var ship = target as Ship;
            if (!ship || AcousticDriver.IsShipDeadOrDisabled(ship) || ship.NetworkHQ == hq) return Echo.None;
            var boat = SubmarineRegistry.PlatformOf(ship);
            if (!boat) return Echo.Ship;
            if (!boat.Ready) return Echo.None;
            // Platform.Depth is keel depth. Its zero-immersion reference is SurfacedDraft.
            return Classify(true, false, true, boat.Depth - boat.SurfacedDraft,
                boat.Masts != null && boat.Masts.AnyExposed(boat.Depth));
        }

        internal Echo Observe(AcousticDriver driver, AirKit kit, Unit target, int sea)
        {
            if (!Emitting || !plane.IsServer || !plane.NetworkHQ || !ReferenceEquals(kit.Owner, plane)) return Echo.None;
            Echo echo = Contact(target, plane.NetworkHQ);
            if (echo == Echo.None) return echo;
            var pos = target.GlobalPosition();
            double dx = pos.x - kit.X, dz = pos.z - kit.Z;
            double radius = RangeKm(kit.Spec.Key == "UT_Skua", echo, kit.Height, sea) * 1000;
            if (radius <= 0 || dx*dx + dz*dz > radius*radius) return Echo.None;
            plane.NetworkHQ.RpcUpdateTrackingInfo(target.persistentID);
            var c = driver.CarrierOf(target);
            if (c != null && c.Source != null && kit.Picture != null)
            {
                receiver.X = kit.X;
                receiver.Z = kit.Z;
                receiver.Side = kit.Side;
                var report = AcousticDriver.MastReport(receiver, -1000000-kit.Id, c.Source.Id,
                    c.Source.Name, c.Side, pos.x, pos.z, c.Source.Kind, true, driver.World.Now, 0);
                driver.World.Submit(report, kit.Picture);
            }
            ++Reports;
            return echo;
        }

        internal void Step(AcousticDriver driver, AirKit kit)
        {
            if (!Emitting || driver.World.Now < due || !plane.IsServer || plane.IsLanded()) return;
            due = driver.World.Now + SearchRadar.SweepSeconds;
            if(Boss.K99BDamageSystem.RadarNoise(plane)) return;
            ++Sweeps;
            int sea = driver.SeaStateAt(kit.X, kit.Z);
            foreach (var target in UnitRegistry.allUnits)
                if (target is Ship) Observe(driver, kit, target, sea);
        }
    }
}
