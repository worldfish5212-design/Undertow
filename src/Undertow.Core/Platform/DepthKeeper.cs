using UnityEngine;

namespace Undertow.Platform
{
    /// <summary>The numbers of the depth and pitch loops. The defaults are the tuning of docs/SPEC.md 6.6.</summary>
    internal struct DepthGains
    {
        /// <summary>1/s: acceleration asked per m/s of sink-rate error.</summary>
        internal float RateGain;
        /// <summary>m/s^2: how hard the approach to the ordered depth is slowed; 1/s: the last metres are closed exponentially.</summary>
        internal float BrakeAccel, ApproachGain;
        /// <summary>Share of the wanted sink rate taken by pitch when under way.</summary>
        internal float PlaneShare;
        internal float BrakeLeadSeconds;
        /// <summary>
        /// The fine control (planes and the small trim tanks) changes its force at least this fast, N/s per kg of
        /// boat. It used to share the main ballast's rate, which starved a hull with little reserve buoyancy:
        /// the Warden's 0.164 m/s^3 put the depth loop 6 to 12 s behind itself.
        /// </summary>
        internal float ControlSlewPerMass;
        /// <summary>The main ballast follows the hull's changing buoyancy at least this fast near the ordered depth or while awash.</summary>
        internal float TrimSlewPerMass;
        /// <summary>Inside so many metres of the ordered depth the trim is allowed that rate.</summary>
        internal float TrimBand;
        internal float PitchStiffness, PitchDamping;
        /// <summary>Inside so many metres of the ordered depth the pitch order fades to level; 0 = never.</summary>
        internal float PitchTaperBand;
        /// <summary>Inside so many metres the heave is damped in proportion to the sink rate; the gain is 1/s at the depth itself.</summary>
        internal float CaptureBand, HeaveDamping;
        /// <summary>
        /// Rising past this many metres above the ordered depth (the periscope depth at most) under a submerged order
        /// is held back: a spring on the distance and a damper on the rate, no more than the cap, m/s^2.
        /// </summary>
        internal float BroachMargin, BroachSpring, BroachDamping, BroachCap;

        internal static DepthGains Current
        {
            get
            {
                return new DepthGains
                {
                    RateGain = .6f, BrakeAccel = .15f, ApproachGain = .2f, PlaneShare = .6f, BrakeLeadSeconds = 2f,
                    ControlSlewPerMass = 1.35f, TrimSlewPerMass = .6f, TrimBand = 8f,
                    PitchStiffness = .85f, PitchDamping = 1.55f, PitchTaperBand = 4f,
                    CaptureBand = 5f, HeaveDamping = .45f,
                    BroachMargin = 1.2f, BroachSpring = .3f, BroachDamping = .9f, BroachCap = .7f
                };
            }
        }

        /// <summary>The loops as they were up to 0.0.16, kept so that a check can show what the new ones changed.</summary>
        internal static DepthGains Before017
        {
            get
            {
                return new DepthGains
                {
                    RateGain = .6f, BrakeAccel = .15f, ApproachGain = .2f, PlaneShare = .6f, BrakeLeadSeconds = 2f,
                    PitchStiffness = .25f, PitchDamping = .9f
                };
            }
        }
    }

    /// <summary>What the boat is doing and has been told, for one step of the loops.</summary>
    internal struct DepthInput
    {
        internal float Dt;
        /// <summary>Keel depth, m; its rate, m/s down; pitch, rad bow up; its rate.</summary>
        internal float Depth, SinkRate, Pitch, PitchRate;
        /// <summary>Speed along the hull, m/s.</summary>
        internal float Forward;
        /// <summary>The depth to hold after the seabed and crush limits (the surfaced draft when the order is the surface).</summary>
        internal float Ordered;
        internal bool WantSurface, Surfaced, EmergencyBlow, CrashDive, DepthLoop, TooDeep;
        /// <summary>Degrees bow up; NaN = the boat trims by itself.</summary>
        internal float OrderedPitch;
        internal float DiveRate, CrashRate, BlowRate;
        internal float Mass, Neutral, Weight, Gravity, VerticalDrag, NegativeBuoyancy;
        internal float PeriscopeDepth, MaxPitchDeg, Length, Inertia;
        /// <summary>The buoyancy the water gives the hull right now, N; how much of the hull is out of the water, 0..1.</summary>
        internal float Buoyancy, Awash;
    }

