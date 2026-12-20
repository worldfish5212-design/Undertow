using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Blueprinter;
using UnityEditor;
using UnityEngine;

namespace Undertow.Tools
{
    /// <summary>
    /// Builds a submarine's own unit for the Blueprinter content pack from the art pipeline's output:
    ///
    ///   -executeMethod Undertow.Tools.SubmarinePrefabBuilder.Build -utDesign &lt;art/x/design.json&gt; -utArt &lt;art/x/out&gt; [-utMod Undertow]
    ///
    /// Reads design.json (the "unit" block) and &lt;Name&gt;_meta.json, &lt;Name&gt;.fbx, &lt;Name&gt;_LOD1.fbx, &lt;Name&gt;_LOD2.fbx and
    /// &lt;Name&gt;_Colliders.fbx from the art folder, and writes Assets/Blueprinter/Mods/&lt;mod&gt;/&lt;Name&gt;/ anew on every run:
    /// the model files, one material per colour, the collision meshes, &lt;key&gt;.prefab and &lt;key&gt;.asset (the ShipDefinition
    /// that Blueprinter's mod builder lists for the game's encyclopedia).
    ///
    /// The prefab starts as a copy of a stock ship (the "donor": its Ship, network, AI, wake and sound set-up is what the
    /// game expects) and is rebuilt around the boat's own hull: four hull parts with their own convex colliders - bow,
    /// mid (the root), stern (with the propulsion) and sail - in place of the donor's ten, no weapons, no lights, the
    /// boat's own model with two lower levels of detail.
    ///
    /// Numbers: the parts share out the DONOR's total mass, displacement and thrust in proportion to their volume.
    /// Undertow.Core scales those totals to the class's own figures when it takes the unit over at load time
    /// (UnitFactory.ApplyHull), exactly as it does for a hull cloned at run time, so the class table in the plugin stays
    /// the one place where a boat's physics are set.
    /// </summary>
    public static class SubmarinePrefabBuilder
    {
        // ---------------------------------------------------------------- input files
        [Serializable] private class Design { public string name; public DesignData data; public DesignUnit unit; }
        [Serializable] private class DesignData { public float displacementTonnes; public float submergedKnots, maxKnots; public float reserveBuoyancy; }
        [Serializable]
        private class DesignUnit
        {
            public string key, displayName, code, donor, description;
            public float priceMillions, originAboveKeel, spawnAboveSea;
        }
        [Serializable]
        private class Meta
        {
            public string name;
            public float length, radius, axisAboveKeel, deckAboveKeel, sailTopAboveKeel;
            /// <summary>Faceted hulls only (0 for a round hull): overall beam, and the draft with blown tanks as on the sheet.</summary>
            public float beam, surfacedDraft;
            public MetaPart[] parts;
            public MetaCollider[] colliders;
            public MetaMaterial[] materials;
            /// <summary>The meshes carry texture coordinates (the texture stage): tangents can be worked out.</summary>
            public bool uv;
        }
        [Serializable] private class MetaPart { public string name; public float[] pivot; public float mastTravel; }
        [Serializable] private class MetaCollider { public string name; }
        [Serializable]
        private class MetaMaterial
        {
            public string name; public float[] linear; public float smoothness, metallic;
            /// <summary>Maps of its own (files in the folder "textures" of the art output), each may be empty: then a one-colour map is made.</summary>
            public string baseMap, metalMap, normalMap;
            /// <summary>The maps repeat along u only (the frame strips of the panels: across the strip they run from the edge to the tiles).</summary>
            public bool clampV;
        }

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly StringBuilder Report = new StringBuilder();

        private static string Arg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        private static void Note(string s)
        {
            Report.Append(s).Append('\n');
            Debug.Log("[Undertow] " + s);
        }

        public static void Build()
        {
            try
            {
                var paths = Arg("-utDesigns");
                if (paths == null) Run(Arg("-utDesign"), Arg("-utArt"));
                else foreach (string path in paths.Split('|'))
                    Run(path, Path.Combine(Path.GetDirectoryName(path), "out"));
            }
            catch (Exception ex)
            {
                Debug.LogError("[Undertow] BUILD FAILED: " + ex);
                if (Application.isBatchMode) EditorApplication.Exit(2);
            }
        }

