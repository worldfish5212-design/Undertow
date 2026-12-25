using System;
using HarmonyLib;
using NuclearOption.MissionEditorScripts;
using NuclearOption.MissionEditorScripts.Buttons;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Undertow.Content
{
    internal static class GreycapeFactory
    {
        private const string DonorKey = "storageTank";
        private static BuildingDefinition definition;
        private static GameObject art;
        private static float next = float.PositiveInfinity, until;

        internal static void Install(Harmony harmony)
        {
            var register = new HarmonyMethod(typeof(GreycapeFactory), "Register");
            register.priority = Priority.Last;
            harmony.Patch(AccessTools.Method(typeof(Encyclopedia), "AfterLoad", Type.EmptyTypes), register);
            harmony.Patch(AccessTools.Method(typeof(Spawner), "SpawnFromUnitDefinitionInEditor"),
                new HarmonyMethod(typeof(GreycapeFactory), "PlaceAtWaterline"));
            harmony.Patch(AccessTools.Method(typeof(NewUnitPanel), "NuclearOption.MissionEditorScripts.IPlacingMenu.MoveCursor"),
                new HarmonyMethod(typeof(GreycapeFactory), "PreviewAtWaterline"));
            harmony.Patch(AccessTools.Method(typeof(UnitSelectionDetails), "ClampPosition"), null,
                new HarmonyMethod(typeof(GreycapeFactory), "MoveAtWaterline"));
        }

        private static void Register(Encyclopedia __instance)
        {
            if (!__instance || __instance.buildings == null) return;
            if (__instance.buildings.Exists(d => d && d.jsonKey == GreycapeBase.Key)) return;
            if (!definition)
            {
                var donor = __instance.buildings.Find(d => d && d.jsonKey == DonorKey);
                if (!donor || !donor.unitPrefab || !donor.unitPrefab.GetComponent<Building>() ||
                    !donor.unitPrefab.GetComponent<UnitPart>() || !donor.unitPrefab.GetComponent<MeshCollider>())
                {
                    UndertowPlugin.Log.LogWarning("Undertow: Greycape's stock building template is unavailable.");
                    return;
                }
                definition = UnitFactory.CloneDefinition(GreycapeBase.Key, donor);
                definition.unitName = "Greycape Submarine Base";
                definition.bogeyName = "Submarine base";
                definition.description = EncyclopediaCatalog.PlatformDescription(definition.jsonKey, null);
                definition.ShowInEncyclopedia = true;
                definition.code = "GCB";
                definition.value = 900f;
                definition.buildingType = BuildingType.DEP;
                definition.spawnOffset = Vector3.zero;
                definition.minEditorHeight = definition.maxEditorHeight = 0f;
                definition.unitPrefab.AddComponent<GreycapeBase>();
            }
            __instance.buildings.Add(definition);
            if (!art) { next = 0f; until = Time.realtimeSinceStartup + 180f; }
            UndertowPlugin.Log.LogInfo("Undertow: registered " + GreycapeBase.Key + " in the native building catalogue.");
        }

        // These two waterfront prefabs are authored at sea level. Other buildings use native terrain placement.
        private static bool AtWaterline(UnitDefinition placing)
        {
            return placing && (placing == definition || placing.jsonKey == ShoreFacility.ArrayKey);
        }

        private static bool PreviewAtWaterline(NewUnitPanel __instance, Transform placementTransform, UnitDefinition ___placingDefinition,
            GameObject ___placingObject, ValueWrapperGlobalPosition ___positionWrapper)
        {
            if (!AtWaterline(___placingDefinition) || !___placingObject) return true;
            var at = placementTransform.position;
            at.y = Datum.LocalSeaY;
            ___placingObject.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, placementTransform.eulerAngles.y, 0f));
            ___positionWrapper.SetValue(at.ToGlobalPosition(), __instance, true);
            return false;
        }

        private static void PlaceAtWaterline(UnitDefinition placingDefinition, ref GlobalPosition position, ref Quaternion rotation)
        {
            if (!AtWaterline(placingDefinition)) return;
            position.y = Datum.SeaLevel.y;
            rotation = Quaternion.Euler(0f, rotation.eulerAngles.y, 0f);
        }

        private static void MoveAtWaterline(UnitSelectionDetails __instance, ref GlobalPosition __result)
        {
            if (__instance.Unit && AtWaterline(__instance.Unit.definition)) __result.y = Datum.SeaLevel.y;
        }

        internal static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (now < next) return;
            next = now + 0.5f;
            if (now >= until) { next = float.PositiveInfinity; return; }
            foreach (var pack in AssetBundle.GetAllLoadedAssetBundles())
            {
                if (!pack.Contains(GreycapeBase.ArtPath)) continue;
                next = float.PositiveInfinity;
                try
                {
                    var model = pack.LoadAsset<GameObject>(GreycapeBase.ArtPath);
                    if (!GreycapeBase.UsableArt(model))
                    {
                        UndertowPlugin.Log.LogWarning("Undertow: Greycape needs three authored berths, three visual LODs and its native-root collision mesh. Service is offline.");
                        return;
                    }
                    foreach (var facility in Resources.FindObjectsOfTypeAll<GreycapeBase>()) facility.Bind(model);
                    art = model;
                    var bounds = model.transform.Find("Collisions").GetComponent<MeshCollider>().sharedMesh.bounds.size;
                    definition.length = bounds.z;
                    definition.width = bounds.x;
                    definition.height = bounds.y;
                    UndertowPlugin.Log.LogInfo("Undertow: Greycape's installed model and three berths are ready.");
                }
                catch (Exception e) { UndertowPlugin.Log.LogError("Undertow Greycape model: " + e); }
                return;
            }
        }
    }
}
