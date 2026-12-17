using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Undertow.Content;
using UnityEngine;

namespace Undertow.Stores
{
    internal enum ColdLaunchPhase
    {
        /// <summary>Pushed up out of the cell by gas, motor cold, nose straight up.</summary>
        UnderwaterAscent,
        /// <summary>Out of the water on what the ejection gave it: gravity slows it, the nose stays vertical.</summary>
        PostBreachCoast,
        /// <summary>Lit in mid-air: the nose comes over on a C1 smoothstep onto the climb, the speed builds along it.</summary>
        IgnitionPitchOver,
        /// <summary>The stock missile flies itself from here.</summary>
        HandedOver
    }

    /// <summary>Where a cold-launched missile is and how it moves (global or local metres alike; y up).</summary>
    internal struct ColdLaunchState
    {
        internal ColdLaunchPhase Phase;
        internal Vector3 Position, Velocity;
        internal float PitchDeg, YawDeg, PhaseTime, Elapsed;
        internal bool BreachedNow, IgnitedNow, HandedOverNow;
        internal Vector3 BreachPoint;
        /// <summary>
        /// What is left of the carrier's way once lit (horizontal, damped): kept apart from the speed along the nose so
        /// the pitch-over never mistakes the missile's own horizontal motion for drift.
        /// </summary>
        internal Vector3 Drift;
        /// <summary>The pitch rate of the last step, degrees per second.</summary>
        internal float PitchRate;

        internal bool ControlsBody { get { return Phase != ColdLaunchPhase.HandedOver; } }
        internal bool HoldingIgnition { get { return Phase == ColdLaunchPhase.UnderwaterAscent || Phase == ColdLaunchPhase.PostBreachCoast; } }

        internal Vector3 Forward
        {
            get
            {
                float yaw = YawDeg * Mathf.Deg2Rad, pitch = PitchDeg * Mathf.Deg2Rad, c = Mathf.Cos(pitch);
                return new Vector3(Mathf.Sin(yaw) * c, Mathf.Sin(pitch), Mathf.Cos(yaw) * c);
            }
        }
    }

    /// <summary>
    /// The physics of a submarine VLS cold launch for a stock missile (docs/SPEC.md 9.3), pure arithmetic for the
    /// offline checks: a smooth gas-ejection rise to 20 m/s, the breach, a 0.38 s coast under gravity with the nose
    /// held vertical, ignition in mid-air and a C1 smoothstep pitch-over strictly inside the target's vertical plane.
    /// </summary>
    internal static class ColdLaunchProfile
    {
        internal const float VlsRecessMetres = 1.8f;
        internal const float AscentSpeedMps = 20f;
        internal const float AscentAccelMps2 = 16f;
        internal const float PostBreachCoastSeconds = .38f;
        internal const float PitchOverSeconds = 1.85f;
        internal const float CruiseClimbPitchDeg = 22f;
        internal const float LauncherClearSeconds = 3.0f;
        /// <summary>Acceleration along the nose once lit, m/s² (the stock booster's own thrust may give more).</summary>
        internal const float IgnitionAccelMps2 = 58f;
        internal const float MinAirPitchDeg = 20f, MaxAirPitchDeg = 75f;

        internal static ColdLaunchState Begin(Vector3 position, Vector3 carrierVelocity, float bearingDeg)
        {
            var s = new ColdLaunchState();
            s.Phase = ColdLaunchPhase.UnderwaterAscent;
            s.Position = position;
            s.Velocity = new Vector3(carrierVelocity.x, Mathf.Max(0f, carrierVelocity.y), carrierVelocity.z);
            s.PitchDeg = 90f;
            s.YawDeg = Mathf.Repeat(bearingDeg, 360f);
            return s;
        }

        /// <summary>The climb pitch a stock missile is handed over at: 22° for an anti-ship missile, aimed at an aircraft (20°-75°) for the SAM.</summary>
        internal static float TargetPitch(bool airTarget, float horizontalDistance, float heightAbove)
        {
            if (!airTarget || horizontalDistance <= 1f) return CruiseClimbPitchDeg;
            float direct = Mathf.Atan2(Mathf.Max(0f, heightAbove), horizontalDistance) * Mathf.Rad2Deg;
            return Mathf.Clamp(Mathf.Max(direct, 25f), MinAirPitchDeg, MaxAirPitchDeg);
        }

