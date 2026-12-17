using System;
using System.Collections.Generic;
using Undertow.Content;
using UnityEngine;

namespace Undertow.Acoustics
{
    /// <summary>
    /// Core 0.0.31, priority 4: the coastal facilities in a running mission, owned and ticked by <see cref="AcousticDriver"/>.
    /// Every 2 s it finds the live UT_VlfStation / UT_ArrayTerminal buildings, every second it reads their health (the
    /// parts' hit points against those first seen). An array terminal lays three seabed hydrophone nodes offshore and
    /// registers them as passive sensors of its side's shared picture (host only); damage silences nodes and dulls the
    /// rest. A VLF station's health and place go to <see cref="VlfSites"/>, from which a submerged boat's one-way downlink
    /// is judged (<see cref="EvaluateBoatVlf"/>). Losing a terminal, or a side's last VLF station, is told to the local
    /// helm / ASW station. The rules are <see cref="ShoreFacilityLogic"/> (pure, checked offline).
    /// </summary>
    internal sealed class ShoreFacilityDriver
    {
        public const float ScanSeconds = 2f;
        public const float HealthSeconds = 1f;

        private sealed class Site
        {
            internal Building Building;
            internal ShoreFacility Marker;
            internal bool Vlf;
            internal FactionHQ Hq;
            internal int Side = -1;
            internal bool WasAlive = true;
            internal SensorSpec Spec;
            internal readonly AcousticSensor[] Nodes = new AcousticSensor[ShoreFacilityLogic.SosusNodeCount];
            internal readonly bool[] Placeable = new bool[ShoreFacilityLogic.SosusNodeCount];
            internal VlfSiteSnapshot VlfView;
            internal SosusSiteSnapshot SosusView;
        }

        private static readonly List<VlfSiteSnapshot> vlfSites = new List<VlfSiteSnapshot>();
        private static readonly List<SosusSiteSnapshot> sosusSites = new List<SosusSiteSnapshot>();

        /// <summary>The mission's VLF stations (every side's; the map draws its own side's).</summary>
        public static IList<VlfSiteSnapshot> VlfSites { get { return vlfSites; } }
        /// <summary>The mission's seabed array terminals and their nodes.</summary>
        public static IList<SosusSiteSnapshot> SosusSites { get { return sosusSites; } }
        /// <summary>Notices told to the local stations (tests).</summary>
        public static int Notices { get; private set; }
        /// <summary>Seabed nodes registered in the acoustic world now (tests).</summary>
        public static int RegisteredNodes { get; private set; }

        private readonly List<Site> sites = new List<Site>();
        private readonly HashSet<Building> known = new HashSet<Building>();
        private readonly Dictionary<Building, float> initialHitPoints = new Dictionary<Building, float>();
        private float nextScan, nextHealth;

        /// <summary>
        /// The best VLF link a boat of <paramref name="side"/> at (x, z), so deep, has with its side's stations (None when the
        /// side has none), and that link's broadcast interval.
        /// </summary>
        public static VlfLinkState EvaluateBoatVlf(int side, double x, double z, float boatDepthM, bool towArrayDeployed, out float broadcastIntervalSec)
        {
            return ShoreFacilityLogic.BestVlfLink(vlfSites, side, x, z, boatDepthM, towArrayDeployed, out broadcastIntervalSec);
        }

        internal void Tick(AcousticDriver d)
        {
            if (d == null || d.World == null) return;
            float now = Time.time;
            if (now >= nextScan)
            {
                nextScan = now + ScanSeconds;
                Scan(d);
            }
            if (now >= nextHealth)
            {
                nextHealth = now + HealthSeconds;
                Check(d);
            }
        }

        /// <summary>The mission ended: the nodes leave the water, the snapshots go.</summary>
        internal void Reset(AcousticDriver d)
        {
            for (int i = 0; i < sites.Count; i++)
                for (int k = 0; k < sites[i].Nodes.Length; k++)
                {
                    if (sites[i].Nodes[k] != null && d != null && d.World != null) d.World.Remove(sites[i].Nodes[k]);
                    sites[i].Nodes[k] = null;
                }
            sites.Clear();
            known.Clear();
            initialHitPoints.Clear();
            vlfSites.Clear();
            sosusSites.Clear();
            RegisteredNodes = 0;
        }

        // ---------------------------------------------------------------- finding the facilities

