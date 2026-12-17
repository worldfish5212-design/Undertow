using System;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>A placed Greycape building. The berth coordinates come from its installed model.</summary>
    [DisallowMultipleComponent]
    public sealed class GreycapeBase : MonoBehaviour
    {
        public const string Key = "UT_Greycape";
        internal const string ArtPath = "assets/blueprinter/mods/undertow/facilities/ut_greycape/ut_greycape.prefab";
        private static readonly string[] BerthNames = { "UT_Berth_A", "UT_Berth_B", "UT_Berth_C" };
        [SerializeField] private Transform visual;
        [SerializeField] private Transform[] berths;
        private Building native;
        private UnitPart structure;

        public Building Native { get { if (!native) native = GetComponent<Building>(); return native; } }
        private void Awake() { BuildingShell.HideDonors(Native, visual); }
        private void OnEnable() { BuildingShell.HideDonors(Native, visual); }

        public Transform VisualRoot { get { return visual; } }

        public bool Operational
        {
            get
            {
                if (!isActiveAndEnabled || !Native || Native.Networkdisabled || Native.NeedsRepair()) return false;
                if (!structure) structure = GetComponent<UnitPart>();
                // The stock Building repair routine restores every native UnitPart to 100 HP.
                return structure && structure.hitPoints >= 100f && Berth(0) && Berth(1) && Berth(2);
            }
        }

        public Transform Berth(int index)
        {
            return visual && berths != null && index >= 0 && index < berths.Length ? berths[index] : null;
        }

        public bool TryGetBerth(int index, out Vector3 worldPosition)
        {
            Transform berth = Berth(index);
            worldPosition = berth ? berth.position : Vector3.zero;
            return berth;
        }

        internal static bool UsableArt(GameObject model)
        {
            if (!model || !(model.name == "UT_GreycapeBase" || string.Equals(model.name, "ut_greycape", StringComparison.OrdinalIgnoreCase))) return false;
            foreach (string berth in BerthNames) if (!model.transform.Find(berth)) return false;
            return BuildingShell.CollisionMesh(model);
        }

        internal void Bind(GameObject model)
        {
            if (visual || !Native) return;
            var look = BuildingShell.Attach(Native, model, "UT_GreycapeBase");
            var sockets = new Transform[BerthNames.Length];
            for (int i = 0; i < sockets.Length; i++) sockets[i] = look.Find(BerthNames[i]);
            visual = look;
            berths = sockets;
        }
    }
}
