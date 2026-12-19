using System;
using UnityEngine;

namespace Undertow.Stores
{
    /// <summary>
    /// Flies one weapon (docs/SPEC.md 6.3): every step it moves along its own nose at its present speed, and its nose
    /// may only turn so many degrees a second towards where it wants to go. Nothing is interpolated between two
    /// points, so a turn is an arc and an acceleration takes its time.
    ///
    /// Plain arithmetic, no scene: positions are global metres with y = 0 at the sea surface and up positive, so the
    /// same class runs in the game and in the offline checks.
    /// </summary>
    internal sealed class OrdnanceMotion
    {
        internal enum Stage
        {
            /// <summary>Straight out of the tube at the exit speed.</summary>
            Tube,
            /// <summary>A torpedo under way: accelerating, then at cruise speed.</summary>
            Run,
            /// <summary>A missile rising through the water, unpowered.</summary>
            Ascent,
            /// <summary>Out of the water, booster not lit yet.</summary>
            Coast,
            /// <summary>Booster lit: pitching over, accelerating, flying.</summary>
            Flight,
            /// <summary>Falling from an aircraft or a deck under gravity.</summary>
            AirDrop,
            /// <summary>Thrown on a ballistic arc (a depth charge).</summary>
            Lob,
            /// <summary>A rocket torpedo's payload after its water entry.</summary>
            Terminal,
            Sink,
            /// <summary>A rocket torpedo's payload after its booster has separated: hanging nose-down under its drogue (docs/SPEC.md 9.2).</summary>
            Parachute,
            /// <summary>A strategic missile on its booster, climbing the ballistic arc to its apogee (docs/SPEC.md 9.4).</summary>
            BallisticBoost,
            /// <summary>A re-entry body (or the spent bus) diving from past the apogee onto its own aim point.</summary>
            BallisticReentry
        }

        internal const float Gravity = 9.81f;
        internal const float SinkHorizontalDrag = .85f;
        internal const float SinkVerticalBlend = 1.65f;
        internal const float SinkMaxPitchRateDeg = 38f;
        internal const float SinkQuadraticDrag = .018f;
        private const float MaxStep = .02f;
        /// <summary>Torpedoes keep at least this much water over them, m.</summary>
        internal const float RunCeiling = 3f;
        /// <summary>A rocket torpedo's payload settles to this sink rate under its drogue, m/s (docs/SPEC.md 9.2).</summary>
        internal const float ParachuteTerminalSpeed = 14.5f;
        /// <summary>...hanging this far nose-down, degrees.</summary>
        internal const float ParachutePitchDeg = -62f;
        /// <summary>A rocket torpedo fired from a torpedo tube climbs out of the water at this angle, degrees.</summary>
        internal const float TubeRocketAscentPitchDeg = 42f;
        /// <summary>After ignition a rocket torpedo or a ballistic missile takes this long to pitch over with full authority (C1 ramp), s.</summary>
        internal const float PitchOverRampSeconds = 1.4f;
        /// <summary>
        /// A rocket torpedo lets its payload go only once the drop point plus the stand-off is within this fraction of
        /// its seeker range, so the water entry lands inside the seeker's reach of the target at every range.
        /// </summary>
        internal const float SeparationReachFraction = .75f;
        /// <summary>A payload off its chute brakes in the water over this long after its entry, s (its nose is not snapped).</summary>
        internal const float WaterEntryBrakingSeconds = 0.45f;
        /// <summary>...down to this speed, m/s, before its propeller spins it up to its terminal speed.</summary>
        internal const float WaterEntryBrakedSpeed = 9.5f;
        /// <summary>...over this long, s.</summary>
        internal const float WaterEntrySpinUpSeconds = 1.35f;
        /// <summary>Its hydroplanes take full hold over this long after its entry (C1 ramp), s.</summary>
        internal const float WaterEntryRudderRampSeconds = 0.35f;
        /// <summary>...pulling out of the chute's dive at no less than this, degrees per second.</summary>
        internal const float WaterEntryPulloutPitchRate = 38f;
        /// <summary>The pull-out is flown with these planes for this long after the entry, s.</summary>
        internal const float WaterEntryPulloutWindowSeconds = 2.2f;

        internal readonly OrdnanceProfile Profile;
        internal Stage Phase { get; private set; }
        /// <summary>Global metres; Y is the height above the sea surface.</summary>
        internal double X, Y, Z;
        /// <summary>Compass heading of the nose, and its angle above the horizon, degrees.</summary>
        internal float YawDeg, PitchDeg;
        /// <summary>Roll into the turn, degrees; positive = starboard side down.</summary>
        internal float BankDeg;
        internal float Speed;
        /// <summary>Signed turn rate of the last step, degrees per second.</summary>
        internal float YawRateNow, PitchRateNow;
        internal float Elapsed, PhaseTime, Travelled;
        private float entryTravel;
        internal float WetDistance { get { return EnteredWater ? Travelled-entryTravel : 0; } }
        bool bayDrop;
        /// <summary>0..1 along the present acceleration ramp.</summary>
        internal float AccelFraction { get; private set; }

        internal bool Breached { get; private set; }
        internal bool Ignited { get; private set; }
        internal bool EnteredWater { get; private set; }
        /// <summary>Set by the Step in which it happened, cleared by the next.</summary>
        internal bool BreachedNow { get; private set; }
        internal bool IgnitedNow { get; private set; }
        internal bool EnteredWaterNow { get; private set; }
        internal Vector3 BreachPoint { get; private set; }
        internal Vector3 EntryPoint { get; private set; }
        /// <summary>A rocket torpedo has dropped its booster (docs/SPEC.md 9.2); set in the step it happened, and from then on.</summary>
        internal bool Separated { get; private set; }
        internal bool SeparatedNow { get; private set; }
        internal Vector3 SeparationPoint { get; private set; }
        /// <summary>
        /// A ballistic bus has reached its split point (docs/SPEC.md 9.4): the PBV starts letting its bodies go there
        /// (the same moment as <see cref="Dispensing"/>); the bus coasts on along its arc while it does.
        /// </summary>
        internal bool Split { get; private set; }
        internal bool SplitNow { get; private set; }
        internal Vector3 SplitPoint { get; private set; }
        /// <summary>A re-entry body has reached the ground level of its aim point.</summary>
        internal bool Impacted { get; private set; }
        internal bool ImpactedNow { get; private set; }
        /// <summary>The apogee a ballistic boost is shaped for, m; set at ignition (0 before).</summary>
        internal float BallisticApex { get; private set; }
        /// <summary>The fraction of the way from the start of the arc to its end, last step (rocket torpedo or ballistic).</summary>
        internal float LoftProgress { get; private set; }
        /// <summary>Horizontal metres from a rocket torpedo to its planned drop point, last step.</summary>
        internal float DropDistance { get; private set; }
        /// <summary>The fraction of the way along the arc at which a ballistic bus starts dispensing.</summary>
        internal float SplitFraction = StrategicTrajectory.Slb36DispenseStartFraction;
        /// <summary>The SLB-36's first stage has dropped off (14 % of the arc); set in the step it happened, and from then on.</summary>
        internal bool Stage1Separated { get; private set; }
        internal bool Stage1SeparatedNow { get; private set; }
        /// <summary>... its second stage and the fairing (30 %).</summary>
        internal bool Stage2Separated { get; private set; }
        internal bool Stage2SeparatedNow { get; private set; }
        /// <summary>... the PBV is letting its bodies go (34 %).</summary>
        internal bool Dispensing { get; private set; }
        internal bool DispensingNow { get; private set; }
        /// <summary>A light decoy: dragged down in the dense air on its re-entry (docs/SPEC.md 9.4).</summary>
        internal bool Decoy;
        /// <summary>The empty SLB-36 PBV flying on as a fourth decoy (0.0.23): dragged down below 5.5 km (0.0.24).</summary>
        internal bool PbvDecoy { get; private set; }

        private float rampFrom, rampTo, rampSeconds, rampStart;
        private float ascentPitch = 90f;
        private Vector3 drift;        // what is left of the carrier's own motion
        internal bool GlideKit, AirLight;
        internal float ClearanceSeconds { get { return bayDrop ? .92f : .5f; } }
        private Vector3 fall;         // velocity while falling or thrown
        private double loftX, loftZ;  // where a rocket torpedo's arc starts
        private float loftStandoff;   // how far short of the target that arc ends
        private bool loftSet, startedWet;
        private bool entryBraking;    // a chute payload is braking just under the surface
        private bool chuteEntry;      // ...and its Terminal stage began under the chute (its pull-out planes apply)
        private float exitSeconds;
        private float cruiseOverride, overrideAccel;
        private double arcX, arcY, arcZ;   // where a re-entry dive starts
        private double ctrlX, ctrlY, ctrlZ; // ...the control point of its quadratic Bezier
        private double reentryFloor;       // ...and the ground level of its aim when it was set up
        private double arcU, arcV;         // the arc parameters of a ballistic boost and of a re-entry, 0..1
        private double loftY;              // the height a ballistic boost lit at
        private Vector3 boostOffset;       // the launch drift still being blended onto the arc
        private float boostPitch0, boostYaw0; // the nose at ignition
        private float pbvRecoil;           // the PBV's vernier recoil so far, m/s
        private float pbvGlideBase;        // the speed the PBV glides at from the start of its dispensing, m/s (0 = not yet)
        private float reentryFrom, reentryTo; // a re-entry body's speed where it is let go, and the one it reaches past its top
        private float decoyCap;            // a decoy's speed limit in the air, m/s (0 = not set yet)
        private float ballisticDragK;      // Core 0.0.32: a free-falling depth charge's quadratic air drag, 1/m (0 = none, every older path)
        private bool ballisticDrop;        // ...and it was let go for the native bomb sight (its air fall is not run distance)

