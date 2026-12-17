using UnityEngine;

namespace Undertow.Platform
{
    public enum TowArrayState { Stowed, Deploying, Deployed, Retracting, Unavailable }

    /// <summary>Display and controls for the existing game sensor on this particular hull.</summary>
    public sealed class SubmarineTowArray
    {
        private readonly SubmarinePlatform boat;
        private readonly ShipPart stern;
        private bool wantOut;
        private LineRenderer line;
        private Material lineMaterial;
        private Content.BoatFittings lastFittings;
        private const float TravelSeconds = 4f;
        public float Progress { get; private set; }
        public bool Listening { get { return State == TowArrayState.Deployed; } }
        public LineRenderer Cable { get { return line; } }

        internal SubmarineTowArray(SubmarinePlatform instance)
        {
            boat = instance;
            foreach (ShipPart p in boat.GetComponentsInChildren<ShipPart>(true))
                if (p.name == "stern" || p.name == "stern1") { stern = p; break; }
        }

        private bool Intact
        {
            get { return boat.Ship && !boat.Ship.disabled && stern && stern.hitPoints > 0f &&
                stern.gameObject.activeInHierarchy && !stern.IsDetached() && stern.transform.IsChildOf(boat.transform); }
        }

        public TowArrayState State
        {
            get
            {
                if (!Intact) return TowArrayState.Unavailable;
                if (wantOut) return Progress == 1f ? TowArrayState.Deployed : TowArrayState.Deploying;
                return Progress == 0f ? TowArrayState.Stowed : TowArrayState.Retracting;
            }
        }

        internal bool Toggle()
        {
            if (!Intact || !boat.Ready || !boat.ManualHelm || !boat.Ship.LocalSim || !boat.Ship.IsServer) return false;
            if(boat.Fortress && (boat.Fortress.Damage==null || boat.Fortress.Planes.DecoyDoor>0 || !boat.Fortress.Damage.Alive("tow_array") || boat.Defense!=null && boat.Defense.HasActive("TD-1"))) return false;
            wantOut = !wantOut;
            return true;
        }

        internal void Recall() { wantOut = false; }

        internal void Tick(float dt)
        {
            if (!Intact || !boat.Ready || !boat.Ship.LocalSim || !boat.Ship.IsServer)
            {
                Reset();
                return;
            }
            if (!boat.ManualHelm) Recall();
            if(wantOut && boat.Fortress && boat.Fortress.Planes.Fairlead<1) return;
            float fraction = Mathf.MoveTowards(Progress, wantOut ? 1f : 0f, dt / TravelSeconds);
            if (Progress == fraction && (fraction==0f || lastFittings==boat.Fittings)) return;
            Progress = fraction;
            DrawCable();
        }

        private void DrawCable()
        {
            lastFittings=boat.Fittings;
            if (Progress == 0f) { if (line) line.enabled = false; return; }
            if (lastFittings == null && !boat.Fortress) { if (line) line.enabled = false; return; }
            if (!line)
            {
                var shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (!shader) shader = Shader.Find("Sprites/Default");
                if (!shader) return;
                lineMaterial = new Material(shader);
                if (lineMaterial.HasProperty("_BaseColor")) lineMaterial.SetColor("_BaseColor", new Color(.22f,.26f,.25f));
                else lineMaterial.color = new Color(.22f,.26f,.25f);
                var go = new GameObject("Undertow.TowCable");
                go.layer = boat.gameObject.layer;
                go.transform.SetParent(boat.transform, false);
                line = go.AddComponent<LineRenderer>();
                line.sharedMaterial = lineMaterial;
                line.useWorldSpace = false;
                line.positionCount = 13;
                line.widthMultiplier = .15f;
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            line.enabled = true;
            Vector3 start = boat.Fortress ? boat.transform.InverseTransformPoint(boat.Fortress.Rig["HP_TowedArray"].position) : lastFittings.TowPointLocal;
            // This curve is display geometry. It does not move the acoustic sensor or feed the simulation.
            for (int i = 0; i < line.positionCount; i++)
            {
                float t = Progress * i / (line.positionCount - 1);
                line.SetPosition(i, start + Vector3.back * (boat.Spec.LengthM * .85f * t) +
                    Vector3.down * (2.8f * Mathf.SmoothStep(0f,1f,t)));
            }
        }

        internal void Reset()
        {
            wantOut = false;
            Progress = 0f;
            if (line) line.enabled = false;
        }

        internal void Dispose()
        {
            Reset();
            if (line) Object.Destroy(line.gameObject);
            if (lineMaterial) Object.Destroy(lineMaterial);
        }
    }
}

