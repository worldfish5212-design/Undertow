using UnityEngine;

namespace Undertow.Content
{
    [DisallowMultipleComponent]
    public sealed class ShoreFacility : MonoBehaviour
    {
        public const string VlfKey = "UT_VlfStation";
        public const string ArrayKey = "UT_ArrayTerminal";

        [SerializeField] private Transform visual;
        private Building native;

        public Building Native { get { if (!native) native = GetComponent<Building>(); return native; } }
        public string Key { get { return Native && Native.definition ? Native.definition.jsonKey : null; } }
        private void Awake() { BuildingShell.HideDonors(Native, visual); }
        private void OnEnable() { BuildingShell.HideDonors(Native, visual); }

        public Transform VisualRoot { get { return visual; } }

        internal void Bind(GameObject model)
        {
            if (!visual && Native) visual = BuildingShell.Attach(Native, model, Key + "_Visual");
        }
    }
}