        private OrdnanceMotion(OrdnanceProfile profile, Vector3 origin)
        {
            Profile = profile;
            X = origin.x;
            Y = origin.y;
            Z = origin.z;
            startedWet = origin.y < -.5f;
        }

        // ---------------------------------------------------------------- how a run begins

        /// <summary>Out of a torpedo tube (or any opening that points where the weapon is to go first).</summary>
        internal static OrdnanceMotion FromTube(OrdnanceProfile profile, Vector3 origin, Vector3 direction, Vector3 carrierVelocity)
        {
            var m = new OrdnanceMotion(profile, origin);
            if (profile.Kind == OrdnanceKind.DepthCharge)
            {
                m.Phase = Stage.Sink;
                m.fall = carrierVelocity;
                m.PitchDeg = 0f;
                return m;
            }
            m.Point(direction);
            m.Phase = Stage.Tube;
            m.exitSeconds = profile.ExitSeconds;
            // the weapon leaves a boat that is under way: its exit speed is on top of the boat's own
            m.Speed = profile.ExitSpeed + Mathf.Max(0f, Vector3.Dot(carrierVelocity, m.Forward));
            // a boat whose bow is rising carries the weapon up with it for a moment, so the bow does not catch it
            if (carrierVelocity.y > 0f) m.drift.y = carrierVelocity.y * 0.85f;
            m.ascentPitch = profile.Kind == OrdnanceKind.RocketTorpedo ? TubeRocketAscentPitchDeg : 78f;
            return m;
        }

        /// <summary>Out of a vertical cell: straight up through the water, nose already turned to the bearing it will fly.</summary>
        internal static OrdnanceMotion FromCell(OrdnanceProfile profile, Vector3 origin, float bearingDeg, Vector3 carrierVelocity)
        {
            var m = new OrdnanceMotion(profile, origin);
            m.YawDeg = Mathf.Repeat(bearingDeg, 360f);
            m.PitchDeg = 90f;
            m.ascentPitch = 90f;
            m.Speed = profile.AscentSpeed > 0f ? profile.AscentSpeed : Mathf.Max(6f, profile.ExitSpeed);
            m.drift = new Vector3(carrierVelocity.x, 0f, carrierVelocity.z);
            m.Phase = profile.IsMissile ? Stage.Ascent : Stage.Tube;
            m.exitSeconds = profile.ExitSeconds;
            return m;
        }

        /// <summary>
        /// A re-entry body let go by its bus (docs/SPEC.md 9.4): it carries the bus's velocity and dives along its own
        /// ballistic curve onto <paramref name="goal"/>.
        /// </summary>
        internal static OrdnanceMotion FromReentry(OrdnanceProfile profile, Vector3 origin, Vector3 velocity, Vector3 goal, bool isDecoy = false)
        {
            var m = new OrdnanceMotion(profile, origin);
            m.Decoy = isDecoy;
            m.Point(velocity.sqrMagnitude > 1e-4f ? velocity : Vector3.down);
            m.Speed = velocity.magnitude;
            m.Ignited = true;
            m.BeginReentry(goal, velocity);
            return m;
        }

        /// <summary>
        /// Let go by an aircraft, a deck mount or a rack: a missile lights at once, a torpedo falls to the water and
        /// starts there, a depth charge is thrown to the mark. Under water already, each simply starts its run.
        /// </summary>
        internal static OrdnanceMotion FromRelease(OrdnanceProfile profile, Vector3 origin, Vector3 direction, Vector3 carrierVelocity, Vector3 goal, bool gravityRelease=false, bool aircraftDrop=true)
        {
            bool wet = origin.y <= .3f;
            if (wet && profile.Kind != OrdnanceKind.DepthCharge && !profile.IsMissile)
            {
                Vector3 level = new Vector3(direction.x, Mathf.Min(0f, direction.y), direction.z);
                if (level.sqrMagnitude < 1e-4f) level = new Vector3(goal.x - origin.x, 0f, goal.z - origin.z);
                var swim = FromTube(profile, origin, level, Vector3.zero);
                swim.exitSeconds = Mathf.Min(.3f, profile.ExitSeconds);
                return swim;
            }
            var m = new OrdnanceMotion(profile, origin);
            m.Point(direction.sqrMagnitude > 1e-4f ? direction : Vector3.forward);
            if (profile.IsMissile)
            {
                if (wet)
                {
                    m.Phase = Stage.Ascent;
                    m.Speed = profile.AscentSpeed;
                    m.ascentPitch = Mathf.Max(60f, m.PitchDeg);
                    return m;
                }
                m.Speed = Mathf.Max(profile.AscentSpeed, carrierVelocity.magnitude);
                m.Light();
                return m;
            }
            double dx = goal.x - origin.x, dz = goal.z - origin.z;
            float distance = (float)Math.Sqrt(dx * dx + dz * dz);
            if (profile.Kind == OrdnanceKind.DepthCharge)
            {
                if (wet)
                {
                    m.Phase = Stage.Sink;
                    return m;
                }
                m.Phase = Stage.Lob;
                m.fall = LobVelocity(origin.y, distance, dx, dz, carrierVelocity);
                m.Speed = m.fall.magnitude;
                return m;
            }
            m.Phase = Stage.AirDrop;
            m.bayDrop=gravityRelease;
            m.AirLight=profile.Lightweight && aircraftDrop;
            m.fall = gravityRelease ? carrierVelocity : carrierVelocity + m.Forward * Mathf.Min(4f, profile.ExitSpeed);
            m.Speed = m.fall.magnitude;
            return m;
        }

        /// <summary>
        /// The velocity that carries a thrown charge from a height to a point so far away over a flat sea: a thirty
        /// degree throw, or steeper when it starts high. Close by, it is simply dropped with what its carrier gave it.
        /// </summary>
        internal static Vector3 LobVelocity(float height, float distance, double dx, double dz, Vector3 carrierVelocity)
        {
            float h = Mathf.Max(0f, height);
            if (distance < 25f) return new Vector3(carrierVelocity.x, Mathf.Min(0f, carrierVelocity.y), carrierVelocity.z);
            float t = Mathf.Max(Mathf.Sqrt(2f * distance * .57735f / Gravity), Mathf.Sqrt(2f * h / Gravity) + .2f);
            float horizontal = distance / t, vertical = (.5f * Gravity * t * t - h) / t;
            return new Vector3((float)(dx / distance) * horizontal, vertical, (float)(dz / distance) * horizontal);
        }

        // ---------------------------------------------------------------- a depth charge in free fall (Core 0.0.32)

        /// <summary>Air density at a height above the sea, kg/m³ (an 8.5 km scale height from 1.225 at sea level).</summary>
        public static float AirDensityAt(float altitudeM)
        {
            return 1.225f * (float)Math.Exp(-Math.Max(0f, altitudeM) / 8500.0);
        }

        /// <summary>
        /// The quadratic drag factor k of a falling store, 1/m: its deceleration is k·v² along its way. The same
        /// 0.5 · ρ · Cd · A / m the native CCIP sight (HUDBombingState.CCIPTrajectory) uses; 0 for a massless store.
        /// </summary>
        public static float BallisticDragFactor(float altitudeM, float dragCoef, float finArea, float massKg)
        {
            return massKg > 1f ? 0.5f * AirDensityAt(altitudeM) * Math.Max(0f, dragCoef) * Math.Max(0f, finArea) / massKg : 0f;
        }

