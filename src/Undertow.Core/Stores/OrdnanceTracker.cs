using System;
using System.Collections.Generic;
using Undertow.Acoustics;
using Undertow.Platform;
using UnityEngine;

namespace Undertow.Stores
{
    /// <summary>One weapon under way, as the displays need it (docs/SPEC.md 6.4).</summary>
    public sealed class OrdnanceEntry
    {
        public int Id;
        public string Model;
        /// <summary>The acoustic side of whoever launched it.</summary>
        public int Side = -1;
        public FactionHQ Hq;
        /// <summary>Global metres: x east, z north, y above the sea surface.</summary>
        public double X, Y, Z;
        public Vector3 Velocity;
        public float HeadingDeg, SpeedMps;
        /// <summary>It flies like a missile right now (a rocket torpedo's payload in the water does not).</summary>
        public bool IsMissile;
        /// <summary>A torpedo making its noise in the water; such a one has an acoustic source.</summary>
        public bool IsTorpedo;
        public AcousticSource Source;
        internal bool Retired,MapWater;
        internal string MapText;
        internal int MapHeading,MapSpeed;
        public TorpedoRun Run;
        /// <summary>
        /// The native Missile that is this weapon's physical body (docs/SPEC.md 8.4), when there is one: the stock map
        /// icon, tooltip and follow camera show it, so the Undertow overlay neither draws nor picks the entry.
        /// </summary>
        public Unit BackingUnit;
        /// <summary>An underwater countermeasure (Core 0.0.27): a soft decoy or a hard-kill interceptor, never a TorpedoRun.</summary>
        public bool IsCountermeasure;
        /// <summary>...and of those, a soft decoy that makes a loud submarine-like noise.</summary>
        public bool IsDecoy;
        public CountermeasureEntity Countermeasure;
        internal readonly Dictionary<int, double> SeenAt = new Dictionary<int, double>();

        /// <summary>A live native unit carries this weapon.</summary>
        public bool BackedByUnit
        {
            get { return BackingUnit && !BackingUnit.disabled; }
        }

        /// <summary>A side heard or saw it in the refresh that has just run (not merely within the hold time).</summary>
        internal bool DetectedAt(int side, double now)
        {
            double seen;
            return side != Side && side >= 0 && SeenAt.TryGetValue(side, out seen) && seen >= now - 1e-3;
        }

        public bool IsAirborne
        {
            get { return IsMissile && Y > OrdnanceTracker.AirborneAltitude; }
        }

        public bool Underwater
        {
            get { return Y < -.3; }
        }

        /// <summary>Whether a side has it on its displays: its own always, another's for a few seconds after each detection.</summary>
        public bool VisibleTo(int side, double now)
        {
            if (side < 0) return false;
            if (side == Side) return true;
            double seen;
            return SeenAt.TryGetValue(side, out seen) && now - seen <= OrdnanceTracker.HoldSeconds;
        }
    }

    /// <summary>A radar that can see into the air: where it stands, how high its aerial is, how far it reaches.</summary>
    public struct RadarSite
    {
        public int Side;
        public double X, Z;
        /// <summary>Aerial above the sea, m.</summary>
        public float Height;
        public float RangeM;
    }

    /// <summary>Somebody who would see a buoy bobbing close by: a surface ship or an aircraft.</summary>
    public struct BuoySpotter
    {
        public int Side;
        public double X, Z;
    }

    /// <summary>
    /// Every weapon under way in one list, and who can see which (docs/SPEC.md 6.4). A side sees its own. Another
    /// side sees a torpedo while one of its sonars hears it through the acoustic model (range, layer, own noise and
    /// the seabed between), and a missile once it is out of the water and inside the radar horizon and range of one
    /// of its radars. Buoys: one's own until spent, the other side's once found.
    ///
    /// The questions are plain arithmetic on what they are given, so tests ask them without a scene; Tick() gathers
    /// the game's radars and ships twice a second and keeps the answers for the displays.
    /// </summary>
    public static class OrdnanceTracker
    {
        /// <summary>Above this a missile counts as out of the water and in the air, m.</summary>
        public const float AirborneAltitude = 2f;
        /// <summary>A detection keeps a weapon on the display this long, s.</summary>
        public const double HoldSeconds = 6.0;
        /// <summary>The geometric horizon: metres of sight per square root of a metre of height.</summary>
        public const float HorizonFactor = 3570f;
        /// <summary>A ship or an aircraft this close sees a buoy without any sonar, m.</summary>
        public const float BuoySightRange = 3000f;
        /// <summary>Reach of a radar whose own range cannot be read, m.</summary>
        public const float DefaultRadarRange = 80000f;
        /// <summary>Reach of a submarine's raised periscope radar mast against airborne missiles, m.</summary>
        public const float MastRadarRange = 35000f;
        public const float ShipAerialHeight = 15f, MastAerialHeight = 2f, GroundAerialHeight = 6f;

