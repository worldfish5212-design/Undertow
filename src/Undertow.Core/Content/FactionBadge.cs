using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Content
{
    /// <summary>
    /// Puts the badge of the boat's own faction on its sail. The model carries a stand-in disc at each place
    /// ("Badge_Port", "Badge_Stbd", origin in the middle) and two specks that mark the right-hand end (seen from
    /// outside) and the top of the place ("..._Right", "..._Up"). Once the unit has a faction, the disc gives way to
    /// the faction's own badge: the image is the game's (Faction.factionColorLogo), taken at run time, never shipped
    /// with Undertow. The hull shader knows no transparency, so the badge is cut out of its square along the outline
    /// of the image (row by row: nothing is drawn where the image is clear, and the sail's own tiles show there), and
    /// along that outline the image fades into the colour of the paint it sits on.
    /// </summary>
    internal static class FactionBadge
    {
        /// <summary>
        /// The game's daylight shows a matt albedo about this much lighter than it is (in sRGB values; see
        /// art/tools/calibrate_palette.js): the badge's colours are divided by it like every other paint.
        /// </summary>
        private const float DaylightGain = 2.3f;
        private const int Size = 256;
        /// <summary>The badge is cut out in rows of this many lines of its image (two: 128 rows, each under a centimetre high on a 1 m badge).</summary>
        private const int RowLines = 2;
        private static readonly string[] Places = { "Badge_Port", "Badge_Stbd" };

        /// <summary>A faction's badge on one paint: the material, and where the image is solid (runs of columns, row by row).</summary>
        private class Made
        {
            public Material Material;
            /// <summary>Four numbers for every solid rectangle: first line, line after the last, first column, column after the last.</summary>
            public List<int> Solid;
        }

        private static readonly Dictionary<string, Made> cache = new Dictionary<string, Made>();
        private static Texture2D flatNormal;

        /// <summary>True when there is nothing more to do for this model (done, or it has no badge places); false: ask again later.</summary>
        internal static bool Apply(Transform model,Transform sockets=null)
        {
            if(!sockets)sockets=model;
            if (sockets.Find(Places[0]) == null && sockets.Find(Places[1]) == null) return true;
            Unit unit = model.GetComponentInParent<Unit>();
            if (unit == null) return false;
            FactionHQ hq = unit.NetworkHQ;
            if (hq == null || hq.faction == null) return false;              // no side yet
            Sprite logo = hq.faction.factionColorLogo;
            if (logo == null || logo.texture == null) return true;
            try
            {
                Material plate = PaintUnder(model);
                if (plate == null) return true;
                Made badge = Badge(hq.faction.name, logo, plate);
                if (badge == null) return true;
                int done = 0;
                for (int i = 0; i < Places.Length; i++)
                    if (Place(model,sockets,Places[i],badge)) done++;
                if (done > 0) UndertowPlugin.Log.LogInfo("Undertow: " + unit.name + " wears the badge of " + hq.faction.name + " (" + done + " places, cut out in " + (badge.Solid.Count / 4) + " pieces).");
            }
            catch (Exception e)
            {
                UndertowPlugin.Log.LogWarning("Undertow: the faction badge could not be put on " + unit.name + " (the stand-in disc stays): " + e.Message);
            }
            return true;
        }

        /// <summary>The paint the badges sit on: the upper hull colour of the boat's scheme.</summary>
        private static Material PaintUnder(Transform model)
        {
            MeshRenderer[] all = model.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Material[] mats = all[i].sharedMaterials;
                for (int k = 0; k < mats.Length; k++)
                    if (mats[k] != null && mats[k].name.EndsWith("_Upper", StringComparison.Ordinal)) return mats[k];
            }
            return null;
        }

        /// <summary>What a map of the hull shader is for, by its name: "base", "metal", "normal", or "" (damage maps, occlusion, Unity's own).</summary>
        private static string Role(string property)
        {
            string lower = property.ToLowerInvariant();
            if (lower.StartsWith("unity_", StringComparison.Ordinal)) return "";
            if (lower.Contains("normal")) return "normal";                   // the damage normal map too: a badge has no relief of either kind
            if (lower.Contains("damage")) return "";
            if (lower.Contains("metal")) return "metal";
            // (an aircraft's skin shader shows its livery map over its base colour: the badge has to be in both)
            if (lower.Contains("basecolor") || lower.Contains("basemap") || lower.Contains("maintex") || lower.Contains("albedo") || lower.Contains("livery")) return "base";
            return "";
        }

        /// <summary>The pixels of a texture that the processor cannot read: copied through the graphics card.</summary>
        private static Texture2D Readable(Texture src, int x, int y, int w, int h)
        {
            RenderTexture rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture before = RenderTexture.active;
            Graphics.Blit(src, rt);
            RenderTexture.active = rt;
            Texture2D copy = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            copy.ReadPixels(new Rect(x, y, w, h), 0, 0);
            copy.Apply(false, false);
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(rt);
            return copy;
        }

        /// <summary>
        /// The value of a map as a whole (a tiled paint has seams and tiles of many shades): drawn down to one pixel.
        /// linear: the map holds numbers (metal and smoothness), not colours, and they come back as they are.
        /// </summary>
        private static Color Average(Texture src, bool linear)
        {
            RenderTexture rt = RenderTexture.GetTemporary(1, 1, 0, RenderTextureFormat.ARGB32, linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
            RenderTexture before = RenderTexture.active;
            Graphics.Blit(src, rt);
            RenderTexture.active = rt;
            Texture2D one = new Texture2D(1, 1, TextureFormat.RGBA32, false, linear);
            one.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
            one.Apply(false, false);
            Color c = one.GetPixel(0, 0);
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(rt);
            UnityEngine.Object.Destroy(one);
            return c;
        }

        private static Texture2D OneColour(string name, Color c)
        {
            Texture2D t = new Texture2D(1, 1, TextureFormat.RGBA32, false, true);
            t.name = name;
            t.hideFlags = HideFlags.HideAndDontSave;
            t.SetPixel(0, 0, c);
            t.Apply(false, true);
            return t;
        }

        private static Made Badge(string faction, Sprite logo, Material plate)
        {
            string key = faction + "|" + plate.name;
            Made made;
            if (cache.TryGetValue(key, out made) && made != null && made.Material != null) return made;

            // the maps of the paint the badge sits on
            Shader sh = plate.shader;
            int baseMap = -1;
            List<int> normals = new List<int>(), metals = new List<int>(), bases = new List<int>();
            int n = sh.GetPropertyCount();
            for (int i = 0; i < n; i++)
            {
                if (sh.GetPropertyType(i) != ShaderPropertyType.Texture) continue;
                string role = Role(sh.GetPropertyName(i));
                if (role == "base")
                {
                    if (baseMap < 0) baseMap = sh.GetPropertyNameId(i);
                    bases.Add(sh.GetPropertyNameId(i));
                }
                else if (role == "normal") normals.Add(sh.GetPropertyNameId(i));
                else if (role == "metal") metals.Add(sh.GetPropertyNameId(i));
            }
            if (baseMap < 0) return null;
            Texture under = plate.GetTexture(baseMap);
            if (under == null) return null;
            Color paint = Average(under, false);                                // an albedo already (stored as sRGB values)

            Rect r = logo.textureRect;
            Texture2D image = Readable(logo.texture, Mathf.RoundToInt(r.x), Mathf.RoundToInt(r.y), Mathf.Max(1, Mathf.RoundToInt(r.width)), Mathf.Max(1, Mathf.RoundToInt(r.height)));
            Color[] px = new Color[Size * Size];
            bool[] solid = new bool[Size * Size];
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    Color c = image.GetPixelBilinear((x + 0.5f) / Size, (y + 0.5f) / Size);
                    float a = Mathf.Clamp01(c.a);
                    px[y * Size + x] = new Color(Mathf.Lerp(paint.r, c.r / DaylightGain, a), Mathf.Lerp(paint.g, c.g / DaylightGain, a), Mathf.Lerp(paint.b, c.b / DaylightGain, a), 1f);
                    solid[y * Size + x] = a >= 0.5f;
                }
            }
            UnityEngine.Object.Destroy(image);
            Texture2D tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true, false);
            tex.name = "UT_Badge_" + faction;
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.SetPixels(px);
            tex.Apply(true, true);

            made = new Made();
            made.Solid = Rectangles(solid);
            if (made.Solid.Count == 0) return null;                             // an image without a solid part: the stand-in disc stays
            made.Material = new Material(plate);
            made.Material.name = "UT_Badge_" + faction;
            made.Material.hideFlags = HideFlags.HideAndDontSave;
            for (int i = 0; i < bases.Count; i++) made.Material.SetTexture(bases[i], tex);
            // the paint's own relief and gloss are those of its tiles, laid out for the hull: on the badge they would be
            // the whole block of tiles squeezed into one square. The badge is flat, with the paint's gloss as a whole.
            if (flatNormal == null) flatNormal = OneColour("UT_Badge_Flat", new Color(1f, 0.5f, 0.5f, 0.5f));      // the layout of the hull shader: x in alpha, y in green
            for (int i = 0; i < normals.Count; i++) made.Material.SetTexture(normals[i], flatNormal);
            for (int i = 0; i < metals.Count; i++)
            {
                Texture gloss = plate.GetTexture(metals[i]);
                if (gloss != null) made.Material.SetTexture(metals[i], OneColour("UT_Badge_Gloss", Average(gloss, true)));
            }
            cache[key] = made;
            return made;
        }

        /// <summary>
        /// The solid part of the image as rectangles: in every row (RowLines lines of the image) the runs of solid
        /// columns; a run that is the same in the next row carries on as one rectangle.
        /// </summary>
        private static List<int> Rectangles(bool[] solid)
        {
            List<int> result = new List<int>();
            Dictionary<int, int> open = new Dictionary<int, int>();             // run (first column * Size + last column) -> its rectangle in result
            for (int row = 0; row < Size; row += RowLines)
            {
                Dictionary<int, int> now = new Dictionary<int, int>();
                int start = -1;
                for (int x = 0; x <= Size; x++)
                {
                    bool on = false;
                    if (x < Size)
                        for (int k = 0; k < RowLines && row + k < Size && !on; k++) on = solid[(row + k) * Size + x];
                    if (on && start < 0) start = x;
                    else if (!on && start >= 0)
                    {
                        int run = start * Size + (x - 1), at;
                        if (open.TryGetValue(run, out at)) result[at + 1] = Mathf.Min(Size, row + RowLines);      // the same run as below: one rectangle
                        else
                        {
                            at = result.Count;
                            result.Add(row);
                            result.Add(Mathf.Min(Size, row + RowLines));
                            result.Add(start);
                            result.Add(x);
                        }
                        now[run] = at;
                        start = -1;
                    }
                }
                open = now;
            }
            return result;
        }

        /// <summary>Swaps the stand-in disc at one place for the badge, cut out along its outline.</summary>
        private static bool Place(Transform model,Transform sockets,string name,Made badge)
        {
            Transform place = sockets.Find(name), right = sockets.Find(name + "_Right"), up = sockets.Find(name + "_Up");
            if (place == null || right == null || up == null) return false;
            MeshFilter mf = place.GetComponent<MeshFilter>();
            MeshRenderer mr = place.GetComponent<MeshRenderer>();
            if (mf == null || mr == null) return false;

            Vector3 r = place.InverseTransformPoint(right.position), u = place.InverseTransformPoint(up.position);
            if (r.sqrMagnitude < 1e-6f || u.sqrMagnitude < 1e-6f) return false;
            // which way is out: away from the boat's middle line
            Vector3 inModel = model.InverseTransformPoint(place.position);
            Vector3 outward = place.InverseTransformDirection(model.TransformDirection(new Vector3(inModel.x >= 0f ? 1f : -1f, 0f, 0f)));
            Vector3 n = Vector3.Cross(r, u).normalized;
            if (Vector3.Dot(n, outward) < 0f) n = -n;

            int count = badge.Solid.Count / 4;
            Vector3[] vertices = new Vector3[count * 4];
            Vector3[] normals = new Vector3[count * 4];
            Vector2[] uv = new Vector2[count * 4];
            int[] triangles = new int[count * 12];
            for (int q = 0; q < count; q++)
            {
                float y0 = badge.Solid[q * 4] / (float)Size, y1 = badge.Solid[q * 4 + 1] / (float)Size, x0 = badge.Solid[q * 4 + 2] / (float)Size, x1 = badge.Solid[q * 4 + 3] / (float)Size;
                int b = q * 4, t = q * 12;
                vertices[b] = r * (2f * x0 - 1f) + u * (2f * y0 - 1f);
                vertices[b + 1] = r * (2f * x1 - 1f) + u * (2f * y0 - 1f);
                vertices[b + 2] = r * (2f * x1 - 1f) + u * (2f * y1 - 1f);
                vertices[b + 3] = r * (2f * x0 - 1f) + u * (2f * y1 - 1f);
                uv[b] = new Vector2(x0, y0);
                uv[b + 1] = new Vector2(x1, y0);
                uv[b + 2] = new Vector2(x1, y1);
                uv[b + 3] = new Vector2(x0, y1);
                normals[b] = normals[b + 1] = normals[b + 2] = normals[b + 3] = n;
                // both ways round: whichever is the front shows, the other lies against the sail
                triangles[t] = b; triangles[t + 1] = b + 3; triangles[t + 2] = b + 2;
                triangles[t + 3] = b; triangles[t + 4] = b + 2; triangles[t + 5] = b + 1;
                triangles[t + 6] = b; triangles[t + 7] = b + 2; triangles[t + 8] = b + 3;
                triangles[t + 9] = b; triangles[t + 10] = b + 1; triangles[t + 11] = b + 2;
            }
            Mesh mesh = new Mesh();
            mesh.name = "UT_" + name;
            mesh.hideFlags = HideFlags.HideAndDontSave;
            if (vertices.Length > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uv;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            mesh.UploadMeshData(false);
            mf.sharedMesh = mesh;
            mr.sharedMaterials = new[] { badge.Material };
            return true;
        }
    }
}
