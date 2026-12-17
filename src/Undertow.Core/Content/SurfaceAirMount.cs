using System;
using System.Collections.Generic;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>One gun model registered to a live ship by the game's own weapon stations.</summary>
    public sealed class SurfaceAirMount
    {
        public string Key { get; private set; }
        public string Model { get; private set; }
        public int Mounts { get; private set; }

        private SurfaceAirMount(WeaponInfo info, int count)
        {
            Key = info.name;
            Model = info.weaponName;
            Mounts = count;
        }

        private const string FrigateGun = "Gun20mm_CIWS";
        private const string DestroyerGun = "Gun30mm_SPAAG";
        private static readonly IList<SurfaceAirMount> Empty = Array.AsReadOnly(new SurfaceAirMount[0]);

        internal static void Configure(GameObject independentPrefab, bool frigate)
        {
            Audit(independentPrefab, frigate);
            if (!frigate) return;
            // Preserve the symmetrical port and starboard mounts. The third stock turret is a separate child.
            var center = independentPrefab.transform.Find("frigate1_hull_F/frigate1_radar/frigate1_CIWSTurret");
            var gun = center ? center.GetComponentInChildren<Gun>(true) : null;
            if (gun && gun.info && gun.info.name == FrigateGun && center.GetComponent<Turret>())
                center.gameObject.SetActive(false);
            else
                UndertowPlugin.Log.LogWarning("Fathom: the installed stock prefab's third 20mm mount could not be identified.");
        }

        // Turret.Awake reads Weapons[0] before Turret_OnInitialize registers the serialized
        // stations on Unit. Remove whole empty stations before the clone ever wakes up.
        private static readonly System.Reflection.FieldInfo Stations = HarmonyLib.AccessTools.Field(typeof(Turret), "weaponStations");

        internal static bool IsForbiddenVanillaShipWeapon(bool isMissileLauncher, string gunInfoName, bool frigate)
        {
            if (isMissileLauncher) return true;
            return gunInfoName != (frigate ? FrigateGun : DestroyerGun) &&
                gunInfoName != (frigate ? "Gun127mm_Guided_Naval" : "Railgun1");
        }

        private static bool Allowed(Weapon weapon, bool frigate)
        {
            return weapon && weapon is Gun && weapon.info &&
                !IsForbiddenVanillaShipWeapon(false, weapon.info.name, frigate);
        }

        private static bool MissileMount(WeaponMount mount)
        {
            return mount && ((mount.info && mount.info.missile) ||
                (mount.prefab && mount.prefab.GetComponentInChildren<MissileLauncher>(true)));
        }

        internal static bool KeepStation(WeaponStation station, bool frigate)
        {
            if (station == null || station.Weapons == null) return false;
            int removed = station.Weapons.RemoveAll(w => !Allowed(w, frigate));
            if (station.Weapons.Count == 0)
            {
                station.WeaponActive = false;
                station.Ammo = station.FullAmmo = 0;
                return false;
            }
            if (removed > 0 || station.WeaponInfo != station.Weapons[0].info)
                station.WeaponInfo = station.Weapons[0].info;
            return true;
        }

        // SpawnBullet reads the physical muzzle and proximityFuseTarget, including
        // queued trigger ticks after a station has changed targets.
        static void ValidateGuidedTrigger(Gun __instance,Transform[] ___muzzles,Unit ___proximityFuseTarget,
            ref int ___ticksSinceTriggerPull,ref float ___queuedBullets)
        {
            if(___ticksSinceTriggerPull>=2 || !__instance.info || __instance.info.name!="Gun127mm_Guided_Naval") return;
            var ship=__instance.attachedUnit as Ship;
            if(!ship || !ship.IsServer || !ship.definition || ship.definition.jsonKey!="UT_Fathom") return;
            var turret=__instance.GetComponentInParent<Turret>();
            var target=turret?turret.GetTarget():null;
            if(target && !target.disabled && target.NetworkHQ!=ship.NetworkHQ && !Platform.StockTargeting.Hidden(target) &&
                ___muzzles!=null && ___muzzles.Length>0 && ___muzzles[0])
            {
                var bore=___muzzles[0];
                var delta=target.transform.position-bore.position;
                float flight=delta.magnitude/Mathf.Max(1,__instance.info.muzzleVelocity);
                var relative=(target.rb?target.rb.linearVelocity:Vector3.zero)-ship.rb.linearVelocity;
                var lead=delta+relative*flight+Vector3.up*(4.905f*flight*flight);
                if(Vector3.Dot(bore.forward,lead.normalized)>.9659f)
                {
                    if(___proximityFuseTarget!=target) __instance.SetTarget(target);
                    return;
                }
            }
            ___ticksSinceTriggerPull=3;
            ___queuedBullets=0;
        }

        internal static void Audit(GameObject root, bool frigate)
        {
            Ship ship = root.GetComponent<Ship>();
            foreach (MissileLauncher launcher in root.GetComponentsInChildren<MissileLauncher>(true))
            {
                // A parked aircraft keeps its independent loadout.
                if (launcher.GetComponentInParent<Unit>(true) != ship) continue;
                launcher.enabled = false;
                launcher.ammo = 0;
                if (launcher.gameObject != root && !launcher.GetComponent<UnitPart>() &&
                    !Array.Exists(launcher.GetComponentsInChildren<Gun>(true), g => Allowed(g, frigate)))
                    launcher.gameObject.SetActive(false);
            }

            foreach (Turret turret in root.GetComponentsInChildren<Turret>(true))
            {
                if (turret.GetComponentInParent<Unit>(true) != ship) continue;
                var original = turret.GetWeaponStations();
                if(frigate && Array.Exists(turret.GetComponentsInChildren<Gun>(true),
                    g=>g.info && g.info.name=="Gun127mm_Guided_Naval"))
                {
                    // A guided shell needs a direct solution. Keep the native lead and seeker.
                    var solver=HarmonyLib.AccessTools.Field(typeof(Turret),"aimSolver").GetValue(turret);
                    if(solver!=null)
                    {
                        HarmonyLib.AccessTools.Field(typeof(AimSolver),"allowHighTrajectory").SetValue(solver,false);
                        HarmonyLib.AccessTools.Field(typeof(AimSolver),"artillery").SetValue(solver,false);
                    }
                }
                if (original != null && original.Length > 0)
                {
                    var kept = Array.FindAll(original, station => KeepStation(station, frigate));
                    if (kept.Length == original.Length) continue;
                    Stations.SetValue(turret, kept);
                    if (kept.Length != 0) continue;
                }
                else if (!turret.GetComponentInChildren<MissileLauncher>(true)) continue;

                if (Array.Exists(turret.GetComponentsInChildren<Gun>(true), g => Allowed(g, frigate))) continue;
                turret.enabled = false;
                if (turret.gameObject != root && !turret.GetComponent<UnitPart>())
                    turret.gameObject.SetActive(false);
            }

            // Stock ships register through Turret. Also filter any optional manager on
            // a variant without changing shared WeaponMount or WeaponInfo assets.
            foreach (WeaponManager manager in root.GetComponentsInChildren<WeaponManager>(true))
            {
                if (manager.hardpointSets == null || manager.GetComponentInParent<Unit>(true) != ship) continue;
                foreach (HardpointSet set in manager.hardpointSets)
                {
                    if (set == null) continue;
                    if (MissileMount(set.mount.WeaponMount)) set.mount = NuclearOption.SavedMission.Loadout.Mount.Empty;
                    if (set.weaponOptions != null && set.weaponOptions.Exists(MissileMount))
                    {
                        set.weaponOptions = set.weaponOptions.FindAll(m => !MissileMount(m));
                        if (set.weaponOptions.Count == 0) set.weaponOptions.Add(null);
                    }
                }
            }
            if (!ship || ship.weaponStations == null) return;
            if (ship.weaponStations.RemoveAll(s => !KeepStation(s, frigate)) > 0)
                for (int i = 0; i < ship.weaponStations.Count; i++) ship.weaponStations[i].Number = (byte)i;
        }

        internal static IList<SurfaceAirMount> Read(Ship ship, bool frigate)
        {
            if (!ship || ship.weaponStations == null || !ship.gameObject.activeInHierarchy) return Empty;
            string key = frigate ? FrigateGun : DestroyerGun;
            var installed = new HashSet<Gun>();
            WeaponInfo info = null;
            foreach (var station in ship.weaponStations)
            {
                if (station == null || station.Weapons == null) continue;
                foreach (var weapon in station.Weapons)
                {
                    var gun = weapon as Gun;
                    if (!gun || gun.attachedUnit != ship || !gun.gameObject.activeInHierarchy ||
                        !gun.info || gun.info.name != key) continue;
                    info = gun.info;
                    installed.Add(gun);
                }
            }
            if (!info) return Empty;
            return Array.AsReadOnly(new[] { new SurfaceAirMount(info, installed.Count) });
        }
    }
}