        public static readonly List<OrdnanceEntry> Live = new List<OrdnanceEntry>();
        private static readonly List<RadarSite> sites = new List<RadarSite>();
        private static readonly List<BuoySpotter> spotters = new List<BuoySpotter>();
        private static int nextId = 1;
        private static float clock;
        /// <summary>The acoustic clock at the last refresh; the displays compare detections against it.</summary>
        public static double Now { get; private set; }

        public static OrdnanceEntry Register(TorpedoRun run, string model, int side, FactionHQ hq)
        {
            var entry = new OrdnanceEntry { Id = nextId++, Run = run, Model = model, Side = side, Hq = hq };
            Live.Add(entry);
            return entry;
        }

        /// <summary>
        /// A countermeasure in the water (Core 0.0.27). It counts as a torpedo for the acoustic world (a loud decoy is
        /// heard by the other side's sonars, and its own side's displays show it) but it has no TorpedoRun.
        /// </summary>
        public static OrdnanceEntry RegisterCountermeasure(CountermeasureEntity entity, string model, int side, FactionHQ hq, bool isDecoy)
        {
            var entry = new OrdnanceEntry
            {
                Id = nextId++, Model = model, Side = side, Hq = hq,
                IsCountermeasure = true, IsDecoy = isDecoy, IsTorpedo = true, Countermeasure = entity
            };
            Live.Add(entry);
            return entry;
        }

        public static void Unregister(OrdnanceEntry entry)
        {
            if(entry!=null) entry.Retired=true;
            if (entry != null) Live.Remove(entry);
        }

        internal static void Reset()
        {
            Live.Clear();
            sites.Clear();
            spotters.Clear();
            clock = 0f;
        }

        // ---------------------------------------------------------------- the questions

        /// <summary>How far a radar aerial at one height sees something at another over the curve of the sea, m.</summary>
        public static float RadarHorizon(float aerialHeight, float targetAltitude)
        {
            return HorizonFactor * (Mathf.Sqrt(Mathf.Max(0f, aerialHeight)) + Mathf.Sqrt(Mathf.Max(0f, targetAltitude)));
        }

        /// <summary>A radar sees a missile: it is out of the water, inside the radar's range and above its horizon.</summary>
        public static bool RadarSees(RadarSite site, double x, double z, double altitude)
        {
            if (altitude <= AirborneAltitude || site.RangeM <= 0f) return false;
            double dx = x - site.X, dz = z - site.Z;
            double reach = Math.Min(site.RangeM, RadarHorizon(site.Height, (float)altitude));
            return dx * dx + dz * dz <= reach * reach;
        }

        public static bool MissileSeen(OrdnanceEntry entry, int side, IList<RadarSite> radars)
        {
            if (entry == null || !entry.IsAirborne || radars == null) return false;
            for (int i = 0; i < radars.Count; i++)
                if (radars[i].Side == side && RadarSees(radars[i], entry.X, entry.Z, entry.Y)) return true;
            return false;
        }

        /// <summary>A sonar of this side hears the torpedo now: inside its acoustic range, the seabed not in the way.</summary>
        public static bool TorpedoHeard(AcousticWorld world, OrdnanceEntry entry, int side)
        {
            return world != null && entry != null && entry.IsTorpedo && entry.Source != null && world.HeardBy(side, entry.Source);
        }

        /// <summary>Brings every weapon's detections up to date for all sides but its own.</summary>
        public static void Refresh(AcousticWorld world, IList<OrdnanceEntry> entries, IList<RadarSite> radars, int sideCount)
        {
            if (world == null || entries == null) return;
            Now = world.Now;
            for (int i = 0; i < entries.Count; i++)
            {
                OrdnanceEntry e = entries[i];
                // a countermeasure whose side is unknown is never pushed to anyone as a hostile contact; one's own
                // decoys are skipped below like one's own torpedoes, the other side hears them through its sonars
                if (e == null || (e.IsCountermeasure && e.Side < 0)) continue;
                for (int side = 0; side < sideCount; side++)
                {
                    if (side == e.Side) continue;
                    if (TorpedoHeard(world, e, side) || MissileSeen(e, side, radars)) e.SeenAt[side] = world.Now;
                }
            }
        }

        /// <summary>
        /// Finds the other side's buoys (6.4): the splash is heard by a sonar, the pings of an active one are caught
        /// by an intercept receiver, or a ship or aircraft comes close enough to see it. Found is found: the mark stays
        /// until the buoy is spent.
        /// </summary>
        public static void DetectBuoys(AcousticWorld world, IList<Buoy> buoys, IList<BuoySpotter> watchers, int sideCount)
        {
            if (world == null || buoys == null) return;
            sideCount = Math.Min(sideCount, 31);
            for (int i = 0; i < buoys.Count; i++)
            {
                Buoy b = buoys[i];
                if (b.State == BuoyState.Spent) continue;
                for (int side = 0; side < sideCount; side++)
                {
                    int bit = 1 << side;
                    if (side == b.Side || (b.DetectedSides & bit) != 0) continue;
                    bool found = b.Splash != null && world.HeardBy(side, b.Splash);
                    if (!found && b.Type == BuoyType.Active && b.Sensor != null && b.Sensor.Pinging) found = PingsCaught(world.Sensors, b.Sensor, side);
                    if (!found && watchers != null)
                        for (int k = 0; k < watchers.Count && !found; k++)
                        {
                            if (watchers[k].Side != side) continue;
                            double dx = watchers[k].X - b.X, dz = watchers[k].Z - b.Z;
                            found = dx * dx + dz * dz <= BuoySightRange * BuoySightRange;
                        }
                    if (found) b.DetectedSides |= bit;
                }
            }
        }

