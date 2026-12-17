using System;
using UnityEngine;

namespace Undertow.Platform
{
    /// <summary>The three pressure-hull compartments the flooding model tracks.</summary>
    public enum FloodCompartmentId
    {
        Bow = 0,
        Midships = 1,
        Stern = 2
    }

    /// <summary>How hard the bilge / drain pumps run: Silent keeps them off, Boost is loud and costs battery.</summary>
    public enum DamageControlPumpMode
    {
        Silent = 0,
        Auto = 1,
        Boost = 2
    }

    /// <summary>One watertight compartment of the pressure hull.</summary>
    public class FloodCompartmentState
    {
        public FloodCompartmentId Id;
        /// <summary>Share of the boat's floodable volume, the three sum to 1.</summary>
        public float CapacityWeight;
        /// <summary>Lever arm along the hull as a fraction of the length, bow positive.</summary>
        public float MomentArmFraction;
        /// <summary>1 intact .. 0 wrecked.</summary>
        public float HealthFraction = 1f;
        /// <summary>Active hull opening, 0..1.</summary>
        public float Breach;
        /// <summary>Flood fill of the compartment, 0..1.</summary>
        public float Water;
        /// <summary>The section was shot away or its hit points fell to 2 % or less.</summary>
        public bool Destroyed;
        /// <summary>Ingress minus dewatering in the last step, fill fraction per second.</summary>
        public float NetRatePerSec;
    }

    /// <summary>
    /// Compartment flooding of one submarine (Core 0.0.26): breaches let water in at a rate that grows with the square
    /// root of the depth; pumps, a compressed-air blow and the crew shoring the breach fight it. The water is weight the
    /// depth loop has to carry and a trim moment when it sits in the ends; the HPA air bank gives a limited emergency
    /// reserve. Pure arithmetic (System.Math / Mathf only), so the offline checks can fly it without Unity.
    /// </summary>
    public class SubmarineFlooding
    {
        public const float RefPressureDepthM = 60f;
        public const float SurfacePressureFactor = 0.12f;
        public const float BaseIngressPerSec = 0.032f;
        public const float OverDepthWeepPerSec = 0.012f;
        public const float PumpRateSilent = 0f;
        public const float PumpRateAuto = 0.011f;
        public const float PumpRateBoost = 0.024f;
        public const float PumpNoiseAutoDb = 6f;
        public const float PumpNoiseBoostDb = 14f;
        public const float BoostBatteryDrainPctPerMin = 2.5f;
        public const float BlowDewaterPerSec = 0.018f;
        public const float BlowDrainSeconds = 28f;
        public const float BlowRechargeSeconds = 55f;
        public const float BlowReserveLiftRatio = 0.26f;
        public const float FloodWeightMultiplier = 2.0f;
        public const float TrimTorqueCoeff = 0.028f;
        public const float ShoreBasePerSec = 0.010f;
        public const float FocusShoreMultiplier = 1.6f;
        public const float NonFocusShoreMultiplier = 0.7f;
        public const float FocusPumpMultiplier = 1.5f;
        public const float NonFocusPumpMultiplier = 0.7f;
        public const float DestroyedBreachFloor = 0.35f;
        public const float WorkingDepthDamageFloor = 0.58f;

        /// <summary>Breach opened per unit of health lost.</summary>
        internal const float BreachPerHealthLost = 1.6f;
        /// <summary>A section at or below this health is counted as destroyed.</summary>
        internal const float DestroyedHealth = 0.02f;
        /// <summary>Breach a section that has been shot away opens at least.</summary>
        internal const float DestroyedBreach = 0.90f;
        /// <summary>The air bank counts as empty below this.</summary>
        internal const float BlowEmptyFraction = 0.005f;
        /// <summary>Air bank fraction below which the blow loses authority.</summary>
        internal const float BlowAuthorityFraction = 0.12f;
        /// <summary>Total flood fraction that counts as an emergency on its own.</summary>
        internal const float EmergencyFloodFraction = 0.06f;
        /// <summary>The emergency stays raised this long after its cause is gone (the broach of a flooding boat).</summary>
        internal const float EmergencyLatchSeconds = 8f;

        public readonly FloodCompartmentState[] Compartments = new FloodCompartmentState[3];
        public DamageControlPumpMode PumpMode = DamageControlPumpMode.Auto;
        /// <summary>-1 = the crew go where it is worst, 0 bow, 1 midships, 2 stern.</summary>
        public int FocusCompartment = -1;
        /// <summary>HPA air bank, 0..1.</summary>
        public float BlowAirFraction = 1f;