        /// <summary>
        /// Pure: where a store let go at <paramref name="origin"/> (global metres, y above the sea) with
        /// <paramref name="initialVelocity"/> meets the sea, integrated exactly as <see cref="FromBallisticDrop"/> flies it
        /// (0.02 s steps, quadratic drag then gravity, then the move), the y = 0 crossing interpolated. False when it
        /// does not come down within 90 s (or starts below the surface: then the impact is where it is, at once).
        /// </summary>
        public static bool PredictBallisticWaterImpact(Vector3 origin, Vector3 initialVelocity, float quadraticDragK,
            out float impactX, out float impactZ, out float fallTime,bool gravity=false)
        {
            const float dt = MaxStep;
            double x = origin.x, y = origin.y, z = origin.z;
            impactX = origin.x;
            impactZ = origin.z;
            fallTime = 0f;
            if (float.IsNaN(origin.x) || float.IsNaN(origin.y) || float.IsNaN(origin.z)) return false;
            if (y <= 0.0) return true;
            float k = Math.Max(0f, quadraticDragK);
            Vector3 v = initialVelocity;
            int steps = (int)(90f / dt);
            for (int i = 1; i <= steps; i++)
            {
                if (k > 0f && (!gravity || i*dt>=1f))
                {
                    float speed = v.magnitude;
                    if (speed > .01f)
                    {
                        float dv = Math.Min(speed, k * speed * speed * dt);
                        v -= (v / speed) * dv;
                    }
                }
                v.y -= Gravity * dt;
                double bx = x, by = y, bz = z;
                x += v.x * dt;
                y += v.y * dt;
                z += v.z * dt;
                if (y <= 0.0)
                {
                    double u = by > y ? by / Math.Max(1e-6, by - y) : 1.0;
                    if (u < 0.0) u = 0.0;
                    if (u > 1.0) u = 1.0;
                    impactX = (float)(bx + (x - bx) * u);
                    impactZ = (float)(bz + (z - bz) * u);
                    fallTime = (float)((i - 1 + u) * dt);
                    return true;
                }
            }
            impactX = (float)x;
            impactZ = (float)z;
            fallTime = steps * dt;
            return false;
        }

        /// <summary>
        /// A depth charge let go from an aircraft for its native CCIP / CCRP sight (Core 0.0.32): it falls on what it was
        /// given (the aircraft's velocity and the sight's 2.45 m/s ejection) under gravity and quadratic air drag, and
        /// sinks from where it meets the water. Already in the water, it simply sinks.
        /// </summary>
        internal static OrdnanceMotion FromBallisticDrop(OrdnanceProfile profile, Vector3 origin, Vector3 initialVelocity, float quadraticDragK,bool gravity=false,Vector3 axis=default(Vector3))
        {
            var m = new OrdnanceMotion(profile, origin);
            m.fall = initialVelocity;
            m.bayDrop=gravity;
            m.Point(gravity && axis.sqrMagnitude>0 ? axis : m.fall.sqrMagnitude > 0f ? m.fall : Vector3.down);
            if (origin.y <= .3f)
            {
                m.Phase = Stage.Sink;
                m.Speed = m.fall.magnitude;
                return m;
            }
            m.Phase = Stage.Lob;
            m.ballisticDrop = true;
            m.ballisticDragK = Mathf.Max(0f, quadraticDragK);
            m.Speed = m.fall.magnitude;
            return m;
        }

        // ---------------------------------------------------------------- where it is and where it points

        internal Vector3 Position { get { return new Vector3((float)X, (float)Y, (float)Z); } }

        internal Vector3 Forward
        {
            get
            {
                float yaw = YawDeg * Mathf.Deg2Rad, pitch = PitchDeg * Mathf.Deg2Rad, c = Mathf.Cos(pitch);
                return new Vector3(Mathf.Sin(yaw) * c, Mathf.Sin(pitch), Mathf.Cos(yaw) * c);
            }
        }

        /// <summary>The body's own up before roll: exact and continuous through the vertical.</summary>
        internal Vector3 Up
        {
            get
            {
                float yaw = YawDeg * Mathf.Deg2Rad, pitch = PitchDeg * Mathf.Deg2Rad, s = Mathf.Sin(pitch);
                return new Vector3(-Mathf.Sin(yaw) * s, Mathf.Cos(pitch), -Mathf.Cos(yaw) * s);
            }
        }

        internal Vector3 Velocity
        {
            get { return Phase == Stage.AirDrop || Phase == Stage.Lob || Phase == Stage.Sink || Phase == Stage.Parachute ? fall : Forward * Speed + drift; }
        }

        internal bool Underwater { get { return Y < -.3; } }
        internal bool Airborne { get { return Y > 2.0; } }
        /// <summary>
        /// Flies like a missile right now: out of the water on its way (docs/SPEC.md 9.2), its payload under the chute
        /// included; not while it still rises through the water, nor once its payload swims.
        /// </summary>
        internal bool Flying
        {
            get
            {
                return Profile.IsMissile && (Phase == Stage.Coast || Phase == Stage.Flight || Phase == Stage.Parachute ||
                    Phase == Stage.BallisticBoost || Phase == Stage.BallisticReentry);
            }
        }
        /// <summary>Makes a torpedo's noise in the water right now (never under its chute in the air).</summary>
        internal bool Swimming
        {
            get
            {
                return Phase != Stage.Parachute && Underwater && Profile.SourceLevel > 0f &&
                    (Phase == Stage.Run || Phase == Stage.Terminal || (Phase == Stage.Tube && Profile.Swims));
            }
        }

        /// <summary>
        /// Holds a torpedo's run at another speed once its own run-up is over (Poseidon's 42 kn cruise and 80 kn sprint,
        /// docs/SPEC.md 9.4): reached at no more than <paramref name="acceleration"/> m/s². 0 = back to the profile's own.
        /// </summary>
        internal void SetCruiseOverride(float speed, float acceleration)
        {
            cruiseOverride = Mathf.Max(0f, speed);
            overrideAccel = Mathf.Max(.05f, acceleration);
        }

        internal float HorizontalDistance(Vector3 goal)
        {
            double dx = goal.x - X, dz = goal.z - Z;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        internal float Distance(Vector3 goal)
        {
            double dx = goal.x - X, dy = goal.y - Y, dz = goal.z - Z;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private void Point(Vector3 direction)
        {
            Vector3 d = direction.normalized;
            PitchDeg = Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)) * Mathf.Rad2Deg;
            if (d.x * d.x + d.z * d.z > 1e-8f) YawDeg = Mathf.Repeat(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 360f);
        }

        private static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        private static float DeltaAngle(float from, float to)
        {
            float d = (to - from) % 360f;
            if (d > 180f) d -= 360f;
            if (d < -180f) d += 360f;
            return d;
        }

        // ---------------------------------------------------------------- time

        /// <summary>
        /// Moves the weapon on. <paramref name="goal"/> is where it is to go (global metres, y above the sea);
        /// <paramref name="floorY"/> the lowest it may run (the seabed with its clearance), negative infinity = no limit.
        /// </summary>
        internal void Step(float dt, Vector3 goal, float floorY)
        {
            BreachedNow = IgnitedNow = EnteredWaterNow = false;
            SeparatedNow = SplitNow = ImpactedNow = false;
            Stage1SeparatedNow = Stage2SeparatedNow = DispensingNow = false;
            if (dt <= 0f || float.IsNaN(dt)) return;
            dt = Mathf.Min(dt, .25f);
            int steps = Mathf.Max(1, Mathf.CeilToInt(dt / MaxStep));
            float h = dt / steps;
            for (int i = 0; i < steps; i++) Advance(h, goal, floorY);
        }