        internal static bool PingsCaught(List<AcousticSensor> receivers, AcousticSensor pinger, int side)
        {
            long key = -(long)pinger.Id;
            for (int i = 0; i < receivers.Count; i++)
            {
                AcousticSensor o = receivers[i];
                if (o.Side != side || o.Spec.Kind != SensorKind.Intercept || !o.Working) continue;
                SensorContact c;
                if (o.Contacts.TryGetValue(key, out c) && c.Held) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- the game

        /// <summary>Each frame of the acoustic driver; the looking is done twice a second.</summary>
        internal static void Tick(AcousticDriver driver, float dt)
        {
            if (driver == null || driver.World == null) return;
            Now = driver.World.Now;
            clock += dt;
            if (clock < .5f) return;
            clock = 0f;
            bool buoys = driver.Buoys != null && driver.Buoys.Buoys.Count > 0;
            if (Live.Count == 0 && !buoys) return;
            try
            {
                Gather(driver, Live.Count > 0, buoys);
                int sideCount = driver.SidePictures.Count;
                if (Live.Count > 0)
                {
                    Refresh(driver.World, Live, sites, sideCount);
                    PushTracking(driver, Live, sideCount);
                }
                if (buoys) DetectBuoys(driver.World, driver.Buoys.Buoys, spotters, sideCount);
            }
            catch (Exception ex)
            {
                // the displays' helper must never stop the acoustic model that calls it
                if (!warned) UndertowPlugin.Log.LogWarning("Undertow weapon tracking: " + ex.Message);
                warned = true;
            }
        }
        private static bool warned;

        /// <summary>
        /// A weapon with a native body that another side has just heard becomes known to that side's headquarters,
        /// as stock sensors would make it known: its map icon, tooltip and threat warnings (docs/SPEC.md 8.4).
        /// </summary>
        private static void PushTracking(AcousticDriver driver, IList<OrdnanceEntry> entries, int sideCount)
        {
            double now = driver.World.Now;
            for (int i = 0; i < entries.Count; i++)
            {
                OrdnanceEntry e = entries[i];
                if (e == null || !e.BackedByUnit || !e.BackingUnit.IsServer) continue;
                for (int side = 0; side < sideCount; side++)
                {
                    if (!e.DetectedAt(side, now)) continue;
                    FactionHQ hq = driver.HqForSide(side);
                    if (!hq || hq == e.Hq) continue;
                    hq.RpcUpdateTrackingInfo(e.BackingUnit.persistentID);
                }
            }
        }

        private static void Gather(AcousticDriver driver, bool radars, bool watchers)
        {
            sites.Clear();
            spotters.Clear();
            List<Unit> all = UnitRegistry.allUnits;
            if (all == null) return;
            float sea = Datum.LocalSeaY;
            for (int i = 0; i < all.Count; i++)
            {
                Unit unit = all[i];
                if (!unit || unit.disabled || !unit.NetworkHQ) continue;
                int side = driver.SideNumber(unit.NetworkHQ);
                SubmarinePlatform boat = unit is Ship ? SubmarineRegistry.PlatformOf((Ship)unit) : null;
                GlobalPosition at = unit.GlobalPosition();
                if (watchers && side >= 0 && (unit is Aircraft || (unit is Ship && (!boat || boat.Surfaced))))
                    spotters.Add(new BuoySpotter { Side = side, X = at.x, Z = at.z });
                if (!radars) continue;
                float height, range;
                if (boat)
                {
                    // a boat's radar is its mast, and only while that is out of the water
                    if (!boat.DetectorExposed(true)) continue;
                    height = MastAerialHeight;
                    range = MastRadarRange;
                }
                else
                {
                    TargetDetector detector = unit.radar;
                    if (!(detector is Radar) || !detector.activated || !detector.IsOperational()) continue;
                    range = detector.GetRadarRange();
                    if (range <= 0f || float.IsNaN(range) || float.IsInfinity(range)) range = DefaultRadarRange;
                    float above = unit.transform.position.y - sea;
                    height = unit is Aircraft ? Mathf.Max(GroundAerialHeight, above) :
                        unit is Ship ? ShipAerialHeight : Mathf.Max(GroundAerialHeight, above + GroundAerialHeight);
                }
                if (side < 0) side = driver.SideFor(unit.NetworkHQ);
                if (side >= 0) sites.Add(new RadarSite { Side = side, X = at.x, Z = at.z, Height = height, RangeM = range });
            }
        }
    }
}
