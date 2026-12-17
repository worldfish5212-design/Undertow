using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Ocean
{
    /// <summary>
    /// A CPU copy of a map's ocean depth texture (MapSettings.OceanDepthmap). The game only uses that texture to tint
    /// the water: it is a grey "shallowness" picture, about 0.71 on land and near the shore, fading to 0 in open water
    /// (measured on the Ignus map, 2026-12-01: land 0.70..0.80; seabed 0..10 m deep 0.62 on average, 20..70 m deep
    /// 0.43..0.49, with a wide spread; open ocean 0). It is not a height map, but it is the only hint of where the map's
    /// author meant the water to be shallow once the island colliders have ended.
    /// The texture is not CPU-readable, so it is copied through the GPU; without a graphics device (dedicated server)
    /// there is no copy and the builder works from colliders alone.
    /// </summary>
    internal sealed class DepthTexture
    {
        private readonly int width, height;
        private readonly float[] value;

        private DepthTexture(int width, int height, float[] value)
        {
            this.width = width;
            this.height = height;
            this.value = value;
        }

        internal static DepthTexture Read(Texture2D src)
        {
            if (src == null || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return null;
            RenderTexture rt = null;
            Texture2D copy = null;
            RenderTexture prev = RenderTexture.active;
            try
            {
                float k = Mathf.Min(1f, 2048f / Mathf.Max(src.width, src.height));
                int w = Mathf.Max(1, Mathf.RoundToInt(src.width * k)), h = Mathf.Max(1, Mathf.RoundToInt(src.height * k));
                rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                copy = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
                copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                copy.Apply();
                Color32[] px = copy.GetPixels32();
                float[] v = new float[px.Length];
                for (int i = 0; i < px.Length; i++) v[i] = px[i].r / 255f;
                return new DepthTexture(w, h, v);
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogWarning("Undertow: the map's ocean depth texture could not be read: " + ex.Message);
                return null;
            }
            finally
            {
                RenderTexture.active = prev;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (copy != null) UnityEngine.Object.Destroy(copy);
            }
        }

        /// <summary>The texture's value at map coordinates u, v (0..1 across the map), bilinear.</summary>
        internal float ValueAt(float u, float v)
        {
            float fx = Mathf.Clamp01(u) * (width - 1), fy = Mathf.Clamp01(v) * (height - 1);
            int x = Mathf.Min((int)fx, width - 2), y = Mathf.Min((int)fy, height - 2);
            if (x < 0) x = 0;
            if (y < 0) y = 0;
            float tx = fx - x, ty = fy - y;
            int x1 = Mathf.Min(x + 1, width - 1), y1 = Mathf.Min(y + 1, height - 1);
            float a = value[y * width + x], b = value[y * width + x1], c = value[y1 * width + x], d = value[y1 * width + x1];
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty);
        }
    }
}
