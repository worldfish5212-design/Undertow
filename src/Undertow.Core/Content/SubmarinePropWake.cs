using System;
using System.Collections.Generic;
using Undertow.Platform;
using UnityEngine;

namespace Undertow.Content
{
    public sealed class SubmarinePropWake : MonoBehaviour
    {
        private SubmarinePlatform boat;
        private readonly List<ParticleSystem> bubbles = new List<ParticleSystem>();
        private readonly List<ParticleSystem> cavities = new List<ParticleSystem>();
        private static readonly System.Reflection.FieldInfo wakeDrivers=HarmonyLib.AccessTools.Field(typeof(Ship),"wakeParticles");
        private static readonly System.Reflection.FieldInfo thrusterSystems=HarmonyLib.AccessTools.Field(typeof(ShipPropulsion),"particles");
        private static readonly System.Array noWake=System.Array.CreateInstance(wakeDrivers.FieldType.GetElementType(),0);
        private static readonly ParticleSystem[] noSpray=new ParticleSystem[0];

        internal static void SilenceDonor(GameObject root)
        {
            var ship=root.GetComponent<Ship>();
            if (ship) wakeDrivers.SetValue(ship,noWake);
            foreach (var drive in root.GetComponentsInChildren<ShipPropulsion>(true)) thrusterSystems.SetValue(drive,noSpray);
            foreach (var effect in root.GetComponentsInChildren<WaterEffect>(true)) effect.enabled=false;
            foreach (var system in root.GetComponentsInChildren<ParticleSystem>(true))
            {
                for (var t=system.transform; t && t!=root.transform; t=t.parent)
                {
                    string name=t.name.ToLowerInvariant();
                    if (!name.Contains("wakefoam") && !name.Contains("bowfoam") &&
                        !name.Contains("bowspray") && !name.StartsWith("stern")) continue;
                    var renderer=system.GetComponent<ParticleSystemRenderer>();
                    if (renderer) renderer.forceRenderingOff=true;
                    var emission=system.emission;
                    emission.enabled=false;
                    var main=system.main;
                    main.playOnAwake=false;
                    if (system.isPlaying || system.particleCount>0)
                        system.Stop(false,ParticleSystemStopBehavior.StopEmittingAndClear);
                    break;
                }
            }
        }

        internal void Bind(SubmarinePlatform owner, ModelParts model)
        {
            boat = owner;
            if (owner.SpecKey==Boss.K99BManifest.Key || !model) return;
            AddRotor(model.Propeller,model.transform.Find("Duct_1") ?? model.transform.Find("Duct"));
            for (int i=0;i<model.MorePropellers.Length;i++)
                AddRotor(model.MorePropellers[i],model.transform.Find("Duct_"+(i+2)));
        }

        /// <summary>
        /// Computes full-nozzle bubble emitter sizing from the propulsor's transverse radius and trailing edge
        /// (docs/SPEC.md 7.2), eliminating tiny detached pinhole wakes on Warden and Maelstrom.
        /// </summary>
        internal static void ComputeEmitterLayout(float transverseRadius, float rearZ, bool shrouded,
            out float emitterRadius, out float minSize, out float maxSize, out float outletZ)
        {
            float r = Mathf.Clamp(transverseRadius, .5f, 4f);
            emitterRadius = r * (shrouded ? .66f : .62f);
            minSize = r * .48f;
            maxSize = r * .92f;
            outletZ = rearZ + (shrouded ? .35f : .15f);
        }

        private bool jets;
        internal void BindJets(Transform model)
        {
            if(jets) return;
            jets=true;
            for(int side=0;side<2;side++)
            {
                var outlet=Boss.K99BSubseaAndPlanes.JetOutlet(side);
                var wash=StoreWake.Emitter(model,"prop_bubbles",outlet,4.5f,3.4f,0);
                ConfigureStream(wash,1.85f,.82f,8,4,8,3.5f,5.5f,2,3.4f,440);
                bubbles.Add(wash);
                var foam=StoreWake.Emitter(model,"cavity",outlet,2.6f,2.4f,0);
                ConfigureStream(foam,1.45f,.85f,6,5,9,1.8f,3.2f,1,2.4f,340);
                cavities.Add(foam);
            }
        }

