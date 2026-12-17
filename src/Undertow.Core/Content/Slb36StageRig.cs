using System;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>
    /// The SLB-36's stages on its visual (docs/SPEC.md 9.4): st_slb36's own pieces (SLB_Stage1, SLB_Stage2, SLB_PBV,
    /// SLB_Fairing_L / _R) come off one after another, and the six bodies sit on their sockets on the PBV inside the
    /// closed fairing until it opens. On the server (and the host) its run calls <see cref="SeparateStage1"/>,
    /// <see cref="SeparateStage2AndFairing"/> and <see cref="EjectPayloadSlot"/> at the simulation's own milestones;
    /// on a client the same moments are read off the body's flight (<see cref="StrategicTrajectory.LoftProgressFromState"/>).
    /// </summary>
    public sealed class Slb36StageRig : MonoBehaviour
    {
        /// <summary>The second stage's nozzle exit in st_slb36's own space, z (m): the booster flame moves here.</summary>
        internal const float Stage2NozzleZ = -1.64f;
        internal const float Stage1DriftMps = 14f, Stage2DriftMps = 12f;
        internal const float StageTumbleDegPerSec = 24f;
        internal const float FairingLateralMps = 11f, FairingAftMps = 4f, FairingSwingDegPerSec = 55f;
        internal const float StageLifeSeconds = 14f;
        internal const float WobbleDeg = 5f, WobbleSeconds = .45f;
        /// <summary>The empty PBV tumbles at this rate on its decoy re-entry (0.0.23), degrees per second.</summary>
        internal const float PbvTumbleDegPerSec = 40f;

        internal static int StageSeparations, PayloadEjections;

        private Transform stage1, stage2, pbv, fairingL, fairingR;
        private readonly GameObject[] payloads = new GameObject[StrategicTrajectory.Slb36SlotCount];
        private readonly bool[] ejected = new bool[StrategicTrajectory.Slb36SlotCount];
        private MissileTrail trail;
        private Quaternion pbvRest = Quaternion.identity;
        private float wobbleAge = -1f;
        private Vector2 wobbleAxis;
        private bool bound, driven, retired;
        private TorpedoEntity entity;
        private bool entityLooked;
        // a client's reading of the flight
        private bool breached, hasLast;
        private Vector3 breachAt, lastAt, velocity;
        private float smoothed, progress, dispenseClock;
        // the empty PBV on its decoy re-entry: its tumble about its own middle, and its burn-up trail
        private MissileTrail pbvPlasma;
        private Vector3 pbvRestPos, pbvPivot;
        private float tumbleAngle, lastAltitude, climb;
        private bool altitudeKnown, plasmaLit;

        public bool Stage1Separated { get; private set; }
        /// <summary>The empty PBV flies on as a fourth decoy (0.0.23): it tumbles and burns up on its way down.</summary>
        public bool DecoyReentry { get; private set; }
        /// <summary>Its burn-up trail is alight.</summary>
        public bool PbvPlasmaLit { get { return plasmaLit; } }
        public bool Stage2Separated { get; private set; }
        public int EjectedCount { get; private set; }
        /// <summary>The flight progress a client has read off the body (0 on the server).</summary>
        public float InferredProgress { get { return progress; } }
        public bool HasPbv { get { return pbv; } }
        public int MountedCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < payloads.Length; i++) if (payloads[i]) n++;
                return n;
            }
        }

        /// <summary>The rig on an SLB-36 visual (made once); <paramref name="boosterTrail"/> is the big booster flame on it.</summary>
        internal static Slb36StageRig Attach(GameObject visual, MissileTrail boosterTrail)
        {
            if (!visual) return null;
            try
            {
                Slb36StageRig rig = visual.GetComponent<Slb36StageRig>() ?? visual.AddComponent<Slb36StageRig>();
                rig.Bind(boosterTrail);
                return rig;
            }
            catch (Exception ex)
            {
                Warn(ex);
                return null;
            }
        }

        /// <summary>The run drives this rig at the simulation's own milestones: no reading of the flight here.</summary>
        internal void MarkDriven() { driven = true; }

        private void Bind(MissileTrail boosterTrail)
        {
            if (boosterTrail) trail = boosterTrail;
            if (bound) return;
            bound = true;
            stage1 = FindDeep(transform, "SLB_Stage1");
            stage2 = FindDeep(transform, "SLB_Stage2");
            pbv = FindDeep(transform, "SLB_PBV");
            fairingL = FindDeep(transform, "SLB_Fairing_L");
            fairingR = FindDeep(transform, "SLB_Fairing_R");
            // the single-mesh LOD1 would show the whole missile again: the pieces are drawn at LOD0 throughout
            foreach (LODGroup group in GetComponentsInChildren<LODGroup>(true)) if (group) group.ForceLOD(0);
            if (pbv) pbvRest = pbv.localRotation;
            Mount();
        }

        /// <summary>The three markers and three echoes on their sockets, inside the closed fairing.</summary>
        private void Mount()
        {
            Transform parent = pbv ? pbv : transform;
            for (int slot = 0; slot < payloads.Length; slot++)
            {
                try
                {
                    GameObject prefab = StoreDrill.VisualPrefab(StrategicTrajectory.SlotModel(slot));
                    if (!prefab) continue;
                    GameObject piece = Instantiate(prefab, parent, false);
                    piece.name = "UT_PBV_Slot" + slot + "_" + (StrategicTrajectory.SlotIsLive(slot) ? "st_slb36_marker" : "st_slb36_echo");
                    foreach (Collider col in piece.GetComponentsInChildren<Collider>(true)) { col.enabled = false; Destroy(col); }
                    foreach (LODGroup group in piece.GetComponentsInChildren<LODGroup>(true)) if (group) group.ForceLOD(0);
                    Vector3 local = StrategicTrajectory.PbvMountLocalPosition(slot);
                    if (parent == transform)
                    {
                        piece.transform.localPosition = local;
                        piece.transform.localRotation = Quaternion.identity;
                    }
                    else
                    {
                        // st_slb36's pieces carry identity transforms, so this is the same socket in the PBV's own space
                        piece.transform.position = transform.TransformPoint(local);
                        piece.transform.rotation = transform.rotation;
                    }
                    piece.SetActive(true);
                    payloads[slot] = piece;
                }
                catch (Exception ex) { Warn(ex); }
            }
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (!root) return null;
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDeep(root.GetChild(i), name);
                if (found) return found;
            }
            return null;
        }

        // ---------------------------------------------------------------- the separations

        /// <summary>
        /// The first stage burns out: it drops back 14 m/s, tumbling 24°/s with a last puff of smoke, gone in 14 s; the
        /// booster flame moves to the second stage's nozzle.
        /// </summary>
        internal void SeparateStage1(Vector3 carrierVelocity, MissileTrail boosterTrail)
        {
            if (Stage1Separated) return;
            Stage1Separated = true;
            StageSeparations++;
            if (boosterTrail) trail = boosterTrail;
            Vector3 at = stage1 ? Centre(stage1) : transform.position;
            if (stage1)
            {
                DetachedStageProp.Launch(stage1.gameObject, Centre(stage1), carrierVelocity - transform.forward * Stage1DriftMps,
                    new Vector3(StageTumbleDegPerSec, 0f, 9f), StageLifeSeconds, true);
                stage1 = null;
            }
            if (trail) trail.MoveNozzle(Stage2NozzleZ);
            Sound(at);
        }

        /// <summary>
        /// The second stage goes (12 m/s back, tumbling) and the clamshell fairing opens: each half is pushed out
        /// sideways at 11 m/s and back at 4 m/s and swings open about its aft edge at 55°/s, baring the six bodies on
        /// the PBV. The booster flame goes out.
        /// </summary>
        internal void SeparateStage2AndFairing(Vector3 carrierVelocity, MissileTrail boosterTrail)
        {
            if (Stage2Separated) return;
            if (!Stage1Separated) SeparateStage1(carrierVelocity, boosterTrail);
            Stage2Separated = true;
            StageSeparations++;
            if (boosterTrail) trail = boosterTrail;
            Vector3 at = stage2 ? Centre(stage2) : transform.position;
            if (stage2)
            {
                DetachedStageProp.Launch(stage2.gameObject, Centre(stage2), carrierVelocity - transform.forward * Stage2DriftMps,
                    new Vector3(-StageTumbleDegPerSec, 0f, -7f), StageLifeSeconds, true);
                stage2 = null;
            }
            Fairing(ref fairingL, -1f, carrierVelocity);
            Fairing(ref fairingR, 1f, carrierVelocity);
            if (trail) trail.Burn(false);
            Sound(at);
        }

        private void Fairing(ref Transform half, float defaultSide, Vector3 carrierVelocity)
        {
            if (!half) return;
            Vector3 centre = Centre(half);
            float lateral = Vector3.Dot(centre - transform.position, transform.right);
            float side = Mathf.Abs(lateral) > 1e-3f ? Mathf.Sign(lateral) : defaultSide;
            Vector3 velocity = carrierVelocity + transform.right * side * FairingLateralMps - transform.forward * FairingAftMps;
            // it swings open about its aft edge: the nose end goes out first
            Vector3 hinge = AftEdge(half, centre);
            DetachedStageProp.Launch(half.gameObject, hinge, velocity, new Vector3(0f, side * FairingSwingDegPerSec, side * 18f), StageLifeSeconds, false);
            half = null;
        }

        /// <summary>
        /// Body <paramref name="slotIndex"/> leaves its socket: where it is and how it is turned, world space; the
        /// mounted model goes, the PBV wobbles ±5° on its attitude jets for 0.45 s, a puff and the separation's sound.
        /// False for no such socket.
        /// </summary>
        internal bool EjectPayloadSlot(int slotIndex, out Vector3 worldPos, out Quaternion worldRot)
        {
            worldPos = transform.position;
            worldRot = transform.rotation;
            if (slotIndex < 0 || slotIndex >= payloads.Length) return false;
            worldPos = transform.TransformPoint(StrategicTrajectory.PbvMountLocalPosition(slotIndex));
            GameObject piece = payloads[slotIndex];
            if (piece)
            {
                worldPos = piece.transform.position;
                worldRot = piece.transform.rotation;
                Destroy(piece);
                payloads[slotIndex] = null;
            }
            if (ejected[slotIndex]) return true;
            ejected[slotIndex] = true;
            EjectedCount++;
            PayloadEjections++;
            // the reaction of the push: the PBV kicks away from the socket and its jets damp it out
            float a = 60f * slotIndex * Mathf.Deg2Rad;
            wobbleAxis = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            wobbleAge = 0f;
            OrdnanceEffects.Pop(worldPos);
            Sound(worldPos);
            return true;
        }

        /// <summary>
        /// The bus is spent (its run retired it, or its body went): whatever a client had not yet seen go goes now, so
        /// nothing is left on the empty PBV.
        /// </summary>
        internal void Retire(Vector3 carrierVelocity)
        {
            if (retired) return;
            retired = true;
            driven = true;
            EndDecoyReentry();
            if (!Stage2Separated) SeparateStage2AndFairing(carrierVelocity, trail);
            for (int slot = 0; slot < payloads.Length; slot++)
            {
                if (ejected[slot]) continue;
                Vector3 p;
                Quaternion r;
                EjectPayloadSlot(slot, out p, out r);
            }
        }

        /// <summary>
        /// The PBV has let its last body go and flies on as a fourth decoy (0.0.23): no mid-air retirement. Whatever was
        /// still on it goes, it starts its slow 40°/s tumble about its own middle, and its burn-up trail is made, lit
        /// once it plunges back below 28 km (0.0.25; 0.0.24 8.5 km).
        /// </summary>
        internal void EnterDecoyReentry()
        {
            if (DecoyReentry || retired) return;
            DecoyReentry = true;
            if (!Stage2Separated) SeparateStage2AndFairing(velocity, trail);
            for (int slot = 0; slot < payloads.Length; slot++)
            {
                if (ejected[slot]) continue;
                Vector3 p;
                Quaternion r;
                EjectPayloadSlot(slot, out p, out r);
            }
            if (!pbv) return;
            wobbleAge = -1f;
            pbv.localRotation = pbvRest;
            pbvRestPos = pbv.localPosition;
            Transform parent = pbv.parent;
            pbvPivot = parent ? parent.InverseTransformPoint(Centre(pbv)) : pbvRestPos;
            try { pbvPlasma = OrdnanceEffects.AttachTrail(pbv.gameObject, StockFxProfile.BallisticPiledriver, visualOnly: true); }
            catch (Exception ex) { Warn(ex); }
        }

        /// <summary>The empty PBV's flight is over: its trail is left to fade.</summary>
        internal void EndDecoyReentry()
        {
            if (pbvPlasma) pbvPlasma.Detach();
            pbvPlasma = null;
            plasmaLit = false;
        }

        private void DecoyFlight(float dt)
        {
            if (pbv)
            {
                // a slow tumble about an axis tilted between its roll and pitch axes, about its own middle
                tumbleAngle = Mathf.Repeat(tumbleAngle + PbvTumbleDegPerSec * dt, 360f);
                Quaternion turn = Quaternion.AngleAxis(tumbleAngle, new Vector3(.6f, .25f, .76f).normalized);
                pbv.localRotation = turn * pbvRest;
                pbv.localPosition = pbvPivot + turn * (pbvRestPos - pbvPivot);
            }
            float sea = Datum.origin ? Datum.LocalSeaY : 0f;
            float altitude = pbv ? Centre(pbv).y - sea : transform.position.y - sea;
            if (altitudeKnown) climb = Mathf.Lerp(climb, (altitude - lastAltitude) / dt, Mathf.Clamp01(dt * 8f));
            lastAltitude = altitude;
            altitudeKnown = true;
            if (!pbvPlasma) return;
            bool on = MirvReentryEntity.PlasmaOn(altitude, climb);
            if (on == plasmaLit) return;
            plasmaLit = on;
            pbvPlasma.Burn(on);
        }

        private void OnDisable() { EndDecoyReentry(); }

        private static void Sound(Vector3 at)
        {
            try { RefitMedia.PlayStageSep(at); }
            catch (Exception ex) { Warn(ex); }
        }

        private static Vector3 Centre(Transform piece)
        {
            Renderer r = piece.GetComponent<Renderer>();
            return r ? r.bounds.center : piece.position;
        }

        private static Vector3 AftEdge(Transform piece, Vector3 centre)
        {
            MeshFilter filter = piece.GetComponent<MeshFilter>();
            if (!filter || !filter.sharedMesh) return centre;
            Bounds b = filter.sharedMesh.bounds;
            return piece.TransformPoint(new Vector3(b.center.x, b.center.y, b.min.z));
        }

        // ---------------------------------------------------------------- every frame

        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            Wobble(dt);
            if (DecoyReentry) DecoyFlight(dt);
            if (driven || retired) return;
            if (!entityLooked)
            {
                entityLooked = true;
                entity = GetComponentInParent<TorpedoEntity>();
            }
            // a plain visual is always its run's; a body on the server (or the host) is driven by its run too
            if (!entity || entity.Run) { driven = true; return; }
            Infer(dt);
        }

        private void Wobble(float dt)
        {
            if (wobbleAge < 0f || !pbv) return;
            wobbleAge += dt;
            float k = wobbleAge / WobbleSeconds;
            if (k >= 1f)
            {
                pbv.localRotation = pbvRest;
                wobbleAge = -1f;
                return;
            }
            float amp = WobbleDeg * (1f - k) * (1f - k) * Mathf.Sin(k * Mathf.PI * 3f);
            pbv.localRotation = pbvRest * Quaternion.Euler(-wobbleAxis.x * amp, wobbleAxis.y * amp, 0f);
        }

        /// <summary>A client's view: the stage moments read off the body's own flight, the bodies' release by the clock.</summary>
        private void Infer(float dt)
        {
            Vector3 p = transform.position;
            float sea = Datum.origin ? Datum.LocalSeaY : 0f;
            Vector3 global = Datum.origin ? GlobalPositionExtensions.ToGlobalPosition(p).AsVector3() : p;
            if (hasLast)
            {
                Vector3 v = (global - lastAt) / dt;
                if (v.sqrMagnitude < 1e8f) velocity = Vector3.Lerp(velocity, v, Mathf.Clamp01(dt * 4f));
            }
            lastAt = global;
            hasLast = true;
            if (!breached)
            {
                if (p.y <= sea + 2f) return;
                breached = true;
                breachAt = global;
            }
            float dx = global.x - breachAt.x, dz = global.z - breachAt.z;
            float horizontal = Mathf.Sqrt(dx * dx + dz * dz);
            float ground = new Vector2(velocity.x, velocity.z).magnitude;
            float s = StrategicTrajectory.LoftProgressFromState(horizontal, p.y - sea, velocity.y, ground);
            smoothed = Mathf.Lerp(smoothed, s, Mathf.Clamp01(dt * 2f));
            progress = Mathf.Max(progress, smoothed);
            if (progress >= StrategicTrajectory.Slb36Stage1SepFraction) SeparateStage1(velocity, trail);
            if (progress >= StrategicTrajectory.Slb36Stage2SepFraction) SeparateStage2AndFairing(velocity, trail);
            if (progress < StrategicTrajectory.Slb36DispenseStartFraction) return;
            int due = StrategicTrajectory.ReleasesDue(dispenseClock);
            dispenseClock += dt;
            for (int order = 0; order < due; order++)
            {
                int slot = StrategicTrajectory.SlotForRelease(order);
                if (ejected[slot]) continue;
                Vector3 at;
                Quaternion turn;
                EjectPayloadSlot(slot, out at, out turn);
            }
            // the last body is gone: the empty PBV flies on as a decoy, as it does on the server
            if (EjectedCount >= StrategicTrajectory.Slb36SlotCount) EnterDecoyReentry();
        }

        private static bool warned;
        private static void Warn(Exception ex)
        {
            if (warned) return;
            warned = true;
            if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow SLB-36 stages: " + ex.Message);
        }
    }

    /// <summary>
    /// A spent SLB-36 piece (a stage or a fairing half) on its own, without physics: it keeps the bus's velocity plus
    /// its own push, falls, turns at a steady rate about its own axes, trails a short puff of smoke and is gone after
    /// its life (or where it meets the sea).
    /// </summary>
    public sealed class DetachedStageProp : MonoBehaviour
    {
        private Vector3 velocity, spinDegPerSec;
        private ParticleSystem smoke;
        private float age;

        internal static DetachedStageProp Launch(GameObject piece, Vector3 pivot, Vector3 velocity, Vector3 spinDegPerSecLocal, float life, bool smoky)
        {
            if (!piece) return null;
            try
            {
                var root = new GameObject("UT_SLB36_" + piece.name);
                root.transform.SetPositionAndRotation(pivot, piece.transform.rotation);
                if (Datum.origin) root.transform.SetParent(Datum.origin, true);
                foreach (Collider col in piece.GetComponentsInChildren<Collider>(true)) { col.enabled = false; Destroy(col); }
                piece.transform.SetParent(root.transform, true);
                var prop = root.AddComponent<DetachedStageProp>();
                prop.velocity = velocity;
                prop.spinDegPerSec = spinDegPerSecLocal;
                if (smoky)
                {
                    Vector3 local = root.transform.InverseTransformPoint(piece.transform.position);
                    prop.smoke = StockMissileFx.Burnout(StockFxProfile.BallisticPiledriver, root.transform, new Vector3(local.x, local.y, local.z - 1f), 22f);
                    if (prop.smoke) prop.smoke.Play();
                }
                Destroy(root, life);
                return prop;
            }
            catch (Exception) { return null; }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            age += dt;
            if (smoke && age > 2.5f)
            {
                smoke.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                smoke = null;
            }
            velocity += Vector3.down * 9.81f * dt;
            velocity *= Mathf.Exp(-.04f * dt);
            transform.position += velocity * dt;
            transform.Rotate(spinDegPerSec * dt, Space.Self);
            float sea = Datum.origin ? Datum.LocalSeaY : 0f;
            if (transform.position.y > sea) return;
            Vector3 p = transform.position;
            OrdnanceEffects.Splash(new Vector3(p.x, sea, p.z), .75f);
            Destroy(gameObject);
        }
    }
}
