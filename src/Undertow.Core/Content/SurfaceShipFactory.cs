using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Undertow.Content
{
    internal static class SurfaceShipFactory
    {
        private static readonly FieldInfo HangarAircraft = AccessTools.Field(typeof(Hangar), "availableAircraft");
        private static readonly FieldInfo AirbaseSettings = AccessTools.Field(typeof(Airbase), "airbaseSettings");
        /// <summary>Core 0.0.32: the donor's own airbase name per class key ("Argus Class Frigate"...), replaced by ours.</summary>
        private static readonly Dictionary<string, string> donorAirbaseNames = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> donorUnitNames = new Dictionary<string, string>(StringComparer.Ordinal);
        private static Encyclopedia encyclopedia;
        private static bool lookedAtPack;
        private static float nextLook = float.PositiveInfinity, stopLooking;

        internal static string Description(SurfaceClass spec)
        {
            return spec.Title + " · " + spec.Faction + ". Naval aviation complement: " +
                spec.Complement + " " + AircraftUnits.AircraftName(spec.AircraftKey) + ".";
        }

        internal static void Install(Harmony harmony)
        {
            var afterLoad = AccessTools.Method(typeof(Encyclopedia), "AfterLoad", Type.EmptyTypes);
            if (afterLoad == null || HangarAircraft == null || HangarAircraft.FieldType != typeof(AircraftDefinition[]))
                throw new MissingMemberException("Nuclear Option encyclopedia or hangar contract has changed");
            var prefix = new HarmonyMethod(typeof(SurfaceShipFactory), "Register");
            prefix.priority = Priority.Last;
            harmony.Patch(afterLoad, prefix);
            harmony.Patch(AccessTools.Method(typeof(Gun),"FixedUpdate"),
                prefix:new HarmonyMethod(typeof(SurfaceAirMount),"ValidateGuidedTrigger"));
            // Core 0.0.32: a spawned ship links its attached airbase (from the prefab or a mission save) after OnEnable
            var link = AccessTools.Method(typeof(Airbase), "LinkSavedAirbase");
            if (link != null) harmony.Patch(link, postfix: new HarmonyMethod(typeof(SurfaceShipFactory), "RenameLinkedAirbase"));
            else UndertowPlugin.Log.LogWarning("Undertow: Airbase.LinkSavedAirbase not found; Fathom / Dynamo-S hangars keep the donor name");
        }

        /// <summary>
        /// Core 0.0.32 (pure): whether an attached airbase still carries the donor's name and takes the class title (the
        /// hangar selection screen showed "Argus Class Frigate" on Fathom). A name a mission gave it is kept.
        /// </summary>
        internal static bool ShouldRenameAirbase(string current, string donorAirbaseName, string donorUnitName, string title)
        {
            if (string.IsNullOrEmpty(title) || current == title) return false;
            if (current == null || current.Trim().Length == 0) return true;
            return (!string.IsNullOrEmpty(donorAirbaseName) && current == donorAirbaseName) ||
                   (!string.IsNullOrEmpty(donorUnitName) && current == donorUnitName);
        }

        /// <summary>Gives the class's airbase settings (the prefab's, or a live ship's linked save) the class title.</summary>
        private static bool NameAirbase(SavedAirbase saved, SurfaceClass spec)
        {
            if (saved == null || spec == null) return false;
            string donorAirbase, donorUnit;
            donorAirbaseNames.TryGetValue(spec.Key, out donorAirbase);
            donorUnitNames.TryGetValue(spec.Key, out donorUnit);
            if (!ShouldRenameAirbase(saved.DisplayName, donorAirbase, donorUnit, spec.Title)) return false;
            saved.DisplayName = spec.Title;
            return true;
        }

        private static void RenameLinkedAirbase(Airbase __instance)
        {
            try
            {
                if (!__instance) return;
                var escort = __instance.GetComponentInParent<SurfaceEscort>();
                if (!escort) return;
                var spec = SurfaceClass.Find(escort.UnitKey);
                if (NameAirbase(__instance.SavedAirbase, spec))
                    UndertowPlugin.Log.LogInfo("Undertow: " + escort.name + " airbase shown as \"" + spec.Title + "\"");
            }
            catch (Exception e) { UndertowPlugin.Log.LogWarning("Undertow airbase name: " + e.Message); }
        }

        // The normal encyclopedia pass also indexes these independent definitions for save/load, networking and editor selection.
        private static void Register(Encyclopedia __instance)
        {
            try
            {
                if (!__instance || __instance.ships == null) return;
                encyclopedia = __instance;
                foreach (var spec in SurfaceClass.All)
                {
                    ShipDefinition existing = __instance.ships.Find(d => d && d.jsonKey == spec.Key);
                    if (existing) continue;
                    if (!spec.Definition)
                    {
                        var donor = __instance.ships.Find(d => d && d.jsonKey == spec.Donor);
                        if (!donor || !donor.unitPrefab || !donor.unitPrefab.GetComponent<Ship>()) continue;
                        var definition = UnitFactory.CloneStockShip(spec.Key, donor);
                        // Filter the independent clone before native Turret.Awake builds its stations.
                        SurfaceAirMount.Configure(definition.unitPrefab, spec == SurfaceClass.Fathom);
                        // Core 0.0.32: the cloned hangar's airbase still read "Argus Class Frigate" / the donor destroyer's name
                        var donorBase = donor.unitPrefab.GetComponentInChildren<Airbase>(true);
                        var donorSettings = donorBase && AirbaseSettings != null ? AirbaseSettings.GetValue(donorBase) as SavedAirbase : null;
                        donorAirbaseNames[spec.Key] = donorSettings != null ? donorSettings.DisplayName : null;
                        donorUnitNames[spec.Key] = donor.unitName;
                        foreach (var airbase in definition.unitPrefab.GetComponentsInChildren<Airbase>(true))
                        {
                            var settings = AirbaseSettings != null ? AirbaseSettings.GetValue(airbase) as SavedAirbase : null;
                            if (settings != null && settings != donorSettings) NameAirbase(settings, spec);
                        }
                        definition.unitName = spec.Title + " [" + spec.Faction + "]";
                        definition.code = spec == SurfaceClass.Fathom ? "FATH" : "DYN-S";
                        definition.value = spec.Price;
                        definition.description = EncyclopediaCatalog.PlatformDescription(spec.Key, Description(spec));
                        definition.unitPrefab.AddComponent<SurfaceEscort>().Configure(spec.Key);
                        spec.Definition = definition;
                    }
                    __instance.ships.Add(spec.Definition);
                    UndertowPlugin.Log.LogInfo("Undertow: registered surface ship " + spec.Key + " from installed " + spec.Donor);
                }
                nextLook = 0f;
                stopLooking = Time.realtimeSinceStartup + 180f;
            }
            catch (Exception e) { UndertowPlugin.Log.LogError("Undertow surface registration: " + e); }
        }

        internal static void AddAircraft(Hangar hangar, AircraftDefinition aircraft)
        {
            if (!aircraft || !AircraftUnits.ShouldIncludeAircraftInRoster(aircraft.jsonKey)) return;
            var old = hangar.GetAvailableAircraft();
            if (old == null || old.Length == 0 || Array.IndexOf(old, aircraft) >= 0) return;
            var expanded = new AircraftDefinition[old.Length + 1];
            Array.Copy(old, expanded, old.Length);
            expanded[old.Length] = aircraft;
            HangarAircraft.SetValue(hangar, expanded);
        }

        // Blueprinter contributes the aircraft and cosmetic models after the game's first lookup pass.
        internal static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (now < nextLook || !encyclopedia || encyclopedia.aircraft == null) return;
            nextLook = now + 0.5f;
            try
            {
                bool changed = false, planesReady = true;
                foreach (var spec in SurfaceClass.All)
                {
                    if (!spec.Aircraft)
                    {
                        spec.Aircraft = encyclopedia.aircraft.Find(d => d && d.jsonKey == spec.AircraftKey);
                        if (spec.Aircraft) changed = true;
                        else planesReady = false;
                    }
                }
                if (!lookedAtPack && BindArt()) { lookedAtPack = true; changed = true; }
                if (changed)
                    foreach (var ship in Resources.FindObjectsOfTypeAll<SurfaceEscort>()) ship.Refresh();
                if ((planesReady && lookedAtPack) || now >= stopLooking) nextLook = float.PositiveInfinity;
            }
            catch (Exception e)
            {
                nextLook = float.PositiveInfinity;
                UndertowPlugin.Log.LogError("Undertow surface assets: " + e);
            }
        }

        private static bool BindArt()
        {
            string marker = SurfaceClass.Fathom.Equipment[0].VisualPath;
            foreach (var pack in AssetBundle.GetAllLoadedAssetBundles())
            {
                if (!pack.Contains(marker)) continue;
                foreach (var spec in SurfaceClass.All)
                {
                    foreach (var item in spec.Equipment)
                    {
                        item.VisualPrefab = pack.LoadAsset<GameObject>(item.VisualPath);
                        if (!item.VisualPrefab) UndertowPlugin.Log.LogWarning("Undertow surface equipment missing " + item.VisualPath);
                    }
                    string path = "assets/blueprinter/mods/undertow/surfacevisuals/" + spec.ArtFolder + "/" + spec.ArtFolder;
                    if (pack.Contains(path + ".prefab")) spec.Hull = pack.LoadAsset<GameObject>(path + ".prefab");
                    if (pack.Contains(path + "_sections.prefab")) spec.Sections = pack.LoadAsset<GameObject>(path + "_sections.prefab");
                    if (pack.Contains(path + "_dress.prefab")) spec.Dressing = pack.LoadAsset<GameObject>(path + "_dress.prefab");
                }
                // Core 0.0.31: a missing signed hull falls back to the stock donor model; say so plainly in the log
                var bound = new System.Collections.Generic.List<string>();
                foreach (var spec in SurfaceClass.All)
                {
                    string path = "assets/blueprinter/mods/undertow/surfacevisuals/" + spec.ArtFolder + "/" + spec.ArtFolder;
                    if (!spec.Hull)
                        UndertowPlugin.Log.LogWarning("Undertow: signed hull prefab missing for " + spec.Key + " (" + path +
                            ".prefab not in pack " + pack.name + "); it will show the stock " + spec.Donor + " model");
                    else if (!spec.Sections)
                        UndertowPlugin.Log.LogWarning("Undertow: signed hull sections missing for " + spec.Key + " (" + path +
                            "_sections.prefab not in pack " + pack.name + "); damage uses the native sections");
                    if (spec.Hull) bound.Add(spec.Key + (spec.Sections ? "" : " (hull only)"));
                }
                if (bound.Count > 0)
                    UndertowPlugin.Log.LogInfo("Undertow: bound signed hull prefabs for " + string.Join(" / ", bound.ToArray()) +
                        " from pack " + pack.name);
                return true;
            }
            return false;
        }
    }
}
