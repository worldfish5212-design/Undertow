using System;
using System.Collections;
using System.Globalization;
using System.IO;
using BepInEx;
using UnityEngine;

namespace Undertow.Ocean
{
    /// <summary>
    /// Fills WaterColumn.Grid whenever a map is loaded: from the cache file if the map's terrain has not changed,
    /// otherwise by sampling the map (spread over frames) and writing the cache (design document 18.2 step 4, 18.8).
    ///
    /// Where the depth comes from, per grid node (measured on both stock maps, 2026-12-01):
    ///   1. the terrain collider under the node (layer "Statics"): land, or the real seabed a hull would touch.
    ///      Heartland is covered completely: its sea floor is real and nowhere deeper than about 200 m.
    ///   2. Ignus only has colliders for its islands and their skirts (down to 60..140 m); 92% of the map has no seabed
    ///      at all. There the map's ocean depth texture marks the water its author painted shallow: the texture's value
    ///      runs from the land value at the shore to 0 at about 200 m (on Heartland, where it can be checked against
    ///      the colliders, it is linear in depth).
    ///   3. past the painted shelf nothing in the map tells the depth: the seabed is continued downwards from the
    ///      nearest known node with a fixed slope until it reaches the abyssal depth.
    /// </summary>
    public class BathymetryBuilder : MonoBehaviour
    {
        public const float CellSize = 250f;
        /// <summary>Bump when the sampling rules change: older cache files are then rebuilt.</summary>
        private const int RulesVersion = 3;
        private const int RaysPerFrame = 6000;
        private const int StaticsMask = 1 << 6;

        /// <summary>Depth of open ocean whose depth nothing in the map tells, m.</summary>
        public static float AbyssDepth = 1500f;
        /// <summary>Depth the ocean depth texture stands for where it has faded to 0, m.</summary>
        public static float TextureFullDepth = 200f;
        /// <summary>How steeply the seabed falls away past the last known node (0.08 = 80 m per kilometre).</summary>
        public static float SeabedSlope = 0.08f;

        private string builtFor;        // map + signature of the grid in WaterColumn
        private bool building;
        private float nextCheck;
        private readonly RaycastHit[] hits = new RaycastHit[24];

        internal static void Install()
        {
            GameObject go = new GameObject("Undertow.BathymetryBuilder");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<BathymetryBuilder>();
            // the acoustic model lives on the same water (design 4, 5): started here, with the sea it listens in
            try
            {
                Acoustics.AcousticDriver.Install();
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogError("Undertow: the acoustic model could not be started: " + ex);
            }
        }

        private void Update()
        {
            if (building || Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 1f;
            try
            {
                MapSettings ms = CurrentMap();
                if (ms == null)
                {
                    if (WaterColumn.Grid != null)
                    {
                        WaterColumn.Grid = null;       // back in the menu
                        builtFor = null;
                    }
                    return;
                }
                string signature = Signature(ms);
                string key = ms.name + "|" + signature;
                if (key == builtFor) return;
                StartCoroutine(Build(ms, signature, key));
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogError("Undertow: bathymetry check failed: " + ex);
                nextCheck = Time.unscaledTime + 30f;
            }
        }

        private static MapSettings CurrentMap()
        {
            GameState gs = GameManager.gameState;
            if (gs != GameState.SinglePlayer && gs != GameState.Multiplayer && gs != GameState.Editor) return null;
            LevelInfo li = NetworkSceneSingleton<LevelInfo>.i;
            if (li == null || Datum.origin == null) return null;
            MapSettings ms = li.LoadedMapSettings;
            if (ms == null || ms.MapSize.x < 1000f || ms.MapSize.y < 1000f) return null;
            return ms;
        }

        /// <summary>Changes when the terrain a grid was sampled from does.</summary>
        private static string Signature(MapSettings ms)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            Texture2D t = ms.OceanDepthmap;
            return "r" + RulesVersion + "_c" + CellSize.ToString("0", inv) + "_" + ms.MapSize.x.ToString("0", inv) + "x" + ms.MapSize.y.ToString("0", inv) +
                   "_" + (t != null ? t.name + "_" + t.width + "x" + t.height : "nodepthmap") + "_v" + Application.version;
        }

