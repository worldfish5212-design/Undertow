using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Mirage;
using Undertow.Platform;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>
    /// Registers Undertow's units with the game. A unit comes one of two ways:
    ///
    /// From the content pack (Undertow_x.y.z.nobp, built in the Blueprinter project by
    /// unity/com.undertow.tools/Editor/SubmarinePrefabBuilder.cs and loaded by the Blueprinter plugin): the unit's own
    /// prefab and ShipDefinition are already in Encyclopedia.ships when the game is about to build its lookup tables.
    /// The factory takes such a unit over: it gives it the class's figures and its platform component.
    ///
    /// Without the pack (Blueprinter not installed, or the pack missing): the unit is built at load time from a stock
    /// ship. The stock prefab is cloned (kept inactive under a hidden root), its hull numbers are replaced by the
    /// class's, the class's model is hung on it from a mesh pack, and a new ShipDefinition pointing at the clone is
    /// appended to Encyclopedia.ships. That boat keeps the stock ship's collision hull.
    ///
    /// Either way the stock code does the rest: Encyclopedia.AfterLoad adds the key to the name lookup and the network
    /// index, NetworkManagerNuclearOption registers the prefab with Mirage, and the mission editor lists every
    /// ShipDefinition. The list position of a definition is its network index, so every peer needs the same set of
    /// content mods (Blueprinter enforces that for its packs with a version signature).
    /// </summary>
    public static class UnitFactory
    {
        private static readonly FieldInfo DisplacementField = AccessTools.Field(typeof(ShipPart), "displacement");
        private static readonly FieldInfo DragField = AccessTools.Field(typeof(ShipPart), "directionalDrag");
        private static readonly FieldInfo SinkThresholdField = AccessTools.Field(typeof(ShipPart), "sinkThreshold");
        private static readonly FieldInfo HasSpawnedField = AccessTools.Field(typeof(NetworkIdentity), "_hasSpawned");
        private static readonly FieldInfo ThrustField = AccessTools.Field(typeof(ShipPropulsion), "thrust");
        private static readonly FieldInfo SteeringThrustField = AccessTools.Field(typeof(ShipPropulsion), "steeringThrust");

        private static GameObject templateRoot;
        private static readonly Dictionary<string, ShipDefinition> built = new Dictionary<string, ShipDefinition>();
        /// <summary>Units of the content pack that have been given their class's figures (once per session).</summary>
        private static readonly Dictionary<string, ShipDefinition> adopted = new Dictionary<string, ShipDefinition>();

        /// <summary>How a class came into the game this session: "pack", "clone" or "none" (for logs and tests).</summary>
        public static string SourceOf(string key)
        {
            if (key != null && adopted.ContainsKey(key)) return "pack";
            if (key != null && built.ContainsKey(key)) return "clone";
            return "none";
        }

        public static bool CandidateFound {get;private set;}
        public static bool ContentPackLoaded { get { return adopted.Count==SubmarineSpecs.All.Count-(SubmarineSpecs.Find(Boss.K99BManifest.Key)!=null?1:0); } }
        internal static bool ContentReady { get { return ContentPackLoaded && AircraftUnits.AllRegistered; } }
        internal static string MissingKeys
        {
            get
            {
                var keys=new List<string>();
                foreach (var spec in SubmarineSpecs.All) if (spec.Key!=Boss.K99BManifest.Key && !adopted.ContainsKey(spec.Key)) keys.Add(spec.Key);
                AircraftUnits.AppendMissing(keys);
                return string.Join(", ",keys.ToArray());
            }
        }
        internal static string MissingZh {get{return "内容包尚未注册："+MissingKeys;}}
        internal static string MissingEn {get{return "Missing pack definitions: "+MissingKeys;}}
        private static string lastStatus;
        internal static void ReportContent()
        {
            string status="Candidate="+CandidateFound+", four pack boats="+ContentPackLoaded+
                ", active aircraft="+AircraftUnits.AllRegistered+", missing=["+MissingKeys+"]";
            if (lastStatus==status) return;
            lastStatus=status;
            UndertowPlugin.Log.LogInfo("Undertow: "+status);
        }

        internal static void Disarm(GameObject root)
        {
            foreach (Behaviour part in root.GetComponentsInChildren<Behaviour>(true))
                if (part && (part is Turret || part is Gun || part is MissileLauncher || part is Laser ||
                    part is FireControl || part is BuildingLights)) part.enabled = false;
            SubmarinePropWake.SilenceDonor(root);
            var ship = root.GetComponent<Ship>();
            if (ship)
            {
                DisarmStations(ship,root.GetComponentsInChildren<TargetDetector>(true));
                RemoveTurretHooks(ship,root.GetComponentsInChildren<UnitPart>(true));
            }
        }

        private static readonly FieldInfo detectEvent=AccessTools.Field(typeof(TargetDetector),"onDetectTarget");
        private static readonly FieldInfo scanEvent=AccessTools.Field(typeof(TargetDetector),"onScan");

        private static readonly FieldInfo[] detectorDisabledHook={AccessTools.Field(typeof(TargetDetector),"onDisabled")};
        private static readonly FieldInfo[] unitHooks = {AccessTools.Field(typeof(Unit),"onInitialize"),AccessTools.Field(typeof(Unit),"onDisableUnit")};
        private static readonly FieldInfo[] partHooks = {AccessTools.Field(typeof(UnitPart),"onApplyDamage"),AccessTools.Field(typeof(UnitPart),"OnDetach")};

        internal static void RemoveTurretHooks(Unit unit,UnitPart[] parts)
        {
            RemoveTurretHooks(unit,unitHooks);
            foreach (var part in parts) RemoveTurretHooks(part,partHooks);
        }

        private static void RemoveTurretHooks(object owner,FieldInfo[] fields)
        {
            foreach (var field in fields)
            {
                var handlers=(Delegate)field.GetValue(owner);
                if (handlers==null) continue;
                foreach (var handler in handlers.GetInvocationList())
                    if (handler.Target is Turret) handlers=Delegate.Remove(handlers,handler);
                field.SetValue(owner,handlers);
            }
        }

        internal static void DisarmStations(Ship ship,TargetDetector[] detectors)
        {
            if (ship.weaponStations!=null) ship.weaponStations.Clear();
            foreach (var detector in detectors)
            {
                detector.activated=false;
                RemoveTurretHooks(detector,detectorDisabledHook);
                var detect=(Action<Unit>)detectEvent.GetValue(detector);
                if (detect!=null)
                    foreach (Action<Unit> callback in detect.GetInvocationList())
                        if (callback.Target is Turret || callback.Target is FireControl) detector.onDetectTarget-=callback;
                var scan=(Action)scanEvent.GetValue(detector);
                if (scan!=null)
                    foreach (Action callback in scan.GetInvocationList())
                        if (callback.Target is Turret || callback.Target is FireControl) detector.onScan-=callback;
            }
        }

        internal static void Install(Harmony harmony)
        {
            MethodInfo afterLoad = AccessTools.Method(typeof(Encyclopedia), "AfterLoad", Type.EmptyTypes);
            if (afterLoad == null) throw new MissingMethodException("Encyclopedia.AfterLoad()");
            HarmonyMethod prefix = new HarmonyMethod(typeof(UnitFactory), "AfterLoad_Prefix");
            prefix.priority = Priority.Last;
            harmony.Patch(afterLoad, prefix);
            try
            {
                AircraftUnits.Install(harmony);
                Boss.K99BDamageSystem.Install(harmony);
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogError("Undertow: the aircraft paint hook could not be installed: " + ex);
            }
            try
            {
                AircraftMotion.Install(harmony);
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogError("Undertow: the moving pieces of our aircraft could not be hooked up: " + ex);
            }

        }

        // ---- the content pack
        private const string BlueprinterId = "com.nikkorap.blueprinter";
        /// <summary>How long a pack's units are waited for before the log says that something is wrong, s.</summary>
        private const float PackWaitSeconds = 180f;
        private static Encyclopedia encyclopedia;
        private static bool packChecked, packExpected, packOverdue;
        private static float nextReport;
        private static float waitingSince = -1f, nextLook;

        /// <summary>
        /// True when Undertow's content pack is on its way: the Blueprinter plugin runs and a pack file lies with this
        /// plugin. Blueprinter adds a pack's units some time AFTER the game's first pass over the encyclopedia (seen in
        /// its log, 2026-12-01), and it refuses a unit whose key is taken ("Duplicate ShipDefinition JSON key"). So
        /// while a pack is expected the stand-in built from a stock hull must not be registered.
        /// </summary>
        internal static string FindPack(string root,bool recursive)
        {
            if (string.IsNullOrEmpty(root) || !System.IO.Directory.Exists(root)) return null;
            var pending=new List<string> {root};
            while (pending.Count!=0)
            {
                int last=pending.Count-1;
                string directory=pending[last];
                pending.RemoveAt(last);
                try
                {
                    foreach (var file in System.IO.Directory.EnumerateFiles(directory,"Undertow_*.nobp")) return file;
                    if (recursive)
                        foreach (var child in System.IO.Directory.EnumerateDirectories(directory))
                            if ((System.IO.File.GetAttributes(child)&System.IO.FileAttributes.ReparsePoint)==0) pending.Add(child);
                }
                catch (UnauthorizedAccessException) { }
                catch (System.IO.IOException) { }
            }
            return null;
        }

        private static bool PackExpected()
        {
            if (packChecked) return packExpected;
            packChecked = true;
            try
            {
                bool blueprinter = BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(BlueprinterId);
                string dir = System.IO.Path.GetDirectoryName(typeof(UnitFactory).Assembly.Location);
                string pack = FindPack(dir,false) ?? FindPack(BepInEx.Paths.PluginPath,true);
                CandidateFound = pack!=null;
                packExpected = blueprinter && CandidateFound;
                UndertowPlugin.Log.LogInfo("Undertow: content pack " + (pack ?? "not found beside Undertow or under BepInEx/plugins") + ", Blueprinter " +
                                           (blueprinter ? "installed" : "not installed") + ": the units come " +
                                           (packExpected ? "from the pack (their own hulls)." : "from stock hulls, built now (install Blueprinter and the pack for their own hulls)."));
            }
            catch (Exception ex)
            {
                packExpected = false;
                UndertowPlugin.Log.LogWarning("Undertow: could not look for the content pack (" + ex.Message + "); the units are built from stock hulls.");
            }
            return packExpected;
        }

        /// <summary>Runs before the game (re)builds its lookup tables from the encyclopedia lists.</summary>
        private static void AfterLoad_Prefix(Encyclopedia __instance)
        {
            try
            {
                if (__instance == null || __instance.ships == null) return;
                PackExpected();
                encyclopedia = __instance;
                Boss.K99BRegistration.Register(__instance);
                Register(__instance, true);
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogError("Undertow: unit registration failed: " + ex);
            }
        }

        /// <summary>
        /// Called every frame by the plugin: while a pack's units are awaited, looks twice a second whether Blueprinter
        /// has put them into the encyclopedia and takes them over. (Blueprinter does its own bookkeeping for what it
        /// adds; nothing has to be registered a second time.)
        /// </summary>
        internal static void Tick()
        {
            AircraftUnits.Tick();
            if (encyclopedia && Time.realtimeSinceStartup>=nextReport) {nextReport=Time.realtimeSinceStartup+2; ReportContent();}
            if (waitingSince < 0f || encyclopedia == null || Time.realtimeSinceStartup < nextLook) return;
            nextLook = Time.realtimeSinceStartup + 0.5f;
            try
            {
                if (Register(encyclopedia, false))
                {
                    waitingSince = -1f;
                    return;
                }
                if (!packOverdue && Time.realtimeSinceStartup - waitingSince > PackWaitSeconds)
                {
                    packOverdue = true;
                    UndertowPlugin.Log.LogError("Undertow: the content pack's units have not appeared after " + PackWaitSeconds.ToString("0") + " s. Missing definitions: " + MissingKeys + ". " +
                                                "Look for Blueprinter's own messages about Undertow_*.nobp in this log (a pack built for another game version is skipped); " +
                                                "removing the pack file makes Undertow build its boats from stock hulls again.");
                }
            }
            catch (Exception ex)
            {
                waitingSince = -1f;
                UndertowPlugin.Log.LogError("Undertow: taking over the content pack's units failed: " + ex);
            }
        }

        /// <param name="mayBuild">from the game's own pass over the lists: units that are missing may be added</param>
        /// <returns>true when every class has its unit</returns>
        private static bool Register(Encyclopedia e, bool mayBuild)
        {
            bool complete = true;
            IList<SubmarineSpec> specs = SubmarineSpecs.All;
            for (int i = 0; i < specs.Count; i++)
            {
                SubmarineSpec spec = specs[i];
                ShipDefinition present = Find(e.ships, spec.Key);
                if (present != null)
                {
                    // ours from an earlier pass over the lists, or the unit of the content pack
                    ShipDefinition mine;
                    if (built.TryGetValue(spec.Key, out mine) && mine == present) continue;
                    if (adopted.TryGetValue(spec.Key, out mine) && mine == present) continue;
                    if (!present.unitPrefab) { complete = false; continue; }
                    Adopt(spec, present);
                    adopted[spec.Key] = present;
                    continue;
                }
                if (spec.Key!=Boss.K99BManifest.Key && PackExpected())
                {
                    complete = false;
                    if (waitingSince < 0f) waitingSince = Time.realtimeSinceStartup;
                    continue;
                }
                if (!mayBuild)
                {
                    complete = false;
                    continue;
                }
                ShipDefinition def;
                if (!built.TryGetValue(spec.Key, out def) || def == null)
                {
                    ShipDefinition donor = Find(e.ships, spec.DonorKey);
                    if (donor == null || donor.unitPrefab == null)
                    {
                        UndertowPlugin.Log.LogWarning("Undertow: " + spec.Key + " not registered, donor ship '" + spec.DonorKey + "' not found.");
                        complete = false;
                        continue;
                    }
                    def = Build(spec, donor);
                    if(spec.Key==Boss.K99BManifest.Key) Boss.K99BRegistration.Prepare(def.unitPrefab);
                    built[spec.Key] = def;
                }
                e.ships.Add(def);
                UndertowPlugin.Log.LogInfo("Undertow: registered " + spec.Key + " (" + spec.DisplayName + "), built from the stock " + spec.DonorKey + ".");
            }
            return complete;
        }

        private static ShipDefinition Find(List<ShipDefinition> list, string key)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && list[i].jsonKey == key) return list[i];
            return null;
        }

        /// <summary>The class's figures on a definition (the plugin's class table is where a boat's numbers are set).</summary>
        private static void ApplyDefinition(ShipDefinition def, SubmarineSpec spec)
        {
            def.unitName = spec.DisplayName;
            def.code = spec.Code;
            def.description = EncyclopediaCatalog.PlatformDescription(spec.Key, spec.Description);
            def.mass = spec.MassKg;
            def.length = spec.LengthM;
            def.width = spec.BeamM;
            def.height = spec.HeightM;
            def.value = spec.PriceMillions;
            if (def.shipInfo != null)
            {
                // a copy: a donor's ShipInfo object must keep its own numbers
                ShipInfo info = new ShipInfo();
                info.mass = spec.MassKg;
                info.topSpeed = spec.MaxSubmergedKnots * SubmarineSpecs.KnotsToMps;
                def.shipInfo = info;
            }
        }

        /// <summary>
        /// Takes over a unit that came with the content pack: its own prefab (hull parts, colliders, model) stays as
        /// it was built, the class's figures and the platform component are added.
        /// </summary>
        private static void Adopt(SubmarineSpec spec, ShipDefinition def)
        {
            GameObject prefab = def.unitPrefab;
            if(prefab) foreach(var supply in prefab.GetComponentsInChildren<Rearmer>(true))
                if(!supply.attachedUnit) supply.attachedUnit=prefab.GetComponent<Ship>();
            if (prefab == null)
            {
                UndertowPlugin.Log.LogWarning("Undertow: " + spec.Key + " came with a content pack but has no prefab; left alone.");
                return;
            }
            ApplyDefinition(def, spec);
            Unit unit = prefab.GetComponent<Unit>();
            if (unit != null) unit.definition = def;
            Disarm(prefab);
            ApplyHull(prefab, spec);
            int masts = UseOwnModel(prefab);
            if (!RuntimeMeshRefit.ApplyBoat(prefab, spec))
                BoatPropulsorRefit.Apply(prefab.transform.Find("UT_Model"), spec.Key);
            if (prefab.GetComponent<SubmarinePlatform>() == null)
            {
                SubmarinePlatform platform = prefab.AddComponent<SubmarinePlatform>();
                platform.SpecKey = spec.Key;
            }
            UndertowPlugin.Log.LogInfo("Undertow: took over " + spec.Key + " (" + spec.DisplayName + ") from the content pack: " + prefab.GetComponentsInChildren<ShipPart>(true).Length +
                                       " hull parts of its own, " + (masts >= 0 ? "own model with " + masts + " masts" : "NO model found under it") + ".");
        }

        /// <summary>
        /// The model a pack prefab carries (a child "UT_Model" with the parts by name; next to every mast a marker
        /// "[mast]_raised" at its raised position): tells the platform which parts move. Returns the number of masts
        /// found, -1 without a model.
        /// </summary>
        private static int UseOwnModel(GameObject prefab)
        {
            Transform model = prefab.transform.Find("UT_Model");
            if (model == null) return -1;
            ModelParts mp = model.GetComponent<ModelParts>();
            if (mp == null) mp = model.gameObject.AddComponent<ModelParts>();
            mp.Masts = new Transform[MastObjects.Length];
            mp.HousedY = new float[MastObjects.Length];
            mp.Travel = new float[MastObjects.Length];
            int found = 0;
            for (int k = 0; k < MastObjects.Length; k++)
            {
                Transform mast = model.Find(MastObjects[k]);
                Transform raised = model.Find(MastObjects[k] + "_raised");
                if (mast == null || raised == null) continue;
                mp.Masts[k] = mast;
                mp.HousedY[k] = mast.localPosition.y;
                mp.Travel[k] = raised.localPosition.y - mast.localPosition.y;
                found++;
            }
            mp.Propeller = model.Find("Propeller");
            mp.MorePropellers = ModelPack.FurtherPropellers(model);
            return found;
        }

        /// <summary>Make an independent registered-unit template from the player's installed stock ship.</summary>
        internal static ShipDefinition CloneStockShip(string key, ShipDefinition donor)
        {
            return CloneDefinition(key, donor);
        }

        // Used by independent unit types which need the same native save and network identity as the ship clones.
        internal static T CloneDefinition<T>(string key, T donor) where T : UnitDefinition
        {
            if (templateRoot == null)
            {
                templateRoot = new GameObject("Undertow.Templates");
                templateRoot.SetActive(false);                    // nothing below it ever wakes up
                UnityEngine.Object.DontDestroyOnLoad(templateRoot);
                templateRoot.hideFlags = HideFlags.HideAndDontSave;
            }
            GameObject prefab = UnityEngine.Object.Instantiate(donor.unitPrefab, templateRoot.transform);
            T def=null;
            try
            {
                prefab.name = key;

                def = UnityEngine.Object.Instantiate(donor);
                def.name = key;
                def.jsonKey = key;
                def.unitPrefab = prefab;

                Unit unit = prefab.GetComponent<Unit>();
                if (unit != null) unit.definition = def;

                // every peer must come to the same prefab hash for the same unit
                NetworkIdentity[] ids = prefab.GetComponentsInChildren<NetworkIdentity>(true);
                for (int i = 0; i < ids.Length; i++)
                {
                    ids[i].PrefabHash = StableHash(UndertowPlugin.Id + ":" + key + ":" + PathOf(ids[i].transform, prefab.transform));
                    ids[i].ClearSceneId();
                    if (HasSpawnedField != null) HasSpawnedField.SetValue(ids[i], false);
                }

                return def;
            }
            catch
            {
                UnityEngine.Object.Destroy(prefab);
                if (def) UnityEngine.Object.Destroy(def);
                throw;
            }
        }

        private static ShipDefinition Build(SubmarineSpec spec, ShipDefinition donor)
        {
            ShipDefinition def = CloneStockShip(spec.Key, donor);
            GameObject prefab = def.unitPrefab;
            try
            {
                ApplyDefinition(def, spec);
                Disarm(prefab);
                ApplyHull(prefab, spec);
                var platform=prefab.AddComponent<SubmarinePlatform>();
                platform.SpecKey=spec.Key;
            }
            catch
            {
                UnityEngine.Object.Destroy(prefab);
                UnityEngine.Object.Destroy(def);
                throw;
            }
            try { AttachModel(prefab,spec); }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogWarning("Undertow: "+spec.Key+" keeps the donor hull after model load failed: "+ex.Message);
            }
            return def;
        }

        internal static readonly string[] MastObjects = new string[] { "Mast_Periscope", "Mast_ESM", "Mast_Comms", "Mast_Snorkel", "Mast_Radar" };
        private static bool shaderLogged;

        /// <summary>
        /// Gives the unit the class's own visible model (a mesh pack next to the plugin) in place of the donor's. Only the
        /// look changes: colliders, hull parts and with them the physics stay the donor's until the class has its own
        /// prefab. The model stands with its keel on the keel of the collision hull, amidships on its middle.
        /// </summary>
        private static void AttachModel(GameObject prefab, SubmarineSpec spec)
        {
            if (string.IsNullOrEmpty(spec.ModelFile)) return;
            string dir = System.IO.Path.GetDirectoryName(typeof(UnitFactory).Assembly.Location);
            string path = System.IO.Path.Combine(System.IO.Path.Combine(dir, "models"), spec.ModelFile);
            if (!System.IO.File.Exists(path))
            {
                UndertowPlugin.Log.LogWarning("Undertow: " + spec.Key + " keeps the look of its donor hull: " + path + " is missing.");
                return;
            }
            ModelPack pack = ModelPack.Load(path);

            // The donor's hull material lends its shader and settings: the material of the largest mesh that belongs to a
            // hull part. (The largest mesh of all is the ship's light strip, whose shader only draws lamps.)
            Material template = null;
            int layer = prefab.layer;
            float largest = 0f;
            ShipPart[] hullParts = prefab.GetComponentsInChildren<ShipPart>(true);
            for (int i = 0; i < hullParts.Length; i++)
            {
                MeshRenderer mr = hullParts[i].GetComponent<MeshRenderer>();
                MeshFilter mf = hullParts[i].GetComponent<MeshFilter>();
                if (mr == null || mf == null || mf.sharedMesh == null || mr.sharedMaterial == null) continue;
                float size = mf.sharedMesh.bounds.size.magnitude * mr.transform.lossyScale.magnitude;
                if (size > largest)
                {
                    largest = size;
                    template = mr.sharedMaterial;
                    layer = mr.gameObject.layer;
                }
            }

            if (template != null && !shaderLogged)
            {
                // once per session: what the hull shader can be told (its property names are not documented anywhere)
                shaderLogged = true;
                Shader sh = template.shader;
                System.Text.StringBuilder props = new System.Text.StringBuilder();
                for (int i = 0; i < sh.GetPropertyCount(); i++)
                {
                    UnityEngine.Rendering.ShaderPropertyType t = sh.GetPropertyType(i);
                    string n = sh.GetPropertyName(i);
                    props.Append(n).Append(':').Append(t);
                    if (t == UnityEngine.Rendering.ShaderPropertyType.Color) props.Append('=').Append(template.GetColor(n).ToString("F2"));
                    else if (t == UnityEngine.Rendering.ShaderPropertyType.Float || t == UnityEngine.Rendering.ShaderPropertyType.Range) props.Append('=').Append(template.GetFloat(n).ToString("0.###"));
                    else if (t == UnityEngine.Rendering.ShaderPropertyType.Texture) props.Append('=').Append(template.GetTexture(n) != null ? template.GetTexture(n).name : "null");
                    props.Append("; ");
                }
                UndertowPlugin.Log.LogInfo("Undertow: hull shader " + sh.name + " properties: " + props + " keywords: " + string.Join(",", template.shaderKeywords));
                // what the donor's own maps hold on average tells how the shader reads them (which channel is gloss)
                for (int i = 0; i < sh.GetPropertyCount(); i++)
                {
                    if (sh.GetPropertyType(i) != UnityEngine.Rendering.ShaderPropertyType.Texture) continue;
                    Texture tex = template.GetTexture(sh.GetPropertyName(i));
                    if (tex == null) continue;
                    try
                    {
                        RenderTexture rt = RenderTexture.GetTemporary(32, 32, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                        Graphics.Blit(tex, rt);
                        RenderTexture prev = RenderTexture.active;
                        RenderTexture.active = rt;
                        Texture2D copy = new Texture2D(32, 32, TextureFormat.RGBA32, false, true);
                        copy.ReadPixels(new Rect(0, 0, 32, 32), 0, 0);
                        copy.Apply();
                        RenderTexture.active = prev;
                        RenderTexture.ReleaseTemporary(rt);
                        Color32[] px = copy.GetPixels32();
                        float r = 0f, g = 0f, b = 0f, a = 0f;
                        for (int k = 0; k < px.Length; k++) { r += px[k].r; g += px[k].g; b += px[k].b; a += px[k].a; }
                        float n = px.Length * 255f;
                        UnityEngine.Object.Destroy(copy);
                        UndertowPlugin.Log.LogInfo("Undertow: donor map " + sh.GetPropertyName(i) + " '" + tex.name + "' " + tex.width + "x" + tex.height + " " + tex.graphicsFormat +
                                                   " average rgba " + (r / n).ToString("0.00") + " " + (g / n).ToString("0.00") + " " + (b / n).ToString("0.00") + " " + (a / n).ToString("0.00"));
                    }
                    catch (Exception ex)
                    {
                        UndertowPlugin.Log.LogInfo("Undertow: donor map " + sh.GetPropertyName(i) + " could not be read: " + ex.Message);
                    }
                }
            }
            Bounds box;
            bool haveBox = HullModel.TryLocalBounds(prefab.transform, true, out box);
            // ModelLift: the donor hull floats deeper than this boat will with hull parts of its own (design: the casing
            // about 2 m clear of the water); until then the model is drawn that much higher than the collision keel
            var offset = haveBox ? new Vector3(0f, box.min.y + spec.ModelLift, box.center.z) : Vector3.zero;
            GameObject model = pack.Build(prefab.transform,template,layer,MastObjects,offset,spec.Key);
            UndertowPlugin.Log.LogInfo("Undertow: " + spec.Key + " model " + spec.ModelFile + ": " + pack.PartCount + " parts, " + pack.Triangles + " triangles, material from '" +
                                       (template != null ? template.name + "' (" + template.shader.name + ")" : "none'") + ", placed at " + model.transform.localPosition.ToString("F2"));
        }

        /// <summary>
        /// Replaces the donor's hull numbers by the class's: mass, a displacement that leaves the wanted reserve buoyancy,
        /// and a low vertical drag (the stock hulls have 1..10 per metre, which caps diving at about 1 m/s).
        /// The instance's buoyancy job copies drag and height when it is created, so this has to be on the template.
        /// </summary>
        private static void ApplyHull(GameObject prefab, SubmarineSpec spec)
        {
            ShipPart[] parts = prefab.GetComponentsInChildren<ShipPart>(true);
            float massSum = 0f, volumeSum = 0f;
            for (int i = 0; i < parts.Length; i++)
            {
                massSum += parts[i].mass;
                volumeSum += (float)DisplacementField.GetValue(parts[i]);
            }
            if (massSum <= 0f || volumeSum <= 0f)
            {
                UndertowPlugin.Log.LogWarning("Undertow: " + spec.Key + " hull not adjusted (no part masses or displacement on the donor).");
                return;
            }
            float massScale = spec.MassKg / massSum;
            float volumeScale = spec.MassKg * (1f + spec.ReserveBuoyancy) / 1000f / volumeSum;
            for (int i = 0; i < parts.Length; i++)
            {
                ShipPart p = parts[i];
                p.mass *= massScale;
                DisplacementField.SetValue(p, (float)DisplacementField.GetValue(p) * volumeScale);
                Vector3 drag = (Vector3)DragField.GetValue(p);
                drag.y = spec.VerticalDrag;
                DragField.SetValue(p, drag);
                // a part only floods "by submersion" when its displacement has dropped below half; never by depth alone
                SinkThresholdField.SetValue(p, 2f);
            }

            // propulsion: keep the donor's acceleration feel and reach the class's submerged top speed
            // (top speed^2 = thrust / sum(part mass * forward drag); the donor's submerged top speed was measured in game)
            ShipPropulsion[] props = prefab.GetComponentsInChildren<ShipPropulsion>(true);
            float speedRatio = spec.MaxSubmergedKnots * SubmarineSpecs.KnotsToMps / Mathf.Max(1f, spec.DonorSubmergedMps);
            for (int i = 0; i < props.Length; i++)
            {
                ThrustField.SetValue(props[i], (float)ThrustField.GetValue(props[i]) * massScale * speedRatio * speedRatio);
                SteeringThrustField.SetValue(props[i], (float)SteeringThrustField.GetValue(props[i]) * massScale);
            }
        }

        private static string PathOf(Transform t, Transform root)
        {
            string path = "";
            while (t != null && t != root)
            {
                path = "/" + t.name + "#" + t.GetSiblingIndex() + path;
                t = t.parent;
            }
            return path;
        }

        /// <summary>FNV-1a, 32 bit: the same on every machine and every run (string.GetHashCode is not guaranteed to be).</summary>
        private static int StableHash(string s)
        {
            unchecked
            {
                uint h = 2166136261;
                for (int i = 0; i < s.Length; i++)
                {
                    h ^= s[i];
                    h *= 16777619;
                }
                return (int)h;
            }
        }
    }
}
