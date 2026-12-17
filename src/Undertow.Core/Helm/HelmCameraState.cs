using Undertow.Platform;
using Undertow.Display;
using UnityEngine;

namespace Undertow.Helm
{
    /// <summary>
    /// The helm station's own camera state (design 14.10: "its own camera state, no unconditional writes to the orbit
    /// camera"). Two views: outside, circling the boat (right mouse button to look around, wheel to zoom), and the
    /// periscope, at the head of the raised mast (mouse to train, wheel to magnify).
    /// The game's camera manager keeps doing the rest: below the surface it switches to the underwater sky and fog.
    /// </summary>
    public class HelmCameraState : CameraBaseState
    {
        public SubmarinePlatform Boat;
        public bool PeriscopeView;

        /// <summary>Bearing of the outside camera from the boat, degrees true, and its elevation.</summary>
        public float Pan = 215f, Tilt = 14f, Distance = 150f;
        /// <summary>Where the periscope looks, degrees true, and its elevation.</summary>
        public float ScopeBearing, ScopeElevation, ScopeFov = 30f;

        // Preserve the original short-boat limits and the surface spectator range.
        internal static float OrbitDefault(float length)
        {
            return length>180f ? Mathf.Clamp(.84f*length,150f,400f) : Mathf.Clamp(2.2f*length,60f,400f);
        }
        internal static float OrbitLimit(float length,bool submerged)
        {
            return submerged ? (length>180f ? 420f : 95f) : 1500f;
        }
        private const float OutsideFov = 50f;
        private bool wasPeriscope;
        // Publish the range before culling. The atmosphere is the only fog
        // writer, including on the very first underwater frame.
        private void AdjustFog(bool wideOrbit,float cameraDepth=0)
        {
            UnderwaterAtmosphere.OrbitHint=wideOrbit?Distance+.6f*Boat.Spec.LengthM:0;
            if(UnderwaterAtmosphere.Submerged) return;
            // Prime only a crossing into water. Air views have no range override.
            if(cameraDepth<=.05f) UnderwaterAtmosphere.OrbitHint=0;
        }

        public override void ChangeState(CameraStateManager cam)
        {
            // HelmStation owns the view key and validates mast exposure. Stay attached.
        }

        public override void EnterState(CameraStateManager cam)
        {
            // the same footing as the game's free camera: nothing parented, flight interface off
            cam.cameraPivot.SetParent(null);
            cam.transform.SetParent(null, true);
            CameraStateManager.cameraMode = CameraMode.free;
            if (cam.cockpitCamRender != null) cam.cockpitCamRender.enabled = false;
            FlightHud.EnableCanvas(false);
            if (Boat != null && Boat.Ship != null)
            {
                Vector3 f = Boat.Ship.transform.forward;
                ScopeBearing = Mathf.Repeat(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, 360f);
                Pan = Mathf.Repeat(ScopeBearing + 215f, 360f);
                Distance = OrbitDefault(Boat.Spec.LengthM);
            }
            wasPeriscope = false;
        }

        public override void LeaveState(CameraStateManager cam)
        {
            AdjustFog(false);
        }

        public override void FixedUpdateState(CameraStateManager cam)
        {
        }

        public override void UpdateState(CameraStateManager cam)
        {
            if (Boat == null || Boat.Ship == null) {AdjustFog(false);return;}
            Transform tr = Boat.Ship.transform;
            float sea = Datum.LocalSeaY;
            var station=HelmStation.Instance;
            bool blocked=DynamicMap.mapMaximized || HelmStation.Typing() || (station && station.PickerOpen);
            float wheel = !blocked && !(station && station.SonarOwnsWheel) && HelmStation.LookInput != null ? HelmStation.LookInput.Zoom() : 0f;
            Vector2 look = !blocked && HelmStation.LookInput != null ? HelmStation.LookInput.Look() : Vector2.zero;
            Vector3 pos;
            Quaternion rot;
            float fov;
            if (PeriscopeView)
            {
                if (!wasPeriscope) ScopeElevation = 0f;
                ScopeFov = Mathf.Clamp(ScopeFov * (1f - 0.12f * wheel), 4f, 40f);
                float sens = ScopeFov / 40f;
                ScopeBearing = Mathf.Repeat(ScopeBearing + look.x * 3f * sens, 360f);
                ScopeElevation = Mathf.Clamp(ScopeElevation + look.y * 3f * sens, -10f, 30f);
                // the head of the mast: over the middle of the boat, a little above the water
                Vector3 mid = tr.position;
                if (Boat.Hull != null) mid = tr.TransformPoint(new Vector3(0f, Boat.Hull.TopLocalY, Boat.Hull.MassCentreLocal.z));
                var heads=Boat.Masts!=null?Boat.Masts.RoofHeads:null;
                if(heads!=null && heads[(int)MastKind.Periscope]) mid=heads[(int)MastKind.Periscope].position;
                float head = Mathf.Max(sea + 1.2f, mid.y + (heads==null?.5f:0));
                pos = new Vector3(mid.x, head, mid.z);
                rot = Quaternion.Euler(-ScopeElevation, ScopeBearing, 0f);
                fov = ScopeFov;
            }
            else
            {
                // under water the game's fog swallows everything beyond a hundred metres: stay close enough to see the boat
                bool under = tr.position.y + (Boat.Hull != null ? Boat.Hull.TopLocalY : 0f) < sea - 1f;
                Distance = Mathf.Clamp(Distance * (1f - 0.1f * wheel), 25f, OrbitLimit(Boat.Spec.LengthM,under));
                Pan = Mathf.Repeat(Pan + look.x * 4f, 360f);
                Tilt = Mathf.Clamp(Tilt - look.y * 4f, -60f, 80f);
                Vector3 centre = tr.position;
                if (Boat.Hull != null) centre = tr.TransformPoint(new Vector3(0f, 0.5f * (Boat.Hull.TopLocalY + Boat.Hull.KeelLocalY), Boat.Hull.MassCentreLocal.z));
                if (Boat.Fortress && Boat.Fortress.Model)
                    centre=Boat.Fortress.Model.TransformPoint(Vector3.down*4.5f);
                Quaternion around = Quaternion.Euler(Tilt, Pan, 0f);
                pos = centre - around * Vector3.forward * Distance;
                rot = Quaternion.LookRotation((centre - pos).normalized, Vector3.up);
                fov = OutsideFov;
            }
            AdjustFog(!PeriscopeView && Boat.Spec.LengthM>180f,sea-pos.y);
            wasPeriscope = PeriscopeView;
            cam.transform.SetPositionAndRotation(pos, rot);
            if (cam.mainCamera != null)
            {
                cam.mainCamera.transform.SetPositionAndRotation(pos, rot);
                cam.mainCamera.fieldOfView = Mathf.Lerp(cam.mainCamera.fieldOfView, fov, 1f - Mathf.Exp(-10f * Time.unscaledDeltaTime));
                cam.desiredFOV = fov;
            }
        }
    }
}
