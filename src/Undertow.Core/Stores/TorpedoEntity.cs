using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Undertow.Content;
using UnityEngine;

namespace Undertow.Stores
{
    /// <summary>What a torpedo's body has run into (docs/SPEC.md 8.4).</summary>
    internal enum ObstacleHit
    {
        /// <summary>Its own collider, its launcher inside the clearance time, a salvo sibling, or nothing solid.</summary>
        Ignore,
        /// <summary>Terrain, island, cliff, pier or seabed (the statics layers).</summary>
        Terrain,
        /// <summary>A ship or submarine hull, or another side's unit.</summary>
        Vessel,
        /// <summary>One's own side's building or vehicle: the warhead goes off, nothing is scored.</summary>
        Structure,
        /// <summary>Another live torpedo or missile: both go off where they meet.</summary>
        Ordnance
    }

    /// <summary>
    /// The physical body of an Undertow torpedo as a native Nuclear Option <see cref="Missile"/> (docs/SPEC.md 8.3, 8.4).
    /// On every peer it carries the torpedo's own model with its turning rotor, wake, running sound and breach and
    /// splash effects. On the server it is flown by its <see cref="TorpedoRun"/> (guidance, seeker, scoring and the
    /// status the helm shows) through the real rigidbody each physics step, collides with everything solid, and
    /// detonates through the stock Missile path so the map icon, follow camera and network all end with it.
    ///
    /// Flight and damage patches keep the stock missile code off it, and only it: LocalStart (no seeker to start),
    /// ServerFixedUpdate (water, not air) and Warhead.Detonate (an underwater blast, not the air warhead's).
    /// </summary>
    public sealed class TorpedoEntity : MonoBehaviour
    {
        /// <summary>The Undertow model this body carries ("HT-533"); set on the registered prefab.</summary>
        public string ModelKey;

        /// <summary>A conventional weapon keeps out of its launcher's collisions at least this long.</summary>
        internal const float LauncherClearSeconds = 4.0f;
        internal const float AirClearColliderSeconds = .75f;

        internal static bool ShouldEnableBodyCollider(bool launchedFromAircraft, float sinceLaunch, float distanceOutsideLauncher)
        {
            return !launchedFromAircraft || (sinceLaunch >= AirClearColliderSeconds && distanceOutsideLauncher >= 6f);
        }
        /// <summary>Poseidon is long and slow off the tube: it keeps out of its launcher's collisions longer.</summary>
        internal const float PoseidonClearSeconds = 6.5f;
        /// <summary>... and until it is this far outside the launcher's hull, m.</summary>
        internal const float LauncherHullMarginMetres = 12.0f;
        /// <summary>It can strike its own launcher only after this long ...</summary>
        internal const float LauncherSafeArmSeconds = 8.0f;
        /// <summary>... and once it has been this far outside the launcher's hull, m.</summary>
        internal const float LauncherSafeArmMetres = 50.0f;

        private static readonly Dictionary<Unit, TorpedoEntity> live = new Dictionary<Unit, TorpedoEntity>();
        private static FieldInfo warheadField, armedField;
        private static int sweepMask;
        private static bool sweepMaskSet;
        private static bool warned;

        internal static int Installed { get; private set; }

        internal static void Install(Harmony harmony)
        {
            warheadField = AccessTools.Field(typeof(Missile), "warhead");
            Type warhead = warheadField != null ? warheadField.FieldType : AccessTools.Inner(typeof(Missile), "Warhead");
            armedField = warhead != null ? AccessTools.Field(warhead, "Armed") : null;
            MethodInfo localStart = AccessTools.Method(typeof(Missile), "LocalStart");
            MethodInfo serverFixed = AccessTools.Method(typeof(Missile), "ServerFixedUpdate");
            MethodInfo detonate = warhead != null ? AccessTools.Method(warhead, "Detonate") : null;
            if (localStart == null || serverFixed == null || detonate == null)
                throw new MissingMethodException("Nuclear Option Missile contract has changed (LocalStart, ServerFixedUpdate, Warhead.Detonate)");
            var names = new List<string>();
            foreach (ParameterInfo p in detonate.GetParameters()) names.Add(p.Name);
            foreach (string want in new[] { "rb", "position", "normal", "armed", "hitArmor" })
                if (!names.Contains(want)) throw new MissingMethodException("Missile.Warhead.Detonate(" + string.Join(", ", names.ToArray()) + ")");
            harmony.Patch(localStart, new HarmonyMethod(typeof(TorpedoEntity), "PrefixLocalStart"));
            harmony.Patch(serverFixed, new HarmonyMethod(typeof(TorpedoEntity), "PrefixServerFixedUpdate"));
            harmony.Patch(detonate, new HarmonyMethod(typeof(TorpedoEntity), "PrefixWarheadDetonate"));
            harmony.Patch(AccessTools.Method(typeof(Missile), "Detonate"),
                new HarmonyMethod(typeof(TorpedoEntity), "BeforeNativeDetonation"),
                new HarmonyMethod(typeof(TorpedoEntity), "AfterNativeDetonation"));
            harmony.Patch(AccessTools.Method(typeof(Missile), "InterceptPriority"), null,
                new HarmonyMethod(typeof(TorpedoEntity), "AfterPriority"));
            harmony.Patch(AccessTools.Method(typeof(CombatAI), "AnalyzeTarget"),
                new HarmonyMethod(typeof(TorpedoEntity), "BeforeAssessment"));
            harmony.Patch(AccessTools.Method(typeof(Missile), "StartMissile"),
                transpiler: new HarmonyMethod(typeof(TorpedoEntity), "GuardOwnerOffset"));
            Installed = 7;
        }