        private void AddRotor(Transform rotor, Transform duct)
        {
            if (!rotor) return;
            var outlet = transform.InverseTransformPoint(rotor.position);
            float rear = Rear(rotor, outlet.z);
            float radius = RadiusOf(rotor);
            bool shrouded = duct != null;
            if (duct)
            {
                rear = Rear(duct, rear);
                radius = Mathf.Max(radius, RadiusOf(duct));
            }
            float emitterRadius, minSize, maxSize, outletZ;
            ComputeEmitterLayout(radius, rear, shrouded, out emitterRadius, out minSize, out maxSize, out outletZ);
            outlet.z = outletZ;
            var wash = StoreWake.Emitter(transform, "prop_bubbles", outlet, .5f * (minSize + maxSize), 2.8f, 0f);
            ConfigureStream(wash, emitterRadius, .65f, 9f, 3.2f, 6.8f, minSize, maxSize, 2.2f, 3.4f, 280);
            bubbles.Add(wash);
            var cav = StoreWake.Emitter(transform, "cavity", outlet, .45f * (minSize + maxSize), 2.1f, 0f);
            ConfigureStream(cav, emitterRadius * .68f, .70f, 7f, 3.6f, 7.2f, minSize * .9f, maxSize * .92f, 1.5f, 2.4f, 240);
            cavities.Add(cav);
        }

