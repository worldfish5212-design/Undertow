// Undertow - the aircraft of the content pack, taken over at load time.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>
    /// The pack's aircraft are built on stock aircraft (unity/com.undertow.tools/Editor/AircraftPrefabBuilder.cs): a
    /// variant is the stock airframe with our pieces hung on it, an aircraft of our own flies on a stock frame. Two
    /// things cannot be put into the pack and are done here instead:
    ///
    /// Parameters. A definition in the pack points at its donor's AircraftParameters, because a copy cannot be packed
    /// (its liveries are addressable assets of the game that a pack has no way to name). Once Blueprinter has added the
    /// definitions, each gets a copy of its own with the class's name and the rank it needs.
    ///
    /// Paint. Skua and Angler use their own exterior atlases. Legacy body materials
    /// take the selected livery's main colour when the matching maps are unavailable.
    /// </summary>
    public static class AircraftUnits
    {
        private class Figures
        {
            public string Name;
            public int Rank;
            public Figures(string name, int rank) { Name = name; Rank = rank; }
        }

        /// <summary>The classes by unit key (the design document's figures; the art pipeline's design.json has the same).</summary>
        private static readonly Dictionary<string, Figures> Known = new Dictionary<string, Figures>
        {
            { "UT_Angler", new Figures("SH-52 Angler", 2) },
            { "UT_Skua", new Figures("Skua MR-7", 4) }
        };

        public static bool IsRetiredAircraft(string key)
        {
            return key == "UT_SH90" || key == "UT_Gorgon";
        }

        public static bool IsSharedAswAircraft(string key)
        {
            return key == "UT_Angler" || key == "UT_Skua";
        }

        public static bool ShouldIncludeAircraftInRoster(string key)
        {
            return !string.IsNullOrWhiteSpace(key) && !IsRetiredAircraft(key);
        }

        internal static string AircraftName(string key)
        {
            Figures f;
            return Known.TryGetValue(key, out f) ? f.Name : IsRetiredAircraft(key) ? "" : key;
        }

        // An explicit donor slot survives even on saved bases without runway metadata.
        internal static void ResolveHangarAdditions(bool shared, bool runway, bool rotary, bool fixedWing,
            bool replacement, bool hasAngler, bool hasSkua, bool carrier, out bool addAngler, out bool addSkua)
        {
            addAngler = shared && rotary && !hasAngler;
            addSkua = !carrier && shared && !hasSkua && (replacement || (runway && fixedWing));
        }

        internal static bool ReplacesWithSkua(string key)
        {
            return key == "UT_Gorgon" || key == "EW1" || key == "EW-25";
        }

        private static bool SharedFaction(FactionHQ hq)
        {
            if (!hq || !hq.faction) return false;
            string tag = hq.faction.factionTag;
            return tag == "BDF" || tag == "PALA";
        }

        private static void UpdateRestrictions(FactionHQ __instance)
        {
            var list = __instance.restrictedAircraft;
            if (list == null) __instance.restrictedAircraft = list = new List<string>();
            if (!list.Contains("UT_SH90")) list.Add("UT_SH90");
            if (!list.Contains("UT_Gorgon")) list.Add("UT_Gorgon");
            if (SharedFaction(__instance)) list.RemoveAll(IsSharedAswAircraft);
        }

        private static bool VisibleDefinition(AircraftDefinition def)
        {
            return def && ShouldIncludeAircraftInRoster(def.jsonKey);
        }

        // These UI builders enumerate the entire encyclopedia. Feed just those
        // reads a filtered copy. Mirage and saved missions keep the original list.
        private static List<AircraftDefinition> PickerList(List<AircraftDefinition> source)
        {
            return source.FindAll(VisibleDefinition);
        }

        private static IEnumerable<CodeInstruction> PickerInstructions(IEnumerable<CodeInstruction> instructions)
        {
            FieldInfo aircraft = AccessTools.Field(typeof(Encyclopedia), "aircraft");
            foreach (CodeInstruction instruction in instructions)
            {
                yield return instruction;
                if (instruction.opcode == OpCodes.Ldfld && aircraft.Equals(instruction.operand))
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(AircraftUnits), "PickerList"));
            }
        }

        private static AircraftDefinition angler, skua;

        // A saved hangar might contain ONLY a retired type. Retain that capability
        // across early queries before the base gets its HQ or Blueprinter finishes.
        private sealed class LegacySlots
        {
            internal bool Rotary, FixedWing;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Hangar, LegacySlots> legacy =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Hangar, LegacySlots>();

        // Airbase.GetAvailableAircraft rebuilds the menu list from enabled hangars.
        // Also cover CanSpawnAircraft, which checks the backing array directly.
        private static void UpdateHangar(Hangar __instance, ref AircraftDefinition[] ___availableAircraft)
        {
            AircraftDefinition[] old = ___availableAircraft;
            if (old == null) return;
            LegacySlots previous;
            legacy.TryGetValue(__instance, out previous);
            if (old.Length == 0 && previous == null) return;
            Airbase site = __instance.parentAirbase;
            bool carrier = site && (site.AttachedAirbase || site.GetComponentInParent<Ship>() != null);
            bool shared = site && SharedFaction(site.CurrentHQ);
            bool runway = shared && site.runways != null && site.runways.Length > 0;
            bool rotary = previous != null && previous.Rotary, fixedWing = false;
            bool replacement = previous != null && previous.FixedWing;
            bool retired = false, hasAngler = false, hasSkua = false;
            foreach (AircraftDefinition d in old)
            {
                if (!d) continue;
                string key = d.jsonKey;
                if (ReplacesWithSkua(key)) replacement = true;
                if (IsRetiredAircraft(key))
                {
                    if (previous == null) legacy.Add(__instance, previous = new LegacySlots());
                    if (key == "UT_SH90") previous.Rotary = rotary = true;
                    else previous.FixedWing = true;
                    retired = true;
                    continue;
                }
                if (key == "UT_Angler") hasAngler = true;
                if (key == "UT_Skua") hasSkua = true;
                if (key == "UtilityHelo1" || key == "UT_Angler" || key == "UH-90" || key == "SAH-46" ||
                    (d.aircraftParameters && d.aircraftParameters.verticalLanding)) rotary = true;
                if (d.aircraftParameters && !d.aircraftParameters.verticalLanding) fixedWing = true;
            }
            bool addAngler, addSkua;
            ResolveHangarAdditions(shared, runway, rotary, fixedWing, replacement, hasAngler, hasSkua, carrier, out addAngler, out addSkua);
            addAngler = addAngler && angler;
            addSkua = addSkua && skua;
            if (!retired && !(carrier && hasSkua) && !addAngler && !addSkua) return;
            var next = new List<AircraftDefinition>(old.Length + 2);
            foreach (AircraftDefinition d in old) if (VisibleDefinition(d) && !(carrier && d.jsonKey == "UT_Skua")) next.Add(d);
            if (addAngler) next.Add(angler);
            if (addSkua) next.Add(skua);
            ___availableAircraft = next.ToArray();
        }

        private static void RefreshAirbase(Airbase __instance)
        {
            if (__instance.CurrentHQ) UpdateRestrictions(__instance.CurrentHQ);
        }

        private static void FilterSelection(List<AircraftDefinition> ___aircraftSelection)
        {
            if (___aircraftSelection != null)
                ___aircraftSelection.RemoveAll(delegate(AircraftDefinition d) { return d && IsRetiredAircraft(d.jsonKey); });
        }

        internal static void InstallRoster(Harmony harmony)
        {
            var restrictions = new HarmonyMethod(typeof(AircraftUnits), "UpdateRestrictions");
            foreach (string method in new[] { "Awake", "OnMissionLoad", "OnStartClient", "DeserializeSyncVars" })
                harmony.Patch(AccessTools.Method(typeof(FactionHQ), method), postfix: restrictions);
            var hangars = new HarmonyMethod(typeof(AircraftUnits), "UpdateHangar");
            harmony.Patch(AccessTools.Method(typeof(Hangar), "Awake"), postfix: hangars);
            harmony.Patch(AccessTools.Method(typeof(Hangar), "GetAvailableAircraft"), prefix: hangars);
            harmony.Patch(AccessTools.Method(typeof(Hangar), "CanSpawnAircraft"), prefix: hangars);
            harmony.Patch(AccessTools.Method(typeof(Airbase), "GetAvailableAircraft"),
                prefix: new HarmonyMethod(typeof(AircraftUnits), "RefreshAirbase"));
            harmony.Patch(AccessTools.Method(typeof(AircraftSelectionMenu), "Refresh"),
                postfix: new HarmonyMethod(typeof(AircraftUnits), "FilterSelection"));
            var picker = new HarmonyMethod(typeof(AircraftUnits), "PickerInstructions");
            harmony.Patch(AccessTools.Method(typeof(AircraftInventoryMenu), "Initialize"), transpiler: picker);
            harmony.Patch(AccessTools.Method(typeof(EncyclopediaBrowser), "SelectAircraft"), transpiler: picker);
            harmony.Patch(AccessTools.Method(typeof(ContributeToFaction), "RefreshAircraftList"), transpiler: picker);
            harmony.Patch(AccessTools.Method(typeof(InfoPanel_Faction), "SetupList"), transpiler: picker);
            harmony.Patch(AccessTools.Method(typeof(NuclearOption.MissionEditorScripts.RestrictionsTab), "SetMission"), transpiler: picker);
            harmony.Patch(AccessTools.Method(typeof(NuclearOption.MissionEditorScripts.RestrictionsTab), "RefreshDisplay"), transpiler: picker);
            harmony.Patch(AccessTools.Method(typeof(NuclearOption.MissionEditorScripts.Buttons.NewUnitPanel), "Awake"), transpiler: picker);
        }

        private const string OurPrefix = "UT_";
        private static class ShaderIds
        {
            internal static readonly int Livery = Shader.PropertyToID("_Livery");
            internal static readonly int Glossiness = Shader.PropertyToID("_Glossiness");
        }
        private static readonly HashSet<string> adopted = new HashSet<string>();
        private static readonly Dictionary<int, Texture2D> swatches = new Dictionary<int, Texture2D>();
        private static readonly HashSet<Renderer> seen = new HashSet<Renderer>();
        private static MaterialPropertyBlock block;
        private static float nextLook;
        private static int failures;
        private static bool paintFailed;

        /// <summary>True once the class has parameters of its own this session (for logs and tests).</summary>
        internal static bool AllRegistered {get{return adopted.Count==Known.Count;}}
        internal static void AppendMissing(List<string> keys)
        {
            foreach (var key in Known.Keys) if (!adopted.Contains(key)) keys.Add(key);
        }
        private static readonly HashSet<string> missingParameters=new HashSet<string>();
        public static bool Adopted(string key) { return key != null && adopted.Contains(key); }

        internal static void Install(Harmony harmony)
        {
            MethodInfo setLivery = AccessTools.Method(typeof(LiveryBehaviour), "SetLivery", new[] { typeof(LiveryData) });
            if (setLivery == null) throw new MissingMethodException("LiveryBehaviour.SetLivery(LiveryData)");
            harmony.Patch(setLivery, null, new HarmonyMethod(typeof(AircraftUnits), "SetLivery_Postfix"));

            // A gauge of the donor's that looks for the donor by name. The Medusa's nozzle gauge (on its cockpit display
            // and on its HUD) takes its angle from the part whose object is called "EW1" - the aircraft's root, which in
            // a copy has the copy's name. Left alone the gauge has no source and throws on every frame, which also stops
            // the display's other gauges after it from being refreshed.
            Type gauge = AccessTools.TypeByName("NozzleGauge");
            nozzleSource = AccessTools.TypeByName("INozzleGauge");
            gaugeSystem = gauge != null ? AccessTools.Field(gauge, "system") : null;
            MethodInfo initialize = gauge != null ? AccessTools.Method(gauge, "Initialize", new[] { typeof(Aircraft) }) : null;
            if (initialize != null && gaugeSystem != null && nozzleSource != null)
                harmony.Patch(initialize, null, new HarmonyMethod(typeof(AircraftUnits), "NozzleGauge_Postfix"));
            else
                UndertowPlugin.Log.LogWarning("Undertow: the game's nozzle gauge was not found as expected - on our aircraft built on the Medusa it may have no source");

            // The cockpit display of an aircraft of our own, laid out for our cockpits (Content/TacDisplay.cs).
            try
            {
                TacDisplay.Install(harmony);
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogWarning("Undertow: the game's tactical display was not found as expected - our aircraft keep their donors' (" + ex.Message + ")");
            }
        }

        private static Type nozzleSource;
        private static FieldInfo gaugeSystem;
        private static bool gaugeFailed;

        // ReSharper disable once InconsistentNaming
        private static void NozzleGauge_Postfix(object __instance, Aircraft aircraft)
        {
            if (gaugeFailed) return;
            try
            {
                if (__instance == null || aircraft == null || aircraft.definition == null) return;
                string key = aircraft.definition.jsonKey;
                if (SkuaInstruments.Matches(key))
                {
                    // Refresh is also called directly by the donor HUD manager.
                    SkuaInstruments.HideGauge((Component)__instance);
                    return;
                }
                if (key == null || !key.StartsWith(OurPrefix, StringComparison.Ordinal) || gaugeSystem.GetValue(__instance) != null) return;
                Component source = aircraft.GetComponent(nozzleSource);
                if (source == null && aircraft.partLookup != null)
                    for (int i = 0; i < aircraft.partLookup.Count && source == null; i++)
                        if (aircraft.partLookup[i] != null) source = aircraft.partLookup[i].GetComponent(nozzleSource);
                if (source == null) return;
                gaugeSystem.SetValue(__instance, source);
                UndertowPlugin.Log.LogInfo("Undertow: " + key + " nozzle gauge given its source by kind ('" + source.name + "'), as the donor's is found by the donor's name");
            }
            catch (Exception ex)
            {
                gaugeFailed = true;
                UndertowPlugin.Log.LogError("Undertow: a nozzle gauge of our aircraft could not be given its source: " + ex);
            }
        }

        /// <summary>Looks for the pack's aircraft until every known class has been taken over (they appear some seconds after the game starts).</summary>
        internal static void Tick()
        {
            if (Encyclopedia.Lookup != null) PollAircraft();
        }

        private static void PollAircraft()
        {
            if (Time.realtimeSinceStartup < nextLook) return;
            Encyclopedia e = GameEncyclopedia.Current;
            if (ReferenceEquals(e, null)) return;
            nextLook = Time.realtimeSinceStartup + 0.5f;
            try
            {
                if (e.aircraft == null) return;
                VentralBuoyBay.CheckPack(e);
                // Blueprinter can repopulate donor rows after the first adoption.
                foreach(var def in e.aircraft)
                    if(def && def.jsonKey=="UT_Skua") AirStoreFittings.PrepareCabin(def);
                if(AllRegistered) return;
                AswLoadoutExpander.DescribeRacks(e);
                int before=adopted.Count;
                for (int i = 0; i < e.aircraft.Count; i++)
                {
                    AircraftDefinition def = e.aircraft[i];
                    Figures f;
                    if (def == null || def.jsonKey == null || adopted.Contains(def.jsonKey) || !Known.TryGetValue(def.jsonKey, out f)) continue;
                    if (!def.unitPrefab) continue;
                    AircraftParameters donor = def.aircraftParameters;
                    if (donor == null)
                    {
                        if (missingParameters.Add(def.jsonKey)) UndertowPlugin.Log.LogWarning("Undertow: aircraft " + def.jsonKey + " has no parameters to copy");
                        continue;
                    }
                    Pack035.RepairAirframe(e, def);
                    def.description = EncyclopediaCatalog.PlatformDescription(def.jsonKey, def.description);
                if (def.jsonKey == "UT_Angler") angler = def;
                    if (def.jsonKey == "UT_Skua") skua = def;
                    if (def.jsonKey == "UT_Angler" || def.jsonKey == "UT_Skua")
                        RuntimeMeshRefit.ApplyAircraft(def.unitPrefab, def.jsonKey);
                    if (IsSharedAswAircraft(def.jsonKey)) Acoustics.MaritimeSurfaceRadar.Prepare(def.unitPrefab);
                    if (def.jsonKey == "UT_Skua")
                    {
                        AircraftMotion.StripSkuaVapor(def.unitPrefab);
                        AircraftMotion.FixSkuaEngines(def.unitPrefab.transform);
                    }
                    AirStoreFittings.PrepareCabin(def);
                    BuoyPackMounts.Offer(def);
                    AswLoadoutExpander.ExpandAircraft(def);
                    if (def.jsonKey == "UT_Angler" || def.jsonKey == "UT_Skua") CleanDonorTailLights(def.unitPrefab.transform, def.jsonKey);
                    AircraftParameters own = UnityEngine.Object.Instantiate(donor);
                    own.name = def.jsonKey + "_Parameters";
                    own.aircraftName = f.Name;
                    own.rankRequired = f.Rank;
                    if (def.jsonKey == "UT_Skua")
                    {
                        own.verticalLanding = false;
                        SkuaFlight.Configure(def,own);
                        var icon = Display.EmbeddedArtwork.Load("UT_SkuaMap.png");
                        var sprite = Sprite.Create(icon, new Rect(0,0,icon.width,icon.height), new Vector2(.5f,.5f),
                            icon.width, 0, SpriteMeshType.FullRect);
                        sprite.name = "mapIcon_UT_Skua";
                        def.mapIcon = def.friendlyIcon = def.hostileIcon = sprite;
                        // Clean the private copy only. EW1 shares the donor defaults.
                        var manager=def.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                        AirStoreFittings.MapDefaults(own,load=>AirStoreFittings.StripBlocked(
                            "UT_Skua",manager?manager.hardpointSets:null,load));
                    }
                    def.aircraftParameters = own;
                    adopted.Add(def.jsonKey);
                    UndertowPlugin.Log.LogInfo("Undertow: aircraft " + def.jsonKey + " (" + def.unitName + ") has parameters of its own: rank " + f.Rank + " (copied from " + donor.name + ", rank " + donor.rankRequired + ")");
                }
                if(adopted.Count!=before) VentralBuoyBay.Reconcile(e);
            }
            catch (Exception ex)
            {
                // (early in the game's start the encyclopedia may not be ready: looked at again, a few times)
                failures++;
                if(failures==1) UndertowPlugin.Log.LogWarning("Aircraft adoption retry: "+ex);
                nextLook = failures < 20 ? Time.realtimeSinceStartup + 5f : float.MaxValue;
                if (failures == 20) UndertowPlugin.Log.LogError("Undertow: the pack's aircraft could not be given their own parameters: " + ex);
            }
        }

        // ReSharper disable once InconsistentNaming
        private static void SetLivery_Postfix(LiveryData livery, Aircraft ___aircraft)
        {
            if (paintFailed) return;
            try
            {
                Paint(___aircraft, livery);
            }
            catch (Exception ex)
            {
                paintFailed = true;
                UndertowPlugin.Log.LogError("Undertow: our pieces could not be painted in the livery's colour (left as drawn from now on): " + ex);
            }
            CleanDonorTailLights(___aircraft);
        }

        // ---------------------------------------------------------------- Core 0.0.30: the Angler's donor tail lights

        /// <summary>Lights further aft than this on the Angler belong to the donor's longer tail and hang in the air, m.</summary>
        internal const float AnglerTailLightZ = -2.5f;
        private static bool tailLightsFailed;

        /// <summary>
        /// A donor navigation / anti-collision light left floating behind the Angler's short tail (pure): on UT_Angler only,
        /// further aft than <see cref="AnglerTailLightZ"/>, and not a piece of ours (UT_*, Angler*, the dipping rig).
        /// </summary>
        internal static bool IsFloatingAnglerTailLight(string unitKey, string objName, float localZ, bool isOurChild)
        {
            if (unitKey != "UT_Angler" || isOurChild || float.IsNaN(localZ) || !(localZ < AnglerTailLightZ)) return false;
            return !IsOwnPiece(objName);
        }

        /// <summary>A piece of ours on the Angler by its name: UT_*, Angler*, or the dipping sonar's rig.</summary>
        internal static bool IsOwnPiece(string objName)
        {
            if (string.IsNullOrEmpty(objName)) return false;
            return objName.StartsWith(OurPrefix, StringComparison.Ordinal) || objName.StartsWith("Angler", StringComparison.OrdinalIgnoreCase) ||
                   objName.IndexOf("dipping", StringComparison.OrdinalIgnoreCase) >= 0 || objName.IndexOf("DipSonar", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>A small emissive mesh named like a navigation light, beacon or strobe (pure).</summary>
        internal static bool LooksLikeNavLight(string objName)
        {
            if (string.IsNullOrEmpty(objName)) return false;
            string n = objName.ToLowerInvariant();
            return n.Contains("navlight") || n.Contains("nav_light") || n.Contains("navigation") || n.Contains("beacon") ||
                   n.Contains("strobe") || n.Contains("taillight") || n.Contains("tail_light") || n.Contains("poslight") || n.Contains("anticollision");
        }

        /// <summary>Hides the donor's tail lights an Angler was left with (live aircraft: its root and every part).</summary>
        internal static void CleanDonorTailLights(Aircraft aircraft)
        {
            if (aircraft == null || aircraft.definition == null) return;
            if (aircraft.definition.jsonKey == "UT_Skua")
            {
                CleanSkua(aircraft.transform,aircraft.transform);
                if (aircraft.partLookup != null)
                    foreach (var part in aircraft.partLookup)
                        if (part && !part.transform.IsChildOf(aircraft.transform)) CleanSkua(part.transform,aircraft.transform);
                return;
            }
            if (tailLightsFailed || aircraft.definition.jsonKey != "UT_Angler") return;
            try
            {
                string key = aircraft.definition.jsonKey;
                Transform root = aircraft.transform;
                int hidden = CleanUnder(root, root, key);
                if (aircraft.partLookup != null)
                    for (int i = 0; i < aircraft.partLookup.Count; i++)
                        if (aircraft.partLookup[i] != null && !aircraft.partLookup[i].transform.IsChildOf(root))
                            hidden += CleanUnder(aircraft.partLookup[i].transform, root, key);
                if (hidden > 0 && UndertowPlugin.Log != null)
                    UndertowPlugin.Log.LogInfo("Undertow: " + key + " donor tail lights hidden: " + hidden);
            }
            catch (Exception ex)
            {
                tailLightsFailed = true;
                if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow: the Angler's donor tail lights could not be hidden: " + ex.Message);
            }
        }

        /// <summary>The same on a prefab (before any aircraft of the class is spawned).</summary>
        internal static void CleanDonorTailLights(Transform prefabRoot, string key)
        {
            if (!prefabRoot) return;
            if (key=="UT_Skua") {CleanSkua(prefabRoot,prefabRoot);return;}
            if (tailLightsFailed) return;
            try { CleanUnder(prefabRoot, prefabRoot, key); }
            catch (Exception ex)
            {
                tailLightsFailed = true;
                if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow: the Angler prefab's donor tail lights could not be hidden: " + ex.Message);
            }
        }

        internal static bool SkuaLightZone(Vector3 p)
        {
            return Math.Abs(p.x)>1.8f || p.z < -3f;
        }
        internal static bool DonorGlow(Component c,Transform root)
        {
            var t=c.transform;
            if(OursAbove(t,root) || !SkuaLightZone(root.InverseTransformPoint(t.position))) return false;
            var n=t.name.ToLowerInvariant();
            if(n.Contains("cockpit") || n.Contains("exhaust") || n.Contains("heat_haze")) return false;
            if(c is Light || c is LensFlare || c is SpriteRenderer || c.GetType().Name=="Halo") return true;
            var r=c as Renderer;
            if(!r || !(r is ParticleSystemRenderer || r is MeshRenderer)) return false;
            var mat=r.sharedMaterial;
            string label=n+" "+(mat?mat.name.ToLowerInvariant():"");
            return (r is ParticleSystemRenderer || r.bounds.size.magnitude<1.2f) &&
                (LooksLikeNavLight(label) || label.Contains("light") || label.Contains("glow") ||
                 label.Contains("halo") || label.Contains("lensflare") || label.Contains("strobe"));
        }
        static void CleanSkua(Transform under,Transform root)
        {
            // EW1's toggle manager also owns unnamed glow objects. Remove the donor entries
            // from this refit instance so gear changes and nav toggles cannot relight them.
            foreach(var controller in under.GetComponentsInChildren<NavLights>(true))
            {
                var field=AccessTools.Field(typeof(NavLights),"navLights");
                var entries=field.GetValue(controller) as Array;
                if(entries==null) continue;
                var keep=new List<object>();
                foreach(var entry in entries)
                {
                    if(entry==null) continue;
                    var type=entry.GetType();
                    var r=AccessTools.Field(type,"renderer").GetValue(entry) as Renderer;
                    var objs=AccessTools.Field(type,"objects").GetValue(entry) as GameObject[];
                    bool outside=r && SkuaLightZone(root.InverseTransformPoint(r.transform.position));
                    if(objs!=null) foreach(var o in objs)
                        if(o && SkuaLightZone(root.InverseTransformPoint(o.transform.position))) outside=true;
                    if(!outside) {keep.Add(entry);continue;}
                    if(r && r.bounds.size.magnitude<1.2f) r.forceRenderingOff=true;
                    if(objs!=null) foreach(var o in objs)
                        if(o && o.transform!=under && o.transform.IsChildOf(under) && !o.GetComponentInChildren<UnitPart>(true)
                            && !o.GetComponentInChildren<Collider>(true)) o.SetActive(false);
                }
                var remaining=Array.CreateInstance(field.FieldType.GetElementType(),keep.Count);
                for(int i=0;i<keep.Count;i++) remaining.SetValue(keep[i],i);
                field.SetValue(controller,remaining);
            }
            foreach(var c in under.GetComponentsInChildren<Component>(true))
            {
                if(!c || !DonorGlow(c,root)) continue;
                var r=c as Renderer;
                if(r) r.forceRenderingOff=true;
                var behaviour=c as Behaviour;
                if(behaviour) behaviour.enabled=false;
            }
        }

        private static int CleanUnder(Transform under, Transform root, string key)
        {
            int hidden = 0;
            foreach (Component c in under.GetComponentsInChildren<Component>(true))
            {
                if (!c) continue;
                bool light = c is Light, flare = c is LensFlare, sprite = c is SpriteRenderer;
                MeshRenderer mesh = c as MeshRenderer;
                if (!light && !flare && !sprite && !(mesh && SmallEmissiveNavMesh(mesh))) continue;
                Transform t = c.transform;
                float z = root.InverseTransformPoint(t.position).z;
                if (!IsFloatingAnglerTailLight(key, t.name, z, OursAbove(t, root))) continue;
                if (light) { var l = (Light)c; if (l.enabled) { l.enabled = false; hidden++; } }
                else if (flare) { var f = (LensFlare)c; if (f.enabled) { f.enabled = false; hidden++; } }
                else
                {
                    var r = (Renderer)c;
                    if (!r.forceRenderingOff) { r.forceRenderingOff = true; hidden++; }
                }
                // a bare light holder goes altogether (a donor strobe script would only switch it back on)
                if (t != root && t.childCount == 0 && !t.GetComponent<UnitPart>() && !t.GetComponent<Collider>() && t.gameObject.activeSelf)
                    t.gameObject.SetActive(false);
            }
            return hidden;
        }

        private static bool SmallEmissiveNavMesh(MeshRenderer mesh)
        {
            if (!LooksLikeNavLight(mesh.name)) return false;
            Bounds b = mesh.bounds;
            if (b.size.magnitude > 1.2f) return false;
            Material m = mesh.sharedMaterial;
            return m == null || m.IsKeywordEnabled("_EMISSION") || m.name.IndexOf("light", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   m.name.IndexOf("emiss", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool OursAbove(Transform t, Transform root)
        {
            for (Transform p = t; p && p != root; p = p.parent)
                if (IsOwnPiece(p.name)) return true;
            return false;
        }

        private static Texture2D Swatch(Color32 c)
        {
            int key = c.r << 16 | c.g << 8 | c.b;
            Texture2D t;
            if (swatches.TryGetValue(key, out t) && t != null) return t;
            t = new Texture2D(4, 4, TextureFormat.RGBA32, false, false);
            Color32[] px = new Color32[16];
            Color32 opaque = new Color32(c.r, c.g, c.b, 255);
            for (int i = 0; i < px.Length; i++) px[i] = opaque;
            t.SetPixels32(px);
            t.Apply(false, true);
            t.name = "UT_LiveryColour_" + key.ToString("x6");
            swatches[key] = t;
            return t;
        }

        private static void Paint(Aircraft aircraft, LiveryData livery)
        {
            if (aircraft == null || livery == null || aircraft.definition == null) return;
            string key = aircraft.definition.jsonKey;
            if (key == null || !key.StartsWith(OurPrefix, StringComparison.Ordinal)) return;
            if (livery.Colors == null || livery.Colors.Length == 0) return;
            Color32 colour = livery.Colors[0].Color;
            Texture2D swatch = Swatch(colour);
            if (block == null) block = new MaterialPropertyBlock();
            seen.Clear();
            int painted = 0, pieces = 0;
            // (the game takes an aircraft's parts out from under its root, so the pieces are looked for part by part)
            Collect(aircraft.transform, swatch, livery.Glossiness, ref painted, ref pieces);
            if (aircraft.partLookup != null)
                for (int i = 0; i < aircraft.partLookup.Count; i++)
                    if (aircraft.partLookup[i] != null) Collect(aircraft.partLookup[i].transform, swatch, livery.Glossiness, ref painted, ref pieces);
            seen.Clear();
            UndertowPlugin.Log.LogInfo("Undertow: " + key + " painted for livery '" + livery.name + "': " + painted + " body materials on " + pieces + " pieces of ours take its main colour #" +
                                       colour.r.ToString("x2") + colour.g.ToString("x2") + colour.b.ToString("x2"));
        }

        private static void Collect(Transform under, Texture2D swatch, float glossiness, ref int painted, ref int pieces)
        {
            MeshRenderer[] all = under.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < all.Length; i++)
            {
                MeshRenderer mr = all[i];
                if (!mr.name.StartsWith(OurPrefix, StringComparison.Ordinal) || !seen.Add(mr)) continue;
                pieces++;
                Material[] mats = mr.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    var mat=mats[m];
                    if(!mat) continue;
                    var map=mat.HasProperty("_BaseMap")?mat.GetTexture("_BaseMap"):null;
                    if(PreserveAtlas(mat.name,map?map.name:null) || !BodyTone(mat.name) || AtlasDetail(mat.name)) continue;
                    mr.GetPropertyBlock(block, m);
                    block.SetTexture(ShaderIds.Livery, swatch);
                    if (SkinRenderer(mr.name) && mats[m].HasProperty("_BaseMap"))
                    {
                        block.SetTexture("_BaseMap",swatch);
                        block.SetColor("_BaseColor",Color.white);
                    }
                    block.SetFloat(ShaderIds.Glossiness, glossiness);
                    mr.SetPropertyBlock(block, m);
                    painted++;
                }
            }
        }

        internal static bool PreserveAtlas(string material,string texture)
        {
            return (material!=null && material.StartsWith(RuntimeMeshRefit.AtlasPrefix,StringComparison.Ordinal)) ||
                (texture!=null && texture.StartsWith(RuntimeMeshRefit.AtlasPrefix,StringComparison.Ordinal));
        }

        private static bool SkinRenderer(string name)
        {
            return name.StartsWith("UT_Fuselage",StringComparison.Ordinal) ||
                name.StartsWith("UT_CabinDoor",StringComparison.Ordinal) ||
                name.StartsWith("UT_CrewDoor",StringComparison.Ordinal) ||
                name.StartsWith("UT_BayDoor_",StringComparison.Ordinal);
        }

        // The unwrapped refits assign bit 16 to these details too. Leave their
        // authored colours alone when displaying an older, untextured refit.
        internal static bool AtlasDetail(string material)
        {
            switch(material.Replace(" (Instance)", ""))
            {
                case "Skua_Accent": case "Skua_Badge": case "Skua_Boot":
                case "Skua_Mark": case "Skua_Panel": case "Skua_Radome":
                case "Angler_Accent": case "Angler_Badge":
                case "Angler_Mark": case "Angler_Panel": case "Angler_Radome": return true;
                default: return false;
            }
        }
        internal static bool BodyTone(string material)
        {
            string name = material.Replace(" (Instance)", "");
            return AtlasDetail(name) || name == "Angler_Upper" || name == "Angler_Lower" || name == "Skua_Upper" || name == "Skua_Lower" ||
                   material.EndsWith("_Body", StringComparison.Ordinal) || material.EndsWith("_Wing", StringComparison.Ordinal) || material.EndsWith("_Frame", StringComparison.Ordinal) ||
                   material.Contains("_Body ") || material.Contains("_Wing ") || material.Contains("_Frame ");
        }
    }
}
