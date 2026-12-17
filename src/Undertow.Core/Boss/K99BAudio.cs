using System.Collections.Generic;
using UnityEngine;

namespace Undertow.Boss
{
    // Optional cues are silent until their WAVs are staged.
    internal sealed class K99BAudio
    {
        readonly List<AudioClip> shots=new List<AudioClip>(3);
        readonly System.Random variation=new System.Random();
        int lastShot=-1;
        readonly K99BBossController b;
        readonly AudioSource charge,abort,blast,drive,pulse,intro,vent,slew;
        readonly AudioSource[] catapults=new AudioSource[2];
        float lastElevation,fade;
        internal const float FadeDuration=.06f;
        readonly Dictionary<string,AudioSource> cues=new Dictionary<string,AudioSource>();
        // Shared with replicated effects and shells that outlive the firing boat.
        internal static AudioClip Penetration,Airburst,Shredding;
        static void LoadImpacts()
        {
            if(!Penetration) Penetration=K99BWave.Load("railgun_ap_penetrate");
            if(!Airburst) Airburst=K99BWave.Load("railgun_flak_airburst");
            if(!Shredding) Shredding=K99BWave.Load("railgun_flak_shred");
        }
        static void PlayImpact(Transform anchor,AudioClip clip)
        {
            if(!anchor || !clip) return;
            var source=At(anchor);
            source.dopplerLevel=0;
            source.rolloffMode=AudioRolloffMode.Linear;
            source.minDistance=180;
            source.maxDistance=2500;
            source.priority=32;
            source.clip=clip;
            source.Play();
            UnityEngine.Object.Destroy(source,clip.length+.1f);
        }
        internal static void PlayApPenetrateAtTarget(Unit target,Transform impact)
        {
            if(!Penetration) LoadImpacts();
            PlayImpact(target?target.transform:impact,Penetration);
        }
        internal static void PlayAirburst(Transform impact)
        {
            if(!Airburst) LoadImpacts();
            PlayImpact(impact,Airburst);
        }
        internal static void PlayShred(Aircraft target,Transform impact)
        {
            if(!Shredding) LoadImpacts();
            PlayImpact(target?target.transform:impact,Shredding);
        }
        readonly AudioSource doors,lift,barrel,loader;
        readonly AudioSource emergencyStow;
        const float LoaderVolume=.89f;
        internal static bool LoaderActive(float frame,float assembly)
        {
            return frame>70 && frame<K99BManifest.ReloadEnd && assembly>=270;
        }
        // At the normal reset the non-looping clip still has its short wind-down.
        internal static bool AllowLoaderTail(float frame,float assembly,bool evading)
        {
            return frame==0 && assembly>=270 && !evading;
        }
        internal static float LoaderGain(float frame,bool evading)
        {
            // Emergency travel is 150 frames/s. Fade over its last 100 ms.
            return evading?Mathf.Clamp01((K99BManifest.ReloadEnd-frame)/15f):1f;
        }
        internal enum CueAction { Hold,Stop,Play }
        internal static float EmergencyStowOffset(float assembly,float deploy)
        {
            return System.Math.Max(0f,270f-System.Math.Max(assembly,deploy))/K99BBossController.RapidDeployRate;
        }
        internal struct StowMotion
        {
            float previous,held;
            internal void Prime(float assembly,float deploy)
            {
                previous=System.Math.Max(assembly,deploy);
                held=0;
            }
            internal CueAction Step(bool rapid,float assembly,float deploy,bool playing,bool replica,float dt)
            {
                // The last section to seat sets the clock. A lowering elevator
                // alone cannot start the slam countdown while the spine waits.
                float frame=System.Math.Max(assembly,deploy);
                int direction=System.Math.Sign(frame-previous);
                previous=frame;
                held=direction==0?held+dt:0;
                if(direction>0) return CueAction.Stop;
                if(frame<=1) return CueAction.Hold; // Let the seal ring out even after rapid clears.
                if(!rapid) return CueAction.Stop;
                if(direction<0) return playing?CueAction.Hold:CueAction.Play;
                // Replicas hold each pose between 8 Hz snapshots.
                return replica && playing && held<=.30f?CueAction.Hold:CueAction.Stop;
            }
        }
        StowMotion stow;
        void EmergencyStow(float dt)
        {
            if(!emergencyStow) return;
            bool playing=emergencyStow.isPlaying;
            var action=stow.Step(b.RapidDeploy,b.Assembly,b.Deploy,playing,!b.Boat.Ship.IsServer,dt);
            if(action==CueAction.Stop && playing) emergencyStow.Stop();
            if(action!=CueAction.Play) return;
            float offset=EmergencyStowOffset(b.Assembly,b.Deploy);
            if(offset>=emergencyStow.clip.length) return;
            emergencyStow.time=offset;
            emergencyStow.Play();
        }
        internal struct Motion
        {
            float assembly,reload;
            internal int Direction;
            internal bool Moving,Reversed;
            public bool Doors,Grind,Barrel,Loader;
            public void Step(float sail,float spine,float cycle)
            {
                float last=assembly==0?1:assembly;
                int sign=System.Math.Sign(spine-last);
                Moving=sign!=0;
                Reversed=Moving && Direction!=0 && sign!=Direction;
                Doors=sign>0 && last<65 && (last<=1 || Reversed) ||
                    sign<0 && spine<=65 && (last>65 || Reversed);
                Barrel=sign>0 && spine>=110 && (last<110 || Reversed) ||
                    sign<0 && last>110 && (last>=270 || Reversed);
                Loader=reload<=70 && cycle>70 && cycle<=175;
                if(Moving) Direction=sign;
                Grind=K99BAnimator.LiftMoving(sail,spine);
                assembly=spine;reload=cycle;
            }
            internal CueAction ActionFor(float first,float end,bool trigger,bool rapid,bool stalled,bool resume)
            {
                bool inside=InTravel(first,end);
                if(rapid || stalled && inside) return CueAction.Stop;
                if(inside && Moving && (trigger || resume)) return CueAction.Play;
                return Reversed?CueAction.Stop:CueAction.Hold;
            }
            internal float Offset(float first,float end)
            {
                return System.Math.Max(0,Direction>0?assembly-first:end-assembly)/K99BBossController.DeployRate;
            }
            internal bool InTravel(float first,float end)
            {
                return Direction>0?assembly>=first && assembly<end:Direction<0 && assembly<=end && assembly>first;
            }
        }
        // Replicas normally hold a pose between 8 Hz snapshots. A real stall
        // cancels the cue. On resume seek to the current animation sample.
        float held;
        bool interrupted;
        void Travel(AudioSource source,bool start,float first,float end,bool stalled)
        {
            if(!source) return;
            var action=motion.ActionFor(first,end,start,b.RapidDeploy,stalled,interrupted);
            if(action==CueAction.Hold) return;
            if(source.isPlaying) source.Stop();
            if(action==CueAction.Stop) return;
            float offset=motion.Offset(first,end);
            if(offset>=source.clip.length) return;
            source.time=offset;
            source.Play();
        }
        Motion motion;
        AudioSource Mechanical(string name,float volume,bool loop=false)
        {
            var clip=K99BWave.Load("k99b_mech_"+name);
            if(!clip) return null;
            var source=At(b.Model);
            source.minDistance=120; source.maxDistance=2500; source.volume=volume;
            source.rolloffMode=AudioRolloffMode.Linear;source.dopplerLevel=0;
            source.clip=clip;source.loop=loop;
            cues.Add(name,source);
            return source;
        }
        bool started;
        internal void Fire()
        {
            CutCharge();
            if(abort) abort.Stop();
            if(!blast || shots.Count==0) return;
            lastShot=NextShot(lastShot,shots.Count,variation);
            blast.PlayOneShot(shots[lastShot]);
        }
        internal static int NextShot(int last,int count,System.Random random)
        {
            if(last<0 || count==1) return 0;
            return (last+1+random.Next(count-1))%count;
        }
        internal void Cue(string name)
        {
            AudioSource source;
            if(cues.TryGetValue(name,out source) && source && source.clip) source.Play();
        }
        internal static float FadeVolume(float remaining)
        {
            float t=Mathf.Clamp01(remaining/FadeDuration);
            return t*t*(3-2*t);
        }
        internal static bool ShouldPlayAbort(bool wasCharging,bool aborted,bool dead)
        {
            return wasCharging && aborted && !dead;
        }
        internal void StopCharge(bool aborted=true)
        {
            if(!started) return;
            bool playAbort=ShouldPlayAbort(started,aborted,b.Dead);
            started=false;
            fade=FadeDuration;
            if(playAbort && abort && abort.clip)
            {
                abort.time=0f;
                abort.Play();
            }
        }
        // Fade completion must leave the independent abort tail playing.
        internal void CutCharge()
        {
            if(charge) charge.Stop();
            started=false;fade=0;
        }
        internal void PulseCharge(float elapsed=0)
        {
            if(!intro || !intro.clip || elapsed>=intro.clip.length) return;
            intro.time=elapsed;
            intro.Play();
        }
        internal void StopPulseCharge() {if(intro) intro.Stop();}
        internal void CatapultLaunch(int bay)
        {
            if(bay<0 || bay>=catapults.Length) return;
            var source=catapults[bay];
            if(source && source.clip) source.Play();
        }
        AudioSource Spatial(string anchor,AudioClip clip,float near,float far)
        {
            Transform node;
            var s=At(b.Rig.Nodes.TryGetValue(anchor,out node) && node?node:b.Model);
            s.clip=clip;s.minDistance=near;s.maxDistance=far;
            s.dopplerLevel=0;s.rolloffMode=AudioRolloffMode.Linear;
            return s;
        }
        static AudioSource At(Transform anchor)
        {
            var s=anchor.gameObject.AddComponent<AudioSource>();
            s.playOnAwake=false;s.spatialBlend=1;s.minDistance=60;s.maxDistance=850;s.dopplerLevel=.25f;
            return s;
        }
        internal K99BAudio(K99BBossController owner)
        {
            b=owner;
            if(Application.isBatchMode) return;
            LoadImpacts();
            doors=Mechanical("unlatch_doors",.87f);
            lift=Mechanical("elevator_grind",.82f,true);
            barrel=Mechanical("barrel_unfold_lock",.92f);
            emergencyStow=Mechanical("emergency_stow",.94f);
            if(emergencyStow)
            {
                emergencyStow.minDistance=140;
                emergencyStow.maxDistance=3000;
            }
            loader=Mechanical("autoloader_cycle",LoaderVolume);
            foreach(string name in new[]{"railgun_fire","railgun_fire_v2","railgun_fire_v3"})
            {
                var shot=K99BWave.Load(name);
                if(shot) shots.Add(shot);
            }
            var launch=K99BWave.Load("k99b_drone_catapult_launch");
            catapults[0]=Spatial("HP_Drone_Catapult_L",launch,120,3000);
            catapults[1]=Spatial("HP_Drone_Catapult_R",launch,120,3000);
            slew=Spatial("HP_Railgun_Trunnion",K99BWave.Load("k99b_railgun_elevation_slew"),100,2200);
            slew.volume=0;slew.loop=true;lastElevation=b.Rail.Elevation;
            intro=At(b.Model);intro.maxDistance=4500;intro.rolloffMode=AudioRolloffMode.Linear;
            intro.clip=K99BWave.Load("k99b_acoustic_shock_intro");
            pulse=At(b.Model);pulse.dopplerLevel=intro.dopplerLevel=0;pulse.maxDistance=4500;pulse.rolloffMode=AudioRolloffMode.Linear;
            pulse.clip=K99BWave.Load("k99b_acoustic_shock_pulse");
            vent=At(b.Rig["HP_Rad_Vent_Fwd"]);vent.loop=true;vent.volume=0;
            vent.clip=K99BWave.Load("k99b_radiator_vent");
            drive=At(b.Model);drive.loop=true;drive.volume=.13f;drive.pitch=.92f;drive.dopplerLevel=0;
            drive.clip=K99BWave.Load("k99b_ambient_quiet");
            if(drive.clip) drive.Play();
            charge=At(b.Rig["HP_Railgun_Muzzle"]);charge.dopplerLevel=0;charge.volume=1;
            charge.clip=K99BWave.Load("railgun_charge_8s");
            abort=At(b.Rig["HP_Railgun_Muzzle"]);abort.dopplerLevel=0;
            abort.rolloffMode=AudioRolloffMode.Linear;abort.minDistance=180;abort.maxDistance=4500;
            abort.volume=1f;abort.clip=K99BWave.Load("k99b_railgun_charge_abort");
            blast=At(b.Rig["HP_Railgun_Muzzle"]);blast.dopplerLevel=0;blast.maxDistance=6500;blast.minDistance=220;
            foreach(string name in new[]{"boss_death_tear","boss_death_cookoff","boss_death_implosion"})
            {
                var source=Spatial("HP_Railgun_Trunnion",K99BWave.Load(name),180,4500);
                source.volume=1f;
                cues.Add(name,source);
            }
        }
        // Joining an already deployed fortress must not replay its one-shots.
        internal void Prime()
        {
            lastElevation=b.Rail.Elevation;
            motion.Step(b.Deploy,b.Assembly,b.Rail.Frame);
            stow.Prime(b.Assembly,b.Deploy);
        }
        internal void Pulse() {if(pulse && pulse.clip) pulse.Play();}
        internal void Tick()
        {
            if(!charge) return;
            if(b.Dead) {Stop();return;}
            float dt=Time.fixedDeltaTime;
            float speedFrac=Mathf.Clamp01(Mathf.Abs(b.Boat.SpeedKnots)/28f);
            bool quiet=b.Boat.SilentRunning;
            drive.volume=Mathf.MoveTowards(drive.volume,quiet?.09f+.06f*speedFrac:.13f+.19f*speedFrac,dt*.28f);
            drive.pitch=Mathf.MoveTowards(drive.pitch,quiet?.88f+.08f*speedFrac:.92f+.24f*speedFrac,dt*.4f);
            float slewRate=Mathf.Abs(b.Rail.Elevation-lastElevation)/Mathf.Max(.001f,dt);
            lastElevation=b.Rail.Elevation;
            bool moving=b.Assembly>=270 && slewRate>.35f;
            slew.volume=Mathf.MoveTowards(slew.volume,moving?.72f:0,dt*3);
            slew.pitch=Mathf.MoveTowards(slew.pitch,Mathf.Lerp(.94f,1.04f,slewRate/11.25f),dt);
            if(moving && slew.clip && !slew.isPlaying) slew.Play();
            if(slew.volume==0 && slew.isPlaying) slew.Stop();
            motion.Step(b.Deploy,b.Assembly,K99BAnimator.ReloadFrame(b.Rail.Frame));
            held=motion.Moving?0:held+Time.fixedDeltaTime;
            bool stalled=held>(b.Boat.Ship.IsServer?0:.30f);
            bool rapid=b.RapidDeploy;
            // Rapid travel suppresses the slow cues and uses its own recording on descent.
            Travel(doors,motion.Doors,1,65,stalled);
            Travel(barrel,motion.Barrel,110,270,stalled);
            if(rapid || stalled) interrupted=true;
            else if(motion.Moving) interrupted=false;
            if(!LoaderActive(b.Rail.Frame,b.Assembly))
            {
                if(loader && loader.isPlaying && !AllowLoaderTail(b.Rail.Frame,b.Assembly,b.AI.Evading)) loader.Stop();
            }
            else if(loader)
            {
                loader.volume=LoaderVolume*LoaderGain(b.Rail.Frame,b.AI.Evading);
                if(motion.Loader)
                {
                    loader.pitch=1f;
                    loader.time=0f;
                    loader.Play();
                }
            }
            bool grinding=motion.Grind && !rapid && (!stalled || b.Deploy>1 && b.Deploy<160);
            if(lift && grinding!=lift.isPlaying) {if(grinding) lift.Play();else lift.Stop();}
            EmergencyStow(dt);
            if(vent && vent.clip)
            {
                vent.volume=Mathf.MoveTowards(vent.volume,b.CoolingJamActive?Mathf.Clamp01(b.Rail.Heat):0,Time.fixedDeltaTime*2);
                if(vent.volume>0 && !vent.isPlaying) vent.Play();
                if(vent.volume==0 && vent.isPlaying) vent.Stop();
            }
            if(!b.Rail.Charging && started) StopCharge(true);
            if(b.Rail.Charging && !started && charge.clip)
            {
                if(abort && abort.isPlaying) abort.Stop();
                fade=0;charge.volume=1;
                charge.time=Mathf.Clamp(b.Rail.Charge-Time.fixedDeltaTime,0,charge.clip.length-.01f);
                charge.Play();started=true;
            }
            else if(fade>0)
            {
                fade=Mathf.MoveTowards(fade,0,dt);
                charge.volume=FadeVolume(fade);
                if(fade==0) CutCharge();
            }
        }
        internal void Stop()
        {
            if(doors) doors.Stop();
            if(lift) lift.Stop();
            if(barrel) barrel.Stop();
            if(emergencyStow) emergencyStow.Stop();
            if(loader) loader.Stop();
            StopPulseCharge();
            foreach(var source in catapults) if(source) source.Stop();
            if(slew) slew.Stop();
            if(pulse) pulse.Stop();
            if(vent) vent.Stop();
            if(drive) drive.Stop();
            if(abort) abort.Stop();
            CutCharge();
        }
        internal void Dispose()
        {
            Stop();
            foreach(var clip in shots) if(clip) UnityEngine.Object.Destroy(clip);
            foreach(var source in cues.Values) if(source && source.clip) UnityEngine.Object.Destroy(source.clip);
            if(catapults[0] && catapults[0].clip) UnityEngine.Object.Destroy(catapults[0].clip);
            if(intro && intro.clip) UnityEngine.Object.Destroy(intro.clip);
            if(slew && slew.clip) UnityEngine.Object.Destroy(slew.clip);
            if(pulse && pulse.clip) UnityEngine.Object.Destroy(pulse.clip);
            if(vent && vent.clip) UnityEngine.Object.Destroy(vent.clip);
            if(drive && drive.clip) UnityEngine.Object.Destroy(drive.clip);
            if(charge && charge.clip) UnityEngine.Object.Destroy(charge.clip);
            if(abort && abort.clip) UnityEngine.Object.Destroy(abort.clip);
        }
    }
}