        public bool BlowActive { get; private set; }
        public float TotalFloodFraction { get; private set; }
        public float TotalBreach { get; private set; }
        public float HullDamageFraction { get; private set; }
        public float EffectiveWorkingDepth { get; private set; }
        public float FloodWeightNewtons { get; private set; }
        public float EmergencyBlowReserveNewtons { get; private set; }
        public float EmergencyBlowLiftNewtons { get; private set; }
        /// <summary>Pitch torque from the water in the ends, N m; same sign as DepthKeeper's Torque (negative: bow down).</summary>
        public float FloodTrimTorqueNm { get; private set; }
        /// <summary>1 = full dry reserve, 0 = at the neutral limit, below 0 = going down.</summary>
        public float NetBuoyancyFraction { get; private set; }
        public bool Unrecoverable { get; private set; }
        public bool PumpsActive { get; private set; }
        public float PumpNoiseDb { get; private set; }
        public float ExtraBatteryDrainPctPerMin { get; private set; }
        /// <summary>Capacity-weighted seawater ingress, fill fraction per second.</summary>
        public float TotalIngressRate { get; private set; }
        public bool HasActiveBreach { get; private set; }
        public bool FloodingEmergency { get; private set; }
        public int EffectiveFocusIndex { get; private set; }

        private float emergencyLatch;
        private readonly float[] pumpShare = new float[3];

        public SubmarineFlooding()
        {
            Compartments[0] = new FloodCompartmentState { Id = FloodCompartmentId.Bow, CapacityWeight = 0.28f, MomentArmFraction = 0.34f };
            Compartments[1] = new FloodCompartmentState { Id = FloodCompartmentId.Midships, CapacityWeight = 0.44f, MomentArmFraction = 0f };
            Compartments[2] = new FloodCompartmentState { Id = FloodCompartmentId.Stern, CapacityWeight = 0.28f, MomentArmFraction = -0.34f };
            EffectiveFocusIndex = 1;
            NetBuoyancyFraction = 1f;
        }

        public FloodCompartmentState this[FloodCompartmentId id]
        {
            get { return Compartments[(int)id]; }
        }

        // ---- pure helpers

        /// <summary>Ingress pressure factor: a surface floor, then the square root of the head over 60 m.</summary>
        public static float HydrostaticFactor(float depthM, float surfacedDraftM)
        {
            if (depthM <= surfacedDraftM + 0.8f) return SurfacePressureFactor;
            float head = Mathf.Max(0f, depthM - 1.5f);
            return Mathf.Max(SurfacePressureFactor, (float)Math.Sqrt(head / RefPressureDepthM));
        }

        /// <summary>Pumps deliver less the more sea pressure they work against.</summary>
        public static float PumpBackPressureFactor(float depthM)
        {
            return 1f / (1f + Mathf.Max(0f, depthM) / 180f);
        }

        /// <summary>A damaged hull is rated shallower: down to 58 % of the working depth when wrecked.</summary>
        public static float ComputeEffectiveWorkingDepth(float workingDepthM, float hullDamageFraction)
        {
            float d = Mathf.Clamp01(hullDamageFraction);
            return workingDepthM * (1f - (1f - WorkingDepthDamageFloor) * d);
        }

        public static float PumpRateFor(DamageControlPumpMode mode)
        {
            switch (mode)
            {
                case DamageControlPumpMode.Auto: return PumpRateAuto;
                case DamageControlPumpMode.Boost: return PumpRateBoost;
                default: return PumpRateSilent;
            }
        }

        public static float ShoreModeFactor(DamageControlPumpMode mode)
        {
            switch (mode)
            {
                case DamageControlPumpMode.Silent: return 0.7f;
                case DamageControlPumpMode.Boost: return 1.5f;
                default: return 1f;
            }
        }

        // ---- damage input

        /// <summary>Health of a compartment's hull section; a drop opens a breach, a lost section a big one.</summary>
        public void ApplyCompartmentHealth(FloodCompartmentId id, float healthFraction, bool destroyed)
        {
            int i = (int)id;
            if (i < 0 || i >= Compartments.Length) return;
            FloodCompartmentState c = Compartments[i];
            float h = Mathf.Clamp01(healthFraction);
            float prev = c.HealthFraction;
            if (h < prev) c.Breach = Mathf.Clamp01(c.Breach + (prev - h) * BreachPerHealthLost);
            c.HealthFraction = h;
            if (destroyed || h <= DestroyedHealth)
            {
                c.Destroyed = true;
                c.Breach = Mathf.Max(c.Breach, DestroyedBreach);
            }
        }

