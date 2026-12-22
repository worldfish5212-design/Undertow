using System.Collections.Generic;
using UnityEngine;
using Undertow.Ocean;
using UnityEngine.Rendering;

namespace Undertow.Content
{
    /// <summary>
    /// What a weapon under way shows and sounds besides its own model (docs/SPEC.md 6.3, 8.1, 8.2): the burst of air
    /// at the tube's mouth, the plume where a missile breaks the surface, the splash of a water entry, a torpedo's own
    /// turning rotor and running sound, and a missile's flame and smoke. Motor effects use the stock prefabs and other effects share materials and meshes; a picture or sound this build does not carry is left out without an error.
    /// </summary>
    internal static class OrdnanceEffects
    {
        private static GameObject stockUnderwaterFx, stockArmorFx;
        private static bool stockFxSearched;
        /// <summary>Counted for the in-game checks.</summary>
        internal static int LaunchBursts, Breaches, Splashes, Detonations, Separations, Parachutes, ColdColumns;

        /// <summary>The model's tail (its least z) and the radius of its body, in the model's own space.</summary>
        internal static void Measure(GameObject visual,out float tailZ,out float radius)
        {
            float tail=float.PositiveInfinity, x=0f, y=0f;
            foreach(var mf in visual.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.sharedMesh || mf.GetComponent<OrdnanceBlade>()) continue;
                var b=mf.sharedMesh.bounds;
                var m=visual.transform.worldToLocalMatrix*mf.transform.localToWorldMatrix;
                for(int i=0;i<8;i++)
                {
                    var v=m.MultiplyPoint3x4(b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1)));
                    tail=Mathf.Min(tail,v.z);
                    x=Mathf.Max(x,Mathf.Abs(v.x));
                    y=Mathf.Max(y,Mathf.Abs(v.y));
                }
            }
            tailZ=float.IsInfinity(tail) ? 0f : tail;
            radius=PropellerRadius(x,y);
        }

        /// <summary>
        /// The propeller's radius from the model's half width and half height: the body's own radius is the lesser of
        /// the two (fins make the other larger), kept between a light torpedo's and a heavy one's.
        /// </summary>
        internal static float PropellerRadius(float halfWidth,float halfHeight)
        {
            float body=Mathf.Min(halfWidth,halfHeight);
            if (body<=0f) body=Mathf.Max(halfWidth,halfHeight);
            return Mathf.Clamp(body*.85f,.11f,.42f);
        }

        // ---------------------------------------------------------------- one-shot bursts

        internal static ParticleSystem Burst(Transform parent,string key,int cell,int count,float delay,float sizeMin,float sizeMax,
            float lifeMin,float lifeMax,float speedMin,float speedMax,float coneAngle,float coneRadius,float gravity,float grow,float alpha,bool upright=false)
        {
            if (key == "bubbles")
            {
                lifeMax = SubmergedLifetime(parent.position, coneRadius, sizeMax * Mathf.Max(1f, grow),
                    speedMax, gravity, lifeMax);
                if (!(lifeMax > 0f)) return null;
                lifeMin = Mathf.Min(lifeMin, lifeMax * .7f);
            }
            var material=StoreWake.Surface(key) ?? StoreWake.Surface("bubbles");
            if (!material) return null;
            var go=new GameObject("UT_Fx_"+key+"_"+cell);
            go.SetActive(false);
            go.transform.SetParent(parent,false);
            var ps=go.AddComponent<ParticleSystem>();
            var main=ps.main;
            main.playOnAwake=true; main.loop=false; main.duration=Mathf.Max(.2f,delay+.1f);
            main.startLifetime=new ParticleSystem.MinMaxCurve(lifeMin,lifeMax);
            main.startSize=new ParticleSystem.MinMaxCurve(sizeMin,sizeMax);
            main.startSpeed=new ParticleSystem.MinMaxCurve(speedMin,speedMax);
            main.startRotation=upright ? new ParticleSystem.MinMaxCurve(-.08f,.08f) : new ParticleSystem.MinMaxCurve(0f,6.2832f);
            UseSeaFrame(ps);
            main.gravityModifier=gravity;
            main.maxParticles=count;
            var emission=ps.emission;
            emission.rateOverTime=0f;
            emission.SetBursts(new[]{new ParticleSystem.Burst(delay,(short)count)});
            var shape=ps.shape;
            shape.shapeType=ParticleSystemShapeType.Cone; shape.angle=coneAngle; shape.radius=coneRadius;
            var sheet=ps.textureSheetAnimation;
            sheet.enabled=true; sheet.numTilesX=2; sheet.numTilesY=2;
            sheet.startFrame=cell<0 ? new ParticleSystem.MinMaxCurve(0f,.999f) : new ParticleSystem.MinMaxCurve((cell+.02f)/4f);
            sheet.frameOverTime=0f;
            if (grow!=1f)
            {
                var size=ps.sizeOverLifetime;
                size.enabled=true;
                size.size=new ParticleSystem.MinMaxCurve(1f,AnimationCurve.EaseInOut(0f,1f/Mathf.Max(1f,grow),1f,1f));
                main.startSize=new ParticleSystem.MinMaxCurve(sizeMin*Mathf.Max(1f,grow),sizeMax*Mathf.Max(1f,grow));
            }
            var fade=ps.colorOverLifetime; fade.enabled=true;
            var gradient=new Gradient();
            gradient.SetKeys(new[]{new GradientColorKey(Color.white,0),new GradientColorKey(Color.white,1)},
                new[]{new GradientAlphaKey(alpha,0),new GradientAlphaKey(alpha*.8f,.45f),new GradientAlphaKey(0,1)});
            fade.color=gradient;
            var renderer=go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial=material;
            if (upright) renderer.renderMode=ParticleSystemRenderMode.VerticalBillboard;
            go.SetActive(true);
            return ps;
        }

        internal static void UseSeaFrame(ParticleSystem ps)
        {
            var main = ps.main;
            if (Datum.origin)
            {
                main.customSimulationSpace = Datum.origin;
                main.simulationSpace = ParticleSystemSimulationSpace.Custom;
            }
            else main.simulationSpace = ParticleSystemSimulationSpace.World;
        }

        private static Transform Root(string name,Vector3 world,Quaternion rotation,float seconds)
        {
            var root=new GameObject(name).transform;
            if (Datum.origin) root.SetParent(Datum.origin, false);
            root.SetPositionAndRotation(world,rotation);
            Object.Destroy(root.gameObject,seconds);
            return root;
        }

        /// <summary>The slug of compressed air that follows a torpedo out of its tube, and the sound of it.</summary>
        internal static void LaunchBurst(Vector3 mouth,Vector3 direction,bool ownBoat=false)
        {
            LaunchBursts++;
            Bubbles(mouth,direction);
            try { RefitMedia.PlayLaunch(mouth,ownBoat); }
            catch (System.Exception ex) { Warn(ex); }
        }

        // The animated cell already vents gas. Avoid spawning the tube's underwater bubbles above deck.
        internal static void SurfaceLaunchSound(Vector3 mouth)
        {
            LaunchBursts++;
            try { RefitMedia.PlayLaunch(mouth, false); }
            catch (System.Exception ex) { Warn(ex); }
        }

        /// <summary>The burst of air alone.</summary>
        internal static void Bubbles(Vector3 mouth,Vector3 direction)
        {
            try
            {
                var along=direction.sqrMagnitude>1e-4f ? Quaternion.LookRotation(direction) : Quaternion.identity;
                var root=Root("UT_Fx_TubeLaunch",mouth,along,3.5f);
                Burst(root,"bubbles",-1,28,0f,.22f,.75f,.8f,1.7f,2.5f,8f,24f,.2f,-.22f,1.6f,.8f);
                Burst(root,"bubbles",-1,16,.12f,.35f,1.1f,1.1f,2.2f,.6f,2.6f,40f,.3f,-.3f,2f,.6f);
            }
            catch (System.Exception ex) { Warn(ex); }
        }

        /// <summary>
        /// A missile through the surface: the column of water it throws up, the foam crown, the ring spreading on the
        /// sea and the mist that drifts off, and the roar of it. <paramref name="surface"/> lies on the sea.
        /// </summary>
        internal static void Breach(Vector3 surface,float scale)
        {
            Breaches++;
            try
            {
                Plume(surface,scale,true);
                RefitMedia.PlayBreach(surface);
            }
            catch (System.Exception ex) { Warn(ex); }
        }

        /// <summary>Something falls into the sea: the same water, smaller, and no rocket.</summary>
        internal static void Splash(Vector3 surface,float scale)
        {
            Splashes++;
            try { Plume(surface,scale,false); }
            catch (System.Exception ex) { Warn(ex); }
        }

        /// <summary>
        /// The dense column of bubbles a cold launch drives up from the cell mouth to the surface (docs/SPEC.md 9.3).
        /// </summary>
        internal static void ColdLaunchColumn(Vector3 mouth,float height,float scale)
        {
            ColdColumns++;
            try
            {
                var root=Root("UT_Fx_ColdLaunch",mouth,Quaternion.Euler(-90f,0f,0f),6f);
                float rise=Mathf.Clamp(height,2f,60f);
                Burst(root,"bubbles",-1,46,0f,.3f*scale,1.0f*scale,1.2f,2.6f,rise*.35f,rise*.7f,9f,.6f*scale,-.35f,1.7f,.85f);
                Burst(root,"bubbles",-1,30,.18f,.45f*scale,1.4f*scale,1.6f,3.2f,rise*.2f,rise*.5f,16f,.9f*scale,-.45f,2.1f,.7f);
            }
            catch (System.Exception ex) { Warn(ex); }
        }

        /// <summary>A heavy plume of the sea for the strategic weapons' detonations and the tsunami's crest (docs/SPEC.md 9.4).</summary>
        internal static void MegaPlume(Vector3 surface,float scale)
        {
            Splashes++;
            try { Plume(surface,scale,true); }
            catch (System.Exception ex) { Warn(ex); }
        }

        /// <summary>A decoy's harmless end: a small flash of smoke where it is.</summary>
        internal static void ShockRing(Vector3 at,Vector3 axis,float radius)
        {
            if(Application.isBatchMode) return;
            try
            {
                var root=Root("UT_Pressure",at,Quaternion.LookRotation(axis,Mathf.Abs(axis.y)>.95f?Vector3.forward:Vector3.up),2);
                var ring=Burst(root,"cavity",-1,96,0,radius*.055f,radius*.1f,.4f,.85f,radius,radius*1.1f,90,.1f,0,2,.62f);
                if(ring) {var shape=ring.shape;shape.radiusThickness=0;}
            }
            catch(System.Exception e){Warn(e);}
        }

        internal static void VentDamage(Vector3 at)
        {
            if(at.y<=Datum.LocalSeaY){ Bubbles(at,Vector3.up);return; }
            var root=Root("UT_DamageVent",at,Quaternion.Euler(-90,0,0),2.6f);
            Burst(root,"boost",-1,9,0,.29f,.88f,.21f,.66f,1,3,19,.26f,0,1,1);
            Tint(Burst(root,"missile_smoke",-1,7,.06f,.48f,1.6f,1,2,1,4,22,.28f,-.07f,2,.71f),new Color(.115f,.1f,.09f));
        }

        internal static void WreckBurst(Vector3 at,float s)
        {
            try
            {
                if(at.y<Datum.LocalSeaY-6) { SubmergedBlast(at,s*2);return; }
                var root=Root("UT_BayFailure",at,Quaternion.Euler(-90,0,0),8);
                Burst(root,"boost",-1,26,0,4*s,10*s,.38f,1.1f,5*s,18*s,64,3*s,0,2,1);
                Burst(root,"boost",-1,90,0,.12f,.42f,.3f,1.3f,18,51,85,2,1,1,1);
                Tint(Burst(root,"missile_smoke",-1,40,.09f,6*s,11*s,3,7,4,14,35,3,-.05f,3,.91f),new Color(.065f,.06f,.055f));
                MegaPlume(new Vector3(at.x,Datum.LocalSeaY,at.z),s*1.65f);
            }
            catch(System.Exception e){Warn(e);}
        }

        internal static void Pop(Vector3 at)
        {
            try
            {
                var root=Root("UT_Fx_Pop",at,Quaternion.identity,3f);
                Burst(root,"missile_smoke",-1,8,0f,1.2f,2.4f,.8f,1.6f,1f,4f,180f,.2f,0f,1.6f,.6f);
                Burst(root,"boost",-1,4,0f,.8f,1.4f,.12f,.25f,0f,1f,180f,.1f,0f,1f,.9f);
            }
            catch (System.Exception ex) { Warn(ex); }
        }

        // ---------------------------------------------------------------- stage separation and the drogue (docs/SPEC.md 9.2)

        /// <summary>
        /// The spent booster goes its own way: the carrier airframe (st_rdt22 / st_ashm300t / st_slb36) is taken off
        /// the weapon onto its own tumbling rigidbody with gravity, a short burnout smoke, the separation's sound, a
        /// splash where it meets the sea, and it is gone after 12 s.
        /// </summary>
        internal static GameObject SpawnSeparatedBooster(GameObject carrierVisual,Vector3 worldPos,Quaternion worldRot,Vector3 inheritVelocity)
        {
            Separations++;
            try { RefitMedia.PlayStageSep(worldPos); }
            catch (System.Exception ex) { Warn(ex); }
            if (!carrierVisual) return null;
            try
            {
                var root=new GameObject("UT_SeparatedBooster");
                root.transform.SetPositionAndRotation(worldPos,worldRot);
                // its running effects stay with the weapon: no more bubbles, flame or running sound on the spent stage
                foreach (var ps in carrierVisual.GetComponentsInChildren<ParticleSystem>(true))
                    ps.Stop(true,ParticleSystemStopBehavior.StopEmitting);
                foreach (var audio in carrierVisual.GetComponentsInChildren<AudioSource>(true)) audio.Stop();
                foreach (var c in carrierVisual.GetComponentsInChildren<MissileTrail>(true)) Object.Destroy(c);
                foreach (var c in carrierVisual.GetComponentsInChildren<StoreWake>(true)) Object.Destroy(c);
                foreach (var c in carrierVisual.GetComponentsInChildren<TorpedoAudio>(true)) Object.Destroy(c);
                foreach (var c in carrierVisual.GetComponentsInChildren<OrdnanceSpinner>(true)) Object.Destroy(c);
                foreach (var c in carrierVisual.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
                // 0.0.30: the merged st_rdt22 / st_ashm300t also carries the LT-324 payload on its nose; the falling
                // stage is the rocket motor only, closed by a dark interstage bulkhead (BoosterMeshSlicer)
                BoosterMeshSlicer.ApplyBoosterOnly(carrierVisual);
                carrierVisual.transform.SetParent(root.transform,true);
                var rb=root.AddComponent<Rigidbody>();
                rb.useGravity=true;
                rb.mass=180f;
                rb.linearDamping=.08f;
                rb.angularDamping=.05f;
                rb.interpolation=RigidbodyInterpolation.Interpolate;
                rb.linearVelocity=inheritVelocity-worldRot*Vector3.forward*10f+Vector3.up*4f;
                rb.angularVelocity=worldRot*new Vector3(Random.Range(-.6f,.6f),Random.Range(-.35f,.35f),Random.Range(-1.2f,1.2f));
                float tail,radius;
                Measure(carrierVisual,out tail,out radius);
                var smoke=StockMissileFx.Burnout(StockFxProfile.RocketTorpedo,carrierVisual.transform,new Vector3(0f,0f,tail),26f);
                if (smoke) smoke.Play();
                root.AddComponent<RocketStageDebris>().Bind(smoke);
                Object.Destroy(root,12f);
                return root;
            }
            catch (System.Exception ex) { Warn(ex); return null; }
        }

        /// <summary>
        /// The drogue that lets a rocket torpedo's payload down (docs/SPEC.md 9.2): an orange and white canopy on eight
        /// shroud lines to the tail at <paramref name="tailZ"/> (the model's own space), opening over 0.45 s.
        /// </summary>
        internal static TorpedoParachute AttachParachute(Transform torpedoVisual,float tailZ)
        {
            if (!torpedoVisual) return null;
            try
            {
                Parachutes++;
                var chute=torpedoVisual.gameObject.GetComponent<TorpedoParachute>() ?? torpedoVisual.gameObject.AddComponent<TorpedoParachute>();
                chute.Build(torpedoVisual,tailZ);
                return chute;
            }
            catch (System.Exception ex) { Warn(ex); return null; }
        }

        private static void CacheStockExplosions()
        {
            if (stockFxSearched && (stockUnderwaterFx || stockArmorFx)) return;
            stockFxSearched = true;
            try
            {
                var warheadField = HarmonyLib.AccessTools.Field(typeof(Missile), "warhead");
                if (warheadField == null) return;
                System.Type whType = warheadField.FieldType;
                var uwField = HarmonyLib.AccessTools.Field(whType, "underwaterEffect");
                var arField = HarmonyLib.AccessTools.Field(whType, "armorEffect");
                if (uwField == null && arField == null) return;
                Encyclopedia enc = GameEncyclopedia.Current;
                if (enc != null && enc.missiles != null)
                {
                    for (int i = 0; i < enc.missiles.Count && (!stockUnderwaterFx || !stockArmorFx); i++)
                    {
                        MissileDefinition def = enc.missiles[i];
                        if (!def || !def.unitPrefab) continue;
                        ReadWarheadPrefabs(def.unitPrefab.GetComponent<Missile>(), warheadField, uwField, arField);
                    }
                }
                if (!stockUnderwaterFx || !stockArmorFx)
                {
                    foreach (Missile m in Resources.FindObjectsOfTypeAll<Missile>())
                    {
                        if (stockUnderwaterFx && stockArmorFx) break;
                        ReadWarheadPrefabs(m, warheadField, uwField, arField);
                    }
                }
            }
            catch (System.Exception ex) { Warn(ex); }
        }

        private static void ReadWarheadPrefabs(Missile missile, System.Reflection.FieldInfo warheadField,
            System.Reflection.FieldInfo uwField, System.Reflection.FieldInfo arField)
        {
            if (!missile) return;
            object wh = warheadField.GetValue(missile);
            if (wh == null) return;
            if (!stockUnderwaterFx && uwField != null) stockUnderwaterFx = uwField.GetValue(wh) as GameObject;
            if (!stockArmorFx && arField != null) stockArmorFx = arField.GetValue(wh) as GameObject;
        }

        /// <summary>
        /// Underwater torpedo / depth-charge detonation at the physical hull impact point (docs/SPEC.md 7.4):
        /// uses Nuclear Option's stock underwater geyser & armor-impact explosion prefabs when loaded, falling back
        /// to a large procedural water plume so hits always read dramatically in 3D.
        /// </summary>
        internal static void DetonateUnderwater(Vector3 localPos, Vector3 normal, bool hitHull)
        {
            Detonations++;
            try
            {
                CacheStockExplosions();
                float seaY = Datum.origin ? Datum.LocalSeaY : 0f;
                Vector3 surface = new Vector3(localPos.x, seaY, localPos.z);
                Transform parent = Datum.origin;
                float depth = seaY - localPos.y, core, plume;
                ComputeUnderwaterBlastScale(depth, hitHull, out core, out plume);
                // 0.0.28: the blast itself, at the 3D point under the water (a hull hit, a mid-water intercept, a decoy)
                if (localPos.y < seaY - .35f) SubmergedBlast(localPos, core);
                bool spawnedWater = false;
                if (stockUnderwaterFx && depth < GeyserDepthLimitM && OverWater(surface))
                {
                    GameObject fx = Object.Instantiate(stockUnderwaterFx, surface, Quaternion.identity, parent);
                    foreach (ParticleSystem ps in fx.GetComponentsInChildren<ParticleSystem>(true))
                        if (ps.main.simulationSpace == ParticleSystemSimulationSpace.World) UseSeaFrame(ps);
                    Object.Destroy(fx, 25f);
                    spawnedWater = true;
                }
                if (hitHull && stockArmorFx)
                {
                    Quaternion rot = normal.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(normal) : Quaternion.identity;
                    GameObject fx = Object.Instantiate(stockArmorFx, localPos, rot, parent);
                    Object.Destroy(fx, 20f);
                }
                // the column of the sea over it, tapered with depth; a deep one only boils the surface
                if (!spawnedWater) Plume(surface, plume, depth < GeyserDepthLimitM);
            }
            catch (System.Exception ex) { Warn(ex); }
        }

        /// <summary>Below this depth a blast throws no geyser, it only boils the surface, m.</summary>
        internal const float GeyserDepthLimitM = 95f;
        internal static int SubmergedBlasts;

        /// <summary>
        /// The size of an underwater blast (pure, checked offline; 0.0.28): the flash core and shockwave scale (1.25 against a
        /// hull, 1.0 in open water) and the surface plume over it: the full 1.85 column down to 8 m, tapering to 0.7 at the
        /// 95 m geyser limit, a 0.45 soft boil below that. A blast above the sea (negative depth) is a surface one.
        /// </summary>
        internal static void ComputeUnderwaterBlastScale(float depthM, bool hitHull, out float coreScale, out float surfacePlumeScale)
        {
            float d = float.IsNaN(depthM) ? 0f : depthM < 0f ? 0f : depthM;
            coreScale = hitHull ? 1.25f : 1.0f;
            if (d >= GeyserDepthLimitM) surfacePlumeScale = .45f;
            else if (d <= 8f) surfacePlumeScale = 1.85f;
            else surfacePlumeScale = Mathf.Lerp(1.85f, .7f, (d - 8f) / (GeyserDepthLimitM - 8f));
        }

        // Positive root of depth = v*t + a*t*t/2, rationalized for small accelerations.
        public static float ClampSubmergedBubbleLifetime(float depthM, float initialSpeedMps,
            float upwardAccelMps2, float maxLifetimeSec)
        {
            if (!(depthM > 0f) || !(maxLifetimeSec > 0f) || float.IsNaN(initialSpeedMps) ||
                float.IsNaN(upwardAccelMps2)) return 0f;
            double speed = System.Math.Max(0d, initialSpeedMps);
            double accel = System.Math.Max(0d, upwardAccelMps2);
            if (speed == 0d && accel == 0d) return maxLifetimeSec;
            if (float.IsInfinity(depthM)) return maxLifetimeSec;
            double limit = 2d * depthM / (speed + System.Math.Sqrt(speed * speed + 2d * accel * depthM));
            return (float)System.Math.Min(maxLifetimeSec, limit);
        }

        // Reserve the spawn disc, the largest rotated billboard and one simulation step.
        internal static float BubbleLife(float depth, float radius, float size, float speed, float accel, float limit, float step)
        {
            float clearance = depth - radius - .71f * size;
            return System.Math.Max(0f, ClampSubmergedBubbleLifetime(clearance, speed, accel, limit + step) - step);
        }

        internal static float SubmergedLifetime(Vector3 emitter, float radius, float size, float speed, float gravity, float limit)
        {
            float depth = (Datum.origin ? Datum.LocalSeaY : 0f) - emitter.y;
            return BubbleLife(depth, radius, size, speed, Mathf.Abs(Physics.gravity.y * gravity), limit,
                Mathf.Max(.04f, Time.fixedDeltaTime));
        }

        internal static float SubmergedScale(float depth, float scale)
        {
            return System.Math.Min(System.Math.Max(.3f, scale), depth / 20f);
        }

        internal static bool OverWater(Vector3 surface)
        {
            return WaterColumn.Ready && AI.TacticalAiLogic.IsNavigableWaterDepth(true, WaterColumn.DepthAtLocal(surface), .5f);
        }

        /// <summary>
        /// The blast under the water (0.0.28): an incandescent flash sphere and a point light that lights the hull and the
        /// sea, the silver-cyan shockwave shell spreading out, and the gas cavity, bubbles and dark turbulence boiling up.
        /// </summary>
        internal static void SubmergedBlast(Vector3 localPos, float scale)
        {
            float depth = (Datum.origin ? Datum.LocalSeaY : 0f) - localPos.y;
            if (!(depth > .35f)) return;
            SubmergedBlasts++;
            try
            {
                var root = Root("UT_Fx_SubmergedBlast", localPos, Quaternion.Euler(-90f, 0f, 0f), 7.5f);
                float s = SubmergedScale(depth, scale);
                root.gameObject.AddComponent<UnderwaterBlastRig>().Bind(s);
                float accel = .45f * Mathf.Abs(Physics.gravity.y);
                float step = Mathf.Max(Time.fixedDeltaTime, .04f);
                float life = ClampSubmergedBubbleLifetime(depth - 10f * s, 11f * s, accel, 6.5f + step) - step;
                if (life <= 0f) return;
                float minLife = Mathf.Min(4.5f, life * .7f);
                var cavity = Burst(root, "cavity", -1, 26, 0f, 2.2f * s, 4.5f * s, minLife, life, 3f * s, 9f * s, 80f, 1.2f * s, -.45f, 2.4f, .85f);
                var bubbles = Burst(root, "bubbles", -1, 60, .05f, .5f * s, 1.6f * s, minLife, life, 2f * s, 11f * s, 85f, 1.5f * s, -.45f, 1.8f, .9f);
                var murk = Burst(root, "missile_smoke", -1, 18, .08f, 3f * s, 6f * s, minLife, life, 1.5f * s, 5f * s, 88f, 1.8f * s, -.45f, 2.2f, .55f);
                Tint(murk, new Color(.22f, .28f, .3f, 1f));
                Tint(cavity, new Color(.86f, .95f, 1f, 1f));
                if (bubbles) { var main = bubbles.main; main.maxParticles = 60; }
            }
            catch (System.Exception ex) { Warn(ex); }
        }

        internal static int DepthChargeBursts;

        /// <summary>
        /// Pass 3A-2: an airborne depth charge's pressure wave goes off (scaled by its model: 1 for a DCB-200, 1.5 / 2.4
        /// for a DCB-500 / DCB-1500): the submerged blast at its 3D point, a scaled water column over it when it is no
        /// deeper than 140 m per unit of scale, and the hit sound. Its own name, not a DetonateUnderwater overload.
        /// </summary>
        internal static void DepthChargeEffect(Vector3 localPos, float effectScale, bool hitHull)
        {
            DepthChargeBursts++;
            try
            {
                float scale = float.IsNaN(effectScale) ? 1f : effectScale;
                float seaY = Datum.origin ? Datum.LocalSeaY : 0f;
                if (localPos.y <= seaY + 4f)
                    SubmergedBlast(new Vector3(localPos.x, Mathf.Min(localPos.y, seaY - .5f), localPos.z), Mathf.Clamp(scale, 0.8f, 3.0f));
                float depth = seaY - localPos.y;
                if (depth <= 140f * scale) MegaPlume(new Vector3(localPos.x, seaY, localPos.z), Mathf.Clamp(scale, 0.9f, 2.6f));
                RefitMedia.PlayHit(localPos);
            }
            catch (System.Exception ex) { Warn(ex); }
        }

        private static void Tint(ParticleSystem ps, Color colour)
        {
            if (!ps) return;
            var main = ps.main;
            main.startColor = colour;
        }

        /// <summary>The propellant smoke of a launcher's charge, out along its bore (the NM-2 / MD-6 pods, 0.0.28).</summary>
        internal static void MuzzlePuff(Vector3 at, Vector3 direction, float scale)
        {
            try
            {
                var along = direction.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(direction) : Quaternion.identity;
                var root = Root("UT_Fx_MuzzlePuff", at, along, 4.5f);
                float s = Mathf.Max(.3f, scale);
                Burst(root, "missile_smoke", -1, 14, 0f, .8f * s, 1.6f * s, 1.4f, 2.6f, 4f * s, 9f * s, 14f, .15f * s, -.03f, 2.4f, .75f);
                Burst(root, "boost", -1, 5, 0f, .4f * s, .8f * s, .06f, .14f, 2f, 5f, 10f, .05f, 0f, 1f, .9f);
            }
            catch (System.Exception ex) { Warn(ex); }
        }

        private static void Plume(Vector3 surface,float s,bool column)
        {
            surface.y = Datum.origin ? Datum.LocalSeaY : 0f;
            if (!OverWater(surface)) return;
            var up=Quaternion.Euler(-90f,0f,0f);
            var root=Root("UT_Fx_WaterPlume",surface,up,5.5f);
            // cell 0: upright breach jet; 1: upright foam crown; 2: top-down ring on the surface; 3: drifting mist
            Burst(root,"water_splash",0,column ? 12 : 6,0f,2.8f*s,5.2f*s,.75f,1.3f,(column ? 15f : 7f)*s,(column ? 26f : 12f)*s,
                6f,.35f*s,1.5f,1.75f,.92f,true);
            Burst(root,"water_splash",1,column ? 16 : 9,.03f,2.0f*s,3.6f*s,.8f,1.4f,5f*s,10.5f*s,36f,.8f*s,1.1f,1.7f,.85f,true);
            var ring=Burst(root,"water_splash",2,3,0f,3.5f*s,4.5f*s,1.6f,2.3f,0f,0f,1f,.2f*s,0f,4f,.7f);
            if (ring)
            {
                ring.GetComponent<ParticleSystemRenderer>().renderMode=ParticleSystemRenderMode.HorizontalBillboard;
                ring.transform.localPosition=Vector3.zero;
            }
            Burst(root,"water_splash",3,column ? 11 : 6,.1f,2.8f*s,5.5f*s,2f,3.6f,.8f*s,3f*s,58f,1.2f*s,-.015f,1.8f,.4f);
        }

        private static bool warned;
        private static void Warn(System.Exception ex)
        {
            if (warned) return;
            warned=true;
            UndertowPlugin.Log.LogWarning("Undertow weapon effects: "+ex.Message);
        }

        // ---------------------------------------------------------------- a torpedo's own rotors

        /// <summary>
        /// Sets the model's own tail blades turning (docs/SPEC.md 8.1): <see cref="TorpedoRotorExtractor"/> takes them
        /// out of the primary (LOD0) mesh, which is replaced by the same mesh without them, and they turn on their own
        /// children, UT_Rotor_Fore (and UT_Rotor_Aft against it on a contra-rotating pair), in the model's own
        /// material and atlas. A model without blades of its own (a rocket nozzle) gets nothing added. LOD1 is left
        /// as it is: it has no rotor inside a shroud.
        /// </summary>
        internal static OrdnanceSpinner AttachPropeller(GameObject visual)
        {
            if (!visual) return null;
            var spinner=visual.GetComponent<OrdnanceSpinner>();
            if (spinner) return spinner;
            try
            {
                Transform root=visual.transform, fore=null, aft=null;
                foreach (var filter in visual.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (!filter.sharedMesh || filter.GetComponent<OrdnanceBlade>()) continue;
                    string name=filter.sharedMesh.name;
                    if (name!=null && name.IndexOf("_LOD",System.StringComparison.Ordinal)>=0 && !TorpedoRotorExtractor.IsLevelZero(name)) continue;
                    var renderer=filter.GetComponent<MeshRenderer>();
                    if (!renderer) continue;
                    Matrix4x4 toRoot=root.worldToLocalMatrix*filter.transform.localToWorldMatrix;
                    RotorMeshes rotors=TorpedoRotorExtractor.Extract(filter.sharedMesh,toRoot);
                    if (rotors==null || !rotors.Fore || !rotors.Hull) continue;
                    filter.sharedMesh=rotors.Hull;
                    var foreRenderer=RotorChild(root,"UT_Rotor_Fore",rotors.ForeZ,rotors.Fore,renderer);
                    MeshRenderer aftRenderer=rotors.Aft ? RotorChild(root,"UT_Rotor_Aft",rotors.AftZ,rotors.Aft,renderer) : null;
                    fore=foreRenderer.transform;
                    if (aftRenderer) aft=aftRenderer.transform;
                    JoinLevel(visual,renderer,foreRenderer,aftRenderer);
                    break;
                }
                if (!fore) return null;
                float tail,radius;
                Measure(visual,out tail,out radius);
                spinner=visual.AddComponent<OrdnanceSpinner>();
                spinner.Bind(fore,aft,radius);
                return spinner;
            }
            catch (System.Exception ex) { Warn(ex); return null; }
        }

        private static MeshRenderer RotorChild(Transform root,string name,float z,Mesh mesh,MeshRenderer like)
        {
            var go=new GameObject(name);
            go.layer=like.gameObject.layer;
            go.transform.SetParent(root,false);
            go.transform.localPosition=new Vector3(0f,0f,z);
            go.transform.localRotation=Quaternion.identity;
            go.AddComponent<OrdnanceBlade>();
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var render=go.AddComponent<MeshRenderer>();
            var materials=like.sharedMaterials;
            render.sharedMaterials=materials!=null && materials.Length>0 ? new[]{materials[0]} : materials;
            render.shadowCastingMode=like.shadowCastingMode;
            render.receiveShadows=like.receiveShadows;
            return render;
        }

        /// <summary>The rotors show and hide with the level of detail their blades came from.</summary>
        private static void JoinLevel(GameObject visual,Renderer source,Renderer fore,Renderer aft)
        {
            foreach (var group in visual.GetComponentsInChildren<LODGroup>(true))
            {
                var lods=group.GetLODs();
                bool changed=false;
                for (int i=0;i<lods.Length;i++)
                {
                    var list=lods[i].renderers;
                    if (list==null || System.Array.IndexOf(list,source)<0) continue;
                    var grown=new System.Collections.Generic.List<Renderer>(list);
                    if (fore) grown.Add(fore);
                    if (aft) grown.Add(aft);
                    lods[i].renderers=grown.ToArray();
                    changed=true;
                }
                if (changed) group.SetLODs(lods);
            }
        }

        /// <summary>The running sound of a torpedo under way (docs/SPEC.md 8.2), quiet until it moves in the water.</summary>
        internal static TorpedoAudio AttachTorpedoAudio(GameObject visual,bool supercavitating)
        {
            if (!visual) return null;
            var audio=visual.GetComponent<TorpedoAudio>();
            if (audio) return audio;
            try
            {
                audio=visual.AddComponent<TorpedoAudio>();
                audio.Bind(supercavitating);
                return audio;
            }
            catch (System.Exception ex) { Warn(ex); return null; }
        }

        internal static StockFxProfile PropulsionProfile(string model)
        {
            return model == "ATR-10" ? StockFxProfile.RocketPod : StockFxProfile.RocketTorpedo;
        }

        /// <summary>A missile's flame and smoke, cold until it is lit.</summary>
        internal static MissileTrail AttachTrail(GameObject visual, StockFxProfile profile = StockFxProfile.RocketTorpedo, bool visualOnly = false)
        {
            if (!visual) return null;
            var trail=visual.GetComponent<MissileTrail>();
            if (trail)
            {
                trail.SetVisualOnly(visualOnly);
                return trail;
            }
            try
            {
                float tail,radius;
                Measure(visual,out tail,out radius);
                trail=visual.AddComponent<MissileTrail>();
                trail.SetVisualOnly(visualOnly);
                trail.Bind(profile,tail,radius);
                return trail;
            }
            catch (System.Exception ex) { Warn(ex); return null; }
        }
    }

    /// <summary>
    /// The flash and shockwave of a blast under the water (Core 0.0.28): an incandescent white-amber core growing 0.8 to
    /// 7.5 m in 0.28 s and fading, a point light (18 to 0 over 0.38 s, 85 m) that lights the hull and the sea round it,
    /// and a translucent silver-cyan shell spreading 1 to 22 m in 0.42 s. Scaled by the blast; gone after half a second.
    /// </summary>
    public sealed class UnderwaterBlastRig : MonoBehaviour
    {
        internal const float FlashSeconds = .28f, LightSeconds = .38f, ShellSeconds = .42f;
        internal const float FlashFromM = .8f, FlashToM = 7.5f, ShellFromM = 1f, ShellToM = 22f, LightIntensity = 18f, LightRangeM = 85f;
        private static Mesh sphere;
        private Transform flash, shell;
        private Material flashMaterial, shellMaterial;
        private Light glow;
        private float scale = 1f, age;

        internal void Bind(float blastScale)
        {
            scale = blastScale;
            Mesh mesh = Sphere();
            var shader = Shader.Find("Sprites/Default");
            if (mesh && shader)
            {
                flashMaterial = new Material(shader) { name = "UT_Fx_BlastFlash", hideFlags = HideFlags.HideAndDontSave, color = new Color(1f, .93f, .74f, 1f) };
                shellMaterial = new Material(shader) { name = "UT_Fx_BlastShell", hideFlags = HideFlags.HideAndDontSave, color = new Color(.78f, .92f, 1f, .38f) };
                flash = Ball("UT_Fx_BlastFlash", mesh, flashMaterial, FlashFromM * scale);
                shell = Ball("UT_Fx_BlastShell", mesh, shellMaterial, ShellFromM * scale);
            }
            var lamp = new GameObject("UT_Fx_BlastLight");
            lamp.transform.SetParent(transform, false);
            glow = lamp.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.color = new Color(1f, .86f, .62f);
            glow.range = LightRangeM * scale;
            glow.intensity = LightIntensity;
            glow.shadows = LightShadows.None;
        }

        private Transform Ball(string label, Mesh mesh, Material material, float diameter)
        {
            var go = new GameObject(label);
            go.transform.SetParent(transform, false);
            go.transform.localScale = Vector3.one * diameter;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go.transform;
        }

        /// <summary>A unit-diameter low-poly sphere, shared by every blast.</summary>
        private static Mesh Sphere()
        {
            if (sphere) return sphere;
            const int rings = 10, segments = 16;
            var vertices = new System.Collections.Generic.List<Vector3>();
            var normals = new System.Collections.Generic.List<Vector3>();
            var triangles = new System.Collections.Generic.List<int>();
            for (int r = 0; r <= rings; r++)
            {
                float v = Mathf.PI * r / rings;
                for (int s = 0; s <= segments; s++)
                {
                    float u = 2f * Mathf.PI * s / segments;
                    var n = new Vector3(Mathf.Sin(v) * Mathf.Cos(u), Mathf.Cos(v), Mathf.Sin(v) * Mathf.Sin(u));
                    vertices.Add(n * .5f);
                    normals.Add(n);
                }
            }
            for (int r = 0; r < rings; r++)
                for (int s = 0; s < segments; s++)
                {
                    int a = r * (segments + 1) + s, b = a + segments + 1;
                    triangles.Add(a); triangles.Add(a + 1); triangles.Add(b);
                    triangles.Add(b); triangles.Add(a + 1); triangles.Add(b + 1);
                }
            sphere = new Mesh { name = "UT_Fx_BlastSphere", hideFlags = HideFlags.HideAndDontSave };
            sphere.SetVertices(vertices);
            sphere.SetNormals(normals);
            sphere.SetTriangles(triangles, 0);
            sphere.RecalculateBounds();
            return sphere;
        }

        private void Update()
        {
            age += Time.deltaTime;
            if (flash)
            {
                float t = Mathf.Clamp01(age / FlashSeconds);
                flash.localScale = Vector3.one * Mathf.Lerp(FlashFromM, FlashToM, 1f - (1f - t) * (1f - t)) * scale;
                if (flashMaterial) flashMaterial.color = new Color(1f, .93f, .74f, 1f - t);
                if (t >= 1f) { Destroy(flash.gameObject); flash = null; }
            }
            if (shell)
            {
                float t = Mathf.Clamp01(age / ShellSeconds);
                shell.localScale = Vector3.one * Mathf.Lerp(ShellFromM, ShellToM, 1f - (1f - t) * (1f - t) * (1f - t)) * scale;
                if (shellMaterial) shellMaterial.color = new Color(.78f, .92f, 1f, .38f * (1f - t) * (1f - t));
                if (t >= 1f) { Destroy(shell.gameObject); shell = null; }
            }
            if (glow)
            {
                float t = Mathf.Clamp01(age / LightSeconds);
                glow.intensity = LightIntensity * (1f - t) * (1f - t);
                if (t >= 1f) { Destroy(glow.gameObject); glow = null; }
            }
        }

        private void OnDestroy()
        {
            if (flashMaterial) Destroy(flashMaterial);
            if (shellMaterial) Destroy(shellMaterial);
        }
    }

    /// <summary>Marks the turning rotors, so that measuring the model leaves them out.</summary>
    internal sealed class OrdnanceBlade : MonoBehaviour { }

    /// <summary>Turns a torpedo's own rotor (two against each other on a contra-rotating pair), as fast as its speed asks.</summary>
    public sealed class OrdnanceSpinner : MonoBehaviour
    {
        /// <summary>The aft (contra-rotating) rotor turns the other way, this much faster (docs/SPEC.md 8.1).</summary>
        internal const float AftRateFactor = 1.07f;
        private Transform fore, aft;
        private float rate, wanted, angle, aftAngle;
        public float Radius { get; private set; }
        /// <summary>Degrees per second now.</summary>
        public float Rate { get { return rate; } }

        internal void Bind(Transform front,Transform rear,float radius)
        { fore=front; aft=rear; Radius=radius; }

        /// <summary>Degrees per second the shafts turn at a share of the cruise speed: an idle turn to four and a half a second.</summary>
        internal static float RateFor(float speedFraction)
        {
            return 360f*Mathf.Lerp(.4f,4.5f,Mathf.Clamp01(speedFraction));
        }

        internal void SetSpeed(float speed,float cruise)
        {
            wanted=speed<=.05f ? 0f : RateFor(cruise>0f ? speed/cruise : 0f);
        }

        /// <summary>Out of the water, detonated or gone: the shafts stop at once.</summary>
        internal void Halt()
        {
            wanted=0f;
            rate=0f;
        }

        private void OnDisable()
        {
            Halt();
        }

        internal static void AdvanceAngles(ref float front, ref float rear, float omega, float dt)
        {
            front = Mathf.Repeat(front + omega * dt, 360f);
            rear = Mathf.Repeat(rear + omega * AftRateFactor * dt, 360f);
        }

        internal void Step(float dt)
        {
            rate = Mathf.MoveTowards(rate, wanted, 900f * dt);
            AdvanceAngles(ref angle, ref aftAngle, rate, dt);
            if (fore) fore.localRotation = Quaternion.Euler(0f, 0f, angle);
            if (aft) aft.localRotation = Quaternion.Euler(0f, 0f, -aftAngle);
        }

        private void Update() { Step(Time.deltaTime); }
    }

    /// <summary>
    /// A torpedo's running sound (docs/SPEC.md 8.2): one 3D looping voice that plays while it moves under water,
    /// its pitch and level following its speed, fading out above the water or when it stops, and silent at once when
    /// it detonates or goes.
    /// </summary>
    public sealed class TorpedoAudio : MonoBehaviour
    {
        private AudioSource voice;
        private bool supercavitating;
        private float level, wantedLevel, pitch=.78f, gainOverride;
        public bool Supercavitating { get { return supercavitating; } }
        public bool Playing { get { return voice && voice.isPlaying; } }
        public float Level { get { return level; } }

        /// <summary>Level and pitch at a speed: nothing out of the water or below a quarter metre a second.</summary>
        internal static void ComputeMix(bool underwater,float speed,float cruise,bool supercavitating,out float volume,out float pitch)
        {
            if (!underwater || speed<=.25f)
            {
                volume=0f;
                pitch=.78f;
                return;
            }
            float frac=Mathf.Clamp01(speed/Mathf.Max(1f,cruise));
            volume=(supercavitating ? RefitMedia.TorpedoSupercavGain : RefitMedia.TorpedoRunGain)*Mathf.Lerp(.28f,1f,frac);
            pitch=Mathf.Lerp(.78f,1.18f,frac);
        }

        internal void Bind(bool cavity)
        {
            supercavitating=cavity;
            AudioClip clip=RefitMedia.Clip(cavity ? RefitMedia.TorpedoSupercavFile : RefitMedia.TorpedoRunFile);
            if (!clip) return;
            voice=gameObject.AddComponent<AudioSource>();
            voice.clip=clip;
            voice.playOnAwake=false;
            voice.loop=true;
            voice.spatialBlend=1f;
            voice.rolloffMode=AudioRolloffMode.Logarithmic;
            voice.minDistance=RefitMedia.TorpedoAudioMinDistance;
            voice.maxDistance=RefitMedia.TorpedoAudioMaxDistance;
            voice.dopplerLevel=.65f;
            voice.volume=0f;
            voice.pitch=.78f;
        }

        /// <summary>Another running loop in place of the torpedo's own (Poseidon's drive, docs/SPEC.md 9.1), at its own gain.</summary>
        internal void BindLoop(string file,float gain,float minDistance,float maxDistance)
        {
            AudioClip clip=RefitMedia.Clip(file);
            if (!clip) return;
            gainOverride=gain;
            if (!voice) voice=gameObject.AddComponent<AudioSource>();
            voice.clip=clip;
            voice.playOnAwake=false;
            voice.loop=true;
            voice.spatialBlend=1f;
            voice.rolloffMode=AudioRolloffMode.Logarithmic;
            voice.minDistance=minDistance;
            voice.maxDistance=maxDistance;
            voice.dopplerLevel=.5f;
            voice.volume=0f;
        }

        internal void Drive(bool underwater,float speed,float cruise)
        {
            ComputeMix(underwater,speed,cruise,supercavitating,out wantedLevel,out pitch);
            if (gainOverride>0f) wantedLevel=wantedLevel<=0f ? 0f : gainOverride*Mathf.Lerp(.45f,1f,Mathf.Clamp01(speed/Mathf.Max(1f,cruise)));
        }

        /// <summary>Stops the voice at once (detonation, the end of the run).</summary>
        internal void Silence()
        {
            wantedLevel=0f;
            level=0f;
            if (voice)
            {
                voice.volume=0f;
                if (voice.isPlaying) voice.Stop();
            }
        }

        private void Update()
        {
            if (!voice) return;
            float dt=Time.deltaTime;
            level=Mathf.MoveTowards(level,wantedLevel,dt*(wantedLevel>level ? .9f : 1.6f));
            voice.volume=level;
            voice.pitch=Mathf.MoveTowards(voice.pitch,pitch,dt*.8f);
            if (level>.001f)
            {
                if (!voice.isPlaying)
                {
                    voice.time=Random.Range(0f,Mathf.Max(0f,voice.clip.length-.05f));
                    voice.Play();
                }
            }
            else if (wantedLevel<=0f && voice.isPlaying) voice.Pause();
        }

        private void OnDisable()
        {
            Silence();
        }

        private void OnDestroy()
        {
            Silence();
        }
    }

    /// <summary>A missile's booster: a flickering flame held to the tail, smoke left along the way, and flight roar.</summary>
    public sealed class MissileTrail : MonoBehaviour
    {
        private Transform pivot;
        private readonly List<ParticleSystem> flames = new List<ParticleSystem>();
        private readonly List<ParticleSystem> smoke = new List<ParticleSystem>();
        private readonly List<AudioSource> sounds = new List<AudioSource>();
        private readonly List<Light> lights = new List<Light>();
        private readonly List<TrailRenderer> ribbons = new List<TrailRenderer>();
        private float fadeSeconds = 4f;
        public bool Lit { get; private set; }
        internal bool VisualOnly { get; private set; }
        internal int StockFlames { get; private set; }
        internal bool StockSmoke { get; private set; }
        internal int SoundCount { get { return sounds.Count; } }
        internal int LightCount { get { return lights.Count; } }

        internal void SetVisualOnly(bool silent)
        {
            if (VisualOnly == silent) return;
            VisualOnly = silent;
            foreach (var sound in sounds)
                if (sound)
                {
                    sound.mute = silent;
                    if (silent) sound.Stop();
                    else if (Lit) sound.Play();
                }
        }

        internal bool HasSmoke { get { return smoke.Count != 0 || ribbons.Count != 0; } }

        internal void AddSound(AudioSource source) { if (source) sounds.Add(source); }
        internal void AddLight(Light source) { source.enabled = false; lights.Add(source); }

        internal void AddRibbon(TrailRenderer ribbon)
        {
            ribbon.enabled = true;
            ribbon.autodestruct = false;
            ribbon.emitting = false;
            ribbon.Clear();
            fadeSeconds = Mathf.Max(fadeSeconds, ribbon.time + .5f);
            ribbons.Add(ribbon);
        }

        internal void AddParticles(ParticleSystem ps, bool cloud)
        {
            if (!ps) return;
            if (cloud)
            {
                fadeSeconds = Mathf.Max(fadeSeconds, ps.main.startLifetime.constantMax + 1f);
                smoke.Add(ps);
            }
            else flames.Add(ps);
        }

        internal void Bind(StockFxProfile profile, float tail, float radius)
        {
            var holder = new GameObject("UT_StockMotorFx");
            holder.SetActive(false);
            pivot = holder.transform;
            pivot.SetParent(transform, false);
            MoveNozzle(tail);
            var donor = StockMissileFx.ResolveDonor(profile);
            if (donor != null) donor.Attach(this, pivot);
            StockFlames = flames.Count;
            StockSmoke = HasSmoke;
            bool heavy = profile == StockFxProfile.BallisticPiledriver;
            if (flames.Count == 0)
            {
                var ps = StoreWake.Emitter(pivot, "boost", Vector3.zero, Mathf.Max(.7f, radius * 4f), .14f, 70f);
                if (ps)
                {
                    var main = ps.main;
                    main.simulationSpace = ParticleSystemSimulationSpace.Local;
                    main.startSpeed = new ParticleSystem.MinMaxCurve(6f, 14f);
                    AddParticles(ps, false);
                }
            }
            if (!HasSmoke)
            {
                var ps = StoreWake.Emitter(pivot, "missile_smoke", Vector3.back * .6f, heavy ? 10f : 5f, heavy ? 5f : 2.4f, 6f);
                if (ps)
                {
                    var main = ps.main;
                    main.maxParticles = heavy ? 900 : 420;
                    var emission = ps.emission;
                    emission.rateOverDistance = .28f;
                    AddParticles(ps, true);
                }
            }
            holder.SetActive(true);
        }

        internal void Burn(bool on)
        {
            if (!pivot || on == Lit) return;
            Lit = on;
            foreach (var ps in flames)
                if (ps)
                {
                    if (on) ps.Play(false);
                    else ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
            foreach (var ps in smoke)
                if (ps)
                {
                    if (on) ps.Play(false);
                    else ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                }
            foreach (var light in lights) if (light) light.enabled = on;
            foreach (var ribbon in ribbons) if (ribbon) ribbon.emitting = on;
            foreach (var sound in sounds)
                if (sound)
                {
                    if (on && !VisualOnly) sound.Play();
                    else sound.Stop();
                }
        }

        internal static Vector3 NozzlePosition(float tailZ) { return new Vector3(0f, 0f, tailZ); }

        internal void MoveNozzle(float tailZ)
        {
            if (pivot) pivot.localPosition = NozzlePosition(tailZ);
        }

        internal void Detach()
        {
            if (!pivot) return;
            Burn(false);
            pivot.SetParent(Datum.origin, true);
            Object.Destroy(pivot.gameObject, fadeSeconds);
            pivot = null;
            smoke.Clear();
            flames.Clear();
            lights.Clear();
            ribbons.Clear();
            sounds.Clear();
        }
    }
}
