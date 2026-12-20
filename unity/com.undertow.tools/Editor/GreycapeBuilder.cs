using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Undertow.Tools
{
    public static class GreycapeBuilder
    {
        private const string Folder = "Assets/Blueprinter/Mods/Undertow/Facilities/ut_greycape";
        private const string Prefab = Folder + "/ut_greycape.prefab";
        private const string TerrainPrefix = "UT_Terrain_";
        private const string TerrainAlbedo = "GreycapeTerrain_albedo";
        private const string TerrainNormal = "GreycapeTerrain_normal";
        private static readonly string[] Berths = { "UT_Berth_A", "UT_Berth_B", "UT_Berth_C" };

        [Serializable] private sealed class Socket { public string name; public float[] position; public float yaw; }
        [Serializable] private sealed class Layout { public string coordinateSystem; public Socket[] berths; }

        private static string Argument(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, name);
            if (index < 0 || index + 1 >= args.Length) throw new ArgumentException(name);
            return args[index + 1];
        }

        private static void Check(bool pass, string description)
        {
            if (!pass) throw new InvalidDataException("Greycape: " + description);
        }

        private static void Import(string source, string name)
        {
            string dest = Folder + "/" + name;
            File.Copy(Path.Combine(source, name), dest, true);
            AssetDatabase.ImportAsset(dest, ImportAssetOptions.ForceSynchronousImport);
        }

        private static Texture2D ImportTexture(string source, string stem, bool terrain, bool normal = false)
        {
            string name = stem + ".png";
            Import(source, name);
            var importer = (TextureImporter)AssetImporter.GetAtPath(Folder + "/" + name);
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = !normal;
            importer.mipmapEnabled = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = terrain ? FilterMode.Trilinear : FilterMode.Point;
            importer.anisoLevel = terrain ? 8 : 1;
            importer.textureCompression = terrain ? TextureImporterCompression.CompressedHQ : TextureImporterCompression.Uncompressed;
            if (terrain) importer.maxTextureSize = 4096;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/" + name);
        }

        private static Material Surface(string source, bool terrain)
        {
            var color = ImportTexture(source, terrain ? TerrainAlbedo : "GreycapeBase_albedo", terrain);
            string matPath = Folder + (terrain ? "/GreycapeTerrain.mat" : "/GreycapeSurface.mat");
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            Check(shader, "missing project Lit shader");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (!mat) {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            mat.SetTexture("_BaseMap", color);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Metallic", 0f);
            mat.SetFloat("_Smoothness", terrain ? .07f : .18f);
            if (terrain) {
                var normal = File.Exists(Path.Combine(source, TerrainNormal + ".png"))
                    ? ImportTexture(source, TerrainNormal, true, true) : null;
                mat.SetTexture("_BumpMap", normal);
                if (normal) mat.EnableKeyword("_NORMALMAP");
                else mat.DisableKeyword("_NORMALMAP");
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        public static void Build()
        {
            string source = Argument("-utShoreArt");
            var layout = JsonUtility.FromJson<Layout>(File.ReadAllText(Path.Combine(source, "GreycapeBase_sockets.json")));
            Check(layout != null && layout.coordinateSystem == "Unity" && layout.berths != null &&
                layout.berths.Length == 3 && new HashSet<string>(layout.berths.Select(b => b.name)).SetEquals(Berths), "invalid berth manifest");
            Directory.CreateDirectory(Folder);
            AssetDatabase.Refresh();
            Material surface = Surface(source, false);
            Material terrain = Surface(source, true);
            var root = new GameObject("UT_GreycapeBase");
            try {
                foreach (var s in layout.berths) {
                    Check(s.position != null && s.position.Length == 3 && s.position.All(Finite) &&
                        Mathf.Abs(s.position[1]) < .05f && Finite(s.yaw), "invalid waterline transform for " + s.name);
                    var socket = new GameObject(s.name).transform;
                    socket.SetParent(root.transform, false);
                    socket.localPosition = new Vector3(s.position[0], s.position[1], s.position[2]);
                    socket.localRotation = Quaternion.Euler(0f, s.yaw, 0f);
                }
                var colliders = new GameObject("Collisions").transform;
                colliders.SetParent(root.transform, false);
                var collisionParts = new List<CombineInstance>();
                var lods = new LOD[3];
                float[] thresholds = { .12f, .035f, .001f };
                for (int index = 0; index < lods.Length; index++) {
                    string file = "GreycapeBase_LOD" + index + ".fbx";
                    Import(source, file);
                    var model = ShoreStationBuilder.InstantiateLod(Folder + "/" + file, root.transform, index);
                    foreach (var t in model.GetComponentsInChildren<Transform>(true).Where(x => Berths.Contains(x.name)).ToArray()) {
                        var authored = root.transform.Find(t.name);
                        Check(Vector3.Distance(t.position, authored.position) < .2f, "FBX anchor and manifest disagree at " + t.name);
                        Object.DestroyImmediate(t.gameObject);
                    }
                    var renderers = model.GetComponentsInChildren<MeshRenderer>(true);
                    Check(renderers.Length > 0, "no renderers in " + file);
                    foreach (var renderer in renderers) {
                        var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                        var material = renderer.name.StartsWith(TerrainPrefix, StringComparison.OrdinalIgnoreCase) ? terrain : surface;
                        renderer.sharedMaterials = Enumerable.Repeat(material, mesh.subMeshCount).ToArray();
                        if (index == 1) {
                            for (int sub = 0; sub < mesh.subMeshCount; sub++)
                                collisionParts.Add(new CombineInstance { mesh = mesh, subMeshIndex = sub,
                                    transform = root.transform.worldToLocalMatrix * renderer.localToWorldMatrix });
                        }
                    }
                    lods[index] = new LOD(thresholds[index], renderers);
                }
                var group = root.AddComponent<LODGroup>();
                group.SetLODs(lods);
                group.RecalculateBounds();
                const string hullPath = Folder + "/GreycapeCollision.asset";
                var hull = AssetDatabase.LoadAssetAtPath<Mesh>(hullPath);
                if (!hull) {
                    hull = new Mesh { name = "GreycapeCollision" };
                    AssetDatabase.CreateAsset(hull, hullPath);
                }
                hull.Clear();
                hull.indexFormat = IndexFormat.UInt32;
                hull.CombineMeshes(collisionParts.ToArray(), true, true);
                hull.RecalculateBounds();
                EditorUtility.SetDirty(hull);
                colliders.gameObject.AddComponent<MeshCollider>().sharedMesh = hull;
                Validate(root);
                Check(PrefabUtility.SaveAsPrefabAsset(root, Prefab), "could not save prefab");
                AssetDatabase.SaveAssets();
                Debug.Log("[Undertow] BUILD STEP DONE: Greycape with three berths and three LODs");
            } finally { Object.DestroyImmediate(root); }
        }

        private static bool Finite(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }

        private static void Validate(GameObject go)
        {
            Check(go, "missing prefab " + Prefab);
            foreach (var name in Berths) Check(go.transform.Find(name), "missing " + name);
            foreach (var pair in Berths) foreach (var other in Berths)
                if (pair != other) Check(Vector3.Distance(go.transform.Find(pair).localPosition, go.transform.Find(other).localPosition) > 1f, "coincident berths");
            var group = go.GetComponent<LODGroup>();
            Check(group && group.lodCount == 3, "expected three LODs");
            long prev = long.MaxValue;
            foreach (var lod in group.GetLODs()) {
                long tris = 0;
                int terrainCount = 0;
                foreach (var renderer in lod.renderers) {
                    Mesh mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                    Check(mesh && mesh.HasVertexAttribute(VertexAttribute.TexCoord0) && mesh.HasVertexAttribute(VertexAttribute.Normal), "missing UVs or normals");
                    bool terrain = renderer.name.StartsWith(TerrainPrefix, StringComparison.OrdinalIgnoreCase);
                    if (terrain) terrainCount++;
                    string expected = terrain ? TerrainAlbedo : "GreycapeBase_albedo";
                    Check(renderer.sharedMaterials.All(m => m && m.GetTexture("_BaseMap") &&
                        m.GetTexture("_BaseMap").name == expected), "incorrect albedo on " + renderer.name);
                    if (terrain) {
                        var material = renderer.sharedMaterial;
                        var texture = material.GetTexture("_BaseMap");
                        Check(texture.mipmapCount > 1 && texture.filterMode == FilterMode.Trilinear, "terrain texture filtering");
                        Check(!material.GetTexture("_BumpMap") || (mesh.HasVertexAttribute(VertexAttribute.Tangent) &&
                            material.IsKeywordEnabled("_NORMALMAP")), "terrain normal mapping");
                    }
                    for (int i = 0; i < mesh.subMeshCount; ++i) tris += mesh.GetIndexCount(i) / 3;
                }
                Check(terrainCount > 0 && terrainCount < lod.renderers.Length, "terrain and facility must have independent renderers in each LOD");
                Check(tris > 0 && tris < prev, "expected decreasing non-empty LOD triangle counts, got " + tris);
                prev = tris;
                Debug.Log("[Undertow] Greycape LOD triangles " + tris);
            }
            Check(go.GetComponentsInChildren<MeshCollider>(true).Length > 0, "missing static site colliders");
        }

        public static void Verify()
        {
            var bundle = AssetBundle.LoadFromFile(Argument("-utPack"));
            Check(bundle, "could not reopen content pack");
            try {
                Validate(bundle.LoadAsset<GameObject>(Prefab.ToLowerInvariant()));
                Debug.Log("[Undertow] BUILD STEP DONE: packaged Greycape, all berths, LODs and materials verified");
            } finally { bundle.Unload(true); }
        }
    }
}
