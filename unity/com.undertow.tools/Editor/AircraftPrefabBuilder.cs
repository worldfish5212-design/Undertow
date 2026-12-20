using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Blueprinter;
using UnityEditor;
using UnityEngine;

namespace Undertow.Tools
{
    /// <summary>
    /// Builds an aircraft's unit for the Blueprinter content pack from the art pipeline's output:
    ///
    ///   -executeMethod Undertow.Tools.AircraftPrefabBuilder.Build -utDesign &lt;art/x/design.json&gt; -utArt &lt;art/x/out&gt; [-utMod Undertow]
    ///
    /// Reads design.json (the "unit" block) and &lt;Name&gt;_model_meta.json, &lt;Name&gt;.fbx, &lt;Name&gt;_LOD1.fbx and
    /// &lt;Name&gt;_LOD2.fbx from the art folder, and writes Assets/Blueprinter/Mods/&lt;mod&gt;/&lt;Name&gt;/ anew on every run: the model
    /// files, one material per kind of part, &lt;key&gt;.prefab, &lt;key&gt;.asset (the AircraftDefinition)
    /// and an OpAddAircraftToHangars that makes the unit available where its donor is.
    ///
    /// The prefab is a copy of a stock aircraft (the "donor"): everything that makes it fly, fight and take damage is
    /// the donor's, untouched. Two ways of using it (unit.mode):
    ///   kit    a variant of the donor: the donor's airframe stays as it is and the model's objects are hung on it,
    ///          each on the donor part named for it in unit.attach (it then moves, and breaks off, with that part)
    ///   skin   an aircraft of our own that flies on the donor's frame: the donor's outer meshes are emptied (its
    ///          collision shapes, cockpit and crew stay), and the model's objects take their place, the moving ones
    ///          on the donor's moving parts named in unit.attach (rotor on rotor, wheel on wheel)
    /// The model's origin is put at unit.place in the donor's space (kit: the two origins are the same by design).
    /// </summary>
    public static class AircraftPrefabBuilder
    {
        // ---------------------------------------------------------------- input files
        [Serializable] private class Design { public string name; public float[] origin; public DesignUnit unit; public DesignInterior interior; }
        /// <summary>The interior of an aircraft of our own (art/tools/interior_layouts.js writes it): what the unit needs of it is the rig.</summary>
        [Serializable] private class DesignInterior { public bool model; public InteriorRig rig; }
        /// <summary>
        /// layerLike: the donor object whose layer the interior's pieces get (the layer both the outside camera and the
        /// cockpit camera draw). crew: the donor's crew figures, each moved to a seat of ours. copies: figures the donor
        /// does not bring, copied from one of its own (the figure only). sticks: our sticks, each hung on the donor
        /// object the game turns as that stick. screen: our sheet that gets the donor's tactical display.
        /// </summary>
        [Serializable] private class InteriorRig { public string layerLike; public CrewPlace[] crew; public CrewPlace[] copies; public Rig[] sticks; public ScreenRig screen; public LampRig[] lamps; }
        [Serializable] private class LampRig { public string part, joins; }
        /// <summary>to: where the figure's own origin goes in the aircraft; yaw: the way it then looks, degrees from the nose towards starboard; name: what a copy is called.</summary>
        [Serializable] private class CrewPlace { public string path, name; public float[] to; public float yaw; }
        [Serializable] private class ScreenRig { public string part, material; }
        [Serializable]
        private class DesignUnit
        {
            public string key, displayName, code, donor, description, mode, hangarsLike;
            public float priceMillions;
            public int rank;
            public float[] place;                 // where the model's origin lies in the donor's space (x right, y up, z forward)
            public Attach[] attach;
            public VisualAnchor[] visualAnchors;
            public string[] keep;                 // skin: parts of the paths of donor objects whose meshes stay (the cockpit seen from inside)
            public string[] drop;                 // skin: ... except those whose path also has one of these in it
            public bool crew;                     // skin: the donor's crew figures stay visible (default: hidden, they sit where the donor's cockpit is)
            public Move[] moves;                  // donor objects moved before anything is hung on them (its landing gear to where ours is drawn)
            public string[] skip;                 // objects of the model that are left out
            public float[] size;                  // skin: length, width, height for the definition (a helicopter's width is given without its rotor, as the game does)
            public Fold fold;                     // pieces that fold with the donor's rotor (its blades, a tail boom)
            public Rig[] surfaces;                // pieces turned by the donor's control surfaces: part, on (the donor object with the ControlSurface)
            public Rig[] doors;                   // pieces opened by the donor: part, and bay (the object with its BayDoor) or gear (an object its LandingGear is on or under)
            public CabinDoorTravel cabinDoorTravel; // optional authored travel after the Angler's full-size doorway has been cut
        }
        [Serializable] private class CabinDoorTravel { public float[] clear, open; } // offsets in metres from the shut door, x right / y up / z forward
        /// <summary>shaft: the donor object with the RotorShaft; hinges: our pieces and the angles (about the aircraft's own axes, degrees) they stand at when folded.</summary>
        [Serializable] private class Fold { public string shaft; public FoldHinge[] hinges; }
        [Serializable] private class FoldHinge { public string part; public float[] angle; }
        [Serializable] private class Rig { public string part, on, bay, gear; }
        [Serializable] private class VisualAnchor { public string name,parent; public float[] point; }
        /// <summary>snap: "" the object stays where the model has it; "all" its pivot is put on the donor object; "xz" the same, but it keeps its height (rotor on mast); "yz" it keeps its place along the axle (wheel on wheel).</summary>
        [Serializable] private class Attach { public string part, on, snap; }
        [Serializable] private class Move { public string path; public float[] by; }
        [Serializable] private class MetaSize { public float length, width, height; }
        [Serializable] private class Meta { public string name; public MetaObject[] objects; public MetaMaterial[] materials; public MetaSize size; }
        [Serializable] private class MetaObject { public string name, parent, kind; public int lod; public bool interior; public float[] pivot, axis, right, up; }
        /// <summary>clear: glass one looks through - not a material of ours: the donor's own glass takes its place.</summary>
        /// <summary>interior: a colour of the interior (lit like the donor's own cockpit, with a little light of its own); page: a display that shows that picture (art/tools/mfd_pages.js).</summary>
        [Serializable] private class MetaMaterial { public string name, tone, hex, page; public float smoothness, metallic; public bool clear, interior, panel, lamp; }

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly StringBuilder Report = new StringBuilder();
        /// <summary>The game's daylight shows a matt albedo about this much lighter than it is (see art/tools/calibrate_palette.js).</summary>
        private const float DaylightGain = 2.3f;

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
            catch (Exception e)
            {
                Debug.LogError("[Undertow] BUILD FAILED: " + e);
                if (Application.isBatchMode) EditorApplication.Exit(2);
            }
        }

        private static Component Comp(GameObject go, string type)
        {
            foreach (Component c in go.GetComponents<Component>())
                if (c != null && c.GetType().Name == type) return c;
            return null;
        }

