using System;
using System.Linq;
using System.Reflection;
using Blueprinter;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Undertow.Content
{
    // Adapt only the old Undertow manifest in memory. Never register substitute mounts.
    internal static class Pack035
    {
        static readonly string[] Cargo = {"MunitionsPallet1","NavalPallet1","FuelContainer2x1","UGVDozer1x1",
            "RadarContainerx1","SAMTurret1x1","UGV1_grenadex1","UGV1_SAMx1","FuelContainer1x1","MunitionsSmallPallet2x1"};

        internal static void Install(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(PatchRunner),"ResolvePatchSource"),
                new HarmonyMethod(typeof(Pack035),"Resolve"));
            InstallMotor((target,prefix)=>h.Patch(target,prefix));
        }

        internal static void InstallMotor(Action<MethodBase,HarmonyMethod> patch)
        {
            var motor=AccessTools.Inner(typeof(Missile),"Motor");
            patch(AccessTools.Method(motor,"Burnout",new[]{typeof(bool)}),
                new HarmonyMethod(typeof(Pack035),"BeforeBurnout"));
            patch(AccessTools.Method(motor,"Destruct",new[]{typeof(Missile)}),
                new HarmonyMethod(typeof(Pack035),"BeforeDestruct"));
        }

        // 0.35 can destroy individual effects before the motor stops. Unity's
        // truth test also rejects managed wrappers whose native object is gone.
        static void KeepLive<T>(ref T[] effects) where T : Object
        {
            if(effects==null){
                effects=Array.Empty<T>();
                return;
            }
            int live=0;
            foreach(var effect in effects) if(effect) live++;
            if(live==effects.Length) return;
            var kept=live==0?Array.Empty<T>():new T[live];
            int i=0;
            foreach(var effect in effects) if(effect) kept[i++]=effect;
            effects=kept;
        }

        static void BeforeBurnout(ref ParticleSystem[] ___particleSystems,ref TrailEmitter[] ___trailEmitters,
                                  ref AudioSource[] ___audioSources,ref Light[] ___lights)
        {
            KeepLive(ref ___particleSystems);
            KeepLive(ref ___trailEmitters);
            KeepLive(ref ___audioSources);
            KeepLive(ref ___lights);
        }

        static void BeforeDestruct(ref GameObject[] ___destructEffects)
        {
            KeepLive(ref ___destructEffects);
        }

        // The signed model bundles include an editor copy of URP/Lit. It has the
        // same name but lacks the player's fog variants. Rebind only our opaque
        // materials, retaining each atlas, numeric property and local keyword set.
        internal static void BindFog(GameObject model)
        {
            var lit=Shader.Find("Universal Render Pipeline/Lit");
            if(!lit || !lit.isSupported) throw new InvalidOperationException("Missing native URP/Lit");
            foreach(var renderer in model.GetComponentsInChildren<MeshRenderer>(true))
            foreach(var m in renderer.sharedMaterials){
                if(!m || !m.shader || m.shader==lit || m.shader.name!=lit.name || m.renderQueue>2500) continue;
                string[] keywords=m.shaderKeywords;
                int queue=m.renderQueue;
                m.shader=lit;
                m.shaderKeywords=keywords;
                m.renderQueue=queue;
            }
        }

        static bool Resolve(LoadedBundle __0, AssetPatch __1, ref bool __2, ref Object __result)
        {
            if(!string.Equals(__0.bundleName,"undertow",StringComparison.OrdinalIgnoreCase) ||
                __0.Manifest==null || !(__0.Manifest.gameVersion??"").StartsWith("0.34.",StringComparison.Ordinal) ||
                !string.IsNullOrEmpty(__1.SourceBundle) || __1.GameAsset==null) return true;
            var asset=__1.GameAsset.asset;
            if(asset==null) return true;
            Object replacement=null;
            if(asset.name=="Metal" && asset.type.StartsWith("UnityEngine.PhysicMaterial,"))
                replacement=Resources.FindObjectsOfTypeAll<PhysicsMaterial>().FirstOrDefault(m=>m.name=="Metal");
            else if(asset.name=="bulletImpact1" || asset.name=="medusa_turbine")
            {
                var name=asset.name=="bulletImpact1"?"cannonImpactSmall_armour1":"Jet_Med_Turbine";
                replacement=Resources.FindObjectsOfTypeAll<AudioClip>().FirstOrDefault(a=>a.name==name);
            }
            else if(Cargo.Contains(asset.name))
                replacement=Resources.FindObjectsOfTypeAll<WeaponMount>().FirstOrDefault(m=>m.jsonKey=="UnitCargo");
            if(!replacement) return true;
            __2=false;
            __result=replacement;
            return false;
        }

        static Transform Match(Transform src,Transform top,Transform dest)
        {
            if(!src || !dest) return null;
            if(src==top) return dest;
            var parent=Match(src.parent,top,dest);
            if(!parent) return null;
            int ordinal=0;
            for(int i=0;i<src.GetSiblingIndex();i++) if(src.parent.GetChild(i).name==src.name) ordinal++;
            foreach(Transform child in parent) if(child.name==src.name && ordinal--==0) return child;
            return null;
        }

        static Transform Anchor(Transform src,Transform top,Transform dest)
        {
            if(!src) return null;
            var match=Match(src,top,dest);
            if(match) return match;
            var parent=Anchor(src.parent,top,dest);
            if(!parent) return null;
            var created=new GameObject(src.name).transform;
            created.SetParent(parent,false);
            created.localPosition=src.localPosition;
            created.localRotation=src.localRotation;
            created.localScale=src.localScale;
            return created;
        }

        // 0.35 adds explicit joint anchors and a distant engine source. Transfer only
        // missing links, preserving authored gear placement, hardpoints and local IDs.
        internal static void RepairAirframe(Encyclopedia enc,AircraftDefinition def)
        {
            var stock=enc.aircraft.First(x=>x && x.jsonKey==(def.jsonKey=="UT_Skua"?"EW1":"UtilityHelo1"));
            var top=stock.unitPrefab.transform;
            var dest=def.unitPrefab.transform;
            if(def.jsonKey=="UT_Angler")
            {
                // Limit swashplate travel on both coaxial shafts. A step from
                // ground idle to climb collective at governed RPM otherwise
                // kicks the loaded cockpit above 2.5 g in four physics ticks.
                // Preserve slower actuators and the full control range.
                var rate=AccessTools.Field(typeof(RotorShaft),"maxInputRate");
                var finePitch=AccessTools.Field(typeof(RotorShaft),"collectiveMin");
                foreach(var shaft in dest.GetComponentsInChildren<RotorShaft>(true)){
                    float original=(float)rate.GetValue(shaft);
                    // RotorPhysics adds the negative fine-pitch stop AFTER
                    // each rate-limited step. Reserve that travel first.
                    float stop=(float)finePitch.GetValue(shaft);
                    float limit=2.4f+Mathf.Abs(stop)/Time.fixedDeltaTime;
                    if(original>limit)rate.SetValue(shaft,limit);
                }
                // The older bundle does not populate 0.35's altitude derating
                // curve. Both operable turbines consequently deliver zero W.
                var power=AccessTools.Field(typeof(TurbineEngine),"powerAltitudeCurve");
                var source=top.GetComponentInChildren<TurbineEngine>(true);
                var curve=(AnimationCurve)power.GetValue(source);
                foreach(var turbine in dest.GetComponentsInChildren<TurbineEngine>(true))
                {
                    var installed=power.GetValue(turbine) as AnimationCurve;
                    if(installed==null || installed.Evaluate(.1f)<=.2f)
                        power.SetValue(turbine,new AnimationCurve(curve.keys));
                }
            }
            foreach(var pair in new[]{typeof(CargoRamp),typeof(ControlSurfacePhysics),typeof(AeroPart)})
            {
                string name=pair==typeof(CargoRamp)?"hingeAnchor":pair==typeof(AeroPart)?"connectedAnchor":"anchor";
                var field=AccessTools.Field(pair,name);
                foreach(var src in top.GetComponentsInChildren(pair,true)){
                    var at=Match(src.transform,top,dest);
                    var target=at?at.GetComponent(pair):null;
                    if(!target || (Transform)field.GetValue(target)) continue;
                    var anchor=field.GetValue(src) as Transform;
                    if(!anchor) continue;
                    var mapped=Anchor(anchor,top,dest);
                    if(!mapped) throw new InvalidOperationException(def.jsonKey+" missing "+name+" on "+src.name);
                    field.SetValue(target,mapped);
                }
            }
            foreach(var set in dest.GetComponentInChildren<WeaponManager>(true).hardpointSets)
                if(set.weaponOptions!=null && set.weaponOptions.Count(m=>m && m.jsonKey=="UnitCargo")>1)
                    set.weaponOptions=set.weaponOptions.Distinct().ToList();
            var aircraft=dest.GetComponent<Aircraft>();
            // Aircraft.UpdateAudio averages nozzle thrust by array length in chase view.
            // The pre-0.35 Skua only serialized these outlets on DuctedThrustSystem.
            if(def.jsonKey=="UT_Skua"){
                var outlets=AccessTools.Field(typeof(Aircraft),"nozzles");
                var current=(JetNozzle[])outlets.GetValue(aircraft);
                if(current==null || current.Length==0 || current.Any(n=>!n)){
                    var live=dest.GetComponentsInChildren<JetNozzle>(true);
                    if(live.Length>0){
                        outlets.SetValue(aircraft,live);
                        var directional=AccessTools.Field(typeof(Aircraft),"useDirectionalAudio");
                        directional.SetValue(aircraft,directional.GetValue(top.GetComponent<Aircraft>()));
                    }
                }
            }
            RepairAudio(top.GetComponent<Aircraft>(),aircraft,top,dest);
            foreach(var panel in dest.GetComponentsInChildren<CockpitWarningLights>(true)){
                var stockPanel=top.GetComponentInChildren<CockpitWarningLights>(true);
                var field=AccessTools.Field(typeof(CockpitWarningLights),"terrainWarningRenderer");
                if(!stockPanel || (Renderer)field.GetValue(panel)) continue;
                var lamp=(Renderer)field.GetValue(stockPanel);
                if(!lamp) continue;
                var node=Anchor(lamp.transform,top,dest);
                var local=node.GetComponent<Renderer>();
                if(!local){
                    node.gameObject.layer=lamp.gameObject.layer;
                    node.gameObject.AddComponent<MeshFilter>().sharedMesh=lamp.GetComponent<MeshFilter>().sharedMesh;
                    local=node.gameObject.AddComponent<MeshRenderer>();
                    local.sharedMaterials=lamp.sharedMaterials;
                    local.enabled=lamp.enabled;
                }
                field.SetValue(panel,local);
                var clip=AccessTools.Field(typeof(CockpitWarningLights),"terrainWarningClip");
                clip.SetValue(panel,clip.GetValue(stockPanel));
            }
            foreach(var jet in top.GetComponentsInChildren<Turbojet>(true)){
                var at=Match(jet.transform,top,dest);
                if(at && at.GetComponent<Turbojet>()) RepairAudio(jet,at.GetComponent<Turbojet>(),top,dest);
            }
        }
        static void RepairAudio(Component donor,Component plane,Transform top,Transform dest)
        {
            foreach(var f in donor.GetType().GetFields(BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)){
                if(f.FieldType==typeof(AudioClip) && !(AudioClip)f.GetValue(plane))
                    f.SetValue(plane,f.GetValue(donor));
                if(f.FieldType!=typeof(AudioSource) || (AudioSource)f.GetValue(plane)) continue;
                var audio=(AudioSource)f.GetValue(donor);
                if(!audio) continue;
                var audioRoot=Anchor(audio.transform,top,dest);
                if(!audioRoot) audioRoot=dest;
                var existing=audioRoot.GetComponents<AudioSource>();
                int slot=Array.IndexOf(audio.GetComponents<AudioSource>(),audio);
                if(slot>=0 && slot<existing.Length && existing[slot].clip==audio.clip){
                    f.SetValue(plane,existing[slot]);
                    continue;
                }
                var copy=audioRoot.gameObject.AddComponent<AudioSource>();
                copy.clip=audio.clip;copy.loop=audio.loop;copy.playOnAwake=audio.playOnAwake;
                copy.outputAudioMixerGroup=audio.outputAudioMixerGroup;
                copy.volume=audio.volume;copy.pitch=audio.pitch;copy.dopplerLevel=audio.dopplerLevel;
                copy.spatialBlend=audio.spatialBlend;copy.minDistance=audio.minDistance;copy.maxDistance=audio.maxDistance;
                copy.rolloffMode=audio.rolloffMode;copy.enabled=audio.enabled;
                f.SetValue(plane,copy);
            }
        }
    }
}
