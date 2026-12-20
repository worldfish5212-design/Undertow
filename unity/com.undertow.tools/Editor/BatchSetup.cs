using System;
using System.IO;
using Blueprinter;
using UnityEditor;
using UnityEngine;

namespace Undertow.Tools
{
    /// <summary>
    /// The steps of Blueprinter's "Project Setup" window for Unity's batch mode, so that setting the project up does
    /// not need anybody to click through file dialogs:
    ///
    ///   Unity.exe -batchmode -quit -projectPath &lt;project&gt; -logFile &lt;log&gt; -executeMethod Undertow.Tools.BatchSetup.&lt;Step&gt;
    ///             [-utGameExe &lt;...\NuclearOption.exe&gt;] [-utGameVersion 0.34.6] [-utExport &lt;...\ExportedProject\Assets&gt;]
    ///
    /// One step per run (a step that brings in assemblies ends in a script reload). The steps call the same public
    /// methods as the window's buttons: GameAssemblies.Import, AssetRipperImporter.Import, OpReferenceIndex.Refresh,
    /// ModBuilder.BuildGameAssets.
    ///
    /// The window shows a notice before it offers these steps, to be acknowledged with "I Understand": the tool is
    /// unofficial, game updates can break a project, and the game files it copies into _donotship and
    /// Packages/nuclearoption must never be redistributed. Running the steps from here skips that click, so run them
    /// only for somebody who has read the notice and agreed to it.
    /// </summary>
    public static class BatchSetup
    {
        private static string Arg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        private static void Fail(string message)
        {
            Debug.LogError("[Undertow] SETUP FAILED: " + message);
            if (Application.isBatchMode) EditorApplication.Exit(2);
        }

        public static void ImportGameAssemblies()
        {
            string exe = Arg("-utGameExe");
            string managed;
            if (!GameAssemblies.TryGetManagedFolder(exe, out managed))
            {
                Fail("not a Nuclear Option executable: " + exe);
                return;
            }
            string version;
            if (!ModBuilder.ValidateVersion(Arg("-utGameVersion") ?? "0.34.6", out version))
            {
                Fail("the game version has to look like 0.34.6");
                return;
            }
            GameAssemblies.Import(managed, version);
            Debug.Log("[Undertow] SETUP STEP DONE: game assemblies imported for version " + version);
        }

        public static void ImportGameAssets()
        {
            string export = Arg("-utExport");
            if (string.IsNullOrEmpty(export) || !AssetRipperImporter.IsAssetsFolder(export))
            {
                Fail("not an AssetRipper ExportedProject/Assets folder: " + export);
                return;
            }
            if (!GameAssemblies.IsInstalled)
            {
                Fail("import the game assemblies first");
                return;
            }
            AssetRipperImporter.Import(export);
            Debug.Log("[Undertow] SETUP STEP DONE: game assets imported from " + export);
        }

        private const string TmpSettings = "Assets/TextMesh Pro/Resources/TMP Settings.asset";

        /// <summary>
        /// What the editor offers with a prompt the first time a text asset is touched ("Import TMP Essentials"); the
        /// guide says to accept it, and never the examples. The same package file the menu entry
        /// Window > TextMeshPro > Import TMP Essential Resources imports, without its dialog.
        ///
        /// Importing a package finishes on a later editor tick, so this step must run WITHOUT -quit: it ends the editor
        /// itself once the import has completed or failed.
        /// </summary>
        public static void ImportTmpEssentials()
        {
            if (File.Exists(TmpSettings))
            {
                Debug.Log("[Undertow] SETUP STEP DONE: TMP essentials were already there");
                Quit(0);
                return;
            }
            UnityEditor.PackageManager.PackageInfo tmp = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.unity.textmeshpro");
            if (tmp == null) tmp = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.unity.ugui");
            string package = tmp != null ? Path.Combine(tmp.resolvedPath, "Package Resources", "TMP Essential Resources.unitypackage") : null;
            if (package == null || !File.Exists(package))
            {
                Fail("TextMesh Pro's essential resources package was not found (" + package + ")");
                return;
            }
            AssetDatabase.importPackageCompleted += delegate(string name)
            {
                AssetDatabase.Refresh();
                if (File.Exists(TmpSettings))
                {
                    Debug.Log("[Undertow] SETUP STEP DONE: TMP essentials imported (" + name + ")");
                    Quit(0);
                }
                else Fail("the TMP essentials import finished but " + TmpSettings + " is missing");
            };
            AssetDatabase.importPackageFailed += delegate(string name, string error) { Fail("TMP essentials import failed: " + error); };
            AssetDatabase.importPackageCancelled += delegate(string name) { Fail("TMP essentials import was cancelled"); };
            Debug.Log("[Undertow] importing " + package);
            AssetDatabase.ImportPackage(package, false);
        }

        private static void Quit(int code)
        {
            if (Application.isBatchMode) EditorApplication.Exit(code);
        }

        public static void RefreshOpReferences()
        {
            OpReferenceIndex.Refresh();
            AssetDatabase.SaveAssets();
            Debug.Log("[Undertow] SETUP STEP DONE: op references refreshed");
        }

        public static void BuildDoNotShip()
        {
            if (!AssetDatabase.IsValidFolder(BlueprinterSettings.GameAssetRootFolder))
            {
                Fail("no imported game assets (" + BlueprinterSettings.GameAssetRootFolder + ")");
                return;
            }
            ModBuilder.BuildGameAssets();
            Debug.Log("[Undertow] SETUP STEP DONE: _donotship built");
        }

        /// <summary>Where the project stands; changes nothing.</summary>
        public static void Report()
        {
            string root = BlueprinterSettings.GameAssetRootFolder;
            int assets = AssetDatabase.IsValidFolder(root) ? AssetDatabase.FindAssets(string.Empty, new[] { root }).Length : 0;
            string mods = BlueprinterSettings.ModRootFolder;
            string[] modFolders = AssetDatabase.IsValidFolder(mods) ? AssetDatabase.GetSubFolders(mods) : new string[0];
            Debug.Log("[Undertow] SETUP REPORT: Unity " + Application.unityVersion + "; game assemblies installed=" + GameAssemblies.IsInstalled + " (game version '" +
                      GameAssemblies.InstalledGameVersion + "'); imported game assets=" + assets + "; mods: " + (modFolders.Length == 0 ? "none" : string.Join(", ", modFolders)) +
                      "; project " + Path.GetFullPath("."));
        }
    }
}
