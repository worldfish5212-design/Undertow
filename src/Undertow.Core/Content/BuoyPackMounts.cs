using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Undertow.Acoustics;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>
    /// The SB sonobuoy packs on the native loadout (Core 0.0.30). Their WeaponMounts are made in the game's own
    /// Encyclopedia.AfterLoad pass (before the stock code builds WeaponLookup and the network index from
    /// weaponMounts, the same on every peer), and offered in a "Sonobuoy chutes" hardpoint set appended to each ASW
    /// aircraft's prefab when the pack's aircraft is taken over. The pack prefab holds nothing: no station, no weapon,
    /// only the price, the mass and the buoys the driver reads off the installed mount.
    /// </summary>
    internal static class BuoyPackMounts
    {
        private static readonly Dictionary<string, WeaponMount> mounts = new Dictionary<string, WeaponMount>();
        private static readonly HashSet<WeaponMount> pricedRacks = new HashSet<WeaponMount>();
        private static readonly FieldInfo PylonOptions = AccessTools.Field(typeof(Hardpoint), "pylonOptions");
        private static GameObject templateRoot, packPrefab;

        /// <summary>What a stock aircraft's twenty-buoy rack adds to its hardware price: its twenty buoys, bought with it.</summary>
        internal static float RackBuoysPrice
        {
            get { return BuoyIssue.PackPrice(20, 0, 0); }
        }

        // The stock lookup assigns indices in append order. One prefix owns all three groups.
        internal static string[] OrderedRegisteredMountKeys()
        {
            BuoyPack[] packs = BuoyPacks.All;
            var keys = new List<string>();
            for (int i = 0; i < 5; i++) keys.Add(packs[i].Key);
            foreach (AswMountSpec rack in AswLoadoutExpander.Catalog) keys.Add(rack.Key);
            for (int i = 5; i < packs.Length; i++) keys.Add(packs[i].Key);
            // Never insert new racks into the legacy index range.
            foreach(var rack in HeavyTorpedoRack.Catalog)keys.Add(rack.Key);
            foreach(var bay in DepthBay.All)keys.Add(bay.Spec.Key);
            return keys.ToArray();
        }

        // Loadout information belongs to the pack. The weapon wheel has one station per type.
        internal static void Describe(WeaponMount mount, BuoyPack pack, WeaponInfo info)
        {
            info.shortName = info.weaponName = pack.Name;
            mount.description = info.description = pack.Description();
            mount.info = info;
        }

        internal static void SetPackInfo(WeaponMount mount, BuoyPack pack)
        {
            var info = ScriptableObject.CreateInstance<WeaponInfo>();
            info.name = pack.Key;
            info.hideFlags = HideFlags.DontUnloadUnusedAsset;
            Describe(mount, pack, info);
        }

        private static void EnsurePrefab()
        {
            if (packPrefab) return;
            templateRoot = new GameObject("Undertow.SonobuoyPackTemplates");
            templateRoot.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(templateRoot);
            templateRoot.hideFlags = HideFlags.HideAndDontSave;
            packPrefab = new GameObject("UT_SonobuoyPack");
            packPrefab.transform.SetParent(templateRoot.transform, false);
        }

        /// <summary>Adds the pack mounts to the encyclopedia's list once (the stock pass indexes them), prices the rack's buoys.</summary>
        internal static void Register(Encyclopedia e)
        {
            if (e == null || e.weaponMounts == null) return;
            EnsurePrefab();
            foreach (string key in OrderedRegisteredMountKeys())
            {
                BuoyPack pack = BuoyPacks.For(key);
                if (pack == null)
                {
                    AswLoadoutExpander.RegisterRack(e, AswLoadoutExpander.SpecFor(key));
                    continue;
                }
                WeaponMount mount;
                if (!mounts.TryGetValue(pack.Key, out mount) || !mount)
                {
                    mount = ScriptableObject.CreateInstance<WeaponMount>();
                    mount.name = pack.Key;
                    mount.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    mount.jsonKey = pack.Key;
                    mount.mountName = pack.Name;
                    SetPackInfo(mount, pack);
                    mount.prefab = packPrefab;
                    mount.ammo = 0;
                    mount.emptyCost = pack.Price;
                    mount.emptyMass = pack.Count * BuoyPacks.BuoyMassKg;
                    mount.mass = mount.emptyMass;
                    mounts[pack.Key] = mount;
                }
                if (e.weaponMounts.Contains(mount) || e.weaponMounts.Exists(delegate(WeaponMount m) { return m && m.jsonKey == key; })) continue;
                e.weaponMounts.Add(mount);
            }
            VentralBuoyBay.Register(e,templateRoot.transform);
            for (int i = 0; i < e.weaponMounts.Count; i++)
            {
                WeaponMount rack = e.weaponMounts[i];
                if (!rack || rack.jsonKey != AswCatalogue.BuoyRack20 || pricedRacks.Contains(rack)) continue;
                rack.emptyCost += RackBuoysPrice;
                pricedRacks.Add(rack);
            }
        }

        private static bool IsPackSet(HardpointSet s)
        {
            return s != null && s.name == BuoyPacks.SetName;
        }

        /// <summary>
        /// Offers the packs on an ASW aircraft class: a "Sonobuoy chutes" set, appended after every other set (older
        /// loadouts keep their indices; a loadout without it simply carries no pack), one hardpoint on the fuselage.
        /// </summary>
        internal static void Offer(AircraftDefinition def)
        {
            if (!def || !def.unitPrefab) return;
            string[] keys = BuoyPacks.Offered(def.jsonKey);
            if (keys.Length == 0) return;
            WeaponManager manager = def.unitPrefab.GetComponentInChildren<WeaponManager>(true);
            if (!manager || manager.hardpointSets == null) return;
            HardpointSet[] sets = manager.hardpointSets;
            // A second registration pass may already have installed the original
            // chute. Refresh that row in place, with the old options first.
            var options = new List<WeaponMount> { null };
            for (int i = 0; i < keys.Length; i++)
            {
                WeaponMount m;
                if (mounts.TryGetValue(keys[i], out m) && m) options.Add(m);
            }
            if (options.Count < 2) return;
            for (int i = 0; i < sets.Length; i++)
            {
                if (!IsPackSet(sets[i])) continue;
                sets[i].weaponOptions = options;
                return;
            }
            Hardpoint donor = null;
            for (int i = 0; i < sets.Length && donor == null; i++)
            {
                if (sets[i] == null || sets[i].hardpoints == null) continue;
                foreach (Hardpoint h in sets[i].hardpoints)
                    if (h != null && h.transform && h.part) { donor = h; break; }
            }
            if (donor == null) return;
            Hardpoint chute = new Hardpoint();
            chute.transform = donor.part.transform;
            chute.part = donor.part;
            chute.bayDoors = new BayDoor[0];
            chute.BuiltInWeapons = new Weapon[0];
            chute.BuiltInTurrets = new Turret[0];
            chute.HardpointIndex = -1;
            if (PylonOptions != null) PylonOptions.SetValue(chute, Array.CreateInstance(PylonOptions.FieldType.GetElementType(), 0));
            HardpointSet set = new HardpointSet
            {
                name = BuoyPacks.SetName,
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = false,
                SymmetryName = "",
                weaponOptions = options,
                mount = NuclearOption.SavedMission.Loadout.Mount.Empty,
                hardpoints = new List<Hardpoint> { chute }
            };
            HardpointSet[] grown = new HardpointSet[sets.Length + 1];
            Array.Copy(sets, grown, sets.Length);
            grown[sets.Length] = set;
            manager.hardpointSets = grown;
            UndertowPlugin.Log.LogInfo("Undertow: " + def.jsonKey + " offers " + (options.Count - 1) + " sonobuoy packs in its loadout (" + BuoyPacks.SetName + ")");
        }

        /// <summary>The aircraft has the chutes set (its class offers packs).</summary>
        internal static bool Offered(Aircraft a)
        {
            HardpointSet set = ChuteSet(a);
            return set != null;
        }

        private static HardpointSet ChuteSet(Aircraft a)
        {
            WeaponManager wm = a ? a.weaponManager : null;
            HardpointSet[] sets = wm ? wm.hardpointSets : null;
            if (sets == null) return null;
            for (int i = 0; i < sets.Length; i++) if (IsPackSet(sets[i])) return sets[i];
            return null;
        }

        /// <summary>
        /// The buoys the packs installed on the aircraft add up to, and a stamp of the installed pack instances (a new
        /// loadout or a re-spawn of the mounts changes it). False when the aircraft has no chutes set at all.
        /// </summary>
        internal static bool Mounted(Aircraft a, out int passive, out int active, out int bathy, out int stamp)
        {
            passive = active = bathy = stamp = 0;
            HardpointSet set = ChuteSet(a);
            if(a && a.definition && a.definition.jsonKey==VentralBuoyBay.AircraftKey)
            {
                var pack=BuoyPacks.For(VentralBuoyBay.Resolve(a,out set,out stamp));
                if(pack==null) return false;
                passive=pack.Passive; active=pack.Active;
                return true;
            }
            if (set == null) return false;
            WeaponMount mount = set.mount.WeaponMount;
            int installed = 0;
            if (mount && BuoyPacks.IsPack(mount.jsonKey) && set.hardpoints != null)
                foreach (Hardpoint h in set.hardpoints)
                {
                    GameObject spawned = h != null ? (GameObject)AirStoreFittings.Spawned.GetValue(h) : null;
                    if (!spawned) continue;
                    installed++;
                    stamp = stamp * 31 + spawned.GetInstanceID();
                }
            if (installed == 0) return true;
            string[] keys = new string[installed];
            for (int i = 0; i < installed; i++) keys[i] = mount.jsonKey;
            AswKitSpec spec = AswCatalogue.For(a.definition ? a.definition.jsonKey : null);
            BuoyPacks.Sum(keys, spec != null ? spec.Buoys : int.MaxValue, out passive, out active, out bathy);
            if (stamp == 0) stamp = 1;
            return true;
        }
    }
}