        // Stock StartMissile yields once, then reads both transforms to snap the body
        // back to foundOwner. Our prefab already has TorpedoEntity before SpawnMissile
        // returns, and Launch owns its position even if the aircraft disappears.
        // Reuse the no-owner branch only around the local UniTask.Void scheduling.
        internal static IEnumerable<CodeInstruction> GuardOwnerOffset(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            int index = code.FindIndex(op => op.opcode == OpCodes.Ldftn &&
                ((MethodInfo)op.operand).Name == "<StartMissile>b__0");
            if (index < 2 || index + 2 >= code.Count ||
                (code[index - 2].opcode != OpCodes.Brfalse_S && code[index - 2].opcode != OpCodes.Brfalse) ||
                code[index + 1].opcode != OpCodes.Newobj || code[index + 2].opcode != OpCodes.Call ||
                ((MethodInfo)code[index + 2].operand).Name != "Void")
                throw new MissingMethodException("Missile.StartMissile owner offset callback changed");

            code.InsertRange(index - 1, new[] {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(TorpedoEntity), "Find")),
                new CodeInstruction(OpCodes.Brtrue, code[index - 2].operand)
            });
            return code;
        }

        /// <summary>The body of a unit, if it is one of ours.</summary>
        internal static TorpedoEntity Of(Unit unit)
        {
            if ((object)unit == null) return null;
            TorpedoEntity e;
            return live.TryGetValue(unit, out e) ? e : null;
        }

        internal static bool IsEntity(Unit unit)
        {
            return (object)unit != null && live.ContainsKey(unit);
        }

        private static TorpedoEntity Find(Missile missile)
        {
            TorpedoEntity e = Of(missile);
            if (e == null && missile) e = missile.GetComponent<TorpedoEntity>();
            return e;
        }

        // the stock seeker does not exist on this body
        private static bool PrefixLocalStart(Missile __instance)
        {
            return !__instance.GetComponent<Boss.K99BInterceptorDrone>() && !__instance.GetComponent<EncyclopediaShowcase>() && Find(__instance) == null;
        }

        // water, not air: no aerodynamics, motors or air collisions; Undertow flies it
        private static bool PrefixServerFixedUpdate(Missile __instance)
        {
            if(__instance.GetComponent<Boss.K99BInterceptorDrone>() || __instance.GetComponent<EncyclopediaShowcase>()) return false;
            TorpedoEntity e = Find(__instance);
            if (e == null) return true;
            try { e.ServerStep(Time.fixedDeltaTime); }
            catch (Exception ex)
            {
                if (!warned) { warned = true; UndertowPlugin.Log.LogWarning("Undertow torpedo body: " + ex); }
            }
            return false;
        }

        // an underwater blast where it ends; Disappear, the kinematic stop, onDisableUnit and the RPC stay stock
        private static bool PrefixWarheadDetonate(Rigidbody rb, Vector3 position, Vector3 normal, bool armed, bool hitArmor)
        {
            if (!rb) return true;
            TorpedoEntity e = rb.GetComponent<TorpedoEntity>();
            if (e == null) return true;
            try { e.OnWarhead(position, normal, armed, hitArmor); }
            catch (Exception) { }
            return false;
        }

        /// <summary>How long a weapon of <paramref name="model"/> stays out of its launcher's collisions at least.</summary>
        internal static float ClearSecondsFor(string model)
        {
            return model == "Poseidon" ? PoseidonClearSeconds : LauncherClearSeconds;
        }

        /// <summary>Its launcher's collisions come back only when it is both long enough out and far enough outside the hull.</summary>
        internal static bool HasClearedLauncher(float secondsSinceLaunch, string model, float distanceOutsideHull)
        {
            return secondsSinceLaunch >= ClearSecondsFor(model) && distanceOutsideHull >= LauncherHullMarginMetres;
        }

        /// <summary>It may go off against its own launcher only once it is safely armed: late enough and far enough out.</summary>
        internal static bool CanHitLauncher(float secondsSinceLaunch, float distanceOutsideHull)
        {
            return secondsSinceLaunch >= LauncherSafeArmSeconds && distanceOutsideHull >= LauncherSafeArmMetres;
        }

        /// <summary>
        /// What a contact means (pure, checked offline): the launcher is passed through for
        /// <see cref="LauncherSafeArmSeconds"/>, as are torpedoes of the same salvo while either is still clearing.
        /// </summary>
        internal static ObstacleHit ClassifyObstacleHit(bool hasUnit, bool isSelf, bool isLauncher, bool isShip, bool isOrdnance,
            bool hostile, bool staticLayer, float secondsSinceLaunch, bool salvoSiblingClearing)
        {
            if (isSelf) return ObstacleHit.Ignore;
            if (!hasUnit) return staticLayer ? ObstacleHit.Terrain : ObstacleHit.Ignore;
            if (isLauncher && secondsSinceLaunch < LauncherSafeArmSeconds) return ObstacleHit.Ignore;
            if (isOrdnance) return salvoSiblingClearing ? ObstacleHit.Ignore : ObstacleHit.Ordnance;
            if (isShip || hostile) return ObstacleHit.Vessel;
            return ObstacleHit.Structure;
        }

        /// <summary>
        /// The same with the launcher's distance: its launcher is passed through until <see cref="CanHitLauncher"/>, and
        /// terrain is passed through while a payload that has just entered the water pulls level
        /// (<paramref name="waterEntryPullout"/>), so a shallow entry does not set it off on the seabed.
        /// </summary>
        internal static ObstacleHit ClassifyObstacleHit(bool hasUnit, bool isSelf, bool isLauncher, bool isShip, bool isOrdnance,
            bool hostile, bool staticLayer, float secondsSinceLaunch, bool salvoSiblingClearing, float launcherClearanceMetres,
            bool waterEntryPullout)
        {
            if (isSelf) return ObstacleHit.Ignore;
            if (!hasUnit) return staticLayer && !waterEntryPullout ? ObstacleHit.Terrain : ObstacleHit.Ignore;
            if (isLauncher && !CanHitLauncher(secondsSinceLaunch, launcherClearanceMetres)) return ObstacleHit.Ignore;
            if (isOrdnance) return salvoSiblingClearing ? ObstacleHit.Ignore : ObstacleHit.Ordnance;
            if (isShip || hostile) return ObstacleHit.Vessel;
            return ObstacleHit.Structure;
        }

        // ---------------------------------------------------------------- every peer

        private Missile missile;
        private Rigidbody rb;
        private Collider body;
        private GameObject visual;
        private GameObject foldedStore;
        private Renderer[] deployedKit;
        private StoreWake wake;
        private OrdnanceSpinner spinner;
        private TorpedoAudio running;
        private MissileTrail trail;
        private TrackStoreCard card;
        private bool visualTried, quiet, detonated, hitPlayed, wasUnder, underKnown, hasFlown, terminal, lastKnown;
        private Vector3 lastPosition;
        private float measuredSpeed;
        private TorpedoParachute chute;
        private MirvReentryEntity reentry;
        private Slb36StageRig stageRig;
        private bool separated;
        private float nextPing = float.NegativeInfinity;
        private float firstSeenAt = float.NaN;

        // the server
        private TorpedoRun run;
        // 0.0.28: a countermeasure's body is flown by its CountermeasureEntity instead of a run
        private CountermeasureEntity countermeasure;
        private Vector3 remoteLast;
        private bool remoteKnown;
        private readonly List<Collider> ignored = new List<Collider>();
        private Unit launcherUnit;
        private PersistentID launchOwner;
        private FactionHQ launcherHq;
        private readonly HashSet<Collider> ignoredLauncherColliders = new HashSet<Collider>();
        private float nextLauncherRefresh;
        private readonly List<Collider> ignoredBuses = new List<Collider>();
        private float launchedAt;
        private bool launched, launchedFromAircraft, clearanceRestored, hasCommand;
        private Vector3 commanded;
        private Unit boundTarget;
        private GlobalPosition lastAim;
        private bool hasAim;
        private TorpedoUnitSpec signature;
        private IRSource heat;
        private bool airborne, signatureKnown, interceptPending, warheadPlayed, livePayload;
        private float nextDefenceLookup;

        // CombatAI skips InterceptPriority at <= 1 m and for self-defence. Reject a
        // remembered wet track even on those paths without deleting the HQ's track.
        private static bool BeforeAssessment(TrackingInfo trackingInfo, ref OpportunityThreat __result)
        {
            Unit target;
            if (live.Count == 0 || trackingInfo == null || !trackingInfo.TryGetUnit(out target)) return true;
            var entity = Of(target);
            if (entity == null || entity.airborne) return true;
            __result = default(OpportunityThreat);
            return false;
        }

        internal static float AirPriority(bool active, float stock)
        {
            // Low-value structures and zero-cost lasers can give zero or 0/0.
            return active ? (stock > 0f && !float.IsInfinity(stock) ? stock : .05f) : 0f;
        }

        private static void AfterPriority(Missile __instance, ref float __result)
        {
            var entity = Of(__instance);
            if (entity != null) __result = AirPriority(entity.airborne && !__instance.disabled, __result);
        }

        private static void BeforeNativeDetonation(Missile __instance)
        {
            var e = Of(__instance);
            if (e != null && !__instance.disabled && __instance.IsServer) e.Intercept();
        }

        private static void AfterNativeDetonation(Missile __instance)
        {
            var entity = Of(__instance);
            if (entity != null && entity.interceptPending) entity.DisabledBody();
        }

        // Mirage only delivers the local RPC on a host. A dedicated server must
        // still resolve damage even if there is no local client to play the hit.
        internal void DisabledBody()
        {
            if (!missile || !missile.disabled || !launched) return;
            Intercept();
            if (interceptPending && !warheadPlayed)
                OnWarhead(transform.position, Vector3.up, livePayload, false);
        }

        private void Intercept()
        {
            // Fire() latches detonated before entering the native method. Only
            // external damage (or a direct interceptor collision) gets here.
            if (!launched || !airborne || detonated) return;
            detonated = interceptPending = true;
            if (run && !run.Resolved)
            {
                livePayload = run.HasLivePayload;
                if (livePayload) ArmWarhead();
                run.AirIntercept(this);
            }
            if (countermeasure) countermeasure.BodyGone(this);
            Quiet();
        }

        private bool Hostile(Unit u)
        {
            return u && !u.disabled && !(u is Missile) && u != launcherUnit &&
                launcherUnit && launcherUnit.NetworkHQ && u.NetworkHQ && u.NetworkHQ != launcherUnit.NetworkHQ;
        }

        private Unit DefenceTarget(Unit locked, GlobalPosition aim)
        {
            if (Hostile(locked)) return locked;
            if (Time.time < nextDefenceLookup) return Hostile(boundTarget) ? boundTarget : null;
            nextDefenceLookup = Time.time + 1f;
            Unit pick = null;
            float best = 2500f * 2500f;
            if (UnitRegistry.allUnits != null)
                foreach (Unit candidate in UnitRegistry.allUnits)
                {
                    if (!Hostile(candidate)) continue;
                    Vector3 delta = candidate.GlobalPosition().AsVector3() - aim.AsVector3();
                    if (delta.sqrMagnitude >= best) continue;
                    best = delta.sqrMagnitude;
                    pick = candidate;
                }
            return pick;
        }

        internal static bool AirborneSignature(TorpedoUnitSpec spec, float height, bool dry)
        {
            return spec.RadarSize > 0f && dry && height > 0f;
        }

        internal void Signature(Vector3 local, float speed, bool dry)
        {
            if (!missile) return;
            if (signature == null) signature = TorpedoUnitFactory.SpecFor(ModelKey);
            if (signature == null) return;
            float height = local.y - (Datum.origin ? Datum.LocalSeaY : 0f);
            bool active = AirborneSignature(signature, height, dry);
            if (!signatureKnown || active != airborne)
            {
                signatureKnown = true;
                airborne = active;
                if (signature.RadarSize > 0f)
                {
                    TorpedoUnitFactory.BindInfo(missile, signature, active);
                    if (active)
                    {
                        heat = new IRSource(transform, .2f, false);
                        missile.AddIRSource(heat);
                    }
                    else
                    {
                        if (heat != null) missile.RemoveIRSource(heat);
                        heat = null;
                        if (launched) missile.SetTarget(null);
                        boundTarget = null;
                    }
                    if (ModelKey == "ATR-10" && launched && body)
                    {
                        body.isTrigger = !active;
                        body.enabled = active;
                        if (rb) rb.detectCollisions = active;
                        if (active) RefreshLauncherCollisionIgnores();
                    }
                }
            }
            missile.speed = speed;
            missile.RCS = active ? signature.RadarSize : 0f;
            RaycastHit ground;
            missile.radarAlt = !active ? 0f :
                Physics.Raycast(local, Vector3.down, out ground, height, PhysicsLayers.StaticsMask,
                    QueryTriggerInteraction.Ignore) ? ground.distance : height;
        }

        private void FixedUpdate()
        {
            if (!missile || detonated) return;
            if (missile.disabled) { DisabledBody(); return; }
            if (!launched && !missile.LocalSim)
                Signature(transform.position, missile.speed, true);
        }


        public Missile Missile { get { return missile; } }
        public TorpedoRun Run { get { return run; } }
        /// <summary>The countermeasure flying this body (server; Core 0.0.28), or null.</summary>
        internal CountermeasureEntity Countermeasure { get { return countermeasure; } }
        /// <summary>A body of one of the six countermeasure models (NM-2 .. ATR-10) on any peer.</summary>
        internal bool IsCountermeasureBody { get { return CountermeasureSpecs.IsCountermeasure(ModelKey); } }
        /// <summary>The body's store model, made now if it has not been yet: its countermeasure puts its effects on it.</summary>
        internal GameObject CountermeasureVisual { get { EnsureVisual(); return visual; } }
        public bool Detonated { get { return detonated; } }
        public Transform VisibleModel { get { return visual && visual.activeInHierarchy ? visual.transform : null; } }
        public bool HasRotor { get { return spinner; } }
        public bool HasRunningSound { get { return running; } }
        /// <summary>The SLB-36's stage rig on this body's visual (docs/SPEC.md 9.4); null for every other model.</summary>
        internal Slb36StageRig StageRig { get { EnsureVisual(); return stageRig; } }
        /// <summary>Seconds since the server launched it.</summary>
        internal float SinceLaunch { get { return launched ? Time.time - launchedAt : 0f; } }
        /// <summary>Its velocity as seen here: the rigidbody's on the server, measured from its motion elsewhere.</summary>
        internal Vector3 EstimatedVelocity
        {
            get
            {
                if (run && run.Motion != null) return run.Motion.Velocity;
                if (rb && !rb.isKinematic && rb.linearVelocity.sqrMagnitude > .01f) return rb.linearVelocity;
                return transform.forward * measuredSpeed;
            }
        }

        private void Awake()
        {
            missile = GetComponent<Missile>();
            rb = GetComponent<Rigidbody>();
            body = GetComponent<CapsuleCollider>();
            // detectCollisions is per instance. A clone starts inert even before Launch binds it.
            if (rb) rb.detectCollisions = false;
            if (missile) live[missile] = this;
        }

        private void Start()
        {
            if (GameManager.gameState == GameState.Encyclopedia)
            {
                EncyclopediaCatalog.Freeze(missile);
                enabled = false;
            }
            EnsureVisual();
        }

        private void EnsureVisual()
        {
            if (visualTried) return;
            visualTried = true;
            card = TrackStoreCard.For(ModelKey);
            try
            {
                GameObject prefab = StoreDrill.VisualPrefab(ModelKey);
                if (!prefab) return;
                visual = Instantiate(prefab, transform, false);
                visual.name = "UT_Body_" + ModelKey;
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.identity;
                visual.SetActive(true);
                foreach (var col in visual.GetComponentsInChildren<Collider>(true))
                {
                    col.enabled = false;
                    Destroy(col);
                }
                if (GameManager.gameState == GameState.Encyclopedia)
                {
                    // LOD0 already includes the intact rotor before extraction.
                    foreach (var group in visual.GetComponentsInChildren<LODGroup>(true)) group.ForceLOD(0);
                    return;
                }
                if (IsCountermeasureBody)
                {
                    // The server uses CountermeasureEntity. Peers drive the effects from measured motion.
                    if (countermeasure == null) RemoteCountermeasureEffects();
                    return;
                }
                OrdnanceKind kind = card != null ? card.Motion.Kind : OrdnanceKind.Torpedo;
                if (kind == OrdnanceKind.Ballistic)
                {
                    if (ModelKey == "SLB-36")
                    {
                        // the boost stage: a cold launch out of the water, then its own big booster
                        wake = StoreWake.Attach(visual, false);
                        trail = OrdnanceEffects.AttachTrail(visual, StockFxProfile.BallisticPiledriver);
                        // its stages, its fairing and the six bodies on the PBV, on every peer
                        stageRig = Slb36StageRig.Attach(visual, trail);
                    }
                    else
                    {
                        // a reentry body ("SLB-36/M", "SLB-36/E"): no wake, rotor or running sound
                        reentry = gameObject.AddComponent<MirvReentryEntity>();
                        reentry.Bind(ModelKey, visual);
                    }
                }
                else
                {
                    wake = StoreWake.Attach(visual, kind == OrdnanceKind.Supercavitating);
                    if (kind == OrdnanceKind.Torpedo) spinner = OrdnanceEffects.AttachPropeller(visual);
                    if (kind == OrdnanceKind.Torpedo || kind == OrdnanceKind.Supercavitating)
                        running = OrdnanceEffects.AttachTorpedoAudio(visual, kind == OrdnanceKind.Supercavitating);
                    if (running && ModelKey == "Poseidon")
                        running.BindLoop(RefitMedia.PoseidonDriveFile, RefitMedia.PoseidonDriveGain, 60f, 2600f);
                    if (kind == OrdnanceKind.RocketTorpedo) trail = OrdnanceEffects.AttachTrail(visual, OrdnanceEffects.PropulsionProfile(ModelKey));
                }
            }
            catch (Exception ex)
            {
                if (!warned) { warned = true; UndertowPlugin.Log.LogWarning("Undertow torpedo model " + ModelKey + ": " + ex.Message); }
            }
        }

        /// <summary>A countermeasure body seen on a peer that does not simulate it: its wake in the water, the ATR-10's trail.</summary>
        private void RemoteCountermeasureEffects()
        {
            if (!visual) return;
            if (ModelKey == "ATR-10")
            {
                trail = OrdnanceEffects.AttachTrail(visual, OrdnanceEffects.PropulsionProfile(ModelKey));
                return;
            }
            if (ModelKey == "ATT-16" || ModelKey == "MD-6" || ModelKey == "SD-5")
                spinner = OrdnanceEffects.AttachPropeller(visual);
            if (ModelKey != "NM-2") wake = StoreWake.Attach(visual, false);
        }

        /// <summary>The remote wake and trail follow the body's measured motion (the server's CountermeasureEntity drives its own).</summary>
        private void RemoteCountermeasureStep(float dt)
        {
            if (countermeasure != null || dt <= 0f) return;
            Vector3 p = transform.position;
            float speed = remoteKnown ? (p - remoteLast).magnitude / dt : 0f;
            remoteLast = p;
            remoteKnown = true;
            float sea = Datum.origin ? Datum.LocalSeaY : 0f;
            bool under = p.y < sea - .2f;
            if (spinner)
            {
                if (under) spinner.SetSpeed(speed, CountermeasureSpecs.For(ModelKey).CruiseSpeedMps);
                else spinner.Halt();
            }
            if (wake) wake.Drive(under ? Mathf.Min(speed, 60f) : 0f, 20f);
            if (trail) trail.Burn(!under && p.y > sea + 1f && speed > 35f);
        }

        private void Update()
        {
            if (!missile) return;
            if (missile.disabled) { Quiet(); return; }
            EnsureVisual();
            if(visual && ModelKey=="LT-324G" && launchedFromAircraft && launcherUnit && launcherUnit.definition &&
                HeavyTorpedoRack.Carrier(launcherUnit.definition.jsonKey) && !foldedStore && SinceLaunch<.68f){
                var prefab=StoreDrill.VisualPrefab("LT-324");
                if(prefab){
                    deployedKit=visual.GetComponentsInChildren<Renderer>(true);
                    foreach(var r in deployedKit)r.forceRenderingOff=true;
                    foldedStore=Instantiate(prefab,visual.transform,false);
                    foldedStore.transform.localPosition=Vector3.zero;
                    foldedStore.transform.localRotation=Quaternion.identity;
                    foldedStore.SetActive(true);
                    foreach(var c in foldedStore.GetComponentsInChildren<Collider>(true))c.enabled=false;
                    HeavyTorpedoRack.FoldedKit(foldedStore.transform);
                }
            }
            // At the top C-75 station the body can still be between the open doors at .68 s.
            if(foldedStore && SinceLaunch>=.68f && (!launcherUnit || !launcherUnit.definition ||
                launcherUnit.definition.jsonKey!="CargoJet1" ||
                launcherUnit.transform.InverseTransformPoint(transform.position).y < -4.7f || SinceLaunch>2f)){
                foreach(var r in deployedKit)if(r)r.forceRenderingOff=false;
                Destroy(foldedStore);foldedStore=null;deployedKit=null;
            }
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            if (IsCountermeasureBody) { RemoteCountermeasureStep(dt); return; }
            Vector3 p = transform.position;
            Vector3 previous=lastKnown ? lastPosition : p;
            if (lastKnown)
            {
                float measured = (p - lastPosition).magnitude / dt;
                if (measured < MaxMeasuredSpeedMps) measuredSpeed = Mathf.Lerp(measuredSpeed, measured, Mathf.Clamp01(dt * 6f));
            }
            lastPosition = p;
            lastKnown = true;
            float speed = run && run.Motion != null ? run.Motion.Speed : Mathf.Max(measuredSpeed, missile.speed);
            float sea = Datum.origin ? Datum.LocalSeaY : 0f;
            bool under = p.y < sea - .2f;
            OrdnanceProfile profile = card != null ? card.Motion : null;
            bool ballistic = profile != null && profile.Kind == OrdnanceKind.Ballistic;
            bool rocket = profile != null && profile.Kind == OrdnanceKind.RocketTorpedo;
            if (underKnown && wasUnder && !under && !hasFlown)
            {
                if (rocket) OrdnanceEffects.Breach(new Vector3(p.x, sea, p.z), 1f);
                else if (ModelKey == "SLB-36") OrdnanceEffects.Breach(new Vector3(p.x, sea, p.z), 1.6f);
            }
            if (p.y > sea + 2f) hasFlown = true;
            // the rocket torpedo's booster comes off in the air and the torpedo comes down under its parachute
            if (rocket && !separated && !terminal && hasFlown && !under)
            {
                bool due = run ? run.Motion != null && (run.Motion.Separated || run.Motion.Phase == OrdnanceMotion.Stage.Parachute)
                    : speed < 55f && transform.forward.y < -0.45f && p.y > sea + 5f;
                if (due) SeparateStage();
            }
            bool light=profile!=null && profile.Lightweight;
            if (light && hasFlown && !under && !chute && visual && !terminal)
            {
                // Remote missiles interpolate the replicated descent attitude and velocity.
                bool opening=run ? run.Motion!=null && run.Motion.Phase==OrdnanceMotion.Stage.Parachute :
                    transform.forward.y<-.55f && measuredSpeed<65f;
                if (opening)
                {
                    if (ModelKey=="LT-324G" && !separated) SwapToWingless();
                    float tail,radius;
                    OrdnanceEffects.Measure(visual,out tail,out radius);
                    chute=OrdnanceEffects.AttachParachute(visual.transform,tail);
                }
            }
            if (light && hasFlown)
                under=run && run.Motion!=null ? run.Motion.Phase==OrdnanceMotion.Stage.Terminal : p.y<=sea;
            if (underKnown && !wasUnder && under && hasFlown)
            {
                if (chute)
                {
                    var crossing=Vector3.Lerp(previous,p,Mathf.InverseLerp(previous.y,p.y,sea));
                    crossing.y=sea;
                    chute.CutAndDetach(run && run.Motion!=null ? TorpedoRun.Local(run.Motion.EntryPoint) : crossing);
                    chute = null;
                }
                OrdnanceEffects.Splash(new Vector3(p.x, sea, p.z), rocket ? .9f : .55f);
                if (light) terminal=true;
                if (rocket && !terminal)
                {
                    terminal = true;
                    if (!separated) SwapToPayload();
                    if (visual && !spinner) spinner = OrdnanceEffects.AttachPropeller(visual);
                    if (visual && !running) running = OrdnanceEffects.AttachTorpedoAudio(visual, false);
                    if (visual && !wake) wake = StoreWake.Attach(visual, false);
                }
                // an air-dropped LT-324G sheds its glider wing kit as it goes in
                if (ModelKey == "LT-324G" && !separated) SwapToWingless();
            }
            wasUnder = under;
            underKnown = true;
            // the seeker's own pings (Core 0.0.30): an active search, the active-homing lightweights and a heavyweight
            // that homes; a rocket torpedo's payload only once it is down in the water
            if (float.IsNaN(firstSeenAt)) firstSeenAt = Time.time;
            float sinceLaunch = launched ? SinceLaunch : Time.time - firstSeenAt;
            bool searching = run ? run.ActiveSearching : rocket && terminal;
            bool seekerWet = under && (!rocket || terminal);
            if ((!run || !run.SeekerBurned) && TorpedoRun.ShouldEmitSeekerPing(ModelKey, seekerWet, searching, (bool)boundTarget, sinceLaunch))
            {
                if (float.IsNegativeInfinity(nextPing)) nextPing = Time.time;
                if (Time.time >= nextPing)
                {
                    nextPing = Time.time + TorpedoRun.SeekerPingInterval;
                    RefitMedia.PlayTorpedoPing(p);
                }
            }
            float cruise = profile == null ? 20f : rocket && terminal ? profile.TerminalSpeed : Mathf.Max(1f, profile.CruiseSpeed);
            if (wake)
            {
                wake.Drive(under ? speed : 0f, cruise);
                if (profile != null && profile.Kind == OrdnanceKind.Supercavitating)
                    wake.SetAcceleration(run && run.Motion != null ? (run.Motion.Phase == OrdnanceMotion.Stage.Run ? run.Motion.AccelFraction : 0f) :
                        Mathf.Clamp01(speed / cruise));
            }
            if (spinner)
            {
                if (under) spinner.SetSpeed(speed, cruise);
                else spinner.Halt();
            }
            if (running) running.Drive(under, speed, cruise);
            if (trail)
            {
                // the SLB-36's booster is out once its second stage has gone (Slb36StageRig)
                if (ModelKey == "SLB-36") trail.Burn(!under && p.y > sea + 1f && speed > 15f && !(stageRig && stageRig.Stage2Separated));
                else trail.Burn(!under && !separated && !terminal && p.y > sea + 1f && speed > 35f);
            }
        }

        /// <summary>The spent booster tumbles away and the payload torpedo hangs under its parachute.</summary>
        private void SeparateStage()
        {
            separated = true;
            if (trail) { trail.Detach(); trail = null; }
            if (visual)
            {
                Vector3 velocity = EstimatedVelocity;
                OrdnanceEffects.SpawnSeparatedBooster(visual, visual.transform.position, visual.transform.rotation, velocity);
            }
            visual = null; wake = null; spinner = null; running = null;
            // the body is the LT-324 payload's own from here on, not the booster's
            var capsule = body as CapsuleCollider;
            if (capsule)
            {
                capsule.height = 2.80f;
                capsule.radius = 0.17f;
            }
            try
            {
                GameObject payload = InstantiatePayload();
                if (!payload) return;
                visual = payload;
                spinner = OrdnanceEffects.AttachPropeller(visual);
                if (spinner) spinner.Halt();
                float tail, radius;
                OrdnanceEffects.Measure(visual, out tail, out radius);
                chute = OrdnanceEffects.AttachParachute(visual.transform, tail);
            }
            catch (Exception ex)
            {
                if (!warned) { warned = true; UndertowPlugin.Log.LogWarning("Undertow stage separation " + ModelKey + ": " + ex.Message); }
            }
        }

        /// <summary>A shot too short to separate in the air: the carrier becomes its payload torpedo where it enters the water.</summary>
        private void SwapToPayload()
        {
            separated = true;
            if (trail) { trail.Detach(); trail = null; }
            try
            {
                GameObject payload = InstantiatePayload();
                if (!payload) return;
                if (visual) Destroy(visual);
                visual = payload;
                wake = null; spinner = null; running = null;
            }
            catch (Exception ex)
            {
                if (!warned) { warned = true; UndertowPlugin.Log.LogWarning("Undertow payload swap " + ModelKey + ": " + ex.Message); }
            }
        }

        /// <summary>The air-dropped LT-324G (st_lt324g) becomes the clean wingless LT-324 (st_lt324) in the water.</summary>
        private void SwapToWingless()
        {
            separated = true;
            try
            {
                GameObject model = InstantiateModel(TorpedoRun.UnderwaterVisualModel(ModelKey));
                if (!model) return;
                if (visual) Destroy(visual);
                visual = model;
                spinner = OrdnanceEffects.AttachPropeller(visual);
                running = OrdnanceEffects.AttachTorpedoAudio(visual, false);
                wake = StoreWake.Attach(visual, false);
            }
            catch (Exception ex)
            {
                if (!warned) { warned = true; UndertowPlugin.Log.LogWarning("Undertow wing kit swap " + ModelKey + ": " + ex.Message); }
            }
        }

        private GameObject InstantiatePayload()
        {
            return InstantiateModel(TorpedoRun.PayloadModel(ModelKey));
        }

        private GameObject InstantiateModel(string payload)
        {
            GameObject prefab = payload != null ? StoreDrill.VisualPrefab(payload) : null;
            if (!prefab) return null;
            GameObject model = Instantiate(prefab, transform, false);
            model.name = "UT_Body_" + payload;
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.SetActive(true);
            foreach (var col in model.GetComponentsInChildren<Collider>(true)) Destroy(col);
            return model;
        }

        /// <summary>It has gone off or is gone: the shafts stop, the running sound stops, the wake stops making bubbles.</summary>
        private void Quiet()
        {
            if (quiet) return;
            quiet = true;
            if (running) running.Silence();
            if (spinner) spinner.Halt();
            if (wake) wake.Drive(0f, 1f);
            if (trail) trail.Detach();
            if (chute) { chute.CutAndDetach(transform.position); chute = null; }
            if (reentry) reentry.End();
        }

        private PersistentID WarheadOwner()
        {
            if (missile && missile.ownerID.IsValid) return missile.ownerID;
            if (launchOwner.IsValid) return launchOwner;
            return launcherUnit ? launcherUnit.persistentID : default(PersistentID);
        }

        private void OnWarhead(Vector3 position, Vector3 normal, bool armed, bool hitArmor)
        {
            if (warheadPlayed) return;
            warheadPlayed = true;
            interceptPending = false;
            // a countermeasure's body ends quietly: its CountermeasureEntity has drawn its own blast or bubbles (0.0.28)
            if (IsCountermeasureBody)
            {
                if (ModelKey == "ATR-10" && position.y > (Datum.origin ? Datum.LocalSeaY : 0f)) OrdnanceEffects.Pop(position);
                detonated = true;
                Quiet();
                if (visual)
                    foreach (var r in visual.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                if (rb)
                {
                    if (!rb.isKinematic) rb.linearVelocity = Vector3.zero;
                    rb.isKinematic = true;
                }
                CountermeasureEntity owner = countermeasure;
                countermeasure = null;
                if (owner) owner.BodyGone(this);
                return;
            }
            // the empty PBV in its decoy re-entry (0.0.23): read before the rig is retired below
            bool pbvDecoy = ModelKey == "SLB-36" && stageRig && stageRig.DecoyReentry;
            // the spent first stage of an SLB-36 that let its buses go tumbles away on every peer
            if (!armed && !pbvDecoy && ModelKey == "SLB-36" && visual)
            {
                if (stageRig) stageRig.Retire(EstimatedVelocity);
                if (trail) { trail.Detach(); trail = null; }
                OrdnanceEffects.SpawnSeparatedBooster(visual, visual.transform.position, visual.transform.rotation, EstimatedVelocity);
                visual = null;
            }
            // the native damage path can call Missile.Detonate directly (not through Fire): mark the body spent so
            // TorpedoRun.BodyGone never detonates it a second time when the destroyed body is cleaned up
            detonated = true;
            Quiet();
            if (visual)
                foreach (var r in visual.GetComponentsInChildren<MeshRenderer>(true)) r.enabled = false;
            if (rb)
            {
                if (!rb.isKinematic) rb.linearVelocity = Vector3.zero;
                rb.isKinematic = true;
            }
            if (StrategicTrajectory.IsDecoy(ModelKey))
            {
                OrdnanceEffects.Pop(position);
                return;
            }
            // the empty PBV flying on as a fourth decoy breaks up in a small puff, never a yield (0.0.23)
            if (pbvDecoy)
            {
                stageRig.EndDecoyReentry();
                OrdnanceEffects.Pop(position);
                return;
            }
            if (ModelKey == "SLB-36" && armed)
            {
                NuclearEffects.DetonateNuclear(position, WarheadOwner(), StrategicTrajectory.Slb36RvYieldKt, false, NuclearEffects.ServerActive());
                return;
            }
            if ((ModelKey == "RDT-22" || ModelKey == "AShM-300T") && position.y > (Datum.origin ? Datum.LocalSeaY : 0f))
            {
                OrdnanceEffects.Pop(position);
                return;
            }
            if (!armed) return;
            if (DepthChargeShock.IsNuclearDepthBomb(ModelKey))
            {
                // Remote clients receive a reliable event even when no missile replica exists.
                if(GameManager.gameState==GameState.Multiplayer && !NuclearEffects.ServerActive()) return;
                PersistentID ownerId = WarheadOwner();
                // Server already applied the calibrated 1.1 km / 2.1 km hydrostatic shock wave in FinishDepthChargeWave;
                // every peer (host, requesting client, observers) renders the single authoritative 15 kt underwater nuclear FX.
                NuclearEffects.DetonateNuclear(position, ownerId, DepthChargeShock.NuclearYieldKt, false, false);
                return;
            }
            if (StrategicTrajectory.IsNuclear(ModelKey))
            {
                PersistentID ownerId = WarheadOwner();
                NuclearEffects.DetonateNuclear(position, ownerId, StrategicTrajectory.YieldKilotons(ModelKey), StrategicTrajectory.RaisesTsunami(ModelKey), NuclearEffects.ServerActive());
                return;
            }
            OrdnanceEffects.DetonateUnderwater(position, normal, hitArmor);
            if (!hitPlayed)
            {
                hitPlayed = true;
                RefitMedia.PlayHit(position);
            }
        }

        private void OnDisable()
        {
            Quiet();
        }

        private void OnDestroy()
        {
            Quiet();
            if ((object)missile != null) live.Remove(missile);
            if (!launchedFromAircraft) RestoreCollisions();
            if (run) run.BodyGone(this);
            CountermeasureEntity owner = countermeasure;
            countermeasure = null;
            if (owner) owner.BodyGone(this);
        }

        /// <summary>
        /// Taken over by a countermeasure (Core 0.0.28): the native body of a decoy, towed body or interceptor, flown every
        /// physics step by <see cref="CountermeasureEntity.BodyStep"/>. Its collider is off: a decoy or a towed body never
        /// sets off a stray PhysX contact on a hull or a wall, the countermeasure decides its proximity and its kills.
        /// </summary>
        internal void LaunchCountermeasure(CountermeasureEntity owner, Unit launcher, Vector3 initialVelocity)
        {
            countermeasure = owner;
            run = null;
            launcherUnit = launcher;
            launchOwner = launcher ? launcher.persistentID : default(PersistentID);
            launched = true;
            launchedAt = Time.time;
            clearanceRestored = true;
            card = null;
            ignored.Clear();
            ignoredLauncherColliders.Clear();
            if (missile) missile.SetTangible(true);
            if (body)
            {
                body.isTrigger = true;
                body.enabled = false;
            }
            if (rb && !rb.isKinematic)
            {
                rb.position = transform.position;
                rb.linearVelocity = initialVelocity;
                rb.angularVelocity = Vector3.zero;
            }
        }

        // ---------------------------------------------------------------- the server

        /// <summary>Only same-side aircraft releases share permanent collision exclusion.</summary>
        internal static bool AirSibling(string a,string b,bool bothAir,bool friendly)
        {
            return bothAir && friendly && (a=="LT-324" || a=="LT-324G") && (b=="LT-324" || b=="LT-324G");
        }

        internal void Launch(TorpedoRun owner, Unit launcher)
        {
            Launch(owner, launcher, Vector3.zero);
        }

        /// <summary>
        /// An SLB-36 re-entry body passes through its own side's SLB-36 bus (pure, 0.0.24): the PBV it was just pushed
        /// off is never something it collides with, however long the bus has flown.
        /// </summary>
        internal static bool IgnoresBusOnLaunch(string selfModel, string otherModel, bool sameSender)
        {
            return sameSender && otherModel == "SLB-36" && (selfModel == "SLB-36/M" || selfModel == "SLB-36/E");
        }

        /// <summary>A re-entry body passes through its bus for this long after its ejection at least, s (0.0.24).</summary>
        internal const float MirvBusGraceSeconds = 4f;

        /// <summary>
        /// A contact with its own bus in the first <see cref="MirvBusGraceSeconds"/> after the ejection is no contact
        /// (pure, 0.0.24): spawned on the PBV's deck, it can never be bumped by it or go off on it.
        /// </summary>
        internal static bool IsMirvBusSibling(string selfModel, string otherModel, bool sameSender, float secondsSinceLaunch)
        {
            return IgnoresBusOnLaunch(selfModel, otherModel, sameSender) && secondsSinceLaunch < MirvBusGraceSeconds;
        }

        /// <summary>
        /// The same, leaving at <paramref name="initialVelocity"/> (global = local velocity, m/s; zero = as spawned): the
        /// rigidbody is put exactly where the body was spawned and carried at that velocity from its very first physics
        /// step (0.0.24: an ejected re-entry body moves on with the PBV in the step it appears).
        /// </summary>
        internal void Launch(TorpedoRun owner, Unit launcher, Vector3 initialVelocity)
        {
            run = owner;
            launcherUnit = launcher;
            launchOwner = launcher ? launcher.persistentID : default(PersistentID);
            launcherHq = launcher ? launcher.NetworkHQ : null;
            launchedFromAircraft = launcherUnit is Aircraft;
            launched = true;
            launchedAt = Time.time;
            clearanceRestored = false;
            card = TrackStoreCard.For(ModelKey);
            ignored.Clear();
            ignoredBuses.Clear();
            nextLauncherRefresh = 0f;
            ignoredLauncherColliders.Clear();
            if (body)
            {
                body.enabled = false;
                if (rb) rb.detectCollisions = false;
                RefreshLauncherCollisionIgnores();
                bool selfDepth = AirStoreFittings.IsDepthCharge(ModelKey);
                foreach (var pair in live)
                {
                    TorpedoEntity other = pair.Value;
                    if (other == null || other == this || !other.body) continue;
                    bool sameFaction = (launcherUnit && other.launcherUnit == launcherUnit) ||
                        (launcherHq && (other.launcherHq == launcherHq || (other.missile && other.missile.NetworkHQ == launcherHq)));
                    if (AirSibling(ModelKey,other.ModelKey,launchedFromAircraft && other.launchedFromAircraft,sameFaction) ||
                        DepthChargeShock.ShouldIgnoreDepthChargeSiblingCollision(selfDepth, AirStoreFittings.IsDepthCharge(other.ModelKey), sameFaction))
                    {
                        ignoredBuses.Add(other.body);
                        other.ignoredBuses.Add(body);
                        Physics.IgnoreCollision(body, other.body, true);
                        continue;
                    }
                    if (other.launcherUnit != launcherUnit) continue;
                    if (IgnoresBusOnLaunch(ModelKey, other.ModelKey, true))
                    {
                        // its own PBV, however long it has flown: kept out for good (not restored with the launcher)
                        ignoredBuses.Add(other.body);
                        Physics.IgnoreCollision(body, other.body, true);
                        continue;
                    }
                    if (other.SinceLaunch >= ClearSecondsFor(other.ModelKey)) continue;
                    Physics.IgnoreCollision(body, other.body, true);
                    ignored.Add(other.body);
                    // The other capsule may become active last, e.g. two drops in the same frame.
                    if (launchedFromAircraft && !other.body.enabled) other.ignored.Add(body);
                }
            }
            if (initialVelocity.sqrMagnitude > 0f && rb && !rb.isKinematic)
            {
                rb.position = transform.position;
                rb.linearVelocity = initialVelocity;
                rb.angularVelocity = Vector3.zero;
            }
            if (missile) missile.SetTangible(true);
            if (body && !launchedFromAircraft) EnableBodyCollider();
        }

        private void RestoreCollisions()
        {
            if (!body) { ignored.Clear(); return; }
            foreach (Collider col in ignoredLauncherColliders)
                if (col && col != body) Physics.IgnoreCollision(body, col, false);
            for (int i = 0; i < ignored.Count; i++)
                if (ignored[i]) Physics.IgnoreCollision(body, ignored[i], false);
            ignored.Clear();
        }

        private void EnableBodyCollider()
        {
            body.enabled = true;
            if (rb) rb.detectCollisions = true;
            // Unity can discard a pair while either collider is disabled. Install the pairs again
            // with the shapes active, in this callback before the next physics simulation.
            RefreshLauncherCollisionIgnores();
            foreach (Collider col in ignored)
                if (col) Physics.IgnoreCollision(body, col, true);
            foreach (Collider col in ignoredBuses)
                if (col) Physics.IgnoreCollision(body, col, true);
        }

        internal static bool LauncherRefreshDue(float elapsed, float next)
        {
            return elapsed >= next && elapsed <= 3f;
        }

        private void RefreshLauncherCollisionIgnores()
        {
            ignoredLauncherColliders.UnionWith(LauncherHullColliders(launcherUnit));
            nextLauncherRefresh = SinceLaunch + .15f;
            if (!body || !body.enabled) return;
            foreach (var col in ignoredLauncherColliders)
                if (col && col != body && col.enabled && col.gameObject.activeInHierarchy)
                    Physics.IgnoreCollision(body, col, true);
        }

        private static HashSet<Collider> LauncherHullColliders(Unit launcher)
        {
            if (!launcher) return new HashSet<Collider>();
            var hull = new HashSet<Collider>(launcher.GetComponentsInChildren<Collider>(true));
            if (launcher.partLookup != null)
                foreach (UnitPart part in launcher.partLookup)
                    if (part) hull.UnionWith(part.GetComponentsInChildren<Collider>(true));
            Aircraft aircraft = launcher as Aircraft;
            if (aircraft && aircraft.weaponManager && aircraft.weaponManager.hardpointSets != null && AirStoreFittings.Spawned != null)
                foreach (HardpointSet set in aircraft.weaponManager.hardpointSets)
                {
                    if (set == null || set.hardpoints == null) continue;
                    foreach (Hardpoint point in set.hardpoints)
                    {
                        if (point == null) continue;
                        GameObject mount = AirStoreFittings.Spawned.GetValue(point) as GameObject;
                        if (mount) hull.UnionWith(mount.GetComponentsInChildren<Collider>(true));
                    }
                }
            return hull;
        }

        /// <summary>
        /// How far the nearest of its nose, centre and tail is outside its launcher's hull, m (0 inside it; very far
        /// when the launcher is gone). A non-convex mesh collider has no closest point: its bounds stand in for it.
        /// </summary>
        internal float DistanceOutsideLauncherHull()
        {
            if (!launcherUnit) return float.PositiveInfinity;
            Vector3 centre = rb ? rb.position : transform.position;
            Vector3 forward = transform.forward;
            float half = .5f * TorpedoUnitFactory.LengthFor(ModelKey), radius = TorpedoUnitFactory.RadiusFor(ModelKey);
            var capsule = body as CapsuleCollider;
            if (capsule)
            {
                half = Mathf.Max(half, .5f * capsule.height);
                radius = Mathf.Max(radius, capsule.radius);
            }
            Vector3 nose = centre + forward * half, tail = centre - forward * half;
            float best = float.PositiveInfinity;
            bool any = false;
            foreach (var col in ignoredLauncherColliders)
            {
                if (!col || col == body || col.isTrigger || !col.enabled || !col.gameObject.activeInHierarchy) continue;
                any = true;
                var mesh = col as MeshCollider;
                bool exact = !mesh || mesh.convex;
                best = Mathf.Min(best, Outside(col, exact, tail));
                best = Mathf.Min(best, Outside(col, exact, centre));
                best = Mathf.Min(best, Outside(col, exact, nose));
                if (best <= 0f) return 0f;
            }
            if (!any) return float.PositiveInfinity;
            return Mathf.Max(0f, best - Mathf.Max(0f, radius));
        }

        private static float Outside(Collider col, bool exact, Vector3 point)
        {
            Vector3 closest = exact ? col.ClosestPoint(point) : col.bounds.ClosestPoint(point);
            return (closest - point).magnitude;
        }

        internal void ServerStep(float dt)
        {
            if (detonated || !missile || missile.disabled || !launched) return;
            // a countermeasure's body: its CountermeasureEntity carries it and aims it (no sweep, no contacts)
            if (IsCountermeasureBody)
            {
                if (!countermeasure) { Fizzle(); return; }
                countermeasure.BodyStep(this, dt);
                return;
            }
            // its launcher's collisions come back once it is out long enough AND clear of the hull by a margin
            if (LauncherRefreshDue(SinceLaunch, nextLauncherRefresh)) RefreshLauncherCollisionIgnores();
            if (launchedFromAircraft && body && !body.enabled && SinceLaunch >= AirClearColliderSeconds &&
                ShouldEnableBodyCollider(launchedFromAircraft, SinceLaunch, DistanceOutsideLauncherHull()))
                EnableBodyCollider();
            if (!launchedFromAircraft && !clearanceRestored && SinceLaunch >= ClearSecondsFor(ModelKey) &&
                HasClearedLauncher(SinceLaunch, ModelKey, DistanceOutsideLauncherHull()))
            {
                clearanceRestored = true;
                RestoreCollisions();
            }
            if (launchedFromAircraft && ignored.Count != 0 && SinceLaunch >= ClearSecondsFor(ModelKey))
            {
                // Airframe pairs last for the whole run. Salvo siblings regain ordinary contact after clearance.
                for (int i = ignored.Count - 1; i >= 0; i--)
                {
                    Collider col = ignored[i];
                    TorpedoEntity sibling = col ? col.GetComponent<TorpedoEntity>() : null;
                    if (sibling && sibling.SinceLaunch < ClearSecondsFor(sibling.ModelKey)) continue;
                    if (col && body) Physics.IgnoreCollision(body, col, false);
                    ignored.RemoveAt(i);
                }
            }
            if (!run) { Fizzle(); return; }
            Vector3 from = rb ? rb.position : transform.position;
            hasCommand = false;
            run.BodyStep(this, dt);
            if (detonated || missile.disabled || !hasCommand) return;
            Sweep(from, commanded);
        }

        /// <summary>
        /// The fastest the rigidbody is carried by velocity, m/s (0.0.23: 10 km/s, was 2.2 km/s): a 6-7 km/s re-entry body
        /// moves smoothly under interpolation; only a jump beyond this (a floating-origin shift) is teleported.
        /// </summary>
        internal const float MaxDriveSpeedMps = 10000f;
        /// <summary>A peer's measured speed of a body is believed up to this, m/s (0.0.23: was 2 km/s).</summary>
        internal const float MaxMeasuredSpeedMps = 10000f;

        /// <summary>The rigidbody follows the run's integrator: the velocity that reaches its next point, and its attitude.</summary>
        internal void DriveBody(Vector3 target, Quaternion rotation, float dt)
        {
            commanded = target;
            hasCommand = true;
            if (!rb || rb.isKinematic)
            {
                transform.SetPositionAndRotation(target, rotation);
                return;
            }
            Vector3 velocity = (target - rb.position) / Mathf.Max(dt, 1e-3f);
            if (velocity.sqrMagnitude > MaxDriveSpeedMps * MaxDriveSpeedMps)
            {
                rb.position = target;
                velocity = Vector3.zero;
            }
            rb.linearVelocity = velocity;
            rb.angularVelocity = Vector3.zero;
            rb.MoveRotation(rotation);
        }

        /// <summary>Where it is going, for the stock tooltip and red line, and the unit its seeker holds.</summary>
        internal void Aim(GlobalPosition aim, Vector3 targetVelocity, Unit homing)
        {
            lastAim = aim;
            hasAim = true;
            if (!missile) return;
            missile.SetAimpoint(aim, targetVelocity);
            homing = airborne ? DefenceTarget(homing, aim) : null;
            if (!ReferenceEquals(homing, boundTarget))
            {
                boundTarget = homing;
                missile.SetTarget(homing && !homing.disabled ? homing : null);
            }
        }

        /// <summary>Where it is steering now (docs/SPEC.md 8.3): its seeker's target, or the point it was sent to.</summary>
        public GlobalPosition CurrentAimpoint
        {
            get
            {
                GlobalPosition aim;
                return TryGetAimpoint(out aim) ? aim : transform.position.ToGlobalPosition();
            }
        }

        internal bool TryGetAimpoint(out GlobalPosition aim)
        {
            if (run && run.Motion != null && !run.Resolved)
            {
                aim = run.CurrentAimpoint;
                return true;
            }
            aim = lastAim;
            return hasAim;
        }

        private static int SweepMask()
        {
            if (!sweepMaskSet)
            {
                sweepMask = ~(PhysicsLayers.ExclusionZonesMask.value | PhysicsLayers.WaterMask.value |
                    PhysicsLayers.IgnoreCollisionsMask.value | PhysicsLayers.EffectsMask.value);
                sweepMaskSet = true;
            }
            return sweepMask;
        }

        /// <summary>What the body will cross this step, before the physics step: so even a fast one does not pass through.</summary>
        private RaycastHit[] sweepBuffer;
        private void Sweep(Vector3 from, Vector3 to)
        {
            Vector3 delta = to - from;
            float distance = delta.magnitude;
            if (distance < 1e-3f) return;
            float radius = TorpedoUnitFactory.RadiusFor(ModelKey);
            if (radius <= 0f) radius = .25f;
            if (sweepBuffer==null) sweepBuffer=new RaycastHit[16];
            RaycastHit[] hits=sweepBuffer;
            int count=Physics.SphereCastNonAlloc(from,radius,delta/distance,hits,distance,SweepMask(),QueryTriggerInteraction.Ignore);
            // Never truncate a dense contact set: an interceptor could be hidden behind siblings.
            if (count==hits.Length)
            {
                hits=Physics.SphereCastAll(from,radius,delta/distance,distance,SweepMask(),QueryTriggerInteraction.Ignore);
                count=hits.Length;
                sweepBuffer=new RaycastHit[count*2];
            }
            float best = float.PositiveInfinity;
            Collider pick = null;
            Vector3 point = to, normal = -delta / distance;
            for (int i = 0; i < count; i++)
            {
                Collider col = hits[i].collider;
                if (!col || hits[i].distance >= best || Classify(col) == ObstacleHit.Ignore) continue;
                best = hits[i].distance;
                pick = col;
                bool overlapping = hits[i].distance <= 0f && hits[i].point == Vector3.zero;
                point = overlapping ? from : hits[i].point;
                normal = hits[i].normal.sqrMagnitude > 1e-4f ? hits[i].normal : -delta / distance;
            }
            if (pick) Act(pick, point, normal);
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (!launched || detonated || !missile || missile.disabled || !missile.IsServer || collision == null) return;
            Vector3 point = transform.position, normal = -transform.forward;
            if (collision.contactCount > 0)
            {
                ContactPoint contact = collision.GetContact(0);
                point = contact.point;
                normal = contact.normal;
            }
            Act(collision.collider, point, normal);
        }

        private ObstacleHit Classify(Collider col)
        {
            if (!col || col == body || (rb && col.attachedRigidbody == rb)) return ObstacleHit.Ignore;
            Unit unit = col.GetComponentInParent<Unit>();
            // Detached pylons and wing colliders may have no Unit ancestor. Sphere casts bypass pair ignores.
            if (launcherUnit && unit==launcherUnit && launcherUnit is Ship &&
                launcherUnit.GetComponent<Boss.K99BBossController>() && TorpedoRun.Conventional(ModelKey)) return ObstacleHit.Ignore;
            if (launchedFromAircraft && ((launcherUnit && unit == launcherUnit) || ignoredLauncherColliders.Contains(col))) return ObstacleHit.Ignore;
            bool hasUnit = unit;
            bool staticLayer = ((1 << col.gameObject.layer) & PhysicsLayers.StaticsMask.value) != 0;
            TorpedoEntity other = hasUnit ? Of(unit) : null;
            bool sibling = other != null && other.launcherUnit == launcherUnit &&
                (SinceLaunch < ClearSecondsFor(ModelKey) || other.SinceLaunch < ClearSecondsFor(other.ModelKey));
            // a re-entry body just pushed off its own PBV: never a contact with it in the first 4 s
            bool isBusSibling = other != null && IsMirvBusSibling(ModelKey, other.ModelKey, other.launcherUnit == launcherUnit, SinceLaunch);
            if (isBusSibling) return ObstacleHit.Ignore;
            FactionHQ myHq = launcherUnit && launcherUnit.NetworkHQ ? launcherUnit.NetworkHQ : launcherHq;
            bool sameFaction = hasUnit && myHq && unit.NetworkHQ == myHq;
            if (other != null && AirSibling(ModelKey,other.ModelKey,launchedFromAircraft && other.launchedFromAircraft,
                sameFaction || (myHq && myHq==other.launcherHq) || (launcherUnit && other.launcherUnit==launcherUnit)))
                return ObstacleHit.Ignore;
            if (other != null && DepthChargeShock.ShouldIgnoreDepthChargeSiblingCollision(
                AirStoreFittings.IsDepthCharge(ModelKey), AirStoreFittings.IsDepthCharge(other.ModelKey),
                sameFaction || (launcherUnit && other.launcherUnit == launcherUnit)))
                return ObstacleHit.Ignore;
            bool hostile = hasUnit && myHq && unit.NetworkHQ && unit.NetworkHQ != myHq;
            // two friendly weapons, either still under its parachute or just into the water: they pass through each other
            if (other != null && !sibling && sameFaction &&
                ((run && run.InFriendlyEntryGrace) || (other.run && other.run.InFriendlyEntryGrace)))
                sibling = true;
            bool isLauncher = hasUnit && launcherUnit && unit == launcherUnit;
            float clearance = isLauncher ? DistanceOutsideLauncherHull() : float.PositiveInfinity;
            bool pullout = run && run.InWaterEntryPullout;
            return ClassifyObstacleHit(hasUnit, hasUnit && unit == missile, isLauncher, unit is Ship,
                unit is Missile, hostile, staticLayer, SinceLaunch, sibling, clearance, pullout);
        }

        private void Act(Collider col, Vector3 point, Vector3 normal)
        {
            ObstacleHit kind = Classify(col);
            if (kind == ObstacleHit.Ignore) return;
            Unit unit = col ? col.GetComponentInParent<Unit>() : null;
            switch (kind)
            {
                case ObstacleHit.Terrain:
                    DetonatePhysical(point, normal, null, null, false, true);
                    break;
                case ObstacleHit.Vessel:
                    DetonatePhysical(point, normal, unit, col.GetComponentInParent<UnitPart>(), true, false);
                    break;
                case ObstacleHit.Structure:
                    DetonatePhysical(point, normal, null, null, true, false);
                    break;
                case ObstacleHit.Ordnance:
                    TorpedoEntity other = Of(unit);
                    Missile stock = unit as Missile;
                    if (airborne && stock && !other && stock.NetworkHQ != missile.NetworkHQ)
                    {
                        missile.Detonate(normal, false, false);
                        if (stock && !stock.disabled) stock.Detonate(-normal, false, false);
                        return;
                    }
                    if (other != null) other.DetonatePhysical(point, -normal, null, null, false, false);
                    else if (stock && !stock.disabled) stock.Detonate(-normal, false, false);
                    DetonatePhysical(point, normal, null, null, false, false);
                    break;
            }
        }

        /// <summary>
        /// Pure contact-callback guard (R2-02 / B07): only fall back to generic detonation when the contact
        /// neither already detonated nor intentionally held the body alive (e.g., DCB-N15 safe-escape window).
        /// </summary>
        public static bool ShouldFallbackExplodeAfterContact(bool alreadyDetonated, bool contactHeld)
        {
            return !alreadyDetonated && !contactHeld;
        }

        /// <summary>
        /// A physical contact where <paramref name="hitPoint"/> is: the run scores it (a struck unit takes the warhead
        /// unless a countermeasure stops it) and the body goes off there unless the run explicitly holds it alive.
        /// </summary>
        internal void DetonatePhysical(Vector3 hitPoint, Vector3 hitNormal, Unit struck, UnitPart part, bool hitArmor, bool hitTerrain)
        {
            if (detonated) return;
            bool held = run && !run.Resolved && run.BodyContact(this, struck, part, hitPoint, hitNormal, hitArmor, hitTerrain);
            if (ShouldFallbackExplodeAfterContact(detonated, held)) Explode(hitPoint, hitNormal, hitArmor, hitTerrain);
        }

        /// <summary>The warhead goes off at a point (armed: the underwater blast on every peer).</summary>
        internal void Explode(Vector3 at, Vector3 normal, bool hitArmor, bool hitTerrain)
        {
            Fire(at, normal, hitArmor, hitTerrain, true);
        }

        /// <summary>
        /// The native warhead is armed from launch, so a strategic warhead the stock interception path destroys still
        /// reaches <see cref="PrefixWarheadDetonate"/> with armed = true (salvage fuze, docs/SPEC.md 9.4).
        /// </summary>
        internal void ArmWarhead()
        {
            if (!missile) return;
            missile.Arm();
            if (warheadField != null && armedField != null)
            {
                object warhead = warheadField.GetValue(missile);
                if (warhead != null) armedField.SetValue(warhead, true);
            }
        }

        /// <summary>The run is over without a blast (out of fuel, stopped by a countermeasure, its launcher gone).</summary>
        internal void Fizzle()
        {
            Fire(transform.position, -transform.forward, false, false, false);
        }

        private void Fire(Vector3 at, Vector3 normal, bool hitArmor, bool hitTerrain, bool armed)
        {
            if (detonated) return;
            detonated = true;
            if (!missile || missile.disabled) return;
            transform.position = at;
            if (rb)
            {
                rb.position = at;
                if (!rb.isKinematic) rb.linearVelocity = Vector3.zero;
            }
            if (warheadField != null && armedField != null)
            {
                object warhead = warheadField.GetValue(missile);
                if (warhead != null) armedField.SetValue(warhead, armed);
            }
            missile.Detonate(normal.sqrMagnitude > 1e-4f ? normal.normalized : Vector3.up, hitArmor, hitTerrain);
            // A dedicated server sends RpcDetonate without running its client-side
            // warhead callback. Hosts already latched warheadPlayed inside the RPC.
            if (NeedsServerWarhead(armed, warheadPlayed, ModelKey) && NuclearEffects.ServerActive())
                OnWarhead(at, normal, true, hitArmor);
        }

        internal static bool NeedsServerWarhead(bool armed, bool played, string model)
        {
            return armed && !played && StrategicTrajectory.IsNuclear(model);
        }
    }
}
