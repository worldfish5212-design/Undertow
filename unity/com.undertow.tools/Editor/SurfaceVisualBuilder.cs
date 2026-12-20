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
    // Import the original surface art. These prefabs contain geometry, materials and visual anchors only.
    public static class SurfaceVisualBuilder
    {
        private const string Root = "Assets/Blueprinter/Mods/Undertow/SurfaceVisuals";
        private static readonly string[] ShipIds = { "ut_fathom", "ut_dynamos" };
        private const string BridgeR3Marker="Anchor_DynamoBridgeR3";
        [Serializable] private class Catalogue { public Ship[] ships; }
        [Serializable] private class Ship { public string id; public Level[] lods; public Extent bounds; public Socket[] sockets; public Finish[] materials; public Profile signed_profile; }
        [Serializable] private class Profile { public string concept,generator; public Socket[] points; }
        [Serializable] private class Level { public string node; public int tris; }
        [Serializable] private class Extent { public float[] min, max; }
        [Serializable] private class Socket { public string name; public float[] position; }
        [Serializable] private class Finish { public string name; public float[] rgba; public float metallic, smoothness; public bool atlas, alphaClip, transparent, doubleSided; }

        private static string Arg(string key)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, key);
            if (i < 0 || i + 1 >= args.Length) throw new ArgumentException("Missing " + key);
            return args[i + 1];
        }

        private static void Require(bool valid, string message)
        {
            if (!valid) throw new InvalidDataException(message);
        }

        private static Vector3 Position(float[] coordinates)
        {
            Require(coordinates != null && coordinates.Length == 3 && coordinates.All(v => !float.IsNaN(v) && !float.IsInfinity(v)),
                "Invalid Unity-local position in surface art manifest");
            return new Vector3(coordinates[0], coordinates[1], coordinates[2]);
        }

        private static bool HasSignedBridgeR3(Ship ship)
        {
            var p=ship.signed_profile;
            if (ship.id!="ut_dynamos" || p==null || p.concept!="art/surface/concepts/r3/dynamo_s_r3_three_view.png") return false;
            Require(p.generator=="art/surface/concepts/r3/tools/gen_dynamo_s_r3.js" && p.points!=null &&
                new[]{"C_crown_top_aft_port","C_crown_top_aft_stbd","D_tail_tip_port","D_tail_tip_stbd"}
                .All(key=>p.points.Count(q=>q!=null && q.name==key && q.position!=null && q.position.Length==3)==1),
                "Dynamo-S R3 profile is missing its signed crown or tail");
            return true;
        }

        private static Ship[] Read(string path)
        {
            var data = JsonUtility.FromJson<Catalogue>(File.ReadAllText(path));
            Require(data != null && data.ships != null && data.ships.Length == 2 &&
                new HashSet<string>(data.ships.Select(s => s.id)).SetEquals(ShipIds), "Expected the signed Fathom and Dynamo-S models");
            foreach (var ship in data.ships)
            {
                Require(ship.lods != null && ship.lods.Length == 3 && ship.lods.All(l => l != null && !string.IsNullOrEmpty(l.node) && l.tris > 0)
                    && ship.lods.Select(l => l.node).Distinct().Count() == 3 && ship.lods[0].tris > ship.lods[1].tris && ship.lods[1].tris > ship.lods[2].tris,
                    ship.id + " needs three distinct LODs with decreasing triangle counts");
                Require(ship.materials != null && ship.materials.Length > 0 && ship.materials.Any(m => m.atlas) &&
                    ship.materials.Select(m => m.name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == ship.materials.Length, ship.id + " has invalid material identities");
                foreach (var finish in ship.materials)
                    Require(!string.IsNullOrEmpty(finish.name) && finish.name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && finish.rgba != null &&
                        finish.rgba.Length == 4 && finish.rgba.All(v => v >= 0f && v <= 1f), ship.id + " has invalid material " + finish.name);
                Require(ship.sockets != null && ship.sockets.Select(s => s.name).Distinct().Count() == ship.sockets.Length, ship.id + " has duplicate or missing sockets");
                var required = new List<string> { "Anchor_Bow", "Anchor_Stern", "Anchor_DeckLanding", "Anchor_HangarDoor", "Anchor_MainGun" };
                for (int i = 1; i <= (ship.id == ShipIds[0] ? 2 : 4); i++) required.Add("Anchor_CIWS_" + i.ToString("00"));
                Require(!required.Except(ship.sockets.Select(s => s.name)).Any(), ship.id + " missing an exterior registration anchor");
                Require(ship.bounds != null, ship.id + " missing visual bounds");
                var size = Position(ship.bounds.max) - Position(ship.bounds.min);
                Require(size.x > 0f && size.y > 0f && size.z > size.x && size.z > size.y, ship.id + " needs a full hull along Z");
                Require(Position(ship.sockets.First(s => s.name == "Anchor_Bow").position).z >
                    Position(ship.sockets.First(s => s.name == "Anchor_Stern").position).z, ship.id + " bow must face +Z");
            }
            return data.ships;
        }

        private static void Folder(string path)
        {
            if (!AssetDatabase.IsValidFolder(path)) AssetDatabase.CreateFolder(path.Substring(0, path.LastIndexOf('/')), Path.GetFileName(path));
        }

        private static void Copy(string source, string dest)
        {
            if (File.Exists(dest) && File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(dest))) return;
            File.Copy(source, dest, true);
            AssetDatabase.ImportAsset(dest, ImportAssetOptions.ForceSynchronousImport);
        }

        private static Texture2D Texture(string source, string dest, bool srgb)
        {
            Copy(source, dest);
            var importer = (TextureImporter)AssetImporter.GetAtPath(dest);
            int width, height;
            importer.GetSourceTextureWidthAndHeight(out width, out height);
            int size = Mathf.NextPowerOfTwo(Mathf.Max(width, height));
            var desktop = importer.GetPlatformTextureSettings("Standalone");
            if (importer.sRGBTexture != srgb || importer.maxTextureSize != size || importer.alphaIsTransparency ||
                importer.textureCompression != TextureImporterCompression.CompressedHQ || !desktop.overridden || desktop.maxTextureSize != size ||
                desktop.format != TextureImporterFormat.BC7)
            {
                importer.sRGBTexture = srgb;
                importer.maxTextureSize = size;
                importer.alphaIsTransparency = false;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                desktop.overridden = true;
                desktop.maxTextureSize = size;
                desktop.format = TextureImporterFormat.BC7;
                importer.SetPlatformTextureSettings(desktop);
                importer.SaveAndReimport();
            }
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(dest);
            Require(texture, "Could not import " + dest);
            return texture;
        }

        private static Material MaterialFor(string folder, Finish finish, Shader shader, Texture2D colour, Texture2D mask)
        {
            string path = folder + "/Materials/" + finish.name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!mat)
            {
                mat = new Material(shader) { name = finish.name };
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.shader = shader;
            mat.SetColor("_BaseColor", new Color(finish.rgba[0], finish.rgba[1], finish.rgba[2], finish.rgba[3]));
            mat.SetTexture("_BaseMap", finish.atlas ? colour : null);
            mat.SetTexture("_MetallicGlossMap", finish.atlas ? mask : null);
            mat.SetFloat("_WorkflowMode", 1f);
            mat.SetFloat("_Metallic", finish.atlas ? 1f : finish.metallic);
            mat.SetFloat("_Smoothness", finish.atlas ? 1f : finish.smoothness);
            if (finish.atlas) mat.EnableKeyword("_METALLICSPECGLOSSMAP"); else mat.DisableKeyword("_METALLICSPECGLOSSMAP");
            mat.SetFloat("_Cull", (float)(finish.doubleSided ? CullMode.Off : CullMode.Back));
            mat.SetFloat("_AlphaClip", finish.alphaClip ? 1 : 0);
            if (finish.alphaClip) mat.EnableKeyword("_ALPHATEST_ON"); else mat.DisableKeyword("_ALPHATEST_ON");
            mat.SetFloat("_Surface", finish.transparent ? 1 : 0);
            mat.SetFloat("_SrcBlend", (float)(finish.transparent ? BlendMode.SrcAlpha : BlendMode.One));
            mat.SetFloat("_DstBlend", (float)(finish.transparent ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
            mat.SetFloat("_ZWrite", finish.transparent ? 0 : 1);
            if (finish.transparent) mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); else mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetOverrideTag("RenderType", finish.transparent ? "Transparent" : finish.alphaClip ? "TransparentCutout" : "Opaque");
            mat.renderQueue = (int)(finish.transparent ? RenderQueue.Transparent : finish.alphaClip ? RenderQueue.AlphaTest : RenderQueue.Geometry);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static int LevelOf(Renderer renderer, Ship ship)
        {
            for (var t = renderer.transform; t != null; t = t.parent)
                for (int i = 0; i < ship.lods.Length; i++)
                    if (t.name == ship.lods[i].node) return i;
            throw new InvalidDataException(ship.id + " unassigned surface renderer " + renderer.name);
        }

        private static void BuildOne(Ship ship, string exports, Shader shader)
        {
            string folder = Root + "/" + ship.id;
            Folder(folder);
            Folder(folder + "/Materials");
            string dest = folder + "/" + ship.id;
            string source = Path.Combine(exports, ship.id, ship.id);
            var colour = Texture(source + "_albedo.png", dest + "_albedo.png", true);
            var mask = Texture(source + "_mask.png", dest + "_mask.png", false);
            var materials = ship.materials.ToDictionary(m => m.name, m => MaterialFor(folder, m, shader, colour, mask));
            string fbx = dest + ".fbx";
            Copy(source + ".fbx", fbx);
            var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
            if (!importer.preserveHierarchy || importer.materialImportMode != ModelImporterMaterialImportMode.ImportStandard ||
                importer.materialName != ModelImporterMaterialName.BasedOnMaterialName || importer.materialLocation != ModelImporterMaterialLocation.InPrefab ||
                importer.importAnimation || importer.addCollider)
            {
                importer.preserveHierarchy = true;
                importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                importer.materialName = ModelImporterMaterialName.BasedOnMaterialName;
                importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
                importer.importAnimation = false;
                importer.addCollider = false;
                importer.SaveAndReimport();
            }
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
            Require(model, "Could not import " + fbx);
            var go = new GameObject(ship.id);
            try
            {
                var geometry = Object.Instantiate(model, go.transform, false);
                geometry.name = "Geometry";
                foreach (var group in go.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(group);
                var levels = new[] { new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };
                foreach (var renderer in go.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var original = renderer.sharedMaterials;
                    for (int i = 0; i < original.Length; i++)
                    {
                        Require(original[i] && materials.ContainsKey(original[i].name), ship.id + " undeclared FBX material on " + renderer.name +
                            ": " + (original[i] ? original[i].name : "<empty>"));
                        original[i] = materials[original[i].name];
                    }
                    renderer.sharedMaterials = original;
                    renderer.enabled = true;
                    levels[LevelOf(renderer, ship)].Add(renderer);
                }
                var lod = go.AddComponent<LODGroup>();
                if(HasSignedBridgeR3(ship)) new GameObject(BridgeR3Marker).transform.SetParent(go.transform,false);
                lod.SetLODs(new[] { new LOD(.15f, levels[0].ToArray()), new LOD(.045f, levels[1].ToArray()), new LOD(.0001f, levels[2].ToArray()) });
                lod.RecalculateBounds();
                VerifyShip(go, ship);
                Require(PrefabUtility.SaveAsPrefabAsset(go, dest + ".prefab"), "Could not save " + dest);
            }
            finally { Object.DestroyImmediate(go); }
        }

        private static void VerifyShip(GameObject go, Ship ship)
        {
            string id = ship.id;
            Require(go && go.name == id && go.GetComponentsInChildren<Collider>(true).Length == 0 &&
                go.GetComponentsInChildren<Rigidbody>(true).Length == 0 && go.GetComponentsInChildren<MonoBehaviour>(true).Length == 0 &&
                go.GetComponentsInChildren<LODGroup>(true).Length == 1 && go.GetComponent<LODGroup>(), id + " invalid cosmetic hierarchy");
            var levels = go.GetComponent<LODGroup>().GetLODs();
            Require(levels.Length == 3, id + " needs three LODs");
            var finishes = ship.materials.ToDictionary(m => m.name);
            var seenMaterials = new HashSet<string>();
            var seen = new HashSet<Renderer>();
            var counts = new int[3];
            Bounds hull = default(Bounds);
            bool hasHull = false;
            for (int i = 0; i < levels.Length; i++)
            {
                foreach (var renderer in levels[i].renderers)
                {
                    Require(renderer && renderer.enabled && seen.Add(renderer) && LevelOf(renderer, ship) == i, id + " duplicate or missing LOD renderer");
                    var filter = renderer.GetComponent<MeshFilter>();
                    Mesh mesh = filter ? filter.sharedMesh : null;
                    Require(mesh && mesh.vertexCount > 2 && mesh.HasVertexAttribute(VertexAttribute.TexCoord0) &&
                        mesh.HasVertexAttribute(VertexAttribute.Normal) && mesh.subMeshCount == renderer.sharedMaterials.Length, id + " invalid UVs, normals or submeshes on " + renderer.name);
                    for (int sub = 0; sub < mesh.subMeshCount; sub++)
                    {
                        Require(mesh.GetTopology(sub) == MeshTopology.Triangles && mesh.GetIndexCount(sub) > 0, id + " invalid submesh on " + renderer.name);
                        counts[i] += checked((int)mesh.GetIndexCount(sub) / 3);
                    }
                    var relative = go.transform.worldToLocalMatrix * renderer.localToWorldMatrix;
                    if (i == 0)
                        for (int c = 0; c < 8; c++)
                        {
                            Bounds b = mesh.bounds;
                            var corner = new Vector3((c & 1) == 0 ? b.min.x : b.max.x, (c & 2) == 0 ? b.min.y : b.max.y, (c & 4) == 0 ? b.min.z : b.max.z);
                            var point = relative.MultiplyPoint3x4(corner);
                            if (hasHull) hull.Encapsulate(point); else { hull = new Bounds(point, Vector3.zero); hasHull = true; }
                        }
                    foreach (var mat in renderer.sharedMaterials)
                    {
                        Require(mat && mat.shader && finishes.ContainsKey(mat.name), id + " missing material on " + renderer.name);
                        var finish = finishes[mat.name];
                        var rgba = mat.GetColor("_BaseColor");
                        for (int channel = 0; channel < 4; channel++) Require(Mathf.Abs(rgba[channel] - finish.rgba[channel]) < .002f, id + " changed tint on " + mat.name);
                        if (finish.atlas)
                            Require(mat.GetTexture("_BaseMap") && mat.GetTexture("_BaseMap").name == id + "_albedo" &&
                                mat.GetTexture("_MetallicGlossMap") && mat.GetTexture("_MetallicGlossMap").name == id + "_mask" && mat.IsKeywordEnabled("_METALLICSPECGLOSSMAP"),
                                id + " lost an atlas reference on " + mat.name);
                        else
                            Require(Mathf.Abs(mat.GetFloat("_Metallic") - finish.metallic) < .001f &&
                                Mathf.Abs(mat.GetFloat("_Smoothness") - finish.smoothness) < .001f, id + " changed original finish on " + mat.name);
                        seenMaterials.Add(mat.name);
                    }
                }
                Require(counts[i] == ship.lods[i].tris, id + " LOD" + i + " tris " + counts[i] + " (export " + ship.lods[i].tris + ")");
            }
            Require(seen.Count == go.GetComponentsInChildren<Renderer>(true).Length && seenMaterials.SetEquals(finishes.Keys), id + " has orphan geometry or unused authored materials");
            var fittings = new List<string> { "fit_slot324", "fit_tow_doors", "fit_lockers" };
            if (id == ShipIds[0]) fittings.Add("fit_vls_rdt22");
            else fittings.AddRange(new[] { "fit_vls_ashm300t", "fit_atr10" });
            foreach (string fitting in fittings)
                Require(levels[0].renderers.Count(r => r.name == ship.lods[0].node + "_" + fitting) == 1,
                    id + " missing or duplicated signed fitting group " + fitting);
            Require(Vector3.Distance(hull.min, Position(ship.bounds.min)) < .1f && Vector3.Distance(hull.max, Position(ship.bounds.max)) < .1f,
                id + " Unity visual bounds differ from export: " + hull.min + " .. " + hull.max);
            var nodes = go.GetComponentsInChildren<Transform>(true).ToLookup(t => t.name);
            Require(nodes[BridgeR3Marker].Count()==(HasSignedBridgeR3(ship)?1:0), id+" signed bridge revision marker disagrees with manifest");
            foreach (var socket in ship.sockets)
            {
                var matches = nodes[socket.name].ToArray();
                Require(matches.Length == 1, id + " missing or duplicate " + socket.name);
                Vector3 pos = go.transform.InverseTransformPoint(matches[0].position);
                Require(Vector3.Distance(pos, Position(socket.position)) < .035f, id + " displaced " + socket.name + " at " + pos + " expected " + Position(socket.position));
            }
            Debug.Log("[Undertow] surface " + id + " tris " + string.Join("/", counts) + ", " + seen.Count + " renderers, " + seenMaterials.Count +
                " materials, " + ship.sockets.Length + " anchors, Unity root bounds " + hull.min + ".." + hull.max);
        }

        public static void Build()
        {
            string manifest = Arg("-utSurfaceCatalogue");
            var ships = Read(manifest);
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(lit, "No URP Lit shader");
            Folder(Root);
            foreach (var ship in ships) BuildOne(ship, Path.GetDirectoryName(manifest), lit);
            AssetDatabase.SaveAssets();
            Debug.Log("[Undertow] BUILD STEP DONE: two signed surface hull prefabs");
        }

        public static void VerifyBundle()
        {
            var ships = Read(Arg("-utSurfaceCatalogue"));
            var bundle = AssetBundle.LoadFromFile(Arg("-utPack"));
            Require(bundle, "Cannot reopen the surface content pack");
            try
            {
                string prefix = Root.ToLowerInvariant() + "/";
                var paths = bundle.GetAllAssetNames().Where(p => p.StartsWith(prefix, StringComparison.Ordinal) && p.EndsWith(".prefab", StringComparison.Ordinal)).ToArray();
                var intact = ships.Select(s => prefix + s.id + "/" + s.id + ".prefab").ToArray();
                var broken = ships.Select(s => prefix + s.id + "/" + s.id + "_sections.prefab");
                var addresses = new HashSet<string>(paths);
                Require(addresses.SetEquals(intact) || addresses.SetEquals(intact.Concat(broken)),
                    "The packaged surface prefab addresses differ from the catalogue");
                var hulls = ships.Select(ship => bundle.LoadAsset<GameObject>(prefix + ship.id + "/" + ship.id + ".prefab")).ToArray();
                for (int i = 0; i < ships.Length; i++) VerifyShip(hulls[i], ships[i]);
            }
            finally { bundle.Unload(true); }
            Debug.Log("[Undertow] BUILD STEP DONE: reloaded and verified both surface hulls from .nobp");
        }
    }
}
