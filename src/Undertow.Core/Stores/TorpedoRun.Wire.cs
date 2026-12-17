using System.Collections.Generic;
using UnityEngine;

namespace Undertow.Stores
{
    /// <summary>
    /// The live wire guidance of a heavyweight torpedo (Pass 3A-2): the cable state (<see cref="TorpedoWireGuide"/>) checked
    /// every step against the launching boat's manoeuvres, and the course / depth the helm orders down it from the M-map or
    /// the sonar plot. Once the wire parts the torpedo runs on its own seeker, and the helm hears it.
    /// </summary>
    public sealed partial class TorpedoRun
    {
        /// <summary>The wire state of an HT-533 (null for every other weapon).</summary>
        public TorpedoWireGuide WireGuide { get; private set; }
        public bool WireIntact { get { return WireGuide != null && WireGuide.WireIntact; } }
        /// <summary>The unit that launched this weapon (the wire's other end).</summary>
        internal Unit OwnerShip { get { return sender; } }

        /// <summary>The number the helm shows for this wire (#1, #2 ...), counted per launcher among its live wires.</summary>
        internal int WireNumber { get; private set; }

        private static uint nextWireRunId;
        internal uint WireRunId { get; private set; }

        private void Awake()
        {
            // Runs are created on Unity's main thread, before attempting the optional native body.
            unchecked
            {
                WireRunId = ++nextWireRunId;
                if (WireRunId == 0) WireRunId = ++nextWireRunId;
            }
        }

        private float lastBoatHeadingDeg;
        private bool hasLastBoatHeading;
        private bool wireRegistered;

        private static readonly List<TorpedoRun> wireRuns = new List<TorpedoRun>();

        /// <summary>Where the torpedo is now (global), or false before it has left the boat.</summary>
        internal bool TryGetWirePosition(out Vector3 position)
        {
            position = motion != null ? motion.Position : Vector3.zero;
            return motion != null;
        }

        /// <summary>The native unit carrying this weapon on the stock map, when one does.</summary>
        internal Unit WireBodyUnit { get { return body ? body.Missile : null; } }

        internal void InitWireGuide()
        {
            if (owner != null && TorpedoWireGuide.IsWireGuidedModel(Model))
            {
                WireGuide = new TorpedoWireGuide(owner.HeadingDeg);
                PruneWireRuns();
                int number = 0;
                for (int i = 0; i < wireRuns.Count; i++)
                    if (wireRuns[i] != this && wireRuns[i].sender == sender) number = Mathf.Max(number, wireRuns[i].WireNumber);
                WireNumber = number + 1;
                lastBoatHeadingDeg = owner.HeadingDeg;
                hasLastBoatHeading = true;
                if (!wireRegistered)
                {
                    wireRuns.Add(this);
                    wireRegistered = true;
                }
            }
        }

        /// <summary>Takes this run off the live wire list (it ended, was destroyed, or its wire parted).</summary>
        internal void ClearWireRun()
        {
            wireRuns.Remove(this);
            wireRegistered = false;
        }

        private static void PruneWireRuns()
        {
            for (int i = wireRuns.Count - 1; i >= 0; i--)
            {
                TorpedoRun run = wireRuns[i];
                if (!run || run.Resolved || !run.WireIntact)
                {
                    if (run) run.wireRegistered = false;
                    wireRuns.RemoveAt(i);
                }
            }
        }

        internal void TickWireGuide(float dt)
        {
            if (WireGuide == null || !WireGuide.WireIntact || dt <= 0f || motion == null) return;
            bool boatAlive = owner != null && owner.Ship != null && !owner.Ship.disabled;
            float yawRateDegPerSec = 0f;
            if (boatAlive && hasLastBoatHeading)
                yawRateDegPerSec = Mathf.Abs(Mathf.DeltaAngle(lastBoatHeadingDeg, owner.HeadingDeg)) / dt;
            if (boatAlive)
            {
                lastBoatHeadingDeg = owner.HeadingDeg;
                hasLastBoatHeading = true;
            }
            float cableDist = 0f;
            if (boatAlive)
            {
                Vector3 boatAt = owner.Ship.GlobalPosition().AsVector3();
                Vector3 here = motion.Position;
                float dx = boatAt.x - here.x, dz = boatAt.z - here.z;
                cableDist = Mathf.Sqrt(dx * dx + dz * dz);
            }
            WireBreakReason reason = WireGuide.EvaluateStep(dt, boatAlive, boatAlive ? owner.SpeedKnots : 0f,
                boatAlive && owner.EngineOrder == Undertow.Platform.Telegraph.AheadFlank, yawRateDegPerSec,
                boatAlive ? owner.RudderOrder : 0f, boatAlive ? owner.HeadingDeg : 0f, boatAlive ? owner.SinkRate : 0f,
                boatAlive && owner.CrashDive, boatAlive && owner.EmergencyBlow, cableDist);
            if (reason == WireBreakReason.None) return;
            ClearWireRun();
            var helm = Undertow.Helm.HelmStation.Instance;
            if (helm && helm.Active && helm.Boat == owner)
            {
                Undertow.Content.RefitMedia.PlayWireWarn();
                helm.ReportStoreNotice("HT-533 导线断裂（" + TorpedoWireGuide.BreakReasonText(reason, true) + "）· 转入自主声呐索敌",
                    "HT-533 wire snapped (" + TorpedoWireGuide.BreakReasonText(reason, false) + ") · Autonomous homing", 5f);
                if (helm.SelectedWireRun == this) helm.SelectedWireRun = null;
            }
        }