        private void Advance(float dt, Vector3 goal, float floorY)
        {
            Elapsed += dt;
            PhaseTime += dt;
            double beforeX = X, beforeY = Y, beforeZ = Z;
            switch (Phase)
            {
                case Stage.Tube:
                    // no steering inside the tube and until the tail is clear of the hull
                    YawRateNow = PitchRateNow = 0f;
                    Move(dt);
                    drift *= Mathf.Exp(-1.2f * dt);
                    if (PhaseTime >= exitSeconds)
                    {
                        if (Profile.IsMissile) Enter(Stage.Ascent);
                        else
                        {
                            Enter(Stage.Run);
                            Ramp(Speed, Mathf.Max(Speed, Profile.CruiseSpeed), Profile.AccelSeconds);
                        }
                    }
                    break;

                case Stage.Run:
                    Swim(dt, goal, floorY, Profile.YawRate, Profile.PitchRate);
                    break;

                case Stage.Terminal:
                    Swim(dt, goal, floorY, Profile.TerminalYawRate > 0f ? Profile.TerminalYawRate : Profile.YawRate, 14f);
                    break;

                case Stage.Ascent:
                    Speed = Mathf.MoveTowards(Speed, Profile.AscentSpeed, 14f * dt);
                    float yawRate = 0f;
                    float wantYaw = YawDeg;
                    float pitchRate = Profile.PitchRate * .6f;
                    if (Profile.Kind == OrdnanceKind.RocketTorpedo && ascentPitch < 80f)
                    {
                        // out of a torpedo tube: an angled climb that turns toward the target on the way up
                        double dx = goal.x - X, dz = goal.z - Z;
                        float dist = (float)Math.Sqrt(dx * dx + dz * dz);
                        if (dist > 1f) wantYaw = (float)(Math.Atan2(dx, dz) * 180.0 / Math.PI);
                        yawRate = 25f;
                        pitchRate = Profile.PitchRate * .7f;
                    }
                    Turn(dt, wantYaw, ascentPitch, yawRate, pitchRate, 0f);
                    Move(dt);
                    drift *= Mathf.Exp(-.9f * dt);
                    if (Y >= 0.0)
                    {
                        if (startedWet && beforeY < 0.0)
                        {
                            // the exact place it comes through the surface
                            float u = (float)(-beforeY / Math.Max(1e-6, Y - beforeY));
                            BreachPoint = new Vector3((float)(beforeX + (X - beforeX) * u), 0f, (float)(beforeZ + (Z - beforeZ) * u));
                            Breached = BreachedNow = true;
                        }
                        Enter(Stage.Coast);
                    }
                    break;

                case Stage.Coast:
                    // out of the water on what the launch gave it, the nose held; a rocket torpedo or a ballistic
                    // missile is slowed by gravity along its vertical nose until it lights (docs/SPEC.md 9.3)
                    YawRateNow = PitchRateNow = 0f;
                    if (Profile.Kind == OrdnanceKind.RocketTorpedo || Profile.Kind == OrdnanceKind.Ballistic)
                        Speed = Mathf.Max(4f, Speed - Gravity * Mathf.Max(0f, Mathf.Sin(PitchDeg * Mathf.Deg2Rad)) * dt);
                    Move(dt);
                    drift *= Mathf.Exp(-.9f * dt);
                    if (PhaseTime >= Profile.IgniteDelay) Light();
                    break;

                case Stage.Flight:
                    Fly(dt, goal);
                    break;

                case Stage.AirDrop:
                    // Fold the glide wing for the terminal plunge. The kit
                    // trades height for range, with limited lateral steering.
                    var toward=new Vector3(goal.x-(float)X,0,goal.z-(float)Z);
                    if (AirLight && PhaseTime >= ClearanceSeconds &&
                        (!GlideKit || Y <= 85 || toward.sqrMagnitude <= 180*180 ||
                         toward.x*fall.x+toward.z*fall.z <= 0))
                    {
                        GlideKit=false;
                        Enter(Stage.Parachute);
                        Descend(dt,beforeX,beforeY,beforeZ);
                        break;
                    }
                    if (GlideKit && PhaseTime >= ClearanceSeconds)
                    {
                        var flat=new Vector3(fall.x,0,fall.z);
                        X+=fall.x*dt; Y+=fall.y*dt; Z+=fall.z*dt;
                        float heading=Mathf.Atan2(flat.x,flat.z)*Mathf.Rad2Deg;
                        heading=Mathf.MoveTowardsAngle(heading,Mathf.Atan2(toward.x,toward.z)*Mathf.Rad2Deg,9.17f*dt)*Mathf.Deg2Rad;
                        flat=new Vector3(Mathf.Sin(heading),0,Mathf.Cos(heading))*flat.magnitude;
                        fall=new Vector3(flat.x,Mathf.MoveTowards(fall.y,-flat.magnitude/5f,Gravity*dt),flat.z);
                        Speed=fall.magnitude;
                        Point(fall);
                    }
                    else {
                        // Retain carrier speed until gravity has cleared the doors.
                        Fall(dt,AirLight || (bayDrop && PhaseTime<1f)?0:.6f,42f);
                    }
                    if (Y <= 0.0 && beforeY > 0.0 || Y <= -.01)
                    {
                        Splash(beforeX, beforeY, beforeZ);
                        if (AirLight) { BeginPullout(); break; }
                        Point(new Vector3(fall.x, Mathf.Clamp(fall.y, -.6f * Mathf.Max(1f, new Vector2(fall.x, fall.z).magnitude) - 4f, 0f), fall.z));
                        PitchDeg = Mathf.Max(PitchDeg, -35f);
                        Speed = Profile.ExitSpeed;
                        Enter(Stage.Run);
                        Ramp(Speed, Profile.CruiseSpeed, Profile.AccelSeconds);
                    }
                    break;

                case Stage.Lob:
                    Fall(dt, 0f, float.PositiveInfinity);
                    if (Y <= 0.0)
                    {
                        Splash(beforeX, beforeY, beforeZ);
                        Enter(Stage.Sink);
                    }
                    break;

                case Stage.Parachute:
                    Descend(dt, beforeX, beforeY, beforeZ);
                    break;

                case Stage.BallisticBoost:
                    Boost(dt, goal);
                    break;

                case Stage.BallisticReentry:
                    Reenter(dt, goal);
                    break;

                case Stage.Sink:
                    // Taper residual entry momentum to zero over the 2.5 s settling interval.
                    // Taking a ratio of successive smoothstep weights makes the taper independent of step size.
                    float previousWeight = 1f - Smooth((PhaseTime - dt) / 2.5f);
                    float weight = 1f - Smooth(PhaseTime / 2.5f);
                    float taper = previousWeight > 0f ? weight / previousWeight : 0f;
                    float horiz = Mathf.Sqrt(fall.x * fall.x + fall.z * fall.z);
                    float excessY = fall.y + Profile.SinkSpeed;
                    float drag = SinkQuadraticDrag * Mathf.Sqrt(horiz * horiz + excessY * excessY);
                    float ratio = taper * Mathf.Exp(-(SinkHorizontalDrag + drag) * dt);
                    fall.x *= ratio;
                    fall.z *= ratio;
                    horiz *= ratio;
                    fall.y = -Profile.SinkSpeed + excessY * taper * Mathf.Exp(-(SinkVerticalBlend + drag) * dt);
                    Speed = fall.magnitude;
                    float wantPitch = Speed > .25f ? Mathf.Asin(Mathf.Clamp(fall.y / Speed, -1f, 1f)) * Mathf.Rad2Deg : -90f;
                    if (horiz < .8f) wantPitch = Mathf.Lerp(-90f, wantPitch, horiz / .8f);
                    Turn(dt, YawDeg, wantPitch, 0f, SinkMaxPitchRateDeg, 0f);
                    X += fall.x * dt;
                    Y = Math.Max(floorY, Y + fall.y * dt);
                    Z += fall.z * dt;
                    break;
            }
            double mx = X - beforeX, my = Y - beforeY, mz = Z - beforeZ;
            // a ballistic air drop's fall through the air is not run distance: only its way in the water counts
            if ((ballisticDrop || AirLight) && beforeY > 0.0) return;
            Travelled += (float)Math.Sqrt(mx * mx + my * my + mz * mz);
        }

        private void Enter(Stage next)
        {
            Phase = next;
            PhaseTime = 0f;
        }

        private void Ramp(float from, float to, float seconds)
        {
            rampFrom = from;
            rampTo = to;
            rampSeconds = Mathf.Max(.05f, seconds);
            rampStart = PhaseTime;      // a ramp begun part-way through a stage starts from its own beginning
            AccelFraction = 0f;
        }

        private void Light()
        {
            Ignited = IgnitedNow = true;
            bool ballistic = Profile.Kind == OrdnanceKind.Ballistic;
            Enter(ballistic ? Stage.BallisticBoost : Stage.Flight);
            // a ballistic missile's first stage: from breach speed on the store card's first C1 ramp
            if (ballistic) Ramp(Speed, StrategicTrajectory.Slb36Stage1BurnoutMps, Profile.AccelSeconds > 0f ? Profile.AccelSeconds : StrategicTrajectory.Slb36Stage1BurnSeconds);
            else Ramp(Speed, Profile.CruiseSpeed, Profile.AccelSeconds);
            loftX = X;
            loftY = Y;
            loftZ = Z;
            loftSet = true;
            arcU = 0.0;
            boostOffset = Vector3.zero;
            boostPitch0 = PitchDeg;
            boostYaw0 = YawDeg;
        }

        private void Splash(double beforeX, double beforeY, double beforeZ)
        {
            float u = beforeY > Y ? (float)(beforeY / Math.Max(1e-6, beforeY - Y)) : 1f;
            u = Mathf.Clamp01(u);
            EntryPoint = new Vector3((float)(beforeX + (X - beforeX) * u), 0f, (float)(beforeZ + (Z - beforeZ) * u));
            entryTravel=Travelled;
            EnteredWater = EnteredWaterNow = true;
        }

        /// <summary>
        /// Holds it at or above <paramref name="minY"/> (the seabed with a clearance) and stops it diving further:
        /// used while a payload that has just entered the water pulls level.
        /// </summary>
        /// <summary>A payload off its chute within its pull-out window: its hydroplanes are flying it out of the dive.</summary>
        internal bool InChutePullout
        {
            get { return Phase == Stage.Terminal && chuteEntry && PhaseTime < WaterEntryPulloutWindowSeconds; }
        }

