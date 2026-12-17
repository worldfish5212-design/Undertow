using System.Collections.Generic;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Ocean
{
    /// <summary>Draw explicit mission sea states with the installed ocean shader. Native weather keeps its own appearance.</summary>
    public sealed class MissionSeaSurface : MonoBehaviour
    {
        private const string WaterShader = "Shader Graphs/WaterSurface";
        private static readonly int Height = Shader.PropertyToID("_WaveHeight");
        private static readonly int Speed = Shader.PropertyToID("_waveSpeed");
        private static readonly int Normal = Shader.PropertyToID("Normal_Strength");
        private static readonly int Wind = Shader.PropertyToID("_Wind");
        private static readonly int Caps = Shader.PropertyToID("_Whitecaps");
        private static readonly int FoamSpeed = Shader.PropertyToID("_breakupSpeed");
        // Art-direction multipliers of the installed water material. Middle setting retains the authored appearance.
        private static readonly float[] Strength = { .08f, .25f, .58f, 1f, 1.26f, 1.56f, 1.9f };
        private static readonly float[] Motion = { .18f, .43f, .70f, 1f, 1.23f, 1.53f, 1.85f };

        private sealed class Pass
        {
            public Camera Camera;
            public Renderer Surface;
            public readonly MaterialPropertyBlock Original = new MaterialPropertyBlock();
            public readonly MaterialPropertyBlock Styled = new MaterialPropertyBlock();
            public void Restore() {
                if (Surface) Surface.SetPropertyBlock(Original.isEmpty ? null : Original, 0);
            }
            public void Draw() { if (Surface) Surface.SetPropertyBlock(Styled, 0); }
            public void Finish() { Restore(); Surface=null; Camera=null; }
        }

        private readonly List<Pass> passes = new List<Pass>();
        private int depth, frame = -1;
        private GameObject ocean;
        private Renderer surface;

        private void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += Begin;
            RenderPipelineManager.endCameraRendering += End;
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= Begin;
            RenderPipelineManager.endCameraRendering -= End;
            Unwind();
            ocean = null;
            surface = null;
        }

        private void Unwind()
        {
            while (depth > 0) passes[--depth].Finish();
        }

        private void Begin(ScriptableRenderContext context, Camera camera)
        {
            // If the render pipeline discarded a camera halfway through a previous frame, return its original block.
            if (frame != Time.frameCount) { Unwind(); frame = Time.frameCount; }
            if (depth > 0) passes[depth-1].Restore();
            if (depth == passes.Count) passes.Add(new Pass());
            var pass = passes[depth++];
            pass.Camera = camera;
            pass.Surface = null;
            var mode = GameManager.gameState;
            if (mode != GameState.Editor && mode != GameState.SinglePlayer) { ocean=null; surface=null; return; }
            if (!camera || camera.cameraType != CameraType.Game) return;
            var mission = MissionManager.CurrentMission;
            if (mission == null || mission == Mission.NullMission) return;
            int state, layer;
            MissionWater.GetSelection(mission, out state, out layer);
            if (MissionWater.RegionCount(mission) != 0) {
                var gp = GlobalPositionExtensions.ToGlobalPosition(camera.transform.position);
                var region = MissionWater.GetRegion(mission,MissionWater.RegionAt(mission,gp.x,gp.z));
                if (region != null && region.Sea != WaterRegion.InheritSea) state = region.Sea;
            }
            if (state < 0 || state > 6 || state == 3) return;
            var level = NetworkSceneSingleton<LevelInfo>.i;
            if (!level || !level.ocean) return;
            if (ocean != level.ocean || !surface) {
                ocean = level.ocean;
                surface = ocean.GetComponent<Renderer>();
            }
            if (!surface || !surface.enabled) return;
            var mat = surface.sharedMaterial;
            if (!mat || !mat.shader || mat.shader.name != WaterShader) return;
            pass.Surface = surface;
            surface.GetPropertyBlock(pass.Original,0);
            // A per-material block takes precedence over renderer-wide properties. Carry either source forward.
            if (pass.Original.isEmpty) surface.GetPropertyBlock(pass.Styled);
            else surface.GetPropertyBlock(pass.Styled,0);
            Set(pass.Styled,mat,Height,Strength[state],false);
            Set(pass.Styled,mat,Speed,Motion[state],false);
            Set(pass.Styled,mat,Normal,Strength[state],true);
            Set(pass.Styled,mat,Wind,Strength[state],false);
            Set(pass.Styled,mat,Caps,Strength[state],true);
            Set(pass.Styled,mat,FoamSpeed,Motion[state],false);
            pass.Draw();
        }

        private static void Set(MaterialPropertyBlock block, Material mat, int id, float scale, bool unitRange)
        {
            if (!mat.HasProperty(id)) return;
            float value = (block.HasFloat(id) ? block.GetFloat(id) : mat.GetFloat(id)) * scale;
            block.SetFloat(id,unitRange ? Mathf.Clamp01(value) : value);
        }

        private void End(ScriptableRenderContext context, Camera camera)
        {
            if (depth == 0) return;
            if (passes[depth-1].Camera != camera) { Unwind(); return; }
            passes[--depth].Finish();
            if (depth > 0) passes[depth-1].Draw();
        }
    }
}