        internal static float Smoothstep(float u)
        {
            u = Mathf.Clamp01(u);
            return u * u * (3f - 2f * u);
        }

        internal static void Step(ref ColdLaunchState state, float dt, float seaY, float targetBearingDeg, float targetPitchDeg, bool hasVlsBooster)
        {
            Step(ref state, dt, seaY, targetBearingDeg, targetPitchDeg, hasVlsBooster, IgnitionAccelMps2);
        }

        internal static void Step(ref ColdLaunchState state, float dt, float seaY, float targetBearingDeg, float targetPitchDeg,
            bool hasVlsBooster, float thrustAccel)
        {
            state.BreachedNow = state.IgnitedNow = state.HandedOverNow = false;
            if (dt <= 0f || float.IsNaN(dt) || state.Phase == ColdLaunchPhase.HandedOver) return;
            state.Elapsed += dt;
            state.PhaseTime += dt;
            float bearing = Mathf.Repeat(targetBearingDeg, 360f);
            float previousPitch = state.PitchDeg;
            Vector3 before = state.Position;
            switch (state.Phase)
            {
                case ColdLaunchPhase.UnderwaterAscent:
                {
                    float keep = Mathf.Exp(-1.2f * dt);
                    Vector3 v = state.Velocity;
                    v.x *= keep;
                    v.z *= keep;
                    // a smooth push: the rate of climb eases up to the ejection speed
                    float want = AscentSpeedMps;
                    float rise = Mathf.Max(0f, want - v.y);
                    v.y += Mathf.Min(rise, AscentAccelMps2 * dt * Mathf.Lerp(.35f, 1f, Mathf.Clamp01(rise / want)));
                    state.Velocity = v;
                    state.PitchDeg = 90f;
                    state.YawDeg = bearing;
                    state.Position += v * dt;
                    if (state.Position.y >= seaY)
                    {
                        float u = before.y < seaY ? Mathf.Clamp01((seaY - before.y) / Mathf.Max(1e-5f, state.Position.y - before.y)) : 0f;
                        Vector3 p = before + (state.Position - before) * u;
                        state.BreachPoint = new Vector3(p.x, seaY, p.z);
                        state.BreachedNow = true;
                        state.Phase = ColdLaunchPhase.PostBreachCoast;
                        state.PhaseTime = 0f;
                    }
                    break;
                }
                case ColdLaunchPhase.PostBreachCoast:
                {
                    Vector3 v = state.Velocity;
                    float keep = Mathf.Exp(-1.2f * dt);
                    v.x *= keep;
                    v.z *= keep;
                    v.y -= OrdnanceMotion.Gravity * dt;
                    state.Velocity = v;
                    state.PitchDeg = 90f;
                    state.YawDeg = bearing;
                    state.Position += v * dt;
                    if (state.PhaseTime >= PostBreachCoastSeconds)
                    {
                        state.IgnitedNow = true;
                        state.Phase = ColdLaunchPhase.IgnitionPitchOver;
                        state.PhaseTime = 0f;
                        // lit with the nose straight up: the speed is along it from here, the boat's drift goes with the water
                        state.Drift = new Vector3(v.x, 0f, v.z);
                        state.Velocity = new Vector3(0f, Mathf.Max(2f, v.y), 0f) + state.Drift;
                    }
                    break;
                }
                case ColdLaunchPhase.IgnitionPitchOver:
                {
                    float u = state.PhaseTime / PitchOverSeconds;
                    float s = Smoothstep(u);
                    float pitch = Mathf.Lerp(90f, Mathf.Clamp(targetPitchDeg, 0f, 90f), s);
                    state.PitchDeg = pitch;
                    state.YawDeg = bearing;
                    Vector3 nose = state.Forward;
                    // the speed through the air is along the last step's nose; only the carrier's way is drift
                    Vector3 drift = state.Drift;
                    float along = (state.Velocity - drift).magnitude;
                    along += (Mathf.Max(IgnitionAccelMps2, thrustAccel) - OrdnanceMotion.Gravity * Mathf.Sin(pitch * Mathf.Deg2Rad)) * dt;
                    drift *= Mathf.Exp(-2f * dt);
                    state.Drift = drift;
                    state.Velocity = nose * Mathf.Max(2f, along) + drift;
                    state.Position += state.Velocity * dt;
                    if (u >= 1f)
                    {
                        state.Phase = ColdLaunchPhase.HandedOver;
                        state.HandedOverNow = true;
                        state.PhaseTime = 0f;
                        state.Velocity = nose * Mathf.Max(2f, along);
                    }
                    break;
                }
            }
            state.PitchRate = (state.PitchDeg - previousPitch) / dt;
        }
    }