        internal void ClampAboveSeabed(float minY)
        {
            if (float.IsNaN(minY) || float.IsInfinity(minY)) return;
            minY = Mathf.Min(minY, -.5f);
            if (Y >= minY) return;
            Y = minY;
            // a payload pulling out of its chute's dive keeps its nose (its planes are already pulling up, Swim):
            // it is held at this depth, not snapped level
            if (PitchDeg < 0f && !InChutePullout) PitchDeg = 0f;
            if (drift.y < 0f) drift.y = 0f;
            if (fall.y < 0f) fall.y = 0f;
        }

        private void Move(float dt)
        {
            Vector3 v = Forward * Speed + drift;
            X += v.x * dt;
            Y += v.y * dt;
            Z += v.z * dt;
        }

        private void Fall(float dt, float drag, float terminal)
        {
            // Core 0.0.32: a free-falling depth charge loses k·v² along its way first (as PredictBallisticWaterImpact)
            if (Phase == Stage.Lob && ballisticDragK > 0f && (!bayDrop || PhaseTime>=1f))
            {
                float v = fall.magnitude;
                if (v > .01f)
                {
                    float dv = Mathf.Min(v, ballisticDragK * v * v * dt);
                    fall -= (fall / v) * dv;
                }
            }
            if (drag > 0f)
            {
                float keep = Mathf.Exp(-drag * dt);
                fall.x *= keep;
                fall.z *= keep;
            }
            fall.y = Mathf.Max(-terminal, fall.y - Gravity * dt);
            Speed = fall.magnitude;
            X += fall.x * dt;
            Y += fall.y * dt;
            Z += fall.z * dt;
            // Hold the suspension attitude while the tail clears the tower.
            if(bayDrop && PhaseTime<1f)return;
            // the nose follows the way it is going
            if (Speed > .5f)
            {
                float wantPitch = Mathf.Asin(Mathf.Clamp(fall.y / Speed, -1f, 1f)) * Mathf.Rad2Deg;
                float wantYaw = fall.x * fall.x + fall.z * fall.z > .01f ? Mathf.Atan2(fall.x, fall.z) * Mathf.Rad2Deg : YawDeg;
                Turn(dt, wantYaw, wantPitch, 120f, 120f, 0f);
            }
        }

        /// <summary>
        /// Turns the nose towards a heading and a pitch, each at no more than its rate, and rolls into the turn.
        /// </summary>
        private void Turn(float dt, float wantYaw, float wantPitch, float yawRate, float pitchRate, float maxBank)
        {
            float yawStep = Mathf.Clamp(DeltaAngle(YawDeg, wantYaw), -yawRate * dt, yawRate * dt);
            float pitchStep = Mathf.Clamp(wantPitch - PitchDeg, -pitchRate * dt, pitchRate * dt);
            YawDeg = Mathf.Repeat(YawDeg + yawStep, 360f);
            PitchDeg = Mathf.Clamp(PitchDeg + pitchStep, -90f, 90f);
            YawRateNow = yawStep / dt;
            PitchRateNow = pitchStep / dt;
            float bank = yawRate > 0f ? maxBank * Mathf.Clamp(YawRateNow / yawRate, -1f, 1f) : 0f;
            BankDeg = Mathf.MoveTowards(BankDeg, bank, 45f * dt);
        }

        private void Accelerate(float dt)
        {
            AccelFraction = Mathf.Clamp01((PhaseTime - rampStart) / rampSeconds);
            Speed = Mathf.Lerp(rampFrom, rampTo, Smooth(AccelFraction));
        }

        /// <summary>A torpedo under way: towards the goal's bearing, and to the goal's depth under the ceiling and over the floor.</summary>
        private void Swim(float dt, Vector3 goal, float floorY, float yawRate, float pitchRate)
        {
            bool terminal = Phase == Stage.Terminal;
            if (terminal && entryBraking && PhaseTime >= WaterEntryBrakingSeconds)
            {
                // through the entry bubbles: the propeller spins it up to its run speed
                entryBraking = false;
                Ramp(Speed, Profile.TerminalSpeed, WaterEntrySpinUpSeconds);
            }
            if (cruiseOverride > 0f && AccelFraction >= 1f) Speed = Mathf.MoveTowards(Speed, cruiseOverride, overrideAccel * dt);
            else Accelerate(dt);
            double dx = goal.x - X, dz = goal.z - Z;
            float distance = (float)Math.Sqrt(dx * dx + dz * dz);
            float wantYaw = distance > 1f ? (float)(Math.Atan2(dx, dz) * 180.0 / Math.PI) : YawDeg;
            float depth = Mathf.Min(goal.y, -RunCeiling);
            if (!float.IsNegativeInfinity(floorY)) depth = Mathf.Max(depth, Mathf.Min(floorY, -RunCeiling));
            float error = depth - (float)Y;
            // far off it changes depth gently; close in it points at the goal itself
            float gentle = Mathf.Asin(Mathf.Clamp(error / Mathf.Max(30f, 2.5f * Speed), -.34f, .34f)) * Mathf.Rad2Deg;
            float direct = Mathf.Clamp(Mathf.Atan2(error, Mathf.Max(1f, distance)) * Mathf.Rad2Deg, -35f, 35f);
            float wantPitch = distance < 4f * Mathf.Abs(error) + 60f ? direct : gentle;
            // the rudders take hold over the first second: no jerk at the tube's mouth
            float authority = Smooth(PhaseTime / 1f);
            float planes = pitchRate * Mathf.Max(.35f, authority);
            if (InChutePullout)
            {
                // out of the chute's dive under its own hydroplanes: they bite over the first third of a second
                wantPitch = Mathf.Clamp(wantPitch, -65f, 25f);
                if ((entryBraking || PhaseTime < WaterEntryPulloutWindowSeconds) && !float.IsNegativeInfinity(floorY) &&
                    Y < floorY + 2.0 + PulloutDrop(PitchDeg, Speed, WaterEntryPulloutPitchRate))
                    wantPitch = Mathf.Max(wantPitch, 12f);      // shallow water: pull up early, well over the seabed
                float pulloutAuthority = Smooth(PhaseTime / WaterEntryRudderRampSeconds);
                planes = Mathf.Max(pitchRate, WaterEntryPulloutPitchRate) * pulloutAuthority;
                // ease into the new pitch rather than stop on it
                planes = Mathf.Min(planes, 4f + 3f * Mathf.Abs(wantPitch - PitchDeg));
            }
            Turn(dt, wantYaw, wantPitch, yawRate * authority, planes, Profile.MaxBank);
            Move(dt);
            drift *= Mathf.Exp(-1.2f * dt);
            if (Y > -.5) Y = -.5;         // a torpedo does not leave the water
        }

        /// <summary>
        /// The depth lost pulling level from <paramref name="pitchDeg"/> at <paramref name="speed"/> turning at
        /// <paramref name="rateDegPerSec"/> (pure), m: speed / rate · (1 − cos pitch); 0 when not diving.
        /// </summary>
        internal static float PulloutDrop(float pitchDeg, float speed, float rateDegPerSec)
        {
            if (pitchDeg >= 0f || speed <= 0f || rateDegPerSec <= 0f) return 0f;
            float rate = rateDegPerSec * Mathf.Deg2Rad;
            return speed / rate * (1f - Mathf.Cos(pitchDeg * Mathf.Deg2Rad));
        }