        private static void Run(string designPath, string art)
        {
            string mod = Arg("-utMod") ?? "Undertow";
            if (string.IsNullOrEmpty(designPath) || !File.Exists(designPath)) throw new FileNotFoundException("no design file: " + designPath);
            Design design = JsonUtility.FromJson<Design>(File.ReadAllText(designPath));
            if (design == null || design.unit == null || string.IsNullOrEmpty(design.unit.key)) throw new InvalidDataException(designPath + " has no \"unit\" block with a key");
            string metaPath = Path.Combine(art, design.name + "_meta.json");
            if (!File.Exists(metaPath)) throw new FileNotFoundException("no model metadata (run the art script first): " + metaPath);
            Meta meta = JsonUtility.FromJson<Meta>(File.ReadAllText(metaPath));
            DesignUnit unit = design.unit;
            float originUp = unit.originAboveKeel;
            Report.Length = 0;

            // ---- folders: the unit's folder is written anew
            string modRoot = BlueprinterSettings.ModRootFolder + "/" + mod;
            string unitRoot = modRoot + "/" + design.name;
            if (AssetDatabase.IsValidFolder(unitRoot)) AssetDatabase.DeleteAsset(unitRoot);
            string models = unitRoot + "/Models", mats = unitRoot + "/Materials", cols = unitRoot + "/Colliders";
            foreach (string f in new[] { modRoot, unitRoot, models, mats, cols }) BlueprinterAssets.EnsureFolder(f);
            if (!File.Exists(BlueprinterAssets.ToAbsolutePath(modRoot + "/" + BlueprinterSettings.ModInfoFileName))) ModInfo.Save(mod, mod, "0.1.0");

            // ---- donor
            string donorPrefabPath = BlueprinterSettings.GameAssetRootFolder + "/GameObject/" + unit.donor + BlueprinterSettings.PlaceholderSuffix + ".prefab";
            string donorDefPath = BlueprinterSettings.GameAssetRootFolder + "/MonoBehaviour/" + unit.donor + BlueprinterSettings.PlaceholderSuffix + ".asset";
            GameObject donorPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(donorPrefabPath);
            ScriptableObject donorDef = AssetDatabase.LoadAssetAtPath<ScriptableObject>(donorDefPath);
            if (donorPrefab == null || donorDef == null) throw new FileNotFoundException("donor '" + unit.donor + "' not found among the imported game assets (" + donorPrefabPath + ")");

            // ---- model files
            string[] files = { design.name + ".fbx", design.name + "_LOD1.fbx", design.name + "_LOD2.fbx", design.name + "_Colliders.fbx" };
            foreach (string f in files)
            {
                string src = Path.Combine(art, f);
                if (!File.Exists(src)) throw new FileNotFoundException("missing model file: " + src);
                File.Copy(src, BlueprinterAssets.ToAbsolutePath(models + "/" + f), true);
            }
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // ---- materials: the donor hull's material (the game's hull shader and its settings) with one-colour maps
            Material template = HullMaterial(donorPrefab);
            if (template == null) throw new InvalidDataException("the donor has no hull material to start from");
            Dictionary<string, Material> materials = BuildMaterials(meta, template, mats, Path.Combine(art, "textures"));
            foreach (string f in files)
            {
                ModelImporter mi = (ModelImporter)AssetImporter.GetAtPath(models + "/" + f);
                bool collider = f.EndsWith("_Colliders.fbx", StringComparison.Ordinal);
                mi.importCameras = false;
                mi.importLights = false;
                mi.importAnimation = false;
                mi.animationType = ModelImporterAnimationType.None;
                mi.importBlendShapes = false;
                // The meshes have no texture coordinates yet (one-colour maps), and tangents worked out without them
                // are zero vectors: the hull shader then lights the model wrongly (seen in game: a flat light grey).
                // Without a tangent stream the shader gets the engine's default and the flat normal map works.
                // When the model is unwrapped for painted maps, this goes back to ModelImporterTangents.CalculateMikk.
                // (a model of the texture stage has texture coordinates on every mesh: tangents by the usual method)
                mi.importTangents = meta.uv ? ModelImporterTangents.CalculateMikk : ModelImporterTangents.None;
                // readable: the collision pieces are read to make meshes in each part's own frame, the visible models
                // once, to check their normals (they are closed again below)
                mi.isReadable = true;
                if (collider) mi.materialImportMode = ModelImporterMaterialImportMode.None;
                else
                {
                    mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                    mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
                    foreach (KeyValuePair<string, Material> m in materials)
                        mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), m.Key), m.Value);
                }
                mi.SaveAndReimport();
                if (collider) continue;
                int against, triangles;
                string worst = NormalsAgainstFaces(models + "/" + f, out against, out triangles);
                Note("normals of " + f + ": " + against + " of " + triangles + " triangles have their normals pointing against the face" + (worst.Length > 0 ? " (" + worst + ")" : ""));
                if (against * 10 > triangles)
                    throw new InvalidDataException(f + ": the normals of " + against + " of " + triangles + " triangles point into the model: it would be lit inside out (" + worst + ")");
                mi.isReadable = false;
                mi.SaveAndReimport();
            }

            // ---- the definition first (the prefab points at it), then the prefab, then the definition's link back
            string defPath = unitRoot + "/" + unit.key + ".asset";
            ScriptableObject def = UnityEngine.Object.Instantiate(donorDef);
            def.name = unit.key;
            AssetDatabase.CreateAsset(def, defPath);

            string prefabPath = unitRoot + "/" + unit.key + ".prefab";
            BatchBuild.CopyDonor(donorPrefabPath, prefabPath);
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                Rebuild(root, donorPrefab, design, meta, models, cols, def, originUp);
                bool ok;
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out ok);
                if (!ok) throw new IOException("could not save " + prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            SerializedObject d = new SerializedObject(def);
            Set(d, "jsonKey", unit.key);
            Set(d, "unitName", unit.displayName);
            Set(d, "code", unit.code);
            Set(d, "description", unit.description);
            Set(d, "length", meta.length);
            Set(d, "width", meta.beam > 0f ? meta.beam : meta.radius * 2f);
            Set(d, "height", meta.sailTopAboveKeel);
            Set(d, "value", unit.priceMillions);
            Set(d, "mass", design.data.displacementTonnes * 1000f);
            Set(d, "shipInfo.mass", design.data.displacementTonnes * 1000f);
            Set(d, "shipInfo.topSpeed", (design.data.submergedKnots > 0f ? design.data.submergedKnots : design.data.maxKnots) * 0.514444f);
            d.FindProperty("spawnOffset").vector3Value = new Vector3(0f, unit.spawnAboveSea, 0f);
            d.FindProperty("unitPrefab").objectReferenceValue = prefab;
            d.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(def);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            string reportPath = Path.Combine(Arg("-utReports") ?? art, design.name + "_prefab_report.txt");
            File.WriteAllText(reportPath, Report.ToString(), new UTF8Encoding(false));
            Debug.Log("[Undertow] BUILD STEP DONE: " + prefabPath + " and " + defPath + " written; report " + reportPath);
        }

        // ---------------------------------------------------------------- materials
        private static Material HullMaterial(GameObject donor)
        {
            // the material of the largest mesh that belongs to a hull part (the largest mesh of all is a strip of lamps)
            Material best = null;
            float largest = 0f;
            foreach (MeshRenderer mr in donor.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (Comp(mr.gameObject, "ShipPart") == null) continue;
                MeshFilter mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null || mr.sharedMaterial == null) continue;
                float size = mf.sharedMesh.bounds.size.magnitude;
                if (size > largest)
                {
                    largest = size;
                    best = mr.sharedMaterial;
                }
            }
            return best;
        }

        private static Texture2D Flat(string folder, string name, Color c, bool linear)
        {
            string path = folder + "/" + name + ".png";
            Texture2D t = new Texture2D(4, 4, TextureFormat.RGBA32, false, linear);
            Color[] px = new Color[16];
            for (int i = 0; i < px.Length; i++) px[i] = c;
            t.SetPixels(px);
            t.Apply();
            File.WriteAllBytes(BlueprinterAssets.ToAbsolutePath(path), t.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            TextureImporter ti = (TextureImporter)AssetImporter.GetAtPath(path);
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = !linear;
            ti.alphaSource = TextureImporterAlphaSource.FromInput;
            ti.alphaIsTransparency = false;
            ti.mipmapEnabled = false;
            ti.filterMode = FilterMode.Point;
            ti.wrapMode = TextureWrapMode.Repeat;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>
        /// A map the art stage made (art/tools/tile_maps.js), brought into the unit's folder. The paints are dark and
        /// their maps differ by a few steps only, so they are packed in the high-quality format: the plain one would
        /// turn the shades of the tiles into blocks of wrong colour.
        /// </summary>
        private static Texture2D Map(string folder, string source, string file, bool linear, bool clampV, Dictionary<string, Texture2D> done)
        {
            Texture2D have;
            if (done.TryGetValue(file, out have)) return have;
            string from = Path.Combine(source, file);
            if (!File.Exists(from)) throw new FileNotFoundException("missing map: " + from);
            string path = folder + "/" + file;
            File.Copy(from, BlueprinterAssets.ToAbsolutePath(path), true);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            TextureImporter ti = (TextureImporter)AssetImporter.GetAtPath(path);
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = !linear;
            ti.alphaSource = TextureImporterAlphaSource.FromInput;
            ti.alphaIsTransparency = false;
            ti.mipmapEnabled = true;
            ti.filterMode = FilterMode.Trilinear;
            ti.anisoLevel = 8;
            ti.wrapMode = TextureWrapMode.Repeat;
            if (clampV) ti.wrapModeV = TextureWrapMode.Clamp;          // a frame strip's map: along the strip it repeats, across it it must not
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
            ti.SaveAndReimport();
            have = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            done[file] = have;
            return have;
        }

        /// <summary>
        /// The game's hull shader takes everything from maps (seen on the stock corvette): _BaseColor albedo (sRGB),
        /// _BaseColor_Damage the burnt look with a low alpha, _Metallic metal in RGB and smoothness in alpha, _Normal and
        /// _Normal_Damage in the DXT5nm layout (x in alpha, y in green), _AO occlusion. Each plain colour of the model
        /// becomes a set of 4 x 4 one-colour maps, unless the art stage made maps for it (the tiled paints, the deck,
        /// the frames of the panels: base colour, metal and smoothness, normal).
        /// </summary>
        private static Dictionary<string, Material> BuildMaterials(Meta meta, Material template, string folder, string textures)
        {
            Dictionary<string, Texture2D> done = new Dictionary<string, Texture2D>();
            int own = 0;
            Texture2D normal = Flat(folder, "Flat_Normal", new Color(1f, 0.5f, 0.5f, 0.5f), true);
            Texture2D white = Flat(folder, "Flat_White", Color.white, true);
            Dictionary<string, Material> result = new Dictionary<string, Material>();
            foreach (MetaMaterial m in meta.materials)
            {
                Color lin = new Color(m.linear[0], m.linear[1], m.linear[2], 1f);
                Color albedo = lin.gamma;
                albedo.a = 1f;
                Color burnt = (lin * 0.45f).gamma;
                burnt.a = 0.1f;
                Texture2D baseMap = string.IsNullOrEmpty(m.baseMap) ? Flat(folder, m.name + "_BaseColor", albedo, false) : Map(folder, textures, m.baseMap, false, m.clampV, done);
                Texture2D damage = Flat(folder, m.name + "_Damage", burnt, false);
                Texture2D metal = string.IsNullOrEmpty(m.metalMap) ? Flat(folder, m.name + "_Metallic", new Color(m.metallic, m.metallic, m.metallic, m.smoothness), true) : Map(folder, textures, m.metalMap, true, m.clampV, done);
                Texture2D relief = string.IsNullOrEmpty(m.normalMap) ? normal : Map(folder, textures, m.normalMap, true, m.clampV, done);
                if (!string.IsNullOrEmpty(m.baseMap)) own++;

                Material mat = new Material(template);
                mat.name = m.name;
                string path = folder + "/" + m.name + ".mat";
                AssetDatabase.CreateAsset(mat, path);
                SerializedObject so = new SerializedObject(mat);
                SerializedProperty envs = so.FindProperty("m_SavedProperties.m_TexEnvs");
                int set = 0;
                for (int i = 0; envs != null && i < envs.arraySize; i++)
                {
                    SerializedProperty e = envs.GetArrayElementAtIndex(i);
                    string prop = e.FindPropertyRelative("first").stringValue;
                    string lower = prop.ToLowerInvariant();
                    if (lower.StartsWith("unity_", StringComparison.Ordinal)) continue;
                    Texture2D map;
                    if (lower.Contains("normal")) map = lower.Contains("damage") ? normal : relief;
                    else if (lower.Contains("damage")) map = damage;
                    else if (lower.Contains("metal")) map = metal;
                    else if (lower.Contains("ao") || lower.Contains("occlusion")) map = white;
                    else if (lower.Contains("basecolor") || lower.Contains("basemap") || lower.Contains("maintex") || lower.Contains("albedo")) map = baseMap;
                    else map = null;
                    e.FindPropertyRelative("second.m_Texture").objectReferenceValue = map;
                    if (map != null) set++;
                }
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(mat);
                result[m.name] = mat;
                Note("material " + m.name + ": shader '" + (mat.shader != null ? mat.shader.name : "none") + "', " + set + " maps set");
            }
            AssetDatabase.SaveAssets();
            Note("materials: " + result.Count + ", " + own + " of them with maps of their own (" + done.Count + " map files)");
            return result;
        }

        // ---------------------------------------------------------------- the prefab
        private static Component Comp(GameObject go, string typeName)
        {
            foreach (Component c in go.GetComponents<Component>())
                if (c != null && c.GetType().Name == typeName) return c;
            return null;
        }

        private static void Set(SerializedObject so, string path, string value)
        {
            SerializedProperty p = so.FindProperty(path);
            if (p == null) throw new MissingFieldException(so.targetObject.GetType().Name + "." + path);
            p.stringValue = value;
        }

        private static void Set(SerializedObject so, string path, float value)
        {
            SerializedProperty p = so.FindProperty(path);
            if (p == null) throw new MissingFieldException(so.targetObject.GetType().Name + "." + path);
            p.floatValue = value;
        }

        private static void Kill(Transform root, string path)
        {
            Transform t = root.Find(path);
            if (t != null) UnityEngine.Object.DestroyImmediate(t.gameObject);
        }

        private static void Layer(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            for (int i = 0; i < t.childCount; i++) Layer(t.GetChild(i), layer);
        }

        /// <summary>Volume and centre of volume of a closed triangle mesh given by its corners in one common space.</summary>
        private static float Volume(Vector3[] v, int[] tri, out Vector3 centre)
        {
            Vector3 mean = Vector3.zero;
            for (int i = 0; i < v.Length; i++) mean += v[i];
            mean /= Mathf.Max(1, v.Length);
            double vol = 0;
            Vector3 c = Vector3.zero;
            for (int i = 0; i + 2 < tri.Length; i += 3)
            {
                Vector3 a = v[tri[i]] - mean, b = v[tri[i + 1]] - mean, d = v[tri[i + 2]] - mean;
                float s = Vector3.Dot(a, Vector3.Cross(b, d)) / 6f;
                vol += s;
                c += (a + b + d) * (s / 4f);
            }
            if (Math.Abs(vol) < 1e-4)
            {
                centre = mean;
                return 0f;
            }
            centre = mean + c / (float)vol;
            return Mathf.Abs((float)vol);
        }

        private sealed class Piece
        {
            public string Name;
            public Vector3[] Corners;      // root space
            public int[] Triangles;
            public Vector3 Centre;
            public float Volume;
            public Bounds Box;
        }

        private static GameObject PlaceModel(GameObject asset, Transform parent, string name, Vector3 origin, bool turned)
        {
            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            go.name = name;
            go.transform.localPosition = origin;
            if (turned) go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * go.transform.localRotation;
            return go;
        }

        private static void Rebuild(GameObject root, GameObject donorPrefab, Design design, Meta meta, string models, string cols, ScriptableObject def, float originUp)
        {
            DesignUnit unit = design.unit;
            Transform rt = root.transform;
            root.name = unit.key;
            foreach (Behaviour part in root.GetComponentsInChildren<Behaviour>(true))
            {
                if (!part) continue;
                switch (part.GetType().Name)
                {
                    case "ShipPropulsion":
                        var drive=new SerializedObject(part);
                        drive.FindProperty("particles").ClearArray();
                        drive.ApplyModifiedPropertiesWithoutUndo();
                        break;
                    case "TargetDetector": case "Radar":
                        var detector = new SerializedObject(part);
                        var activated = detector.FindProperty("activated");
                        if (activated != null) activated.boolValue=false;
                        detector.ApplyModifiedPropertiesWithoutUndo();
                        break;
                    case "WaterEffect":
                    case "Gun": case "Turret": case "Laser": case "FireControl":
                    case "MissileLauncher": case "WeaponStation": case "BuildingLights":
                        part.enabled = false;
                        break;
                }
            }
            foreach (var system in root.GetComponentsInChildren<ParticleSystem>(true))
                for (var node=system.transform; node && node!=rt; node=node.parent)
                {
                    string name=node.name.ToLowerInvariant();
                    if (!name.Contains("wakefoam") && !name.Contains("bowfoam") &&
                        !name.Contains("bowspray") && !name.StartsWith("stern")) continue;
                    var renderer=system.GetComponent<ParticleSystemRenderer>();
                    if (renderer) renderer.enabled=false;
                    var main=system.main;
                    main.playOnAwake=false;
                    var emission=system.emission;
                    emission.enabled=false;
                    break;
                }
            var serializedShip = new SerializedObject(Comp(root, "Ship"));
            serializedShip.FindProperty("wakeParticles").ClearArray();
            var stations = serializedShip.FindProperty("weaponStations");
            if (stations != null && stations.isArray) stations.ClearArray();
            serializedShip.ApplyModifiedPropertiesWithoutUndo();
            int layer = root.layer;
            Vector3 modelOrigin = new Vector3(0f, -originUp, 0f);      // the model's origin is on the keel line amidships
            float halfLength = meta.length * 0.5f;
            float axisY = meta.axisAboveKeel - originUp, deckY = meta.deckAboveKeel - originUp, sailTopY = meta.sailTopAboveKeel - originUp;

            // ---- what the donor's hull parts carried in all: the new parts share out the same totals
            float donorMass = 0f, donorVolume = 0f, donorDragZ = 0f;
            int donorParts = 0;
            foreach (Transform t in donorPrefab.GetComponentsInChildren<Transform>(true))
            {
                Component sp = Comp(t.gameObject, "ShipPart");
                if (sp == null) continue;
                SerializedObject so = new SerializedObject(sp);
                float m = so.FindProperty("mass").floatValue;
                donorMass += m;
                donorVolume += so.FindProperty("displacement").floatValue;
                donorDragZ += so.FindProperty("directionalDrag").vector3Value.z * m;
                donorParts++;
            }
            float dragZ = donorDragZ / donorMass;
            Note("donor " + unit.donor + ": " + donorParts + " hull parts, mass " + donorMass.ToString("0", Inv) + " kg, displacement " + donorVolume.ToString("0", Inv) +
                 " m3, mass-weighted forward drag " + dragZ.ToString("0.#####", Inv));

            // ---- the boat's own model, and where its import puts things
            GameObject modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(models + "/" + design.name + ".fbx");
            GameObject model = PlaceModel(modelAsset, rt, "UT_Model", modelOrigin, false);
            bool turned = false;
            float worst = PivotError(model.transform, meta, modelOrigin);
            if (worst > 0.05f)
            {
                // a file that reads bow for stern: half a turn about the vertical
                model.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * model.transform.localRotation;
                turned = true;
                worst = PivotError(model.transform, meta, modelOrigin);
            }
            if (worst > 0.05f) throw new InvalidDataException("the imported model does not match its metadata (largest pivot error " + worst.ToString("0.###", Inv) + " m): check the FBX export axes and scale");
            Note("model " + design.name + ".fbx: " + model.GetComponentsInChildren<MeshRenderer>(true).Length + " meshes, pivots within " + worst.ToString("0.####", Inv) + " m of the metadata" +
                 (turned ? " after half a turn about the vertical" : "") + "; root rotation " + model.transform.localEulerAngles.ToString("0.#") + " scale " + model.transform.localScale.ToString("0.###"));
            Bounds modelBox = new Bounds(model.transform.position, Vector3.zero);
            foreach (MeshRenderer mr in model.GetComponentsInChildren<MeshRenderer>(true)) modelBox.Encapsulate(mr.bounds);
            Note("model box in the unit's space: centre " + modelBox.center.ToString("0.##") + " size " + modelBox.size.ToString("0.##"));

            // raised positions of the masts, as markers next to them (Undertow.Core reads the travel off these)
            foreach (MetaPart p in meta.parts)
            {
                if (p.mastTravel <= 0f) continue;
                Transform mast = model.transform.Find(p.name);
                if (mast == null) throw new InvalidDataException("mast '" + p.name + "' is missing from the model file");
                GameObject marker = new GameObject(p.name + "_raised");
                marker.transform.SetParent(model.transform, false);
                marker.transform.position = mast.position + Vector3.up * p.mastTravel;
                marker.transform.rotation = mast.rotation;
            }

            // lower levels of detail live under the model's root: the plugin keeps everything below it visible
            List<Renderer[]> lods = new List<Renderer[]> { model.GetComponentsInChildren<Renderer>(true) };
            for (int level = 1; level <= 2; level++)
            {
                GameObject lodAsset = AssetDatabase.LoadAssetAtPath<GameObject>(models + "/" + design.name + "_LOD" + level + ".fbx");
                GameObject lod = PlaceModel(lodAsset, rt, "LOD" + level, modelOrigin, turned);
                lods.Add(lod.GetComponentsInChildren<Renderer>(true));
                lod.transform.SetParent(model.transform, true);
            }
            Layer(model.transform, layer);

            // ---- collision pieces, in the unit's space
            GameObject colAsset = AssetDatabase.LoadAssetAtPath<GameObject>(models + "/" + design.name + "_Colliders.fbx");
            GameObject colInstance = PlaceModel(colAsset, rt, "colliders_tmp", modelOrigin, turned);
            Dictionary<string, Piece> pieces = new Dictionary<string, Piece>();
            foreach (MeshFilter mf in colInstance.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = mf.sharedMesh;
                if (mesh == null) continue;
                Piece piece = new Piece { Name = mf.name };
                Vector3[] local = mesh.vertices;
                piece.Corners = new Vector3[local.Length];
                for (int i = 0; i < local.Length; i++) piece.Corners[i] = rt.InverseTransformPoint(mf.transform.TransformPoint(local[i]));
                piece.Triangles = mesh.triangles;
                piece.Volume = Volume(piece.Corners, piece.Triangles, out piece.Centre);
                piece.Box = new Bounds(piece.Corners[0], Vector3.zero);
                for (int i = 1; i < piece.Corners.Length; i++) piece.Box.Encapsulate(piece.Corners[i]);
                pieces[piece.Name] = piece;
            }
            UnityEngine.Object.DestroyImmediate(colInstance);
            foreach (string need in new[] { "Col_Bow", "Col_Mid", "Col_Stern", "Col_Sail" })
                if (!pieces.ContainsKey(need)) throw new InvalidDataException("collision piece '" + need + "' is missing from " + design.name + "_Colliders.fbx");

            // ---- the four hull parts, made from the donor's: mid = the root, bow, stern (with the propulsion), sail
            Transform bow = rt.Find("bow1"), stern = rt.Find("stern1/stern2"), sail = rt.Find("sideL");
            if (bow == null || stern == null || sail == null) throw new InvalidDataException("the donor does not have the parts this builder starts from (bow1, stern1/stern2, sideL)");

            // what is kept of the donor's fittings moves out of the parts that go
            Transform keel = rt.Find("bow1/keel"), bowSound = rt.Find("bow1/bow2/bowSound"), bowSpray = rt.Find("bow1/bow2/bowSpray"), deckSound = rt.Find("stern1/deckSound");
            if (bowSound != null) bowSound.SetParent(bow, true);
            if (bowSpray != null) bowSpray.SetParent(bow, true);
            if (deckSound != null) deckSound.SetParent(rt, true);
            stern.SetParent(rt, true);
            foreach (string gone in new[] { "lights_external", unit.donor + "_LOD1", "sideR", "stern1", "bow1/missileStation1", "bow1/missileStation2", "bow1/magazine", "bow1/bow2", "bow1/turret_F",
                                            "bow1/bow1_LOD1", "sideL/forceTransform", "sideL/SideL_LOD1", "stern2/SideL_LOD1" })
                Kill(rt, gone);
            bow.name = "bow";
            stern.name = "stern";
            sail.name = "sail";

            Transform[] partObjects = { rt, bow, stern, sail };
            string[] pieceNames = { "Col_Mid", "Col_Bow", "Col_Stern", "Col_Sail" };
            // the sail is a free-flooding fairing: a token share of mass and buoyancy; the rest goes by volume
            float hullVolume = pieces["Col_Mid"].Volume + pieces["Col_Bow"].Volume + pieces["Col_Stern"].Volume;
            // the waterline of the sheet: a faceted hull's model metadata carries it (worked out from its sections), a
            // round hull's follows from its radius
            bool facetedHull = meta.surfacedDraft > 0f;
            float designDraft = facetedHull ? meta.surfacedDraft : RoundHullDraft(meta.radius, design.data.reserveBuoyancy);
            Note("design: surfaced draft " + designDraft.ToString("0.00", Inv) + " m with " + (design.data.reserveBuoyancy * 100f).ToString("0", Inv) + "% reserve buoyancy (" +
                 (facetedHull ? "faceted hull, from the model's metadata" : "round hull of radius " + meta.radius.ToString("0.##", Inv) + " m") + ")");
            const float sailMassShare = 0.03f, sailVolumeShare = 0.01f;
            Component[] shipParts = new Component[4];
            for (int i = 0; i < 4; i++)
            {
                Transform t = partObjects[i];
                Piece piece = pieces[pieceNames[i]];
                bool isRoot = t == rt, isSail = i == 3;
                // Where the part's buoyancy acts. The game lets a part's buoyancy grow from nothing to all of it while
                // this point sinks through a band as high as HALF the collider (seen in game: a 7.6 m hull section gets
                // "height" 3.8), centred on the surface. With the point on the hull's axis the boat would float 0.8 m
                // higher than its drawing. The level boat with blown tanks has the share 1 / (1 + reserve) of every
                // part's buoyancy at work, which the game gives when the point is band * (0.5 - share) above the sea:
                // put that far above the sheet's waterline, the boat draws what the three-view sheet shows.
                Vector3 buoyancyPoint = piece.Centre;
                if (!isSail)
                {
                    float band = piece.Box.size.y * 0.5f, fraction = 1f / (1f + design.data.reserveBuoyancy);
                    buoyancyPoint.y = -originUp + designDraft + band * (0.5f - fraction);
                }
                if (!isRoot)
                {
                    t.position = buoyancyPoint;
                    t.rotation = Quaternion.identity;
                    t.localScale = Vector3.one;
                }
                // the donor's look and its extra colliders go; one convex collider in the part's own frame comes
                foreach (Component c in t.GetComponents<Component>())
                    if (c is MeshRenderer || c is MeshFilter || (c is Collider && !(c is MeshCollider))) UnityEngine.Object.DestroyImmediate(c);
                Mesh mesh = new Mesh();
                mesh.name = unit.key + "_" + piece.Name;
                Vector3[] local = new Vector3[piece.Corners.Length];
                for (int k = 0; k < local.Length; k++) local[k] = t.InverseTransformPoint(piece.Corners[k]);
                mesh.vertices = local;
                mesh.triangles = piece.Triangles;
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                AssetDatabase.CreateAsset(mesh, cols + "/" + mesh.name + ".asset");
                MeshCollider mc = t.GetComponent<MeshCollider>();
                if (mc == null) mc = t.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mesh;
                mc.convex = true;
                mc.isTrigger = false;

                Component part = Comp(t.gameObject, "ShipPart");
                if (part == null) throw new InvalidDataException("'" + t.name + "' has no ShipPart");
                shipParts[i] = part;
                float share = isSail ? 0f : piece.Volume / hullVolume;
                SerializedObject so = new SerializedObject(part);
                so.FindProperty("criticalPart").boolValue = isRoot;
                Set(so, "mass", donorMass * (isSail ? sailMassShare : share * (1f - sailMassShare)));
                Set(so, "displacement", donorVolume * (isSail ? sailVolumeShare : share * (1f - sailVolumeShare)));
                Set(so, "height", piece.Box.size.y * 0.5f);      // what the game works out for itself from the collider
                so.FindProperty("directionalDrag").vector3Value = new Vector3(1f, 2f, dragZ);
                // the root's own position is the unit's origin, well above the hull: its buoyancy acts at a marker
                Transform force = null;
                if (isRoot)
                {
                    force = new GameObject("forceTransform").transform;
                    force.SetParent(t, false);
                    force.position = buoyancyPoint;
                    force.gameObject.layer = layer;
                }
                so.FindProperty("forceTransform").objectReferenceValue = force;
                so.ApplyModifiedPropertiesWithoutUndo();
                Note("part " + t.name + ": centre " + piece.Centre.ToString("0.##") + ", buoyancy at " + buoyancyPoint.ToString("0.##") + ", collider " + piece.Box.size.ToString("0.##") + " (" + piece.Corners.Length + " corners, " +
                     piece.Volume.ToString("0", Inv) + " m3), mass " + so.FindProperty("mass").floatValue.ToString("0", Inv) + " kg, displacement " +
                     so.FindProperty("displacement").floatValue.ToString("0.#", Inv) + " m3, height " + piece.Box.size.y.ToString("0.##", Inv));
            }
            // which compartments border on which: everything joins the middle
            for (int i = 0; i < 4; i++)
            {
                SerializedObject so = new SerializedObject(shipParts[i]);
                SerializedProperty list = so.FindProperty("connectedCompartments");
                if (i == 0)
                {
                    list.arraySize = 3;
                    for (int k = 0; k < 3; k++) list.GetArrayElementAtIndex(k).objectReferenceValue = shipParts[k + 1];
                }
                else
                {
                    list.arraySize = 1;
                    list.GetArrayElementAtIndex(0).objectReferenceValue = shipParts[0];
                }
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            // ---- fittings: where the kept ones belong on this hull
            float bowZ = halfLength, sternZ = -halfLength, waterlineY = -originUp + designDraft;
            Place(keel, bow, new Vector3(0f, -originUp, halfLength * 0.6f));
            Place(bowSound, bow, new Vector3(0f, waterlineY, bowZ - 3f));
            Place(bowSpray, bow, new Vector3(0f, waterlineY, bowZ - 1.5f));
            Place(deckSound, rt, new Vector3(0f, deckY, 0f));
            Place(rt.Find("engineSound"), rt, new Vector3(0f, axisY, sternZ * 0.55f));
            Place(stern.Find("thrustTransform"), stern, new Vector3(0f, axisY, sternZ + 0.5f));
            Place(stern.Find("thrustSound"), stern, new Vector3(0f, axisY, sternZ + 2f));
            Place(stern.Find("wakeSound"), stern, new Vector3(0f, axisY, sternZ + 4f));
            Transform sailPart = sail;
            Place(rt.Find("Radar"), rt, new Vector3(0f, sailTopY - 0.8f, sailPart.position.z));
            Place(rt.Find("bridge"), rt, new Vector3(0f, sailTopY - 1.5f, sailPart.position.z + 1.5f));
            Transform bowFoam = rt.Find("wakefoam/bowFoam");
            if (bowFoam != null) bowFoam.localPosition = new Vector3(0f, 0f, halfLength * 0.76f);
            // a propeller under water throws no spray: the donor's spray stays for the code that drives it, unseen
            foreach (ParticleSystemRenderer pr in stern.GetComponentsInChildren<ParticleSystemRenderer>(true))
            {
                pr.enabled = false;
                Place(pr.transform, stern, new Vector3(0f, axisY, sternZ + 1f));
            }

            // ---- references into what is gone
            Component ship = Comp(root, "Ship");
            SerializedObject shipSo = new SerializedObject(ship);
            shipSo.FindProperty("definition").objectReferenceValue = def;
            shipSo.ApplyModifiedPropertiesWithoutUndo();

            Component globals = Comp(root, "SetGlobalParticles");
            if (globals != null)
            {
                SerializedObject so = new SerializedObject(globals);
                SerializedProperty systems = so.FindProperty("systems");
                List<UnityEngine.Object> alive = new List<UnityEngine.Object>();
                for (int i = 0; i < systems.arraySize; i++)
                {
                    UnityEngine.Object o = systems.GetArrayElementAtIndex(i).objectReferenceValue;
                    if (o != null) alive.Add(o);
                }
                systems.arraySize = alive.Count;
                for (int i = 0; i < alive.Count; i++) systems.GetArrayElementAtIndex(i).objectReferenceValue = alive[i];
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            Component rearmer = Comp(root, "Rearmer");
            if (rearmer != null)
            {
                SerializedObject so = new SerializedObject(rearmer);
                so.FindProperty("accessTransform").objectReferenceValue = stern;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            Component propulsion = Comp(stern.gameObject, "ShipPropulsion");
            if (propulsion == null) throw new InvalidDataException("the stern part has no ShipPropulsion");
            {
                SerializedObject so = new SerializedObject(propulsion);
                so.FindProperty("part").objectReferenceValue = shipParts[2];
                SerializedProperty critical = so.FindProperty("criticalParts");
                critical.arraySize = 1;
                critical.GetArrayElementAtIndex(0).objectReferenceValue = shipParts[2];
                so.ApplyModifiedPropertiesWithoutUndo();
                Note("propulsion: thrust " + so.FindProperty("thrust").floatValue.ToString("0", Inv) + ", steering thrust " + so.FindProperty("steeringThrust").floatValue.ToString("0", Inv) +
                     " (the donor's; scaled to the class at load time)");
            }

            // ---- levels of detail
            LODGroup group = root.GetComponent<LODGroup>();
            if (group != null)
            {
                // the lowest level stays for good (as on the donor): a boat is never culled by distance alone
                group.SetLODs(new[] { new LOD(0.09f, lods[0]), new LOD(0.025f, lods[1]), new LOD(0f, lods[2]) });
                group.RecalculateBounds();
            }

            // ---- nothing may point at an object that is gone
            int dangling = 0;
            foreach (Component c in root.GetComponentsInChildren<Component>(true))
            {
                if (c == null) { dangling++; Note("WARNING a missing script somewhere under the prefab"); continue; }
                string type = c.GetType().Name;
                if (type == "ParticleSystem" || type == "ParticleSystemRenderer" || c is Transform) continue;
                SerializedObject so = new SerializedObject(c);
                SerializedProperty it = so.GetIterator();
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                    if (it.objectReferenceValue == null && it.objectReferenceInstanceIDValue != 0)
                    {
                        dangling++;
                        Note("WARNING " + PathOf(c.transform, rt) + " <" + type + ">." + it.propertyPath + " points at an object that is gone");
                    }
                }
            }
            int objects = root.GetComponentsInChildren<Transform>(true).Length;
            int weapons = 0;
            foreach (Component c in root.GetComponentsInChildren<Component>(true))
                if (c != null && (c.GetType().Name == "Turret" || c.GetType().Name == "Gun" || c.GetType().Name == "MissileLauncher")) weapons++;
            Note("prefab " + unit.key + ": " + objects + " objects, " + weapons + " weapon components, " + dangling + " dangling references");
            if (dangling > 0) throw new InvalidDataException(dangling + " references point at deleted objects (see the report lines above)");
        }

        /// <summary>
        /// Counts the triangles of a model file whose stored normals point against the face (the side its corners run
        /// clockwise from). Such a mesh still shows from outside but is lit as if seen from within. Returns the meshes
        /// that are mostly wrong.
        /// </summary>
        private static string NormalsAgainstFaces(string assetPath, out int against, out int triangles)
        {
            against = 0;
            triangles = 0;
            List<string> worst = new List<string>();
            foreach (UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(assetPath))
            {
                Mesh mesh = o as Mesh;
                if (mesh == null || !mesh.isReadable) continue;
                Vector3[] v = mesh.vertices, n = mesh.normals;
                if (n.Length != v.Length) continue;
                int[] tri = mesh.triangles;
                int bad = 0;
                for (int i = 0; i + 2 < tri.Length; i += 3)
                {
                    Vector3 face = Vector3.Cross(v[tri[i + 1]] - v[tri[i]], v[tri[i + 2]] - v[tri[i]]);
                    if (Vector3.Dot(face, n[tri[i]] + n[tri[i + 1]] + n[tri[i + 2]]) < 0f) bad++;
                }
                against += bad;
                triangles += tri.Length / 3;
                if (bad * 2 > tri.Length / 3) worst.Add(mesh.name + " " + bad + "/" + (tri.Length / 3));
            }
            return string.Join(", ", worst.ToArray());
        }

        /// <summary>
        /// How deep a round hull floats that has the given reserve buoyancy: the height of the water above the keel at
        /// which the share 1 / (1 + reserve) of the circle is under water. The same rule as art/tools/three_view.js.
        /// </summary>
        private static float RoundHullDraft(float radius, float reserve)
        {
            float want = 1f / (1f + reserve), lo = 0f, hi = 2f * radius;
            for (int i = 0; i < 50; i++)
            {
                float h = 0.5f * (lo + hi);
                float area = radius * radius * Mathf.Acos((radius - h) / radius) - (radius - h) * Mathf.Sqrt(Mathf.Max(0f, 2f * radius * h - h * h));
                if (area / (Mathf.PI * radius * radius) < want) lo = h;
                else hi = h;
            }
            return 0.5f * (lo + hi);
        }

        private static void Place(Transform t, Transform parent, Vector3 unitPosition)
        {
            if (t == null) return;
            if (t.parent != parent) t.SetParent(parent, true);
            t.position = unitPosition;
        }

        private static float PivotError(Transform model, Meta meta, Vector3 origin)
        {
            float worst = 0f;
            int found = 0;
            foreach (MetaPart p in meta.parts)
            {
                Transform t = model.Find(p.name);
                if (t == null) throw new InvalidDataException("part '" + p.name + "' of the metadata is missing from the model file");
                Vector3 want = origin + new Vector3(p.pivot[0], p.pivot[1], p.pivot[2]);
                worst = Mathf.Max(worst, (t.position - want).magnitude);
                found++;
            }
            if (found == 0) throw new InvalidDataException("the metadata lists no parts");
            return worst;
        }

        private static string PathOf(Transform t, Transform root)
        {
            if (t == root) return "/";
            string s = t.name;
            while (t.parent != null && t.parent != root)
            {
                t = t.parent;
                s = t.name + "/" + s;
            }
            return "/" + s;
        }
    }
}