    /// <summary>
    /// A real stock missile leaving a submarine's vertical cell (docs/SPEC.md 9.3). While it controls the body its
    /// booster and motor are held cold, Missile.ServerFixedUpdate (aerodynamics, the water-impact check, the PID) is
    /// replaced by <see cref="ColdLaunchProfile"/>, and the launching boat's colliders are ignored; once lit and
    /// pitched over, the stock missile flies on by itself. Three prefixes do this, and only for a missile that carries
    /// this component: every other missile is untouched.
    /// </summary>
    public sealed class SubLaunchColdLaunch : MonoBehaviour
    {
        private static readonly Dictionary<Missile, SubLaunchColdLaunch> live = new Dictionary<Missile, SubLaunchColdLaunch>();
        private static FieldInfo boosterMissile, boosterDelay, boosterActivated;
        private static bool warned;
        internal static int Installed { get; private set; }
        internal static int Launches { get; private set; }

        private Missile missile;
        private Rigidbody rb;
        private VLSBooster booster;
        private Unit launcher;
        private readonly List<KeyValuePair<Collider, Collider>> ignored = new List<KeyValuePair<Collider, Collider>>();
        private ColdLaunchState state;
        private float bearing, targetPitch, startedAt;
        private bool mirror, restored, ownBoat;
        private StoreWake wake;
        private float mirrorBreachAt = -1f;

        public bool HoldingIgnition { get; private set; }
        public bool ControlsBody { get; private set; }
        internal ColdLaunchPhase Phase { get { return state.Phase; } }

        internal static void Install(Harmony harmony)
        {
            if (harmony == null || Installed > 0) return;
            boosterMissile = AccessTools.Field(typeof(VLSBooster), "missile");
            boosterDelay = AccessTools.Field(typeof(VLSBooster), "delayTimer");
            boosterActivated = AccessTools.Field(typeof(VLSBooster), "activated");
            MethodInfo boosterFixed = AccessTools.Method(typeof(VLSBooster), "FixedUpdate");
            MethodInfo motorThrust = AccessTools.Method(typeof(Missile), "MotorThrust");
            MethodInfo serverFixed = AccessTools.Method(typeof(Missile), "ServerFixedUpdate");
            if (boosterFixed == null || motorThrust == null || serverFixed == null || boosterMissile == null || boosterDelay == null)
                throw new MissingMethodException("Nuclear Option VLSBooster / Missile contract has changed (FixedUpdate, MotorThrust, ServerFixedUpdate, delayTimer)");
            harmony.Patch(boosterFixed, new HarmonyMethod(typeof(SubLaunchColdLaunch), "PrefixBoosterFixedUpdate"));
            harmony.Patch(motorThrust, new HarmonyMethod(typeof(SubLaunchColdLaunch), "PrefixMotorThrust"));
            harmony.Patch(serverFixed, new HarmonyMethod(typeof(SubLaunchColdLaunch), "PrefixServerFixedUpdate"));
            Installed = 3;
        }

        internal static SubLaunchColdLaunch Of(Missile missile)
        {
            if ((object)missile == null || live.Count == 0) return null;
            SubLaunchColdLaunch c;
            return live.TryGetValue(missile, out c) ? c : null;
        }

        // ---------------------------------------------------------------- the three prefixes