        private void Scan(AcousticDriver d)
        {
            List<Unit> all = UnitRegistry.allUnits;
            if (all == null) return;
            for (int i = 0; i < all.Count; i++)
            {
                Building b = all[i] as Building;
                if (!b || b.disabled || known.Contains(b)) continue;
                ShoreFacility marker = b.GetComponent<ShoreFacility>();
                if (!marker) continue;
                string key = marker.Key;
                bool vlf = key == ShoreFacility.VlfKey;
                if (!vlf && key != ShoreFacility.ArrayKey) continue;
                known.Add(b);
                Add(d, b, marker, vlf);
            }
        }

        private void Add(AcousticDriver d, Building b, ShoreFacility marker, bool vlf)
        {
            Site s = new Site { Building = b, Marker = marker, Vlf = vlf, Hq = b.NetworkHQ };
            s.Side = s.Hq ? d.SideFor(s.Hq) : -1;
            GlobalPosition at = GlobalPositionExtensions.ToGlobalPosition(b.transform.position);
            float health = BuildingHealthFraction(b);
            if (vlf)
            {
                s.VlfView = new VlfSiteSnapshot { X = at.x, Z = at.z, Side = s.Side, Alive = true, Health = health };
                vlfSites.Add(s.VlfView);
            }
            else
            {
                s.SosusView = new SosusSiteSnapshot { X = at.x, Z = at.z, Side = s.Side, Alive = true, Health = health };
                Vector3 forward = b.transform.forward;
                forward.y = 0f;
                PlaceNodes(d, s, at.x, at.z, forward.x, forward.z);
                sosusSites.Add(s.SosusView);
                if (b.IsServer) RegisterNodes(d, s);
            }
            sites.Add(s);
            if (UndertowPlugin.Log != null)
                UndertowPlugin.Log.LogInfo("Undertow: coastal facility " + (vlf ? ShoreFacility.VlfKey : ShoreFacility.ArrayKey) + " on side " + s.Side +
                                           " at " + at.x.ToString("0") + ", " + at.z.ToString("0"));
        }

        /// <summary>
        /// Three nodes 5.5 km out along the waterfront's forward, 4 km apart; one ashore or in the shallows is marched seaward
        /// in 1 km steps (up to 12 km) to 18 m of water. A terminal laid with its back to the sea gets the other way round.
        /// </summary>
        private static void PlaceNodes(AcousticDriver d, Site s, double x, double z, float fx, float fz)
        {
            Func<double, double, float> water = d.WaterDepth;
            double[] xs, zs;
            int found = Lay(water, x, z, fx, fz, out xs, out zs, s.Placeable);
            if (found == 0)
            {
                bool[] back = new bool[ShoreFacilityLogic.SosusNodeCount];
                double[] bx, bz;
                if (Lay(water, x, z, -fx, -fz, out bx, out bz, back) > 0)
                {
                    xs = bx;
                    zs = bz;
                    Array.Copy(back, s.Placeable, back.Length);
                }
            }
            for (int i = 0; i < ShoreFacilityLogic.SosusNodeCount; i++)
            {
                s.SosusView.NodeX[i] = xs[i];
                s.SosusView.NodeZ[i] = zs[i];
            }
        }

        private static int Lay(Func<double, double, float> water, double x, double z, float fx, float fz, out double[] xs, out double[] zs, bool[] placeable)
        {
            ShoreFacilityLogic.ComputeSosusNodePositions(x, z, fx, fz, out xs, out zs);
            int found = 0;
            for (int i = 0; i < xs.Length; i++)
            {
                double nx, nz;
                placeable[i] = ShoreFacilityLogic.MarchNodeSeaward(xs[i], zs[i], fx, fz, water, out nx, out nz);
                if (!placeable[i]) continue;
                xs[i] = nx;
                zs[i] = nz;
                found++;
            }
            return found;
        }

        private static void RegisterNodes(AcousticDriver d, Site s)
        {
            if (s.Side < 0 || s.Side >= d.SidePictures.Count) return;
            s.Spec = SensorCatalogue.SeabedArray(ShoreFacilityLogic.SosusPassiveKm);
            for (int i = 0; i < s.Nodes.Length; i++)
            {
                if (!s.Placeable[i]) continue;
                AcousticSensor n = d.World.AddSensor(s.Spec, ShoreFacilityLogic.SosusTag, s.Side, null, d.SidePictures[s.Side]);
                double x = s.SosusView.NodeX[i], z = s.SosusView.NodeZ[i];
                float water = d.WaterDepth(x, z);
                n.X = x;
                n.Z = z;
                n.Depth = float.IsInfinity(water) ? s.Spec.FixedDepth : ShoreFacilityLogic.SosusNodeDepth(water);
                n.HeadingDeg = 0f;
                n.SpeedKnots = 0f;
                n.Period = 1f;
                n.Owner = s.Marker;
                s.Nodes[i] = n;
                RegisteredNodes++;
            }
        }

