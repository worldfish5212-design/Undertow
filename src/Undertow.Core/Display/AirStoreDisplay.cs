using Undertow.Content;
using Undertow.Helm;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Display
{
    /// <summary>Actions for selected original mount options on an actual local aircraft.</summary>
    public sealed class AirStoreDisplay : MonoBehaviour
    {
        private static readonly string[] Rotor = {"LT-324","DCB-200"};
        private static readonly string[] Fixed = {"LT-324","DCB-200","LT-324G"};
        private static readonly string[] None = new string[0];
        public static AirStoreDisplay Instance { get; private set; }
        public bool IsOpen { get { return false; } }

        public static string[] Models(Aircraft aircraft)
        {
            string key=aircraft && aircraft.definition ? aircraft.definition.jsonKey : null;
            switch(key) {
                case "UT_Angler": return (string[])Rotor.Clone();
                case "UT_Skua": return (string[])Fixed.Clone();
                default: return None;
            }
        }

        private void Awake() { Instance = this; }
        private void OnDestroy() { if (Instance == this) Instance = null; }
        private void OnGUI() { return; }

        internal static bool ShouldPollMapStorePoint(bool mapMaximized, bool typing, bool hasLocalAircraft,
            bool disabled, bool hasWeaponManager, bool isAirStoreStation)
        {
            return mapMaximized && !typing && hasLocalAircraft && !disabled && hasWeaponManager && isAirStoreStation;
        }

        private void Update()
        {
            if (!DynamicMap.mapMaximized) return;
            Aircraft plane;
            bool local = GameManager.GetLocalAircraft(out plane) && plane;
            bool manager = local && plane.weaponManager;
            if (ShouldPollMapStorePoint(DynamicMap.mapMaximized, HelmStation.Typing(), local, local && plane.disabled,
                manager, manager && AirStoreWeapon.Of(plane.weaponManager.currentWeaponStation))) MapStorePoint.Poll(plane);
        }

        public static DrillResult DisplayMounted(Aircraft aircraft,string model)
        {
            Aircraft local;
            if (!aircraft || !GameManager.GetLocalAircraft(out local) || aircraft!=local || aircraft.disabled || !aircraft.IsServer)
                return DrillResult.NotLocal;
            if (System.Array.IndexOf(Models(aircraft),model)<0) return DrillResult.WrongCarrier;
            if (AirStoreFittings.Count(aircraft,model)<1 || !AirStoreFittings.Mounted(aircraft,model)) return DrillResult.NoStock;
            var prior=aircraft.GetComponent<StoreDrillHistory>();
            if (prior && prior.LastFrame==Time.frameCount) return DrillResult.AlreadyShown;
            return PracticeBoard.Submit(aircraft,model,delegate { return UseMount(aircraft,model); });
        }
        private static DrillResult UseMount(Aircraft aircraft,string model)
        {
            bool tried=false, doorBlocked=false;
            bool applied=AirStoreFittings.TryUse(aircraft,model,delegate(Transform anchor) {
                tried=true;
                if(!anchor) return false;
                bool internalBay=AirStoreFittings.UsesSkuaBay(aircraft,anchor);
                var fittings=aircraft.GetComponent<AirStoreFittings>();
                if(internalBay && (!fittings || !fittings.BayMayOpen)) { doorBlocked=true; return false; }
                return StoreDrill.Show(aircraft,model,anchor.position,Vector3.down*4f,false,anchor,internalBay);
            });
            if(applied) StoreDrill.AfterDebit(aircraft,model);
            return applied ? DrillResult.Shown : doorBlocked ? DrillResult.BayClosed : tried ? DrillResult.ArtUnavailable : DrillResult.NoStock;
        }
    }
}