        private static bool PrefixBoosterFixedUpdate(VLSBooster __instance)
        {
            try
            {
                Missile m = __instance && boosterMissile != null ? boosterMissile.GetValue(__instance) as Missile : null;
                if ((object)m == null) return true;
                SubLaunchColdLaunch c = Of(m);
                if (c == null) c = MirrorFor(m, __instance);
                return c == null || !c.HoldingIgnition;
            }
            catch (Exception ex) { Warn(ex); return true; }
        }

        private static bool PrefixMotorThrust(Missile __instance)
        {
            try
            {
                SubLaunchColdLaunch c = Of(__instance);
                if (c == null) c = MirrorFor(__instance, null);
                return c == null || !c.HoldingIgnition;
            }
            catch (Exception ex) { Warn(ex); return true; }
        }

        private static bool PrefixServerFixedUpdate(Missile __instance)
        {
            if (live.Count == 0) return true;
            SubLaunchColdLaunch c = Of(__instance);
            if (c == null || !c.ControlsBody || c.mirror) return true;
            try { c.ServerStep(Time.fixedDeltaTime); }
            catch (Exception ex) { Warn(ex); c.Release(); }
            return false;
        }

        /// <summary>
        /// A client sees the host's cold-launched missile without this component: a missile whose motor is still cold
        /// under the sea can only be one of ours (no stock missile starts there), so it is held the same way until it
        /// has breached and coasted. Kept apart and never inlined.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static SubLaunchColdLaunch MirrorFor(Missile m, VLSBooster booster)
        {
            if (!m || m.IsServer || !Datum.origin || m.disabled) return null;
            if (m.transform.position.y >= Datum.LocalSeaY - .5f) return null;
            if (booster && boosterActivated != null && (bool)boosterActivated.GetValue(booster)) return null;
            if (!booster && m.timeSinceSpawn > 3f) return null;
            var c = m.gameObject.AddComponent<SubLaunchColdLaunch>();
            c.missile = m;
            c.rb = m.rb;
            c.booster = booster ?? m.GetComponentInChildren<VLSBooster>(true);
            c.mirror = true;
            c.HoldingIgnition = true;
            c.ControlsBody = false;
            c.startedAt = Time.time;
            c.wake = StoreWake.Attach(m.gameObject, false);
            live[m] = c;
            return c;
        }

        // ---------------------------------------------------------------- the server

        /// <summary>
        /// Takes over a stock missile just spawned recessed in its cell: the launching boat's colliders are ignored
        /// before it turns solid, the bubble column rises from the cell mouth, and it starts its ascent.
        /// </summary>
        internal void Begin(Missile spawned, Unit launchUnit, float bearingDeg, float pitchDeg, Vector3 cellMouth, Vector3 carrierVelocity, bool ownHelm)
        {
            missile = spawned;
            rb = spawned ? spawned.rb : null;
            launcher = launchUnit;
            bearing = bearingDeg;
            targetPitch = pitchDeg;
            ownBoat = ownHelm;
            startedAt = Time.time;
            booster = spawned ? spawned.GetComponentInChildren<VLSBooster>(true) : null;
            state = ColdLaunchProfile.Begin(spawned ? spawned.transform.position : cellMouth, carrierVelocity, bearingDeg);
            HoldingIgnition = true;
            ControlsBody = true;
            if (spawned) live[spawned] = this;
            Launches++;
            IgnoreLauncher();
            if (spawned) spawned.SetTangible(true);
            wake = StoreWake.Attach(spawned ? spawned.gameObject : gameObject, false);
            OrdnanceEffects.LaunchBurst(cellMouth, Vector3.up, ownHelm);
            OrdnanceEffects.ColdLaunchColumn(cellMouth, Mathf.Max(2f, (Datum.origin ? Datum.LocalSeaY : 0f) - cellMouth.y), 1f);
        }

        private void IgnoreLauncher()
        {
            if (!missile || !launcher) return;
            Collider[] own = missile.GetComponentsInChildren<Collider>(true);
            Collider[] boat = launcher.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < own.Length; i++)
                for (int j = 0; j < boat.Length; j++)
                {
                    if (!own[i] || !boat[j]) continue;
                    Physics.IgnoreCollision(own[i], boat[j], true);
                    ignored.Add(new KeyValuePair<Collider, Collider>(own[i], boat[j]));
                }
        }

