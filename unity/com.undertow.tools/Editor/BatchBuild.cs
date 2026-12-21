using System;
using System.IO;
using System.Linq;
using Blueprinter;
using UnityEditor;
using UnityEngine;

namespace Undertow.Tools
{
    /// <summary>
    /// Building a Blueprinter mod from Unity's batch mode: the same public methods as the windows
    /// Blueprinter > Import Source ZIP and Blueprinter > Mod Builder call.
    ///
    ///   Unity.exe -batchmode -quit -projectPath &lt;project&gt; -logFile &lt;log&gt; -executeMethod Undertow.Tools.BatchBuild.&lt;Step&gt; ...
    ///     ImportSourceZip  -utZip &lt;file.source.zip&gt;
    ///     BuildMod         -utMod &lt;folder name under Assets/Blueprinter/Mods&gt; -utName &lt;display name&gt; -utVersion 0.1.0 -utOut &lt;folder&gt;
    ///     ListMods
    ///
    /// What a build produces: &lt;display name&gt;_&lt;version&gt;.nobp, which is the mod's asset bundle. It holds the mod's own
    /// assets and a manifest; every ShipDefinition (and aircraft, vehicle, missile, building, scenery definition and
    /// weapon mount) in the mod folder is listed in that manifest, and the Blueprinter plugin adds those to the game's
    /// encyclopedia when it loads the file. Game assets (the _PLACEHOLDER copies) are left out and matched up again at
    /// run time. Code is never part of the file: a mod's DLL is loaded by BepInEx as usual.
    /// </summary>
    public static class BatchBuild
    {
        public static void Verify063()
        {
            string[] ReadPaths(string file)
            {
                var bundle = AssetBundle.LoadFromFile(file);
                if (!bundle) throw new InvalidDataException(file);
                try { return bundle.GetAllAssetNames(); }
                finally { bundle.Unload(true); }
            }
            bool Retired(string path) => path.Contains("gorgon") || path.Contains("sh90") ||
                path.Contains("sh-90") || path.Contains("mp-25");
            var previous = ReadPaths(Arg("-utPrevious"));
            var current = ReadPaths(Arg("-utPack"));
            var keep = previous.Where(path => !Retired(path)).ToArray();
            if (keep.Length == previous.Length || current.Any(Retired) || keep.Except(current).Any())
                throw new InvalidDataException("Unexpected asset changes after aircraft retirement");
            foreach (string id in new[]{"angler","skua","murmur","scylla","warden","maelstrom","buoyrack20"})
                if (!current.Any(path => path.EndsWith("/ut_" + id + ".asset")))
                    throw new InvalidDataException("Missing definition " + id);
            Debug.Log("[Undertow] Kept " + keep.Length + " asset paths from 0.11.0");
            VerifyBaselineVisuals();
        }

        // Triangle counts from the 0.10.12 readback, before the loose-model refits.
        public static void VerifyBaselineVisuals()
        {
            var bundle = AssetBundle.LoadFromFile(Arg("-utPack"));
            if (!bundle) throw new InvalidDataException("Missing Undertow bundle");
            try
            {
                string[] models = {
                    "st_lt324 1080 426", "st_lt324g 1155 506", "st_ht533 1072 400", "st_wh650 974 538",
                    "st_riptide 1020 480", "st_sailfish 780 400", "st_rdt22 600 306", "st_ashm300t 680 380",
                    "st_dcb200 1172 506", "st_att16 856 368", "st_atr10 622 346", "st_irms2u 284 252",
                    "st_sd5 1173 428", "st_nm2 513 304", "st_td1 646 310", "st_md6 670 320",
                    "st_poseidon 1540 606", "st_slb36 980 420", "st_slb36_marker 483 234", "st_slb36_echo 488 264",
                    "ut_fathom 3008 1380 1061", "ut_dynamos 2722 1230 720"
                };
                var paths = bundle.GetAllAssetNames();
                foreach (var model in models)
                {
                    var spec = model.Split(' ');
                    var id = spec[0];
                    var path = paths.Single(p => p.EndsWith("/" + id + "/" + id + ".prefab"));
                    var prefab = bundle.LoadAsset<GameObject>(path);
                    var lods = prefab.GetComponent<LODGroup>().GetLODs();
                    if (lods.Length != spec.Length - 1) throw new InvalidDataException(id + " LOD count");
                    for (int i = 0; i < lods.Length; ++i)
                    {
                        long count = 0;
                        foreach (var r in lods[i].renderers)
                        {
                            var mesh = r.GetComponent<MeshFilter>().sharedMesh;
                            // Hull fittings also have solid-colour materials with no atlas.
                            if (!mesh || mesh.subMeshCount != r.sharedMaterials.Length ||
                                r.sharedMaterials.Any(m => !m || !m.shader || (id.StartsWith("st_") &&
                                    (!m.GetTexture("_BaseMap") || !m.GetTexture("_MetallicGlossMap")))))
                                throw new InvalidDataException(id + " missing mesh or material on " + r.name);
                            for (int j = 0; j < mesh.subMeshCount; ++j) count += mesh.GetIndexCount(j)/3;
                        }
                        if (count != long.Parse(spec[i+1])) throw new InvalidDataException(id + " LOD " + i + ": " + count);
                    }
                    Debug.Log("[Undertow] 0.10.12 geometry verified " + model);
                }
                Debug.Log("[Undertow] BUILD STEP DONE: 20 stores and two surface models match the baseline");
            }
            finally { bundle.Unload(true); }
        }

