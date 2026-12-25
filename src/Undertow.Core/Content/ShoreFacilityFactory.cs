using System;
using HarmonyLib;
using UnityEngine;

namespace Undertow.Content
{
    internal static class ShoreFacilityFactory
    {
        private sealed class Site
        {
            internal readonly string Key, Name, Code, Description, Path;
            internal readonly float Value;
            internal BuildingDefinition Definition;
            internal bool CheckedModel;

            internal Site(string key, string name, string code, string description, float value)
            {
                Key = key; Name = name; Code = code; Description = description; Value = value;
                string stem = key.ToLowerInvariant();
                Path = "assets/blueprinter/mods/undertow/facilities/" + stem + "/" + stem + ".prefab";
            }
        }

        private static readonly Site[] Sites = {
            new Site(ShoreFacility.VlfKey, "VLF Communications Station", "VLF",
                "An inland communications facility. Place the tower field on level ground.", 400f),
            new Site(ShoreFacility.ArrayKey, "Seabed Array Terminal", "SAT",
                "A coastal array terminal. Place it on the shoreline with its waterfront facing the sea.", 250f)
        };
        private static float next = float.PositiveInfinity, until;

        internal static void Install(Harmony harmony)
        {
            var add = new HarmonyMethod(typeof(ShoreFacilityFactory), "Register");
            add.priority = Priority.Last;
            harmony.Patch(AccessTools.Method(typeof(Encyclopedia), "AfterLoad", Type.EmptyTypes), add);
        }

        private static void Register(Encyclopedia __instance)
        {
            if (!__instance || __instance.buildings == null) return;
            var donor = __instance.buildings.Find(d => d && d.jsonKey == "storageTank");
            if (!donor || !donor.unitPrefab || !donor.unitPrefab.GetComponent<Building>() ||
                !donor.unitPrefab.GetComponent<UnitPart>() || !donor.unitPrefab.GetComponent<MeshCollider>()) {
                UndertowPlugin.Log.LogWarning("Undertow: no native building template for the shore facilities.");
                return;
            }
            foreach (var site in Sites) {
                if (__instance.buildings.Exists(d => d && d.jsonKey == site.Key)) continue;
                if (!site.Definition) {
                    var def = UnitFactory.CloneDefinition(site.Key, donor);
                    def.unitName = site.Name;
                    def.bogeyName = site.Key == ShoreFacility.ArrayKey ? "Array terminal" : "Communications station";
                    def.description = EncyclopediaCatalog.PlatformDescription(site.Key, site.Description);
                    def.ShowInEncyclopedia = true;
                    def.code = site.Code;
                    def.value = site.Value;
                    def.buildingType = BuildingType.FAC;
                    def.spawnOffset = Vector3.zero;
                    if (site.Key == ShoreFacility.ArrayKey) def.minEditorHeight = def.maxEditorHeight = 0f;
                    def.unitPrefab.AddComponent<ShoreFacility>();
                    site.Definition = def;
                    site.CheckedModel = false;
                }
                __instance.buildings.Add(site.Definition);
                if (!site.CheckedModel) { next = 0f; until = Time.realtimeSinceStartup + 180f; }
            }
        }

        internal static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (now < next) return;
            if (now >= until) { next = float.PositiveInfinity; return; }
            next = now + .5f;
            bool pending = false;
            var packs = AssetBundle.GetAllLoadedAssetBundles();
            foreach (var site in Sites) {
                if (site.CheckedModel || !site.Definition) continue;
                foreach (var pack in packs) {
                    if (!pack.Contains(site.Path)) continue;
                    site.CheckedModel = true;
                    try {
                        GameObject model = pack.LoadAsset<GameObject>(site.Path);
                        Mesh mesh = BuildingShell.CollisionMesh(model);
                        if (!mesh) throw new InvalidOperationException("Expected three LODs and Collisions in root coordinates.");
                        Vector3 size = mesh.bounds.size;
                        site.Definition.width = size.x;
                        site.Definition.height = size.y;
                        site.Definition.length = size.z;
                        foreach (var marker in Resources.FindObjectsOfTypeAll<ShoreFacility>())
                            if (marker.Key == site.Key) marker.Bind(model);
                        UndertowPlugin.Log.LogInfo("Undertow: bound the authored " + site.Key + " model to its native building.");
                    }
                    catch (Exception error) { UndertowPlugin.Log.LogError("Undertow " + site.Key + " model: " + error); }
                    break;
                }
                pending |= !site.CheckedModel;
            }
            if (!pending) next = float.PositiveInfinity;
        }
    }
}
