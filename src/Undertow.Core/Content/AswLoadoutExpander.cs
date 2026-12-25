using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Undertow.Acoustics;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>The airborne ASW class an aircraft is given standard depth-charge / torpedo racks for (Pass 3A-2).</summary>
    public enum AircraftAswTier { None, Helicopter, LightAttacker, MultiroleFighter, HeavyPatrol }

    /// <summary>One standard airborne ASW rack: its key on the native loadout, its store and how many, its masses.</summary>
    public sealed class AswMountSpec
    {
        public readonly string Key, Model, DisplayName;
        public readonly int Count;
        /// <summary>One store's mass, and the empty rack's, kg.</summary>
        public readonly float StoreMassKg, RackMassKg;
        /// <summary>The loaded rack's drag and radar cross-section (the empty rack carries a quarter of each).</summary>
        public readonly float Drag, Rcs;

        public AswMountSpec(string key, string model, int count, string displayName, float storeMassKg, float rackMassKg)
        {
            Key = key;
            Model = model;
            Count = count;
            DisplayName = displayName;
            StoreMassKg = storeMassKg;
            RackMassKg = rackMassKg;
            float size = (float)Math.Pow(Math.Max(1f, storeMassKg) / 200f, 2.0 / 3.0);
            Drag = 0.004f * count * size;
            Rcs = 0.01f * count * size;
        }

        /// <summary>The loaded rack's mass, kg.</summary>
        public float LoadedMassKg { get { return RackMassKg + Count * StoreMassKg; } }
    }

    /// <summary>
    /// What a standard rack's prefab says it carries (Pass 3A-2): <see cref="AirStoreWeapon"/> hangs that many real store
    /// models on the spawned rack (UT_VisualStores / UT_Item_n) before it counts them onto the native weapon wheel.
    /// </summary>
    public sealed class AswStoreRackMarker : MonoBehaviour
    {
        public string Model;
        public int Count;
    }

    /// <summary>
    /// Pass 3A-2: standard airborne ASW racks (DCB-200 / DCB-500 / DCB-1500 / DCB-C6 depth charges, LT-324 / LT-324G
    /// torpedoes) offered on every suitable stock and mod aircraft's loadout. The racks are real WeaponMounts made in the
    /// game's own Encyclopedia.AfterLoad pass (before the stock code indexes weaponMounts for lookups, saves and the
    /// network, the same on every peer), appended - never reordered, never replacing - to the hardpoint sets the pure
    /// rules below pick for the aircraft's class. Spawned, a rack hangs its stores' 3D models and becomes a station of
    /// the native weapon wheel (<see cref="AirStoreWeapon"/>). The stock AI never picks them for its own loadouts.
    /// </summary>
    public static class AswLoadoutExpander
    {
        public static readonly AswMountSpec[] Catalog =
        {
            new AswMountSpec("UT_Air_Std_dcb200_x1", "DCB-200", 1, "DCB-200 ×1", 200f, 12f),
            new AswMountSpec("UT_Air_Std_dcb200_x2", "DCB-200", 2, "DCB-200 ×2", 200f, 24f),
            new AswMountSpec("UT_Air_Std_dcb200_x4", "DCB-200", 4, "DCB-200 ×4", 200f, 45f),
            new AswMountSpec("UT_Air_Std_dcb500_x1", "DCB-500", 1, "DCB-500 ×1", 500f, 20f),
            new AswMountSpec("UT_Air_Std_dcb500_x2", "DCB-500", 2, "DCB-500 ×2", 500f, 40f),
            new AswMountSpec("UT_Air_Std_dcb500_x4", "DCB-500", 4, "DCB-500 ×4", 500f, 75f),
            new AswMountSpec("UT_Air_Std_dcb1500_x1", "DCB-1500", 1, "DCB-1500 ×1", 1500f, 40f),
            new AswMountSpec("UT_Air_Std_dcb1500_x2", "DCB-1500", 2, "DCB-1500 ×2", 1500f, 80f),
            new AswMountSpec("UT_Air_Std_dcbc6_x1", "DCB-C6", 1, "DCB-C6 ×1", 520f, 22f),
            new AswMountSpec("UT_Air_Std_dcbc6_x2", "DCB-C6", 2, "DCB-C6 ×2", 520f, 44f),
            new AswMountSpec("UT_Air_Std_dcbc6_x4", "DCB-C6", 4, "DCB-C6 ×4", 520f, 80f),
            new AswMountSpec("UT_Air_Std_lt324_x1", "LT-324", 1, "LT-324 ×1", 235f, 18f),
            new AswMountSpec("UT_Air_Std_lt324g_x1", "LT-324G", 1, "LT-324G ×1", 275f, 22f),
            new AswMountSpec("UT_Air_Std_dcbn15_x1", "DCB-N15", 1, "DCB-N15 ×1 (15 kt)", 850f, 35f),
            new AswMountSpec("UT_Air_Std_dcbn15_x2", "DCB-N15", 2, "DCB-N15 ×2 (15 kt)", 850f, 65f),
            new AswMountSpec("UT_Air_Std_dcbn15_x4", "DCB-N15", 4, "DCB-N15 ×4 (15 kt)", 850f, 120f)
        };

        /// <summary>The catalogue entry of a rack key, or null.</summary>
        public static AswMountSpec SpecFor(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            for (int i = 0; i < Catalog.Length; i++) if (Catalog[i].Key == key) return Catalog[i];
            foreach(var spec in HeavyTorpedoRack.Catalog)if(spec.Key==key)return spec;
            foreach(var bay in DepthBay.All)if(bay.Spec.Key==key)return bay.Spec;
            return null;
        }

        // ---------------------------------------------------------------- pure rules (no engine calls; checked offline)

        private static bool KeyHas(string key, string[] names)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < names.Length; i++)
                if (key.IndexOf(names[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static readonly string[] RotaryKeys = { "UH-90", "SAH-46", "UT_Angler", "VL-49", "Chicane", "Tarantula", "AH-", "SH-" };
        private static readonly string[] HeavyKeys = { "SFB-81", "EW-25", "UT_Skua", "Darkreach", "Medusa", "CargoJet1" };
        private static readonly string[] MultiroleKeys = { "FS-12", "FS-20", "KR-67", "Ifrit", "Revoker", "Vortex" };
        private static readonly string[] LightKeys = { "CI-22", "T/A-30", "A-19", "Cricket", "Compass", "Brawler" };

        /// <summary>
        /// The ASW class of an aircraft from its key and what its heaviest hardpoint option weighs: a helicopter (rotary
        /// or named), a heavy patrol / strategic aircraft (named, a bay with ≥ 1200 kg options, or ≥ 1800 kg), a multirole
        /// fighter (named or ≥ 450 kg), a light attacker (named or ≥ 160 kg); else none.
        /// </summary>
        public static AircraftAswTier ClassifyAircraft(string jsonKey, float maxHardpointMassKg, bool isRotary, bool hasInternalBay)
        {
            float m = float.IsNaN(maxHardpointMassKg) ? 0f : maxHardpointMassKg;
            if (isRotary || KeyHas(jsonKey, RotaryKeys)) return AircraftAswTier.Helicopter;
            if (KeyHas(jsonKey, HeavyKeys) || (hasInternalBay && m >= 1200f) || m >= 1800f) return AircraftAswTier.HeavyPatrol;
            if (KeyHas(jsonKey, MultiroleKeys) || m >= 450f) return AircraftAswTier.MultiroleFighter;
            if (KeyHas(jsonKey, LightKeys) || m >= 160f) return AircraftAswTier.LightAttacker;
            return AircraftAswTier.None;
        }

        internal static bool Booster(string name)
        {
            return name!=null && (name.IndexOf("JATO",StringComparison.OrdinalIgnoreCase)>=0 ||
                name.IndexOf("Rocket Mount",StringComparison.OrdinalIgnoreCase)>=0);
        }

        private static readonly string[] RejectedSetWords =
        {
            "gun", "cannon", "turret", "flare", "chaff", "countermeasure", "radar", "jammer", "ew", "pod", "cargo", "troop",
            "sling", "hook", "cabin", "sonobuoy", "fuel", "tip"
        };

        private static void Add(List<string> keys, string key)
        {
            if (!keys.Contains(key)) keys.Add(key);
        }

        /// <summary>
        /// The standard racks offered on one hardpoint set, from the aircraft's class and the heaviest option the set
        /// already takes (light pylons never get heavy loads). None on an excluded set, on guns / countermeasures / pods
        /// / cargo / tips / chutes and the like, and on a set that takes neither air-to-ground stores nor 180 kg.
        /// </summary>
        public static string[] SelectAswMountKeysForSet(AircraftAswTier tier, string setName, float maxStockOptionMassKg, bool hasAirToGroundOption,
            bool isInternalBay, bool isExcludedSet)
        {
            if (tier == AircraftAswTier.None || isExcludedSet) return new string[0];
            if (Booster(setName) || KeyHas(setName, RejectedSetWords)) return new string[0];
            float m = float.IsNaN(maxStockOptionMassKg) ? 0f : maxStockOptionMassKg;
            if (!hasAirToGroundOption && !isInternalBay && m < 180f) return new string[0];
            var keys = new List<string>();
            switch (tier)
            {
                case AircraftAswTier.Helicopter:
                    if (m >= 160f) { Add(keys, "UT_Air_Std_dcb200_x1"); Add(keys, "UT_Air_Std_lt324_x1"); }
                    if (m >= 380f) { Add(keys, "UT_Air_Std_dcb200_x2"); Add(keys, "UT_Air_Std_dcb500_x1"); }
                    break;
                case AircraftAswTier.LightAttacker:
                    if (m >= 160f) { Add(keys, "UT_Air_Std_dcb200_x1"); Add(keys, "UT_Air_Std_dcb200_x2"); }
                    if (m >= 420f) { Add(keys, "UT_Air_Std_dcb500_x1"); Add(keys, "UT_Air_Std_dcbc6_x1"); Add(keys, "UT_Air_Std_lt324_x1"); }
                    break;
                case AircraftAswTier.MultiroleFighter:
                    if (m >= 180f) Add(keys, "UT_Air_Std_dcb200_x2");
                    if (m >= 450f) { Add(keys, "UT_Air_Std_dcb500_x1"); Add(keys, "UT_Air_Std_dcbc6_x1"); }
                    if (m >= 650f) { Add(keys, "UT_Air_Std_lt324g_x1"); Add(keys, "UT_Air_Std_dcb500_x2"); }
                    if (m >= 850f) Add(keys, "UT_Air_Std_dcbn15_x1");
                    if (m >= 1700f) Add(keys, "UT_Air_Std_dcbn15_x2");
                    break;
                case AircraftAswTier.HeavyPatrol:
                    if (m >= 450f) { Add(keys, "UT_Air_Std_dcb500_x1"); Add(keys, "UT_Air_Std_dcbc6_x1"); Add(keys, "UT_Air_Std_lt324g_x1"); }
                    if (m >= 850f || (isInternalBay && m >= 800f)) Add(keys, "UT_Air_Std_dcbn15_x1");
                    if (m >= 900f) { Add(keys, "UT_Air_Std_dcb500_x2"); Add(keys, "UT_Air_Std_dcbc6_x2"); Add(keys, "UT_Air_Std_dcb200_x4"); }
                    if (m >= 1350f || (isInternalBay && m >= 1000f)) Add(keys, "UT_Air_Std_dcb1500_x1");
                    if (m >= 1600f || (isInternalBay && m >= 1200f)) Add(keys, "UT_Air_Std_dcbn15_x2");
                    if (m >= 2200f || (isInternalBay && m >= 1800f))
                    {
                        Add(keys, "UT_Air_Std_dcb1500_x2");
                        Add(keys, "UT_Air_Std_dcb500_x4");
                        Add(keys, "UT_Air_Std_dcbc6_x4");
                    }
                    if (m >= 3200f || (isInternalBay && m >= 2400f)) Add(keys, "UT_Air_Std_dcbn15_x4");
                    break;
            }
            return keys.ToArray();
        }

        /// <summary>
        /// Pure: where store <paramref name="index"/> of <paramref name="count"/> hangs on its rack, in the rack's own space
        /// (its top on the pylon): one under the pylon; two side by side; four side by side and in tandem (wider and
        /// further apart for a fat store), never inside each other.
        /// </summary>
        public static Vector3 RackSlotOffset(int index, int count, float radius, float length)
        {
            float r = Mathf.Max(.05f, radius), l = Mathf.Max(.2f, length);
            if (count <= 1) return new Vector3(0f, -r, 0f);
            bool fat = r > .2f;
            float across = Mathf.Max(fat ? .28f : .24f, r * 1.1f);
            float side = (index % 2 == 0) ? -across : across;
            if (count == 2) return new Vector3(side, -r, 0f);
            int rows = (count + 1) / 2, row = index / 2;
            float pitch = Mathf.Max(fat ? 1.1f : .9f, l + .1f);
            float along = (row - (rows - 1) * .5f) * pitch;
            return new Vector3(side, -r, along);
        }

        /// <summary>A store's calibre radius and length (its native body's), m.</summary>
        internal static void StoreSize(string model, out float radius, out float length)
        {
            radius = .2f;
            length = 2f;
            TorpedoUnitSpec[] all = TorpedoUnitFactory.All;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Model != model) continue;
                radius = all[i].Radius;
                length = all[i].Length;
                return;
            }
        }

        /// <summary>Pure: the number of stores a mount key ("…_x4") or a mount name ("DCB-200 ×4") says it carries; 0 when it does not say.</summary>
        public static int StoreCountOf(string mountKey, string mountName)
        {
            int n;
            if (!string.IsNullOrEmpty(mountKey))
            {
                int x = mountKey.LastIndexOf("_x", StringComparison.Ordinal);
                if (x >= 0 && int.TryParse(mountKey.Substring(x + 2), out n) && n > 0) return n;
            }
            if (!string.IsNullOrEmpty(mountName))
            {
                int x = mountName.LastIndexOf('×');
                if (x < 0) x = mountName.LastIndexOf('x');
                if (x >= 0)
                {
                    // Display names may include a parenthesized description after the count.
                    string count = mountName.Substring(x + 1).Trim();
                    int suffix = count.IndexOf(" (", StringComparison.Ordinal);
                    if (suffix >= 0) count = count.Substring(0, suffix);
                    if (int.TryParse(count, out n) && n > 0) return n;
                }
            }
            return 0;
        }

        // ---------------------------------------------------------------- the mounts

        private static readonly Dictionary<string, WeaponMount> mounts = new Dictionary<string, WeaponMount>();
        private static readonly HashSet<WeaponMount> ours = new HashSet<WeaponMount>();
        private static readonly List<WeaponMount> scratch = new List<WeaponMount>();
        private static GameObject templateRoot;
        private static bool failed, installed;
        public static int MountsRegistered { get { return mounts.Count; } }
        public static int OptionsAdded { get; private set; }
        public static int AircraftExpanded { get; private set; }
        public static int RacksPopulated { get; private set; }
        public static int AiLoadoutsCleaned { get; private set; }

        internal static void Install(Harmony harmony)
        {
            if (installed || harmony == null) return;
            MethodInfo afterLoad = AccessTools.Method(typeof(Encyclopedia), "AfterLoad", Type.EmptyTypes);
            if (afterLoad == null) throw new MissingMethodException("Encyclopedia.AfterLoad()");
            HarmonyMethod prefix = new HarmonyMethod(typeof(AswLoadoutExpander), "AfterLoad_Prefix");
            prefix.priority = Priority.Last;
            HarmonyMethod postfix = new HarmonyMethod(typeof(AswLoadoutExpander), "AfterLoad_Postfix");
            postfix.priority = Priority.Last;
            harmony.Patch(afterLoad, prefix, postfix);
            harmony.Patch(AccessTools.Method(typeof(HardpointSet),"SpawnMounts"),
                prefix:new HarmonyMethod(typeof(VentralBuoyBay),"AllowMount"));
            // the stock Initialize would re-derive an armed mount's mass and name from its weapon's body: ours are set here
            MethodInfo init = AccessTools.Method(typeof(WeaponMount), "Initialize", Type.EmptyTypes);
            if (init != null) harmony.Patch(init, new HarmonyMethod(typeof(AswLoadoutExpander), "Initialize_Prefix"));
            // the stock AI picks a random legal mount per set. Keep an authorized DCB-N15 draw.
            MethodInfo pick = AccessTools.Method(typeof(WeaponManager), "SelectAIAircraftWeapons");
            if (pick != null) harmony.Patch(pick, null, new HarmonyMethod(typeof(AswLoadoutExpander), "SelectAI_Postfix"));
            VentralBuoyBay.Install(harmony);
            installed = true;
        }

        private static void AfterLoad_Prefix(Encyclopedia __instance)
        {
            if (failed) return;
            try
            {
                BuoyPackMounts.Register(__instance);
                // Pack-specific racks also go through WeaponChecker.MountAllowedNuclear.
                foreach (var rack in __instance.weaponMounts)
                    if (rack && AirStoreFittings.ResolveAirWeaponModel(rack.jsonKey, null) == "DCB-N15")
                        rack.info = AirStoreWeapon.InfoFor("DCB-N15");
            }
            catch (Exception ex)
            {
                failed = true;
                UndertowPlugin.Log.LogError("Undertow: ASW loadout registration failed: " + ex);
            }
        }

        internal static void DescribeRacks(Encyclopedia __instance)
        {
            if (__instance && __instance.weaponMounts != null)
                foreach (var rack in __instance.weaponMounts)
                {
                    if (!rack || !(rack.jsonKey ?? "").StartsWith("UT_", StringComparison.Ordinal)) continue;
                    string model = AirStoreFittings.ResolveAirWeaponModel(rack.jsonKey, rack.mountName);
                    if (!AirStoreFittings.IsAirWeapon(model)) continue;
                    rack.description = EncyclopediaCatalog.ByModel[model].DescEn;
                    // Pack mounts may share donor info. Never edit that asset in place.
                    if (rack.info && rack.info.description != rack.description)
                    {
                        rack.info = UnityEngine.Object.Instantiate(rack.info);
                        rack.info.description = rack.description;
                    }
                }
        }

        private static void AfterLoad_Postfix(Encyclopedia __instance)
        {
            VentralBuoyBay.Reconcile(__instance);
            DescribeRacks(__instance);
            if (failed || __instance == null || __instance.aircraft == null) return;
            for (int i = 0; i < __instance.aircraft.Count; i++)
            {
                try { ExpandAircraft(__instance.aircraft[i]); }
                catch (Exception ex)
                {
                    AircraftDefinition d = __instance.aircraft[i];
                    UndertowPlugin.Log.LogWarning("Undertow: ASW racks not offered on " + (d ? d.jsonKey : "?") + ": " + ex.Message);
                }
            }
        }

        private static bool Initialize_Prefix(WeaponMount __instance)
        {
            return !ours.Contains(__instance) && !BuoyPacks.Floor(__instance.jsonKey);
        }

        private static GameObject RackPrefab(AswMountSpec spec)
        {
            if (!templateRoot)
            {
                templateRoot = new GameObject("Undertow.AswRackTemplates");
                templateRoot.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(templateRoot);
                templateRoot.hideFlags = HideFlags.HideAndDontSave;
            }
            GameObject rack = new GameObject(spec.Key);
            rack.transform.SetParent(templateRoot.transform, false);
            new GameObject("UT_VisualStores").transform.SetParent(rack.transform, false);
            AswStoreRackMarker marker = rack.AddComponent<AswStoreRackMarker>();
            marker.Model = spec.Model;
            marker.Count = spec.Count;
            return rack;
        }

        internal static void RegisterRack(Encyclopedia e, AswMountSpec spec)
        {
            WeaponMount mount;
            if (!mounts.TryGetValue(spec.Key, out mount) || !mount)
            {
                mount = ScriptableObject.CreateInstance<WeaponMount>();
                mount.name = spec.Key;
                mount.hideFlags = HideFlags.DontUnloadUnusedAsset;
                mount.jsonKey = spec.Key;
                mount.mountName = spec.DisplayName;
                mount.prefab = RackPrefab(spec);
                mounts[spec.Key] = mount;
                ours.Add(mount);
            }
            bool heavy=HeavyTorpedoRack.IsRack(spec.Model,spec.Count);
            WeaponInfo info=AirStoreWeapon.InfoFor(spec.Model,heavy,heavy && spec.Count>10);
            mount.info = info;
            mount.description = EncyclopediaCatalog.ByModel[spec.Model].DescEn;
            mount.ammo = spec.Count;
            // the loadout prices a mount as emptyCost + costPerRound × ammo: together, the store builder's rack price
            float full = 0f;
            try { full = AircraftStorePrices.MountCost(spec.Model, spec.Count); } catch (ArgumentException) { }
            float perRound = info ? info.costPerRound : 0f;
            mount.emptyCost = Mathf.Max(0f, full - perRound * spec.Count);
            mount.emptyMass = spec.RackMassKg;
            mount.mass = spec.LoadedMassKg;
            mount.drag = spec.Drag;
            mount.emptyDrag = spec.Drag * .25f;
            mount.RCS = spec.Rcs;
            mount.emptyRCS = spec.Rcs * .25f;
            mount.GearSafety = false;
            mount.GroundSafety = false;
            mount.missileBay = false;
            mount.turret = false;
            mount.dontAutomaticallyAddToEncyclopedia = false;
            if (e.weaponMounts.Contains(mount)) return;
            if (e.weaponMounts.Exists(delegate(WeaponMount m) { return m && m.jsonKey == spec.Key; })) return;
            e.weaponMounts.Add(mount);
        }

        private static bool IsOurs(WeaponMount m)
        {
            return m && ours.Contains(m);
        }

        /// <summary>A set nothing of ours goes on: the sonobuoy chutes, the Angler's cabin, cargo / troops / hooks / radars / turrets.</summary>
        private static bool Excluded(HardpointSet set)
        {
            if (set == null || set.weaponOptions == null || set.hardpoints == null || set.hardpoints.Count == 0) return true;
            if (Booster(set.name) || set.name == BuoyPacks.SetName || set.name == "Rescue cabin" || set.name == "Door guns") return true;
            bool any = false, allGuns = true;
            for (int i = 0; i < set.weaponOptions.Count; i++)
            {
                WeaponMount m = set.weaponOptions[i];
                if (!m || IsOurs(m)) continue;
                if (Booster(m.jsonKey) || Booster(m.mountName) || BuoyPacks.IsPack(m.jsonKey) || m.Cargo || m.Troops || m.countermeasure || m.radar || m.tailHook || m.slingloadHook || m.turret) return true;
                any = true;
                if (!(m.info && m.info.gun)) allGuns = false;
            }
            return any && allGuns;
        }

        private static bool IsBay(HardpointSet set)
        {
            if (set.name != null && set.name.IndexOf("bay", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            for (int i = 0; i < set.hardpoints.Count; i++)
            {
                Hardpoint h = set.hardpoints[i];
                if (h != null && h.bayDoors != null && h.bayDoors.Length > 0) return true;
            }
            return false;
        }

        private static void Measure(HardpointSet set, out float maxMass, out bool airToGround)
        {
            maxMass = 0f;
            airToGround = false;
            for (int i = 0; i < set.weaponOptions.Count; i++)
            {
                WeaponMount m = set.weaponOptions[i];
                if (!m || IsOurs(m)) continue;
                maxMass = Mathf.Max(maxMass, m.mass);
                WeaponInfo info = m.info;
                if (info && !info.gun && !info.cargo && !info.troops && (info.bomb || info.effectiveness.antiSurface > 0f)) airToGround = true;
                if (AirStoreFittings.IsAirWeapon(AirStoreFittings.ResolveAirWeaponModel(m.jsonKey, m.mountName))) airToGround = true;
            }
        }

        /// <summary>The rack (or an equal one: the same store, the same count) is offered on the set already.</summary>
        private static bool AlreadyOffered(HardpointSet set, WeaponMount mount, AswMountSpec spec)
        {
            for (int i = 0; i < set.weaponOptions.Count; i++)
            {
                WeaponMount m = set.weaponOptions[i];
                if (!m) continue;
                if (m == mount || m.jsonKey == spec.Key) return true;
                if (AirStoreFittings.ResolveAirWeaponModel(m.jsonKey, m.mountName) == spec.Model && StoreCountOf(m.jsonKey, m.mountName) == spec.Count) return true;
            }
            return false;
        }

        internal static void AppendOption(HardpointSet set, WeaponMount mount, ref bool copied)
        {
            if (!copied)
            {
                set.weaponOptions = new List<WeaponMount>(set.weaponOptions);
                copied = true;
            }
            set.weaponOptions.Add(mount);
        }

        /// <summary>
        /// Offers the standard racks the class's rules pick on each of the aircraft's hardpoint sets, appended after the
        /// set's own options (saved and replicated loadouts name mounts by key, so nothing already chosen moves).
        /// </summary>
        public static void ExpandAircraft(AircraftDefinition def)
        {
            if (!def || !def.unitPrefab) return;
            if(def.jsonKey=="UT_Skua") AirStoreFittings.PrepareCabin(def);
            if(mounts.Count==0) return;
            WeaponManager manager = def.unitPrefab.GetComponentInChildren<WeaponManager>(true);
            if (!manager || manager.hardpointSets == null) return;
            HardpointSet[] sets = manager.hardpointSets;
            if(def.jsonKey==VentralBuoyBay.AircraftKey) VentralBuoyBay.Offer(sets);
            bool rotary = def.unitPrefab.GetComponentInChildren<RotorShaft>(true) || def.unitPrefab.GetComponentInChildren<SwashRotor>(true);
            bool bay = false;
            float heaviest = 0f;
            for (int i = 0; i < sets.Length; i++)
            {
                if (Excluded(sets[i])) continue;
                float m;
                bool a2g;
                Measure(sets[i], out m, out a2g);
                heaviest = Mathf.Max(heaviest, m);
                if (IsBay(sets[i])) bay = true;
            }
            AircraftAswTier tier = ClassifyAircraft(def.jsonKey, heaviest, rotary, bay);
            if (tier == AircraftAswTier.None) return;
            int added = 0;
            for (int i = 0; i < sets.Length; i++)
            {
                HardpointSet set = sets[i];
                if(def.jsonKey=="UT_Skua" && set!=null && AirStoreFittings.IsBlockedSkuaMount(null,null,set.name)) continue;
                bool excluded = Excluded(set);
                if (set == null || set.weaponOptions == null || Booster(set.name)) continue;
                float m = 0f;
                bool a2g = false, internalBay = false;
                if (!excluded)
                {
                    Measure(set, out m, out a2g);
                    internalBay = IsBay(set);
                }
                string[] keys = SelectAswMountKeysForSet(tier, set.name, m, a2g, internalBay, excluded);
                bool copied = false;
                int capacity=HeavyTorpedoRack.Capacity(def.jsonKey,set.name);
                if(capacity>0){
                    foreach(var rack in HeavyTorpedoRack.Catalog){
                        WeaponMount option;
                        if(rack.Count!=capacity || !mounts.TryGetValue(rack.Key,out option) || !option ||
                            AlreadyOffered(set,option,rack))continue;
                        AppendOption(set,option,ref copied);
                        added++;
                    }
                }
                if(capacity==HeavyTorpedoRack.Mercator){
                    foreach(var bayLayout in DepthBay.All){
                        WeaponMount option;
                        var rack=bayLayout.Spec;
                        if(!mounts.TryGetValue(rack.Key,out option) || !option || AlreadyOffered(set,option,rack))continue;
                        AppendOption(set,option,ref copied);
                        added++;
                    }
                }
                for (int k = 0; k < keys.Length; k++)
                {
                    WeaponMount mount;
                    AswMountSpec spec = SpecFor(keys[k]);
                    if (spec == null || !mounts.TryGetValue(keys[k], out mount) || !mount) continue;
                    if (AlreadyOffered(set, mount, spec)) continue;
                    AppendOption(set, mount, ref copied);
                    added++;
                }
            }
            if (added == 0) return;
            OptionsAdded += added;
            AircraftExpanded++;
            if (UndertowPlugin.Log != null)
                UndertowPlugin.Log.LogInfo("Undertow: " + def.jsonKey + " (" + tier + ") offers " + added + " standard ASW rack options");
        }

        /// <summary>
        /// A spawned standard rack (its prefab's <see cref="AswStoreRackMarker"/>) hangs its stores: the store's own 3D
        /// model (StoreDrill.VisualPrefab: the pack's, or built from the embedded export) on UT_Item_0..n-1, cleanly spaced.
        /// </summary>
        internal static void PopulateRack(Transform rackRoot, string model, int count)
        {
            if (!rackRoot || string.IsNullOrEmpty(model) || count <= 0) return;
            Transform stores = rackRoot.Find("UT_VisualStores");
            if (!stores)
            {
                stores = new GameObject("UT_VisualStores").transform;
                stores.SetParent(rackRoot, false);
            }
            if (stores.childCount > 0) return;
            var bay=DepthBay.Find(model,count);
            bool heavy=HeavyTorpedoRack.IsRack(model,count);
            bool folded=heavy && model=="LT-324G";
            GameObject prefab = StoreDrill.VisualPrefab(folded?"LT-324":model);
            if (!prefab) return;
            float radius, length;
            StoreSize(model, out radius, out length);
            if(heavy)HeavyTorpedoRack.Attach(rackRoot,count,bay);
            for (int i = 0; i < count; i++)
            {
                Transform slot = new GameObject("UT_Item_" + i).transform;
                slot.SetParent(stores, false);
                // All consumers (pilot, AI and network count reconstruction)
                // consume the last sibling first. Slot number is release order.
                if(bay!=null || (count==HeavyTorpedoRack.Mercator && heavy))slot.SetAsFirstSibling();
                slot.localPosition = bay!=null?bay.Offset(i):heavy?HeavyTorpedoRack.Offset(count,i):RackSlotOffset(i, count, radius, length);
                slot.localRotation = Quaternion.identity;
                GameObject item = UnityEngine.Object.Instantiate(prefab, slot, false);
                item.transform.localPosition = Vector3.zero;
                item.transform.localRotation = Quaternion.identity;
                if (!item.activeSelf) item.SetActive(true);
                if(folded)HeavyTorpedoRack.FoldedKit(slot);
                foreach (Collider c in item.GetComponentsInChildren<Collider>(true)) if (c) c.enabled = false;
            }
            RacksPopulated++;
        }

        // the stock AI's random loadout: a standard rack drawn for one of its sets is swapped for another legal option
        private static void SelectAI_Postfix(WeaponManager __instance, Airbase __0, NuclearOption.SavedMission.Loadout __result)
        {
            try
            {
                if (__result == null || __result.mounts == null || ours.Count == 0 || !__instance || __instance.hardpointSets == null) return;
                for (int i = 0; i < __result.mounts.Count && i < __instance.hardpointSets.Length; i++)
                {
                    var selected = __result.mounts[i].WeaponMount;
                    if (!IsOurs(selected)) continue;
                    if (selected.info && selected.info.shortName == "DCB-N15" &&
                        AirStoreWeapon.TacticalThresholdAllowsNuclearDepthBomb()) continue;
                    WeaponMount pick = null;
                    if (__0)
                    {
                        WeaponChecker.GetAvailableWeaponsNonAlloc(null, __instance.hardpointSets[i], __0, __0.CurrentHQ, false, scratch);
                        scratch.RemoveAll(m => !m || IsOurs(m) || (m.info && m.info.nuclear));
                        if (scratch.Count > 0) pick = scratch[UnityEngine.Random.Range(0, scratch.Count)];
                        scratch.Clear();
                    }
                    __result.mounts[i] = NuclearOption.SavedMission.Loadout.Mount.FromWeaponMountSafe(pick);
                    AiLoadoutsCleaned++;
                }
            }
            catch (Exception ex)
            {
                if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow: an AI loadout kept a standard ASW rack: " + ex.Message);
            }
        }
    }
}
