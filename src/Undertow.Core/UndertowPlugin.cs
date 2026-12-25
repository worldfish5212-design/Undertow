// Undertow - an underwater warfare domain for Nuclear Option.
// Core plugin: registers the new units and runs the server-side systems.
// Builds with the .NET Framework csc (C# 5), see build.ps1.

using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Undertow.SelfTest")]
[assembly: System.Reflection.AssemblyVersion("0.0.67.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.0.67.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("0.0.67.0")]

namespace Undertow
{
    internal static class GameEncyclopedia
    {
        // AfterLoad publishes Lookup before FinishLoad assigns instance. Get logs until then.
        private static readonly ResourcesAsyncLoader<Encyclopedia> Loader =
            (ResourcesAsyncLoader<Encyclopedia>)AccessTools.Field(typeof(Encyclopedia), "loader").GetValue(null);

        internal static Encyclopedia Current
        {
            get { return Encyclopedia.Lookup != null && Loader.IsLoaded ? Encyclopedia.i : null; }
        }
    }

    [BepInPlugin(Id, "Undertow", Version)]
    public class UndertowPlugin : BaseUnityPlugin
    {
        public const string Id = "com.undertow.core";
        public const string PluginVersion = "0.0.67.0";
        public const string Version = PluginVersion;

        internal static ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;
            Install("platform configuration", delegate
            {
                Platform.PlatformConfiguration.Load(System.IO.Path.Combine(Paths.ConfigPath, "Undertow"),
                    delegate(string message) { Logger.LogWarning(message); });
                Logger.LogInfo("Undertow platform configuration SHA-256: " + Platform.PlatformConfiguration.EffectiveHash);
            });
            Harmony harmony = new Harmony(Id);
            if (BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("com.nikkorap.blueprinter"))
                Install("0.35 bundle references", delegate { Content.Pack035.Install(harmony); });
            Install("harbor practice mission", delegate { Content.HarborPracticeMission.Install(harmony); });
            Install("campaign missions", delegate { Content.UndertowCampaignMissions.Install(harmony); });
            Install("mission water settings", delegate { Ocean.MissionWater.Install(gameObject, harmony); });
            Install("loading tips", delegate { Display.LoadingHints.Install(harmony); });
            Install("buoy ground service", Display.BuoyServiceMenu.Install);
            Install("native hull fracture", delegate { Content.HullFracture.Install(harmony); });
            Install("K99B settings",delegate { Boss.K99BWave.Bind(Config); });
            Install("optional payload inventory", delegate { Stores.StrategicPayloadBay.Bind(Config); });
            Install("aircraft controls", delegate { Content.AircraftMotion.BindCabinDoorKey(Config); });
            Install("unit factory", delegate { Content.UnitFactory.Install(harmony); });
            Install("aircraft roster", delegate { Content.AircraftUnits.InstallRoster(harmony); });
            Install("surface ship definitions", delegate { Content.SurfaceShipFactory.Install(harmony); });
            Install("Greycape base", delegate { Content.GreycapeFactory.Install(harmony); });
            Install("facility visibility", delegate { Content.BuildingShell.Install(harmony); });
            Install("game shockwaves", delegate { Content.SubmarineShock.Install(harmony); });
            Install("coastal stations", delegate { Content.ShoreFacilityFactory.Install(harmony); });
            Install("player submarine ownership", delegate {
                var delay = Config.Bind("Harbor", "DisconnectReturnToDockSeconds", Stores.DisconnectRecovery.DefaultReturnToDockSeconds,
                    new ConfigDescription("Seconds before a safe private boat returns to dock. Zero keeps it on patrol.",
                        new AcceptableValueRange<float>(0f, 3600f)));
                Stores.DisconnectRecovery.ReturnToDockSeconds = delay.Value;
                delay.SettingChanged += delegate { Stores.DisconnectRecovery.ReturnToDockSeconds = delay.Value; };
                Stores.FleetRegistry.CrossSessionFleet = Config.Bind("Harbor","CrossSessionFleet",false,
                    "Carry privately commissioned submarines into subsequent missions.").Value;
                Stores.FleetDock.ObserveDonations(harmony);
                Stores.FleetRegistry.NuclearLimit = Config.Bind("Harbor", "PlayerNuclearSubmarinesPerFaction", 2,
                    "Maximum number of player-owned nuclear-powered submarines per faction in this profile.").Value;
            });
            Install("submarine registry", delegate { Platform.SubmarineRegistry.Install(harmony); });
            Install("bathymetry", delegate { Ocean.BathymetryBuilder.Install(); });
            Install("stock targeting", delegate
            {
                Platform.SubmarinePlatform.StockTargetDepthMargin = Config.Bind("Rules", "StockTargetDepthMarginMetres", 3f, new ConfigDescription(
                    "Metres the keel can descend below its surfaced draft while the submarine remains a valid target for stock weapons.",
                    new AcceptableValueRange<float>(0f, float.MaxValue))).Value;
                Platform.StockTargeting.Install(harmony);
            });
            Install("depth protection", delegate
            {
                Platform.DepthProtection.Enabled = Config.Bind("Rules", "DepthProtection", true,
                    "Absorb piercing, blast and fire damage reaching a submerged hull, including stray rounds and weapons launched before diving.").Value;
                Platform.DepthProtection.ImmuneBelow = Config.Bind("Rules", "DepthProtectionMetres", 5f, "Depth of the top of the hull from which damage protection applies.").Value;
                Platform.DepthProtection.Install(harmony);
            });
            Install("helm station", delegate { Helm.HelmStation.Install(Config); });
            Install("submarine tactical AI", delegate { AI.SubmarineTacticalAI.Bind(Config); });
            Install("ASW surface ship AI", delegate { AI.AswSurfaceAI.Bind(Config); });
            Install("ASW aircraft AI", delegate { AI.AswAircraftAI.Bind(Config); });
            Install("ASW AI navigation hints", delegate { AI.AswAiNavigation.Install(harmony, Config); });
            Install("underwater atmosphere", delegate { Display.UnderwaterAtmosphere.Install(gameObject,harmony); });
            Install("underwater free camera", delegate { Platform.UnderwaterFreeCamera.Install(harmony); });
            Install("stock missile handoff", delegate { Stores.StockMissileHandoff.Install(harmony); });
            Install("submarine cold launch", delegate { Stores.SubLaunchColdLaunch.Install(harmony); });
            Install("encyclopedia catalog", delegate { Content.EncyclopediaCatalog.Install(harmony); });
            Install("native torpedo definitions", delegate { Content.TorpedoUnitFactory.Install(harmony); });
            Install("native torpedo bodies", delegate { Stores.TorpedoEntity.Install(harmony); });
            Install("submarine map", delegate { Display.SubmarineMapFog.Install(harmony); });
            Install("map attack line", delegate { Display.MapTooltipBridge.Install(harmony); });
            Install("sonar HUD markers", delegate { Display.SonarHudMarkers.Install(harmony); });
            Install("standard ASW racks", delegate { Content.AswLoadoutExpander.Install(harmony); });
            Install("platform configuration network", Platform.PlatformConfigNetwork.Install);
            Logger.LogInfo("Undertow " + Version + " loaded.");
        }

        private void OnDestroy() { Boss.K99BGlbLoader.Clear(); }

        private void Update()
        {
            Boss.K99BGlbLoader.Tick();
            // takes over the content pack's units once Blueprinter has added them (does nothing otherwise)
            Content.RefitMedia.RefreshVoices();
            Stores.FleetRegistry.CheckSession();
            Content.UnitFactory.Tick();
            Content.NuclearEffects.WarmCache();
            Content.NuclearEffects.TickBlasts();
            Content.SurfaceShipFactory.Tick();
            Content.GreycapeFactory.Tick();
            Content.ShoreFacilityFactory.Tick();
        }

        /// <summary>One failing module must not take the others down with it (a game update usually breaks one patch point).</summary>
        private void Install(string what, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Logger.LogError("Undertow: " + what + " could not be installed: " + ex);
            }
        }
    }
}
