using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Content
{
    // URP/Lit and stock-compatible solid colours use different names. Preserve all source texture/color data.
    internal sealed class SurfaceHullPaint
    {
        private sealed class Slot
        {
            internal Renderer Surface;
            internal int Index, Property;
            internal Color Original;
            internal MaterialPropertyBlock OriginalBlock;
        }

        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private readonly GameObject model;
        private readonly MaterialPropertyBlock working = new MaterialPropertyBlock();
        private List<Slot> slots;
        private float applied = 1f;

        internal SurfaceHullPaint(GameObject root) { model = root; }
        private static int ColourProperty(Material material)
        {
            if (!material || !material.shader) return -1;
            var shader = material.shader;
            // Some native shaders use _BaseColor for a texture.
            int index = shader.FindPropertyIndex("_BaseColor");
            if (index >= 0 && shader.GetPropertyType(index) == ShaderPropertyType.Color) return BaseColor;
            index = shader.FindPropertyIndex("_Color");
            if (index >= 0 && shader.GetPropertyType(index) == ShaderPropertyType.Color) return ColorId;
            return -1;
        }

        private List<Slot> Capture()
        {
            var saved = new List<Slot>();
            foreach (var renderer in model.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (renderer.name.StartsWith("Cap_",System.StringComparison.Ordinal)) continue;
                var materials = renderer.sharedMaterials;
                for (int i=0; i<materials.Length; i++)
                {
                    int property = ColourProperty(materials[i]);
                    if (property < 0) continue;
                    var original = new MaterialPropertyBlock();
                    renderer.GetPropertyBlock(original,i);
                    var slot = new Slot { Surface=renderer, Index=i, Property=property,
                        OriginalBlock=original.isEmpty ? null : original };
                    if (original.isEmpty) renderer.GetPropertyBlock(original);
                    slot.Original = original.HasColor(property) ? original.GetColor(property) : materials[i].GetColor(property);
                    saved.Add(slot);
                }
            }
            return saved;
        }

        internal void Set(float factor)
        {
            if (!model || Mathf.Abs(factor-applied)<0.0005f) return;
            if (slots == null) slots=Capture();
            foreach (var slot in slots)
            {
                if (!slot.Surface) continue;
                if (factor >= 1f)
                {
                    slot.Surface.SetPropertyBlock(slot.OriginalBlock,slot.Index);
                    continue;
                }
                slot.Surface.GetPropertyBlock(working,slot.Index);
                if (working.isEmpty) slot.Surface.GetPropertyBlock(working);
                Color c=slot.Original;
                working.SetColor(slot.Property,new Color(c.r*factor,c.g*factor,c.b*factor,c.a));
                slot.Surface.SetPropertyBlock(working,slot.Index);
            }
            applied=factor;
        }
    }
}

