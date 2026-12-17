using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>Fit an authored building to a private native Building clone and its damageable root.</summary>
    internal static class BuildingShell
    {
        private static readonly FieldInfo Wreckage = AccessTools.Field(typeof(Building), "wreckage");

        internal static void Install(Harmony harmony)
        {
            // Repair enables every child MeshRenderer, even disabled LOD donors.
            harmony.Patch(AccessTools.Method(typeof(Building), "UnitDisabled"),
                postfix: new HarmonyMethod(typeof(BuildingShell), "AfterStateChange"));
        }

        private static void AfterStateChange(Building __instance)
        {
            var shore = __instance.GetComponent<ShoreFacility>();
            if (shore) HideDonors(__instance, shore.VisualRoot);
            var dock = __instance.GetComponent<GreycapeBase>();
            if (dock) HideDonors(__instance, dock.VisualRoot);
        }

        private static void Hide(Renderer renderer)
        {
            renderer.enabled = false;
            renderer.forceRenderingOff = true;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        internal static void HideDonors(Building native, Transform visual)
        {
            if (!native || !visual) return;
            // storageTank has four light meshes. Start subscribes them to
            // daylight and damage changes. Clear the clone's targets as well
            // in case the model binds after Start on an already spawned site.
            foreach (var lights in native.GetComponentsInChildren<BuildingLights>(true))
            {
                if (lights.transform.IsChildOf(visual)) continue;
                lights.enabled = false;
                AccessTools.Field(typeof(BuildingLights), "renderers").SetValue(lights, new Renderer[0]);
            }
            foreach (var lod in native.GetComponentsInChildren<LODGroup>(true))
                if (!lod.transform.IsChildOf(visual)) lod.enabled = false;
            foreach (var renderer in native.GetComponentsInChildren<Renderer>(true))
                if (!renderer.transform.IsChildOf(visual)) Hide(renderer);
        }

        internal static Mesh CollisionMesh(GameObject prefab)
        {
            if (!prefab) return null;
            Transform collision = prefab.transform.Find("Collisions");
            if (!collision || collision.localPosition.sqrMagnitude > .000001f ||
                Quaternion.Angle(collision.localRotation, Quaternion.identity) > .01f ||
                (collision.localScale - Vector3.one).sqrMagnitude > .000001f) return null;
            var collider = collision.GetComponent<MeshCollider>();
            var lod = prefab.GetComponent<LODGroup>();
            return collider && !collider.convex && lod && lod.lodCount == 3 ? collider.sharedMesh : null;
        }

        internal static Transform Attach(Building native, GameObject model, string instanceName)
        {
            var body = native.GetComponent<MeshCollider>();
            Mesh exterior = CollisionMesh(model);
            if (!exterior || !body || !native.GetComponent<UnitPart>())
                throw new InvalidOperationException("Shore facility needs its authored collision shell and a native collidable root part.");
            var previous = native.GetComponentsInChildren<Renderer>(true);
            var oldLod = native.GetComponent<LODGroup>();
            var look = UnityEngine.Object.Instantiate(model, native.transform, false);
            Pack035.BindFog(look);
            look.name = instanceName;
            var source = look.transform.Find("Collisions").GetComponent<MeshCollider>();
            body.convex = false;
            body.sharedMesh = exterior;
            source.enabled = false;
            UnityEngine.Object.DestroyImmediate(source);
            if (oldLod) oldLod.enabled = false;
            foreach (var renderer in previous) {
                Hide(renderer);
                var filter = renderer.GetComponent<MeshFilter>();
                // TerrainHeightMap reads hidden LOD filters when registering a building.
                // Supply the authored footprint there, with no donor geometry left to draw.
                if (filter) filter.sharedMesh = exterior;
            }
            // Keep native disable, collapse and repair. Its donor-specific wreck would show an unrelated model.
            if (Wreckage != null) Wreckage.SetValue(native, null);
            HideDonors(native, look.transform);
            return look.transform;
        }
    }
}