        /// <summary>Steers the torpedo for a map point down the wire; breaks any seeker or decoy hold so it comes round.</summary>
        public bool OrderWireWaypoint(GlobalPosition point)
        {
            if (WireGuide == null || !WireGuide.OrderWaypoint(point.x, point.z)) return false;
            marker = new GlobalPosition(point.x, WireGuide.OrderedDepthM > 0f ? -WireGuide.OrderedDepthM : marker.y, point.z);
            homing = null;
            homingDecoy = null;
            closest = float.PositiveInfinity;
            nextSeek = Time.time + 1.5f;
            nextDecoySeek = Time.time + 1.5f;
            return true;
        }

        /// <summary>Orders a running depth down the wire (0 = auto).</summary>
        internal bool OrderWireBearing(float bearing)
        {
            Vector3 pos;
            if (!WireIntact || !TryGetWirePosition(out pos)) return false;
            float angle = TorpedoWireGuide.NormalizeDeg(bearing) * Mathf.Deg2Rad;
            return OrderWireWaypoint(new GlobalPosition(pos.x + Mathf.Sin(angle) * TorpedoWireGuide.MaxCableDistanceM,
                pos.y, pos.z + Mathf.Cos(angle) * TorpedoWireGuide.MaxCableDistanceM));
        }

        public bool OrderWireDepth(float depthM)
        {
            if (WireGuide == null || !WireGuide.OrderDepth(depthM)) return false;
            return true;
        }

        /// <summary>Steps the ordered depth along the presets; the depth ordered afterwards (0 = auto).</summary>
        public float StepWireDepth(int delta)
        {
            if (WireGuide == null || !WireGuide.WireIntact) return 0f;
            return WireGuide.StepDepthPreset(delta);
        }

        /// <summary>The live wire-guided torpedoes of one launcher, oldest first.</summary>
        public static List<TorpedoRun> LiveWireRunsFor(Unit launcher)
        {return CollectWires(launcher,new List<TorpedoRun>());}
        static readonly List<TorpedoRun> displayWires=new List<TorpedoRun>(16);
        internal static List<TorpedoRun> DisplayWires(Unit launcher)
        {return CollectWires(launcher,displayWires);}
        static List<TorpedoRun> CollectWires(Unit launcher,List<TorpedoRun> list)
        {
            PruneWireRuns();
            list.Clear();
            if (!launcher) return list;
            for (int i = 0; i < wireRuns.Count; i++)
            {
                TorpedoRun run = wireRuns[i];
                if (run.sender == launcher && !run.Resolved && run.WireIntact) list.Add(run);
            }
            return list;
        }

        /// <summary>Whether a launcher has any live wire-guided torpedo (no list allocated).</summary>
        internal static bool HasLiveWireRun(Unit launcher)
        {
            if (!launcher) return false;
            for (int i = 0; i < wireRuns.Count; i++)
            {
                TorpedoRun run = wireRuns[i];
                if (run && run.sender == launcher && !run.Resolved && run.WireIntact) return true;
            }
            return false;
        }

        /// <summary>The wire's orders laid over the guidance goal: the ordered course point and running depth, while no seeker holds.</summary>
        internal Vector3 ApplyWireGoal(Vector3 goal)
        {
            if (WireGuide == null || !WireGuide.WireIntact) return goal;
            if (WireGuide.HasCustomWaypoint && !homing && !homingDecoy)
            {
                marker = new GlobalPosition((float)WireGuide.WaypointX, marker.y, (float)WireGuide.WaypointZ);
                goal.x = (float)WireGuide.WaypointX;
                goal.z = (float)WireGuide.WaypointZ;
            }
            if (WireGuide.OrderedDepthM > 0f && !homing && !homingDecoy)
            {
                float targetY = -WireGuide.OrderedDepthM;
                if (!float.IsNegativeInfinity(floorY)) targetY = Mathf.Max(floorY + 3f, targetY);
                goal.y = Mathf.Min(targetY, -1f);
            }
            return goal;
        }
    }
}
