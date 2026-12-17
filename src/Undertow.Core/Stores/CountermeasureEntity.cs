using System;
using System.Collections.Generic;
using Undertow.Acoustics;
using Undertow.Content;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Stores
{
    /// <summary>
    /// One countermeasure in the sea (Core 0.0.27): a soft decoy (NM-2 hovering noise maker, SD-5 / MD-6 mobile
    /// decoys, TD-1 towed decoy) whose noise can seduce a torpedo's seeker, or a hard-kill interceptor (ATT-16
    /// anti-torpedo torpedo, ATR-10 rocket depth charge) that destroys a torpedo in mid-water. It is simulated on the
    /// server in global metres (y above the sea), heard through the acoustic world as a loud source, shown on its own
    /// side's displays through an <see cref="OrdnanceEntry"/>, and drawn with its authored store model.
    /// </summary>
    public sealed class CountermeasureEntity : MonoBehaviour
    {
        public static readonly List<CountermeasureEntity> Live = new List<CountermeasureEntity>();

        private const float Gravity = 9.81f;
        /// <summary>A store thrown off a deck leaves it this fast, m/s.</summary>
        private const float DeckEjectSpeed = 9f;
        /// <summary>A mobile decoy is pushed out of its ejector this fast, m/s; an ATT-16 leaves its tube this fast.</summary>
        private const float DecoyEjectSpeed = 2f, InterceptorExitSpeed = 10f;
        /// <summary>The TD-1 cable pays out this fast, m/s; the body reaches its tow depth after this much cable, m.</summary>
        private const float TowPayoutMps = 10f, TowDepthReachM = 60f;
        private const int CablePoints = 16;

        public string Model { get; private set; }
        public CountermeasureSpec Spec { get; private set; }
        public Unit Launcher { get; private set; }
        public int Side { get; private set; }
        public FactionHQ Hq { get; private set; }
        /// <summary>Global metres: x east, z north, y above the sea surface.</summary>
        public Vector3 Position { get; private set; }
        public Vector3 Velocity { get; private set; }
        public float HeadingDeg { get; private set; }
        public float SpeedMps { get; private set; }
        /// <summary>The torpedo a hard-kill interceptor is sent against.</summary>
        public TorpedoRun TargetTorpedo { get; private set; }
        /// <summary>Core 0.0.30: an ATR-10 laid on a shallow submarine contact goes for this point (global, y = -depth).</summary>
        public bool HasTargetPoint { get; private set; }
        public Vector3 TargetPoint { get; private set; }
        /// <summary>Submarine hulls this interceptor's warhead reached.</summary>
        public int SubmarinesHit { get; private set; }
        /// <summary>A torpedo has spent itself on this decoy, or this interceptor has gone off.</summary>
        public bool Consumed { get; private set; }
        public bool Active { get; private set; }
        public float Age { get; private set; }

        public bool IsSoftDecoy { get { return Spec != null && Spec.Layer == CountermeasureLayer.SoftDecoy; } }
        public bool IsHardKill { get { return Spec != null && Spec.Layer == CountermeasureLayer.HardKill; } }
        public bool Underwater { get { return Position.y < -.3f; } }
        /// <summary>Paid-out TD-1 cable, m.</summary>
        public float CableOutM { get { return payout; } }

        private GameObject visual;
        // 0.0.28: the native Missile body that carries the model on the server (null: the plain visual above)
        private TorpedoEntity body;
        private Vector3 interceptAim;
        private bool hasInterceptAim;
        private StoreWake wake;
        private OrdnanceSpinner spinner;
        private MissileTrail trail;
        private ParticleSystem jammerBubbles, jammerCavity;
        private LineRenderer cable;
        private Material cableMaterial;
        private AcousticSource source;
        private AcousticWorld sourceWorld;
        private OrdnanceEntry entry;
        private Vector3 forward = Vector3.forward;
        private Vector3 ejectDir = Vector3.right;
        private float targetDepthY = -10f;
        private float courseDeg, baseHeading;
        private bool airborne;
        private float wetAge;
        private float floorY = float.NegativeInfinity, nextSounding;
        private bool retired;
        // TD-1
        private readonly List<Vector3> crumbs = new List<Vector3>();
        private readonly Vector3[] cablePath = new Vector3[CablePoints];
        private Vector3 sternLocal;
        private float nextCrumb, payout;
        // ATT-16
        private float lostFor;
        // ATR-10
        private Vector3 arcLaunch, arcEntry;
        private float arcApex, arcLength = 1f, arcU, fuzeY = -30f, salvoOffset;
        private bool arcDone;

        // ---------------------------------------------------------------- spawning

        /// <summary>
        /// A soft decoy out of <paramref name="launcher"/>: <paramref name="launchLocal"/> and
        /// <paramref name="ejectDirLocal"/> are in scene (floating-origin) space; <paramref name="launchDepthY"/> is
        /// the global y it runs or hovers at once in the water. One launched above the sea is thrown in first.
        /// </summary>
        internal static CountermeasureEntity SpawnSoftDecoy(Unit launcher, string model, Vector3 launchLocal, Vector3 ejectDirLocal, float launchDepthY)
        {
            CountermeasureSpec spec = CountermeasureSpecs.For(model);
            if (!launcher || spec == null || spec.Layer != CountermeasureLayer.SoftDecoy || !Datum.origin) return null;
            CountermeasureEntity e = null;
            try
            {
                e = Create(launcher, model, spec, launchLocal);
                Vector3 eject = new Vector3(ejectDirLocal.x, 0f, ejectDirLocal.z);
                if (eject.sqrMagnitude < 1e-4f) eject = -launcher.transform.forward;
                eject.y = 0f;
                e.ejectDir = eject.sqrMagnitude > 1e-4f ? eject.normalized : Vector3.back;
                e.forward = e.ejectDir;
                e.courseDeg = CountermeasureLogic.BearingDeg(e.ejectDir.x, e.ejectDir.z);
                e.targetDepthY = Mathf.Min(-3f, launchDepthY);
                Vector3 shipForward = launcher.transform.forward;
                bool starboard = Vector3.Dot(e.ejectDir, launcher.transform.right) >= 0f;
                e.baseHeading = CountermeasureLogic.DivergingHeading(CountermeasureLogic.BearingDeg(shipForward.x, shipForward.z), starboard);
                Vector3 shipVelocity = launcher.rb ? launcher.rb.linearVelocity : Vector3.zero;
                if (spec.Motion == CountermeasureMotionKind.TowedStern) e.BeginTow(launchLocal);
                else if (!e.Underwater)
                {
                    e.airborne = true;
                    // 0.0.28: thrown up along the canted bore of its launcher (at least 3 m/s up)
                    Vector3 bore = ejectDirLocal.sqrMagnitude > 1e-4f ? ejectDirLocal.normalized : Vector3.zero;
                    float flat = Mathf.Sqrt(bore.x * bore.x + bore.z * bore.z);
                    float lift = bore.y > 0f && flat > .2f ? Mathf.Min(9f, DeckEjectSpeed * bore.y / flat) : 0f;
                    e.Velocity = shipVelocity + (Vector3)(e.ejectDir * DeckEjectSpeed) + Vector3.up * Mathf.Max(3f, lift);
                }
                else
                {
                    e.Velocity = e.ejectDir * DecoyEjectSpeed;
                    OrdnanceEffects.Bubbles(launchLocal, ejectDirLocal);
                }
                e.SetupEffects();
                if (!e.airborne) e.EnterWater(false);
                e.Present();
                // the mortar thump, the canister's gas and the chemical fizz (0.0.27); near-2D for the boat at the helm
                bool ownBoat = OwnHelm(launcher);
                RefitMedia.PlayDecoyEject(launchLocal, ownBoat);
                return e;
            }
            catch (Exception ex)
            {
                if (e) Destroy(e.gameObject);
                if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow " + model + " decoy: " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// Core 0.0.30: an ATR-10 rocket laid on a shallow submarine contact at <paramref name="targetLocal"/> (scene space, at
        /// the contact's estimated depth): it enters the water there, sinks to that depth and goes off.
        /// </summary>
        internal static CountermeasureEntity SpawnAtr10AtSubmarine(Unit launcher, Vector3 launchLocal, Vector3 launchDirLocal, Vector3 targetLocal,
            float salvoOffsetMeters)
        {
            return SpawnHardKill(launcher, "ATR-10", launchLocal, launchDirLocal, null, salvoOffsetMeters, true, Global(targetLocal));
        }

        /// <summary>
        /// A hard-kill interceptor out of <paramref name="launcher"/> against <paramref name="targetTorpedo"/> (scene
        /// space launch point and direction). An ATR-10 is offset <paramref name="salvoOffsetMeters"/> along the
        /// torpedo's track so a salvo lays a picket line across its way; with <paramref name="atPoint"/> it is laid on
        /// <paramref name="pointGlobal"/> instead (Core 0.0.30: a shallow submarine contact).
        /// </summary>
        internal static CountermeasureEntity SpawnHardKill(Unit launcher, string model, Vector3 launchLocal, Vector3 launchDirLocal,
            TorpedoRun targetTorpedo, float salvoOffsetMeters = 0f, bool atPoint = false, Vector3 pointGlobal = default(Vector3))
        {
            CountermeasureSpec spec = CountermeasureSpecs.For(model);
            if (!launcher || spec == null || spec.Layer != CountermeasureLayer.HardKill || !Datum.origin) return null;
            CountermeasureEntity e = null;
            try
            {
                e = Create(launcher, model, spec, launchLocal);
                e.TargetTorpedo = targetTorpedo;
                e.HasTargetPoint = atPoint && model == "ATR-10";
                e.TargetPoint = pointGlobal;
                e.salvoOffset = salvoOffsetMeters;
                Vector3 dir = launchDirLocal.sqrMagnitude > 1e-4f ? launchDirLocal.normalized : launcher.transform.forward;
                e.forward = dir;
                if (spec.Motion == CountermeasureMotionKind.BallisticRocketBarrage)
                {
                    e.BeginRocket();
                    if (e.body) e.BodyStep(e.body, Time.fixedDeltaTime);
                }
                else if (!e.Underwater)
                {
                    e.airborne = true;
                    Vector3 shipVelocity = launcher.rb ? launcher.rb.linearVelocity : Vector3.zero;
                    e.Velocity = shipVelocity + dir * DeckEjectSpeed + Vector3.up * 2f;
                }
                else
                {
                    e.Velocity = dir * InterceptorExitSpeed;
                    OrdnanceEffects.LaunchBurst(launchLocal, dir);
                }
                e.SetupEffects();
                if (spec.Motion != CountermeasureMotionKind.BallisticRocketBarrage && !e.airborne) e.EnterWater(false);
                e.Present();
                // an ATT-16 leaves its tube like a torpedo; an ATR-10 roars off its rail like a breaching missile (0.0.27)
                bool ownBoat = OwnHelm(launcher);
                if (model == "ATT-16") RefitMedia.PlayLaunch(launchLocal, ownBoat);
                else if (model == "ATR-10") RefitMedia.PlayBreach(launchLocal);
                return e;
            }
            catch (Exception ex)
            {
                if (e) Destroy(e.gameObject);
                if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow " + model + " interceptor: " + ex.Message);
                return null;
            }
        }

        private static CountermeasureEntity Create(Unit launcher, string model, CountermeasureSpec spec, Vector3 launchLocal)
        {
            var holder = new GameObject("Undertow.CM." + model);
            holder.transform.position = launchLocal;
            var e = holder.AddComponent<CountermeasureEntity>();
            e.Model = model;
            e.Spec = spec;
            e.Launcher = launcher;
            e.Hq = launcher.NetworkHQ;
            e.Side = SideOf(launcher);
            e.Position = Global(launchLocal);
            e.Active = true;
            // 0.0.28: a native Missile body (stock map arrow, tooltip, red aim line and follow camera) carries the model;
            // the plain graphics-only model stays the fallback (no spawner, offline, or before the encyclopedia loads)
            if (e.TrySpawnBody(launchLocal)) e.visual = e.body.CountermeasureVisual;
            else e.BuildVisual();
            e.entry = OrdnanceTracker.RegisterCountermeasure(e, model, e.Side, e.Hq, spec.Layer == CountermeasureLayer.SoftDecoy);
            if (e.body) e.entry.BackingUnit = e.body.Missile;
            Live.Add(e);
            return e;
        }

        /// <summary>The native body (as <see cref="TorpedoRun"/> spawns one) on the server: no collisions of its own, flown from here.</summary>
        private bool TrySpawnBody(Vector3 launchLocal)
        {
            if (!Launcher || !Launcher.IsServer) return false;
            MissileDefinition definition = TorpedoUnitFactory.DefinitionFor(Model);
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            if (!definition || !spawner) return false;
            Missile spawned = null;
            try
            {
                Vector3 velocity = Launcher.rb ? Launcher.rb.linearVelocity : Vector3.zero;
                spawned = spawner.SpawnMissile(definition, launchLocal, Launcher.transform.rotation, velocity, null, Launcher);
                if (!spawned) return false;
                TorpedoEntity entity = spawned.GetComponent<TorpedoEntity>();
                if (entity == null) { spawned.Detonate(Vector3.up, false, false); return false; }
                body = entity;
                entity.LaunchCountermeasure(this, Launcher, velocity);
                return true;
            }
            catch (Exception ex)
            {
                if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow " + Model + " native body: " + ex.Message);
                if (spawned && !body) spawned.Detonate(Vector3.up, false, false);
                body = null;
                return false;
            }
        }

        /// <summary>The native body's physics step on the server: carried to where this countermeasure is, aimed where it is going.</summary>
        internal void BodyStep(TorpedoEntity entity, float dt)
        {
            if (entity != body || retired || !Datum.origin || dt <= 0f) return;
            Vector3 f = forward.sqrMagnitude > 1e-6f ? forward.normalized : Vector3.forward;
            Quaternion attitude = Quaternion.LookRotation(f, Mathf.Abs(f.y) > .995f ? Vector3.forward : Vector3.up);
            entity.Signature(Local(Position), Velocity.magnitude, !arcDone);
            entity.DriveBody(Local(Position), attitude, dt);
            Vector3 aim, aimVelocity;
            Unit homing;
            AimPoint(out aim, out aimVelocity, out homing);
            entity.Aim(new GlobalPosition(aim.x, aim.y, aim.z), aimVelocity, homing);
        }

        /// <summary>The native body is gone (spent, shot down or cleaned up): so is this countermeasure.</summary>
        internal void BodyGone(TorpedoEntity entity)
        {
            if (entity == null || entity != body) return;
            body = null;
            if (entry != null) entry.BackingUnit = null;
            if (!retired) Retire();
        }

        /// <summary>
        /// Where it is going for the map's arrow and red line (global): an ATT-16 its intercept lead on its torpedo (whose
        /// body it homes on), an ATR-10 its water entry then its torpedo, SD-5 / MD-6 ahead along their course, NM-2 its
        /// hover point, TD-1 the stern fairlead it is towed from.
        /// </summary>
        private void AimPoint(out Vector3 aim, out Vector3 aimVelocity, out Unit homing)
        {
            aimVelocity = Vector3.zero;
            homing = null;
            bool liveTarget = TargetTorpedo && TargetTorpedo.IsLiveUnderwaterTorpedo;
            if (liveTarget && TargetTorpedo.Body) homing = TargetTorpedo.Body.Missile;
            switch (Spec.Motion)
            {
                case CountermeasureMotionKind.HomingInterceptor:
                    aim = hasInterceptAim ? interceptAim : Position + forward * 100f;
                    if (liveTarget) aimVelocity = TargetTorpedo.WeaponVelocity;
                    return;
                case CountermeasureMotionKind.BallisticRocketBarrage:
                    aim = !arcDone ? arcEntry : liveTarget ? TargetTorpedo.WeaponPosition : new Vector3(Position.x, fuzeY, Position.z);
                    if (liveTarget) aimVelocity = TargetTorpedo.WeaponVelocity;
                    return;
                case CountermeasureMotionKind.TowedStern:
                    aim = Launcher ? Global(Launcher.transform.TransformPoint(sternLocal)) : Position;
                    return;
                case CountermeasureMotionKind.HoverJammer:
                    aim = new Vector3(Position.x + ejectDir.x * 60f, Mathf.Min(Position.y, targetDepthY), Position.z + ejectDir.z * 60f);
                    return;
                default:
                    Vector3 level = CountermeasureLogic.HeadingVector(courseDeg);
                    aim = new Vector3(Position.x + level.x * 600f, targetDepthY, Position.z + level.z * 600f);
                    return;
            }
        }

        /// <summary>The map's aim point for a countermeasure the stock map does not draw (no native body), global.</summary>
        internal bool TryGetMapAim(out Vector3 globalAim)
        {
            globalAim = Position;
            if (retired || Spec == null) return false;
            Vector3 v;
            Unit u;
            AimPoint(out globalAim, out v, out u);
            return (globalAim - Position).sqrMagnitude > 1f;
        }

        /// <summary>Its native Missile body on the server, or null.</summary>
        internal TorpedoEntity Body { get { return body; } }

        /// <summary>The launcher is the boat the local helm is on: its own launches are heard in the cabin.</summary>
        private static bool OwnHelm(Unit launcher)
        {
            var helm = Undertow.Helm.HelmStation.Instance;
            return helm && helm.Boat && launcher && (Unit)helm.Boat.Ship == launcher;
        }

        private static int SideOf(Unit launcher)
        {
            var driver = AcousticDriver.Instance;
            if (!driver || driver.World == null || !launcher) return -1;
            var carrier = driver.CarrierOf(launcher);
            if (carrier != null) return carrier.Side;
            var kit = driver.KitOf(launcher);
            if (kit != null) return kit.Side;
            return driver.SideFor(launcher.NetworkHQ);
        }

        /// <summary>The authored store model, graphics only: it never collides with its launcher or anything else.</summary>
        private void BuildVisual()
        {
            GameObject prefab = StoreDrill.VisualPrefab(Model);
            if (!prefab) return;
            visual = Instantiate(prefab, transform, false);
            visual.name = "UT_CM_" + Model;
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            visual.SetActive(true);
            foreach (var col in visual.GetComponentsInChildren<Collider>(true))
            {
                col.enabled = false;
                Destroy(col);
            }
            foreach (var body in visual.GetComponentsInChildren<Rigidbody>(true)) Destroy(body);
        }

        private void SetupEffects()
        {
            Transform anchor = visual ? visual.transform : transform;
            switch (Spec.Motion)
            {
                case CountermeasureMotionKind.HoverJammer:
                    // the chemical charge: a dense cloud of bubbles and a gas cavity round the canister
                    jammerBubbles = StoreWake.Emitter(anchor, "bubbles", Vector3.zero, .38f, 2.4f, 46f);
                    jammerCavity = StoreWake.Emitter(anchor, "cavity", Vector3.up * .3f, .7f, 1.6f, 14f);
                    Dense(jammerBubbles, 260, -.06f);
                    Dense(jammerCavity, 90, -.03f);
                    break;
                case CountermeasureMotionKind.MobileEvasive:
                case CountermeasureMotionKind.HomingInterceptor:
                    if (visual)
                    {
                        wake = StoreWake.Attach(visual, false);
                        spinner = OrdnanceEffects.AttachPropeller(visual);
                    }
                    break;
                case CountermeasureMotionKind.TowedStern:
                    if (visual) wake = StoreWake.Attach(visual, false);
                    break;
                case CountermeasureMotionKind.BallisticRocketBarrage:
                    if (visual)
                    {
                        trail = OrdnanceEffects.AttachTrail(visual, OrdnanceEffects.PropulsionProfile(Model));
                        if (trail) trail.Burn(true);
                    }
                    break;
            }
        }

        private static void Dense(ParticleSystem ps, int most, float gravity)
        {
            if (!ps) return;
            var main = ps.main;
            main.maxParticles = most;
            main.gravityModifier = gravity;
        }

        private void EnterWater(bool splash)
        {
            airborne = false;
            wetAge = Age;
            if (splash) OrdnanceEffects.Splash(Local(new Vector3(Position.x, 0f, Position.z)), .35f);
            if (jammerBubbles) jammerBubbles.Play();
            if (jammerCavity) jammerCavity.Play();
            Sound(true);
        }

        private void BeginTow(Vector3 launchLocal)
        {
            sternLocal = Launcher.transform.InverseTransformPoint(launchLocal);
            payout = 0f;
            Vector3 p = Position;
            p.y = -1f;
            Position = p;
            var shader = Shader.Find("Sprites/Default");
            if (!shader) return;
            cableMaterial = new Material(shader) { name = "UT_TD1_Cable", hideFlags = HideFlags.HideAndDontSave };
            cableMaterial.color = new Color(.16f, .17f, .18f, 1f);
            var node = new GameObject("UT_TD1_Cable");
            node.transform.SetParent(transform, false);
            cable = node.AddComponent<LineRenderer>();
            cable.useWorldSpace = true;
            cable.positionCount = CablePoints;
            cable.widthMultiplier = .18f;
            cable.numCapVertices = 2;
            cable.shadowCastingMode = ShadowCastingMode.Off;
            cable.receiveShadows = false;
            cable.sharedMaterial = cableMaterial;
            cable.startColor = cable.endColor = cableMaterial.color;
        }

        private void BeginRocket()
        {
            Vector3 targetPos, targetVel;
            if (TargetTorpedo && TargetTorpedo.IsLiveUnderwaterTorpedo)
            {
                targetPos = TargetTorpedo.WeaponPosition;
                targetVel = TargetTorpedo.WeaponVelocity;
            }
            else if (HasTargetPoint)
            {
                targetPos = TargetPoint;
                targetVel = Vector3.zero;
            }
            else
            {
                Vector3 ahead = new Vector3(forward.x, 0f, forward.z);
                ahead = ahead.sqrMagnitude > 1e-4f ? ahead.normalized : Vector3.forward;
                targetPos = Position + ahead * 1000f;
                targetPos.y = -30f;
                targetVel = Vector3.zero;
            }
            float flight, sink;
            CountermeasureLogic.ComputeAtr10Aim(Position, targetPos, targetVel, salvoOffset, out arcEntry, out arcApex, out flight, out sink);
            arcLaunch = Position;
            arcLength = Mathf.Max(1f, CountermeasureLogic.EstimateArcLength(arcLaunch, arcEntry, arcApex, 24));
            arcU = 0f;
            arcDone = false;
            fuzeY = Mathf.Min(-4f, targetPos.y + targetVel.y * (flight + sink));
            Velocity = (CountermeasureLogic.ComputeAtr10ArcPoint(arcLaunch, arcEntry, arcApex, .01f) - arcLaunch).normalized * Spec.CruiseSpeedMps;
            forward = Velocity.normalized;
        }

        // ---------------------------------------------------------------- the simulation

        private void FixedUpdate()
        {
            if (retired || Spec == null) return;
            float dt = Time.fixedDeltaTime;
            if (dt <= 0f) return;
            if (!Datum.origin) { Retire(); return; }
            Age += dt;
            if (Age > Spec.EnduranceSeconds) { Expire(); return; }
            Sound(false);
            switch (Spec.Motion)
            {
                case CountermeasureMotionKind.HoverJammer: Hover(dt); break;
                case CountermeasureMotionKind.MobileEvasive: Mobile(dt); break;
                case CountermeasureMotionKind.TowedStern: Towed(dt); break;
                case CountermeasureMotionKind.HomingInterceptor: Interceptor(dt); break;
                case CountermeasureMotionKind.BallisticRocketBarrage: Rocket(dt); break;
            }
            if (retired) return;
            SpeedMps = Velocity.magnitude;
            if (spinner)
            {
                if (!airborne && Underwater) spinner.SetSpeed(SpeedMps, Spec.CruiseSpeedMps);
                else spinner.Halt();
            }
            if (Velocity.x * Velocity.x + Velocity.z * Velocity.z > .0025f) HeadingDeg = CountermeasureLogic.BearingDeg(Velocity.x, Velocity.z);
            Radiate();
            PresentEntry();
            if (IsHardKill && !airborne && Underwater && (Spec.Motion != CountermeasureMotionKind.BallisticRocketBarrage || arcDone)) CheckKill();
        }

        /// <summary>Thrown off a deck: it falls under gravity until it meets the sea.</summary>
        private void StepAirborne(float dt)
        {
            Velocity += Vector3.down * Gravity * dt;
            Vector3 p = Position + Velocity * dt;
            if (Velocity.sqrMagnitude > 1e-4f) forward = Velocity.normalized;
            if (p.y <= 0f)
            {
                p.y = -.5f;
                Position = p;
                Velocity = new Vector3(Velocity.x, 0f, Velocity.z) * .25f;
                EnterWater(true);
                return;
            }
            Position = p;
        }

        /// <summary>NM-2: drifts out at 4 m/s slowing to a hover over 2.5 s, then sinks at 0.15 m/s.</summary>
        private void Hover(float dt)
        {
            if (airborne) { StepAirborne(dt); return; }
            float since = Age - wetAge;
            float drift = CountermeasureLogic.HoverDriftSpeed(Spec.CruiseSpeedMps, since);
            float vy = Position.y > targetDepthY + .5f ? -Mathf.Max(Spec.SinkSpeedMps, 1.5f) : -Spec.SinkSpeedMps;
            Velocity = ejectDir * drift + Vector3.up * vy;
            if (drift > .05f) forward = ejectDir;
            Integrate(dt, -1f, 2f);
        }

        /// <summary>SD-5 / MD-6: runs up to cruise over 2.5 s on a course 45 degrees off the launcher's, weaving +-18 degrees.</summary>
        private void Mobile(float dt)
        {
            if (airborne) { StepAirborne(dt); return; }
            float since = Age - wetAge;
            float speed = CountermeasureLogic.RunUpSpeed(DecoyEjectSpeed, Spec.CruiseSpeedMps, since, CountermeasureLogic.DecoyRunUpSeconds);
            float wanted = CountermeasureLogic.SerpentineHeading(baseHeading, Age);
            float turn = Spec.TurnRateDegPerSec > 0f ? Spec.TurnRateDegPerSec * dt : 360f;
            courseDeg += Mathf.Clamp(CountermeasureLogic.DeltaAngle(courseDeg, wanted), -turn, turn);
            Vector3 level = CountermeasureLogic.HeadingVector(courseDeg);
            float vy = Mathf.Clamp((targetDepthY - Position.y) * .5f, -2f, 2f);
            Velocity = level * speed + Vector3.up * vy;
            forward = Velocity.sqrMagnitude > 1e-4f ? Velocity.normalized : level;
            Integrate(dt, -1.5f, 3f);
            if (wake) wake.Drive(speed, Spec.CruiseSpeedMps);
        }

        /// <summary>TD-1: 260 m of cable behind the ship along its own track, the body 12 m down.</summary>
        private void Towed(float dt)
        {
            if (!Launcher || Launcher.disabled) { Retire(); return; }
            Transform ship = Launcher.transform;
            Vector3 stern = Global(ship.TransformPoint(sternLocal));
            if (Age >= nextCrumb)
            {
                nextCrumb = Age + .25f;
                crumbs.Insert(0, stern);
                if (crumbs.Count > 480) crumbs.RemoveAt(crumbs.Count - 1);
            }
            payout = Mathf.Min(Spec.TowCableLengthM, payout + TowPayoutMps * dt);
            Vector3 back = -ship.forward;
            Vector3 at = CountermeasureLogic.PointAlongTrack(stern, crumbs, payout, back);
            Vector3 ahead = CountermeasureLogic.PointAlongTrack(stern, crumbs, Mathf.Max(0f, payout - 8f), back);
            float depth = -Mathf.Lerp(1f, Spec.TowDepthM, Mathf.Clamp01(payout / TowDepthReachM));
            if (!float.IsNegativeInfinity(floorY)) depth = Mathf.Max(depth, Mathf.Min(-1f, floorY + 2f));
            Vector3 next = new Vector3(at.x, depth, at.z);
            Velocity = (next - Position) / dt;
            Vector3 nose = new Vector3(ahead.x - at.x, 0f, ahead.z - at.z);
            if (nose.sqrMagnitude > 1e-4f) forward = nose.normalized;
            Position = next;
            if (wake) wake.Drive(Velocity.magnitude, 8f);
            DrawCable(stern, back);
        }

        private void DrawCable(Vector3 stern, Vector3 back)
        {
            if (!cable) return;
            cable.enabled = true;
            // 0.0.28: the first point is the transom fairlead, the second the end of the straight aft lead-out, then the
            // cable curves onto the ship's track (CountermeasureLogic.ComputeTowCablePoint): never sideways through the hull
            float lead = Mathf.Min(CountermeasureLogic.TowFairleadLeadM, payout);
            for (int i = 0; i < CablePoints; i++)
            {
                float along = i == 0 ? 0f : i == 1 ? lead : lead + (payout - lead) * (i - 1) / (CablePoints - 2);
                cablePath[i] = Local(CountermeasureLogic.ComputeTowCablePoint(stern, back, crumbs, along, payout, Position));
            }
            cable.SetPositions(cablePath);
        }

        /// <summary>ATT-16: runs up to 42 m/s over 1.8 s and steers onto the intercept lead of its torpedo.</summary>
        private void Interceptor(float dt)
        {
            if (airborne) { StepAirborne(dt); return; }
            float since = Age - wetAge;
            float speed = CountermeasureLogic.RunUpSpeed(InterceptorExitSpeed, Spec.CruiseSpeedMps, since, CountermeasureLogic.InterceptorRunUpSeconds);
            if (!TargetTorpedo || !TargetTorpedo.IsLiveUnderwaterTorpedo)
                TargetTorpedo = NearestHostileTorpedo(CountermeasureLogic.InterceptorReacquireRangeM);
            Vector3 aim;
            if (TargetTorpedo)
            {
                lostFor = 0f;
                float tti;
                CountermeasureLogic.ComputeInterceptLead(Position, Mathf.Max(speed, 1f), TargetTorpedo.WeaponPosition, TargetTorpedo.WeaponVelocity,
                    30f, out aim, out tti);
                interceptAim = aim;
                hasInterceptAim = true;
            }
            else
            {
                lostFor += dt;
                if (lostFor >= CountermeasureLogic.InterceptorLostSeconds) { SelfDestruct(); return; }
                aim = Position + forward * 100f;
            }
            // clear the launcher on its exit course first
            Vector3 desired = since < .4f ? forward : aim - Position;
            forward = CountermeasureLogic.SteerToward(forward, desired, Spec.TurnRateDegPerSec * dt, Spec.PitchRateDegPerSec * dt);
            Velocity = forward * speed;
            Integrate(dt, -2f, 2f);
            if (wake) wake.Drive(speed, Spec.CruiseSpeedMps);
        }

        /// <summary>ATR-10: along its arc at 185 m/s to the water entry, then down at 24 m/s to the torpedo's depth.</summary>
        private void Rocket(float dt)
        {
            if (!arcDone)
            {
                arcU += Spec.CruiseSpeedMps * dt / arcLength;
                Vector3 next = CountermeasureLogic.ComputeAtr10ArcPoint(arcLaunch, arcEntry, arcApex, arcU);
                Velocity = (next - Position) / dt;
                if (Velocity.sqrMagnitude > 1e-4f) forward = Velocity.normalized;
                if (arcU >= 1f || (arcU > .5f && next.y <= 0f))
                {
                    arcDone = true;
                    next.y = Mathf.Min(next.y, -.5f);
                    Position = next;
                    if (body) body.Signature(Local(Position), Velocity.magnitude, false);
                    OrdnanceEffects.Splash(Local(new Vector3(next.x, 0f, next.z)), .6f);
                    // the motor is spent at the entry: the flame and smoke are shed, bubbles follow it down
                    if (trail) { trail.Detach(); trail = null; }
                    if (visual) wake = StoreWake.Attach(visual, false);
                    wetAge = Age;
                    Sound(true);
                    return;
                }
                Position = next;
                return;
            }
            if (TargetTorpedo && TargetTorpedo.IsLiveUnderwaterTorpedo) fuzeY = Mathf.Min(-4f, TargetTorpedo.WeaponPosition.y);
            else if (HasTargetPoint) fuzeY = Mathf.Min(-4f, TargetPoint.y);
            Velocity = Vector3.down * Spec.SinkSpeedMps;
            forward = Vector3.down;
            Position += Velocity * dt;
            if (wake) wake.Drive(Spec.SinkSpeedMps, Spec.SinkSpeedMps);
            if (Position.y <= fuzeY || (!float.IsNegativeInfinity(floorY) && Position.y <= floorY + 1f)) DetonateHardKill(Position);
        }

        /// <summary>One step of the velocity, held under <paramref name="ceilingY"/> and <paramref name="floorMargin"/> over the seabed.</summary>
        private void Integrate(float dt, float ceilingY, float floorMargin)
        {
            Vector3 p = Position + Velocity * dt;
            if (!float.IsNegativeInfinity(floorY) && p.y < floorY + floorMargin) p.y = floorY + floorMargin;
            if (p.y > ceilingY) p.y = ceilingY;
            Position = p;
        }

        /// <summary>The seabed under it twice a second (global y), or none known.</summary>
        private void Sound(bool force)
        {
            if (!force && Age < nextSounding) return;
            nextSounding = Age + .5f;
            floorY = float.NegativeInfinity;
            if (!Ocean.WaterColumn.Ready) return;
            float depth = Ocean.WaterColumn.DepthAt(Position.x, Position.z);
            if (float.IsNaN(depth) || float.IsInfinity(depth) || depth <= 0f) return;
            floorY = -depth;
        }

        // ---------------------------------------------------------------- hard kill

        private TorpedoRun NearestHostileTorpedo(float reach)
        {
            float best = reach * reach;
            TorpedoRun pick = null;
            var live = OrdnanceTracker.Live;
            for (int i = 0; i < live.Count; i++)
            {
                OrdnanceEntry e = live[i];
                if (e == null || !e.Run || !e.Run.IsLiveUnderwaterTorpedo || !Hostile(Hq, Side, e)) continue;
                float d2 = (e.Run.WeaponPosition - Position).sqrMagnitude;
                if (d2 >= best) continue;
                best = d2;
                pick = e.Run;
            }
            return pick;
        }

        private void CheckKill()
        {
            float r2 = Spec.KillRadiusM * Spec.KillRadiusM;
            var live = OrdnanceTracker.Live;
            for (int i = 0; i < live.Count; i++)
            {
                OrdnanceEntry e = live[i];
                if (e == null || !e.Run || !e.Run.IsLiveUnderwaterTorpedo || !Hostile(Hq, Side, e)) continue;
                if ((e.Run.WeaponPosition - Position).sqrMagnitude > r2) continue;
                DetonateHardKill(Position);
                return;
            }
        }

        /// <summary>
        /// The interceptor's warhead goes off at <paramref name="globalAt"/>: every live hostile torpedo inside its kill
        /// radius is destroyed there (TorpedoRun.InterceptByHardKill).
        /// </summary>
        internal void DetonateHardKill(Vector3 globalAt)
        {
            if (retired) return;
            float r2 = Spec.KillRadiusM * Spec.KillRadiusM;
            var hits = new List<TorpedoRun>();
            var live = OrdnanceTracker.Live;
            for (int i = 0; i < live.Count; i++)
            {
                OrdnanceEntry e = live[i];
                if (e == null || !e.Run || !e.Run.IsLiveUnderwaterTorpedo || !Hostile(Hq, Side, e)) continue;
                if ((e.Run.WeaponPosition - globalAt).sqrMagnitude <= r2) hits.Add(e.Run);
            }
            Consumed = true;
            OrdnanceEffects.DetonateUnderwater(Local(globalAt), Vector3.up, false);
            // 0.0.28: a mid-water kill is heard like a torpedo hit
            RefitMedia.PlayHit(Local(globalAt));
            for (int i = 0; i < hits.Count; i++)
                if (hits[i]) hits[i].InterceptByHardKill(Model, Launcher, Local(hits[i].WeaponPosition));
            if (Model == "ATR-10") DamageShallowSubmarines(globalAt);
            Retire();
        }

        /// <summary>
        /// Core 0.0.30: an ATR-10 depth charge also hurts every hostile submarine whose hull is inside its kill radius and
        /// no deeper than <see cref="CountermeasureLogic.Atr10SubMaxDepthM"/> (the nearest live hull part takes the blow).
        /// </summary>
        private void DamageShallowSubmarines(Vector3 globalAt)
        {
            try
            {
                Vector3 scene = Local(globalAt);
                var boats = new List<Platform.SubmarinePlatform>(Platform.SubmarineRegistry.All);
                for (int i = 0; i < boats.Count; i++)
                {
                    Platform.SubmarinePlatform boat = boats[i];
                    if (!boat || !boat.Ship || boat.Ship.disabled || boat.Spec == null || (Unit)boat.Ship == Launcher) continue;
                    if (!HostileShip(boat.Ship) || boat.Depth > CountermeasureLogic.Atr10SubMaxDepthM) continue;
                    Transform t = boat.Ship.transform;
                    if (!CountermeasureLogic.Atr10BlastReachesHull(scene, t.position, t.forward, boat.Spec.LengthM, boat.Spec.BeamM, Spec.KillRadiusM)) continue;
                    UnitPart struck = null;
                    float best = float.PositiveInfinity;
                    if (boat.Ship.parts != null)
                        foreach (UnitPart part in boat.Ship.parts)
                        {
                            if (!part || part.IsDetached() || part.hitPoints <= 0f) continue;
                            float d2 = (part.transform.position - scene).sqrMagnitude;
                            if (d2 < best) { best = d2; struck = part; }
                        }
                    if (!struck) continue;
                    Platform.DepthProtection.BeginUnderwaterWeapon();
                    try { struck.TakeDamage(0f, 0f, 1f, 0f, CountermeasureLogic.Atr10SubDamageHp, Launcher ? Launcher.persistentID : default(PersistentID)); }
                    finally { Platform.DepthProtection.EndUnderwaterWeapon(); }
                    SubmarinesHit++;
                }
            }
            catch (Exception ex)
            {
                if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow ATR-10 against a submarine: " + ex.Message);
            }
        }

        private bool HostileShip(Ship other)
        {
            if (!other) return false;
            if (Hq && other.NetworkHQ) return other.NetworkHQ != Hq;
            int side = SideOf(other);
            return Side >= 0 && side >= 0 && side != Side;
        }

        /// <summary>A weapon of another side (never a countermeasure).</summary>
        internal static bool Hostile(FactionHQ ownHq, int ownSide, OrdnanceEntry e)
        {
            if (e == null || e.IsCountermeasure) return false;
            if (ownHq && e.Hq) return e.Hq != ownHq;
            return ownSide >= 0 && e.Side >= 0 && e.Side != ownSide;
        }

        private void SelfDestruct()
        {
            if (retired) return;
            OrdnanceEffects.Bubbles(Local(Position), Vector3.up);
            Retire();
        }

        // ---------------------------------------------------------------- soft kill

        /// <summary>A seduced torpedo has gone off against this decoy: it is spent.</summary>
        internal void ConsumeByTorpedo()
        {
            if (retired) return;
            Consumed = true;
            Active = false;
            OrdnanceEffects.Bubbles(Local(Position), Vector3.up);
            Retire();
        }

        private void Expire()
        {
            if (IsHardKill) { SelfDestruct(); return; }
            if (Underwater) OrdnanceEffects.Bubbles(Local(Position), Vector3.up);
            Retire();
        }

        // ---------------------------------------------------------------- what others know of it

        /// <summary>A loud source in the acoustic world while it is in the water.</summary>
        private void Radiate()
        {
            var driver = AcousticDriver.Instance;
            var world = driver ? driver.World : null;
            if (world == null || !Underwater || !Active) { Hush(); return; }
            if (source == null || sourceWorld != world)
            {
                Hush();
                source = world.AddSource(Model, IsSoftDecoy ? SourceKind.Decoy : SourceKind.Torpedo, Side);
                source.Owner = this;
                source.TargetSize = IsSoftDecoy ? .6f : .1f;
                sourceWorld = world;
            }
            source.X = Position.x;
            source.Z = Position.z;
            source.Depth = Mathf.Max(0f, -Position.y);
            source.HeadingDeg = HeadingDeg;
            source.SpeedKnots = SpeedMps / AcousticModel.KnotsToMps;
            source.Level = source.LevelHf = Spec.SourceLevelDb;
            source.Alive = true;
        }

        private void Hush()
        {
            if (source == null) return;
            source.Alive = false;
            if (sourceWorld != null) sourceWorld.Remove(source);
            source = null;
            sourceWorld = null;
        }

        private void PresentEntry()
        {
            if (entry == null) return;
            entry.X = Position.x;
            entry.Y = Position.y;
            entry.Z = Position.z;
            entry.Velocity = Velocity;
            entry.SpeedMps = SpeedMps;
            entry.HeadingDeg = HeadingDeg;
            entry.IsTorpedo = true;
            entry.IsMissile = Spec.Motion == CountermeasureMotionKind.BallisticRocketBarrage && Position.y > OrdnanceTracker.AirborneAltitude;
            entry.Source = source;
        }

        private void LateUpdate()
        {
            if (retired) return;
            Present();
        }

        private void Present()
        {
            if (!Datum.origin) return;
            transform.position = Local(Position);
            Vector3 f = forward.sqrMagnitude > 1e-6f ? forward.normalized : Vector3.forward;
            transform.rotation = Quaternion.LookRotation(f, Mathf.Abs(f.y) > .995f ? Vector3.forward : Vector3.up);
        }

        // ---------------------------------------------------------------- the end

        private void Retire()
        {
            if (retired) return;
            retired = true;
            Active = false;
            Cleanup();
            Destroy(gameObject);
        }

        private void Cleanup()
        {
            Hush();
            OrdnanceTracker.Unregister(entry);
            entry = null;
            Live.Remove(this);
            if (trail) { trail.Detach(); trail = null; }
            if (cable) cable.enabled = false;
            if (cableMaterial) { Destroy(cableMaterial); cableMaterial = null; }
            // the native body goes with it (a harmless fizzle: CountermeasureEntity drew its own blast)
            TorpedoEntity spent = body;
            body = null;
            if (spent && !spent.Detonated)
            {
                try { spent.Fizzle(); }
                catch (Exception) { }
            }
        }

        private void OnDestroy()
        {
            retired = true;
            Active = false;
            Cleanup();
        }

        private static Vector3 Global(Vector3 local)
        {
            return GlobalPositionExtensions.ToGlobalPosition(local).AsVector3();
        }

        private static Vector3 Local(Vector3 global)
        {
            return GlobalPositionExtensions.ToLocalPosition(new GlobalPosition(global.x, global.y, global.z));
        }
    }
}
