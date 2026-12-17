using Undertow.Helm;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Display
{
    internal enum SpectateAction
    {
        Continue,
        ExitToFreeAtLastKnown
    }

    /// <summary>
    /// Pure offline-testable state machine for third-person weapon spectating (docs/SPEC.md 7.6).
    /// Friendly weapons track continuously until detonation, then hold 2.5 s on the impact site.
    /// Hostile weapons track ONLY while detected by the viewer's side; the moment lock is lost,
    /// tracking stops immediately and the camera remains at the last detected position.
    /// </summary>
    internal sealed class OrdnanceSpectateTracker
    {
        /// <summary>No hold after the end (docs/SPEC.md 8.3): the camera leaves the moment the weapon is gone.</summary>
        internal static readonly double ImpactHoldSeconds = 0.0;

        internal OrdnanceEntry Entry { get; private set; }
        internal int ViewerSide { get; private set; }
        internal bool Friendly { get; private set; }
        internal bool Active { get; private set; }
        internal bool HoldingImpact { get; private set; }
        internal bool LostLock { get; private set; }
        internal double HoldRemaining { get; private set; }
        internal GlobalPosition LastKnownGlobal { get; private set; }
        internal Vector3 LastVelocity { get; private set; }
        internal float LastHeadingDeg { get; private set; }

        internal void Begin(OrdnanceEntry entry, int viewerSide)
        {
            Entry = entry;
            ViewerSide = viewerSide;
            Friendly = entry != null && viewerSide >= 0 && entry.Side == viewerSide;
            Active = entry != null;
            HoldingImpact = false;
            LostLock = false;
            HoldRemaining = 0.0;
            if (entry != null)
            {
                LastKnownGlobal = new GlobalPosition((float)entry.X, (float)entry.Y, (float)entry.Z);
                LastVelocity = entry.Velocity;
                LastHeadingDeg = entry.HeadingDeg;
            }
        }

        internal void Clear()
        {
            Entry = null;
            Active = false;
            HoldingImpact = false;
            LostLock = false;
            HoldRemaining = 0.0;
        }

        internal SpectateAction Step(float dt, double now, bool entryAlive)
        {
            if (!Active || Entry == null) return SpectateAction.ExitToFreeAtLastKnown;
            if (HoldingImpact)
            {
                HoldRemaining -= dt > 0f ? dt : 0f;
                return HoldRemaining <= 0.0 ? SpectateAction.ExitToFreeAtLastKnown : SpectateAction.Continue;
            }
            if (!entryAlive)
            {
                if (ImpactHoldSeconds <= 0.0)
                {
                    // Detonated / ended while still tracked: out at once, as the native follow camera does.
                    Active = false;
                    return SpectateAction.ExitToFreeAtLastKnown;
                }
                HoldingImpact = true;
                HoldRemaining = ImpactHoldSeconds;
                return SpectateAction.Continue;
            }
            bool visible = Friendly || Entry.VisibleTo(ViewerSide, now);
            if (!visible)
            {
                // Enemy lost lock: freeze immediately at the last known detected position (no wallhack).
                LostLock = true;
                Active = false;
                return SpectateAction.ExitToFreeAtLastKnown;
            }
            LastKnownGlobal = new GlobalPosition((float)Entry.X, (float)Entry.Y, (float)Entry.Z);
            LastVelocity = Entry.Velocity;
            LastHeadingDeg = Entry.HeadingDeg;
            return SpectateAction.Continue;
        }
    }

    /// <summary>
    /// Third-person orbit camera for custom Undertow torpedoes & missiles clicked on the M-Map (docs/SPEC.md 7.6).
    /// Works smoothly both underwater and above water, matching vanilla CameraOrbitState / FollowCheck behavior,
    /// and hands off seamlessly to CameraStateManager.SetFollowingUnit if an ascending VLS missile spawns a stock Missile.
    /// </summary>
    public sealed class OrdnanceFollowCamera : CameraBaseState
    {
        public static readonly OrdnanceFollowCamera Instance = new OrdnanceFollowCamera();
        private readonly OrdnanceSpectateTracker tracker = new OrdnanceSpectateTracker();

        public float Pan = 210f, Tilt = 14f, Distance = 18f;
        private const float DefaultFov = 55f;
        private Vector3 lastCameraPos;
        private Quaternion lastCameraRot = Quaternion.identity;

        internal static bool Active
        {
            get
            {
                CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
                return csm != null && csm.currentState == Instance;
            }
        }

        internal static bool IsFollowing(OrdnanceEntry entry)
        {
            return Active && entry != null && ReferenceEquals(Instance.tracker.Entry, entry);
        }

        internal static bool Follow(OrdnanceEntry entry, int viewerSide)
        {
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            if (HelmStation.AtHelm || !csm || entry == null || !entry.VisibleTo(viewerSide, OrdnanceTracker.Now)) return false;
            Instance.tracker.Begin(entry, viewerSide);
            Instance.Pan = Mathf.Repeat(entry.HeadingDeg + 205f, 360f);
            Instance.Tilt = entry.Underwater ? 12f : 15f;
            Instance.Distance = entry.IsMissile ? 24f : 16f;
            if (csm.followingUnit != null)
            {
                // Clear previous followed unit cleanly before entering custom follow state.
                csm.SetFollowingUnit(null);
            }
            csm.SwitchState(Instance);
            return true;
        }

        /// <summary>If the player is watching an ascending VLS capsule that just spawned a stock Missile, follow that Missile.</summary>
        internal static void HandOffToUnit(OrdnanceEntry entry, Unit spawnedMissile)
        {
            if (!spawnedMissile || !IsFollowing(entry)) return;
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            if (!csm) return;
            Instance.tracker.Clear();
            Vector3 mpos = spawnedMissile.transform.position;
            Vector3 mback = spawnedMissile.transform.forward;
            Vector3 camPos = mpos - (mback.sqrMagnitude > 1e-4f ? mback.normalized : Vector3.forward) * 18f + Vector3.up * 5f;
            csm.transform.position = camPos;
            csm.transform.LookAt(spawnedMissile.transform);
            csm.SetFollowingUnit(spawnedMissile);
        }

        public override void ChangeState(CameraStateManager cam)
        {
            ExitToFree(cam);
        }

        public override void EnterState(CameraStateManager cam)
        {
            cam.cameraPivot.SetParent(null);
            cam.transform.SetParent(null, true);
            CameraStateManager.cameraMode = CameraMode.free;
            if (cam.cockpitCamRender != null) cam.cockpitCamRender.enabled = false;
            FlightHud.EnableCanvas(false);
        }

        public override void LeaveState(CameraStateManager cam)
        {
            tracker.Clear();
        }

        public override void FixedUpdateState(CameraStateManager cam)
        {
        }

        public override void UpdateState(CameraStateManager cam)
        {
            OrdnanceEntry entry = tracker.Entry;
            bool alive = entry != null && OrdnanceTracker.Live.Contains(entry);
            SpectateAction action = tracker.Step(Time.unscaledDeltaTime, OrdnanceTracker.Now, alive);
            if (action == SpectateAction.ExitToFreeAtLastKnown)
            {
                ExitToFree(cam);
                return;
            }

            bool blocked = DynamicMap.mapMaximized || HelmStation.Typing();
            bool under = tracker.LastKnownGlobal.y < -0.3f;
            if (!blocked)
            {
                // 0.0.28: W / A / S / D leave the spectate camera at once, moving off in that direction, as the stock one does
                Vector3 moveDir;
                if (ComputeWasdDetach(Input.GetKey(KeyCode.W), Input.GetKey(KeyCode.S), Input.GetKey(KeyCode.A), Input.GetKey(KeyCode.D),
                    cam.transform.forward, cam.transform.right, out moveDir))
                {
                    ExitToFree(cam, moveDir);
                    return;
                }
                if (Input.GetKeyDown(KeyCode.Escape))
                {
                    ExitToFree(cam, Vector3.zero);
                    return;
                }
                float wheel = Mathf.Clamp(Input.mouseScrollDelta.y, -3f, 3f);
                Distance = Mathf.Clamp(Distance * (1f - 0.12f * wheel), 5f, under ? 80f : 140f);
                if (Input.GetMouseButton(1))
                {
                    Pan = Mathf.Repeat(Pan + Input.GetAxisRaw("Mouse X") * 4f, 360f);
                    Tilt = Mathf.Clamp(Tilt - Input.GetAxisRaw("Mouse Y") * 4f, -75f, 80f);
                }
            }

            Vector3 centre = GlobalPositionExtensions.ToLocalPosition(tracker.LastKnownGlobal);
            Quaternion around = Quaternion.Euler(Tilt, Pan, 0f);
            Vector3 pos = centre - around * Vector3.forward * Distance;
            // Keep clear of solid terrain/seabed while allowing free underwater travel.
            RaycastHit hit;
            if (Physics.Linecast(pos + Vector3.up * 2000f, pos - Vector3.up * 2000f, out hit, PhysicsLayers.StaticsMask))
            {
                if (pos.y < hit.point.y + 1.5f) pos.y = hit.point.y + 1.5f;
            }
            Vector3 toCentre = centre - pos;
            Quaternion rot = toCentre.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(toCentre.normalized, Vector3.up) : around;
            lastCameraPos = pos;
            lastCameraRot = rot;

            cam.transform.SetPositionAndRotation(pos, rot);
            // Zero cameraVelocity underwater so CameraStateManager.Update never plays airplane wind noise beneath the sea.
            cam.cameraVelocity = (tracker.HoldingImpact || under) ? Vector3.zero : tracker.LastVelocity;
            if (cam.mainCamera != null)
            {
                cam.mainCamera.transform.SetPositionAndRotation(pos, rot);
                cam.mainCamera.fieldOfView = Mathf.Lerp(cam.mainCamera.fieldOfView, DefaultFov, 1f - Mathf.Exp(-10f * Time.unscaledDeltaTime));
                cam.desiredFOV = DefaultFov;
            }
        }

        /// <summary>How far the camera steps along the pressed direction as it leaves the spectate camera, m.</summary>
        internal const float DetachStepMetres = 2.5f;

        /// <summary>
        /// The W / A / S / D detach (pure, checked offline; 0.0.28): true whenever any of the four is held, with the unit
        /// direction (W - S) forward + (D - A) right of the camera (zero when they cancel).
        /// </summary>
        internal static bool ComputeWasdDetach(bool w, bool s, bool a, bool d, Vector3 camForward, Vector3 camRight, out Vector3 moveDir)
        {
            moveDir = Vector3.zero;
            if (!w && !s && !a && !d) return false;
            float ahead = (w ? 1f : 0f) - (s ? 1f : 0f), side = (d ? 1f : 0f) - (a ? 1f : 0f);
            Vector3 m = camForward * ahead + camRight * side;
            float length = Mathf.Sqrt(m.x * m.x + m.y * m.y + m.z * m.z);
            if (length > 1e-5f) moveDir = new Vector3(m.x / length, m.y / length, m.z / length);
            return true;
        }

        private void ExitToFree(CameraStateManager cam)
        {
            ExitToFree(cam, Vector3.zero);
        }

        private void ExitToFree(CameraStateManager cam, Vector3 moveDir)
        {
            Vector3 focus = GlobalPositionExtensions.ToLocalPosition(tracker.LastKnownGlobal);
            Vector3 pos = lastCameraPos;
            if ((pos - focus).sqrMagnitude < 4f)
            {
                Quaternion around = Quaternion.Euler(Tilt, Pan, 0f);
                pos = focus - around * Vector3.forward * Mathf.Max(12f, Distance);
            }
            Quaternion rot = (focus - pos).sqrMagnitude > 1e-4f ? Quaternion.LookRotation((focus - pos).normalized, Vector3.up) : lastCameraRot;
            // a WASD exit keeps the view and takes its first step the way the key points
            if (moveDir.sqrMagnitude > 1e-6f)
            {
                rot = cam.transform.rotation;
                pos = cam.transform.position + moveDir * DetachStepMetres;
            }
            cam.transform.SetPositionAndRotation(pos, rot);
            if (cam.mainCamera != null) cam.mainCamera.transform.SetPositionAndRotation(pos, rot);
            cam.cameraVelocity = Vector3.zero;
            if (cam.freeState != null)
            {
                cam.freeState.DontResetRotationFlag = true;
                cam.SwitchState(cam.freeState);
            }
        }
    }
}