        private static void Run(string designPath, string art)
        {
            string mod = Arg("-utMod") ?? "Undertow";
            if (string.IsNullOrEmpty(designPath) || !File.Exists(designPath)) throw new FileNotFoundException("no design file: " + designPath);
            Design design = JsonUtility.FromJson<Design>(File.ReadAllText(designPath));
            if (design == null || design.unit == null || string.IsNullOrEmpty(design.unit.key)) throw new InvalidDataException(designPath + " has no \"unit\" block with a key");
            DesignUnit unit = design.unit;
            bool skin = unit.mode == "skin";
            if (!skin && unit.mode != "kit") throw new InvalidDataException("unit.mode has to be \"kit\" or \"skin\"");
            string metaPath = Path.Combine(art, design.name + "_model_meta.json");
            if (!File.Exists(metaPath)) throw new FileNotFoundException("no model metadata (run tools\\build-aircraft.ps1 first): " + metaPath);
            Meta meta = JsonUtility.FromJson<Meta>(File.ReadAllText(metaPath));
            Report.Length = 0;

            // ---- folders: the unit's folder is written anew
            string modRoot = BlueprinterSettings.ModRootFolder + "/" + mod;
            string unitRoot = modRoot + "/" + design.name;
            if (AssetDatabase.IsValidFolder(unitRoot)) AssetDatabase.DeleteAsset(unitRoot);
            string models = unitRoot + "/Models", mats = unitRoot + "/Materials";
            foreach (string f in new[] { modRoot, unitRoot, models, mats }) BlueprinterAssets.EnsureFolder(f);
            if (!File.Exists(BlueprinterAssets.ToAbsolutePath(modRoot + "/" + BlueprinterSettings.ModInfoFileName))) ModInfo.Save(mod, mod, "0.1.0");

            // ---- donor
            string donorPrefabPath = BlueprinterSettings.GameAssetRootFolder + "/GameObject/" + unit.donor + BlueprinterSettings.PlaceholderSuffix + ".prefab";
            string donorDefPath = BlueprinterSettings.GameAssetRootFolder + "/MonoBehaviour/" + unit.donor + BlueprinterSettings.PlaceholderSuffix + ".asset";
            GameObject donorPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(donorPrefabPath);
            ScriptableObject donorDef = AssetDatabase.LoadAssetAtPath<ScriptableObject>(donorDefPath);
            if (donorPrefab == null || donorDef == null) throw new FileNotFoundException("donor '" + unit.donor + "' not found among the imported game assets (" + donorPrefabPath + ")");
            ScriptableObject donorPar = new SerializedObject(donorDef).FindProperty("aircraftParameters").objectReferenceValue as ScriptableObject;
            if (donorPar == null) throw new InvalidDataException("the donor's definition has no aircraftParameters: is '" + unit.donor + "' an aircraft?");

            // ---- model files
            string[] files = { design.name + ".fbx", design.name + "_LOD1.fbx", design.name + "_LOD2.fbx" };
            foreach (string f in files)
            {
                string src = Path.Combine(art, f);
                if (!File.Exists(src)) throw new FileNotFoundException("missing model file: " + src);
                File.Copy(src, BlueprinterAssets.ToAbsolutePath(models + "/" + f), true);
            }
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // ---- materials: the donor's own skin material (the game's shader and its settings) with one-colour maps
            Material template = SkinMaterial(donorPrefab);
            if (template == null) throw new InvalidDataException("the donor has no material to start from");
            // (the interior is lit as the donor's own cockpit is: its materials start from the donor's tactical display,
            // which is the game's standard lit material with light of its own)
            InteriorRig rigOfDesign = design.interior != null && design.interior.model ? design.interior.rig : null;
            Material litTemplate = rigOfDesign != null && rigOfDesign.screen != null && !string.IsNullOrEmpty(rigOfDesign.screen.material) ? DonorMaterial(donorPrefab, rigOfDesign.screen.material, null) : null;
            Dictionary<string, Material> materials = BuildMaterials(meta, template, mats, litTemplate, Path.Combine(Path.Combine(Path.Combine(art, ".."), ".."), "displays" + Path.DirectorySeparatorChar + "out"));
            // glass one looks through is the donor's own glass (the game's material, with all it does)
            foreach (MetaMaterial m in meta.materials)
            {
                if (!m.clear) continue;
                Material glass = DonorMaterial(donorPrefab, "glass", "_int");
                if (glass == null) throw new InvalidDataException("the model has clear glass (" + m.name + ") but the donor has no glass material");
                materials[m.name] = glass;
                Note("material " + m.name + ": the donor's '" + glass.name + "' (shader '" + (glass.shader != null ? glass.shader.name : "none") + "')");
            }
            foreach (string f in files)
            {
                ModelImporter mi = (ModelImporter)AssetImporter.GetAtPath(models + "/" + f);
                mi.importCameras = false;
                mi.importLights = false;
                mi.importAnimation = false;
                mi.animationType = ModelImporterAnimationType.None;
                mi.importBlendShapes = false;
                mi.importTangents = ModelImporterTangents.None;         // no texture coordinates yet: see SubmarinePrefabBuilder
                mi.isReadable = false;
                mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
                foreach (KeyValuePair<string, Material> m in materials)
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), m.Key), m.Value);
                mi.SaveAndReimport();
            }

            // ---- the definition first (the prefab points at it), then the prefab. The definition keeps pointing at the
            // DONOR's AircraftParameters (the game's own object at run time): a copy of ours cannot be packed, because its
            // liveries are addressable assets of the game that the pack has no way to name. So the name shown for the
            // aircraft where the game takes it from the parameters, the rank it needs, its load-outs and its liveries are
            // the donor's until the plugin gives the unit parameters of its own at load time.
            string defPath = unitRoot + "/" + unit.key + ".asset";
            ScriptableObject def = UnityEngine.Object.Instantiate(donorDef);
            def.name = unit.key;
            AssetDatabase.CreateAsset(def, defPath);

            string prefabPath = unitRoot + "/" + unit.key + ".prefab";
            BatchBuild.CopyDonor(donorPrefabPath, prefabPath);
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                Rebuild(root, unit, meta, models + "/" + design.name, def, skin, rigOfDesign, litTemplate, design.origin);
                AircraftStoreBuilder.Add(root,unit.key,unitRoot);
                AircraftGearBuilder.Add(root,unitRoot,designPath);
                bool ok;
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out ok);
                if (!ok) throw new IOException("could not save " + prefabPath);
                AircraftGearBuilder.VerifySaved(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath));
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            SerializedObject dp = new SerializedObject(donorPar);
            Note("parameters: the donor's (" + donorPar.name + ": name '" + dp.FindProperty("aircraftName").stringValue + "', rank " + dp.FindProperty("rankRequired").intValue + "); the design asks for '" + unit.displayName + "', rank " + unit.rank);
            SerializedObject d = new SerializedObject(def);
            d.FindProperty("jsonKey").stringValue = unit.key;
            d.FindProperty("WorkshopTag").stringValue = unit.displayName;
            d.FindProperty("unitName").stringValue = unit.displayName;
            d.FindProperty("code").stringValue = unit.code;
            d.FindProperty("description").stringValue = unit.description;
            d.FindProperty("value").floatValue = unit.priceMillions;
            d.FindProperty("unitPrefab").objectReferenceValue = prefab;
            if (skin && unit.size != null && unit.size.Length == 3) meta.size = new MetaSize { length = unit.size[0], width = unit.size[1], height = unit.size[2] };
            if (skin && meta.size != null && meta.size.length > 1f)
            {
                // the whole outside is ours: the size the game shows and plans with is the model's, not the donor's
                Note("size on the definition: " + meta.size.length.ToString("0.0", Inv) + " x " + meta.size.width.ToString("0.0", Inv) + " x " + meta.size.height.ToString("0.0", Inv) + " m (the donor's: " +
                     d.FindProperty("length").floatValue.ToString("0.0", Inv) + " x " + d.FindProperty("width").floatValue.ToString("0.0", Inv) + " x " + d.FindProperty("height").floatValue.ToString("0.0", Inv) + ")");
                d.FindProperty("length").floatValue = meta.size.length;
                d.FindProperty("width").floatValue = meta.size.width;
                d.FindProperty("height").floatValue = meta.size.height;
            }
            d.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(def);

            // ---- where it can be spawned: wherever the aircraft named in hangarsLike can (default: the donor)
            string like = string.IsNullOrEmpty(unit.hangarsLike) ? unit.donor : unit.hangarsLike;
            ScriptableObject likeDef = AssetDatabase.LoadAssetAtPath<ScriptableObject>(BlueprinterSettings.GameAssetRootFolder + "/MonoBehaviour/" + like + BlueprinterSettings.PlaceholderSuffix + ".asset");
            if (likeDef == null) throw new FileNotFoundException("hangarsLike: no aircraft definition '" + like + "'");
            OpAddAircraftToHangars op = ScriptableObject.CreateInstance<OpAddAircraftToHangars>();
            op.aircraftJsonKey = unit.key;
            int places = 0;
            OpReferenceIndex index = OpReferenceIndex.Load();
            if (index == null) throw new InvalidDataException("Blueprinter's reference index is missing (Blueprinter > Project Setup > Refresh Op References)");
            foreach (OpReferenceIndex.HangarUnitEntry hu in index.HangarUnits)
            {
                GameObject hangarUnit = AssetDatabase.LoadAssetAtPath<GameObject>(BlueprinterSettings.GameAssetRootFolder + "/GameObject/" + hu.jsonKey + BlueprinterSettings.PlaceholderSuffix + ".prefab");
                if (hangarUnit == null)
                {
                    Note("hangars: no prefab for the hangar unit " + hu.jsonKey + " (left out)");
                    continue;
                }
                OpAddAircraftToHangars.HangarTarget target = new OpAddAircraftToHangars.HangarTarget { hangarUnitJsonKey = hu.jsonKey };
                foreach (Transform t in hangarUnit.GetComponentsInChildren<Transform>(true))
                {
                    Component hangar = Comp(t.gameObject, "Hangar");
                    // (a hangar that is the unit's own root object is named after the asset here, placeholder suffix and all)
                    string hangarName = t.name.EndsWith(BlueprinterSettings.PlaceholderSuffix, StringComparison.Ordinal) ? t.name.Substring(0, t.name.Length - BlueprinterSettings.PlaceholderSuffix.Length) : t.name;
                    if (hangar == null || !hu.hangarNames.Contains(hangarName) || target.hangarNames.Contains(hangarName)) continue;
                    SerializedProperty list = new SerializedObject(hangar).FindProperty("availableAircraft");
                    for (int i = 0; list != null && i < list.arraySize; i++)
                        if (list.GetArrayElementAtIndex(i).objectReferenceValue == likeDef)
                        {
                            target.hangarNames.Add(hangarName);
                            break;
                        }
                }
                if (target.hangarNames.Count == 0) continue;
                op.hangars.Add(target);
                places += target.hangarNames.Count;
                Note("hangars: " + hu.jsonKey + " -> " + string.Join(", ", target.hangarNames));
            }
            if (places > 0) AssetDatabase.CreateAsset(op, unitRoot + "/OpAddAircraftToHangars_" + unit.key + ".asset");
            Note("hangars: available in " + places + " hangars of " + op.hangars.Count + " kinds of base or ship, as " + like + " is");
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            string reportPath = Path.Combine(Arg("-utReports") ?? art, design.name + "_prefab_report.txt");
            File.WriteAllText(reportPath, Report.ToString(), new UTF8Encoding(false));
            Debug.Log("[Undertow] BUILD STEP DONE: " + prefabPath + " and " + defPath + " written; report " + reportPath);
        }

        // ---------------------------------------------------------------- materials
        /// <summary>The material most of the donor's outer skin is made of.</summary>
        private static Material SkinMaterial(GameObject donor)
        {
            Dictionary<Material, int> count = new Dictionary<Material, int>();
            foreach (MeshRenderer mr in donor.GetComponentsInChildren<MeshRenderer>(true))
            {
                MeshFilter mf = mr.GetComponent<MeshFilter>();
                if (mr.sharedMaterial == null || mf == null || mf.sharedMesh == null) continue;
                string lower = mr.name.ToLowerInvariant();
                if (lower.Contains("int") || lower.Contains("glass") || lower.Contains("lod")) continue;
                int n;
                count.TryGetValue(mr.sharedMaterial, out n);
                count[mr.sharedMaterial] = n + mf.sharedMesh.vertexCount;
            }
            Material best = null;
            int most = 0;
            foreach (KeyValuePair<Material, int> c in count)
                if (c.Value > most)
                {
                    most = c.Value;
                    best = c.Key;
                }
            if (best != null) Note("material template: '" + best.name + "' (shader '" + (best.shader != null ? best.shader.name : "none") + "'), on " + most + " vertices of the donor");
            return best;
        }

        /// <summary>The donor's material whose name has `has` in it and not `not`: the one on most vertices (its outer glass, its tactical display).</summary>
        private static Material DonorMaterial(GameObject donor, string has, string not)
        {
            Dictionary<Material, int> count = new Dictionary<Material, int>();
            foreach (MeshRenderer mr in donor.GetComponentsInChildren<MeshRenderer>(true))
            {
                MeshFilter mf = mr.GetComponent<MeshFilter>();
                int weight = mf != null && mf.sharedMesh != null ? mf.sharedMesh.vertexCount : 1;
                foreach (Material m in mr.sharedMaterials)
                {
                    if (m == null) continue;
                    string lower = m.name.ToLowerInvariant();
                    if (!lower.Contains(has.ToLowerInvariant()) || (!string.IsNullOrEmpty(not) && lower.Contains(not.ToLowerInvariant()))) continue;
                    int n;
                    count.TryGetValue(m, out n);
                    count[m] = n + weight;
                }
            }
            Material best = null;
            int most = 0;
            foreach (KeyValuePair<Material, int> c in count)
                if (c.Value > most)
                {
                    most = c.Value;
                    best = c.Key;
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
        /// One material per kind of part: the donor's material with every map replaced by a one-colour map of ours
        /// (the maps are told apart by the names of the shader's properties, as SubmarinePrefabBuilder does it).
        /// </summary>
        /// <summary>An interior stands in the shade: its colours are darkened less than the outside's, and glow a little (cabin lighting), so that it is not black.</summary>
        // (PanelGlow: how strongly a painted panel's legends are lit from behind - a panel under the roof or beside the
        // seat gets little light, and at 0.3 its legends could hardly be read in the game)
        private const float InteriorGain = 1.5f, CabinGlow = 0.2f, ScreenGlow = 1.15f, PanelGlow = 0.7f, LampGlow = 2.2f;

        /// <summary>A picture of ours (a display's page) as a texture in the unit's folder.</summary>
        private static Texture2D Picture(string folder, string name, string source)
        {
            if (!File.Exists(source)) return null;
            string path = folder + "/" + name + ".png";
            File.Copy(source, BlueprinterAssets.ToAbsolutePath(path), true);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            TextureImporter ti = (TextureImporter)AssetImporter.GetAtPath(path);
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = true;
            ti.alphaSource = TextureImporterAlphaSource.None;
            ti.mipmapEnabled = true;
            ti.filterMode = FilterMode.Trilinear;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>
        /// A material of the interior: the game's standard lit material (the donor's tactical display is one) with our
        /// colour, no maps, and a little light of its own; a display's page is a picture that shines; a painted panel
        /// is a picture one sees by the cabin's light, its legends lit faintly from behind; a lamp's lit face shines in its colour.
        /// </summary>
        private static Material InteriorMaterial(MetaMaterial m, Material lit, Color swatch, string folder, string pictures)
        {
            Material mat = new Material(lit);
            mat.name = m.name;
            foreach (string p in new[] { "_BaseMap", "_MainTex", "_EmissionMap", "_BumpMap", "_MetallicGlossMap", "_SpecGlossMap", "_OcclusionMap", "_ParallaxMap", "_DetailMask", "_DetailAlbedoMap", "_DetailNormalMap" })
                if (mat.HasProperty(p)) mat.SetTexture(p, null);
            Texture2D picture = string.IsNullOrEmpty(m.page) ? null : Picture(folder, "Display_" + m.page, Path.Combine(pictures, "mfd_" + m.page + ".png"));
            bool painted = picture != null && m.panel;
            Color baseColor = painted ? new Color(1f / InteriorGain, 1f / InteriorGain, 1f / InteriorGain, 1f)
                            : picture != null ? new Color(0.02f, 0.03f, 0.04f, 1f)
                            : m.lamp ? new Color(swatch.r * 0.3f, swatch.g * 0.3f, swatch.b * 0.3f, 1f)
                            : new Color(swatch.r / InteriorGain, swatch.g / InteriorGain, swatch.b / InteriorGain, 1f);
            float shine = painted ? PanelGlow : picture != null ? ScreenGlow : 0f;
            Color glow = picture != null ? new Color(shine, shine, shine, 1f)
                       : m.lamp ? new Color(swatch.linear.r * LampGlow, swatch.linear.g * LampGlow, swatch.linear.b * LampGlow, 1f)
                       : new Color(swatch.linear.r * CabinGlow, swatch.linear.g * CabinGlow, swatch.linear.b * CabinGlow, 1f);
            foreach (string p in new[] { "_BaseColor", "_Color" })
                if (mat.HasProperty(p)) mat.SetColor(p, baseColor);
            if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", glow);
            if (picture != null && mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", picture);
            if (painted)
                foreach (string p in new[] { "_BaseMap", "_MainTex" })
                    if (mat.HasProperty(p)) mat.SetTexture(p, picture);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", m.smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", m.metallic);
            mat.EnableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            AssetDatabase.CreateAsset(mat, folder + "/" + m.name + ".mat");
            Note("material " + m.name + ": interior, on the donor's '" + lit.name + "' (shader '" + (lit.shader != null ? lit.shader.name : "none") + "')" +
                 (m.lamp ? ", the lit face of a lamp" : "") +
                 (string.IsNullOrEmpty(m.page) ? "" : picture != null ? (painted ? ", painted with the panel '" : ", shows the page '") + m.page + "'" : ", NO picture for the page '" + m.page + "' (" + pictures + ")"));
            return mat;
        }

        private static Dictionary<string, Material> BuildMaterials(Meta meta, Material template, string folder, Material lit, string pictures)
        {
            Texture2D normal = Flat(folder, "Flat_Normal", new Color(1f, 0.5f, 0.5f, 0.5f), true);
            Texture2D white = Flat(folder, "Flat_White", Color.white, true);
            Dictionary<string, Material> result = new Dictionary<string, Material>();
            StringBuilder props = new StringBuilder();
            foreach (MetaMaterial m in meta.materials)
            {
                if (m.clear) continue;                          // the donor's glass takes its place (see Run)
                Color swatch;
                if (!ColorUtility.TryParseHtmlString(m.hex, out swatch)) throw new InvalidDataException("material " + m.name + ": not a colour: " + m.hex);
                if (m.interior && lit != null)
                {
                    result[m.name] = InteriorMaterial(m, lit, swatch, folder, pictures);
                    continue;
                }
                float k = m.metallic >= 0.5f ? 1f : DaylightGain;
                Color albedo = new Color(swatch.r / k, swatch.g / k, swatch.b / k, 1f);
                Color burnt = new Color(albedo.r * 0.67f, albedo.g * 0.67f, albedo.b * 0.67f, 0.1f);
                Texture2D baseMap = Flat(folder, m.name + "_BaseColor", albedo, false);
                Texture2D damage = Flat(folder, m.name + "_Damage", burnt, false);
                Texture2D metal = Flat(folder, m.name + "_Metallic", new Color(m.metallic, m.metallic, m.metallic, m.smoothness), true);

                Material mat = new Material(template);
                mat.name = m.name;
                AssetDatabase.CreateAsset(mat, folder + "/" + m.name + ".mat");
                SerializedObject so = new SerializedObject(mat);
                SerializedProperty envs = so.FindProperty("m_SavedProperties.m_TexEnvs");
                int set = 0;
                props.Length = 0;
                for (int i = 0; envs != null && i < envs.arraySize; i++)
                {
                    SerializedProperty e = envs.GetArrayElementAtIndex(i);
                    string prop = e.FindPropertyRelative("first").stringValue;
                    string lower = prop.ToLowerInvariant();
                    if (lower.StartsWith("unity_", StringComparison.Ordinal)) continue;
                    Texture2D map;
                    if (lower.Contains("normal")) map = normal;
                    else if (lower.Contains("damage")) map = damage;
                    else if (lower.Contains("metal")) map = metal;
                    else if (lower.Contains("ao") || lower.Contains("occlusion")) map = white;
                    else if (lower.Contains("basecolor") || lower.Contains("basemap") || lower.Contains("maintex") || lower.Contains("albedo") || lower.Contains("livery")) map = baseMap;
                    else map = null;
                    props.Append(prop).Append(map != null ? "=" + map.name : "=(cleared)").Append(' ');
                    e.FindPropertyRelative("second.m_Texture").objectReferenceValue = map;
                    if (map != null) set++;
                }
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(mat);
                result[m.name] = mat;
                Note("material " + m.name + ": " + set + " maps set");
            }
            Note("material maps by the shader's properties: " + props);
            AssetDatabase.SaveAssets();
            return result;
        }

        // ---------------------------------------------------------------- the prefab
        private static string PathOf(Transform t, Transform root)
        {
            if (t == root) return "";
            string s = t.name;
            while (t.parent != null && t.parent != root)
            {
                t = t.parent;
                s = t.name + "/" + s;
            }
            return s;
        }

        /// <summary>Turns a figure about its own origin so that it looks `yaw` degrees off the nose, and puts that origin at `to` in the aircraft.</summary>
        private static void Seat(Transform root, Transform t, float[] to, float yaw)
        {
            Quaternion inAircraft = Quaternion.Inverse(root.rotation) * t.rotation;
            t.rotation = root.rotation * Quaternion.Euler(0f, yaw, 0f) * inAircraft;
            t.position = root.TransformPoint(new Vector3(to[0], to[1], to[2]));
        }

        private static void SetLayer(Transform t, int layer)
        {
            foreach (Transform c in t.GetComponentsInChildren<Transform>(true)) c.gameObject.layer = layer;
        }

        private static void Rebuild(GameObject root, DesignUnit unit, Meta meta, string modelBase, ScriptableObject def, bool skin, InteriorRig rig, Material screenMaterial, float[] origin)
        {
            Component aircraft = Comp(root, "Aircraft");
            if (aircraft == null) throw new InvalidDataException("the donor's root has no Aircraft component");
            SerializedObject aso = new SerializedObject(aircraft);
            SerializedProperty definition = aso.FindProperty("definition");
            if (definition == null) throw new MissingFieldException("Aircraft.definition");
            definition.objectReferenceValue = def;
            aso.ApplyModifiedPropertiesWithoutUndo();
            root.name = unit.key;

            Dictionary<string, string> on = new Dictionary<string, string>();
            foreach (Attach a in unit.attach ?? new Attach[0]) on[a.part] = a.on;
            Vector3 place = unit.place != null && unit.place.Length == 3 ? new Vector3(unit.place[0], unit.place[1], unit.place[2]) : Vector3.zero;
            bool authoredWheelBays=unit.key=="UT_Angler" || unit.key=="UT_Skua";

            // ---- skin: the donor's outer meshes are emptied; its collision shapes and its cockpit stay
            if (skin)
            {
                int emptied = 0, kept = 0, crew = 0;
                List<string> keep = new List<string>(unit.keep ?? new string[0]), drop = new List<string>(unit.drop ?? new string[0]);
                StringBuilder keptNames = new StringBuilder();
                foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null || mf.GetComponent<MeshRenderer>() == null) continue;
                    string path = PathOf(mf.transform, root.transform).ToLowerInvariant();
                    bool stay = false;
                    for (int i = 0; i < keep.Count && !stay; i++) stay = path.Contains(keep[i].ToLowerInvariant());
                    for (int i = 0; i < drop.Count && stay; i++) stay = !path.Contains(drop[i].ToLowerInvariant());
                    if (stay)
                    {
                        kept++;
                        if (kept <= 12) keptNames.Append(kept > 1 ? ", " : "").Append(mf.name);
                        continue;
                    }
                    // (the mesh is taken away, not the renderer switched off: the game switches renderers itself)
                    mf.sharedMesh = null;
                    emptied++;
                }
                foreach (SkinnedMeshRenderer smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    crew++;
                    if (!unit.crew) smr.sharedMesh = null;
                }
                Note("skin: " + emptied + " of the donor's meshes emptied, " + kept + " kept (" + keptNames + (kept > 12 ? ", ..." : "") + "); " + crew + " crew figures " + (unit.crew ? "left as they are" : "hidden"));
                // rotor blades and fan discs: the game gives them a mesh of its own choosing while they turn (a sharp one
                // when slow, a blurred one when fast), so the meshes it chooses from are taken away as well
                int swaps = 0;
                foreach (MonoBehaviour mb in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb == null) continue;
                    SerializedObject so = new SerializedObject(mb);
                    SerializedProperty it = so.GetIterator();
                    bool changed = false;
                    while (it.Next(true))
                    {
                        if (it.propertyType != SerializedPropertyType.ObjectReference || (it.name != "slowMesh" && it.name != "fastMesh") || it.objectReferenceValue == null) continue;
                        it.objectReferenceValue = null;
                        changed = true;
                        swaps++;
                    }
                    if (changed) so.ApplyModifiedPropertiesWithoutUndo();
                }
                if (swaps > 0) Note("skin: " + swaps + " slow / fast meshes of the donor's rotor blades and fans taken away");
            }

            // ---- donor objects moved to where the model has them (its landing gear under our wheel wells)
            foreach (Move m in unit.moves ?? new Move[0])
            {
                Transform t = root.transform.Find(m.path);
                if (t == null || m.by == null || m.by.Length != 3)
                {
                    Note("move: the donor has no object '" + m.path + "' (nothing moved)");
                    continue;
                }
                Vector3 before = root.transform.InverseTransformPoint(t.position);
                t.position = root.transform.TransformPoint(before + new Vector3(m.by[0], m.by[1], m.by[2]));
                Note("move: " + m.path + " from " + before.ToString("0.00") + " to " + root.transform.InverseTransformPoint(t.position).ToString("0.00") + " in the aircraft");
            }
            // ---- the crew of an interior of our own. First the figures the donor does not bring: copies of one of its
            // own, taken while that one still sits where the donor has it - the figure and its bones only, nothing that
            // acts (no Pilot: a copy does not eject, is not hidden in the cockpit view, and stays with the aircraft).
            // Then the donor's own crew go to our seats; the pilot's eye point goes with the pilot.
            List<Renderer> copied = new List<Renderer>();
            int cockpitLayer = -1;
            if (rig != null)
            {
                Transform like = string.IsNullOrEmpty(rig.layerLike) ? null : root.transform.Find(rig.layerLike);
                if (like != null) cockpitLayer = like.gameObject.layer;
                else Note("interior: the donor has no object '" + rig.layerLike + "' to take the layer from (the pieces keep the layer of what they hang on)");
                foreach (CrewPlace c in rig.copies ?? new CrewPlace[0])
                {
                    Transform source = string.IsNullOrEmpty(c.path) ? null : root.transform.Find(c.path);
                    if (source == null || c.to == null || c.to.Length != 3)
                    {
                        Note("crew: no figure '" + c.path + "' to copy for " + c.name);
                        continue;
                    }
                    GameObject copy = UnityEngine.Object.Instantiate(source.gameObject, source.parent);
                    copy.name = c.name;
                    foreach (MonoBehaviour mb in copy.GetComponentsInChildren<MonoBehaviour>(true)) UnityEngine.Object.DestroyImmediate(mb);
                    foreach (Collider col in copy.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(col);
                    copy.transform.SetParent(root.transform, true);
                    Seat(root.transform, copy.transform, c.to, c.yaw);
                    if (cockpitLayer >= 0) SetLayer(copy.transform, cockpitLayer);
                    int figures = 0;
                    foreach (SkinnedMeshRenderer smr in copy.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        if (smr.sharedMesh == null) continue;
                        copied.Add(smr);
                        figures++;
                    }
                    Note("crew: " + c.name + " copied from " + c.path + " (" + figures + " figure), seated at " + root.transform.InverseTransformPoint(copy.transform.position).ToString("0.00") + " looking " + c.yaw.ToString("0", Inv) + " degrees off the nose");
                }
                foreach (CrewPlace c in rig.crew ?? new CrewPlace[0])
                {
                    Transform t = string.IsNullOrEmpty(c.path) ? null : root.transform.Find(c.path);
                    if (t == null || c.to == null || c.to.Length != 3)
                    {
                        Note("crew: the donor has no '" + c.path + "' (nobody moved)");
                        continue;
                    }
                    Vector3 before = root.transform.InverseTransformPoint(t.position);
                    Seat(root.transform, t, c.to, c.yaw);
                    Note("crew: " + c.path + " from " + before.ToString("0.00") + " to " + root.transform.InverseTransformPoint(t.position).ToString("0.00") + ", looking " + c.yaw.ToString("0", Inv) + " degrees off the nose");
                }
            }

            Dictionary<string, string> snap = new Dictionary<string, string>();
            foreach (Attach a in unit.attach ?? new Attach[0]) snap[a.part] = a.snap ?? "";
            List<string> skip = new List<string>(unit.skip ?? new string[0]);

            // ---- our model's pieces. Each is one object (UT_<name>, its origin on its own axis) with the finest level
            // of detail; the coarser levels are children of it, so whatever moves the piece moves all of them. A piece
            // hangs on the donor part named for it in unit.attach; a piece without a part of its own hangs under the
            // piece it belongs to (a blade under the rotor head, a tail fan under the tail boom); else on the root.
            LODGroup group = root.GetComponent<LODGroup>();
            LOD[] lods = group != null ? group.GetLODs() : new LOD[0];
            if (!group)
            {
                // 0.35 moved the donor group onto the cockpit. Keep its renderers
                // there. The exterior group must own only the newly authored parts.
                var cockpit = root.GetComponentInChildren<LODGroup>(true);
                if (!cockpit) throw new InvalidDataException("Missing donor LOD transitions");
                lods = cockpit.GetLODs();
                for (int i = 0; i < lods.Length; ++i)
                    lods[i].renderers = Array.Empty<Renderer>();
                group = root.AddComponent<LODGroup>();
            }
            if(authoredWheelBays && lods.Length==2)
            {
                // Keep the near switch and final cull. Both distant stages retain the
                // stock far renderers; our two authored distances get their own meshes.
                var middle=lods[1];
                middle.screenRelativeTransitionHeight=Mathf.Sqrt(lods[0].screenRelativeTransitionHeight*lods[1].screenRelativeTransitionHeight);
                lods=new[]{lods[0],middle,lods[1]};
            }
            List<Renderer>[] added = { new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };
            string[] suffix = { "", "_LOD1", "_LOD2" };
            int levels = skin ? Mathf.Min(3, Mathf.Max(1, lods.Length)) : 1;
            int objects = 0, missingParents = 0;
            Dictionary<string, Transform>[] src = new Dictionary<string, Transform>[levels];
            for (int level = 0; level < levels; level++)
            {
                GameObject modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(modelBase + suffix[level] + ".fbx");
                if (modelAsset == null) throw new FileNotFoundException("model not imported: " + modelBase + suffix[level] + ".fbx");
                src[level] = new Dictionary<string, Transform>();
                foreach (Transform t in modelAsset.GetComponentsInChildren<Transform>(true)) src[level][t.name] = t;
            }
            Dictionary<string, MetaObject> metaOf = new Dictionary<string, MetaObject>();
            foreach (MetaObject o in meta.objects) metaOf[o.name] = o;
            Dictionary<string, Transform> piece = new Dictionary<string, Transform>();
            Dictionary<string, Vector3> shiftOf = new Dictionary<string, Vector3>();
            Dictionary<string, Quaternion> leanOf = new Dictionary<string, Quaternion>();
            Dictionary<string, Vector3> leanAbout = new Dictionary<string, Vector3>();
            List<MetaObject> waiting = new List<MetaObject>();
            foreach (MetaObject o in meta.objects)
                if (!skip.Contains(o.name) && Source(src[0], o.name) != null) waiting.Add(o);
            bool progress = true;
            while (waiting.Count > 0 && progress)
            {
                progress = false;
                List<MetaObject> next = new List<MetaObject>();
                foreach (MetaObject o in waiting)
                {
                    string where;
                    bool own = on.TryGetValue(o.name, out where);
                    bool under = !own && !string.IsNullOrEmpty(o.parent) && metaOf.ContainsKey(o.parent) && !skip.Contains(o.parent) && Source(src[0], o.parent) != null;
                    if (under && !piece.ContainsKey(o.parent))
                    {
                        next.Add(o);                                                          // the piece it belongs under comes first
                        continue;
                    }
                    progress = true;
                    Transform parent = own ? root.transform.Find(where) : under ? piece[o.parent] : root.transform;
                    if (parent == null)
                    {
                        missingParents++;
                        Note("attach: the donor has no object '" + where + "' for " + o.name + " (hung on the root instead)");
                        parent = root.transform;
                    }
                    bool badge = o.kind == "badge";                                           // a badge place keeps its plain name: the plugin looks for it
                    GameObject go = new GameObject(badge ? o.name : "UT_" + o.name);
                    // (what belongs to the interior is drawn by the cockpit camera as well as by the outside one)
                    go.layer = o.interior && cockpitLayer >= 0 ? cockpitLayer : parent.gameObject.layer;
                    go.transform.SetParent(root.transform, false);
                    // a turning piece has to turn about the donor piece's own axle: the piece named in unit.attach is shifted
                    // onto the donor object (wholly, or keeping its height or its place along the axle), and the pieces
                    // that belong under it are shifted with it
                    Vector3 shift = Vector3.zero;
                    string how;
                    // A retracting wheel and its close-fitting bay share the model's rest coordinates.
                    // AircraftGearBuilder binds suspension and roll without shifting that rest pose onto a stock hub.
                    if (own && !(authoredWheelBays && o.kind=="wheel") && snap.TryGetValue(o.name, out how) && how.Length > 0 && parent != root.transform)
                    {
                        shift = root.transform.InverseTransformPoint(parent.position) - (place + Pivot(o));
                        if (how == "xz") shift.y = 0f;
                        else if (how == "yz") shift.x = 0f;
                        Note("snap: " + o.name + " shifted by " + shift.ToString("0.00") + " (" + how + ") onto the donor's " + parent.name);
                    }
                    else if (under) shiftOf.TryGetValue(o.parent, out shift);
                    shiftOf[o.name] = shift;
                    go.transform.localPosition = place + Pivot(o) + shift;
                    go.transform.localRotation = Quaternion.identity;
                    // A rotor has to turn about the donor's own mast, which leans (the Ibis's by more than two degrees): a rotor
                    // drawn upright would wobble on it once a turn. The rotor is leant as the donor object is - its axis
                    // onto the donor object's own axis nearest to it - and so are the pieces under it (its blades).
                    Quaternion lean = Quaternion.identity;
                    Vector3 about = Vector3.zero;
                    string snapped;
                    if (own && snap.TryGetValue(o.name, out snapped) && snapped == "xz" && parent != root.transform && o.axis != null && o.axis.Length == 3)
                    {
                        Vector3 ours = root.transform.TransformDirection(new Vector3(o.axis[0], o.axis[1], o.axis[2])).normalized, theirs = parent.up;
                        foreach (Vector3 c in new[] { parent.up, -parent.up, parent.right, -parent.right, parent.forward, -parent.forward })
                            if (Vector3.Dot(c, ours) > Vector3.Dot(theirs, ours)) theirs = c;
                        float off = Vector3.Angle(ours, theirs);
                        if (off > 0.02f && off < 20f)
                        {
                            lean = Quaternion.FromToRotation(ours, theirs);
                            about = go.transform.position;
                            Note("lean: " + o.name + " leant by " + off.ToString("0.00") + " degrees onto the axis of the donor's " + parent.name + " (and what hangs under it with it)");
                        }
                    }
                    else if (under && leanOf.TryGetValue(o.parent, out lean)) leanAbout.TryGetValue(o.parent, out about);
                    else lean = Quaternion.identity;
                    leanOf[o.name] = lean;
                    leanAbout[o.name] = about;
                    if (lean != Quaternion.identity)
                    {
                        go.transform.position = about + lean * (go.transform.position - about);
                        go.transform.rotation = lean * go.transform.rotation;
                    }
                    go.transform.SetParent(parent, true);                                     // keeps its place in the aircraft
                    AddMesh(go, Source(src[0], o.name), added[0]);
                    for (int level = 1; level < levels; level++)
                    {
                        Transform lower = Source(src[level], o.name + suffix[level]);
                        if (lower == null) continue;                                          // not in this level of detail
                        GameObject lo = new GameObject("UT_" + o.name + suffix[level]);
                        lo.layer = go.layer;
                        lo.transform.SetParent(go.transform, false);
                        AddMesh(lo, lower, added[level]);
                    }
                    piece[o.name] = go.transform;
                    objects++;
                    if (badge && o.right != null && o.right.Length == 3 && o.up != null && o.up.Length == 3)
                    {
                        // Undertow.Core/Content/FactionBadge.cs swaps the disc for the faction's badge: it finds the place by name
                        // right under the root, with two marks that say how far it reaches to the right (seen from outside) and upwards
                        go.transform.SetParent(root.transform, true);
                        Vector3 at = root.transform.InverseTransformPoint(go.transform.position);
                        Transform right = new GameObject(o.name + "_Right").transform, up = new GameObject(o.name + "_Up").transform;
                        right.SetParent(root.transform, false);
                        right.localPosition = at + new Vector3(o.right[0], o.right[1], o.right[2]);
                        up.SetParent(root.transform, false);
                        up.localPosition = at + new Vector3(o.up[0], o.up[1], o.up[2]);
                    }
                    Note("part " + o.name + " (" + o.kind + ") on '" + (own ? where : under ? "our " + o.parent : "(root)") + "' at " + root.transform.InverseTransformPoint(go.transform.position).ToString("0.00"));
                }
                waiting = next;
            }
            foreach (MetaObject o in waiting) Note("part " + o.name + " left out: the piece it belongs under (" + o.parent + ") is not in the model");

            if (unit.cabinDoorTravel != null &&
                ((unit.cabinDoorTravel.clear != null && unit.cabinDoorTravel.clear.Length > 0) ||
                 (unit.cabinDoorTravel.open != null && unit.cabinDoorTravel.open.Length > 0)))
            {
                Transform door;
                if (!piece.TryGetValue("CabinDoor", out door)) throw new InvalidDataException("cabinDoorTravel requires a CabinDoor part");
                Vector3 clear = DoorOffset(unit.cabinDoorTravel.clear), open = DoorOffset(unit.cabinDoorTravel.open);
                if (clear == Vector3.zero || open == Vector3.zero || open == clear)
                    throw new InvalidDataException("cabinDoorTravel requires three distinct positions (closed, clear, open)");
                MakeDoorMarker(root.transform, door, "UT_CabinDoorClear", clear);
                MakeDoorMarker(root.transform, door, "UT_CabinDoorOpen", open);
                Note("cabin door: authored clearance and fully open markers installed");
            }

            // ---- pieces that spin (fans): a pivot of their own whose forward axis is the axle. The plugin turns every
            // object named UT_Spin_... about that axis (Undertow.Core/Content/AircraftMotion.cs).
            int spins = 0;
            foreach (MetaObject o in meta.objects)
            {
                Transform p;
                if (o.kind != "fan" || o.axis == null || o.axis.Length != 3 || !piece.TryGetValue(o.name, out p)) continue;
                Transform pivot = new GameObject("UT_Spin_" + o.name).transform;
                pivot.gameObject.layer = p.gameObject.layer;
                pivot.SetParent(p.parent, false);
                pivot.position = p.position;
                pivot.rotation = Quaternion.LookRotation(root.transform.TransformDirection(new Vector3(o.axis[0], o.axis[1], o.axis[2])));
                p.SetParent(pivot, true);
                spins++;
            }
            if (spins > 0) Note("spin: " + spins + " fans on pivots of their own (turned by the plugin)");

            // ---- the interior's sticks and its tactical display. The game turns a stick by setting the local angles of
            // the object its Cockpit names (nought with the controls at rest), so that object - the donor's own stick,
            // its mesh emptied - is put on our stick's pivot, standing as its parent does, and our stick is hung on it.
            // The display is our own sheet with the donor's tac screen material: like the donor's it is switched on in
            // the cockpit view only (Aircraft.cockpitRenderers).
            if (rig != null)
            {
                int hung = 0;
                foreach (Rig r in rig.sticks ?? new Rig[0])
                {
                    Transform p;
                    Transform donor = string.IsNullOrEmpty(r.on) ? null : root.transform.Find(r.on);
                    if (!piece.TryGetValue(r.part, out p) || donor == null)
                    {
                        Note("stick: " + r.part + " stays still (" + (donor == null ? "the donor has no '" + r.on + "'" : "no such piece in the model") + ")");
                        continue;
                    }
                    donor.position = p.position;
                    donor.localRotation = Quaternion.identity;
                    p.SetParent(donor, true);
                    hung++;
                    Note("stick: " + r.part + " turns with the donor's " + r.on + " at " + root.transform.InverseTransformPoint(donor.position).ToString("0.00"));
                }
                if (rig.screen != null)
                {
                    // every sheet of the model that shows the game's display (kind "screen": one before each display that
                    // shows a page of it - which page, the model has laid into the sheet's texture coordinates)
                    aso.Update();
                    SerializedProperty list = aso.FindProperty("cockpitRenderers");
                    List<string> sheets = new List<string>();
                    int wanted = 0;
                    foreach (MetaObject o in meta.objects)
                    {
                        Transform p;
                        if (o.kind != "screen") continue;
                        wanted++;
                        MeshRenderer mr = piece.TryGetValue(o.name, out p) ? p.GetComponent<MeshRenderer>() : null;
                        if (mr == null || screenMaterial == null || list == null || !list.isArray) continue;
                        mr.sharedMaterials = new[] { screenMaterial };
                        mr.enabled = false;
                        added[0].Remove(mr);
                        int n = list.arraySize;
                        list.arraySize = n + 1;
                        list.GetArrayElementAtIndex(n).objectReferenceValue = mr;
                        sheets.Add(o.name);
                    }
                    aso.ApplyModifiedPropertiesWithoutUndo();
                    if (sheets.Count < wanted || wanted == 0)
                        Note("screen: " + sheets.Count + " of " + wanted + " display sheets show the game's tactical display (" +
                             (wanted == 0 ? "the model has no sheet of kind screen" : screenMaterial == null ? "the donor has no material '" + rig.screen.material + "'" : list == null || !list.isArray ? "Aircraft has no cockpitRenderers" : "a sheet is no piece of the model") + ")");
                    if (sheets.Count > 0)
                        Note("screen: " + sheets.Count + " sheets (" + string.Join(", ", sheets.ToArray()) + ") show the donor's '" + screenMaterial.name + "' in the cockpit view, each its own page of the picture (they join the aircraft's cockpit renderers)");
                }
                // ---- lamps: lit faces that are shown only while their lamp is on. Here they are switched off. Those named in
                // rig.lamps with joins: warning join the donor's own cockpit warning lights, which the game flashes on a
                // missile warning; the others are switched by the plugin, by their names (Undertow.Core/Content/CockpitDisplays.cs).
                int lamps = 0, warning = 0;
                foreach (MetaObject o in meta.objects)
                {
                    Transform p;
                    if (o.kind != "lamp" || !piece.TryGetValue(o.name, out p)) continue;
                    MeshRenderer mr = p.GetComponent<MeshRenderer>();
                    if (mr == null) continue;
                    mr.enabled = false;
                    added[0].Remove(mr);
                    lamps++;
                }
                foreach (LampRig l in rig.lamps ?? new LampRig[0])
                {
                    Transform p;
                    MeshRenderer mr = piece.TryGetValue(l.part, out p) ? p.GetComponent<MeshRenderer>() : null;
                    if (mr == null || l.joins != "warning") continue;
                    foreach (MonoBehaviour mb in root.GetComponentsInChildren<MonoBehaviour>(true))
                    {
                        if (mb == null || mb.GetType().Name != "CockpitWarningLights") continue;
                        SerializedObject so = new SerializedObject(mb);
                        SerializedProperty list = so.FindProperty("lightRenderers");
                        if (list == null || !list.isArray) continue;
                        int n = list.arraySize;
                        list.arraySize = n + 1;
                        list.GetArrayElementAtIndex(n).objectReferenceValue = mr;
                        so.ApplyModifiedPropertiesWithoutUndo();
                        warning++;
                    }
                }
                if (lamps > 0) Note("lamps: " + lamps + " lit faces, off until their lamp is on; " + warning + " joined to the donor's cockpit warning lights");
                added[0].AddRange(copied);
            }

            // ---- pieces that fold with the donor's rotor (its blades, a tail boom). The game sets a fold hinge's
            // local angles outright - nought when unfolded, unit.fold's angle when folded - so each piece gets a base
            // that stands as the aircraft does and, under it, the hinge the game turns.
            if (unit.fold != null && !string.IsNullOrEmpty(unit.fold.shaft) && unit.fold.hinges != null && unit.fold.hinges.Length > 0)
            {
                Transform shaftObject = root.transform.Find(unit.fold.shaft);
                Component shaft = shaftObject != null ? Comp(shaftObject.gameObject, "RotorShaft") : null;
                if (shaft == null) Note("fold: the donor has no RotorShaft on '" + unit.fold.shaft + "' (nothing folds)");
                else
                {
                    List<Transform> hinges = new List<Transform>();
                    List<Vector3> angles = new List<Vector3>();
                    foreach (FoldHinge h in unit.fold.hinges)
                    {
                        Transform p;
                        if (h.angle == null || h.angle.Length != 3 || !piece.TryGetValue(h.part, out p))
                        {
                            Note("fold: no piece '" + h.part + "' in the model (left out)");
                            continue;
                        }
                        Transform b = new GameObject("UT_FoldBase_" + h.part).transform;
                        b.gameObject.layer = p.gameObject.layer;
                        b.SetParent(p.parent, false);
                        b.position = p.position;
                        b.rotation = root.transform.rotation;
                        Transform f = new GameObject("UT_Fold_" + h.part).transform;
                        f.gameObject.layer = p.gameObject.layer;
                        f.SetParent(b, false);
                        p.SetParent(f, true);
                        hinges.Add(f);
                        angles.Add(new Vector3(h.angle[0], h.angle[1], h.angle[2]));
                    }
                    SerializedObject so = new SerializedObject(shaft);
                    SerializedProperty list = so.FindProperty("rotorHinges");
                    if (list == null || !list.isArray) throw new MissingFieldException("RotorShaft.rotorHinges");
                    int was = list.arraySize;
                    list.arraySize = hinges.Count;
                    for (int i = 0; i < hinges.Count; i++)
                    {
                        SerializedProperty e = list.GetArrayElementAtIndex(i);
                        e.FindPropertyRelative("hinge").objectReferenceValue = hinges[i];
                        e.FindPropertyRelative("foldAngle").vector3Value = angles[i];
                    }
                    so.ApplyModifiedPropertiesWithoutUndo();
                    Note("fold: " + hinges.Count + " of our pieces fold with the donor's rotor on '" + unit.fold.shaft + "' (in place of its own " + was + " fold hinges)");
                }
            }

            // ---- pieces turned by the donor's control surfaces. The game turns the object a ControlSurface names as its
            // visible mesh about that object's own x axis, starting from where it stands in the prefab: that object is
            // put on our hinge line (the same way round as it was) and our piece is hung on it.
            foreach (Rig r in unit.surfaces ?? new Rig[0])
            {
                Transform p;
                MetaObject o;
                Transform donor = string.IsNullOrEmpty(r.on) ? null : root.transform.Find(r.on);
                Component surface = donor != null ? Comp(donor.gameObject, "ControlSurface") : null;
                if (!piece.TryGetValue(r.part, out p) || !metaOf.TryGetValue(r.part, out o) || o.axis == null || o.axis.Length != 3 || surface == null)
                {
                    Note("surface: " + r.part + " is left fixed (" + (surface == null ? "the donor has no ControlSurface on '" + r.on + "'" : "no such piece with a hinge line in the model") + ")");
                    continue;
                }
                GameObject visible = new SerializedObject(surface).FindProperty("visibleMesh").objectReferenceValue as GameObject;
                if (visible == null)
                {
                    Note("surface: " + r.part + " is left fixed (the donor's '" + r.on + "' names no visible mesh)");
                    continue;
                }
                Transform hinge = visible.transform;
                Vector3 axis = root.transform.TransformDirection(new Vector3(o.axis[0], o.axis[1], o.axis[2])).normalized;
                if (Vector3.Dot(axis, hinge.right) < 0f) axis = -axis;
                float off = Vector3.Angle(hinge.right, axis);
                hinge.rotation = Quaternion.FromToRotation(hinge.right, axis) * hinge.rotation;
                hinge.position = p.position;
                p.SetParent(hinge, true);
                Note("surface: " + r.part + " turns with the donor's " + PathOf(hinge, root.transform) + " (its axis turned by " + off.ToString("0") + " degrees onto our hinge line)");
            }

            // ---- pieces opened by the donor's weapon bay ("bay": the object with its BayDoor) or landing gear ("gear": an
            // object the LandingGear is on or under). A bay door turns about its own forward axis by BayDoor.hingeAngle; a
            // gear door is an entry of LandingGear.gearDoors with its local angles shut and open (ours are drawn open).
            foreach (Rig r in unit.doors ?? new Rig[0])
            {
                Transform p;
                MetaObject o;
                if (!piece.TryGetValue(r.part, out p) || !metaOf.TryGetValue(r.part, out o) || o.axis == null || o.axis.Length != 3 || p.GetComponent<Renderer>() == null)
                {
                    Note("door: " + r.part + " is left as it is (no such piece with a hinge line in the model)");
                    continue;
                }
                Vector3 axis = root.transform.TransformDirection(new Vector3(o.axis[0], o.axis[1], o.axis[2])).normalized;
                Vector3 arm = p.GetComponent<Renderer>().bounds.center - p.position;        // from the hinge line to the middle of the door
                arm -= axis * Vector3.Dot(arm, axis);
                if (!string.IsNullOrEmpty(r.bay))
                {
                    Transform hinge = root.transform.Find(r.bay);
                    Component bay = hinge != null ? Comp(hinge.gameObject, "BayDoor") : null;
                    if (bay == null)
                    {
                        Note("door: " + r.part + " is left shut (the donor has no BayDoor on '" + r.bay + "')");
                        continue;
                    }
                    float angle = new SerializedObject(bay).FindProperty("hingeAngle").floatValue;
                    // the way round that lets our door drop when the donor's opens
                    if ((Quaternion.AngleAxis(angle, axis) * arm).y > (Quaternion.AngleAxis(angle, -axis) * arm).y) axis = -axis;
                    hinge.position = p.position;
                    hinge.localRotation = Quaternion.LookRotation(hinge.parent.InverseTransformDirection(axis), Vector3.up);
                    p.SetParent(hinge, true);
                    Note("door: " + r.part + " opens with the donor's weapon bay door " + r.bay + " (" + angle.ToString("0") + " degrees)");
                }
                else if (!string.IsNullOrEmpty(r.gear))
                {
                    Transform g = root.transform.Find(r.gear);
                    Component gear = null;
                    if (g != null)
                        foreach (Component c in g.GetComponentsInChildren<Component>(true))
                            if (c != null && c.GetType().Name == "LandingGear")
                            {
                                gear = c;
                                break;
                            }
                    if (gear == null)
                    {
                        Note("door: " + r.part + " is left open (the donor has no LandingGear on or under '" + r.gear + "')");
                        continue;
                    }
                    Transform hinge = new GameObject("UT_Hinge_" + r.part).transform;
                    hinge.gameObject.layer = p.gameObject.layer;
                    hinge.SetParent(p.parent, false);
                    hinge.position = p.position;
                    hinge.localRotation = Quaternion.LookRotation(hinge.parent.InverseTransformDirection(axis), Vector3.up);
                    p.SetParent(hinge, true);
                    // shut: the door lies level, its free edge towards the middle of the aircraft
                    Vector3 inward = root.transform.TransformDirection(root.transform.InverseTransformPoint(p.position).x > 0f ? Vector3.left : Vector3.right);
                    inward -= axis * Vector3.Dot(inward, axis);
                    float shut = Vector3.SignedAngle(arm, inward, axis);
                    Vector3 rest = hinge.localEulerAngles;
                    SerializedObject so = new SerializedObject(gear);
                    SerializedProperty list = so.FindProperty("gearDoors");
                    if (list == null || !list.isArray) throw new MissingFieldException("LandingGear.gearDoors");
                    int n = list.arraySize;
                    list.arraySize = n + 1;
                    SerializedProperty e = list.GetArrayElementAtIndex(n);
                    e.FindPropertyRelative("transform").objectReferenceValue = hinge;
                    e.FindPropertyRelative("closedAngle").vector3Value = new Vector3(rest.x, rest.y, shut);
                    e.FindPropertyRelative("openAngle").vector3Value = new Vector3(rest.x, rest.y, 0f);
                    so.ApplyModifiedPropertiesWithoutUndo();
                    Note("door: " + r.part + " shuts with the donor's landing gear " + PathOf(((Component)gear).transform, root.transform) + " (turns " + shut.ToString("0") + " degrees to lie shut; its " + (n + 1) + ". door)");
                }
            }

            if (group != null && lods.Length > 0)
            {
                for (int i = 0; i < lods.Length; i++)
                {
                    // a kit shows with the donor's finest level; a skin has a level of its own for each of the donor's
                    List<Renderer> mine = skin ? added[Mathf.Min(i, levels - 1)] : (i == 0 ? added[0] : new List<Renderer>());
                    if (mine.Count == 0) continue;
                    List<Renderer> all = new List<Renderer>(lods[i].renderers ?? new Renderer[0]);
                    all.AddRange(mine);
                    lods[i].renderers = all.ToArray();
                }
                group.SetLODs(lods);
                group.RecalculateBounds();
            }
            if (unit.visualAnchors != null && unit.visualAnchors.Length > 0)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                if (origin == null || origin.Length != 3) throw new InvalidDataException("Missing aircraft design-space origin for visual anchors");
                foreach (var anchor in unit.visualAnchors)
                {
                    Transform owner;
                    if (anchor == null || string.IsNullOrEmpty(anchor.name) || !names.Add(anchor.name) ||
                        anchor.point == null || anchor.point.Length != 3 || Array.Exists(anchor.point,n=>float.IsNaN(n)||float.IsInfinity(n)) ||
                        string.IsNullOrEmpty(anchor.parent) || !piece.TryGetValue(anchor.parent,out owner))
                        throw new InvalidDataException("Invalid or duplicate visual anchor on " + unit.key + ": " + (anchor == null ? "(null)" : anchor.name));
                    Vector3 shift;
                    shiftOf.TryGetValue(anchor.parent,out shift);
                    Vector3 position = place + shift + new Vector3(anchor.point[1]-origin[1],anchor.point[2]-origin[2],origin[0]-anchor.point[0]);
                    var marker = new GameObject("UT_Anchor_" + anchor.name).transform;
                    marker.SetParent(root.transform,false);
                    marker.localPosition=position;
                    // These mount faces are in signed fuselage/wing meshes that the damage
                    // builder splits between native moving parts. Preserve the artist's
                    // location while keeping the attached display on the section that owns it.
                    if (unit.key == "UT_Angler" && anchor.name == "Optic")
                        owner = piece["Turret"].parent;
                    string section = null;
                    if (unit.key == "UT_Angler" && anchor.name == "Pylon_C") section = "exhaust";
                    if (unit.key == "UT_Skua") {
                        if (anchor.name == "Inner_L" || anchor.name == "Inner_R") section = "wing2" + anchor.name.Substring(5);
                        if (anchor.name == "Outer_L" || anchor.name == "Outer_R") section = "wing3" + anchor.name.Substring(5);
                    }
                    if (section != null)
                        owner = root.GetComponentsInChildren<Component>(true).Single(c => c && c.GetType().Name == "AeroPart" && c.name == section).transform;
                    marker.SetParent(owner,true);
                    marker.gameObject.layer=owner.gameObject.layer;
                    Note("visual anchor " + anchor.name + " on " + owner.name + " at " + position.ToString("F3"));
                }
            }
            Note("prefab " + unit.key + " (" + (skin ? "skin on " : "kit on ") + unit.donor + "): " + objects + " objects of ours, " + missingParents + " without the donor part named for them; " +
                 (group != null ? lods.Length + " levels of detail" : "no LODGroup on the root"));
        }

        /// <summary>The object of that name in a model file, when it has a mesh to show.</summary>
        private static Transform Source(Dictionary<string, Transform> model, string name)
        {
            Transform s;
            if (!model.TryGetValue(name, out s)) return null;
            MeshFilter mf = s.GetComponent<MeshFilter>();
            return mf != null && mf.sharedMesh != null && s.GetComponent<MeshRenderer>() != null ? s : null;
        }

        private static void AddMesh(GameObject go, Transform source, List<Renderer> level)
        {
            go.AddComponent<MeshFilter>().sharedMesh = source.GetComponent<MeshFilter>().sharedMesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = source.GetComponent<MeshRenderer>().sharedMaterials;
            level.Add(mr);
        }

        private static Vector3 Pivot(MetaObject o)
        {
            return o.pivot != null && o.pivot.Length == 3 ? new Vector3(o.pivot[0], o.pivot[1], o.pivot[2]) : Vector3.zero;
        }

        private static Vector3 DoorOffset(float[] v)
        {
            if (v == null || v.Length != 3 || Array.Exists(v, n => float.IsNaN(n) || float.IsInfinity(n)))
                throw new InvalidDataException("cabinDoorTravel offsets must each contain three finite numbers");
            return new Vector3(v[0], v[1], v[2]);
        }

        private static void MakeDoorMarker(Transform root, Transform door, string name, Vector3 offset)
        {
            Transform marker = new GameObject(name).transform;
            marker.SetParent(door.parent, false);
            marker.position = door.position + root.TransformVector(offset);
        }
    }
}
