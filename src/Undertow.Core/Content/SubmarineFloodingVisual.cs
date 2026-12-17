using System;
using System.Collections.Generic;
using Undertow.Platform;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>
    /// What flooding looks like from outside (Core 0.0.26, docs/SPEC.md 15.3): three hull-mounted leak bubble plumes (bow,
    /// midships, stern) driven by each compartment's breach and water, port and starboard ballast-vent air curtains while the
    /// HPA blow has air, and a world-space sea-surface patch above the boat - a dark drifting oil slick and a foaming bubble
    /// boil - that a moving, leaking boat drags out into a trail ASW aircraft and ships can see. The surface holder is never
    /// parented to the boat (its roll and pitch cannot tilt it, HideDonorLook never touches it) and is destroyed with it.
    /// All emitters come from StoreWake.Emitter, so they use the embedded Undertow.Refit atlases and are made lazily on the
    /// first frame that needs them. ComputeVisualIntensities is the pure part the offline checks fly.
    /// </summary>
    public sealed class SubmarineFloodingVisual : MonoBehaviour
    {
        internal const float LeakRatePerSec = 26f;
        internal const float VentRatePerSec = 55f;
        internal const float OilRatePerSec = 5f;
        internal const float BoilRatePerSec = 14f;
        /// <summary>Depth from which the surface boil starts to fade out (the bubbles disperse on the long way up).</summary>
        internal const float BoilFadeStartM = 240f;
        internal const float BoilFadeSpanM = 160f;

        private SubmarinePlatform boat;
        private readonly ParticleSystem[] leaks = new ParticleSystem[3];
        private readonly List<ParticleSystem> vents = new List<ParticleSystem>();
        private GameObject surfaceHolder;
        private ParticleSystem oil, boil;
        private bool hullBuilt;

        internal void Bind(SubmarinePlatform platform)
        {
            boat = platform;
        }

        /// <summary>
        /// The visual drive of the flooding cues, each 0..1 (pure, no Unity native calls). Leak bubbles need the boat under
        /// water; the oil slick needs an open breach or more than 10 % hull damage; the surface boil follows the strongest
        /// leak or the blow and fades out below 240 m; the blow vents run while the HPA blow is active below the surface.
        /// </summary>
        internal static void ComputeVisualIntensities(bool alive, float depthM, float surfacedDraftM,
            float bowBreach, float bowWater, float midBreach, float midWater, float sternBreach, float sternWater,
            float hullDamageFraction, bool blowActive, float blowAirFraction,
            out float bowBubble, out float midBubble, out float sternBubble,
            out float oilSlick, out float surfaceBoil, out float blowVent)
        {
            bowBubble = midBubble = sternBubble = oilSlick = surfaceBoil = blowVent = 0f;
            if (!alive) return;
            float submerged = depthM > .5f ? 1f : 0f;
            bowBubble = submerged * LeakBubble(bowBreach, bowWater);
            midBubble = submerged * LeakBubble(midBreach, midWater);
            sternBubble = submerged * LeakBubble(sternBreach, sternWater);
            float maxBreach = Math.Max(Clamp01(bowBreach), Math.Max(Clamp01(midBreach), Clamp01(sternBreach)));
            oilSlick = Clamp01(Math.Max(maxBreach * 1.1f, (hullDamageFraction - .10f) * 1.4f));
            blowVent = blowActive && depthM > surfacedDraftM - 1f ? Clamp01(blowAirFraction / .12f) : 0f;
            float maxBubble = Math.Max(bowBubble, Math.Max(midBubble, sternBubble));
            float fade = Clamp01(1f - (depthM - BoilFadeStartM) / BoilFadeSpanM);
            surfaceBoil = Clamp01(Math.Max(maxBubble * .85f, blowVent * 1.1f)) * fade;
        }

        private static float LeakBubble(float breach, float water)
        {
            return Clamp01(Clamp01(breach) * 1.15f + (water > .08f ? water * .35f : 0f));
        }

        private static float Clamp01(float v)
        {
            if (!(v > 0f)) return 0f;
            return v > 1f ? 1f : v;
        }

        private void LateUpdate()
        {
            if (!boat || boat.Spec == null || !boat.HasDepth || boat.Flooding == null) { Quiet(); return; }
            SubmarineFlooding f = boat.Flooding;
            bool alive = boat.isActiveAndEnabled && boat.Ship && !boat.Ship.disabled;
            float bow, mid, stern, slick, foam, vent;
            ComputeVisualIntensities(alive, boat.Depth, boat.SurfacedDraft,
                f.Compartments[0].Breach, f.Compartments[0].Water, f.Compartments[1].Breach, f.Compartments[1].Water,
                f.Compartments[2].Breach, f.Compartments[2].Water, f.HullDamageFraction, boat.EmergencyBlow && f.BlowActive,
                f.BlowAirFraction, out bow, out mid, out stern, out slick, out foam, out vent);

            if (!hullBuilt && (bow > 0f || mid > 0f || stern > 0f || vent > 0f)) BuildHull();
            SetRate(leaks[0], bow * LeakRatePerSec, 3.5f, 6.5f);
            SetRate(leaks[1], mid * LeakRatePerSec * 1.2f, 3.5f, 6.5f);
            SetRate(leaks[2], stern * LeakRatePerSec, 3.5f, 6.5f);
            for (int i = 0; i < vents.Count; i++)
                SetRate(vents[i], vent * VentRatePerSec * (i < 2 ? 1f : .8f), 2.4f, 4.2f);

            bool wet = (slick > 0f || foam > 0f) && OrdnanceEffects.OverWater(boat.transform.position);
            if (!surfaceHolder && wet) BuildSurface();
            if (surfaceHolder)
            {
                if (Datum.origin) PlaceSurface(.12f);
                else
                {
                    Vector3 p = boat.transform.position;
                    surfaceHolder.transform.SetPositionAndRotation(new Vector3(p.x, .12f, p.z), Quaternion.identity);
                }
                SetRate(oil, wet ? slick * OilRatePerSec : 0f);
                SetRate(boil, wet ? foam * BoilRatePerSec : 0f);
            }
        }

        private void BuildHull()
        {
            hullBuilt = true;
            SubmarineSpec spec = boat.Spec;
            float length = Mathf.Clamp(spec.LengthM, 20f, 220f);
            float topY = Mathf.Clamp(spec.HeightM * .5f, 1f, 9f);
            float halfBeam = Mathf.Clamp(spec.BeamM * .5f, 1f, 9f);
            float[] z = { .34f * length, 0f, -.34f * length };
            for (int i = 0; i < 3; i++)
            {
                ParticleSystem ps = StoreWake.Emitter(transform, "bubbles", new Vector3(0f, topY * .4f, z[i]), .7f, 6.5f, 0f);
                if (!ps) continue;
                ps.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);      // the cone opens upward
                var main = ps.main;
                OrdnanceEffects.UseSeaFrame(ps);
                main.startLifetime = new ParticleSystem.MinMaxCurve(3.5f, 6.5f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(.8f, 2.2f);
                main.startSize = new ParticleSystem.MinMaxCurve(.35f, 1.1f);
                main.gravityModifier = -.32f;
                main.maxParticles = 220;
                var shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.radius = Mathf.Clamp(halfBeam * .45f, .4f, 2.5f);
                shape.angle = 18f;
                leaks[i] = ps;
            }
            // two pairs of ballast vents, port and starboard, fore and aft of midships
            string[] atlas = { "cavity", "prop_bubbles" };
            float[] vz = { .14f * length, -.14f * length };
            for (int pair = 0; pair < 2; pair++)
                for (int side = -1; side <= 1; side += 2)
                {
                    ParticleSystem ps = StoreWake.Emitter(transform, atlas[pair], new Vector3(side * halfBeam, topY * .2f, vz[pair]), 2.2f, 4f, 0f);
                    if (!ps) continue;
                    ps.transform.localRotation = Quaternion.LookRotation(new Vector3(side, 1.3f, 0f));   // outward and up
                    var main = ps.main;
                    OrdnanceEffects.UseSeaFrame(ps);
                    main.startLifetime = new ParticleSystem.MinMaxCurve(2.4f, 4.2f);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 9f);
                    main.startSize = new ParticleSystem.MinMaxCurve(1.4f, 3.2f);
                    main.gravityModifier = -.55f;
                    main.maxParticles = 260;
                    var shape = ps.shape;
                    shape.shapeType = ParticleSystemShapeType.Cone;
                    shape.radius = .6f;
                    shape.angle = 24f;
                    vents.Add(ps);
                }
        }

        private void PlaceSurface(float clearance)
        {
            Transform holder = surfaceHolder.transform;
            Transform origin = Datum.origin;
            if (holder.parent != origin)
            {
                holder.SetParent(origin, false);
                if (oil) OrdnanceEffects.UseSeaFrame(oil);
                if (boil) OrdnanceEffects.UseSeaFrame(boil);
            }
            Vector3 p = boat.transform.position;
            Vector3 localP = origin ? origin.InverseTransformPoint(p) : p;
            holder.localPosition = new Vector3(localP.x, clearance, localP.z);
        }

        private void BuildSurface()
        {
            surfaceHolder = new GameObject("UT_SubFloodSurface");
            PlaceSurface(.12f);

            oil = StoreWake.Emitter(surfaceHolder.transform, "missile_smoke", Vector3.zero, 5.5f, 22f, 0f);
            if (oil)
            {
                OrdnanceEffects.UseSeaFrame(oil);
                var main = oil.main;
                main.startLifetime = new ParticleSystem.MinMaxCurve(16f, 22f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(.05f, .25f);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.2832f);
                main.gravityModifier = 0f;
                main.startColor = new Color(.05f, .06f, .08f, .62f);
                main.maxParticles = 200;
                FlatCircle(oil, 5.5f);
                var size = oil.sizeOverLifetime;
                size.enabled = true;
                size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, .7f, 1f, 1.8f));
                var fade = oil.colorOverLifetime;
                fade.enabled = true;
                var gradient = new Gradient();
                gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .12f), new GradientAlphaKey(.85f, .6f), new GradientAlphaKey(0f, 1f) });
                fade.color = gradient;
                // the slick lies on the water
                var renderer = oil.GetComponent<ParticleSystemRenderer>();
                if (renderer) renderer.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
            }

            boil = StoreWake.Emitter(surfaceHolder.transform, "water_splash", Vector3.zero, 2.8f, 3.2f, 0f);
            if (boil)
            {
                OrdnanceEffects.UseSeaFrame(boil);
                var main = boil.main;
                main.startLifetime = new ParticleSystem.MinMaxCurve(2.1f, 3.2f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(.2f, .9f);
                main.gravityModifier = .15f;
                main.startColor = new Color(.84f, .94f, .98f, .72f);
                main.maxParticles = 120;
                FlatCircle(boil, 4.5f);
            }
        }

        /// <summary>A horizontal disc on the sea surface (the circle shape lies in its local XY plane).</summary>
        private static void FlatCircle(ParticleSystem ps, float radius)
        {
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = radius;
            shape.radiusThickness = 1f;
            shape.rotation = new Vector3(90f, 0f, 0f);
        }

        private static void SetRate(ParticleSystem ps, float rate, float min = 0f, float max = 0f)
        {
            if (!ps) return;
            if (max > 0f)
            {
                var main = ps.main;
                if (main.customSimulationSpace != Datum.origin) OrdnanceEffects.UseSeaFrame(ps);
                float life = OrdnanceEffects.SubmergedLifetime(ps.transform.position, ps.shape.radius,
                    main.startSize.constantMax, main.startSpeed.constantMax, main.gravityModifier.constant, max);
                if (life > 0f) main.startLifetime = new ParticleSystem.MinMaxCurve(Mathf.Min(min, life * .7f), life);
                else rate = 0f;
            }
            var emission = ps.emission;
            emission.rateOverTime = rate;
            if (rate > 0f && !ps.isPlaying) ps.Play(false);
            else if (rate <= 0f && ps.isPlaying) ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }

        private void Quiet()
        {
            for (int i = 0; i < leaks.Length; i++) SetRate(leaks[i], 0f);
            for (int i = 0; i < vents.Count; i++) SetRate(vents[i], 0f);
            SetRate(oil, 0f);
            SetRate(boil, 0f);
        }

        private void OnDisable()
        {
            Quiet();
        }

        private void OnDestroy()
        {
            if (surfaceHolder) Destroy(surfaceHolder);
            surfaceHolder = null;
        }
    }
}