        /// <summary>Opens a breach directly (tests, scripted damage), optionally with water already in.</summary>
        public void InflictBreach(FloodCompartmentId id, float breachDelta, float initialWater = 0f)
        {
            int i = (int)id;
            if (i < 0 || i >= Compartments.Length) return;
            FloodCompartmentState c = Compartments[i];
            c.Breach = Mathf.Clamp01(c.Breach + Mathf.Max(0f, breachDelta));
            c.Water = Mathf.Clamp01(Mathf.Max(c.Water, initialWater));
        }

        public void CyclePumpMode()
        {
            switch (PumpMode)
            {
                case DamageControlPumpMode.Auto: PumpMode = DamageControlPumpMode.Boost; break;
                case DamageControlPumpMode.Boost: PumpMode = DamageControlPumpMode.Silent; break;
                default: PumpMode = DamageControlPumpMode.Auto; break;
            }
        }

        public void CycleFocusCompartment()
        {
            FocusCompartment = FocusCompartment >= 2 || FocusCompartment < -1 ? -1 : FocusCompartment + 1;
        }

        // ---- the tick

        /// <param name="neutralBuoyancyN">the hull's reserve buoyancy (HullModel.Neutral), N</param>
        /// <param name="hullWeightN">the boat's weight, N</param>
        public void Step(float dt, float depthM, float surfacedDraftM, float workingDepthM, float crushDepthM, bool emergencyBlowOrdered,
                         bool airAvailable, float neutralBuoyancyN, float hullWeightN, float lengthM)
        {
            if (!(dt > 0f)) dt = 0f;

            // 1. hull damage and the depth it is still rated for
            float damage = 0f;
            for (int i = 0; i < 3; i++) damage += Compartments[i].CapacityWeight * (1f - Compartments[i].HealthFraction);
            HullDamageFraction = Mathf.Clamp01(damage);
            EffectiveWorkingDepth = ComputeEffectiveWorkingDepth(workingDepthM, HullDamageFraction);

            // 2. HPA air bank
            BlowActive = emergencyBlowOrdered && BlowAirFraction > BlowEmptyFraction;
            if (BlowActive && depthM > surfacedDraftM + 1.2f)
                BlowAirFraction = Mathf.Max(0f, BlowAirFraction - dt / BlowDrainSeconds);
            else if (!emergencyBlowOrdered && airAvailable)
                BlowAirFraction = Mathf.Min(1f, BlowAirFraction + dt / BlowRechargeSeconds);
            BlowActive = emergencyBlowOrdered && BlowAirFraction > BlowEmptyFraction;
            float airFactor = BlowActive ? Mathf.Clamp01(BlowAirFraction / BlowAuthorityFraction) : 0f;

            // 3. below the (damaged) working depth the seams weep
            if (depthM > EffectiveWorkingDepth)
            {
                float excess = Mathf.Clamp01((depthM - EffectiveWorkingDepth) / Mathf.Max(1f, crushDepthM - EffectiveWorkingDepth));
                float weep = OverDepthWeepPerSec * excess * dt;
                for (int i = 0; i < 3; i++)
                    Compartments[i].Breach = Mathf.Clamp01(Compartments[i].Breach + weep * (i == 1 ? 1f : 0.7f));
            }

            // 4. where the damage control party works
            if (FocusCompartment >= 0 && FocusCompartment < 3) EffectiveFocusIndex = FocusCompartment;
            else
            {
                int best = 1;
                float bestScore = 1e-6f;
                for (int i = 0; i < 3; i++)
                {
                    float score = Compartments[i].Breach * 1.4f + Compartments[i].Water;
                    if (score > bestScore) { bestScore = score; best = i; }
                }
                EffectiveFocusIndex = best;
            }

            // 5. sea pressure on the breaches and against the pumps
            float pressure = HydrostaticFactor(depthM, surfacedDraftM);
            float backPressure = PumpBackPressureFactor(depthM);

            // 6. pump flow, shared by the flooded compartments (the focus gets the larger share)
            float pumpBase = PumpRateFor(PumpMode);
            int flooded = 0;
            float weightSum = 0f;
            for (int i = 0; i < 3; i++)
            {
                pumpShare[i] = 0f;
                if (Compartments[i].Water > 0.001f || Compartments[i].Breach > 0.001f)
                {
                    flooded++;
                    pumpShare[i] = i == EffectiveFocusIndex ? FocusPumpMultiplier : NonFocusPumpMultiplier;
                    weightSum += pumpShare[i];
                }
            }
            for (int i = 0; i < 3; i++)
            {
                if (pumpShare[i] <= 0f) continue;
                if (flooded == 1) pumpShare[i] = pumpBase * (i == EffectiveFocusIndex ? 1.25f : 1f);
                else pumpShare[i] = pumpBase * pumpShare[i] / weightSum;
                pumpShare[i] *= backPressure;
            }
            float blowDewater = BlowActive ? BlowDewaterPerSec * airFactor * (1f / (1f + Mathf.Max(0f, depthM) / 240f)) : 0f;

            // 7. the crew shore the breaches (a lost section can only be closed down to its floor)
            float shoreBase = ShoreBasePerSec * ShoreModeFactor(PumpMode) / (1f + 0.5f * pressure);
            for (int i = 0; i < 3; i++)
            {
                FloodCompartmentState c = Compartments[i];
                float floor = c.Destroyed ? DestroyedBreachFloor : 0f;
                if (c.Breach <= floor) continue;
                float shore = shoreBase * (i == EffectiveFocusIndex ? FocusShoreMultiplier : NonFocusShoreMultiplier);
                c.Breach = Mathf.Max(floor, c.Breach - shore * dt);
            }

            // 8. water in, water out
            bool pumped = false;
            float ingressSum = 0f;
            for (int i = 0; i < 3; i++)
            {
                FloodCompartmentState c = Compartments[i];
                float ingress = c.Breach * BaseIngressPerSec * pressure;
                float dewater = pumpShare[i] + (c.Water > 0.001f || ingress > 0f ? blowDewater : 0f);
                // nothing to pump out beyond what is in the compartment or coming in this step
                if (dt > 0f) dewater = Mathf.Min(dewater, ingress + c.Water / dt);
                c.NetRatePerSec = ingress - dewater;
                c.Water = Mathf.Clamp01(c.Water + c.NetRatePerSec * dt);
                if (pumpShare[i] > 0f && (c.Water > 0.001f || ingress > 0.001f)) pumped = true;
                ingressSum += c.CapacityWeight * ingress;
            }
            PumpsActive = PumpMode != DamageControlPumpMode.Silent && pumped;

            // 9. totals
            float flood = 0f, breach = 0f;
            for (int i = 0; i < 3; i++)
            {
                flood += Compartments[i].CapacityWeight * Compartments[i].Water;
                breach += Compartments[i].CapacityWeight * Compartments[i].Breach;
            }
            TotalFloodFraction = flood;
            TotalBreach = breach;
            TotalIngressRate = ingressSum;
            HasActiveBreach = TotalBreach > 0.01f;
            PumpNoiseDb = !PumpsActive ? 0f : PumpMode == DamageControlPumpMode.Boost ? PumpNoiseBoostDb : PumpMode == DamageControlPumpMode.Auto ? PumpNoiseAutoDb : 0f;
            ExtraBatteryDrainPctPerMin = PumpsActive && PumpMode == DamageControlPumpMode.Boost ? BoostBatteryDrainPctPerMin : 0f;

            // 10. forces and what is left of the reserve buoyancy
            float reserveScale = Mathf.Max(neutralBuoyancyN, hullWeightN * 0.12f);
            FloodWeightNewtons = FloodWeightMultiplier * TotalFloodFraction * reserveScale;
            EmergencyBlowReserveNewtons = BlowReserveLiftRatio * reserveScale * airFactor;
            float surfaceTaper = Mathf.Clamp01((depthM - surfacedDraftM + 1.5f) / 3.5f);
            EmergencyBlowLiftNewtons = EmergencyBlowReserveNewtons * surfaceTaper;
            FloodTrimTorqueNm = TrimTorqueCoeff * hullWeightN * lengthM * (Compartments[2].Water - Compartments[0].Water);
            NetBuoyancyFraction = reserveScale > 1f ? (reserveScale - FloodWeightNewtons + EmergencyBlowReserveNewtons) / reserveScale : 0f;
            Unrecoverable = FloodWeightNewtons > reserveScale + EmergencyBlowReserveNewtons + 1f;

            bool emergency = TotalFloodFraction >= EmergencyFloodFraction || (HasActiveBreach && TotalIngressRate > 0.001f);
            emergencyLatch = emergency ? EmergencyLatchSeconds : Mathf.Max(0f, emergencyLatch - dt);
            FloodingEmergency = emergency || emergencyLatch > 0f;
        }
    }
}