        private static string CachePath(MapSettings ms)
        {
            string safe = ms.name;
            foreach (char c in Path.GetInvalidFileNameChars()) safe = safe.Replace(c, '_');
            return Path.Combine(Path.Combine(Paths.CachePath, "Undertow"), "bathymetry_" + safe + ".bin");
        }

        private IEnumerator Build(MapSettings ms, string signature, string key)
        {
            building = true;
            string map = ms.name;
            string path = CachePath(ms);
            BathymetryGrid grid = BathymetryGrid.Load(path, map, signature);
            if (grid != null && grid.Cell == CellSize &&
                grid.Nx == Mathf.Max(2, Mathf.RoundToInt(ms.MapSize.x / CellSize) + 1) &&
                grid.Nz == Mathf.Max(2, Mathf.RoundToInt(ms.MapSize.y / CellSize) + 1))
            {
                WaterColumn.Grid = grid;
                builtFor = key;
                building = false;
                UndertowPlugin.Log.LogInfo("Undertow: bathymetry of " + map + " read from cache (" + Describe(grid) + ").");
                yield break;
            }

            // let the map finish loading its terrain before sampling it
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 3f) yield return null;

            grid = new BathymetryGrid(map, signature, ms.MapSize.x, ms.MapSize.y, CellSize);
            DepthTexture tex = DepthTexture.Read(ms.OceanDepthmap);
            int count = grid.Nx * grid.Nz;
            float[] shade = new float[count];        // the depth texture's value at each node
            bool[] known = new bool[count];
            int done = 0;
            bool lost = false;
            for (int iz = 0; iz < grid.Nz && !lost; iz++)
            {
                for (int ix = 0; ix < grid.Nx; ix++)
                {
                    if (CurrentMapName() != map)
                    {
                        lost = true;      // the map was unloaded while sampling
                        break;
                    }
                    int i = iz * grid.Nx + ix;
                    float gx = grid.NodeX(ix), gz = grid.NodeZ(iz);
                    shade[i] = tex != null ? tex.ValueAt((gx + 0.5f * ms.MapSize.x) / ms.MapSize.x, (gz + 0.5f * ms.MapSize.y) / ms.MapSize.y) : 0f;
                    float depth;
                    known[i] = RayDepth(gx, gz, out depth);
                    if (known[i])
                    {
                        grid.Depth[i] = Mathf.Max(0f, depth);
                        if (depth <= 0f) grid.LandNodes++;
                        else grid.ColliderNodes++;
                    }
                    if (++done % RaysPerFrame == 0) yield return null;
                }
            }
            if (lost)
            {
                building = false;
                yield break;
            }
            FillOpenWater(grid, known, shade, tex != null);
            grid.Recount();
            WaterColumn.Grid = grid;
            builtFor = key;
            building = false;
            UndertowPlugin.Log.LogInfo("Undertow: bathymetry of " + map + " sampled in " + (Time.realtimeSinceStartup - start - 3f).ToString("0.0", CultureInfo.InvariantCulture) +
                                       " s (" + Describe(grid) + ").");
            try
            {
                grid.Save(path);
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogWarning("Undertow: could not write the bathymetry cache " + path + ": " + ex.Message);
            }
        }

        private static string CurrentMapName()
        {
            LevelInfo li = NetworkSceneSingleton<LevelInfo>.i;
            MapSettings ms = li != null ? li.LoadedMapSettings : null;
            return ms != null ? ms.name : null;
        }

