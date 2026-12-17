using UnityEngine;

namespace Undertow.Platform
{
    /// <summary>The engine order telegraph (design 14.9: seven orders, as in Sea Power).</summary>
    public enum Telegraph
    {
        BackFull = 0,
        Stop = 1,
        AheadOneThird = 2,
        AheadTwoThirds = 3,
        AheadStandard = 4,
        AheadFull = 5,
        AheadFlank = 6
    }

    /// <summary>
    /// Propulsion and energy of one boat (design 10.1). A conventional boat runs on its battery under water:
    ///   drain per minute = 0.4 % + k * v^3 %, k = 0.00195, v in knots
    /// which gives about 190 min at 4 knots, 70 min at 8, 26 min at 12 and 6 min at 20 (the real endurance, compressed
    /// to about 1/35 so that it matters within one mission). The diesels recharge it on the surface or through the
    /// snorkel at periscope depth; AIP, where fitted, covers the consumption of 4 knots for as long as its fuel lasts.
    /// A nuclear boat has no battery to watch.
    /// </summary>
    public class PowerPlant
    {
        private readonly SubmarineSpec spec;
        internal float EnduranceMultiplier = 1f;

        /// <summary>Charge of the battery, 0..1.</summary>
        public float Battery = 1f;
        /// <summary>AIP fuel left, minutes.</summary>
        public float AipMinutes;
        /// <summary>The crew may use the AIP plant (it then runs whenever the boat is on battery).</summary>
        public bool AipAllowed = true;

        public bool DieselRunning { get; private set; }
        public bool AipRunning { get; private set; }
        /// <summary>Net change of the battery right now, % per minute (negative = draining).</summary>
        public float NetPercentPerMinute { get; private set; }
        /// <summary>Fastest speed the plant can hold right now, knots.</summary>
        public float AvailableKnots { get; private set; }

        public PowerPlant(SubmarineSpec spec)
        {
            this.spec = spec;
            AipMinutes = spec.AipMinutes;
            AvailableKnots = spec.MaxSubmergedKnots;
        }

        /// <summary>Speed an engine order stands for, knots (negative: astern).</summary>
        public static float OrderedKnots(SubmarineSpec spec, Telegraph order)
        {
            float max = spec.MaxSubmergedKnots;
            switch (order)
            {
                case Telegraph.BackFull: return -0.3f * max;
                case Telegraph.AheadOneThird: return 0.2f * max;
                case Telegraph.AheadTwoThirds: return 0.4f * max;
                case Telegraph.AheadStandard: return 0.6f * max;
                case Telegraph.AheadFull: return 0.8f * max;
                case Telegraph.AheadFlank: return max;
                default: return 0f;
            }
        }

        /// <summary>
        /// The throttle for an engine order, -1..1, cut back to what the plant can deliver. Drag grows with the square
        /// of the speed, so the thrust share for a speed is (speed / top speed)^2.
        /// </summary>
        public float ThrottleFor(Telegraph order)
        {
            return ThrottleFor(order, float.PositiveInfinity);
        }

        /// <param name="speedLimitKnots">a cap from the running orders (silent running, avoid cavitation)</param>
        public float ThrottleFor(Telegraph order, float speedLimitKnots)
        {
            float knots = OrderedKnots(spec, order);
            float limit = Mathf.Max(0f, Mathf.Min(AvailableKnots, speedLimitKnots));
            float held = Mathf.Sign(knots) * Mathf.Min(Mathf.Abs(knots), limit);
            float share = held / Mathf.Max(1f, spec.MaxSubmergedKnots);
            return Mathf.Clamp(Mathf.Sign(share) * share * share, -1f, 1f);
        }

        /// <summary>Largest throttle (forward share) the plant can deliver now: applied to whoever steers, the AI included.</summary>
        public float MaxThrottle()
        {
            return MaxThrottle(float.PositiveInfinity);
        }

        public float MaxThrottle(float speedLimitKnots)
        {
            float share = Mathf.Max(0f, Mathf.Min(AvailableKnots, speedLimitKnots)) / Mathf.Max(1f, spec.MaxSubmergedKnots);
            return Mathf.Clamp01(share * share);
        }

        /// <summary>Battery drain at a speed without any help from diesel or AIP, % per minute.</summary>
        public float DrainPercentPerMinute(float knots)
        {
            float v = Mathf.Abs(knots);
            return (spec.BatteryIdleDrain + spec.BatterySpeedDrain * v * v * v) / EnduranceMultiplier;
        }

        /// <param name="knots">speed through the water now</param>
        /// <param name="airAvailable">on the surface, or snorkelling at periscope depth</param>
        public void Tick(float dt, float knots, bool airAvailable)
        {
            Tick(dt, knots, airAvailable, 0f);
        }

        /// <param name="extraDrainPercentPerMinute">other consumers on the battery (boosted damage-control pumps), % per minute</param>
        public void Tick(float dt, float knots, bool airAvailable, float extraDrainPercentPerMinute)
        {
            if (spec.Nuclear)
            {
                Battery = 1f;
                DieselRunning = false;
                AipRunning = false;
                NetPercentPerMinute = 0f;
                AvailableKnots = spec.MaxSubmergedKnots;
                return;
            }
            float drain = DrainPercentPerMinute(knots) + Mathf.Max(0f, extraDrainPercentPerMinute);
            float supply = 0f;
            // the diesels need air; through the snorkel they also need the boat to go slowly
            DieselRunning = airAvailable;
            if (DieselRunning) supply += spec.DieselChargeRate + drain;        // they carry the load and charge on top
            AipRunning = !DieselRunning && AipAllowed && AipMinutes > 0f && Battery < 0.999f;
            if (AipRunning)
            {
                // exactly what creeping at 4 knots takes: the battery holds its charge there, AIP does not charge it
                supply += Mathf.Min(drain, DrainPercentPerMinute(spec.AipKnots));
                AipMinutes = Mathf.Max(0f, AipMinutes - dt / 60f);
            }
            NetPercentPerMinute = supply - drain;
            Battery = Mathf.Clamp01(Battery + NetPercentPerMinute * 0.01f * dt / 60f);
            if (Battery >= 1f && NetPercentPerMinute > 0f) NetPercentPerMinute = 0f;      // full: the diesels just carry the load

            // a flat battery leaves what the diesels or the AIP plant give directly
            if (Battery > 0.001f || DieselRunning) AvailableKnots = spec.MaxSubmergedKnots;
            else if (AipAllowed && AipMinutes > 0f) AvailableKnots = spec.AipKnots;
            else AvailableKnots = 0f;
        }
    }
}