        /// <summary>Booster lit: each kind of missile has its own idea of where to point.</summary>
        private void Fly(float dt, Vector3 goal)
        {
            Accelerate(dt);
            double dx = goal.x - X, dz = goal.z - Z;
            float distance = (float)Math.Sqrt(dx * dx + dz * dz);
            float wantYaw = distance > 1f ? (float)(Math.Atan2(dx, dz) * 180.0 / Math.PI) : YawDeg;
            float wantPitch;
            double beforeY = Y, beforeX = X, beforeZ = Z;
            switch (Profile.Kind)
            {
                case OrdnanceKind.AirDefence:
                    wantPitch = Mathf.Atan2(goal.y - (float)Y, Mathf.Max(1f, distance)) * Mathf.Rad2Deg;
                    // off the water first: never below the horizon while it is still low
                    if (Y < 25.0) wantPitch = Mathf.Max(wantPitch, 12f);
                    break;

                case OrdnanceKind.RocketTorpedo:
                    wantPitch = LoftPitch(goal);
                    break;

                default:
                    float dive = Mathf.Max(450f, 2.2f * Speed);
                    if (distance > dive)
                    {
                        // hold the skimming height: climb or sink in proportion to the error
                        float climb = Mathf.Clamp((Profile.CruiseAltitude - (float)Y) * 1.5f, -.3f * Speed, .7f * Speed);
                        wantPitch = Mathf.Asin(Mathf.Clamp(climb / Mathf.Max(1f, Speed), -.5f, .78f)) * Mathf.Rad2Deg;
                    }
                    else wantPitch = Mathf.Atan2(Mathf.Max(goal.y, 3f) - (float)Y, Mathf.Max(1f, distance)) * Mathf.Rad2Deg;
                    break;
            }
            // the fins bite as the booster comes up; while the nose still points at the sky any heading is as near as any other.
            // A rocket torpedo pitches over on a slower C1 ramp, like a stock VLS missile (docs/SPEC.md 9.3).
            float authority = Smooth(PhaseTime / (Profile.Kind == OrdnanceKind.RocketTorpedo ? PitchOverRampSeconds : .5f));
            float yawRate = Profile.YawRate * (PitchDeg > 84f ? 4f : 1f) * authority;
            Turn(dt, wantYaw, wantPitch, yawRate, Profile.PitchRate * authority, Profile.MaxBank);
            Move(dt);
            drift *= Mathf.Exp(-1.5f * dt);

            if (Profile.Kind == OrdnanceKind.RocketTorpedo)
            {
                if (ShouldSeparate(LoftProgress, DropDistance, (float)Y, PitchDeg, PhaseTime, Separated) &&
                    WithinSeekerReach(DropDistance, loftStandoff, Profile.SeekerRange))
                {
                    // the booster goes its own way; the payload hangs under its drogue from here (docs/SPEC.md 9.2)
                    Separated = SeparatedNow = true;
                    SeparationPoint = Position;
                    fall = Velocity;
                    BankDeg = 0f;
                    Enter(Stage.Parachute);
                    return;
                }
                if (Y <= 0.0 && PhaseTime > 1f && PitchDeg < 0f)
                {
                    Y = Math.Min(Y, 0.0);
                    Splash(beforeX, beforeY, beforeZ);
                    Enter(Stage.Terminal);
                    PitchDeg = Mathf.Max(PitchDeg, -40f);
                    Ramp(Mathf.Min(Speed, 55f), Profile.TerminalSpeed, .9f);
                }
            }
            else if (Y < 1.5 && Profile.Kind == OrdnanceKind.CruiseMissile && distance > 60f) Y = 1.5;   // it skims, it does not swim
        }

        /// <summary>
        /// A rocket torpedo's arc: over the way from where the booster lit to a water entry short of the target it
        /// follows a parabola whose top lies between the profile's two heights (lower for a short throw).
        /// </summary>
        private float LoftPitch(Vector3 goal)
        {
            if (!loftSet)
            {
                loftX = X;
                loftZ = Z;
                loftSet = true;
            }
            double gx = goal.x - loftX, gz = goal.z - loftZ;
            float whole = (float)Math.Sqrt(gx * gx + gz * gz);
            float standoff = DropStandoff(whole);
            loftStandoff = standoff;
            float span = Mathf.Max(60f, whole - standoff);
            double px = X - loftX, pz = Z - loftZ;
            float along = whole > 1f ? (float)((px * gx + pz * gz) / whole) : 0f;
            float s = Mathf.Clamp(along / span, 0f, 1.2f);
            LoftProgress = s;
            if (whole > 1f)
            {
                double dropX = loftX + gx / whole * span - X, dropZ = loftZ + gz / whole * span - Z;
                DropDistance = (float)Math.Sqrt(dropX * dropX + dropZ * dropZ);
            }
            else DropDistance = 0f;
            float apex = LoftApex(Profile, span);
            float reference = 4f * apex * s * (1f - s);
            float slope = 4f * apex * (1f - 2f * s) / span;
            float climb = slope * Speed + (reference - (float)Y) * 1.2f;
            if (s >= 1f) climb = -Speed;                    // past the entry point: down
            return Mathf.Clamp(Mathf.Atan2(climb, Mathf.Max(1f, Speed)) * Mathf.Rad2Deg, -75f, 80f);
        }

        internal static float LoftApex(OrdnanceProfile profile, float span)
        {
            return Mathf.Min(Mathf.Clamp(.085f * span, profile.ApexMin, profile.ApexMax), .4f * span);
        }

        /// <summary>How far short of the target a rocket torpedo's arc ends (docs/SPEC.md 9.2), m.</summary>
        internal static float DropStandoff(float whole)
        {
            return whole > 1200f ? 320f : Mathf.Clamp(whole * .22f, 120f, 320f);
        }

        /// <summary>
        /// The moment a rocket torpedo drops its booster (pure, docs/SPEC.md 9.2): past the top of its arc (78 % of the
        /// way, or already diving within 280 m of the drop point), between 85 and 300 m up (or low on a short shot and
        /// already nosing down), and never in its first two seconds of flight.
        /// </summary>
        internal static bool ShouldSeparate(float s, float dropDistance, float y, float pitchDeg, float phaseTime, bool already)
        {
            if (already || phaseTime <= 2f || y <= 2f) return false;
            bool past = s >= .78f || (pitchDeg < -4f && dropDistance <= 280f);
            if (!past) return false;
            return (y >= 85f && y <= 300f) || (y <= 140f && pitchDeg < -2f);
        }

        /// <summary>
        /// Whether a payload let go here comes down inside its seeker's reach of the target (pure): the way left to the
        /// drop point plus the stand-off beyond it is within <see cref="SeparationReachFraction"/> of the seeker range.
        /// On a long, low loft the 78 % point of the arc can still be kilometres out; there the booster flies on.
        /// </summary>
        internal static bool WithinSeekerReach(float dropDistance, float standoff, float seekerRange)
        {
            return seekerRange <= 0f || dropDistance + standoff <= SeparationReachFraction * seekerRange;
        }

        // ---------------------------------------------------------------- rocket torpedo payload under its chute

        /// <summary>
        /// Under the drogue (docs/SPEC.md 9.2): the way the booster gave it dies away, the sink rate settles at
        /// <see cref="ParachuteTerminalSpeed"/>, the nose hangs at <see cref="ParachutePitchDeg"/>; into the sea it is a torpedo.
        /// </summary>
        private void Descend(float dt, double beforeX, double beforeY, double beforeZ)
        {
            float keep = Mathf.Exp(-1.8f * dt);
            fall.x *= keep;
            fall.z *= keep;
            fall.y += (-ParachuteTerminalSpeed - fall.y) * (1f - Mathf.Exp(-3.5f * dt));
            X += fall.x * dt;
            Y += fall.y * dt;
            Z += fall.z * dt;
            Speed = fall.magnitude;
            Turn(dt, YawDeg, ParachutePitchDeg, 0f, Mathf.Min(50f, Mathf.Max(20f, Profile.PitchRate)), 0f);
            drift = Vector3.zero;
            if (Y <= 0.0)
            {
                Splash(beforeX, beforeY, beforeZ);
                BeginPullout();
            }
        }

        private void BeginPullout()
        {
            Y = Math.Min(Y, 0.0);
            Enter(Stage.Terminal);
            // in as it hangs: the nose and heading are kept exactly (no kink at the surface); the water brakes it,
            // then its own planes pull it out of the dive (Swim) and its propeller spins it up
            Ramp(Mathf.Min(Speed, 18f), WaterEntryBrakedSpeed, WaterEntryBrakingSeconds);
            entryBraking = true;
            chuteEntry = true;
        }

        // ---------------------------------------------------------------- ballistic boost and re-entry (docs/SPEC.md 9.4)

        /// <summary>After ignition the nose and what is left of the launch drift blend onto the arc over this long (C1), s.</summary>
        internal const float BoostBlendSeconds = 1.5f;
        /// <summary>A decoy (or the empty PBV) loses speed in the dense air at no more than this, m/s².</summary>
        internal const float DecoyDecelMps2 = 2500f;
        /// <summary>
        /// A re-entry body speeds up from its release speed to its own over this part of its curve, on a C1 smoothstep
        /// (v 0.12-0.85, so a live SLB-36/M plunges at its full, interceptable 1.78-1.832 km/s from v = 0.85 to the impact; 0.0.25).
        /// </summary>
        internal const float ReentryAccelFrom = .12f, ReentryAccelTo = .85f;

        /// <summary>The boost's arc parameter: 0 where it lit, 1 at its aim (0.0.23).</summary>
        internal double ArcU { get { return arcU; } }
        /// <summary>The re-entry's arc parameter: 0 where it was let go, 1 at its aim.</summary>
        internal double ArcV { get { return arcV; } }
        /// <summary>The height of the re-entry curve's control point, m.</summary>
        internal double ReentryControlY { get { return ctrlY; } }
        /// <summary>The top of the re-entry curve, m.</summary>
        internal float ReentryPeakMetres { get { return (float)BezierPeak(arcY, ctrlY, reentryFloor); } }
        /// <summary>The speed it was let go at and the one it reaches past its top, m/s.</summary>
        internal float ReentryStartSpeed { get { return reentryFrom; } }
        internal float ReentryCruiseSpeed { get { return reentryTo; } }
        /// <summary>The PBV's vernier recoil so far, m/s, and the speed it coasts at for it.</summary>
        internal float PbvRecoil { get { return pbvRecoil; } }
        internal float PbvCoastSpeed { get { return Mathf.Max(0f, PbvGlideBase - pbvRecoil); } }
        /// <summary>
        /// The speed the PBV glides at before its recoil, m/s (0.0.25): 1750 m/s, or the speed its burn had reached where
        /// the dispensing began when the arc was too short for the burn to finish. It never thrusts while it dispenses.
        /// </summary>
        internal float PbvGlideBase { get { return pbvGlideBase > 0f ? pbvGlideBase : StrategicTrajectory.Slb36BusCruiseSpeedMps; } }