        /// <summary>
        /// The lowest static surface under a node, as depth below the sea (negative: land). The lowest, so that a bridge
        /// or a rig standing over the water does not turn the node into land. False: nothing solid there at all.
        /// </summary>
        private bool RayDepth(float gx, float gz, out float depth)
        {
            float sea = Datum.LocalSeaY;
            Vector3 local = GlobalPositionExtensions.ToLocalPosition(new GlobalPosition(gx, 0f, gz));
            int n = Physics.RaycastNonAlloc(new Vector3(local.x, sea + 6000f, local.z), Vector3.down, hits, 16000f, StaticsMask, QueryTriggerInteraction.Ignore);
            depth = 0f;
            if (n <= 0) return false;
            float lowest = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                // The yard's static collision shell can be the only hit beyond an
                // Ignus island skirt. Never bake a mission's piers into map terrain.
                if (hits[i].collider.GetComponentInParent<Content.GreycapeBase>()) continue;
                if (hits[i].point.y < lowest) lowest = hits[i].point.y;
            }
            if (float.IsPositiveInfinity(lowest)) return false;
            depth = sea - lowest;
            return true;
        }

        /// <summary>Gives a depth to every node the colliders left open (see the class comment, rules 2 and 3).</summary>
        private static void FillOpenWater(BathymetryGrid grid, bool[] known, float[] shade, bool haveTexture)
        {
            int nx = grid.Nx, nz = grid.Nz, count = nx * nz;
            float[] depth = grid.Depth;

            // rule 2: the painted shelf. The texture's land value is taken from the map itself.
            float landShade = 0f;
            if (haveTexture && grid.LandNodes > 0)
            {
                float[] land = new float[grid.LandNodes];
                int k = 0;
                for (int i = 0; i < count && k < land.Length; i++)
                    if (known[i] && depth[i] <= 0f) land[k++] = shade[i];
                Array.Sort(land, 0, k);
                landShade = k > 0 ? land[k / 2] : 0f;
            }
            bool useTexture = landShade > 0.3f;
            for (int i = 0; i < count; i++)
            {
                if (known[i]) continue;
                if (useTexture && shade[i] >= 0.02f)
                {
                    depth[i] = Mathf.Clamp(TextureFullDepth * (1f - shade[i] / landShade), 5f, TextureFullDepth);
                    known[i] = true;
                    grid.TextureNodes++;
                }
                else depth[i] = float.PositiveInfinity;
            }

            // rule 3: the seabed falls away from every known node with a fixed slope (a chamfer distance sweep)
            float straight = SeabedSlope * grid.Cell, diagonal = straight * 1.41421356f;
            for (int pass = 0; pass < 6; pass++)
            {
                bool changed = false;
                for (int iz = 0; iz < nz; iz++)
                    for (int ix = 0; ix < nx; ix++)
                        changed |= Relax(depth, known, nx, nz, ix, iz, -1, straight, diagonal);
                for (int iz = nz - 1; iz >= 0; iz--)
                    for (int ix = nx - 1; ix >= 0; ix--)
                        changed |= Relax(depth, known, nx, nz, ix, iz, 1, straight, diagonal);
                if (!changed) break;
            }
            for (int i = 0; i < count; i++)
            {
                if (known[i]) continue;
                if (depth[i] > AbyssDepth) depth[i] = AbyssDepth;
                grid.DefaultNodes++;
            }
        }

        /// <summary>One node of a sweep: looks at the four neighbours already visited in this sweep direction.</summary>
        private static bool Relax(float[] depth, bool[] known, int nx, int nz, int ix, int iz, int dir, float straight, float diagonal)
        {
            int i = iz * nx + ix;
            if (known[i]) return false;
            float best = depth[i];
            int jz = iz + dir;
            if (ix + dir >= 0 && ix + dir < nx) best = Mathf.Min(best, depth[i + dir] + straight);
            if (jz >= 0 && jz < nz)
            {
                int row = jz * nx;
                best = Mathf.Min(best, depth[row + ix] + straight);
                if (ix > 0) best = Mathf.Min(best, depth[row + ix - 1] + diagonal);
                if (ix < nx - 1) best = Mathf.Min(best, depth[row + ix + 1] + diagonal);
            }
            if (best < depth[i] - 0.01f)
            {
                depth[i] = best;
                return true;
            }
            return false;
        }

        private static string Describe(BathymetryGrid g)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            int[] zones = new int[5];
            for (int i = 0; i < g.Depth.Length; i++) zones[(int)WaterColumn.ZoneOf(g.Depth[i])]++;
            float total = Mathf.Max(1, g.Depth.Length);
            return g.Nx + " x " + g.Nz + " nodes of " + g.Cell.ToString("0", inv) + " m; land " + (100f * zones[0] / total).ToString("0", inv) + "%, very shallow " +
                   (100f * zones[1] / total).ToString("0.#", inv) + "%, shallow " + (100f * zones[2] / total).ToString("0.#", inv) + "%, shelf " +
                   (100f * zones[3] / total).ToString("0.#", inv) + "%, deep " + (100f * zones[4] / total).ToString("0.#", inv) + "%; deepest " + g.Deepest.ToString("0", inv) +
                   " m; from colliders " + g.ColliderNodes + ", depth texture " + g.TextureNodes + ", default " + g.DefaultNodes;
        }
    }
}
