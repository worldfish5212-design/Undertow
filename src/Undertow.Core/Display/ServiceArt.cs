using System;
using System.IO;
using UnityEngine;

namespace Undertow.Display
{
    internal static class ServiceArt
    {
        private static readonly Lazy<Texture2D> water = Icon("UT_MissionWater.png");
        private static readonly Lazy<Texture2D> harbor = Icon("UT_HarborServices.png");
        private static readonly Lazy<Texture2D> buoy = Icon("UT_BuoyService.png");

        internal static Texture2D Water { get { return water.Value; } }
        internal static Texture2D Harbor { get { return harbor.Value; } }
        internal static Texture2D Buoy { get { return buoy.Value; } }

        private static Lazy<Texture2D> Icon(string name)
        {
            return new Lazy<Texture2D>(delegate { return EmbeddedArtwork.Load(name, true); });
        }
    }

    internal static class EmbeddedArtwork
    {
        internal static Texture2D Load(string resource, bool optional = false)
        {
            using (Stream stream = typeof(EmbeddedArtwork).Assembly.GetManifestResourceStream(resource))
            {
                if (stream == null)
                {
                    if (optional) return null;
                    throw new FileNotFoundException("Undertow artwork missing", resource);
                }
                using (BinaryReader reader = new BinaryReader(stream))
                {
                    Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!ImageConversion.LoadImage(texture, reader.ReadBytes((int)stream.Length), !optional))
                    {
                        UnityEngine.Object.Destroy(texture);
                        if (!optional) throw new InvalidDataException(resource);
                        UndertowPlugin.Log.LogWarning("Undertow: cannot decode " + resource);
                        return null;
                    }
                    texture.name = resource;
                    texture.hideFlags = HideFlags.HideAndDontSave;
                    texture.filterMode = FilterMode.Bilinear;
                    texture.wrapMode = TextureWrapMode.Clamp;
                    return texture;
                }
            }
        }
    }
}
