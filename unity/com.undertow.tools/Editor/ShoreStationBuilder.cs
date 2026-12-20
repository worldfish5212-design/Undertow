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
    public static class ShoreStationBuilder
    {
        private static readonly string[] Keys = { "UT_VlfStation", "UT_ArrayTerminal" };
        private const string Facilities = "Assets/Blueprinter/Mods/Undertow/Facilities/";
        private static string Folder(string key) { return Facilities + key.ToLowerInvariant(); }
        private static string Prefab(string key) { return Folder(key) + "/" + key.ToLowerInvariant() + ".prefab"; }

        private static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            if (i < 0 || i+1 >= args.Length) throw new ArgumentException(name);
            return args[i+1];
        }

        private static string Import(string source, string folder, string file)
        {
            string path = folder + "/" + file;
            File.Copy(Path.Combine(source, file), path, true);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return path;
        }

        private static Texture2D Texture(string source, string key, string suffix, bool normal)
        {
            string path = Import(source, Folder(key), key + suffix + ".png");
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = !normal;
            importer.mipmapEnabled = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 4;
            importer.maxTextureSize = 4096;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static Material Surface(string source, string key)
        {
            string path = Folder(key) + "/" + key + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!mat)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (!shader) throw new InvalidDataException("URP Lit is unavailable");
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetTexture("_BaseMap", Texture(source, key, "_albedo", false));
            var normal = File.Exists(Path.Combine(source, key+"_normal.png")) ? Texture(source,key,"_normal",true) : null;
            mat.SetTexture("_BumpMap", normal);
            if (normal) mat.EnableKeyword("_NORMALMAP"); else mat.DisableKeyword("_NORMALMAP");
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Metallic", 0f);
            mat.SetFloat("_Smoothness", .18f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // Both the port and the new stations import Blender normals and keep matching local pivots at each LOD.
        internal static GameObject InstantiateLod(string importedPath, Transform parent, int lod)
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(importedPath);
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.importAnimation = false;
            importer.addCollider = false;
            importer.preserveHierarchy = true;
            importer.SaveAndReimport();
            var model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(importedPath), parent, false);
            model.name = "LOD" + lod;
            foreach (var nested in model.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(nested);
            return model;
        }

        public static void BuildStations()
        {
            string source = Arg("-utStationArt");
            foreach (string key in Keys)
            {
                string folder = Folder(key);
                Directory.CreateDirectory(folder);
                AssetDatabase.Refresh();
                var root = new GameObject(key);
                try
                {
                    var surface = Surface(source, key);
                    var parts = new List<CombineInstance>();
                    var lods = new LOD[3];
                    float[] thresholds = { .12f, .035f, .001f };
                    for (int lod = 0; lod < lods.Length; lod++)
                    {
                        string path = Import(source,folder,key+"_LOD"+lod+".fbx");
                        var instance = InstantiateLod(path,root.transform,lod);
                        var renderers = instance.GetComponentsInChildren<MeshRenderer>(true);
                        foreach (var renderer in renderers)
                        {
                            var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                            renderer.sharedMaterials = Enumerable.Repeat(surface, mesh.subMeshCount).ToArray();
                            if (lod != 1) continue;
                            for (int s=0;s<mesh.subMeshCount;s++) parts.Add(new CombineInstance {
                                mesh=mesh, subMeshIndex=s, transform=root.transform.worldToLocalMatrix*renderer.localToWorldMatrix
                            });
                        }
                        lods[lod]=new LOD(thresholds[lod],renderers);
                    }
                    var group=root.AddComponent<LODGroup>();
                    group.SetLODs(lods);
                    group.RecalculateBounds();
                    string meshPath=folder+"/"+key+"_Collision.asset";
                    var collision=AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                    if (!collision) { collision=new Mesh { name=key+"_Collision" }; AssetDatabase.CreateAsset(collision,meshPath); }
                    collision.Clear();
                    collision.indexFormat=IndexFormat.UInt32;
                    collision.CombineMeshes(parts.ToArray(),true,true);
                    collision.RecalculateBounds();
                    EditorUtility.SetDirty(collision);
                    var child=new GameObject("Collisions");
                    child.transform.SetParent(root.transform,false);
                    child.AddComponent<MeshCollider>().sharedMesh=collision;
                    Validate(root,key);
                    if (!PrefabUtility.SaveAsPrefabAsset(root,Prefab(key))) throw new IOException("Could not save "+key);
                    AssetDatabase.SaveAssets();
                }
                finally { Object.DestroyImmediate(root); }
            }
            Debug.Log("[Undertow] BUILD STEP DONE: both coastal stations imported");
        }

        private static void Validate(GameObject root, string key)
        {
            if (!root) throw new InvalidDataException("Missing "+key);
            var group=root.GetComponent<LODGroup>();
            var child=root.transform.Find("Collisions");
            var collider=child ? child.GetComponent<MeshCollider>() : null;
            if (!group || group.lodCount!=3 || !collider || !collider.sharedMesh || collider.convex ||
                collider.sharedMesh.bounds.size.sqrMagnitude < 1f) throw new InvalidDataException(key+" collider or LODGroup");
            long previous=long.MaxValue;
            foreach (var lod in group.GetLODs())
            {
                long triangles=0;
                foreach (var renderer in lod.renderers)
                {
                    var mesh=renderer.GetComponent<MeshFilter>().sharedMesh;
                    if (!mesh || !mesh.HasVertexAttribute(VertexAttribute.TexCoord0) || !mesh.HasVertexAttribute(VertexAttribute.Normal) ||
                        renderer.sharedMaterials.Length!=mesh.subMeshCount || !renderer.sharedMaterials.All(m =>
                            m && m.GetTexture("_BaseMap") && m.GetTexture("_BaseMap").name==key+"_albedo"))
                        throw new InvalidDataException(key+" invalid geometry or surface on "+renderer.name);
                    for (int s=0;s<mesh.subMeshCount;s++) triangles+=mesh.GetIndexCount(s)/3;
                }
                if (triangles<=0 || triangles>=previous) throw new InvalidDataException(key+" LOD triangle count "+triangles);
                Debug.Log("[Undertow] "+key+" LOD triangles "+triangles);
                previous=triangles;
            }
        }

        public static void VerifyStations()
        {
            var bundle=AssetBundle.LoadFromFile(Arg("-utPack"));
            if (!bundle) throw new IOException("Could not load the station content bundle");
            try { foreach (string key in Keys) Validate(bundle.LoadAsset<GameObject>(Prefab(key).ToLowerInvariant()),key); }
            finally { bundle.Unload(true); }
            Debug.Log("[Undertow] BUILD STEP DONE: packaged coastal station prefabs, surfaces, LODs and colliders verified");
        }
    }
}