        internal static void CopyDonor(string source, string path)
        {
            if (!AssetDatabase.CopyAsset(source, path)) throw new IOException("Could not copy " + source);
#if UNITY_6000_0_OR_NEWER
            // AssetRipper exported UniversalAdditionalLightData as a DLL type.
            // The editor supplies the same class as a package MonoScript.
            const string dll = "m_Script: {fileID: -1431003440, guid: c88ab7b37c4f350242674d2efd621c19, type: 3}";
            string yaml = File.ReadAllText(path);
            if (!yaml.Contains(dll)) return;
            string guid = AssetDatabase.AssetPathToGUID("Packages/com.unity.render-pipelines.universal/Runtime/UniversalAdditionalLightData.cs");
            if (string.IsNullOrEmpty(guid)) throw new InvalidDataException("Missing URP additional light script");
            File.WriteAllText(path, yaml.Replace(dll, "m_Script: {fileID: 11500000, guid: " + guid + ", type: 3}"));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
#endif
        }

        private static string Arg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        private static void Fail(string message)
        {
            Debug.LogError("[Undertow] BUILD FAILED: " + message);
            if (Application.isBatchMode) EditorApplication.Exit(2);
        }

        public static void ImportSourceZip()
        {
            string zip = Arg("-utZip");
            if (string.IsNullOrEmpty(zip) || !File.Exists(zip))
            {
                Fail("no source zip at " + zip);
                return;
            }
            SourceImportSession session = SourceImporter.CreateSession(zip);
            if (session == null)
            {
                Fail("Blueprinter could not read " + zip);
                return;
            }
            int unresolved = 0;
            foreach (SourceImportItem item in session.Mappings)
                if (item.Replacement == null)
                {
                    unresolved++;
                    Debug.LogWarning("[Undertow] unresolved reference in the source zip: " + item.DisplayName);
                }
            SourceImporter.ApplyImport(session);
            AssetDatabase.Refresh();
            Debug.Log("[Undertow] BUILD STEP DONE: imported " + session.ArchiveFiles.Count + " files from " + Path.GetFileName(zip) + ", " + session.Mappings.Count +
                      " references (" + unresolved + " unresolved); mods now: " + string.Join(", ", BlueprinterAssets.GetModNames()));
        }

        public static void BuildMod()
        {
            string mod = Arg("-utMod");
            string output = Arg("-utOut");
            string name = Arg("-utName") ?? mod;
            string version;
            if (string.IsNullOrEmpty(mod) || Array.IndexOf(BlueprinterAssets.GetModNames(), mod) < 0)
            {
                Fail("no mod folder '" + mod + "' under " + BlueprinterSettings.ModRootFolder + " (there are: " + string.Join(", ", BlueprinterAssets.GetModNames()) + ")");
                return;
            }
            if (!ModBuilder.ValidateVersion(Arg("-utVersion") ?? ModInfo.DefaultVersion, out version, true))
            {
                Fail("the mod version has to look like 1.2.3");
                return;
            }
            if (string.IsNullOrEmpty(output))
            {
                Fail("-utOut <folder> is missing");
                return;
            }
            output = Path.GetFullPath(output);
            string assets = Path.GetFullPath("Assets");
            if (output.StartsWith(assets, StringComparison.OrdinalIgnoreCase))
            {
                Fail("the output folder has to lie outside the project's Assets folder");
                return;
            }
            DateTime started = DateTime.UtcNow;
            ModBuilder.Build(mod, name, version, output);
            // ModBuilder reports its own failures to the log and returns: what counts is whether the file is there and new
            string file = Path.Combine(output, BlueprinterAssets.SanitizeFileName(name + "_" + version) + ".nobp");
            if (!File.Exists(file) || File.GetLastWriteTimeUtc(file) < started.AddSeconds(-2))
            {
                Fail("Blueprinter did not write " + file + " (see its messages above)");
                return;
            }
            ModInfo.Save(mod, name, version);
            Debug.Log("[Undertow] BUILD STEP DONE: " + file + " (" + new FileInfo(file).Length + " bytes) from " + BlueprinterAssets.GetModAssetPaths(mod).Length + " mod assets");
        }

        public static void ListMods()
        {
            string[] mods = BlueprinterAssets.GetModNames();
            foreach (string mod in mods)
                Debug.Log("[Undertow] mod " + mod + ": " + string.Join("; ", BlueprinterAssets.GetModAssetPaths(mod)));
            Debug.Log("[Undertow] BUILD STEP DONE: " + mods.Length + " mods");
        }
    }
}