    internal struct DepthOutput
    {
        /// <summary>Main ballast at the trim point, N down.</summary>
        internal float Trim;
        /// <summary>Fine control at the centre of mass, N down (negative lifts).</summary>
        internal float Control;
        /// <summary>Damping and the hold against broaching, at the centre of mass, N down.</summary>
        internal float Guard;
        /// <summary>About the boat's own right; positive lifts the bow.</summary>
        internal float Torque, TorqueFraction;
        internal float WantedRate, ControlOrder, PitchOrder, BallastFraction;
    }

    /// <summary>
    /// The depth and pitch loops of a submarine (design 10.1 / 18.4), as arithmetic on what they are given: ordered
    /// depth to a wanted sink rate to ballast, and a pitch that flies the boat towards its depth when it has way on.
    /// The platform feeds it the rigid body's state and applies the forces; the offline checks feed it a model hull.
    ///
    /// 0.0.17 (docs/SPEC.md 6.6): the fine control no longer waits for the main ballast's flooding rate, the ballast
    /// follows the buoyancy quickly where that changes (near the surface), the pitch loop is critically damped and
    /// lets go of its angle as the depth is reached, and a boat under a submerged order is damped into its depth and
    /// held back from rising through the surface. None of this touches an emergency blow or an order to surface.
    /// </summary>
    internal sealed class DepthKeeper
    {
        internal DepthGains Gains = DepthGains.Current;
        internal float Trim, Control;
        private float depthInteg, pitchInteg;
        private float lastOrdered = -1f;

