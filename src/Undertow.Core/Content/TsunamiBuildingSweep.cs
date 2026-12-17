using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>
    /// The Poseidon wave's run-up over the map's own decorative buildings (Core 0.0.31). City blocks, airport terminals,
    /// apartment rows and harbour structures are MapBuilding pieces of a networked MapBuildingSet, not units in
    /// UnitRegistry.allUnits, so the unit sweep never reached them. They are gathered once when the wave first sweeps and
    /// each is struck once, when the crest passes over it below the run-up height: the stock damage path collapses it
    /// (MapBuildingSet.DestroyBuilding, its destroyed prefab, synced to every peer).
    /// </summary>
    internal sealed class TsunamiBuildingSweep
    {
        /// <summary>Surf plumes over struck buildings, per frame at most.</summary>
        internal const int MaxPlumesPerFrame = 6;
        /// <summary>A struck building closer than this to the last plume gets no plume of its own, m.</summary>
        internal const float MinPlumeSpacingM = 55f;

        private static readonly FieldInfo SetBuildings = AccessTools.Field(typeof(MapBuildingSet), "mapBuildings");
        private static readonly FieldInfo HitPoints = AccessTools.Field(typeof(MapBuilding), "hitPoints");
        private static readonly FieldInfo BuildingSet = AccessTools.Field(typeof(MapBuilding), "buildingSet");

        /// <summary>Map buildings demolished by Poseidon waves this session.</summary>
        public static int SceneryStruck { get; internal set; }

        private readonly List<MapBuilding> buildings = new List<MapBuilding>();
        private readonly HashSet<MapBuilding> struck = new HashSet<MapBuilding>();
        private static bool warned;

        /// <summary>
        /// Pure: a building is demolished when the crest passes over it this frame (the struck band) and it stands no
        /// higher above the sea than the wave runs up there.
        /// </summary>
        public static bool ShouldDemolishBuilding(float horizontalDistM, float prevR, float currR, float altAboveSeaM, float runupM)
        {
            return PoseidonTsunamiEffect.InBand(horizontalDistM, prevR, currR) && altAboveSeaM <= runupM;
        }

        /// <summary>
        /// Pure: one more surf plume over a struck building this frame - fewer than <paramref name="maxPlumesPerFrame"/>
        /// so far and at least <paramref name="minPlumeSpacingM"/> from the last one, so a whole coastal skyline going
        /// down at once stays smooth.
        /// </summary>
        public static bool ShouldSpawnCitySurfPlume(int framePlumes, int maxPlumesPerFrame, float distFromLastPlumeM, float minPlumeSpacingM)
        {
            return framePlumes < maxPlumesPerFrame && distFromLastPlumeM >= minPlumeSpacingM;
        }

        /// <summary>Gathers the scene's live map buildings once (no per-frame scene search).</summary>
        internal static TsunamiBuildingSweep Create()
        {
            var sweep = new TsunamiBuildingSweep();
            try { sweep.CollectSceneBuildings(); }
            catch (Exception ex) { Warn(ex); }
            return sweep;
        }

        internal int Count { get { return buildings.Count; } }

        private void CollectSceneBuildings()
        {
            buildings.Clear();
            var seen = new HashSet<MapBuilding>();
            if (SetBuildings != null)
                foreach (MapBuildingSet set in UnityEngine.Object.FindObjectsByType<MapBuildingSet>(UnityEngine.FindObjectsSortMode.InstanceID))
                {
                    if (!set) continue;
                    var members = SetBuildings.GetValue(set) as MapBuilding[];
                    if (members == null) continue;
                    foreach (MapBuilding mb in members)
                        if (mb && seen.Add(mb)) buildings.Add(mb);
                }
            foreach (MapBuilding mb in UnityEngine.Object.FindObjectsByType<MapBuilding>(UnityEngine.FindObjectsSortMode.InstanceID))
                if (mb && seen.Add(mb)) buildings.Add(mb);
            if (UndertowPlugin.Log != null)
                UndertowPlugin.Log.LogInfo("Undertow tsunami: " + buildings.Count + " map buildings in reach of the run-up sweep");
        }

        /// <summary>Strikes every map building the crest passed over this frame, once (host only, like the unit sweep).</summary>
        internal void Sweep(Vector3 centre, float sea, float prevR, float currR, float crest, float scale, PersistentID ownerID)
        {
            int plumes = 0;
            bool anyPlume = false;
            Vector3 lastPlume = Vector3.zero;
            float plumeScale = PoseidonTsunamiEffect.ImpactPlumeScale(crest);
            for (int i = 0; i < buildings.Count; i++)
            {
                MapBuilding mb = buildings[i];
                if (!mb || struck.Contains(mb) || !mb.gameObject.activeInHierarchy) continue;
                if (HitPoints != null && (float)HitPoints.GetValue(mb) <= 0f) continue;
                Vector3 p = mb.transform.position;
                float dx = p.x - centre.x, dz = p.z - centre.z;
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                float dn = d / Mathf.Max(.01f, scale);
                float alt = p.y - sea;
                float runup = PoseidonTsunamiEffect.RunupElevationAt(dn);
                if (!ShouldDemolishBuilding(d, prevR, currR, alt, runup)) continue;
                struck.Add(mb);
                float dmg = PoseidonTsunamiEffect.ShoreDamageAt(dn, alt);
                try
                {
                    mb.TakeShockwave(centre, scale, dmg);
                    // MapBuilding.TakeDamage needs its set (it logs an error without one)
                    if (dmg > 0f && (BuildingSet == null || BuildingSet.GetValue(mb) != null))
                        mb.TakeDamage(0f, dmg, 1f, 0f, dmg, ownerID);
                }
                catch (Exception ex) { Warn(ex); }
                SceneryStruck++;
                NuclearEffects.ShoreStruck++;
                float spacing = anyPlume ? Vector3.Distance(lastPlume, p) : float.PositiveInfinity;
                if (ShouldSpawnCitySurfPlume(plumes, MaxPlumesPerFrame, spacing, MinPlumeSpacingM))
                {
                    try { OrdnanceEffects.MegaPlume(new Vector3(p.x, Mathf.Max(sea, p.y), p.z), plumeScale); }
                    catch (Exception ex) { Warn(ex); }
                    plumes++;
                    anyPlume = true;
                    lastPlume = p;
                }
            }
        }

        private static void Warn(Exception ex)
        {
            if (warned) return;
            warned = true;
            if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow tsunami buildings: " + ex.Message);
        }
    }
}