        private static void ConfigureStream(ParticleSystem ps, float radius, float thickness, float angle,
            float speedMin, float speedMax, float sizeMin, float sizeMax, float lifeMin, float lifeMax, int maxParticles)
        {
            if (!ps) return;
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
            main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.2832f);
            main.maxParticles = maxParticles;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.radius = radius;
            shape.radiusThickness = thickness;
            shape.angle = angle;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, .65f, 1f, 1.45f));
        }

        private float RadiusOf(Transform part)
        {
            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
            bool any = false;
            foreach (var filter in part.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!filter.sharedMesh) continue;
                var bounds = filter.sharedMesh.bounds;
                var matrix = transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? bounds.min.x : bounds.max.x,
                        (i & 2) == 0 ? bounds.min.y : bounds.max.y, (i & 4) == 0 ? bounds.min.z : bounds.max.z);
                    var p = matrix.MultiplyPoint3x4(corner);
                    minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
                    minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y);
                    any = true;
                }
            }
            return any ? .5f * Mathf.Max(maxX - minX, maxY - minY) : 1.5f;
        }

        private float Rear(Transform part,float rear)
        {
            foreach (var filter in part.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!filter.sharedMesh) continue;
                var bounds = filter.sharedMesh.bounds;
                var matrix = transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                for (int i=0;i<8;i++)
                {
                    var corner = new Vector3((i&1)==0 ? bounds.min.x : bounds.max.x,
                        (i&2)==0 ? bounds.min.y : bounds.max.y,(i&4)==0 ? bounds.min.z : bounds.max.z);
                    rear = Mathf.Min(rear,matrix.MultiplyPoint3x4(corner).z);
                }
            }
            return rear;
        }

        internal static float JetLife(float depth,float radius,float speed,float limit)
        {
            // Surface froth can intersect the waterline. Keep particle centres under it.
            return OrdnanceEffects.BubbleLife(depth,radius,0,speed*.22f,0,limit,.04f);
        }

        private void Drive(List<ParticleSystem> streams,float rate,float perMetre,float maxLife = 0f)
        {
            foreach (var stream in streams)
            {
                if (!stream) continue;
                var emission = stream.emission;
                if(rate<=0 && perMetre<=0)
                {
                    if(stream.isPlaying || stream.particleCount>0)
                        stream.Stop(false,ParticleSystemStopBehavior.StopEmittingAndClear);
                    emission.rateOverTime=0;
                    emission.rateOverDistance=0;
                    continue;
                }
                var main = stream.main;
                // Bubble sprites are unlit. Attenuate their scattered light
                // at emission depth so deep wakes do not glow white.
                float dark = Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(30f,260f,Datum.LocalSeaY-stream.transform.position.y));
                main.startColor = Color.Lerp(Color.white,new Color(.12f,.23f,.31f,.27f),dark);
                if (main.customSimulationSpace != Datum.origin) OrdnanceEffects.UseSeaFrame(stream);
                // Near the surface, bound the *vertical* component of the aft cone.
                // The full speed bound would suppress a six-metre nozzle at surface draft.
                float life = jets ? JetLife(Datum.LocalSeaY-stream.transform.position.y,
                    stream.shape.radius,main.startSpeed.constantMax,maxLife) :
                    OrdnanceEffects.SubmergedLifetime(stream.transform.position, stream.shape.radius,
                    main.startSize.constantMax * 1.45f, main.startSpeed.constantMax, 0f, maxLife);
                bool emitting = life > 0f && (rate > 0f || perMetre > 0f);
                emission.rateOverTime = emitting ? rate : 0f;
                emission.rateOverDistance = emitting ? perMetre : 0f;
                if (emitting) main.startLifetime = new ParticleSystem.MinMaxCurve(life * .65f, life);
                if (emitting && !stream.isPlaying) stream.Play(false);
                if (!emitting && (stream.isPlaying || stream.particleCount>0))
                    stream.Stop(false,ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        internal static float WakeSpeed(bool inWater,float knots,float maximum)
        {
            return inWater ? Mathf.InverseLerp(1f,maximum,Mathf.Abs(knots)) : 0f;
        }

        /// <summary>
        /// How much the propeller cavitates (pure, docs/SPEC.md 8.5): exactly 0 out of the water, when the boat is not
        /// cavitating, or at or below the cavitation speed; above it a smooth 0 to 1 over the next
        /// max(4 kn, up to the boat's top submerged speed).
        /// </summary>
        internal static float CavitationFactor(bool inWater, bool cavitating, float speedKnots, float cavitationKnots, float maxSubmergedKnots)
        {
            float speed = Math.Abs(speedKnots);
            if (!inWater || !cavitating || !(speed > cavitationKnots)) return 0f;
            float top = Math.Max(cavitationKnots + 4f, maxSubmergedKnots);
            float t = (speed - cavitationKnots) / (top - cavitationKnots);
            if (t < 0f) t = 0f;
            else if (t > 1f) t = 1f;
            return t * t * (3f - 2f * t);
        }

        private void LateUpdate()
        {
            if (!boat || !boat.HasDepth || boat.Spec==null || (jets && (!Datum.origin || !boat.Fortress || boat.Fortress.Dead)))
            {
                Drive(bubbles,0,0);
                Drive(cavities,0,0);
                return;
            }
            bool inWater = boat.Ship && !boat.Ship.disabled && boat.Depth>0f;
            float speed = WakeSpeed(inWater,boat.SpeedKnots,boat.Spec.MaxSubmergedKnots);
            float factor = CavitationFactor(inWater,boat.Cavitating,boat.SpeedKnots,boat.CavitationKnotsNow,boat.Spec.MaxSubmergedKnots);
            if (factor <= 0f)
            {
                // no bubbles at all from a propeller that is not cavitating
                Drive(bubbles,0f,0f);
                Drive(cavities,0f,0f);
                return;
            }
            float scale = jets ? 1.65f*factor : .15f + .85f * factor;
            Drive(bubbles,Mathf.Max(speed,.2f)*34f*scale,Mathf.Max(speed,.2f)*1.8f*scale,3.4f);
            Drive(cavities,Mathf.Max(speed,.2f)*42f*scale,Mathf.Max(speed,.2f)*1.4f*scale,2.4f);
        }
    }
}