        /// <summary>A body pushed off ahead of the PBV costs it this much of its way, m/s: it eases onto the slower coast.</summary>
        internal void ApplyPbvRecoil(float deltaMps)
        {
            if (deltaMps > 0f && !float.IsInfinity(deltaMps)) pbvRecoil += deltaMps;
        }

        /// <summary>
        /// The empty PBV flies on as a fourth decoy (0.0.23): from exactly where it is, at exactly its velocity, onto
        /// its own Bezier re-entry curve to <paramref name="aim"/>, holding its speed over the top and dragged down in
        /// the air below 18 km (0.0.25). False unless it is still on its boost arc.
        /// </summary>
        internal bool BeginPbvDecoyReentry(Vector3 aim)
        {
            if (Phase != Stage.BallisticBoost || Impacted) return false;
            Decoy = true;
            PbvDecoy = true;
            Vector3 velocity = Velocity;
            BeginReentry(aim, velocity);
            return true;
        }

        /// <summary>
        /// On the booster (0.0.23): along the arc P(u) from where it lit to the aim, parameterized by u and advanced by
        /// its own length: x = x0 + (gx - x0) u, z = z0 + (gz - z0) u, y = y0 (1 - u) + gy u + 4 H u (1 - u), the nose
        /// along dP/du. 0.0.25, the steep ~70 km near-space arc: the first stage drops off at 10 %, the
        /// second and the fairing at 24 %, then the PBV glides at 1750 m/s less its recoil and
        /// dispenses its bodies from <see cref="SplitFraction"/> (28 %).
        /// </summary>
        private void Boost(float dt, Vector3 goal)
        {
            if (!loftSet) { loftX = X; loftY = Y; loftZ = Z; loftSet = true; }
            double gx = goal.x - loftX, gy = goal.y - loftY, gz = goal.z - loftZ;
            if (BallisticApex <= 0f) BallisticApex = StrategicTrajectory.Slb36ApogeeMetres(Math.Max(200.0, Math.Sqrt(gx * gx + gz * gz)));
            double h4 = 4.0 * BallisticApex;
            // the stages' C1 ramps, then the PBV's glide less its recoil
            if (!Stage2Separated) Accelerate(dt);
            else PbvGlide(dt);
            // on along the arc by its own length (midpoint rule)
            double step = Speed * (double)dt;
            double du = step / Math.Max(1.0, BoostRate(gx, gy, gz, h4, arcU));
            du = step / Math.Max(1.0, BoostRate(gx, gy, gz, h4, Math.Min(1.0, arcU + .5 * du)));
            arcU = Math.Min(1.0, arcU + du);
            double u = arcU;
            LoftProgress = (float)u;
            // the launch drift is carried on and blended out over the pitch-over: no step at the breach
            float w = Smooth(PhaseTime / BoostBlendSeconds);
            boostOffset += drift * dt;
            drift *= Mathf.Exp(-1.5f * dt);
            X = loftX + gx * u + boostOffset.x * (1f - w);
            Y = loftY + gy * u + h4 * u * (1.0 - u) + boostOffset.y * (1f - w);
            Z = loftZ + gz * u + boostOffset.z * (1f - w);
            float wantYaw, wantPitch;
            Angles(gx, gy + h4 * (1.0 - 2.0 * u), gz, YawDeg, out wantYaw, out wantPitch);
            float oldYaw = YawDeg, oldPitch = PitchDeg;
            if (w < 1f)
            {
                PitchDeg = Mathf.Lerp(boostPitch0, wantPitch, w);
                YawDeg = Mathf.Repeat(boostYaw0 + DeltaAngle(boostYaw0, wantYaw) * w, 360f);
            }
            else
            {
                PitchDeg = wantPitch;
                YawDeg = wantYaw;
            }
            YawRateNow = DeltaAngle(oldYaw, YawDeg) / dt;
            PitchRateNow = (PitchDeg - oldPitch) / dt;
            BankDeg = 0f;
            // The two ramps run back-to-back. Waiting for the arc-based model cue
            // would add a range-dependent coast between the 34 s and 28 s burns.
            if (rampTo == StrategicTrajectory.Slb36Stage1BurnoutMps && AccelFraction >= 1f)
                Ramp(Speed, StrategicTrajectory.Slb36Stage2BurnoutMps, StrategicTrajectory.Slb36Stage2BurnSeconds);
            if (u >= StrategicTrajectory.Slb36Stage1SepFraction && !Stage1Separated)
                Stage1Separated = Stage1SeparatedNow = true;
            if (u >= StrategicTrajectory.Slb36Stage2SepFraction && !Stage2Separated) Stage2Separated = Stage2SeparatedNow = true;
            if (u >= SplitFraction && !Split)
            {
                // from here the PBV glides: no thrust while it lets its bodies go, or it would catch them up
                pbvGlideBase = Mathf.Clamp(Speed, 1f, StrategicTrajectory.Slb36BusCruiseSpeedMps);
                Split = SplitNow = true;
                Dispensing = DispensingNow = true;
                SplitPoint = Position;
            }
            if (u >= 1.0 && !Impacted)
            {
                // a bus that never let its bodies go comes down on its aim
                Impacted = ImpactedNow = true;
                Y = Mathf.Max(0f, goal.y);
            }
        }

        /// <summary>
        /// The PBV once the second stage has gone (0.0.24): on a short arc the stage can drop off before its burn is
        /// done, so the PBV's own motor goes on along the same C1 ramp to 1650 m/s before trimming toward 1750 m/s, but only
        /// until the dispensing begins: from then it glides at what it has (<see cref="PbvGlideBase"/>), easing down by
        /// its vernier recoil at <see cref="StrategicTrajectory.Slb36PbvTrimMps2"/>, so a body pushed off ahead of it
        /// always draws away.
        /// </summary>
        private void PbvGlide(float dt)
        {
            float glide = PbvCoastSpeed;
            if (AccelFraction < 1f && !Split)
            {
                AccelFraction = Mathf.Clamp01((PhaseTime - rampStart) / rampSeconds);
                Speed = Mathf.Min(glide, Mathf.Lerp(rampFrom, rampTo, Smooth(AccelFraction)));
                return;
            }
            Speed = Mathf.MoveTowards(Speed, glide, StrategicTrajectory.Slb36PbvTrimMps2 * dt);
        }

        /// <summary>|dP/du| of the boost arc (pure), m per unit u.</summary>
        internal static double BoostRate(double gx, double gy, double gz, double h4, double u)
        {
            double dy = gy + h4 * (1.0 - 2.0 * u);
            return Math.Sqrt(gx * gx + dy * dy + gz * gz);
        }

        /// <summary>The compass heading and the pitch of a direction (pure), degrees; straight up or down keeps <paramref name="yawFallback"/>.</summary>
        internal static void Angles(double dx, double dy, double dz, float yawFallback, out float yawDeg, out float pitchDeg)
        {
            double horizontal = Math.Sqrt(dx * dx + dz * dz);
            pitchDeg = (float)(Math.Atan2(dy, horizontal) * 180.0 / Math.PI);
            yawDeg = horizontal > 1e-9 ? Mathf.Repeat((float)(Math.Atan2(dx, dz) * 180.0 / Math.PI), 360f) : yawFallback;
        }

        /// <summary>
        /// Sets up the re-entry curve from exactly here (0.0.23): a quadratic Bezier to the aim whose tangent at the
        /// start is <paramref name="velocity"/>'s direction (no kink where it leaves the PBV). Its horizontal control
        /// point lies half the way to the aim along the velocity's heading (or, where its height is held to the peak
        /// floor or cap, where the release tangent reaches that height: <see cref="ReentryControlReach"/>), so a body let go straight at its aim runs
        /// x = x0 + (gx - x0) v exactly, and one let go towards a neighbouring aim curves onto it without a yaw kink.
        /// Its height control is the one that matches the release's climb, held so the curve peaks no higher than
        /// 82 km (and, let go climbing above 20 km, no lower than 60 km or its own height; 0.0.25).
        /// </summary>
        private void BeginReentry(Vector3 goal, Vector3 velocity)
        {
            arcX = X; arcY = Y; arcZ = Z;
            arcV = 0.0;
            double floor = Math.Max(0.0, goal.y);
            reentryFloor = floor;
            double dx = goal.x - arcX, dz = goal.z - arcZ;
            double distance = Math.Sqrt(dx * dx + dz * dz);
            double vh = Math.Sqrt((double)velocity.x * velocity.x + (double)velocity.z * velocity.z);
            double hx = 0.0, hz = 0.0;
            if (vh > 1e-3) { hx = velocity.x / vh; hz = velocity.z / vh; }
            else if (distance > 1e-3) { hx = dx / distance; hz = dz / distance; }
            ctrlY = ReentryControlHeight(arcY, floor, distance, velocity.y, vh);
            // where the height had to be held (the 60 km floor, the 82 km cap) the control slides along the release
            // tangent instead of straight up, so the curve still leaves exactly along its velocity (0.0.25)
            double reach = ReentryControlReach(arcY, ctrlY, distance, velocity.y, vh);
            ctrlX = arcX + hx * reach;
            ctrlZ = arcZ + hz * reach;
            Enter(Stage.BallisticReentry);
            LoftProgress = 0f;
            decoyCap = 0f;
            reentryFrom = Speed;
            // Keep the exact launch velocity until the smooth ramp to the slot speed.
            if (PbvDecoy) reentryTo = PbvCoastSpeed > 0f ? PbvCoastSpeed : Speed;
            else if (Decoy) reentryTo = Mathf.Max(Speed, Mathf.Min(Profile.CruiseSpeed, StrategicTrajectory.Slb36DecoySpaceMaxMps));
            else reentryTo = Profile.CruiseSpeed;
        }