        private void RestoreLauncher()
        {
            if (restored) return;
            restored = true;
            for (int i = 0; i < ignored.Count; i++)
                if (ignored[i].Key && ignored[i].Value) Physics.IgnoreCollision(ignored[i].Key, ignored[i].Value, false);
            ignored.Clear();
        }

        internal void ServerStep(float dt)
        {
            if (!missile || missile.disabled) { Release(); return; }
            float sea = Datum.origin ? Datum.LocalSeaY : 0f;
            ColdLaunchProfile.Step(ref state, dt, sea, bearing, targetPitch, booster != null);
            if (wake) wake.Drive(state.Position.y < sea ? state.Velocity.magnitude : 0f, ColdLaunchProfile.AscentSpeedMps);
            if (state.BreachedNow)
            {
                OrdnanceEffects.Breach(state.BreachPoint, 1.35f);
                if (wake) wake.Drive(0f, 1f);
            }
            if (state.IgnitedNow) Ignite();
            Drive(dt);
            if (state.HandedOverNow) HandOver();
        }

        private void Drive(float dt)
        {
            Quaternion attitude = Quaternion.Euler(-state.PitchDeg, state.YawDeg, 0f);
            if (!rb || rb.isKinematic)
            {
                transform.SetPositionAndRotation(state.Position, attitude);
                return;
            }
            Vector3 velocity = (state.Position - rb.position) / Mathf.Max(dt, 1e-3f);
            if (velocity.sqrMagnitude > 600f * 600f) { rb.position = state.Position; velocity = state.Velocity; }
            rb.linearVelocity = velocity;
            rb.angularVelocity = Vector3.zero;
            rb.MoveRotation(attitude);
        }

        private void Ignite()
        {
            HoldingIgnition = false;
            // the real booster lights at once, in mid-air: its flame, the smoke column down onto the sea, light and roar
            if (booster && boosterDelay != null)
            {
                try { boosterDelay.SetValue(booster, 0f); }
                catch (Exception ex) { Warn(ex); }
            }
        }

        private void HandOver()
        {
            ControlsBody = false;
            if (rb && !rb.isKinematic) rb.linearVelocity = state.Velocity;
        }

        /// <summary>Lets go of the missile at once (it is gone, or something failed): stock behaviour from here.</summary>
        private void Release()
        {
            HoldingIgnition = false;
            ControlsBody = false;
        }

        private void FixedUpdate()
        {
            if (mirror) { MirrorTick(); return; }
            if (!ControlsBody && !restored && Time.time - startedAt >= ColdLaunchProfile.LauncherClearSeconds) RestoreLauncher();
            if (!ControlsBody && restored) Destroy(this);
        }

        /// <summary>A client's view: bubbles under water, the breach plume, the cold coast, then the stock booster.</summary>
        private void MirrorTick()
        {
            if (!missile || missile.disabled || !Datum.origin) { Destroy(this); return; }
            float sea = Datum.LocalSeaY;
            Vector3 p = missile.transform.position;
            if (mirrorBreachAt < 0f)
            {
                if (wake) wake.Drive(ColdLaunchProfile.AscentSpeedMps, ColdLaunchProfile.AscentSpeedMps);
                if (p.y >= sea)
                {
                    mirrorBreachAt = Time.time;
                    OrdnanceEffects.Breach(new Vector3(p.x, sea, p.z), 1.35f);
                    if (wake) wake.Drive(0f, 1f);
                }
                else if (Time.time - startedAt > 8f) mirrorBreachAt = Time.time;
                return;
            }
            if (HoldingIgnition && Time.time - mirrorBreachAt >= ColdLaunchProfile.PostBreachCoastSeconds)
            {
                Ignite();
                Destroy(this);
            }
        }

        private void OnDestroy()
        {
            RestoreLauncher();
            if ((object)missile != null)
            {
                SubLaunchColdLaunch c;
                if (live.TryGetValue(missile, out c) && c == this) live.Remove(missile);
            }
        }

        private static void Warn(Exception ex)
        {
            if (warned) return;
            warned = true;
            if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow cold launch: " + ex);
        }
    }
}