        internal DepthOutput Step(ref DepthInput s)
        {
            DepthGains g = Gains;
            DepthOutput o = new DepthOutput();
            float dt = s.Dt;
            if (s.Ordered != lastOrdered)
            {
                lastOrdered = s.Ordered;
                depthInteg = 0f;
            }

            // ---- depth: ordered depth -> wanted sink rate -> ballast
            float e = s.Ordered - s.Depth;
            float wantedRate;
            if (s.EmergencyBlow) wantedRate = -s.BlowRate;      // no braking: the boat broaches
            else
            {
                // deeper than the seabed ahead allows: come up as fast as a crash dive goes down
                float rate = (e > 0f && s.CrashDive) || s.TooDeep ? s.CrashRate : s.DiveRate;
                float remaining = Mathf.Abs(e);
                if (!s.WantSurface && !s.TooDeep && !s.CrashDive)
                {
                    // The tanks and attitude respond over several physics steps. Start braking while still on the
                    // near side of the ordered depth, using the measured keel rate in the direction of the order.
                    float closingRate = Mathf.Max(0f, Mathf.Sign(e) * s.SinkRate);
                    remaining = Mathf.Max(0f, remaining - g.BrakeLeadSeconds * closingRate);
                }
                float approach = Mathf.Min(Mathf.Sqrt(2f * g.BrakeAccel * remaining), g.ApproachGain * remaining);
                wantedRate = Mathf.Sign(e) * Mathf.Min(rate, approach);
            }
            if (!s.DepthLoop) wantedRate = 0f;
            o.WantedRate = wantedRate;

            float trimCmd = 0f, ctlCmd = 0f, guard = 0f;
            bool holding = !s.Surfaced && s.DepthLoop && !s.WantSurface && !s.EmergencyBlow;
            if (!s.Surfaced)
            {
                trimCmd = Mathf.Max(0f, s.Buoyancy - s.Mass * s.Gravity);
                if (s.DepthLoop)
                {
                    if (!s.WantSurface && Mathf.Abs(e) < 2f && Mathf.Abs(s.SinkRate) < 0.1f)
                        depthInteg = Mathf.Clamp(depthInteg + 0.004f * e * dt, -0.05f, 0.05f);
                    float accel = g.RateGain * (wantedRate - s.SinkRate) + s.VerticalDrag * wantedRate * Mathf.Abs(wantedRate) + depthInteg;
                    float maxDown = s.NegativeBuoyancy * s.Gravity;
                    ctlCmd = s.Mass * Mathf.Min(accel, maxDown);
                }
                if (holding)
                {
                    // into the ordered depth: what is left of the heave is taken out in proportion to it
                    float off = Mathf.Abs(e);
                    if (g.CaptureBand > 0f && off < g.CaptureBand)
                        guard -= g.HeaveDamping * s.Mass * s.SinkRate * (1f - off / g.CaptureBand);
                    // and a boat still rising above its depth is held back, softly, before it shows itself
                    float line = Mathf.Min(s.Ordered, s.PeriscopeDepth) - g.BroachMargin;
                    if (g.BroachCap > 0f && s.Depth < line && s.SinkRate < 0f)
                        guard += s.Mass * Mathf.Min(g.BroachCap, g.BroachSpring * (line - s.Depth) + g.BroachDamping * -s.SinkRate);
                }
            }
            else depthInteg = 0f;

            // tanks flood and blow at a finite rate; an emergency blow empties them in a few seconds
            float fill = (s.EmergencyBlow ? s.Neutral / 4f : s.Neutral / 12f) + s.Mass * 0.05f;
            float trimFill = fill;
            if (!s.Surfaced && (Mathf.Abs(e) < g.TrimBand || s.Awash > 0f)) trimFill = Mathf.Max(fill, s.Mass * g.TrimSlewPerMass);
            float ctlFill = Mathf.Max(fill, s.Mass * g.ControlSlewPerMass);
            Trim = Mathf.MoveTowards(Trim, trimCmd, trimFill * dt);
            Control = Mathf.MoveTowards(Control, ctlCmd, ctlFill * dt);
            if (Control < -Trim) Control = -Trim;      // the tanks cannot hold less than nothing
            o.Trim = Trim;
            o.Control = Control;
            o.Guard = guard;
            o.ControlOrder = ctlCmd;
            o.BallastFraction = s.Neutral > 0f ? (Trim + Control) / s.Neutral : 0f;

            // ---- pitch: level on the surface; below it ordered, or chosen so that the boat "flies" towards the ordered
            //      depth when it has way on. The torque also stands for the waterplane stiffness the game's hull lacks.
            float limit = (s.CrashDive || s.EmergencyBlow ? s.MaxPitchDeg : s.MaxPitchDeg * 0.5f) * Mathf.Deg2Rad;
            float pitchCmd;
            if (s.Surfaced) pitchCmd = 0f;
            else if (!float.IsNaN(s.OrderedPitch)) pitchCmd = Mathf.Clamp(s.OrderedPitch, -s.MaxPitchDeg, s.MaxPitchDeg) * Mathf.Deg2Rad;
            else if (s.Forward > 2f && s.DepthLoop)
            {
                pitchCmd = -Mathf.Asin(Mathf.Clamp(g.PlaneShare * wantedRate / Mathf.Max(s.Forward, 3f), -Mathf.Sin(limit), Mathf.Sin(limit)));
                // The last metres belong to the ballast: an angle left on at speed would carry the boat through its depth.
                if (holding && g.PitchTaperBand > 0f)
                {
                    float near = Mathf.Clamp01(Mathf.Abs(e) / g.PitchTaperBand);
                    pitchCmd *= near * near * (3f - 2f * near);
                }
            }
            else pitchCmd = 0f;
            o.PitchOrder = pitchCmd;

            float err = pitchCmd - s.Pitch;
            if (Mathf.Abs(err) < 0.1f) pitchInteg = Mathf.Clamp(pitchInteg + 0.05f * err * dt, -0.05f, 0.05f);
            float maxTorque = 0.03f * s.Weight * s.Length;
            float torque = Mathf.Clamp(s.Inertia * (g.PitchStiffness * err - g.PitchDamping * s.PitchRate + pitchInteg), -maxTorque, maxTorque);
            o.Torque = torque;
            o.TorqueFraction = maxTorque > 0f ? torque / maxTorque : 0f;
            return o;
        }
    }
}