        /// <summary>
        /// The height of a re-entry curve's control point (pure), m: the one whose start slope 2 (c - y0) / d matches
        /// the release's climb / horizontal speed, held to a peak of 82 km at most (and, released climbing above 20 km,
        /// at least 60 km or its own height; 0.0.25) and never under the ground level of the aim. Straight up it climbs to the cap;
        /// straight down it runs straight down.
        /// </summary>
        internal static double ReentryControlHeight(double y0, double floor, double horizontal, double climb, double horizontalSpeed)
        {
            double c;
            if (horizontalSpeed > 1e-3) c = y0 + .5 * horizontal * climb / horizontalSpeed;
            else c = climb > 0.0 ? double.PositiveInfinity : .5 * (y0 + floor);
            // the peak is held to [max(y0, 60 km), 82 km] for a body let go climbing above 20 km (0.0.25, the ~70 km arc)
            double cap = Math.Max(y0, (double)StrategicTrajectory.ReentryPeakCapM);
            double cMax = ReentryControlForPeak(y0, floor, cap);
            if (c > cMax) c = cMax;
            if (climb > 0.0 && y0 > StrategicTrajectory.ReentryPeakFloorFromM)
            {
                double low = Math.Min(cap, Math.Max(y0, (double)StrategicTrajectory.ReentryPeakFloorM));
                double cMin = ReentryControlForPeak(y0, floor, low);
                if (c < cMin) c = cMin;
            }
            if (c < floor) c = floor;
            return c;
        }

        /// <summary>
        /// How far along the release's heading the re-entry curve's control point lies (pure), m (0.0.25): half the way to
        /// the aim, where the height control <paramref name="c"/> is the one that matches the release's climb; where it was
        /// held to the peak floor or cap, the horizontal distance at which the release tangent itself reaches
        /// <paramref name="c"/>, so the curve still leaves exactly along its velocity (no kink at the socket). Kept to
        /// 5-95 % of the way so the curve always runs on towards its aim; outside that the half-way point.
        /// </summary>
        internal static double ReentryControlReach(double y0, double c, double horizontal, double climb, double horizontalSpeed)
        {
            double half = .5 * horizontal;
            if (!(horizontalSpeed > 1e-3) || Math.Abs(climb) < 1e-3 || !(horizontal > 1e-3)) return half;
            double free = y0 + half * climb / horizontalSpeed;
            if (Math.Abs(c - free) < 1e-6 * Math.Max(1.0, Math.Abs(c))) return half;
            double reach = (c - y0) * horizontalSpeed / climb;
            if (double.IsNaN(reach) || reach < .05 * horizontal || reach > .95 * horizontal) return half;
            return reach;
        }

        /// <summary>The control height whose quadratic Bezier from <paramref name="y0"/> to <paramref name="floor"/> peaks at <paramref name="peak"/> (pure), m.</summary>
        internal static double ReentryControlForPeak(double y0, double floor, double peak)
        {
            return peak + Math.Sqrt(Math.Max(0.0, (peak - y0) * (peak - floor)));
        }

        /// <summary>The top of the quadratic Bezier y0 -> c -> floor (pure), m.</summary>
        internal static double BezierPeak(double y0, double c, double floor)
        {
            if (c <= y0 || c <= floor) return Math.Max(y0, floor);
            return (y0 * floor - c * c) / (y0 + floor - 2.0 * c);
        }

        /// <summary>
        /// A body on its re-entry curve (0.0.23): P(v) = (1-v)² A + 2 (1-v) v C + v² B from where it was let go to the
        /// aim at its ground level, advanced by its own length, the nose along dP/dv. A live warhead starts at exactly its
        /// release speed and eases on a C1 smoothstep over v 0.12-0.85 onto its Profile.CruiseSpeed, 1.78-1.832 km/s
        /// (~6,500 km/h), which it holds to the impact (0.0.25); a decoy (and the empty PBV) is dragged down in the thick air.
        /// </summary>
        private void Reenter(float dt, Vector3 goal)
        {
            double floor = Math.Max(0.0, goal.y);
            // C1 from the release speed (v 0.12) to its own (v 0.85, exactly, and held to the impact)
            float ramp = arcV >= ReentryAccelTo ? 1f : Smooth(((float)arcV - ReentryAccelFrom) / (ReentryAccelTo - ReentryAccelFrom));
            float baseSpeed = reentryFrom + (reentryTo - reentryFrom) * ramp;
            Speed = baseSpeed;
            if (Decoy) DecoyDrag(dt, baseSpeed);
            double step = Speed * (double)dt;
            double dv = step / Math.Max(1.0, ReentryRate(goal, floor, arcV));
            dv = step / Math.Max(1.0, ReentryRate(goal, floor, Math.Min(1.0, arcV + .5 * dv)));
            arcV = Math.Min(1.0, arcV + dv);
            double v = arcV, a = 1.0 - v;
            X = a * a * arcX + 2.0 * a * v * ctrlX + v * v * goal.x;
            Y = a * a * arcY + 2.0 * a * v * ctrlY + v * v * floor;
            Z = a * a * arcZ + 2.0 * a * v * ctrlZ + v * v * goal.z;
            LoftProgress = (float)v;
            float wantYaw, wantPitch, oldYaw = YawDeg, oldPitch = PitchDeg;
            Angles(2.0 * a * (ctrlX - arcX) + 2.0 * v * (goal.x - ctrlX), 2.0 * a * (ctrlY - arcY) + 2.0 * v * (floor - ctrlY),
                2.0 * a * (ctrlZ - arcZ) + 2.0 * v * (goal.z - ctrlZ), YawDeg, out wantYaw, out wantPitch);
            YawDeg = wantYaw;
            PitchDeg = wantPitch;
            YawRateNow = DeltaAngle(oldYaw, YawDeg) / dt;
            PitchRateNow = (PitchDeg - oldPitch) / dt;
            BankDeg = 0f;
            drift = Vector3.zero;
            if ((v >= 1.0 || Y <= floor) && !Impacted)
            {
                Impacted = ImpactedNow = true;
                Y = floor;
            }
        }

        /// <summary>|dP/dv| of the re-entry curve at <paramref name="v"/>, m per unit v.</summary>
        private double ReentryRate(Vector3 goal, double floor, double v)
        {
            double a = 1.0 - v;
            double tx = 2.0 * a * (ctrlX - arcX) + 2.0 * v * (goal.x - ctrlX);
            double ty = 2.0 * a * (ctrlY - arcY) + 2.0 * v * (floor - ctrlY);
            double tz = 2.0 * a * (ctrlZ - arcZ) + 2.0 * v * (goal.z - ctrlZ);
            return Math.Sqrt(tx * tx + ty * ty + tz * tz);
        }

        /// <summary>
        /// The air takes a decoy's speed: a light SLB-36/E towards <see cref="StrategicTrajectory.DecoyAtmosphericSpeed"/>
        /// below 14 km, the empty PBV towards <see cref="StrategicTrajectory.PbvAtmosphericSpeed"/> below 18 km, at
        /// <see cref="DecoyDecelMps2"/> at most.
        /// </summary>
        private void DecoyDrag(float dt, float baseSpeed)
        {
            float want = PbvDecoy ? StrategicTrajectory.PbvAtmosphericSpeed((float)Y, baseSpeed) : StrategicTrajectory.DecoyAtmosphericSpeed((float)Y, baseSpeed);
            if (decoyCap <= 0f) decoyCap = Mathf.Max(want, Speed);
            if (want >= decoyCap) decoyCap = want;
            else decoyCap = Mathf.MoveTowards(decoyCap, want, DecoyDecelMps2 * dt);
            if (Speed > decoyCap) Speed = decoyCap;
        }
    }
}
