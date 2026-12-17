using System;
using UnityEngine;
using Undertow.Acoustics;
using Undertow.Display;

namespace Undertow.Content
{
    // One virtual station per kind on the purchased pack. The AirKit owns all inventory.
    internal sealed class BuoyStation : Weapon
    {
        private static readonly WeaponInfo[] kinds = new WeaponInfo[3];
        internal BuoyType Kind;
        private int capacity;
        private bool held;
        private VentralBuoyBay bay;

        private void Update()
        {
            if (held && (GameManager.playerInput == null || !GameManager.playerInput.GetButton("Fire"))) held = false;
        }
        internal static WeaponInfo Info(BuoyType kind)
        {
            int i = (int)kind;
            if (kinds[i]) return kinds[i];
            var data = ScriptableObject.CreateInstance<WeaponInfo>();
            data.hideFlags = HideFlags.DontUnloadUnusedAsset;
            data.shortName = TacticalMapSonarLayer.BuoyTypeCode(kind);
            data.name = "UT_" + data.shortName;
            data.weaponName = data.shortName + new[] { " DIFAR", " DICASS", " Bathythermograph" }[i];
            data.description = kind == BuoyType.Passive
                ? "SB-P passive sonobuoy. Triangulate contacts covertly from multiple bearings. Select listening depth on the map."
                : kind == BuoyType.Active
                ? "SB-A active sonobuoy. Pings localize submerged contacts but alert the target. Select sonar depth on the map."
                : "SB-T bathythermograph. Profile thermal layers to select sonar depth on the map.";
            data.fireInterval = .25f;
            var texture = ServiceArt.Buoy;
            if (texture) data.weaponIcon = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f,.5f));
            return kinds[i] = data;
        }

        internal static int Count(BuoyPack pack, BuoyType kind)
        {
            return kind == BuoyType.Passive ? pack.Passive : kind == BuoyType.Active ? pack.Active : pack.Bathy;
        }

        internal static void Bind(Aircraft aircraft, Hardpoint point, WeaponMount mount, GameObject root, BuoyPack pack)
        {
            if (root.GetComponent<BuoyStation>()) return;
            for (int i = 0; i < 3; i++)
            {
                int full = Count(pack, (BuoyType)i);
                if (full <= 0) continue;
                var w = root.AddComponent<BuoyStation>();
                w.Kind = (BuoyType)i;
                w.bay=root.GetComponent<VentralBuoyBay>();
                if(w.bay) w.bay.Attach(aircraft,point,w);
                w.capacity = w.ammo = full;
                w.info = Info(w.Kind);
                w.Rearmable = false;
                w.Safety = false;
                aircraft.weaponManager.RegisterWeapon(w, mount, point);
                w.Refresh(full);
            }
        }

        public override int GetAmmoLoaded() { return ammo; }
        public override int GetAmmoTotal() { return ammo; }
        public override int GetFullAmmo() { return capacity; }
        public override bool HasMagazines() { return false; }
        public override float GetReloadProgress() { return 1f; }
        public override void Rearm(int amount, WeaponStation station) { }
        public override void Fire(Unit owner, Unit target, Vector3 velocity, WeaponStation station, GlobalPosition aimpoint) { }
        public override void RemoteSingleFire(Unit owner, Unit target, Vector3 velocity, WeaponStation station, GlobalPosition aimpoint) { }

        private void Refresh(int count)
        {
            ammo = Math.Min(capacity, Math.Max(0, count));
            if(bay) bay.Sync(ammo);
            weaponStation.AccountAmmo();
            weaponStation.Updated();
        }

        internal static BuoyStation Of(WeaponStation station)
        {
            if (station != null && station.Weapons != null)
                foreach (var weapon in station.Weapons)
                    if (weapon && weapon is BuoyStation) return (BuoyStation)weapon;
            return null;
        }

        internal static void Sync(Aircraft plane, AirKit kit)
        {
            if (kit.TypedStock) Sync(plane, kit.Left(BuoyType.Passive), kit.Left(BuoyType.Active), kit.Left(BuoyType.Bathy));
        }

        internal static void Sync(Aircraft plane, int p, int a, int t)
        {
            if (!plane || plane.weaponStations == null) return;
            foreach (var station in plane.weaponStations)
            {
                var w = Of(station);
                if (w) w.Refresh(w.Kind == BuoyType.Passive ? p : w.Kind == BuoyType.Active ? a : t);
            }
        }

        internal static bool Handle(WeaponStation station, Aircraft plane)
        {
            var w = Of(station);
            if (!w) return false;
            if (!plane || plane.disabled || plane.IsLanded() || w.ammo < 1 ||
                !AirStoreWeapon.CooldownReady(Time.timeSinceLevelLoad, station.LastFiredTime, w.info.fireInterval)) return true;
            // PilotPlayerState calls Fire every frame while held.
            if (w.held) return true;
            w.held = GameManager.playerInput != null && GameManager.playerInput.GetButton("Fire");
            var view = AswStation.Instance;
            if (view && view.ReleaseSelected(plane, w.Kind)) station.LastFiredTime = Time.timeSinceLevelLoad;
            return true;
        }
    }
}
