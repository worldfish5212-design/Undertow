using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Undertow.Tools
{
    // Standalone visual prefabs, available by stable item ID in the project's Blueprinter bundle.
    public static class StoreVisualBuilder
    {
        internal const string Root = "Assets/Blueprinter/Mods/Undertow/StoreVisuals";
        internal const string StrategicRoot = "Assets/Blueprinter/Mods/Undertow/StrategicVisuals";
        private const string PreviewShader = StrategicRoot + "/InventoryPreview.shader";
        private const string ShaderSource = "Packages/com.undertow.tools/Editor/Resources/InventoryPreview.shader.txt";
        [Serializable] private class Catalogue { public Item[] stores; }
        [Serializable] private class Item { public string id; public Extents bounds; public Level[] lods; }
        [Serializable] private class Extents { public float[] min, max; }
        [Serializable] private class Level { public string node; public int tris; }

        private static string Option(string name, bool optional = false)
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, name);
            if (index < 0 && optional) return null;
            if (index < 0 || index + 1 >= args.Length) throw new ArgumentException(name + " is required");
            return args[index + 1];
        }

        private static Item[] Items(string cataloguePath, bool strategic, bool separation = false)
        {
            Catalogue catalogue = JsonUtility.FromJson<Catalogue>(File.ReadAllText(cataloguePath));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (Item item in catalogue.stores)
                if (item == null || !System.Text.RegularExpressions.Regex.IsMatch(item.id ?? "", @"^st_[a-z0-9]+(?:_[a-z0-9]+)*$") || !ids.Add(item.id))
                    throw new InvalidDataException("Missing, invalid or duplicate store ID");
            if (strategic)
            {
                string[] expected = separation ? new[] { "st_slb36_marker", "st_slb36_echo" } : new[] { "st_slb36", "st_poseidon" };
                if (!ids.SetEquals(expected)) throw new InvalidDataException("Unexpected model IDs in " + cataloguePath);
                foreach (Item item in catalogue.stores)
                    if (item.lods == null || item.lods.Length != 2 || item.bounds == null || item.bounds.min == null ||
                        item.bounds.max == null || item.bounds.min.Length != 3 || item.bounds.max.Length != 3)
                        throw new InvalidDataException("Missing exported LOD or bounds for " + item.id);
            }
            else if (ids.Count != 16) throw new InvalidDataException("The signed r3 catalogue contains 16 stores, found " + ids.Count);
            return catalogue.stores;
        }

        private static void CopyIfChanged(string source, string assetPath)
        {
            if (File.Exists(assetPath) && File.ReadAllBytes(assetPath).SequenceEqual(File.ReadAllBytes(source))) return;
            File.Copy(source, assetPath, true);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
        }

        private static Texture2D Atlas(string folder, string file, bool colour)
        {
            string dest = folder + "/" + Path.GetFileName(file);
            CopyIfChanged(file, dest);
            var importer = (TextureImporter)AssetImporter.GetAtPath(dest);
            int width, height;
            importer.GetSourceTextureWidthAndHeight(out width, out height);
            int resolution = Mathf.NextPowerOfTwo(Mathf.Max(width, height));
            if (importer.sRGBTexture != colour || importer.alphaIsTransparency || importer.maxTextureSize != resolution)
            {
                importer.sRGBTexture = colour;
                importer.alphaIsTransparency = false;
                importer.maxTextureSize = resolution;
                importer.SaveAndReimport();
            }
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(dest);
            if (texture == null) throw new InvalidDataException("Unity could not import " + dest);
            return texture;
        }

        private static int LodOf(Transform transform)
        {
            for (var current = transform; current != null; current = current.parent)
            {
                if (current.name.EndsWith("_LOD0", StringComparison.OrdinalIgnoreCase)) return 0;
                if (current.name.EndsWith("_LOD1", StringComparison.OrdinalIgnoreCase)) return 1;
            }
            throw new InvalidDataException("Renderer has no declared LOD: " + transform.name);
        }

        private static int Triangles(Mesh mesh)
        {
            if (!mesh || mesh.vertexCount < 3 || !mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0))
                throw new InvalidDataException("Store mesh is empty or has no UV0");
            long count = 0;
            for (int i = 0; i < mesh.subMeshCount; i++) count += mesh.GetIndexCount(i) / 3;
            return checked((int)count);
        }

        private static Bounds InRootSpace(Bounds local, Matrix4x4 relative)
        {
            Bounds result = new Bounds(relative.MultiplyPoint3x4(local.center), Vector3.zero);
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 at = new Vector3((corner & 1) == 0 ? local.min.x : local.max.x,
                    (corner & 2) == 0 ? local.min.y : local.max.y, (corner & 4) == 0 ? local.min.z : local.max.z);
                result.Encapsulate(relative.MultiplyPoint3x4(at));
            }
            return result;
        }

        private static void Check(GameObject instance, Item item, bool strategic)
        {
            string id = item.id;
            var group = instance ? instance.GetComponent<LODGroup>() : null;
            if (!group || group.lodCount != 2 || instance.GetComponentsInChildren<Collider>(true).Length != 0)
                throw new InvalidDataException(id + " does not have a two-level visual prefab");
            int[] triangles = { 0, 0 };
            var lods = group.GetLODs();
            var seen = new HashSet<Renderer>();
            // A multi-part LOD0 (st_slb36: SLB_Stage1, SLB_Stage2, SLB_PBV, SLB_Fairing_L, SLB_Fairing_R under the empty
            // st_slb36_LOD0) is checked against the export as the union of its renderers' bounds.
            Bounds? levelZero = null;
            for (int i = 0; i < 2; i++)
            {
                foreach (var renderer in lods[i].renderers)
                {
                    if (!renderer || !seen.Add(renderer)) throw new InvalidDataException(id + " repeats a missing or shared renderer");
                    Mesh mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                    triangles[i] += Triangles(mesh);
                    Material[] materials = renderer.sharedMaterials;
                    if (materials.Length != mesh.subMeshCount || materials.Any(m => !m || !m.GetTexture("_BaseMap") ||
                        !m.GetTexture("_MetallicGlossMap") || !m.IsKeywordEnabled("_METALLICSPECGLOSSMAP")))
                        throw new InvalidDataException(id + " has a missing material, colour atlas or metallic/smoothness mask");
                    if (strategic)
                    {
                        Transform parent = renderer.transform.parent;
                        bool named = renderer.name == item.lods[i].node || (parent && parent.name == item.lods[i].node);
                        if (!named || materials.Any(m => m.GetTexture("_BaseMap").name != id + "_albedo" ||
                            m.GetTexture("_MetallicGlossMap").name != id + "_mask"))
                            throw new InvalidDataException(id + " mesh or material identity differs from the export");
                        Matrix4x4 relative = instance.transform.worldToLocalMatrix * renderer.localToWorldMatrix;
                        if (relative.determinant <= 0f) throw new InvalidDataException(id + " has a mirrored renderer");
                        if (i == 0)
                        {
                            Bounds b = InRootSpace(mesh.bounds, relative);
                            if (levelZero.HasValue) { Bounds u = levelZero.Value; u.Encapsulate(b); levelZero = u; }
                            else levelZero = b;
                        }
                    }
                }
                if (strategic && i == 0)
                {
                    if (!levelZero.HasValue) throw new InvalidDataException(id + " has no LOD0 renderer");
                    Bounds b = levelZero.Value;
                    for (int a = 0; a < 3; a++)
                        if (Mathf.Abs(b.min[a] - item.bounds.min[a]) > 0.002f || Mathf.Abs(b.max[a] - item.bounds.max[a]) > 0.002f)
                            throw new InvalidDataException(id + " imported bounds do not match the export on axis " + a + ": " + b);
                }
                if (strategic && triangles[i] != item.lods[i].tris) throw new InvalidDataException(id + " LOD triangle count differs from the export");
            }
            if (triangles[1] == 0 || triangles[0] <= triangles[1] || seen.Count != instance.GetComponentsInChildren<Renderer>(true).Length)
                throw new InvalidDataException(id + " LOD membership or triangle reduction is invalid");
            Debug.Log("[Undertow] store " + id + " triangles " + triangles[0] + " / " + triangles[1]);
        }

        private static void BuildOne(Item item, string exports, string root, Shader lit, bool strategic)
        {
            string id = item.id;
            string source = Path.Combine(exports, id);
            string folder = root + "/" + id;
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(root, id);
            var atlas = Atlas(folder, Path.Combine(source, id + "_albedo.png"), true);
            var mask = Atlas(folder, Path.Combine(source, id + "_mask.png"), false);
            string asset = folder + "/" + id + ".fbx";
            CopyIfChanged(Path.Combine(source, id + ".fbx"), asset);
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(asset);
            if (!model) throw new InvalidDataException("Invalid model " + asset);
            string matPath = folder + "/" + id + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (!material)
            {
                material = new Material(lit);
                AssetDatabase.CreateAsset(material, matPath);
            }
            material.shader = lit;
            material.SetTexture("_BaseMap", atlas);
            material.SetColor("_BaseColor", Color.white);
            material.SetTexture("_MetallicGlossMap", mask);
            material.SetFloat("_WorkflowMode", 1f);
            material.SetFloat("_Metallic", 1f);
            material.SetFloat("_Smoothness", 1f);
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            EditorUtility.SetDirty(material);
            var instance = UnityEngine.Object.Instantiate(model);
            try
            {
                instance.name = id;
                foreach (var group in instance.GetComponentsInChildren<LODGroup>(true)) UnityEngine.Object.DestroyImmediate(group);
                var levels = new[] { new List<Renderer>(), new List<Renderer>() };
                foreach (var renderer in instance.GetComponentsInChildren<MeshRenderer>(true))
                {
                    levels[LodOf(renderer.transform)].Add(renderer);
                    var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                    renderer.sharedMaterials = Enumerable.Repeat(material, mesh.subMeshCount).ToArray();
                    renderer.enabled = true;
                }
                var lod = instance.AddComponent<LODGroup>();
                lod.SetLODs(new[] { new LOD(0.12f, levels[0].ToArray()), new LOD(0.015f, levels[1].ToArray()) });
                lod.RecalculateBounds();
                Check(instance, item, strategic);
                var saved = PrefabUtility.SaveAsPrefabAsset(instance, folder + "/" + id + ".prefab");
                if (!saved) throw new IOException("Unity did not save " + id);
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        public static void Build()
        {
            string exports = Option("-utArt");
            string parts = Option("-utSeparationCatalogue", true);
            bool strategic = parts != null || Option("-utStrategicCatalogue", true) != null;
            string root = strategic ? StrategicRoot : Root;
            Item[] items = Items(parts ?? Option(strategic ? "-utStrategicCatalogue" : "-utCatalogue"), strategic, parts != null);
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (!lit) throw new InvalidOperationException("The project needs its URP Lit shader");
            if (!AssetDatabase.IsValidFolder(root)) AssetDatabase.CreateFolder("Assets/Blueprinter/Mods/Undertow", Path.GetFileName(root));
            if (strategic)
            {
                var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(ShaderSource);
                if (package == null) throw new FileNotFoundException("Missing inventory preview shader package");
                CopyIfChanged(Path.Combine(package.resolvedPath, "Editor/Resources/InventoryPreview.shader.txt"), PreviewShader);
                CheckPreviewShader(AssetDatabase.LoadAssetAtPath<Shader>(PreviewShader));
            }
            foreach (var item in items) BuildOne(item, exports, root, lit, strategic);
            AssetDatabase.SaveAssets();
            Debug.Log("[Undertow] BUILD STEP DONE: " + items.Length + " cosmetic store prefabs");
        }

        // Verify the serialized content pack, including the mesh and material references behind each prefab.
        public static void VerifyBundle()
        {
            var bundle = AssetBundle.LoadFromFile(Option("-utPack"));
            if (!bundle) throw new InvalidDataException("Unity could not open the content pack");
            try
            {
                VerifyGroup(bundle, Root, Items(Option("-utCatalogue"), false), false);
                string strategic = Option("-utStrategicCatalogue", true);
                if (strategic != null)
                {
                    Item[] items = Items(strategic, true);
                    string parts = Option("-utSeparationCatalogue", true);
                    if (parts != null) items = items.Concat(Items(parts, true, true)).ToArray();
                    VerifyGroup(bundle, StrategicRoot, items, true);
                    CheckPreviewShader(bundle.LoadAsset<Shader>(PreviewShader.ToLowerInvariant()));
                }
            }
            finally { bundle.Unload(true); }
            Debug.Log("[Undertow] BUILD STEP DONE: reloaded requested cosmetic prefabs from the packaged .nobp");
        }

        private static void CheckPreviewShader(Shader shader)
        {
            if (!shader || shader.name != "Hidden/Undertow/InventoryPreview" || ShaderUtil.ShaderHasError(shader))
                throw new InvalidDataException("Missing or invalid shader at " + PreviewShader);
            Debug.Log("[Undertow] Verified " + shader.name + " at " + PreviewShader);
        }

        private static void VerifyGroup(AssetBundle bundle, string root, Item[] items, bool strategic)
        {
            string prefix = root.ToLowerInvariant() + "/";
            int count = bundle.GetAllAssetNames().Count(p => p.StartsWith(prefix, StringComparison.Ordinal) && p.EndsWith(".prefab", StringComparison.Ordinal));
            if (count != items.Length) throw new InvalidDataException(root + " contains " + count + " prefab addresses, expected " + items.Length);
            foreach (var item in items)
            {
                string path = prefix + item.id + "/" + item.id + ".prefab";
                Check(bundle.LoadAsset<GameObject>(path), item, strategic);
            }
            Debug.Log("[Undertow] Verified " + count + " cosmetic prefabs under " + root);
        }
    }
}
