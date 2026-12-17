using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Undertow.Ocean
{
    /// <summary>Mission-scoped environment stored alongside the game's own mission JSON.</summary>
    public static class MissionWater
    {
        public const int Weather = -1;
        public const int DefaultLayer = -1;

        private sealed class Settings
        {
            internal int Sea = Weather, Layer = DefaultLayer;
            internal JObject Source;
            internal readonly List<WaterRegion> Regions = new List<WaterRegion>();
            internal readonly Dictionary<WaterRegion,JObject> RegionFields = new Dictionary<WaterRegion,JObject>();
            internal string Error, SaveError;
            internal bool Edited;
            internal int RegionRevision;
        }

        private static readonly ConditionalWeakTable<Mission, Settings> states = new ConditionalWeakTable<Mission, Settings>();
        private static readonly ConditionalWeakTable<Mission, Settings>.CreateValueCallback readSettings = Read;
        public static string LastSaveError { get; private set; }

        internal static void Install(GameObject host, Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(Mission), "BeforeSave"),
                prefix: new HarmonyMethod(typeof(MissionWater), "BeforeSave"));
            // This is the native post-serialization callback common to Save, Save As, versions and test/play copies.
            // Both the exact output key and the source object are available before SaveMissionTemp reloads its copy.
            harmony.Patch(AccessTools.Method(typeof(MissionSaveLoad), "SaveObjectiveGraphLayout"),
                postfix: new HarmonyMethod(typeof(MissionWater), "Saved"));
            host.AddComponent<MissionWaterEditor>();
            host.AddComponent<MissionSeaSurface>();
        }

        private static void BeforeSave(Mission __instance)
        {
            // Save As may replace LoadKey with its destination before AfterSave fires.
            states.GetValue(__instance, readSettings);
        }

        public static string SidecarPath(MissionKey key)
        {
            string path;
            if (key.Group == null || !key.Group.TryGetFilePath(key, out path) || string.IsNullOrWhiteSpace(path)) return null;
            return Path.ChangeExtension(path, ".undertow.json");
        }

        private static string Problem(Exception e)
        {
            return e.GetType().Name + " – " + e.Message;
        }

        private static JObject ReadDocument(string path)
        {
            var document = JObject.Parse(File.ReadAllText(path, Encoding.UTF8));
            var version = document["schemaVersion"];
            if (version != null && (version.Type != JTokenType.Integer || (int)version != 1))
                throw new InvalidDataException("Unsupported Undertow mission schema");
            if (document["environment"] != null && !(document["environment"] is JObject))
                throw new InvalidDataException("Expected an environment object");
            return document;
        }

        private static bool ValidLayer(int value)
        {
            return value == DefaultLayer || value == 0 || value == 40 || value == 80 || value == 120 || value == 160;
        }

        private static int ReadSea(JToken token, int missing)
        {
            if (token == null) return missing;
            if (token.Type == JTokenType.String && (string)token == "weather") return Weather;
            if (token.Type == JTokenType.Integer)
            {
                int value = (int)token;
                if (value >= 0 && value <= 6) return value;
            }
            throw new InvalidDataException("seaState requires weather or an integer from 0 to 6");
        }

        private static int ReadLayer(JToken token)
        {
            if (token == null) return DefaultLayer;
            if (token.Type == JTokenType.Integer && (int)token >= 0 && ValidLayer((int)token)) return (int)token;
            throw new InvalidDataException("layerDepthMetres requires 0, 40, 80, 120 or 160");
        }

        private static double Coordinate(JObject obj, string key)
        {
            var value = obj[key];
            if (value == null || (value.Type != JTokenType.Float && value.Type != JTokenType.Integer))
                throw new InvalidDataException("Water region requires a numeric " + key);
            return (double)value;
        }

        private static Settings Read(Mission mission)
        {
            var state = new Settings();
            try
            {
                if (!mission.LoadKey.HasValue) return state;
                string path = SidecarPath(mission.LoadKey.Value);
                if (path == null || !File.Exists(path)) return state;
                state.Source = ReadDocument(path);
                var env = state.Source["environment"] as JObject;
                if (env == null) return state;
                state.Sea = ReadSea(env["seaState"], Weather);
                state.Layer = ReadLayer(env["layerDepthMetres"]);
                if (env["regions"] != null)
                {
                    var rows = env["regions"] as JArray;
                    if (rows == null) throw new InvalidDataException("Expected an array of water regions");
                    foreach (var row in rows)
                    {
                        var obj = row as JObject;
                        var region = new WaterRegion();
                        if (obj == null || !region.SetBounds(Coordinate(obj,"west"),Coordinate(obj,"south"),Coordinate(obj,"east"),Coordinate(obj,"north")))
                            throw new InvalidDataException("Water region requires a finite, nonempty rectangle");
                        region.Sea = ReadSea(obj["seaState"], WaterRegion.InheritSea);
                        region.Layer = ReadLayer(obj["layerDepthMetres"]);
                        state.Regions.Add(region);
                        state.RegionFields.Add(region, obj);
                    }
                }
            }
            catch (Exception e)
            {
                state.Sea = Weather;
                state.Layer = DefaultLayer;
                state.Regions.Clear(); state.RegionFields.Clear();
                state.Error = Problem(e);
                UndertowPlugin.Log.LogWarning("Undertow mission water: " + state.Error);
            }
            return state;
        }

        public static void GetSelection(Mission mission, out int sea, out int layer)
        {
            var state = states.GetValue(mission, readSettings);
            sea = state.Sea;
            layer = state.Layer;
        }

        public static bool SetSelection(Mission mission, int sea, int layer)
        {
            if (mission == null || sea < Weather || sea > 6 || !ValidLayer(layer)) return false;
            var state = states.GetValue(mission, readSettings);
            if (state.Error != null) return false;
            state.Sea = sea;
            state.Layer = layer;
            state.Edited = true;
            return true;
        }

        public static string ReadError(Mission mission) { return states.GetValue(mission, readSettings).Error; }
        internal static string SaveError(Mission mission) { return states.GetValue(mission, readSettings).SaveError; }

        public static int SeaFor(Mission mission, int fallback, bool liveWeather)
        {
            if (mission == null || mission == Mission.NullMission) return fallback;
            int sea = states.GetValue(mission, readSettings).Sea;
            return sea == Weather ? WeatherFor(mission,fallback,liveWeather) : sea;
        }

        private static int WeatherFor(Mission mission, int fallback, bool liveWeather)
        {
            var level = liveWeather ? NetworkSceneSingleton<LevelInfo>.i : null;
            if (!level && mission.environment == null) return fallback;
            float intensity = level ? level.Networkconditions : mission.environment.weatherIntensity;
            return float.IsNaN(intensity) || float.IsInfinity(intensity) ? fallback :
                Mathf.RoundToInt(6f * Mathf.Clamp01(intensity));
        }

        public static int RegionCount(Mission mission)
        {
            return mission == null ? 0 : states.GetValue(mission,readSettings).Regions.Count;
        }

        public static WaterRegion GetRegion(Mission mission, int index)
        {
            if (mission == null || index < 0) return null;
            var list = states.GetValue(mission,readSettings).Regions;
            return index >= 0 && index < list.Count ? list[index] : null;
        }

        internal static int RegionRevision(Mission mission) { return states.GetValue(mission,readSettings).RegionRevision; }

        public static int RegionAt(Mission mission, double x, double z)
        {
            return mission == null || mission == Mission.NullMission ? -1 :
                WaterRegion.Locate(states.GetValue(mission,readSettings).Regions,x,z);
        }

        public static int SeaAt(Mission mission, double x, double z, int fallback, bool liveWeather)
        {
            var region = GetRegion(mission,RegionAt(mission,x,z));
            if (region == null || region.Sea == WaterRegion.InheritSea) return SeaFor(mission,fallback,liveWeather);
            return region.Sea == Weather ? WeatherFor(mission,fallback,liveWeather) : region.Sea;
        }

        public static float LayerAt(Mission mission, double x, double z, float fallback)
        {
            var region = GetRegion(mission,RegionAt(mission,x,z));
            return region == null || region.Layer == DefaultLayer ? LayerFor(mission,fallback) : region.Layer;
        }

        public static int AddRegion(Mission mission, double x1, double z1, double x2, double z2)
        {
            if (mission == null) return -1;
            var state = states.GetValue(mission,readSettings);
            var r = new WaterRegion();
            if (state.Error != null || !r.SetBounds(x1,z1,x2,z2)) return -1;
            state.Regions.Add(r); state.Edited = true; state.RegionRevision++;
            state.RegionFields.Add(r,new JObject{{"id",Guid.NewGuid().ToString("N")}});
            return state.Regions.Count-1;
        }

        public static bool SetRegionBounds(Mission mission, int index, double x1, double z1, double x2, double z2)
        {
            var r = GetRegion(mission,index);
            if (r == null || !r.SetBounds(x1,z1,x2,z2)) return false;
            var state = states.GetValue(mission,readSettings); state.Edited = true; state.RegionRevision++;
            return true;
        }

        public static bool SetRegionSelection(Mission mission, int index, int sea, int layer)
        {
            var r = GetRegion(mission,index);
            if (r == null || sea < WaterRegion.InheritSea || sea > 6 || !ValidLayer(layer)) return false;
            r.Sea = sea; r.Layer = layer;
            var state = states.GetValue(mission,readSettings); state.Edited = true; state.RegionRevision++;
            return true;
        }

        public static bool RemoveRegion(Mission mission, int index)
        {
            var r = GetRegion(mission,index);
            if (r == null) return false;
            var state = states.GetValue(mission,readSettings);
            state.Regions.RemoveAt(index); state.RegionFields.Remove(r); state.Edited = true; state.RegionRevision++;
            return true;
        }

        private static void WriteRegions(Settings state, JObject env)
        {
            if (state.Regions.Count == 0) { env.Remove("regions"); return; }
            var existing = env["regions"] as JArray;
            var byId = new Dictionary<string,JObject>(StringComparer.Ordinal);
            if (existing != null) foreach (var obj in existing.Children<JObject>())
                if (obj["id"] != null && obj["id"].Type == JTokenType.String) byId[(string)obj["id"]] = obj;
            var rows = new JArray();
            foreach (var r in state.Regions)
            {
                var obj = (JObject)state.RegionFields[r].DeepClone();
                JObject dest;
                if (obj["id"] != null && obj["id"].Type == JTokenType.String && byId.TryGetValue((string)obj["id"],out dest))
                    obj.Merge(dest,new JsonMergeSettings { MergeArrayHandling=MergeArrayHandling.Replace });
                obj["west"]=r.West; obj["south"]=r.South; obj["east"]=r.East; obj["north"]=r.North;
                if (r.Sea == WaterRegion.InheritSea) obj.Remove("seaState");
                else obj["seaState"] = r.Sea == Weather ? (JToken)"weather" : (JToken)r.Sea;
                if (r.Layer == DefaultLayer) obj.Remove("layerDepthMetres"); else obj["layerDepthMetres"]=r.Layer;
                rows.Add(obj);
            }
            env["regions"] = rows;
        }

        public static float LayerFor(Mission mission, float fallback)
        {
            if (mission == null || mission == Mission.NullMission) return fallback;
            int layer = states.GetValue(mission, readSettings).Layer;
            return layer == DefaultLayer ? fallback : layer;
        }

        private static void Saved(Mission __0, MissionKey __1)
        {
            Settings state = null;
            try
            {
                LastSaveError = null;
                if (__0 == null) return;
                string path = SidecarPath(__1);
                if (path == null) return;
                state = states.GetValue(__0, readSettings);
                state.SaveError = null;
                if (state.Error != null) throw new InvalidDataException(state.Error);
                if (!state.Edited && state.Source == null && !File.Exists(path)) return;
                var existing = File.Exists(path) ? ReadDocument(path) : null;
                var doc = state.Source == null ? new JObject() : (JObject)state.Source.DeepClone();
                if (existing != null) doc.Merge(existing,new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Replace });
                var env = doc["environment"] as JObject ?? new JObject();
                doc["schemaVersion"] = 1;
                env["seaState"] = state.Sea == Weather ? (JToken)"weather" : (JToken)state.Sea;
                if (state.Layer == DefaultLayer) env.Remove("layerDepthMetres"); else env["layerDepthMetres"] = state.Layer;
                WriteRegions(state,env);
                doc["environment"] = env;
                if (!JToken.DeepEquals(doc, existing))
                {
                    string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.WriteAllText(temp, doc.ToString(Formatting.Indented) + Environment.NewLine, new UTF8Encoding(false));
                        if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
                    }
                    finally { if (File.Exists(temp)) File.Delete(temp); }
                }
                if (__1.Group == MissionGroup.User)
                {
                    state.Source = doc;
                    state.Edited = false;
                }
            }
            catch (Exception e)
            {
                LastSaveError = Problem(e);
                if (state != null) state.SaveError = LastSaveError;
                UndertowPlugin.Log.LogWarning("Undertow mission water save: " + LastSaveError);
            }
        }
    }
}