        // ---------------------------------------------------------------- health, every second

        /// <summary>The remaining hit points of the building's parts against those first seen, 0..1; 0 when it is gone.</summary>
        internal float BuildingHealthFraction(Building b)
        {
            if (!b || b.disabled) return 0f;
            List<UnitPart> parts = b.GetAllParts();
            float sum = 0f;
            if (parts != null)
                for (int i = 0; i < parts.Count; i++)
                    if (parts[i]) sum += Mathf.Max(0f, parts[i].hitPoints);
            float initial;
            if (!initialHitPoints.TryGetValue(b, out initial) || sum > initial)
            {
                initial = sum;
                initialHitPoints[b] = initial;
            }
            return initial > 0f ? ShoreFacilityLogic.HealthRatio(sum, initial) : 1f;
        }

        private void Check(AcousticDriver d)
        {
            for (int i = 0; i < sites.Count; i++)
            {
                Site s = sites[i];
                Building b = s.Building;
                bool alive = b && !b.disabled;
                float health = alive ? BuildingHealthFraction(b) : 0f;
                if (alive && b.NetworkHQ != s.Hq)
                {
                    // captured: the site and its nodes change sides
                    s.Hq = b.NetworkHQ;
                    s.Side = s.Hq ? d.SideFor(s.Hq) : -1;
                    for (int k = 0; k < s.Nodes.Length; k++)
                    {
                        if (s.Nodes[k] == null) continue;
                        s.Nodes[k].Side = s.Side;
                        s.Nodes[k].Picture = s.Side >= 0 && s.Side < d.SidePictures.Count ? d.SidePictures[s.Side] : null;
                    }
                }
                if (s.Vlf)
                {
                    s.VlfView.Alive = alive;
                    s.VlfView.Health = health;
                    s.VlfView.Side = s.Side;
                    if (s.WasAlive && !alive && !AnyVlfAlive(s.Side))
                        Notify(s.Hq, "甚低频通信站全部损毁 · 水下失去 VLF 广播接收", "All VLF stations lost · submerged downlink offline", true);
                }
                else
                {
                    int active = ShoreFacilityLogic.ActiveSosusNodes(alive, health);
                    float scale = ShoreFacilityLogic.SosusSensitivityScale(alive, health);
                    SosusSiteSnapshot view = s.SosusView;
                    view.Alive = alive;
                    view.Health = health;
                    view.Side = s.Side;
                    view.PassiveKm = ShoreFacilityLogic.SosusPassiveKm * scale;
                    if (s.Spec != null) s.Spec.PassiveKm = ShoreFacilityLogic.SosusPassiveKm * scale;
                    for (int k = 0; k < ShoreFacilityLogic.SosusNodeCount; k++)
                    {
                        bool on = s.Placeable[k] && ShoreFacilityLogic.SosusNodeActive(k, active);
                        view.NodeActive[k] = on;
                        if (s.Nodes[k] != null) s.Nodes[k].Working = on;
                    }
                    if (s.WasAlive && !alive)
                        Notify(s.Hq, "海底监听阵终端站被摧毁 · SOSUS 监听阵离线", "Seabed array terminal destroyed · SOSUS offline", false);
                }
                s.WasAlive = alive;
            }
        }

        private bool AnyVlfAlive(int side)
        {
            for (int i = 0; i < sites.Count; i++)
                if (sites[i].Vlf && sites[i].Side == side && sites[i].VlfView.Alive) return true;
            return false;
        }

        /// <summary>Tells the local player of that side: the manned helm, and (for the array) the ASW station of the aircraft he flies.</summary>
        private static void Notify(FactionHQ hq, string zh, string en, bool helmOnly)
        {
            try
            {
                FactionHQ local;
                if (!hq || !GameManager.GetLocalHQ(out local) || local != hq) return;
                Helm.HelmStation helm = Helm.HelmStation.Instance;
                bool told = false;
                if (helm && helm.Active && helm.Boat)
                {
                    helm.Say(zh, en, 6f);
                    told = true;
                }
                if (!helmOnly)
                {
                    Display.AswStation asw = Display.AswStation.Instance;
                    if (asw && asw.Kit != null)
                    {
                        asw.Say(zh, en, 6f);
                        told = true;
                    }
                }
                if (told) Notices++;
                if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogInfo("Undertow: " + en);
            }
            catch (Exception)
            {
            }
        }
    }
}
