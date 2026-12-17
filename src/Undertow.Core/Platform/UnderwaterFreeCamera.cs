using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace Undertow.Platform
{
    /// <summary>
    /// Lets Nuclear Option's free camera move below sea level (docs/SPEC.md 7.5).
    /// CameraFreeState.UpdateState clamps pos.y above Datum.LocalSeaY + 1.7 m even though
    /// CameraStateManager.LateUpdate already handles underwater skybox/fog and CameraFreeState
    /// already linecasts PhysicsLayers.StaticsMask for seabed/terrain clearance. Replacing that
    /// single sea-surface floor read with a deep floor keeps terrain collision intact while
    /// allowing seamless underwater free-camera movement.
    /// </summary>
    internal static class UnderwaterFreeCamera
    {
        internal const float MaxDiveDepth = 1200f;
        private static readonly MethodInfo LocalSeaYGetter = AccessTools.PropertyGetter(typeof(Datum), "LocalSeaY");
        private static readonly MethodInfo SeaFloorMethod = AccessTools.Method(typeof(UnderwaterFreeCamera), "SeaFloorY");
        private static bool installed;

        internal static bool Installed { get { return installed; } }
        internal static int ReplacedCalls { get; private set; }

        internal static float SeaFloorY()
        {
            return Datum.LocalSeaY - MaxDiveDepth;
        }

        internal static void Install(Harmony harmony)
        {
            if (installed || harmony == null) return;
            MethodInfo update = AccessTools.Method(typeof(CameraFreeState), "UpdateState", new[] { typeof(CameraStateManager) });
            MethodInfo transpiler = AccessTools.Method(typeof(UnderwaterFreeCamera), "TransformIL");
            if (update == null || transpiler == null)
            {
                UndertowPlugin.Log.LogWarning("Undertow: CameraFreeState.UpdateState not found; underwater free camera not installed.");
                return;
            }
            harmony.Patch(update, transpiler: new HarmonyMethod(transpiler));
            installed = true;
            UndertowPlugin.Log.LogInfo("Undertow: underwater free camera unlocked (" + ReplacedCalls + " sea-floor clamp replaced).");
        }

        internal static IEnumerable<CodeInstruction> TransformIL(IEnumerable<CodeInstruction> instructions)
        {
            int count = 0;
            foreach (CodeInstruction op in instructions)
            {
                if (LocalSeaYGetter != null && SeaFloorMethod != null && op.Calls(LocalSeaYGetter))
                {
                    CodeInstruction replaced = new CodeInstruction(OpCodes.Call, SeaFloorMethod);
                    replaced.labels.AddRange(op.labels);
                    replaced.blocks.AddRange(op.blocks);
                    count++;
                    yield return replaced;
                }
                else
                {
                    yield return op;
                }
            }
            ReplacedCalls = count;
        }
    }
}
